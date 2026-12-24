<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It changes one lab VM's .vmx file on the VMware Workstation Pro host.

1. On the Workstation host, save this file in C:\PkiFoundry as Set-LabVmwareUsb.ps1 and compare its hash with the one
   PKI Foundry for AD CS shows:

   Get-FileHash C:\PkiFoundry\Set-LabVmwareUsb.ps1 -Algorithm SHA256

2. Find the device's vendor and product IDs (VID:PID). Plug it into the host and read them from Device Manager
   (Details > Hardware Ids, VID_xxxx&PID_yyyy), or from the VM's vmware.log line "USB: Found device".
   Yubico devices use vendor ID 1050. A YubiKey 5 with OTP, FIDO, and CCID reports product ID 0407; a YubiHSM 2
   reports 0030. Check yours: the product ID changes with the enabled interfaces.
3. Power the VM off (not suspended). Then, in an elevated Windows PowerShell session:

   Set-Location C:\PkiFoundry
   .\Set-LabVmwareUsb.ps1 -Lab -VmxPath 'D:\VMware\Lab\LAB-ISSCA01\LAB-ISSCA01.vmx' -AutoConnect 1050:0407 -SmartCardPassthrough

4. Type the VM's file name when asked. Start the VM. The device connects to it at power-on and leaves the host.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Give one powered-off lab VM in VMware Workstation Pro a USB 3 controller and, optionally, USB devices that connect
  at power-on, for testing hardware-backed keys. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  It copies the .vmx file to <name>.vmx.lab-<time>.bak, then sets:
  - usb.present and usb_xhci.present to TRUE: a USB 3 controller. A VM needs a USB controller to use USB devices and
    smart card readers.
  - usb.autoConnect.deviceN = "vid:XXXX pid:YYYY" for each -AutoConnect entry, in the form of VMware KB 343950
    (formerly 1648): Workstation connects that device to this VM when the VM powers on, on any host port.
  - With -SmartCardPassthrough, usb.generic.allowCCID = "TRUE". By default Workstation shares a USB smart card
    reader (CCID) with the VM through a virtual reader, so the guest sees a generic reader instead of the device.
    This setting asks Workstation to pass the CCID device itself through, which a YubiKey's PIV minidriver and
    management tools need. VMware documents it for ESXi; for Workstation it is community-reported. PKI Foundry for
    AD CS has not validated it on every Workstation version.
  - With -AllowHid, usb.generic.allowHID = "TRUE", the setting behind "Show all USB input devices", so the OTP and
    FIDO (HID) interfaces of a YubiKey can be passed through. A HID device that is passed through stops working on
    the host, including a keyboard.

  It refuses to continue when the file is not a .vmx, the VM is encrypted (change USB settings in the Workstation
  settings dialog then), the VM is running or suspended, or an -AutoConnect entry is not VID:PID in hexadecimal.
  It skips a device that already has an auto-connect line.

  It does not connect a device to a running VM (use VM > Removable Devices), install drivers in the guest, change
  any other VM, or download anything. A passed-through device belongs to one VM at a time: the host and every other
  VM lose it until the VM releases it.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $VmxPath,

    [string[]] $AutoConnect = @(),

    [switch] $SmartCardPassthrough,

    [switch] $AllowHid,

    [string] $VmrunPath,

    [Parameter(Mandatory = $true)]
    [Alias('ConfirmIntent')]
    [switch] $Lab
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

if (-not $Lab) {
    throw 'Refusing to continue. Read this script, then pass -Lab if this VM is in an isolated lab.'
}

$latin1 = [System.Text.Encoding]::GetEncoding(28591)

if (-not (Test-Path -LiteralPath $VmxPath -PathType Leaf) -or [System.IO.Path]::GetExtension($VmxPath) -ine '.vmx') {
    throw "Refusing to continue. -VmxPath must be an existing .vmx file: $VmxPath"
}
$vmx = (Get-Item -LiteralPath $VmxPath).FullName
$lines = [System.IO.File]::ReadAllLines($vmx, $latin1)
$values = @{}
foreach ($line in $lines) {
    if ($line -match '^\s*([^=#\s]+)\s*=\s*"(.*)"\s*$') { $values[$Matches[1].ToLowerInvariant()] = $Matches[2] }
}
if ($values.ContainsKey('encryption.keysafe') -or $values.ContainsKey('encryption.data')) {
    throw 'Refusing to continue. This VM is encrypted, so its settings live in encrypted form. Add the USB controller in VM > Settings and connect devices from VM > Removable Devices.'
}
$folder = Split-Path -Parent $vmx
if (@(Get-ChildItem -LiteralPath $folder -Filter '*.vmss' -File -ErrorAction SilentlyContinue).Count -gt 0) {
    throw 'Refusing to continue. The VM is suspended (.vmss file). Power it on and shut it down, then run this again.'
}

$vmrun = $VmrunPath
if (-not $vmrun) {
    foreach ($base in @(${env:ProgramFiles(x86)}, $env:ProgramFiles)) {
        if ($base -and (Test-Path -LiteralPath (Join-Path $base 'VMware\VMware Workstation\vmrun.exe'))) { $vmrun = Join-Path $base 'VMware\VMware Workstation\vmrun.exe'; break }
    }
}
if ($vmrun -and (Test-Path -LiteralPath $vmrun -PathType Leaf)) {
    $running = @(& $vmrun -T ws list | ForEach-Object { ([string]$_).Trim() })
    if ($running -contains $vmx) {
        throw 'Refusing to continue. The VM is running. Workstation rewrites the .vmx file while a VM runs; shut it down first.'
    }
}
else {
    Write-Warning 'vmrun.exe was not found, so this script cannot check that the VM is off. Make sure it is shut down.'
}

$devices = @()
foreach ($entry in $AutoConnect) {
    if ($entry -notmatch '^\s*([0-9A-Fa-f]{4}):([0-9A-Fa-f]{4})\s*$') {
        throw "Refusing to continue. '$entry' must be VID:PID in hexadecimal, such as 1050:0407."
    }
    $devices += ('vid:{0} pid:{1}' -f $Matches[1].ToLowerInvariant(), $Matches[2].ToLowerInvariant())
}

$existing = @($values.Keys | Where-Object { $_ -match '^usb\.autoconnect\.device(\d+)$' })
$next = 0
foreach ($key in $existing) {
    $index = [int]($key -replace '^usb\.autoconnect\.device', '')
    if ($index -ge $next) { $next = $index + 1 }
}
$already = @($existing | ForEach-Object { $values[$_].ToLowerInvariant() })

$set = New-Object System.Collections.Specialized.OrderedDictionary
$set['usb.present'] = 'TRUE'
$set['usb_xhci.present'] = 'TRUE'
foreach ($device in $devices) {
    if ($already -contains $device) {
        Write-Host "Skipping ${device}: it already connects at power-on."
        continue
    }
    $set["usb.autoConnect.device$next"] = $device
    $next++
}
if ($SmartCardPassthrough) { $set['usb.generic.allowCCID'] = 'TRUE' }
if ($AllowHid) { $set['usb.generic.allowHID'] = 'TRUE' }

$fileName = [System.IO.Path]::GetFileName($vmx)
Write-Host "LAB ONLY. This changes $vmx while the VM is off:"
foreach ($key in $set.Keys) { Write-Host ('  {0} = "{1}"' -f $key, $set[$key]) }
Write-Host 'A device that connects at power-on leaves the host and every other VM while this VM runs.'
if ($AllowHid) { Write-Host 'HID passthrough: a passed-through keyboard or token stops typing on the host.' }
Write-Host 'PKI Foundry for AD CS is not running this script.'
$confirm = Read-Host "Type the VM file name ($fileName) to continue"
if ($confirm.Trim() -ine $fileName) {
    throw 'Confirmation did not match. Nothing was changed.'
}

$backup = $vmx + '.lab-' + (Get-Date -Format 'yyyyMMddHHmmss') + '.bak'
Copy-Item -LiteralPath $vmx -Destination $backup
$drop = @($set.Keys | ForEach-Object { ([string]$_).ToLowerInvariant() })
$kept = New-Object System.Collections.Generic.List[string]
foreach ($line in $lines) {
    if ($line -match '^\s*([^=#\s]+)\s*=' -and ($drop -contains $Matches[1].ToLowerInvariant())) { continue }
    $kept.Add($line)
}
foreach ($key in $set.Keys) { $kept.Add(('{0} = "{1}"' -f $key, $set[$key])) }
[System.IO.File]::WriteAllLines($vmx, $kept.ToArray(), $latin1)

Write-Host "Done. Saved the previous file as $backup. Start the VM; to undo, shut it down and copy the backup over the .vmx file."
