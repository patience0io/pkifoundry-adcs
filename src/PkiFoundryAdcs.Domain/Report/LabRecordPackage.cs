using System.IO.Compression;
using System.Text;

namespace PkiFoundryAdcs.Domain;

/// <summary>
/// Regenerate the report from a disposable copy. Never package lab-folder files.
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
        string template,
        JourneyCatalog catalog,
        IReadOnlyList<Citation> citations,
        string contentRoot,
        LabRunbookDocument? expected = null,
        bool includeNotes = false)
    {
        var directory = Path.GetDirectoryName(projectFilePath);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            return ["The lab folder is not there."];

        // A save dialog or a reused document can outlive evidence. Refuse stale output before replacing any file.
        var project = ProjectStore.Load(projectFilePath).Value;
        if (project == null || expected != null && !LabRunbook.CurrentCaCommands(project, expected))
            throw new InvalidOperationException("The saved lab or CA release decisions changed. Save and regenerate the report.");
        // Keep decision inputs, but omit journals, attachments, free text and historical file references.
        // Step notes go in only when the person asks for them: they can hold real names, addresses and error text.
        project.Activity.Clear();
        project.ScriptArtifacts.Clear();
        project.Ceremonies.Clear();
        project.EnvironmentPrep = null;
        project.Participants.Clear();
        project.Charter = null;
        project.Production = null;
        project.Closeout = null;
        project.Scope = "";
        project.Seals.Clear();
        foreach (var ratification in project.StepRatifications) ratification.Note = null;
        foreach (var step in project.ModuleProgress)
        {
            step.Reason = null;
            if (step.Ratification != null) step.Ratification.Note = null;
        }
        foreach (var item in project.Observations)
        {
            item.RelativePath = "Local evidence retained separately";
            item.Note = null;
            item.Notes.Clear();
            for (int i = 0; i < item.Blockers.Count; i++) item.Blockers[i] = "Resolve local readiness blocker.";
        }
        var now = DateTimeOffset.UtcNow;
        var journey = JourneyPlanner.Plan(catalog, project);
        var runbook = LabRunbook.Build(project, journey, contentRoot, now, includeNotes);
        var html = LabRecordHtml.Write(template, project, citations, now, journey, contentRoot, includeNotes);
        var markdownReport = ReportWriter.Write(project, citations, now, journey, includeNotes);
        var runbookMarkdown = LabRunbook.WriteMarkdown(project, runbook, LabScorecard.Evaluate(project, journey, now), now);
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
                    if (!script.RelativeSourcePath.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)
                        || Path.IsPathRooted(script.RelativeSourcePath) || script.RelativeSourcePath.Split('/').Contains("..")
                        || !File.Exists(fullSource) || IsKeptOut(fullSource))
                        throw new InvalidOperationException("Expected bundled script unavailable.");
                    var bytes = File.ReadAllBytes(fullSource);
                    if (Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)) != script.Sha256)
                        throw new InvalidOperationException("Script changed during export.");
                    if (writtenEntries.Add(script.BundlePath))
                    {
                        using var stream = archive.CreateEntry(script.BundlePath).Open();
                        stream.Write(bytes);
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

        // Inventory omissions locally only. Never read the contents or put names in the archive.
        foreach (var file in Directory.EnumerateFiles(root, "*", new EnumerationOptions
            { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
            if (!string.Equals(file, Path.GetFullPath(zipPath), StringComparison.OrdinalIgnoreCase))
                leftOut.Add(file[prefix.Length..].Replace(Path.DirectorySeparatorChar, '/'));

        var howTo = new StringBuilder();
        howTo.AppendLine("PKI Foundry for AD CS: lab report");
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
        howTo.AppendLine("  Reviewed evidence references only. Local history, forms, attachments and raw files are omitted.");
        howTo.AppendLine();
        howTo.AppendLine("Foundry writes scripts and guides. It does not run them and does not store passwords or private keys.");
        howTo.AppendLine("A step marked recorded is operator-attested. An imported file is checked only as far as its contents.");
        WriteUniqueText("OpenThisRecord.txt", howTo.ToString());

        if (leftOut.Count > 0)
        {
            WriteUniqueText("LeftOut.txt", $"{leftOut.Count} local files omitted. Review originals in the lab folder.");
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
