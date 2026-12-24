<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It changes the computer and Active Directory: it installs an enterprise subordinate CA.
Run it on the domain-joined lab machine after the standalone root exists. Both runs need an elevated session as an Enterprise Admin.

1. Save this file in C:\PkiFoundry on the domain-joined machine.
2. Compare the file hash with the one PKI Foundry for AD CS shows for this script:

   Get-FileHash C:\PkiFoundry\New-LabEnterpriseSubordinateCa.ps1 -Algorithm SHA256

3. First run writes a request in that folder:

   New-Item -ItemType Directory -Force -Path C:\PkiFoundry | Out-Null; Set-Location C:\PkiFoundry
   .\New-LabEnterpriseSubordinateCa.ps1 -Lab -CACommonName "Lab Issuing CA" -KeyAlgorithm RSA-4096 -RequestFile C:\PkiFoundry\lab-issuing.req

   That run does not publish the default certificate templates on this CA.

4. On the root, run Approve-LabSubordinateRequest.ps1 with that request. Copy three files back into C:\PkiFoundry here:
   the issued certificate, the root certificate (.crt), and the root CRL (.crl). Note the root computer name.
5. Second run publishes the root, installs the issued certificate, and starts the CA:

   .\New-LabEnterpriseSubordinateCa.ps1 -Lab -CACommonName "Lab Issuing CA" -IssuedCertificate C:\PkiFoundry\lab-issuing.cer -RootCertificate "C:\PkiFoundry\ROOT01_Lab Root CA.crt" -RootCrl "C:\PkiFoundry\Lab Root CA.crl" -RootServerName ROOT01

6. This script does not restart the computer.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Request, then complete, a lab Enterprise Subordinate CA under a standalone root. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  Request run (-RequestFile): installs the CA role service and writes a request with
  the key algorithm you choose. The CA cannot start until it has a certificate.
  It sets LoadDefaultTemplates=0 in C:\Windows\CAPolicy.inf, so this CA issues none
  of the default certificate templates. The template definitions are still installed
  in Active Directory. A later step can publish the one template it needs.

  Install run (-IssuedCertificate): before certutil -installcert can succeed, this
  machine has to trust the root and be able to check the root's CRL. In the order
  Microsoft's two-tier lab guide uses, this run:
    1. checks that -RootCertificate is self-signed and that it issued -IssuedCertificate
    2. certutil -dspublish -f <root.crt> RootCA         (forest trust and AIA, needs Enterprise Admin)
    3. certutil -dspublish -f <root.crl> <RootServerName> (the LDAP CDP the root stamps: CN=<CA>,CN=<server>,CN=CDP)
    4. certutil -addstore -f Root <root.crt> and <root.crl> (this machine, without waiting for Group Policy)
    5. certutil -installcert <issued.cer>
    6. Start-Service CertSvc
  If the root was installed without -ForestDnsName, step 3 does not match the root's
  CDP and revocation checking fails. Install the root with -ForestDnsName.

  -KeyAlgorithm values and hashes are the same as the root script. Use the same algorithm
  family as the root unless you are deliberately testing a mixed hierarchy.

  It does not install an enterprise root, web enrollment, or Online Responder, and it
  does not restart the computer.

  The request run writes C:\Windows\CAPolicy.inf before it creates the request, and
  leaves it there for renewal. A copy is left in C:\PkiFoundry. The file does not
  set a path length: the root sets Policy\CAPathLength to 1 before it signs, and the
  issued certificate is born with path length 0. CDP and AIA are left to the root
  as well. Renewal keeps this key length and hash. AlternateSignatureAlgorithm=0
  keeps PKCS#1 v1.5, because RSASSA-PSS is not widely supported. -PolicyUrl adds
  the lab certificate policy. The OID is the sample from Microsoft's CAPolicy.inf
  guide, not an OID registered for this lab. This version does not write the
  practice statement the URL names. The install run does not rewrite the file.
#>
[CmdletBinding(DefaultParameterSetName = 'Request')]
param(
    [Parameter(Mandatory = $true)]
    [ValidateLength(1, 64)]
    [string] $CACommonName,

    [Parameter(Mandatory = $true)]
    [Alias('ConfirmIntent')]
    [switch] $Lab,

    [Parameter(Mandatory = $true, ParameterSetName = 'Request')]
    [ValidateSet('RSA-2048', 'RSA-3072', 'RSA-4096', 'ECDSA-P256', 'ECDSA-P384', 'ECDSA-P521', 'ML-DSA-44', 'ML-DSA-65', 'ML-DSA-87')]
    [string] $KeyAlgorithm,

    [Parameter(Mandatory = $true, ParameterSetName = 'Request')]
    [string] $RequestFile,

    # The signing parent controls the issued term. Keep local renewal guidance aligned.
    [Parameter(ParameterSetName = 'Request')]
    [ValidateRange(1, 20)]
    [int] $IssuingValidityYears = 5,

    [Parameter(ParameterSetName = 'Request')]
    [string] $PolicyUrl,

    [Parameter(Mandatory = $true, ParameterSetName = 'Install')]
    [string] $IssuedCertificate,
    [ValidateRange(1, 20)]
    [int] $PlannedYears,
    [ValidatePattern('^[A-Fa-f0-9]{40}$')]
    [string] $ParentThumbprint,
    [string] $ExpiryLimit,
    [string] $LastSignature,


    [Parameter(Mandatory = $true, ParameterSetName = 'Install')]
    [string] $RootCertificate,

    [Parameter(Mandatory = $true, ParameterSetName = 'Install')]
    [string] $RootCrl,

    [Parameter(Mandatory = $true, ParameterSetName = 'Install')]
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9-]{0,14}$')]
    [string] $RootServerName,

    [ValidatePattern('^[A-Za-z0-9_-]{1,128}$')]
    [string] $PreflightId,
    [Parameter(ParameterSetName = 'Install')]
    [string] $OriginalRequest,
    [string] $ExpectedHost,
    [ValidateSet('csp', 'ksp')]
    [string] $ExpectedApi,
    [string] $ExpectedAlgorithm,
    [string] $KeyStorageProvider = 'Microsoft Software Key Storage Provider',

    [string] $PolicyNotice = 'Certificates from this CA are governed by the published Certification Practice Statement.',

    [string] $WorkDir = ''
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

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

function Confirm-LabRequest([string] $Path, $Certificate, $Record) {
    $saved = [IO.File]::ReadAllText($Path + '.evidence.json') | ConvertFrom-Json
    if ($saved -isnot [pscustomobject] -or $saved.newKeyRequested -isnot [bool] -or
        $saved.priorCaConfigured -isnot [bool] -or
        @($saved.PSObject.Properties | Where-Object { $_.Value -is [array] }).Count) {
        throw 'Malformed request evidence.'
    }
    $original = Get-LabRequestEvidence $Path
    if ($saved.schemaVersion -cne 'ca-key-event.v1' -or $saved.stage -cne 'request' -or
        $saved.eventId -cnotmatch '^[a-f0-9]{32}$' -or -not $saved.completedAt -or
        $saved.newKeyRequested -ne $true -or $saved.priorCaConfigured -ne $false -or
        $saved.preflightId -cne $Record.preflightId -or $saved.host -ine $Record.host -or
        $saved.machineInstance -ne $Record.machineInstance -or $saved.caName -ine $Record.caName -or
        $saved.provider -ine $Record.provider -or $saved.algorithm -ine $Record.algorithm -or
        $saved.api -ine $Record.api -or $saved.requestSha256 -cne $original.digest -or
        $saved.publicKeyId -cne $original.keyId -or
        $original.keyId -cne (Get-LabPublicKeyId $Certificate.RawData)) {
        throw 'Original request, local evidence or issued public key mismatch. Nothing was published or installed.'
    }
    $Record.requestSha256 = $original.digest
    $Record.publicKeyId = $original.keyId
    $Record.certificateId = $Certificate.Thumbprint
    $Record.requestEventId = $saved.eventId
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

function Write-LabCaPolicy($Crypto, [string] $StatementUrl) {
    if (-not [string]::IsNullOrWhiteSpace($StatementUrl)) {
        $parsed = $null
        if (-not [Uri]::TryCreate($StatementUrl, [UriKind]::Absolute, [ref] $parsed) -or ($parsed.Scheme -ne 'http' -and $parsed.Scheme -ne 'https')) {
            throw 'Refusing to continue. -PolicyUrl must be an absolute http:// or https:// URL. No CA was installed.'
        }
    }

    # Path length, CDP, and AIA are not set here. The root sets Policy\CAPathLength to 1
    # before it signs, so this certificate is born with path length 0, and the root
    # stamps the CRL and AIA locations onto it.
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
    $lines.Add("RenewalValidityPeriodUnits=$IssuingValidityYears")
    $lines.Add('CRLDeltaPeriod=Days')
    $lines.Add('CRLDeltaPeriodUnits=0')
    $lines.Add('LoadDefaultTemplates=0')
    if (-not [string]::IsNullOrWhiteSpace($StatementUrl)) {
        $lines.Add('')
        $lines.Add('[PolicyStatementExtension]')
        $lines.Add('Policies=CaPolicy')
        $lines.Add('')
        $lines.Add('[CaPolicy]')
        $lines.Add('OID=1.2.3.4.1455.67.89.5')
        $lines.Add('Notice="' + $PolicyNotice.Replace('"', '') + '"')
        $lines.Add('URL=' + $StatementUrl.Trim())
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

function Get-ConfiguredCaName {
    $key = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('SYSTEM\CurrentControlSet\Services\CertSvc\Configuration')
    if ($null -eq $key) { return $null }
    try {
        $active = [string]$key.GetValue('Active', $null)
        if ([string]::IsNullOrWhiteSpace($active)) { return $null }
        $caKey = $key.OpenSubKey($active)
        if ($null -eq $caKey) { return $active }
        try {
            $common = [string]$caKey.GetValue('CommonName', $null)
            if ([string]::IsNullOrWhiteSpace($common)) { return $active }
            return $common
        } finally { $caKey.Close() }
    } finally { $key.Close() }
}

function Assert-EnterpriseAdmin {
    $groups = @([Security.Principal.WindowsIdentity]::GetCurrent().Groups | ForEach-Object { $_.Value })
    if (@($groups | Where-Object { $_ -match '^S-1-5-21-\d+-\d+-\d+-519$' }).Count -eq 0) {
        throw 'Refusing to continue. This session is not a member of Enterprise Admins. An enterprise CA and the root publication write to the forest configuration partition. Sign in as an Enterprise Admin. Nothing was changed.'
    }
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
            throw "The certificate was installed but Certificate Services (CertSvc) stopped unexpectedly.$details"
        }
        if ($svc.Status -eq 'Running') {
            $pingOut = & certutil.exe -ping 2>&1 | Out-String
            if ($LASTEXITCODE -eq 0) { return }
            $lastPing = $pingOut.Trim()
        }
        Start-Sleep -Seconds 1
    }
    $svcFinal = Get-Service -Name CertSvc -ErrorAction SilentlyContinue
    $statusText = if ($null -ne $svcFinal) { [string]$svcFinal.Status } else { 'Missing' }
    $details = Get-CertSvcRecentErrors
    throw "The certificate was installed, but Certificate Services (CertSvc, status: $statusText) did not answer certutil -ping within $TimeoutSeconds seconds. Last ping output: $lastPing$details"
}

function Invoke-Certutil([string[]] $Arguments) {
    $output = & certutil.exe @Arguments 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0) {
        throw "certutil $($Arguments -join ' ') failed with exit $LASTEXITCODE. $output"
    }
}

if (-not $Lab) {
    throw 'Refusing to continue. Read this script, then pass -Lab if this computer is an isolated lab machine.'
}

$computer = Get-CimInstance -ClassName Win32_ComputerSystem
if (-not $computer.PartOfDomain) {
    throw "Refusing to continue. $($computer.Name) is not joined to a domain. The enterprise CA belongs on the directory lab, not on the workgroup root. No CA was installed."
}
Assert-EnterpriseAdmin
$configuredName = Get-ConfiguredCaName

if ($PSCmdlet.ParameterSetName -eq 'Install') {
    if ($null -eq $configuredName) {
        throw 'Refusing to continue. This computer does not have a pending certification authority. Run this script with -RequestFile first. No CA was changed.'
    }
    if ($configuredName -ine $CACommonName) {
        throw "Refusing to continue. The CA configured on this computer is '$configuredName', not '$CACommonName'. No CA was changed."
    }

    $IssuedCertificate = Resolve-LabPath $IssuedCertificate
    $RootCertificate = Resolve-LabPath $RootCertificate
    $RootCrl = Resolve-LabPath $RootCrl
    foreach ($path in @($IssuedCertificate, $RootCertificate, $RootCrl)) {
        if (-not (Test-Path -LiteralPath $path)) {
            throw "Refusing to continue. $path was not found. No CA was changed."
        }
    }

    if ($ExpectedHost) {
        if (-not $OriginalRequest) { throw 'Use the original local request and its evidence file.' }
        $OriginalRequest = Resolve-LabPath $OriginalRequest
        $eventRecord = New-LabEvent 'completion' $CACommonName $KeyStorageProvider
        $eventPath = $IssuedCertificate + '.' + $eventRecord.eventId
    }
    $root = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($RootCertificate)
    $issued = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($IssuedCertificate)
    if ($ExpectedHost) {
        $provider = (Get-ItemProperty -LiteralPath ('HKLM:\SYSTEM\CurrentControlSet\Services\CertSvc\Configuration\' + $configuredName + '\CSP') -Name Provider).Provider
        if ($provider -ine $KeyStorageProvider) { throw 'The pending CA uses a different provider.' }
        $oid = $issued.PublicKey.Oid.Value
        if ($ExpectedAlgorithm -like 'RSA-*') {
            if ($oid -ne '1.2.840.113549.1.1.1' -or $issued.PublicKey.Key.KeySize -ne [int]$ExpectedAlgorithm.Substring(4)) {
                throw 'The issued RSA key does not match the reviewed parameters.'
            }
        } elseif ($ExpectedAlgorithm -like 'ECDSA-*') {
            $curve = [BitConverter]::ToString($issued.PublicKey.EncodedParameters.RawData)
            $expectedCurve = @{ 'ECDSA-P256' = '06-08-2A-86-48-CE-3D-03-01-07'; 'ECDSA-P384' = '06-05-2B-81-04-00-22'; 'ECDSA-P521' = '06-05-2B-81-04-00-23' }
            if ($oid -ne '1.2.840.10045.2.1' -or $curve -ne $expectedCurve[$ExpectedAlgorithm]) {
                throw 'The issued ECDSA key does not match the reviewed curve.'
            }
        } else {
            $expectedOid = @{ 'ML-DSA-44' = '2.16.840.1.101.3.4.3.17'; 'ML-DSA-65' = '2.16.840.1.101.3.4.3.18'; 'ML-DSA-87' = '2.16.840.1.101.3.4.3.19' }
            if ($oid -ne $expectedOid[$ExpectedAlgorithm]) { throw 'The issued key does not match the reviewed algorithm.' }
        }
    }
    if ($PlannedYears) { Test-LabIssuedTerm $root $issued $CACommonName }
    if ($root.Subject -ne $root.Issuer) {
        throw "Refusing to continue. $RootCertificate is not self-signed, so it is not the root. No CA was changed."
    }
    if ($issued.Issuer -ne $root.Subject) {
        throw "Refusing to continue. $IssuedCertificate was issued by '$($issued.Issuer)', not by the root '$($root.Subject)'. No CA was changed."
    }

    Write-Host "LAB ONLY. This publishes the root '$($root.Subject)' and its CRL to $($computer.Domain), trusts them on this machine, installs the certificate for '$CACommonName', and starts Certificate Services. PKI Foundry for AD CS is not running this script."
    $confirm = Read-Host 'Type CONFIRM to continue'
    if ($confirm.Trim() -ine 'CONFIRM') {
        throw 'Confirmation did not match. No CA was changed.'
    }

    $issuedLock = $null
    try {
        if ($ExpectedHost) {
            $issuedLock = [IO.File]::Open($IssuedCertificate, 'Open', 'Read', 'Read')
            $current = [Security.Cryptography.X509Certificates.X509Certificate2]::new($IssuedCertificate)
            try {
                if ($current.Thumbprint -ne $issued.Thumbprint) { throw 'Certificate changed since review.' }
            } finally { $current.Dispose() }
        }
        if ($ExpectedHost) {
            Confirm-LabRequest $OriginalRequest $issued $eventRecord
            Write-LabEvent ($eventPath + '.started.json') $eventRecord
        }
        Invoke-Certutil @('-f', '-dspublish', $RootCertificate, 'RootCA')
        Invoke-Certutil @('-f', '-dspublish', $RootCrl, $RootServerName)
        Invoke-Certutil @('-f', '-addstore', 'Root', $RootCertificate)
        Invoke-Certutil @('-f', '-addstore', 'Root', $RootCrl)
        Invoke-Certutil @('-installcert', $IssuedCertificate)
    } finally { if ($issuedLock) { $issuedLock.Dispose() } }
    Start-Service -Name CertSvc
    Wait-LabCertSvcReady -TimeoutSeconds 30
    if ($ExpectedHost) {
        $installedCert = Get-LabInstalledCertificate
        try { Complete-LabEvent $eventRecord ($eventPath + '.json') $installedCert }
        finally { $installedCert.Dispose() }
    }

    Write-Host 'The lab enterprise subordinate CA is running.'
    # Add Public Users Desktop shortcuts for CA Administrators on Desktop Experience (skipped on Server Core).
    $installType = (Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion' -Name InstallationType -ErrorAction SilentlyContinue).InstallationType
    $publicDesktop = Join-Path $env:PUBLIC 'Desktop'
    if ([string]$installType -ne 'Server Core' -and (Test-Path -LiteralPath $publicDesktop)) {
        try {
            $shell = New-Object -ComObject WScript.Shell
            $sys32 = Join-Path $env:SystemRoot 'System32'
            $mmc = Join-Path $sys32 'mmc.exe'
            $certEnroll = Join-Path $sys32 'CertEnroll'
            $work = if ([string]::IsNullOrWhiteSpace($WorkDir)) { (Get-Location).ProviderPath } else { $WorkDir.TrimEnd('\') }
            foreach ($sc in @(
                @{ Name = 'Enterprise PKI (pkiview.msc)';          Target = $mmc; Args = "`"$(Join-Path $sys32 'pkiview.msc')`"";  Check = (Join-Path $sys32 'pkiview.msc') },
                @{ Name = 'Certification Authority (certsrv.msc)'; Target = $mmc; Args = "`"$(Join-Path $sys32 'certsrv.msc')`"";  Check = (Join-Path $sys32 'certsrv.msc') },
                @{ Name = 'Certificate Templates (certtmpl.msc)';  Target = $mmc; Args = "`"$(Join-Path $sys32 'certtmpl.msc')`""; Check = (Join-Path $sys32 'certtmpl.msc') },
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

    Write-Host "Check the chain and revocation with: certutil -verify -urlfetch `"$IssuedCertificate`""
    Write-Host 'Run Get-AdcsCaSummary.ps1 on this machine to collect evidence of what was built. This script did not restart the computer.'
    return
}

if ($null -ne $configuredName) {
    throw "Refusing to continue. A certification authority ('$configuredName') is already configured on this computer. Use the install run with -IssuedCertificate, or leave this CA unchanged."
}

$crypto = Get-LabCaCrypto $KeyAlgorithm
Assert-ProviderAvailable $crypto

$RequestFile = Resolve-LabPath $RequestFile
if (Test-Path -LiteralPath $RequestFile) {
    throw 'Refusing to continue. The request file already exists. Choose a new -RequestFile path. No CA was installed.'
}
$requestDirectory = Split-Path -Parent $RequestFile
if (-not [string]::IsNullOrWhiteSpace($requestDirectory) -and -not (Test-Path -LiteralPath $requestDirectory)) {
    throw 'Refusing to continue. The request folder does not exist. No CA was installed.'
}

Write-Host "LAB ONLY. This requests an Enterprise Subordinate CA named '$CACommonName' with $KeyAlgorithm ($($crypto.Hash)) on $($computer.Domain). It is not the standalone root. PKI Foundry for AD CS is not running this script."
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. No CA was installed.'
}

if ($ExpectedHost) {
    $eventRecord = New-LabEvent 'request' $CACommonName $KeyStorageProvider
    $eventPath = $RequestFile + '.evidence.json'
    if (Test-Path -LiteralPath $eventPath) { throw 'Preserve previous request evidence. Choose a fresh request path.' }
    Write-LabEvent ($RequestFile + '.' + $eventRecord.eventId + '.started.json') $eventRecord
}
$feature = Install-WindowsFeature -Name ADCS-Cert-Authority -IncludeManagementTools
if ([string]$feature.RestartNeeded -eq 'Yes') {
    throw 'The certification authority role needs a reboot before it can be configured. Reboot this lab machine yourself, then run this script again. This script did not restart the computer.'
}

Import-Module ADCSDeployment
Write-LabCaPolicy $crypto $PolicyUrl
# LoadDefaultTemplates=0 in C:\Windows\CAPolicy.inf keeps the CA's issuance list empty at install.
$installResult = Install-AdcsCertificationAuthority -CAType EnterpriseSubordinateCA -CACommonName $CACommonName -CryptoProviderName $crypto.Provider -KeyLength $crypto.KeyLength -HashAlgorithmName $crypto.Hash -OutputCertRequestFile $RequestFile -Force
Assert-CaInstallSucceeded $installResult
if ($ExpectedHost) {
    $original = Get-LabRequestEvidence $RequestFile
    $eventRecord.requestSha256 = $original.digest
    $eventRecord.publicKeyId = $original.keyId
    Complete-LabEvent $eventRecord $eventPath $null
    Write-Host ('Record this request SHA-256 separately for the root ceremony: ' + $original.digest)
    Write-Host 'Keep the request and its evidence JSON here until installation is complete.'
}
# The definitions belong in Active Directory even when this CA issues none of them.
# A later step publishes the one template it needs. This command does not add any to the CA.
Invoke-Certutil @('-installdefaulttemplates')
Write-Host "The request was written to $RequestFile. This CA publishes no default certificate templates. Issue the request on the root with Approve-LabSubordinateRequest.ps1, then run this script again with -IssuedCertificate, -RootCertificate, -RootCrl, and -RootServerName. This script did not restart the computer."
