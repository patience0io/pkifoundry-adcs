using System.Globalization;
using System.Text;

namespace PkiFoundryAdcs.Domain;

/// <summary>One command inside a guide step to export as a numbered PowerShell script for offline/manual file transfer.</summary>
public sealed record GuideExportCommand(
    int StepNumber,
    int CommandNumber,
    string Label,
    string ScriptText,
    string? Note = null)
{
    /// <summary>Human-readable section/sub-section code such as "3.1".</summary>
    public string StepCode => StepNumber.ToString(CultureInfo.InvariantCulture) + "." + CommandNumber.ToString(CultureInfo.InvariantCulture);

    /// <summary>Deterministic numbered .ps1 filename such as "03-01-check-server-builder-vm.ps1".</summary>
    public string FileName => LabGuideExport.FileNameFor(StepNumber, CommandNumber, Label);
}

/// <summary>One page/section of a guide for offline script bundle export.</summary>
public sealed record GuideExportStep(
    int Number,
    string Title,
    IReadOnlyList<GuideExportCommand> Commands);

/// <summary>One generated artifact file in an offline guide script bundle (either 00-README.txt or a numbered NN-MM-*.ps1 script).</summary>
public sealed record GuideExportFile(
    string FileName,
    string StepCode,
    string Label,
    string Content,
    string Sha256,
    int StepNumber,
    int CommandNumber);

/// <summary>
/// Generates numbered, labeled PowerShell step scripts (NN-MM-*.ps1) and a 00-README.txt manifest with SHA-256 hashes
/// for operators completing a guide via offline/manual file transfer (VHDX transfer disk or USB drive) instead of
/// Copy/Paste over RDP Enhanced Session. Foundry writes these scripts; it never runs them.
/// </summary>
public static class LabGuideExport
{
    public const string ModeCopyPaste = "copy-paste";
    public const string ModeOfflineTransfer = "offline-transfer";

    public const string ManifestFileName = "00-README.txt";

    public static string NormalizeMode(string? mode) =>
        string.Equals(mode, ModeOfflineTransfer, StringComparison.OrdinalIgnoreCase) ? ModeOfflineTransfer : ModeCopyPaste;

    public static string ModeLabel(string? mode) =>
        NormalizeMode(mode) == ModeOfflineTransfer
            ? "Manual (Offline File Transfer — VHDX / USB)"
            : "Copy/Paste (RDP Enhanced Session)";

    /// <summary>Builds a short, Windows-safe, tab-completable slug (max 32 chars) from a guide title or command label.</summary>
    public static string Slug(string text, int maxLength = 32)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "step";
        var sb = new StringBuilder(maxLength);
        var lastDash = true;
        foreach (var ch in text.Trim().ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                sb.Append(ch);
                lastDash = false;
            }
            else if (!lastDash && sb.Length > 0)
            {
                sb.Append('-');
                lastDash = true;
            }

            if (sb.Length >= maxLength)
                break;
        }

        var result = sb.ToString().Trim('-');
        return result.Length == 0 ? "step" : result;
    }

    /// <summary>Deterministic numbered filename, e.g. 03-01-check-server-builder-vm.ps1 (easy to run via .\03-01&lt;Tab&gt;).</summary>
    public static string FileNameFor(int stepNumber, int commandNumber, string label) =>
        stepNumber.ToString("00", CultureInfo.InvariantCulture)
        + "-" + commandNumber.ToString("00", CultureInfo.InvariantCulture)
        + "-" + Slug(label, 32) + ".ps1";

    /// <summary>Short runnable PowerShell command for Basic Session / console execution without long copy/paste.</summary>
    public static string RunCommand(string fileName, string? workDir = null) =>
        string.IsNullOrWhiteSpace(workDir)
            ? ".\\" + fileName
            : "Set-Location " + LabHost.Quote(LabWorkspace.Normalize(workDir)) + "; .\\" + fileName;

    /// <summary>Returns true when a command looks like a browser URL rather than PowerShell code (still documented in manifest, omitted from .ps1).</summary>
    public static bool IsUrlOnly(string text)
    {
        var trimmed = text.Trim();
        return (trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            && !trimmed.Contains('\n') && !trimmed.Contains(' ');
    }

    /// <summary>
    /// Builds the complete in-memory package for a guide: one numbered .ps1 file per PowerShell command plus
    /// 00-README.txt listing every step, sub-step, filename, and SHA-256 hash.
    /// </summary>
    public static IReadOnlyList<GuideExportFile> BuildPackage(
        string guideTitle,
        string? targetName,
        string workDir,
        string? transferHint,
        IReadOnlyList<GuideExportStep> steps)
    {
        var scriptFiles = new List<GuideExportFile>();
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var normalizedDir = LabWorkspace.Normalize(string.IsNullOrWhiteSpace(workDir) ? LabWorkspace.SystemDriveFolder : workDir);

        foreach (var step in steps)
        {
            foreach (var cmd in step.Commands)
            {
                if (string.IsNullOrWhiteSpace(cmd.ScriptText) || IsUrlOnly(cmd.ScriptText))
                    continue;

                var fileName = cmd.FileName;
                if (!usedNames.Add(fileName))
                {
                    var stem = fileName[..^4];
                    var suffix = 2;
                    while (!usedNames.Add(stem + "-" + suffix.ToString(CultureInfo.InvariantCulture) + ".ps1"))
                        suffix++;
                    fileName = stem + "-" + suffix.ToString(CultureInfo.InvariantCulture) + ".ps1";
                }

                var header = new StringBuilder();
                header.AppendLine("<#");
                header.AppendLine("PKI Foundry for AD CS - Offline Transfer Step Script");
                header.AppendLine("Guide:   " + guideTitle);
                header.AppendLine("Section: " + cmd.StepCode + " - " + step.Title);
                header.AppendLine("Task:    " + cmd.Label);
                if (!string.IsNullOrWhiteSpace(targetName))
                    header.AppendLine("Target:  " + targetName);
                header.AppendLine("WorkDir: " + normalizedDir);
                header.AppendLine("");
                header.AppendLine("HOW TO USE:");
                header.AppendLine("PKI Foundry for AD CS does not run this file. Review the commands below, copy this folder");
                header.AppendLine("via your VHDX transfer disk or USB drive into " + normalizedDir + ", then run:");
                header.AppendLine("  .\\" + fileName);
                if (!string.IsNullOrWhiteSpace(cmd.Note))
                {
                    header.AppendLine("");
                    header.AppendLine("NOTE: " + cmd.Note.Replace("\r\n", " ").Replace("\n", " "));
                }
                header.AppendLine("#>");
                header.AppendLine("Set-StrictMode -Version 2.0");
                header.AppendLine("$ErrorActionPreference = 'Stop'");
                header.AppendLine("");
                header.AppendLine(cmd.ScriptText.TrimEnd());

                var content = header.ToString().Replace("\r\n", "\n").Replace("\n", "\r\n");
                var sha = Hashing.TextSha256(content);
                scriptFiles.Add(new GuideExportFile(fileName, cmd.StepCode, cmd.Label, content, sha, cmd.StepNumber, cmd.CommandNumber));
            }
        }

        var manifest = new StringBuilder();
        manifest.AppendLine("PKI Foundry for AD CS - Offline File Transfer Script Bundle");
        manifest.AppendLine("=======================================================");
        manifest.AppendLine("Guide:            " + guideTitle);
        if (!string.IsNullOrWhiteSpace(targetName))
            manifest.AppendLine("Target:           " + targetName);
        manifest.AppendLine("Working folder:   " + normalizedDir);
        if (!string.IsNullOrWhiteSpace(transferHint))
            manifest.AppendLine("Transfer method:  " + transferHint);
        manifest.AppendLine("");
        manifest.AppendLine("HOW TO USE (No Enhanced Session / No Long Copy-Paste Needed):");
        manifest.AppendLine("1. Copy this entire folder onto your transfer media (P0-Transfer.vhdx or USB P0TRANSFER)");
        manifest.AppendLine("   and move it into " + normalizedDir + " on the target machine.");
        manifest.AppendLine("2. Verify SHA-256 hashes if your environment requires transfer integrity checks:");
        manifest.AppendLine("   Get-FileHash .\\*.ps1 -Algorithm SHA256 | Format-Table Name, Hash -AutoSize");
        manifest.AppendLine("3. Run each numbered script in order from elevated PowerShell using tab completion");
        manifest.AppendLine("   (for example: .\\01-01<Tab> then Enter). Foundry never runs these files automatically.");
        manifest.AppendLine("");
        manifest.AppendLine("NUMBERED STEP SCRIPTS:");
        foreach (var step in steps)
        {
            manifest.AppendLine("");
            manifest.AppendLine("[" + step.Number.ToString(CultureInfo.InvariantCulture) + "] " + step.Title);
            foreach (var file in scriptFiles.Where(f => f.StepNumber == step.Number))
            {
                manifest.AppendLine("  " + file.StepCode.PadRight(5) + " " + file.FileName);
                manifest.AppendLine("        Task:   " + file.Label);
                manifest.AppendLine("        SHA256: " + file.Sha256);
            }
            foreach (var urlCmd in step.Commands.Where(c => IsUrlOnly(c.ScriptText)))
            {
                manifest.AppendLine("  " + urlCmd.StepCode.PadRight(5) + " [Download URL - open on an online workstation]");
                manifest.AppendLine("        Task:   " + urlCmd.Label);
                manifest.AppendLine("        URL:    " + urlCmd.ScriptText.Trim());
            }
        }

        var manifestText = manifest.ToString().Replace("\r\n", "\n").Replace("\n", "\r\n");
        var manifestSha = Hashing.TextSha256(manifestText);
        var result = new List<GuideExportFile>(scriptFiles.Count + 1)
        {
            new(ManifestFileName, "0.0", "Bundle manifest and SHA-256 index", manifestText, manifestSha, 0, 0)
        };
        result.AddRange(scriptFiles);
        return result;
    }

    /// <summary>Writes all bundle files (00-README.txt + numbered NN-MM-*.ps1 scripts) into outputDirectory.</summary>
    public static string WritePackage(string outputDirectory, IReadOnlyList<GuideExportFile> files)
    {
        var fullDir = Path.GetFullPath(outputDirectory);
        Directory.CreateDirectory(fullDir);
        foreach (var file in files)
            File.WriteAllText(Path.Combine(fullDir, file.FileName), file.Content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return fullDir;
    }
}
