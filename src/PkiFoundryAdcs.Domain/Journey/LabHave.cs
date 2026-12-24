namespace PkiFoundryAdcs.Domain;

/// <summary>What the person already has. The guide asks once, and the steps it covers start as in place (ADR 035, ADR 036).</summary>
public static class LabHave
{
    /// <summary>"yes" when the servers are running already, whatever they run on.</summary>
    public const string QuestionRunning = "lab-have-servers";

    /// <summary>"yes" when those servers are members of the domain already.</summary>
    public const string QuestionJoined = "lab-have-joined";

    public const string Build = "build";
    public const string Provide = "provide";
    public const string Running = "running";

    public static string Machines(IReadOnlyDictionary<string, string> answers) =>
        answers.GetValueOrDefault(QuestionRunning) == "yes" ? Running
            : LabEnvironment.IsVirtualized(LabEnvironment.Hosting(answers)) ? Build
            : Provide;

    /// <summary>
    /// Servers that run already are asked about only when it decides something: how files reach an offline CA, and how a
    /// USB key reaches its server.
    /// </summary>
    public static bool AsksWhere(IReadOnlyDictionary<string, string> answers) => Machines(answers) switch
    {
        Build => true,
        Provide => false,
        _ => LabInventory.Plan(answers) is var plan && (plan.ToBuild.Any(machine => machine.Offline) || LabVmware.HardwareKeyHolders(answers, plan).Count > 0)
    };

    /// <summary>Where the servers run, for the choice above. Foundry has VM scripts for two of them.</summary>
    public static IReadOnlyList<HostingOption> Hosts(string machines) => machines switch
    {
        Build => LabEnvironment.HostingOptions.Where(option => LabEnvironment.IsVirtualized(option.Id)).ToList(),
        Provide => LabEnvironment.HostingOptions.Where(option => !LabEnvironment.IsVirtualized(option.Id)).ToList(),
        _ => LabEnvironment.HostingOptions
    };

    public static Dictionary<string, string> ChooseMachines(Catalog catalog, IReadOnlyDictionary<string, string> answers, string machines)
    {
        var result = new Dictionary<string, string>(answers, StringComparer.Ordinal);
        if (machines == Running)
        {
            result[QuestionRunning] = "yes";
            return AsksWhere(result) ? result : LabEnvironment.ChooseHosting(catalog, result, LabEnvironment.HostingManual);
        }

        result.Remove(QuestionRunning);
        result.Remove(QuestionJoined);
        return Hosts(machines).Any(option => option.Id == LabEnvironment.Hosting(result))
            ? result
            : LabEnvironment.ChooseHosting(catalog, result, Hosts(machines)[0].Id);
    }

    /// <summary>Joined servers need a domain that is there already.</summary>
    public static bool CanBeJoined(IReadOnlyDictionary<string, string> answers) =>
        Machines(answers) == Running && LabSetup.Existing(answers);

    /// <summary>The steps the person's answers say are in place.</summary>
    public static IReadOnlyList<string> Steps(IReadOnlyDictionary<string, string> answers)
    {
        if (Machines(answers) != Running)
            return [];
        return CanBeJoined(answers) && answers.GetValueOrDefault(QuestionJoined) == "yes"
            ? ["lab-vms", LabVmware.Module, LabJoin.Module]
            : ["lab-vms", LabVmware.Module];
    }

    /// <summary>
    /// States those steps as in place once the design is recorded. A step the person already opened, recorded or took
    /// back is left as it is.
    /// </summary>
    public static IReadOnlyList<string> StateInPlace(JourneyCatalog catalog, LabProject project, DateTimeOffset now) =>
        Steps(DesignAnswers.Latest(project.Answers))
            .Where(id => JourneyPlanner.LatestProgress(project, id) is null && LabInPlace.State(catalog, project, id, now).Count == 0)
            .ToList();

    private static readonly string[] DomainAnswers =
        [DirectoryTarget.QuestionDomain, DirectoryTarget.QuestionNetbios, DesignAnswers.QuestionNetwork, LabSetup.ExistingDns, LabSetup.QuestionGateway];

    /// <summary>
    /// The current design, with the existing domain an earlier one had. A ceremony has no domain, so without this a
    /// person who looks at that goal and comes back would have to enter theirs again.
    /// </summary>
    public static Dictionary<string, string> WithDomain(IReadOnlyDictionary<string, string> current, IReadOnlyDictionary<string, string>? earlier)
    {
        var result = new Dictionary<string, string>(current, StringComparer.Ordinal);
        if (earlier is null || !LabSetup.Existing(earlier) || LabSetup.HasDomain(current))
            return result;
        foreach (var id in DomainAnswers.Append(JourneyPlanner.QuestionForest).Append(QuestionJoined))
        {
            if (earlier.TryGetValue(id, out var value))
                result[id] = value;
        }

        return result;
    }

    /// <summary>Copies what the person has from one design to another. A design with no domain keeps none.</summary>
    public static Dictionary<string, string> Carry(Catalog catalog, IReadOnlyDictionary<string, string> design, IReadOnlyDictionary<string, string> from)
    {
        var result = new Dictionary<string, string>(design, StringComparer.Ordinal);
        if (from.ContainsKey(LabEnvironment.QuestionHosting) && LabEnvironment.Hosting(from) != LabEnvironment.Hosting(result))
            result = LabEnvironment.ChooseHosting(catalog, result, LabEnvironment.Hosting(from));
        if (from.ContainsKey(LabEnvironment.QuestionConnectivity) && LabEnvironment.Connectivity(from) != LabEnvironment.Connectivity(result))
            result = LabEnvironment.ChooseConnectivity(catalog, result, LabEnvironment.Connectivity(from));
        foreach (var id in new[] { QuestionRunning, QuestionJoined })
        {
            if (from.TryGetValue(id, out var value))
                result[id] = value;
        }

        if (LabAddressing.IsOwn(from))
            result[LabFirewall.QuestionMode] = LabFirewall.Own;
        if (!LabSetup.Existing(from) || result.GetValueOrDefault(JourneyPlanner.QuestionForest) == JourneyPlanner.ForestNone)
            return result;
        result = LabSetup.Directory(catalog, result, true);
        foreach (var id in DomainAnswers)
        {
            if (from.TryGetValue(id, out var value))
                result[id] = value;
        }

        return result;
    }
}
