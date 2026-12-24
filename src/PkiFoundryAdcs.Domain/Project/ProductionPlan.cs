using System.Globalization;
using System.Text.Json.Serialization;

namespace PkiFoundryAdcs.Domain;

/// <summary>One decision about the PKI a person intends to build. No value means it is not decided yet.</summary>
public sealed class IntendedDecision
{
    public required string Id { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Value { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Reason { get; set; }
}

/// <summary>
/// The production design a person intends to build, kept beside the lab that rehearses it (ADR 037). It can hold real
/// production names, so reports and exports of the lab never include it.
/// </summary>
public sealed class ProductionPlan
{
    public const string FromLab = "lab";
    public const string FromAssess = "assess";

    public DateTimeOffset StartedAt { get; set; }

    /// <summary>"lab" or "assess".</summary>
    public string Source { get; set; } = FromLab;

    public List<IntendedDecision> Decisions { get; set; } = [];
}

/// <summary>Whether the lab did what a decision says. There is no fourth state, and no overall mark.</summary>
public enum Rehearsal
{
    NotRehearsed,
    Differently,
    AsIntended
}

public enum DecisionKind
{
    Choice,
    Text,
    Number,
    Url
}

/// <summary>A decision the plan asks for.</summary>
/// <param name="Hint">What to know when answering it.</param>
public sealed record PlanQuestion(string Id, string Group, string Title, DecisionKind Kind, string Hint, IReadOnlyList<(string Value, string Label)> Options)
{
    public string Label(string? value) => value is null ? "Not decided"
        : Options.FirstOrDefault(option => option.Value == value).Label ?? (value == ProductionPlans.None ? "None" : value);
}

/// <summary>A decision beside what the lab did about it.</summary>
/// <param name="Lab">What the lab used, or null when it has nothing to compare.</param>
public sealed record PlanResult(PlanQuestion Question, string? Value, string? Reason, Rehearsal State, string? Lab, string Detail)
{
    public bool Decided => Value is not null;
}

/// <summary>The intended production design: its questions, its answers, and how the lab compares with each.</summary>
public static class ProductionPlans
{
    public const string None = "none";
    public const string Shape = "hierarchy";
    public const string Chains = "chains";
    public const string Os = "os";
    public const string Http = "http-url";
    public const string Ocsp = "ocsp-url";
    public const string Witness = "ceremony";
    public const string Recovery = "recovery";

    public const string GroupDesign = "Hierarchy";
    public const string GroupPublishing = "Publication";
    public const string GroupCeremony = "Ceremony and roles";
    public const string GroupOperations = "Operations and hardening";

    public const string OneTier = "one-tier";
    public const string TwoTier = "two-tier";
    public const string ThreeTier = "three-tier";
    public const string TwoTierStandalone = "two-tier-standalone";
    private const string RootOnly = "root-only";

    public const string Root = "root";
    public const string Policy = "policy";
    public const string Issuing = "issuing";

    /// <summary>The root CRL lifetime the lab's root script sets.</summary>
    private const string LabCrlWeeks = "26";

    public const int MaxValue = 200;
    public const int MaxReason = 1000;

    public const string Confidential =
        "This can hold real production names. Foundry keeps it in this lab's file and folder and sends it nowhere. Lab reports and exports leave it out. Protect the file and the pack as you protect your PKI documents.";

    public const string NotApproval =
        "This is preparation, not an approval to deploy. It holds no deployment scripts, and Foundry checked nothing in production.";

    private static readonly IReadOnlyList<(string, string)> YesNo = [("yes", "Yes"), ("no", "No")];

    private static readonly IReadOnlyList<(string Value, string Label)> Keys =
        new[] { "RSA-2048", "RSA-3072", "RSA-4096", "ECDSA-P256", "ECDSA-P384", "ECDSA-P521", "ML-DSA-44", "ML-DSA-65", "ML-DSA-87" }.Select(key => (key, key)).ToList();

    private static readonly IReadOnlyList<(string Value, string Label)> Storage =
    [
        (nameof(KeyDevice.Software), "Software"),
        (nameof(KeyDevice.VirtualTpm), "Virtual TPM"),
        (nameof(KeyDevice.PhysicalTpm), "Physical TPM"),
        (nameof(KeyDevice.BoundLater), "Created in software, then moved to hardware"),
        (nameof(KeyDevice.PhysicalHsm), "HSM or hardware token"),
        (nameof(KeyDevice.CloudHsm), "Cloud HSM")
    ];

    private static readonly (string Role, string Title)[] Roles =
    [
        (LabCeremony.RoleOperator, "Operator"),
        (LabCeremony.RoleWitness, "Witness"),
        (LabCeremony.RoleAuditor, "Auditor"),
        (LabCeremony.RoleSecurityOfficer, "Security officer"),
        (LabCeremony.RoleCustodian, "Custodians")
    ];

    public static string RoleId(string role) => "role-" + role;

    public static string CaId(string tier, int chain, string field) => tier + "-" + chain.ToString(CultureInfo.InvariantCulture) + "-" + field;

    /// <summary>"root CA", or "root CA 2" when the design has more than one hierarchy.</summary>
    public static string CaTitle(string tier, int chain, int chains) =>
        (tier == Root ? "Root CA" : tier == Policy ? "Policy CA" : "Issuing CA") + (chains > 1 ? " " + chain.ToString(CultureInfo.InvariantCulture) : "");

    public static string? Value(ProductionPlan plan, string id) => plan.Decisions.LastOrDefault(item => item.Id == id)?.Value;

    public static int ChainCount(ProductionPlan plan) => int.TryParse(Value(plan, Chains), out var count) ? Math.Clamp(count, 1, 3) : 1;

    public static IReadOnlyList<string> Tiers(ProductionPlan plan) => Value(plan, Shape) switch
    {
        OneTier => [Root],
        ThreeTier => [Root, Policy, Issuing],
        _ => [Root, Issuing]
    };

    /// <summary>The operating capabilities a production design decides on. OCSP and recovery have questions of their own.</summary>
    private static IEnumerable<LabCapability> Operating() =>
        LabDesigner.Capabilities.Where(item => LabStops.OfCapability(item.Id) is LabStop.Operations or LabStop.Hardening
            && item.Id is not (LabDesigner.Ocsp or LabDesigner.Backup));

    /// <summary>Everything the plan asks, for the hierarchy it describes.</summary>
    public static IReadOnlyList<PlanQuestion> Questions(ProductionPlan plan)
    {
        var result = new List<PlanQuestion>
        {
            new(Shape, GroupDesign, "Hierarchy", DecisionKind.Choice, "Foundry has no scripts for a policy CA or a standalone issuing CA, so those can't be rehearsed.",
            [
                (OneTier, "One online root CA"),
                (TwoTier, "Offline root and enterprise issuing CA"),
                (ThreeTier, "Offline root, policy CA and enterprise issuing CA"),
                (TwoTierStandalone, "Offline root and standalone issuing CA")
            ]),
            new(Chains, GroupDesign, "Number of hierarchies", DecisionKind.Choice, "More than one lets old and new key algorithms run side by side.", [("1", "One"), ("2", "Two"), ("3", "Three")]),
            new(Os, GroupDesign, "Windows Server for the CAs", DecisionKind.Choice, "ML-DSA needs Windows Server 2025 with its update.", [("2022", "Windows Server 2022"), ("2025", "Windows Server 2025")])
        };
        var chains = ChainCount(plan);
        for (var chain = 1; chain <= chains; chain++)
        {
            foreach (var tier in Tiers(plan))
            {
                var title = CaTitle(tier, chain, chains);
                result.Add(new(CaId(tier, chain, "name"), title, "Name", DecisionKind.Text, "The CA's common name. It can't change later. Use a different name from the lab's.", []));
                result.Add(new(CaId(tier, chain, "key"), title, "Key", DecisionKind.Choice, "", Keys));
                result.Add(new(CaId(tier, chain, "years"), title, "Validity in years", DecisionKind.Number, "A CA can't outlive the one above it.", []));
                result.Add(new(CaId(tier, chain, "storage"), title, "Key protection", DecisionKind.Choice, "Where the private key is kept.", Storage));
                if (tier == Root && Value(plan, Shape) != OneTier)
                    result.Add(new(CaId(tier, chain, "crl"), title, "CRL lifetime in weeks", DecisionKind.Number, "Someone has to bring the root online to sign the next one before this runs out.", []));
            }
        }

        result.Add(new(Http, GroupPublishing, "CRL and CA certificate address", DecisionKind.Url, "An http:// address that every client can reach, inside and outside the domain.", []));
        result.Add(new(Ocsp, GroupPublishing, "OCSP address", DecisionKind.Url, "Write none if you will not run an Online Responder.", []));
        result.Add(new(Witness, GroupCeremony, "Root key ceremony", DecisionKind.Choice, "", [("witnessed", "Witnessed by a second person"), ("one", "One person, not witnessed"), (None, "No ceremony")]));
        foreach (var (role, title) in Value(plan, Witness) == None ? [] : Roles)
            result.Add(new(RoleId(role), GroupCeremony, title, DecisionKind.Text, "One or more names, separated by commas. Write none if you don't need this role.", []));
        result.Add(new(Recovery, GroupOperations, "If a CA is lost", DecisionKind.Choice, "", [("restore", "Restore it and its key from backup"), ("rebuild", "Build a new CA. The key can't be restored")]));
        foreach (var capability in Operating())
            result.Add(new("use-" + capability.Id, GroupOperations, capability.Title, DecisionKind.Choice, capability.Adds, YesNo));
        return result;
    }

    /// <summary>Starts the plan as a copy of the lab, so only what differs has to be typed.</summary>
    public static ProductionPlan CopyLab(JourneyCatalog catalog, LabProject project, DateTimeOffset now)
    {
        var plan = new ProductionPlan { StartedAt = now, Source = ProductionPlan.FromLab };
        var lab = new Lab(catalog, project);
        // A ceremony rehearsal builds only the root. The real design has an issuing CA under it.
        Put(Shape, lab.Shape == RootOnly ? TwoTier : lab.Shape);
        Put(Chains, Math.Max(1, lab.Chains.Count).ToString(CultureInfo.InvariantCulture));
        foreach (var question in Questions(plan).Where(question => question.Id is not (Shape or Chains)))
        {
            var value = lab.Find(plan, question.Id).Value;
            // The lab's names and addresses are the lab's. Production needs its own.
            if (question.Id.EndsWith("-name", StringComparison.Ordinal) || question.Kind == DecisionKind.Url && value != None)
                continue;
            Put(question.Id, value switch
            {
                nameof(KeyDevice.Simulator) => nameof(KeyDevice.PhysicalHsm),
                // A dry run is practice for a witnessed ceremony, not a decision to do without one.
                "one" when question.Id == Witness => "witnessed",
                // A lab without a ceremony says nothing about whether production needs one.
                None when question.Id == Witness => LabSeals.IsOn(project) ? "witnessed" : null,
                null => null,
                _ => question.Id.StartsWith("role-", StringComparison.Ordinal) && project.AllowSoloRatificationDrill ? null
                    : Problem(question, value) is null ? value : null
            });
        }

        return plan;

        void Put(string id, string? value) => plan.Decisions.Add(new() { Id = id, Value = value });
    }

    /// <summary>
    /// Starts the plan from an assessment of a PKI that already runs. What the assessment is unsure about stays undecided.
    /// </summary>
    public static ProductionPlan CopyAssessment(PkiAssessmentProfile found, DateTimeOffset now)
    {
        var plan = new ProductionPlan { StartedAt = now, Source = ProductionPlan.FromAssess };
        // The questionnaire starts with an answer for some fields. One that nobody changed or observed is not a finding.
        var blank = new PkiAssessmentProfile();
        bool Known(string field, object value, object start) => found.IsObserved(field) || !value.Equals(start);
        Put(Shape, !Known(nameof(found.Hierarchy), found.Hierarchy, blank.Hierarchy) ? null : found.Hierarchy switch
        {
            "ad-1" or "standalone-1" => OneTier,
            "ad-3" => ThreeTier,
            "standalone-2" => TwoTierStandalone,
            _ => TwoTier
        });
        Put(Chains, found.ParallelMlDsa switch { AssessAnswer.Yes => "2", AssessAnswer.No => "1", _ => null });
        var active = found.AdTrustEntries.Where(entry => entry is { IsExpired: false, LifecycleStatus: CaLifecycleStatus.ActiveProduction }).ToList();
        var root = active.FirstOrDefault(entry => entry.IsSelfSigned);
        var issuing = active.FirstOrDefault(entry => !entry.IsSelfSigned);
        foreach (var tier in Tiers(plan))
        {
            var entry = tier == Root ? root : tier == Issuing ? issuing : null;
            Put(CaId(tier, 1, "name"), entry?.CaName);
            Put(CaId(tier, 1, "key"), entry is { Algorithm: var algorithm } && Keys.Any(key => key.Value == algorithm) ? algorithm : tier == Policy || !Known(nameof(found.KeyAlgorithm), found.KeyAlgorithm, blank.KeyAlgorithm) ? null : found.KeyAlgorithm);
            Put(CaId(tier, 1, "years"), tier == Policy ? null : Years(entry?.ValidityYears is > 0 and var years ? years : tier == Root ? Known(nameof(found.RootValidityYears), found.RootValidityYears, blank.RootValidityYears) ? found.RootValidityYears : 0
                : Known(nameof(found.IssuingValidityYears), found.IssuingValidityYears, blank.IssuingValidityYears) ? found.IssuingValidityYears : 0));
            var mode = entry?.KspMode is { Length: > 0 } own ? own : tier == Root ? found.OfflineRootKeyMode : tier == Issuing ? found.KspMode : "";
            // "native" can be a TPM, a smart card or a token, so the person says which.
            Put(CaId(tier, 1, "storage"), mode switch
            {
                "software" => nameof(KeyDevice.Software),
                "quasi-hardware" => nameof(KeyDevice.BoundLater),
                "custom" => nameof(KeyDevice.PhysicalHsm),
                _ => null
            });
        }

        Put(Http, found.HttpCdpUrl);
        Put(Ocsp, found.Ocsp == AssessAnswer.No ? None : null);
        Put(Witness, found.KeyCeremony switch
        {
            AssessAnswer.No => None,
            AssessAnswer.Yes => found.CeremonyMode == LabCeremony.ModeSingleOperator ? "one" : "witnessed",
            _ => null
        });
        Put(Recovery, found.PracticedBackupDrill == AssessAnswer.Yes ? "restore" : null);
        Put("use-" + LabDesigner.AutoBackup, Said(found.AutomatedDbBackup));
        Put("use-" + LabDesigner.CrlAutomation, Said(found.CrlAutomation));
        Put("use-" + LabDesigner.PkiAlerts, Said(found.PkiAlerting));
        Put("use-" + LabDesigner.Tier0Hardening, Said(found.Tier0Hardening));
        Put("use-" + LabDesigner.Tier0Jump, Said(found.JumpServer));
        Put("use-" + LabDesigner.Roles, Said(found.RoleSeparation));
        Put("use-" + LabDesigner.Baseline, Said(found.SecurityBaseline));

        // Only what the plan would accept if it were typed.
        var questions = Questions(plan).ToDictionary(question => question.Id, StringComparer.Ordinal);
        plan.Decisions.RemoveAll(item => item.Value is null || !questions.TryGetValue(item.Id, out var question) || Problem(question, item.Value) is not null);
        return plan;

        static string? Years(int years) => years > 0 ? years.ToString(CultureInfo.InvariantCulture) : null;
        static string? Said(AssessAnswer answer) => answer switch { AssessAnswer.Yes => "yes", AssessAnswer.No => "no", _ => null };
        void Put(string id, string? value) => plan.Decisions.Add(new() { Id = id, Value = string.IsNullOrWhiteSpace(value) ? null : value.Trim() });
    }

    /// <summary>Changes one decision. Returns what is wrong, or null. A blank value makes it undecided again.</summary>
    public static string? Set(ProductionPlan plan, string id, string? value, string? reason)
    {
        var question = Questions(plan).FirstOrDefault(item => item.Id == id);
        if (question is null)
            return "The plan does not ask this.";
        value = Clean(value);
        reason = Clean(reason);
        if (value is not null && question.Kind != DecisionKind.Choice && value.Equals(None, StringComparison.OrdinalIgnoreCase))
            value = None;
        if (value is not null && Problem(question, value) is { } problem)
            return problem;
        if (reason?.Length > MaxReason)
            return "A reason can be " + MaxReason.ToString("N0", CultureInfo.InvariantCulture) + " characters.";
        if (reason is not null && LabCeremony.LooksLikeSecretMaterial(reason))
            return "The reason looks like it contains a password or a private key. Take it out.";
        plan.Decisions.RemoveAll(item => item.Id == id);
        plan.Decisions.Add(new() { Id = id, Value = value, Reason = reason });
        return null;

        static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    /// <summary>Why a value can't answer a question, or null.</summary>
    public static string? Problem(PlanQuestion question, string value)
    {
        if (value.Length > MaxValue)
            return question.Title + " can be " + MaxValue + " characters.";
        if (value.Any(char.IsControl))
            return question.Title + " has to be on one line.";
        if (LabCeremony.LooksLikeSecretMaterial(value))
            return question.Title + " looks like it contains a password or a private key. Take it out.";
        switch (question.Kind)
        {
            case DecisionKind.Choice:
                return question.Options.Any(option => option.Value == value) ? null : "Choose one of the listed answers.";
            case DecisionKind.Number:
                var most = question.Id.EndsWith("-crl", StringComparison.Ordinal) ? 104 : 30;
                return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= 1 && number <= most
                    ? null : "Enter a whole number from 1 to " + most + ".";
            case DecisionKind.Url:
                if (question.Id == Ocsp && value == None)
                    return null;
                return Uri.TryCreate(value, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttp && url.UserInfo.Length == 0
                    ? null : "Enter an address that starts with http://. Clients check revocation before they can trust HTTPS.";
            default:
                return null;
        }
    }

    /// <summary>
    /// Every decision with its state. A step stated as in place was not rehearsed, and neither was one that is planned
    /// or has been reopened: only a recorded step counts.
    /// </summary>
    public static IReadOnlyList<PlanResult> Compare(JourneyCatalog catalog, LabProject project, ProductionPlan plan)
    {
        var lab = new Lab(catalog, project);
        return Questions(plan).Select(question =>
        {
            var answer = plan.Decisions.LastOrDefault(item => item.Id == question.Id);
            var (used, done, waiting) = lab.Find(plan, question.Id);
            var label = used is null ? null : used == RootOnly ? "Only an offline root"
                : used == nameof(KeyDevice.Simulator) ? "HSM simulator" : question.Label(used);
            var (state, detail) = answer?.Value is not { } value ? (Rehearsal.NotRehearsed, "Not decided yet.")
                : !done ? (Rehearsal.NotRehearsed, waiting)
                : Same(question, value, used) ? (Rehearsal.AsIntended, value is None or "no" ? "The lab left it out too." : "The lab did this.")
                : (Rehearsal.Differently, "The lab used: " + label + ".");
            return new PlanResult(question, answer?.Value, answer?.Reason, state, label, detail);
        }).ToList();
    }

    private static bool Same(PlanQuestion question, string value, string? used)
    {
        if (used is null)
            return false;
        if (!question.Id.StartsWith("role-", StringComparison.Ordinal))
            return string.Equals(value.TrimEnd('/'), used.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
        return Names(value).SetEquals(Names(used));

        static HashSet<string> Names(string text) =>
            text.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Decisions that don't fit each other. They are open items, and block nothing.</summary>
    public static IReadOnlyList<string> Conflicts(ProductionPlan plan)
    {
        var result = new List<string>();
        var chains = ChainCount(plan);
        for (var chain = 1; chain <= chains; chain++)
        {
            string? above = null;
            var yearsAbove = 0;
            foreach (var tier in Tiers(plan))
            {
                var title = CaTitle(tier, chain, chains);
                if (int.TryParse(Value(plan, CaId(tier, chain, "years")), out var years))
                {
                    if (above is not null && years >= yearsAbove)
                        result.Add(title + " is valid for " + years + " years, and " + above + " for " + yearsAbove + ". Windows shortens it to end with the CA above it.");
                    (above, yearsAbove) = (title, years);
                }

                var key = Value(plan, CaId(tier, chain, "key"));
                if (key?.StartsWith("ML-DSA", StringComparison.Ordinal) != true)
                    continue;
                if (Value(plan, Os) == "2022")
                    result.Add(title + " uses " + key + ", which Windows Server 2022 does not support.");
                if (Value(plan, CaId(tier, chain, "storage")) is nameof(KeyDevice.VirtualTpm) or nameof(KeyDevice.PhysicalTpm))
                    result.Add(title + " uses " + key + ", which the Windows TPM provider does not support.");
            }
        }

        if (Value(plan, Witness) == "witnessed" && Value(plan, RoleId(LabCeremony.RoleWitness)) == None)
            result.Add("The ceremony is witnessed, but no witness is planned.");
        return result;
    }

    /// <summary>What the lab planned and did for each decision.</summary>
    private sealed class Lab
    {
        private readonly LabProject project;
        private readonly IReadOnlySet<string> recorded;
        private readonly IReadOnlyList<PlannedModule> journey;
        private readonly IReadOnlyList<CaIdentity> cas;
        private readonly IReadOnlyDictionary<string, string> answers;
        private readonly bool rootOnly;

        public Lab(JourneyCatalog catalog, LabProject project)
        {
            this.project = project;
            recorded = JourneyPlanner.RecordedIds(project);
            journey = JourneyPlanner.Plan(catalog, project);
            answers = DesignAnswers.Latest(project.Answers);
            cas = HardenedLab.Preview(project);
            Chains = LabHierarchies.All(answers);
            rootOnly = LabRootCeremony.IsOn(answers);
            Shape = rootOnly ? RootOnly
                : JourneyPlanner.EffectiveHierarchy(answers.GetValueOrDefault(DesignAnswers.QuestionHierarchy), answers.GetValueOrDefault(JourneyPlanner.QuestionForest)) switch
                {
                    "ad-1" or "standalone-1" => OneTier,
                    "ad-3" => ThreeTier,
                    "standalone-2" => TwoTierStandalone,
                    _ => TwoTier
                };
        }

        public IReadOnlyList<LabHierarchy> Chains { get; }

        public string Shape { get; }

        /// <summary>The lab's value, whether a recorded step stands behind it, and what to say when none does.</summary>
        public (string? Value, bool Done, string Waiting) Find(ProductionPlan plan, string id)
        {
            var first = Chains.Count == 0 ? null : Module(Chains[0], CaTier.Root);
            var chainSteps = Chains.SelectMany(chain => new[] { Module(chain, CaTier.Root), Module(chain, CaTier.Issuing) }).OfType<string>().Distinct().ToArray();
            switch (id)
            {
                case ProductionPlans.Shape:
                    return After(Shape, chainSteps);
                case ProductionPlans.Chains:
                    return After(Chains.Count.ToString(CultureInfo.InvariantCulture), chainSteps);
                case Os:
                    return After(answers.GetValueOrDefault(DesignAnswers.QuestionOsVersion), first);
                case Http:
                    return Planned(LabCa.Publishing) ? After(LabUrls.Http(project), LabCa.Publishing) : Absent;
                case ProductionPlans.Ocsp:
                    return Planned("lab-online-responder") ? After(LabUrls.Ocsp(project), "lab-online-responder")
                        : rootOnly ? Absent : After(None, chainSteps);
                case Witness:
                    return After(Ceremony(first), first);
                case Recovery:
                    if (!Planned("lab-ca-backup"))
                        return Absent;
                    var drill = project.Ceremonies.LastOrDefault(item => item.ModuleId == "lab-ca-backup" && item.Recovery?.ExerciseStatus is not null)?.Recovery?.ExerciseStatus;
                    return drill == LabCeremony.ExerciseFailed ? ("restore", false, "The last restore drill in the lab failed.") : After("restore", "lab-ca-backup");
            }

            if (id.StartsWith("role-", StringComparison.Ordinal))
            {
                if (!LabSeals.IsOn(project))
                    return (null, false, "The lab has no ceremony.");
                var names = string.Join(", ", project.Participants.Where(person => person.Role == id["role-".Length..]).Select(person => person.Name));
                return After(names.Length == 0 ? project.Participants.Count == 0 ? null : None : names, LabSeals.Charter, first ?? LabSeals.Charter);
            }

            if (id.StartsWith("use-", StringComparison.Ordinal))
            {
                var capability = id["use-".Length..];
                var steps = journey.Where(step => step.Module.Capability == capability || capability == LabDesigner.Tier0 && step.Module.Id == "lab-ad-baseline").Select(step => step.Module.Id).ToArray();
                if (LabDesigner.Has(capability, answers))
                    return steps.Length == 0 ? ("yes", false, "Foundry has no step that rehearses this.") : After("yes", steps);
                return rootOnly ? Absent : After("no", chainSteps);
            }

            var parts = id.Split('-');
            var chain = Chain(plan, parts[0], int.Parse(parts[1], CultureInfo.InvariantCulture));
            var tier = parts[0] == Root ? CaTier.Root : CaTier.Issuing;
            if (parts[0] == Policy)
                return (null, false, "Foundry has no scripts for a policy CA.");
            if (chain is null || Module(chain, tier) is not { } module || cas.FirstOrDefault(ca => ca.Target == new CaTarget(chain.Family, tier)) is not { } identity)
                return Absent;
            return After(parts[2] switch
            {
                "name" => LabCa.CaName(project, module),
                "key" => identity.Algorithm,
                "years" => CaTerm.For(project, identity.Target).Years(tier).ToString(CultureInfo.InvariantCulture),
                "storage" => identity.Provider?.Device is { } device and not KeyDevice.Unknown ? device.ToString() : null,
                _ => LabCrlWeeks
            }, module);
        }

        private static (string?, bool, string) Absent => (null, false, "The lab does not include it.");

        private bool Planned(string module) => journey.Any(step => step.Module.Id == module);

        private (string?, bool, string) After(string? value, params string?[] steps)
        {
            var open = steps.OfType<string>().FirstOrDefault(step => !recorded.Contains(step));
            if (value is null || steps.All(step => step is null))
                return (value, false, "The lab does not say.");
            return open is null ? (value, true, "")
                : (value, false, "Planned in the lab, but \"" + (journey.FirstOrDefault(step => step.Module.Id == open)?.Module.Title ?? open) + "\" is not recorded.");
        }

        private string? Module(LabHierarchy chain, CaTier tier) =>
            tier == CaTier.Issuing && !LabHierarchies.IsTwoTier(answers) ? null : HardenedLab.ModuleFor(project, new(chain.Family, tier));

        private string? Ceremony(string? root)
        {
            if (root is null)
                return null;
            return !LabSeals.IsOn(project) ? None
                : recorded.Contains(root) && !LabSeals.IsSealed(project, root) ? None
                : project.AllowSoloRatificationDrill ? "one" : "witnessed";
        }

        /// <summary>The lab hierarchy to compare: the one with the same key family, else the one in the same place.</summary>
        private LabHierarchy? Chain(ProductionPlan plan, string tier, int number)
        {
            var key = ProductionPlans.Value(plan, CaId(tier, number, "key"));
            var family = key is null ? null : key.StartsWith("ML-DSA", StringComparison.Ordinal) ? "pqc" : key.StartsWith("ECDSA", StringComparison.Ordinal) ? "ecc" : "rsa";
            return Chains.FirstOrDefault(chain => chain.Family == family) ?? Chains.FirstOrDefault(chain => chain.Number == number);
        }
    }
}
