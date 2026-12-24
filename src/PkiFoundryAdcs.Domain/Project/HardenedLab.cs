using System.Text.Json;
using System.Text.Json.Serialization;

namespace PkiFoundryAdcs.Domain;

// LabHierarchies permits one hierarchy per family. Its display number can change.
public sealed record CaTarget(string Family, [property: JsonRequired] CaTier Tier);
public sealed record CaProvider(string Api, string Name, [property: JsonRequired] KeyDevice Device, string? DeviceId = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DeviceSetup? Setup { get; init; }
}

public sealed record DeviceSetup(bool DirectUsb = false, string? Connector = null,
    RecoveryMethod Recovery = RecoveryMethod.Unknown, ProviderAuthentication Authentication = ProviderAuthentication.Unknown,
    bool? RestoreSupported = null, string? Host = null);
public sealed record CaOverride(CaTarget Target, CaProvider? Provider = null, string? MachineInstance = null,
    DateOnly? LastSignature = null, DateOnly? ProtectionThrough = null)
{
    // Older projects inherit the shared catalog answers. Explicit terms follow the family across reordering.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ValidityYears { get; init; }
}
public sealed record HardenedDesign(HardenedPolicy Policy, IReadOnlyList<CaOverride> Overrides,
    CaProvider? Root = null, CaProvider? Issuing = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ClientScope? Scope { get; init; }
}

public sealed record ClientScope(string Workloads, string Clients, string Exclusions, bool Confirmed);

// The instance ID distinguishes a replacement VM from a rename or a change of provider alone.
public sealed record CaIdentity(CaTarget Target, string Host, string? MachineInstance,
    string Algorithm, CaProvider? Provider);
public sealed record CaConfiguration(CaIdentity Identity, string PolicyVersion, [property: JsonRequired] HardenedProfile Profile,
    TierPolicy Requirements, bool PermitInterim, DateOnly? LastSignature, DateOnly? ProtectionThrough,
    string? CertificateId, string? PublicKeyId, string? InstallationId, string CeremonyMode)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CaTerm? Term { get; init; }
}

public enum EvidenceSource { Observation, Document, Operator, Synthetic, Assessment }
public sealed record CaEvidence(string SchemaVersion, string Id, string ProjectId, CaConfiguration Configuration,
    [property: JsonRequired] HardenedControl Control, [property: JsonRequired] EvidenceSource Source,
    DateTimeOffset CollectedAt, string Method, string ArtifactRef, string? Workload = null,
    string? ObservationHash = null, string? Supersedes = null, string? ReportedProvider = null)
{
    public const string Version = "ca-evidence.v1";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CaKeyFacts? KeyFacts { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Findings { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CertificateDates? Validity { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ClientTest { get; init; }
}

public sealed record CaReview(string Id, IReadOnlyList<string> EvidenceIds, string Reviewer, DateTimeOffset ReviewedAt,
    [property: JsonRequired] ControlState Outcome, DateTimeOffset? ExpiresAt = null, string? RecheckTrigger = null,
    string? CeremonyId = null, string? Reason = null, string? Witness = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public KeyProof? KeyProof { get; init; }
    public IReadOnlyList<string> DependentSteps { get; init; } = [];
}

public sealed record HardenedSnapshot(HardenedDesign Design, IReadOnlyList<CaConfiguration> Targets,
    IReadOnlyList<string> ReviewIds)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ScoreHistory? Score { get; init; }
}

public sealed class HardenedLab
{
    public const string Version = "hardened-lab.v1";
    public const string PolicyVersion = "hardened-policy.v2";
    public required string SchemaVersion { get; init; }
    public required HardenedDesign Design { get; set; }
    public List<CaEvidence> Evidence { get; init; } = [];
    public List<CaReview> Reviews { get; init; } = [];
    public List<CaInstall> PriorInstalls { get; init; } = [];
    public List<PreflightRecord> Preflights { get; init; } = [];

    public static CaTarget? Target(LabProject project, string module) =>
        LabCa.IsCaStep(module) && LabHierarchies.ByNumber(project, LabCa.Hierarchy(module)) is { } hierarchy
            ? new(hierarchy.Family, LabCa.IsEnterprise(module) ? CaTier.Issuing : CaTier.Root) : null;

    public static string? ModuleFor(LabProject project, CaTarget target)
    {
        var h = LabHierarchies.All(project).FirstOrDefault(item => item.Family == target.Family);
        if (h is null)
            return null;
        if (target.Tier == CaTier.Issuing)
            return LabCa.Enterprise + h.Suffix;
        return h.IsPrimary && LabCa.Machine(LabInventory.Plan(project), LabCa.EnterpriseRoot) != null
            ? LabCa.EnterpriseRoot : LabCa.Root + h.Suffix;
    }

    public static CaProvider? ProviderFor(LabProject project, CaTarget target, string algorithm)
    {
        var answers = DesignAnswers.Latest(project.Answers);
        return ProviderFor(answers, LabDesigner.Architecture(answers) == LabPresets.Hardened ? project.Hardened?.Design : null,
            target, algorithm);
    }

    public static CaProvider? ProviderFor(IReadOnlyDictionary<string, string> answers, HardenedDesign? design,
        CaTarget target, string algorithm)
    {
        if (LabCaChoices.Provider(answers, target) is { } choice) return choice;
        if (LabDesigner.Architecture(answers) != LabPresets.Hardened) design = null;
        var selected = design?.Overrides.SingleOrDefault(o => o.Target == target)?.Provider
            ?? (target.Tier == CaTier.Root ? design?.Root : design?.Issuing);
        // A Hardened ML-DSA path cannot inherit a TPM or fall back to the software KSP.
        // Keep both CAs in the plan with no provider until each has an eligible HSM KSP.
        if (design != null && target.Family == "pqc")
            return selected is { Device: KeyDevice.PhysicalHsm or KeyDevice.CloudHsm }
                && LabCaChoices.Problem(target, selected) == null ? selected : null;
        // A tier's legacy CSP applies to RSA only. Other families inherit their KSP.
        if (selected != null && (target.Family == "rsa" || selected.Api == LabKeyStorage.KspApi))
            return selected;

        // Preserve legacy family-specific CSP/KSP and ML-DSA fallback behavior.
        if (LabKeyStorage.NameFor(answers, algorithm) is not { } name)
            return null;
        var api = target.Family == "rsa" ? LabKeyStorage.Api(answers) : LabKeyStorage.KspApi;
        var device = name == LabHsm.ProviderName ? KeyDevice.Simulator
            : LabKeyStorage.Choice(answers) == LabKeyStorage.QuasiHardware && target.Family != "pqc" ? KeyDevice.BoundLater
            : LabKeyStorage.IsBuiltInSoftware(name) ? KeyDevice.Software : KeyDevice.Unknown;
        return new(api, name, device);
    }

    public static string? ProviderNameForMachine(LabProject project, string machineKey, string algorithm)
    {
        if (project.Hardened != null || LabCaChoices.HasProviders(DesignAnswers.Latest(project.Answers)))
        {
            foreach (var h in LabHierarchies.All(project))
            {
                if (machineKey == h.RootKey || machineKey == h.IssuingKey)
                    return ProviderFor(project, new(h.Family, machineKey == h.RootKey ? CaTier.Root : CaTier.Issuing), algorithm)?.Name;
            }
        }
        return LabKeyStorage.NameFor(project, algorithm);
    }

    public static CaIdentity? Identity(LabProject project, string module)
    {
        if (Target(project, module) is not { } target || LabCa.KeyAlgorithm(project, module) is not { } algorithm
            || LabCa.Machine(LabInventory.Plan(project), module) is not { } machine)
            return null;
        var instance = CaPreflight.Applies(project) ? project.Hardened?.Design.Overrides.SingleOrDefault(o => o.Target == target)?.MachineInstance : null;
        return new(target, machine.Name.ToUpperInvariant(), instance, algorithm, ProviderFor(project, target, algorithm));
    }

    public static CaConfiguration? Configuration(LabProject project, string module)
    {
        if (!CaPreflight.Applies(project) || project.Hardened is not { } lab || Identity(project, module) is not { } identity)
            return null;
        var local = lab.Design.Overrides.SingleOrDefault(o => o.Target == identity.Target);
        var policy = lab.Design.Policy;
        var installed = LabCa.Installed(project, module);
        return new(identity, PolicyVersion, policy.Profile, policy.Effective(identity.Target.Tier),
            policy.PermitInterim, local?.LastSignature, local?.ProtectionThrough,
            installed?.CertificateId, installed?.PublicKeyId, installed?.InstallationId, LabCeremony.DesignMode(project))
        {
            Term = CaTerm.For(project, identity.Target)
        };
    }

    private static IEnumerable<string> Modules(LabProject project)
    {
        var plan = LabInventory.Plan(project);
        return LabHierarchies.All(project).SelectMany(h => new[] { LabCa.Root + h.Suffix, LabCa.Enterprise + h.Suffix })
            .Prepend(LabCa.EnterpriseRoot).Where(m => LabCa.Machine(plan, m) != null);
    }

    // Preview resolves every inheritance rule without writing answers, records or policy into a legacy lab.
    public static IReadOnlyList<CaIdentity> Preview(LabProject project) =>
        Modules(project).Select(m => Identity(project, m)).OfType<CaIdentity>().ToArray();

    public static IReadOnlyList<string> Apply(LabProject project, JourneyCatalog catalog, HardenedDesign design, DateTimeOffset now)
    {
        ValidateDesign(design);
        var before = Modules(project).ToDictionary(m => m, m => Identity(project, m));
        var terms = before.Keys.ToDictionary(m => m, m => CaTerm.ForModule(project, m));
        var migrating = project.Hardened is null;
        var previous = project.Hardened?.Design;
        var lab = project.Hardened ??= new() { SchemaVersion = Version, Design = design };
        lab.Design = design with { Overrides = design.Overrides.ToArray() };
        project.UpdatedAt = now;
        var changed = before.Where(pair => pair.Value != Identity(project, pair.Key)
            || terms[pair.Key] != CaTerm.ForModule(project, pair.Key)
            || migrating && LabCa.Latest(project, pair.Key) is { Identity: null }).Select(pair => pair.Key);
        var current = Modules(project).ToDictionary(m => m, m => Identity(project, m));
        var preparation = new HashSet<string>();
        if (previous != design) preparation.Add("design-choices");
        foreach (var (module, old) in before)
        {
            var next = current.GetValueOrDefault(module);
            if (old == next) continue;
            preparation.Add("lab-ksp");
            if (old?.Provider?.Setup?.Connector != next?.Provider?.Setup?.Connector)
                preparation.Add("lab-network-ports");
            if (old?.Provider?.Device != next?.Provider?.Device
                || old?.Provider?.Setup?.DirectUsb != next?.Provider?.Setup?.DirectUsb
                || old?.MachineInstance != next?.MachineInstance)
                preparation.UnionWith(["lab-vms", LabVmware.Module]);
        }
        var reopened = JourneyPlanner.Reopen(project, preparation.Where(id => !LabSeals.IsSealed(project, id)),
            "Review the changed Hardened design and machine assignments.", now);
        return reopened.Concat(Refresh(project, catalog, now, changed)).Distinct().ToList();
    }

    public static HardenedSnapshot? Snapshot(LabProject project, DateTimeOffset now)
    {
        if (!CaPreflight.Applies(project) || project.Hardened is not { } lab)
            return null;
        return new(lab.Design with { Overrides = lab.Design.Overrides.ToArray() },
            Modules(project).Select(m => Configuration(project, m)).OfType<CaConfiguration>().ToArray(),
            lab.Reviews.Where(r => IsCurrent(project, r, now)).Select(r => r.Id).ToArray()) { Score = HardenedAssessment.Evaluate(project, now).History };
    }

    public static bool IsCurrent(LabProject project, CaReview review, DateTimeOffset now)
    {
        if (project.Hardened is not { } lab || review.ReviewedAt > now || review.ExpiresAt <= now
            || !lab.Reviews.Contains(review))
            return false;
        foreach (var id in review.EvidenceIds)
        {
            var e = lab.Evidence.SingleOrDefault(item => item.Id == id);
            if (e is null || e.ProjectId != project.Id || e.CollectedAt > review.ReviewedAt
                || lab.Evidence.Any(item => item.Supersedes == id)
                || ModuleFor(project, e.Configuration.Identity.Target) is not { } module
                || e.Configuration != Configuration(project, module))
                return false;
            if (e.KeyFacts != null)
            {
                if (!CaKeyEvidence.Current(project, module, e, now) || !CaKeyEvidence.ValidReview(review, e)
                    || review.Outcome == ControlState.Verified && !CaKeyEvidence.Bound(project, module, e)) return false;
            }
            else if (e.Method == "reviewed-checks.v1" && CaKeyEvidence.Applies(e.Control)) return false;
            else if (e.ObservationHash != null)
            {
                var machine = LabCa.Machine(LabInventory.Plan(project), module);
                if (machine == null || ObservationStore.ExactReadinessFor(project, machine) is not { Synthetic: false } observation
                    || observation.KeyReadiness != null && !KeyReadiness.Matches(project, observation, e.Configuration)
                    || !string.Equals(observation.Sha256, e.ObservationHash, StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            if (e.Control == HardenedControl.Fips && review.ReviewedAt.AddMonths(
                    e.Configuration.Profile == HardenedProfile.HighAssurance ? 6 : 12) <= now)
                return false;
        }
        return review.EvidenceIds.Count > 0;
    }

    // Reopen affected installations when identity, hosting or validity changes.
    // Expired reviews leave the original installation record intact.
    public static IReadOnlyList<string> Refresh(LabProject project, JourneyCatalog catalog, DateTimeOffset now) =>
        Refresh(project, catalog, now, []);

    private static IReadOnlyList<string> Refresh(LabProject project, JourneyCatalog catalog, DateTimeOffset now,
        IEnumerable<string> changedModules)
    {
        if (!CaPreflight.Applies(project) || project.Hardened is not { } lab)
            return [];
        var changed = new HashSet<string>(changedModules, StringComparer.Ordinal);
        var stale = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in JourneyPlanner.RecordedIds(project))
        {
            var record = JourneyPlanner.LatestProgress(project, id);
            if (LabCa.IsCaStep(id))
            {
                if (LabCa.Installed(project, id) == null)
                    changed.Add(id);
                continue;
            }
            if (record?.Hardened is not { } snapshot)
                continue;
            foreach (var reviewId in snapshot.ReviewIds)
            {
                var review = lab.Reviews.Single(r => r.Id == reviewId);
                if (review.DependentSteps.Contains(id) && !IsCurrent(project, review, now))
                    stale.Add(id);
            }
        }
        foreach (var id in changed)
            stale.UnionWith(JourneyPlanner.Dependents(catalog, id));
        stale.UnionWith(changed);
        return JourneyPlanner.Reopen(project, stale.Where(id => !LabSeals.IsSealed(project, id)),
            "The CA identity or evidence used by this step changed. Review the current configuration.", now);
    }

    // Reuse the existing assessment parser, then keep only matched, non-secret local CA facts.
    public static ParseResult<CaEvidence> Assessment(LabProject project, string module, string json,
        DateTimeOffset collectedAt, string artifactRef)
    {
        var parsed = PkiAssessmentProfile.ImportJson(json);
        if (!parsed.IsSuccess)
            return ParseResult<CaEvidence>.Fail(parsed.Errors);
        using var doc = JsonDocument.Parse(json);
        var data = doc.RootElement;
        string? Field(string name) => data.TryGetProperty(name, out var item) && item.ValueKind == JsonValueKind.String
            ? item.GetString() : null;
        if (Configuration(project, module) is not { } config || !SafeRef(artifactRef)
            || !data.TryGetProperty("localCaInspected", out var inspected) || inspected.ValueKind != JsonValueKind.True
            || !data.TryGetProperty("localCaIsRoot", out var root) || root.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
            || root.GetBoolean() != (config.Identity.Target.Tier == CaTier.Root)
            || !string.Equals(Field("collectedFromHost"), config.Identity.Host, StringComparison.OrdinalIgnoreCase)
            || config.CertificateId != null && !string.Equals(Field("localCaThumbprint"), config.CertificateId, StringComparison.OrdinalIgnoreCase)
            || Field("kspProvider") is not { Length: > 0 } provider)
            return ParseResult<CaEvidence>.Fail("Match the local CA host, tier and certificate to the selected installation.");
        var synthetic = data.TryGetProperty("synthetic", out var flag) && flag.ValueKind == JsonValueKind.True;
        return ParseResult<CaEvidence>.Ok(new(CaEvidence.Version, Guid.NewGuid().ToString("N"), project.Id,
            config, HardenedControl.Custody, synthetic ? EvidenceSource.Synthetic : EvidenceSource.Assessment,
            collectedAt, "pki-assessment.v1", artifactRef, ReportedProvider: provider));
    }

    // Opaque references only. Never carry a vendor path, raw log, URL or command line.
    internal static bool SafeRef(string? value) => value is { Length: > 0 and <= 128 }
        && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    private static void Require(bool condition, string field)
    {
        if (!condition)
            throw new JsonException("Invalid Hardened " + field + ".");
    }

    private static void ValidateTarget(CaTarget target) =>
        Require(target != null && LabHierarchies.FamilyOrder.Contains(target.Family) && Enum.IsDefined(target.Tier), "CA target");

    private static void ValidateProvider(CaProvider? provider)
    {
        if (provider?.Setup is { } setup)
            Require(Enum.IsDefined(setup.Recovery) && Enum.IsDefined(setup.Authentication)
                && (setup.Connector == null || !setup.DirectUsb && HardenedDesigner.Endpoint(setup.Connector) != null), "device setup");
        if (provider != null)
            Require(provider.Api is LabKeyStorage.KspApi or LabKeyStorage.CspApi
                && !string.IsNullOrWhiteSpace(provider.Name) && !provider.Name.Any(char.IsControl)
                && provider.Name.IndexOfAny(['"', '$', '`']) < 0 && Enum.IsDefined(provider.Device), "provider");
    }

    private static void ValidateDesign(HardenedDesign design)
    {
        if (design?.Policy is not { } policy || design.Overrides is null)
            throw new JsonException("Missing Hardened design.");
        Require(Enum.IsDefined(policy.Profile) && ValidTier(policy.Root) && ValidTier(policy.Issuing), "profile");
        if (design.Scope is { } scope)
            Require(scope.Workloads != null && scope.Exclusions != null && scope.Clients != null
                && (!scope.Confirmed || !string.IsNullOrWhiteSpace(scope.Clients)), "client scope");
        ValidateProvider(design.Root);
        ValidateProvider(design.Issuing);
        var targets = new HashSet<CaTarget>();
        foreach (var entry in design.Overrides)
        {
            if (entry is null)
                throw new JsonException("Missing CA override.");
            ValidateTarget(entry.Target);
            Require(targets.Add(entry.Target), "duplicate override");
            Require(entry.ValidityYears == null || entry.ValidityYears >= 1 &&
                entry.ValidityYears <= (entry.Target.Tier == CaTier.Root ? 30 : 20), "CA lifetime");
            ValidateProvider(entry.Provider);
            Require(entry.Target.Family == "rsa" || entry.Provider?.Api != LabKeyStorage.CspApi, "non-RSA CSP override");
        }
    }

    private static bool ValidTier(TierPolicy policy) => policy != null && Enum.IsDefined(policy.Custody)
        && policy.MinimumLevel is >= 0 and <= 4 && policy.MinimumStrength >= 112;

    private static void ValidateIdentity(CaIdentity identity)
    {
        if (identity is null || string.IsNullOrWhiteSpace(identity.Host) || string.IsNullOrWhiteSpace(identity.Algorithm))
            throw new JsonException("Missing CA identity.");
        ValidateTarget(identity.Target);
        ValidateProvider(identity.Provider);
    }

    private static void ValidateConfiguration(CaConfiguration item)
    {
        if (item is null || item.PolicyVersion is not (PolicyVersion or "hardened-policy.v1")
            || item.PolicyVersion == PolicyVersion && item.Term == null
            || item.Term is { RootYears: < 1 or > 30 } or { IssuingYears: < 1 or > 20 } || !Enum.IsDefined(item.Profile) || !ValidTier(item.Requirements)
            || string.IsNullOrWhiteSpace(item.CeremonyMode))
            throw new JsonException("Invalid CA configuration.");
        ValidateIdentity(item.Identity);
    }

    public static void Validate(LabProject project)
    {
        if (project.Hardened is not { } lab)
        {
            Require(project.ModuleProgress.All(step => step != null && step.Hardened == null)
                && project.CaInstalls.All(i => i != null && i.Identity == null), "missing design");
            return;
        }
        if (lab.SchemaVersion != Version || lab.Evidence is null || lab.Reviews is null || lab.PriorInstalls is null)
            throw new JsonException("Invalid Hardened lab version or collection.");
        ValidateDesign(lab.Design);
        if (lab.Preflights == null) throw new JsonException("Missing preflight history.");
        var tests = new Dictionary<string, PreflightRecord>();
        static bool Digest(string? hash) => hash == null || hash.Length == 64 && hash.All(char.IsAsciiHexDigit);
        foreach (var record in lab.Preflights)
        {
            if (record?.Review is not { } test || record.Configuration == null || test.Checks == null)
                throw new JsonException("Missing preflight fields.");
            ValidateConfiguration(record.Configuration);
            Require(SafeRef(record.Id) && record.ProjectId == project.Id && record.ReviewedAt != default
                && Digest(record.ReadinessHash) && Digest(record.HostHash) && Enum.IsDefined(test.Method)
                && Enum.IsDefined(test.Status) && test.Level is null or >= 1 and <= 4
                && test.Checks.All(check => Enum.IsDefined(check)) && test.Checks.Distinct().Count() == test.Checks.Count,
                "preflight configuration");
            Require(SafeRef(test.ArtifactRef) && !string.IsNullOrWhiteSpace(test.Reviewer)
                && (test.Witness == null || !string.IsNullOrWhiteSpace(test.Witness)
                    && !string.Equals(test.Reviewer.Trim(), test.Witness.Trim(), StringComparison.OrdinalIgnoreCase)),
                "preflight reference, reviewer or independent witness");
            Require(test.Resolves == null || tests.TryGetValue(test.Resolves, out var old)
                && CaPreflight.SameDevice(old.Configuration.Identity, record.Configuration.Identity)
                && old.ReviewedAt <= record.ReviewedAt,
                "test resolution");
            Require(tests.TryAdd(record.Id, record), "duplicate preflight");
        }
        var installations = new HashSet<string>();
        foreach (var install in project.CaInstalls.Concat(lab.PriorInstalls))
        {
            if (install is null)
                throw new JsonException("Missing CA install.");
            if (install.Identity is { } identity)
            {
                Require(install.PreflightId == null || tests.TryGetValue(install.PreflightId, out var test)
                    && test.Configuration.Identity == identity && test.ReviewedAt <= install.InstalledAt, "installation preflight");
                ValidateIdentity(identity);
                Require(SafeRef(install.InstallationId) && installations.Add(install.InstallationId!) && identity.Algorithm == install.KeyAlgorithm
                    && string.Equals(identity.Host, install.Name, StringComparison.OrdinalIgnoreCase), "installation identity");
            }
        }
        var evidence = new Dictionary<string, CaEvidence>(StringComparer.Ordinal);
        var superseded = new HashSet<string>();
        foreach (var e in lab.Evidence)
        {
            if (e is null || e.SchemaVersion != CaEvidence.Version || e.ProjectId != project.Id || !SafeRef(e.Id)
                || !SafeRef(e.ArtifactRef) || !Enum.IsDefined(e.Control) || !Enum.IsDefined(e.Source)
                || string.IsNullOrWhiteSpace(e.Method) || e.CollectedAt == default)
                throw new JsonException("Invalid CA evidence or artifact reference.");
            ValidateConfiguration(e.Configuration);
            Require(CaKeyEvidence.Valid(e), "CA key correlation");
            if (e.Validity is { } dates)
                Require(e.Control == HardenedControl.Strength && dates.NotBefore != default && dates.NotAfter > dates.NotBefore,
                    "certificate validity");
            if (e.Findings != null || e.ClientTest != null || e.Method == "reviewed-checks.v1")
                Require(e.Method == "reviewed-checks.v1" && e.Source == EvidenceSource.Document
                    && e.Findings is { Length: > 0 and <= 16 } && e.Findings.All(c => c is 'Y' or 'N')
                    && e.Workload is { Length: 64 } && e.Workload.All(char.IsAsciiHexDigit)
                    && e.ClientTest is null or { Length: <= 64 }
                    && (e.Control != HardenedControl.Compatibility || !string.IsNullOrWhiteSpace(e.ClientTest)), "document findings");
            Require(e.Configuration.InstallationId == null || installations.Contains(e.Configuration.InstallationId),
                "evidence installation reference");
            if (e.Source == EvidenceSource.Observation)
                Require(e.ObservationHash is { Length: 64 } hash && hash.All(char.IsAsciiHexDigit), "observation digest");
            if (e.Supersedes is { } old)
                Require(evidence.TryGetValue(old, out var prior) && prior.Control == e.Control
                    && prior.Configuration.Identity.Target == e.Configuration.Identity.Target
                    && prior.Workload == e.Workload && superseded.Add(old), "supersession");
            Require(evidence.TryAdd(e.Id, e), "duplicate evidence");
        }
        var reviews = new HashSet<string>();
        foreach (var r in lab.Reviews)
        {
            if (r is null || !SafeRef(r.Id) || !reviews.Add(r.Id) || r.EvidenceIds is not { Count: > 0 }
                || r.DependentSteps is null || r.EvidenceIds.Any(id => id is null || !evidence.ContainsKey(id))
                || string.IsNullOrWhiteSpace(r.Reviewer) || r.ReviewedAt == default || !Enum.IsDefined(r.Outcome)
                || r.ExpiresAt <= r.ReviewedAt || r.ExpiresAt is null && string.IsNullOrWhiteSpace(r.RecheckTrigger))
                throw new JsonException("Invalid CA review or evidence reference.");
            var items = r.EvidenceIds.Select(id => evidence[id]).ToArray();
            Require(items.All(e => e.Configuration == items[0].Configuration && e.Control == items[0].Control
                && e.Workload == items[0].Workload && e.CollectedAt <= r.ReviewedAt), "review scope");
            Require(items.All(e => CaKeyEvidence.ValidReview(r, e)), "CA key proof");
            if (r.Outcome == ControlState.Verified)
                Require(items.Any(e => e.Source is not (EvidenceSource.Operator or EvidenceSource.Synthetic))
                    && items.All(e => e.Source != EvidenceSource.Synthetic), "verification source");
            if (r.Outcome == ControlState.AcceptedException)
            {
                Require(!string.IsNullOrWhiteSpace(r.Reason), "exception reason");
                Require(items[0].Configuration.CeremonyMode == LabCeremony.ModeSingleOperator || r.Witness != null,
                    "missing independent witness");
                Require(items[0].Configuration.Profile != HardenedProfile.HighAssurance
                    && (items[0].Control == HardenedControl.Authorization
                        || items[0].Control == HardenedControl.Recovery && !items[0].Configuration.Requirements.RequireRestore),
                    "exception outside policy");
            }
            if (r.CeremonyId != null)
                Require(project.Ceremonies.Any(c => c.Id == r.CeremonyId), "ceremony reference");
            if (r.Witness != null)
                Require(!string.IsNullOrWhiteSpace(r.Witness)
                    && !string.Equals(r.Reviewer.Trim(), r.Witness.Trim(), StringComparison.OrdinalIgnoreCase), "independent witness");
        }
        foreach (var step in project.ModuleProgress)
        {
            if (step is null)
                throw new JsonException("Missing step record.");
            if (step.Hardened is not { } snapshot)
                continue;
            ValidateDesign(snapshot.Design);
            if (snapshot.Score is { } score)
                Require(score.Version != null && SafeRef(score.Version.Replace(".", "-")) && score.At != default && score.Digest is { Length: 64 }
                    && score.Digest.All(char.IsAsciiHexDigit) && Enum.IsDefined(score.Outcome)
                    && score.Verified >= 0 && score.Verified <= score.Applicable
                    && score.Rebuilds >= 0 && score.Plaintext >= 0, "recorded score");
            if (snapshot.Targets == null || snapshot.ReviewIds == null || !snapshot.ReviewIds.All(reviews.Contains))
                throw new JsonException("Invalid Hardened step snapshot.");
            foreach (var item in snapshot.Targets)
                ValidateConfiguration(item);
        }
    }
}
