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

    /// <summary>When the person confirmed the inventory's names and addresses before building, and what they were.</summary>
    public InventoryConfirmation? InventoryConfirmed { get; set; }

    /// <summary>What the person did in the guides, step by step, for the report.</summary>
    public List<ActivityEntry> Activity { get; set; } = [];

    /// <summary>Optional ceremony sheets. An ordinary lab has none. Each one is what the operator typed, not a check Foundry made.</summary>
    public List<Ceremony> Ceremonies { get; set; } = [];

    /// <summary>Optional operator-recorded environment preparation plan and media provenance. Null until recorded.</summary>
    public EnvironmentPreparation? EnvironmentPrep { get; set; }

    /// <summary>Operator and witness ratifications for build and test steps. Required when witnessed ratification is enabled.</summary>
    public List<StepRatification> StepRatifications { get; set; } = [];

    /// <summary>Reusable ceremony and build participants roster (names, roles, optional affiliations) shared across ratification and ceremony sheets.</summary>
    public List<CeremonyPerson> Participants { get; set; } = [];

    /// <summary>Optional lab-only setting allowing one person to practice witnessed ratification solo; clearly labeled as a solo lab drill in all reports.</summary>
    public bool AllowSoloRatificationDrill { get; set; }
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
        if (!Directory.Exists(path))
            MoveEarlierFolder(path);
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>
    /// 0.26.0 moved the app folder from Patience0\AdcsPkiFoundry to Patience0\PkiFoundryAdcs. Versions before 0.5.0
    /// kept projects in Patience0\PKI\projects. The first start moves the newest earlier folder that is still present.
    /// Nothing is moved when the destination already exists.
    /// </summary>
    private static void MoveEarlierFolder(string path)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var parent = Path.GetDirectoryName(path)!;
        var previousApp = Path.Combine(local, "Patience0", "AdcsPkiFoundry");
        if (!Directory.Exists(parent) && Directory.Exists(previousApp))
        {
            try
            {
                Directory.Move(previousApp, parent);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The earlier folder stays where it is. Its labs can still be opened with Open a lab file.
            }
        }

        var earlier = Path.Combine(local, "Patience0", "PKI", "projects");
        if (!Directory.Exists(earlier) || Directory.Exists(path))
            return;
        try
        {
            Directory.CreateDirectory(parent);
            Directory.Move(earlier, path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The earlier folder stays where it is. Its labs can still be opened with Open a lab file.
        }
    }

    /// <summary>Where a new project is saved: a folder of its own, named by its id.</summary>
    public static string NewProjectPath(LabProject project) =>
        Path.Combine(DefaultDirectory(), project.Id, ProjectArtifacts.ProjectFileName);

    /// <summary>
    /// Moves each project saved the older way (projects/&lt;id&gt;.json with artifacts/&lt;id&gt;/) into a folder of its own,
    /// projects/&lt;id&gt;/project.json with artifacts/&lt;step id&gt;/, and rewrites its stored paths. Returns what could not be moved.
    /// </summary>
    public static IReadOnlyList<string> MoveIntoFolders(string directory, DateTimeOffset now)
    {
        var problems = new List<string>();
        if (!Directory.Exists(directory))
            return problems;

        foreach (var file in Directory.EnumerateFiles(directory, "*.json").ToList())
        {
            var loaded = Load(file);
            if (!loaded.IsSuccess || loaded.Value is not { } project || string.IsNullOrWhiteSpace(project.Id)
                || project.Id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || project.Id.Contains("..", StringComparison.Ordinal))
                continue;

            var folder = Path.Combine(directory, project.Id);
            var target = Path.Combine(folder, ProjectArtifacts.ProjectFileName);
            if (File.Exists(target))
            {
                problems.Add(Path.GetFileName(file) + " was not moved: " + project.Id + " already has a folder.");
                continue;
            }

            try
            {
                Directory.CreateDirectory(folder);
                var oldArtifacts = Path.Combine(directory, "artifacts", project.Id);
                if (Directory.Exists(oldArtifacts))
                    Directory.Move(oldArtifacts, Path.Combine(folder, "artifacts"));

                var prefix = "artifacts/" + project.Id + "/";
                foreach (var artifact in project.ScriptArtifacts.Where(item => item.RelativePath.StartsWith(prefix, StringComparison.Ordinal)))
                    artifact.RelativePath = "artifacts/" + artifact.RelativePath[prefix.Length..];
                foreach (var observation in project.Observations.Where(item => item.RelativePath.StartsWith(prefix, StringComparison.Ordinal)))
                    observation.RelativePath = "artifacts/" + observation.RelativePath[prefix.Length..];

                // Keep the saved time: moving is not a change to the project.
                var updated = project.UpdatedAt;
                Save(target, project, updated);
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problems.Add(Path.GetFileName(file) + " was not moved: " + ex.Message);
            }
        }

        var shared = Path.Combine(directory, "artifacts");
        if (Directory.Exists(shared) && !Directory.EnumerateFileSystemEntries(shared).Any())
            Directory.Delete(shared);
        return problems;
    }

    public static LabProject Create(string name, DateTimeOffset now)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0)
            throw new ArgumentException("A lab name is required.", nameof(name));

        return new LabProject
        {
            SchemaVersion = LabProject.Version,
            Id = Guid.NewGuid().ToString("n"),
            Name = trimmed,
            CreatedAt = now,
            UpdatedAt = now
        };
    }

    public static void Save(string path, LabProject project, DateTimeOffset now)
    {
        project.UpdatedAt = now;
        project.SavedWith = ProjectOverviews.AppVersion;
        var json = JsonSerializer.Serialize(project, JsonSettings.Strict);
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var temp = path + ".tmp";
        File.WriteAllText(temp, json);
        File.Move(temp, path, overwrite: true);
    }

    private static bool IsProjectId(string? id) =>
        id is { Length: 32 } && id.All(ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f');

    /// <summary>
    /// Fields that project files from earlier versions carry. A lab file keeps them empty or at their lab values; they are
    /// dropped on load. A file made for an assessment or a production design is refused, since this product builds labs only.
    /// </summary>
    private static readonly string[] EarlierFields = ["kind", "goal", "environment", "collectionPreference", "evidence", "analyses", "decisions", "prompts"];

    public static ParseResult<LabProject> Load(string path)
    {
        string json;
        try
        {
            json = DropEarlierFields(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return ParseResult<LabProject>.Fail("The file is not a lab file: " + ex.Message);
        }
        catch (EarlierGoalException ex)
        {
            return ParseResult<LabProject>.Fail(ex.Message);
        }

        var parsed = DocumentReader.Read<LabProject>(json, LabProject.Version);
        if (!parsed.IsSuccess || parsed.Value is null)
            return parsed;

        var project = parsed.Value;
        if (!IsProjectId(project.Id))
            return ParseResult<LabProject>.Fail("The lab id must be 32 lower-case hexadecimal characters.");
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
        }

        foreach (var observation in project.Observations)
        {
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

    private sealed class EarlierGoalException(string message) : Exception(message);

    private static string DropEarlierFields(string json)
    {
        if (System.Text.Json.Nodes.JsonNode.Parse(json) is not System.Text.Json.Nodes.JsonObject root)
            return json;
        if (!EarlierFields.Any(root.ContainsKey))
            return json;

        var goal = root["goal"]?.GetValue<string>();
        if (goal is not null && goal != "lab")
            throw new EarlierGoalException("This file was made by an earlier version for '" + goal + "'. PKI Foundry for AD CS opens lab files only.");
        foreach (var name in new[] { "evidence", "analyses", "decisions", "prompts" })
        {
            if (root[name] is System.Text.Json.Nodes.JsonArray { Count: > 0 })
                throw new EarlierGoalException("This file holds assessment evidence or decisions from an earlier version. PKI Foundry for AD CS opens lab files only.");
        }

        foreach (var name in EarlierFields)
            root.Remove(name);
        return root.ToJsonString();
    }
}
