using System.Net;
using System.Net.Sockets;

namespace PkiFoundryAdcs.Domain;

/// <summary>
/// Labs on a network the person runs (ADR 035). Foundry assigns no addresses there. A step that needs one takes it
/// from the server's readiness file, or asks for it.
/// </summary>
public static class LabAddressing
{
    public static bool IsOwn(IReadOnlyDictionary<string, string> answers) =>
        answers.GetValueOrDefault(LabFirewall.QuestionMode) == LabFirewall.Own;

    /// <summary>
    /// The mode a new design starts with: planned addresses for VMs Foundry has scripts for, else the person's network.
    /// Someone who chose their own range keeps it.
    /// </summary>
    public static string ModeFor(string hosting, string? current) =>
        current == LabFirewall.Manual ? LabFirewall.Manual
            : LabEnvironment.IsVirtualized(hosting) ? LabFirewall.Auto : LabFirewall.Own;

    /// <summary>The problem with an address a server can have, or null. Only this form can reach a generated command.</summary>
    public static string? Check(string? text)
    {
        var value = (text ?? "").Trim();
        if (!IPAddress.TryParse(value, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork || ip.ToString() != value)
            return (value.Length == 0 ? "An empty box" : value) + " is not an IPv4 address.";
        var bytes = ip.GetAddressBytes();
        if (IPAddress.IsLoopback(ip) || bytes[0] is 0 or >= 224 || bytes is [169, 254, ..])
            return value + " is not an address a server can use.";
        return null;
    }

    /// <summary>The address a readiness file reported, when it reported exactly one that other servers can reach.</summary>
    public static string? Observed(Observation? observation) =>
        observation?.Ipv4?.Where(address => Check(address) is null).Distinct(StringComparer.Ordinal).ToList() is [var only] ? only : null;

    /// <summary>Fills in the addresses the person typed or the readiness files reported. Planned addresses stay as they are.</summary>
    public static LabInventoryPlan WithKnown(LabProject project, LabInventoryPlan plan)
    {
        if (!plan.OwnNetwork)
            return plan;
        var machines = plan.Machines.Select(machine => machine.Offline || machine.Source != MachineSource.Build ? machine : machine with
        {
            FoundAddress = project.MachineAddresses.LastOrDefault(item => item.Key == machine.Key)?.Address is { } typed && Check(typed) is null
                ? typed
                : Observed(machine.ReadinessRole is null ? null : ObservationStore.ExactReadinessFor(project, machine))
        }).ToList();
        string? Found(string key) => machines.FirstOrDefault(machine => machine.Key == key)?.KnownAddress;
        return plan with
        {
            Machines = machines,
            DnsServer = plan.DnsServer ?? (DesignAnswers.Value(project, DesignAnswers.QuestionDns) switch
            {
                "ad-dns" => Found(LabNames.DomainController),
                "separate" => Found(LabNames.Dns),
                _ => null
            })
        };
    }

    /// <summary>The servers whose addresses go into this step's commands.</summary>
    public static IReadOnlyList<LabMachine> NeededBy(string moduleId, LabProject project, LabInventoryPlan plan)
    {
        if (!plan.OwnNetwork)
            return [];
        var answers = DesignAnswers.Latest(project.Answers);
        var online = plan.ToBuild.Where(machine => !machine.Offline).ToList();
        return moduleId switch
        {
            // Closed ports are opened for named servers only. A missing one would cut a server off from the domain.
            "lab-network-ports" when LabFirewall.IsDenyInbound(answers) =>
                online.Where(machine => LabFirewall.IsDenyOutbound(answers)
                    ? machine.DomainJoined || machine.Key is LabNames.HsmSimulator
                    : machine.Key == LabNames.JumpServer || LabDesigner.Has(LabDesigner.PkiAlerts, answers) && machine.ReadinessRole == "enterprise-ca").ToList(),
            LabHsm.Module or LabHsm.PqcModule => online.Where(machine => machine.Key == LabNames.HsmSimulator
                || LabHsm.CaMachines(answers, plan).Any(ca => ca.Key == machine.Key)).ToList(),
            "lab-pki-alerts" when LabPkiAlerts.Option(answers).NeedsSmtpHost =>
                online.Where(machine => machine.ReadinessRole == "enterprise-ca").ToList(),
            _ => []
        };
    }

    /// <summary>The servers this step needs an address for and does not have one.</summary>
    public static IReadOnlyList<LabMachine> Missing(string moduleId, LabProject project, LabInventoryPlan plan) =>
        NeededBy(moduleId, project, plan).Where(machine => machine.KnownAddress is null).ToList();

    public static string MissingNote(IReadOnlyList<LabMachine> missing) =>
        "This step's commands need the address of " + string.Join(", ", missing.Select(machine => machine.Name))
        + ". Import each server's readiness file, or type the addresses.";

    /// <summary>Keeps addresses the person typed, by machine key. An empty box goes back to the readiness file. Changes nothing when one is wrong.</summary>
    public static IReadOnlyList<string> Apply(LabProject project, IReadOnlyDictionary<string, string> typed)
    {
        var plan = LabInventory.Plan(project);
        var problems = new List<string>();
        var kept = project.MachineAddresses.Where(item => !typed.ContainsKey(item.Key)).ToList();
        foreach (var machine in plan.ToBuild.Where(machine => !machine.Offline && typed.ContainsKey(machine.Key)))
        {
            var value = typed[machine.Key].Trim();
            if (value.Length == 0)
                continue;
            if (Check(value) is { } problem)
                problems.Add(machine.Name + ": " + problem);
            else
                kept.Add(new MachineAddress { Key = machine.Key, Address = value });
        }

        var before = project.MachineAddresses;
        if (problems.Count == 0)
        {
            project.MachineAddresses = kept;
            problems.AddRange(LabInventory.Plan(project).ToBuild.Where(machine => machine.KnownAddress is not null)
                .GroupBy(machine => machine.KnownAddress!, StringComparer.Ordinal)
                .Where(group => group.Count() > 1)
                .Select(group => group.Key + " is used by " + string.Join(" and ", group.Select(machine => machine.Name)) + "."));
        }

        if (problems.Count > 0)
            project.MachineAddresses = before;
        return problems;
    }
}
