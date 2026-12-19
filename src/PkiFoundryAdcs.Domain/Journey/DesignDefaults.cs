namespace PkiFoundryAdcs.Domain;

/// <summary>
/// Fills a design's unanswered questions with the lab defaults, such as Windows Server 2025 and ML-DSA, so
/// the design page starts from a working design instead of "Not answered". The person changes what they want.
/// </summary>
public static class DesignDefaults
{
    public const string Provenance = "default";

    /// <summary>
    /// Adds the lab default for each visible, unanswered question, in catalog order, so an answer that shows another
    /// question (the VM build shows the uplink) counts. A retired answer, such as "Choose for me", becomes the default, and
    /// an earlier default the person never changed follows a changed default, such as an older lab domain name.
    /// A recorded design is left alone: filling it would change what the person recorded. True when anything changed.
    /// </summary>
    public static bool Apply(LabProject project, Catalog catalog, DateTimeOffset now)
    {
        if (JourneyPlanner.RecordedIds(project).Contains("design-choices"))
            return false;

        var changed = false;
        // A lab builds its own forest unless the person says otherwise. The forest choice is not a catalog question.
        if (JourneyPlanner.ForestMode(project) is null)
        {
            project.Answers.Add(new Answer { QuestionId = JourneyPlanner.QuestionForest, Value = JourneyPlanner.ForestNew, Provenance = Provenance, AnsweredAt = now });
            changed = true;
        }

        var answers = DesignAnswers.Latest(project.Answers).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        foreach (var question in catalog.Questions)
        {
            if (CatalogInterpreter.Default(question, answers) is not { } value || !CatalogInterpreter.IsVisible(question, answers))
                continue;
            // A default another answer rules out, such as the Hyper-V transfer disk for VMs built elsewhere, is not
            // filled in: the person picks one of the options that are left.
            if (question.Options.FirstOrDefault(option => option.Value == value) is { } defaultOption
                && CatalogInterpreter.Unavailable(defaultOption, answers) is not null)
                continue;
            if (answers.TryGetValue(question.Id, out var current)
                && question.Options.FirstOrDefault(option => option.Value == current) is not { Retired: true }
                && !(current != value && LatestProvenance(project, question.Id) == Provenance))
                continue;

            project.Answers.RemoveAll(answer => answer.QuestionId == question.Id);
            project.Answers.Add(new Answer { QuestionId = question.Id, Value = value, Provenance = Provenance, AnsweredAt = now });
            answers[question.Id] = value;
            changed = true;
        }

        return changed;
    }

    private static string? LatestProvenance(LabProject project, string questionId) =>
        project.Answers.LastOrDefault(answer => answer.QuestionId == questionId)?.Provenance;
}
