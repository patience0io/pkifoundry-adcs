<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It changes the computer: it creates a new Active Directory forest.

1. On the workgroup lab virtual machine that will be the first domain controller, create D:\PkiFoundry.
2. Save this file there as New-LabDirectory.ps1, and save lab-directory.target.json in that same folder.
   When the target names a forest root (forestRootFqdn), this creates that root; the child domain script then
   creates the servers' domain under it on the second domain controller.
3. Compare the file hash with the one PKI Foundry for AD CS shows for this script:

   Get-FileHash D:\PkiFoundry\New-LabDirectory.ps1 -Algorithm SHA256

4. Open an elevated Windows PowerShell session and run:

   New-Item -ItemType Directory -Force -Path D:\PkiFoundry | Out-Null; Set-Location D:\PkiFoundry
   .\New-LabDirectory.ps1 -Lab -TargetPath D:\PkiFoundry\lab-directory.target.json

5. Type CONFIRM when asked, then type the Directory Services Restore Mode password. That password stays on the console. It is not written into a file.
6. When the script finishes, reboot the machine yourself.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Create a new Active Directory forest with DNS on this computer. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  The domain name, NetBIOS name, and DNS choice come from the directory target file.
  This script does not invent those values. It installs AD DS and DNS only when the
  target says installDns is true and domainMode is default. It does not create OUs
  and it does not read the optional build-out list.

  Before it promotes the computer it runs Test-ADDSForestInstallation with the same
  values and stops if that preflight does not succeed. It warns when an IPv4 adapter
  uses DHCP, because a domain controller should have a static address.

  It does not install Active Directory Certificate Services.
  It does not contact an existing domain or a certification authority.
  It does not write a password into a file. The Directory Services Restore Mode
  password is read at the console and kept in a SecureString.

  Run it only on an isolated lab virtual machine that is still in a workgroup.
  Do not run it on a production server or a machine that can reach a production domain.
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
    throw 'Refusing to continue. The target file is not lab.directory-target.v1. No forest was created.'
}
if ($target.installDns -ne $true) {
    throw 'Refusing to continue. This script installs DNS only when the target says installDns is true. No forest was created.'
}
if ([string]$target.domainMode -ne 'default') {
    throw 'Refusing to continue. This script promotes with the Windows default domain mode only. No forest was created.'
}

$domainName = [string]$target.domainFqdn
$netbiosName = [string]$target.netbiosName
# With a child domain, this script creates the forest root. The child domain script creates domainFqdn under it.
$rootProperty = $target.PSObject.Properties['forestRootFqdn']
if ($null -ne $rootProperty -and -not [string]::IsNullOrWhiteSpace([string]$rootProperty.Value)) {
    $domainName = [string]$rootProperty.Value
    $netbiosName = [string]$target.forestRootNetbios
}
$label = '[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?'
if ($domainName -notmatch "^$label(\.$label)+$" -or $domainName.Length -gt 253) {
    throw 'Refusing to continue. The target domain name is not a multi-label DNS name such as lab.example. No forest was created.'
}
if ($netbiosName -notmatch '^[A-Za-z0-9][A-Za-z0-9-]{0,14}$') {
    throw 'Refusing to continue. The target NetBIOS name must be 1 to 15 letters, digits, or hyphens. No forest was created.'
}

$computer = Get-CimInstance -ClassName Win32_ComputerSystem
if ($computer.PartOfDomain) {
    throw "Refusing to continue. $($computer.Name) is already joined to $($computer.Domain). This script creates a new forest on a workgroup lab machine."
}

foreach ($adapter in @(Get-CimInstance -ClassName Win32_NetworkAdapterConfiguration -Filter 'IPEnabled=True')) {
    if ($adapter.DHCPEnabled) {
        Write-Warning "Adapter '$($adapter.Description)' uses DHCP. A domain controller should have a static IPv4 address and point DNS at itself after promotion."
    }
}

Write-Host "LAB ONLY. This creates the forest '$domainName' ($netbiosName) from the target file. It installs DNS. It does not install AD CS and it does not create OUs. PKI Foundry for AD CS is not running this script."
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. No forest was created.'
}

$restoreMode = Read-Host -Prompt 'Directory Services Restore Mode password' -AsSecureString
Install-WindowsFeature -Name AD-Domain-Services, DNS -IncludeManagementTools | Out-Null
Import-Module ADDSDeployment

$forestArguments = @{
    DomainName                    = $domainName
    DomainNetbiosName             = $netbiosName
    SafeModeAdministratorPassword = $restoreMode
    InstallDns                    = $true
    CreateDnsDelegation           = $false
    NoRebootOnCompletion          = $true
}

Write-Host 'Running Test-ADDSForestInstallation with the same values. Nothing is promoted until it succeeds.'
$preflight = @(Test-ADDSForestInstallation @forestArguments -WarningAction SilentlyContinue)
# Fail closed: a result without a Status of Success stops the script.
$failed = @($preflight | Where-Object {
    $statusProperty = $_.PSObject.Properties['Status']
    $null -eq $statusProperty -or [string]$statusProperty.Value -ne 'Success'
})
if ($preflight.Count -eq 0 -or $failed.Count -gt 0) {
    $preflight | Format-List * | Out-String | Write-Host
    throw 'The forest preflight did not succeed. No forest was created. The AD DS and DNS roles are installed but not configured.'
}

Install-ADDSForest @forestArguments
Write-Host 'Promotion was requested. Reboot this lab machine yourself when you are ready. This script did not restart the computer.'
