<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It changes the computer: it installs IIS and publishes a folder for CRLs and CA certificates.
Run it on the lab PKI web server (LAB-PKIWEB01 in the design inventory), not on a CA and not on the domain controller.

1. Save this file in D:\PkiFoundry on the web server.
2. Compare the file hash with the one PKI Foundry for AD CS shows for this script:

   Get-FileHash D:\PkiFoundry\New-LabPkiWebServer.ps1 -Algorithm SHA256

3. Open an elevated Windows PowerShell session and run it. Name each online CA's computer account with -PublisherAccount,
   so that CA can write its CRLs here through the share:

   New-Item -ItemType Directory -Force -Path D:\PkiFoundry | Out-Null; Set-Location D:\PkiFoundry
   .\New-LabPkiWebServer.ps1 -Lab -PublisherAccount 'LAB\LAB-ISSCA01$'

4. Give the site a stable name. On the lab domain controller, for example:

   Add-DnsServerResourceRecordCName -ZoneName lab.example -Name pki -HostNameAlias LAB-PKIWEB01.lab.example

5. Pass http://pki.lab.example/pki as -HttpBaseUrl to the root CA script and to Set-LabCaPublishing.ps1.
   This script does not restart the computer.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Make a lab IIS server the HTTP home for CRLs and CA certificates (CDP and AIA). Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  It:
    1. installs the Web-Server role with its management tools
    2. creates -Folder (C:\PKI by default)
    3. adds a virtual directory, /pki by default, under Default Web Site
    4. allows double escaping on that directory only, because delta CRL file names end in "+"
    5. makes sure .crl, .crt, and .cer are served with certificate MIME types
    6. with -PublisherAccount: grants each account Modify on the folder and creates an SMB share
       named -ShareName (PKI by default) with Change access for those accounts, so the CAs can publish
       into it. A CA service writes as its computer account, such as LAB\LAB-ISSCA01$.

  Clients fetch CRLs and certificates over plain HTTP. That is intended: CRLs and certificates are
  signed, and an HTTPS location for them can fail when the server's own certificate needs a
  revocation check.

  It does not install AD CS, web enrollment, or an Online Responder. It does not create the DNS
  alias. It refuses a computer that already has the virtual directory or the share, and a CA.
  It does not restart the computer.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [switch] $Lab,

    [ValidatePattern('^[A-Za-z]:\\')]
    [string] $Folder = 'C:\PKI',

    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9_-]{0,31}$')]
    [string] $VirtualDirectory = 'pki',

    [string[]] $PublisherAccount = @(),

    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9_$-]{0,79}$')]
    [string] $ShareName = 'PKI'
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$site = 'Default Web Site'

function Test-CaConfigured {
    $key = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('SYSTEM\CurrentControlSet\Services\CertSvc\Configuration')
    if ($null -eq $key) { return $false }
    try { return -not [string]::IsNullOrWhiteSpace([string]$key.GetValue('Active', $null)) } finally { $key.Close() }
}

if (-not $Lab) {
    throw 'Refusing to continue. Read this script, then pass -Lab if this computer is an isolated lab machine.'
}

if (Test-CaConfigured) {
    throw 'Refusing to continue. A certification authority is configured on this computer. The design keeps the web server separate from the CAs. Nothing was changed.'
}

# Resolve every publisher before anything changes, so a typo stops the run instead of leaving a half-made share.
$publishers = New-Object 'System.Collections.Generic.List[string]'
foreach ($account in $PublisherAccount) {
    if ([string]::IsNullOrWhiteSpace($account)) { continue }
    try {
        [void](New-Object System.Security.Principal.NTAccount($account)).Translate([System.Security.Principal.SecurityIdentifier])
    } catch {
        throw "Refusing to continue. The account '$account' was not found. Join the CA to the domain first, and name its computer account with a trailing dollar sign, such as LAB\LAB-ISSCA01`$. Nothing was changed."
    }
    $publishers.Add($account)
}

if ($publishers.Count -gt 0 -and $null -ne (Get-SmbShare -Name $ShareName -ErrorAction SilentlyContinue)) {
    throw "Refusing to continue. A share named $ShareName already exists on this computer. Nothing was changed."
}

$computer = Get-CimInstance -ClassName Win32_ComputerSystem
$fqdn = if ($computer.PartOfDomain) { "$($computer.Name).$($computer.Domain)" } else { $computer.Name }

Write-Host "LAB ONLY. This installs IIS on $fqdn, publishes $Folder as http://$fqdn/$VirtualDirectory/"
if ($publishers.Count -gt 0) {
    Write-Host "and shares that folder as \\$($computer.Name)\$ShareName with Change access for: $($publishers -join ', ')."
}
Write-Host 'PKI Foundry for AD CS is not running this script.'
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. Nothing was changed.'
}

$feature = Install-WindowsFeature -Name Web-Server -IncludeManagementTools
if ([string]$feature.RestartNeeded -eq 'Yes') {
    throw 'IIS needs a reboot before it can be configured. Reboot this lab machine yourself, then run this script again. This script did not restart the computer.'
}

Import-Module WebAdministration

if ($null -ne (Get-WebVirtualDirectory -Site $site -Name $VirtualDirectory)) {
    throw "Refusing to continue. $site already has a /$VirtualDirectory virtual directory. IIS is installed. Nothing else was changed."
}

New-Item -ItemType Directory -Force -Path $Folder | Out-Null
New-WebVirtualDirectory -Site $site -Name $VirtualDirectory -PhysicalPath $Folder | Out-Null

# Delta CRLs are named like "Lab Issuing CA+.crl". IIS request filtering rejects the "+" unless double escaping is allowed.
Set-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Location "$site/$VirtualDirectory" -Filter 'system.webServer/security/requestFiltering' -Name 'allowDoubleEscaping' -Value $true

$mime = @(
    @{ Extension = '.crl'; Type = 'application/pkix-crl' },
    @{ Extension = '.crt'; Type = 'application/x-x509-ca-cert' },
    @{ Extension = '.cer'; Type = 'application/x-x509-ca-cert' }
)
foreach ($entry in $mime) {
    $existing = Get-WebConfiguration -PSPath 'MACHINE/WEBROOT/APPHOST' -Filter "system.webServer/staticContent/mimeMap[@fileExtension='$($entry.Extension)']"
    if ($null -eq $existing) {
        Add-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Filter 'system.webServer/staticContent' -Name '.' -Value @{ fileExtension = $entry.Extension; mimeType = $entry.Type }
    }
}

if ($publishers.Count -gt 0) {
    foreach ($account in $publishers) {
        $output = & icacls.exe $Folder /grant ("{0}:(OI)(CI)M" -f $account) 2>&1 | Out-String
        if ($LASTEXITCODE -ne 0) {
            throw "icacls could not grant $account Modify on $Folder. $output"
        }
    }
    New-SmbShare -Name $ShareName -Path $Folder -ChangeAccess $publishers.ToArray() -FullAccess 'BUILTIN\Administrators' -Description 'Lab CRL and CA certificate publishing' | Out-Null
}

Write-Host ''
Write-Host "The PKI web site is ready: http://$fqdn/$VirtualDirectory/"
if ($publishers.Count -gt 0) {
    Write-Host "CAs publish into \\$fqdn\$ShareName. Pass that path to Set-LabCaPublishing.ps1 as -PublishShare."
} else {
    Write-Host "No -PublisherAccount was given. Copy CRLs and CA certificates into $Folder yourself."
}
Write-Host 'An offline root cannot reach the share. Copy its .crl and .crt into this folder each time it publishes a CRL.'
Write-Host 'This script did not restart the computer.'
