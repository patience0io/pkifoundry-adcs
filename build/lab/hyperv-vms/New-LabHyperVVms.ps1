<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It changes the Hyper-V host: it creates virtual machines and virtual disks.

1. On the Hyper-V host, create C:\PkiFoundry and save this file there as New-LabHyperVVms.ps1.
2. Compare the file hash with the one PKI Foundry for AD CS shows for this script:

   Get-FileHash C:\PkiFoundry\New-LabHyperVVms.ps1 -Algorithm SHA256

3. Have a sysprepped (generalized) template VHDX for the servers, and one for the Windows 11 client if your design has one. Keep each template read-only.
   Each VM gets its own disk, copied from the template, so it needs the template's size in free space. The copy takes a while.
   A VM named in -DifferencingVmName shares the template instead. It takes little space, and breaks if the template changes, moves or is deleted.
   Or, for a machine group you chose to install from an ISO, pass -IsoPath instead of -TemplateVhdx: each VM gets a new empty disk and boots from the ISO, and you install Windows yourself.
   -CreateInternalSwitch creates the lab's internal switch if it is not there, and -HostAddress gives this host an address on it.
4. Open an elevated Windows PowerShell session and run the lines PKI Foundry for AD CS shows for your design. For example:

   Set-Location C:\PkiFoundry
   .\New-LabHyperVVms.ps1 -Lab -TemplateVhdx D:\Hyper-V\Templates\WS2025-Desktop.vhdx -SwitchName PKI-LabNet -CreateInternalSwitch -HostAddress 10.10.10.1/24 -VmRoot D:\Hyper-V\Lab -VmName LAB-DC01,LAB-ROOTCA01,LAB-ISSCA01 -DisconnectedVmName LAB-ROOTCA01

   To save space, let the domain controller share the template:

   .\New-LabHyperVVms.ps1 -Lab -TemplateVhdx D:\Hyper-V\Templates\WS2025-Desktop.vhdx -SwitchName PKI-LabNet -VmRoot D:\Hyper-V\Lab -VmName LAB-DC01 -DifferencingVmName LAB-DC01

   An offline VM, such as an offline root CA, built on its own needs no switch:

   .\New-LabHyperVVms.ps1 -Lab -TemplateVhdx D:\Hyper-V\Templates\WS2025-Desktop.vhdx -VmRoot D:\Hyper-V\Lab -VmName LAB-ROOTCA01

   From an ISO instead of a template:

   .\New-LabHyperVVms.ps1 -Lab -IsoPath D:\ISO\WindowsServer2025.iso -SwitchName PKI-LabNet -VmRoot D:\Hyper-V\Lab -VmName LAB-PKIJMP01

5. Type CONFIRM when asked. Add -Start to start them, or start them yourself. Each VM boots into Windows setup (OOBE) from the template.
   A VM made from an ISO boots the ISO instead: press a key when it asks, and install Windows.
6. After setup, run the address line PKI Foundry for AD CS shows for each VM in its console. The lab adapter is named Lab, and the guest can find it by that name.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Create lab virtual machines on a Hyper-V host from a sysprepped template VHDX, or empty from an ISO. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  For each name in -VmName it copies -TemplateVhdx to a new dynamic disk with Convert-VHD and
  creates a generation 2 VM under -VmRoot. The VM does not need the template afterwards. A name
  in -DifferencingVmName gets a differencing disk instead, which needs the template unchanged
  for as long as the VM exists. Before it attaches a new disk of its own, the script checks that
  the disk is dynamic, has no parent and is writable. With -IsoPath instead, each VM gets a new dynamic disk of
  -OsDiskSizeBytes (60 GB by default) and a DVD drive with the ISO, which it boots first; you
  install Windows in each VM. A template is the quicker and repeatable choice. Its network adapter is named Lab, connected to
  -SwitchName, with device naming on so the guest sees the name. Automatic checkpoints
  are turned off. -EnableTpm adds a virtual TPM with a local key protector to every VM
  on the line, which Windows 11 needs. -TpmVmName adds one only to the VMs it names, such
  as a member server that holds a TPM virtual smart card. -Start starts each VM after it is created.

  -CreateInternalSwitch creates -SwitchName as an internal switch when it does not exist.
  -HostAddress (such as 10.10.10.1/24) gives this host that address on an internal switch,
  so you can reach the VMs from the host.

  Without -SwitchName, every VM is offline and has no network adapter.
  -DisconnectedVmName selects individual offline VMs when other VMs use the switch.
  Guest services stay available for Copy-VMFile on offline VMs.

  -UplinkSwitchName and -UplinkVmName add a second adapter, named Uplink, to the listed
  VMs, for example on the Default Switch for internet access through the host.

  It refuses to continue when both or neither of -TemplateVhdx and -IsoPath are given, the
  ISO is missing or is not a .iso file, the Hyper-V module is missing, the template is not a VHDX,
  is mounted on the host, or is a VM's own disk (being the parent of running lab VMs is
  expected and fine), a switch does not exist (and -CreateInternalSwitch is not set),
  a name is not a valid computer name, a VM or disk with that name already exists, a
  name in another list is not in -VmName, -DifferencingVmName is used with an ISO, or the
  volume for -VmRoot has too little free space. It warns when differencing disks are used and
  the template is not read-only, and when a switch is external, because an external switch
  lets lab VMs reach your network.

  It does not install Windows, roles, or features inside the VMs. It does not join a
  domain, set an address inside a VM, or name the guest computer. It does not delete or
  change an existing VM, disk, or switch, except to add -HostAddress to this host's
  adapter on an internal switch. It does not download anything.
#>
[CmdletBinding()]
param(
    [string] $TemplateVhdx,

    [string] $IsoPath,

    [ValidateRange(32GB, 2TB)]
    [long] $OsDiskSizeBytes = 60GB,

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

    [long] $MemoryStartupBytes = 2GB,

    [ValidateRange(1, 16)]
    [int] $ProcessorCount = 1,

    [switch] $EnableTpm,

    [string[]] $TpmVmName = @(),

    [string[]] $DifferencingVmName = @(),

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

function Get-LabFreeBytes {
    param([string] $Path)
    # The VM folder may not exist yet, so read the volume of the nearest parent that does.
    $at = $Path
    while ($at -and -not (Test-Path -LiteralPath $at)) { $at = Split-Path -Parent $at }
    if (-not $at) { return $null }
    $volume = Get-Volume -FilePath $at -ErrorAction SilentlyContinue
    if ($null -eq $volume) { return $null }
    return [long]$volume.SizeRemaining
}

function Assert-LabDiskSpace {
    param([string] $Path, [long] $Needed)
    $free = Get-LabFreeBytes -Path $Path
    $needText = '{0:N0} GB' -f [math]::Ceiling($Needed / 1GB)
    if ($null -eq $free) {
        Write-Warning "Could not read the free space for $Path. These VMs need about $needText to start with."
        return
    }
    $freeText = '{0:N0} GB' -f [math]::Floor($free / 1GB)
    if ($free -lt $Needed) {
        throw "Refusing to continue. These VMs need about $needText in $Path, and $freeText is free. No VM was created."
    }
    Write-Host "Disk space: about $needText needed to start with, $freeText free. The disks grow as you use the VMs."
}

function Assert-LabOwnDisk {
    param([string] $Path)
    $vhd = Get-VHD -Path $Path
    if ([string]$vhd.VhdType -ne 'Dynamic') {
        throw "The new disk $Path is $($vhd.VhdType), not dynamic. It was not attached to a VM."
    }
    if (-not [string]::IsNullOrWhiteSpace($vhd.ParentPath)) {
        throw "The new disk $Path still depends on $($vhd.ParentPath). It was not attached to a VM."
    }
    if ((Get-Item -LiteralPath $Path).IsReadOnly) {
        throw "The new disk $Path is read-only, so Windows could not start from it. It was not attached to a VM."
    }
}

function New-LabOwnDisk {
    param([string] $TemplatePath, [string] $Path)
    try {
        Convert-VHD -Path $TemplatePath -DestinationPath $Path -VHDType Dynamic -ErrorAction Stop
    }
    catch {
        throw "Could not copy the template to $Path. If a running VM shares this template, shut that VM down. Delete $Path if it is there, then try again. $($_.Exception.Message)"
    }
    # The template is read-only. If the new copy inherited that, only the copy is changed.
    $copy = Get-Item -LiteralPath $Path
    if ($copy.IsReadOnly) { $copy.IsReadOnly = $false }
    Assert-LabOwnDisk -Path $Path
}

if (-not (Get-Command -Name New-VM -ErrorAction SilentlyContinue)) {
    throw 'Refusing to continue. The Hyper-V PowerShell module is not available on this computer. Run this on the Hyper-V host.'
}
if ((Get-Service -Name vmms -ErrorAction Stop).Status -ne 'Running') {
    throw 'Start the Hyper-V Virtual Machine Management service on the host before creating lab VMs.'
}

$fromIso = -not [string]::IsNullOrWhiteSpace($IsoPath)
if ($fromIso -eq (-not [string]::IsNullOrWhiteSpace($TemplateVhdx))) {
    throw 'Refusing to continue. Pass either -TemplateVhdx (a sysprepped template) or -IsoPath (install from an ISO), not both or neither.'
}

if ($fromIso -and $DifferencingVmName.Count -gt 0) {
    throw 'Refusing to continue. -DifferencingVmName needs a template. A VM installed from an ISO always gets its own disk.'
}

if ($fromIso) {
    if (-not (Test-Path -LiteralPath $IsoPath -PathType Leaf)) {
        throw "Refusing to continue. The ISO was not found: $IsoPath"
    }
    if ([System.IO.Path]::GetExtension($IsoPath) -ine '.iso') {
        throw 'Refusing to continue. -IsoPath must be a .iso file.'
    }
    $IsoPath = (Get-Item -LiteralPath $IsoPath).FullName
    $source = "ISO $IsoPath (new $([math]::Round($OsDiskSizeBytes / 1GB, 0)) GB disk each)"
}
else {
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
    if ($DifferencingVmName.Count -gt 0 -and -not (Get-Item -LiteralPath $TemplateVhdx).IsReadOnly) {
        Write-Warning 'The template VHDX is not read-only. A change to it breaks every differencing disk made from it. Consider marking it read-only.'
    }
    $source = "Template $TemplateVhdx"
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
    # Checked here as well as below, so an existing data disk stops the run before any VM is created.
    $dataDisk = Join-Path (Join-Path $VmRoot $name) "$name-Data.vhdx"
    if ($DataDiskSizeBytes -gt 0 -and (Test-Path -LiteralPath $dataDisk)) {
        throw "Refusing to continue. A data disk already exists at $dataDisk. This script does not overwrite disks."
    }
}

foreach ($listed in @($DisconnectedVmName) + @($UplinkVmName) + @($TpmVmName) + @($DifferencingVmName)) {
    if (-not $seen.ContainsKey($listed.Trim().ToUpperInvariant())) {
        throw "Refusing to continue. '$listed' is in -DisconnectedVmName, -UplinkVmName, -TpmVmName or -DifferencingVmName but not in -VmName."
    }
}
$disconnected = @($DisconnectedVmName | ForEach-Object { $_.Trim().ToUpperInvariant() })
$uplinked = @($UplinkVmName | ForEach-Object { $_.Trim().ToUpperInvariant() })
$withTpm = @($TpmVmName | ForEach-Object { $_.Trim().ToUpperInvariant() })
foreach ($name in $uplinked) {
    if ($noSwitch -or $disconnected -contains $name) {
        throw "Refusing to continue. '$name' cannot be both disconnected and given an Uplink adapter."
    }
}

$sharing = @($DifferencingVmName | ForEach-Object { $_.Trim().ToUpperInvariant() })
$ownDisk = @($names | Where-Object { $sharing -notcontains $_.ToUpperInvariant() })

$memoryGb = [math]::Round($MemoryStartupBytes / 1GB, 1)
Write-Host "LAB ONLY. This creates $($names.Count) VM(s) on this Hyper-V host: $($names -join ', ')."
$switchText = if ($noSwitch) { 'none, every VM has no network adapter' } else { $SwitchName }
Write-Host "$source. Switch: $switchText. Folder: $VmRoot. Memory: $memoryGb GB. Processors: $ProcessorCount. TPM: $([bool]$EnableTpm). Start: $([bool]$Start)."
if ($createSwitch) {
    Write-Host "It first creates the internal switch '$SwitchName'."
}
if ($hostIp) {
    Write-Host "This host gets $HostAddress on '$SwitchName' if it does not have that address already."
}
if ($disconnected.Count -gt 0) {
    Write-Host "No network adapter: $($disconnected -join ', ')."
}
if ($uplinked.Count -gt 0) {
    Write-Host "Second adapter on '$UplinkSwitchName': $($uplinked -join ', ')."
}
if ($withTpm.Count -gt 0 -and -not $EnableTpm) {
    Write-Host "Virtual TPM: $($withTpm -join ', ')."
}
if (-not $fromIso -and $ownDisk.Count -gt 0) {
    Write-Host "Own disk, copied from the template: $($ownDisk -join ', '). Each copy can take several minutes."
}
if ($sharing.Count -gt 0) {
    Write-Host "Differencing disk: $($sharing -join ', '). Keep the template unchanged and in place while these VMs exist."
}
if ($DataDiskSizeBytes -gt 0) {
    Write-Host "Secondary data disk (D:): $([math]::Round($DataDiskSizeBytes / 1GB, 0)) GB dynamic VHDX per VM."
}
# A Windows install from an ISO needs about 15 GB. A copy needs the template's current size. Each VM also needs room to start.
$perOwn = if ($fromIso) { 15GB } else { (Get-Item -LiteralPath $templatePath).Length + 1GB }
Assert-LabDiskSpace -Path $VmRoot -Needed ($ownDisk.Count * $perOwn + $sharing.Count * 1GB)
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
        if ($fromIso) {
            New-VHD -Path $disk -SizeBytes $OsDiskSizeBytes -Dynamic | Out-Null
            Assert-LabOwnDisk -Path $disk
        }
        elseif ($sharing -notcontains $name.ToUpperInvariant()) {
            Write-Host "Copying the template for $name..."
            New-LabOwnDisk -TemplatePath $templatePath -Path $disk
        }
        else {
            New-VHD -Path $disk -ParentPath $TemplateVhdx -Differencing | Out-Null
        }
        $isDisconnected = $noSwitch -or ($disconnected -contains $name.ToUpperInvariant())
        if ($isDisconnected) {
            New-VM -Name $name -Generation 2 -MemoryStartupBytes $MemoryStartupBytes -VHDPath $disk -Path $VmRoot | Out-Null
        }
        else {
            New-VM -Name $name -Generation 2 -MemoryStartupBytes $MemoryStartupBytes -VHDPath $disk -SwitchName $SwitchName -Path $VmRoot | Out-Null
        }
        $created += $name
        if ($isDisconnected) {
            # Only touch the VM created above. Preserve SCSI transfer and host file delivery.
            Get-VMNetworkAdapter -VMName $name | Remove-VMNetworkAdapter -Confirm:$false
            if (@(Get-VMNetworkAdapter -VMName $name).Count -ne 0) {
                throw "Offline VM '$name' still has a network adapter. Refusing to start it."
            }
            Enable-VMIntegrationService -VMName $name -Name 'Guest Service Interface'
        }
        else {
            Get-VMNetworkAdapter -VMName $name | Select-Object -First 1 | Rename-VMNetworkAdapter -NewName 'Lab'
            Set-VMNetworkAdapter -VMName $name -Name 'Lab' -DeviceNaming On
        }
        if ($uplinked -contains $name.ToUpperInvariant()) {
            Add-VMNetworkAdapter -VMName $name -SwitchName $UplinkSwitchName -Name 'Uplink' -DeviceNaming On
        }
        Set-VMProcessor -VMName $name -Count $ProcessorCount
        if ($fromIso) {
            # The disk is empty, so the VM boots the ISO first. Windows setup asks for a key press to start from it.
            Add-VMDvdDrive -VMName $name -Path $IsoPath
            Set-VMFirmware -VMName $name -FirstBootDevice (Get-VMDvdDrive -VMName $name | Select-Object -First 1)
            Set-VM -Name $name -AutomaticCheckpointsEnabled $false -Notes "PKI Foundry for AD CS lab VM. Installed from $IsoPath."
        }
        elseif ($sharing -notcontains $name.ToUpperInvariant()) {
            Set-VM -Name $name -AutomaticCheckpointsEnabled $false -Notes "PKI Foundry for AD CS lab VM. Own disk, copied from $TemplateVhdx."
        }
        else {
            Set-VM -Name $name -AutomaticCheckpointsEnabled $false -Notes "PKI Foundry for AD CS lab VM. Differencing disk from $TemplateVhdx. Keep that file unchanged."
        }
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

if ($fromIso) {
    Write-Host 'Each VM boots the ISO: start it, press a key when asked, and install Windows. Install the latest cumulative update in each VM before you go on.'
}
Write-Host "Done. Created $($created.Count) VM(s). Finish Windows setup in each one, then run its address line from PKI Foundry for AD CS to set the fixed address and name the guest before the readiness step."
