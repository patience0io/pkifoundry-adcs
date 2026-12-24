using System.Text.Json;

namespace PkiFoundryAdcs.Domain;

public sealed class Answer
{
    public required string QuestionId { get; set; }

    public required string Value { get; set; }

    public string Provenance { get; set; } = "human";

    public DateTimeOffset AnsweredAt { get; set; }
}

/// <summary>One lab: its design answers, what the person recorded in each step, and the files it keeps.</summary>
public sealed class LabProject
{
    public const string Version = "project.v1";

    public required string SchemaVersion { get; set; }

    public required string Id { get; set; }

    public required string Name { get; set; }

    public required DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>The PKI Foundry for AD CS version that last saved this file, such as 0.5.0. Null for files saved before it was kept.</summary>
    public string? SavedWith { get; set; }

    /// <summary>Unknown for earlier files. Never infer the creator from the last writer.</summary>
    public string? CreatedWith { get; init; }

    /// <summary>Shown under the lab name and on the report. It does not name a CA or a domain.</summary>
    public string Organization { get; set; } = "";

    /// <summary>What the lab is for, in the person's words. Kept on the report; it does not change the scripts.</summary>
    public string Scope { get; set; } = "";

    public List<Answer> Answers { get; set; } = [];

    public List<ModuleProgress> ModuleProgress { get; set; } = [];

    public List<ScriptArtifact> ScriptArtifacts { get; set; } = [];

    public List<Observation> Observations { get; set; } = [];

    /// <summary>The person's own host names for lab machines, by machine key. A machine without one keeps the suggestion.</summary>
    public List<MachineName> MachineNames { get; set; } = [];

    /// <summary>The person's own fixed addresses for lab machines, by machine key. A machine without one keeps the planned address.</summary>
    public List<MachineAddress> MachineAddresses { get; set; } = [];

    /// <summary>Reserved at creation, even if the lab switches to VMware later. Null preserves legacy VMs.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? VmwareMacBlock { get; set; }

    /// <summary>The Hyper-V host's switch, templates and VM folder, once the person saves them. Null until then.</summary>
    public HyperVHost? HyperVHost { get; set; }

    /// <summary>The lab machines the person marked as built. A built machine's name does not change.</summary>
    public List<MachineBuild> MachineBuilds { get; set; } = [];

    /// <summary>The one-time host setup done in an earlier VM guide: the VM script saved on the host, and the templates made read-only. Null until a VM is built.</summary>
    public HostPreparation? HostPrepared { get; set; }

    /// <summary>Lab machines the person marked as joined to the lab domain, each with the domain and time.</summary>
    public List<MachineJoin> MachineJoins { get; set; } = [];

    /// <summary>The lab CAs the person marked installed, each with the key the design had then.</summary>
    public List<CaInstall> CaInstalls { get; set; } = [];

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public HardenedLab? Hardened { get; set; }

    /// <summary>When the person confirmed the inventory's names and addresses before building, and what they were.</summary>
    public InventoryConfirmation? InventoryConfirmed { get; set; }

    /// <summary>What the person did in the guides, step by step, for the report.</summary>
    public List<ActivityEntry> Activity { get; set; } = [];

    /// <summary>What people wrote on the steps: notes, and issues that stay open until someone closes them. Never evidence.</summary>
    public List<StepNote> Notes { get; set; } = [];

    /// <summary>The last name given on a note, offered for the next one. Null until someone gives one.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? NotesAuthor { get; set; }

    /// <summary>Optional ceremony sheets. An ordinary lab has none. Each one is what the operator typed, not a check Foundry made.</summary>
    public List<Ceremony> Ceremonies { get; set; } = [];

    /// <summary>Optional operator-recorded environment preparation plan and media provenance. Null until recorded.</summary>
    public EnvironmentPreparation? EnvironmentPrep { get; set; }

    /// <summary>Operator and witness ratifications for build and test steps. Required when witnessed ratification is enabled.</summary>
    public List<StepRatification> StepRatifications { get; set; } = [];

    /// <summary>Reusable ceremony and build participants roster (names, roles, optional affiliations) shared across ratification and ceremony sheets.</summary>
    public List<CeremonyPerson> Participants { get; set; } = [];

    /// <summary>The witnessed ceremony's seal log: seals and breaks, in order, each hash-chained to the one before. Only appended.</summary>
    public List<StepSeal> Seals { get; set; } = [];

    /// <summary>The witnessed ceremony's charter. Null until it is written.</summary>
    public CeremonyCharter? Charter { get; set; }

    /// <summary>The witnessed ceremony's closeout. Null until it is written.</summary>
    public CeremonyCloseout? Closeout { get; set; }

    /// <summary>The production design this lab prepares for, or null. Reports and exports leave it out.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ProductionPlan? Production { get; set; }

    /// <summary>Optional lab-only setting allowing one person to practice witnessed ratification solo; clearly labeled as a solo lab drill in all reports.</summary>
    public bool AllowSoloRatificationDrill { get; set; }

    /// <summary>Optional operator responses (Yes / No / Unsure) to contextual lab prerequisite checks.</summary>
    public Dictionary<string, AssessAnswer> ReadinessResponses { get; set; } = [];
}

/// <summary>
/// Files a project keeps beside its project file. A project in its own folder (projects/&lt;id&gt;/project.json)
/// keeps them in artifacts/&lt;step id&gt;. A project file anywhere else keeps the older layout,
/// artifacts/&lt;project id&gt;/&lt;step id&gt;, so two projects in one folder never share or overwrite files.
/// </summary>
public static class ProjectArtifacts
{
    /// <summary>The project file's name when the project has a folder of its own.</summary>
    public const string ProjectFileName = "project.json";

    public static bool OwnsFolder(string projectFilePath) =>
        string.Equals(Path.GetFileName(projectFilePath), ProjectFileName, StringComparison.OrdinalIgnoreCase);

    public static string RelativeFolder(LabProject project, string projectFilePath, string moduleId) =>
        OwnsFolder(projectFilePath) ? "artifacts/" + moduleId : "artifacts/" + project.Id + "/" + moduleId;

    public static string? Folder(LabProject project, string projectFilePath, string moduleId)
    {
        var directory = Path.GetDirectoryName(projectFilePath);
        if (string.IsNullOrEmpty(directory))
            return null;
        return Path.Combine(directory, RelativeFolder(project, projectFilePath, moduleId).Replace('/', Path.DirectorySeparatorChar));
    }

    /// <summary>Resolves a stored relative path. Null when it would leave the project folder.</summary>
    public static string? Resolve(string projectFilePath, string relativePath)
    {
        var directory = Path.GetDirectoryName(projectFilePath);
        if (string.IsNullOrEmpty(directory))
            return null;
        var root = Path.GetFullPath(directory);
        var full = Path.GetFullPath(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        return full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? full : null;
    }
}

public static class ProjectStore
{
    /// <summary>Set to an absolute folder to keep labs somewhere else, as the UI check does so its labs stay out of the person's list.</summary>
    public const string DirectoryVariable = "FOUNDRY_LABS_DIR";

    /// <summary>The application's folder under LocalAppData. Labs and the page scale live here.</summary>
    public static string AppDataDirectory() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Patience0", "PkiFoundryAdcs");

    public static string DefaultDirectory()
    {
        var overridden = Environment.GetEnvironmentVariable(DirectoryVariable);
        if (!string.IsNullOrWhiteSpace(overridden) && Path.IsPathFullyQualified(overridden))
        {
            Directory.CreateDirectory(overridden);
            return overridden;
        }

        var path = Path.Combine(AppDataDirectory(), "labs");
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>Where a new project is saved: a folder of its own, named by its id.</summary>
    public static string NewProjectPath(LabProject project) =>
        Path.Combine(DefaultDirectory(), project.Id, ProjectArtifacts.ProjectFileName);

    public static LabProject Create(string name, DateTimeOffset now, IEnumerable<int>? reservedVmwareMacBlocks = null)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0)
            throw new ArgumentException("A lab name is required.", nameof(name));

        var id = Guid.NewGuid().ToString("n");
        return new LabProject
        {
            SchemaVersion = LabProject.Version,
            CreatedWith = ProjectOverviews.AppVersion,
            Id = id,
            VmwareMacBlock = LabVmware.AllocateMacBlock(id, reservedVmwareMacBlocks),
            Name = trimmed,
            CreatedAt = now,
            UpdatedAt = now
        };
    }

    public static void Save(string path, LabProject project, DateTimeOffset now)
    {
        HardenedLab.Validate(project);
        if (project.SchemaVersion != LabProject.Version || VersionError(project.SavedWith) is { })
            throw new InvalidDataException("Cannot save a lab from an incompatible version.");
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        // Serialize saves across installed versions. A lab may already have been open during an upgrade.
        using var lease = new FileStream(path + ".save.lock", FileMode.CreateNew, FileAccess.Write,
            FileShare.None, 1, FileOptions.DeleteOnClose);
        var replacing = File.Exists(path);
        string? backup = null;
        if (replacing)
        {
            using var header = JsonDocument.Parse(File.ReadAllText(path));
            var root = header.RootElement;
            if (root.GetProperty("id").GetString() != project.Id || root.GetProperty("schemaVersion").GetString() != LabProject.Version)
                throw new InvalidDataException("The destination contains another lab or an unsupported schema.");
            var writer = root.TryGetProperty("savedWith", out var saved) ? saved.GetString() : null;
            if (VersionError(writer) is { } error) throw new InvalidDataException(error);
            if (writer != ProjectOverviews.AppVersion || !root.TryGetProperty("createdWith", out _))
                backup = path + ".before-" + ProjectOverviews.AppVersion + "-" + Guid.NewGuid().ToString("N") + ".bak";
        }

        var oldTime = project.UpdatedAt;
        var oldVersion = project.SavedWith;
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            project.UpdatedAt = now;
            project.SavedWith = ProjectOverviews.AppVersion;
            File.WriteAllText(temp, JsonSerializer.Serialize(project, JsonSettings.Strict));
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    if (backup != null) File.Replace(temp, path, backup);
                    else File.Move(temp, path, overwrite: replacing);
                    return;
                }
                catch (Exception ex) when (attempt < 10 && ex is (IOException or UnauthorizedAccessException))
                {
                    Thread.Sleep(50);
                }
            }
        }
        catch
        {
            project.SavedWith = oldVersion;
            project.UpdatedAt = oldTime;
            File.Delete(temp);
            throw;
        }
    }

    private static string? VersionError(string? saved)
    {
        if (saved == null || saved == ProjectOverviews.AppVersion) return null;
        if (!Version.TryParse(saved, out var writer) || !Version.TryParse(ProjectOverviews.AppVersion, out var current))
            return "Unrecognized saved application version. Open this lab in the version that wrote it.";
        return writer > current ? $"This lab was saved with Foundry {writer}. Use that version or a newer one." : null;
    }

    private static bool IsProjectId(string? id) =>
        id is { Length: 32 } && id.All(ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f');

    public static ParseResult<LabProject> Load(string path)
    {
        var json = File.ReadAllText(path);
        var parsed = DocumentReader.Read<LabProject>(json, LabProject.Version);
        if (!parsed.IsSuccess || parsed.Value is null)
            return parsed;

        var project = parsed.Value;
        if (VersionError(project.SavedWith) is { } reason) return ParseResult<LabProject>.Fail(reason);
        if (!IsProjectId(project.Id))
            return ParseResult<LabProject>.Fail("The lab id must be 32 lower-case hexadecimal characters.");
        if (project.VmwareMacBlock is < 0 or >= LabVmware.MacBlockCount)
            return ParseResult<LabProject>.Fail("The saved VMware MAC block is outside the supported range.");
        project.Answers ??= [];
        project.ModuleProgress ??= [];
        project.ScriptArtifacts ??= [];
        project.Observations ??= [];
        project.MachineNames ??= [];
        project.MachineAddresses ??= [];
        project.MachineBuilds ??= [];
        project.MachineJoins ??= [];
        project.CaInstalls ??= [];
        project.Activity ??= [];
        project.Ceremonies ??= [];
        project.ReadinessResponses ??= new Dictionary<string, AssessAnswer>(StringComparer.OrdinalIgnoreCase);
        try
        {
            HardenedLab.Validate(project);
        }
        catch (JsonException ex)
        {
            return ParseResult<LabProject>.Fail(ex.Message);
        }
        if (project.Production is { } production && (production.Decisions is null || production.Decisions.Any(item => string.IsNullOrEmpty(item?.Id))
            || production.Decisions.Select(item => item.Id).Distinct(StringComparer.Ordinal).Count() != production.Decisions.Count))
            return ParseResult<LabProject>.Fail("The production plan in this lab file is not valid.");
        project.Notes ??= [];
        if (project.Notes.Any(note => note is null || string.IsNullOrEmpty(note.Id) || note.ModuleId is null)
            || project.Notes.Select(note => note.Id).Distinct(StringComparer.Ordinal).Count() != project.Notes.Count)
            return ParseResult<LabProject>.Fail("A note in this lab file is not valid.");
        foreach (var progress in project.ModuleProgress)
        {
            progress.ScriptHashes ??= [];
            progress.Design ??= [];
        }

        foreach (var ceremony in project.Ceremonies)
        {
            ceremony.People ??= [];
            ceremony.Checks ??= [];
            ceremony.Envelopes ??= [];
            ceremony.CustodyTransfers ??= [];
            if (ceremony.PhysicalSecurity is not null)
                ceremony.PhysicalSecurity.FacilityControls ??= [];
        }

        foreach (var observation in project.Observations)
        {
            if (observation == null || observation.KeyReadiness is { } snapshot && (snapshot.ProjectId != project.Id
                || KeyReadiness.Validate(snapshot.ModuleVersion, observation.Role, snapshot.Providers, snapshot.Capabilities) != null))
                return ParseResult<LabProject>.Fail("Invalid saved readiness metadata.");
            observation.Blockers ??= [];
            observation.Notes ??= [];
        }

        if (project.EnvironmentPrep is { } prep)
        {
            prep.CompletedChecks ??= [];
            prep.Media ??= [];
        }

        return ParseResult<LabProject>.Ok(project);
    }
}
