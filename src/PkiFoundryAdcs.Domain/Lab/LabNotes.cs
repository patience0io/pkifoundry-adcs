using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace PkiFoundryAdcs.Domain;

/// <summary>
/// One note a person wrote about a step, or an issue they reported. The text never changes. An issue stays open until
/// someone writes what fixed it or accepts it as an exception. A removed note keeps its place in the thread without its text.
/// </summary>
public sealed class StepNote
{
    public string Id { get; set; } = "";

    public DateTimeOffset At { get; set; }

    /// <summary>The step, or empty for a note about the whole lab.</summary>
    public string ModuleId { get; set; } = "";

    /// <summary>The name the person gave. Not verified.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Author { get; set; }

    /// <summary>What they wrote. Null once the note is removed.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Text { get; set; }

    public bool Issue { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Machine { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? GuidePage { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Command { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? ClosedAt { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ClosedBy { get; set; }

    /// <summary>What fixed the issue, or why it was accepted.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Resolution { get; set; }

    /// <summary>The issue was not fixed. Someone accepted it as an exception.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Accepted { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? RemovedAt { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RemovedBy { get; set; }

    /// <summary>Random, so nobody can guess removed text from its hash. Removed with the text.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Salt { get; set; }

    /// <summary>The SHA-256 of the note as it was written. It stays when the text is removed, so a closeout still verifies.</summary>
    public string Sha256 { get; set; } = "";

    /// <summary>The SHA-256 of how the issue was closed.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ClosedSha256 { get; set; }

    [JsonIgnore]
    public bool IsRemoved => RemovedAt is not null;

    [JsonIgnore]
    public bool IsOpenIssue => Issue && ClosedAt is null && !IsRemoved;
}

/// <summary>Where a note was written. Foundry fills it in from the page that is open.</summary>
public sealed record NotePlace(string ModuleId, string? Machine = null, string? GuidePage = null, string? Command = null);

/// <summary>One line of a thread: a person's note, or something the lab file already recorded.</summary>
public sealed record ThreadItem(DateTimeOffset At, string ModuleId, string Who, string Text, StepNote? Note = null, bool AfterCloseout = false)
{
    public bool FromFoundry => Note is null && Who == LabNotes.Foundry;
}

/// <summary>
/// Notes and issues on any step (ADR 034). They are what people wrote. They are not evidence, they earn no points, and
/// they never stop a step from being recorded. A seal does not cover them until the ceremony closes.
/// </summary>
public static class LabNotes
{
    public const int MaxText = 2000;
    public const int MaxResolution = 1000;
    public const int MaxName = 80;
    public const string Foundry = "Foundry";
    public const string JournalLabel = "Note";
    public const string RecordedNote = "Note on the record";

    public const string NoSecrets = "Do not paste passwords, private keys or recovery secrets. Foundry looks for obvious ones, but it cannot catch them all.";

    /// <summary>The names to choose from. In a ceremony they are the participants. Empty means type any name.</summary>
    public static IReadOnlyList<string> Roster(LabProject project) =>
        LabSeals.IsOn(project) ? project.Participants.Select(person => person.Name).ToList() : [];

    public static IReadOnlyList<StepNote> OpenIssues(LabProject project, string? moduleId = null) =>
        project.Notes.Where(note => note.IsOpenIssue && (moduleId is null || note.ModuleId == moduleId)).ToList();

    /// <summary>The number on the button and in the step list: what people wrote and did not remove.</summary>
    public static int Count(LabProject project, string? moduleId = null) =>
        project.Notes.Count(note => !note.IsRemoved && (moduleId is null || note.ModuleId == moduleId))
        + project.ModuleProgress.Count(entry => entry.Note is { Length: > 0 } && (moduleId is null || entry.ModuleId == moduleId));

    /// <summary>Adds a note or an issue. Returns what is wrong, or nothing. The caller saves the lab.</summary>
    public static IReadOnlyList<string> Add(LabProject project, NotePlace place, string? text, bool issue, string? author, DateTimeOffset now)
    {
        var words = Clean(text);
        var (name, errors) = Name(project, author);
        if (words.Length == 0)
            errors.Add(issue ? "Write what went wrong." : "Write the note first.");
        if (words.Length > MaxText)
            errors.Add("A note can be " + MaxText.ToString("N0", CultureInfo.InvariantCulture) + " characters. This one has " + words.Length.ToString("N0", CultureInfo.InvariantCulture) + ".");
        if (LabCeremony.LooksLikeSecretMaterial(words))
            errors.Add("This looks like it contains a password or a private key. Take it out before you add the note.");
        if (errors.Count > 0)
            return errors;

        var note = new StepNote
        {
            Id = Guid.NewGuid().ToString("n"),
            At = now,
            ModuleId = place.ModuleId,
            Author = name,
            Text = words,
            Issue = issue,
            Machine = Blank(place.Machine),
            GuidePage = Blank(place.GuidePage),
            Command = Blank(place.Command),
            Salt = Convert.ToHexString(RandomNumberGenerator.GetBytes(16))
        };
        note.Sha256 = Digest(note);
        project.Notes.Add(note);
        project.NotesAuthor = name ?? project.NotesAuthor;
        project.UpdatedAt = now;
        return [];
    }

    /// <summary>Closes an issue: it was fixed, or it is accepted as an exception. Both need a reason.</summary>
    public static IReadOnlyList<string> Close(LabProject project, string id, string? resolution, bool accepted, string? who, DateTimeOffset now)
    {
        var note = project.Notes.FirstOrDefault(item => item.Id == id);
        if (note is not { IsOpenIssue: true })
            return ["That issue is not open."];
        var words = Clean(resolution);
        var (name, errors) = Name(project, who);
        if (words.Length == 0)
            errors.Add(accepted ? "Write why this is accepted." : "Write what fixed it.");
        if (words.Length > MaxResolution)
            errors.Add("Use " + MaxResolution.ToString("N0", CultureInfo.InvariantCulture) + " characters or fewer.");
        if (LabCeremony.LooksLikeSecretMaterial(words))
            errors.Add("This looks like it contains a password or a private key. Take it out first.");
        if (errors.Count > 0)
            return errors;

        note.ClosedAt = now;
        note.ClosedBy = name;
        note.Resolution = words;
        note.Accepted = accepted;
        note.ClosedSha256 = ClosedDigest(note);
        project.NotesAuthor = name ?? project.NotesAuthor;
        project.UpdatedAt = now;
        return [];
    }

    /// <summary>Deletes a note's text and leaves a line that says who removed it and when.</summary>
    public static IReadOnlyList<string> Remove(LabProject project, string id, string? who, DateTimeOffset now)
    {
        var note = project.Notes.FirstOrDefault(item => item.Id == id);
        if (note is null || note.IsRemoved)
            return ["That note is not there."];
        var (name, errors) = Name(project, who);
        if (errors.Count > 0)
            return errors;
        note.Text = note.Resolution = note.Machine = note.GuidePage = note.Command = note.Salt = null;
        note.RemovedAt = now;
        note.RemovedBy = name;
        project.UpdatedAt = now;
        return [];
    }

    /// <summary>
    /// The thread, oldest first: notes, and what the lab file already says happened. Null shows the whole lab.
    /// It is computed, like the journal, and not stored twice.
    /// </summary>
    public static IReadOnlyList<ThreadItem> Thread(LabProject project, string? moduleId = null)
    {
        var items = new List<ThreadItem>();
        for (var index = 0; index < project.Notes.Count; index++)
        {
            var note = project.Notes[index];
            items.Add(new(note.At, note.ModuleId, note.Author ?? "", note.Text ?? "", note, IsAfterCloseout(project, index)));
        }

        foreach (var entry in project.ModuleProgress)
        {
            items.Add(new(entry.At, entry.ModuleId, Foundry, entry.Mark == ModuleMark.Satisfied
                ? "Recorded."
                : entry.Mark == ModuleMark.InPlace ? LabInPlace.Label + "."
                : "Reopened" + (entry.Reason is { Length: > 0 } reason ? ": " + reason.TrimEnd('.') : "") + "."));
            if (entry.Note is { Length: > 0 } written)
                items.Add(new(entry.At, entry.ModuleId, RecordedNote, written));
        }

        foreach (var seal in project.Seals)
            items.Add(new(seal.At, seal.ModuleId, Foundry, seal.Kind == LabSeals.KindSeal ? "Sealed as #" + seal.Number + "." : "Seal broken, #" + seal.Number + "."));

        // One line for how each guide ended. A stop names its page, so the plain ending after it is left out.
        foreach (var entry in project.Activity.Where(entry => entry.Step.Length == 0
            ? entry.Outcome is not ("opened" or "stopped")
            : entry.Outcome is "stopped" or "skipped" || entry.Activity == LabActivity.Inventory))
        {
            if (entry.Activity == LabActivity.Inventory)
            {
                items.Add(new(entry.At, entry.ModuleId ?? "", Foundry, "Names and addresses confirmed."));
                continue;
            }

            var step = entry.ModuleId ?? (entry.Activity == LabActivity.Guide ? entry.Subject : "");
            var where = string.Join(", ", new[] { entry.Subject == step ? "" : entry.Subject, entry.Step }.Where(part => part.Length > 0));
            items.Add(new(entry.At, step, Foundry, "Guide " + entry.Outcome.Replace('-', ' ') + (where.Length > 0 ? ": " + where : "") + "."));
        }

        return items.Where(item => moduleId is null || item.ModuleId == moduleId).OrderBy(item => item.At).ToList();
    }

    /// <summary>The machine, guide page and command a note belongs to, on one line. Empty when it has none.</summary>
    public static string Where(StepNote note) =>
        string.Join(" · ", new[] { note.Machine, note.GuidePage, note.Command }.Where(part => !string.IsNullOrEmpty(part)));

    /// <summary>One line about a note's state, for the journal and the reports.</summary>
    /// <param name="when">How to write a time. Reports use UTC.</param>
    public static string State(StepNote note, Func<DateTimeOffset, string>? when = null)
    {
        when ??= at => "on " + LabJournal.Stamp(at) + " UTC";
        return note.IsRemoved ? "Text removed" + By(note.RemovedBy) + " " + when(note.RemovedAt!.Value) + "."
        : !note.Issue ? ""
        : note.ClosedAt is not { } closed ? "Open."
        : (note.Accepted ? "Accepted as an exception" : "Resolved") + By(note.ClosedBy) + " " + when(closed) + ": " + note.Resolution;
    }

    public static string By(string? name) => string.IsNullOrEmpty(name) ? "" : " by " + name;

    public static string Initials(string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length == 0 ? "?" : (parts.Length == 1 ? parts[0][..1] : parts[0][..1] + parts[^1][..1]).ToUpperInvariant();
    }

    /// <summary>Sentences for a report that leaves the notes out.</summary>
    public static string LeftOut(LabProject project)
    {
        var count = Count(project);
        var open = OpenIssues(project).Count;
        return count + (count == 1 ? " note was" : " notes were") + " left out of this copy."
            + (open == 0 ? "" : open == 1 ? " One of them is an open issue." : " " + open + " of them are open issues.");
    }

    /// <summary>The notes in report order: open issues, closed issues, then notes. Removed ones come last.</summary>
    public static IReadOnlyList<(string Heading, IReadOnlyList<StepNote> Notes)> Sections(LabProject project)
    {
        var live = project.Notes.Where(note => !note.IsRemoved).ToList();
        return new (string, IReadOnlyList<StepNote>)[]
        {
            ("Open issues", live.Where(note => note.IsOpenIssue).ToList()),
            ("Closed issues", live.Where(note => note.Issue && !note.IsOpenIssue).ToList()),
            ("Notes", live.Where(note => !note.Issue).ToList()),
            ("Removed", project.Notes.Where(note => note.IsRemoved).ToList())
        }.Where(section => section.Item2.Count > 0).ToList();
    }

    /// <summary>Fixes the thread as it stands in the closeout, just before the closeout is sealed.</summary>
    public static void FixThread(LabProject project)
    {
        if (project.Closeout is not { } closeout)
            return;
        closeout.NotesCount = project.Notes.Count;
        closeout.NotesSha256 = ThreadDigest(project, project.Notes.Count);
    }

    /// <summary>True for a note written after the ceremony closed.</summary>
    public static bool IsAfterCloseout(LabProject project, StepNote note) => IsAfterCloseout(project, project.Notes.IndexOf(note));

    private static bool IsAfterCloseout(LabProject project, int index) =>
        project.Closeout?.NotesCount is { } sealedCount && index >= sealedCount && LabSeals.IsSealed(project, LabSeals.Closeout);

    /// <summary>What changed in the thread since the closeout was sealed, or null. Removing a note's text is not a change.</summary>
    public static string? CloseoutProblem(LabProject project)
    {
        if (project.Closeout is not { NotesCount: { } count, NotesSha256: { } digest })
            return null;
        if (count > project.Notes.Count || !string.Equals(ThreadDigest(project, count), digest, StringComparison.OrdinalIgnoreCase))
            return "The notes sealed at closeout were changed outside Foundry.";
        var edited = project.Notes.Take(count).FirstOrDefault(note => !note.IsRemoved
            && (!Same(Digest(note), note.Sha256) || note.ClosedAt is not null && !Same(ClosedDigest(note), note.ClosedSha256)));
        return edited is null ? null : "A note from " + LabJournal.Stamp(edited.At) + " UTC was edited after closeout.";
    }

    private static bool Same(string left, string? right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static string ThreadDigest(LabProject project, int count) =>
        Hash(project.Notes.Take(count).SelectMany(note => new[] { note.Id, note.Sha256, note.ClosedSha256 }));

    private static string Digest(StepNote note) => Hash(
    [
        note.Salt, note.Id, Ticks(note.At), note.ModuleId, note.Author, note.Issue ? "issue" : "note",
        note.Machine, note.GuidePage, note.Command, note.Text
    ]);

    private static string ClosedDigest(StepNote note) => Hash(
    [
        note.Salt, note.Id, Ticks(note.ClosedAt!.Value), note.ClosedBy, note.Accepted ? "accepted" : "resolved", note.Resolution
    ]);

    private static string Hash(IEnumerable<string?> parts) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(parts))));

    private static string Ticks(DateTimeOffset value) => value.UtcTicks.ToString(CultureInfo.InvariantCulture);

    private static string Clean(string? text) =>
        (text ?? "").Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static (string? Name, List<string> Errors) Name(LabProject project, string? typed)
    {
        var name = Blank(typed);
        var errors = new List<string>();
        var roster = Roster(project);
        if (roster.Count > 0)
        {
            var match = roster.FirstOrDefault(person => string.Equals(person, name, StringComparison.OrdinalIgnoreCase));
            if (match is null)
                errors.Add("Choose who you are. In a ceremony, notes carry a participant's name.");
            return (match, errors);
        }

        if (name is { Length: > MaxName })
            errors.Add("The name must be " + MaxName + " characters or fewer.");
        if (name is not null && LabCeremony.LooksLikeSecretMaterial(name))
            errors.Add("The name cannot contain a password or a private key.");
        return (name, errors);
    }
}
