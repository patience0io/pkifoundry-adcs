<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It enrolls one code signing certificate from the
lab's ML-DSA hierarchy, shows its chain and signature algorithms, checks the chain and its CRLs, and
signs a test script with it.

1. Save this file in D:\PkiFoundry on the lab test computer Foundry names. Compare the file hash
   with the one PKI Foundry for AD CS shows:

   Get-FileHash D:\PkiFoundry\Test-LabMlDsaChain.ps1 -Algorithm SHA256

2. Sign in as a Domain Admin (the template keeps the inbox Enroll rights), open Windows PowerShell as
   an administrator, and run the command Foundry shows, such as:

   Set-Location D:\PkiFoundry
   .\Test-LabMlDsaChain.ps1 -Lab -TemplateName "P0 Lab - Code Signing (ML-DSA-44)"

3. Type the template name again when asked. Lines that start with FAIL name what to look at.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Enroll from the lab's ML-DSA hierarchy and check the chain. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  The certificate comes from the ML-DSA enterprise CA, the CA that publishes the template. Under
  Microsoft's Pure ML-DSA pilot, the leaf key is ML-DSA-44, signed by the ML-DSA-65 issuing CA under
  the ML-DSA-87 root. The script prints each certificate in the chain with its key and signature
  algorithm, runs certutil -verify -urlfetch, which fetches the AIA, CRLs, and PQC OCSP responder
  the certificates name, and then signs D:\PkiFoundry\Signed-MlDsa.ps1 with Set-AuthenticodeSignature.

  Windows needs the ML-DSA update to build or verify an ML-DSA chain. On a computer without it the
  chain does not build, and the script says so. Code signing over an ML-DSA chain is a lab test:
  whether a given Windows feature accepts the signature is what the test is for.

  The certificate stays in Cert:\CurrentUser\My, where you can remove it after the test. The script
  changes nothing else and does not restart the computer.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [switch] $Lab,

    [Parameter(Mandatory = $true)]
    [ValidateLength(1, 64)]
    [string] $TemplateName,

    [string] $WorkDir = '',

    # Optional: enroll the certificate and verify the chain + revocation only (without signing a script yet).
    [switch] $EnrollOnly,

    # Optional: sign a test script with the previously enrolled certificate and inspect the Authenticode signature.
    [switch] $SignVerify
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

function Refuse([string] $Why) {
    throw "Refusing to continue. $Why Nothing was changed."
}

if (-not $Lab) {
    Refuse 'Read this script, then pass -Lab if this computer is in an isolated lab domain.'
}

$computer = Get-CimInstance -ClassName Win32_ComputerSystem
if (-not $computer.PartOfDomain) {
    Refuse "$($computer.Name) is not joined to a domain."
}
if ([string]::Equals($env:USERDOMAIN, $computer.Name, [System.StringComparison]::OrdinalIgnoreCase)) {
    Refuse "You are signed in as local account '$env:USERDOMAIN\$env:USERNAME'. Enrolling a user certificate from Active Directory requires a domain account (sign in to $($computer.Name) as a Domain Admin in $($computer.Domain))."
}

$baseDir = if ([string]::IsNullOrWhiteSpace($WorkDir)) { (Get-Location).ProviderPath } else { $WorkDir.TrimEnd('\') }
New-Item -ItemType Directory -Force -Path $baseDir | Out-Null
$thumbFile = Join-Path $baseDir 'Signed-MlDsa.thumbprint.txt'

if ($EnrollOnly -and $SignVerify) {
    Refuse 'Pass -EnrollOnly or -SignVerify, not both.'
}

if ($SignVerify) {
    Write-Host "LAB ONLY. This signs a test script in $baseDir with the enrolled '$TemplateName' certificate and inspects the Authenticode signature."
    Write-Host 'PKI Foundry for AD CS is not running this script.'
    $confirm = Read-Host 'Type CONFIRM to continue'
    if ($confirm.Trim() -ine 'CONFIRM') {
        throw 'Confirmation did not match. Nothing was changed.'
    }
    $cert = $null
    if (Test-Path -LiteralPath $thumbFile) {
        $thumb = (Get-Content -LiteralPath $thumbFile -Raw).Trim()
        if (-not [string]::IsNullOrWhiteSpace($thumb)) {
            $cert = Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Thumbprint -eq $thumb -and $_.HasPrivateKey } | Select-Object -First 1
        }
    }
    if ($null -eq $cert) {
        $cert = Get-ChildItem Cert:\CurrentUser\My | Where-Object {
            $_.HasPrivateKey -and (
                $_.PublicKey.Oid.Value -like '2.16.840.1.101.3.4.3.*' -or
                $_.SignatureAlgorithm.Value -like '2.16.840.1.101.3.4.3.*'
            ) -and ($_.EnhancedKeyUsageList | Where-Object { $_.ObjectId -eq '1.3.6.1.5.5.7.3.3' })
        } | Sort-Object NotBefore -Descending | Select-Object -First 1
    }
    if ($null -eq $cert) {
        throw "No enrolled ML-DSA code signing certificate with a private key was found in Cert:\CurrentUser\My. Run with -EnrollOnly first."
    }

    $script = Join-Path $baseDir 'Signed-MlDsa.ps1'
    Set-Content -Path $script -Value "Write-Host 'signed under the lab ML-DSA hierarchy'" -Encoding ASCII
    $signed = Set-AuthenticodeSignature -FilePath $script -Certificate $cert
    $verified = Get-AuthenticodeSignature -FilePath $script
    Write-Host ''
    $verified | Format-List Path, Status, StatusMessage, SignatureType,
        @{ n = 'SignerSubject'; e = { $_.SignerCertificate.Subject } },
        @{ n = 'SignerIssuer';  e = { $_.SignerCertificate.Issuer } },
        @{ n = 'LeafKeyOid';    e = { $_.SignerCertificate.PublicKey.Oid.FriendlyName + ' ' + $_.SignerCertificate.PublicKey.Oid.Value } },
        @{ n = 'IssuerSigOid';  e = { $_.SignerCertificate.SignatureAlgorithm.FriendlyName + ' ' + $_.SignerCertificate.SignatureAlgorithm.Value } }
    if ($verified.Status -eq 'Valid') {
        Write-Host "PASS Signed and verified $script (Authenticode status: Valid)."
    }
    else {
        Write-Host "FAIL Authenticode verification returned $($verified.Status): $($verified.StatusMessage)"
    }
    return
}

Write-Host "LAB ONLY. This enrolls one certificate for $TemplateName on $($computer.Name) and verifies its ML-DSA chain and revocation."
Write-Host 'PKI Foundry for AD CS is not running this script.'
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. Nothing was changed.'
}

$enrolled = Get-Certificate -Url ldap: -Template $TemplateName -CertStoreLocation Cert:\CurrentUser\My
if ($enrolled.Status -ne 'Issued') {
    throw "The request was not issued (status $($enrolled.Status)). Check that your ML-DSA issuing CA publishes $TemplateName."
}
$cert = $enrolled.Certificate
Set-Content -Path $thumbFile -Value $cert.Thumbprint -Encoding ASCII
Write-Host "PASS Enrolled $($cert.Subject), issued by $($cert.Issuer)."

$chain = New-Object System.Security.Cryptography.X509Certificates.X509Chain
$chain.ChainPolicy.RevocationMode = 'Online'
$built = $chain.Build($cert)
Write-Host ''
Write-Host 'Chain, leaf first:'
foreach ($element in $chain.ChainElements) {
    $item = $element.Certificate
    Write-Host ('  ' + $item.Subject)
    Write-Host ('    Key:       ' + $item.PublicKey.Oid.FriendlyName + ' ' + $item.PublicKey.Oid.Value)
    Write-Host ('    Signature: ' + $item.SignatureAlgorithm.FriendlyName + ' ' + $item.SignatureAlgorithm.Value)
}
if ($built) {
    Write-Host 'PASS The chain builds to a trusted root and its revocation checks.'
}
else {
    foreach ($status in $chain.ChainStatus) {
        Write-Host ('FAIL ' + $status.StatusInformation.Trim())
    }
    Write-Host 'A chain that does not build usually means the ML-DSA update is missing here, or the second root is not trusted yet: run gpupdate /force after the second root is published to the forest.'
}

$file = Join-Path $baseDir 'Signed-MlDsa.cer'
Export-Certificate -Cert $cert -FilePath $file | Out-Null
Write-Host ''
Write-Host 'certutil -verify -urlfetch:'
& certutil.exe -verify -urlfetch $file

if ($EnrollOnly) {
    Write-Host ''
    Write-Host "Enrollment and chain verification complete (thumbprint $($cert.Thumbprint)). Run with -SignVerify next to sign a test script and inspect the Authenticode signature."
    return
}

$script = Join-Path $baseDir 'Signed-MlDsa.ps1'
Set-Content -Path $script -Value "Write-Host 'signed under the lab ML-DSA hierarchy'" -Encoding ASCII
$signed = Set-AuthenticodeSignature -FilePath $script -Certificate $cert
$verified = Get-AuthenticodeSignature -FilePath $script
Write-Host ''
if ($verified.Status -eq 'Valid') {
    Write-Host "PASS Signed $script. Get-AuthenticodeSignature reads: $($verified.Status)."
}
else {
    Write-Host "FAIL Set-AuthenticodeSignature returned $($signed.Status): $($signed.StatusMessage)"
}
Write-Host 'The certificate stays in Cert:\CurrentUser\My. This script did not restart the computer.'
