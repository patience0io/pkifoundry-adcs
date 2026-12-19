<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It changes the computer: it installs and configures a certification authority.
This is the AD-integrated one-tier lab: one online Enterprise Root CA on a domain-joined lab machine.

1. After the forest exists and you have rebooted, save this file in D:\PkiFoundry on the domain-joined lab machine.
2. Compare the file hash with the one PKI Foundry for AD CS shows for this script:

   Get-FileHash D:\PkiFoundry\New-LabEnterpriseRootCa.ps1 -Algorithm SHA256

3. Open an elevated Windows PowerShell session as an Enterprise Admin and run it with the key algorithm you recorded in the design:

   New-Item -ItemType Directory -Force -Path D:\PkiFoundry | Out-Null; Set-Location D:\PkiFoundry
   .\New-LabEnterpriseRootCa.ps1 -Lab -CACommonName "Lab Root CA" -KeyAlgorithm RSA-4096

4. This script does not restart the computer.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Install a lab Enterprise Root CA. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  Run it in an elevated Windows PowerShell session on the domain-joined lab machine,
  after the forest exists and you have rebooted. The account must be a member of
  Enterprise Admins. The script checks the token for the forest's Enterprise Admins SID.

  -KeyAlgorithm is required, so the algorithm is a choice you make, not a default:
    RSA-2048, RSA-3072, RSA-4096          SHA-256
    ECDSA-P256 / ECDSA-P384 / ECDSA-P521  SHA-256 / SHA-384 / SHA-512
    ML-DSA-44 / ML-DSA-65 / ML-DSA-87     NoHash. Needs Windows Server 2025 with the
                                          2026-05 security update (KB5087539) or later.
  -KeyStorageProvider names the provider. The default is the Microsoft Software Key
  Storage Provider. A custom provider must already be installed; this script does not
  download one. A lab key is not protected by an HSM unless you name that provider.

  The CA certificate is valid for 5 years. This script does not install web enrollment,
  Network Device Enrollment, or Online Responder. It does not create a subordinate CA.
  It does not restart the computer.

  Before the install it writes C:\Windows\CAPolicy.inf, which Certificate Services
  reads at install and again when the CA certificate is renewed. A copy is left in
  D:\PkiFoundry. The certificate has path length 0, so this CA cannot sign a
  subordinate. Renewal keeps this key length and hash. AlternateSignatureAlgorithm=0
  keeps PKCS#1 v1.5, because RSASSA-PSS is not widely supported. LoadDefaultTemplates=0
  keeps the CA's issuance list empty at install. -PolicyUrl adds the lab certificate policy.
  The OID is the sample from Microsoft's CAPolicy.inf guide, not an OID registered
  for this lab. This version does not write the practice statement the URL names.

  Microsoft does not recommend an online enterprise root, or a CA on a domain controller,
  for production. This is a lab shape.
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

    [string] $PolicyUrl,

    [string] $KeyStorageProvider = 'Microsoft Software Key Storage Provider',

    [ValidateRange(1, 30)]
    [int] $ValidityYears = 5,

    [string] $PolicyNotice = 'Certificates from this CA are governed by the published Certification Practice Statement.',

    [string] $WorkDir = ''
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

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

    # This CA issues end-entity certificates only, so its own certificate has path length 0.
    # Empty CDP and AIA sections keep those extensions off the root certificate. Certificates
    # it issues get their locations from the publishing step, not from this file.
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
        $safeNotice = $PolicyNotice.Replace('"', "'")
        $lines.Add("Notice=`"$safeNotice`"")
        $lines.Add('URL=' + $StatementUrl.Trim())
    }
    $lines.Add('')
    $lines.Add('[CRLDistributionPoint]')
    $lines.Add('')
    $lines.Add('[AuthorityInformationAccess]')
    $lines.Add('')
    $lines.Add('[BasicConstraintsExtension]')
    $lines.Add('PathLength=0')
    $lines.Add('Critical=True')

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

function Test-CaConfigured {
    $key = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('SYSTEM\CurrentControlSet\Services\CertSvc\Configuration')
    if ($null -eq $key) { return $false }
    try { return -not [string]::IsNullOrWhiteSpace([string]$key.GetValue('Active', $null)) } finally { $key.Close() }
}

function Assert-EnterpriseAdmin {
    $groups = @([Security.Principal.WindowsIdentity]::GetCurrent().Groups | ForEach-Object { $_.Value })
    if (@($groups | Where-Object { $_ -match '^S-1-5-21-\d+-\d+-\d+-519$' }).Count -eq 0) {
        throw 'Refusing to continue. This session is not a member of Enterprise Admins. An enterprise CA writes to the forest configuration partition. Sign in as an Enterprise Admin. No CA was installed.'
    }
}

if (-not $Lab) {
    throw 'Refusing to continue. Read this script, then pass -Lab if this computer is an isolated lab machine.'
}

$computer = Get-CimInstance -ClassName Win32_ComputerSystem
if (-not $computer.PartOfDomain) {
    throw "Refusing to continue. $($computer.Name) is not joined to a domain. An Enterprise Root CA needs Active Directory. No CA was installed."
}
Assert-EnterpriseAdmin

if (Test-CaConfigured) {
    throw 'Refusing to continue. A certification authority is already configured on this computer. No CA was changed.'
}

$crypto = Get-LabCaCrypto $KeyAlgorithm
Assert-ProviderAvailable $crypto

Write-Host "LAB ONLY. This installs an Enterprise Root CA named '$CACommonName' with $KeyAlgorithm ($($crypto.Hash)) on $($computer.Domain). It is not an offline production root. PKI Foundry for AD CS is not running this script."
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. No CA was installed.'
}

$feature = Install-WindowsFeature -Name ADCS-Cert-Authority -IncludeManagementTools
if ([string]$feature.RestartNeeded -eq 'Yes') {
    throw 'The certification authority role needs a reboot before it can be configured. Reboot this lab machine yourself, then run this script again. This script did not restart the computer.'
}

Import-Module ADCSDeployment
Write-LabCaPolicy $crypto $PolicyUrl
function Assert-CaInstallSucceeded($Result) {
    foreach ($item in @($Result)) {
        if ($null -eq $item) { continue }
        $errProp = $item.PSObject.Properties['ErrorId']
        if ($null -ne $errProp -and $null -ne $errProp.Value -and [int]$errProp.Value -ne 0) {
            $msgProp = $item.PSObject.Properties['ErrorString']
            $msg = if ($null -ne $msgProp) { [string]$msgProp.Value } else { '' }
            throw "Install-AdcsCertificationAuthority failed (ErrorId=$($errProp.Value)): $msg"
        }
    }
}

# LoadDefaultTemplates=0 in C:\Windows\CAPolicy.inf keeps the CA's issuance list empty at install.
$installResult = Install-AdcsCertificationAuthority -CAType EnterpriseRootCA -CACommonName $CACommonName -CryptoProviderName $crypto.Provider -KeyLength $crypto.KeyLength -HashAlgorithmName $crypto.Hash -ValidityPeriod Years -ValidityPeriodUnits $ValidityYears -Force
Assert-CaInstallSucceeded $installResult
# The template definitions stay in Active Directory. This CA does not publish them. The lab publishes duplicates instead.
& certutil.exe -installdefaulttemplates | Out-Null
if ($LASTEXITCODE -ne 0) {
    throw "certutil -installdefaulttemplates failed with exit $LASTEXITCODE. The CA is installed and its issuance list is empty."
}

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

Write-Host 'The lab Enterprise Root CA was configured. It does not publish the default templates. Run Get-AdcsCaSummary.ps1 on this machine to collect evidence of what was built. This script did not restart the computer.'
