<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It installs Utimaco's SecurityServer host software
and simulator on this computer, starts the simulator at every startup, and opens its port to the CAs.
The simulator is evaluation software: it has no physical protection, and its ADMIN key is the same on
every install. Use it in an isolated lab only.

1. Download SecurityServer-<version>.msi from the Utimaco support portal (it needs an account) and
   note its SHA-256. Copy the .msi to C:\PkiFoundry\Utimaco on this computer.
2. Save this file in your working directory (such as C:\PkiFoundry).
3. Compare the file hash with the one PKI Foundry for AD CS shows for this script:

   Get-FileHash C:\PkiFoundry\Install-LabHsmSimulator.ps1 -Algorithm SHA256

4. On LAB-HSM01, open Windows PowerShell as an administrator and run the line PKI Foundry for AD CS
   shows for your design. It names the online CAs that may reach the simulator, for example:

   Set-Location C:\PkiFoundry
   .\Install-LabHsmSimulator.ps1 -Lab -InstallerPath 'C:\PkiFoundry\Utimaco\SecurityServer-6.7.0.msi' -AllowFrom 10.10.10.22

   On an offline root CA, add -Local instead of -AllowFrom. The root then has its own simulator and
   stays off the network.

5. Type the installer's SHA-256 when asked, then type CONFIRM.
   This script downloads nothing and does not restart the computer.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Install the Utimaco SecurityServer simulator and start it at startup. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  It runs msiexec on the installer you bring, after checking its SHA-256 against the hash you type.
  The simulator is a console program (bl_sim5.exe -h -o, as the Utimaco Administration Manual describes
  for cs_sim.bat). A scheduled task starts it as SYSTEM at every startup. Without -Local, a firewall rule
  allows TCP 3001 from the addresses in -AllowFrom only. It then asks the simulator for its state and
  firmware with csadm.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [switch] $Lab,

    [Parameter(Mandatory = $true)]
    [string] $InstallerPath,

    [string[]] $AllowFrom = @(),

    [switch] $Local,

    [ValidateRange(1024, 65535)]
    [int] $Port = 3001
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

if (-not $Lab) {
    throw 'Refusing to continue. Read this script, then pass -Lab if this computer is an isolated lab machine. Nothing was changed.'
}

$taskName = 'PKI Foundry HSM simulator'
$ruleName = 'PKI Foundry HSM simulator TCP ' + $Port
$utimaco = Join-Path $env:ProgramFiles 'Utimaco\SecurityServer'

function Find-UtimacoFile([string] $name) {
    if (-not (Test-Path -LiteralPath $utimaco)) { return $null }
    $found = Get-ChildItem -LiteralPath $utimaco -Recurse -Filter $name -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($found) { return $found.FullName }
    return $null
}

if (-not $Local -and $AllowFrom.Count -eq 0) {
    throw 'Refusing to continue. Pass -AllowFrom with the online CA addresses, or -Local on an offline CA. Nothing was changed.'
}
foreach ($address in $AllowFrom) {
    $parsed = $null
    if (-not [System.Net.IPAddress]::TryParse($address, [ref] $parsed)) {
        throw "Refusing to continue. '$address' is not an IP address. Nothing was changed."
    }
}

$csadm = Find-UtimacoFile 'csadm.exe'
$simulator = Find-UtimacoFile 'bl_sim5.exe'
$install = -not ($csadm -and $simulator)

if ($install) {
    if (-not (Test-Path -LiteralPath $InstallerPath -PathType Leaf)) {
        throw "Refusing to continue. The installer '$InstallerPath' was not found. Copy it from the transfer media. Nothing was changed."
    }
    if ([System.IO.Path]::GetExtension($InstallerPath) -ne '.msi') {
        throw 'Refusing to continue. Expected SecurityServer-<version>.msi (SecurityServer 4.40.0 and later). Nothing was changed.'
    }
    $actual = (Get-FileHash -LiteralPath $InstallerPath -Algorithm SHA256).Hash
    $expected = (Read-Host 'Type the SHA-256 the Utimaco download portal shows for this installer').Trim() -replace '\s', ''
    if ($expected -ine $actual) {
        throw "Refusing to continue. The installer's SHA-256 is $actual, not the hash you typed. Nothing was changed."
    }
    Write-Host "OK: the installer's SHA-256 matches ($actual)."
}

Write-Host ''
Write-Host 'LAB ONLY. This script will:'
if ($install) {
    Write-Host ("  - install the SecurityServer host software and simulator from $InstallerPath (msiexec, with PKCS#11" + $(if ($Local) { ' and the CNG provider)' } else { ')' }))
} else {
    Write-Host "  - keep the SecurityServer software already installed in $utimaco"
}
Write-Host "  - register the scheduled task '$taskName' that starts the simulator as SYSTEM at startup, and start it"
if ($Local) {
    Write-Host "  - open no firewall port: the CA on this computer reaches the simulator at $Port@127.0.0.1"
} else {
    Write-Host ("  - allow TCP $Port from " + ($AllowFrom -join ', ') + ' only')
}
Write-Host '  - ask the simulator for its state and firmware with csadm'
Write-Host 'PKI Foundry for AD CS is not running this script.'
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. Nothing was changed.'
}

if ($install) {
    $log = Join-Path $env:TEMP 'pkifoundry-securityserver-install.log'
    # An offline CA also needs the CNG provider; installing it now avoids a second msiexec run on an installed product.
    $features = if ($Local) { @('PKCS11=1', 'CSPCNG=1') } else { @('PKCS11=1') }
    $arguments = @('/i', ('"' + $InstallerPath + '"')) + $features + @('/qn', '/norestart', '/l*v', ('"' + $log + '"'))
    Write-Host "Installing. The msiexec log is $log."
    $process = Start-Process -FilePath 'msiexec.exe' -ArgumentList $arguments -Wait -PassThru
    if ($process.ExitCode -eq 3010) {
        Write-Warning 'The installer asks for a restart. Restart this computer yourself, then run this script again.'
        return
    }
    if ($process.ExitCode -ne 0) {
        throw "msiexec ended with exit code $($process.ExitCode). Read $log. The simulator task was not registered."
    }
    $csadm = Find-UtimacoFile 'csadm.exe'
    $simulator = Find-UtimacoFile 'bl_sim5.exe'
    if (-not ($csadm -and $simulator)) {
        throw "The installer finished, but csadm.exe or bl_sim5.exe was not found under $utimaco. Install the Simulator and Administration components, then run this script again."
    }
}

$bin = Split-Path -Parent $simulator
if (Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue) {
    Write-Host "The scheduled task '$taskName' already exists. It is kept as it is."
} else {
    $action = New-ScheduledTaskAction -Execute $simulator -Argument '-h -o' -WorkingDirectory $bin
    $trigger = New-ScheduledTaskTrigger -AtStartup
    $principal = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest
    $settings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
    Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Principal $principal -Settings $settings `
        -Description 'Starts the Utimaco SecurityServer simulator (bl_sim5.exe -h -o) for the PKI Foundry lab.' | Out-Null
    Write-Host "Registered the scheduled task '$taskName'."
}

if (-not (Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue)) {
    Start-ScheduledTask -TaskName $taskName
}
$listening = $null
for ($i = 0; $i -lt 30 -and -not $listening; $i++) {
    Start-Sleep -Seconds 1
    $listening = Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue
}
if (-not $listening) {
    throw "The simulator is not listening on TCP $Port after 30 seconds. Run '$simulator -h -o' in a console to see why."
}
$bound = ($listening | Select-Object -ExpandProperty LocalAddress -Unique) -join ', '
Write-Host "OK: the simulator listens on TCP $Port ($bound)."
if (-not $Local -and $bound -notmatch '0\.0\.0\.0|::') {
    Write-Warning "The simulator listens on $bound only, so the CAs cannot reach it. Utimaco's guides reach a simulator on another computer at 3001@<address>; check the simulator's settings."
}

if (-not $Local) {
    if (Get-NetFirewallRule -DisplayName $ruleName -ErrorAction SilentlyContinue) {
        Write-Host "The firewall rule '$ruleName' already exists. It is kept as it is."
    } else {
        New-NetFirewallRule -DisplayName $ruleName -Direction Inbound -Protocol TCP -LocalPort $Port -RemoteAddress $AllowFrom -Action Allow -Profile Any | Out-Null
        Write-Host ("Allowed TCP $Port from " + ($AllowFrom -join ', ') + '.')
    }
}

$device = "$Port@127.0.0.1"
Write-Host ''
Write-Host "csadm Dev=$device GetState"
& $csadm "Dev=$device" GetState
Write-Host "csadm Dev=$device ListFirmware"
$firmware = & $csadm "Dev=$device" ListFirmware 2>&1 | Out-String
Write-Host $firmware
if ($firmware -notmatch '(?i)\bcxi\b') {
    Write-Warning 'ListFirmware does not show the CXI module. The CNG key storage provider needs it.'
}

Write-Host ''
Write-Host 'OK: the simulator is installed and running. Restart this computer once and run'
Write-Host "  & '$csadm' Dev=$device GetState"
Write-Host 'to check that it comes back; Foundry has not checked whether the simulator keeps its users and keys across a restart.'
Write-Host 'Next, run Connect-LabCaToHsm.ps1 on each CA. This script did not restart the computer.'
