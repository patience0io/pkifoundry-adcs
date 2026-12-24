<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It changes the computer: it installs and configures a standalone root CA.
Run it on a workgroup lab machine, not on the domain controller.

1. Save this file in C:\PkiFoundry on that workgroup machine.
2. Compare the file hash with the one PKI Foundry for AD CS shows for this script:

   Get-FileHash C:\PkiFoundry\New-LabRootCa.ps1 -Algorithm SHA256

3. Open an elevated Windows PowerShell session and run it with the key algorithm you recorded in the design.
   Pass the lab forest name when an enterprise CA will follow, so the root publishes its CRL and certificate locations into that forest:

   New-Item -ItemType Directory -Force -Path C:\PkiFoundry | Out-Null; Set-Location C:\PkiFoundry
   .\New-LabRootCa.ps1 -Lab -CACommonName "Lab Root CA" -KeyAlgorithm RSA-4096 -ForestDnsName lab.example

4. The script prints the two files to carry to the enterprise CA machine: the root certificate (.crt) and the root CRL (.crl).
5. Leave this machine out of the domain. This script does not restart the computer.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Install and configure a lab standalone root CA. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  Use this when the design has a separate root: an offline root plus an issuing CA.
  Run it in an elevated Windows PowerShell session on a workgroup lab machine.
  The enterprise subordinate CA is a different script, on the domain-joined machine.

  -KeyAlgorithm is required:
    RSA-2048, RSA-3072, RSA-4096          SHA-256
    ECDSA-P256 / ECDSA-P384 / ECDSA-P521  SHA-256 / SHA-384 / SHA-512
    ML-DSA-44 / ML-DSA-65 / ML-DSA-87     NoHash. Needs Windows Server 2025 with the
                                          2026-05 security update (KB5087539) or later.

  After the CA is installed, this script sets what an offline root needs before it
  signs a subordinate. These settings change certificates the root issues. They do
  not change the root certificate itself.
    CRLPublicationURLs     the local CertEnroll folder (publish only), plus
                           ldap:///CN=%7%8,CN=%2,CN=CDP,... when -ForestDnsName is given (flags 2 and 8), plus
                           <HttpBaseUrl>/%3%8%9.crl when -HttpBaseUrl is given (flag 2)
    CACertPublicationURLs  the local CertEnroll folder (publish only), plus
                           ldap:///CN=%7,CN=AIA,... when -ForestDnsName is given (flag 2), plus
                           <HttpBaseUrl>/%1_%3%4.crt when -HttpBaseUrl is given (flag 2)
    DSConfigDN             CN=Configuration,DC=... from -ForestDnsName, so %6 resolves on a
                           workgroup root
    CRL period             26 weeks, with a 2 week overlap, and no delta CRLs. An offline root
                           is powered on rarely. Publish a new CRL before the old one expires.
    Issued validity        5 years for the subordinate CA certificate this root signs.
  Then it restarts Certificate Services and publishes the first CRL.

  Before the install it writes C:\Windows\CAPolicy.inf, which Certificate Services
  reads at install and again when the CA certificate is renewed. A copy is left in
  C:\PkiFoundry. The root certificate gets no CRL or AIA address. Renewal keeps
  this key length and hash. AlternateSignatureAlgorithm=0 keeps PKCS#1 v1.5, because
  RSASSA-PSS is not widely supported. -IssuesSubordinate means this root signs one
  issuing CA: the root certificate itself is not path-limited, and Policy\CAPathLength
  is set to 1 so the issuing certificate is born with path length 0 and cannot sign
  another CA. Without that switch the root only issues end-entity certificates, and
  the file sets PathLength=0. The certificate policy statement is written by the
  issuing CA, not here: a policy on the root certificate would apply to every
  certificate in the chain.

  The root certificate is valid for 10 years. Without -ForestDnsName and without
  -HttpBaseUrl, a subordinate's certificate has no reachable CDP for the root CRL, and
  revocation checking of that subordinate fails. The script asks before it continues
  that way.

  It does not install web enrollment or an enterprise CA. It does not restart the computer.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateLength(1, 64)]
    [string] $CACommonName,

    [Parameter(Mandatory = $true)]
    [ValidateSet('RSA-2048', 'RSA-3072', 'RSA-4096', 'ECDSA-P256', 'ECDSA-P384', 'ECDSA-P521', 'ML-DSA-44', 'ML-DSA-65', 'ML-DSA-87')]
    [string] $KeyAlgorithm,

    [Parameter(Mandatory = $true)]
    [Alias('ConfirmIntent')]
    [switch] $Lab,

    [string] $ForestDnsName,

    [string] $HttpBaseUrl,

    [switch] $IssuesSubordinate,

    [ValidatePattern('^[A-Za-z0-9_-]{1,128}$')]
    [string] $PreflightId,
    [string] $ExpectedHost,
    [ValidateSet('csp', 'ksp')]
    [string] $ExpectedApi,
    [string] $ExpectedAlgorithm,
    [string] $KeyStorageProvider = 'Microsoft Software Key Storage Provider',

    [ValidateRange(1, 30)]
    [int] $ValidityYears = 10,
    [string] $ExpiryLimit,

    [ValidateRange(1, 20)]
    [int] $IssuedValidityYears = 5,

    [ValidateRange(1, 104)]
    [int] $CrlPeriodWeeks = 26,

    [ValidateRange(1, 26)]
    [int] $CrlOverlapWeeks = 2,

    [string] $WorkDir = '',

    # Optional short URL-safe filename prefix for HTTP CDP/AIA (auto-derived from -CACommonName when omitted).
    [string] $FilePrefix = ''
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
if ($ExpiryLimit -and [DateTime]::UtcNow.Date.AddYears($ValidityYears) -gt [DateTime]::ParseExact($ExpiryLimit, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)) {
    throw "Root lifetime exceeds $ExpiryLimit. Refresh the design before installation."
}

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

function Get-LabInstalledCertificate {
    $base = 'HKLM:\SYSTEM\CurrentControlSet\Services\CertSvc\Configuration'
    $active = Get-ItemPropertyValue -LiteralPath $base -Name Active
    if ($active -ne $CACommonName) { throw 'Unexpected active CA after installation.' }
    $hashes = @(Get-ItemPropertyValue -LiteralPath (Join-Path $base $active) -Name CACertHash)
    if ($hashes.Count -ne 1) { throw 'Cannot identify a unique installed certificate.' }
    $hash = $hashes[0] -replace '\s',''
    if ($hash -notmatch '^[0-9A-F]{40}$') { throw 'Invalid configured certificate hash.' }
    $cert = Get-Item -LiteralPath ('Cert:\LocalMachine\My\' + $hash)
    if ($cert.Thumbprint -ne $hash) { throw 'Unexpected installed certificate.' }
    return $cert
}

if ([bool]$ExpectedHost -ne [bool]$PreflightId) {
    throw 'Regenerate the Hardened commands with the current preflight reference.'
}

if ($ExpectedHost) {
    if ($env:COMPUTERNAME -ine $ExpectedHost -or -not $ExpectedApi -or -not $ExpectedAlgorithm) {
        throw 'The computer or preflight parameters do not match. Repeat CA readiness.'
    }
    if ($KeyStorageProvider -match '[\\/]' -or $KeyStorageProvider -eq 'Microsoft Software Key Storage Provider') {
        throw 'Select the reviewed hardware provider.'
    }
    $providerPath = if ($ExpectedApi -eq 'csp') {
        'HKLM:\SOFTWARE\Microsoft\Cryptography\Defaults\Provider\' + $KeyStorageProvider
    } else {
        'HKLM:\SYSTEM\CurrentControlSet\Control\Cryptography\Providers\' + $KeyStorageProvider + '\UM\00010001'
    }
    if (-not (Test-Path -LiteralPath $providerPath) -or ($KeyAlgorithm -and $KeyAlgorithm -ine $ExpectedAlgorithm)) {
        throw 'The reviewed provider, API or key algorithm does not match. Repeat CA preflight.'
    }
    if ($KeyStorageProvider -ieq 'Microsoft Platform Crypto Provider') {
        $limits = & certutil.exe -csptest -csp $KeyStorageProvider 2>&1 | Out-String
        $max = [regex]::Match($limits, 'Algorithm Name: RSA[\s\S]*?dwMaxLength = (\d+)')
        $curves = @([regex]::Matches($limits, 'ECCCurveName: (\S+)') | ForEach-Object { $_.Groups[1].Value })
        if ($LASTEXITCODE -ne 0 -or $ExpectedAlgorithm -like 'ML-DSA-*' -or
            ($ExpectedAlgorithm -like 'RSA-*' -and (-not $max.Success -or [int]$ExpectedAlgorithm.Substring(4) -gt [int]$max.Groups[1].Value)) -or
            ($ExpectedAlgorithm -like 'ECDSA-*' -and $curves -notcontains ('nist' + $ExpectedAlgorithm.Substring(6)))) {
            throw 'TPM limits do not confirm the reviewed parameters. Repeat readiness.'
        }
    }
}

function Get-LabCaCrypto([string] $Name) {
    $ksp = $KeyStorageProvider
    switch ($Name) {
        'RSA-2048'   { return [pscustomobject]@{ Provider = "RSA#$ksp"; KeyLength = 2048; Hash = 'SHA256'; MlDsa = $null } }
        'RSA-3072'   { return [pscustomobject]@{ Provider = "RSA#$ksp"; KeyLength = 3072; Hash = 'SHA256'; MlDsa = $null } }
        'RSA-4096'   { return [pscustomobject]@{ Provider = "RSA#$ksp"; KeyLength = 4096; Hash = 'SHA256'; MlDsa = $null } }
        'ECDSA-P256' { return [pscustomobject]@{ Provider = "ECDSA_P256#$ksp"; KeyLength = 256; Hash = 'SHA256'; MlDsa = $null } }
        'ECDSA-P384' { return [pscustomobject]@{ Provider = "ECDSA_P384#$ksp"; KeyLength = 384; Hash = 'SHA384'; MlDsa = $null } }
        'ECDSA-P521' { return [pscustomobject]@{ Provider = "ECDSA_P521#$ksp"; KeyLength = 521; Hash = 'SHA512'; MlDsa = $null } }
        'ML-DSA-44'  { return [pscustomobject]@{ Provider = "ML-DSA:44#$ksp"; KeyLength = 10496; Hash = 'NoHash'; MlDsa = '44' } }
        'ML-DSA-65'  { return [pscustomobject]@{ Provider = "ML-DSA:65#$ksp"; KeyLength = 15616; Hash = 'NoHash'; MlDsa = '65' } }
        'ML-DSA-87'  { return [pscustomobject]@{ Provider = "ML-DSA:87#$ksp"; KeyLength = 20736; Hash = 'NoHash'; MlDsa = '87' } }
    }
    throw "Unknown key algorithm $Name."
}

function Assert-ProviderAvailable($Crypto) {
    $listed = & certutil.exe -csplist 2>&1 | Out-String
    if ($listed -notlike ('*' + $KeyStorageProvider + '*')) {
        throw "Refusing to continue. certutil -csplist does not list '$KeyStorageProvider'. Install that key storage provider first. No CA was installed."
    }
    if ($null -eq $Crypto.MlDsa) { return }
    $cspTest = & certutil.exe -csptest -csp $KeyStorageProvider 2>&1 | Out-String
    $hasMlDsa = ($cspTest -match '(?m)^\s*ML-DSA\s*$') -or ($cspTest -like '*Algorithm Name: ML-DSA*') -or ($cspTest -like ('*ML-DSA:' + $Crypto.MlDsa + '*'))
    if (-not $hasMlDsa) {
        throw "Refusing to continue. certutil -csptest -csp '$KeyStorageProvider' does not list ML-DSA (for ML-DSA:$($Crypto.MlDsa)). ML-DSA needs Windows Server 2025 with the 2026-05 security update (KB5087539) or later, and a provider that supports ML-DSA. No CA was installed."
    }
}

function Test-CaConfigured {
    $key = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('SYSTEM\CurrentControlSet\Services\CertSvc\Configuration')
    if ($null -eq $key) { return $false }
    try { return -not [string]::IsNullOrWhiteSpace([string]$key.GetValue('Active', $null)) } finally { $key.Close() }
}

function Write-LabCaPolicy($Crypto, [bool] $CanIssueSubordinate) {
    # Empty CDP and AIA sections keep those extensions off the root certificate. Clients trust
    # the root because it is installed, not because they can fetch it. Issued certificates
    # still get their locations from the registry settings below.
    $lines = New-Object 'System.Collections.Generic.List[string]'
    $lines.Add('[Version]')
    $lines.Add('Signature="$Windows NT$"')
    $lines.Add('')
    $lines.Add('[Certsrv_Server]')
    if ($null -eq $Crypto.MlDsa) {
        $lines.Add('RenewalKeyLength=' + $Crypto.KeyLength)
        $lines.Add('CNGHashAlgorithm=' + $Crypto.Hash)
        $lines.Add('AlternateSignatureAlgorithm=0')
    }
    else {
        $lines.Add('; ML-DSA renewal keeps the parameter set from the provider. RenewalKeyLength, CNGHashAlgorithm, and AlternateSignatureAlgorithm are omitted.')
    }
    $lines.Add('RenewalValidityPeriod=Years')
    $lines.Add("RenewalValidityPeriodUnits=$ValidityYears")
    $lines.Add('CRLPeriod=Weeks')
    $lines.Add('CRLPeriodUnits=26')
    $lines.Add('CRLDeltaPeriod=Days')
    $lines.Add('CRLDeltaPeriodUnits=0')
    $lines.Add('')
    $lines.Add('[CRLDistributionPoint]')
    $lines.Add('')
    $lines.Add('[AuthorityInformationAccess]')
    $lines.Add('')
    if ($CanIssueSubordinate) {
        $lines.Add('[Extensions]')
        $lines.Add('2.5.29.19 = critical,CA=true')
    }
    else {
        $lines.Add('[BasicConstraintsExtension]')
        $lines.Add('PathLength=0')
        $lines.Add('Critical=True')
    }

    $text = ($lines.ToArray() -join "`r`n") + "`r`n"
    $windows = Join-Path $env:SystemRoot 'CAPolicy.inf'
    $folder = if ([string]::IsNullOrWhiteSpace($WorkDir)) { (Get-Location).ProviderPath } else { $WorkDir.TrimEnd('\') }
    New-Item -ItemType Directory -Force -Path $folder | Out-Null
    if (Test-Path -LiteralPath $windows) { Write-Host "Replacing the CAPolicy.inf already at $windows." }
    $encoding = [System.Text.Encoding]::ASCII
    [System.IO.File]::WriteAllText($windows, $text, $encoding)
    [System.IO.File]::WriteAllText((Join-Path $folder 'CAPolicy.inf'), $text, $encoding)
    Write-Host "Wrote $windows. A copy is in $folder. Certificate Services reads it at install and when the CA certificate is renewed."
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

function Assert-CaInstallSucceeded($Result) {
    foreach ($item in @($Result)) {
        if ($null -eq $item) { continue }
        $errProp = $item.PSObject.Properties['ErrorId']
        if ($null -ne $errProp -and $null -ne $errProp.Value -and [int]$errProp.Value -ne 0) {
            $msgProp = $item.PSObject.Properties['ErrorString']
            $msg = if ($null -ne $msgProp) { [string]$msgProp.Value } else { '' }
            $details = Get-CertSvcRecentErrors
            throw "Install-AdcsCertificationAuthority failed (ErrorId=$($errProp.Value)): $msg$details"
        }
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
            throw "Certificate Services (CertSvc) stopped unexpectedly after startup.$details"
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

function Invoke-Certutil([string[]] $Arguments, [switch] $IncludeEventLogOnError) {
    $output = & certutil.exe @Arguments 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0) {
        $details = if ($IncludeEventLogOnError) { Get-CertSvcRecentErrors } else { '' }
        throw "certutil $($Arguments -join ' ') failed with exit $LASTEXITCODE. $output$details"
    }
}

if (-not $Lab) {
    throw 'Refusing to continue. Read this script, then pass -Lab if this computer is an isolated lab machine.'
}

$configDn = $null
if (-not [string]::IsNullOrWhiteSpace($ForestDnsName)) {
    $label = '[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?'
    if ($ForestDnsName -notmatch "^$label(\.$label)+$") {
        throw 'Refusing to continue. -ForestDnsName must be a DNS name such as lab.example. No CA was installed.'
    }
    $configDn = 'CN=Configuration,' + ((($ForestDnsName.Split('.')) | ForEach-Object { 'DC=' + $_ }) -join ',')
}

$httpBase = $null
if (-not [string]::IsNullOrWhiteSpace($HttpBaseUrl)) {
    $parsed = $null
    if (-not [Uri]::TryCreate($HttpBaseUrl, [UriKind]::Absolute, [ref]$parsed) -or $parsed.Scheme -ne 'http') {
        throw 'Refusing to continue. -HttpBaseUrl must be an absolute http:// URL, such as http://pki.lab.example/pki. CRLs are published over plain HTTP. No CA was installed.'
    }
    $httpBase = $HttpBaseUrl.TrimEnd('/')
}

$computer = Get-CimInstance -ClassName Win32_ComputerSystem
if ($computer.PartOfDomain) {
    throw "Refusing to continue. $($computer.Name) is joined to $($computer.Domain). An offline root stays off the domain. Use a workgroup lab machine for the root, and the domain-joined machine for the enterprise CA. No CA was installed."
}

if (Test-CaConfigured) {
    throw 'Refusing to continue. A certification authority is already configured on this computer. No CA was changed.'
}

$crypto = Get-LabCaCrypto $KeyAlgorithm
Assert-ProviderAvailable $crypto

if ($null -eq $configDn -and $null -eq $httpBase) {
    Write-Warning 'Neither -ForestDnsName nor -HttpBaseUrl was given. Certificates this root issues will not carry a reachable CRL location, and revocation checking of an enterprise CA under this root will fail.'
    $answer = Read-Host 'Type CONTINUE to install a root without a reachable CRL location'
    if ($answer -cne 'CONTINUE') {
        throw 'No CA was installed.'
    }
}

Write-Host "LAB ONLY. This installs a standalone root CA named '$CACommonName' with $KeyAlgorithm ($($crypto.Hash)) on workgroup machine $($computer.Name). It does not install the enterprise CA. PKI Foundry for AD CS is not running this script."
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. No CA was installed.'
}

if ($ExpectedHost) {
    $eventRecord = New-LabEvent 'root' $CACommonName $KeyStorageProvider
    $eventPath = Join-Path (Get-Location).ProviderPath ('ca-root-' + $eventRecord.eventId)
    Write-LabEvent ($eventPath + '.started.json') $eventRecord
}

$feature = Install-WindowsFeature -Name ADCS-Cert-Authority -IncludeManagementTools
if ([string]$feature.RestartNeeded -eq 'Yes') {
    throw 'The certification authority role needs a reboot before it can be configured. Reboot this lab machine yourself, then run this script again. This script did not restart the computer.'
}

Import-Module ADCSDeployment
Write-LabCaPolicy $crypto ([bool]$IssuesSubordinate)
$installResult = Install-AdcsCertificationAuthority -CAType StandaloneRootCA -CACommonName $CACommonName -CryptoProviderName $crypto.Provider -KeyLength $crypto.KeyLength -HashAlgorithmName $crypto.Hash -ValidityPeriod Years -ValidityPeriodUnits $ValidityYears -Force
Assert-CaInstallSucceeded $installResult
if ($ExpectedHost) {
    $installedCert = Get-LabInstalledCertificate
    try { Complete-LabEvent $eventRecord ($eventPath + '.json') $installedCert }
    finally { $installedCert.Dispose() }
}

$rootSlug = if ([string]::IsNullOrWhiteSpace($FilePrefix)) {
    ($CACommonName.ToLowerInvariant() -replace '[^a-z0-9]+', '-').Trim('-')
} else {
    ($FilePrefix.ToLowerInvariant() -replace '[^a-z0-9]+', '-').Trim('-')
}
if ([string]::IsNullOrWhiteSpace($rootSlug)) { $rootSlug = 'root-ca' }
if ($rootSlug.Length -gt 48) { $rootSlug = $rootSlug.Substring(0, 48).TrimEnd('-') }

$certEnroll = Join-Path $env:windir 'system32\CertSrv\CertEnroll'
$cdp = New-Object 'System.Collections.Generic.List[string]'
$aia = New-Object 'System.Collections.Generic.List[string]'
$cdp.Add("1:$certEnroll\$rootSlug%8%9.crl")
$aia.Add("1:$certEnroll\$rootSlug%4.crt")
# Place HTTP FIRST (ahead of LDAP) using space-free URLs without %1_ internal server hostname leakage.
if ($null -ne $httpBase) {
    $cdp.Add("2:$httpBase/$rootSlug%8%9.crl")
    $aia.Add("2:$httpBase/$rootSlug%4.crt")
}
if ($null -ne $configDn) {
    $cdp.Add('10:ldap:///CN=%7%8,CN=%2,CN=CDP,CN=Public Key Services,CN=Services,%6%10')
    $aia.Add('2:ldap:///CN=%7,CN=AIA,CN=Public Key Services,CN=Services,%6%11')
}

# certutil -setreg turns a literal \n into the separator between REG_MULTI_SZ entries.
if ($null -ne $configDn) { Invoke-Certutil @('-setreg', 'CA\DSConfigDN', $configDn) }
Invoke-Certutil @('-setreg', 'CA\CRLPublicationURLs', ($cdp -join '\n'))
Invoke-Certutil @('-setreg', 'CA\CACertPublicationURLs', ($aia -join '\n'))
Invoke-Certutil @('-setreg', 'CA\CRLPeriodUnits', ([string]$CrlPeriodWeeks))
Invoke-Certutil @('-setreg', 'CA\CRLPeriod', 'Weeks')
Invoke-Certutil @('-setreg', 'CA\CRLOverlapPeriodUnits', ([string]$CrlOverlapWeeks))
Invoke-Certutil @('-setreg', 'CA\CRLOverlapPeriod', 'Weeks')
Invoke-Certutil @('-setreg', 'CA\CRLDeltaPeriodUnits', '0')
Invoke-Certutil @('-setreg', 'CA\ValidityPeriodUnits', ([string]$IssuedValidityYears))
Invoke-Certutil @('-setreg', 'CA\ValidityPeriod', 'Years')
# The root certificate stays able to sign the one issuing CA in the design. The issuing
# certificate is born with path length 0, so that CA cannot sign another subordinate.
if ($IssuesSubordinate) { Invoke-Certutil @('-setreg', 'Policy\CAPathLength', '1') }

Restart-Service -Name CertSvc
Wait-LabCertSvcReady -TimeoutSeconds 30
Invoke-Certutil @('-crl') -IncludeEventLogOnError

$rootCert = Get-ChildItem -LiteralPath $certEnroll -Filter '*.crt' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
$displayRootCert = $null
if ($null -ne $rootCert) {
    $slugCert = Join-Path $certEnroll "$rootSlug.crt"
    if (-not [string]::Equals($rootCert.FullName, $slugCert, [StringComparison]::OrdinalIgnoreCase)) {
        Copy-Item -LiteralPath $rootCert.FullName -Destination $slugCert -Force
    }
    $displayRootCert = $slugCert
}
$rootCrl = Get-ChildItem -LiteralPath $certEnroll -Filter '*.crl' | Sort-Object LastWriteTime -Descending | Select-Object -First 1

# Add Public Users Desktop shortcuts for CA Administrators on Desktop Experience (skipped on Server Core).
$installType = (Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion' -Name InstallationType -ErrorAction SilentlyContinue).InstallationType
$publicDesktop = Join-Path $env:PUBLIC 'Desktop'
if ([string]$installType -ne 'Server Core' -and (Test-Path -LiteralPath $publicDesktop)) {
    try {
        $shell = New-Object -ComObject WScript.Shell
        $sys32 = Join-Path $env:SystemRoot 'System32'
        $mmc = Join-Path $sys32 'mmc.exe'
        $work = if ([string]::IsNullOrWhiteSpace($WorkDir)) { (Get-Location).ProviderPath } else { $WorkDir.TrimEnd('\') }
        foreach ($sc in @(
            @{ Name = 'Certification Authority (certsrv.msc)'; Target = $mmc; Args = "`"$(Join-Path $sys32 'certsrv.msc')`""; Check = (Join-Path $sys32 'certsrv.msc') },
            @{ Name = 'CertEnroll Folder';                     Target = $certEnroll; Args = ''; Check = $certEnroll },
            @{ Name = 'PKI Foundry Working Folder';            Target = $work; Args = ''; Check = $work }
        )) {
            if (-not (Test-Path -LiteralPath $sc.Check)) { continue }
            $lnk = $shell.CreateShortcut((Join-Path $publicDesktop ($sc.Name + '.lnk')))
            $lnk.TargetPath = $sc.Target
            if (-not [string]::IsNullOrWhiteSpace($sc.Args)) { $lnk.Arguments = $sc.Args }
            $lnk.Save()
        }
        Write-Host "Added CA admin shortcuts to Public Desktop ($publicDesktop)."
    } catch {
        Write-Warning "Could not create Public Desktop shortcuts: $($_.Exception.Message)"
    }
}

Write-Host ''
Write-Host 'The lab standalone root CA is configured and its first CRL is published.'
if ($null -ne $displayRootCert) { Write-Host "Root certificate: $displayRootCert" }
if ($null -ne $rootCrl) { Write-Host "Root CRL:         $($rootCrl.FullName)" }
Write-Host "Root server name: $($env:COMPUTERNAME)"
Write-Host 'Carry both files to the enterprise CA machine. Its install run takes them as -RootCertificate, -RootCrl, and -RootServerName.'
Write-Host 'To issue the enterprise CA request on this root, use Approve-LabSubordinateRequest.ps1 from this folder.'
Write-Host 'This script did not restart the computer.'
