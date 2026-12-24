namespace PkiFoundryAdcs.Domain;

/// <summary>The person marked a lab machine joined to the lab domain. Foundry records what the person told it.</summary>
public sealed class MachineJoin
{
    public required string Key { get; set; }

    public required string Name { get; set; }

    public required string Domain { get; set; }

    public required DateTimeOffset JoinedAt { get; set; }
}

/// <summary>
/// The Join step: which lab machines join the domain after the forest exists, and which the person marked joined.
/// The domain controller makes the forest and an offline CA stays in a workgroup, so neither joins.
/// </summary>
public static class LabJoin
{
    public const string Module = "lab-domain-join";

    public const string ScriptName = "Join-LabDomain.ps1";

    public static IReadOnlyList<LabMachine> ToJoin(LabInventoryPlan plan) =>
        plan.ToBuild.Where(machine => machine.DomainJoined && !machine.Offline && machine.ReadinessRole is not ("domain-controller" or "child-domain-controller")).ToList();

    /// <summary>The mark for a machine, when it is for the domain the target names now.</summary>
    public static MachineJoin? Joined(LabProject project, string key)
    {
        var domain = DirectoryTarget.Domain(project);
        return project.MachineJoins.LastOrDefault(item => item.Key == key && string.Equals(item.Domain, domain, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The readiness file that shows this server in the lab domain, or null when none does.</summary>
    public static Observation? Observed(LabProject project, LabMachine machine) =>
        DirectoryTarget.Domain(project) is { Length: > 0 } domain
            && ObservationStore.ExactReadinessFor(project, machine) is { DomainJoined: true, Domain: { } found } row
            && string.Equals(found, domain, StringComparison.OrdinalIgnoreCase) ? row : null;

    /// <summary>The account the person joins servers with, such as CORP\\joiner. Optional: Windows asks for one either way.</summary>
    public const string QuestionAccount = "lab-join-account";

    /// <summary>
    /// The account the credential prompt starts with. Foundry knows one only in a forest it created: that domain's
    /// Administrator. In any other domain it does not guess.
    /// </summary>
    public static string? Account(LabProject project)
    {
        if (DesignAnswers.Value(project, QuestionAccount)?.Trim() is { Length: > 0 } typed)
            return CheckAccount(typed) is null ? typed : null;
        return JourneyPlanner.RecordedIds(project).Contains(LabInPlace.NewForest) && DirectoryTarget.Netbios(project) is { Length: > 0 } netbios
            ? netbios + "\\Administrator"
            : null;
    }

    /// <summary>The problem with an account name, or null. Only a plain name can reach a generated command.</summary>
    public static string? CheckAccount(string text) =>
        System.Text.RegularExpressions.Regex.IsMatch(text.Trim(), @"^([A-Za-z0-9._-]{1,64}\\)?[A-Za-z0-9._-]{1,64}(@[A-Za-z0-9.-]{1,253})?$")
            ? null
            : "Type an account such as CORP\\joiner or joiner@corp.local. Never a password.";

    public static void MarkJoined(LabProject project, LabMachine machine, string domain, DateTimeOffset now)
    {
        project.MachineJoins.RemoveAll(item => item.Key == machine.Key);
        project.MachineJoins.Add(new MachineJoin { Key = machine.Key, Name = machine.Name, Domain = domain, JoinedAt = now });
    }

    public static void Unmark(LabProject project, string key) =>
        project.MachineJoins.RemoveAll(item => item.Key == key);

    /// <summary>
    /// The join line for one machine: the domain from the target, the name it must have, the lab DNS server it must
    /// use, and the account the credential prompt suggests.
    /// </summary>
    public static string Line(LabProject project, LabInventoryPlan plan, LabMachine machine)
    {
        var domain = DirectoryTarget.Domain(project) ?? "lab.example";
        var line = ".\\" + ScriptName + " -Lab -DomainName " + domain + " -ExpectedName " + machine.Name;
        if (plan.DnsServer is { } dns)
            line += " -DnsServer " + dns;
        if (Account(project) is { } account)
            line += " -JoinAccount " + account;
        return line;
    }

    /// <summary>A read-only line that shows the computer's name, domain, and whether it is joined.</summary>
    public const string Verify =
        "Get-CimInstance Win32_ComputerSystem | Format-List Name, Domain, PartOfDomain";

    /// <summary>What the Join step still needs before it can be recorded.</summary>
    public static IReadOnlyList<string> Missing(LabProject project)
    {
        var waiting = ToJoin(LabInventory.Plan(project)).Where(machine => Joined(project, machine.Key) is null && Observed(project, machine) is null).Select(machine => machine.Name).ToList();
        return waiting.Count == 0
            ? []
            : ["Mark each server joined to " + (DirectoryTarget.Domain(project) ?? "the lab domain") + ", or import a readiness file that shows it, before you record this step. Not marked yet: " + string.Join(", ", waiting) + "."];
    }
}
