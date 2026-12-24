<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It writes a sample subordinate CA request for a root key ceremony rehearsal.
Run it on the rehearsal root CA, or on any lab computer whose files you can carry to it.

1. Save this file in C:\PkiFoundry and compare its hash with the one PKI Foundry for AD CS shows:

   Get-FileHash C:\PkiFoundry\New-LabSampleRequest.ps1 -Algorithm SHA256

2. Open an elevated Windows PowerShell session and write the request:

   Set-Location C:\PkiFoundry
   .\New-LabSampleRequest.ps1 -Lab -CommonName "Lab Rehearsal Issuing CA" -KeyAlgorithm ECDSA-P384 -RequestFile C:\PkiFoundry\sample-issuing.req

3. Write the SHA-256 it prints on the ceremony sheet. Then sign the request with Approve-LabSubordinateRequest.ps1.
4. On the root, check the certificate the root issued:

   .\New-LabSampleRequest.ps1 -Lab -Check -RequestFile C:\PkiFoundry\sample-issuing.req -CertificateFile C:\PkiFoundry\sample-issuing.cer

The request's private key exists only while this script runs. No CA can ever use the certificate.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Write a sample subordinate CA request, or check the certificate a rehearsal root issued for it. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  A root key ceremony signs a subordinate CA's request. A rehearsal has no subordinate CA, so this
  script stands in for one. It makes a key in memory, writes a PKCS#10 request that asks to be a CA
  with path length 0, and discards the key. Nothing is stored in a certificate or key store.

  The request names the SubCA certificate type, as the request a Windows subordinate CA writes does.

  -Check changes nothing. It confirms that the certificate carries the request's public key, that
  this computer's active CA issued it, and that it is a CA certificate with path length 0.
#>
[CmdletBinding(DefaultParameterSetName = 'Request')]
param(
    [Parameter(Mandatory = $true)]
    [switch] $Lab,

    [Parameter(Mandatory = $true, ParameterSetName = 'Request')]
    [ValidateLength(1, 64)]
    [ValidatePattern('^[A-Za-z0-9 ._()-]+$')]
    [string] $CommonName,

    [Parameter(ParameterSetName = 'Request')]
    [ValidateSet('RSA-3072', 'RSA-4096', 'ECDSA-P256', 'ECDSA-P384', 'ECDSA-P521')]
    [string] $KeyAlgorithm = 'ECDSA-P384',

    [Parameter(Mandatory = $true)]
    [string] $RequestFile,

    [Parameter(Mandatory = $true, ParameterSetName = 'Check')]
    [switch] $Check,

    [Parameter(Mandatory = $true, ParameterSetName = 'Check')]
    [string] $CertificateFile
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

function Refuse([string] $Why) {
    throw "Refusing to continue. $Why Nothing was changed."
}

function Resolve-LabPath([string] $Path) {
    if ([System.IO.Path]::IsPathRooted($Path)) { return [System.IO.Path]::GetFullPath($Path) }
    return [System.IO.Path]::GetFullPath((Join-Path ([string](Get-Location).ProviderPath) $Path))
}

function Get-ActiveCa {
    $root = 'HKLM:\SYSTEM\CurrentControlSet\Services\CertSvc\Configuration'
    if (-not (Test-Path -LiteralPath $root)) { return $null }
    return [string](Get-ItemProperty -LiteralPath $root).Active
}

function New-SampleRequest([string] $Name, [string] $Algorithm) {
    $key = $null
    try {
        $subject = New-Object System.Security.Cryptography.X509Certificates.X500DistinguishedName "CN=$Name"
        if ($Algorithm -like 'RSA-*') {
            $key = New-Object System.Security.Cryptography.RSACng ([int]$Algorithm.Substring(4))
            $request = New-Object System.Security.Cryptography.X509Certificates.CertificateRequest $subject, $key, ([System.Security.Cryptography.HashAlgorithmName]::SHA256), ([System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
        } else {
            $size = [int]$Algorithm.Substring(7)
            $hash = switch ($size) { 256 { 'SHA256' } 384 { 'SHA384' } default { 'SHA512' } }
            $key = New-Object System.Security.Cryptography.ECDsaCng $size
            $request = New-Object System.Security.Cryptography.X509Certificates.CertificateRequest $subject, $key, ([System.Security.Cryptography.HashAlgorithmName]::$hash)
        }
        # CA, with path length 0. Digital signature, certificate signing and CRL signing.
        $request.CertificateExtensions.Add((New-Object System.Security.Cryptography.X509Certificates.X509BasicConstraintsExtension $true, $true, 0, $true))
        $usage = [System.Security.Cryptography.X509Certificates.X509KeyUsageFlags]'DigitalSignature, KeyCertSign, CrlSign'
        $request.CertificateExtensions.Add((New-Object System.Security.Cryptography.X509Certificates.X509KeyUsageExtension $usage, $true))
        # Certificate type name "SubCA", a BMPString, so the root's policy module treats this as a subordinate CA.
        [byte[]]$type = 0x1E, 0x0A, 0x00, 0x53, 0x00, 0x75, 0x00, 0x62, 0x00, 0x43, 0x00, 0x41
        $request.CertificateExtensions.Add((New-Object System.Security.Cryptography.X509Certificates.X509Extension '1.3.6.1.4.1.311.20.2', $type, $false))
        return , $request.CreateSigningRequest()
    } finally {
        if ($null -ne $key) { $key.Dispose() }
    }
}

# BEGIN sample certificate check
function Get-SampleProblems([byte[]] $Request, $Certificate, [string] $CaName) {
    $problems = @()
    $wanted = [BitConverter]::ToString($Certificate.GetPublicKey())
    if (-not [BitConverter]::ToString($Request).Contains($wanted)) {
        $problems += 'The certificate does not carry the public key in the request.'
    }
    if ($Certificate.GetNameInfo('SimpleName', $true) -ine $CaName) {
        $problems += "The issuer is not this computer's active CA, '$CaName'."
    }
    $basic = $Certificate.Extensions | Where-Object { $_.Oid.Value -eq '2.5.29.19' } | Select-Object -First 1
    if ($null -eq $basic -or -not $basic.CertificateAuthority) {
        $problems += 'It is not a CA certificate. The root issued it as an ordinary certificate.'
    } elseif (-not $basic.HasPathLengthConstraint -or $basic.PathLengthConstraint -ne 0) {
        $problems += 'It is a CA certificate without path length 0, so it could sign another CA.'
    }
    return , $problems
}
# END sample certificate check

if (-not $Lab) {
    Refuse 'Read this script, then pass -Lab if this computer is an isolated lab machine.'
}
$RequestFile = Resolve-LabPath $RequestFile

if ($Check) {
    $CertificateFile = Resolve-LabPath $CertificateFile
    foreach ($file in $RequestFile, $CertificateFile) {
        if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { Refuse "The file was not found: $file" }
    }
    $caName = Get-ActiveCa
    if ([string]::IsNullOrWhiteSpace($caName)) { Refuse 'This computer has no certification authority. Run the check on the root.' }
    $certificate = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2 $CertificateFile
    try {
        $certificate | Format-List Subject, Issuer, SerialNumber, NotBefore, NotAfter, Thumbprint | Out-Host
        $problems = Get-SampleProblems ([System.IO.File]::ReadAllBytes($RequestFile)) $certificate $caName
    } finally {
        $certificate.Dispose()
    }
    if ($problems.Count -gt 0) {
        throw ('STOP. ' + ($problems -join ' ') + ' Do not record this step. Write down what happened as an issue.')
    }
    Write-Host "OK. '$caName' signed the sample request as a CA certificate with path length 0." -ForegroundColor Green
    return
}

if (Test-Path -LiteralPath $RequestFile) {
    Refuse "$RequestFile already exists. Choose a new -RequestFile path."
}
if ($null -eq ('System.Security.Cryptography.X509Certificates.CertificateRequest' -as [type])) {
    Refuse 'This needs .NET Framework 4.7.2 or later, which Windows Server 2022 and 2025 include.'
}

Write-Host "LAB ONLY. This writes a sample subordinate CA request for CN=$CommonName ($KeyAlgorithm) to $RequestFile."
Write-Host 'Its private key is made in memory and discarded. PKI Foundry for AD CS is not running this script.'
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. Nothing was changed.'
}

$folder = Split-Path -Parent $RequestFile
if (-not (Test-Path -LiteralPath $folder)) { New-Item -ItemType Directory -Force -Path $folder | Out-Null }
$bytes = New-SampleRequest $CommonName $KeyAlgorithm
$stream = [System.IO.File]::Open($RequestFile, 'CreateNew', 'Write', 'None')
try { $stream.Write($bytes, 0, $bytes.Length) } finally { $stream.Dispose() }

Write-Host ''
Write-Host "Wrote $RequestFile."
Write-Host ('SHA-256: ' + (Get-FileHash -LiteralPath $RequestFile -Algorithm SHA256).Hash)
Write-Host 'Write that hash on the ceremony sheet. The witness compares it before the root signs.'
