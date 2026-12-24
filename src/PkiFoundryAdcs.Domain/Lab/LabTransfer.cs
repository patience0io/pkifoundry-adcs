namespace PkiFoundryAdcs.Domain;

/// <summary>
/// How files reach an offline CA and come back: the CA scripts, a request, an issued certificate, the root's CRL, an
/// update. The design asks once. A small virtual disk is the lab default: the Hyper-V host formats it once, fills it,
/// and moves it from VM to VM, and only one machine has it at a time. A USB drive works the same way by its label.
/// Copy and paste through the console needs Enhanced session or RDP, which a hardened offline root may not have.
/// Foundry writes these lines and runs none of them.
/// </summary>
public static class LabTransfer
{
    public const string Question = "ca-offline-transfer";
    public const string Vhd = "vhd";
    public const string Usb = "usb";
    public const string Clipboard = "clipboard";

    /// <summary>The volume label the disk or drive carries. The lines inside a VM find it by this label, not a drive letter.</summary>
    public const string Label = "PKITRANSFER";

    /// <summary>What 0.27.0 labeled the disk or drive. The lines still find one that carries it.</summary>
    public const string EarlierLabel = "P0TRANSFER";

    /// <summary>The folder on the disk the files travel in.</summary>
    public const string DiskFolder = "PkiFoundryAdcs";

    public const string DiskName = "PKI-Transfer.vhdx";

    /// <summary>The disk a lab from 0.27.0 already has on its Hyper-V host.</summary>
    public const string EarlierDiskName = "P0-Transfer.vhdx";

    /// <summary>
    /// The way the design carries files, or null when the lab has no offline machine. Unanswered, a Hyper-V lab uses
    /// the virtual disk and any other lab a USB drive.
    /// </summary>
    public static string? Method(LabProject project) =>
        Method(DesignAnswers.Latest(project.Answers), LabInventory.Plan(project));

    /// <summary>The method for a set of answers and the inventory they plan, such as the ones on the design page.</summary>
    public static string? Method(IReadOnlyDictionary<string, string> answers, LabInventoryPlan plan)
    {
        if (!plan.ToBuild.Any(machine => machine.Offline))
            return null;
        var hyperV = answers.TryGetValue(DesignAnswers.QuestionVmBuild, out var build) && build == "hyperv";
        return (answers.TryGetValue(Question, out var chosen) ? chosen : null) switch
        {
            Vhd when hyperV => Vhd,
            Usb => Usb,
            Clipboard => Clipboard,
            _ => hyperV ? Vhd : Usb
        };
    }

    public static string Describe(string method) => method switch
    {
        Vhd => "the transfer disk",
        Usb => "the USB drive labeled " + Label,
        _ => "copy and paste through the console"
    };

    /// <summary>The transfer disk's path: beside the VM folders, such as D:\Hyper-V\Lab\PKI-Transfer.vhdx.</summary>
    public static string DiskPath(HyperVHost host) =>
        (string.IsNullOrWhiteSpace(host.VmRoot) ? "D:\\Hyper-V\\Lab" : host.VmRoot.Trim().TrimEnd('\\')) + "\\" + (host.EarlierNames == true ? EarlierDiskName : DiskName);

    /// <summary>On the host, once: an 8 GB dynamic disk with one NTFS volume labeled PKITRANSFER. Again, it only says it is there.</summary>
    public static string CreateDisk(HyperVHost host)
    {
        var path = LabHost.Quote(DiskPath(host));
        return "if (Test-Path -LiteralPath " + path + ") { Write-Host 'The transfer disk is already there.' } else { "
            + "New-VHD -Path " + path + " -SizeBytes 8GB -Dynamic | Mount-VHD -Passthru | Initialize-Disk -PartitionStyle GPT -PassThru | "
            + "New-Partition -UseMaximumSize -AssignDriveLetter | Format-Volume -FileSystem NTFS -NewFileSystemLabel " + Label + " -Confirm:$false | Out-Null; "
            + "Dismount-VHD -Path " + path + "; Write-Host 'Created " + DiskPath(host).Replace("'", "''", StringComparison.Ordinal) + "' }";
    }

    // A label is usable only on a single, online data volume. Never bring arbitrary guest disks online.
    private const string Volume =
        "$vol = @(Get-Volume -FileSystemLabel " + Label + "," + EarlierLabel + " -ErrorAction SilentlyContinue); "
        + "if ($vol.Count -ne 1 -or [string]$vol[0].DriveLetter -notmatch '^[A-Z]$') { throw 'Identify the " + Label + " disk in Disk Management. Bring only that disk online, assign a drive letter and check for duplicate labels.' }; "
        + "$media = @($vol[0] | Get-Partition | Get-Disk); "
        + "if ($media.Count -ne 1 -or $media[0].IsBoot -or $media[0].IsSystem -or $media[0].IsOffline -or $media[0].IsReadOnly) { throw 'Expected one writable transfer data disk.' }; "
        + "$t = \"$($vol[0].DriveLetter):\\" + DiskFolder + "\"; "
        + "if ((Test-Path -LiteralPath $t) -and ((Get-Item -LiteralPath $t -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'The exchange folder cannot be a link.' }; ";

    private const string UsbVolume = Volume + "if ($media[0].BusType -ne 'USB') { throw 'Expected the labeled USB disk.' }; ";
    private const string EmptyFolder = "if (Test-Path -LiteralPath $t) { Remove-Item -LiteralPath $t -Recurse -Force }; New-Item -ItemType Directory -Force -Path $t | Out-Null; ";

    private static string Mounted(HyperVHost host, string action)
    {
        var path = LabHost.Quote(DiskPath(host));
        return "$mounted = Mount-VHD -Path " + path + " -Passthru -ErrorAction Stop; try { "
            + "$d = $mounted | Get-Disk -ErrorAction Stop; if ($d.IsOffline) { $d | Set-Disk -IsOffline $false -ErrorAction Stop }; "
            + Volume + "if ($media[0].Number -ne $d.Number) { throw 'Label does not match the mounted transfer VHDX.' }; "
            + action + " } finally { Dismount-VHD -Path " + path + " -ErrorAction Stop }";
    }

    public static string PutAndAttach(HyperVHost host, string hostFolder, string vm) =>
        Mounted(host, Fill(hostFolder)) + "; " + Attach(host, vm);

    private static string Fill(string folder) =>
        "$items = @(Get-ChildItem -LiteralPath " + LabHost.Quote(folder) + " -ErrorAction Stop); "
        + "if (!$items.Count) { throw 'Empty transfer source.' }; " + EmptyFolder
        + "Copy-Item -LiteralPath $items.FullName -Destination $t -Recurse -Force -ErrorAction Stop; Get-ChildItem $t";

    /// <summary>On the host: hands the disk to a VM's SCSI controller. A running Generation 2 VM takes it at once.</summary>
    public static string Attach(HyperVHost host, string vm) =>
        "Add-VMHardDiskDrive -VMName " + vm + " -ControllerType SCSI -Path " + LabHost.Quote(DiskPath(host));

    /// <summary>On the host: takes the disk out of a VM.</summary>
    public static string Detach(HyperVHost host, string vm) =>
        "Get-VMHardDiskDrive -VMName " + vm + " | Where-Object Path -eq " + LabHost.Quote(DiskPath(host)) + " | Remove-VMHardDiskDrive";

    /// <summary>On the host: takes the disk out of one VM and hands it to another.</summary>
    public static string Move(HyperVHost host, string from, string to) => Detach(host, from) + "; " + Attach(host, to);
    public static string OpenInVmTo(string destinationFolder, string[]? expected = null, bool updates = false) =>
        Volume + Take(destinationFolder, expected, updates);

    private static string Take(string folder, string[]? expected = null, bool updates = false)
    {
        var dest = LabHost.Quote(LabWorkspace.Normalize(folder));
        var select = expected == null ? "$receive = @(Get-ChildItem -LiteralPath $t -File -ErrorAction Stop | ForEach-Object FullName); "
            : "$receive = @(" + string.Join(",", expected.Select(f => "(Join-Path $t " + LabHost.Quote(f) + ")")) + "); ";
        var patch = updates
            ? "$patch = Join-Path $t 'Updates'; if (Test-Path -LiteralPath $patch -PathType Container) { "
                + "$destUpdates = Join-Path " + dest + " 'Updates'; New-Item -ItemType Directory -Force -Path $destUpdates | Out-Null; "
                + "Get-ChildItem -LiteralPath $patch -Filter '*.msu' -File | Copy-Item -Destination $destUpdates -Force -ErrorAction Stop }; "
            : "";
        return select + "foreach ($f in $receive) { if (!(Test-Path -LiteralPath $f -PathType Leaf)) { throw \"Missing on transfer media: $f\" } }; "
            + "New-Item -ItemType Directory -Force -Path " + dest + " | Out-Null; "
            + "Copy-Item -LiteralPath $receive -Destination " + dest + " -Force -ErrorAction Stop; " + patch + "Get-ChildItem -LiteralPath " + dest;
    }

    public static string CloseInVmFrom(string sourceFolder, IReadOnlyList<string> files)
    {
        var copy = files.Count == 0 ? "" :
            "$send = @(" + string.Join(",", files.Select(file => LabHost.Quote(Path.Combine(sourceFolder, file)))) + "); "
            + "foreach ($file in $send) { if (!(Test-Path -LiteralPath $file -PathType Leaf)) { throw \"Missing transfer file: $file\" } }; "
            + EmptyFolder + "Copy-Item -LiteralPath $send -Destination $t -Force -ErrorAction Stop; Get-ChildItem $t; ";
        return Volume + copy + "$media[0] | Set-Disk -IsOffline $true -ErrorAction Stop; Write-Host 'The transfer disk is offline. Remove it on the host.'";
    }

    public static string PutOnUsb(string folder) => UsbVolume + Fill(folder);
    // Keep the USB identity on the host. A guest cannot read the label while the host disk is offline.
    private static string Receipt(string vm) =>
        "$receipt = Join-Path $env:LOCALAPPDATA " + LabHost.Quote("Foundry-USB-" + LabGuideExport.Segment(vm) + ".json") + "; ";

    private static string PassUsb(string vm) =>
        Receipt(vm) + "$disk | Select-Object Number,UniqueId | ConvertTo-Json | Set-Content -LiteralPath $receipt -ErrorAction Stop; "
        + "$n = $disk.Number; Add-VMHardDiskDrive -VMName " + vm + " -ControllerType SCSI -DiskNumber $n -ErrorAction Stop";

    public static string UsbAttach(string vm) =>
        UsbVolume + "$disk = $media[0]; if (![string]$disk.UniqueId) { throw 'Missing USB identity.' }; "
        + "$disk | Set-Disk -IsOffline $true -ErrorAction Stop; " + PassUsb(vm);

    private static string ReleaseUsb(string vm) =>
        Receipt(vm) + "$saved = Get-Content -LiteralPath $receipt -Raw -ErrorAction Stop | ConvertFrom-Json; "
        + "$disk = Get-Disk -Number $saved.Number -ErrorAction Stop; "
        + "if (!$disk.UniqueId -or $disk.UniqueId -ne $saved.UniqueId -or $disk.BusType -ne 'USB' -or !$disk.IsOffline -or $disk.IsBoot -or $disk.IsSystem) { throw 'USB disk identity changed.' }; "
        + "$h = @(Get-VMHardDiskDrive -VMName " + vm + " | Where-Object { $null -ne $_.DiskNumber -and $_.DiskNumber -eq $disk.Number }); "
        + "if ($h.Count -ne 1) { throw 'Expected one matching USB attachment.' }; "
        + "$h[0] | Remove-VMHardDiskDrive -ErrorAction Stop; ";

    public static string UsbDetach(string vm) => ReleaseUsb(vm) + "$disk | Set-Disk -IsOffline $false -ErrorAction Stop";
    public static string UsbMove(string from, string to) => ReleaseUsb(from) + PassUsb(to);

    /// <summary>
    /// On the host, or with a USB drive outside Hyper-V the machine the files are on: puts a folder's files on the disk
    /// and hands it to a VM. Null for copy and paste.
    /// </summary>
    public static string? ToVm(string method, HyperVHost? host, string folder, string vm) => method switch
    {
        Vhd when host is not null => PutAndAttach(host, folder, vm),
        Usb when host is not null => PutOnUsb(folder) + "; " + UsbAttach(vm),
        Usb => PutOnUsb(folder),
        _ => null
    };

    /// <summary>On the Hyper-V host: moves the disk or drive from one VM to the next. Null when it moves by hand.</summary>
    public static string? Between(string method, HyperVHost? host, string from, string to) => method switch
    {
        Vhd when host is not null => Move(host, from, to),
        Usb when host is not null => UsbMove(from, to),
        _ => null
    };

    /// <summary>On the host: takes the disk or drive back from a VM and copies what it carries into a folder. Null for copy and paste.</summary>
    public static string? FromVm(string method, HyperVHost? host, string vm, string folder,
        string[]? expected = null, bool optional = false)
    {
        var receive = Take(folder, expected);
        if (optional && expected is { Length: > 0 })
            receive = "if (Test-Path -LiteralPath (Join-Path $t " + LabHost.Quote(expected[0])
                + ")) { " + receive + "; Get-ChildItem -LiteralPath " + LabHost.Quote(folder)
                + " -File | Get-FileHash -Algorithm SHA256 | Format-List Path, Hash } else { Write-Host 'No evidence returned. Check the ceremony record.' }";
        return method switch
        {
            Vhd when host is not null => Detach(host, vm) + "; " + Mounted(host, receive),
            Usb when host is not null => UsbDetach(vm) + "; " + UsbVolume + receive,
            Usb => UsbVolume + receive,
            _ => null
        };
    }

    /// <summary>Once: labels a USB drive so the lines find it. The person puts in the drive letter.</summary>
    public const string LabelUsb = "Set-Volume -DriveLetter E -NewFileSystemLabel " + Label;

    /// <summary>The update ML-DSA needs on Windows Server 2025: the 2026-05 cumulative update, build 26100.32860.</summary>
    public const string MlDsaUpdate = "KB5087539";

    public const string MlDsaBuild = "26100.32860";

    /// <summary>
    /// Reads only: prints the OS build and queries Microsoft Software Key Storage Provider directly via
    /// certutil -csptest (plain certutil -csplist only prints provider names, not CNG algorithms, and can abort on
    /// unrelated providers such as azihsmksp.dll). Reports ML-DSA (Phase 1 AD CS) and Composite-ML-DSA (CNG / Phase 2 preview).
    /// </summary>
    public const string MlDsaCheck =
        "$v = Get-ItemProperty 'HKLM:\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion'; Write-Host \"Build $($v.CurrentBuild).$($v.UBR)\"; "
        + "$t = certutil -csptest -csp 'Microsoft Software Key Storage Provider' 2>&1 | Out-String; "
        + "if ($t -match '(?m)^\\s*ML-DSA\\s*$') { Write-Host ('OK: Microsoft Software Key Storage Provider lists ML-DSA.' + $(if ($t -match '(?m)^\\s*Composite-ML-DSA\\s*$') { ' Composite-ML-DSA is also present in CNG (AD CS Phase 2 preview).' } else { '' })) } "
        + "else { Write-Host 'STOP: no ML-DSA in Microsoft Software Key Storage Provider. Install " + MlDsaUpdate + " (" + MlDsaBuild + ") or later, then restart.' }";

    public static string InstallUpdateInVmFrom(LabProject project) =>
        "Add-WindowsPackage -Online -PackagePath " + LabHost.Quote(LabWorkspace.UpdatesFolder(project)) + " -NoRestart";

    /// <summary>Whether any of the design's CAs use ML-DSA on Windows Server 2025, which needs the 2026-05 update.</summary>
    public static bool NeedsMlDsaUpdate(LabProject project) =>
        DesignAnswers.Value(project, DesignAnswers.QuestionOsVersion) != "2022"
        && LabHierarchies.AnyMlDsa(DesignAnswers.Latest(project.Answers));

    /// <summary>Whether the CA a CA step installs is ML-DSA, so its guide carries the update.</summary>
    public static bool NeedsMlDsaUpdate(LabProject project, string moduleId) =>
        DesignAnswers.Value(project, DesignAnswers.QuestionOsVersion) != "2022"
        && LabCa.KeyAlgorithm(project, moduleId) is { } key && key.StartsWith("ML-DSA-", StringComparison.Ordinal);
}
