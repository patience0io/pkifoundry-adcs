using System.Text.Json;
using System.Text.RegularExpressions;

namespace PkiFoundryAdcs.Domain;

public sealed class Observation
{
    public required string SchemaVersion { get; set; }

    public required string ModuleId { get; set; }

    public required string RelativePath { get; set; }

    public required DateTimeOffset ObservedAt { get; set; }

    public string? Host { get; set; }

    public string? Role { get; set; }

    public string? Note { get; set; }

    /// <summary>True when the imported file is a labeled synthetic fixture.</summary>
    public bool Synthetic { get; set; }

    /// <summary>The collection status in the file. Null for an observation kept before version 0.3.0.</summary>
    public string? Status { get; set; }

    /// <summary>SHA-256 of the stored copy of the imported file.</summary>
    public string? Sha256 { get; set; }

    /// <summary>When a newer import replaced this file. Null while this is the import to use. Its blockers stay as they were.</summary>
    public DateTimeOffset? SupersededAt { get; set; }

    /// <summary>For a directory check, the domain the check compared the forest with.</summary>
    public string? TargetDomain { get; set; }

    /// <summary>
    /// For a readiness file, whether the server reported an IPv4 address. Copied from the file, so the assurance
    /// checklist can say what was observed. Null for a file kept before these facts were copied.
    /// </summary>
    public bool? OnNetwork { get; set; }

    /// <summary>For a readiness file, whether the server was joined to a domain. Copied from the file.</summary>
    public bool? DomainJoined { get; set; }

    /// <summary>For a readiness file, the domain the server was in. Copied from the file. Null for a workgroup or an older row.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Domain { get; set; }

    /// <summary>For a readiness file, the IPv4 addresses the server reported. Copied from the file. Null for an older row.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Ipv4 { get; set; }

    /// <summary>For a readiness file from script version 3 or later, "Server" or "Server Core". Copied from the file.</summary>
    public string? InstallationType { get; set; }

    /// <summary>
    /// For a readiness file from script version 3 (module version 5) or later, the key providers Windows had registered:
    /// each CSP and KSP name. Copied from the file, so the Key storage step can skip a check readiness already made.
    /// Null for an older file.
    /// </summary>
    public List<string>? KeyProviders { get; set; }

    /// <summary>For a readiness file that lists key providers, what the TPM holds. Null when Windows had no TPM provider or the file is older.</summary>
    public TpmFacts? Tpm { get; set; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public KeyReadinessSnapshot? KeyReadiness { get; set; }

    /// <summary>For a directory check, whether OU=Tier0 and the Tier 0 admin were both found. Null when it did not look.</summary>
    public bool? Tier0Present { get; set; }

    /// <summary>Facts that stop the step from being recorded. Computed by Foundry at import.</summary>
    public List<string> Blockers { get; set; } = [];

    /// <summary>Facts worth reading that do not stop the step. Computed by Foundry at import.</summary>
    public List<string> Notes { get; set; } = [];
}

public sealed class ServerFacts
{
    public required string ComputerName { get; init; }

    public required string DnsHostName { get; init; }

    public required string WindowsVersion { get; init; }

    public required bool PartOfDomain { get; init; }

    public required string Domain { get; init; }

    public required string Workgroup { get; init; }

    public required IReadOnlyList<string> Ipv4 { get; init; }

    public required IReadOnlyList<string> DnsServers { get; init; }

    public required IReadOnlyList<string> Roles { get; init; }

    public required long SystemDriveFreeBytes { get; init; }

    public required string TimeZone { get; init; }

    public required string TimeService { get; init; }

    /// <summary>"Server" with the Desktop Experience, or "Server Core". Script version 3 and later; null before.</summary>
    public string? InstallationType { get; init; }

    /// <summary>CNG post-quantum algorithms detected in Microsoft Software Key Storage Provider (e.g. ML-DSA, Composite-ML-DSA). Script version 4 and later; null before.</summary>
    public IReadOnlyList<string>? PqcAlgorithms { get; init; }

    /// <summary>The CSPs and KSPs Windows has registered, read from the registry. Module version 5 and later; null before.</summary>
    public IReadOnlyList<KeyProviderFact>? KeyProviders { get; init; }

    /// <summary>What the TPM holds, through the Microsoft Platform Crypto Provider. Null when that provider is not registered.</summary>
    public TpmFacts? Tpm { get; init; }

    public KeyCapabilities? Capabilities { get; init; }
}

/// <summary>One registered key provider: its name, "csp" (CryptoAPI) or "ksp" (CNG), and a CSP's provider type.</summary>
public sealed class KeyProviderFact
{
    public required string Name { get; init; }

    public required string Api { get; init; }

    public int? Type { get; init; }

    public string? Version { get; init; }
}

/// <summary>
/// What the TPM reported through certutil -csptest: whether it answered, the largest RSA key, and the ECDSA curves
/// (nistP256, nistP384). A Hyper-V or physical TPM 2.0 usually holds RSA up to 2048 bits.
/// </summary>
public sealed class TpmFacts
{
    public required bool Available { get; init; }

    public int? RsaMaxBits { get; init; }

    public IReadOnlyList<string>? EccCurves { get; init; }
}

public sealed class ServerReadinessDocument
{
    public const string Version = "discovery.server-readiness.v1";

    public static readonly string[] Roles =
        ["domain-controller", "child-domain-controller", "root-ca", "enterprise-ca", "publication", "policy-ca", "standalone-ca", "dns", "ocsp", "ndes", "enrollment", "nps", "jump-server", "smtp-relay", "member", "client"];

    public required string SchemaVersion { get; init; }

    public required bool Synthetic { get; init; }

    public required string ModuleId { get; init; }

    public required string ModuleVersion { get; init; }

    public required CollectionMode CollectionMode { get; init; }

    public required SourceKind SourceKind { get; init; }

    public required DateTimeOffset ObservedAt { get; init; }

    public required Sensitivity Sensitivity { get; init; }

    public required CollectionStatus Status { get; init; }

    public required IReadOnlyList<string> Errors { get; init; }

    public required CollectorInfo Collector { get; init; }

    public required string IntendedRole { get; init; }

    public ServerFacts? Server { get; init; }
}

public sealed class DirectoryCheckTarget
{
    public required string DomainFqdn { get; init; }

    public required string NetbiosName { get; init; }

    public required IReadOnlyList<string> Options { get; init; }
}

public sealed class DirectoryChecks
{
    public required bool DomainNameMatches { get; init; }

    public required bool DnsInstalled { get; init; }

    public required bool IsDomainController { get; init; }

    public bool? Tier0OuPresent { get; init; }

    public bool? Tier0AdminPresent { get; init; }
}

public sealed class DirectoryCheckDocument
{
    public const string Version = "discovery.lab-directory-check.v1";

    public required string SchemaVersion { get; init; }

    public required bool Synthetic { get; init; }

    public required string ModuleId { get; init; }

    public required string ModuleVersion { get; init; }

    public required CollectionMode CollectionMode { get; init; }

    public required SourceKind SourceKind { get; init; }

    public required DateTimeOffset ObservedAt { get; init; }

    public required Sensitivity Sensitivity { get; init; }

    public required CollectionStatus Status { get; init; }

    public required IReadOnlyList<string> Errors { get; init; }

    public required CollectorInfo Collector { get; init; }

    public required DirectoryCheckTarget Target { get; init; }

    public required DirectoryChecks Checks { get; init; }
}

public sealed class DirectoryTargetDocument
{
    public const string Version = "lab.directory-target.v1";

    public required string SchemaVersion { get; init; }

    public required string DomainFqdn { get; init; }

    public required string NetbiosName { get; init; }

    public required bool InstallDns { get; init; }

    public required string DomainMode { get; init; }

    public required IReadOnlyList<string> Options { get; init; }

    public string? Tier0AdminSam { get; init; }

    /// <summary>
    /// The forest root, when the lab has a child domain: the forest script creates this domain, and the child domain
    /// script creates domainFqdn under it. Null when domainFqdn is the forest root.
    /// </summary>
    public string? ForestRootFqdn { get; init; }

    public string? ForestRootNetbios { get; init; }
}

public static class DirectoryTarget
{
    public const string QuestionDomain = "directory-domain";
    public const string QuestionNetbios = "directory-netbios";
    public const string QuestionOption = "directory-option-tier0";
    public const string QuestionAdmin = "directory-tier0-admin";
    public const string OptionTier0 = "tier0-baseline";

    /// <summary>A new forest's layout: a forest root and a child domain the servers join, or one domain.</summary>
    public const string QuestionLayout = "directory-layout";
    public const string LayoutChild = "root-child";
    public const string LayoutSingle = "single";
    public const string QuestionForestRoot = "directory-forest-root";
    public const string QuestionForestNetbios = "directory-forest-netbios";

    /// <summary>True when the lab builds a forest root and a child domain, and the servers join the child.</summary>
    public static bool HasChild(LabProject project) =>
        JourneyPlanner.ForestMode(project) is null or JourneyPlanner.ForestNew
        && string.Equals(Answer(project, QuestionLayout), LayoutChild, StringComparison.Ordinal);

    /// <summary>The forest root domain: the root answer with a child domain, otherwise the servers' domain.</summary>
    public static string? ForestRoot(LabProject project) =>
        HasChild(project) ? Answer(project, QuestionForestRoot)?.Trim() : Domain(project);

    /// <summary>The forest root's NetBIOS name, whose Administrator is an Enterprise Admin.</summary>
    public static string? ForestRootNetbios(LabProject project) =>
        HasChild(project) ? Answer(project, QuestionForestNetbios)?.Trim() : Netbios(project);

    private static readonly Regex DomainPattern = new(
        "^(?=.{3,253}$)[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?(\\.[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?)+$",
        RegexOptions.CultureInvariant);

    private static readonly Regex NetbiosPattern = new("^[A-Za-z0-9][A-Za-z0-9-]{0,14}$", RegexOptions.CultureInvariant);

    private static readonly Regex AccountPattern = new("^[A-Za-z0-9][A-Za-z0-9._-]{0,19}$", RegexOptions.CultureInvariant);

    public static bool SelectsTier0(LabProject project) =>
        string.Equals(Answer(project, QuestionOption), OptionTier0, StringComparison.Ordinal);

    /// <summary>The domain name currently answered for the target, trimmed. Null when unanswered.</summary>
    public static string? Domain(LabProject project) => Answer(project, QuestionDomain)?.Trim();

    /// <summary>The NetBIOS name currently answered for the target, trimmed. Null when unanswered.</summary>
    public static string? Netbios(LabProject project) => Answer(project, QuestionNetbios)?.Trim();

    public static IReadOnlyList<string> Write(LabProject project, string projectFilePath, DateTimeOffset now)
    {
        var errors = Validate(project);
        if (errors.Count > 0)
            return errors;

        var folder = ProjectArtifacts.Folder(project, projectFilePath, "lab-directory-target");
        if (folder is null)
            return ["The lab file has no folder."];

        var document = Document(project);
        Directory.CreateDirectory(folder);
        var json = JsonSerializer.Serialize(document, JsonSettings.Strict);
        var note = ChangeNote(document, LabWorkspace.Folder(project));
        ArtifactHistory.KeepBytes(project, projectFilePath, "lab-directory-target", "lab-directory.target.json", System.Text.Encoding.UTF8.GetBytes(json), now);
        ArtifactHistory.KeepBytes(project, projectFilePath, "lab-directory-target", "lab-directory.change.md", System.Text.Encoding.UTF8.GetBytes(note), now);
        project.UpdatedAt = now;
        return [];
    }

    /// <summary>The target file's text for the design, indented to read before pasting. Null until the directory answers are valid.</summary>
    public static string? Json(LabProject project) =>
        Validate(project).Count > 0 ? null : JsonSerializer.Serialize(Document(project), new JsonSerializerOptions(JsonSettings.Strict) { WriteIndented = true });

    private static DirectoryTargetDocument Document(LabProject project)
    {
        var tier0 = SelectsTier0(project);
        return new DirectoryTargetDocument
        {
            SchemaVersion = DirectoryTargetDocument.Version,
            DomainFqdn = Answer(project, QuestionDomain)!.Trim(),
            NetbiosName = Answer(project, QuestionNetbios)!.Trim(),
            InstallDns = true,
            DomainMode = "default",
            Options = tier0 ? [OptionTier0] : [],
            Tier0AdminSam = tier0 ? Answer(project, QuestionAdmin)!.Trim() : null,
            ForestRootFqdn = HasChild(project) ? ForestRoot(project) : null,
            ForestRootNetbios = HasChild(project) ? ForestRootNetbios(project) : null
        };
    }

    public static IReadOnlyList<string> Validate(LabProject project)
    {
        // These rules match the checks in New-LabDirectory.ps1 and New-LabTier0Baseline.ps1,
        // so the app does not write a target file that the scripts would refuse.
        var errors = new List<string>();
        var domain = Answer(project, QuestionDomain)?.Trim() ?? "";
        var netbios = Answer(project, QuestionNetbios)?.Trim() ?? "";
        if (!DomainPattern.IsMatch(domain))
            errors.Add("The domain name needs a DNS name with at least two labels, such as lab.example. Use letters, digits, and hyphens.");
        if (!NetbiosPattern.IsMatch(netbios))
            errors.Add("The NetBIOS name must be 1 to 15 letters, digits, or hyphens, and must not start with a hyphen.");
        if (HasChild(project))
        {
            var root = Answer(project, QuestionForestRoot)?.Trim() ?? "";
            var rootNetbios = Answer(project, QuestionForestNetbios)?.Trim() ?? "";
            if (!DomainPattern.IsMatch(root))
                errors.Add("The forest root needs a DNS name with at least two labels, such as corp.local.");
            else if (!domain.EndsWith("." + root, StringComparison.OrdinalIgnoreCase) || domain[..^(root.Length + 1)].Contains('.', StringComparison.Ordinal))
                errors.Add("The child domain must be one label under the forest root, such as corp." + root + ".");
            if (!NetbiosPattern.IsMatch(rootNetbios))
                errors.Add("The forest root NetBIOS name must be 1 to 15 letters, digits, or hyphens, and must not start with a hyphen.");
            else if (rootNetbios.Equals(netbios, StringComparison.OrdinalIgnoreCase))
                errors.Add("The forest root and the child domain need different NetBIOS names.");
        }
        if (!SelectsTier0(project))
            return errors;

        var admin = Answer(project, QuestionAdmin)?.Trim() ?? "";
        if (!AccountPattern.IsMatch(admin))
            errors.Add("The Tier 0 admin account name is required when that build-out is selected: 1 to 20 letters, digits, dots, hyphens, or underscores.");
        else if (admin.Equals("Administrator", StringComparison.OrdinalIgnoreCase))
            errors.Add("The Tier 0 admin account must be a separate account, not Administrator.");
        return errors;
    }

    private static string? Answer(LabProject project, string questionId) =>
        project.Answers.LastOrDefault(answer => answer.QuestionId == questionId)?.Value;

    private static string ChangeNote(DirectoryTargetDocument document, string workDir)
    {
        var lines = new List<string>
        {
            "# Lab directory change",
            "",
            "Domain: " + document.DomainFqdn,
            "NetBIOS: " + document.NetbiosName,
            "DNS: this server installs DNS.",
            "Domain mode: the Windows default.",
            "",
            "Run these yourself. Foundry does not run them.",
            "Before you run a copied script on a server, compare Get-FileHash <file> -Algorithm SHA256 with the hash Foundry shows for that copy.",
            "",
            "1. Save Get-LabServerReadiness.ps1 in " + workDir + " and run it with -IntendedRole domain-controller -OutputPath (Join-Path " + LabHost.Quote(workDir) + " (\"server-readiness-$env:COMPUTERNAME.json\"))",
            "2. Save New-LabDirectory.ps1 and this target file in " + workDir + ", then run New-LabDirectory.ps1 -Lab -TargetPath " + LabHost.PathArg(Path.Combine(workDir, "lab-directory.target.json")),
            "3. Reboot the lab machine yourself, then sign in to the new forest."
        };
        if (document.Options.Contains(OptionTier0, StringComparer.Ordinal))
        {
            lines.Add("4. From " + workDir + ", run New-LabTier0Baseline.ps1 -Lab -TargetPath " + LabHost.PathArg(Path.Combine(workDir, "lab-directory.target.json")));
            lines.Add("5. From " + workDir + ", run Get-LabDirectoryCheck.ps1 -Lab -TargetPath " + LabHost.PathArg(Path.Combine(workDir, "lab-directory.target.json")) + " -OutputPath " + LabHost.PathArg(Path.Combine(workDir, "directory-check.json")));
        }
        else
        {
            lines.Add("4. From " + workDir + ", run Get-LabDirectoryCheck.ps1 -Lab -TargetPath " + LabHost.PathArg(Path.Combine(workDir, "lab-directory.target.json")) + " -OutputPath " + LabHost.PathArg(Path.Combine(workDir, "directory-check.json")));
        }

        lines.Add("");
        lines.Add("The Tier 0 baseline is optional. The forest and the CA steps do not require it.");
        return string.Join(Environment.NewLine, lines) + Environment.NewLine;
    }
}

public static class ObservationStore
{
    public const string ReadinessModule = "lab-server-readiness";

    public const string DirectoryCheckModule = "lab-directory-check";

    /// <summary>Yes when the person skipped readiness collection and assumed the servers match the design.</summary>
    public const string QuestionAssumed = "lab-readiness-assumed";

    /// <summary>Yes when the person skipped the directory check and assumed the domain matches the target.</summary>
    public const string QuestionCheckAssumed = "lab-directory-check-assumed";

    /// <summary>True when readiness was skipped. Nothing was observed.</summary>
    public static bool Assumed(LabProject project) =>
        string.Equals(DesignAnswers.Value(project, QuestionAssumed), "yes", StringComparison.Ordinal);

    /// <summary>True when the directory check was skipped. Nothing was observed.</summary>
    public static bool CheckAssumed(LabProject project) =>
        string.Equals(DesignAnswers.Value(project, QuestionCheckAssumed), "yes", StringComparison.Ordinal);

    /// <summary>An import that has not been replaced. A replaced row keeps the blockers it had.</summary>
    public static bool IsCurrent(Observation observation) => observation.SupersededAt is null;

    /// <summary>
    /// The readiness file that belongs to one server, from <paramref name="observations"/> (the caller decides whether
    /// replaced rows count). A file belongs to the server whose name it reports. A file whose name matches no server
    /// with its role, such as one read before the computer was renamed, goes to a server of that role that has no file
    /// of its own, in inventory order. A lab with two root CAs or two issuing CAs keeps each server's file apart.
    /// </summary>
    public static Observation? ReadinessFor(IEnumerable<Observation> observations, LabMachine machine, IEnumerable<LabMachine> machines)
    {
        if (machine.ReadinessRole is null)
            return null;
        var rows = observations
            .Where(item => item.ModuleId == ReadinessModule && string.Equals(item.Role, machine.ReadinessRole, StringComparison.Ordinal))
            .ToList();
        var exact = rows.LastOrDefault(item => SameHost(item.Host, machine.Name));
        if (exact is not null)
            return exact;

        var peers = machines.Where(item => string.Equals(item.ReadinessRole, machine.ReadinessRole, StringComparison.Ordinal)).ToList();
        var waiting = peers.Where(peer => !rows.Any(item => SameHost(item.Host, peer.Name))).ToList();
        var index = waiting.FindIndex(peer => string.Equals(peer.Key, machine.Key, StringComparison.Ordinal));
        var strays = rows.Where(item => !peers.Any(peer => SameHost(item.Host, peer.Name))).ToList();
        var hosts = strays.Select(item => (item.Host ?? "").Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (index < 0 || index >= hosts.Count)
            return null;
        return strays.LastOrDefault(item => string.Equals((item.Host ?? "").Trim(), hosts[index], StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The readiness file for one server, counting only rows that have not been replaced.</summary>
    public static Observation? CurrentReadinessFor(LabProject project, LabMachine machine, IEnumerable<LabMachine> machines) =>
        ReadinessFor(project.Observations.Where(IsCurrent), machine, machines);

    // A role-only match is useful for naming suggestions, never for rejecting another machine's key.
    public static Observation? ExactReadinessFor(LabProject project, LabMachine machine) =>
        project.Observations.LastOrDefault(row => IsCurrent(row) && row.ModuleId == ReadinessModule
            && row.Role == machine.ReadinessRole && SameHost(row.Host, machine.Name));

    private static bool SameHost(string? host, string name) =>
        string.Equals((host ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase);

    public static string Describe(Observation observation)
    {
        if (observation.ModuleId == DirectoryCheckModule)
            return "The directory check";
        var host = string.IsNullOrWhiteSpace(observation.Host) ? "A server" : observation.Host;
        if (observation.ModuleId == KeyReadiness.HostModule)
            return host + " · host for " + observation.KeyReadiness?.Capabilities?.GuestName;
        var role = RoleLabel(observation.Role);
        return role.Length == 0 ? host : host + " (" + role + ")";
    }

    /// <param name="project">The lab project, so the preview can compare the file with the inventory and the design. Null outside a lab.</param>
    public static ParseResult<string> Preview(string json, LabProject? project = null)
    {
        var plan = project is null ? null : LabInventory.Plan(project);
        var readiness = DocumentReader.Read<ServerReadinessDocument>(json, ServerReadinessDocument.Version);
        if (readiness.IsSuccess && readiness.Value is not null)
        {
            var errors = ValidateReadiness(readiness.Value);
            if (errors.Count > 0)
                return ParseResult<string>.Fail(errors);
            if (readiness.Value.IntendedRole == KeyReadiness.HostRole)
                return ParseResult<string>.Ok(FormatReadiness(readiness.Value));
            return ParseResult<string>.Ok(FormatReadiness(readiness.Value)
                + FormatAssessment(WithPlan(ObservationEvaluator.Readiness(readiness.Value, ReadinessContext.For(project, readiness.Value)), readiness.Value, plan, project), readiness.Value.Synthetic));
        }

        var check = DocumentReader.Read<DirectoryCheckDocument>(json, DirectoryCheckDocument.Version);
        if (check.IsSuccess && check.Value is not null)
        {
            var errors = ValidateCheck(check.Value);
            if (errors.Count > 0)
                return ParseResult<string>.Fail(errors);
            return ParseResult<string>.Ok(FormatCheck(check.Value)
                + FormatAssessment(ObservationEvaluator.DirectoryCheck(check.Value), check.Value.Synthetic));
        }

        var detail = readiness.Errors.Concat(check.Errors).Distinct().ToArray();
        return ParseResult<string>.Fail(detail.Length == 0 ? ["The file is not a server readiness or directory check observation."] : detail);
    }

    public static IReadOnlyList<string> Keep(
        LabProject project,
        string json,
        string projectFilePath,
        string moduleId,
        DateTimeOffset now,
        string? note = null)
    {
        var readiness = DocumentReader.Read<ServerReadinessDocument>(json, ServerReadinessDocument.Version);
        if (readiness.IsSuccess && readiness.Value is not null)
        {
            var errors = ValidateReadiness(readiness.Value);
            if (errors.Count > 0)
                return errors;
            if (!string.Equals(moduleId, "lab-server-readiness", StringComparison.Ordinal))
                return ["Import that file on Read the servers."];
            var description = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
            if (description is { Length: > 80 })
                return ["The description needs to be 80 characters or fewer."];
            return StoreReadiness(project, json, projectFilePath, readiness.Value, description, now);
        }

        var check = DocumentReader.Read<DirectoryCheckDocument>(json, DirectoryCheckDocument.Version);
        if (!check.IsSuccess || check.Value is null)
            return ["The file is not a server readiness or directory check observation."];

        var checkErrors = ValidateCheck(check.Value);
        if (checkErrors.Count > 0)
            return checkErrors;
        if (!string.Equals(moduleId, DirectoryCheckModule, StringComparison.Ordinal))
            return ["Import that file on the directory check step."];
        return StoreCheck(project, json, projectFilePath, check.Value, now);
    }

    private static IReadOnlyList<string> StoreReadiness(
        LabProject project,
        string json,
        string projectFilePath,
        ServerReadinessDocument document,
        string? note,
        DateTimeOffset now)
    {
        var hostCheck = document.IntendedRole == KeyReadiness.HostRole;
        var module = hostCheck ? KeyReadiness.HostModule : ReadinessModule;
        var folder = ProjectArtifacts.Folder(project, projectFilePath, module);
        if (folder is null)
            return ["The lab file has no folder."];

        var host = document.Server?.ComputerName;
        if (string.IsNullOrWhiteSpace(host))
            host = document.Collector.ComputerName;
        host = (host ?? "").Trim();
        var role = document.IntendedRole;
        var guest = document.Server?.Capabilities?.GuestName;
        var fileName = ReadinessFileName(host, guest == null ? role : role + "-" + guest);
        var relative = ProjectArtifacts.RelativeFolder(project, projectFilePath, module) + "/" + fileName;
        var hash = Hashing.TextSha256(json);
        var existing = project.Observations.Where(item =>
            item.ModuleId == module
            && IsCurrent(item)
            && string.Equals(item.Host, host, StringComparison.OrdinalIgnoreCase)
            && string.Equals(item.Role, role, StringComparison.Ordinal)
            && string.Equals(item.KeyReadiness?.Capabilities?.GuestName, guest, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (existing.Length > 1)
            return ["Resolve conflicting observations for this target before importing."];
        var previous = existing.SingleOrDefault();
        if ((project.Hardened != null && CaPreflight.Applies(project) || hostCheck) && previous != null && previous.Sha256 != hash
            && previous.ObservedAt >= document.ObservedAt)
            return ["A current observation has the same or a later collection time. Collect a fresh file for this target."];
        Directory.CreateDirectory(folder);
        var assessment = hostCheck ? new ObservationAssessment([],
            [document.Server!.Capabilities!.HostSummary(), "Host visibility does not establish guest or CertSvc access."]) : WithPlan(
            ObservationEvaluator.Readiness(document, ReadinessContext.For(project, document)),
            document,
            LabInventory.Plan(project),
            project);
        var fresh = new Observation
        {
            SchemaVersion = ServerReadinessDocument.Version,
            ModuleId = module,
            RelativePath = relative,
            ObservedAt = document.ObservedAt,
            Host = host,
            Role = role,
            Note = note,
            Synthetic = document.Synthetic,
            Status = StatusName(document.Status),
            Sha256 = hash,
            OnNetwork = document.Server is { } facts ? facts.Ipv4.Count > 0 : null,
            DomainJoined = document.Server?.PartOfDomain,
            Domain = document.Server is { PartOfDomain: true } member ? member.Domain : null,
            Ipv4 = document.Server?.Ipv4.ToList(),
            InstallationType = document.Server?.InstallationType,
            KeyProviders = document.Server?.KeyProviders?.Select(item => item.Name).ToList(),
            Tpm = document.Server?.Tpm,
            KeyReadiness = KeyReadiness.Capture(project, document),
            Blockers = assessment.Blockers.ToList(),
            Notes = assessment.Notes.ToList()
        };
        if (previous is not null
            && string.Equals(previous.Sha256, hash, StringComparison.OrdinalIgnoreCase)
            && string.Equals(previous.RelativePath, relative, StringComparison.OrdinalIgnoreCase))
        {
            File.WriteAllText(Path.Combine(folder, fileName), json);
            previous.ObservedAt = fresh.ObservedAt;
            previous.Note = fresh.Note;
            previous.Synthetic = fresh.Synthetic;
            previous.Status = fresh.Status;
            previous.Sha256 = hash;
            previous.OnNetwork = fresh.OnNetwork;
            previous.DomainJoined = fresh.DomainJoined;
            previous.Domain = fresh.Domain;
            previous.Ipv4 = fresh.Ipv4;
            previous.InstallationType = fresh.InstallationType;
            previous.KeyProviders = fresh.KeyProviders;
            previous.Tpm = fresh.Tpm;
            previous.KeyReadiness ??= fresh.KeyReadiness;
            previous.Blockers = fresh.Blockers;
            previous.Notes = fresh.Notes;
            project.UpdatedAt = now;
            return [];
        }

        if (previous is not null)
            Archive(project, projectFilePath, previous, now);
        File.WriteAllText(Path.Combine(folder, fileName), json);
        project.Observations.Add(fresh);
        project.UpdatedAt = now;
        return [];
    }

    /// <summary>
    /// Works out each kept readiness file's blockers and notes again, against the design as it is now: a later answer,
    /// such as the forest or an offline server, changes what is expected. A file that is missing or no longer matches
    /// its recorded hash keeps what it had. Returns true when anything changed.
    /// </summary>
    public static bool Reassess(LabProject project, string projectFilePath)
    {
        var changed = false;
        var plan = LabInventory.Plan(project);
        foreach (var observation in project.Observations.Where(item => item.ModuleId == ReadinessModule && item.Status is not null && IsCurrent(item)))
        {
            var path = ProjectArtifacts.Resolve(projectFilePath, observation.RelativePath);
            if (path is null || !File.Exists(path))
                continue;
            var json = File.ReadAllText(path);
            if (observation.Sha256 is { } recorded && !string.Equals(recorded, Hashing.TextSha256(json), StringComparison.OrdinalIgnoreCase))
                continue;
            var read = DocumentReader.Read<ServerReadinessDocument>(json, ServerReadinessDocument.Version);
            if (!read.IsSuccess || read.Value is not { } document)
                continue;
            // A file kept before the facts were copied gets them now, from the same hashed file.
            if (document.Server is { } facts
                && (observation.OnNetwork is null || observation.DomainJoined is null || observation.Ipv4 is null
                    || (observation.InstallationType is null && facts.InstallationType is not null)
                    || (observation.KeyProviders is null && facts.KeyProviders is not null)))
            {
                observation.OnNetwork = facts.Ipv4.Count > 0;
                observation.DomainJoined = facts.PartOfDomain;
                observation.Domain = facts.PartOfDomain ? facts.Domain : null;
                observation.Ipv4 = facts.Ipv4.ToList();
                observation.InstallationType = facts.InstallationType;
                observation.KeyProviders = facts.KeyProviders?.Select(item => item.Name).ToList();
                observation.Tpm = facts.Tpm;
                changed = true;
            }

            var assessment = WithPlan(ObservationEvaluator.Readiness(document, ReadinessContext.For(project, document)), document, plan, project);
            if (observation.Blockers.SequenceEqual(assessment.Blockers) && observation.Notes.SequenceEqual(assessment.Notes))
                continue;
            observation.Blockers = assessment.Blockers.ToList();
            observation.Notes = assessment.Notes.ToList();
            changed = true;
        }

        return changed;
    }

    private static ObservationAssessment WithPlan(ObservationAssessment assessment, ServerReadinessDocument document, LabInventoryPlan? plan, LabProject? project) =>
        plan is null
            ? assessment
            : new ObservationAssessment(assessment.Blockers, assessment.Notes
                .Concat(ObservationEvaluator.AgainstPlan(document, plan))
                .Concat(project is null ? [] : ObservationEvaluator.AgainstKeyStorage(document, plan, DesignAnswers.Latest(project.Answers), project))
                .ToList());

    private static string StatusName(CollectionStatus status) => status switch
    {
        CollectionStatus.Ok => "ok",
        CollectionStatus.Partial => "partial",
        _ => "failed"
    };

    public static string RoleLabel(string? role) => role switch
    {
        "domain-controller" => "Domain controller",
        "child-domain-controller" => "Child domain controller",
        "root-ca" => "Root CA",
        "enterprise-ca" => "Enterprise CA",
        "publication" => "PKI web server",
        "policy-ca" => "Policy CA",
        "standalone-ca" => "Standalone issuing CA",
        "dns" => "DNS server",
        "ocsp" => "Online Responder",
        "ndes" => "NDES",
        "enrollment" => "Enrollment web services",
        "nps" => "NPS and VPN",
        "jump-server" => "Tier 0 PKI jump server",
        "smtp-relay" => "Private SMTP relay",
        "member" => "Member server",
        "client" => "Test client",
        _ => string.IsNullOrWhiteSpace(role) ? "" : role
    };

    private static string ReadinessFileName(string host, string role)
    {
        var safe = new string(host.Select(ch => char.IsLetterOrDigit(ch) || ch is '.' or '-' ? ch : '_').ToArray());
        if (safe is "" or "." or "..")
            safe = "server";
        if (safe.Length > 40)
            safe = safe[..40];
        return safe + "-" + role + ".json";
    }

    private static IReadOnlyList<string> StoreCheck(
        LabProject project,
        string json,
        string projectFilePath,
        DirectoryCheckDocument document,
        DateTimeOffset now)
    {
        var folder = ProjectArtifacts.Folder(project, projectFilePath, DirectoryCheckModule);
        if (folder is null)
            return ["The lab file has no folder."];

        Directory.CreateDirectory(folder);
        var relative = ProjectArtifacts.RelativeFolder(project, projectFilePath, DirectoryCheckModule) + "/observation.json";
        var hash = Hashing.TextSha256(json);
        var previous = project.Observations.FirstOrDefault(item => item.ModuleId == DirectoryCheckModule && IsCurrent(item));
        if (previous is not null && !string.Equals(previous.Sha256, hash, StringComparison.OrdinalIgnoreCase))
            Archive(project, projectFilePath, previous, now);
        else if (previous is not null)
            project.Observations.Remove(previous);
        File.WriteAllText(Path.Combine(folder, "observation.json"), json);
        var assessment = ObservationEvaluator.DirectoryCheck(document);
        project.Observations.Add(new Observation
        {
            SchemaVersion = DirectoryCheckDocument.Version,
            ModuleId = DirectoryCheckModule,
            RelativePath = relative,
            ObservedAt = document.ObservedAt,
            Host = document.Collector.ComputerName,
            Synthetic = document.Synthetic,
            Status = StatusName(document.Status),
            Sha256 = Hashing.TextSha256(json),
            TargetDomain = document.Target.DomainFqdn,
            Tier0Present = document.Checks.Tier0OuPresent is null && document.Checks.Tier0AdminPresent is null
                ? null
                : document.Checks.Tier0OuPresent == true && document.Checks.Tier0AdminPresent == true,
            Blockers = assessment.Blockers.ToList(),
            Notes = assessment.Notes.ToList()
        });
        project.UpdatedAt = now;
        return [];
    }

    /// <summary>Keeps a replaced import. The file moves under history/ and the row keeps the blockers it had.</summary>
    private static void Archive(LabProject project, string projectFilePath, Observation observation, DateTimeOffset now)
    {
        var full = ProjectArtifacts.Resolve(projectFilePath, observation.RelativePath);
        if (full is not null && File.Exists(full))
        {
            var kept = ArtifactHistory.MoveAside(full, observation.Sha256 ?? Hashing.FileSha256(full));
            if (kept is not null)
            {
                var slash = observation.RelativePath.LastIndexOf('/');
                var folder = slash < 0 ? "" : observation.RelativePath[..slash];
                observation.RelativePath = folder + "/history/" + kept;
            }
        }

        observation.SupersededAt = now;
    }

    public static IReadOnlyList<string> ValidateReadiness(ServerReadinessDocument document)
    {
        var errors = new List<string>();
        if (!string.Equals(document.ModuleId, "lab-server-readiness", StringComparison.Ordinal))
            errors.Add("moduleId must be lab-server-readiness.");
        if (document.SourceKind != SourceKind.Discovery)
            errors.Add("sourceKind must be discovery.");
        if (document.IntendedRole != KeyReadiness.HostRole && !ServerReadinessDocument.Roles.Contains(document.IntendedRole, StringComparer.Ordinal))
            errors.Add("intendedRole is not one of the known roles.");
        if (KeyReadiness.Validate(document.ModuleVersion, document.IntendedRole, document.Server?.KeyProviders, document.Server?.Capabilities) is { } error)
            errors.Add(error);
        if (document.Collector == null || string.IsNullOrWhiteSpace(document.Collector.ComputerName)
            || document.Server is { } target && (string.IsNullOrWhiteSpace(target.ComputerName)
                || document.ModuleVersion == "6" && !string.Equals(target.ComputerName, document.Collector.ComputerName, StringComparison.OrdinalIgnoreCase)))
            errors.Add("Check the collector and target computer names.");
        if (document.Status == CollectionStatus.Ok && document.Server is null)
            errors.Add("status ok requires a server object.");
        if (document.Server is { SystemDriveFreeBytes: < 0 })
            errors.Add("systemDriveFreeBytes cannot be negative.");
        return errors;
    }

    public static IReadOnlyList<string> ValidateCheck(DirectoryCheckDocument document)
    {
        var errors = new List<string>();
        if (!string.Equals(document.ModuleId, "lab-directory-check", StringComparison.Ordinal))
            errors.Add("moduleId must be lab-directory-check.");
        if (document.SourceKind != SourceKind.Discovery)
            errors.Add("sourceKind must be discovery.");
        var tier0 = document.Target.Options.Contains(DirectoryTarget.OptionTier0, StringComparer.Ordinal);
        if (tier0 && (document.Checks.Tier0OuPresent is null || document.Checks.Tier0AdminPresent is null))
            errors.Add("A Tier 0 build-out needs both Tier 0 check results.");
        if (!tier0 && (document.Checks.Tier0OuPresent is not null || document.Checks.Tier0AdminPresent is not null))
            errors.Add("Tier 0 check results belong only to a target that selected that build-out.");
        return errors;
    }

    public static string FormatReadiness(ServerReadinessDocument document)
    {
        var server = document.Server;
        if (server is null)
            return "No server facts were recorded.";
        var place = server.PartOfDomain ? "Domain " + server.Domain : "Workgroup " + server.Workgroup;
        var lines = new List<string>
        {
            "Role: " + document.IntendedRole,
            "Status: " + StatusName(document.Status),
            "Computer: " + server.ComputerName,
            "DNS name: " + server.DnsHostName,
            place,
            "Windows: " + server.WindowsVersion,
            "IPv4: " + string.Join(", ", server.Ipv4),
            "Time: " + server.TimeZone + ", " + server.TimeService
        };
        if (server.PqcAlgorithms is { Count: > 0 })
            lines.Add("PQC CNG: " + string.Join(", ", server.PqcAlgorithms));
        if (server.Capabilities is { } caps)
        {
            lines.Add($"Platform: {caps.Platform} ({caps.Confidence}). TPM: {caps.TpmProbe}. Providers: {caps.ProviderProbe}.");
            lines.Add($"Yubico USB: {caps.YubicoUsb}. Card reader: {caps.CardReader}. Connector: {caps.Connector}.");
            lines.Add($"CloudHSM client: {caps.CloudHsmClient}. Utimaco client: {caps.UtimacoClient}.");
            if (caps.GuestName != null)
                lines.Add(caps.HostSummary() + $". USB passthrough: {caps.UsbPassthrough}. Check guest and service access separately.");
        }
        return string.Join(Environment.NewLine, lines);
    }

    public static string FormatCheck(DirectoryCheckDocument document)
    {
        var lines = new List<string>
        {
            "Target domain: " + document.Target.DomainFqdn,
            "Checked on: " + document.Collector.ComputerName + ", status " + StatusName(document.Status),
            "Domain name matches: " + YesNo(document.Checks.DomainNameMatches),
            "DNS installed: " + YesNo(document.Checks.DnsInstalled),
            "Domain controller: " + YesNo(document.Checks.IsDomainController)
        };
        if (document.Checks.Tier0OuPresent is bool ou)
            lines.Add("Tier 0 OU: " + YesNo(ou));
        if (document.Checks.Tier0AdminPresent is bool admin)
            lines.Add("Tier 0 admin account: " + YesNo(admin));
        return string.Join(Environment.NewLine, lines);
    }

    private static string YesNo(bool value) => value ? "yes" : "no";

    private static string FormatAssessment(ObservationAssessment assessment, bool synthetic)
    {
        var lines = new List<string> { "" };
        if (synthetic)
            lines.Add("Synthetic: yes. This is a labeled fixture, not a lab server.");
        lines.Add("Foundry evaluation:");
        if (assessment.Blockers.Count == 0 && assessment.Notes.Count == 0)
            lines.Add("  Nothing found that stops this step.");
        lines.AddRange(assessment.Blockers.Select(item => "  Blocker: " + item));
        lines.AddRange(assessment.Notes.Select(item => "  Note: " + item));
        return string.Join(Environment.NewLine, lines);
    }
}
