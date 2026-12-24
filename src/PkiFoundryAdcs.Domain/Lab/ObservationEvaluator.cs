namespace PkiFoundryAdcs.Domain;

public sealed record ObservationAssessment(IReadOnlyList<string> Blockers, IReadOnlyList<string> Notes);

/// <summary>
/// What the design says about the server a readiness file came from, so the notes can tell expected from unexpected:
/// whether the design keeps it offline, and whether its domain exists yet. Null outside a lab project.
/// </summary>
/// <param name="ForestMode">The lab's directory answer: new (this lab builds the forest), existing, none, or null when unanswered.</param>
/// <param name="Domain">The lab domain's name, or null when not answered yet.</param>
/// <param name="ForestExists">The lab's own forest is there: its step is recorded, or stated as in place.</param>
public sealed record ReadinessContext(bool Offline, string? ForestMode, string? Domain, bool ForestExists = false)
{
    public static ReadinessContext? For(LabProject? project, ServerReadinessDocument document)
    {
        if (project is null)
            return null;
        var plan = LabInventory.Plan(project);
        var name = document.Server?.ComputerName ?? document.Collector.ComputerName;
        var machine = plan.Machines.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase))
            ?? plan.Machines.FirstOrDefault(item => item.ReadinessRole == document.IntendedRole);
        return new ReadinessContext(machine?.Offline == true, JourneyPlanner.ForestMode(project), DirectoryTarget.Domain(project), LabInPlace.ForestExists(project));
    }

    /// <summary>The lab builds a new forest, so no member can join a domain until its domain controller is promoted.</summary>
    public bool DomainLater => ForestMode == JourneyPlanner.ForestNew && !ForestExists;

    public bool NoDirectory => ForestMode == JourneyPlanner.ForestNone;

    public string DomainName => string.IsNullOrWhiteSpace(Domain) ? "the lab domain" : Domain;
}

/// <summary>
/// Turns an imported observation into explainable blockers and notes. A blocker is a fact that
/// contradicts what the next script needs, so the step cannot be recorded. A note is worth
/// reading but does not stop the step. The evaluation is computed by product code from the
/// imported file. It is not a decision.
/// </summary>
public static class ObservationEvaluator
{
    public const long MinimumFreeBytes = 10L * 1024 * 1024 * 1024;

    /// <param name="context">What the design says about this server. Without it, the notes are the general ones.</param>
    public static ObservationAssessment Readiness(ServerReadinessDocument document, ReadinessContext? context = null)
    {
        var blockers = new List<string>();
        var notes = new List<string>();
        var who = Who(document.Server?.ComputerName ?? document.Collector.ComputerName, ObservationStore.RoleLabel(document.IntendedRole));
        if (document.Status == CollectionStatus.Failed || document.Server is not { } server)
        {
            blockers.Add(who + ": the readiness script did not collect server facts." + FirstError(document.Errors));
            return new ObservationAssessment(blockers, notes);
        }

        if (document.Status == CollectionStatus.Partial)
            notes.Add(who + ": collection was partial." + FirstError(document.Errors));

        var hasCaRole = server.Roles.Any(role => string.Equals(role, "AD-Certificate", StringComparison.OrdinalIgnoreCase));
        switch (document.IntendedRole)
        {
            case "domain-controller" or "child-domain-controller":
                // Once the forest exists, its domain controller is in the domain, as it should be.
                var expected = context is { ForestExists: true }
                    && (document.IntendedRole == "child-domain-controller" || string.Equals(server.Domain, context.Domain, StringComparison.OrdinalIgnoreCase)
                        || context.Domain?.EndsWith("." + server.Domain, StringComparison.OrdinalIgnoreCase) == true);
                if (server.PartOfDomain && context is { ForestExists: true } && !expected)
                    blockers.Add(who + " is in " + server.Domain + ", but the design's domain is " + context.DomainName + ". Correct the design, or read the right server.");
                else if (server.PartOfDomain && !expected)
                    blockers.Add(who + " is already joined to " + server.Domain + ". " + (document.IntendedRole == "domain-controller"
                        ? "The forest script builds a new forest on a workgroup computer and refuses a joined one."
                        : "The child domain script promotes a workgroup computer and refuses a joined one."));
                if (server.Ipv4.Count > 0 && server.DnsServers.Count == 0)
                    notes.Add(who + " has no DNS server configured. After promotion it should point DNS at itself.");
                break;
            case "root-ca" or "policy-ca":
                if (server.PartOfDomain)
                    blockers.Add(who + " is joined to " + server.Domain + ". An offline CA stays in a workgroup, and the root script refuses a joined computer.");
                if (hasCaRole)
                    notes.Add(who + " already has the AD CS role installed. The root script refuses a computer where a CA is already configured.");
                break;
            case "enterprise-ca":
                // In a lab that builds its forest, the domain does not exist yet: joining comes after the domain
                // controller is promoted, so a workgroup computer here is expected, not a note.
                if (!server.PartOfDomain && context?.DomainLater != true)
                    notes.Add(who + " is not domain-joined yet. Join it to " + (context?.DomainName ?? "the lab domain") + " before the enterprise CA step.");
                if (hasCaRole)
                    notes.Add(who + " already has the AD CS role installed. The enterprise CA scripts refuse a computer where a CA is already configured.");
                break;
            case "standalone-ca":
                if (hasCaRole)
                    notes.Add(who + " already has the AD CS role installed. Check that no CA is configured before you build the issuing CA.");
                break;
            case "publication" or "ocsp" or "nps" or "jump-server" or "smtp-relay" or "member" or "client":
                if (!server.PartOfDomain && context is null)
                    notes.Add(who + " is not domain-joined. Join it to the lab domain if the design uses AD.");
                else if (!server.PartOfDomain && context is { DomainLater: false, NoDirectory: false })
                    notes.Add(who + " is not domain-joined. Join it to " + context.DomainName + " before its role step.");
                if (document.IntendedRole == "jump-server" && string.Equals(server.InstallationType, "Server Core", StringComparison.OrdinalIgnoreCase))
                    notes.Add(who + " is Server Core, but the Tier 0 PKI jump server expects Desktop Experience so certsrv.msc, certtmpl.msc, and pkiview.msc are available.");
                break;
        }

        // An offline server is expected to have no address; one that has one is on a network it should not be on.
        if (context?.Offline == true && server.Ipv4.Count > 0)
            notes.Add(who + " is offline in the design, but reported " + string.Join(", ", server.Ipv4) + ". Disconnect its network adapter so it has no network.");
        else if (context?.Offline != true && server.Ipv4.Count == 0)
            notes.Add(who + " reported no IPv4 address.");
        if (!string.Equals(server.TimeService, "Running", StringComparison.OrdinalIgnoreCase))
            notes.Add(who + ": Windows Time is " + server.TimeService + ". Kerberos and certificate validity depend on a correct clock.");
        if (server.SystemDriveFreeBytes < MinimumFreeBytes)
            notes.Add(who + " has less than 10 GB free on the system drive.");

        return new ObservationAssessment(blockers, notes);
    }

    /// <summary>
    /// Compares a readiness file with the inventory: the computer name, the planned fixed address, and the lab DNS
    /// server. Each difference is a note, not a blocker: the person may have chosen differently on purpose.
    /// </summary>
    public static IReadOnlyList<string> AgainstPlan(ServerReadinessDocument document, LabInventoryPlan plan)
    {
        var notes = new List<string>();
        if (document.Server is not { } server)
            return notes;
        // A lab can have two servers with one role, such as a root CA per hierarchy: the file belongs to the one it names.
        var peers = plan.ToBuild.Where(item => item.ReadinessRole == document.IntendedRole).ToList();
        var machine = peers.FirstOrDefault(item => string.Equals(item.Name, server.ComputerName.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? peers.FirstOrDefault();
        if (machine is null)
            return notes;

        var who = Who(server.ComputerName, ObservationStore.RoleLabel(document.IntendedRole));
        if (!string.Equals(server.ComputerName.Trim(), machine.Name, StringComparison.OrdinalIgnoreCase))
        {
            if (peers.Count > 1)
            {
                // Which of them it is cannot be told, so its address is not compared with either.
                notes.Add(who + " is named " + server.ComputerName + ", but the inventory names no " + ObservationStore.RoleLabel(document.IntendedRole) + " that way. It names "
                    + string.Join(" and ", peers.Select(item => item.Name)) + ". Rename the computer to the one it is, or rename it in the inventory, before the CA and domain steps.");
                return notes;
            }

            notes.Add(who + " is named " + server.ComputerName + ", but the inventory names it " + machine.Name + ". Rename the computer, or rename it in the inventory, before the CA and domain steps.");
        }
        if (machine.Address is { } planned && !server.Ipv4.Contains(planned, StringComparer.Ordinal))
            notes.Add(who + " reported " + (server.Ipv4.Count == 0 ? "no IPv4 address" : string.Join(", ", server.Ipv4)) + ", not its planned fixed address " + planned + ".");
        if (machine.Address is not null && plan.DnsServer is { } dns && !server.DnsServers.Contains(dns, StringComparer.Ordinal))
            notes.Add(who + " does not use the lab DNS server " + dns + ".");
        return notes;
    }

    /// <summary>
    /// Compares a CA's readiness file with where the design puts its key: whether Windows has the provider, whether a
    /// TPM can hold the key, and whether a hardware provider is installed that the design does not use. Each is a note.
    /// A file from before the script listed key providers adds nothing.
    /// </summary>
    public static IReadOnlyList<string> AgainstKeyStorage(ServerReadinessDocument document, LabInventoryPlan plan,
        IReadOnlyDictionary<string, string> answers, LabProject? project = null)
    {
        var notes = new List<string>();
        if (document.Server is not { KeyProviders: { } providers } server)
            return notes;
        var peers = plan.ToBuild.Where(item => item.ReadinessRole == document.IntendedRole).ToList();
        var machine = peers.FirstOrDefault(item => string.Equals(item.Name, server.ComputerName.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? (peers.Count == 1 ? peers[0] : null);
        if (machine is null || LabKeyStorage.AlgorithmFor(answers, machine.Key) is not { } algorithm)
            return notes;
        var provider = machine.KeyProvider?.Name ?? (project?.Hardened is null ? LabKeyStorage.NameFor(answers, algorithm)
            : HardenedLab.ProviderNameForMachine(project, machine.Key, algorithm));
        if (string.IsNullOrWhiteSpace(provider))
            return notes;

        var who = Who(server.ComputerName, ObservationStore.RoleLabel(document.IntendedRole));
        var listed = providers.Any(item => string.Equals(item.Name, provider, StringComparison.OrdinalIgnoreCase));
        if (string.Equals(provider, LabKeyStorage.TpmName, StringComparison.OrdinalIgnoreCase))
        {
            if (!string.Equals(machine.Name, server.ComputerName.Trim(), StringComparison.OrdinalIgnoreCase))
                return notes;
            if (LabKeyStorage.TpmSupport(algorithm, server.Tpm) == false)
                notes.Add(LabKeyStorage.TpmMismatch(who, algorithm, server.Tpm));
            else if (server.Tpm is not { Available: true } tpm)
                notes.Add(who + " has no TPM that answers, and the design creates its " + algorithm + " key in the " + LabKeyStorage.TpmName
                    + ". Turn on the VM's virtual TPM, or the computer's TPM, and read it again.");
            else if (LabKeyStorage.TpmSupport(algorithm, tpm) is null)
                notes.Add(who + " has not reported limits for " + algorithm + ". TPM compatibility is pending. Repeat readiness on this CA.");
        }
        else if (!listed && !LabKeyStorage.IsBuiltInSoftware(provider))
        {
            notes.Add(who + " does not have " + provider + " yet. Install it before the Key storage step: the CA install creates the " + algorithm + " key there.");
        }

        // A hardware provider the design does not use, such as an HSM's KSP on a CA whose key stays in software.
        if (LabKeyStorage.IsBuiltInSoftware(provider))
        {
            var hardware = providers
                .Where(item => CspKspCatalog.Classify(item.Name) == LabKeyStorage.Custom)
                .Select(item => item.Name)
                .ToList();
            if (hardware.Count > 0)
                notes.Add(who + " has " + string.Join(" and ", hardware) + " installed, which the provider catalog lists as an HSM, but the design keeps this CA's key in the " + provider + ".");
        }

        return notes;
    }

    public static ObservationAssessment DirectoryCheck(DirectoryCheckDocument document)
    {
        var blockers = new List<string>();
        var notes = new List<string>();
        var target = document.Target.DomainFqdn;
        if (document.Status == CollectionStatus.Failed)
        {
            blockers.Add("The directory check script stopped before it finished." + FirstError(document.Errors));
            return new ObservationAssessment(blockers, notes);
        }

        if (document.Status == CollectionStatus.Partial)
            notes.Add("Collection was partial." + FirstError(document.Errors));
        if (!document.Checks.DomainNameMatches)
            blockers.Add("The live domain is not " + target + ", the domain in the target.");
        if (!document.Checks.DnsInstalled)
            blockers.Add("DNS is not installed on " + document.Collector.ComputerName + ".");
        if (!document.Checks.IsDomainController)
            blockers.Add(document.Collector.ComputerName + " is not a domain controller. Run the check on the new domain controller.");
        if (document.Checks.Tier0OuPresent == false)
            notes.Add("OU=Tier0,OU=Admin is not there yet. The optional Tier 0 baseline has not run, or did not finish.");
        if (document.Checks.Tier0AdminPresent == false)
            notes.Add("The Tier 0 admin account is not there yet.");

        return new ObservationAssessment(blockers, notes);
    }

    private static string Who(string computer, string role) =>
        string.IsNullOrWhiteSpace(role) ? computer : computer + " (" + role + ")";

    private static string FirstError(IReadOnlyList<string> errors) =>
        errors.Count == 0 ? "" : " " + errors[0];
}
