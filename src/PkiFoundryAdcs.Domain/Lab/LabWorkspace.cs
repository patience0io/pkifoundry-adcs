namespace PkiFoundryAdcs.Domain;

/// <summary>
/// Configurable working directory for scripts, staging files, ceremony transcripts, and backups.
/// New labs use C:\PkiFoundry on every host. A Hyper-V lab that already has a secondary D:\ data disk keeps it, with
/// D:\PkiFoundry.
/// </summary>
public static class LabWorkspace
{
    public const string QuestionWorkDir = "lab-work-dir";
    public const string QuestionDataDisk = "lab-data-disk";
    public const string QuestionHostPrefix = "lab-host-prefix";

    /// <summary>The D: folder a person chose to keep without a Foundry data disk. Not a catalog question.</summary>
    public const string QuestionKeptFolder = "lab-work-dir-kept";

    public const string DefaultHostPrefix = "LAB";
    public const string NoHostPrefix = "none";

    public const string DataDriveFolder = "D:\\PkiFoundry";
    public const string SystemDriveFolder = "C:\\PkiFoundry";
    public const string DataVolumeLabel = "PKIDATA";
    public const int DefaultDataDiskGb = 20;
    public const int MinDataDiskGb = 10;
    public const int MaxDataDiskGb = 500;

    /// <summary>True when Hyper-V VMs should receive a dedicated D:\ data VHDX.</summary>
    public static bool UseDataDisk(IReadOnlyDictionary<string, string> answers, HyperVHost? host = null)
    {
        if (LabEnvironment.Hosting(answers) != LabEnvironment.HostingHyperV)
            return false;
        if (host?.IncludeDataDisk is { } explicitHost)
            return explicitHost;
        return answers.TryGetValue(QuestionDataDisk, out var value) && value == "yes";
    }

    public static bool UseDataDisk(LabProject? project) =>
        project is not null && UseDataDisk(DesignAnswers.Latest(project.Answers), project.HyperVHost);

    /// <summary>
    /// The same answer for one machine plan, so the VM lines and the first-boot lines always agree. Host settings that
    /// do not say follow the design.
    /// </summary>
    public static bool UseDataDisk(LabInventoryPlan plan, HyperVHost? host) => host?.IncludeDataDisk ?? plan.DataDisk;

    /// <summary>
    /// Keeps the folder and disks a lab in progress already uses. Opening a lab refreshes answers that came from a lab
    /// default, so without this a changed default would move the folder under VMs that are already built. A lab with
    /// nothing recorded or built still takes the current defaults. True when anything changed.
    /// </summary>
    public static bool KeepExisting(LabProject project, DateTimeOffset now)
    {
        var started = project.ModuleProgress.Count > 0 || project.MachineBuilds.Count > 0 || project.CaInstalls.Count > 0
            || project.HyperVHost is not null || project.HostPrepared is not null;
        if (project.Answers.Count == 0 || !started)
            return false;

        var changed = false;
        var folder = Folder(project);
        // Host settings saved before the names changed: the VMs are on that switch, and the transfer disk is beside them.
        if (project.HyperVHost is { EarlierNames: null } host)
        {
            host.EarlierNames = true;
            changed = true;
        }

        if (LabEnvironment.Hosting(DesignAnswers.Latest(project.Answers)) == LabEnvironment.HostingHyperV)
            Keep(QuestionDataDisk, UseDataDisk(project) ? "yes" : "no");
        // A lab from before the disk choice has VMs that share a template. Later VMs in it do the same.
        if (LabDisks.Applies(DesignAnswers.Latest(project.Answers)))
            Keep(LabDisks.Question, LabDisks.Mode(DesignAnswers.Latest(project.Answers)));
        Keep(QuestionWorkDir, folder);
        return changed;

        void Keep(string questionId, string value)
        {
            if (project.Answers.LastOrDefault(answer => answer.QuestionId == questionId) is { } own
                && own.Provenance != DesignDefaults.Provenance && !string.IsNullOrWhiteSpace(own.Value))
                return;
            project.Answers.RemoveAll(answer => answer.QuestionId == questionId);
            project.Answers.Add(new Answer { QuestionId = questionId, Value = value, Provenance = LabDesigner.Migrated, AnsweredAt = now });
            changed = true;
        }
    }

    /// <summary>
    /// True when the lab works on D: but Foundry adds no disk for it, so its commands need a D: drive the person provides.
    /// Keeping that folder answers it, until the folder changes.
    /// </summary>
    public static bool NeedsOwnDataDrive(LabProject project)
    {
        var folder = Folder(project);
        return folder.StartsWith("D:", StringComparison.OrdinalIgnoreCase) && !UseDataDisk(project)
            && !string.Equals(DesignAnswers.Value(project, QuestionKeptFolder), folder, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Settles the D: warning: moves the lab's folder to C:\PkiFoundry, or keeps the one it has.</summary>
    public static void SettleDataDrive(LabProject project, bool keep, DateTimeOffset now)
    {
        var (id, value) = keep ? (QuestionKeptFolder, Folder(project)) : (QuestionWorkDir, SystemDriveFolder);
        project.Answers.RemoveAll(answer => answer.QuestionId == id);
        project.Answers.Add(new Answer { QuestionId = id, Value = value, Provenance = "human", AnsweredAt = now });
        project.UpdatedAt = now;
    }

    /// <summary>Creates the working directory. It is safe to repeat.</summary>
    public static string CreateFolderCommand(string workDir) =>
        "New-Item -ItemType Directory -Force -Path " + LabHost.Quote(Normalize(workDir)) + " | Out-Null";

    public static int DataDiskGb(HyperVHost? host) =>
        host?.DataDiskGb is >= MinDataDiskGb and <= MaxDataDiskGb ? host.DataDiskGb.Value : DefaultDataDiskGb;

    /// <summary>
    /// The working directory for a set of design answers: the saved answer, or C:\PkiFoundry when there is none.
    /// </summary>
    public static string Folder(IReadOnlyDictionary<string, string>? answers)
    {
        if (answers is not null && answers.TryGetValue(QuestionWorkDir, out var value) && !string.IsNullOrWhiteSpace(value))
            return Normalize(value);
        return SystemDriveFolder;
    }

    public static string Folder(LabProject? project) =>
        project is null ? SystemDriveFolder : Folder(DesignAnswers.Latest(project.Answers));

    public static string UpdatesFolder(LabProject? project) => Folder(project) + "\\Updates";

    public static string UpdatesFolder(IReadOnlyDictionary<string, string>? answers) => Folder(answers) + "\\Updates";

    public static string BackupFolder(LabProject? project) => Folder(project) + "\\ca-backup";

    /// <summary>Where root key ceremony transcripts are saved on the CA.</summary>
    public static string CeremonyFolder(LabProject? project) => Folder(project) + "\\Ceremony";

    public static string Normalize(string path)
    {
        var trimmed = path.Trim().Replace('/', '\\').TrimEnd('\\');
        return trimmed.Length == 2 && trimmed[1] == ':' ? trimmed + "\\" : trimmed;
    }

    /// <summary>Validates a configured working directory path. Returns an error message or null when valid.</summary>
    public static string? Validate(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;
        var trimmed = path.Trim();
        var absolute = trimmed.Length >= 3 && char.IsAsciiLetter(trimmed[0]) && trimmed[1] == ':' && trimmed[2] == '\\';
        if (!absolute)
            return "Working directory must be a local drive path such as C:\\PkiFoundry.";
        if (trimmed.Length > 120)
            return "Working directory path must be at most 120 characters.";
        if (trimmed.IndexOfAny(['\'', '"', '`', '\r', '\n', '*', '?', '<', '>', '|']) >= 0)
            return "Working directory cannot use quotes, backticks, or wildcard characters.";
        return null;
    }

    /// <summary>
    /// Idempotent PowerShell snippet to run on first boot inside a VM when a secondary D:\ data disk was attached:
    /// moves any CD/DVD drive off D: to Z:, initializes a RAW non-boot disk as GPT NTFS labeled PKIDATA on D:,
    /// and ensures the configured working directory exists.
    /// </summary>
    public static string GuestDataDiskInitCommand(string workDir)
    {
        var lines = new[]
        {
            "$cd = Get-CimInstance Win32_Volume -Filter \"DriveLetter='D:' AND DriveType=5\" -ErrorAction SilentlyContinue; if ($cd) { $cd | Set-CimInstance -Arguments @{ DriveLetter = 'Z:' } | Out-Null }",
            "$raw = @(Get-Disk -ErrorAction Stop | Where-Object { $_.PartitionStyle -eq 'RAW' -and !$_.IsBoot -and !$_.IsSystem -and $_.BusType -ne 'USB' })",
            "if (!(Test-Path -LiteralPath 'D:\\') -and $raw.Count -ne 1) { throw 'Expected one blank data disk for D:. Check the VM disks and disconnect transfer media.' }",
            "if (!(Test-Path -LiteralPath 'D:\\')) { $raw[0] | Set-Disk -IsOffline $false -ErrorAction Stop; $raw[0] | Initialize-Disk -PartitionStyle GPT -PassThru | New-Partition -UseMaximumSize -DriveLetter D | Format-Volume -FileSystem NTFS -NewFileSystemLabel " + DataVolumeLabel + " -Confirm:$false | Out-Null }",
            CreateFolderCommand(workDir)
        };
        return string.Join("\r\n", lines);
    }

    /// <summary>
    /// Configured machine name prefix (such as "LAB", "PKI", "CORP"), or empty when set to "none".
    /// Defaults to "LAB" so existing labs keep LAB-DC01, LAB-ROOTCA01, etc.
    /// </summary>
    public static string HostPrefix(IReadOnlyDictionary<string, string>? answers)
    {
        if (answers is null || !answers.TryGetValue(QuestionHostPrefix, out var value) || string.IsNullOrWhiteSpace(value))
            return DefaultHostPrefix;
        var trimmed = value.Trim();
        if (string.Equals(trimmed, NoHostPrefix, StringComparison.OrdinalIgnoreCase) || trimmed == "-")
            return "";
        return trimmed.ToUpperInvariant();
    }

    public static string HostPrefix(LabProject? project) =>
        project is null ? DefaultHostPrefix : HostPrefix(DesignAnswers.Latest(project.Answers));

    /// <summary>Formats a suggested machine hostname (such as LAB-ROOTCA01, CORP-ROOTCA01, or ROOTCA01 when prefix is none).</summary>
    public static string HostName(IReadOnlyDictionary<string, string>? answers, string roleSuffix)
    {
        var prefix = HostPrefix(answers);
        return prefix.Length == 0 ? roleSuffix : prefix + "-" + roleSuffix;
    }

    /// <summary>Validates the optional hostname prefix (1 to 6 letters/digits, or "none" for no prefix).</summary>
    public static string? ValidateHostPrefix(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var trimmed = value.Trim();
        if (string.Equals(trimmed, NoHostPrefix, StringComparison.OrdinalIgnoreCase) || trimmed == "-")
            return null;
        if (trimmed.Length > 6)
            return "Host name prefix must be at most 6 characters so every computer name fits the 15-character NetBIOS limit.";
        if (!trimmed.All(ch => ch is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9')))
            return "Host name prefix may use only letters and digits (or 'none' for no prefix).";
        return null;
    }

    /// <summary>Filename prefix for subordinate CA request/certificate files: "lab" for LAB, or the custom prefix in lowercase (or "pki").</summary>
    public static string RequestSlug(LabProject? project)
    {
        var prefix = HostPrefix(project);
        return prefix.Length == 0 ? "pki" : prefix.ToLowerInvariant();
    }
}
