namespace PkiFoundryAdcs.Domain;

/// <summary>
/// The groups the lab steps are shown in: the shared foundation, one group per CA hierarchy, then the lab-wide steps and
/// the use-case tests, then the report. JourneyPlanner.LabStepOrder keeps each group's steps together, in this order.
/// </summary>
public static class LabStepGroups
{
    public const string Foundation = "foundation";
    public const string Finish = "finish";
    public const string Report = "report";

    /// <summary>The steps of the first hierarchy that are not numbered: its CAs, its templates, its services.</summary>
    private static readonly HashSet<string> Primary = new(StringComparer.Ordinal)
    {
        LabCa.Root,
        "lab-policy-ca",
        "lab-standalone-issuing",
        LabCa.Enterprise,
        LabCa.EnterpriseRoot,
        "lab-certificate-templates",
        "lab-adcs-roles",
        "lab-auto-backup",
        "lab-crl-automation",
        "lab-pki-alerts",
        "lab-ndes",
        "lab-cep-ces",
        LabCa.Publishing,
        "lab-online-responder"
    };

    public static string Hierarchy(int number) => "hierarchy-" + number;

    /// <summary>The hierarchy a group is for, or 0 for a group that is not a hierarchy.</summary>
    public static int HierarchyNumber(string group) =>
        group.StartsWith("hierarchy-", StringComparison.Ordinal) && int.TryParse(group["hierarchy-".Length..], out var number) ? number : 0;

    public static string Of(JourneyModule module) => Of(module.Id, JourneyPlanner.PhaseOf(module));

    public static string Of(string moduleId, string phase)
    {
        if (phase == JourneyPlanner.PhaseDocument)
            return Report;
        if (phase == JourneyPlanner.PhaseTest || moduleId is "lab-network-ports" or "lab-hw-key-protection")
            return Finish;
        if (moduleId == "lab-online-responder-pqc")
            return Hierarchy(2);
        if (LabCa.Hierarchy(moduleId) > 1)
            return Hierarchy(LabCa.Hierarchy(moduleId));
        return Primary.Contains(moduleId) ? Hierarchy(1) : Foundation;
    }

    /// <summary>"Foundation", "ECDSA hierarchy", "Finish and test", "Report".</summary>
    public static string Title(string group, IReadOnlyDictionary<string, string> answers)
    {
        var number = HierarchyNumber(group);
        if (number > 0)
            return LabHierarchies.ByNumber(answers, number)?.Title ?? (number == 1 ? "CA hierarchy" : "Hierarchy " + number);
        return group switch
        {
            Foundation => "Foundation",
            Finish => "Finish and test",
            _ => "Report"
        };
    }

    /// <summary>
    /// The title of a step inside its hierarchy's group, where the group already names the family: "Root CA" for
    /// lab-root-ca-2. Null for a step whose usual title already reads well there.
    /// </summary>
    public static string? RoleTitle(string moduleId)
    {
        if (moduleId == "lab-online-responder-pqc")
            return "PQC Online Responder";
        if (LabCa.Hierarchy(moduleId) < 2)
            return null;
        return LabCa.IsRoot(moduleId) ? "Root CA"
            : LabCa.IsEnterprise(moduleId) ? "Issuing CA"
            : LabCa.IsPublishing(moduleId) ? "Publishing"
            : LabCa.IsTemplates(moduleId) ? "Templates"
            : null;
    }
}
