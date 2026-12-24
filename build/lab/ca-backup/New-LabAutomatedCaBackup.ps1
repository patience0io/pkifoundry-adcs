<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It configures automated daily CA database and
registry backups using a Group Managed Service Account (gMSA) and Windows Task Scheduler.

IMPORTANT SECURITY DISTINCTION:
  - This task performs unattended daily CA DATABASE + REGISTRY backups (certutil -backupDB + reg export)
    so issued certificate history, revocation tables, and CA configuration are protected continuously.
  - It NEVER stores or scripts the CA private key backup password. Private key archival remains a
    manual, ceremony-controlled operation (Backup-LabCa.ps1 or HSM backup custody).

1. Save this file in your working directory (such as C:\PkiFoundry) on the Domain Controller and Issuing CA.
2. Compare the file hash with the one PKI Foundry for AD CS shows for this script:

   Get-FileHash .\New-LabAutomatedCaBackup.ps1 -Algorithm SHA256

3. On the Domain Controller (DC01), create the KDS root key (if absent) and gMSA scoped to your Issuing CA(s):

   .\New-LabAutomatedCaBackup.ps1 -Lab -SetupGmsa -GmsaName gMSA-PkiBackup -AllowedCaServer LAB-ISSCA01

4. On each online Enterprise Issuing CA, install the gMSA and register the nightly Scheduled Task:

   .\New-LabAutomatedCaBackup.ps1 -Lab -RegisterTask -GmsaName gMSA-PkiBackup -BackupRoot C:\PkiFoundry\Backups\Daily -RetentionDays 14

5. Run an immediate test backup and inspect the output folder:

   Start-ScheduledTask -TaskName 'ADCS-Automated-DB-Backup'

This script downloads nothing and does not restart the computer.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Configure automated daily AD CS database & registry backups using a gMSA and Scheduled Task. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  -SetupGmsa (run on DC01): ensures a KDS Root Key exists and creates/updates a gMSA allowed to
  retrieve passwords only from the specified Issuing CA computer accounts.

  -RegisterTask (run on Issuing CA): writes the unattended worker script (Invoke-CaDbBackup.ps1),
  grants local Backup Operators + Log on as a batch job rights to the gMSA, and registers a daily
  Scheduled Task (ADCS-Automated-DB-Backup) that runs certutil -backupDB, exports the CertSvc
  registry key, and prunes backups older than -RetentionDays.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [Alias('ConfirmIntent')]
    [switch] $Lab,

    [switch] $SetupGmsa,

    [switch] $RegisterTask,

    [ValidateLength(1, 15)]
    [string] $GmsaName = 'gMSA-PkiBackup',

    [string[]] $AllowedCaServer = @(),

    [string] $BackupRoot = '',

    [ValidateRange(1, 365)]
    [int] $RetentionDays = 14,

    [string] $ScheduleTime = '02:15',

    [string] $WorkDir = ''
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

function Refuse([string] $Why) {
    throw "Refusing to continue. $Why Nothing was changed."
}

if (-not $Lab) {
    Refuse 'Read this script, then pass -Lab (or -ConfirmIntent) in an isolated lab.'
}

if (-not $SetupGmsa -and -not $RegisterTask) {
    Refuse 'Pass either -SetupGmsa (on the Domain Controller) or -RegisterTask (on an online Issuing CA).'
}

if ($SetupGmsa -and $RegisterTask) {
    Refuse 'Run -SetupGmsa on the Domain Controller and -RegisterTask on the Issuing CA separately.'
}

$computer = Get-CimInstance -ClassName Win32_ComputerSystem
if (-not $computer.PartOfDomain) {
    Refuse "$($computer.Name) is not joined to an Active Directory domain. Automated gMSA backup tasks require AD."
}

Write-Host "LAB ONLY. Automated AD CS database backup setup on $($computer.Name) ($($computer.Domain))."
Write-Host 'Note: Automates CA DB + registry backups only; CA private key passwords are NEVER stored.'
Write-Host 'PKI Foundry for AD CS is not running this script.'
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. Nothing was changed.'
}

if ($SetupGmsa) {
    Import-Module ActiveDirectory
    Import-Module Kds -ErrorAction SilentlyContinue

    $kdsKeys = @(Get-KdsRootKey -ErrorAction SilentlyContinue)
    if ($kdsKeys.Count -eq 0) {
        # EffectiveTime -10 hours allows immediate gMSA creation in an isolated lab without waiting 10 hours.
        Add-KdsRootKey -EffectiveTime ((Get-Date).AddHours(-10)) | Out-Null
        Write-Host 'Created KDS Root Key (effective immediately for lab gMSA use).'
    }
    else {
        Write-Host "Found existing KDS Root Key(s): $($kdsKeys.Count)."
    }

    $domain = Get-ADDomain
    $dnsHost = "$GmsaName.$($domain.DNSRoot)"
    $principals = New-Object 'System.Collections.Generic.List[string]'
    foreach ($srv in $AllowedCaServer) {
        if ([string]::IsNullOrWhiteSpace($srv)) { continue }
        $short = ($srv.Trim() -split '\.')[0]
        $comp = Get-ADComputer -Identity $short -ErrorAction SilentlyContinue
        if ($null -eq $comp) {
            Refuse "Computer account '$short' was not found in Active Directory. Join the Issuing CA first."
        }
        $principals.Add($comp.DistinguishedName)
    }

    if ($principals.Count -eq 0) {
        Refuse 'Pass at least one Issuing CA computer name via -AllowedCaServer (for example, -AllowedCaServer LAB-ISSCA01).'
    }

    $existing = Get-ADServiceAccount -Filter "Name -eq '$GmsaName'" -ErrorAction SilentlyContinue
    if ($null -eq $existing) {
        New-ADServiceAccount -Name $GmsaName -DNSHostName $dnsHost -PrincipalsAllowedToRetrieveManagedPassword $principals.ToArray() -Description 'AD CS Automated CA Database Backup gMSA' | Out-Null
        Write-Host "Created gMSA '$GmsaName$' scoped to: $($AllowedCaServer -join ', ')."
    }
    else {
        Set-ADServiceAccount -Identity $GmsaName -PrincipalsAllowedToRetrieveManagedPassword $principals.ToArray()
        Write-Host "Updated gMSA '$GmsaName$' allowed principals: $($AllowedCaServer -join ', ')."
    }

    Write-Host "Next: run .\New-LabAutomatedCaBackup.ps1 -Lab -RegisterTask -GmsaName $GmsaName on each allowed Issuing CA."
    return
}

# -RegisterTask on Issuing CA
$caReg = Get-ItemProperty -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Services\CertSvc\Configuration' -Name Active -ErrorAction SilentlyContinue
if ($null -eq $caReg -or [string]::IsNullOrWhiteSpace([string]$caReg.Active)) {
    Refuse 'No Certification Authority (CertSvc) is configured on this computer.'
}

$domainObj = [System.DirectoryServices.ActiveDirectory.Domain]::GetCurrentDomain()
$netbiosDomain = $env:USERDOMAIN
$gmsaSam = "$netbiosDomain\$GmsaName`$"

if (Get-Command Install-ADServiceAccount -ErrorAction SilentlyContinue) {
    Install-ADServiceAccount -Identity $GmsaName
    $ok = Test-ADServiceAccount -Identity $GmsaName
    if (-not $ok) {
        Refuse "Test-ADServiceAccount failed for '$GmsaName'. Confirm this CA is listed in PrincipalsAllowedToRetrieveManagedPassword on DC01 and reboot or refresh Kerberos tickets."
    }
    Write-Host "Installed and verified gMSA '$gmsaSam' on $($computer.Name)."
}
else {
    Write-Warning 'AD PowerShell module (RSAT-AD-PowerShell) is not installed locally; registering task directly under gMSA principal.'
}

# Grant Backup Operators membership so gMSA can run certutil -backupDB without Domain Admin privileges.
try {
    Add-LocalGroupMember -Group 'Backup Operators' -Member $gmsaSam -ErrorAction SilentlyContinue
    Write-Host "Ensured '$gmsaSam' is a member of local Backup Operators."
} catch {
    Write-Warning "Could not add '$gmsaSam' to Backup Operators automatically: $($_.Exception.Message)"
}

$folder = if ([string]::IsNullOrWhiteSpace($WorkDir)) { (Get-Location).ProviderPath } else { $WorkDir.TrimEnd('\') }
New-Item -ItemType Directory -Force -Path $folder | Out-Null
if ([string]::IsNullOrWhiteSpace($BackupRoot)) { $BackupRoot = Join-Path $folder 'Backups\Daily' }
New-Item -ItemType Directory -Force -Path $BackupRoot | Out-Null

# Grant the gMSA Modify permissions on BackupRoot
& icacls.exe $BackupRoot /grant "${gmsaSam}:(OI)(CI)M" /T /C | Out-Null

$workerPath = Join-Path $folder 'Invoke-CaDbBackup.ps1'
$workerScript = @"
#Requires -Version 5.1
# Automated AD CS Database & Registry Backup Worker (Generated by New-LabAutomatedCaBackup.ps1)
# Does NOT touch or store CA private key passwords.
Set-StrictMode -Version 2.0
`$ErrorActionPreference = 'Stop'

`$backupRoot = '$BackupRoot'
`$retentionDays = $RetentionDays
`$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
`$target = Join-Path `$backupRoot `$stamp
New-Item -ItemType Directory -Force -Path `$target | Out-Null

`$logFile = Join-Path `$target 'backup.log'
Start-Transcript -Path `$logFile -Force | Out-Null
try {
    Write-Output "Starting unattended AD CS DB + Registry backup at `$stamp on `$env:COMPUTERNAME"
    `$dbDir = Join-Path `$target 'DB'
    New-Item -ItemType Directory -Force -Path `$dbDir | Out-Null
    & certutil.exe -backupDB `$dbDir
    if (`$LASTEXITCODE -ne 0) {
        throw "certutil -backupDB exited with code `$LASTEXITCODE"
    }

    `$regFile = Join-Path `$target 'CertSvc-Configuration.reg'
    & reg.exe export 'HKLM\SYSTEM\CurrentControlSet\Services\CertSvc\Configuration' `$regFile /y
    if (`$LASTEXITCODE -ne 0) {
        throw "reg export CertSvc failed with code `$LASTEXITCODE"
    }

    `$cutoff = (Get-Date).AddDays(-`$retentionDays)
    Get-ChildItem -LiteralPath `$backupRoot -Directory | Where-Object { `$_.LastWriteTime -lt `$cutoff } | ForEach-Object {
        Write-Output "Pruning expired backup folder: `$(`$_.FullName)"
        Remove-Item -LiteralPath `$_.FullName -Recurse -Force
    }
    Write-Output "Completed unattended CA DB backup to `$target."
}
finally {
    Stop-Transcript | Out-Null
}
"@

[System.IO.File]::WriteAllText($workerPath, $workerScript, [System.Text.Encoding]::UTF8)
Write-Host "Wrote unattended backup worker script: $workerPath"

$taskName = 'ADCS-Automated-DB-Backup'
$action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File `"$workerPath`""
$trigger = New-ScheduledTaskTrigger -Daily -At $ScheduleTime
$principal = New-ScheduledTaskPrincipal -UserId $gmsaSam -LogonType Password -RunLevel Highest
$settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Hours 2)

Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Description 'Nightly AD CS CA database and registry backup under gMSA (no private key passwords stored).' -Force | Out-Null

Write-Host ''
Write-Host "Registered Scheduled Task '$taskName' running daily at $ScheduleTime under $gmsaSam."
Write-Host "Backup destination: $BackupRoot (retention: $RetentionDays days)."
Write-Host "Test now with: Start-ScheduledTask -TaskName '$taskName'"
Write-Host 'Reminder: Keep CA private key backups under separate manual key ceremony / HSM custody.'
Write-Host 'This script did not restart the computer.'
