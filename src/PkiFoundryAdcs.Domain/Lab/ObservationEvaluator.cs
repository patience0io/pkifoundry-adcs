namespace PkiFoundryAdcs.Domain;

public sealed record ObservationAssessment(IReadOnlyList<string> Blockers, IReadOnlyList<string> Notes);

/// <summary>
/// What the design says about the server a readiness file came from, so the notes can tell expected from unexpected:
/// whether the design keeps it offline, and whether its domain exists yet. Null outside a lab project.
/// </summary>
/// <param name="ForestMode">The lab's directory answer: new (this lab builds the forest), existing, none, or null when unanswered.</param>
/// <param name="Domain">The lab domain's name, or null when not answered yet.</param>
public sealed record ReadinessContext(bool Offline, string? ForestMode, string? Domain)
{
    public static ReadinessContext? For(LabProject? project, ServerReadinessDocument document)
    {
        if (project is null)
            return null;
        var plan = LabInventory.Plan(project);
        var name = document.Server?.ComputerName ?? document.Collector.ComputerName;
        var machine = plan.Machines.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase))
            ?? plan.Machines.FirstOrDefault(item => item.ReadinessRole == document.IntendedRole);
        return new ReadinessContext(machine?.Offline == true, JourneyPlanner.ForestMode(project), DirectoryTarget.Domain(project));
    }

    /// <summary>The lab builds a new forest, so no member can join a domain until its domain controller is promoted.</summary>
    public bool DomainLater => ForestMode == JourneyPlanner.ForestNew;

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
                if (server.PartOfDomain)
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
        var machine = plan.ToBuild.FirstOrDefault(item => item.ReadinessRole == document.IntendedRole);
        if (machine is null || document.Server is not { } server)
            return notes;

        var who = Who(server.ComputerName, ObservationStore.RoleLabel(document.IntendedRole));
        if (!string.Equals(server.ComputerName, machine.Name, StringComparison.OrdinalIgnoreCase))
            notes.Add(who + " is named " + server.ComputerName + ", but the inventory names it " + machine.Name + ". Rename the computer, or rename it in the inventory, before the CA and domain steps.");
        if (machine.Address is { } planned && !server.Ipv4.Contains(planned, StringComparer.Ordinal))
            notes.Add(who + " reported " + (server.Ipv4.Count == 0 ? "no IPv4 address" : string.Join(", ", server.Ipv4)) + ", not its planned fixed address " + planned + ".");
        if (machine.Address is not null && plan.DnsServer is { } dns && !server.DnsServers.Contains(dns, StringComparer.Ordinal))
            notes.Add(who + " does not use the lab DNS server " + dns + ".");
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
