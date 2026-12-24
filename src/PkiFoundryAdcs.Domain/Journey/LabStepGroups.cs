namespace PkiFoundryAdcs.Domain;

/// <summary>
/// The groups the lab steps are shown in: the shared foundation, one group per CA hierarchy, then operations, hardening and
/// the use cases, then the report. JourneyPlanner.LabStepOrder keeps each group's steps together, in this order. The
/// hierarchies together are the working chain, so every stopping point (LabStops) falls between two groups.
/// </summary>
public static class LabStepGroups
{
    public const string Foundation = "foundation";
    public const string Operations = "operations";
    public const string Hardening = "hardening";
    public const string UseCases = "use-cases";
    public const string Report = "report";

    /// <summary>A witnessed ceremony's charter, first, and its closeout, last before the report.</summary>
    public const string Ceremony = "ceremony";

    public const string CeremonyClose = "ceremony-close";

    public static string Hierarchy(int number) => "hierarchy-" + number;

    /// <summary>The hierarchy a group is for, or 0 for a group that is not a hierarchy.</summary>
    public static int HierarchyNumber(string group) =>
        group.StartsWith("hierarchy-", StringComparison.Ordinal) && int.TryParse(group["hierarchy-".Length..], out var number) ? number : 0;

    /// <summary>The group in this design. A ceremony on its own machine keeps its key backup with the ceremony.</summary>
    public static string Of(JourneyModule module, IReadOnlyDictionary<string, string> answers) =>
        LabRootCeremony.IsOn(answers) && module.Id == "lab-ca-backup" ? Hierarchy(1) : Of(module);

    public static string Of(JourneyModule module) => Of(module.Id, JourneyPlanner.PhaseOf(module));

    public static string Of(string moduleId, string phase)
    {
        if (phase == JourneyPlanner.PhaseDocument)
            return Report;
        if (moduleId == LabSeals.Charter)
            return Ceremony;
        if (moduleId == LabSeals.Closeout)
            return CeremonyClose;
        return LabStops.Of(moduleId) switch
        {
            LabStop.Foundation => Foundation,
            LabStop.Chain => Hierarchy(Math.Max(1, LabCa.Hierarchy(moduleId))),
            LabStop.Operations => Operations,
            LabStop.Hardening => Hardening,
            _ => UseCases
        };
    }

    /// <summary>"Foundation", "ECDSA hierarchy", "Operations", "Report".</summary>
    public static string Title(string group, IReadOnlyDictionary<string, string> answers)
    {
        var number = HierarchyNumber(group);
        if (number > 0)
            return LabHierarchies.ByNumber(answers, number)?.Title ?? (number == 1 ? "CA hierarchy" : "Hierarchy " + number);
        return group switch
        {
            Foundation => "Foundation",
            Operations => LabStops.Title(LabStop.Operations),
            Hardening => LabStops.Title(LabStop.Hardening),
            UseCases => LabStops.Title(LabStop.UseCases),
            Ceremony => "Witnessed ceremony",
            CeremonyClose => "Close the ceremony",
            _ => "Report"
        };
    }

    /// <summary>
    /// The one title a step has everywhere: its heading, the notes, the messages and the reports. An extra hierarchy's
    /// steps carry its key family, such as "ECDSA root CA". The rail groups those, so it uses RoleTitle.
    /// </summary>
    public static string StepTitle(JourneyModule module, IReadOnlyDictionary<string, string> answers)
    {
        var id = module.Id;
        if (LabCa.Hierarchy(id) is not (var number and > 1) || LabHierarchies.ByNumber(answers, number) is not { } hierarchy)
            return module.Title;
        return LabCa.IsRoot(id) ? hierarchy.FamilyTitle + " root CA"
            : LabCa.IsEnterprise(id) ? hierarchy.FamilyTitle + " issuing CA"
            : LabCa.IsPublishing(id) ? "Publish " + hierarchy.FamilyTitle + " CRLs"
            : LabCa.IsTemplates(id) ? hierarchy.FamilyTitle + " certificate templates"
            : module.Title;
    }

    /// <summary>
    /// The title of a step inside its hierarchy's group, where the group already names the family: "Root CA" for
    /// lab-root-ca-2. Null for a step whose usual title already reads well there.
    /// </summary>
    public static string? RoleTitle(string moduleId)
    {
        if (LabCa.Hierarchy(moduleId) < 2)
            return null;
        return LabCa.IsRoot(moduleId) ? "Root CA"
            : LabCa.IsEnterprise(moduleId) ? "Issuing CA"
            : LabCa.IsPublishing(moduleId) ? "Publish CRLs"
            : LabCa.IsTemplates(moduleId) ? "Certificate templates"
            : null;
    }
}
