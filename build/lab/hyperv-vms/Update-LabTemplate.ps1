<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It changes the template VHDX: it adds Windows updates to it offline.
Use it before the first VM is built on the template, for example to give an ML-DSA lab the 2026-05
cumulative update for Windows Server 2025 (KB5087539, build 26100.32860), which the CA scripts need.

1. On the Hyper-V host, save this file in C:\PkiFoundry (or your chosen working directory) as Update-LabTemplate.ps1.
2. From the Microsoft Update Catalog, download the update for Windows Server 2025 (24H2) x64 into
   C:\PkiFoundry\Updates. If the Catalog lists an earlier checkpoint update with it, download that into
   the same folder too. DISM installs them in order.
3. Open an elevated Windows PowerShell session and run:

   Set-Location C:\PkiFoundry
   .\Update-LabTemplate.ps1 -Lab -TemplateVhdx D:\Hyper-V\Templates\WS2025-Desktop.vhdx

4. Type the template's file name when asked. Then make the template read-only again.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Add the update files in a folder to a lab template VHDX, offline. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  It mounts -TemplateVhdx on this host, finds its Windows volume, and runs
  dism /Image:<volume> /Add-Package /PackagePath:<-UpdateFolder>, which adds every .msu
  in the folder, checkpoint updates first. Then it dismounts the template. It prints
  the cumulative update build before and after, and it skips DISM when the template is
  already at -MinimumBuild or later.

  It refuses to continue when the Hyper-V or DISM tools are missing, the template is
  not a VHDX, is read-only, is mounted, is a VM's own disk, or is the parent of a VM's
  differencing disk (patching it would break that VM), when its disk is not GPT (the
  lab script creates Generation 2 VMs), or when -UpdateFolder has no .msu file.

  It does not download anything. It does not create, start, or change a VM, and it
  does not change the template's read-only flag.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $TemplateVhdx,

    [string] $UpdateFolder = '',

    [string] $MinimumBuild = '26100.32860',

    [Parameter(Mandatory = $true)]
    [switch] $Lab
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

if (-not $Lab) {
    throw 'Refusing to continue. Read this script, then pass -Lab if this template is for an isolated lab.'
}

if (-not (Get-Command -Name Mount-VHD -ErrorAction SilentlyContinue)) {
    throw 'Refusing to continue. The Hyper-V PowerShell module is not available on this computer. Run this on the Hyper-V host.'
}
if (-not (Get-Command -Name Get-WindowsPackage -ErrorAction SilentlyContinue) -or -not (Get-Command -Name dism.exe -ErrorAction SilentlyContinue)) {
    throw 'Refusing to continue. DISM is not available on this computer.'
}

if (-not (Test-Path -LiteralPath $TemplateVhdx -PathType Leaf)) {
    throw "Refusing to continue. The template VHDX was not found: $TemplateVhdx"
}
if ([System.IO.Path]::GetExtension($TemplateVhdx) -ine '.vhdx') {
    throw 'Refusing to continue. The template must be a .vhdx file.'
}
$templatePath = (Get-Item -LiteralPath $TemplateVhdx).FullName
$minimum = [version]$MinimumBuild

$template = Get-VHD -Path $templatePath
if ($null -ne $template.DiskNumber) {
    throw "Refusing to continue. The template VHDX is already mounted as disk $($template.DiskNumber), or a VM is using it. Dismount it or stop that VM first."
}

$owners = @(Get-VM | Get-VMHardDiskDrive | Where-Object { $_.Path -ieq $templatePath } | ForEach-Object { $_.VMName } | Sort-Object -Unique)
if ($owners.Count -gt 0) {
    throw "Refusing to continue. The template VHDX is the disk of VM $($owners -join ', ') itself. Remove it from that VM first."
}

$children = @()
foreach ($drive in @(Get-VM | Get-VMHardDiskDrive | Where-Object { $_.Path -and $_.Path -like '*.vhd*' })) {
    $disk = $null
    try { $disk = Get-VHD -Path $drive.Path } catch { $disk = $null }
    if ($null -ne $disk -and $disk.ParentPath -and ($disk.ParentPath -ieq $templatePath)) {
        $children += $drive.VMName
    }
}
$children = @($children | Sort-Object -Unique)
if ($children.Count -gt 0) {
    throw "Refusing to continue. VM $($children -join ', ') is built on this template. A change to the template breaks its differencing disk. Install the update inside each VM instead: Add-WindowsPackage -Online -PackagePath $UpdateFolder -NoRestart"
}

if ((Get-Item -LiteralPath $templatePath).IsReadOnly) {
    throw "Refusing to continue. The template is read-only. No VM is built on it yet, so clear the flag to patch it, run this again, then make it read-only again: Set-ItemProperty -LiteralPath '$templatePath' -Name IsReadOnly -Value `$false"
}

if ([string]::IsNullOrWhiteSpace($UpdateFolder)) {
    foreach ($candidate in @(
        (Join-Path (Get-Location).ProviderPath 'Updates'),
        'D:\PkiFoundry\Updates',
        'C:\PkiFoundry\Updates',
        'D:\AdcsPkiFoundry\Updates',
        'C:\AdcsPkiFoundry\Updates',
        'C:\Temp\P0.PKI\Updates')) {
        if (Test-Path -LiteralPath $candidate -PathType Container) {
            $UpdateFolder = $candidate
            break
        }
    }
    if ([string]::IsNullOrWhiteSpace($UpdateFolder)) {
        $UpdateFolder = 'C:\PkiFoundry\Updates'
    }
}
if (-not (Test-Path -LiteralPath $UpdateFolder -PathType Container)) {
    throw "Refusing to continue. The update folder was not found: $UpdateFolder. Download the update from the Microsoft Update Catalog into it."
}
$packages = @(Get-ChildItem -LiteralPath $UpdateFolder -Filter '*.msu' -File)
if ($packages.Count -eq 0) {
    throw "Refusing to continue. $UpdateFolder has no .msu file. Download the update from the Microsoft Update Catalog into it."
}

function Get-RollupBuild([string] $ImageRoot) {
    $best = $null
    foreach ($package in @(Get-WindowsPackage -Path $ImageRoot | Where-Object { $_.PackageName -like 'Package_for_RollupFix*' })) {
        if ($package.PackageName -match '~~(\d+)\.(\d+)\.') {
            $build = [version]("$($Matches[1]).$($Matches[2])")
            if ($null -eq $best -or $build -gt $best) { $best = $build }
        }
    }
    return $best
}

Write-Host "Template: $templatePath"
Write-Host "Updates in ${UpdateFolder}:"
foreach ($package in $packages) {
    Write-Host ('  {0}  {1:N1} GB' -f $package.Name, ($package.Length / 1GB))
}
$templateDrive = [System.IO.Path]::GetPathRoot($templatePath)
$free = $null
try { $free = (Get-PSDrive -Name $templateDrive.Substring(0, 1)).Free } catch { $free = $null }
if ($null -ne $free -and $free -lt 10GB) {
    Write-Warning ('{0} has {1:N1} GB free. The template grows by several GB while DISM adds a cumulative update.' -f $templateDrive, ($free / 1GB))
}
Write-Host 'It mounts the template, adds these updates with DISM, and dismounts it. It does not change any VM. PKI Foundry for AD CS is not running this script.'
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. The template was not changed.'
}

$mounted = $false
try {
    $disk = Mount-VHD -Path $templatePath -Passthru | Get-Disk
    $mounted = $true
    if ($disk.PartitionStyle -ne 'GPT') {
        throw "Refusing to continue. The template's disk is $($disk.PartitionStyle). It boots only in a Generation 1 VM, and the lab script creates Generation 2 VMs. Use a GPT template, for example one built from the Windows Server 2025 ISO."
    }
    if ($disk.IsOffline) { $disk | Set-Disk -IsOffline $false }

    $windows = $null
    foreach ($pass in 1, 2) {
        foreach ($partition in @($disk | Get-Partition)) {
            if ([string]$partition.DriveLetter -notmatch '^[A-Za-z]$') { continue }
            $root = "$($partition.DriveLetter):\"
            if (Test-Path -LiteralPath (Join-Path $root 'Windows\System32\config\SYSTEM')) { $windows = $root }
        }
        if ($null -ne $windows -or $pass -eq 2) { break }
        # Windows may not give a mounted partition a drive letter. Give the largest basic partition one and look again.
        $largest = @($disk | Get-Partition | Where-Object { $_.Type -eq 'Basic' } | Sort-Object -Property Size -Descending) | Select-Object -First 1
        if ($null -eq $largest) { break }
        $largest | Add-PartitionAccessPath -AssignDriveLetter
    }
    if ($null -eq $windows) {
        throw 'Refusing to continue. No Windows folder was found on the template. The template was not changed.'
    }
    Write-Host "Windows volume: $windows"

    $before = Get-RollupBuild $windows
    Write-Host "Cumulative update build before: $(if ($null -eq $before) { 'none listed' } else { $before })"
    if ($null -ne $before -and $before -ge $minimum) {
        Write-Host "OK: the template is already at $before, which is $MinimumBuild or later. DISM was not run."
    }
    else {
        Write-Host 'Adding the updates. A cumulative update can take 20 minutes or more.'
        & dism.exe "/Image:$windows" /Add-Package "/PackagePath:$UpdateFolder"
        if ($LASTEXITCODE -ne 0) {
            throw "DISM ended with exit code $LASTEXITCODE. Read C:\Windows\Logs\DISM\dism.log. The template is dismounted next; do not build VMs on it until DISM succeeds."
        }
        $after = Get-RollupBuild $windows
        Write-Host "Cumulative update build after: $(if ($null -eq $after) { 'none listed' } else { $after })"
        if ($null -eq $after -or $after -lt $minimum) {
            Write-Warning "The template is not at $MinimumBuild yet. Check that the folder has the update for Windows Server 2025 (24H2) x64, and its checkpoint update if the Catalog lists one."
        }
        else {
            Write-Host "OK: the template is at $after."
        }
    }
}
finally {
    if ($mounted) {
        Dismount-VHD -Path $templatePath
        Write-Host 'The template is dismounted.'
    }
}

Write-Host "Make it read-only again before you build VMs on it: Set-ItemProperty -LiteralPath '$templatePath' -Name IsReadOnly -Value `$true"
