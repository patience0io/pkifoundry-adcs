namespace PkiFoundryAdcs.Domain;

/// <summary>The person's own host name for one lab machine, kept by the machine's key.</summary>
public sealed class MachineName
{
    public required string Key { get; set; }

    public required string Name { get; set; }
}

/// <summary>The person's own fixed address for one lab machine, kept by the machine's key.</summary>
public sealed class MachineAddress
{
    public required string Key { get; set; }

    public required string Address { get; set; }
}

/// <summary>
/// Checks and keeps the person's own names and addresses for the lab machines. Each machine locks on its own: its name
/// once it is built, and both once readiness has read it, it is joined, or it hosts AD CS, because a server that hosts
/// AD CS cannot be renamed and later steps rely on what readiness read. A machine the design adds later, such as a
/// child domain controller, stays open until it is built.
/// </summary>
public static class LabNames
{
    public const string DomainController = "dc";

    /// <summary>The child domain's controller, in a lab with a forest root and a child domain.</summary>
    public const string ChildDomainController = "child-dc";
    public const string Dns = "dns";
    public const string RootCa = "root-ca";
    public const string PolicyCa = "policy-ca";
    public const string IssuingCa = "issuing-ca";

    /// <summary>Extra hierarchies: root-ca-2 and issuing-ca-2, then root-ca-3 and issuing-ca-3.</summary>
    public const string RootCa2 = "root-ca-2";
    public const string IssuingCa2 = "issuing-ca-2";
    public const string RootCa3 = "root-ca-3";
    public const string IssuingCa3 = "issuing-ca-3";
    public const string PkiWeb = "pki-web";
    public const string Ocsp = "ocsp";
    /// <summary>Dedicated PQC Online Responder for an ML-DSA hierarchy beside a classical hierarchy.</summary>
    public const string OcspPqc = "ocsp-pqc";
    public const string Ndes = "ndes";
    public const string Enrollment = "enrollment";

    /// <summary>Dedicated Tier 0 PKI Desktop Experience jump/management server (certsrv.msc, pkiview.msc, RSAT).</summary>
    public const string JumpServer = "pki-jump";

    /// <summary>Private IP-restricted lab SMTP relay for PKI pending-approval and CRL expiration alerts.</summary>
    public const string SmtpRelay = "smtp-relay";

    /// <summary>The Utimaco SecurityServer simulator the online CAs keep their keys in. Not domain-joined; readiness does not read it.</summary>
    public const string HsmSimulator = "hsm-simulator";

    /// <summary>Site B / Secondary Region Disaster Resiliency servers (Active-Active Issuing CA, redundant HTTP CDP/AIA, OCSP).</summary>
    public const string IssuingCaDr = "issuing-ca-dr";
    public const string PkiWebDr = "pki-web-dr";
    public const string OcspDr = "ocsp-dr";

    /// <summary>Network Policy Server and the VPN that uses it, for EAP-TLS.</summary>
    public const string Nps = "nps";
    public const string Member = "member";
    public const string Client = "client";

    /// <summary>NetBIOS computer names are at most 15 characters.</summary>
    public const int MaxLength = 15;

    /// <summary>Why this machine's name cannot change now, or null when it can.</summary>
    public static string? NameLock(LabProject project, LabMachine machine) =>
        Settled(project, machine)
        ?? (LabHost.IsBuilt(project, machine.Key)
            ? machine.Name + " is marked built, so its name stays. Mark it not built on Create the VMs to rename it."
            : null);

    /// <summary>
    /// Why this machine's address cannot change now, or null when it can. An address is set inside the VM after it is
    /// built, so building it does not lock the address; readiness, which reads it, does.
    /// </summary>
    public static string? AddressLock(LabProject project, LabMachine machine) => Settled(project, machine);

    /// <summary>
    /// What to say above the inventory when some machines are locked: which ones can still change, or that none can.
    /// Null when every machine is open.
    /// </summary>
    public static string? Summary(LabProject project, LabInventoryPlan plan)
    {
        var built = plan.Machines.Where(machine => machine.Source == MachineSource.Build).ToList();
        var locked = built.Where(machine => NameLock(project, machine) is not null).ToList();
        if (locked.Count == 0)
            return null;
        var open = built.Where(machine => NameLock(project, machine) is null).Select(machine => machine.Name).ToList();
        var addressOpen = built.Where(machine => machine.Address is not null && NameLock(project, machine) is not null && AddressLock(project, machine) is null)
            .Select(machine => machine.Name).ToList();
        var text = open.Count == 0
            ? "Every server is built, read, or joined, so the names are locked. A server that hosts AD CS cannot be renamed."
            : "Servers that are built, read, or joined keep their names. " + string.Join(", ", open) + (open.Count == 1 ? " is" : " are") + " not built yet and can still change.";
        if (addressOpen.Count > 0)
            text += " Static IPs can still change for " + string.Join(", ", addressOpen) + " until readiness reads " + (addressOpen.Count == 1 ? "it." : "them.");
        return text;
    }

    /// <summary>True when at least one machine to be built can still be renamed.</summary>
    public static bool AnyNameOpen(LabProject project, LabInventoryPlan plan) =>
        plan.Machines.Any(machine => machine.Source == MachineSource.Build && NameLock(project, machine) is null);

    /// <summary>True when at least one machine with a fixed address can still change it.</summary>
    public static bool AnyAddressOpen(LabProject project, LabInventoryPlan plan) =>
        plan.OwnNetwork ? plan.ToBuild.Any(machine => !machine.Offline) : plan.Subnet is not null && plan.Machines.Any(machine => machine.Address is not null && AddressLock(project, machine) is null);

    /// <summary>Keeps only the names and addresses of locked machines, for Use suggested names and Use planned IPs.</summary>
    public static void ResetOpen(LabProject project, LabInventoryPlan plan, bool names)
    {
        bool Keep(string key) => plan.Machines.FirstOrDefault(machine => machine.Key == key) is { } machine
            && (names ? NameLock(project, machine) : AddressLock(project, machine)) is not null;
        if (names)
            project.MachineNames = project.MachineNames.Where(item => Keep(item.Key)).ToList();
        else
            project.MachineAddresses = project.MachineAddresses.Where(item => Keep(item.Key)).ToList();
    }

    /// <summary>True when a reset would change something: an open machine has its own name or address.</summary>
    public static bool HasOpenCustom(LabProject project, LabInventoryPlan plan, bool names)
    {
        IEnumerable<string> keys = names ? project.MachineNames.Select(item => item.Key) : project.MachineAddresses.Select(item => item.Key);
        return keys.Any(key => plan.Machines.FirstOrDefault(machine => machine.Key == key) is { } machine
            && (names ? NameLock(project, machine) : AddressLock(project, machine)) is null);
    }

    private static string? Settled(LabProject project, LabMachine machine)
    {
        if (project.CaInstalls.Any(item => item.Key == machine.Key))
            return machine.Name + " hosts AD CS, so its name and address stay.";
        if (LabJoin.Joined(project, machine.Key) is not null)
            return machine.Name + " is joined to the domain, so its name and address stay.";
        if (machine.ReadinessRole is not null
            && ObservationStore.CurrentReadinessFor(project, machine, LabInventory.Plan(project).Machines) is not null)
            return "Readiness read " + machine.Name + ", so its name and address stay. Later steps rely on them.";
        return null;
    }

    /// <summary>
    /// Replaces the project's fixed addresses with the given ones, by machine key. Each must be inside the design's
    /// lab network, and no two machines may share one. An empty box, or the planned address, is not kept.
    /// Returns the problems and changes nothing when there are any.
    /// </summary>
    /// <param name="answers">The design answers whose lab network applies, such as the ones on screen. Null means the saved ones.</param>
    public static IReadOnlyList<string> ApplyAddresses(
        LabProject project,
        IReadOnlyDictionary<string, string> addressesByKey,
        IReadOnlyDictionary<string, string>? answers = null)
    {
        answers ??= DesignAnswers.Latest(project.Answers);
        if (LabAddressing.IsOwn(answers))
            return LabAddressing.Apply(project, addressesByKey);
        var planned = LabInventory.Plan(answers, project.MachineNames);
        var effective = LabInventory.Plan(answers, project.MachineNames, project.MachineAddresses);
        if (planned.Subnet is not { } subnet)
            return ["Fix the lab network address space on the design page first."];

        var problems = new List<string>();
        var proposed = new List<MachineAddress>();
        var final = new List<(string Name, string Address)>();
        foreach (var machine in planned.Machines.Where(machine => machine.Address is not null))
        {
            var current = project.MachineAddresses.LastOrDefault(item => item.Key == machine.Key)?.Address;
            var typed = addressesByKey.TryGetValue(machine.Key, out var value) ? value : current;
            var address = string.IsNullOrWhiteSpace(typed) ? machine.Address! : typed.Trim();
            if (AddressLock(project, machine) is { } locked)
            {
                // A locked machine keeps the address it has; a box that still shows it is no change.
                var kept = effective.Machines.First(item => item.Key == machine.Key).Address!;
                if (addressesByKey.TryGetValue(machine.Key, out var shown) && !string.IsNullOrWhiteSpace(shown)
                    && !string.Equals(LabNetwork.CheckAddress(subnet, shown.Trim()) is null ? LabNetwork.Normalize(shown.Trim()) : shown.Trim(), kept, StringComparison.Ordinal))
                {
                    problems.Add(locked);
                    continue;
                }

                final.Add((machine.Name, kept));
                if (kept != machine.Address)
                    proposed.Add(new MachineAddress { Key = machine.Key, Address = kept });
                continue;
            }

            if (LabNetwork.CheckAddress(subnet, address) is { } problem)
            {
                problems.Add(machine.Name + ": " + problem);
                continue;
            }

            address = LabNetwork.Normalize(address);
            final.Add((machine.Name, address));
            if (address != machine.Address)
                proposed.Add(new MachineAddress { Key = machine.Key, Address = address });
        }

        problems.AddRange(final
            .GroupBy(item => item.Address, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key + " is used by " + string.Join(" and ", group.Select(item => item.Name)) + "."));
        if (problems.Count > 0)
            return problems;

        project.MachineAddresses = proposed;
        return [];
    }

    /// <summary>The problem with one name, or null when it is a valid computer name.</summary>
    public static string? Check(string name)
    {
        if (name.Length == 0)
            return "Type a name.";
        if (name.Length > MaxLength)
            return name + " is longer than " + MaxLength + " characters.";
        if (!name.All(ch => ch is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-'))
            return name + " may use only letters, digits and hyphens.";
        if (name.StartsWith('-') || name.EndsWith('-'))
            return name + " cannot start or end with a hyphen.";
        if (name.All(char.IsAsciiDigit))
            return name + " cannot be only digits.";
        return null;
    }

    /// <summary>
    /// Replaces the project's names with the given ones, by machine key. An empty name, or one equal to the
    /// suggestion, is not kept.
    /// Returns the problems and changes nothing when there are any.
    /// </summary>
    public static IReadOnlyList<string> Apply(LabProject project, IReadOnlyDictionary<string, string> namesByKey)
    {
        var suggested = LabInventory.Plan(DesignAnswers.Latest(project.Answers));
        var problems = new List<string>();
        var proposed = new List<MachineName>();
        foreach (var machine in suggested.Machines.Where(machine => machine.Source == MachineSource.Build))
        {
            // An empty box means the suggestion.
            var name = (namesByKey.TryGetValue(machine.Key, out var typed)
                    ? string.IsNullOrWhiteSpace(typed) ? machine.Name : typed
                    : project.MachineNames.LastOrDefault(item => item.Key == machine.Key)?.Name ?? machine.Name)
                .Trim().ToUpperInvariant();
            var current = project.MachineNames.LastOrDefault(item => item.Key == machine.Key)?.Name ?? machine.Name;
            if (NameLock(project, machine with { Name = current }) is { } locked && !string.Equals(name, current, StringComparison.OrdinalIgnoreCase))
                problems.Add(locked);
            else if (Check(name) is { } problem)
                problems.Add(problem);
            else if (name != machine.Name)
                proposed.Add(new MachineName { Key = machine.Key, Name = name });
        }

        var final = LabInventory.Plan(DesignAnswers.Latest(project.Answers), proposed);
        problems.AddRange(final.Machines
            .Where(machine => machine.Source == MachineSource.Build)
            .GroupBy(machine => machine.Name, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key + " is used for more than one machine."));
        if (problems.Count > 0)
            return problems;

        // Only the machines the design shows now keep a name, so a hidden machine's old name cannot clash later.
        project.MachineNames = proposed;
        return [];
    }
}
