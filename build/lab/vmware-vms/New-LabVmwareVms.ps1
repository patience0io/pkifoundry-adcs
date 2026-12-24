<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It changes the VMware Workstation Pro host: it creates virtual machines.

1. On the Workstation host, create C:\PkiFoundry and save this file there as New-LabVmwareVms.ps1.
2. Compare the file hash with the one PKI Foundry for AD CS shows for this script:

   Get-FileHash C:\PkiFoundry\New-LabVmwareVms.ps1 -Algorithm SHA256

3. Prepare these in VMware Workstation Pro first. The script cannot do them, because Workstation has no supported
   command line for them:
   - A template VM: UEFI firmware, one network adapter, not encrypted, Windows installed from trusted media, then
     VMware Tools installed and updates applied. Disconnect the adapter, remove preparation NAT, clear Connect at
     power on, and run sysprep /generalize /oobe /shutdown. While powered off, take a snapshot named after the
     template (for example WS2025-Core-Sysprep). Each VM gets an independent full clone, which
     needs the template's size in free space. A name in -LinkedVmName gets a linked clone instead: it takes little
     space, and needs the template and snapshot kept unchanged. For a group you install from an ISO instead, skip the template: pass -IsoPath.
   - The lab network: a private host-only network just for the lab. Edit > Virtual Network Editor > Add Network
     (for example VMnet10), Host-only, with "Use local DHCP service" turned off. Not VMnet0 (bridged to your
     network) and not VMnet8 (Workstation's NAT network, which gives VMs internet access and DHCP).
4. Open an elevated Windows PowerShell session and run the lines PKI Foundry for AD CS shows for your design. For example:

   Set-Location C:\PkiFoundry
   .\New-LabVmwareVms.ps1 -Lab -TemplateVmx 'D:\VMware\Templates\WS2025-Desktop\WS2025-Desktop.vmx' -TemplateSnapshot 'WS2025-Desktop-Sysprep' -VmRoot 'D:\VMware\Lab' -Vmnet VMnet10 -VmName LAB-DC01,LAB-ROOTCA01,LAB-ISSCA01 -DisconnectedVmName LAB-ROOTCA01 -MacAddress LAB-DC01=00:50:56:3A:0A:0A,LAB-ISSCA01=00:50:56:3A:0A:15 -UsbVmName LAB-ROOTCA01 -VtpmVmName LAB-ROOTCA01

   From an ISO instead of a template (a new empty disk; the VM boots the ISO and you install Windows):

   .\New-LabVmwareVms.ps1 -Lab -IsoPath 'D:\ISO\WindowsServer2025.iso' -VmRoot 'D:\VMware\Lab' -Vmnet VMnet10 -VmName LAB-PKIJMP01 -MacAddress LAB-PKIJMP01=00:50:56:3A:0A:20

5. Review the plan and type CONFIRM. If vmrun cannot verify a custom network, first verify its name, Host-only,
   DHCP off, subnet and mask in Virtual Network Editor. Only then type CONFIRM followed by the network name as shown.
   -UsbVmName adds a virtual controller. No physical USB device is required during creation.
   For -VtpmVmName the script asks Workstation to open the VM powered off. If needed, use File > Open.
   Use VM > Settings > Options > Access Control > Encrypt, then Hardware > Add > Trusted Platform Module.
   Add -Start only for VMs ready to boot. For manual starts, verify the MAC in
   VM > Settings > Network Adapter > Advanced. Each VM boots into Windows setup (OOBE).
   A VM made from an ISO boots the ISO instead: press a key when it asks, and install Windows.
6. After setup, run the address line PKI Foundry for AD CS shows for each VM in its console. It finds the lab adapter
   by the fixed MAC address this script set.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Create lab virtual machines in VMware Workstation Pro as full or linked clones of a sysprepped template snapshot, or empty
  from an ISO. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  For each name in -VmName it runs vmrun clone <template> <VmRoot\name\name.vmx> full|linked -snapshot=<snapshot>
  -cloneName=<name>, then edits only the new VM's .vmx file while the VM is powered off:
  - displayName, and memsize and numvcpus from -MemoryMB and -ProcessorCount;
  - the first adapter (ethernet0) on the custom network -Vmnet, or not present for a name in -DisconnectedVmName;
  - a fixed MAC address from -MacAddress (NAME=00:50:56:XX:YY:ZZ). Workstation accepts manual MAC addresses
    from 00:50:56:00:00:00 to 00:50:56:3F:FF:FF only;
  - a USB 3 (xHCI) controller for a name in -UsbVmName, so it can take a USB drive, YubiKey, YubiHSM, or reader;
  - an annotation that names the template and snapshot.

  Each clone is full, so it does not need the template afterwards. -LinkedVmName selects linked clones, which
  need the template and its snapshot unchanged for as long as they exist. ISO VMs always have their own disks.

  -VtpmVmName names VMs that get encryption and a vTPM. They must be full clones. For these VMs the script rejects -Start and requests a Workstation tab without sending a power-on command.
  You configure encryption and the TPM in Workstation. No encryption password is passed to the script.

  -SubnetIP and -SubnetMask let the script compare the planned network with vmrun output. If vmrun omits a
  custom VMnet, verify it in Virtual Network Editor before confirming by name. An active device entry naming that
  VMnet in vmnetnat.conf blocks creation. A missing device entry cannot establish the network type.

  Without -Vmnet, every VM's adapter is left out, as for an offline root CA built on its own.

  With -IsoPath instead of -TemplateVmx and -TemplateSnapshot, it writes a new .vmx for each VM itself (UEFI with
  Secure Boot, an LSI Logic SAS controller, a new growable disk of -OsDiskGB made with vmware-vdiskmanager.exe,
  and a SATA CD drive with the ISO), then sets the same values as above. The empty disk makes the VM boot the ISO,
  and you install Windows in each VM. -GuestOs windows11-64 is for a Windows 11 client, which still needs
  encryption and a virtual TPM added in Workstation before its first start.

  -StartPrepared <vmx> -Vmnet <name> -ExpectedMac <address> is for a networked VM after manual hardware
  setup. It checks the adapter and starts that VM without creating or editing it. Both start paths recheck
  the fixed MAC in the VMX after vmrun returns. The guest command checks the actual adapter in Windows.

  Creation stops when both or neither of -TemplateVmx and -IsoPath are given, the ISO is missing or is
  not a .iso file, vmware-vdiskmanager.exe is not beside vmrun.exe (ISO only), vmrun.exe is not found, the template is missing, encrypted, running, has more than
  one network adapter, or has no snapshot by that name, a network check contradicts the design, a name
  is not a valid computer name, a VM folder or .vmx with that name already exists, a MAC address is outside the
  Workstation range or used twice, a name in another list is not in -VmName, a name is in both -LinkedVmName and
  -VtpmVmName, -LinkedVmName is used with an ISO, or the volume for -VmRoot has too little free space. It warns when the template does
  not use UEFI firmware, when it shares host folders, or when a custom network requires manual confirmation.

  It does not create the VMnet, encrypt a VM, add a virtual TPM, install roles, join a domain, set an address
  inside a VM, or name the guest computer. It never edits an existing VM's configuration or deletes a VM.
  It does not download anything.

  A Windows 11 VM needs a virtual TPM, and Workstation adds one only to an encrypted VM. Create it with the New
  Virtual Machine wizard instead of this script. For a server that needs a vTPM, encrypt the
  independent VM and add the Trusted Platform Module in its settings before its first start.
#>
[CmdletBinding(DefaultParameterSetName = 'Create')]
param(
    [Parameter(Mandatory = $true, ParameterSetName = 'Prepared')]
    [string] $StartPrepared,

    [Parameter(Mandatory = $true, ParameterSetName = 'Prepared')]
    [ValidatePattern('^00:50:56:[0-3][0-9A-Fa-f]:[0-9A-Fa-f]{2}:[0-9A-Fa-f]{2}$')]
    [string] $ExpectedMac,

    [Parameter(ParameterSetName = 'Create')]
    [string] $TemplateVmx,

    [Parameter(ParameterSetName = 'Create')]
    [string] $TemplateSnapshot,

    [Parameter(ParameterSetName = 'Create')]
    [string] $IsoPath,

    [Parameter(ParameterSetName = 'Create')]
    [ValidateRange(32, 2048)]
    [int] $OsDiskGB = 60,

    [Parameter(ParameterSetName = 'Create')]
    [ValidateSet('windows2019srvnext-64', 'windows11-64')]
    [string] $GuestOs = 'windows2019srvnext-64',

    [Parameter(Mandatory = $true, ParameterSetName = 'Create')]
    [string] $VmRoot,

    [Parameter(Mandatory = $true, ParameterSetName = 'Create')]
    [string[]] $VmName,

    [Parameter(ParameterSetName = 'Create')]
    [Parameter(Mandatory = $true, ParameterSetName = 'Prepared')]
    [string] $Vmnet,

    [Parameter(ParameterSetName = 'Create')]
    [string] $SubnetIP,
    [Parameter(ParameterSetName = 'Create')]
    [string] $SubnetMask,

    [Parameter(ParameterSetName = 'Create')]
    [string[]] $DisconnectedVmName = @(),

    [Parameter(ParameterSetName = 'Create')]
    [string[]] $MacAddress = @(),

    [Parameter(ParameterSetName = 'Create')]
    [string[]] $UsbVmName = @(),

    [Parameter(ParameterSetName = 'Create')]
    [string[]] $VtpmVmName = @(),

    [Parameter(ParameterSetName = 'Create')]
    [string[]] $LinkedVmName = @(),

    [Parameter(ParameterSetName = 'Create')]
    [ValidateRange(2048, 65536)]
    [int] $MemoryMB = 2048,

    [Parameter(ParameterSetName = 'Create')]
    [ValidateRange(1, 16)]
    [int] $ProcessorCount = 1,

    [string] $VmrunPath,

    [Parameter(ParameterSetName = 'Create')]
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

# .vmx files are plain key = "value" lines. Latin-1 reads and writes every byte unchanged, whatever .encoding says.
$latin1 = [System.Text.Encoding]::GetEncoding(28591)

function Find-Vmrun {
    param([string] $Path)
    if ($Path) {
        if (Test-Path -LiteralPath $Path -PathType Leaf) { return (Get-Item -LiteralPath $Path).FullName }
        throw "Refusing to continue. vmrun.exe was not found at $Path."
    }
    $candidates = @()
    foreach ($key in @('HKLM:\SOFTWARE\WOW6432Node\VMware, Inc.\VMware Workstation', 'HKLM:\SOFTWARE\VMware, Inc.\VMware Workstation')) {
        $item = Get-ItemProperty -LiteralPath $key -Name InstallPath -ErrorAction SilentlyContinue
        if ($null -ne $item -and $item.InstallPath) { $candidates += (Join-Path $item.InstallPath 'vmrun.exe') }
    }
    $command = Get-Command -Name vmrun.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($null -ne $command) { $candidates += $command.Path }
    foreach ($base in @(${env:ProgramFiles(x86)}, $env:ProgramFiles)) {
        if ($base) { $candidates += (Join-Path $base 'VMware\VMware Workstation\vmrun.exe') }
    }
    foreach ($candidate in $candidates) {
        if ($candidate -and (Test-Path -LiteralPath $candidate -PathType Leaf)) { return $candidate }
    }
    throw 'Refusing to continue. vmrun.exe was not found. Install VMware Workstation Pro, or pass -VmrunPath.'
}

function Read-Vmx {
    param([string] $Path)
    $map = @{}
    foreach ($line in [System.IO.File]::ReadAllLines($Path, $latin1)) {
        if ($line -match '^\s*([^=#\s]+)\s*=\s*"(.*)"\s*$') {
            $map[$Matches[1].ToLowerInvariant()] = $Matches[2]
        }
    }
    return $map
}

function Set-VmxValue {
    param([string] $Path, [System.Collections.Specialized.OrderedDictionary] $Values, [string[]] $Remove = @())
    $drop = @($Remove | ForEach-Object { $_.ToLowerInvariant() }) + @($Values.Keys | ForEach-Object { ([string]$_).ToLowerInvariant() })
    $kept = New-Object System.Collections.Generic.List[string]
    $uuidAt = -1
    foreach ($line in [System.IO.File]::ReadAllLines($Path, $latin1)) {
        if ($line -match '^\s*([^=#\s]+)\s*=') {
            $key = $Matches[1].ToLowerInvariant()
            if ($drop -contains $key) { continue }
            if ($uuidAt -lt 0 -and $key.StartsWith('uuid.')) { $uuidAt = $kept.Count }
        }
        $kept.Add($line)
    }
    # Workstation's manual MAC procedure puts ethernet[n].address above the uuid lines, so new values go there.
    $added = @($Values.Keys | ForEach-Object { '{0} = "{1}"' -f $_, $Values[$_] })
    if ($uuidAt -lt 0) { $uuidAt = $kept.Count }
    $kept.InsertRange($uuidAt, [string[]]$added)
    [System.IO.File]::WriteAllLines($Path, $kept.ToArray(), $latin1)
}

function Get-RunningVmx {
    param([string] $Vmrun)
    $out = @(& $Vmrun -T ws list)
    if ($LASTEXITCODE -ne 0) { throw "vmrun list failed: $($out -join ' ')" }
    return @($out | Where-Object { $_ -match '\.vmx\s*$' } | ForEach-Object { $_.Trim() })
}

# A missing row is inconclusive. A NAT device entry can disprove isolation, never prove it.
function Test-LabVmnet {
    param([string] $Name, [string[]] $Networks, [bool] $Listed, [string[]] $NatConfig,
          [string] $ExpectedIP, [string] $ExpectedMask)
    if ($Name -notmatch '^VMnet(?:[2-7]|9|1[0-9])$') {
        throw "Refusing to continue. Choose a dedicated network (VMnet2 through VMnet19, excluding VMnet8)."
    }
    foreach ($line in $NatConfig) {
        if ($line -match '^\s*device\s*=\s*([^#;]+)' -and $Matches[1] -match ('\b' + $Name + '\b')) {
            throw "Refusing to continue. vmnetnat.conf identifies $Name as a NAT device. Check Virtual Network Editor."
        }
    }
    $found = $false
    $complete = $false
    foreach ($line in $Networks) {
        # vmrun -T ws listHostNetworks: INDEX NAME TYPE DHCP SUBNET MASK
        $parts = @($line.Trim() -split '\s+')
        if ($parts.Count -lt 2 -or $parts[1] -ine $Name) { continue }
        if ($found) { throw "Refusing to continue. Multiple entries for $Name in vmrun." }
        $found = $true
        if ($parts.Count -lt 3 -or $parts[2] -notmatch '^host-?only$') {
            throw "Refusing to continue. vmrun reports a non-host-only or unknown type for $Name."
        }
        if ($parts.Count -ge 4 -and $parts[3] -match '^(true|enabled|yes|on|1)$') {
            throw "Refusing to continue. Disable DHCP on $Name in Virtual Network Editor."
        }
        if ($parts.Count -ge 6 -and $ExpectedIP -and
            ($parts[4] -ne $ExpectedIP -or $parts[5] -ne $ExpectedMask)) {
            throw "Refusing to continue. $Name does not match the planned subnet $ExpectedIP and mask $ExpectedMask."
        }
        $complete = $parts.Count -ge 6 -and $parts[3] -match '^(false|disabled|no|off|0)$'
    }
    return $Listed -and $found -and $complete
}

function Confirm-LabVmCreation {
    param([bool] $ManualNetwork, [string] $Vmnet, [string] $SubnetIP, [string] $SubnetMask)
    $required = 'CONFIRM'
    if ($manualNetwork) {
        Write-Warning "vmrun could not verify $Vmnet. Check Edit > Virtual Network Editor. Stop if $Vmnet is missing, bridged, NAT, or has DHCP on."
        if ($SubnetIP) { Write-Host "Required subnet IP $SubnetIP, subnet mask $SubnetMask." }
        $required = "CONFIRM $Vmnet"
    }
    $confirm = Read-Host "Type $required to continue"
    if ([string]::IsNullOrWhiteSpace($confirm) -or $confirm.Trim() -ine $required) {
        throw 'Confirmation did not match. No VM was created.'
    }
}

function Assert-LabVmNetwork {
    param([hashtable] $Result, [string] $Name, [string] $Vmnet, [bool] $Offline)
    $active = @($result.Keys | Where-Object { $_ -match '^ethernet\d+\.present$' -and $result[$_] -ieq 'TRUE' })
    if ($Offline) {
        if ($active.Count -ne 0) { throw "Unexpected adapter on offline VM $name. Leaving it powered off." }
    }
    elseif ($active.Count -ne 1 -or $active[0] -ine 'ethernet0.present' -or
        $result['ethernet0.connectiontype'] -ine 'custom' -or $result['ethernet0.vnet'] -ine $Vmnet) {
        throw "Unexpected network configuration for $name. Leaving it powered off."
    }
}

function Set-LabVmValues {
    param([string] $Path, [System.Collections.Specialized.OrderedDictionary] $Values, [string] $Mac)
    $remove = @()
    if ($Mac) {
        # Replace inherited address settings together, before the first power-on.
        $Values['ethernet0.addressType'] = 'static'
        $Values['ethernet0.address'] = $Mac
        $remove = @('ethernet0.generatedAddress', 'ethernet0.generatedAddressOffset')
    }
    Set-VmxValue -Path $Path -Values $Values -Remove $remove
}

function Assert-LabVmMac {
    param([hashtable] $Config, [string] $Name, [string] $Mac, [string] $Stage)
    $type = $Config['ethernet0.addressType']
    $address = $Config['ethernet0.address']
    $generated = $Config['ethernet0.generatedAddress']
    if ($type -ine 'static' -or $address -ine $Mac -or $Config.ContainsKey('ethernet0.generatedAddress') -or
        $Config.ContainsKey('ethernet0.generatedAddressOffset')) {
        if (!$type) { $type = 'missing' }
        if (!$address) { $address = 'missing' }
        if (!$generated) { $generated = 'none' }
        throw "$Name $Stage - expected static MAC $Mac. VMX type: $type, address: $address, generated: $generated. With the VM powered off, set $Mac in VM > Settings > Network Adapter > Advanced. Verify with Get-NetAdapter in Windows."
    }
}

# A successful clone command and an empty VMX are insufficient. Check the referenced
# disk files before reporting success or booting a newly created VM.
function Assert-LabVmDisk {
    param([hashtable] $Config, [string] $Path)
    $folder = Split-Path -Parent $Path
    $disks = @($Config.Keys | Where-Object {
        $_ -match '^(scsi|sata|ide|nvme)\d+:\d+\.filename$' -and $Config[$_] -match '\.vmdk$' -and
        $Config[($_ -replace '\.filename$', '.present')] -ne 'FALSE'
    })
    if (!$disks.Count) { throw "No virtual disk configured in $Path. Inspect the VM folder before retrying." }
    foreach ($entry in $disks) {
        $disk = $Config[$entry]
        if (![IO.Path]::IsPathRooted($disk)) { $disk = Join-Path $folder $disk }
        if (![IO.File]::Exists($disk) -or (Get-Item -LiteralPath $disk -Force -ErrorAction Stop).Length -eq 0) {
            throw "Missing or empty virtual disk $disk referenced by $Path. Inspect the clone and its parent before retrying."
        }
    }
}

function Confirm-LabVmConfiguration {
    param([string] $Path, [string] $Name, [string] $Vmnet, [bool] $Offline, [string] $Mac, [string] $Vmrun, [switch] $Start, [switch] $NewVm)
    $config = Read-Vmx -Path $Path
    if ($NewVm) { Assert-LabVmDisk -Config $config -Path $Path }
    if ($config.ContainsKey('encryption.data') -and !$config.ContainsKey('ethernet0.present')) {
        throw "Cannot check the encrypted VMX for $Name. Verify the adapter manually in Workstation before starting it there. Expected network: $Vmnet, MAC: $Mac."
    }
    Assert-LabVmNetwork -Result $config -Name $Name -Vmnet $Vmnet -Offline $Offline
    if ($Mac) { Assert-LabVmMac -Config $config -Name $Name -Mac $Mac -Stage 'before start' }
    if (!$Start) { return }

    $out = @(& $Vmrun -T ws start $Path gui)
    if ($LASTEXITCODE -ne 0) { throw "vmrun start failed for $Name. $($out -join ' ')" }
    if ($Mac) {
        # Workstation may rewrite the VMX on power-on. Never repair a running VM here.
        try { $started = Read-Vmx -Path $Path }
        catch { throw "$Name may be running. Cannot recheck $Path after start. Verify MAC $Mac in Workstation and with Get-NetAdapter in Windows. $_" }
        Assert-LabVmMac -Config $started -Name $Name -Mac $Mac -Stage 'after start (VM may be running)'
    }
}

function New-LabTemplateClone {
    param([string] $Vmrun, [string] $TemplatePath, [string] $TemplateSnapshot,
          [string] $Name, [string] $Vmx, [string[]] $Linked = @())
    $cloneMode = if ($Linked -contains $Name) { 'linked' } else { 'full' }
    $out = @(& $Vmrun -T ws clone $TemplatePath $Vmx $cloneMode "-snapshot=$TemplateSnapshot" "-cloneName=$Name")
    if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $Vmx -PathType Leaf)) {
        throw "vmrun clone failed for ${Name}: $($out -join ' ')"
    }
    return $cloneMode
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

function Get-LabTemplateBytes {
    param([string] $TemplatePath)
    # A full clone merges the snapshot chain, so the template's disk files together are the most it can need.
    $disks = @(Get-ChildItem -LiteralPath (Split-Path -Parent $TemplatePath) -Filter '*.vmdk' -File -ErrorAction SilentlyContinue)
    return [long]($disks | Measure-Object -Property Length -Sum | ForEach-Object { $_.Sum })
}

# A linked clone cannot be encrypted for a vTPM while its parent is not, and an ISO VM has no parent.
function Assert-LabCloneLists {
    param([string[]] $Linked, [string[]] $WithTpm, [bool] $FromIso)
    if ($FromIso -and $Linked.Count) {
        throw 'Refusing to continue. -LinkedVmName needs a template. A VM installed from an ISO always gets its own disk.'
    }
    $both = @($Linked | Where-Object { $WithTpm -contains $_ })
    if ($both.Count) {
        throw "Refusing to continue. $($both -join ', ') is in both -LinkedVmName and -VtpmVmName. A VM with a vTPM needs a full clone."
    }
}

function Open-LabVmTab {
    param([string] $Vmrun, [string] $Path)
    # Workstation documents -t for opening a tab. Do not request power-on or edit inventory files.
    $app = Join-Path (Split-Path -Parent $Vmrun) 'vmware.exe'
    try {
        if (!(Test-Path -LiteralPath $app -PathType Leaf)) { throw "Cannot locate $app" }
        Start-Process -FilePath $app -ArgumentList '-t', ('"{0}"' -f $Path) -ErrorAction Stop
        Write-Host 'Requested a Workstation tab. Verify that the VM appears in the library and remains powered off.'
    }
    catch { Write-Warning "Could not open Workstation. $($_.Exception.Message)" }
    Write-Host "If the VM is missing from the library, use File > Open and select $Path"
}

if ($Start -and $VtpmVmName.Count) {
    throw 'Do not combine -Start and -VtpmVmName. Configure encryption and the TPM before first boot.'
}
$vmrun = Find-Vmrun -Path $VmrunPath
if ($PSCmdlet.ParameterSetName -eq 'Prepared') {
    if ($Vmnet -notmatch '^VMnet(?:[2-7]|9|1[0-9])$' -or $StartPrepared -notmatch '\.vmx$') {
        throw 'Pass a prepared .vmx path and a dedicated lab VMnet.'
    }
    $prepared = Get-Item -LiteralPath $StartPrepared
    Confirm-LabVmConfiguration -Path $prepared.FullName -Name $prepared.BaseName -Vmnet $Vmnet -Offline $false -Mac $ExpectedMac -Vmrun $vmrun -Start
    return
}

$fromIso = -not [string]::IsNullOrWhiteSpace($IsoPath)
if ($GuestOs -eq 'windows11-64' -and $OsDiskGB -lt 64) {
    if ($PSBoundParameters.ContainsKey('OsDiskGB')) { throw 'Refusing to continue. Windows 11 needs -OsDiskGB 64 or more.' }
    $OsDiskGB = 64
}
if ($fromIso -eq (-not [string]::IsNullOrWhiteSpace($TemplateVmx))) {
    throw 'Refusing to continue. Pass either -TemplateVmx with -TemplateSnapshot (clones), or -IsoPath (install from an ISO), not both or neither.'
}

if ($fromIso) {
    if (-not (Test-Path -LiteralPath $IsoPath -PathType Leaf)) {
        throw "Refusing to continue. The ISO was not found: $IsoPath"
    }
    if ([System.IO.Path]::GetExtension($IsoPath) -ine '.iso') {
        throw 'Refusing to continue. -IsoPath must be a .iso file.'
    }
    $IsoPath = (Get-Item -LiteralPath $IsoPath).FullName
    $vdisk = Join-Path (Split-Path -Parent $vmrun) 'vmware-vdiskmanager.exe'
    if (-not (Test-Path -LiteralPath $vdisk -PathType Leaf)) {
        throw "Refusing to continue. vmware-vdiskmanager.exe was not found beside vmrun.exe ($vdisk). It makes the new disks."
    }
    $source = "ISO $IsoPath (new $OsDiskGB GB disk each, guest OS $GuestOs)"
}
else {
    if ([string]::IsNullOrWhiteSpace($TemplateSnapshot)) {
        throw 'Refusing to continue. -TemplateVmx needs -TemplateSnapshot, the source for every clone.'
    }
    if (-not (Test-Path -LiteralPath $TemplateVmx -PathType Leaf)) {
        throw "Refusing to continue. The template VM was not found: $TemplateVmx"
    }
    if ([System.IO.Path]::GetExtension($TemplateVmx) -ine '.vmx') {
        throw 'Refusing to continue. -TemplateVmx must be the template VM''s .vmx file.'
    }
    $templatePath = (Get-Item -LiteralPath $TemplateVmx).FullName
    $template = Read-Vmx -Path $templatePath
    if ($template.ContainsKey('encryption.keysafe') -or $template.ContainsKey('encryption.data')) {
        throw 'Refusing to continue. The template VM is encrypted. Clone an unencrypted template, then encrypt a clone that needs a virtual TPM.'
    }
    if (-not $template.ContainsKey('ethernet0.present') -or $template['ethernet0.present'] -ine 'TRUE') {
        throw 'Refusing to continue. The template VM has no network adapter (ethernet0). Add one adapter to the template, then take the snapshot again.'
    }
    foreach ($key in $template.Keys) {
        if ($key -match '^ethernet([1-9]\d*)\.present$' -and $template[$key] -ieq 'TRUE') {
            throw "Refusing to continue. The template VM has a second network adapter (ethernet$($Matches[1])). Leave only one, so no lab VM gets an unplanned path out."
        }
    }
    if (-not $template.ContainsKey('firmware') -or $template['firmware'] -ine 'efi') {
        Write-Warning 'The template does not use UEFI firmware (firmware = "efi"). Secure Boot and a virtual TPM need UEFI.'
    }
    foreach ($key in $template.Keys) {
        if ($key -match '^sharedfolder\d+\.present$' -and $template[$key] -ieq 'TRUE') {
            Write-Warning 'The template shares a host folder. Every clone inherits it. Remove shared folders from lab VMs, above all from an offline CA.'
            break
        }
    }
    if ((Get-RunningVmx -Vmrun $vmrun) -contains $templatePath) {
        throw 'Refusing to continue. The template VM is running. Cloning needs it powered off and unchanged.'
    }
    $snapshots = @(& $vmrun -T ws listSnapshots $templatePath)
    if ($LASTEXITCODE -ne 0) {
        throw "Refusing to continue. vmrun could not list the template's snapshots: $($snapshots -join ' ')"
    }
    if (-not (@($snapshots | Select-Object -Skip 1 | ForEach-Object { $_.Trim() }) -contains $TemplateSnapshot)) {
        throw "Refusing to continue. The template has no snapshot named '$TemplateSnapshot'. Take it while the sysprepped template is powered off."
    }
    $source = "Template $templatePath, snapshot '$TemplateSnapshot'"
}

# Without -Vmnet there is no lab network: every VM is created without an adapter.
$noNetwork = [string]::IsNullOrWhiteSpace($Vmnet)
$manualNetwork = $false
if (-not $noNetwork) {
    if ([bool]$SubnetIP -ne [bool]$SubnetMask) { throw 'Supply both -SubnetIP and -SubnetMask.' }
    $natFile = Join-Path $env:ProgramData 'VMware\vmnetnat.conf'
    $natConfig = @()
    if (Test-Path -LiteralPath $natFile -PathType Leaf) {
        try { $natConfig = @(Get-Content -LiteralPath $natFile -ErrorAction Stop) }
        catch { Write-Warning 'Could not read vmnetnat.conf. Verify the network in Virtual Network Editor.' }
    }
    $networks = @(& $vmrun -T ws listHostNetworks)
    $listed = $LASTEXITCODE -eq 0
    $manualNetwork = -not (Test-LabVmnet -Name $Vmnet -Networks $networks -Listed $listed -NatConfig $natConfig -ExpectedIP $SubnetIP -ExpectedMask $SubnetMask)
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
    $folder = Join-Path $VmRoot $name
    if (Test-Path -LiteralPath $folder) {
        throw "Refusing to continue. $folder already exists. This script does not change or overwrite existing VMs."
    }
}

foreach ($listed in @($DisconnectedVmName) + @($UsbVmName) + @($VtpmVmName) + @($LinkedVmName)) {
    if (-not $seen.ContainsKey($listed.Trim().ToUpperInvariant())) {
        throw "Refusing to continue. '$listed' is in -DisconnectedVmName, -UsbVmName, -VtpmVmName or -LinkedVmName but not in -VmName."
    }
}
$disconnected = @($DisconnectedVmName | ForEach-Object { $_.Trim().ToUpperInvariant() })
$withUsb = @($UsbVmName | ForEach-Object { $_.Trim().ToUpperInvariant() })

$withTpm = @($VtpmVmName | ForEach-Object { $_.Trim().ToUpperInvariant() })
$linked = @($LinkedVmName | ForEach-Object { $_.Trim().ToUpperInvariant() })
Assert-LabCloneLists -Linked $linked -WithTpm $withTpm -FromIso $fromIso
$ownDisk = @($names | Where-Object { $linked -notcontains $_ })
$macs = @{}
$usedMacs = @{}
foreach ($entry in $MacAddress) {
    if ($entry -notmatch '^\s*([A-Za-z0-9-]+)\s*=\s*(00:50:56:[0-3][0-9A-Fa-f]:[0-9A-Fa-f]{2}:[0-9A-Fa-f]{2})\s*$') {
        throw "Refusing to continue. '$entry' must look like LAB-DC01=00:50:56:3A:0A:0A, within 00:50:56:00:00:00 to 00:50:56:3F:FF:FF."
    }
    $who = $Matches[1].ToUpperInvariant()
    $mac = $Matches[2].ToUpperInvariant()
    if (-not $seen.ContainsKey($who)) {
        throw "Refusing to continue. '$who' has a MAC address but is not in -VmName."
    }
    if ($disconnected -contains $who -or $noNetwork) {
        throw "Refusing to continue. '$who' has no network adapter, so it cannot have a MAC address."
    }
    if ($macs.ContainsKey($who)) {
        throw "Refusing to continue. Multiple MAC addresses supplied for $who."
    }
    if ($usedMacs.ContainsKey($mac)) {
        throw "Refusing to continue. MAC address $mac is given twice."
    }
    $usedMacs[$mac] = $true
    $macs[$who] = $mac
}

$kind = if ($fromIso) { 'new VM(s) to install from the ISO' } else { 'VM(s) from the template' }
Write-Host "LAB ONLY. This creates $($names.Count) $kind in VMware Workstation Pro: $($names -join ', ')."
$networkText = if ($noNetwork) { 'none, every VM has no adapter' } elseif ($manualNetwork) { "$Vmnet (manual check required)" } else { "$Vmnet (host-only)" }
Write-Host "$source. Network: $networkText. Folder: $VmRoot. Memory: $MemoryMB MB. Processors: $ProcessorCount. Start: $([bool]$Start)."
Write-Host "vmrun: $vmrun"
if ($disconnected.Count -gt 0) {
    Write-Host "No network adapter: $($disconnected -join ', ')."
}
foreach ($who in $macs.Keys) {
    Write-Host "Fixed MAC address for ${who}: $($macs[$who])."
}
if ($withUsb.Count -gt 0) {
    Write-Host "Virtual USB 3 controller: $($withUsb -join ', '). No USB device is required or attached during creation."
}
if ($withTpm.Count) {
    Write-Host "Open in Workstation powered off for manual encryption and vTPM setup: $($withTpm -join ', ')."
}
if (!$fromIso -and $ownDisk.Count) {
    Write-Host "Independent full clones: $($ownDisk -join ', '). Each copy can take several minutes."
}
if ($linked.Count) {
    Write-Host "Linked clones: $($linked -join ', '). Keep the template and its snapshot unchanged while these VMs exist."
}
# A Windows install from an ISO needs about 15 GB. A full clone needs up to the template's size. Each VM also needs room to start.
$perOwn = if ($fromIso) { 15GB } else { (Get-LabTemplateBytes -TemplatePath $templatePath) + 1GB }
Assert-LabDiskSpace -Path $VmRoot -Needed ($ownDisk.Count * $perOwn + $linked.Count * 1GB)
Write-Host 'It does not create the VMnet, encrypt a VM, add a vTPM, or install roles. PKI Foundry for AD CS is not running this script.'
Confirm-LabVmCreation -ManualNetwork $manualNetwork -Vmnet $Vmnet -SubnetIP $SubnetIP -SubnetMask $SubnetMask

$created = @()
try {
    foreach ($name in $names) {
        $folder = Join-Path $VmRoot $name
        $vmx = Join-Path $folder "$name.vmx"
        if ($fromIso) {
            New-Item -ItemType Directory -Path $folder | Out-Null
            $vmdk = Join-Path $folder "$name.vmdk"
            # -t 0: one growable file. -a lsilogic matches the LSI Logic SAS controller the .vmx below uses.
            $out = @(& $vdisk -c -s "${OsDiskGB}GB" -a lsilogic -t 0 $vmdk)
            if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $vmdk -PathType Leaf)) {
                throw "vmware-vdiskmanager failed for ${name}: $($out -join ' ')"
            }
            $base = @(
                '.encoding = "windows-1252"',
                'config.version = "8"',
                'virtualHW.version = "19"',
                ('guestOS = "{0}"' -f $GuestOs),
                'firmware = "efi"',
                'uefi.secureBoot.enabled = "TRUE"',
                'scsi0.present = "TRUE"',
                'scsi0.virtualDev = "lsisas1068"',
                'scsi0:0.present = "TRUE"',
                ('scsi0:0.fileName = "{0}.vmdk"' -f $name),
                'sata0.present = "TRUE"',
                'sata0:1.present = "TRUE"',
                'sata0:1.deviceType = "cdrom-image"',
                ('sata0:1.fileName = "{0}"' -f $IsoPath),
                'sata0:1.startConnected = "TRUE"',
                'ethernet0.virtualDev = "e1000e"',
                'ethernet0.addressType = "generated"',
                'tools.syncTime = "FALSE"'
            )
            [System.IO.File]::WriteAllLines($vmx, [string[]]$base, $latin1)
        }
        else {
            Write-Host "Cloning the template for $name..."
            $cloneMode = New-LabTemplateClone -Vmrun $vmrun -TemplatePath $templatePath -TemplateSnapshot $TemplateSnapshot -Name $name -Vmx $vmx -Linked $linked
        }
        $key = $name.ToUpperInvariant()
        $values = New-Object System.Collections.Specialized.OrderedDictionary
        $values['displayName'] = $name
        $values['memsize'] = [string]$MemoryMB
        $values['numvcpus'] = [string]$ProcessorCount
        $values['annotation'] = if ($fromIso) { "PKI Foundry for AD CS lab VM. Installed from $IsoPath." } else { "PKI Foundry for AD CS lab VM. $cloneMode clone of $templatePath, snapshot $TemplateSnapshot." }
        if ($noNetwork -or ($disconnected -contains $key)) {
            $values['ethernet0.present'] = 'FALSE'
        }
        else {
            $values['ethernet0.present'] = 'TRUE'
            $values['ethernet0.connectionType'] = 'custom'
            $values['ethernet0.vnet'] = $Vmnet
            $values['ethernet0.startConnected'] = 'TRUE'
        }
        if ($withUsb -contains $key) {
            $values['usb.present'] = 'TRUE'
            $values['usb_xhci.present'] = 'TRUE'
        }
        Set-LabVmValues -Path $vmx -Values $values -Mac $macs[$key]
        $offline = $noNetwork -or ($disconnected -contains $key)
        Confirm-LabVmConfiguration -Path $vmx -Name $name -Vmnet $Vmnet -Offline $offline -Mac $macs[$key] -Vmrun $vmrun -Start:$Start -NewVm
        $created += $name
        if ($Start) {
            Write-Host "Created and started $name ($vmx)."
        } else {
            Write-Host "Created $name on disk. Powered off."
            if ($withTpm -contains $key) {
                Open-LabVmTab -Vmrun $vmrun -Path $vmx
                Write-Host 'Keep it off. If Workstation mentions an unencrypted parent, cancel and verify that this is the independent VM.'
                Write-Host 'Use VM > Settings > Options > Access Control > Encrypt. Keep the password outside Foundry.'
                Write-Host 'After encryption, select Hardware > Add > Trusted Platform Module > Finish. Verify the TPM before power-on.'
            } else {
                Write-Host "In Workstation, use File > Open and select $vmx"
                Write-Host 'Finish any required hardware setup before powering on.'
            }
        }
        if ($offline) { Write-Host "$name has no network adapter. After setup, use the rename step only." }
    }
}
catch {
    Write-Warning "Check the folder for $name under $VmRoot before retrying. Any files already written remain in place."
    if ($created.Count -gt 0) {
        Write-Warning ("Stopped after creating: " + ($created -join ', ') + ". Those VMs are left as they are for you to inspect.")
    }
    throw
}

if ($fromIso) {
    Write-Host 'At first power-on, press a key to boot the ISO when prompted. Install Windows and the latest cumulative update.'
}
Write-Host "Done. Created $($created.Count) VM(s). After Windows setup, follow Set it up in PKI Foundry for AD CS before readiness."
