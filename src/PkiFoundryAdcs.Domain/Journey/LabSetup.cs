namespace PkiFoundryAdcs.Domain;

/// <summary>The guide's four pages (ADR 036). They open in any order.</summary>
public enum SetupPage { Goal, Have, Design, Review }

/// <summary>Something that stops the lab from being created, and the page and section that fix it.</summary>
public sealed record SetupProblem(SetupPage Page, string Section, string Text);

/// <summary>Navigation is transient. Only ordinary design answers are saved.</summary>
public static class LabSetup
{
    public const string Intent = "lab-deployment-intent";
    public const string Experiment = "experiment";
    public const string Rehearsal = "rehearsal";
    public const string ExistingDns = "lab-existing-dns";
    public const string QuestionGateway = "lab-gateway";

    // The sections of What you have, then the rows of Design.
    public const string Machines = "machines";
    public const string Network = "network";
    public const string Domain = "domain";
    public const string Hierarchy = "hierarchy";
    public const string Keys = "keys";
    public const string Protection = "protection";
    public const string Extras = "extras";

    public static readonly IReadOnlyList<SetupPage> Pages = Enum.GetValues<SetupPage>();

    public static string Title(SetupPage page) => page == SetupPage.Have ? "What you have" : page.ToString();

    public static SetupPage PageOf(string section) =>
        section is Machines or Network or Domain ? SetupPage.Have : SetupPage.Design;

    /// <summary>Everything that stops this design from becoming a lab, in page order. The Review page lists them all.</summary>
    public static IReadOnlyList<SetupProblem> Problems(IReadOnlyDictionary<string, string> answers, HardenedDesign? keys)
    {
        var problems = new List<SetupProblem>();
        void Add(string section, string text)
        {
            if (problems.All(problem => problem.Text != text))
                problems.Add(new(PageOf(section), section, text));
        }

        foreach (var (section, text) in LabDesigner.ProblemsBySection(answers))
            Add(section, text);
        foreach (var text in ProviderErrors(answers, keys))
            Add(Protection, text);
        var preview = HardenedDesigner.Preview(null, answers, null);
        if (HasDomain(answers))
        {
            foreach (var text in DirectoryTarget.Validate(preview))
                Add(Domain, text);
        }

        if (LabCompatibility.For(answers).Conflict)
            Add(Keys, "Choose RSA or add a parallel RSA hierarchy for these Hardened workloads.");
        if (LabCaChoices.Applies(answers))
        {
            foreach (var ca in HardenedLab.Preview(preview))
            {
                if (CaPreflight.Problem(preview, HardenedLab.ModuleFor(preview, ca.Target)!) is { } text)
                    Add(Protection, text);
            }
        }

        if (LabDesigner.Crypto(answers) is null)
            Add(Keys, "Choose a key family.");
        return problems.OrderBy(problem => problem.Page).ToList();
    }

    public static string Purpose(IReadOnlyDictionary<string, string> answers) =>
        LabGoals.Of(answers) switch
        {
            LabGoals.Ceremony => "Root key ceremony rehearsal · isolated lab only",
            LabGoals.Production => "Production rehearsal · isolated lab only",
            _ => "Experiment · isolated lab only"
        };

    public const string ManualNetworkNote = "Existing lab AD uses manual networking. Confirm routing and manage firewall and RPC rules separately. Foundry skips forest creation and firewall automation, but enrollment still changes AD.";

    public static bool Existing(IReadOnlyDictionary<string, string> answers) =>
        answers.GetValueOrDefault(JourneyPlanner.QuestionForest) == JourneyPlanner.ForestExisting;

    /// <summary>False for a lab with no Active Directory.</summary>
    public static bool HasDomain(IReadOnlyDictionary<string, string> answers) =>
        answers.GetValueOrDefault(JourneyPlanner.QuestionForest) != JourneyPlanner.ForestNone;

    public static Dictionary<string, string> Directory(Catalog catalog, IReadOnlyDictionary<string, string> answers, bool existing)
    {
        var next = LabDesigner.ApplyAnswer(catalog, answers, JourneyPlanner.QuestionForest,
            existing ? JourneyPlanner.ForestExisting : JourneyPlanner.ForestNew);
        next[DesignAnswers.QuestionDns] = existing ? "external" : "ad-dns";
        var own = LabAddressing.IsOwn(answers);
        if (existing)
        {
            next[LabFirewall.QuestionMode] = own ? LabFirewall.Own : LabFirewall.Manual;
            next.TryAdd(ExistingDns, "");
        }
        else
        {
            next[LabFirewall.QuestionMode] = own ? LabFirewall.Own : LabFirewall.Auto;
            next.Remove(ExistingDns);
            next.Remove(QuestionGateway);
        }
        return next;
    }

    /// <summary>The existing domain's DNS server, when it is an address a command can use. It can be on any subnet.</summary>
    public static string? Resolver(IReadOnlyDictionary<string, string> answers) =>
        Existing(answers) && answers.GetValueOrDefault(ExistingDns) is { } text && LabAddressing.Check(text) is null ? text : null;

    /// <summary>The router on the lab network, when it is an address a command can use.</summary>
    public static string? Gateway(IReadOnlyDictionary<string, string> answers) =>
        Existing(answers) && answers.GetValueOrDefault(QuestionGateway) is { } text && LabAddressing.Check(text) is null ? text : null;

    private static bool Inside(LabSubnet subnet, string address)
    {
        var bytes = System.Net.IPAddress.Parse(address).GetAddressBytes();
        var value = ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
        return (value & (uint.MaxValue << (32 - subnet.PrefixLength))) == subnet.Network;
    }

    public static IEnumerable<string> DirectoryErrors(IReadOnlyDictionary<string, string> answers)
    {
        if (!Existing(answers)) yield break;
        var own = LabAddressing.IsOwn(answers);
        if (!LabFirewall.PersonOwnsRules(answers) || answers.GetValueOrDefault(DesignAnswers.QuestionDns) != "external")
            yield return "Existing lab AD requires manual networking with external DNS.";
        var typed = answers.GetValueOrDefault(ExistingDns, "");
        // On the person's own network the servers may have a DNS server already.
        if (Resolver(answers) is not { } dns)
        {
            if (!own || typed.Length > 0)
                yield return "Enter the IPv4 address of a DNS server that knows the existing domain.";
            yield break;
        }

        if (own)
            yield break;
        var plan = LabInventory.Plan(answers);
        if (plan.Subnet == null)
        {
            yield return "Enter a valid lab subnet in CIDR notation.";
            yield break;
        }

        if (plan.ToBuild.Any(machine => machine.Address == dns))
            yield return "The existing DNS address conflicts with a planned machine.";
        if (answers.GetValueOrDefault(QuestionGateway) is { Length: > 0 } router)
        {
            if (Gateway(answers) is null || !Inside(plan.Subnet, router))
                yield return "The default gateway must be an IPv4 address on " + plan.Subnet.Cidr + ".";
            else if (plan.ToBuild.Any(machine => machine.Address == router))
                yield return "The default gateway conflicts with a planned machine.";
        }
        else if (!Inside(plan.Subnet, dns))
            yield return "The DNS server " + dns + " is outside " + plan.Subnet.Cidr + ". Enter the default gateway that reaches it.";
    }

    public static IEnumerable<string> ProviderErrors(IReadOnlyDictionary<string, string> answers, HardenedDesign? keys)
    {
        if (keys == null || !LabHierarchies.AnyMlDsa(answers)) yield break;
        var preview = HardenedDesigner.Preview(null, answers, keys);
        foreach (var ca in HardenedLab.Preview(preview).Where(c => c.Target.Family == "pqc"))
        {
            if (ca.Provider is not { Device: KeyDevice.PhysicalHsm or KeyDevice.CloudHsm } provider
                || LabCaChoices.Problem(ca.Target, provider, hardened: true) != null)
                yield return ca.Host + " needs a compatible ML-DSA HSM KSP. Choose it under Protection.";
            else if (provider.Device == KeyDevice.CloudHsm && (ca.Target.Tier == CaTier.Root ||
                LabEnvironment.Connectivity(answers) != LabEnvironment.ConnectivityConnected))
                yield return ca.Host + " needs local hardware or a connected online issuer.";
        }
    }
}
