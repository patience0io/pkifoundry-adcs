<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It only reads this computer, unless you pass -TestKey.
Install the vendor's key storage provider yourself before you run it. This script does not download
or install a provider.

1. Save this file in C:\PkiFoundry on each CA, before the CA install.
2. Compare the file hash with the one PKI Foundry for AD CS shows for this script:

   Get-FileHash C:\PkiFoundry\Confirm-LabKeyStorageProvider.ps1 -Algorithm SHA256

3. Open Windows PowerShell as an administrator and run:

   Set-Location C:\PkiFoundry
   .\Confirm-LabKeyStorageProvider.ps1 -Lab -Provider "Your HSM Key Storage Provider"

4. Windows must already have that provider registered (certutil -csplist lists it). Then mark this step done and install the CA.
   This script does not restart the computer.

5. Optional: show that the provider can create a key, not only that it is listed. Add -TestKey and the CA's key
   algorithm. It creates a machine key named PkiFoundry-KeyTest-<random> in the provider, signs and verifies one
   test value with it, and deletes it:

   .\Confirm-LabKeyStorageProvider.ps1 -Lab -Provider "Your HSM Key Storage Provider" -TestKey -KeyAlgorithm RSA-4096

   An HSM or smart card may ask for a PIN, a password or an operator card, as it will for the CA key. Skip the test
   on a device that cannot delete keys, has few key slots, or already holds a CA key you care about.
   Windows PowerShell cannot create an ML-DSA key, so an ML-DSA algorithm is reported as not tested.
   For the Microsoft Platform Crypto Provider it first asks the TPM what it holds (a TPM 2.0 usually holds RSA keys up
   to 2048 bits, and ECDSA P-256, often P-384) and stops before creating a key it cannot hold.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Check that a custom key storage provider is installed. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  The CA scripts pass this provider name as Algorithm#Provider. ML-DSA still requires the provider
  to list that parameter set. This script does not install the provider.

  With -TestKey it also creates a machine key in the provider with -KeyAlgorithm, the way the CA install will,
  signs and verifies a test value, and deletes the key. A CSP (CryptoAPI) provider is tested with RSA only.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [switch] $Lab,

    [Parameter(Mandatory = $true)]
    [string] $Provider,

    [string] $ExpectedHost,
    [ValidateSet('csp', 'ksp')]
    [string] $ExpectedApi,
    [switch] $TestKey,

    [ValidateSet('RSA-2048', 'RSA-3072', 'RSA-4096', 'ECDSA-P256', 'ECDSA-P384', 'ECDSA-P521', 'ML-DSA-44', 'ML-DSA-65', 'ML-DSA-87')]
    [string] $KeyAlgorithm = 'RSA-4096'
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

if (-not $Lab) {
    throw 'Refusing to continue. Read this script, then pass -Lab if this computer is an isolated lab machine. Nothing was changed.'
}

Write-Host "LAB ONLY. This checks that Windows has '$Provider' registered. Install that provider yourself first."
if ($TestKey) {
    Write-Host "With -TestKey it then creates a machine key ($KeyAlgorithm) in '$Provider', signs and verifies a test value, and deletes the key."
    Write-Host 'The provider may ask for a PIN, a password or an operator card.'
}
Write-Host 'PKI Foundry for AD CS is not running this script.'
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. Nothing was changed.'
}

# Read the registered providers from the registry: certutil -csplist stops at the first provider that fails to load,
# so a provider listed after it would look missing.
$cspKey = 'HKLM:\SOFTWARE\Microsoft\Cryptography\Defaults\Provider\' + $Provider
$kspKey = 'HKLM:\SYSTEM\CurrentControlSet\Control\Cryptography\Providers\' + $Provider + '\UM\00010001'
$isCsp = Test-Path -LiteralPath $cspKey
if (-not $isCsp -and -not (Test-Path -LiteralPath $kspKey)) {
    throw "Refusing to continue. Windows has no CSP or KSP named '$Provider' (certutil -csplist would not list it). Install it, then run this script again. Nothing was changed."
}

if ($ExpectedHost -and ($env:COMPUTERNAME -ine $ExpectedHost -or
    ($ExpectedApi -eq 'csp') -ne $isCsp -or -not $ExpectedApi)) {
    throw 'The target host or provider API differs from the CA design. Repeat readiness.'
}
if (-not $TestKey) {
    Write-Host "OK: '$Provider' is registered. Registration alone does not authorize CA installation."
    return
}

if ($KeyAlgorithm -like 'ML-DSA-*') {
    Write-Warning "Not tested: Windows PowerShell cannot create $KeyAlgorithm keys. Check the provider's own tools for ML-DSA."
    Write-Host "OK: '$Provider' is registered. Registration alone does not authorize CA installation."
    return
}

# A CryptoAPI provider (CSP) is registered under Defaults\Provider with its type. Anything else is a CNG key storage provider.
if ($isCsp -and $KeyAlgorithm -notlike 'RSA-*') {
    throw "Refusing to continue. '$Provider' is a CSP, which holds RSA keys only. A CA with $KeyAlgorithm keys needs a key storage provider (KSP). Nothing was changed."
}

# A TPM holds only some keys. Ask it first, with certutil -csptest, which keeps no key.
if ($Provider -ieq 'Microsoft Platform Crypto Provider') {
    $tpmOut = & certutil.exe -csptest -csp $Provider 2>&1 | Out-String
    $rsaMax = [regex]::Match($tpmOut, 'Algorithm Name: RSA[\s\S]*?dwMaxLength = (\d+)')
    $curves = @([regex]::Matches($tpmOut, 'ECCCurveName: (\S+)') | ForEach-Object { $_.Groups[1].Value } | Select-Object -Unique)
    if (-not $rsaMax.Success -and $curves.Count -eq 0) {
        throw "'$Provider' is registered, but the TPM did not answer. Turn on the VM's virtual TPM (or the computer's TPM), then run this script again. No key was created."
    }
    if (($KeyAlgorithm -like 'RSA-*' -and (-not $rsaMax.Success -or [int]$rsaMax.Groups[1].Value -le 0)) -or
        ($KeyAlgorithm -like 'ECDSA-*' -and $curves.Count -eq 0)) {
        throw "TPM compatibility pending for $KeyAlgorithm. The provider did not report limits for this key family. Check the TPM and repeat readiness. No key was created."
    }
    $limits = $(if ($rsaMax.Success) { 'RSA keys up to ' + $rsaMax.Groups[1].Value + ' bits' } else { 'RSA limit unknown' }) + ' and the ECDSA curves ' + $(if ($curves.Count -gt 0) { $curves -join ', ' } else { '(unknown)' })
    $curveWanted = switch ($KeyAlgorithm) { 'ECDSA-P256' { 'nistP256' } 'ECDSA-P384' { 'nistP384' } 'ECDSA-P521' { 'nistP521' } default { '' } }
    $fits = $(if ($KeyAlgorithm -like 'RSA-*') { $rsaMax.Success -and ([int]$KeyAlgorithm.Substring(4) -le [int]$rsaMax.Groups[1].Value) } else { $curves -contains $curveWanted })
    Write-Host "This TPM holds $limits."
    if (-not $fits) {
        throw "This TPM cannot create $KeyAlgorithm keys, so a CA install with that key in '$Provider' would fail the same way. Choose a key the TPM holds, or a provider that holds $KeyAlgorithm keys, such as an HSM. No key was created."
    }
}

$keyName = 'PkiFoundry-KeyTest-' + [Guid]::NewGuid().ToString('N').Substring(0, 12)
$bits = 0
if ($KeyAlgorithm -like 'RSA-*') { $bits = [int]$KeyAlgorithm.Substring(4) }
$data = [System.Text.Encoding]::ASCII.GetBytes('PKI Foundry key storage test ' + $keyName)
$verified = $false
$deleted = $false

if ($isCsp) {
    $type = [int](Get-ItemProperty -LiteralPath $cspKey -Name Type).Type
    $cspParameters = New-Object System.Security.Cryptography.CspParameters($type, $Provider, $keyName)
    $cspParameters.Flags = [System.Security.Cryptography.CspProviderFlags]::UseMachineKeyStore
    # AT_SIGNATURE, the key spec a CA signing key uses.
    $cspParameters.KeyNumber = 2
    $rsaCsp = New-Object System.Security.Cryptography.RSACryptoServiceProvider($bits, $cspParameters)
    try {
        $hash = 'SHA256'
        if ($rsaCsp.KeySize -ne $bits) { throw 'Unexpected RSA key size.' }
        Write-Host "Created: $env:COMPUTERNAME / CSP / $Provider / $KeyAlgorithm / $keyName"
        $signature = $rsaCsp.SignData($data, $hash)
        Write-Host 'Signed with SHA-256.'
        $verified = $rsaCsp.VerifyData($data, $hash, $signature)
    }
    finally {
        # Not persisting the key and clearing the object deletes the key container.
        $rsaCsp.PersistKeyInCsp = $false
        $rsaCsp.Clear()
        # Reopen only an existing container. Only NTE_BAD_KEYSET confirms absence.
        $cspParameters.Flags = $cspParameters.Flags -bor [System.Security.Cryptography.CspProviderFlags]::UseExistingKey
        try {
            $remaining = New-Object System.Security.Cryptography.RSACryptoServiceProvider($cspParameters)
            $remaining.Dispose()
        } catch {
            $deleted = $_.Exception.GetBaseException().HResult -eq -2146893802
        }
        if (-not $deleted) { throw "Cleanup unconfirmed for $keyName. Resolve before installation." }
        Write-Host 'Test container deletion verified.'
    }
}
else {
    $creation = New-Object System.Security.Cryptography.CngKeyCreationParameters
    $creation.Provider = New-Object System.Security.Cryptography.CngProvider($Provider)
    $creation.KeyCreationOptions = [System.Security.Cryptography.CngKeyCreationOptions]::MachineKey
    $creation.ExportPolicy = [System.Security.Cryptography.CngExportPolicies]::None
    if ($bits -gt 0) {
        $algorithm = [System.Security.Cryptography.CngAlgorithm]::Rsa
        $creation.Parameters.Add((New-Object System.Security.Cryptography.CngProperty('Length', [BitConverter]::GetBytes($bits), [System.Security.Cryptography.CngPropertyOptions]::None)))
    }
    else {
        $algorithm = switch ($KeyAlgorithm) {
            'ECDSA-P256' { [System.Security.Cryptography.CngAlgorithm]::ECDsaP256 }
            'ECDSA-P384' { [System.Security.Cryptography.CngAlgorithm]::ECDsaP384 }
            default { [System.Security.Cryptography.CngAlgorithm]::ECDsaP521 }
        }
    }
    try {
        $key = [System.Security.Cryptography.CngKey]::Create($algorithm, $keyName, $creation)
    }
    catch {
        throw "'$Provider' is registered, but it did not create a machine key ($KeyAlgorithm): $($_.Exception.Message.Trim()) 'The parameter is incorrect' usually means the provider does not hold keys of that size or curve. Otherwise check its configuration, PIN or operator card. No key was kept."
    }
    try {
        $expectedBits = [int]($KeyAlgorithm -replace '^\D+', '')
        if ($key.KeySize -ne $expectedBits) { throw 'Unexpected test key size.' }
        Write-Host "Created: $env:COMPUTERNAME / KSP / $Provider / $KeyAlgorithm / $keyName"
        if ($bits -gt 0) {
            $rsa = New-Object System.Security.Cryptography.RSACng($key)
            $signature = $rsa.SignData($data, [System.Security.Cryptography.HashAlgorithmName]::SHA256, [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
            Write-Host 'Signed with SHA-256.'
            $verified = $rsa.VerifyData($data, $signature, [System.Security.Cryptography.HashAlgorithmName]::SHA256, [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
        }
        else {
            $ecdsa = New-Object System.Security.Cryptography.ECDsaCng($key)
            $ecdsa.HashAlgorithm = switch ($KeyAlgorithm) {
                'ECDSA-P384' { [System.Security.Cryptography.CngAlgorithm]::Sha384 }
                'ECDSA-P521' { [System.Security.Cryptography.CngAlgorithm]::Sha512 }
                default { [System.Security.Cryptography.CngAlgorithm]::Sha256 }
            }
            $signature = $ecdsa.SignData($data)
            Write-Host "Signed with $($ecdsa.HashAlgorithm)."
            $verified = $ecdsa.VerifyData($data, $signature)
        }
    }
    finally {
        if ($bits -gt 0 -and (Get-Variable rsa -Scope Local -ErrorAction SilentlyContinue)) { $rsa.Dispose() }
        if ($bits -eq 0 -and (Get-Variable ecdsa -Scope Local -ErrorAction SilentlyContinue)) { $ecdsa.Dispose() }
        try {
            $key.Delete()
            $deleted = -not [System.Security.Cryptography.CngKey]::Exists($keyName, $creation.Provider, [System.Security.Cryptography.CngKeyOpenOptions]::MachineKey)
            if ($deleted) { Write-Host 'Test key deletion verified.' }
        }
        catch { Write-Warning "Could not delete the test key '$keyName': $($_.Exception.Message) Delete it with: certutil -csp `"$Provider`" -delkey $keyName" }
    }
}

if (-not $deleted) { throw "Cleanup unconfirmed for $keyName. Record a failed test and resolve it before installation." }
if (-not $verified) {
    throw "'$Provider' created a key ($KeyAlgorithm), but its test signature did not verify. Check the provider before you install the CA."
}
Write-Host "OK: $env:COMPUTERNAME / $Provider / $KeyAlgorithm / $keyName / creation, signing, verification and deletion passed."
Write-Host 'Record all four results and review service access separately before installation.'
