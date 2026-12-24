# Run both VM scripts from end to end in a temporary folder, with Hyper-V and Workstation replaced by stand-ins.
# They check which disk each VM gets, what is refused, and that a refusal comes before anything is created.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$root = Join-Path ([IO.Path]::GetTempPath()) ('foundry-vmdisks-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $root | Out-Null

function Assert-That([bool] $Condition, [string] $What) { if (-not $Condition) { throw "Failed: $What" } }
function Assert-Rejected([scriptblock] $Action, [string] $Reason) {
    try { & $Action | Out-Null }
    catch {
        if ($_.Exception.Message -notlike "*$Reason*") { throw }
        return
    }
    throw "Expected rejection for $Reason"
}
function Get-Body([string] $Relative) { return [scriptblock]::Create([IO.File]::ReadAllText((Join-Path $repo $Relative))) }

# Shared stand-ins.
$world = @{ Free = 500GB; Calls = New-Object System.Collections.Generic.List[string] }
function Get-Volume { param($FilePath, $ErrorAction) if ($null -ne $world.Free) { [pscustomobject]@{ SizeRemaining = $world.Free } } }
function Read-Host { param($Prompt) return 'CONFIRM' }
function Write-Host { param($Object) $world.Calls.Add("say $Object") }
function Write-Warning { param($Message) $world.Calls.Add("warn $Message") }

try {
    # ---- Hyper-V ----
    $hyperV = Get-Body 'build\lab\hyperv-vms\New-LabHyperVVms.ps1'
    $template = Join-Path $root 'WS2025.vhdx'
    [IO.File]::WriteAllText($template, 'template')
    (Get-Item -LiteralPath $template).IsReadOnly = $true
    $iso = Join-Path $root 'Server.iso'
    [IO.File]::WriteAllText($iso, 'iso')
    $disks = @{}
    $vms = @{}

    function Get-Service { param($Name, $ErrorAction) [pscustomobject]@{ Status = 'Running' } }
    function Get-VMSwitch { param($Name, $ErrorAction) [pscustomobject]@{ SwitchType = 'Internal' } }
    function Get-VM { param($Name, $ErrorAction) }
    function Get-VMHardDiskDrive { process { } }
    function Convert-VHD {
        param($Path, $DestinationPath, $VHDType, $ErrorAction)
        if ($world.ConvertFails) { throw 'The process cannot access the file.' }
        $world.Calls.Add("convert $(Split-Path -Leaf $DestinationPath) $VHDType")
        Copy-Item -LiteralPath $Path -Destination $DestinationPath
        $disks[$DestinationPath] = [pscustomobject]@{ VhdType = $world.MadeType; ParentPath = $world.MadeParent }
    }
    function New-VHD {
        param($Path, $ParentPath, $SizeBytes, [switch] $Differencing, [switch] $Dynamic)
        $kind = if ($Differencing) { 'Differencing' } else { 'Dynamic' }
        $world.Calls.Add("newvhd $(Split-Path -Leaf $Path) $kind")
        [IO.File]::WriteAllText($Path, 'disk')
        $disks[$Path] = [pscustomobject]@{ VhdType = $kind; ParentPath = $ParentPath }
    }
    function Get-VHD {
        param($Path)
        if ($disks.ContainsKey($Path)) { return $disks[$Path] }
        return [pscustomobject]@{ DiskNumber = $null; VhdType = 'Dynamic'; ParentPath = $null }
    }
    function New-VM {
        param($Name, $Generation, $MemoryStartupBytes, $VHDPath, $SwitchName, $Path)
        $world.Calls.Add("newvm $Name")
        $vms[$Name] = @{ Disk = $VHDPath; ReadOnly = (Get-Item -LiteralPath $VHDPath).IsReadOnly; Notes = '' }
    }
    function Set-VM { param($Name, $AutomaticCheckpointsEnabled, $Notes) $vms[$Name].Notes = $Notes }
    function Get-VMNetworkAdapter { param($VMName) }
    function Remove-VMNetworkAdapter { param([switch] $Confirm) process { } }
    function Rename-VMNetworkAdapter { param($NewName) process { } }
    function Set-VMNetworkAdapter { param($VMName, $Name, $DeviceNaming) }
    function Enable-VMIntegrationService { param($VMName, $Name) }
    function Set-VMProcessor { param($VMName, $Count) }
    function Add-VMDvdDrive { param($VMName, $Path) }
    function Get-VMDvdDrive { param($VMName) 'dvd' }
    function Set-VMFirmware { param($VMName, $FirstBootDevice) }
    function Set-VMKeyProtector { param($VMName, [switch] $NewLocalKeyProtector) }
    function Enable-VMTPM { param($VMName) }
    function Add-VMHardDiskDrive { param($VMName, $ControllerType, $Path) }
    function Reset-World {
        $world.Calls.Clear(); $vms.Clear(); $disks.Clear()
        $world.Free = 500GB; $world.ConvertFails = $false; $world.MadeType = 'Dynamic'; $world.MadeParent = ''
        $world.VmRoot = Join-Path $root ([guid]::NewGuid().ToString('N'))
    }
    function Assert-NothingMade([string] $What) {
        Assert-That (-not (Test-Path -LiteralPath $world.VmRoot)) "$What leaves no folder"
        Assert-That (-not ($world.Calls -match '^(convert|newvhd|newvm|clone)')) "$What creates nothing"
    }

    Reset-World
    & $hyperV -Lab -TemplateVhdx $template -SwitchName Lab -VmRoot $world.VmRoot -VmName 'LAB-DC01', 'LAB-WEB01' -DifferencingVmName 'lab-web01'
    Assert-That ($world.Calls -contains 'convert LAB-DC01.vhdx Dynamic') 'a VM gets its own disk by default'
    Assert-That ($world.Calls -contains 'newvhd LAB-WEB01.vhdx Differencing') 'a named VM shares the template'
    Assert-That (-not $vms['LAB-DC01'].ReadOnly) 'the copy of a read-only template is writable'
    Assert-That ((Get-Item -LiteralPath $template).IsReadOnly) 'and the template stays read-only'
    Assert-That ($vms['LAB-DC01'].Notes -like '*Own disk, copied from*' -and $vms['LAB-WEB01'].Notes -like '*Differencing disk from*') 'each VM note says which disk it has'

    Reset-World
    $world.Free = 2GB
    Assert-Rejected { & $hyperV -Lab -TemplateVhdx $template -VmRoot $world.VmRoot -VmName 'A1', 'A2', 'A3' } 'is free. No VM was created'
    Assert-NothingMade 'low disk space'
    & $hyperV -Lab -TemplateVhdx $template -VmRoot $world.VmRoot -VmName 'A1', 'A2' -DifferencingVmName 'A1', 'A2'
    Assert-That ($vms.Count -eq 2) 'the same space is enough for two differencing disks'
    Reset-World
    $world.Free = 20GB
    Assert-Rejected { & $hyperV -Lab -IsoPath $iso -VmRoot $world.VmRoot -VmName 'A1', 'A2' } 'need about 30 GB'
    Assert-NothingMade 'low disk space for an ISO'
    & $hyperV -Lab -IsoPath $iso -VmRoot $world.VmRoot -VmName 'A1'
    Assert-That ($world.Calls -contains 'newvhd A1.vhdx Dynamic') 'an ISO VM gets an empty disk of its own'
    Reset-World
    $world.Free = $null
    & $hyperV -Lab -TemplateVhdx $template -VmRoot $world.VmRoot -VmName 'A1'
    Assert-That ([bool]($world.Calls -match '^warn Could not read the free space')) 'unreadable free space warns and goes on'

    Reset-World
    $world.MadeParent = $template
    Assert-Rejected { & $hyperV -Lab -TemplateVhdx $template -VmRoot $world.VmRoot -VmName 'A1' } 'still depends on'
    Assert-That ($vms.Count -eq 0) 'a disk that still has a parent is not attached'
    Reset-World
    $world.MadeType = 'Fixed'
    Assert-Rejected { & $hyperV -Lab -TemplateVhdx $template -VmRoot $world.VmRoot -VmName 'A1' } 'not dynamic'
    Reset-World
    $world.ConvertFails = $true
    Assert-Rejected { & $hyperV -Lab -TemplateVhdx $template -VmRoot $world.VmRoot -VmName 'A1' } 'shut that VM down'
    Assert-That ($vms.Count -eq 0) 'a failed copy makes no VM'
    Reset-World
    Assert-Rejected { & $hyperV -Lab -IsoPath $iso -VmRoot $world.VmRoot -VmName 'A1' -DifferencingVmName 'A1' } 'needs a template'
    Assert-Rejected { & $hyperV -Lab -TemplateVhdx $template -VmRoot $world.VmRoot -VmName 'A1' -DifferencingVmName 'B1' } 'but not in -VmName'
    Assert-NothingMade 'a bad list'

    # ---- VMware ----
    $vmware = Get-Body 'build\lab\vmware-vms\New-LabVmwareVms.ps1'
    $tools = Join-Path $root 'tools'
    $templates = Join-Path $root 'template'
    New-Item -ItemType Directory -Path $tools, $templates | Out-Null
    $vmx = Join-Path $templates 'WS2025.vmx'
    [IO.File]::WriteAllLines($vmx, [string[]]@('firmware = "efi"', 'ethernet0.present = "TRUE"', 'scsi0:0.present = "TRUE"', 'scsi0:0.fileName = "WS2025.vmdk"'))
    [IO.File]::WriteAllText((Join-Path $templates 'WS2025.vmdk'), 'base')
    [IO.File]::WriteAllText((Join-Path $templates 'WS2025-000001.vmdk'), 'snapshot')
    $log = Join-Path $tools 'calls.txt'
    $vmrun = Join-Path $tools 'vmrun.ps1'
    # vmrun -T ws <command> ...: answers as Workstation does, and copies the template for a clone.
    [IO.File]::WriteAllText($vmrun, @'
$command = $args[2]
if ($command -eq 'list') { 'Total running VMs: 0' }
elseif ($command -eq 'listSnapshots') { 'Total snapshots: 1'; 'Sysprep' }
elseif ($command -eq 'clone') {
    $to = $args[4]
    Add-Content -LiteralPath (Join-Path $PSScriptRoot 'calls.txt') -Value ((Split-Path -Leaf $to) + ' ' + $args[5])
    $folder = Split-Path -Parent $to
    New-Item -ItemType Directory -Path $folder | Out-Null
    Copy-Item -LiteralPath $args[3] -Destination $to
    Copy-Item -LiteralPath (Join-Path (Split-Path -Parent $args[3]) 'WS2025.vmdk') -Destination $folder
}
exit 0
'@)
    $clone = @{ Lab = $true; TemplateVmx = $vmx; TemplateSnapshot = 'Sysprep'; VmrunPath = $vmrun }
    function Start-Process { param($FilePath, $ArgumentList, $ErrorAction) }

    Reset-World
    & $vmware @clone -VmRoot $world.VmRoot -VmName 'LAB-DC01', 'LAB-WEB01', 'LAB-ROOTCA01' -LinkedVmName 'lab-web01' -VtpmVmName 'LAB-ROOTCA01'
    Assert-That (((Get-Content -LiteralPath $log) -join '|') -eq 'LAB-DC01.vmx full|LAB-WEB01.vmx linked|LAB-ROOTCA01.vmx full') 'full clones by default, linked only when named'
    Remove-Item -LiteralPath $log
    Reset-World
    $world.Free = 2GB
    Assert-Rejected { & $vmware @clone -VmRoot $world.VmRoot -VmName 'A1', 'A2', 'A3' } 'is free. No VM was created'
    Assert-NothingMade 'low disk space on the Workstation host'
    Assert-That (-not (Test-Path -LiteralPath $log)) 'and vmrun was not asked to clone'
    & $vmware @clone -VmRoot $world.VmRoot -VmName 'A1', 'A2' -LinkedVmName 'A1', 'A2'
    Assert-That (((Get-Content -LiteralPath $log) -join '|') -eq 'A1.vmx linked|A2.vmx linked') 'the same space is enough for two linked clones'
    Reset-World
    Assert-Rejected { & $vmware @clone -VmRoot $world.VmRoot -VmName 'A1' -LinkedVmName 'a1' -VtpmVmName 'A1' } 'needs a full clone'
    Assert-Rejected { & $vmware @clone -VmRoot $world.VmRoot -VmName 'A1' -LinkedVmName 'B1' } 'but not in -VmName'
    Assert-NothingMade 'a bad clone list'
    [IO.File]::WriteAllText((Join-Path $tools 'vmware-vdiskmanager.exe'), '')
    Assert-Rejected { & $vmware -Lab -IsoPath $iso -VmrunPath $vmrun -VmRoot $world.VmRoot -VmName 'A1' -LinkedVmName 'A1' } 'needs a template'
}
finally {
    if (Test-Path -LiteralPath $root) {
        Get-ChildItem -LiteralPath $root -Recurse -File | ForEach-Object { $_.IsReadOnly = $false }
        Remove-Item -LiteralPath $root -Recurse
    }
}
Microsoft.PowerShell.Utility\Write-Output 'PASS own and shared disks on both hosts, writable copies, leftover parents, low disk space, failed copies and conflicting lists'
