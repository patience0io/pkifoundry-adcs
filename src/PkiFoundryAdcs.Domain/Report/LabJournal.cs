namespace PkiFoundryAdcs.Domain;

/// <summary>One line of the lab journal, in the order things were saved.</summary>
public sealed class JournalEntry
{
    public required DateTimeOffset At { get; init; }

    /// <summary>Planned, Generated, Operator-attested, Checked, or Note.</summary>
    public required string Label { get; init; }

    public required string Text { get; init; }
}

/// <summary>
/// The journal is computed from the lab file. It is not a second log. Planned is the design, Generated is a script
/// Foundry copied, Operator-attested is what someone recorded, and Checked is an imported file.
/// </summary>
public static class LabJournal
{
    public const string Planned = "Planned";
    public const string Generated = "Generated";
    public const string Attested = "Operator-attested";
    public const string Checked = "Checked";

    public static IReadOnlyList<JournalEntry> Build(LabProject project, IReadOnlyList<PlannedModule> journey, bool includeNotes = true)
    {
        string Title(string moduleId) =>
            journey.FirstOrDefault(step => step.Module.Id == moduleId)?.Module.Title ?? moduleId;

        var entries = new List<(DateTimeOffset At, int Rank, JournalEntry Entry)>();
        foreach (var artifact in project.ScriptArtifacts)
        {
            var name = artifact.RelativePath.Contains('/') ? artifact.RelativePath[(artifact.RelativePath.LastIndexOf('/') + 1)..] : artifact.RelativePath;
            var replaced = artifact.SupersededAt is { } at ? " Replaced " + Stamp(at) + " UTC." : "";
            entries.Add((artifact.CopiedAt, 1, new JournalEntry
            {
                At = artifact.CopiedAt,
                Label = Generated,
                Text = "Kept " + name + " (SHA-256 " + (artifact.Sha256 ?? "not recorded") + ")." + replaced
            }));
        }

        foreach (var activity in project.Activity)
        {
            var where = string.Join(" ", new[] { activity.Subject, activity.Step }.Where(part => part.Length > 0));
            entries.Add((activity.At, 2, new JournalEntry
            {
                At = activity.At,
                Label = Attested,
                Text = activity.Outcome + (where.Length == 0 ? "" : " — " + where) + (activity.Detail is { Length: > 0 } detail ? " (" + detail + ")" : "") + "."
            }));
        }

        foreach (var observation in project.Observations)
        {
            var replaced = observation.SupersededAt is { } at ? " Replaced " + Stamp(at) + " UTC." : "";
            entries.Add((observation.ObservedAt, 3, new JournalEntry
            {
                At = observation.ObservedAt,
                Label = Checked,
                Text = ObservationStore.Describe(observation)
                    + (observation.Synthetic ? ", synthetic" : "")
                    + ", status " + (observation.Status ?? "not evaluated")
                    + (observation.Sha256 is { Length: > 0 } hash ? ", SHA-256 " + hash : "")
                    + "." + replaced
            }));
        }

        foreach (var progress in project.ModuleProgress)
        {
            if (progress.Mark == ModuleMark.Satisfied && progress.Design.Count > 0)
            {
                entries.Add((progress.At, 0, new JournalEntry
                {
                    At = progress.At,
                    Label = Planned,
                    Text = "Design when " + Title(progress.ModuleId) + " was recorded: " + progress.Design.Count + " answers."
                }));
            }

            var note = includeNotes && progress.Note is { Length: > 0 } written ? " Note: " + written : "";
            var ratified = progress.Ratification is { } r ? " " + LabRatification.Describe(r) + "." : "";
            entries.Add((progress.At, progress.Mark == ModuleMark.Satisfied ? 4 : 5, new JournalEntry
            {
                At = progress.At,
                Label = Attested,
                Text = progress.Mark == ModuleMark.Satisfied
                    ? "Recorded " + Title(progress.ModuleId) + "." + ratified + note
                    : progress.Mark == ModuleMark.InPlace
                    ? Title(progress.ModuleId) + ": " + LabInPlace.Label.ToLowerInvariant() + ". Foundry did not check it."
                    : "Reopened " + Title(progress.ModuleId) + (progress.Reason is { Length: > 0 } reason ? ": " + reason : "") + "."
            }));
        }

        if (project.EnvironmentPrep is { } prep && (prep.Media.Count > 0 || prep.CompletedChecks.Count > 0))
        {
            var parts = new List<string>();
            if (prep.CompletedChecks.Count > 0)
                parts.Add(prep.CompletedChecks.Count + " preparation check(s) marked");
            if (prep.Media.Count > 0)
                parts.Add(prep.Media.Count + " media/template provenance item(s) documented");
            entries.Add((prep.UpdatedAt, 2, new JournalEntry
            {
                At = prep.UpdatedAt,
                Label = Attested,
                Text = "Lab environment preparation (" + LabEnvironment.HostingInfo(LabEnvironment.Hosting(project)).ShortTitle
                    + ", " + LabEnvironment.ConnectivityInfo(LabEnvironment.Connectivity(project)).ShortTitle + "): "
                    + string.Join(", ", parts) + "."
            }));
        }

        foreach (var ceremony in project.Ceremonies)
        {
            var details = new List<string>();
            if (ceremony.ProtectionMode is { Length: > 0 })
                details.Add("Mode: " + LabCeremony.DescribeMode(ceremony) + " (" + LabCeremony.MechanismInfo(LabCeremony.EffectiveMechanism(ceremony)).Title + ")");
            if (ceremony.People.Count > 0)
                details.Add(string.Join(", ", ceremony.People.Select(person => person.Name + " (" + person.Role + ")")));
            if (ceremony.Envelopes.Count > 0)
                details.Add(ceremony.Envelopes.Count + (ceremony.Envelopes.Count == 1 ? " sealed envelope" : " sealed envelopes"));
            if (ceremony.CustodyTransfers.Count > 0)
                details.Add(ceremony.CustodyTransfers.Count + (ceremony.CustodyTransfers.Count == 1 ? " custody transfer" : " custody transfers"));
            if (ceremony.Recovery?.ExerciseStatus is { Length: > 0 } status && status != LabCeremony.ExerciseNotRun)
                details.Add("recovery exercise " + LabCeremony.ExerciseStatusLabel(status).ToLowerInvariant());
            var summary = details.Count == 0 ? "" : " " + string.Join(". ", details) + ".";
            entries.Add((ceremony.RecordedAt, 6, new JournalEntry
            {
                At = ceremony.RecordedAt,
                Label = Attested,
                Text = LabCeremony.Title(ceremony.Kind) + " on " + Title(ceremony.ModuleId) + "." + summary
            }));
        }

        foreach (var note in includeNotes ? project.Notes : [])
        {
            var on = note.ModuleId.Length == 0 ? "the lab" : Title(note.ModuleId);
            void Line(DateTimeOffset at, string text) =>
                entries.Add((at, 6, new JournalEntry { At = at, Label = LabNotes.JournalLabel, Text = text }));
            var where = LabNotes.Where(note) is { Length: > 0 } place ? " (" + place + ")" : "";
            Line(note.At, (note.Issue ? "Issue" : "Note") + " on " + on + where + LabNotes.By(note.Author)
                + (note.IsRemoved ? ", text removed." : ": " + OneLine(note.Text)));
            if (note is { ClosedAt: { } closed, IsRemoved: false })
                Line(closed, (note.Accepted ? "Issue accepted as an exception on " : "Issue resolved on ") + on + LabNotes.By(note.ClosedBy) + ": " + OneLine(note.Resolution));
            if (note.RemovedAt is { } removed)
                Line(removed, "Removed the text of " + (note.Issue ? "an issue on " : "a note on ") + on + LabNotes.By(note.RemovedBy) + ".");
        }

        foreach (var entry in project.Seals)
        {
            entries.Add((entry.At, 4, new JournalEntry
            {
                At = entry.At,
                Label = Attested,
                Text = LabSeals.Describe(entry, Title)
            }));
        }

        return entries
            .OrderBy(item => item.At)
            .ThenBy(item => item.Rank)
            .Select(item => item.Entry)
            .ToList();
    }

    private static string OneLine(string? text) => (text ?? "").Replace("\n", " / ", StringComparison.Ordinal);

    public static string Stamp(DateTimeOffset at) =>
        at.ToUniversalTime().ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
}
