<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It starts Utimaco's Quantum Protect simulator beside
the SecurityServer simulator, checks its post-quantum firmware modules, and makes and uses an ML-DSA key
in it over PKCS#11 with Utimaco's qptool2 demo tool. Use it in an isolated lab only.

Utimaco's Windows key storage provider holds RSA and ECDSA keys, not ML-DSA, so the lab's ML-DSA CA keys
stay in the Microsoft Software Key Storage Provider. This exercise shows ML-DSA keys inside an HSM instead.

1. Run Install-LabHsmSimulator.ps1 on this computer (LAB-HSM01) first. It installs csadm and the PKCS#11
   library that this exercise uses.
2. Download the Quantum Protect simulator package from the Utimaco support portal and unzip it to
   C:\PkiFoundry\Utimaco\QuantumProtect. Read its README.txt for the slot 0 demo PINs.
3. Save this file in your working directory (such as C:\PkiFoundry), and compare the file hash with the
   one PKI Foundry for AD CS shows for this script:

   Get-FileHash C:\PkiFoundry\Test-LabHsmMlDsa.ps1 -Algorithm SHA256

4. Open Windows PowerShell as an administrator and run the line PKI Foundry for AD CS shows, for example:

   Set-Location C:\PkiFoundry
   .\Test-LabHsmMlDsa.ps1 -Lab -QuantumProtectFolder 'C:\PkiFoundry\Utimaco\QuantumProtect' -SecurityLevel 3

5. Type CONFIRM, then the slot 0 user PIN. qptool2 receives the PIN on its command line, as Utimaco's
   README shows, so use the demo PIN only. This script downloads nothing and does not restart the computer.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Make and use an ML-DSA key in the Quantum Protect simulator over PKCS#11. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  Following the Quantum Protect 1.5 README and quick start: the package's Windows simulator already has
  the HBS, ML and PQMI firmware modules. It is started on another port (SDK_PORT, 3301 here) so it runs
  beside the standard simulator on 3001. csadm ListFirmware must show the three modules. qptool2 then
  runs against slot 0 through cs_pkcs11_R3.dll, with CS_PKCS11_R3_CFG pointing at a configuration for
  this simulator. Security level 2, 3 or 5 is ML-DSA-44, ML-DSA-65 or ML-DSA-87.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [switch] $Lab,

    [Parameter(Mandatory = $true)]
    [string] $QuantumProtectFolder,

    [ValidateSet(2, 3, 5)]
    [int] $SecurityLevel = 3,

    [ValidateRange(1024, 65535)]
    [int] $Port = 3301,

    [string] $QpToolArguments = ''
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

if (-not $Lab) {
    throw 'Refusing to continue. Read this script, then pass -Lab if this computer is an isolated lab machine. Nothing was changed.'
}
if (-not (Test-Path -LiteralPath $QuantumProtectFolder -PathType Container)) {
    throw "Refusing to continue. '$QuantumProtectFolder' was not found. Unzip the Quantum Protect package there. Nothing was changed."
}

function Find-File([string] $root, [string] $name, [string] $under = '') {
    if (-not (Test-Path -LiteralPath $root)) { return $null }
    $found = Get-ChildItem -LiteralPath $root -Recurse -Filter $name -ErrorAction SilentlyContinue |
        Where-Object { -not $under -or $_.FullName -like ('*' + $under + '*') } | Select-Object -First 1
    if ($found) { return $found.FullName }
    return $null
}

$utimaco = Join-Path $env:ProgramFiles 'Utimaco\SecurityServer'
$simulator = Find-File $QuantumProtectFolder 'bl_sim5.exe' 'sim5_windows'
$qptool = Find-File $QuantumProtectFolder 'qptool2.exe'
$csadm = Find-File $utimaco 'csadm.exe'
$pkcs11 = Find-File $utimaco 'cs_pkcs11_R3.dll'
if (-not $pkcs11) { $pkcs11 = Find-File 'C:\Utimaco\SecurityServer' 'cs_pkcs11_R3.dll' }
if (-not $simulator) { throw "Refusing to continue. sim5_windows\bin\bl_sim5.exe was not found under $QuantumProtectFolder. Nothing was changed." }
if (-not $qptool) { throw "Refusing to continue. qptool2.exe was not found under $QuantumProtectFolder (Crypto_APIs\PKCS11_R3\samples\qptool2\bin). Nothing was changed." }
if (-not $csadm -or -not $pkcs11) { throw 'Refusing to continue. csadm.exe or cs_pkcs11_R3.dll was not found. Run Install-LabHsmSimulator.ps1 first. Nothing was changed.' }

$device = "$Port@127.0.0.1"
Write-Host ''
Write-Host 'LAB ONLY. This script will:'
Write-Host "  - start the Quantum Protect simulator ($simulator) on TCP $Port, in its own window, if nothing listens there"
Write-Host "  - check with csadm Dev=$device ListFirmware that the HBS, ML and PQMI modules are loaded"
Write-Host "  - run qptool2 against slot 0 to make an ML-DSA key (security level $SecurityLevel) and sign and verify with it"
Write-Host 'It opens no firewall port and leaves the standard simulator on 3001 as it is.'
Write-Host 'PKI Foundry for AD CS is not running this script.'
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. Nothing was changed.'
}

if (-not (Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue)) {
    $env:SDK_PORT = [string] $Port
    Start-Process -FilePath $simulator -ArgumentList '-h', '-o' -WorkingDirectory (Split-Path -Parent $simulator) | Out-Null
    $listening = $null
    for ($i = 0; $i -lt 30 -and -not $listening; $i++) {
        Start-Sleep -Seconds 1
        $listening = Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue
    }
    if (-not $listening) { throw "The Quantum Protect simulator is not listening on TCP $Port after 30 seconds. Read its window." }
    Write-Host "Started the Quantum Protect simulator on TCP $Port. Close its window to stop it."
}

$firmware = & $csadm "Dev=$device" ListFirmware 2>&1 | Out-String
Write-Host $firmware
$missing = @('hbs', 'ml', 'pqmi') | Where-Object { $firmware -notmatch ('(?i)\b' + $_ + '\b') }
if ($missing) {
    throw ('ListFirmware on ' + $device + ' does not show ' + ($missing -join ', ') + '. Check that this is the Quantum Protect simulator, not the standard one.')
}
Write-Host 'OK: the HBS, ML and PQMI modules are loaded.'

$config = Join-Path $env:TEMP 'pkifoundry-quantum-protect-pkcs11.cfg'
Set-Content -LiteralPath $config -Encoding ASCII -Value @('[Global]', 'Logging = 0', '', '[HSMCluster]', ('Devices = ' + $device))
$env:CS_PKCS11_R3_CFG = $config

Write-Host ''
Write-Host 'qptool2 -h'
& $qptool -h

$secure = Read-Host 'Type the slot 0 user PIN (the Quantum Protect README gives the demo PIN)' -AsSecureString
$pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
try {
    $pin = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer)
} finally {
    [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer)
}

$run = if ($QpToolArguments) { $QpToolArguments -split '\s+' } else { @('-mldsa', '-keytype', [string] $SecurityLevel, '-gen', '-sign', '-verify') }
Write-Host ("qptool2 -lib $pkcs11 -pin **** -slot 0 " + ($run -join ' '))
try {
    $output = & $qptool -lib $pkcs11 -pin $pin -slot 0 @run 2>&1 | Out-String
} finally {
    $pin = $null
    Remove-Item -LiteralPath $config -ErrorAction SilentlyContinue
}
Write-Host $output
if ($LASTEXITCODE -ne 0) {
    throw "qptool2 ended with exit code $LASTEXITCODE. Read 'qptool2 -h' above for its ML-DSA options, and run again with -QpToolArguments. Foundry has not run qptool2 against a real simulator."
}

Write-Host ''
Write-Host 'OK: qptool2 made and used an ML-DSA key in the Quantum Protect simulator.'
Write-Host 'The lab ML-DSA CA keys stay in the Microsoft Software Key Storage Provider: Utimaco''s Windows key storage provider holds no ML-DSA keys.'
Write-Host 'This script did not restart the computer.'
