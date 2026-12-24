namespace PkiFoundryAdcs.Domain;

/// <summary>
/// What must be true before a person can record a step. Recording stays a human act;
/// a gate only refuses a record that the project's own evidence or answers contradict.
/// </summary>
public static class StepGates
{
    public static IReadOnlyList<string> Check(LabProject project, string moduleId) => Check(project, moduleId, witness: true);

    /// <summary>The gate, with or without the witness: without, it is what must be true before a witness is asked for.</summary>
    public static IReadOnlyList<string> Check(LabProject project, string moduleId, bool witness)
    {
        var baseErrors = moduleId switch
        {
            "lab-boundary" => DesignSections.Missing(project, DesignSections.Boundary),
            "design-choices" => Design(project),
            "lab-server-readiness" => Readiness(project),
            "lab-directory-check" => DirectoryCheck(project),
            LabJoin.Module => LabJoin.Missing(project),
            LabCa.EnterpriseRoot or LabCa.Root or LabCa.Enterprise or LabCa.Root2 or LabCa.Enterprise2
                or LabCa.Root3 or LabCa.Enterprise3 => LabCa.Missing(project, moduleId),
            _ => Array.Empty<string>()
        };
        var ratification = witness
            ? LabRatification.Gate(project, moduleId).Concat(LabSeals.Gate(project, moduleId)).ToList()
            : LabSeals.OrderGate(project, moduleId).ToList();
        if (ratification.Count == 0)
            return baseErrors;
        if (baseErrors.Count == 0)
            return ratification;
        return baseErrors.Concat(ratification).ToList();
    }

    private static IReadOnlyList<string> Design(LabProject project)
    {
        return DesignSections.All
            .SelectMany(section => DesignSections.Missing(project, section))
            .ToList();
    }

    private static IReadOnlyList<string> Readiness(LabProject project)
    {
        var rows = project.Observations.Where(item => item.ModuleId == ObservationStore.ReadinessModule && ObservationStore.IsCurrent(item)).ToList();
        var errors = new List<string>();
        foreach (var row in rows)
        {
            // CA-specific blockers are enforced on the corresponding CA, never waived by the shared collection step.
            if (project.Hardened != null && CaPreflight.Applies(project) && row.Role is "root-ca" or "enterprise-ca")
                continue;
            if (row.Status is null)
                errors.Add(ObservationStore.Describe(row) + " was imported before Foundry evaluated observations. Import it again.");
            errors.AddRange(row.Blockers);
        }

        if (errors.Count > 0)
            return errors;
        if (rows.Count == 0 && !ObservationStore.Assumed(project))
        {
            return
            [
                "Import at least one server readiness observation before you record this step. Run Get-LabServerReadiness.ps1 on each lab server, then use Import observation. Or skip collection if you cannot get a file back yet and want to assume the servers match the design."
            ];
        }

        return errors;
    }

    private static IReadOnlyList<string> DirectoryCheck(LabProject project)
    {
        var row = project.Observations.LastOrDefault(item => item.ModuleId == ObservationStore.DirectoryCheckModule && ObservationStore.IsCurrent(item));
        if (row is null)
        {
            if (ObservationStore.CheckAssumed(project))
                return [];
            return
            [
                "Import the directory check JSON before you record this step. Run Get-LabDirectoryCheck.ps1 on the new domain controller, then use Import observation. Or skip the check if you cannot get a file back yet and want to assume the domain matches the target."
            ];
        }

        if (row.Status is null)
            return ["The directory check was imported before Foundry evaluated observations. Import it again."];

        var errors = new List<string>(row.Blockers);
        var domain = DirectoryTarget.Domain(project);
        if (!string.Equals(row.TargetDomain, domain, StringComparison.OrdinalIgnoreCase))
        {
            errors.Add("The imported check compared the forest with " + (row.TargetDomain ?? "(unknown)")
                + ", but the directory target is now " + (domain ?? "(not set)")
                + ". Run the check again with the current target file.");
        }

        return errors;
    }
}
