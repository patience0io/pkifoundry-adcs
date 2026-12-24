namespace PkiFoundryAdcs.Domain;

/// <summary>What the imported files say about a step the person stated is in place.</summary>
/// <param name="Agrees">True when a file confirms it, false when a file contradicts it, null when no file says.</param>
public sealed record InPlaceEvidence(bool? Agrees, string Text);

/// <summary>
/// Foundation steps the person did not need, because the servers, the domain or the joins were there already (ADR 035).
/// "In place" lets later steps open. It is not a record: nothing was done here, and it earns no evidence.
/// </summary>
public static class LabInPlace
{
    public const string NewForest = "lab-ad-ds-dns";

    public const string ChildDomain = "lab-child-domain";

    /// <summary>The label every report and page uses, so the state always reads the same.</summary>
    public const string Label = "In place, stated by you";

    /// <summary>Why a step opened again when the person took the statement back.</summary>
    public const string TakenBack = "It is no longer stated as in place.";

    /// <summary>CA, publishing, key and ceremony steps can never be marked this way.</summary>
    public static bool Can(string moduleId) => moduleId is "lab-vms" or LabVmware.Module or NewForest or ChildDomain
        or ObservationStore.DirectoryCheckModule or LabJoin.Module;

    public static bool Is(LabProject project, string moduleId) =>
        JourneyPlanner.LatestProgress(project, moduleId) is { Mark: ModuleMark.InPlace };

    /// <summary>True when the lab's own forest exists: its step is recorded, or it was there already.</summary>
    public static bool ForestExists(LabProject project) => JourneyPlanner.SettledIds(project).Contains(NewForest);

    /// <summary>What "in place" means for this step, for the button that states it.</summary>
    public static string Meaning(string moduleId) => moduleId switch
    {
        "lab-vms" or LabVmware.Module => "The servers in the inventory exist already, with these names. Foundry gives no commands to build them.",
        NewForest => "The lab domain exists already. Foundry gives no command to create it.",
        ChildDomain => "The child domain exists already.",
        ObservationStore.DirectoryCheckModule => "The domain matches the design. You did not run the check.",
        _ => "Every server that needs the domain is a member already."
    };

    /// <summary>States that a step is in place. Returns what is wrong, or nothing.</summary>
    public static IReadOnlyList<string> State(JourneyCatalog catalog, LabProject project, string moduleId, DateTimeOffset now)
    {
        if (!Can(moduleId))
            return ["Only the servers, the domain and the joins can be in place already. Foundry needs a record of every other step."];
        var journey = JourneyPlanner.Plan(catalog, project);
        if (journey.FirstOrDefault(item => item.Module.Id == moduleId) is not { } planned)
            return ["That step is not part of this journey."];
        if (planned.Availability is ModuleAvailability.Recorded)
            return ["That step is already recorded."];
        if (planned.Availability is ModuleAvailability.InPlace)
            return [];
        // The isolation statement and the design come first for every build step. So does a ceremony's charter.
        var first = journey.Where(item => item.Module.Id is "lab-boundary" or "design-choices" or LabSeals.Charter
            && (item.Module.Id != LabSeals.Charter || LabSeals.Covers(project, moduleId))
            && item.Availability != ModuleAvailability.Recorded).Select(item => item.Module.Id).ToList();
        if (first.Count > 0)
            return ["Record " + JourneyPlanner.WaitingTitles(catalog, DesignAnswers.Latest(project.Answers), first) + " first."];
        if (LabSeals.Covers(project, moduleId) && LabSeals.IsSealed(project, LabSeals.Closeout))
            return ["The ceremony is closed, so this lab is read-only."];

        project.ModuleProgress.Add(new ModuleProgress { ModuleId = moduleId, Mark = ModuleMark.InPlace, At = now });
        project.UpdatedAt = now;
        return [];
    }

    /// <summary>Takes the statement back. The step opens again.</summary>
    public static void Clear(LabProject project, string moduleId, DateTimeOffset now)
    {
        if (!Is(project, moduleId))
            return;
        project.ModuleProgress.Add(new ModuleProgress { ModuleId = moduleId, Mark = ModuleMark.Open, At = now, Reason = TakenBack });
        project.UpdatedAt = now;
    }

    /// <summary>The steps stated as in place now, in journey order.</summary>
    public static IReadOnlyList<JourneyModule> All(IEnumerable<PlannedModule> journey) =>
        journey.Where(item => item.Availability == ModuleAvailability.InPlace).Select(item => item.Module).ToList();

    /// <summary>Compares the statement with the readiness and directory files imported so far.</summary>
    public static InPlaceEvidence Evidence(LabProject project, string moduleId)
    {
        var plan = LabInventory.Plan(project);
        var domain = DirectoryTarget.Domain(project);
        Observation? Read(LabMachine machine) => ObservationStore.ExactReadinessFor(project, machine);

        switch (moduleId)
        {
            case "lab-vms" or LabVmware.Module:
                var read = plan.ToRead.Where(machine => Read(machine) is not null).Select(machine => machine.Name).ToList();
                return read.Count == 0
                    ? new(null, "No readiness file has been imported, so nothing confirms it yet.")
                    : new(read.Count == plan.ToRead.Count ? true : null,
                        "Readiness files confirm " + read.Count + " of " + plan.ToRead.Count + " servers: " + string.Join(", ", read) + ".");

            case LabJoin.Module:
                var members = LabJoin.ToJoin(plan);
                var joined = members.Where(machine => LabJoin.Observed(project, machine) is not null).ToList();
                var apart = members.Where(machine => Read(machine) is { DomainJoined: { } } row && LabJoin.Observed(project, machine) is null
                        && !(row.DomainJoined == true && row.Domain is null))
                    .Select(machine => machine.Name + (Read(machine)!.DomainJoined == true ? " (in " + Read(machine)!.Domain + ")" : " (in a workgroup)")).ToList();
                if (apart.Count > 0)
                    return new(false, "Readiness files disagree. Not in " + (domain ?? "the lab domain") + " when read: " + string.Join(", ", apart) + ".");
                return joined.Count == 0
                    ? new(null, "No readiness file shows a joined server, so nothing confirms it yet.")
                    : new(joined.Count == members.Count ? true : null,
                        "Readiness files confirm " + joined.Count + " of " + members.Count + " servers in " + domain + ": " + string.Join(", ", joined.Select(machine => machine.Name)) + ".");

            default:
                var check = project.Observations.LastOrDefault(item => item.ModuleId == ObservationStore.DirectoryCheckModule && ObservationStore.IsCurrent(item));
                if (check is not null && string.Equals(check.TargetDomain, domain, StringComparison.OrdinalIgnoreCase))
                    return check.Blockers.Count == 0
                        ? new(true, "The imported directory check confirms it.")
                        : new(false, "The imported directory check disagrees: " + string.Join(" ", check.Blockers));
                // A member of the domain shows that the domain exists, not that it matches the rest of the design.
                if (moduleId != ObservationStore.DirectoryCheckModule
                    && plan.ToBuild.FirstOrDefault(machine => LabJoin.Observed(project, machine) is not null) is { } member)
                    return new(true, member.Name + "'s readiness file shows that " + domain + " exists.");
                return new(null, "No directory check has been imported, so nothing confirms it yet.");
        }
    }
}
