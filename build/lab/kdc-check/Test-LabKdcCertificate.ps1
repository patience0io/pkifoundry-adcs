<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It is a read-only check of one lab domain controller:
the certificate the KDC uses for smart card logon and Windows Hello for Business key trust or
certificate trust, the chain behind it, the CRL it names, and the root in NTAuth.

1. Save this file in C:\PkiFoundry on each lab domain controller. Compare the file hash with the one
   PKI Foundry for AD CS shows:

   Get-FileHash C:\PkiFoundry\Test-LabKdcCertificate.ps1 -Algorithm SHA256

2. Run it in an elevated Windows PowerShell session on each domain controller:

   .\Test-LabKdcCertificate.ps1 -Lab

3. Type CONFIRM when asked. Every line that starts with FAIL names what to fix. The script
   changes nothing.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Read-only check of a domain controller's KDC certificate, chain, CRL and NTAuth. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  Microsoft's Windows Hello for Business on-premises guides ask for a domain controller certificate
  with KDC Authentication (1.3.6.1.5.2.3.5) and the domain controller's DNS name, from a CA whose
  root is in NTAuth, with a CRL the clients can reach. Smart card logon checks the same certificate.
  The lab's Kerberos Authentication template issues it by auto-enrollment.

  The check reads LocalMachine\My, runs certutil -verify -urlfetch on the newest KDC certificate,
  which fetches the AIA and the CRL the certificate names, and reads the enterprise NTAuth store. It
  does not enroll, delete or publish anything.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [switch] $Lab
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$kdcAuthentication = '1.3.6.1.5.2.3.5'
$serverAuthentication = '1.3.6.1.5.5.7.3.1'

function Refuse([string] $Why) {
    throw "Refusing to continue. $Why Nothing was changed."
}

if (-not $Lab) {
    Refuse 'Read this script, then pass -Lab if this computer is an isolated lab domain controller.'
}

$computer = Get-CimInstance -ClassName Win32_ComputerSystem
if ($computer.DomainRole -lt 4) {
    Refuse "$($computer.Name) is not a domain controller."
}
Write-Host 'LAB ONLY. PKI Foundry for AD CS is not running this script. This check changes nothing.'
$typed = Read-Host 'Type CONFIRM to run the check'
if ($typed.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. Nothing was checked.'
}

$fqdn = "$($computer.Name).$($computer.Domain)"
$failures = 0
function Report([bool] $Ok, [string] $Text) {
    if ($Ok) {
        Write-Host "PASS  $Text"
    }
    else {
        Write-Host "FAIL  $Text" -ForegroundColor Yellow
        $script:failures++
    }
}

$now = Get-Date
$candidates = @(Get-ChildItem Cert:\LocalMachine\My | Where-Object {
        $_.HasPrivateKey -and $_.NotAfter -gt $now -and
        (@($_.EnhancedKeyUsageList | ForEach-Object { $_.ObjectId }) -contains $kdcAuthentication)
    } | Sort-Object NotAfter -Descending)
Report ($candidates.Count -gt 0) 'A current certificate with KDC Authentication and its private key is in the computer store.'
if ($candidates.Count -eq 0) {
    Write-Host 'Run certutil -pulse and check that the Kerberos Authentication template is published and auto-enrolled.'
    exit 1
}

$certificate = $candidates[0]
$ekus = @($certificate.EnhancedKeyUsageList | ForEach-Object { $_.ObjectId })
$names = @($certificate.DnsNameList | ForEach-Object { [string]$_.Unicode })
Write-Host "      $($certificate.Subject), issued by $($certificate.Issuer), valid until $($certificate.NotAfter), $($certificate.Thumbprint)"
Report ($names -contains $fqdn) "Its DNS names include $fqdn."
Report ($ekus -contains $serverAuthentication) 'It has Server Authentication, for LDAPS.'

$template = $certificate.Extensions | Where-Object { $_.Oid.Value -eq '1.3.6.1.4.1.311.21.7' } | ForEach-Object { $_.Format($false) }
if ($null -ne $template) { Write-Host "      Template: $template" }

$file = Join-Path $env:TEMP 'lab-kdc-check.cer'
[IO.File]::WriteAllBytes($file, $certificate.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Cert))
$verify = & certutil.exe -verify -urlfetch $file 2>&1 | Out-String
Remove-Item -Path $file -Force
$revocationOk = $verify -match 'Leaf certificate revocation check passed'
$chainOk = $verify -notmatch 'CERT_TRUST_IS_UNTRUSTED_ROOT|CERT_TRUST_IS_PARTIAL_CHAIN|CERT_TRUST_IS_NOT_TIME_VALID'
Report $chainOk 'The chain builds to a trusted root and every certificate is in date.'
Report $revocationOk 'The CRL the certificate names was fetched and the certificate is not revoked.'
if (-not ($chainOk -and $revocationOk)) {
    Write-Host '      certutil -verify -urlfetch said:'
    $verify -split "`r?`n" | Where-Object { $_ -match 'CERT_TRUST|revocation|CRL|ERROR|Error' } | Select-Object -First 12 | ForEach-Object { Write-Host "      $_" }
}

$chain = New-Object System.Security.Cryptography.X509Certificates.X509Chain
$chain.ChainPolicy.RevocationMode = [System.Security.Cryptography.X509Certificates.X509RevocationMode]::NoCheck
[void]$chain.Build($certificate)
$issuers = @($chain.ChainElements | Select-Object -Skip 1 | ForEach-Object { $_.Certificate.Thumbprint })
$ntauth = & certutil.exe -enterprise -store NTAuth 2>&1 | Out-String
$ntauthText = ($ntauth -replace '\s', '').ToUpperInvariant()
$inNtAuth = @($issuers | Where-Object { $ntauthText.Contains($_.ToUpperInvariant()) })
Report ($inNtAuth.Count -gt 0) 'The issuing CA is in the enterprise NTAuth store.'

if ($failures -eq 0) {
    Write-Host "$($computer.Name) is ready for smart card logon and Windows Hello for Business key trust or certificate trust."
}
else {
    Write-Host "$failures check(s) failed on $($computer.Name)."
    exit 1
}
