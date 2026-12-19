using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace PkiFoundryAdcs.Domain;

public sealed record RunbookCommand(string Label, string Command, string? Note = null);

public sealed record RunbookScriptRef(
    string RelativeSourcePath,
    string BundlePath,
    string FileName,
    string? Sha256,
    IReadOnlyList<string> StepTitles,
    bool WasCopiedInLab);

public sealed record RunbookStep(
    int Number,
    string ModuleId,
    string GroupTitle,
    string Phase,
    string Title,
    ModuleAvailability Availability,
    DateTimeOffset? RecordedAt,
    string? RatificationText,
    string? OperatorNote,
    string Concept,
    string Summary,
    IReadOnlyList<string> Targets,
    string? ScriptBundlePath,
    string? ScriptSha256,
    IReadOnlyList<RunbookCommand> Commands);

public sealed record LabRunbookDocument(
    IReadOnlyList<RunbookStep> Steps,
    IReadOnlyList<RunbookScriptRef> Scripts,
    string? TargetJson);

/// <summary>
/// Builds the complete, ordered as-built guide (Runbook) and complete script manifest for a lab.
/// Includes every applicable step and every script that the design would generate — even if the operator
/// did not manually download or record that step yet.
/// </summary>
public static class LabRunbook
{
    public static LabRunbookDocument Build(LabProject project, IReadOnlyList<PlannedModule> journey, string? contentRoot = null)
    {
        var design = DesignAnswers.Latest(project.Answers);
        var plan = LabInventory.Plan(project);
        var folder = LabWorkspace.Folder(project);
        var ordered = OrderModules(journey);

        // Track every unique script needed by this lab in first-appearance order.
        var scriptOrder = new List<string>();
        var scriptStepTitles = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        void RegisterScript(string? relativePath, string stepTitle)
        {
            if (string.IsNullOrWhiteSpace(relativePath))
                return;
            var norm = relativePath.Replace('\\', '/');
            if (!scriptStepTitles.TryGetValue(norm, out var list))
            {
                list = [];
                scriptStepTitles[norm] = list;
                scriptOrder.Add(norm);
            }

            if (!list.Contains(stepTitle, StringComparer.Ordinal))
                list.Add(stepTitle);
        }

        // Pre-register Hyper-V template preparation helper scripts when Hyper-V hosting is chosen.
        var hosting = LabEnvironment.Hosting(design);
        if (hosting == LabEnvironment.HostingHyperV)
        {
            RegisterScript("build/lab/hyperv-vms/New-LabTemplateVm.ps1", "Lab environment preparation (Hyper-V templates)");
            RegisterScript("build/lab/hyperv-vms/Update-LabTemplate.ps1", "Lab environment preparation (offline template patching)");
        }

        foreach (var step in ordered)
        {
            RegisterScript(step.Module.Script, step.Module.Title);
            if (LabCa.IsRoot(step.Module.Id) && plan.Machines.Any(m => m.Key == LabNames.IssuingCa || m.Key == LabNames.IssuingCa2 || m.Key == LabNames.IssuingCa3))
                RegisterScript("build/lab/root-ca/Approve-LabSubordinateRequest.ps1", step.Module.Title + " (subordinate request signing)");
        }

        var copiedFileNames = project.ScriptArtifacts
            .Select(a => Path.GetFileName(a.RelativePath))
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var scriptRefs = new List<RunbookScriptRef>();
        var bundleBySource = new Dictionary<string, RunbookScriptRef>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < scriptOrder.Count; i++)
        {
            var rel = scriptOrder[i];
            var fileName = Path.GetFileName(rel);
            var bundlePath = string.Format(CultureInfo.InvariantCulture, "scripts/{0:D2}-{1}", i + 1, fileName);
            string? sha = null;
            if (!string.IsNullOrWhiteSpace(contentRoot))
            {
                var full = Path.Combine(contentRoot, rel.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(full))
                    sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(full)));
            }

            var item = new RunbookScriptRef(
                rel,
                bundlePath,
                fileName,
                sha,
                scriptStepTitles[rel],
                copiedFileNames.Contains(fileName));
            scriptRefs.Add(item);
            bundleBySource[rel] = item;
        }

        var runbookSteps = new List<RunbookStep>();
        var number = 0;
        foreach (var planned in ordered)
        {
            number++;
            var mod = planned.Module;
            var groupId = LabStepGroups.Of(mod);
            var groupTitle = LabStepGroups.Title(groupId, design);
            var phase = JourneyPlanner.PhaseTitle(JourneyPlanner.PhaseOf(mod));
            var latestProgress = JourneyPlanner.LatestProgress(project, mod.Id);
            var recordedAt = planned.Availability == ModuleAvailability.Recorded ? latestProgress?.At : null;
            var rat = latestProgress?.Ratification ?? LabRatification.Current(project, mod.Id);
            var ratText = rat is null ? null : LabRatification.Describe(rat);
            var note = latestProgress?.Note;

            var (targets, commands) = CommandsForStep(mod.Id, project, plan, design, folder);

            RunbookScriptRef? sref = null;
            if (!string.IsNullOrWhiteSpace(mod.Script))
                bundleBySource.TryGetValue(mod.Script.Replace('\\', '/'), out sref);

            runbookSteps.Add(new RunbookStep(
                number,
                mod.Id,
                groupTitle,
                phase,
                mod.Title,
                planned.Availability,
                recordedAt,
                ratText,
                note,
                mod.Concept ?? "",
                mod.Summary,
                targets,
                sref?.BundlePath,
                sref?.Sha256,
                commands));
        }

        return new LabRunbookDocument(runbookSteps, scriptRefs, DirectoryTarget.Json(project));
    }

    public static string WriteMarkdown(
        LabProject project,
        LabRunbookDocument runbook,
        LabScorecardResult scorecard,
        DateTimeOffset generatedAt)
    {
        var design = DesignAnswers.Latest(project.Answers);
        var plan = LabInventory.Plan(project);
        var sb = new StringBuilder();

        sb.AppendLine("# " + project.Name + " — As-Built Lab Guide & Runbook");
        sb.AppendLine();
        sb.AppendLine("> Generated " + generatedAt.ToUniversalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC by " + ReportWriter.ProductName + " " + ProjectOverviews.AppVersion + ". Foundry writes scripts and guides; it does not run them.");
        sb.AppendLine();
        sb.AppendLine("## Overview & PKI Security Posture");
        sb.AppendLine();
        sb.AppendLine("- **PKI Security Posture:** " + scorecard.Score + " / " + scorecard.MaxScore + " (" + scorecard.Band + ")");
        sb.AppendLine("- **Organization:** " + (string.IsNullOrWhiteSpace(project.Organization) ? "(not named)" : project.Organization));
        sb.AppendLine("- **Architecture:** " + LabDesigner.Title(LabDesigner.Architecture(design)));
        sb.AppendLine("- **Hierarchies:** " + string.Join(", ", LabHierarchies.All(design).Select(h => h.Title + " (" + h.ChainLabel + ")")));
        sb.AppendLine("- **Hosting & Connectivity:** " + LabEnvironment.HostingInfo(LabEnvironment.Hosting(design)).Title + " · " + LabEnvironment.ConnectivityInfo(LabEnvironment.Connectivity(design)).Title);
        sb.AppendLine("- **Working Directory:** `" + LabWorkspace.Folder(project) + "`");
        sb.AppendLine("- **Domain:** " + (DirectoryTarget.Domain(project) ?? "(none / standalone)"));
        sb.AppendLine("- **Completion:** " + runbook.Steps.Count(s => s.Availability == ModuleAvailability.Recorded) + " of " + runbook.Steps.Count + " planned steps recorded");
        sb.AppendLine();

        if (plan.Machines.Count > 0)
        {
            sb.AppendLine("## Lab Machine Inventory");
            sb.AppendLine();
            sb.AppendLine("| Machine | Role | OS | IP Address | Domain / Network |");
            sb.AppendLine("|---|---|---|---|---|");
            foreach (var m in plan.Machines)
            {
                var net = m.Offline ? "Offline (air-gapped)" : m.DomainJoined ? "Domain-joined" : "Workgroup";
                sb.AppendLine("| `" + m.Name + "` | " + m.Title + " | " + m.Os + " | " + (m.Address ?? "—") + " | " + net + " |");
            }

            sb.AppendLine();
        }

        if (scorecard.NextTimeRecommendations.Count > 0)
        {
            sb.AppendLine("## What Your Lab Is Missing / Next-Time Recommendations");
            sb.AppendLine();
            foreach (var rec in scorecard.NextTimeRecommendations)
                sb.AppendLine("- **" + rec.Title + "** (" + rec.Earned + "/" + rec.Max + " pts — " + rec.Category + "): " + rec.NextTime);
            sb.AppendLine();
        }

        sb.AppendLine("## Sequential Build & Test Guide");
        sb.AppendLine();
        string? lastGroup = null;
        foreach (var step in runbook.Steps)
        {
            if (!string.Equals(lastGroup, step.GroupTitle, StringComparison.Ordinal))
            {
                lastGroup = step.GroupTitle;
                sb.AppendLine("### " + step.GroupTitle);
                sb.AppendLine();
            }

            var statusBadge = step.Availability == ModuleAvailability.Recorded
                ? "Recorded" + (step.RecordedAt is { } at ? " (" + at.ToUniversalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC)" : "")
                : step.Availability.ToString();
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "#### {0}. {1} — [{2}]", step.Number, step.Title, statusBadge));
            sb.AppendLine();
            if (!string.IsNullOrWhiteSpace(step.Concept))
                sb.AppendLine("*" + step.Concept + "*");
            else if (!string.IsNullOrWhiteSpace(step.Summary))
                sb.AppendLine("*" + step.Summary + "*");
            sb.AppendLine();

            if (step.Targets.Count > 0)
                sb.AppendLine("- **Target server(s):** " + string.Join(", ", step.Targets));
            if (!string.IsNullOrWhiteSpace(step.ScriptBundlePath))
                sb.AppendLine("- **Bundled script:** `" + step.ScriptBundlePath + "`" + (step.ScriptSha256 is { Length: > 0 } h ? " (`SHA-256: " + h + "`)" : ""));
            if (!string.IsNullOrWhiteSpace(step.RatificationText))
                sb.AppendLine("- **Witness ratification:** " + step.RatificationText);
            if (!string.IsNullOrWhiteSpace(step.OperatorNote))
                sb.AppendLine("- **Operator note:** " + step.OperatorNote);

            if (step.Commands.Count > 0)
            {
                sb.AppendLine();
                foreach (var cmd in step.Commands)
                {
                    sb.AppendLine("**" + cmd.Label + "**");
                    if (!string.IsNullOrWhiteSpace(cmd.Note))
                        sb.AppendLine(cmd.Note);
                    sb.AppendLine("```powershell");
                    sb.AppendLine(cmd.Command);
                    sb.AppendLine("```");
                    sb.AppendLine();
                }
            }
            else
            {
                sb.AppendLine();
            }
        }

        if (runbook.Scripts.Count > 0)
        {
            sb.AppendLine("## Complete Script Bundle Manifest");
            sb.AppendLine();
            sb.AppendLine("| Bundled File | SHA-256 | Used By | Copied During Lab |");
            sb.AppendLine("|---|---|---|---|");
            foreach (var s in runbook.Scripts)
            {
                sb.AppendLine("| `" + s.BundlePath + "` | `" + (s.Sha256 ?? "n/a") + "` | " + string.Join(", ", s.StepTitles) + " | " + (s.WasCopiedInLab ? "Yes" : "Bundled on export") + " |");
            }

            sb.AppendLine();
        }

        return sb.ToString();
    }

    private static List<PlannedModule> OrderModules(IReadOnlyList<PlannedModule> journey)
    {
        var orderMap = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < JourneyPlanner.LabStepOrder.Count; i++)
            orderMap[JourneyPlanner.LabStepOrder[i]] = i;

        return journey
            .OrderBy(item => orderMap.TryGetValue(item.Module.Id, out var idx) ? idx : int.MaxValue)
            .ThenBy(item => item.Module.Id, StringComparer.Ordinal)
            .ToList();
    }

    private static (IReadOnlyList<string> Targets, IReadOnlyList<RunbookCommand> Commands) CommandsForStep(
        string moduleId,
        LabProject project,
        LabInventoryPlan plan,
        IReadOnlyDictionary<string, string> design,
        string folder)
    {
        var cmds = new List<RunbookCommand>();
        var targets = new List<string>();
        void AddTarget(string name)
        {
            if (!string.IsNullOrWhiteSpace(name) && !targets.Contains(name, StringComparer.OrdinalIgnoreCase))
                targets.Add(name);
        }

        string Prefix(string command) =>
            command.StartsWith(".\\", StringComparison.Ordinal) ? "Set-Location " + folder + "; " + command : command;

        switch (moduleId)
        {
            case "lab-vms":
            {
                AddTarget("Hyper-V Host");
                if (LabCommands.Vms(plan, project.HyperVHost) is { } vms)
                {
                    foreach (var l in vms.Lines.Where(l => !string.IsNullOrWhiteSpace(l.Command)))
                        cmds.Add(new RunbookCommand(l.Label ?? "Run command", Prefix(l.Command!), l.Detail));
                }

                if (LabCommands.Addresses(plan, design.TryGetValue(DesignAnswers.QuestionVmBuild, out var vb) ? vb : null, LabWorkspace.UseDataDisk(project), folder) is { } addrs)
                {
                    foreach (var l in addrs.Lines.Where(l => !string.IsNullOrWhiteSpace(l.Command)))
                        cmds.Add(new RunbookCommand("Guest network & rename: " + l.Label, l.Command!, l.Detail));
                }

                break;
            }
            case "lab-server-readiness":
            {
                foreach (var m in plan.ToRead)
                {
                    AddTarget(m.Name);
                    var outFile = folder + "\\readiness-" + m.Name.ToLowerInvariant() + ".json";
                    cmds.Add(new RunbookCommand(
                        m.Name + " (" + m.Title + ")",
                        "Set-Location " + folder + "; .\\Get-LabServerReadiness.ps1 -IntendedRole " + m.ReadinessRole + " -OutputPath " + outFile));
                }

                break;
            }
            case "lab-ad-ds-dns":
            {
                var dc = plan.Machines.FirstOrDefault(m => m.Key == LabNames.DomainController);
                if (dc is not null) AddTarget(dc.Name);
                cmds.Add(new RunbookCommand((dc?.Name ?? "Domain controller") + " · promote forest root DC",
                    "Set-Location " + folder + "; .\\New-LabDirectory.ps1 -Lab -TargetPath " + folder + "\\lab-directory.target.json"));
                break;
            }
            case "lab-child-domain":
            {
                var child = plan.Machines.FirstOrDefault(m => m.Key == LabNames.ChildDomainController);
                if (child is not null) AddTarget(child.Name);
                cmds.Add(new RunbookCommand((child?.Name ?? "Child domain controller") + " · promote child DC",
                    "Set-Location " + folder + "; .\\New-LabChildDomain.ps1 -Lab -TargetPath " + folder + "\\lab-directory.target.json"));
                break;
            }
            case "lab-directory-check":
            {
                var dc = plan.Machines.FirstOrDefault(m => m.Key == LabNames.DomainController);
                if (dc is not null) AddTarget(dc.Name);
                cmds.Add(new RunbookCommand((dc?.Name ?? "Domain controller") + " · verify AD DS & DNS",
                    "Set-Location " + folder + "; .\\Get-LabDirectoryCheck.ps1 -TargetPath " + folder + "\\lab-directory.target.json -OutputPath " + folder + "\\directory-check.json"));
                break;
            }
            case "lab-ad-baseline":
            {
                var dc = plan.Machines.FirstOrDefault(m => m.Key == LabNames.DomainController);
                if (dc is not null) AddTarget(dc.Name);
                cmds.Add(new RunbookCommand((dc?.Name ?? "Domain controller") + " · create OU=Tier0,OU=Admin & Tier 0 admin",
                    "Set-Location " + folder + "; .\\New-LabTier0Baseline.ps1 -Lab -TargetPath " + folder + "\\lab-directory.target.json"));
                break;
            }
            case LabJoin.Module:
            {
                foreach (var m in LabJoin.ToJoin(plan))
                {
                    AddTarget(m.Name);
                    if (LabJoin.Line(project, plan, m) is { } line)
                        cmds.Add(new RunbookCommand(m.Name + " (" + m.Title + ")", Prefix(line)));
                }

                break;
            }
            case string ca when LabCa.IsCaStep(ca):
            {
                var machine = LabCa.Machine(plan, ca);
                if (machine is not null) AddTarget(machine.Name);
                var h = LabCa.Hierarchy(ca);
                if (LabCa.IsEnterprise(ca))
                {
                    var root = LabCa.Machine(plan, LabCa.RootOf(ca));
                    if (root is not null) AddTarget(root.Name);
                    if (LabCa.RequestLine(project, ca) is { } req)
                        cmds.Add(new RunbookCommand((machine?.Name ?? "Issuing CA") + " · create subordinate CA CSR", Prefix(req)));
                    cmds.Add(new RunbookCommand((root?.Name ?? "Offline Root CA") + " · approve & sign subordinate CSR", Prefix(LabCa.ApproveLineFor(project, h))));
                    if (machine is not null)
                        cmds.Add(new RunbookCommand((root?.Name ?? "Offline Root CA") + " · gather root .crt, .crl, and issued .cer", LabCa.GatherLine(project, machine, h)));
                    if (root is not null)
                        cmds.Add(new RunbookCommand((machine?.Name ?? "Issuing CA") + " · publish root, install issued cert, and start CertSvc", Prefix(LabCa.InstallSubordinateLine(project, root, ca))));
                }
                else if (LabCa.InstallLine(project, plan, ca) is { } install)
                {
                    cmds.Add(new RunbookCommand((machine?.Name ?? "CA") + " · install " + LabCa.CaName(project, ca), Prefix(install)));
                }

                if (LabDesigner.Architecture(design) == LabPresets.Hardened)
                    cmds.Add(new RunbookCommand((machine?.Name ?? "CA") + " · enable CA auditing (AuditFilter 127)", LabCa.AuditLine));
                cmds.Add(new RunbookCommand((machine?.Name ?? "CA") + " · verify CertSvc & CA certificate", LabCa.Verify(project, ca)));
                break;
            }
            case "lab-pki-web" or "lab-ca-publishing" or "lab-ca-publishing-2" or "lab-ca-publishing-3" or "lab-online-responder" or "lab-online-responder-pqc":
            {
                var signing = LabHierarchies.Signing(project);
                var mlDsa = LabHierarchies.MlDsa(project);
                var ocspIsMlDsa = signing is { IsMlDsa: true };
                var ocspTemplate = ocspIsMlDsa
                    ? LabTemplates.MlDsaOcspName(project, signing!.OcspKeyAlgorithm)
                    : LabTemplates.OcspName(project);
                var set = LabCommands.For(
                    moduleId,
                    plan,
                    DirectoryTarget.Domain(project),
                    DirectoryTarget.Netbios(project),
                    LabUrls.Http(project),
                    LabUrls.Ocsp(project),
                    [DirectoryTarget.Domain(project), DirectoryTarget.ForestRoot(project)],
                    signing is { Number: > 1 } ? LabCaNames.Root(project, signing.Number) : LabCaNames.Root(project),
                    signing is { Number: > 1 } ? LabCaNames.Issuing(project, signing.Number) : LabCaNames.Issuing(project),
                    ocspTemplate,
                    signing is { Number: > 1 } ? signing.IssuingKey : null,
                    signing?.Number ?? 1,
                    folder,
                    mlDsa is not null ? LabUrls.PqcOcsp(project) : null,
                    mlDsa?.Number,
                    mlDsa?.IssuingKey,
                    mlDsa is not null ? LabCaNames.Issuing(project, mlDsa.Number) : null,
                    mlDsa is not null ? LabTemplates.MlDsaOcspName(project, mlDsa.OcspKeyAlgorithm) : null,
                    ocspIsMlDsa);
                if (set is not null)
                {
                    foreach (var l in set.Lines.Where(l => !string.IsNullOrWhiteSpace(l.Command)))
                    {
                        foreach (var m in plan.Machines)
                        {
                            if ((l.Label ?? "").Contains(m.Name, StringComparison.OrdinalIgnoreCase))
                                AddTarget(m.Name);
                        }

                        cmds.Add(new RunbookCommand(l.Label ?? "Run command", Prefix(l.Command!), l.Detail));
                    }
                }

                break;
            }
            default:
            {
                if (LabExercises.For(moduleId, project, plan) is { } ex)
                {
                    foreach (var l in ex.Lines.Where(l => !string.IsNullOrWhiteSpace(l.Command)))
                    {
                        foreach (var m in plan.Machines)
                        {
                            if ((l.Label ?? "").Contains(m.Name, StringComparison.OrdinalIgnoreCase))
                                AddTarget(m.Name);
                        }

                        cmds.Add(new RunbookCommand(l.Label ?? "Run command", Prefix(l.Command!), l.Detail));
                    }
                }

                break;
            }
        }

        return (targets, cmds);
    }
}
