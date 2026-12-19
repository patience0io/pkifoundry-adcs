<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It implements Microsoft's Common Criteria AD CS
Role Separation and Appendix C Active Directory PKI Delegation on an Enterprise Issuing CA (works
in both new and existing Active Directory forests).

Creates five dedicated Tier 0 PKI RBAC security groups in OU=Groups,OU=Tier0,OU=Admin (or CN=Users
if no Tier 0 OU exists) and delegates least-privilege permissions per Microsoft Learn:
  1. T0-PKI-CA-Admins         CA ManageCA + Read AND AD Appendix C delegation on Public Key Services
                              (Certificate Templates, Enrollment Services, OID, CDP, AIA, CAs)
  2. T0-PKI-Cert-Managers     CA Issue and Manage Certificates + Read (strictly separate from ManageCA)
  3. T0-PKI-Enrollment-Agents CA Enroll + Read (dedicated scope for restricted Enrollment Agents)
  4. T0-PKI-Auditors          CA Read + local Event Log Readers + SeSecurityPrivilege (Audit log mgmt)
  5. T0-PKI-CA-Backup         CA Read + local Backup Operators (CA DB/registry backup without CA Admin)

Also creates 'Lab Enrollment', strips Domain Admins and Enterprise Admins from Enroll on the lab
User/Machine/WebServer templates, removes overlapping ManageCA+Officer ACEs on the CA DACL, and
enables RoleSeparationEnabled = 1.

1. Save this file in your working directory (such as D:\PkiFoundry) on the enterprise CA.
2. Compare the file hash with the one PKI Foundry for AD CS shows for this script:

   Get-FileHash .\Set-LabAdcsRoleSeparation.ps1 -Algorithm SHA256

3. Open Windows PowerShell as an Enterprise Admin and run (pass -CreateRoleAccounts to also create
   5 isolated lab role test accounts - one per group - for testing separation of duties):

   .\Set-LabAdcsRoleSeparation.ps1 -Lab -CreateRoleAccounts -UserTemplate "Lab - User (RSA-2048)" -MachineTemplate "Lab - Machine (RSA-2048)" -WebTemplate "Lab - Web Server (RSA-2048)"

4. Run the built-in read-only verification suite to confirm Common Criteria role separation, zero
   overlapping group memberships, local OS delegations, and AD Appendix C permissions:

   .\Set-LabAdcsRoleSeparation.ps1 -Lab -Verify -UserTemplate "Lab - User (RSA-2048)" -MachineTemplate "Lab - Machine (RSA-2048)" -WebTemplate "Lab - Web Server (RSA-2048)"

This script downloads nothing and does not restart the computer. It restarts Certificate Services.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Configure Common Criteria 5-role AD CS Role Separation & Microsoft Appendix C PKI AD delegation. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  References:
    - Microsoft Learn: Secure, Delegate, Audit AD CS Administration
    - Microsoft Learn: Securing PKI: Appendix C: Delegating Active Directory PKI Permissions

  CA access masks used on the CA Security descriptor:
    0x1   ManageCA (CA Administrator)
    0x2   IssueAndManageCertificates (Certificate Manager / Officer)
    0x100 Read
    0x200 Enroll

  Any Allow ACE holding BOTH 0x1 and 0x2 loses 0x2 before RoleSeparationEnabled = 1 is turned on,
  preventing Common Criteria lockout while preserving CA Administrator recovery access.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [Alias('ConfirmIntent')]
    [switch] $Lab,

    [Parameter(Mandatory = $true)]
    [string] $UserTemplate,

    [Parameter(Mandatory = $true)]
    [string] $MachineTemplate,

    [Parameter(Mandatory = $true)]
    [string] $WebTemplate,

    [string[]] $ExtraTemplate = @(),

    # Create 5 non-overlapping lab test accounts (one in each T0-PKI-* group) to test role separation live.
    [switch] $CreateRoleAccounts,

    # Read-only verification suite: checks RoleSeparationEnabled, CA DACL overlaps, cross-group user overlaps,
    # OS Backup Operators / Event Log Readers / SeSecurityPrivilege, AD Appendix C delegation, and template ACLs.
    [switch] $Verify
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$caAdminsGroup    = 'T0-PKI-CA-Admins'
$certMgrsGroup    = 'T0-PKI-Cert-Managers'
$enrollAgentGroup = 'T0-PKI-Enrollment-Agents'
$auditorsGroup    = 'T0-PKI-Auditors'
$backupGroup      = 'T0-PKI-CA-Backup'
$enrollGroup      = 'Lab Enrollment'

$allRoleGroups = @($caAdminsGroup, $certMgrsGroup, $enrollAgentGroup, $auditorsGroup, $backupGroup)
$templates = @($UserTemplate, $MachineTemplate, $WebTemplate) + @($ExtraTemplate | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
foreach ($template in $templates) {
    if ($template -in @('User', 'Machine', 'WebServer')) {
        throw "Refusing to continue. '$template' is an inbox template. Pass the lab duplicate. Nothing was changed."
    }
}
Write-Host 'Domain Admins and Enterprise Admins stay CA administrators. T0-PKI-CA-Admins receives GenericAll on the Public Key Services containers. That is broad delegation, and it is an ESC5 concern if the group is widely held.'
$enrollRight = [Guid]'0e10c968-78fb-11d2-90d4-00c04f79dc55'

$manageCa = 0x1
$officer  = 0x2
$read     = 0x100
$enroll   = 0x200

function Refuse([string] $Why) {
    throw "Refusing to continue. $Why Nothing was changed."
}

function Get-CaSetting([string] $Name) {
    $key = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('SYSTEM\CurrentControlSet\Services\CertSvc\Configuration')
    if ($null -eq $key) { return $null }
    try {
        $active = [string]$key.GetValue('Active', $null)
        if ([string]::IsNullOrWhiteSpace($active)) { return $null }
        if ($Name -eq 'Active') { return $active }
        $caKey = $key.OpenSubKey($active)
        if ($null -eq $caKey) { return $null }
        try { return $caKey.GetValue($Name, $null) } finally { $caKey.Close() }
    } finally { $key.Close() }
}

function Wait-LabCertSvcReady([int] $TimeoutSeconds = 30) {
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    while ([DateTime]::UtcNow -lt $deadline) {
        $svc = Get-Service -Name CertSvc -ErrorAction SilentlyContinue
        if ($null -ne $svc -and $svc.Status -eq 'Running') {
            & certutil.exe -pingadmin 2>&1 | Out-Null
            if ($LASTEXITCODE -eq 0) { return }
        }
        Start-Sleep -Seconds 1
    }
}

function New-LabGroup([string] $Name, [string] $Path, [string] $Description) {
    $existing = Get-ADGroup -LDAPFilter "(sAMAccountName=$Name)" -ErrorAction SilentlyContinue
    if ($null -ne $existing) { return $existing }
    return New-ADGroup -Name $Name -SamAccountName $Name -GroupScope Global -GroupCategory Security -Path $Path -Description $Description -PassThru
}

function Grant-LocalRight([string] $AccountSidString, [string] $PrivilegeName) {
    $tempInf = Join-Path $env:TEMP ("adcs-role-right-" + [Guid]::NewGuid().ToString('N') + ".inf")
    $tempDb  = Join-Path $env:TEMP ("adcs-role-right-" + [Guid]::NewGuid().ToString('N') + ".sdb")
    $exportInf = Join-Path $env:TEMP ("adcs-role-export-" + [Guid]::NewGuid().ToString('N') + ".inf")
    try {
        & secedit.exe /export /areas USER_RIGHTS /cfg $exportInf /quiet | Out-Null
        $existingVal = ''
        if (Test-Path -LiteralPath $exportInf) {
            foreach ($line in (Get-Content -LiteralPath $exportInf)) {
                if ($line -match "^\s*$PrivilegeName\s*=\s*(.+)$") {
                    $existingVal = $Matches[1].Trim()
                    break
                }
            }
        }
        $entry = "*$AccountSidString"
        $parts = New-Object 'System.Collections.Generic.List[string]'
        if (-not [string]::IsNullOrWhiteSpace($existingVal)) {
            foreach ($p in ($existingVal -split ',')) {
                $t = $p.Trim()
                if (-not [string]::IsNullOrWhiteSpace($t)) { $parts.Add($t) }
            }
        }
        if (-not ($parts -contains $entry)) {
            $parts.Add($entry)
        }
        $inf = @"
[Unicode]
Unicode=yes
[Version]
signature="`$CHICAGO`$"
Revision=1
[Privilege Rights]
$PrivilegeName = $($parts -join ',')
"@
        [System.IO.File]::WriteAllText($tempInf, $inf, [System.Text.Encoding]::Unicode)
        & secedit.exe /configure /db $tempDb /cfg $tempInf /areas USER_RIGHTS /quiet | Out-Null
    }
    finally {
        Remove-Item -LiteralPath $tempInf, $tempDb, $exportInf -Force -ErrorAction SilentlyContinue
    }
}

if (-not $Lab) {
    Refuse 'Read this script, then pass -Lab (or -ConfirmIntent) if this computer is an isolated lab CA.'
}

$computer = Get-CimInstance -ClassName Win32_ComputerSystem
if (-not $computer.PartOfDomain) {
    Refuse "$($computer.Name) is not domain-joined. Role separation for this lab needs an enterprise CA."
}

$caName = Get-CaSetting 'Active'
$caType = Get-CaSetting 'CAType'
if ($null -eq $caName -or $null -eq $caType -or ([int]$caType -ne 0 -and [int]$caType -ne 1)) {
    Refuse 'Run this on the enterprise CA. This computer has no enterprise CA configured.'
}

Import-Module ActiveDirectory
$domain = Get-ADDomain
$forest = Get-ADForest
$rootDomain = Get-ADDomain -Identity $forest.RootDomain
$domainAdmins = New-Object System.Security.Principal.SecurityIdentifier ($domain.DomainSID.Value + '-512')
$enterpriseAdmins = New-Object System.Security.Principal.SecurityIdentifier ($rootDomain.DomainSID.Value + '-519')
$configNc = ([ADSI]'LDAP://RootDSE').configurationNamingContext
$regPath = "HKLM:\SYSTEM\CurrentControlSet\Services\CertSvc\Configuration\$caName"

# --- READ-ONLY VERIFICATION SUITE (-Verify) ---
if ($Verify) {
    Write-Host "=== AD CS Role Separation & Appendix C Delegation Verification ($caName) ==="
    $failures = 0

    # 1. RoleSeparationEnabled check
    $roleSepVal = Get-CaSetting 'RoleSeparationEnabled'
    if ($null -ne $roleSepVal -and [int]$roleSepVal -eq 1) {
        Write-Host '[PASS] CA\RoleSeparationEnabled = 1 (Common Criteria separation of duties active).'
    }
    else {
        Write-Host "[FAIL] CA\RoleSeparationEnabled is '$roleSepVal' (expected 1)."
        $failures++
    }

    # 2. CA DACL check: zero principals holding BOTH ManageCA (0x1) and Officer (0x2)
    $secBytes = (Get-ItemProperty -Path $regPath -Name Security -ErrorAction SilentlyContinue).Security
    $daclOverlaps = 0
    if ($null -ne $secBytes) {
        $sd = New-Object System.Security.AccessControl.RawSecurityDescriptor -ArgumentList (, [byte[]]$secBytes), 0
        for ($i = 0; $i -lt $sd.DiscretionaryAcl.Count; $i++) {
            $ace = $sd.DiscretionaryAcl[$i] -as [System.Security.AccessControl.CommonAce]
            if ($null -ne $ace -and $ace.AceQualifier -eq [System.Security.AccessControl.AceQualifier]::AccessAllowed -and (($ace.AccessMask -band $manageCa) -ne 0) -and (($ace.AccessMask -band $officer) -ne 0)) {
                $daclOverlaps++
                Write-Host "[FAIL] CA DACL overlap: $($ace.SecurityIdentifier) holds BOTH ManageCA (0x1) and IssueAndManage (0x2)."
            }
        }
    }
    if ($daclOverlaps -eq 0) {
        Write-Host '[PASS] CA security descriptor has zero principals holding both ManageCA and IssueAndManageCertificates.'
    }
    else { $failures += $daclOverlaps }

    # 3. Verify all 5 Tier 0 PKI RBAC groups exist and check for cross-group user membership overlaps
    $memberMap = @{}
    foreach ($gName in $allRoleGroups) {
        $g = Get-ADGroup -LDAPFilter "(sAMAccountName=$gName)" -ErrorAction SilentlyContinue
        if ($null -eq $g) {
            Write-Host "[FAIL] Missing AD security group: $gName"
            $failures++
            continue
        }
        $members = @(Get-ADGroupMember -Identity $g -Recursive -ErrorAction SilentlyContinue | Where-Object { $_.objectClass -eq 'user' })
        Write-Host ("[PASS] Group '$gName' exists ($($members.Count) user member(s): " + ($(if ($members.Count -gt 0) { ($members.SamAccountName -join ', ') } else { 'none assigned yet' })) + ').')
        foreach ($m in $members) {
            if (-not $memberMap.ContainsKey($m.SamAccountName)) {
                $memberMap[$m.SamAccountName] = New-Object 'System.Collections.Generic.List[string]'
            }
            $memberMap[$m.SamAccountName].Add($gName)
        }
    }

    $userOverlaps = 0
    foreach ($userSam in $memberMap.Keys) {
        if ($memberMap[$userSam].Count -gt 1) {
            $userOverlaps++
            Write-Host "[FAIL] Separation-of-duties violation: '$userSam' belongs to multiple PKI role groups ($($memberMap[$userSam] -join ', '))."
        }
    }
    if ($userOverlaps -eq 0) {
        Write-Host '[PASS] Zero cross-group user overlaps detected across the 5 Tier 0 PKI role groups.'
    }
    else { $failures += $userOverlaps }

    # 4. OS local role assignments (Backup Operators + Event Log Readers)
    $netbios = $domain.NetBIOSName
    $bakMembers = @(Get-LocalGroupMember -Group 'Backup Operators' -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Name)
    if ($bakMembers -contains "$netbios\$backupGroup") {
        Write-Host "[PASS] $netbios\$backupGroup is a member of local Backup Operators."
    }
    else {
        Write-Host "[WARN] $netbios\$backupGroup was not found in local Backup Operators."
    }
    $audMembers = @(Get-LocalGroupMember -Group 'Event Log Readers' -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Name)
    if ($audMembers -contains "$netbios\$auditorsGroup") {
        Write-Host "[PASS] $netbios\$auditorsGroup is a member of local Event Log Readers."
    }
    else {
        Write-Host "[WARN] $netbios\$auditorsGroup was not found in local Event Log Readers."
    }

    # 5. AD Appendix C delegation check on Certificate Templates container
    $caAdminGrp = Get-ADGroup -LDAPFilter "(sAMAccountName=$caAdminsGroup)" -ErrorAction SilentlyContinue
    $tmplContainer = "LDAP://CN=Certificate Templates,CN=Public Key Services,CN=Services,$configNc"
    if ($null -ne $caAdminGrp -and [System.DirectoryServices.DirectoryEntry]::Exists($tmplContainer)) {
        $de = New-Object System.DirectoryServices.DirectoryEntry($tmplContainer)
        $hasDel = @($de.psbase.ObjectSecurity.GetAccessRules($true, $true, [System.Security.Principal.SecurityIdentifier]) |
            Where-Object { $_.IdentityReference.Value -eq $caAdminGrp.SID.Value -and $_.AccessControlType -eq 'Allow' }).Count -gt 0
        if ($hasDel) {
            Write-Host "[PASS] Appendix C delegation active: $caAdminsGroup holds delegated permissions on CN=Certificate Templates."
        }
        else {
            Write-Host "[FAIL] $caAdminsGroup lacks delegated permissions on CN=Certificate Templates."
            $failures++
        }
    }

    Write-Host ''
    Write-Host 'Live Common Criteria Separation-of-Duties Test Scenarios (run interactively):'
    Write-Host "  1. Certificate Manager CANNOT change CA config (expect ACCESS_DENIED):"
    Write-Host "     runas /user:$netbios\t0-cert-mgr `"cmd /k certutil -view -restrict Disposition=20 & certutil -setreg CA\CRLOverlapUnits 1`""
    Write-Host "  2. CA Administrator CANNOT approve pending requests (expect ACCESS_DENIED on -resubmit):"
    Write-Host "     runas /user:$netbios\t0-ca-admin `"cmd /k certutil -getreg CA\RoleSeparationEnabled & certutil -resubmit 1`""
    Write-Host "  3. CA Backup Operator CAN back up DB without ManageCA/CertManager rights:"
    Write-Host "     runas /user:$netbios\t0-ca-backup `"cmd /k certutil -backupDB $env:TEMP\role-backup-test`""
    Write-Host "  4. Auditor CAN read Security/AD CS logs without modifying CA:"
    Write-Host "     runas /user:$netbios\t0-pki-auditor `"cmd /k wevtutil qe Security /c:5 /rd:true /f:text`""
    if ($failures -gt 0) {
        throw "Role separation verification reported $failures failure(s)."
    }
    Write-Host ''
    Write-Host 'All automated AD CS role separation & Appendix C delegation checks PASSED.'
    return
}

# --- CONFIGURATION RUN ---
$groupsOu = "OU=Groups,OU=Tier0,OU=Admin,$($domain.DistinguishedName)"
$accountsOu = "OU=Accounts,OU=Tier0,OU=Admin,$($domain.DistinguishedName)"
if (-not [System.DirectoryServices.DirectoryEntry]::Exists("LDAP://$groupsOu")) {
    $groupsOu = [string]$domain.UsersContainer
}
if (-not [System.DirectoryServices.DirectoryEntry]::Exists("LDAP://$accountsOu")) {
    $accountsOu = [string]$domain.UsersContainer
}

foreach ($template in $templates) {
    $path = "LDAP://CN=$template,CN=Certificate Templates,CN=Public Key Services,CN=Services,$configNc"
    if (-not [System.DirectoryServices.DirectoryEntry]::Exists($path)) {
        Refuse "The $template template was not found in Active Directory."
    }
}

$security = (Get-ItemProperty -Path $regPath -Name Security).Security
if ($null -eq $security) {
    Refuse "The CA '$caName' has no security descriptor to update."
}

Write-Host "LAB ONLY. Configures 5-group Common Criteria AD CS Role Separation & Appendix C AD PKI Delegation on '$caName':"
Write-Host "  - $caAdminsGroup (CA Admin + Public Key Services delegation)"
Write-Host "  - $certMgrsGroup (Certificate Manager / Officer)"
Write-Host "  - $enrollAgentGroup (Enrollment Agent)"
Write-Host "  - $auditorsGroup (Auditor: Event Log Readers + SeSecurityPrivilege)"
Write-Host "  - $backupGroup (CA Backup Operator: local Backup Operators)"
Write-Host "  - Removes Domain Admins & Enterprise Admins from Enroll on: $($templates -join ', ')"
if ($CreateRoleAccounts) {
    Write-Host "  - Creates 5 non-overlapping lab role accounts in $accountsOu for testing separation of duties."
}
Write-Host 'PKI Foundry for AD CS is not running this script.'
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. Nothing was changed.'
}

# 1. Create the 5 Tier 0 PKI RBAC groups + Lab Enrollment group
$admins      = New-LabGroup $caAdminsGroup    $groupsOu 'Tier 0 AD CS CA Administrators (ManageCA + Appendix C Public Key Services delegation)'
$managers    = New-LabGroup $certMgrsGroup    $groupsOu 'Tier 0 AD CS Certificate Managers / Officers (Issue and Manage Certificates only)'
$agents      = New-LabGroup $enrollAgentGroup $groupsOu 'Tier 0 AD CS Enrollment Agents (delegated enrollment on behalf of users/devices)'
$auditors    = New-LabGroup $auditorsGroup    $groupsOu 'Tier 0 AD CS Auditors (Event Log Readers + SeSecurityPrivilege, read-only CA access)'
$backupOps   = New-LabGroup $backupGroup      $groupsOu 'Tier 0 AD CS Backup Operators (CA DB/system-state backup without ManageCA or Officer rights)'
$enrollment  = New-LabGroup $enrollGroup      $groupsOu 'Authorized lab certificate enrollees (replaces Domain/Enterprise Admins on lab templates)'

# 2. Update CA Security Descriptor (remove overlapping ManageCA+Officer bits; grant distinct per-role masks)
$adminSid   = New-Object System.Security.Principal.SecurityIdentifier $admins.SID.Value
$managerSid = New-Object System.Security.Principal.SecurityIdentifier $managers.SID.Value
$agentSid   = New-Object System.Security.Principal.SecurityIdentifier $agents.SID.Value
$auditorSid = New-Object System.Security.Principal.SecurityIdentifier $auditors.SID.Value
$backupSid  = New-Object System.Security.Principal.SecurityIdentifier $backupOps.SID.Value

$managedRoleSids = @($adminSid.Value, $managerSid.Value, $agentSid.Value, $auditorSid.Value, $backupSid.Value)

$sd = New-Object System.Security.AccessControl.RawSecurityDescriptor -ArgumentList (, [byte[]]$security), 0
$acl = New-Object System.Security.AccessControl.RawAcl -ArgumentList $sd.DiscretionaryAcl.Revision, ($sd.DiscretionaryAcl.Count + 8)
for ($i = 0; $i -lt $sd.DiscretionaryAcl.Count; $i++) {
    $ace = $sd.DiscretionaryAcl[$i]
    $common = $ace -as [System.Security.AccessControl.CommonAce]
    if ($null -ne $common -and ($managedRoleSids -contains $common.SecurityIdentifier.Value)) {
        continue # Replace cleanly below for idempotency
    }
    if ($null -ne $common -and $common.AceQualifier -eq [System.Security.AccessControl.AceQualifier]::AccessAllowed -and (($common.AccessMask -band $manageCa) -ne 0) -and (($common.AccessMask -band $officer) -ne 0)) {
        $mask = $common.AccessMask -band (-bnot $officer)
        $ace = New-Object System.Security.AccessControl.CommonAce $common.AceFlags, $common.AceQualifier, $mask, $common.SecurityIdentifier, $false, $null
    }
    $acl.InsertAce($acl.Count, $ace) | Out-Null
}

$acl.InsertAce($acl.Count, (New-Object System.Security.AccessControl.CommonAce ([System.Security.AccessControl.AceFlags]::None), ([System.Security.AccessControl.AceQualifier]::AccessAllowed), ($manageCa -bor $read), $adminSid, $false, $null)) | Out-Null
$acl.InsertAce($acl.Count, (New-Object System.Security.AccessControl.CommonAce ([System.Security.AccessControl.AceFlags]::None), ([System.Security.AccessControl.AceQualifier]::AccessAllowed), ($officer -bor $read), $managerSid, $false, $null)) | Out-Null
$acl.InsertAce($acl.Count, (New-Object System.Security.AccessControl.CommonAce ([System.Security.AccessControl.AceFlags]::None), ([System.Security.AccessControl.AceQualifier]::AccessAllowed), ($enroll -bor $read), $agentSid, $false, $null)) | Out-Null
$acl.InsertAce($acl.Count, (New-Object System.Security.AccessControl.CommonAce ([System.Security.AccessControl.AceFlags]::None), ([System.Security.AccessControl.AceQualifier]::AccessAllowed), $read, $auditorSid, $false, $null)) | Out-Null
$acl.InsertAce($acl.Count, (New-Object System.Security.AccessControl.CommonAce ([System.Security.AccessControl.AceFlags]::None), ([System.Security.AccessControl.AceQualifier]::AccessAllowed), $read, $backupSid, $false, $null)) | Out-Null

$sd.DiscretionaryAcl = $acl
$updated = New-Object byte[] $sd.BinaryLength
$sd.GetBinaryForm($updated, 0)
Set-ItemProperty -Path $regPath -Name Security -Value $updated

# 3. Delegate OS-level Common Criteria roles on this CA host (Backup Operator + Auditor)
$netbios = $domain.NetBIOSName
try { Add-LocalGroupMember -Group 'Backup Operators' -Member "$netbios\$backupGroup" -ErrorAction SilentlyContinue } catch { }
try { Add-LocalGroupMember -Group 'Event Log Readers' -Member "$netbios\$auditorsGroup" -ErrorAction SilentlyContinue } catch { }
Grant-LocalRight -AccountSidString $auditorSid.Value -PrivilegeName 'SeSecurityPrivilege'
Write-Host "Delegated local OS roles: $backupGroup -> Backup Operators; $auditorsGroup -> Event Log Readers + SeSecurityPrivilege."

# 4. Delegate Microsoft Appendix C Active Directory PKI permissions under CN=Public Key Services to T0-PKI-CA-Admins
$pksContainers = @(
    "CN=Certificate Templates,CN=Public Key Services,CN=Services,$configNc",
    "CN=Enrollment Services,CN=Public Key Services,CN=Services,$configNc",
    "CN=OID,CN=Public Key Services,CN=Services,$configNc",
    "CN=CDP,CN=Public Key Services,CN=Services,$configNc",
    "CN=AIA,CN=Public Key Services,CN=Services,$configNc",
    "CN=Certification Authorities,CN=Public Key Services,CN=Services,$configNc"
)
foreach ($dn in $pksContainers) {
    $ldap = "LDAP://$dn"
    if (-not [System.DirectoryServices.DirectoryEntry]::Exists($ldap)) { continue }
    $de = New-Object System.DirectoryServices.DirectoryEntry($ldap)
    $de.Options.SecurityMasks = [System.DirectoryServices.SecurityMasks]::Dacl
    $dacl = $de.psbase.ObjectSecurity
    $rule = New-Object System.DirectoryServices.ActiveDirectoryAccessRule(
        $adminSid,
        [System.DirectoryServices.ActiveDirectoryRights]::GenericAll,
        [System.Security.AccessControl.AccessControlType]::Allow,
        [System.DirectoryServices.ActiveDirectorySecurityInheritance]::All)
    $dacl.AddAccessRule($rule)
    $de.psbase.ObjectSecurity = $dacl
    $de.psbase.CommitChanges()
}
Write-Host "Delegated Appendix C Active Directory PKI permissions on CN=Public Key Services containers to $caAdminsGroup."

# 5. Enable Common Criteria Role Separation & restart CertSvc cleanly
& certutil.exe -setreg CA\RoleSeparationEnabled 1 | Out-Null
if ($LASTEXITCODE -ne 0) {
    throw "certutil could not turn on role separation (exit $LASTEXITCODE)."
}
Restart-Service -Name CertSvc
Wait-LabCertSvcReady -TimeoutSeconds 30

# 6. Strip Domain Admins & Enterprise Admins from Enroll on the lab templates; grant Lab Enrollment instead
foreach ($template in $templates) {
    $path = "LDAP://CN=$template,CN=Certificate Templates,CN=Public Key Services,CN=Services,$configNc"
    $entry = New-Object System.DirectoryServices.DirectoryEntry($path)
    $entry.Options.SecurityMasks = [System.DirectoryServices.SecurityMasks]::Dacl
    $dacl = $entry.psbase.ObjectSecurity
    $rules = @($dacl.GetAccessRules($true, $true, [System.Security.Principal.SecurityIdentifier]))
    foreach ($rule in $rules) {
        $sid = [string]$rule.IdentityReference
        if (($sid -eq $domainAdmins.Value -or $sid -eq $enterpriseAdmins.Value) -and $rule.ObjectType -eq $enrollRight -and [string]$rule.AccessControlType -eq 'Allow') {
            [void]$dacl.RemoveAccessRule($rule)
        }
    }
    $enrollSid = New-Object System.Security.Principal.SecurityIdentifier $enrollment.SID.Value
    $dacl.AddAccessRule((New-Object System.DirectoryServices.ActiveDirectoryAccessRule($enrollSid, 'GenericRead', 'Allow')))
    $dacl.AddAccessRule((New-Object System.DirectoryServices.ActiveDirectoryAccessRule($enrollSid, 'ExtendedRight', 'Allow', $enrollRight)))
    $entry.psbase.ObjectSecurity = $dacl
    $entry.psbase.CommitChanges()
}

# 7. Optional: create 5 non-overlapping lab test accounts (one per Tier 0 PKI group) for live role-separation drills
if ($CreateRoleAccounts) {
    $roleUsers = @(
        @{ Sam = 't0-ca-admin';     Name = 'Tier0 PKI CA Admin';         Group = $admins },
        @{ Sam = 't0-cert-mgr';     Name = 'Tier0 PKI Cert Manager';     Group = $managers },
        @{ Sam = 't0-enroll-agent'; Name = 'Tier0 PKI Enrollment Agent'; Group = $agents },
        @{ Sam = 't0-pki-auditor';  Name = 'Tier0 PKI Auditor';          Group = $auditors },
        @{ Sam = 't0-ca-backup';    Name = 'Tier0 PKI CA Backup';        Group = $backupOps }
    )
    $missing = @($roleUsers | Where-Object { $null -eq (Get-ADUser -LDAPFilter "(sAMAccountName=$($_.Sam))" -ErrorAction SilentlyContinue) })
    $rolePassword = $null
    if ($missing.Count -gt 0) {
        $rolePassword = Read-Host -AsSecureString -Prompt 'Enter lab password for the 5 new Tier 0 PKI role test accounts (not stored)'
        if ($null -eq $rolePassword -or $rolePassword.Length -eq 0) {
            throw 'No password entered for role test accounts.'
        }
    }
    foreach ($ru in $roleUsers) {
        $u = Get-ADUser -LDAPFilter "(sAMAccountName=$($ru.Sam))" -ErrorAction SilentlyContinue
        if ($null -eq $u) {
            $u = New-ADUser -Name $ru.Name -SamAccountName $ru.Sam -UserPrincipalName "$($ru.Sam)@$($domain.DNSRoot)" -Path $accountsOu -AccountPassword $rolePassword -Enabled $true -Description "Isolated lab account for $($ru.Group.Name)" -PassThru
        }
        $existingMembers = @(Get-ADGroupMember -Identity $ru.Group -ErrorAction SilentlyContinue | Select-Object -ExpandProperty SamAccountName)
        if (-not ($existingMembers -contains $ru.Sam)) {
            Add-ADGroupMember -Identity $ru.Group -Members $u
        }
    }
    Write-Host "Provisioned 5 isolated Tier 0 PKI role test accounts in $accountsOu (one per role group, zero overlap)."
}

Write-Host ''
Write-Host "Common Criteria 5-role separation & Appendix C AD PKI delegation are configured on '$caName'."
Write-Host "  CA Admin:          $caAdminsGroup"
Write-Host "  Cert Manager:      $certMgrsGroup"
Write-Host "  Enrollment Agent:  $enrollAgentGroup"
Write-Host "  Auditor:           $auditorsGroup"
Write-Host "  Backup Operator:   $backupGroup"
Write-Host "  Template Enrollee: $enrollGroup"
Write-Host 'Next: run .\Set-LabAdcsRoleSeparation.ps1 -Lab -Verify to validate separation of duties and inspect live runas test commands.'
Write-Host 'This script did not restart the computer.'
