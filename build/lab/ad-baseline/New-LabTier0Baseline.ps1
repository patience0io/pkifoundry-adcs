<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. Run it only when the directory target lists tier0-baseline. It changes Active Directory.

1. Reboot after the forest script, sign in to the new domain, and copy this file and lab-directory.target.json into D:\PkiFoundry on the domain controller.
2. Open an elevated Windows PowerShell session and run:

   New-Item -ItemType Directory -Force -Path D:\PkiFoundry | Out-Null; Set-Location D:\PkiFoundry
   .\New-LabTier0Baseline.ps1 -Lab -TargetPath D:\PkiFoundry\lab-directory.target.json

3. Type CONFIRM when asked. The new account is also added to Domain Admins and Enterprise Admins for this one-DC lab. Then type that account's password at the console. The password is not written into a file.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Create a Tier 0 admin OU and one separate admin account. Lab only. Optional.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  Run it on the new lab domain controller after you reboot and sign in.
  It reads the directory target. It refuses to run unless that file lists the
  tier0-baseline option and names an account other than Administrator.

  It creates OU=Admin, OU=Tier0, and Accounts, Groups, and Servers under Tier 0
  when they are missing. It creates the group Lab Tier 0 Admins and the named
  user. The password is read at the console.

  On this one-DC PKI lab the account is also added to Domain Admins and Enterprise
  Admins so a later enterprise CA can be tested. That is lab standing privilege,
  not a production admin model. Those two groups are found by their well-known
  SIDs (-512 and -519), so the script also works on a localized domain controller.
  The built-in Administrator is not renamed or disabled.
  This script does not create Tier 1, Tier 2, a GPO, a site, or extra users.
  It does not restart the computer.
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
    throw 'Refusing to continue. The target file is not lab.directory-target.v1. No OU was created.'
}

$selected = @($target.options) -contains 'tier0-baseline'
if (-not $selected) {
    throw 'Refusing to continue. The target did not select tier0-baseline. No OU was created.'
}

$admin = [string]$target.tier0AdminSam
if ($admin -notmatch '^[A-Za-z0-9][A-Za-z0-9._-]{0,19}$') {
    throw 'Refusing to continue. The target Tier 0 admin account name must be 1 to 20 letters, digits, dots, hyphens, or underscores. No account was created.'
}
if ($admin -eq 'Administrator') {
    throw 'Refusing to continue. The Tier 0 admin account must be a separate account, not Administrator. No account was created.'
}

$computer = Get-CimInstance -ClassName Win32_ComputerSystem
if (-not $computer.PartOfDomain) {
    throw "Refusing to continue. $($computer.Name) is not in a domain. Reboot after New-LabDirectory.ps1 and sign in to the new forest first. No OU was created."
}

Import-Module ActiveDirectory
$domain = Get-ADDomain
if (-not [string]::Equals([string]$domain.DNSRoot, [string]$target.domainFqdn, [StringComparison]::OrdinalIgnoreCase)) {
    throw "Refusing to continue. This computer is in $($domain.DNSRoot), but the target names $($target.domainFqdn). No OU was created."
}
$root = $domain.DistinguishedName
$forest = Get-ADForest
$rootDomain = Get-ADDomain -Identity $forest.RootDomain
$domainAdmins = Get-ADGroup -Identity ($domain.DomainSID.Value + '-512')
$enterpriseAdmins = Get-ADGroup -Identity ($rootDomain.DomainSID.Value + '-519') -Server $rootDomain.PDCEmulator

function Add-LabOu([string] $Name, [string] $Path) {
    $dn = "OU=$Name,$Path"
    $existing = Get-ADOrganizationalUnit -LDAPFilter "(distinguishedName=$dn)" -SearchBase $Path -SearchScope OneLevel -ErrorAction SilentlyContinue
    if ($null -eq $existing) {
        New-ADOrganizationalUnit -Name $Name -Path $Path -ProtectedFromAccidentalDeletion $true
    }
    return $dn
}

Write-Host "LAB ONLY. This creates OU=Admin\OU=Tier0 and the account '$admin' in $($domain.DNSRoot). It also adds that account to $($domainAdmins.Name) and $($enterpriseAdmins.Name) for this one-DC lab. PKI Foundry for AD CS is not running this script."
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. No OU was created.'
}

$adminOu = Add-LabOu 'Admin' $root
$tier0 = Add-LabOu 'Tier0' $adminOu
$accounts = Add-LabOu 'Accounts' $tier0
$groups = Add-LabOu 'Groups' $tier0
Add-LabOu 'Servers' $tier0 | Out-Null

$tier0Group = Get-ADGroup -LDAPFilter '(sAMAccountName=Lab Tier 0 Admins)' -ErrorAction SilentlyContinue
if ($null -eq $tier0Group) {
    $tier0Group = New-ADGroup -Name 'Lab Tier 0 Admins' -SamAccountName 'Lab Tier 0 Admins' -GroupScope Global -GroupCategory Security -Path $groups -PassThru
}

$user = Get-ADUser -LDAPFilter "(sAMAccountName=$admin)" -ErrorAction SilentlyContinue
if ($null -eq $user) {
    $password = Read-Host -Prompt "Password for $admin" -AsSecureString
    $user = New-ADUser -Name $admin -SamAccountName $admin -UserPrincipalName "$admin@$($domain.DNSRoot)" -Path $accounts -AccountPassword $password -Enabled $true -PassThru
}

$memberOf = @((Get-ADUser -Identity $user.DistinguishedName -Properties MemberOf).MemberOf)
foreach ($group in @($tier0Group, $domainAdmins, $enterpriseAdmins)) {
    if ($memberOf -notcontains $group.DistinguishedName) {
        Add-ADGroupMember -Identity $group -Members $user -Server $(if ($group.DistinguishedName -eq $enterpriseAdmins.DistinguishedName) { $rootDomain.PDCEmulator } else { $domain.PDCEmulator })
    }
}

Write-Host "The Tier 0 baseline is in place for $admin. The built-in Administrator was not changed. This script did not restart the computer."
