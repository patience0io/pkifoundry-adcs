using System.Text.Json;
using System.Text.RegularExpressions;

namespace PkiFoundryAdcs.Domain;

/// <summary>One point of a script's plain-English summary. Kind picks its icon, such as install or directory.</summary>
public sealed record ScriptSummaryPoint(string Kind, string Title, string Text);

/// <summary>
/// What one script does, in plain English, for the person about to run it. A built-in script is found by File, the
/// file name the guides save and run. A command Foundry generates, such as the transfer disk lines, has no file: it is
/// found by Match, text that every such command contains.
/// </summary>
public sealed record ScriptSummary(
    string Id,
    string? File,
    IReadOnlyList<string>? Match,
    string Title,
    string RunsOn,
    string Summary,
    IReadOnlyList<ScriptSummaryPoint> Points,
    string? WorthKnowing);

/// <summary>The script-summaries.json catalog.</summary>
public sealed record ScriptSummaryCatalog(int SchemaVersion, IReadOnlyList<ScriptSummary> Scripts);

/// <summary>A safety property read from the script's own text, so it cannot drift from the summary.</summary>
public sealed record ScriptGuardRail(string Title, string Text);

/// <summary>
/// Finds the plain-English summary for a script or a generated command, and reads a built-in script's guard rails
/// from its text. Foundry shows these before the person copies or runs anything; it never runs the scripts.
/// </summary>
public static partial class ScriptSummaries
{
    public const string FileName = "script-summaries.json";

    /// <summary>The summary of the numbered file Manual offline file transfer writes for each command.</summary>
    public const string OfflineStepFileId = "generated-offline-step-file";

    /// <summary>The kinds a point may have. Each has its own icon in the app.</summary>
    public static readonly IReadOnlyList<string> Kinds =
    [
        "check", "read", "install", "configure", "directory", "policy", "certificate", "key",
        "network", "files", "schedule", "prompt", "service", "vm", "mail"
    ];

    public static ScriptSummaryCatalog Parse(string json) =>
        JsonSerializer.Deserialize<ScriptSummaryCatalog>(json, JsonSettings.Strict)
        ?? throw new InvalidDataException("script-summaries.json is empty.");

    /// <summary>Problems with the catalog: an empty field, an unknown kind, a duplicate, or an entry that nothing can find.</summary>
    public static IReadOnlyList<string> Validate(ScriptSummaryCatalog catalog)
    {
        var errors = new List<string>();
        if (catalog.SchemaVersion != 1)
            errors.Add("script-summaries.json has schemaVersion " + catalog.SchemaVersion + "; this build reads 1.");
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var script in catalog.Scripts)
        {
            var name = string.IsNullOrWhiteSpace(script.Id) ? "(no id)" : script.Id;
            if (string.IsNullOrWhiteSpace(script.Id) || !ids.Add(script.Id))
                errors.Add(name + ": the id is empty or used twice.");
            if (script.File is not null && !files.Add(script.File))
                errors.Add(name + ": " + script.File + " has two summaries.");
            if (script.File is not null && !script.File.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase))
                errors.Add(name + ": file must name a .ps1 script.");
            var generated = script.Match is { Count: > 0 };
            if (script.File is null && !generated && script.Id != OfflineStepFileId)
                errors.Add(name + ": needs a file or match, or nothing can find it.");
            if (script.File is not null && generated)
                errors.Add(name + ": has both a file and a match.");
            if (script.Match is not null && script.Match.Any(string.IsNullOrWhiteSpace))
                errors.Add(name + ": a match text is empty.");
            if (string.IsNullOrWhiteSpace(script.Title) || string.IsNullOrWhiteSpace(script.RunsOn) || string.IsNullOrWhiteSpace(script.Summary))
                errors.Add(name + ": title, runsOn and summary must all be written.");
            if (script.Summary.Length > 420)
                errors.Add(name + ": the summary is " + script.Summary.Length + " characters; keep it under 420.");
            if (script.Points.Count is < 2 or > 7)
                errors.Add(name + ": has " + script.Points.Count + " points; write 2 to 7.");
            foreach (var point in script.Points)
            {
                if (!Kinds.Contains(point.Kind))
                    errors.Add(name + ": point '" + point.Title + "' has unknown kind '" + point.Kind + "'.");
                if (string.IsNullOrWhiteSpace(point.Title) || string.IsNullOrWhiteSpace(point.Text))
                    errors.Add(name + ": a point has no title or text.");
                if (point.Text.Length > 360)
                    errors.Add(name + ": point '" + point.Title + "' is " + point.Text.Length + " characters; keep it under 360.");
            }
        }

        return errors;
    }

    /// <summary>The .ps1 file names a command or label mentions, in order, each once.</summary>
    public static IReadOnlyList<string> ScriptNames(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return [];
        return ScriptName().Matches(text).Select(match => match.Groups["name"].Value)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static ScriptSummary? ForFile(ScriptSummaryCatalog catalog, string? fileName) =>
        string.IsNullOrWhiteSpace(fileName)
            ? null
            : catalog.Scripts.FirstOrDefault(script => string.Equals(script.File, Path.GetFileName(fileName), StringComparison.OrdinalIgnoreCase));

    public static ScriptSummary? ForId(ScriptSummaryCatalog catalog, string id) =>
        catalog.Scripts.FirstOrDefault(script => string.Equals(script.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The summary for a command card: the first built-in script its label or shown text names, or else the generated
    /// command whose match texts all appear in what it copies. Null for a plain one-line command, which reads as itself.
    /// </summary>
    public static ScriptSummary? ForCommand(ScriptSummaryCatalog catalog, string? label, string? display, string? copy)
    {
        foreach (var name in ScriptNames(display).Concat(ScriptNames(label)))
        {
            if (ForFile(catalog, name) is { } builtIn)
                return builtIn;
        }

        var text = copy ?? display ?? "";
        if (text.Length == 0)
            return null;
        return catalog.Scripts.FirstOrDefault(script =>
            script.Match is { Count: > 0 } match && match.All(part => text.Contains(part, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// The full path a command card saves a script to, when the card only saves it: the script arrives between @' and
    /// '@ and is written with Set-Content, and the card never runs it. Null for a card that runs something.
    /// </summary>
    public static string? SavedScriptPath(string? copy)
    {
        if (string.IsNullOrEmpty(copy))
            return null;
        var match = SaveLine().Match(copy.Replace("\r\n", "\n", StringComparison.Ordinal));
        if (!match.Success)
            return null;
        var path = match.Groups["path"].Value;
        var name = path[(path.LastIndexOfAny(['\\', '/']) + 1)..];
        // A card that saves and then runs the script is a run card, not a save card.
        var after = copy.Replace("\r\n", "\n", StringComparison.Ordinal)[(match.Index + match.Length)..];
        if (after.Contains(".\\" + name, StringComparison.OrdinalIgnoreCase) || after.Contains("& " + path, StringComparison.OrdinalIgnoreCase))
            return null;
        return path;
    }

    /// <summary>
    /// The guard rails a built-in script's own text shows: what it refuses without, what it asks for, and what it never
    /// does. Comment lines are ignored, so a line that only explains a command does not count as using it.
    /// </summary>
    public static IReadOnlyList<ScriptGuardRail> GuardRails(string scriptText)
    {
        // Block comments first, then line comments; #Requires is a directive, not a comment.
        var withoutBlocks = CommentBlock().Replace(scriptText.Replace("\r\n", "\n"), "");
        var codeNoBlocks = string.Join('\n', withoutBlocks.Split('\n').Where(line => !line.TrimStart().StartsWith('#') || line.TrimStart().StartsWith("#Requires", StringComparison.OrdinalIgnoreCase)));
        var rails = new List<ScriptGuardRail>();
        if (LabSwitch().IsMatch(codeNoBlocks))
            rails.Add(new ScriptGuardRail("Needs -Lab", "It stops at once unless you pass -Lab, so a stray double-click or paste cannot start it."));
        if (codeNoBlocks.Contains("#Requires -RunAsAdministrator", StringComparison.OrdinalIgnoreCase))
            rails.Add(new ScriptGuardRail("Elevated only", "PowerShell refuses to start it outside an elevated (Run as administrator) session."));
        if (TypedConfirmation().IsMatch(codeNoBlocks))
            rails.Add(new ScriptGuardRail("Asks before it changes", "It checks first, then waits for you to type a confirmation. Anything else stops it with nothing changed."));
        if (codeNoBlocks.Contains("-AsSecureString", StringComparison.OrdinalIgnoreCase))
            rails.Add(new ScriptGuardRail("Passwords stay on the console", "Any password or PIN is typed at a secure prompt. The script does not write it to a file or print it."));
        if (!Restart().IsMatch(codeNoBlocks))
            rails.Add(new ScriptGuardRail("No restart", "It never restarts the computer. Where a restart is needed, it tells you and you do it."));
        if (!Download().IsMatch(codeNoBlocks))
            rails.Add(new ScriptGuardRail("Downloads nothing", "It fetches no files from the internet. Anything it installs, you supply."));
        return rails;
    }

    [GeneratedRegex(@"(?<![\w-])(?<name>[A-Za-z][A-Za-z0-9]*-[A-Za-z0-9][A-Za-z0-9-]*\.ps1)\b", RegexOptions.CultureInvariant)]
    private static partial Regex ScriptName();

    [GeneratedRegex(@"^'@ \| Set-Content -Path (?<path>\S+\.ps1)\b", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex SaveLine();

    [GeneratedRegex(@"<#.*?#>", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex CommentBlock();

    [GeneratedRegex(@"\[switch\]\s*\$Lab\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LabSwitch();

    [GeneratedRegex(@"Read-Host\s+(-Prompt\s+)?['""]Type\s", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TypedConfirmation();

    [GeneratedRegex(@"\b(Restart-Computer|shutdown(\.exe)?\s+/r)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Restart();

    [GeneratedRegex(@"\b(Invoke-WebRequest|Invoke-RestMethod|Start-BitsTransfer|DownloadFile|DownloadString|curl\.exe|wget)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Download();
}
