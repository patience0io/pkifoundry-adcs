<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do.

1. On each server, create D:\PkiFoundry (or your chosen working directory, e.g. C:\PkiFoundry) and save this file there as Get-LabServerReadiness.ps1.
2. Open Windows PowerShell and run it once for the job that server will have. The JSON is written in that folder.
PKI Foundry for AD CS shows one command per server in your recorded design. These are examples:

   New-Item -ItemType Directory -Force -Path D:\PkiFoundry | Out-Null; Set-Location D:\PkiFoundry
   .\Get-LabServerReadiness.ps1 -IntendedRole domain-controller -OutputPath D:\PkiFoundry\server-readiness-$env:COMPUTERNAME.json
   .\Get-LabServerReadiness.ps1 -IntendedRole root-ca -OutputPath D:\PkiFoundry\server-readiness-$env:COMPUTERNAME.json
   .\Get-LabServerReadiness.ps1 -IntendedRole enterprise-ca -OutputPath D:\PkiFoundry\server-readiness-$env:COMPUTERNAME.json
   .\Get-LabServerReadiness.ps1 -IntendedRole publication -OutputPath D:\PkiFoundry\server-readiness-$env:COMPUTERNAME.json

3. Use Collect on that server's row in PKI Foundry for AD CS; its last page imports. Paste the JSON (over Remote Desktop, Get-Content <file> -Raw | Set-Clipboard) or choose the copied file. Import keeps it. It does not mark the step done.
4. Read the blockers and notes PKI Foundry for AD CS shows for each file. Record step records the step when no file has a blocker.

The script only reads the computer. It does not change roles, the domain, or the clock.
#>
#Requires -Version 5.1
<#
.SYNOPSIS
  Read a lab computer before anything is built. Read-only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  The JSON file is discovery.server-readiness.v1. It records networking, the host name,
  the Windows version and installation type (Server or Server Core), domain or workgroup
  membership, installed role names, free space on the system drive, the time zone, and
  the Windows Time service. It does not collect passwords, private keys, or certificates.
  It does not change the computer.

  -IntendedRole records why you are looking: domain-controller, child-domain-controller, root-ca, enterprise-ca,
  publication, policy-ca, standalone-ca, dns, ocsp, ndes, enrollment, nps, jump-server, smtp-relay, member, or client. The same script
  can be used later for those other roles.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('domain-controller', 'child-domain-controller', 'root-ca', 'enterprise-ca', 'publication', 'policy-ca', 'standalone-ca', 'dns', 'ocsp', 'ndes', 'enrollment', 'nps', 'jump-server', 'smtp-relay', 'member', 'client')]
    [string] $IntendedRole,

    [Parameter(Mandatory = $true)]
    [string] $OutputPath,

    # Optional: query ServerManager via Get-WindowsFeature instead of the fast registry/service role check.
    [switch] $UseWindowsFeature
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

function Resolve-LabPath([string] $Path) {
    if ([System.IO.Path]::IsPathRooted($Path)) {
        return [System.IO.Path]::GetFullPath($Path)
    }
    # .NET writes relative to the process folder, which is not PowerShell's current location.
    $base = [string](Get-Location).ProviderPath
    if ([string]::IsNullOrWhiteSpace($base)) { $base = [System.IO.Directory]::GetCurrentDirectory() }
    return [System.IO.Path]::GetFullPath((Join-Path $base $Path))
}

$OutputPath = Resolve-LabPath $OutputPath
$parent = Split-Path -Parent $OutputPath
if (-not [string]::IsNullOrWhiteSpace($parent) -and -not (Test-Path -LiteralPath $parent)) {
    throw "The output folder does not exist: $parent"
}

$errors = New-Object 'System.Collections.Generic.List[string]'
$status = 'ok'
$server = $null

try {
    $system = Get-CimInstance -ClassName Win32_ComputerSystem
    $os = Get-CimInstance -ClassName Win32_OperatingSystem
    $computer = [string]$system.DNSHostName
    if ([string]::IsNullOrWhiteSpace($computer)) { $computer = [string]$env:COMPUTERNAME }
    $domain = [string]$system.Domain
    $workgroup = [string]$system.Workgroup
    $dnsName = $computer
    if ($system.PartOfDomain -and -not [string]::IsNullOrWhiteSpace($domain)) { $dnsName = "$computer.$domain" }

    $ipv4 = New-Object 'System.Collections.Generic.List[string]'
    $dnsServers = New-Object 'System.Collections.Generic.List[string]'
    foreach ($adapter in @(Get-CimInstance -ClassName Win32_NetworkAdapterConfiguration -Filter 'IPEnabled=True')) {
        foreach ($address in @($adapter.IPAddress)) {
            if ($address -match '^\d{1,3}(\.\d{1,3}){3}$' -and $address -ne '127.0.0.1') { $ipv4.Add([string]$address) }
        }
        foreach ($resolver in @($adapter.DNSServerSearchOrder)) {
            if (-not [string]::IsNullOrWhiteSpace([string]$resolver)) { $dnsServers.Add([string]$resolver) }
        }
    }

    $roles = New-Object 'System.Collections.Generic.List[string]'
    $knownRoles = @(
        'AD-Certificate', 'AD-Domain-Services', 'ADFS-Federation', 'ADLDS', 'ADRMS',
        'DHCP', 'DNS', 'Fax', 'FileAndStorage-Services', 'Hyper-V', 'NPAS',
        'Print-Services', 'RemoteAccess', 'Remote-Desktop-Services',
        'UpdateServices', 'VolumeActivation', 'WDS', 'Web-Server'
    )
    $isClientOs = ([int]$os.ProductType -eq 1)
    if (-not $isClientOs) {
        if ($UseWindowsFeature) {
            if (Get-Command -Name Get-WindowsFeature -ErrorAction SilentlyContinue) {
                foreach ($feature in @(Get-WindowsFeature -Name $knownRoles -ErrorAction SilentlyContinue | Where-Object { $_.Installed -and $_.FeatureType -eq 'Role' })) {
                    if (-not [string]::IsNullOrWhiteSpace([string]$feature.Name)) { $roles.Add([string]$feature.Name) }
                }
            } else {
                $status = 'partial'
                $errors.Add('Get-WindowsFeature is not available on this computer. Installed roles were not listed.')
            }
        } else {
            # Fast read-only path (milliseconds instead of 20-60s for Get-WindowsFeature):
            # 1) Read ServerManager's cached component state directly from the registry.
            $cacheRoot = 'HKLM:\SOFTWARE\Microsoft\ServerManager\ServicingStorage\ServerComponentCache'
            if (Test-Path -LiteralPath $cacheRoot) {
                foreach ($roleName in $knownRoles) {
                    $keyPath = Join-Path $cacheRoot $roleName
                    if (Test-Path -LiteralPath $keyPath) {
                        $props = Get-ItemProperty -LiteralPath $keyPath -Name InstallState -ErrorAction SilentlyContinue
                        if ($null -ne $props -and [int]$props.InstallState -eq 1 -and -not $roles.Contains($roleName)) {
                            $roles.Add($roleName)
                        }
                    }
                }
            }
            # 2) Cross-check core role services so freshly installed roles are detected even before ServerManager refreshes its cache.
            $serviceRoleMap = @{
                'CertSvc'     = 'AD-Certificate'
                'NTDS'        = 'AD-Domain-Services'
                'DNS'         = 'DNS'
                'W3SVC'       = 'Web-Server'
                'IAS'         = 'NPAS'
                'DHCPServer'  = 'DHCP'
                'vmms'        = 'Hyper-V'
                'WDSServer'   = 'WDS'
                'WsusService' = 'UpdateServices'
                'adfssrv'     = 'ADFS-Federation'
            }
            foreach ($svcName in $serviceRoleMap.Keys) {
                $mappedRole = $serviceRoleMap[$svcName]
                if (-not $roles.Contains($mappedRole) -and $null -ne (Get-Service -Name $svcName -ErrorAction SilentlyContinue)) {
                    $roles.Add($mappedRole)
                }
            }
        }
    }

    $driveId = [string]$env:SystemDrive
    if ([string]::IsNullOrWhiteSpace($driveId)) { $driveId = 'C:' }
    $disk = Get-CimInstance -ClassName Win32_LogicalDisk -Filter ("DeviceID='" + $driveId + "'")
    $free = 0L
    if ($null -eq $disk) {
        $status = 'partial'
        $errors.Add('The system drive was not found.')
    } else {
        $free = [int64]$disk.FreeSpace
        if ($free -lt 0) { $free = 0 }
    }

    $timeZone = ''
    try { $timeZone = [string](Get-TimeZone).Id } catch { $timeZone = [string](Get-CimInstance Win32_TimeZone).StandardName }
    $timeService = 'Unknown'
    $service = Get-Service -Name W32Time -ErrorAction SilentlyContinue
    if ($null -ne $service) { $timeService = [string]$service.Status }

    # "Server" with the Desktop Experience, or "Server Core". Read from the registry, not changed.
    $installationType = ''
    try {
        $installationType = [string](Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion' -Name InstallationType -ErrorAction Stop).InstallationType
    } catch {
        $installationType = ''
    }

    # Read-only CNG PQC algorithm probe against Microsoft Software Key Storage Provider (avoids unrelated KSP errors).
    $pqcAlgorithms = New-Object 'System.Collections.Generic.List[string]'
    try {
        $kspOut = & certutil.exe -csptest -csp 'Microsoft Software Key Storage Provider' 2>&1 | Out-String
        foreach ($alg in @('ML-DSA', 'Composite-ML-DSA', 'ML-KEM', 'Composite-ML-KEM')) {
            if ($kspOut -match ('(?m)^\s*' + [regex]::Escape($alg) + '\s*$')) {
                $pqcAlgorithms.Add($alg)
            }
        }
    } catch { }

    $server = New-Map
    $server['computerName'] = $computer
    $server['dnsHostName'] = $dnsName
    $server['windowsVersion'] = [string]$os.Caption
    $server['partOfDomain'] = [bool]$system.PartOfDomain
    $server['domain'] = $(if ($system.PartOfDomain) { $domain } else { '' })
    $server['workgroup'] = $(if ($system.PartOfDomain) { '' } else { $workgroup })
    $server['ipv4'] = $ipv4
    $server['dnsServers'] = $dnsServers
    $server['roles'] = $roles
    $server['systemDriveFreeBytes'] = $free
    $server['timeZone'] = $timeZone
    $server['timeService'] = $timeService
    if (-not [string]::IsNullOrWhiteSpace($installationType)) { $server['installationType'] = $installationType }
    if ($pqcAlgorithms.Count -gt 0) { $server['pqcAlgorithms'] = $pqcAlgorithms }
} catch {
    $status = 'failed'
    $server = $null
    $errors.Add($_.Exception.Message)
}

$collector = New-Map
$collector['computerName'] = [string]$env:COMPUTERNAME
$collector['dnsHostName'] = [string]$env:COMPUTERNAME
$collector['script'] = 'Get-LabServerReadiness.ps1'
$collector['scriptVersion'] = '2'
if ($null -ne $server) {
    $collector['computerName'] = [string]$server['computerName']
    $collector['dnsHostName'] = [string]$server['dnsHostName']
}

$document = New-Map
$document['schemaVersion'] = 'discovery.server-readiness.v1'
$document['synthetic'] = $false
$document['moduleId'] = 'lab-server-readiness'
$document['moduleVersion'] = '4'
$document['collectionMode'] = 'offline'
$document['sourceKind'] = 'discovery'
$document['observedAt'] = ([DateTimeOffset]::UtcNow).ToString('yyyy-MM-ddTHH:mm:ssZ')
$document['sensitivity'] = 'low'
$document['status'] = $status
$document['errors'] = $errors
$document['collector'] = $collector
$document['intendedRole'] = $IntendedRole
$document['server'] = $server

[System.IO.File]::WriteAllText($OutputPath, (ConvertTo-EvidenceJson $document))
Write-Host "Wrote $OutputPath. This script did not change the computer."
Write-Host "To paste it into PKI Foundry for AD CS over Remote Desktop, run: Get-Content '$OutputPath' -Raw | Set-Clipboard"
