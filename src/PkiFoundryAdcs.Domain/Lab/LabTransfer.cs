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
    public const string Label = "P0TRANSFER";

    /// <summary>The folder on the disk the files travel in.</summary>
    public const string DiskFolder = "PkiFoundryAdcs";

    /// <summary>Legacy default working directory kept for backwards compatibility with pre-0.15.0 projects.</summary>
    public const string Folder = "C:\\Temp\\P0.PKI";

    public const string DiskName = "P0-Transfer.vhdx";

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
        Vhd => "the transfer disk (" + DiskName + ")",
        Usb => "the USB drive labeled " + Label,
        _ => "copy and paste through the console"
    };

    /// <summary>The transfer disk's path: beside the VM folders, such as D:\Hyper-V\Lab\P0-Transfer.vhdx.</summary>
    public static string DiskPath(HyperVHost host) =>
        (string.IsNullOrWhiteSpace(host.VmRoot) ? "D:\\Hyper-V\\Lab" : host.VmRoot.Trim().TrimEnd('\\')) + "\\" + DiskName;

    /// <summary>On the host, once: an 8 GB dynamic disk with one NTFS volume labeled P0TRANSFER. Again, it only says it is there.</summary>
    public static string CreateDisk(HyperVHost host)
    {
        var path = LabHost.Quote(DiskPath(host));
        return "if (Test-Path -LiteralPath " + path + ") { Write-Host 'The transfer disk is already there.' } else { "
            + "New-VHD -Path " + path + " -SizeBytes 8GB -Dynamic | Mount-VHD -Passthru | Initialize-Disk -PartitionStyle GPT -PassThru | "
            + "New-Partition -UseMaximumSize -AssignDriveLetter | Format-Volume -FileSystem NTFS -NewFileSystemLabel " + Label + " -Confirm:$false | Out-Null; "
            + "Dismount-VHD -Path " + path + "; Write-Host 'Created " + DiskPath(host).Replace("'", "''", StringComparison.Ordinal) + "' }";
    }

    /// <summary>On the host: mounts the disk and sets $t to its PkiFoundryAdcs folder. The lines that copy on the host start with it.</summary>
    private static string MountOnHost(HyperVHost host, bool empty = false) =>
        "$d = Mount-VHD -Path " + LabHost.Quote(DiskPath(host)) + " -Passthru | Get-Disk; if ($d.IsOffline) { $d | Set-Disk -IsOffline $false }; "
        + "$p = $d | Get-Partition | Where-Object Type -eq 'Basic'; if ([string]$p.DriveLetter -notmatch '^[A-Za-z]$') { $p | Add-PartitionAccessPath -AssignDriveLetter; $p = $d | Get-Partition | Where-Object Type -eq 'Basic' }; "
        + "$t = \"$($p.DriveLetter):\\" + DiskFolder + "\"; " + (empty ? EmptyFolder : "") + "New-Item -ItemType Directory -Force -Path $t | Out-Null";

    /// <summary>Each trip carries only its own files: filling the disk first empties its PkiFoundryAdcs folder, and nothing else.</summary>
    private const string EmptyFolder = "if (Test-Path -LiteralPath $t) { Remove-Item -LiteralPath $t -Recurse -Force }; ";

    /// <summary>On the host: copies a host folder's files onto the disk, then hands the disk to a VM.</summary>
    public static string PutAndAttach(HyperVHost host, string hostFolder, string vm) =>
        MountOnHost(host, empty: true) + "; Copy-Item -Path " + LabHost.Quote(hostFolder.TrimEnd('\\') + "\\*") + " -Destination $t -Recurse -Force; "
        + "Get-ChildItem $t; Dismount-VHD -Path " + LabHost.Quote(DiskPath(host)) + "; " + Attach(host, vm);

    /// <summary>On the host: hands the disk to a VM's SCSI controller. A running Generation 2 VM takes it at once.</summary>
    public static string Attach(HyperVHost host, string vm) =>
        "Add-VMHardDiskDrive -VMName " + vm + " -ControllerType SCSI -Path " + LabHost.Quote(DiskPath(host));

    /// <summary>On the host: takes the disk out of a VM.</summary>
    public static string Detach(HyperVHost host, string vm) =>
        "Get-VMHardDiskDrive -VMName " + vm + " | Where-Object Path -eq " + LabHost.Quote(DiskPath(host)) + " | Remove-VMHardDiskDrive";

    /// <summary>On the host: takes the disk out of one VM and hands it to another.</summary>
    public static string Move(HyperVHost host, string from, string to) => Detach(host, from) + "; " + Attach(host, to);

    /// <summary>On the host: takes the disk out of a VM and copies what it carries into a host folder.</summary>
    public static string DetachAndTake(HyperVHost host, string vm, string hostFolder) =>
        Detach(host, vm) + "; " + MountOnHost(host) + "; New-Item -ItemType Directory -Force -Path " + LabHost.Quote(hostFolder) + " | Out-Null; "
        + "Copy-Item -Path \"$t\\*\" -Destination " + LabHost.Quote(hostFolder) + " -Recurse -Force; Get-ChildItem " + LabHost.Quote(hostFolder)
        + "; Dismount-VHD -Path " + LabHost.Quote(DiskPath(host));

    /// <summary>
    /// Inside a VM: brings the disk or drive online and copies what it carries into the working directory. Windows Server
    /// can leave a new disk offline, so it brings every offline data disk online; the lab VMs have no other.
    /// </summary>
    public const string OpenInVm =
        Online
        + "$t = (Get-Volume -FileSystemLabel " + Label + ").DriveLetter; New-Item -ItemType Directory -Force -Path " + Folder + " | Out-Null; "
        + "Copy-Item -Path \"$($t):\\" + DiskFolder + "\\*\" -Destination " + Folder + " -Recurse -Force; Get-ChildItem " + Folder;

    public static string OpenInVmTo(string destinationFolder)
    {
        var dest = LabWorkspace.Normalize(destinationFolder);
        return Online
            + "$t = (Get-Volume -FileSystemLabel " + Label + ").DriveLetter; New-Item -ItemType Directory -Force -Path " + LabHost.Quote(dest) + " | Out-Null; "
            + "Copy-Item -Path \"$($t):\\" + DiskFolder + "\\*\" -Destination " + LabHost.Quote(dest) + " -Recurse -Force; Get-ChildItem " + LabHost.Quote(dest);
    }

    private const string Online =
        "Get-Disk | Where-Object IsOffline | Set-Disk -IsOffline $false; Get-Disk | Where-Object IsReadOnly | Set-Disk -IsReadOnly $false; ";

    /// <summary>
    /// Inside a VM: puts files on the disk, in place of what it carried, then takes it offline so the host can remove
    /// it cleanly. Paths are relative to the working directory and may end in \*. With no files, it only takes it offline.
    /// </summary>
    public static string CloseInVm(IReadOnlyList<string> files) => CloseInVmFrom(Folder, files);

    public static string CloseInVmFrom(string sourceFolder, IReadOnlyList<string> files)
    {
        var src = LabWorkspace.Normalize(sourceFolder);
        var copy = files.Count == 0
            ? ""
            : Online + "$t = \"$((Get-Volume -FileSystemLabel " + Label + ").DriveLetter):\\" + DiskFolder + "\"; " + EmptyFolder
                + "New-Item -ItemType Directory -Force -Path $t | Out-Null; "
                + "Copy-Item -Path " + string.Join(",", files.Select(file => LabHost.Quote(src + "\\" + file))) + " -Destination $t -Recurse -Force; Get-ChildItem $t; ";
        return copy
            + "Get-Volume -FileSystemLabel " + Label + " | Get-Partition | Get-Disk | Set-Disk -IsOffline $true; Write-Host 'The transfer disk is offline. Remove it on the host.'";
    }

    /// <summary>On a machine with the USB drive: copies a folder's files onto it.</summary>
    public static string PutOnUsb(string folder) =>
        UsbFolder + "; " + EmptyFolder + "New-Item -ItemType Directory -Force -Path $t | Out-Null; Copy-Item -Path " + LabHost.Quote(folder.TrimEnd('\\') + "\\*") + " -Destination $t -Recurse -Force; Get-ChildItem $t";

    /// <summary>On a machine with the USB drive: copies what it carries into a folder.</summary>
    public static string TakeFromUsb(string folder) =>
        UsbFolder + "; New-Item -ItemType Directory -Force -Path " + LabHost.Quote(folder) + " | Out-Null; Copy-Item -Path \"$t\\*\" -Destination "
        + LabHost.Quote(folder) + " -Recurse -Force; Get-ChildItem " + LabHost.Quote(folder);

    private const string UsbFolder =
        "$t = \"$((Get-Volume -FileSystemLabel " + Label + ").DriveLetter):\\" + DiskFolder + "\"";

    /// <summary>On the Hyper-V host: takes the USB drive offline on the host and passes it through to a VM.</summary>
    public static string UsbAttach(string vm) =>
        "$n = (Get-Volume -FileSystemLabel " + Label + " | Get-Partition | Get-Disk).Number; Set-Disk -Number $n -IsOffline $true; "
        + "Add-VMHardDiskDrive -VMName " + vm + " -ControllerType SCSI -DiskNumber $n";

    /// <summary>On the Hyper-V host: takes the passed-through USB drive out of a VM and brings it online on the host.</summary>
    public static string UsbDetach(string vm) =>
        "$h = Get-VMHardDiskDrive -VMName " + vm + " | Where-Object { $null -ne $_.DiskNumber }; $h | Remove-VMHardDiskDrive; Set-Disk -Number $h.DiskNumber -IsOffline $false";

    /// <summary>On the Hyper-V host: passes the USB drive from one VM to another.</summary>
    public static string UsbMove(string from, string to) =>
        "$h = Get-VMHardDiskDrive -VMName " + from + " | Where-Object { $null -ne $_.DiskNumber }; $h | Remove-VMHardDiskDrive; "
        + "Add-VMHardDiskDrive -VMName " + to + " -ControllerType SCSI -DiskNumber $h.DiskNumber";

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
    public static string? FromVm(string method, HyperVHost? host, string vm, string folder) => method switch
    {
        Vhd when host is not null => DetachAndTake(host, vm, folder),
        Usb when host is not null => UsbDetach(vm) + "; " + TakeFromUsb(folder),
        Usb => TakeFromUsb(folder),
        _ => null
    };

    /// <summary>Once: labels a USB drive so the lines find it. The person puts in the drive letter.</summary>
    public const string LabelUsb = "Set-Volume -DriveLetter E -NewFileSystemLabel " + Label;

    /// <summary>The update ML-DSA needs on Windows Server 2025: the 2026-05 cumulative update, build 26100.32860.</summary>
    public const string MlDsaUpdate = "KB5087539";

    public const string MlDsaBuild = "26100.32860";

    public const string UpdateFolder = Folder + "\\Updates";

    public const string CatalogUrl = "https://www.catalog.update.microsoft.com/Search.aspx?q=" + MlDsaUpdate;

    public const string EvaluationUrl = "https://www.microsoft.com/evalcenter/download-windows-server-2025";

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

    /// <summary>
    /// Optional local smoke test proving Microsoft Software Key Storage Provider can generate an ML-DSA:65 CSR via certreq.
    /// Uses KeyAlgorithm = ML-DSA:65 and KeyUsage = 0x80 (signature-only; bare ML-DSA or HashAlgorithm = NoHash throws CRYPT_E_UNKNOWN_ALGO in certreq INF).
    /// </summary>
    public const string MlDsaKeygenSmokeTest =
        "$inf = \"[Version]`r`nSignature=`\"`$Windows NT`$`\"`r`n[NewRequest]`r`nSubject = `\"CN=MLDSA-SmokeTest`\"`r`nRequestType = PKCS10`r`nProviderName = `\"Microsoft Software Key Storage Provider`\"`r`nKeyAlgorithm = ML-DSA:65`r`nKeyUsage = 0x80`r`nMachineKeySet = true`r`n\"; "
        + "$f = Join-Path $env:TEMP 'mldsa-smoke'; $inf | Set-Content \"$f.inf\" -Encoding ASCII; "
        + "certreq.exe -new -f \"$f.inf\" \"$f.req\"; certutil.exe -dump \"$f.req\" | Select-String -Pattern 'Algorithm|Public Key|Signature|ML-DSA'; "
        + "Remove-Item \"$f.inf\",\"$f.req\" -ErrorAction SilentlyContinue";

    /// <summary>Inside a VM: installs the update files in the configured Updates folder. It does not restart.</summary>
    public const string InstallUpdateInVm = "Add-WindowsPackage -Online -PackagePath " + UpdateFolder + " -NoRestart";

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
