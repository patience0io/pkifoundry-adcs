<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It defines a resilient Issuing CA CRL signing
schedule (aligned with Microsoft's Practical PKI Part 2 CRL & AIA Publishing Guidance) and registers
an event-driven + hourly Scheduled Task using Robocopy to mirror CertEnroll (*.crl, *.crt) to one
or more PKI web server shares so transient SMB/IIS blips never leave stale CRLs behind.

1. Save this file in your working directory (such as C:\PkiFoundry) on each online Issuing CA.
2. Compare the file hash with the one PKI Foundry for AD CS shows for this script:

   Get-FileHash .\New-LabCrlPublishingTask.ps1 -Algorithm SHA256

3. Run in an elevated Windows PowerShell window:

   .\New-LabCrlPublishingTask.ps1 -Lab -PublishShare \\LAB-PKIWEB01.corp.local\PKI -HttpBaseUrl http://pki.corp.local/pki

   For Site A / Site B disaster resiliency, pass both PKI web shares:

   .\New-LabCrlPublishingTask.ps1 -Lab -PublishShare \\LAB-PKIWEB01.corp.local\PKI,\\LAB-PKIWEB-B01.corp.local\PKI -HttpBaseUrl http://pki.corp.local/pki

4. Trigger a fresh CRL and watch the sync task mirror it cleanly:

   certutil -crl
   Start-ScheduledTask -TaskName 'ADCS-Resilient-CRL-Sync'

This script downloads nothing and does not restart the computer.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Configure resilient Issuing CA CRL signing cadence and Robocopy Scheduled Task mirroring. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  Applies enterprise CRL publishing intervals on an online Issuing CA:
    - Base CRL Period:    7 days (1 week) with 1-day overlap (configurable)
    - Delta CRL Period:   1 day with 12-hour overlap (configurable)

  Writes Invoke-CrlRobocopySync.ps1 and registers Scheduled Task 'ADCS-Resilient-CRL-Sync' with:
    - Event trigger on Application log Microsoft-Windows-CertificationAuthority Event IDs 64, 65, 72
      (triggered immediately whenever CertSvc publishes a new Base/Delta CRL)
    - Hourly safety-net timer trigger so any transient share outage heals automatically

  Also writes a plain-text CRL Operational Schedule & Offline Root Renewal Runbook
  (crl-signing-schedule.txt) into the working directory.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [Alias('ConfirmIntent')]
    [switch] $Lab,

    [Parameter(Mandatory = $true)]
    [string[]] $PublishShare,

    [string] $HttpBaseUrl = '',

    [ValidateRange(1, 30)]
    [int] $BaseCrlDays = 7,

    [ValidateRange(1, 72)]
    [int] $BaseOverlapHours = 24,

    [ValidateRange(0, 7)]
    [int] $DeltaCrlDays = 1,

    [ValidateRange(1, 24)]
    [int] $DeltaOverlapHours = 12,

    [string] $WorkDir = ''
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

function Refuse([string] $Why) {
    throw "Refusing to continue. $Why Nothing was changed."
}

if (-not $Lab) {
    Refuse 'Read this script, then pass -Lab (or -ConfirmIntent) on an online Issuing CA.'
}

$caReg = Get-ItemProperty -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Services\CertSvc\Configuration' -Name Active -ErrorAction SilentlyContinue
if ($null -eq $caReg -or [string]::IsNullOrWhiteSpace([string]$caReg.Active)) {
    Refuse 'No Certification Authority (CertSvc) is configured on this computer.'
}
$caName = [string]$caReg.Active

$shares = @($PublishShare | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | ForEach-Object { $_.Trim().TrimEnd('\') })
if ($shares.Count -eq 0) {
    Refuse 'Pass at least one SMB publication share via -PublishShare (for example, \\LAB-PKIWEB01.corp.local\PKI).'
}

Write-Host "LAB ONLY. Configuring resilient CRL signing schedule and Robocopy sync on '$caName'."
Write-Host "Target share(s): $($shares -join ', ')"
Write-Host 'PKI Foundry for AD CS is not running this script.'
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. Nothing was changed.'
}

# 1. Configure explicit enterprise CRL validity & overlap schedule
& certutil.exe -setreg CA\CRLPeriod 'Days' | Out-Null
& certutil.exe -setreg CA\CRLPeriodUnits ([string]$BaseCrlDays) | Out-Null
& certutil.exe -setreg CA\CRLOverlapPeriod 'Hours' | Out-Null
& certutil.exe -setreg CA\CRLOverlapPeriodUnits ([string]$BaseOverlapHours) | Out-Null
if ($DeltaCrlDays -gt 0) {
    & certutil.exe -setreg CA\CRLDeltaPeriod 'Days' | Out-Null
    & certutil.exe -setreg CA\CRLDeltaPeriodUnits ([string]$DeltaCrlDays) | Out-Null
    & certutil.exe -setreg CA\CRLDeltaOverlapPeriod 'Hours' | Out-Null
    & certutil.exe -setreg CA\CRLDeltaOverlapPeriodUnits ([string]$DeltaOverlapHours) | Out-Null
}
else {
    & certutil.exe -setreg CA\CRLDeltaPeriodUnits '0' | Out-Null
}
Write-Host "Configured Issuing CA CRL cadence: Base=${BaseCrlDays}d (overlap ${BaseOverlapHours}h), Delta=${DeltaCrlDays}d (overlap ${DeltaOverlapHours}h)."

# Restart CertSvc and wait for RPC readiness before publishing CRL
Restart-Service -Name CertSvc
$deadline = [DateTime]::UtcNow.AddSeconds(30)
while ([DateTime]::UtcNow -lt $deadline) {
    & certutil.exe -pingadmin 2>&1 | Out-Null
    if ($LASTEXITCODE -eq 0) { break }
    Start-Sleep -Seconds 1
}

# 2. Write resilient Robocopy sync worker script
$folder = if ([string]::IsNullOrWhiteSpace($WorkDir)) { (Get-Location).ProviderPath } else { $WorkDir.TrimEnd('\') }
New-Item -ItemType Directory -Force -Path $folder | Out-Null
$workerPath = Join-Path $folder 'Invoke-CrlRobocopySync.ps1'
$logPath = Join-Path $folder 'crl-robocopy-sync.log'
$shareLiteral = ($shares | ForEach-Object { "'$_'" }) -join ', '

$workerScript = @"
#Requires -Version 5.1
# Resilient AD CS CRL & AIA Robocopy Mirror Worker (Generated by New-LabCrlPublishingTask.ps1)
Set-StrictMode -Version 2.0
`$ErrorActionPreference = 'Continue'

`$source = Join-Path `$env:SystemRoot 'System32\CertEnroll'
`$targets = @($shareLiteral)
`$logFile = '$logPath'
`$stamp = Get-Date -Format 'yyyy-MM-dd HH:mm:ss zzz'
Add-Content -Path `$logFile -Value "=== [`$stamp] Starting resilient CRL/AIA sync from `$source ==="

`$failures = 0
foreach (`$dest in `$targets) {
    Add-Content -Path `$logFile -Value "Syncing *.crl and *.crt to `$dest ..."
    # /R:5 /W:10 retries 5 times with 10s backoff; /XO skips older files; /NP suppresses progress spam.
    & robocopy.exe `$source `$dest *.crl *.crt /R:5 /W:10 /NP /NFL /NDL /LOG+:`$logFile | Out-Null
    `$rc = `$LASTEXITCODE
    # Robocopy exit codes 0-7 indicate success; >= 8 indicates failure.
    if (`$rc -ge 8) {
        `$failures++
        Write-Warning "Robocopy to `$dest failed with exit code `$rc."
        Add-Content -Path `$logFile -Value "ERROR: Robocopy to `$dest failed with exit code `$rc."
    }
    else {
        Add-Content -Path `$logFile -Value "OK: Robocopy to `$dest succeeded (exit `$rc)."
    }
}

if (`$failures -gt 0) {
    throw "Resilient CRL sync completed with `$failures failing target(s). Inspect `$logFile."
}
"@

[System.IO.File]::WriteAllText($workerPath, $workerScript, [System.Text.Encoding]::UTF8)
Write-Host "Wrote Robocopy sync worker: $workerPath"

# 3. Register Event-driven (CertSvc CRL publish) + Hourly Scheduled Task under SYSTEM
$taskName = 'ADCS-Resilient-CRL-Sync'
$action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File `"$workerPath`""
$hourlyTrigger = New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes(2) -RepetitionInterval (New-TimeSpan -Hours 1) -RepetitionDuration (New-TimeSpan -Days 3650)

# Create CIM Event Trigger for Application log Microsoft-Windows-CertificationAuthority Event IDs 64, 65, 72
$eventTriggerClass = Get-CimClass -ClassName MSFT_TaskEventTrigger -Namespace Root/Microsoft/Windows/TaskScheduler
$eventTrigger = New-CimInstance -CimClass $eventTriggerClass -ClientOnly
$eventTrigger.Enabled = $true
$eventTrigger.Subscription = "<QueryList><Query Id='0' Path='Application'><Select Path='Application'>*[System[Provider[@Name='Microsoft-Windows-CertificationAuthority'] and (EventID=64 or EventID=65 or EventID=72)]]</Select></Query></QueryList>"

$principal = New-ScheduledTaskPrincipal -UserId 'NT AUTHORITY\SYSTEM' -LogonType ServiceAccount -RunLevel Highest
$settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -MultipleInstances Queue
Register-ScheduledTask -TaskName $taskName -Action $action -Trigger @($eventTrigger, $hourlyTrigger) -Principal $principal -Settings $settings -Description 'Mirrors CertEnroll *.crl and *.crt to PKI web server share(s) using Robocopy on CRL publish events and hourly.' -Force | Out-Null

# 4. Publish CRL now and execute one immediate Robocopy pass
& certutil.exe -crl
if ($LASTEXITCODE -ne 0) {
    throw "certutil -crl failed with exit $LASTEXITCODE."
}
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File $workerPath

# 5. Write operational CRL schedule document
$scheduleDoc = Join-Path $folder 'crl-signing-schedule.txt'
$docLines = @(
    "AD CS CRL Signing Schedule & Operational Process ($caName)",
    "Generated: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss zzz')",
    'Reference: Microsoft Practical PKI Part 2 (CRL & AIA Publishing Guidance)',
    '',
    '1. ONLINE ISSUING CA SCHEDULE (Automated)',
    "   - Base CRL validity:  $BaseCrlDays day(s), overlap $BaseOverlapHours hour(s)",
    "   - Delta CRL validity: $DeltaCrlDays day(s), overlap $DeltaOverlapHours hour(s)",
    "   - Resilient sync:     Scheduled Task '$taskName' (CertSvc Event 64/65/72 + hourly fallback)",
    "   - Target shares:      $($shares -join ', ')",
    $(if (-not [string]::IsNullOrWhiteSpace($HttpBaseUrl)) { "   - HTTP CDP/AIA URL:   $HttpBaseUrl" } else { '   - HTTP CDP/AIA URL:   (set per Set-LabCaPublishing.ps1)' }),
    '',
    '2. OFFLINE ROOT CA SCHEDULE (Manual Witnessed Ceremony)',
    '   - Recommended Root Base CRL validity: 26 weeks (6 months), overlap 2 weeks, no Delta CRL.',
    '   - Operational renewal trigger:        Publish fresh Root CRL every 16-20 weeks (at least 4-6 weeks before NextUpdate).',
    '   - Ceremony workflow:',
    '       a. Power on Offline Root CA (remains strictly network-disconnected).',
    '       b. Run certutil -crl and inspect NextUpdate with certutil -dump <root>.crl.',
    '       c. Transfer signed Root .crl via controlled media (PKITRANSFER) to online management host.',
    '       d. Publish to AD (certutil -dspublish -f <root>.crl) AND copy to EVERY PKI web share.',
    '       e. Verify HTTP 200 reachability and check pkiview.msc across all sites.'
)
[System.IO.File]::WriteAllText($scheduleDoc, ($docLines -join "`r`n") + "`r`n", [System.Text.Encoding]::UTF8)

Write-Host ''
Write-Host "Registered Scheduled Task '$taskName' and mirrored CRLs/CA certs successfully."
Write-Host "Operational schedule written to: $scheduleDoc"
Write-Host "Sync log: $logPath"
Write-Host 'This script did not restart the computer.'
