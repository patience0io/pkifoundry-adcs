<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It creates one Generation 2 Hyper-V reference VM and an empty
dynamic VHDX attached to a trusted Windows Server or Windows 11 installation ISO so you can install, patch,
generalize with Sysprep, and lock a clean reusable template VHDX for future lab builds.

1. On the Hyper-V host, save this file in C:\PkiFoundry as New-LabTemplateVm.ps1.
2. Compare the file hash with the one PKI Foundry for AD CS shows for this script:

   Get-FileHash C:\PkiFoundry\New-LabTemplateVm.ps1 -Algorithm SHA256

3. Run in an elevated Windows PowerShell window. For a Windows Server 2025 template (offline by default):

   Set-Location C:\PkiFoundry
   .\New-LabTemplateVm.ps1 -Lab -VmName TMP-WS2025-CORE -TemplateVhdx D:\Hyper-V\Templates\WS2025-Core.vhdx -IsoPath D:\ISOs\WS2025.iso -Start

   For a Windows 11 template (Generation 2 + Secure Boot + virtual TPM required):

   .\New-LabTemplateVm.ps1 -Lab -VmName TMP-WIN11 -TemplateVhdx D:\Hyper-V\Templates\Win11.vhdx -IsoPath D:\ISOs\Win11.iso -DiskSizeBytes 80GB -EnableTpm -Start

4. Type the builder VM name when asked. Complete OS installation in the VM console, apply updates (including any
   Checkpoint Cumulative Update + Latest Cumulative Update), run DISM /StartComponentCleanup /ResetBase, and
   generalize with sysprep /generalize /oobe /shutdown.
5. Do NOT boot the builder VM again after Sysprep shuts it down. Remove the builder VM (keeping the VHDX),
   compact with Optimize-VHD -Mode Full, verify its SHA-256, and set IsReadOnly to $true.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Create a Generation 2 Hyper-V reference builder VM and VHDX from a trusted ISO to prepare a reusable lab template.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  Creates a Generation 2 VM with UEFI Secure Boot (MicrosoftWindows), Automatic Checkpoints disabled,
  a new dynamic VHDX at -TemplateVhdx, and attaches -IsoPath as the primary boot DVD.
  Leaves the VM disconnected from all networks by default for air-gapped and clean-source preparation.
  Pass -SwitchName only when your preparation posture explicitly permits temporary controlled network access.
  Pass -EnableTpm for Windows 11 templates (required by Windows 11 hardware validation).

  Computes and prints the SHA-256 hash of -IsoPath before creating anything so you can verify media integrity
  and record provenance. Refuses to overwrite an existing VHDX or VM. Downloads nothing and changes no existing VM.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $VmName,

    [Parameter(Mandatory = $true)]
    [string] $TemplateVhdx,

    [Parameter(Mandatory = $true)]
    [string] $IsoPath,

    [long] $DiskSizeBytes = 60GB,

    [long] $MemoryStartupBytes = 4GB,

    [ValidateRange(1, 16)]
    [int] $ProcessorCount = 2,

    [string] $SwitchName,

    [switch] $EnableTpm,

    [switch] $Start,

    [Parameter(Mandatory = $true)]
    [switch] $Lab
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

if (-not $Lab) {
    throw 'Refusing to continue. Read this script, then pass -Lab if this reference VM is for an isolated lab template.'
}

if (-not (Get-Command -Name New-VM -ErrorAction SilentlyContinue)) {
    throw 'Refusing to continue. The Hyper-V PowerShell module is not available on this computer. Run this on the Hyper-V host.'
}

$vmTrimmed = $VmName.Trim()
if ($vmTrimmed -notmatch '^[A-Za-z0-9][A-Za-z0-9-]{0,30}$') {
    throw "Refusing to continue. '$VmName' is not a valid VM name: use 1 to 31 letters, digits, or hyphens."
}

if (-not (Test-Path -LiteralPath $IsoPath -PathType Leaf)) {
    throw "Refusing to continue. The installation ISO was not found: $IsoPath"
}
if ([System.IO.Path]::GetExtension($IsoPath) -ine '.iso') {
    throw 'Refusing to continue. -IsoPath must point to a .iso file.'
}

if ([System.IO.Path]::GetExtension($TemplateVhdx) -ine '.vhdx') {
    throw 'Refusing to continue. -TemplateVhdx must end with .vhdx.'
}
if (Test-Path -LiteralPath $TemplateVhdx) {
    throw "Refusing to continue. A file already exists at $TemplateVhdx. This script never overwrites an existing template."
}
if (Get-VM -Name $vmTrimmed -ErrorAction SilentlyContinue) {
    throw "Refusing to continue. A VM named '$vmTrimmed' already exists. Remove or rename it first."
}

$useSwitch = -not [string]::IsNullOrWhiteSpace($SwitchName)
if ($useSwitch) {
    $sw = Get-VMSwitch -Name $SwitchName -ErrorAction SilentlyContinue
    if ($null -eq $sw) {
        throw "Refusing to continue. No Hyper-V virtual switch is named '$SwitchName'."
    }
    if ([string]$sw.SwitchType -eq 'External') {
        Write-Warning "Switch '$SwitchName' is External. Ensure temporary preparation connectivity stays strictly separate from any operational offline Root CA."
    }
}

$isoItem = Get-Item -LiteralPath $IsoPath
Write-Host "Computing SHA-256 of source ISO: $($isoItem.FullName) ..."
$isoHash = (Get-FileHash -LiteralPath $isoItem.FullName -Algorithm SHA256).Hash

$diskGb = [math]::Round($DiskSizeBytes / 1GB, 0)
$memGb = [math]::Round($MemoryStartupBytes / 1GB, 1)
Write-Host ''
Write-Host "LAB ONLY. This creates Generation 2 reference builder VM '$vmTrimmed' to build a reusable template VHDX."
Write-Host "  Source ISO:    $($isoItem.FullName)"
Write-Host "  ISO SHA-256:   $isoHash"
Write-Host "  Target VHDX:   $TemplateVhdx ($diskGb GB dynamic, GPT/UEFI)"
Write-Host "  Resources:     $memGb GB memory, $ProcessorCount processor(s), Secure Boot: MicrosoftWindows, vTPM: $([bool]$EnableTpm)"
Write-Host "  Prep network:  $(if ($useSwitch) { $SwitchName } else { 'None (disconnected / offline build)' })"
Write-Host 'PKI Foundry for AD CS is not running this script. Verify the ISO SHA-256 above against Microsoft documentation before proceeding.'
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. Nothing was created.'
}

$vhdxDir = Split-Path -Parent $TemplateVhdx
if (-not [string]::IsNullOrWhiteSpace($vhdxDir) -and -not (Test-Path -LiteralPath $vhdxDir)) {
    New-Item -ItemType Directory -Force -Path $vhdxDir | Out-Null
}

New-VHD -Path $TemplateVhdx -SizeBytes $DiskSizeBytes -Dynamic | Out-Null
$vmFolder = Join-Path $vhdxDir $vmTrimmed
if ($useSwitch) {
    New-VM -Name $vmTrimmed -Generation 2 -MemoryStartupBytes $MemoryStartupBytes -VHDPath $TemplateVhdx -SwitchName $SwitchName -Path $vmFolder | Out-Null
}
else {
    New-VM -Name $vmTrimmed -Generation 2 -MemoryStartupBytes $MemoryStartupBytes -VHDPath $TemplateVhdx -Path $vmFolder | Out-Null
}

Set-VMProcessor -VMName $vmTrimmed -Count $ProcessorCount
Set-VM -VMName $vmTrimmed -AutomaticCheckpointsEnabled $false -AutomaticStartAction Nothing -Notes "PKI Foundry for AD CS template builder VM. ISO SHA-256: $isoHash"
Set-VMFirmware -VMName $vmTrimmed -EnableSecureBoot On -SecureBootTemplate 'MicrosoftWindows'
$dvd = Add-VMDvdDrive -VMName $vmTrimmed -Path $isoItem.FullName -Passthru
Set-VMFirmware -VMName $vmTrimmed -FirstBootDevice $dvd

if ($EnableTpm) {
    Set-VMKeyProtector -VMName $vmTrimmed -NewLocalKeyProtector
    Enable-VMTPM -VMName $vmTrimmed
}

if ($Start) {
    Start-VM -Name $vmTrimmed
}

Write-Host ''
Write-Host "Created reference builder VM '$vmTrimmed' with disk '$TemplateVhdx'."
Write-Host 'Next steps:'
Write-Host "  1. Open its console: vmconnect.exe localhost $vmTrimmed"
Write-Host '  2. Install Windows from the ISO (for Windows 11, press Ctrl+Shift+F3 at OOBE to enter Audit Mode).'
Write-Host '  3. Apply updates (Checkpoint + Latest Cumulative .msu), then run:'
Write-Host '       dism.exe /Online /Cleanup-Image /StartComponentCleanup /ResetBase'
Write-Host '       C:\Windows\System32\Sysprep\sysprep.exe /generalize /oobe /shutdown'
Write-Host '  4. Do NOT boot the builder VM again after shutdown. Remove the VM (keeping the VHDX), run Optimize-VHD -Mode Full, record its SHA-256, and set IsReadOnly to $true.'
