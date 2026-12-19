using System.IO.Compression;
using System.Text;

namespace PkiFoundryAdcs.Domain;

/// <summary>
/// A complete, self-contained export zip of the lab report: interactive HTML report, Markdown report,
/// sequential As-Built Runbook, ALL applicable scripts for the design (even if never manually copied during the lab)
/// with a SHA-256 manifest, plus the lab file, history, and imported evidence.
/// Any key file or password file is strictly left out and listed in LeftOut.txt.
/// </summary>
public static class LabRecordPackage
{
    public static bool IsKeptOut(string path)
    {
        var name = Path.GetFileName(path);
        var extension = Path.GetExtension(name);
        if (extension.Equals(".pfx", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".p12", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".p8", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".pvx", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".key", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".pem", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".bkf", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".kdbx", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".jks", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".keystore", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".ppk", StringComparison.OrdinalIgnoreCase))
            return true;
        return name.Contains("password", StringComparison.OrdinalIgnoreCase)
            || name.Contains("passphrase", StringComparison.OrdinalIgnoreCase)
            || name.Contains("secret", StringComparison.OrdinalIgnoreCase)
            || name.Contains("privatekey", StringComparison.OrdinalIgnoreCase)
            || name.Contains("private-key", StringComparison.OrdinalIgnoreCase)
            || name.Contains("private_key", StringComparison.OrdinalIgnoreCase)
            || name.Contains("shamir", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Writes the complete report export zip. Returns the paths, relative to the lab folder, that were left out.
    /// </summary>
    public static IReadOnlyList<string> Export(
        string projectFilePath,
        string zipPath,
        string html,
        string? markdownReport = null,
        LabRunbookDocument? runbook = null,
        string? runbookMarkdown = null,
        string? contentRoot = null)
    {
        var directory = Path.GetDirectoryName(projectFilePath);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            return ["The lab folder is not there."];

        var leftOut = new List<string>();
        var root = Path.GetFullPath(directory);
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        if (File.Exists(zipPath))
            File.Delete(zipPath);
        var zipDirectory = Path.GetDirectoryName(zipPath);
        if (!string.IsNullOrEmpty(zipDirectory))
            Directory.CreateDirectory(zipDirectory);

        using var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        var writtenEntries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void WriteUniqueText(string entryName, string text)
        {
            if (!writtenEntries.Add(entryName))
                return;
            WriteText(archive, entryName, text);
        }

        // Write primary interactive HTML report (report.html + record.html alias for compatibility).
        WriteUniqueText("report.html", html);
        WriteUniqueText("record.html", html);

        if (!string.IsNullOrWhiteSpace(markdownReport))
            WriteUniqueText("report.md", markdownReport);
        if (!string.IsNullOrWhiteSpace(runbookMarkdown))
            WriteUniqueText("RUNBOOK.md", runbookMarkdown);

        // Bundle EVERY script applicable to this lab's design — even if the operator did not manually copy them during individual steps.
        if (runbook is not null)
        {
            var manifest = new StringBuilder();
            manifest.AppendLine("# SHA-256 manifest for all bundled lab scripts");
            manifest.AppendLine("# Verify on the target server with: Get-FileHash <script.ps1> -Algorithm SHA256");
            manifest.AppendLine();

            foreach (var script in runbook.Scripts)
            {
                if (!string.IsNullOrWhiteSpace(contentRoot))
                {
                    var fullSource = Path.Combine(contentRoot, script.RelativeSourcePath.Replace('/', Path.DirectorySeparatorChar));
                    if (File.Exists(fullSource) && !IsKeptOut(fullSource) && writtenEntries.Add(script.BundlePath))
                    {
                        archive.CreateEntryFromFile(fullSource, script.BundlePath);
                    }
                }

                if (!string.IsNullOrWhiteSpace(script.Sha256))
                    manifest.AppendLine(script.Sha256 + "  " + script.BundlePath);
            }

            if (!string.IsNullOrWhiteSpace(runbook.TargetJson))
            {
                WriteUniqueText("scripts/lab-directory.target.json", runbook.TargetJson);
            }

            if (runbook.Scripts.Count > 0)
                WriteUniqueText("scripts/SHA256SUMS.txt", manifest.ToString());
        }

        // Include the project file, saved artifacts, ceremony forms, and imported observations (excluding keys/secrets).
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var full = Path.GetFullPath(file);
            if (string.Equals(full, Path.GetFullPath(zipPath), StringComparison.OrdinalIgnoreCase))
                continue;
            if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                continue;
            var relative = full[prefix.Length..].Replace(Path.DirectorySeparatorChar, '/');
            if (relative.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                continue;
            if (IsKeptOut(full))
            {
                leftOut.Add(relative);
                continue;
            }

            if (writtenEntries.Add(relative))
                archive.CreateEntryFromFile(full, relative);
        }

        var howTo = new StringBuilder();
        howTo.AppendLine("PKI Foundry for AD CS — Exported Lab Report & Artifact Bundle");
        howTo.AppendLine("=========================================================");
        howTo.AppendLine();
        howTo.AppendLine("1. Extract all files from this zip to a folder.");
        howTo.AppendLine("2. Open report.html (or record.html) in a browser for the interactive report,");
        howTo.AppendLine("   PKI Security Posture, Scorecard, Sequential As-Built Guide, and Scripts Manifest.");
        howTo.AppendLine("   Do not open the HTML from inside the zip.");
        howTo.AppendLine();
        howTo.AppendLine("What is inside this export:");
        howTo.AppendLine("  report.html         Interactive offline HTML report (Overview, PKI Security Posture, Scorecard, Runbook, Scripts, Journal, Ceremonies)");
        howTo.AppendLine("  report.md           Full Markdown lab report");
        howTo.AppendLine("  RUNBOOK.md          Sequential step-by-step As-Built Guide in execution order");
        howTo.AppendLine("  scripts/            Every PowerShell script required by this lab design + SHA256SUMS.txt");
        howTo.AppendLine("  artifacts/          Any scripts, ceremony forms, or observations already saved in the lab folder");
        howTo.AppendLine();
        howTo.AppendLine("Foundry writes scripts and guides. It does not run them and does not store passwords or private keys.");
        howTo.AppendLine("A step marked recorded is operator-attested. An imported file is checked only as far as its contents.");
        WriteUniqueText("OpenThisRecord.txt", howTo.ToString());

        if (leftOut.Count > 0)
        {
            var skipped = new StringBuilder();
            skipped.AppendLine("Left out, because a lab report does not carry keys or passwords:");
            foreach (var path in leftOut)
                skipped.AppendLine("- " + path);
            WriteUniqueText("LeftOut.txt", skipped.ToString());
        }

        return leftOut;
    }

    private static void WriteText(ZipArchive archive, string name, string text)
    {
        var entry = archive.CreateEntry(name);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(text);
    }
}
