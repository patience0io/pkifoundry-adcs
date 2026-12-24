using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace PkiFoundryAdcs.Domain;

public sealed record GuideExportCommand(int StepNumber, int CommandNumber, GuideAction Action, string Label,
    string ScriptText, string? Note = null, bool Done = false, string? Confirmation = null, GuideSupport? Support = null)
{
    public string StepCode => $"{StepNumber}.{CommandNumber}";
    public string FileName => $"{StepNumber:00}-{CommandNumber:00}-{LabGuideExport.Segment(Action.Operation)}.ps1";
}

public sealed record GuideExportStep(int Number, string Title, IReadOnlyList<GuideExportCommand> Commands,
    IReadOnlyList<string>? Instructions = null, string? Intro = null, string? Stop = null, string? Acknowledge = null);

public sealed record GuideExportFile(string FileName, byte[] Bytes, int StepNumber, int CommandNumber, bool IsSupport = false)
{
    public string StepCode => $"{StepNumber}.{CommandNumber}";
    public string Content => Encoding.UTF8.GetString(Bytes).TrimStart('\uFEFF');
    public string Sha256 => Convert.ToHexString(SHA256.HashData(Bytes));
    public string Destination => Path.GetDirectoryName(FileName)?.Split(Path.DirectorySeparatorChar)[0] ?? "";
}

/// <summary>One ordered manifest and a self-contained folder per execution location. Never runs commands.</summary>
public static class LabGuideExport
{
    public const string ModeCopyPaste = "copy-paste";
    public const string ModeOfflineTransfer = "offline-transfer";
    public const string ManifestFileName = "00-README.txt";

    public static string NormalizeMode(string? mode) =>
        string.Equals(mode, ModeOfflineTransfer, StringComparison.OrdinalIgnoreCase) ? ModeOfflineTransfer : ModeCopyPaste;

    public static string Segment(string text)
    {
        var safe = Regex.Replace(text, "[^A-Za-z0-9_-]+", "-").Trim('-');
        if (safe.Length == 0 || safe.Length > 90 || Regex.IsMatch(safe, "^(CON|AUX|PRN|NUL|COM[0-9]|LPT[0-9])$", RegexOptions.IgnoreCase))
            throw new ArgumentException("Choose a valid, shorter package or machine name.");
        return safe;
    }

    // Send-TransferFiles copies a whole directory, including optional updates. Keep each guide's inputs separate.
    public static string NewHandoffFolder(string workDir, string machine) =>
        Path.Combine(workDir, "for-" + Segment(machine), Guid.NewGuid().ToString("N")[..12]);

    public static string RunCommand(string fileName) => @".\" + Path.GetFileName(fileName);

    public static bool IsUrlOnly(string text) =>
        Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
            && !text.Trim().Any(char.IsWhiteSpace);

    // Keep the guide's delivery choices aligned with the files the package actually contains.
    public static bool HasDelivery(GuideAction action, string text, bool done, GuideSupport? support) =>
        support != null || (!done && action.Kind != GuideKind.Instruction && !string.IsNullOrWhiteSpace(text) && !IsUrlOnly(text));

    private static string Flat(string text) => text.Replace('\r', ' ').Replace('\n', ' ').Replace('\u2028', ' ').Replace('\u2029', ' ');
    public static string ManualText(string text) => text
        .Replace("paste each block", "use the corresponding local files", StringComparison.OrdinalIgnoreCase)
        .Replace("Paste in Windows PowerShell as an administrator inside the VM.", "Run inside the VM.")
        .Replace("before you paste it", "before you run it")
        .Replace("Turn on View > Enhanced session so a paste reaches the VM; otherwise use " + LabHost.TypedPaste, "Copy the destination folder into the VM before running its numbered files.")
        .Replace("Turn on View > Enhanced session so a paste reaches the VM; otherwise switch delivery mode to Manual offline file transfer.", "Copy the destination folder into the VM.")
        .Replace("Turn on View > Enhanced session for clipboard paste, or switch delivery mode above to Manual offline file transfer.", "Copy the destination folder into the VM.")
        .Replace("Type or paste into the console: install VMware Tools for a shared clipboard.", "Copy the guest folder into the VM.")
        .Replace("It has no network, so the paste goes through the console: the design carries files by copy and paste.", "Keep the machine offline during transfer.")
        .Replace("with Enhanced session, copy them in the host's File Explorer and paste in the VM's.", "use approved transfer media.")
        .Replace("Copy files between the VMs through the host: with Enhanced session on, copy in one VM's File Explorer and paste in the other's. On Server Core, use a shared folder or a small virtual disk.", "Use approved transfer media and keep the root offline.")
        .Replace("Paste it with Enhanced session, or use " + LabHost.TypedPaste + " ", "")
        .Replace("Type or paste it. ", "");

    public static string? ManualNote(GuideAction action, string? note)
    {
        if (action.Input == null) return note == null ? null : ManualText(note);
        if (note == null) return action.Input;
        // Preserve cautions while replacing clipboard-only substitutions with the interactive prompt.
        var detail = action.Operation switch
        {
            "Set-UsbPassthrough" => "Keep the VM off during configuration. The script backs up the VMX and asks for its filename. Starting the VM takes the device away from the host and other VMs.",
            "New-ServerBuilder" => "The reference VM starts disconnected. Use temporary connectivity only if the design permits it.",
            "Set-TransferLabel" or "Restore-CA" or "Approve-TestRequest" => "",
            _ => note
        };
        return (action.Input + " " + ManualText(detail)).TrimEnd();
    }

    private static string CrLf(string text) => text.ReplaceLineEndings("\r\n").TrimEnd() + "\r\n";

    // Use a BOM for non-ASCII PowerShell (Windows PowerShell 5.1). Support files always retain their original bytes.
    private static byte[] ScriptBytes(string text) => Encoding.UTF8.GetBytes((text.Any(c => c > 127) ? "\uFEFF" : "") + CrLf(text));

    private static string Body(GuideExportCommand cmd)
    {
        var script = cmd.ScriptText.TrimEnd();
        if (cmd.Action.Operation is "Approve-TestRequest" or "Install-TestCertificate"
            || script.Contains("<request ID>") || script.Contains("<KRA request ID>"))
        {
            return """
                $id = Read-Host 'Request ID from the preceding request on this CA'
                if ($id -notmatch '^[1-9][0-9]*$') { throw 'Enter the numeric request ID.' }
                """ + "\n" + script.Replace("<request ID>", "$id").Replace("<KRA request ID>", "$id");
        }
        if (script.Contains("SecurityServer-<version>.msi"))
        {
            return """
                $installer = Read-Host 'Full path to the verified SecurityServer installer'
                if ($installer -notlike '*.msi' -or !(Test-Path -LiteralPath $installer -PathType Leaf)) { throw 'Installer not found.' }
                """ + "\n" + Regex.Replace(script, @"-InstallerPath '[^']*SecurityServer-<version>\.msi'", _ => "-InstallerPath $installer");
        }
        switch (cmd.Action.Operation)
        {
            case "Test-InstallationMedia" when cmd.Action.Destination == "SOURCE":
                return """
                    $iso = Read-Host 'Full path to the installation ISO'
                    if ($iso -notlike '*.iso' -or !(Test-Path -LiteralPath $iso -PathType Leaf)) { throw 'ISO not found.' }
                    Get-FileHash -LiteralPath $iso -Algorithm SHA256 | Format-List Path, Hash
                    """;
            case "Restore-CA":
                return """
                    $backup = Read-Host 'Full path of the backup folder created on this CA'
                    if (!(Test-Path -LiteralPath $backup -PathType Container)) { throw 'Backup folder not found.' }
                    """ + "\n" + Regex.Replace(script, @"-BackupFolder .+\\<the folder the backup created>'?", _ => "-BackupFolder $backup");
            case "Set-UsbPassthrough":
                return """
                    $device = Read-Host 'USB device VID:PID (four hex digits each)'
                    if ($device -notmatch '^[0-9a-f]{4}:[0-9a-f]{4}$') { throw 'Invalid VID:PID.' }
                    """ + "\n" + script.Replace("-AutoConnect " + LabVmware.ExampleUsbDevice, "-AutoConnect $device", StringComparison.Ordinal);
            case "Set-TransferLabel":
                return """
                    $letter = Read-Host 'USB transfer drive letter (one letter)'
                    if ($letter -notmatch '^[A-Z]$' -or "$($letter):" -eq $env:SystemDrive) { throw 'Invalid drive.' }
                    $disk = Get-Partition -DriveLetter $letter | Get-Disk
                    if ($disk.BusType -ne 'USB' -or $disk.IsBoot -or $disk.IsSystem) { throw 'Select the USB transfer drive.' }
                    Get-Volume -DriveLetter $letter | Format-Table DriveLetter, FileSystemLabel, Size | Out-Host
                    if ((Read-Host 'Type the drive letter again to confirm relabeling') -ne $letter) { throw 'Cancelled.' }
                    """ + "\n" + script.Replace("-DriveLetter E ", "-DriveLetter $letter ", StringComparison.Ordinal);
            case "New-ServerBuilder" or "New-DesktopBuilder" or "New-ClientBuilder":
                return """
                    $iso = Read-Host 'Full path to the verified installation ISO'
                    if ($iso -notlike '*.iso' -or !(Test-Path -LiteralPath $iso -PathType Leaf)) { throw 'ISO not found.' }
                    """ + "\n" + Regex.Replace(script, @"-IsoPath '(?:''|[^'])*'", _ => "-IsoPath $iso");
            default:
                return script;
        }
    }

    private static string Script(string guide, string stepTitle, string workDir, GuideExportCommand cmd,
        IEnumerable<GuideSupport> assets)
    {
        var action = cmd.Action;
        var body = Body(cmd);
        if (Regex.IsMatch(body, @"<(?:version|[^<>\r\n]*request ID|the folder the backup created|YOUR-PRODUCT-KEY|CONFIRMATION-ID|first VPN address|last VPN address)>"))
            throw new InvalidDataException("Complete the configuration for " + cmd.Label + " before exporting.");
        var script = new StringBuilder();
        script.AppendLine("# PKI Foundry for AD CS | " + Flat(guide));
        script.AppendLine("# Section: " + cmd.StepCode + " - " + Flat(stepTitle));
        script.AppendLine("# Run on: " + action.Destination + " | " + action.Status + (action.AsTestUser ? " | Test user" : ""));
        if (action.Affects != null) script.AppendLine("# Affects: " + Flat(action.Affects));
        script.AppendLine("# Task: " + Flat(cmd.Label));
        script.AppendLine("# Work folder: " + Flat(workDir));
        if (ManualNote(action, cmd.Note) is { } note) script.AppendLine("# " + Flat(note));
        if (cmd.Confirmation != null) script.AppendLine("# Confirm: " + Flat(cmd.Confirmation));
        script.AppendLine("Set-StrictMode -Version 2.0");
        script.AppendLine("$ErrorActionPreference = 'Stop'");
        // A carried helper lives on the sending machine in the package. Its recipient verifies
        // the local copy against the same original bytes, independently of the exchange disk.
        foreach (Match match in Regex.Matches(body, @"(?im)(?:^|;)\s*(?:&\s+)?\.\\([\w.-]+\.ps1)\b"))
        {
            var name = match.Groups[1].Value;
            var required = assets.Where(a => string.Equals(a.FileName, name, StringComparison.OrdinalIgnoreCase)
                && (a.Destinations.Contains(action.Destination, StringComparer.OrdinalIgnoreCase) || a.ReceiveOn == action.Destination)).ToList();
            if (required.Count == 0 || required.Select(a => Convert.ToHexString(SHA256.HashData(a.Bytes))).Distinct().Count() != 1)
                throw new InvalidDataException($"Missing or ambiguous dependency {name} for {action.Destination}.");
            if (required.Any(a => a.ReceiveOn == action.Destination))
            {
                var hash = Convert.ToHexString(SHA256.HashData(required[0].Bytes));
                script.AppendLine("$received = " + LabHost.Quote(Path.Combine(workDir, name)));
                script.AppendLine("if ((Get-FileHash -LiteralPath $received -Algorithm SHA256).Hash -ne '" + hash + "') { throw 'Missing or changed transferred script. Stop and repeat the handoff.' }");
                script.AppendLine("Write-Host 'Verified " + name + " SHA-256 " + hash + "'");
            }
        }
        foreach (var asset in assets.Where(a => a.Destinations.Contains(action.Destination, StringComparer.OrdinalIgnoreCase)))
        {
            // A carrier also needs the files being handed off, even when this command doesn't invoke them.
            if (!body.Contains(asset.FileName, StringComparison.OrdinalIgnoreCase)
                && !(action.Operation == "Send-TransferFiles" && asset.WorkFolder != workDir)
                && !(asset.FileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && body.Contains(".ps1", StringComparison.OrdinalIgnoreCase)))
                continue;
            var folder = LabHost.Quote(asset.WorkFolder);
            var dest = LabHost.Quote(Path.Combine(asset.WorkFolder, asset.FileName));
            script.AppendLine("$sourceFile = Join-Path $PSScriptRoot " + LabHost.Quote(Path.Combine("Support", asset.FileName)));
            script.AppendLine("if ((Get-FileHash -LiteralPath $sourceFile -Algorithm SHA256).Hash -ne '" + Convert.ToHexString(SHA256.HashData(asset.Bytes))
                + "') { throw 'Missing or changed support file. Restore the matching package.' }");
            script.AppendLine("New-Item -ItemType Directory -Force -Path " + folder + " | Out-Null");
            script.AppendLine("Copy-Item -LiteralPath $sourceFile -Destination " + dest + " -Force");
        }
        // Numbered files share a console. A deployment script may change directory, even on failure.
        script.AppendLine("$guideLocation = Get-Location");
        script.AppendLine("try {");
        script.AppendLine(body);
        script.AppendLine("} finally { Set-Location -LiteralPath $guideLocation.Path }");
        return script.ToString();
    }

    public static IReadOnlyList<GuideExportFile> BuildPackage(string guideTitle, string? targetName, string workDir,
        string? transferHint, IReadOnlyList<GuideExportStep> steps, string? identity = null)
    {
        var files = new Dictionary<string, GuideExportFile>(StringComparer.OrdinalIgnoreCase);
        var assets = steps.SelectMany(s => s.Commands).Select(c => c.Support).OfType<GuideSupport>().ToList();
        var index = new StringBuilder();
        index.AppendLine("PKI FOUNDRY FOR AD CS  |  " + guideTitle);
        if (identity != null) index.AppendLine(identity);
        index.AppendLine($"Generated {DateTimeOffset.UtcNow:u}  |  Foundry {ProjectOverviews.AppVersion}");
        if (targetName != null) index.AppendLine("Guide subject: " + targetName);
        index.AppendLine("Working folder: " + workDir);
        index.AppendLine();
        index.AppendLine("DELIVERY");
        index.AppendLine("The HOST folder is for the hypervisor only. Copy to each server only the folder with its name, with the Support folder inside it.");
        index.AppendLine(@"Use a local staging folder such as C:\FoundryStage before the first-boot step creates the lab folder. Never run from removable media.");
        index.AppendLine("Keep packages outside the " + LabTransfer.DiskFolder + " exchange folder. Handoffs replace its contents.");
        index.AppendLine("Open Windows PowerShell in the copied folder. Use elevation unless a step specifies a test user.");
        index.AppendLine("Stage recipient folders before handing off requests or evidence. Bring the transfer volume online first if needed.");
        index.AppendLine("On the first boot use the planned VM name to identify the guest. Windows may still show its temporary name.");
        index.AppendLine(@"Run numbered files individually, for example .\01-01 followed by Tab. Never run Support files directly.");
        index.AppendLine("The numbered files stage and verify their dependencies automatically.");
        index.AppendLine("Review each action first. Respect all stops and confirmations. Foundry does not execute these scripts.");
        if (transferHint != null) index.AppendLine(transferHint);
        index.AppendLine();
        index.AppendLine("EXECUTION ORDER");
        foreach (var step in steps)
        {
            index.AppendLine();
            index.AppendLine($"[{step.Number:00}] {step.Title}");
            if (step.Intro != null) index.AppendLine(ManualText(step.Intro));
            foreach (var instruction in step.Instructions ?? []) index.AppendLine("  " + instruction);
            foreach (var cmd in step.Commands)
            {
                var action = cmd.Action;
                var prefix = $"  {cmd.StepCode,-5} ";
                if (cmd.Support is { } support)
                {
                    foreach (var location in support.Destinations.Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        var relative = Path.Combine(Segment(location), "Support", support.FileName);
                        var asset = new GuideExportFile(relative, support.Bytes, cmd.StepNumber, cmd.CommandNumber, true);
                        if (!files.TryAdd(relative, asset) && files[relative].Sha256 != asset.Sha256)
                            throw new InvalidDataException("Conflicting support files: " + relative);
                        index.AppendLine(prefix + relative + (cmd.Done ? "  [previously staged, included for reuse]" : "  [dependency]"));
                    }
                    continue;
                }
                if (cmd.Done)
                {
                    index.AppendLine(prefix + "[Completed earlier] " + action.Destination + "  " + cmd.Label);
                    continue;
                }
                if (!HasDelivery(action, cmd.ScriptText, cmd.Done, cmd.Support))
                {
                    index.AppendLine(prefix + action.Destination + "  " + cmd.Label);
                    index.AppendLine("        " + (IsUrlOnly(cmd.ScriptText) ? "Download URL: " : "Manual: ") + cmd.ScriptText);
                }
                else
                {
                    var relative = Path.Combine(Segment(action.Destination), cmd.FileName);
                    var bytes = ScriptBytes(Script(guideTitle, step.Title, workDir, cmd, assets));
                    files.Add(relative, new(relative, bytes, cmd.StepNumber, cmd.CommandNumber));
                    index.AppendLine(prefix + relative + "  [" + action.Status + (action.AsTestUser ? " | Test user" : "") + "]");
                    index.AppendLine("        " + cmd.Label);
                }
                if (ManualNote(action, cmd.Note) is { } note) index.AppendLine("        " + note);
                if (cmd.Confirmation != null) index.AppendLine("        Confirm: " + cmd.Confirmation);
            }
            if (step.Stop != null) index.AppendLine("  STOP / CHECK: " + step.Stop);
            if (step.Acknowledge != null) index.AppendLine("  CONFIRM: " + step.Acknowledge);
        }
        index.AppendLine();
        index.AppendLine("FILE INTEGRITY  |  Compare SHA-256 values with the original index before use.");
        index.AppendLine("Get-ChildItem -Recurse -File | Get-FileHash -Algorithm SHA256 | Format-List Path, Hash");
        foreach (var file in files.Values) index.AppendLine(file.Sha256 + "  " + file.FileName);
        return [new(ManifestFileName, Encoding.UTF8.GetBytes(CrLf(index.ToString())), 0, 0), .. files.Values];
    }

    /// <summary>Publish only complete, independent revisions. Never merge packages or clear the user's media.</summary>
    public static string WritePackage(string outputDirectory, IReadOnlyList<GuideExportFile> files)
    {
        var parent = Path.GetFullPath(outputDirectory);
        var relative = Path.GetRelativePath(Path.GetPathRoot(parent)!, parent);
        if (string.Equals(relative.Split(Path.DirectorySeparatorChar)[0], LabTransfer.DiskFolder, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Select the drive root or a folder outside the temporary exchange directory.");
        var revision = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture)
            + "-" + Guid.NewGuid().ToString("N")[..8];
        var final = Path.Combine(parent, revision);
        var staging = final + ".partial";
        if (Directory.Exists(staging)) throw new IOException("Staging folder already exists.");
        foreach (var file in files)
        {
            if (file.FileName.Split('/', '\\').Any(part => part is "" or "." or ".." || part.EndsWith('.')
                || part.Any(ch => !char.IsAsciiLetterOrDigit(ch) && ch is not ('-' or '_' or '.'))))
                throw new InvalidDataException("Invalid package path: " + file.FileName);
        }
        Directory.CreateDirectory(staging);
        foreach (var file in files.OrderBy(f => f.FileName == ManifestFileName))
        {
            var path = Path.Combine(staging, file.FileName);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            stream.Write(file.Bytes);
        }
        Directory.Move(staging, final);
        return final;
    }
}
