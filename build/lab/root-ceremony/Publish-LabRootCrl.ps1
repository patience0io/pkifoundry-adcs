<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It revokes the rehearsal's sample certificate and signs a new CRL on the root.
Run it on the rehearsal root CA, after the root signed the sample request.

1. Save this file in C:\PkiFoundry on the root and compare its hash with the one PKI Foundry for AD CS shows:

   Get-FileHash C:\PkiFoundry\Publish-LabRootCrl.ps1 -Algorithm SHA256

2. Open an elevated Windows PowerShell session and sign the CRL:

   Set-Location C:\PkiFoundry
   .\Publish-LabRootCrl.ps1 -Lab -CertificateFile C:\PkiFoundry\sample-issuing.cer -CrlFile C:\PkiFoundry\sample-root.crl

3. Write the CRL's dates and SHA-256 on the ceremony sheet.

This script does not copy the CRL anywhere. In production you carry it to the publication point.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Revoke one sample certificate on a lab standalone root and sign a CRL that lists it. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  An offline root is started a few times a year to sign a CRL. This script practices that:
    certutil -revoke   revokes the sample certificate, reason 5 (cessation of operation)
    certutil -CRL      signs a new CRL
    certutil -getcrl   writes that CRL to -CrlFile
  Then it reads the CRL and stops unless it lists the sample certificate.

  It refuses on a domain-joined computer, on a CA that is not a standalone root, and for a
  certificate this CA did not issue. It revokes no other certificate and does not restart anything.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [switch] $Lab,

    [Parameter(Mandatory = $true)]
    [string] $CertificateFile,

    [Parameter(Mandatory = $true)]
    [string] $CrlFile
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

function Invoke-Native([string] $Exe, [string[]] $Arguments) {
    $output = & $Exe @Arguments 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0) {
        throw "$Exe $($Arguments -join ' ') failed with exit $LASTEXITCODE. $output"
    }
    return $output
}

# BEGIN CRL listing check
function Test-CrlLists([string] $Dump, [string] $Serial) {
    $want = $Serial.TrimStart('0')
    foreach ($match in [regex]::Matches($Dump, '(?im)^\s*Serial Number:\s*([0-9a-f ]+?)\s*$')) {
        if ($match.Groups[1].Value.Replace(' ', '').TrimStart('0') -ieq $want) { return $true }
    }
    return $false
}
# END CRL listing check

if (-not $Lab) {
    Refuse 'Read this script, then pass -Lab if this computer is an isolated lab root.'
}
$CertificateFile = Resolve-LabPath $CertificateFile
$CrlFile = Resolve-LabPath $CrlFile
if (-not (Test-Path -LiteralPath $CertificateFile -PathType Leaf)) { Refuse "The certificate was not found: $CertificateFile" }
if (Test-Path -LiteralPath $CrlFile) { Refuse "$CrlFile already exists. Choose a new -CrlFile path." }
if ((Get-CimInstance -ClassName Win32_ComputerSystem).PartOfDomain) { Refuse 'This computer is joined to a domain. This is for the workgroup rehearsal root.' }

$base = 'HKLM:\SYSTEM\CurrentControlSet\Services\CertSvc\Configuration'
$caName = ''
if (Test-Path -LiteralPath $base) { $caName = [string](Get-ItemProperty -LiteralPath $base).Active }
if ([string]::IsNullOrWhiteSpace($caName)) { Refuse 'No certification authority is configured on this computer.' }
if ([int](Get-ItemProperty -LiteralPath (Join-Path $base $caName) -Name CAType).CAType -ne 3) { Refuse 'The CA on this computer is not a standalone root.' }

$certificate = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2 $CertificateFile
try {
    $serial = $certificate.SerialNumber
    $subject = $certificate.Subject
    $issuer = $certificate.GetNameInfo('SimpleName', $true)
} finally {
    $certificate.Dispose()
}
if ($issuer -ine $caName) { Refuse "'$issuer' issued that certificate, not this computer's CA '$caName'." }

$config = $env:COMPUTERNAME + '\' + $caName
Write-Host "LAB ONLY. This revokes $subject (serial $serial) on '$caName' and signs a new CRL."
Write-Host 'Revoking for this reason cannot be undone. PKI Foundry for AD CS is not running this script.'
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. Nothing was changed.'
}

Invoke-Native 'certutil.exe' @('-config', $config, '-revoke', $serial, '5') | Out-Null
Invoke-Native 'certutil.exe' @('-config', $config, '-CRL') | Out-Null
$folder = Split-Path -Parent $CrlFile
if (-not (Test-Path -LiteralPath $folder)) { New-Item -ItemType Directory -Force -Path $folder | Out-Null }
Invoke-Native 'certutil.exe' @('-config', $config, '-getcrl', $CrlFile) | Out-Null
$dump = Invoke-Native 'certutil.exe' @('-dump', $CrlFile)
if (-not (Test-CrlLists $dump $serial)) {
    Write-Host $dump
    throw "STOP. The certificate was revoked and a CRL was signed, but the CRL does not list serial $serial. Do not record this step. Write down what happened as an issue."
}

Write-Host ''
$dump -split '\r?\n' | Where-Object { $_ -match '^\s*(ThisUpdate|NextUpdate|CRL Entries):' } | ForEach-Object { Write-Host $_.Trim() }
Write-Host ('SHA-256: ' + (Get-FileHash -LiteralPath $CrlFile -Algorithm SHA256).Hash)
Write-Host "OK. '$caName' signed a CRL that lists the sample certificate. It is at $CrlFile." -ForegroundColor Green
Write-Host 'Write the dates and the hash on the ceremony sheet.'
