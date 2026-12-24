<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It configures automated PKI health alerting for:
  1. Pending certificate approval requests (certutil -view -restrict "Disposition=9")
  2. Upcoming Base/Delta Issuing CRL expirations (< 48 hours remaining by default)
  3. Upcoming Offline Root CRL expiration (< 30 days remaining by default)
  4. Upcoming Issuing CA certificate expiration (< 90 days remaining)
  5. PullMonitor with -TargetOcspResponder: each Online Responder revocation configuration that is not Working,
     whose signing certificate is missing or expires within -OcspSigningWarnHours (24 by default), or that does not
     check issued serial numbers (Microsoft KB 2960124). Reading a responder needs Read on it for this computer.

Supported delivery modes (-Mode):
  - PushSmtp (default): Runs on each online Issuing CA and sends alerts to an internal SMTP relay
    (SMTP01 private capture relay, corporate SMTP relay, or SMTP2Graph relay on SMTP01).
  - PullMonitor: Runs centrally on Tier 0 PKIJMP01 (or a monitoring host), querying online Issuing CAs
    remotely via read-only certutil -config so individual CAs need ZERO outbound alerting access.
    Alerts are forwarded to -SmtpServer (SMTP01) so PKIJMP01 never needs direct Internet access.
  - DirectSmtp: Runs on an online Issuing CA and sends directly to an external SMTP server using
    STARTTLS (-UseSsl) and an optional DPAPI-protected credential XML (-CredentialPath created via
    Get-Credential | Export-Clixml). Never embeds credentials in generated scripts.
    WARNING: Direct outbound access from a Tier 0 Issuing CA reduces network isolation; prefer a relay.

1. Save this file in your working directory (such as C:\PkiFoundry) on the target host.
2. Compare the file hash with the one PKI Foundry for AD CS shows for this script:

   Get-FileHash .\New-LabPkiAlerting.ps1 -Algorithm SHA256

3. Register the hourly alert monitoring Scheduled Task:

   # PushSmtp (on each online Issuing CA -> SMTP01):
   .\New-LabPkiAlerting.ps1 -Lab -SmtpServer LAB-SMTP01.corp.local -FromAddress pki-alerts@corp.local -ToAddress pki-admins@corp.local

   # PullMonitor (on Tier 0 PKIJMP01 -> queries CAs remotely, sends to SMTP01):
   .\New-LabPkiAlerting.ps1 -Lab -Mode PullMonitor -TargetCaConfig "LAB-ISSCA01.corp.local\Lab Issuing CA" -TargetOcspResponder LAB-OCSP01.corp.local -SmtpServer LAB-SMTP01.corp.local -FromAddress pki-alerts@corp.local -ToAddress pki-admins@corp.local

4. Send a test alert immediately to verify end-to-end delivery:

   .\New-LabPkiAlerting.ps1 -Lab -SmtpServer LAB-SMTP01.corp.local -FromAddress pki-alerts@corp.local -ToAddress pki-admins@corp.local -SendTestAlert

This script downloads nothing and does not restart the computer.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Configure AD CS PKI alerts (PushSmtp, PullMonitor on PKIJMP, or DirectSmtp with DPAPI credentials). Lab only.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [Alias('ConfirmIntent')]
    [switch] $Lab,

    [ValidateSet('PushSmtp', 'PullMonitor', 'DirectSmtp')]
    [string] $Mode = 'PushSmtp',

    [string] $SmtpServer = '',

    [switch] $LocalOnly,

    [ValidateRange(1, 65535)]
    [int] $SmtpPort = 25,

    [switch] $UseSsl,

    [string] $CredentialPath = '',

    [string[]] $TargetCaConfig = @(),

    [string[]] $TargetOcspResponder = @(),

    [ValidateRange(1, 720)]
    [int] $OcspSigningWarnHours = 24,

    [string] $FromAddress = 'pki-alerts@lab.local',

    [string] $ToAddress = 'pki-admins@lab.local',

    [ValidateRange(1, 168)]
    [int] $IssuingCrlWarnHours = 48,

    [ValidateRange(1, 180)]
    [int] $RootCrlWarnDays = 30,

    [string] $HttpBaseUrl = '',

    [switch] $SendTestAlert,

    [string] $WorkDir = ''
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

function Refuse([string] $Why) {
    throw "Refusing to continue. $Why Nothing was changed."
}

if (-not $Lab) {
    Refuse 'Read this script, then pass -Lab (or -ConfirmIntent) on an online Issuing CA or Tier 0 PKI jump server.'
}

if (-not $LocalOnly -and [string]::IsNullOrWhiteSpace($SmtpServer)) {
    Refuse 'Pass -SmtpServer <relay-host> to deliver alerts over SMTP, or pass -LocalOnly to log alerts locally (pki-alerts.log + Windows Event Log) without an SMTP server.'
}

if (-not [string]::IsNullOrWhiteSpace($CredentialPath) -and -not (Test-Path -LiteralPath $CredentialPath)) {
    Refuse "DPAPI credential XML not found at '$CredentialPath'. Create it first with: Get-Credential | Export-Clixml '$CredentialPath'."
}

$caName = ''
if ($Mode -eq 'PullMonitor') {
    if (-not $SendTestAlert -and $TargetCaConfig.Count -eq 0) {
        Refuse 'PullMonitor mode requires at least one online Issuing CA via -TargetCaConfig "host.domain\CA Name".'
    }
    $caName = "PullMonitor ($env:COMPUTERNAME)"
    Write-Host 'TIER 0 EGRESS DISCLAIMER: Prefer routing alerts internally from PKIJMP01 to an existing private SMTP relay or SIEM over a controlled network path. Avoid granting direct outbound Internet access to a Tier 0 jump server.'
}
else {
    $caReg = Get-ItemProperty -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Services\CertSvc\Configuration' -Name Active -ErrorAction SilentlyContinue
    if ($null -eq $caReg -or [string]::IsNullOrWhiteSpace([string]$caReg.Active)) {
        Refuse 'No Certification Authority (CertSvc) is configured on this computer. Use -Mode PullMonitor on PKIJMP01.'
    }
    $caName = [string]$caReg.Active
}

if ($Mode -eq 'DirectSmtp') {
    Write-Warning 'DirectSmtp transmits alerts directly from this host to an external mail endpoint. For Tier 0 isolation, prefer a centralized relay (SMTP01 / SMTP2Graph) or PullMonitor from PKIJMP01.'
}

$destText = if ($LocalOnly) { 'Local log + Windows Application Event Log (-LocalOnly)' } else { "$SmtpServer`:$SmtpPort (TLS: $([bool]$UseSsl))" }
Write-Host "LAB ONLY. Configuring AD CS PKI alerts (Mode: $Mode) on '$caName' -> $destText."
Write-Host 'PKI Foundry for AD CS is not running this script.'
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. Nothing was changed.'
}

$folder = if ([string]::IsNullOrWhiteSpace($WorkDir)) { (Get-Location).ProviderPath } else { $WorkDir.TrimEnd('\') }
New-Item -ItemType Directory -Force -Path $folder | Out-Null

function Send-AlertMessage([string] $Subject, [string] $Body) {
    if ($LocalOnly) {
        $logFile = Join-Path $folder 'pki-alerts.log'
        $stamp = Get-Date -Format 'yyyy-MM-dd HH:mm:ss zzz'
        Add-Content -Path $logFile -Value "[$stamp] [LOCAL ALERT] $Subject`r`n$Body`r`n---"
        try {
            if (-not [System.Diagnostics.EventLog]::SourceExists('PKI-Foundry-Alerts')) {
                New-EventLog -LogName Application -Source 'PKI-Foundry-Alerts'
            }
            Write-EventLog -LogName Application -Source 'PKI-Foundry-Alerts' -EventId 4100 -EntryType Warning -Message "$Subject`r`n`r`n$Body"
        }
        catch {
            Write-Warning "Could not write Windows Event Log entry: $($_.Exception.Message)"
        }
        return
    }
    $client = New-Object System.Net.Mail.SmtpClient($SmtpServer, $SmtpPort)
    $client.EnableSsl = [bool]$UseSsl
    if (-not [string]::IsNullOrWhiteSpace($CredentialPath)) {
        $cred = Import-Clixml -LiteralPath $CredentialPath
        $client.Credentials = $cred.GetNetworkCredential()
    }
    $msg = New-Object System.Net.Mail.MailMessage($FromAddress, $ToAddress)
    $msg.Subject = $Subject
    $msg.Body = $Body
    try {
        $client.Send($msg)
    }
    finally {
        $msg.Dispose()
        $client.Dispose()
    }
}

if ($SendTestAlert) {
    $subj = "[PKI LAB TEST] Alert pipeline check ($Mode) from $env:COMPUTERNAME ($caName)"
    $body = "Test alert sent at $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss zzz') from $env:COMPUTERNAME ($caName, Mode=$Mode) -> $destText."
    Send-AlertMessage -Subject $subj -Body $body
    Write-Host "Completed test PKI alert ($Mode -> $destText)."
    return
}

$monitorPath = Join-Path $folder 'Invoke-PkiHealthAlerts.ps1'

$targetsLiteral = ($TargetCaConfig | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | ForEach-Object { "'" + $_.Replace("'", "''") + "'" }) -join ', '
$respondersLiteral = ($TargetOcspResponder | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | ForEach-Object { "'" + $_.Replace("'", "''") + "'" }) -join ', '
$localOnlyLiteral = if ($LocalOnly) { '$true' } else { '$false' }
$useSslLiteral = if ($UseSsl) { '$true' } else { '$false' }
$credLiteral = $CredentialPath.Replace("'", "''")
$httpLiteral = $HttpBaseUrl.Replace("'", "''")

$monitorCode = @"
#Requires -Version 5.1
# AD CS Pending Approval & CRL Expiration Alert Worker (Generated by New-LabPkiAlerting.ps1)
# Mode: $Mode | Credentials are NEVER embedded in this script.
Set-StrictMode -Version 2.0
`$ErrorActionPreference = 'Continue'

`$mode = '$Mode'
`$localOnly = $localOnlyLiteral
`$smtpServer = '$SmtpServer'
`$smtpPort = $SmtpPort
`$useSsl = $useSslLiteral
`$credPath = '$credLiteral'
`$from = '$FromAddress'
`$to = '$ToAddress'
`$issuingWarnHours = $IssuingCrlWarnHours
`$rootWarnDays = $RootCrlWarnDays
`$caName = '$caName'
`$targetCas = @($targetsLiteral)
`$ocspResponders = @($respondersLiteral)
`$ocspSigningWarnHours = $OcspSigningWarnHours
`$httpBase = '$httpLiteral'
`$logFile = Join-Path '$folder' 'pki-alerts.log'

`$findings = New-Object 'System.Collections.Generic.List[string]'
`$now = Get-Date

if (`$mode -eq 'PullMonitor') {
    # Pull-based read-only monitoring from Tier 0 PKIJMP01 (zero outbound alerting traffic from individual CAs)
    foreach (`$cfg in `$targetCas) {
        `$ping = & certutil.exe -config `$cfg -ping 2>&1 | Out-String
        if (`$LASTEXITCODE -ne 0) {
            `$findings.Add("[CA UNREACHABLE] Remote ping to '`$cfg' failed from `$env:COMPUTERNAME.")
            continue
        }
        `$pendingRaw = & certutil.exe -config `$cfg -view -restrict 'Disposition=9' -out 'RequestID,CommonName,CertificateTemplate,SubmittedWhen' 2>&1 | Out-String
        `$pendingMatches = [regex]::Matches(`$pendingRaw, 'Issued Request ID:\s*0x[0-9a-fA-F]+\s*\((\d+)\)')
        if (`$pendingMatches.Count -gt 0) {
            `$ids = (`$pendingMatches | ForEach-Object { `$_.Groups[1].Value }) -join ', '
            `$findings.Add("[PENDING APPROVAL] `$(`$pendingMatches.Count) request(s) awaiting CA Manager approval on '`$cfg' (Request IDs: `$ids).")
        }
        `$caHost = `$cfg.Split('\')[0]
        `$remoteEnroll = "\\`$caHost\c`$\Windows\System32\CertEnroll"
        if (Test-Path -LiteralPath `$remoteEnroll) {
            foreach (`$crl in (Get-ChildItem -LiteralPath `$remoteEnroll -Filter '*.crl' -ErrorAction SilentlyContinue)) {
                `$dump = & certutil.exe -dump `$crl.FullName 2>&1 | Out-String
                if (`$dump -match 'NextUpdate:\s*(.+)') {
                    `$parsed = [DateTime]::MinValue
                    if ([DateTime]::TryParse(`$Matches[1].Trim(), [ref]`$parsed)) {
                        `$hoursLeft = (`$parsed - `$now).TotalHours
                        `$isRoot = `$crl.Name -match 'root'
                        if (`$hoursLeft -le 0) {
                            `$findings.Add("[CRL EXPIRED] `$(`$crl.Name) on `$caHost EXPIRED at `$(`$parsed.ToString('u'))!")
                        }
                        elseif (`$isRoot -and (`$hoursLeft / 24.0) -lt `$rootWarnDays) {
                            `$findings.Add("[ROOT CRL EXPIRING] `$(`$crl.Name) expires in `$([math]::Round(`$hoursLeft / 24.0, 1)) days (`$(`$parsed.ToString('u'))).")
                        }
                        elseif (-not `$isRoot -and `$hoursLeft -lt `$issuingWarnHours) {
                            `$findings.Add("[ISSUING CRL EXPIRING] `$(`$crl.Name) on `$caHost expires in `$([math]::Round(`$hoursLeft, 1)) hours (`$(`$parsed.ToString('u'))).")
                        }
                    }
                }
            }
        }
    }
    # Online Responders, read with the Online Responder administration interface (needs Read on the responder).
    foreach (`$responder in `$ocspResponders) {
        try {
            `$ocspAdmin = New-Object -ComObject 'CertAdm.OCSPAdmin'
            `$ocspAdmin.GetConfiguration(`$responder, `$true)
            foreach (`$ocspCfg in `$ocspAdmin.OCSPCAConfigurationCollection) {
                `$id = [string]`$ocspCfg.Identifier
                if ([int]`$ocspCfg.ErrorCode -ne 0) {
                    `$findings.Add("[OCSP NOT WORKING] Revocation configuration '`$id' on `$responder reports error 0x{0:X8}." -f [int]`$ocspCfg.ErrorCode)
                }
                `$signing = `$ocspCfg.SigningCertificate
                if (`$null -eq `$signing -or @(`$signing).Count -eq 0) {
                    `$findings.Add("[OCSP NO SIGNING CERT] Revocation configuration '`$id' on `$responder has no signing certificate.")
                }
                else {
                    `$signingCert = New-Object -TypeName System.Security.Cryptography.X509Certificates.X509Certificate2 -ArgumentList (,[byte[]]`$signing)
                    `$hoursLeft = (`$signingCert.NotAfter - `$now).TotalHours
                    if (`$hoursLeft -le 0) {
                        `$findings.Add("[OCSP SIGNING CERT EXPIRED] '`$id' on `${responder}: its signing certificate expired at `$(`$signingCert.NotAfter.ToString('u')). Check its automatic renewal.")
                    }
                    elseif (`$hoursLeft -lt `$ocspSigningWarnHours) {
                        `$findings.Add("[OCSP SIGNING CERT EXPIRING] '`$id' on `${responder}: its signing certificate expires in `$([math]::Round(`$hoursLeft, 1)) hours and has not renewed.")
                    }
                }
                `$ocspProps = New-Object -ComObject 'CertAdm.OCSPPropertyCollection'
                `$ocspProps.InitializeFromProperties(`$ocspCfg.ProviderProperties)
                `$checksSerials = `$false
                try { `$null = `$ocspProps.ItemByName('IssuedSerialNumbersDirectories'); `$checksSerials = `$true } catch { }
                if (-not `$checksSerials) {
                    `$findings.Add("[OCSP NO SERIAL CHECK] '`$id' on `$responder does not check issued serial numbers, so it answers good for serial numbers the CA never issued (Microsoft KB 2960124).")
                }
            }
        }
        catch {
            `$findings.Add("[OCSP UNREADABLE] Could not read the Online Responder on '`$responder': `$(`$_.Exception.Message) Give `$env:COMPUTERNAME Read in Online Responder Management, Responder Properties, Security.")
        }
    }
    if (-not [string]::IsNullOrWhiteSpace(`$httpBase)) {
        try {
            `$req = [System.Net.HttpWebRequest]::Create(`$httpBase)
            `$req.Method = 'HEAD'
            `$req.Timeout = 10000
            `$resp = `$req.GetResponse()
            `$code = [int]`$resp.StatusCode
            `$resp.Close()
            if (`$code -ge 400) {
                `$findings.Add("[HTTP CDP WARNING] HTTP CDP endpoint '`$httpBase' returned status `$code.")
            }
        }
        catch {
            `$findings.Add("[HTTP CDP UNREACHABLE] Could not reach HTTP CDP endpoint '`$httpBase': `$(`$_.Exception.Message)")
        }
    }
}
else {
    # 1. Check pending certificate requests (Disposition = 9: Request Pending)
    `$pendingRaw = & certutil.exe -view -restrict 'Disposition=9' -out 'RequestID,CommonName,CertificateTemplate,SubmittedWhen' 2>&1 | Out-String
    `$pendingMatches = [regex]::Matches(`$pendingRaw, 'Issued Request ID:\s*0x[0-9a-fA-F]+\s*\((\d+)\)')
    if (`$pendingMatches.Count -gt 0) {
        `$ids = (`$pendingMatches | ForEach-Object { `$_.Groups[1].Value }) -join ', '
        `$findings.Add("[PENDING APPROVAL] `$(`$pendingMatches.Count) certificate request(s) awaiting CA Manager approval on `$caName (Request IDs: `$ids).")
    }

    # 2. Check CRL NextUpdate expiration for local CertEnroll CRLs
    `$certEnroll = Join-Path `$env:SystemRoot 'System32\CertEnroll'
    foreach (`$crl in (Get-ChildItem -LiteralPath `$certEnroll -Filter '*.crl' -ErrorAction SilentlyContinue)) {
        `$dump = & certutil.exe -dump `$crl.FullName 2>&1 | Out-String
        if (`$dump -match 'NextUpdate:\s*(.+)') {
            `$parsed = [DateTime]::MinValue
            if ([DateTime]::TryParse(`$Matches[1].Trim(), [ref]`$parsed)) {
                `$hoursLeft = (`$parsed - `$now).TotalHours
                `$isRoot = `$crl.Name -match 'root'
                if (`$hoursLeft -le 0) {
                    `$findings.Add("[CRL EXPIRED] `$(`$crl.Name) EXPIRED at `$(`$parsed.ToString('u'))!")
                }
                elseif (`$isRoot -and (`$hoursLeft / 24.0) -lt `$rootWarnDays) {
                    `$findings.Add("[ROOT CRL EXPIRING] `$(`$crl.Name) expires in `$([math]::Round(`$hoursLeft / 24.0, 1)) days (`$(`$parsed.ToString('u'))). Schedule an offline Root CRL ceremony.")
                }
                elseif (-not `$isRoot -and `$hoursLeft -lt `$issuingWarnHours) {
                    `$findings.Add("[ISSUING CRL EXPIRING] `$(`$crl.Name) expires in `$([math]::Round(`$hoursLeft, 1)) hours (`$(`$parsed.ToString('u'))). Verify CertSvc and ADCS-Resilient-CRL-Sync.")
                }
            }
        }
    }

    # 3. Check Issuing CA signing certificate expiry (< 90 days)
    `$caCerts = Get-ChildItem -Path Cert:\LocalMachine\My -ErrorAction SilentlyContinue | Where-Object { `$_.Subject -like "*CN=`$caName*" }
    foreach (`$c in `$caCerts) {
        `$daysLeft = (`$c.NotAfter - `$now).TotalDays
        if (`$daysLeft -lt 90) {
            `$findings.Add("[CA CERT EXPIRING] CA certificate `$(`$c.Subject) (Thumbprint `$(`$c.Thumbprint)) expires in `$([math]::Round(`$daysLeft, 0)) days (`$(`$c.NotAfter.ToString('u'))).")
        }
    }
}

`$stamp = Get-Date -Format 'yyyy-MM-dd HH:mm:ss zzz'
if (`$findings.Count -gt 0) {
    `$body = "AD CS PKI Health Alert (`$mode) from `$env:COMPUTERNAME (`$caName) at `$stamp`r`n`r`n" + (`$findings.ToArray() -join "`r`n")
    if (`$localOnly) {
        Add-Content -Path `$logFile -Value "[`$stamp] [ALERT] `$(`$findings.Count) finding(s):`r`n`$body`r`n---"
        try {
            if (-not [System.Diagnostics.EventLog]::SourceExists('PKI-Foundry-Alerts')) {
                New-EventLog -LogName Application -Source 'PKI-Foundry-Alerts'
            }
            Write-EventLog -LogName Application -Source 'PKI-Foundry-Alerts' -EventId 4100 -EntryType Warning -Message `$body
        }
        catch { }
    }
    else {
        `$client = New-Object System.Net.Mail.SmtpClient(`$smtpServer, `$smtpPort)
        `$client.EnableSsl = `$useSsl
        if (-not [string]::IsNullOrWhiteSpace(`$credPath) -and (Test-Path -LiteralPath `$credPath)) {
            `$cred = Import-Clixml -LiteralPath `$credPath
            `$client.Credentials = `$cred.GetNetworkCredential()
        }
        `$msg = New-Object System.Net.Mail.MailMessage(`$from, `$to)
        `$msg.Subject = "[PKI ALERT] `$(`$findings.Count) finding(s) on `$caName (`$env:COMPUTERNAME)"
        `$msg.Body = `$body
        try {
            `$client.Send(`$msg)
        }
        finally {
            `$msg.Dispose()
            `$client.Dispose()
        }
        Add-Content -Path `$logFile -Value "[`$stamp] SENT alert (`$mode, `$(`$findings.Count) finding(s)) to `$to via `$smtpServer."
    }
}
else {
    Add-Content -Path `$logFile -Value "[`$stamp] OK (`$mode): No pending requests or imminent CRL/CA expirations on `$caName."
}
"@

[System.IO.File]::WriteAllText($monitorPath, $monitorCode, [System.Text.Encoding]::UTF8)
Write-Host "Wrote PKI alert worker ($Mode): $monitorPath"

$taskName = 'ADCS-PKI-Health-Alerts'
$action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File `"$monitorPath`""
$trigger = New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes(5) -RepetitionInterval (New-TimeSpan -Hours 1) -RepetitionDuration (New-TimeSpan -Days 3650)
$principal = New-ScheduledTaskPrincipal -UserId 'NT AUTHORITY\SYSTEM' -LogonType ServiceAccount -RunLevel Highest
$settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Description "Checks pending AD CS approval requests and upcoming CRL/CA expirations ($Mode)." -Force | Out-Null

Write-Host ''
Write-Host "Registered Scheduled Task '$taskName' (Mode: $Mode, runs hourly -> $SmtpServer`:$SmtpPort)."
Write-Host "Test now with: .\New-LabPkiAlerting.ps1 -Lab -Mode $Mode -SmtpServer $SmtpServer -SmtpPort $SmtpPort -FromAddress $FromAddress -ToAddress $ToAddress -SendTestAlert"
Write-Host 'This script did not restart the computer.'
