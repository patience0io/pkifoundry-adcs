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
        if (DirectoryTarget.Netbios(project) is { Length: > 0 } netbios)
            line += " -JoinAccount " + netbios + "\\Administrator";
        return line;
    }

    /// <summary>A read-only line that shows the computer's name, domain, and whether it is joined.</summary>
    public const string Verify =
        "Get-CimInstance Win32_ComputerSystem | Format-List Name, Domain, PartOfDomain";

    /// <summary>What the Join step still needs before it can be recorded.</summary>
    public static IReadOnlyList<string> Missing(LabProject project)
    {
        var waiting = ToJoin(LabInventory.Plan(project)).Where(machine => Joined(project, machine.Key) is null).Select(machine => machine.Name).ToList();
        return waiting.Count == 0
            ? []
            : ["Mark each server joined to " + (DirectoryTarget.Domain(project) ?? "the lab domain") + " before you record this step. Not marked yet: " + string.Join(", ", waiting) + "."];
    }
}
