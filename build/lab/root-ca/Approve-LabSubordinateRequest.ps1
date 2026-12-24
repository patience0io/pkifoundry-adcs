<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It changes the root CA: it signs a subordinate CA certificate.
Run it on the lab standalone root, after New-LabRootCa.ps1 and after the enterprise CA machine wrote its request.

1. Copy the request file from the enterprise CA machine into C:\PkiFoundry on the root.
2. Open an elevated Windows PowerShell session on the root and run:

   Set-Location C:\PkiFoundry
   .\Approve-LabSubordinateRequest.ps1 -Lab -RequestFile C:\PkiFoundry\lab-issuing.req -CertificateFile C:\PkiFoundry\lab-issuing.cer

3. Read the request the script prints. Type the subordinate CA common name to issue it.
4. Carry lab-issuing.cer back to the enterprise CA machine, with the root .crt and .crl.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Submit, issue, and retrieve one lab subordinate CA request on the standalone root. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  A standalone CA holds every request as pending. This script does the three steps
  Microsoft's two-tier lab guide does by hand:
    certreq -submit     records the request on this root and returns a request ID
    certutil -resubmit  issues that pending request
    certreq -retrieve   writes the issued certificate to -CertificateFile

  It prints certutil -dump of the request first and asks you to type the subject's
  common name. Before it submits, it sets Policy\CAPathLength to 1 and restarts
  Certificate Services. The issued certificate then has path length 0, so the
  subordinate cannot sign another CA. It refuses to run on a domain-joined computer
  or on a CA that is not a standalone root. It does not revoke, delete, or change
  any other request.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $RequestFile,

    [Parameter(Mandatory = $true)]
    [string] $CertificateFile,
    [string] $ParentHost,
    [string] $ParentName,
    [string] $IssuerName,
    [ValidateRange(1, 20)]
    [int] $PlannedYears,
    [ValidatePattern('^[A-Fa-f0-9]{40}$')]
    [string] $ParentThumbprint,
    [string] $ExpiryLimit,
    [string] $LastSignature,


    [ValidatePattern('^[A-Za-z0-9_-]{1,128}$')]
    [string] $PreflightId,
    [string] $ExpectedApi,
    [string] $ExpectedAlgorithm,
    [string] $ExpectedIssuer,
    [string] $ExpectedHost,
    [string] $ExpectedRoot,
    [string] $ExpectedProvider,

    [Parameter(Mandatory = $true)]
    [switch] $Lab
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

# BEGIN standalone CA event helpers
# These scripts travel separately to offline machines. Tests enforce identical helper copies.
function Get-LabDigest([byte[]] $Bytes) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($sha.ComputeHash($Bytes)).Replace('-', '') }
    finally { $sha.Dispose() }
}

# Read one bounded DER field. Hash the original SubjectPublicKeyInfo including parameters.
function Read-LabField([byte[]] $Data, [ref] $Position, [int] $Tag, [int] $Limit) {
    $p = $Position.Value
    if ($p + 2 -gt $Limit -or $Data[$p] -ne $Tag) { throw 'Unexpected certificate or PKCS#10 field.' }
    $length = [long]$Data[$p + 1]
    $p += 2
    if ($length -ge 128) {
        $count = $length -band 127
        if ($count -lt 1 -or $count -gt 4 -or $p + $count -gt $Limit -or $Data[$p] -eq 0) { throw 'Invalid DER length.' }
        $length = 0L
        for ($i = 0; $i -lt $count; $i++) { $length = 256 * $length + $Data[$p]; $p++ }
        if ($length -lt 128) { throw 'Invalid short DER length.' }
    }
    if ($length -gt $Limit - $p) { throw 'Truncated DER field.' }
    $Position.Value = $p
    return [int]($p + $length)
}

function Get-LabPublicKeyId([byte[]] $Data, [switch] $Request) {
    $p = 0
    $outer = Read-LabField $Data ([ref]$p) 48 $Data.Length
    if ($outer -ne $Data.Length) { throw 'Unexpected trailing data.' }
    $body = Read-LabField $Data ([ref]$p) 48 $outer
    $tail = $body
    $tail = Read-LabField $Data ([ref]$tail) 48 $outer
    if ((Read-LabField $Data ([ref]$tail) 3 $outer) -ne $outer) { throw 'Invalid signature envelope.' }
    if (-not $Request -and $Data[$p] -eq 160) { $p = Read-LabField $Data ([ref]$p) 160 $body }
    $tags = if ($Request) { 2,48 } else { 2,48,48,48,48 }
    foreach ($tag in $tags) { $p = Read-LabField $Data ([ref]$p) $tag $body }
    $start = $p
    $end = Read-LabField $Data ([ref]$p) 48 $body
    $p = Read-LabField $Data ([ref]$p) 48 $end
    if ((Read-LabField $Data ([ref]$p) 3 $end) -ne $end) { throw 'Invalid public key.' }
    return Get-LabDigest $Data[$start..($end - 1)]
}

function Write-LabEvent([string] $Path, $Record) {
    $bytes = [Text.Encoding]::UTF8.GetBytes((ConvertTo-Json -InputObject $Record -Depth 3))
    $stream = [IO.File]::Open($Path, 'CreateNew', 'Write', 'None')
    try { $stream.Write($bytes, 0, $bytes.Length) } finally { $stream.Dispose() }
    Write-Host "CA ceremony evidence: $Path"
}

function New-LabEvent([string] $Stage, [string] $Name, [string] $Provider) {
    $instance = $null
    try {
        $uuid = [guid](Get-CimInstance Win32_ComputerSystemProduct -Property UUID -ErrorAction Stop).UUID
        if ($uuid -ne [guid]::Empty -and $uuid.ToString('N') -ne ('f' * 32)) { $instance = $uuid.ToString('D') }
    } catch { $instance = $null }
    return [ordered]@{
        schemaVersion = 'ca-key-event.v1'
        eventId = [guid]::NewGuid().ToString('N')
        preflightId = $PreflightId
        stage = $Stage
        startedAt = [DateTimeOffset]::UtcNow.ToString('o')
        completedAt = $null
        host = [Environment]::MachineName
        machineInstance = $instance
        caName = $Name
        subjectCaName = $(if ($Stage -eq 'approval') { $ExpectedIssuer } else { $Name })
        provider = $Provider
        api = $ExpectedApi
        algorithm = $ExpectedAlgorithm
        scriptSha256 = (Get-FileHash -LiteralPath $PSCommandPath -Algorithm SHA256).Hash
        newKeyRequested = $Stage -in @('root','request')
        priorCaConfigured = $Stage -notin @('root','request')
        requestSha256 = $null
        publicKeyId = $null
        certificateId = $null
        requestEventId = $null
    }
}

function Complete-LabEvent($Record, [string] $Path, $Certificate) {
    if ($null -ne $Certificate) {
        $id = Get-LabPublicKeyId $Certificate.RawData
        if ($Record.publicKeyId -and $Record.publicKeyId -cne $id) {
            throw 'Certificate public key differs from the original request. Stop and investigate.'
        }
        if ($Record.certificateId -and $Record.certificateId -ne $Certificate.Thumbprint) {
            throw 'Installed CA certificate differs from the reviewed certificate.'
        }
        $Record.publicKeyId = $id
        $Record.certificateId = $Certificate.Thumbprint
    }
    if (-not $Record.publicKeyId) { throw 'Missing CA public key evidence.' }
    $Record.completedAt = [DateTimeOffset]::UtcNow.ToString('o')
    Write-LabEvent $Path $Record
}
# END standalone CA event helpers

function Get-LabRequestEvidence([string] $Path) {
    $raw = [IO.File]::ReadAllBytes($Path)
    if ($raw.Length -eq 0 -or $raw.Length -gt 4194304) { throw 'Unexpected request size.' }
    $der = $raw
    if ($raw[0] -ne 48) {
        $text = [Text.Encoding]::ASCII.GetString($raw).Trim()
        if ($text -match '(?s)^-----BEGIN ((?:NEW )?CERTIFICATE REQUEST)-----\s*([A-Za-z0-9+/=\s]+)-----END \1-----$') {
            $text = $Matches[2]
        }
        $der = [Convert]::FromBase64String($text)
    }
    return @{ digest = Get-LabDigest $raw; keyId = Get-LabPublicKeyId $der -Request }
}

if ([bool]$ExpectedHost -ne [bool]$PreflightId) {
    throw 'Regenerate the Hardened commands with the current preflight reference.'
}

# Kept inline so this script can travel alone on offline media.
function Test-LabIssuedTerm($RootCert, $ChildCert, [string] $IssuerName) {
    $now = [DateTime]::UtcNow
    $start = $ChildCert.NotBefore.ToUniversalTime()
    $end = $ChildCert.NotAfter.ToUniversalTime()
    if (($ParentThumbprint -and $RootCert.Thumbprint -ine $ParentThumbprint) -or
        $ChildCert.Issuer -ine $RootCert.Subject -or $ChildCert.GetNameInfo('SimpleName', $false) -ine $IssuerName -or
        $start -gt $now -or $end -le $now -or $end -gt $RootCert.NotAfter.ToUniversalTime()) {
        throw 'Stop. Check the active parent, issued CA name and certificate dates before continuing.'
    }
    if ($end.Date -gt $start.Date.AddYears($PlannedYears) -or
        ($ExpiryLimit -and $end.Date -gt [DateTime]::ParseExact($ExpiryLimit, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture))) {
        throw 'Stop. The issued certificate exceeds the reviewed lifetime or transition date.'
    }
    if ($LastSignature) {
        $last = [DateTime]::ParseExact($LastSignature, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
        if ($last -lt $start.Date -or $last -gt $end.Date) { throw 'Stop. The signing schedule falls outside issued validity.' }
    }
    if ($end.Date -lt $start.Date.AddYears($PlannedYears)) {
        Write-Warning "Shortened CA lifetime. Review renewal and signing dates. UTC expiry $($end.ToString('u'))."
    }
    Write-Host "Issued CA validity (UTC) $($start.ToString('u')) through $($end.ToString('u'))."
}

function Get-LabSigningParent {
    $base = 'HKLM:\SYSTEM\CurrentControlSet\Services\CertSvc\Configuration'
    if ($env:COMPUTERNAME -ine $ParentHost -or (Get-ItemPropertyValue -LiteralPath $base -Name Active) -ine $ParentName) {
        throw 'Stop. This is not the planned root host and active CA.'
    }
    $settings = Get-ItemProperty -LiteralPath (Join-Path $base $ParentName) -Name ValidityPeriod,ValidityPeriodUnits,CACertHash
    if ($settings.ValidityPeriod -ine 'Years' -or [int]$settings.ValidityPeriodUnits -ne $PlannedYears) {
        throw "Stop. Review the installed root issuance policy. Expected $PlannedYears years, found $($settings.ValidityPeriodUnits) $($settings.ValidityPeriod)."
    }
    $hashes = @($settings.CACertHash)
    if ($hashes.Count -ne 1) { throw 'Stop. Review the active root certificate after renewal.' }
    $hash = $hashes[0] -replace '\s',''
    if ($hash -notmatch '^[A-F0-9]{40}$' -or ($ParentThumbprint -and $hash -ine $ParentThumbprint)) {
        throw 'Stop. The installed root certificate does not match the planned parent.'
    }
    $parent = Get-Item -LiteralPath ('Cert:\LocalMachine\My\' + $hash)
    $now = [DateTime]::UtcNow
    $end = $now.AddYears($PlannedYears)
    if ($parent.Thumbprint -ine $hash -or !$parent.HasPrivateKey -or $parent.Subject -ine $parent.Issuer -or
        $parent.GetNameInfo('SimpleName', $false) -ine $ParentName -or $parent.NotBefore.ToUniversalTime() -gt $now -or
        $parent.NotAfter.ToUniversalTime() -lt $end) {
        throw 'Stop. Check the signing certificate, private key and remaining root lifetime.'
    }
    if ($ExpiryLimit -and $end.Date -gt [DateTime]::ParseExact($ExpiryLimit, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)) {
        throw "Stop. Issuing now exceeds $ExpiryLimit. Refresh the design and regenerate the commands."
    }
    if ($LastSignature) {
        $last = [DateTime]::ParseExact($LastSignature, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
        if ($last -lt $now.Date -or $last -gt $end.Date) { throw 'Stop. Review the planned signing schedule.' }
    }
    return $parent
}

function Resolve-LabPath([string] $Path) {
    if ([System.IO.Path]::IsPathRooted($Path)) {
        return [System.IO.Path]::GetFullPath($Path)
    }
    $base = [string](Get-Location).ProviderPath
    if ([string]::IsNullOrWhiteSpace($base)) { $base = [System.IO.Directory]::GetCurrentDirectory() }
    return [System.IO.Path]::GetFullPath((Join-Path $base $Path))
}

function Get-CertSvcRecentErrors {
    try {
        $events = @(Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = 'Microsoft-Windows-CertificationAuthority' } -MaxEvents 5 -ErrorAction SilentlyContinue)
        if ($events.Count -eq 0) { return '' }
        $lines = foreach ($e in $events) {
            "[{0:yyyy-MM-dd HH:mm:ss} Event {1} ({2})] {3}" -f $e.TimeCreated, $e.Id, $e.LevelDisplayName, (($e.Message -replace '\s+', ' ').Trim())
        }
        return "`r`nRecent Application log entries for Microsoft-Windows-CertificationAuthority:`r`n  " + ($lines -join "`r`n  ")
    } catch {
        return ''
    }
}

function Wait-LabCertSvcReady([int] $TimeoutSeconds = 30) {
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    $lastPing = ''
    while ([DateTime]::UtcNow -lt $deadline) {
        $svc = Get-Service -Name CertSvc -ErrorAction SilentlyContinue
        if ($null -eq $svc) {
            throw 'Certificate Services (CertSvc) service was not found on this computer.'
        }
        if ($svc.Status -eq 'Stopped') {
            $details = Get-CertSvcRecentErrors
            throw "Certificate Services (CertSvc) stopped unexpectedly after restart.$details"
        }
        if ($svc.Status -eq 'Running') {
            $pingOut = & certutil.exe -pingadmin 2>&1 | Out-String
            if ($LASTEXITCODE -eq 0) { return }
            $lastPing = $pingOut.Trim()
        }
        Start-Sleep -Seconds 1
    }
    $svcFinal = Get-Service -Name CertSvc -ErrorAction SilentlyContinue
    $statusText = if ($null -ne $svcFinal) { [string]$svcFinal.Status } else { 'Missing' }
    $details = Get-CertSvcRecentErrors
    throw "Certificate Services (CertSvc, status: $statusText) did not answer certutil -pingadmin within $TimeoutSeconds seconds. Last ping output: $lastPing$details"
}

function Invoke-Native([string] $Exe, [string[]] $Arguments) {
    $output = & $Exe @Arguments 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0) {
        throw "$Exe $($Arguments -join ' ') failed with exit $LASTEXITCODE. $output"
    }
    return $output
}

if (-not $Lab) {
    throw 'Refusing to continue. Read this script, then pass -Lab if this computer is an isolated lab machine.'
}

$RequestFile = Resolve-LabPath $RequestFile
$CertificateFile = Resolve-LabPath $CertificateFile
if (-not (Test-Path -LiteralPath $RequestFile)) {
    throw "Refusing to continue. The request file was not found: $RequestFile"
}
if (Test-Path -LiteralPath $CertificateFile) {
    throw "Refusing to continue. $CertificateFile already exists. Choose a new -CertificateFile path. Nothing was issued."
}

$computer = Get-CimInstance -ClassName Win32_ComputerSystem
if ($computer.PartOfDomain) {
    throw "Refusing to continue. $($computer.Name) is joined to a domain. This helper is for the workgroup lab root. Nothing was issued."
}

$configuration = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('SYSTEM\CurrentControlSet\Services\CertSvc\Configuration')
if ($null -eq $configuration) {
    throw 'Refusing to continue. No certification authority is configured on this computer. Nothing was issued.'
}
try {
    $active = [string]$configuration.GetValue('Active', $null)
    $caKey = $null
    if (-not [string]::IsNullOrWhiteSpace($active)) { $caKey = $configuration.OpenSubKey($active) }
    if ($null -eq $caKey) {
        throw 'Refusing to continue. No certification authority is configured on this computer. Nothing was issued.'
    }
    try { $caType = $caKey.GetValue('CAType', $null) } finally { $caKey.Close() }
} finally {
    $configuration.Close()
}
if ($null -eq $caType -or [int]$caType -ne 3) {
    throw 'Refusing to continue. The CA on this computer is not a standalone root (CAType 3). Nothing was issued.'
}

$config = $env:COMPUTERNAME + '\' + $active
if ($ExpectedHost) {
    $provider = (Get-ItemProperty -LiteralPath ('HKLM:\SYSTEM\CurrentControlSet\Services\CertSvc\Configuration\' + $active + '\CSP') -Name Provider).Provider
    if ($env:COMPUTERNAME -ine $ExpectedHost -or $active -ine $ExpectedRoot -or $provider -ine $ExpectedProvider) {
        throw 'The root host, active CA or signing provider does not match the review. Nothing was issued.'
    }
}
if ($PlannedYears) { $signer = Get-LabSigningParent }
$dump = Invoke-Native 'certutil.exe' @('-dump', $RequestFile)
Write-Host $dump
if ($dump -notmatch 'Subject Type\s*=\s*CA' -and $dump -notmatch 'CA:\s*TRUE') {
    throw 'Refusing to continue. certutil -dump does not show a CA basic constraint. Nothing was issued.'
}
$subjMatch = [regex]::Match($dump, '(?m)^\s*Subject:\s*\r?\n\s*(.+)$')
$subject = if ($subjMatch.Success) { $subjMatch.Groups[1].Value.Trim() } else { '' }
$cnMatch = [regex]::Match($subject, 'CN=([^,]+)')
$commonName = if ($cnMatch.Success) { $cnMatch.Groups[1].Value.Trim() } else { '' }
if ([string]::IsNullOrWhiteSpace($commonName)) {
    throw 'Refusing to continue. certutil -dump did not include a subject common name. Nothing was issued.'
}
if ($PlannedYears -and $commonName -ine $IssuerName) { throw 'Unexpected issuing CA common name. Nothing was submitted.' }
if ($ExpectedHost) {
    if (-not $ExpectedApi -or -not $ExpectedAlgorithm -or $commonName -ine $ExpectedIssuer) {
        throw 'Review the expected issuer, root provider and algorithm. Nothing was issued.'
    }
    $original = Get-LabRequestEvidence $RequestFile
    $approvedHash = Read-Host 'Enter the request SHA-256 recorded separately on the issuing CA'
    if ($approvedHash.Trim() -ine $original.digest) { throw 'Request hash mismatch. Nothing was issued.' }
    $eventRecord = New-LabEvent 'approval' $active $provider
    $eventRecord.requestSha256 = $original.digest
    $eventRecord.publicKeyId = $original.keyId
    $eventPath = $CertificateFile + '.' + $eventRecord.eventId
}
Write-Host "Requested Subject: $subject"
Write-Host "LAB ONLY. This root ($config) will sign the subordinate CA request above. PKI Foundry for AD CS is not running this script."
$typed = Read-Host "Type the subject common name ($commonName) to issue this certificate"
if ($typed.Trim() -ne $commonName) {
    throw 'The common name did not match. Nothing was issued.'
}

if ($ExpectedHost) {
    Write-LabEvent ($eventPath + '.started.json') $eventRecord
}
# The root certificate stays able to sign this one subordinate. Path length 1 here means
# the certificate being signed gets path length 0 and cannot sign another CA.
Write-Host 'Setting Policy\CAPathLength to 1 so the issued certificate has path length 0.'
Invoke-Native 'certutil.exe' @('-setreg', 'Policy\CAPathLength', '1') | Out-Null
Restart-Service -Name CertSvc
Wait-LabCertSvcReady -TimeoutSeconds 30

# A pending request is the expected result on a standalone root, so the exit code is not
# treated as failure here. The request ID in the output is what proves the submission.
$requestLock = $null
try {
    if ($ExpectedHost) { $requestLock = [IO.File]::Open($RequestFile, 'Open', 'Read', 'Read') }
    if ($ExpectedHost -and (Get-FileHash -LiteralPath $RequestFile -Algorithm SHA256).Hash -ne $original.digest) {
        throw 'Request changed since review. Nothing was submitted.'
    }
    $submitted = & certreq.exe -q -config $config -submit $RequestFile 2>&1 | Out-String
} finally { if ($requestLock) { $requestLock.Dispose() } }
$idMatch = [regex]::Match($submitted, 'RequestId:\s*"?(\d+)"?')
if (-not $idMatch.Success) {
    throw "certreq -submit did not return a request ID. Nothing else was done. $submitted"
}
$requestId = $idMatch.Groups[1].Value

if ($PlannedYears) {
    $ParentThumbprint = $signer.Thumbprint
    $signer.Dispose()
    $signer = Get-LabSigningParent
}
Invoke-Native 'certutil.exe' @('-config', $config, '-resubmit', $requestId) | Out-Null
Invoke-Native 'certreq.exe' @('-q', '-config', $config, '-retrieve', $requestId, $CertificateFile) | Out-Null
if (-not (Test-Path -LiteralPath $CertificateFile)) {
    throw "Request $requestId was issued, but certreq -retrieve did not write $CertificateFile. Retrieve it with certreq -retrieve $requestId."
}

if ($ExpectedHost -or $PlannedYears) {
    $issuedCert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($CertificateFile)
    try {
        if ($PlannedYears) { Test-LabIssuedTerm $signer $issuedCert $IssuerName }
        if ($ExpectedHost) { Complete-LabEvent $eventRecord ($eventPath + '.json') $issuedCert }
    }
    finally {
        $issuedCert.Dispose()
        if ($PlannedYears) { $signer.Dispose() }
    }
}
Write-Host "Issued request $requestId. The certificate is at $CertificateFile."
Write-Host 'Carry it to the enterprise CA machine with the root certificate and CRL from C:\Windows\System32\CertSrv\CertEnroll.'
