<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It creates three Group Policies in the lab domain.
The settings are written here. They are cited from the Windows Server 2025 Security Baseline v2602
in the Microsoft Security Compliance Toolkit 1.0. This script does not import those GPO backups
and it does not download the toolkit.

1. Save this file in C:\PkiFoundry on a domain controller.
2. Compare the file hash with the one PKI Foundry for AD CS shows for this script:

   Get-FileHash C:\PkiFoundry\New-LabSecurityBaseline.ps1 -Algorithm SHA256

3. Open Windows PowerShell as an administrator, in the domain, and run:

   Set-Location C:\PkiFoundry
   .\New-LabSecurityBaseline.ps1 -Lab -ServerVersion 2025

4. On a domain controller, run gpupdate /force. This script does not restart the computer.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Add the lab's three MSCT Group Policies. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  MSCT - Domain Security, linked to the domain. From the Windows Server 2025 Security Baseline
  v2602 Domain Security policy: password history 24, minimum length 14, complexity on, reversible
  encryption off, lockout after 3 attempts for 15 minutes. On Windows Server 2025 the administrator
  account can also be locked out. That setting does not exist on Windows Server 2022, so -ServerVersion
  2022 skips it.

  MSCT - Domain Controller, linked to the Domain Controllers OU, and MSCT - Member Server, linked
  to the domain. Both require SMB signing on the server and the client, which is the 2025
  "Digitally sign communications (always)" setting. LDAP client signing is negotiate. The domain
  controller policy also requires LDAP server signing.

  Both also require NTLMv2. LmCompatibilityLevel 5 sends NTLMv2 only, which refuses LM and NTLMv1.
  NTLMv2 session security and 128-bit encryption are required. Incoming and outgoing NTLM are
  audited. Restrict NTLM is not set to deny, so NTLMv2 still works.

  Both set the eight Attack Surface Reduction rules from the v2602 Defender Antivirus policy to
  Block. The rest of that policy stays out, including cloud high blocking. Credential Guard,
  virtualization-based security, and Internet Explorer stay out.

  Both write the v2602 advanced audit list for that role. Where AD - Tier 0 Domain Controllers
  already audits a category as success and failure, this script does too, so the Tier 0 policy
  is not weakened. Process creation includes the command line.

  On Windows Server 2025, sudo is disabled, and the SMB settings that exist only in the 2025
  baseline are applied. -ServerVersion 2022 skips those and says so. The firewall posture is not
  in these policies. The network-ports script writes it, together with the lab's port exceptions.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [switch] $Lab,

    [Parameter(Mandatory = $true)]
    [ValidateSet('2022', '2025')]
    [string] $ServerVersion
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$domainPolicy = 'MSCT - Domain Security'
$dcPolicy = 'MSCT - Domain Controller'
$memberPolicy = 'MSCT - Member Server'

function Refuse([string] $Why) {
    throw "Refusing to continue. $Why Nothing was changed."
}

if (-not $Lab) {
    Refuse 'Read this script, then pass -Lab if this computer is an isolated lab domain controller.'
}

$computer = Get-CimInstance -ClassName Win32_ComputerSystem
if (-not $computer.PartOfDomain) {
    Refuse "$($computer.Name) is not domain-joined."
}

Import-Module ActiveDirectory
Import-Module GroupPolicy
$domain = Get-ADDomain

Write-Host "LAB ONLY. This creates or updates three Group Policies in $($domain.DNSRoot)."
Write-Host 'They cite the Windows Server 2025 Security Baseline v2602. This script does not import it.'
Write-Host 'PKI Foundry for AD CS is not running this script.'
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. Nothing was changed.'
}

function Ensure-Gpo([string] $Name, [string] $Comment) {
    $gpo = Get-GPO -Name $Name -ErrorAction SilentlyContinue
    if ($null -eq $gpo) {
        $gpo = New-GPO -Name $Name -Comment $Comment
    }
    return $gpo
}

function Link-Gpo([string] $Name, [string] $Target) {
    $inheritance = Get-GPInheritance -Target $Target
    $names = @()
    if ($null -ne $inheritance.GpoLinks) {
        $names = @($inheritance.GpoLinks | ForEach-Object { $_.DisplayName })
    }
    if ($names -notcontains $Name) {
        New-GPLink -Name $Name -Target $Target -LinkEnabled Yes | Out-Null
    }
}

function Set-SecurityValue([string] $Name, [string] $Key, [string] $ValueName, [int] $Value) {
    Set-GPRegistryValue -Name $Name -Key $Key -ValueName $ValueName -Type DWord -Value $Value | Out-Null
}

function Write-AccountPolicy([string] $Name, [bool] $LockAdministrator) {
    $gpo = Get-GPO -Name $Name
    $guid = $gpo.Id.ToString('B').ToUpperInvariant()
    $policyRoot = "\\$($domain.DNSRoot)\SYSVOL\$($domain.DNSRoot)\Policies\$guid"
    $secEdit = Join-Path $policyRoot 'Machine\Microsoft\Windows NT\SecEdit'
    New-Item -ItemType Directory -Force -Path $secEdit | Out-Null
    $lock = ''
    if ($LockAdministrator) {
        $lock = "AllowAdministratorLockout = 1`r`n"
    }
    $inf = @"
[Unicode]
Unicode=yes
[Version]
signature="`$CHICAGO`$"
Revision=1
[System Access]
PasswordHistorySize = 24
MinimumPasswordLength = 14
PasswordComplexity = 1
ClearTextPassword = 0
LockoutBadCount = 3
LockoutDuration = 15
ResetLockoutCount = 15
$lock
"@
    [System.IO.File]::WriteAllText((Join-Path $secEdit 'GptTmpl.inf'), $inf.TrimEnd(), [System.Text.Encoding]::Unicode)
    $gptPath = Join-Path $policyRoot 'GPT.INI'
    $version = 1
    if (Test-Path -LiteralPath $gptPath) {
        foreach ($line in Get-Content -LiteralPath $gptPath) {
            if ($line -like 'Version=*') { $version = [int]($line.Substring(8)) + 2 }
        }
    }
    [System.IO.File]::WriteAllText($gptPath, "[General]`r`nVersion=$version`r`n", [System.Text.Encoding]::ASCII)
    $entry = [ADSI]("LDAP://CN=$guid,CN=Policies,CN=System," + $domain.DistinguishedName)
    $entry.Properties['gPCMachineExtensionNames'].Value = '[{827D319E-6EAC-11D2-A4EA-00C04F79F83A}{803E14A0-B4FB-11D0-A0D0-00A0C90F574B}]'
    $entry.CommitChanges()
}

Ensure-Gpo $domainPolicy 'Lab only. Cited from the Windows Server 2025 Security Baseline v2602 Domain Security policy. Not an imported backup.' | Out-Null
Write-AccountPolicy $domainPolicy ($ServerVersion -eq '2025')
Link-Gpo $domainPolicy $domain.DistinguishedName

function Set-NtlmV2([string] $Name) {
    # Level 5 is "Send NTLMv2 response only. Refuse LM and NTLM". NTLMv2 itself keeps working.
    # 537395200 requires NTLMv2 session security and 128-bit encryption.
    # AuditReceivingNTLMTraffic 2 audits all incoming NTLM. RestrictSendingNTLMTraffic 1 audits
    # outgoing NTLM. Neither value denies NTLM.
    Set-SecurityValue $Name 'HKLM\SYSTEM\CurrentControlSet\Control\Lsa' 'LmCompatibilityLevel' 5
    Set-SecurityValue $Name 'HKLM\SYSTEM\CurrentControlSet\Control\Lsa\MSV1_0' 'NTLMMinClientSec' 537395200
    Set-SecurityValue $Name 'HKLM\SYSTEM\CurrentControlSet\Control\Lsa\MSV1_0' 'NTLMMinServerSec' 537395200
    Set-SecurityValue $Name 'HKLM\SYSTEM\CurrentControlSet\Control\Lsa\MSV1_0' 'AuditReceivingNTLMTraffic' 2
    Set-SecurityValue $Name 'HKLM\SYSTEM\CurrentControlSet\Control\Lsa\MSV1_0' 'RestrictSendingNTLMTraffic' 1
}

function Set-AsrRules([string] $Name) {
    # The eight rules in the v2602 Defender Antivirus policy. 1 is Block.
    $rules = 'HKLM\SOFTWARE\Policies\Microsoft\Windows Defender\Windows Defender Exploit Guard\ASR\Rules'
    Set-GPRegistryValue -Name $Name -Key 'HKLM\SOFTWARE\Policies\Microsoft\Windows Defender\Windows Defender Exploit Guard\ASR' -ValueName 'ExploitGuard_ASR_Rules' -Type DWord -Value 1 | Out-Null
    foreach ($id in @(
            '5beb7efe-fd9a-4556-801d-275e5ffc04cc',
            'd3e037e1-3eb8-44c8-a917-57927947596d',
            '9e6c4e1f-7d60-472f-ba1a-a39ef669e4b2',
            'b2b3f03d-6a65-4f7b-a9c7-1c7ef74a9ba4',
            'c1db55ab-c21a-4637-bb3f-a12568109d35',
            'e6db77e5-3df2-4cf1-b95a-636979351e5b',
            '56a863a9-875e-4185-98a7-b882c64b5ce5',
            'a8f5898e-1dc8-49a9-9878-85004b8a61e6'
        )) {
        Set-GPRegistryValue -Name $Name -Key $rules -ValueName $id -Type String -Value '1' | Out-Null
    }
}

function Set-SharedBaseline([string] $Name) {
    Set-SecurityValue $Name 'HKLM\SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters' 'RequireSecuritySignature' 1
    Set-SecurityValue $Name 'HKLM\SYSTEM\CurrentControlSet\Services\LanmanWorkstation\Parameters' 'RequireSecuritySignature' 1
    Set-SecurityValue $Name 'HKLM\SYSTEM\CurrentControlSet\Services\LDAP' 'LDAPClientIntegrity' 1
    Set-SecurityValue $Name 'HKLM\SYSTEM\CurrentControlSet\Control\Lsa' 'SCENoApplyLegacyAuditPolicy' 1
    Set-SecurityValue $Name 'HKLM\SOFTWARE\Policies\Microsoft\Windows\LanmanServer' 'AuditClientDoesNotSupportSigning' 1
    Set-SecurityValue $Name 'HKLM\SOFTWARE\Policies\Microsoft\Windows\LanmanServer' 'MinSmb2Dialect' 768
    Set-SecurityValue $Name 'HKLM\SOFTWARE\Policies\Microsoft\Windows\LanmanWorkstation' 'AllowInsecureGuestAuth' 0
    Set-SecurityValue $Name 'HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System\Audit' 'ProcessCreationIncludeCmdLine_Enabled' 1
    Set-NtlmV2 $Name
    Set-AsrRules $Name
    if ($ServerVersion -eq '2025') {
        # These registry values exist in the 2025 baseline and are not in the 2022 baseline.
        # Sudo Enabled 0 is the policy's "Maximum allowed sudo mode" of Disabled.
        Set-SecurityValue $Name 'HKLM\SOFTWARE\Policies\Microsoft\Windows\LanmanServer' 'AuditClientDoesNotSupportEncryption' 1
        Set-SecurityValue $Name 'HKLM\SOFTWARE\Policies\Microsoft\Windows\LanmanServer' 'AuditInsecureGuestLogon' 1
        Set-SecurityValue $Name 'HKLM\SOFTWARE\Policies\Microsoft\Windows\LanmanServer' 'EnableAuthRateLimiter' 1
        Set-SecurityValue $Name 'HKLM\SOFTWARE\Policies\Microsoft\Windows\LanmanServer' 'InvalidAuthenticationDelayTimeInMs' 2000
        Set-SecurityValue $Name 'HKLM\SOFTWARE\Policies\Microsoft\Windows\Bowser' 'EnableMailslots' 0
        Set-SecurityValue $Name 'HKLM\SOFTWARE\Policies\Microsoft\Windows\LanmanWorkstation' 'AuditServerDoesNotSupportEncryption' 1
        Set-SecurityValue $Name 'HKLM\SOFTWARE\Policies\Microsoft\Windows\LanmanWorkstation' 'AuditServerDoesNotSupportSigning' 1
        Set-SecurityValue $Name 'HKLM\SOFTWARE\Policies\Microsoft\Windows\LanmanWorkstation' 'AuditInsecureGuestLogon' 1
        Set-SecurityValue $Name 'HKLM\SOFTWARE\Policies\Microsoft\Windows\LanmanWorkstation' 'MinSmb2Dialect' 768
        Set-SecurityValue $Name 'HKLM\SOFTWARE\Policies\Microsoft\Windows\NetworkProvider' 'EnableMailslots' 0
        Set-SecurityValue $Name 'HKLM\SOFTWARE\Policies\Microsoft\Windows\Sudo' 'Enabled' 0
    }
}

function Write-AuditCsv([string] $Name, [string] $Body) {
    $gpo = Get-GPO -Name $Name
    $guid = $gpo.Id.ToString('B').ToUpperInvariant()
    $policyRoot = "\\$($domain.DNSRoot)\SYSVOL\$($domain.DNSRoot)\Policies\$guid"
    $auditDir = Join-Path $policyRoot 'Machine\microsoft\windows nt\Audit'
    New-Item -ItemType Directory -Force -Path $auditDir | Out-Null
    $csv = "Machine Name,Policy Target,Subcategory,Subcategory GUID,Inclusion Setting,Exclusion Setting,Setting Value`r`n" + $Body.Trim() + "`r`n"
    [System.IO.File]::WriteAllText((Join-Path $auditDir 'audit.csv'), $csv, [System.Text.Encoding]::Unicode)
    $gptPath = Join-Path $policyRoot 'GPT.INI'
    $version = 1
    if (Test-Path -LiteralPath $gptPath) {
        foreach ($line in Get-Content -LiteralPath $gptPath) {
            if ($line -like 'Version=*') { $version = [int]($line.Substring(8)) + 2 }
        }
    }
    [System.IO.File]::WriteAllText($gptPath, "[General]`r`nVersion=$version`r`n", [System.Text.Encoding]::ASCII)
    $entry = [ADSI]("LDAP://CN=$guid,CN=Policies,CN=System," + $domain.DistinguishedName)
    $current = ''
    if ($entry.Properties['gPCMachineExtensionNames'].Count -gt 0) {
        $current = [string]$entry.Properties['gPCMachineExtensionNames'].Value
    }
    $extension = '[{F3CCC681-B74C-4060-9F26-CD84525DCA2A}{0F3F3735-573D-9804-99E4-AB2A69BA5FD4}{803E14A0-B4FB-11D0-A0D0-00A0C90F574B}]'
    if ($current.IndexOf('F3CCC681-B74C-4060-9F26-CD84525DCA2A', [StringComparison]::OrdinalIgnoreCase) -lt 0) {
        $entry.Properties['gPCMachineExtensionNames'].Value = $current + $extension
        $entry.CommitChanges()
    }
}

# Computer Account Management, Security Group Management, Directory Service Access, and Directory
# Service Changes are success and failure here. The v2602 list is weaker on those four, and the
# AD - Tier 0 Domain Controllers policy already audits them as success and failure.
$dcAudit = @'
,System,Credential Validation,{0CCE923F-69AE-11D9-BED3-505054503030},Success and Failure,,3
,System,Kerberos Authentication Service,{0CCE9242-69AE-11D9-BED3-505054503030},Success and Failure,,3
,System,Kerberos Service Ticket Operations,{0CCE9240-69AE-11D9-BED3-505054503030},Failure,,2
,System,Computer Account Management,{0CCE9236-69AE-11D9-BED3-505054503030},Success and Failure,,3
,System,Other Account Management Events,{0CCE923A-69AE-11D9-BED3-505054503030},Success,,1
,System,Security Group Management,{0CCE9237-69AE-11D9-BED3-505054503030},Success and Failure,,3
,System,User Account Management,{0CCE9235-69AE-11D9-BED3-505054503030},Success and Failure,,3
,System,PNP Activity,{0CCE9248-69AE-11D9-BED3-505054503030},Success,,1
,System,Process Creation,{0CCE922B-69AE-11D9-BED3-505054503030},Success,,1
,System,Directory Service Access,{0CCE923B-69AE-11D9-BED3-505054503030},Success and Failure,,3
,System,Directory Service Changes,{0CCE923C-69AE-11D9-BED3-505054503030},Success and Failure,,3
,System,Account Lockout,{0CCE9217-69AE-11D9-BED3-505054503030},Failure,,2
,System,Group Membership,{0CCE9249-69AE-11D9-BED3-505054503030},Success,,1
,System,Logon,{0CCE9215-69AE-11D9-BED3-505054503030},Success and Failure,,3
,System,Other Logon/Logoff Events,{0CCE921C-69AE-11D9-BED3-505054503030},Success and Failure,,3
,System,Special Logon,{0CCE921B-69AE-11D9-BED3-505054503030},Success,,1
,System,Detailed File Share,{0CCE9244-69AE-11D9-BED3-505054503030},Failure,,2
,System,File Share,{0CCE9224-69AE-11D9-BED3-505054503030},Success and Failure,,3
,System,Other Object Access Events,{0CCE9227-69AE-11D9-BED3-505054503030},Success and Failure,,3
,System,Removable Storage,{0CCE9245-69AE-11D9-BED3-505054503030},Success and Failure,,3
,System,Audit Policy Change,{0CCE922F-69AE-11D9-BED3-505054503030},Success and Failure,,3
,System,Authentication Policy Change,{0CCE9230-69AE-11D9-BED3-505054503030},Success,,1
,System,Authorization Policy Change,{0CCE9231-69AE-11D9-BED3-505054503030},Success,,1
,System,MPSSVC Rule-Level Policy Change,{0CCE9232-69AE-11D9-BED3-505054503030},Success and Failure,,3
,System,Other Policy Change Events,{0CCE9234-69AE-11D9-BED3-505054503030},Failure,,2
,System,Sensitive Privilege Use,{0CCE9228-69AE-11D9-BED3-505054503030},Success and Failure,,3
,System,Other System Events,{0CCE9214-69AE-11D9-BED3-505054503030},Success and Failure,,3
,System,Security State Change,{0CCE9210-69AE-11D9-BED3-505054503030},Success,,1
,System,Security System Extension,{0CCE9211-69AE-11D9-BED3-505054503030},Success,,1
,System,System Integrity,{0CCE9212-69AE-11D9-BED3-505054503030},Success and Failure,,3
'@

$memberAudit = @'
,System,Credential Validation,{0CCE923F-69AE-11D9-BED3-505054503030},Success and Failure,,3
,System,Security Group Management,{0CCE9237-69AE-11D9-BED3-505054503030},Success,,1
,System,User Account Management,{0CCE9235-69AE-11D9-BED3-505054503030},Success and Failure,,3
,System,PNP Activity,{0CCE9248-69AE-11D9-BED3-505054503030},Success,,1
,System,Process Creation,{0CCE922B-69AE-11D9-BED3-505054503030},Success,,1
,System,Account Lockout,{0CCE9217-69AE-11D9-BED3-505054503030},Failure,,2
,System,Group Membership,{0CCE9249-69AE-11D9-BED3-505054503030},Success,,1
,System,Logon,{0CCE9215-69AE-11D9-BED3-505054503030},Success and Failure,,3
,System,Other Logon/Logoff Events,{0CCE921C-69AE-11D9-BED3-505054503030},Success and Failure,,3
,System,Special Logon,{0CCE921B-69AE-11D9-BED3-505054503030},Success,,1
,System,Detailed File Share,{0CCE9244-69AE-11D9-BED3-505054503030},Failure,,2
,System,File Share,{0CCE9224-69AE-11D9-BED3-505054503030},Success and Failure,,3
,System,Other Object Access Events,{0CCE9227-69AE-11D9-BED3-505054503030},Success and Failure,,3
,System,Removable Storage,{0CCE9245-69AE-11D9-BED3-505054503030},Success and Failure,,3
,System,Audit Policy Change,{0CCE922F-69AE-11D9-BED3-505054503030},Success and Failure,,3
,System,Authentication Policy Change,{0CCE9230-69AE-11D9-BED3-505054503030},Success,,1
,System,Authorization Policy Change,{0CCE9231-69AE-11D9-BED3-505054503030},Success,,1
,System,MPSSVC Rule-Level Policy Change,{0CCE9232-69AE-11D9-BED3-505054503030},Success and Failure,,3
,System,Other Policy Change Events,{0CCE9234-69AE-11D9-BED3-505054503030},Failure,,2
,System,Sensitive Privilege Use,{0CCE9228-69AE-11D9-BED3-505054503030},Success and Failure,,3
,System,Other System Events,{0CCE9214-69AE-11D9-BED3-505054503030},Success and Failure,,3
,System,Security State Change,{0CCE9210-69AE-11D9-BED3-505054503030},Success,,1
,System,Security System Extension,{0CCE9211-69AE-11D9-BED3-505054503030},Success,,1
,System,System Integrity,{0CCE9212-69AE-11D9-BED3-505054503030},Success and Failure,,3
'@

Ensure-Gpo $dcPolicy 'Lab only. Cited from the Windows Server 2025 Security Baseline v2602 Domain Controller policy. Not an imported backup.' | Out-Null
Set-SharedBaseline $dcPolicy
Set-SecurityValue $dcPolicy 'HKLM\SYSTEM\CurrentControlSet\Services\NTDS' 'LDAPServerIntegrity' 2
Write-AuditCsv $dcPolicy $dcAudit
Link-Gpo $dcPolicy $domain.DomainControllersContainer

Ensure-Gpo $memberPolicy 'Lab only. Cited from the Windows Server 2025 Security Baseline v2602 Member Server policy. Not an imported backup.' | Out-Null
Set-SharedBaseline $memberPolicy
Write-AuditCsv $memberPolicy $memberAudit
Link-Gpo $memberPolicy $domain.DistinguishedName

Write-Host ''
Write-Host "GPOs '$domainPolicy', '$dcPolicy', and '$memberPolicy' are in $($domain.DNSRoot)."
if ($ServerVersion -eq '2025') {
    Write-Host 'On Windows Server 2025 the administrator account locks out after 3 bad passwords, sudo is disabled, and the 2025 SMB audit settings are on.'
} else {
    Write-Host 'Windows Server 2022 has no administrator lockout setting, no sudo policy, and no 2025 SMB audit settings, so those were skipped.'
}
Write-Host 'NTLMv2 is required. LM and NTLMv1 are refused. NTLMv2 is still allowed.'
Write-Host 'Run gpupdate /force. This script did not restart the computer.'
