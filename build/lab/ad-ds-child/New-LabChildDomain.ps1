<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It changes the computer and the forest: it creates a child domain.

1. Create the forest root first, with New-LabDirectory.ps1 on the first domain controller, and restart it.
2. On the workgroup lab virtual machine that will be the child domain controller, create D:\PkiFoundry.
   Its DNS server must be the forest root domain controller, so it can find the forest.
3. Save this file there as New-LabChildDomain.ps1, and save lab-directory.target.json in that same folder.
4. Compare the file hash with the one PKI Foundry for AD CS shows for this script:

   Get-FileHash D:\PkiFoundry\New-LabChildDomain.ps1 -Algorithm SHA256

5. Open an elevated Windows PowerShell session and run:

   New-Item -ItemType Directory -Force -Path D:\PkiFoundry | Out-Null; Set-Location D:\PkiFoundry
   .\New-LabChildDomain.ps1 -Lab -TargetPath D:\PkiFoundry\lab-directory.target.json

6. Type the child domain name again when asked. Then sign in as a forest root Enterprise Admin, such as
   CORP\Administrator, and type the Directory Services Restore Mode password. Neither password is written
   into a file.
7. When the script finishes, reboot the machine yourself.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Create a child domain with DNS under the lab forest root, on this computer. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  The child domain (domainFqdn), its NetBIOS name, and the forest root (forestRootFqdn)
  come from the directory target file. The child must be one label under the root, such
  as hq.corp.local under corp.local. This script does not invent names.

  It checks that this computer is in a workgroup and that DNS finds a domain controller
  for the forest root. Then it runs Test-ADDSDomainInstallation with the same values and
  stops if that preflight does not succeed. It installs DNS on the child domain
  controller and asks the forest root to delegate the child zone to it.

  Creating a domain in a forest needs an Enterprise Admin of the forest root. The
  credential prompt is Windows' own. The Directory Services Restore Mode password is read
  at the console and kept in a SecureString. Neither is written into a file.

  It does not install Active Directory Certificate Services.
  It does not create OUs or accounts.
  Reboot yourself when the promotion finishes. This script does not restart the computer.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $TargetPath,

    [Parameter(Mandatory = $true)]
    [switch] $Lab
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

if (-not $Lab) {
    throw 'Refusing to continue. Read this script, then pass -Lab if this computer is an isolated lab machine.'
}

if (-not (Test-Path -LiteralPath $TargetPath)) {
    throw "Refusing to continue. The directory target file was not found: $TargetPath"
}

$target = Get-Content -LiteralPath $TargetPath -Raw | ConvertFrom-Json
if ([string]$target.schemaVersion -ne 'lab.directory-target.v1') {
    throw 'Refusing to continue. The target file is not lab.directory-target.v1. No domain was created.'
}
if ($target.installDns -ne $true) {
    throw 'Refusing to continue. This script installs DNS only when the target says installDns is true. No domain was created.'
}

$rootProperty = $target.PSObject.Properties['forestRootFqdn']
if ($null -eq $rootProperty -or [string]::IsNullOrWhiteSpace([string]$rootProperty.Value)) {
    throw 'Refusing to continue. The target names no forest root, so the design has one domain and no child domain. No domain was created.'
}

$rootName = [string]$rootProperty.Value
$rootNetbios = [string]$target.forestRootNetbios
$childName = [string]$target.domainFqdn
$childNetbios = [string]$target.netbiosName
$label = '[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?'
if ($rootName -notmatch "^$label(\.$label)+$") {
    throw 'Refusing to continue. The forest root is not a multi-label DNS name such as corp.local. No domain was created.'
}
if (-not $childName.EndsWith('.' + $rootName, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "Refusing to continue. $childName is not under the forest root $rootName. No domain was created."
}
$childLabel = $childName.Substring(0, $childName.Length - $rootName.Length - 1)
if ($childLabel -notmatch "^$label$") {
    throw "Refusing to continue. The child domain must be one label under $rootName, such as hq.$rootName. No domain was created."
}
if ($childNetbios -notmatch '^[A-Za-z0-9][A-Za-z0-9-]{0,14}$') {
    throw 'Refusing to continue. The child NetBIOS name must be 1 to 15 letters, digits, or hyphens. No domain was created.'
}

$computer = Get-CimInstance -ClassName Win32_ComputerSystem
if ($computer.PartOfDomain) {
    throw "Refusing to continue. $($computer.Name) is already joined to $($computer.Domain). This script promotes a workgroup lab machine into a new child domain."
}

foreach ($adapter in @(Get-CimInstance -ClassName Win32_NetworkAdapterConfiguration -Filter 'IPEnabled=True')) {
    if ($adapter.DHCPEnabled) {
        Write-Warning "Adapter '$($adapter.Description)' uses DHCP. A domain controller should have a static IPv4 address."
    }
}

$locator = '_ldap._tcp.dc._msdcs.' + $rootName
$found = @(Resolve-DnsName -Name $locator -Type SRV -ErrorAction SilentlyContinue | Where-Object { $_.QueryType -eq 'SRV' })
if ($found.Count -eq 0) {
    throw "Refusing to continue. DNS on this computer cannot find a domain controller for $rootName ($locator). Point its DNS server at the forest root domain controller, and check that the forest root has restarted. No domain was created."
}

Write-Host "LAB ONLY. This creates the child domain '$childName' ($childNetbios) under the forest root '$rootName', with DNS, on $($computer.Name). It does not install AD CS. PKI Foundry for AD CS is not running this script."
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. No domain was created.'
}

$credential = Get-Credential -UserName ($rootNetbios + '\Administrator') -Message "A forest root Enterprise Admin, such as $rootNetbios\Administrator. Creating a domain in the forest needs one."
if ($null -eq $credential) {
    throw 'No credential was given. No domain was created.'
}

$restoreMode = Read-Host -Prompt 'Directory Services Restore Mode password' -AsSecureString
Install-WindowsFeature -Name AD-Domain-Services, DNS -IncludeManagementTools | Out-Null
Import-Module ADDSDeployment

$domainArguments = @{
    NewDomainName                 = $childLabel
    ParentDomainName              = $rootName
    DomainType                    = 'ChildDomain'
    NewDomainNetbiosName          = $childNetbios
    Credential                    = $credential
    SafeModeAdministratorPassword = $restoreMode
    InstallDns                    = $true
    CreateDnsDelegation           = $true
    NoRebootOnCompletion          = $true
}

Write-Host 'Running Test-ADDSDomainInstallation with the same values. Nothing is promoted until it succeeds.'
$preflight = @(Test-ADDSDomainInstallation @domainArguments -WarningAction SilentlyContinue)
# Fail closed: a result without a Status of Success stops the script.
$failed = @($preflight | Where-Object {
    $statusProperty = $_.PSObject.Properties['Status']
    $null -eq $statusProperty -or [string]$statusProperty.Value -ne 'Success'
})
if ($preflight.Count -eq 0 -or $failed.Count -gt 0) {
    $preflight | Format-List * | Out-String | Write-Host
    throw 'The child domain preflight did not succeed. No domain was created. The AD DS and DNS roles are installed but not configured.'
}

Install-ADDSDomain @domainArguments
Write-Host ('Promotion was requested. Reboot this lab machine yourself when you are ready, then sign in as ' + $childNetbios + '\Administrator. This script did not restart the computer.')
