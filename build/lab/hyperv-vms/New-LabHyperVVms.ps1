<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It changes the Hyper-V host: it creates virtual machines and virtual disks.

1. On the Hyper-V host, create C:\PkiFoundry and save this file there as New-LabHyperVVms.ps1.
2. Compare the file hash with the one PKI Foundry for AD CS shows for this script:

   Get-FileHash C:\PkiFoundry\New-LabHyperVVms.ps1 -Algorithm SHA256

3. Have a sysprepped (generalized) template VHDX for the servers, and one for the Windows 11 client if your design has one. Keep each template read-only. Every VM disk is a differencing disk that depends on it.
   -CreateInternalSwitch creates the lab's internal switch if it is not there, and -HostAddress gives this host an address on it.
4. Open an elevated Windows PowerShell session and run the lines PKI Foundry for AD CS shows for your design. For example:

   Set-Location C:\PkiFoundry
   .\New-LabHyperVVms.ps1 -Lab -TemplateVhdx D:\Hyper-V\Templates\WS2025-Desktop.vhdx -SwitchName P0-LabNet -CreateInternalSwitch -HostAddress 10.10.10.1/24 -VmRoot D:\Hyper-V\Lab -VmName LAB-DC01,LAB-ROOTCA01,LAB-ISSCA01 -DisconnectedVmName LAB-ROOTCA01

   An offline VM, such as an offline root CA, built on its own needs no switch:

   .\New-LabHyperVVms.ps1 -Lab -TemplateVhdx D:\Hyper-V\Templates\WS2025-Desktop.vhdx -VmRoot D:\Hyper-V\Lab -VmName LAB-ROOTCA01

5. Type the number of VMs when asked. Add -Start to start them, or start them yourself. Each VM boots into Windows setup (OOBE) from the template.
6. After setup, run the address line PKI Foundry for AD CS shows for each VM in its console. The lab adapter is named Lab, and the guest can find it by that name.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Create lab virtual machines on a Hyper-V host from a sysprepped template VHDX. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  For each name in -VmName it creates a differencing disk from -TemplateVhdx and a
  generation 2 VM under -VmRoot. Its network adapter is named Lab, connected to
  -SwitchName, with device naming on so the guest sees the name. Automatic checkpoints
  are turned off. -EnableTpm adds a virtual TPM with a local key protector to every VM
  on the line, which Windows 11 needs. -TpmVmName adds one only to the VMs it names, such
  as a member server that holds a TPM virtual smart card. -Start starts each VM after it is created.

  -CreateInternalSwitch creates -SwitchName as an internal switch when it does not exist.
  -HostAddress (such as 10.10.10.1/24) gives this host that address on an internal switch,
  so you can reach the VMs from the host.

  Without -SwitchName, every VM's Lab adapter is left unconnected, as for an offline root
  CA built on its own; -CreateInternalSwitch and -HostAddress then are refused.

  -DisconnectedVmName lists VMs, such as an offline root CA, whose Lab adapter is left
  not connected. Guest services are turned on for them, so Copy-VMFile can move files in.

  -UplinkSwitchName and -UplinkVmName add a second adapter, named Uplink, to the listed
  VMs, for example on the Default Switch for internet access through the host.

  It refuses to continue when the Hyper-V module is missing, the template is not a VHDX,
  is mounted on the host, or is a VM's own disk (being the parent of running lab VMs is
  expected and fine), a switch does not exist (and -CreateInternalSwitch is not set),
  a name is not a valid computer name, a VM or disk with that name already exists, or a
  name in -DisconnectedVmName or -UplinkVmName is not in -VmName. It warns when the
  template is not read-only and when a switch is external, because an external switch
  lets lab VMs reach your network.

  It does not install Windows, roles, or features inside the VMs. It does not join a
  domain, set an address inside a VM, or name the guest computer. It does not delete or
  change an existing VM, disk, or switch, except to add -HostAddress to this host's
  adapter on an internal switch. It does not download anything.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $TemplateVhdx,

    [Parameter(Mandatory = $true)]
    [string[]] $VmName,

    [string] $SwitchName,

    [Parameter(Mandatory = $true)]
    [string] $VmRoot,

    [switch] $CreateInternalSwitch,

    [string] $HostAddress,

    [string[]] $DisconnectedVmName = @(),

    [string] $UplinkSwitchName,

    [string[]] $UplinkVmName = @(),

    [long] $MemoryStartupBytes = 4GB,

    [ValidateRange(1, 16)]
    [int] $ProcessorCount = 2,

    [switch] $EnableTpm,

    [string[]] $TpmVmName = @(),

    [long] $DataDiskSizeBytes = 0,

    [switch] $Start,

    [Parameter(Mandatory = $true)]
    [Alias('ConfirmIntent')]
    [switch] $Lab
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

if (-not $Lab) {
    throw 'Refusing to continue. Read this script, then pass -Lab if these VMs are for an isolated lab.'
}

if (-not (Get-Command -Name New-VM -ErrorAction SilentlyContinue)) {
    throw 'Refusing to continue. The Hyper-V PowerShell module is not available on this computer. Run this on the Hyper-V host.'
}

if (-not (Test-Path -LiteralPath $TemplateVhdx -PathType Leaf)) {
    throw "Refusing to continue. The template VHDX was not found: $TemplateVhdx"
}
if ([System.IO.Path]::GetExtension($TemplateVhdx) -ine '.vhdx') {
    throw 'Refusing to continue. The template must be a .vhdx file.'
}
# A running lab VM holds the template open as its differencing disk's parent, so Get-VHD reports it
# Attached. That is expected. Refuse only when the template is mounted on this host or is a VM's own disk.
$templatePath = (Get-Item -LiteralPath $TemplateVhdx).FullName
$template = Get-VHD -Path $templatePath
if ($null -ne $template.DiskNumber) {
    throw "Refusing to continue. The template VHDX is mounted on this host as disk $($template.DiskNumber). Dismount it first: Dismount-VHD -Path '$templatePath'"
}
$owners = @(Get-VM | Get-VMHardDiskDrive | Where-Object { $_.Path -ieq $templatePath } | ForEach-Object { $_.VMName } | Sort-Object -Unique)
if ($owners.Count -gt 0) {
    throw "Refusing to continue. The template VHDX is the disk of VM $($owners -join ', ') itself, so it can change. Remove it from that VM first."
}
if (-not (Get-Item -LiteralPath $TemplateVhdx).IsReadOnly) {
    Write-Warning 'The template VHDX is not read-only. A change to it breaks every differencing disk made from it. Consider marking it read-only.'
}

# Without -SwitchName there is no lab network: every VM is created unconnected.
$noSwitch = [string]::IsNullOrWhiteSpace($SwitchName)
$switch = $null
$createSwitch = $false
if ($noSwitch) {
    if ($CreateInternalSwitch -or $HostAddress) {
        throw 'Refusing to continue. -CreateInternalSwitch and -HostAddress need -SwitchName.'
    }
}
else {
    $switch = Get-VMSwitch -Name $SwitchName -ErrorAction SilentlyContinue
    if ($null -eq $switch) {
        if (-not $CreateInternalSwitch) {
            throw "Refusing to continue. No Hyper-V virtual switch is named '$SwitchName'. Create it first, or pass -CreateInternalSwitch."
        }
        $createSwitch = $true
    }
    elseif ([string]$switch.SwitchType -eq 'External') {
        Write-Warning "Switch '$SwitchName' is external. Lab VMs on it can reach your network. An isolated lab usually uses a private or internal switch."
    }
}

$hostIp = $null
$hostPrefix = 0
if ($HostAddress) {
    if ($HostAddress -notmatch '^(\d{1,3}(\.\d{1,3}){3})/(\d{1,2})$') {
        throw "Refusing to continue. -HostAddress must look like 10.10.10.1/24."
    }
    $hostIp = $Matches[1]
    $hostPrefix = [int]$Matches[3]
    $parsed = $null
    if (-not [System.Net.IPAddress]::TryParse($hostIp, [ref]$parsed) -or $hostPrefix -lt 8 -or $hostPrefix -gt 30) {
        throw "Refusing to continue. -HostAddress '$HostAddress' is not a usable IPv4 address and prefix."
    }
    if (-not $createSwitch -and [string]$switch.SwitchType -ne 'Internal') {
        throw "Refusing to continue. -HostAddress needs an internal switch, and '$SwitchName' is $($switch.SwitchType)."
    }
}

if ($UplinkVmName.Count -gt 0) {
    if (-not $UplinkSwitchName) {
        throw 'Refusing to continue. -UplinkVmName needs -UplinkSwitchName.'
    }
    $uplinkSwitch = Get-VMSwitch -Name $UplinkSwitchName -ErrorAction SilentlyContinue
    if ($null -eq $uplinkSwitch) {
        throw "Refusing to continue. No Hyper-V virtual switch is named '$UplinkSwitchName' for the second adapter."
    }
    if ([string]$uplinkSwitch.SwitchType -eq 'External') {
        Write-Warning "Switch '$UplinkSwitchName' is external. VMs with an Uplink adapter on it can reach your network."
    }
}

$names = @($VmName | ForEach-Object { $_.Trim() } | Where-Object { $_.Length -gt 0 })
if ($names.Count -eq 0) {
    throw 'Refusing to continue. Pass at least one name in -VmName.'
}
$seen = @{}
foreach ($name in $names) {
    if ($name -notmatch '^[A-Za-z0-9][A-Za-z0-9-]{0,14}$') {
        throw "Refusing to continue. '$name' is not a valid computer name: use 1 to 15 letters, digits, or hyphens."
    }
    if ($seen.ContainsKey($name.ToUpperInvariant())) {
        throw "Refusing to continue. '$name' appears more than once in -VmName."
    }
    $seen[$name.ToUpperInvariant()] = $true
    if (Get-VM -Name $name -ErrorAction SilentlyContinue) {
        throw "Refusing to continue. A VM named '$name' already exists. This script does not change existing VMs."
    }
    $disk = Join-Path (Join-Path $VmRoot $name) "$name.vhdx"
    if (Test-Path -LiteralPath $disk) {
        throw "Refusing to continue. A disk already exists at $disk. This script does not overwrite disks."
    }
}

foreach ($listed in @($DisconnectedVmName) + @($UplinkVmName) + @($TpmVmName)) {
    if (-not $seen.ContainsKey($listed.Trim().ToUpperInvariant())) {
        throw "Refusing to continue. '$listed' is in -DisconnectedVmName, -UplinkVmName or -TpmVmName but not in -VmName."
    }
}
$disconnected = @($DisconnectedVmName | ForEach-Object { $_.Trim().ToUpperInvariant() })
$uplinked = @($UplinkVmName | ForEach-Object { $_.Trim().ToUpperInvariant() })
$withTpm = @($TpmVmName | ForEach-Object { $_.Trim().ToUpperInvariant() })
foreach ($name in $uplinked) {
    if ($disconnected -contains $name) {
        throw "Refusing to continue. '$name' cannot be both disconnected and given an Uplink adapter."
    }
}

$memoryGb = [math]::Round($MemoryStartupBytes / 1GB, 1)
Write-Host "LAB ONLY. This creates $($names.Count) VM(s) on this Hyper-V host: $($names -join ', ')."
$switchText = if ($noSwitch) { 'none, every VM is unconnected' } else { $SwitchName }
Write-Host "Template: $TemplateVhdx. Switch: $switchText. Folder: $VmRoot. Memory: $memoryGb GB. Processors: $ProcessorCount. TPM: $([bool]$EnableTpm). Start: $([bool]$Start)."
if ($createSwitch) {
    Write-Host "It first creates the internal switch '$SwitchName'."
}
if ($hostIp) {
    Write-Host "This host gets $HostAddress on '$SwitchName' if it does not have that address already."
}
if ($disconnected.Count -gt 0) {
    Write-Host "Not connected to any switch: $($disconnected -join ', ')."
}
if ($uplinked.Count -gt 0) {
    Write-Host "Second adapter on '$UplinkSwitchName': $($uplinked -join ', ')."
}
if ($withTpm.Count -gt 0 -and -not $EnableTpm) {
    Write-Host "Virtual TPM: $($withTpm -join ', ')."
}
if ($DataDiskSizeBytes -gt 0) {
    Write-Host "Secondary data disk (D:): $([math]::Round($DataDiskSizeBytes / 1GB, 0)) GB dynamic VHDX per VM."
}
Write-Host 'It does not install roles, join a domain, or change existing VMs. PKI Foundry for AD CS is not running this script.'
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. No VM was created.'
}

if ($createSwitch) {
    New-VMSwitch -Name $SwitchName -SwitchType Internal | Out-Null
    Write-Host "Created internal switch $SwitchName."
}
if ($hostIp) {
    $hostAdapter = Get-NetAdapter | Where-Object { $_.Name -eq "vEthernet ($SwitchName)" } | Select-Object -First 1
    if ($null -eq $hostAdapter) {
        throw "The host adapter 'vEthernet ($SwitchName)' was not found. No VM was created."
    }
    $existing = Get-NetIPAddress -InterfaceIndex $hostAdapter.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue | Where-Object { $_.IPAddress -eq $hostIp }
    if ($null -eq $existing) {
        New-NetIPAddress -InterfaceIndex $hostAdapter.ifIndex -IPAddress $hostIp -PrefixLength $hostPrefix | Out-Null
        Write-Host "Gave this host $HostAddress on $SwitchName."
    }
}

$created = @()
try {
    foreach ($name in $names) {
        $folder = Join-Path $VmRoot $name
        New-Item -ItemType Directory -Force -Path $folder | Out-Null
        $disk = Join-Path $folder "$name.vhdx"
        New-VHD -Path $disk -ParentPath $TemplateVhdx -Differencing | Out-Null
        $isDisconnected = $noSwitch -or ($disconnected -contains $name.ToUpperInvariant())
        if ($isDisconnected) {
            New-VM -Name $name -Generation 2 -MemoryStartupBytes $MemoryStartupBytes -VHDPath $disk -Path $VmRoot | Out-Null
        }
        else {
            New-VM -Name $name -Generation 2 -MemoryStartupBytes $MemoryStartupBytes -VHDPath $disk -SwitchName $SwitchName -Path $VmRoot | Out-Null
        }
        $created += $name
        Get-VMNetworkAdapter -VMName $name | Select-Object -First 1 | Rename-VMNetworkAdapter -NewName 'Lab'
        Set-VMNetworkAdapter -VMName $name -Name 'Lab' -DeviceNaming On
        if ($isDisconnected) {
            Enable-VMIntegrationService -VMName $name -Name 'Guest Service Interface'
        }
        if ($uplinked -contains $name.ToUpperInvariant()) {
            Add-VMNetworkAdapter -VMName $name -SwitchName $UplinkSwitchName -Name 'Uplink' -DeviceNaming On
        }
        Set-VMProcessor -VMName $name -Count $ProcessorCount
        Set-VM -Name $name -AutomaticCheckpointsEnabled $false -Notes "PKI Foundry for AD CS lab VM. Differencing disk from $TemplateVhdx."
        if ($EnableTpm -or ($withTpm -contains $name.ToUpperInvariant())) {
            Set-VMKeyProtector -VMName $name -NewLocalKeyProtector
            Enable-VMTPM -VMName $name
        }
        if ($DataDiskSizeBytes -gt 0) {
            $dataDisk = Join-Path $folder "$name-Data.vhdx"
            if (Test-Path -LiteralPath $dataDisk) {
                throw "Refusing to continue. A data disk already exists at $dataDisk."
            }
            New-VHD -Path $dataDisk -SizeBytes $DataDiskSizeBytes -Dynamic | Out-Null
            Add-VMHardDiskDrive -VMName $name -ControllerType SCSI -Path $dataDisk | Out-Null
        }
        if ($Start) {
            Start-VM -Name $name
        }
        Write-Host "Created $name."
    }
}
catch {
    if ($created.Count -gt 0) {
        Write-Warning ("Stopped after creating: " + ($created -join ', ') + ". Those VMs are left as they are for you to inspect.")
    }
    throw
}

Write-Host "Done. Created $($created.Count) VM(s). Finish Windows setup in each one, then run its address line from PKI Foundry for AD CS to set the fixed address and name the guest before the readiness step."
