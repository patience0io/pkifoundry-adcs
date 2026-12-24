using System.Reflection;

namespace PkiFoundryAdcs.Domain;

/// <summary>A short, read-only summary of a lab file, for choosing which lab to open.</summary>
public sealed record ProjectOverview(
    string Name,
    string? Preset,
    string Organization,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string? SavedWith,
    int Recorded,
    int Steps,
    string? CurrentStep,
    bool Synthetic,
    IReadOnlyList<(string Label, string Value)> Facts)
{
    /// <summary>Every step is recorded or in place.</summary>
    public bool Finished => Steps > 0 && Recorded == Steps;

    /// <summary>The time between the entries in its record, without breaks over an hour.</summary>
    public string? CreatedWith { get; init; }
    public TimeSpan? Worked { get; init; }
}

public static class ProjectOverviews
{
    /// <summary>The version of PKI Foundry for AD CS that writes lab files, such as 0.5.0.</summary>
    public static string AppVersion { get; } = typeof(LabProject).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? typeof(LabProject).Assembly.GetName().Version?.ToString(3)
        ?? "unknown";

    /// <param name="label">Turns a question id and an answer value into the label the design page shows.</param>
    public static ProjectOverview Summarize(LabProject project, JourneyCatalog catalog, Func<string, string, string> label)
    {
        // The steps the lab lists, in its order, so the counts and the next step match the open lab.
        var plan = LabStops.Walk(JourneyPlanner.Plan(catalog, project));
        var answers = DesignAnswers.Latest(project.Answers);
        var parts = LabStops.Parts(plan, answers);
        var current = plan.FirstOrDefault(item => item.Availability == ModuleAvailability.Active)?.Module.Title;
        var facts = new List<(string Label, string Value)>();

        void Answer(string title, string questionId)
        {
            if (DesignAnswers.Value(project, questionId) is { Length: > 0 } value)
                facts.Add((title, label(questionId, value)));
        }

        facts.Add(("Goal", LabGoals.ById(LabGoals.Of(answers)).Title));
        if (LabScenarios.Of(answers) is { } scenario)
            facts.Add(("Started from", scenario.Title));
        if (parts.Count > 0)
            facts.Add(("Stopping points", LabStops.Describe(parts)));
        if (LabTimes.Worked(project) is { } worked)
            facts.Add((parts.Count > 0 && parts.All(part => part.Reached) ? "Time taken" : "Time so far", LabRootCeremony.Duration(worked) + ", without breaks over an hour"));
        Answer("Hierarchy", DesignAnswers.QuestionHierarchy);
        Answer("Key algorithm", DesignAnswers.QuestionAlgorithm);
        Answer("Revocation", DesignAnswers.QuestionRevocation);
        Answer("VM build", DesignAnswers.QuestionVmBuild);
        var inventory = LabInventory.Plan(project);
        if (inventory.ToBuild.Count > 0)
            facts.Add(("Servers", inventory.ToBuild.Count + ": " + string.Join(", ", inventory.ToBuild.Select(machine => machine.Name))));
        if (inventory.Subnet is { } subnet && project.Answers.Any(answer => answer.QuestionId == DesignAnswers.QuestionHierarchy))
            facts.Add(("Lab network", subnet.Cidr));
        if (DirectoryTarget.Domain(project) is { Length: > 0 } domain)
            facts.Add(("Lab domain", domain));
        if (inventory.ToRead.Count > 0)
        {
            var read = inventory.ToRead.Count(machine => ObservationStore.CurrentReadinessFor(project, machine, inventory.Machines) is not null);
            var readiness = read + " of " + inventory.ToRead.Count + " servers imported";
            if (read == 0 && ObservationStore.Assumed(project))
                readiness = "assumed, none imported";
            facts.Add(("Readiness", readiness));
            if (ObservationStore.CheckAssumed(project)
                && project.Observations.All(item => item.ModuleId != ObservationStore.DirectoryCheckModule))
                facts.Add(("Directory check", "assumed, not imported"));
        }

        if (LabInPlace.All(plan) is { Count: > 0 } inPlace)
            facts.Add(("In place, not checked", string.Join(", ", inPlace.Select(module => module.Title))));

        var scripts = project.ScriptArtifacts.Count(item => item.SupersededAt is null);
        if (scripts > 0)
            facts.Add(("Scripts kept", scripts.ToString(System.Globalization.CultureInfo.InvariantCulture)));

        if (LabNotes.OpenIssues(project).Count is > 0 and var open)
            facts.Add(("Open issues", open.ToString(System.Globalization.CultureInfo.InvariantCulture)));

        var synthetic = project.Observations.Any(item => item.Synthetic);
        return new ProjectOverview(
            project.Name,
            DesignAnswers.Value(project, LabPresets.Question),
            project.Organization,
            project.CreatedAt,
            project.UpdatedAt,
            project.SavedWith,
            plan.Count(item => item.Availability is ModuleAvailability.Recorded or ModuleAvailability.InPlace),
            plan.Count,
            current,
            synthetic,
            facts)
        {
            CreatedWith = project.CreatedWith,
            Worked = LabTimes.Worked(project)
        };
    }

    /// <summary>A short time for a list, such as "today 14:05", "yesterday 09:12" or "12 Dec 2026".</summary>
    public static string When(DateTimeOffset at, DateTimeOffset now)
    {
        var local = at.ToLocalTime();
        var today = now.ToLocalTime().Date;
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        if (local.Date == today)
            return "today " + local.ToString("t", culture);
        if (local.Date == today.AddDays(-1))
            return "yesterday " + local.ToString("t", culture);
        return local.ToString("d MMM yyyy", culture);
    }
}
