<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It creates one Group Policy in the lab domain.

Microsoft's tier guidance says a domain controller is Tier 0, so sign-in there is limited and changes are audited.
This script follows that with one GPO. It does not import Microsoft's GPO backups and it does not call the
Active Directory Tier Model module. The Tier 0 admin created by the baseline stays in Domain Admins and
Enterprise Admins, so this lab can still install an enterprise CA.

1. Save this file in D:\PkiFoundry on the domain controller, next to lab-directory.target.json from the baseline step.
2. Compare the file hash with the one PKI Foundry for AD CS shows for this script:

   Get-FileHash D:\PkiFoundry\New-LabTier0Hardening.ps1 -Algorithm SHA256

3. Open Windows PowerShell as an administrator, in the domain, and run:

   Set-Location D:\PkiFoundry
   .\New-LabTier0Hardening.ps1 -Lab -TargetPath D:\PkiFoundry\lab-directory.target.json

4. On a domain controller, run gpupdate /force and then auditpol /get /category:* to see the audit settings.
   This script does not restart the computer.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Add one Tier 0 Group Policy to a lab domain. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  Requires the Tier 0 baseline: the group "Lab Tier 0 Admins" must already exist, and the directory
  target must list tier0-baseline. The GPO is linked to the Domain Controllers OU.

  Settings, cited from Microsoft's privileged-access tier guidance:
    - Advanced audit on the domain controllers: logon, account management, and directory service changes.
    - SCENoApplyLegacyAuditPolicy so the advanced audit policy is the one that applies.
    - A larger security event log.
    - Interactive and Remote Desktop logon on the domain controllers allowed for Administrators and
      the Tier 0 group. Domain Admins is a member of Administrators, so the Tier 0 admin can still sign in.

  It does not add authentication policy silos, LAPS, or a second and third tier.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [switch] $Lab,

    [Parameter(Mandatory = $true)]
    [string] $TargetPath
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$gpoName = 'AD - Tier 0 Domain Controllers'
$olderName = 'Lab Tier 0 Domain Controllers'
$groupName = 'Lab Tier 0 Admins'

function Refuse([string] $Why) {
    throw "Refusing to continue. $Why Nothing was changed."
}

if (-not $Lab) {
    Refuse 'Read this script, then pass -Lab if this computer is an isolated lab domain controller.'
}

if (-not (Test-Path -LiteralPath $TargetPath)) {
    Refuse "The directory target was not found at $TargetPath."
}

$target = Get-Content -LiteralPath $TargetPath -Raw | ConvertFrom-Json
if ([string]$target.schemaVersion -ne 'lab.directory-target.v1') {
    Refuse 'The target file is not lab.directory-target.v1.'
}
if (-not (@($target.options) -contains 'tier0-baseline')) {
    Refuse 'The directory target did not select tier0-baseline. Run the Tier 0 baseline step first.'
}

$computer = Get-CimInstance -ClassName Win32_ComputerSystem
if (-not $computer.PartOfDomain) {
    Refuse "$($computer.Name) is not domain-joined. Reboot after the forest script and sign in first."
}

Import-Module ActiveDirectory
$domain = Get-ADDomain
if (-not [string]::Equals([string]$domain.DNSRoot, [string]$target.domainFqdn, [StringComparison]::OrdinalIgnoreCase)) {
    Refuse "This computer is in $($domain.DNSRoot), but the target names $($target.domainFqdn)."
}
$group = Get-ADGroup -LDAPFilter '(sAMAccountName=Lab Tier 0 Admins)' -ErrorAction SilentlyContinue
if ($null -eq $group) {
    Refuse "The group '$groupName' was not found. Run the Tier 0 baseline first."
}

if (-not (Get-WindowsFeature -Name GPMC).Installed) {
    Install-WindowsFeature -Name GPMC | Out-Null
}
Import-Module GroupPolicy

$older = Get-GPO -Name $olderName -ErrorAction SilentlyContinue
if ($null -ne $older) {
    $gpoName = $olderName
}

Write-Host "LAB ONLY. This creates or updates the GPO '$gpoName' in $($domain.DNSRoot)"
Write-Host "and links it to the Domain Controllers OU. PKI Foundry for AD CS is not running this script."
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. Nothing was changed.'
}

$gpo = Get-GPO -Name $gpoName -ErrorAction SilentlyContinue
if ($null -eq $gpo) {
    $gpo = New-GPO -Name $gpoName -Comment 'Lab only. Extra audit and restricted logon on the domain controllers.'
}

# Advanced audit wins over the legacy audit policy. 192 MB security log, in bytes.
Set-GPRegistryValue -Name $gpoName -Key 'HKLM\SYSTEM\CurrentControlSet\Control\Lsa' -ValueName 'SCENoApplyLegacyAuditPolicy' -Type DWord -Value 1 | Out-Null
Set-GPRegistryValue -Name $gpoName -Key 'HKLM\SYSTEM\CurrentControlSet\Services\EventLog\Security' -ValueName 'MaxSize' -Type DWord -Value 201326592 | Out-Null

$guid = $gpo.Id.ToString('B').ToUpperInvariant()
$policyRoot = "\\$($domain.DNSRoot)\SYSVOL\$($domain.DNSRoot)\Policies\$guid"
$secEdit = Join-Path $policyRoot 'Machine\Microsoft\Windows NT\SecEdit'
$auditDir = Join-Path $policyRoot 'Machine\microsoft\windows nt\Audit'
New-Item -ItemType Directory -Force -Path $secEdit, $auditDir | Out-Null

# Administrators, plus the Tier 0 group. Restricting to these two still lets the Tier 0 admin sign in,
# because that account is a member of Domain Admins and Domain Admins is a member of Administrators.
$rights = "*S-1-5-32-544,*$($group.SID.Value)"
$inf = @"
[Unicode]
Unicode=yes
[Version]
signature="`$CHICAGO`$"
Revision=1
[Privilege Rights]
SeInteractiveLogonRight = $rights
SeRemoteInteractiveLogonRight = $rights
"@
[System.IO.File]::WriteAllText((Join-Path $secEdit 'GptTmpl.inf'), $inf, [System.Text.Encoding]::Unicode)

# Subcategory GUIDs are the ones Microsoft publishes for advanced audit policy.
# Setting Value 3 is success and failure.
$csv = @"
Machine Name,Policy Target,Subcategory,Subcategory GUID,Inclusion Setting,Exclusion Setting,Setting Value
,System,Logon,{0CCE9215-69AE-11D9-BED3-505054503030},Success and Failure,,3
,System,User Account Management,{0CCE9235-69AE-11D9-BED3-505054503030},Success and Failure,,3
,System,Computer Account Management,{0CCE9236-69AE-11D9-BED3-505054503030},Success and Failure,,3
,System,Security Group Management,{0CCE9237-69AE-11D9-BED3-505054503030},Success and Failure,,3
,System,Directory Service Access,{0CCE923B-69AE-11D9-BED3-505054503030},Success and Failure,,3
,System,Directory Service Changes,{0CCE923C-69AE-11D9-BED3-505054503030},Success and Failure,,3
"@
[System.IO.File]::WriteAllText((Join-Path $auditDir 'audit.csv'), $csv, [System.Text.Encoding]::Unicode)

$gptPath = Join-Path $policyRoot 'GPT.INI'
$version = 1
if (Test-Path -LiteralPath $gptPath) {
    foreach ($line in Get-Content -LiteralPath $gptPath) {
        if ($line -like 'Version=*') {
            $version = [int]($line.Substring(8)) + 2
        }
    }
}
[System.IO.File]::WriteAllText($gptPath, "[General]`r`nVersion=$version`r`n", [System.Text.Encoding]::ASCII)

$ou = $domain.DomainControllersContainer
$inheritance = Get-GPInheritance -Target $ou
$names = @()
if ($null -ne $inheritance.GpoLinks) {
    $names = @($inheritance.GpoLinks | ForEach-Object { $_.DisplayName })
}
if ($names -notcontains $gpoName) {
    New-GPLink -Name $gpoName -Target $ou -LinkEnabled Yes | Out-Null
}

Write-Host ''
Write-Host "GPO '$gpoName' is linked to $ou."
Write-Host 'On a domain controller, run: gpupdate /force'
Write-Host 'The Tier 0 admin is still in Domain Admins and Enterprise Admins.'
