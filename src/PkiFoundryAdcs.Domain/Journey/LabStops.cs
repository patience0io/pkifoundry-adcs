namespace PkiFoundryAdcs.Domain;

/// <summary>The parts a build is divided into. Each is useful alone, so a person can stop after any of them (ADR 036).</summary>
public enum LabStop
{
    Foundation = 1,
    Chain = 2,
    Operations = 3,
    Hardening = 4,
    UseCases = 5
}

/// <summary>One part of a lab: its steps in the order they are walked, and how many are done.</summary>
public sealed record LabPart(LabStop Stop, string Title, string Gives, IReadOnlyList<PlannedModule> Steps)
{
    public int Recorded => Steps.Count(step => step.Availability == ModuleAvailability.Recorded);

    public int InPlace => Steps.Count(step => step.Availability == ModuleAvailability.InPlace);

    /// <summary>Every step is recorded, or stated as in place.</summary>
    public bool Reached => Steps.Count > 0 && Recorded + InPlace == Steps.Count;
}

/// <summary>
/// Stopping points. The planner decides the steps; this only groups them, so a count shown for a part is always a
/// count of planned steps.
/// </summary>
public static class LabStops
{
    private static readonly Dictionary<string, LabStop> Later = new(StringComparer.Ordinal)
    {
        ["lab-online-responder"] = LabStop.Operations,
        ["lab-online-responder-pqc"] = LabStop.Operations,
        ["lab-crl-automation"] = LabStop.Operations,
        ["lab-auto-backup"] = LabStop.Operations,
        ["lab-pki-alerts"] = LabStop.Operations,
        ["lab-ca-backup"] = LabStop.Operations,
        ["lab-disaster-resiliency"] = LabStop.Operations,
        ["lab-ad-baseline"] = LabStop.Hardening,
        ["lab-tier0-hardening"] = LabStop.Hardening,
        ["lab-security-baseline"] = LabStop.Hardening,
        ["lab-adcs-roles"] = LabStop.Hardening,
        ["lab-hw-key-protection"] = LabStop.Hardening,
        ["lab-network-ports"] = LabStop.Hardening,
        ["lab-ndes"] = LabStop.UseCases,
        ["lab-cep-ces"] = LabStop.UseCases,
        ["lab-kdc-check"] = LabStop.UseCases,
        ["lab-virtual-smart-card"] = LabStop.UseCases,
        ["lab-server-tls"] = LabStop.UseCases,
        ["lab-key-archival"] = LabStop.UseCases,
        ["lab-nps"] = LabStop.UseCases,
        ["lab-pqc-test"] = LabStop.UseCases,
        [LabHsm.PqcModule] = LabStop.UseCases
    };

    private static readonly HashSet<string> ChainSteps = new(StringComparer.Ordinal)
    {
        LabRootCeremony.SignStep, LabRootCeremony.CrlStep, "lab-policy-ca", "lab-standalone-issuing", "lab-certificate-templates"
    };

    /// <summary>The part an optional capability belongs to. One that adds no step of its own is here too.</summary>
    private static readonly Dictionary<string, LabStop> CapabilityStops = new(StringComparer.Ordinal)
    {
        [LabDesigner.Ocsp] = LabStop.Operations,
        [LabDesigner.Backup] = LabStop.Operations,
        [LabDesigner.AutoBackup] = LabStop.Operations,
        [LabDesigner.CrlAutomation] = LabStop.Operations,
        [LabDesigner.PkiAlerts] = LabStop.Operations,
        [LabDesigner.DisasterResiliency] = LabStop.Operations,
        [LabDesigner.Tier0] = LabStop.Hardening,
        [LabDesigner.Tier0Hardening] = LabStop.Hardening,
        [LabDesigner.Tier0Jump] = LabStop.Hardening,
        [LabDesigner.Roles] = LabStop.Hardening,
        [LabDesigner.Baseline] = LabStop.Hardening,
        [LabDesigner.Ndes] = LabStop.UseCases,
        [LabDesigner.Cep] = LabStop.UseCases,
        [LabDesigner.ServerTls] = LabStop.UseCases,
        [LabDesigner.VirtualSmartCard] = LabStop.UseCases,
        [LabDesigner.KdcCheck] = LabStop.UseCases,
        [LabDesigner.Nps] = LabStop.UseCases,
        [LabDesigner.KeyArchival] = LabStop.UseCases,
        [LabDesigner.CodeSigning] = LabStop.UseCases
    };

    /// <summary>The part a step is in. A ceremony's closeout is last, so <see cref="Parts"/> puts it in the last part.</summary>
    public static LabStop Of(string moduleId) =>
        Later.TryGetValue(moduleId, out var stop) ? stop
            : ChainSteps.Contains(moduleId) || LabCa.IsCaStep(moduleId) || LabCa.IsPublishing(moduleId) || LabCa.IsTemplates(moduleId) ? LabStop.Chain
            : LabStop.Foundation;

    /// <summary>The steps the person walks, in order. The isolation statement is part of the design step, so it isn't one.</summary>
    public static IReadOnlyList<PlannedModule> Walk(IReadOnlyList<PlannedModule> journey)
    {
        var byId = journey.ToDictionary(step => step.Module.Id, StringComparer.Ordinal);
        return JourneyPlanner.LabStepOrder.Where(byId.ContainsKey).Select(id => byId[id]).ToList();
    }

    /// <summary>The parts this lab has, in order. A part with no steps is left out.</summary>
    public static IReadOnlyList<LabPart> Parts(IReadOnlyList<PlannedModule> journey, IReadOnlyDictionary<string, string> answers)
    {
        var rehearsal = LabRootCeremony.IsOn(answers);
        var walk = Walk(journey);
        // The ceremony on its own machine is one part: its key backup is part of the ceremony, not of running a PKI.
        LabStop At(string id) => rehearsal && Of(id) != LabStop.Foundation ? LabStop.Chain : Of(id);
        var last = walk.Where(step => step.Module.Id != LabSeals.Closeout).Select(step => At(step.Module.Id)).DefaultIfEmpty(LabStop.Foundation).Max();
        return walk
            .GroupBy(step => step.Module.Id == LabSeals.Closeout ? last : At(step.Module.Id))
            .OrderBy(group => group.Key)
            .Select(group => new LabPart(group.Key, Title(group.Key, rehearsal), Gives(group.Key, group.ToList(), answers, rehearsal), group.ToList()))
            .ToList();
    }

    public static IReadOnlyList<LabPart> Parts(JourneyCatalog catalog, LabProject project) =>
        Parts(JourneyPlanner.Plan(catalog, project), DesignAnswers.Latest(project.Answers));

    public static string Title(LabStop stop, bool ceremonyAlone = false) => stop switch
    {
        LabStop.Foundation => "Foundation",
        LabStop.Chain => ceremonyAlone ? "Ceremony" : "Working chain",
        LabStop.Operations => "Operations",
        LabStop.Hardening => "Hardening",
        _ => "Use cases"
    };

    /// <summary>What the person has when they stop here.</summary>
    private static string Gives(LabStop stop, IReadOnlyList<PlannedModule> steps, IReadOnlyDictionary<string, string> answers, bool rehearsal) => stop switch
    {
        LabStop.Foundation => answers.GetValueOrDefault(JourneyPlanner.QuestionForest) == JourneyPlanner.ForestNone
            ? "The machine is ready." : "The machines are ready and the domain is available.",
        LabStop.Chain => rehearsal ? "A ceremony rehearsed from charter to closeout, with the rehearsal keys destroyed."
            : LabDesigner.Architecture(answers) == LabPresets.SingleTier ? "A root CA that issues certificates by hand."
            : "A root and an issuing CA you can issue certificates from.",
        _ => string.Join(", ", steps.Where(step => step.Module.Id != LabSeals.Closeout).Select(step => step.Module.Title)) + "."
    };

    /// <summary>The part an optional capability adds to, or null for one that belongs to the chain or the foundation.</summary>
    public static LabStop? OfCapability(string capability) => CapabilityStops.TryGetValue(capability, out var stop) ? stop : null;

    /// <summary>The capabilities a person can turn off in this part. One the design needs stays.</summary>
    public static IReadOnlyList<CapabilityStatus> CanLeaveOut(Catalog catalog, IReadOnlyDictionary<string, string> answers, LabStop stop) =>
        LabDesigner.Status(catalog, answers)
            .Where(status => status.On && status.State != CapabilityState.Required && OfCapability(status.Capability.Id) == stop).ToList();

    /// <summary>Turns this part's optional capabilities off. They stay one click away, in the design and in the saved lab.</summary>
    public static Dictionary<string, string> LeaveOut(Catalog catalog, IReadOnlyDictionary<string, string> answers, LabStop stop)
    {
        var result = new Dictionary<string, string>(answers, StringComparer.Ordinal);
        // Turning one off can free another it needed, so it asks again until nothing is left.
        while (CanLeaveOut(catalog, result, stop).FirstOrDefault() is { } status)
        {
            var next = LabDesigner.SetCapability(catalog, result, status.Capability.Id, false);
            if (LabDesigner.IsOn(status.Capability.Id, next))
                break;
            result = next;
        }

        return result;
    }

    /// <summary>What this part could still add, for the person who reached the one before it.</summary>
    public static IReadOnlyList<CapabilityStatus> CanAdd(Catalog catalog, IReadOnlyDictionary<string, string> answers, LabStop stop) =>
        LabDesigner.Status(catalog, answers)
            .Where(status => !status.On && status.State != CapabilityState.Unavailable && OfCapability(status.Capability.Id) == stop).ToList();

    /// <summary>One line for a report or an overview: "Foundation reached · Working chain 3 of 8 · ...".</summary>
    public static string Describe(IReadOnlyList<LabPart> parts) =>
        string.Join(" · ", parts.Select(part => part.Title + (part.Reached ? " reached" : " " + (part.Recorded + part.InPlace) + " of " + part.Steps.Count)));
}
