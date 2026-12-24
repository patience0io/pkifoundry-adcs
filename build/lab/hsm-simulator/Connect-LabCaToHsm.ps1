<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It connects this CA's Utimaco CryptoServer Key
Storage Provider to the HSM simulator, before the CA install, so AD CS makes the CA key in the simulator.
Use it in an isolated lab only.

1. Run Install-LabHsmSimulator.ps1 first: on LAB-HSM01 for the online CAs, or on this computer with
   -Local for an offline root.
2. Copy SecurityServer-<version>.msi to C:\PkiFoundry\Utimaco on this CA, and save this file in your
   working directory (such as C:\PkiFoundry).
3. Compare the file hash with the one PKI Foundry for AD CS shows for this script:

   Get-FileHash C:\PkiFoundry\Connect-LabCaToHsm.ps1 -Algorithm SHA256

4. Open Windows PowerShell as an administrator and run the line PKI Foundry for AD CS shows for this CA.
   For example, for the issuing CA with the simulator on LAB-HSM01:

   Set-Location C:\PkiFoundry
   .\Connect-LabCaToHsm.ps1 -Lab -InstallerPath 'C:\PkiFoundry\Utimaco\SecurityServer-6.7.0.msi' -Device 3001@10.10.10.39 -UserName CNGISS1

5. Type the installer's SHA-256 if it asks, then type CONFIRM. Then run the Key storage check
   and install the CA. This script downloads nothing and does not restart the computer.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Connect this CA's Utimaco CNG key storage provider to the HSM simulator. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  Following the Utimaco CryptoServer CSP/CNG manual: the provider signs in to the HSM as a user with
  permission 00000002 and the attribute CXI_GROUP=<group>, named in the Login line of cs_cng.cfg. The CA
  service runs as SYSTEM and cannot answer a sign-in dialog, so the Login line has to be filled in.
  This script signs in with an RSA key file (csadm GenKey, then RSASign=<file>) instead of a password:
  no password is written anywhere. Only SYSTEM and Administrators can read the key file. The new user is
  added with the simulator's default ADMIN key (ADMIN_SIM.key), which is the same on every install.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [switch] $Lab,

    [string] $InstallerPath = '',

    [Parameter(Mandatory = $true)]
    [ValidatePattern('^\d{2,5}@[A-Za-z0-9.\-]+$')]
    [string] $Device,

    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[A-Za-z0-9_]{1,8}$')]
    [string] $UserName,

    [string] $KeyFolder = 'C:\ProgramData\PkiFoundry\hsm',

    [string] $AdminKey = ''
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

if (-not $Lab) {
    throw 'Refusing to continue. Read this script, then pass -Lab if this computer is an isolated lab machine. Nothing was changed.'
}

$provider = 'Utimaco CryptoServer Key Storage Provider'
$utimaco = Join-Path $env:ProgramFiles 'Utimaco\SecurityServer'

function Find-UtimacoFile([string] $name) {
    if (-not (Test-Path -LiteralPath $utimaco)) { return $null }
    $found = Get-ChildItem -LiteralPath $utimaco -Recurse -Filter $name -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($found) { return $found.FullName }
    return $null
}

$cngtool = Find-UtimacoFile 'cngtool.exe'
$csadm = Find-UtimacoFile 'csadm.exe'
$install = -not ($cngtool -and $csadm)
if ($install) {
    if (-not $InstallerPath -or -not (Test-Path -LiteralPath $InstallerPath -PathType Leaf)) {
        throw 'Refusing to continue. The Utimaco CNG provider is not installed, and -InstallerPath does not name the SecurityServer .msi. Nothing was changed.'
    }
    $actual = (Get-FileHash -LiteralPath $InstallerPath -Algorithm SHA256).Hash
    $expected = (Read-Host 'Type the SHA-256 the Utimaco download portal shows for this installer').Trim() -replace '\s', ''
    if ($expected -ine $actual) {
        throw "Refusing to continue. The installer's SHA-256 is $actual, not the hash you typed. Nothing was changed."
    }
    Write-Host "OK: the installer's SHA-256 matches ($actual)."
}

$keyFile = Join-Path $KeyFolder ($UserName + '.key')
if (Test-Path -LiteralPath $keyFile) {
    throw "Refusing to continue. $keyFile already exists. This CA was connected before; delete the user and the file first, or choose another -UserName. Nothing was changed."
}
$configPath = [Environment]::GetEnvironmentVariable('CS_CNG_CFG', 'Machine')
if (-not $configPath) { $configPath = 'C:\ProgramData\Utimaco\CNG\cs_cng.cfg' }

Write-Host ''
Write-Host 'LAB ONLY. This script will:'
if ($install) { Write-Host "  - install the Utimaco CSP/CNG provider from $InstallerPath (msiexec, CSPCNG=1)" }
Write-Host "  - make the RSA sign-in key file $keyFile (only SYSTEM and Administrators can read it)"
Write-Host "  - add HSM user $UserName with permission 00000002 and CXI_GROUP=$UserName on $Device, signed by ADMIN"
Write-Host "  - write $configPath for $Device, keeping a copy of the old one"
Write-Host "  - check that cngtool and certutil list '$provider'"
Write-Host 'PKI Foundry for AD CS is not running this script.'
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. Nothing was changed.'
}

if ($install) {
    $log = Join-Path $env:TEMP 'pkifoundry-securityserver-cng-install.log'
    $arguments = @('/i', ('"' + $InstallerPath + '"'), 'CSPCNG=1', '/qn', '/norestart', '/l*v', ('"' + $log + '"'))
    Write-Host "Installing. The msiexec log is $log."
    $process = Start-Process -FilePath 'msiexec.exe' -ArgumentList $arguments -Wait -PassThru
    if ($process.ExitCode -eq 3010) {
        Write-Warning 'The installer asks for a restart. Restart this computer yourself, then run this script again.'
        return
    }
    if ($process.ExitCode -ne 0) {
        throw "msiexec ended with exit code $($process.ExitCode). Read $log."
    }
    $cngtool = Find-UtimacoFile 'cngtool.exe'
    $csadm = Find-UtimacoFile 'csadm.exe'
    if (-not ($cngtool -and $csadm)) {
        throw "The installer finished, but cngtool.exe or csadm.exe was not found under $utimaco."
    }
    $configPath = [Environment]::GetEnvironmentVariable('CS_CNG_CFG', 'Machine')
    if (-not $configPath) { $configPath = 'C:\ProgramData\Utimaco\CNG\cs_cng.cfg' }
}

if (-not $AdminKey) { $AdminKey = Find-UtimacoFile 'ADMIN_SIM.key' }
if (-not $AdminKey -or -not (Test-Path -LiteralPath $AdminKey)) {
    throw "ADMIN_SIM.key was not found under $utimaco. Pass -AdminKey with the simulator's ADMIN key file."
}

Write-Host "csadm Dev=$Device GetState"
& $csadm "Dev=$Device" GetState
if ($LASTEXITCODE -ne 0) {
    throw "The simulator at $Device did not answer. Check that it runs and that its firewall rule allows this CA. Nothing else was changed."
}

if (-not (Test-Path -LiteralPath $KeyFolder)) {
    New-Item -ItemType Directory -Path $KeyFolder -Force | Out-Null
}
# SYSTEM (S-1-5-18) runs the CA service; Administrators (S-1-5-32-544) run this script.
& icacls.exe $KeyFolder /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' | Out-Null
if ($LASTEXITCODE -ne 0) { throw "icacls could not restrict $KeyFolder." }

& $csadm "GenKey=$keyFile,2048,$UserName"
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $keyFile)) {
    throw "csadm GenKey did not write $keyFile."
}
& $csadm "Dev=$Device" "LogonSign=ADMIN,$AdminKey" "AddUser=$UserName,00000002{CXI_GROUP=$UserName},rsasign,$keyFile"
if ($LASTEXITCODE -ne 0) {
    throw "csadm AddUser did not add $UserName on $Device. If the user already exists, choose another -UserName. $keyFile was kept."
}
Write-Host "Added HSM user $UserName."

$configFolder = Split-Path -Parent $configPath
if (-not (Test-Path -LiteralPath $configFolder)) { New-Item -ItemType Directory -Path $configFolder -Force | Out-Null }
if (Test-Path -LiteralPath $configPath) {
    $backup = $configPath + '.bak-' + (Get-Date -Format 'yyyyMMddHHmmss')
    Copy-Item -LiteralPath $configPath -Destination $backup
    Write-Host "Kept the old configuration as $backup."
}
$logFolder = Join-Path $configFolder 'log'
if (-not (Test-Path -LiteralPath $logFolder)) { New-Item -ItemType Directory -Path $logFolder -Force | Out-Null }
$config = @(
    '# Written by Connect-LabCaToHsm.ps1 for the PKI Foundry lab. Lab only.',
    '[Global]',
    'Logging = 2',
    ('Logpath = ' + $logFolder),
    'Logsize = 10mb',
    'KeysExternal = false',
    ('Group = ' + $UserName),
    ('Login = ' + $UserName + ',RSASign=' + $keyFile),
    '',
    '[HSMCluster]',
    ('Devices = ' + $Device)
)
Set-Content -LiteralPath $configPath -Value $config -Encoding ASCII
[Environment]::SetEnvironmentVariable('CS_CNG_CFG', $configPath, 'Machine')
$env:CS_CNG_CFG = $configPath
Write-Host "Wrote $configPath."

$providers = & $cngtool EnumProvider 2>&1 | Out-String
if ($providers -notlike ('*' + $provider + '*')) {
    throw "cngtool EnumProvider does not list '$provider'. Read the provider log in $logFolder."
}
$algorithms = & $cngtool ("Provider=" + $provider) ListAlgos 2>&1 | Out-String
Write-Host $algorithms
if ($algorithms -notmatch 'RSA' -or $algorithms -notmatch 'ECD') {
    Write-Warning "cngtool ListAlgos did not show RSA and ECDSA through $Device. Read the provider log in $logFolder."
}
$listed = & certutil.exe -csplist 2>&1 | Out-String
if ($listed -notlike ('*' + $provider + '*')) {
    throw "certutil -csplist does not list '$provider'."
}

Write-Host ''
Write-Host "OK: '$provider' reaches $Device as $UserName. Run the Key storage check, then install the CA."
Write-Host "After the CA install, '& '$cngtool' ListKeys' shows the CA key in key group $UserName."
Write-Host 'This script did not restart the computer.'
