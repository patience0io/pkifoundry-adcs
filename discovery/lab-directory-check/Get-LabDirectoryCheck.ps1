<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do.

1. Reboot after the forest script, sign in to the new domain, and copy this file and lab-directory.target.json into C:\PkiFoundry (or your chosen working directory) on the domain controller.
   With a forest root and a child domain, run it on the child domain controller, after the child domain script:
   the target's domain is the child, which the servers join.
2. Open Windows PowerShell and run:

   New-Item -ItemType Directory -Force -Path C:\PkiFoundry | Out-Null; Set-Location C:\PkiFoundry
   .\Get-LabDirectoryCheck.ps1 -Lab -TargetPath C:\PkiFoundry\lab-directory.target.json -OutputPath C:\PkiFoundry\directory-check.json

3. Use Import observation in PKI Foundry for AD CS. Paste the JSON (over Remote Desktop, Get-Content C:\PkiFoundry\directory-check.json -Raw | Set-Clipboard) or choose the copied file. Import keeps it. It does not mark the step done.
4. Record step records the check when the imported file matches the current target and every check passes.
#>
#Requires -Version 5.1
<#
.SYNOPSIS
  Compare the live lab forest with the directory target. Read-only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  The JSON file is discovery.lab-directory-check.v1. It records whether the domain
  name matches the target, whether DNS is installed, and whether this computer is a
  domain controller. When the target selected tier0-baseline, it also records whether
  the Tier 0 OU and the named admin account exist. Otherwise those two values are null.
  It does not change Active Directory.

  status describes collection only: ok when every check could be read, partial when a
  check could not be read, failed when the script stopped. A check that reads false is
  still status ok. PKI Foundry for AD CS decides whether the checks pass when you import the file.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $TargetPath,

    [Parameter(Mandatory = $true)]
    [string] $OutputPath,

    [Parameter(Mandatory = $true)]
    [switch] $Lab
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

function ConvertTo-JsonString([string] $Text) {
    $builder = New-Object System.Text.StringBuilder
    [void]$builder.Append('"')
    foreach ($ch in $Text.ToCharArray()) {
        $code = [int]$ch
        if ($ch -eq '"') { [void]$builder.Append('\"') }
        elseif ($ch -eq '\') { [void]$builder.Append('\\') }
        elseif ($code -lt 32) { [void]$builder.Append(('\u{0:x4}' -f $code)) }
        else { [void]$builder.Append($ch) }
    }
    [void]$builder.Append('"')
    return $builder.ToString()
}

function ConvertTo-EvidenceJson($Value, [int] $Indent = 0) {
    $nl = "`r`n"
    $pad = ' ' * $Indent
    $inner = ' ' * ($Indent + 2)
    if ($null -eq $Value) { return 'null' }
    if ($Value -is [bool]) { if ($Value) { return 'true' } else { return 'false' } }
    if ($Value -is [string]) { return (ConvertTo-JsonString $Value) }
    if ($Value -is [ValueType]) { return [string]([Convert]::ToString($Value, [cultureinfo]::InvariantCulture)) }
    if ($Value -is [System.Collections.IList]) {
        if ($Value.Count -eq 0) { return '[]' }
        $items = @()
        foreach ($item in $Value) { $items += ($inner + (ConvertTo-EvidenceJson $item ($Indent + 2))) }
        return '[' + $nl + ($items -join (',' + $nl)) + $nl + $pad + ']'
    }
    if ($Value -is [System.Collections.IDictionary]) {
        $items = @()
        foreach ($key in $Value.Keys) {
            $rendered = ConvertTo-EvidenceJson $Value[$key] ($Indent + 2)
            $items += ($inner + (ConvertTo-JsonString ([string]$key)) + ': ' + $rendered)
        }
        if ($items.Count -eq 0) { return '{}' }
        return '{' + $nl + ($items -join (',' + $nl)) + $nl + $pad + '}'
    }
    throw "Unsupported value type $($Value.GetType().FullName)"
}

function New-Map { return New-Object System.Collections.Specialized.OrderedDictionary }

function ConvertTo-LdapFilterValue([string] $Value) {
    # RFC 4515 escaping for a value inside an LDAP filter.
    $builder = New-Object System.Text.StringBuilder
    foreach ($ch in $Value.ToCharArray()) {
        switch ($ch) {
            '\' { [void]$builder.Append('\5c') }
            '*' { [void]$builder.Append('\2a') }
            '(' { [void]$builder.Append('\28') }
            ')' { [void]$builder.Append('\29') }
            ([char]0) { [void]$builder.Append('\00') }
            default { [void]$builder.Append($ch) }
        }
    }
    return $builder.ToString()
}

function Resolve-LabPath([string] $Path) {
    if ([System.IO.Path]::IsPathRooted($Path)) {
        return [System.IO.Path]::GetFullPath($Path)
    }
    # .NET writes relative to the process folder, which is not PowerShell's current location.
    $base = [string](Get-Location).ProviderPath
    if ([string]::IsNullOrWhiteSpace($base)) { $base = [System.IO.Directory]::GetCurrentDirectory() }
    return [System.IO.Path]::GetFullPath((Join-Path $base $Path))
}

if (-not $Lab) {
    throw 'Refusing to continue. Read this script, then pass -Lab if this computer is an isolated lab machine.'
}
$TargetPath = Resolve-LabPath $TargetPath
$OutputPath = Resolve-LabPath $OutputPath
if (-not (Test-Path -LiteralPath $TargetPath)) {
    throw "The directory target file was not found: $TargetPath"
}
$parent = Split-Path -Parent $OutputPath
if (-not [string]::IsNullOrWhiteSpace($parent) -and -not (Test-Path -LiteralPath $parent)) {
    throw "The output folder does not exist: $parent"
}

$targetFile = Get-Content -LiteralPath $TargetPath -Raw | ConvertFrom-Json
if ([string]$targetFile.schemaVersion -ne 'lab.directory-target.v1') {
    throw 'The target file is not lab.directory-target.v1.'
}

$errors = New-Object 'System.Collections.Generic.List[string]'
$status = 'ok'
$domainMatches = $false
$dnsInstalled = $false
$isDc = $false
$tier0Ou = $null
$tier0Admin = $null
$options = New-Object 'System.Collections.Generic.List[string]'
foreach ($option in @($targetFile.options)) {
    if (-not [string]::IsNullOrWhiteSpace([string]$option)) { $options.Add([string]$option) }
}
$wantsTier0 = $options -contains 'tier0-baseline'

try {
    $system = Get-CimInstance -ClassName Win32_ComputerSystem
    $role = [int]$system.DomainRole
    $isDc = $role -ge 4
    $liveDomain = ''
    if ($system.PartOfDomain) { $liveDomain = [string]$system.Domain }
    if (Get-Command -Name Get-ADDomain -ErrorAction SilentlyContinue) {
        $ad = Get-ADDomain
        $liveDomain = [string]$ad.DNSRoot
    }
    $domainMatches = [string]::Equals($liveDomain, [string]$targetFile.domainFqdn, [StringComparison]::OrdinalIgnoreCase)

    # Fast DNS role check via ServerComponentCache registry + DNS service before falling back to Get-WindowsFeature.
    $dnsCacheKey = 'HKLM:\SOFTWARE\Microsoft\ServerManager\ServicingStorage\ServerComponentCache\DNS'
    $dnsCache = if (Test-Path -LiteralPath $dnsCacheKey) { Get-ItemProperty -LiteralPath $dnsCacheKey -Name InstallState -ErrorAction SilentlyContinue } else { $null }
    $dnsService = Get-Service -Name DNS -ErrorAction SilentlyContinue
    if (($null -ne $dnsCache -and [int]$dnsCache.InstallState -eq 1) -or ($null -ne $dnsService)) {
        $dnsInstalled = $true
    } elseif (Get-Command -Name Get-WindowsFeature -ErrorAction SilentlyContinue) {
        $dns = Get-WindowsFeature -Name DNS
        $dnsInstalled = $null -ne $dns -and [bool]$dns.Installed
    } else {
        $dnsInstalled = $false
        $status = 'partial'
        $errors.Add('Get-WindowsFeature is not available and the DNS service was not found.')
    }

    if ($wantsTier0) {
        $tier0Ou = $false
        $tier0Admin = $false
        if (Get-Command -Name Get-ADOrganizationalUnit -ErrorAction SilentlyContinue) {
            $domainDn = (Get-ADDomain).DistinguishedName
            $ouDn = "OU=Tier0,OU=Admin,$domainDn"
            $ou = Get-ADOrganizationalUnit -LDAPFilter "(distinguishedName=$(ConvertTo-LdapFilterValue $ouDn))" -ErrorAction SilentlyContinue
            $tier0Ou = $null -ne $ou
            $admin = [string]$targetFile.tier0AdminSam
            if (-not [string]::IsNullOrWhiteSpace($admin)) {
                $user = Get-ADUser -LDAPFilter "(sAMAccountName=$(ConvertTo-LdapFilterValue $admin))" -ErrorAction SilentlyContinue
                $tier0Admin = $null -ne $user
            }
        } else {
            $status = 'partial'
            $errors.Add('The ActiveDirectory module is not available. Tier 0 was not queried.')
        }
    }

} catch {
    $status = 'failed'
    $errors.Add($_.Exception.Message)
    if ($wantsTier0) {
        if ($null -eq $tier0Ou) { $tier0Ou = $false }
        if ($null -eq $tier0Admin) { $tier0Admin = $false }
    }
}

$names = Get-CimInstance -ClassName Win32_ComputerSystem
$computer = [string]$names.DNSHostName
if ([string]::IsNullOrWhiteSpace($computer)) { $computer = [string]$env:COMPUTERNAME }
$dnsName = $computer
if ($names.PartOfDomain -and -not [string]::IsNullOrWhiteSpace([string]$names.Domain)) {
    $dnsName = "$computer.$([string]$names.Domain)"
}

$collector = New-Map
$collector['computerName'] = $computer
$collector['dnsHostName'] = $dnsName
$collector['script'] = 'Get-LabDirectoryCheck.ps1'
$collector['scriptVersion'] = '2'

$target = New-Map
$target['domainFqdn'] = [string]$targetFile.domainFqdn
$target['netbiosName'] = [string]$targetFile.netbiosName
$target['options'] = $options

$checks = New-Map
$checks['domainNameMatches'] = $domainMatches
$checks['dnsInstalled'] = $dnsInstalled
$checks['isDomainController'] = $isDc
$checks['tier0OuPresent'] = $tier0Ou
$checks['tier0AdminPresent'] = $tier0Admin

$document = New-Map
$document['schemaVersion'] = 'discovery.lab-directory-check.v1'
$document['synthetic'] = $false
$document['moduleId'] = 'lab-directory-check'
$document['moduleVersion'] = '2'
$document['collectionMode'] = 'offline'
$document['sourceKind'] = 'discovery'
$document['observedAt'] = ([DateTimeOffset]::UtcNow).ToString('yyyy-MM-ddTHH:mm:ssZ')
$document['sensitivity'] = 'low'
$document['status'] = $status
$document['errors'] = $errors
$document['collector'] = $collector
$document['target'] = $target
$document['checks'] = $checks

[System.IO.File]::WriteAllText($OutputPath, (ConvertTo-EvidenceJson $document))
Write-Host "Wrote $OutputPath. This script did not change the directory."
