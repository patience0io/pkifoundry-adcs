using System.Text;
using System.Text.RegularExpressions;

namespace PkiFoundryAdcs.Domain;

/// <summary>One piece of a script's HOW TO USE block: intro, step, note, or command.</summary>
public readonly record struct HowToPiece(string Kind, string Text);

/// <summary>
/// Reads the HOW TO USE block at the top of a lab script into pieces the app shows. A numbered line starts a
/// step. An indented line is a command only when it looks like code: indented prose (a wrapped sentence, a
/// "- " bullet, or a sub-paragraph) stays text, so it never turns into a copy box.
/// </summary>
public static partial class ScriptHowTo
{
    private const string Marker = "HOW TO USE";

    /// <summary>The block between HOW TO USE and the closing #>, or null.</summary>
    public static string? Extract(string script)
    {
        var start = script.IndexOf(Marker, StringComparison.Ordinal);
        if (start < 0)
            return null;
        var end = script.IndexOf("#>", start, StringComparison.Ordinal);
        return end < 0 ? null : script[start..end].Trim();
    }

    /// <summary>True for an indented line that is code or an aligned table, not wrapped prose.</summary>
    public static bool LooksLikeCode(string trimmed) =>
        CodeStart().IsMatch(trimmed) || AlignedColumns().IsMatch(trimmed);

    public static List<HowToPiece> Parse(string howTo)
    {
        var pieces = new List<HowToPiece>();
        var paragraph = new StringBuilder();
        var inStep = false;
        var seenStep = false;

        void Flush()
        {
            var text = paragraph.ToString().Trim();
            paragraph.Clear();
            if (text.Length == 0)
                return;
            var kind = inStep ? "step" : seenStep ? "note" : "intro";
            if (inStep)
                seenStep = true;
            pieces.Add(new HowToPiece(kind, text));
            inStep = false;
        }

        void Append(string trimmed)
        {
            if (paragraph.Length > 0)
                paragraph.Append(trimmed.StartsWith("- ", StringComparison.Ordinal) || ListItem().IsMatch(trimmed) ? '\n' : ' ');
            paragraph.Append(trimmed);
        }

        foreach (var raw in howTo.Replace("\r\n", "\n").Split('\n'))
        {
            var trimmed = raw.Trim();
            if (trimmed.Equals(Marker, StringComparison.Ordinal))
                continue;
            if (trimmed.Length == 0)
            {
                Flush();
                continue;
            }

            var indented = raw.Length > 0 && char.IsWhiteSpace(raw[0]);
            if (indented && LooksLikeCode(trimmed))
            {
                Flush();
                pieces.Add(new HowToPiece("command", trimmed));
                continue;
            }

            if (!indented && trimmed.Length > 2 && char.IsDigit(trimmed[0]) && trimmed[1] == '.' && trimmed[2] == ' ')
            {
                Flush();
                inStep = true;
                paragraph.Append(trimmed);
                continue;
            }

            Append(trimmed);
        }

        Flush();
        return pieces;
    }

    // A script call, a variable, a cmdlet (Verb-Noun), or a Windows tool the guides run.
    [GeneratedRegex(@"^(\.\\|&\s|\$|@|[A-Z][a-z]+-[A-Z][A-Za-z0-9]+(\s|$)|(certutil|dism|sysprep|cscript|slmgr|vmrun|icacls|reg|w32tm|klist|gpupdate|certreq|ykman|repadmin|dcdiag|nltest|setspn|netsh|tpmvscmgr|ipconfig|nslookup|cd)(\.exe)?(\s|$))", RegexOptions.IgnoreCase)]
    private static partial Regex CodeStart();

    // Two or more spaces inside a line: a column-aligned table, kept in a monospace box.
    [GeneratedRegex(@"\S {2,}\S")]
    private static partial Regex AlignedColumns();

    [GeneratedRegex(@"^\d+\. ")]
    private static partial Regex ListItem();
}
