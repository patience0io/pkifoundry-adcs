namespace PkiFoundryAdcs.Domain;

/// <summary>
/// Configurable working directory for scripts, staging files, ceremony transcripts, and backups, plus optional
/// secondary D:\ data disk provisioning for Hyper-V VMs.
/// New labs default to D:\PkiFoundry when a D:\ data disk is enabled on Hyper-V, or C:\PkiFoundry
/// on single-disk / Bare Metal / Manual machines. Legacy saved labs without an answer keep C:\Temp\P0.PKI.
/// </summary>
public static class LabWorkspace
{
    public const string QuestionWorkDir = "lab-work-dir";
    public const string QuestionDataDisk = "lab-data-disk";
    public const string QuestionHostPrefix = "lab-host-prefix";

    public const string DefaultHostPrefix = "LAB";
    public const string NoHostPrefix = "none";

    public const string DataDriveFolder = "D:\\PkiFoundry";
    public const string SystemDriveFolder = "C:\\PkiFoundry";
    public const string LegacyFolder = "C:\\Temp\\P0.PKI";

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

    public static int DataDiskGb(HyperVHost? host) =>
        host?.DataDiskGb is >= MinDataDiskGb and <= MaxDataDiskGb ? host.DataDiskGb.Value : DefaultDataDiskGb;

    /// <summary>
    /// The working directory for a set of design answers.
    /// Returns the typed answer when valid; otherwise C:\Temp\P0.PKI for legacy/unanswered labs so older projects never break.
    /// </summary>
    public static string Folder(IReadOnlyDictionary<string, string>? answers)
    {
        if (answers is not null && answers.TryGetValue(QuestionWorkDir, out var value) && !string.IsNullOrWhiteSpace(value))
            return Normalize(value);
        return LegacyFolder;
    }

    public static string Folder(LabProject? project) =>
        project is null ? LegacyFolder : Folder(DesignAnswers.Latest(project.Answers));

    /// <summary>Default working directory suggested for a new lab based on hosting and data-disk selection.</summary>
    public static string SuggestedFolder(IReadOnlyDictionary<string, string> answers) =>
        UseDataDisk(answers) ? DataDriveFolder : SystemDriveFolder;

    public static string UpdatesFolder(LabProject? project) => Folder(project) + "\\Updates";

    public static string UpdatesFolder(IReadOnlyDictionary<string, string>? answers) => Folder(answers) + "\\Updates";

    public static string BackupFolder(LabProject? project) => Folder(project) + "\\ca-backup";

    /// <summary>
    /// Where root key ceremony transcripts are saved on the CA. Uses &lt;WorkDir&gt;\Ceremony when a custom/modern
    /// working directory is configured, or C:\Users\Public\Documents\Ceremony for legacy labs.
    /// </summary>
    public static string CeremonyFolder(LabProject? project)
    {
        var folder = Folder(project);
        return string.Equals(folder, LegacyFolder, StringComparison.OrdinalIgnoreCase)
            ? LabCa.CeremonyFolder
            : folder + "\\Ceremony";
    }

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
            return "Working directory must be a local drive path such as D:\\PkiFoundry or C:\\PkiFoundry.";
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
        var normalized = Normalize(workDir);
        var lines = new[]
        {
            "$cd = Get-CimInstance Win32_Volume -Filter \"DriveLetter='D:' AND DriveType=5\" -ErrorAction SilentlyContinue; if ($cd) { $cd | Set-CimInstance -Arguments @{ DriveLetter = 'Z:' } | Out-Null }",
            "$raw = Get-Disk | Where-Object { $_.PartitionStyle -eq 'RAW' -and -not $_.IsBoot } | Select-Object -First 1",
            "if ($raw) { $raw | Set-Disk -IsOffline $false -ErrorAction SilentlyContinue; $raw | Initialize-Disk -PartitionStyle GPT -PassThru | New-Partition -UseMaximumSize -DriveLetter D | Format-Volume -FileSystem NTFS -NewFileSystemLabel " + DataVolumeLabel + " -Confirm:$false | Out-Null }",
            "New-Item -ItemType Directory -Force -Path " + LabHost.Quote(normalized) + " | Out-Null"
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

    /// <summary>Suggested default Hyper-V internal switch name: P0-LabNet for LAB prefix, or &lt;PREFIX&gt;-PKINet otherwise.</summary>
    public static string SwitchNameFor(IReadOnlyDictionary<string, string>? answers)
    {
        var prefix = HostPrefix(answers);
        if (string.Equals(prefix, DefaultHostPrefix, StringComparison.OrdinalIgnoreCase))
            return LabNetwork.SwitchName;
        return prefix.Length == 0 ? "PKI-Internal" : prefix + "-PKINet";
    }

    /// <summary>Filename prefix for subordinate CA request/certificate files: "lab" for LAB, or the custom prefix in lowercase (or "pki").</summary>
    public static string RequestSlug(LabProject? project)
    {
        var prefix = HostPrefix(project);
        return prefix.Length == 0 ? "pki" : prefix.ToLowerInvariant();
    }
}
