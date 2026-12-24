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
    public static LabRunbookDocument Build(LabProject project, IReadOnlyList<PlannedModule> journey, string? contentRoot = null, DateTimeOffset? at = null, bool includeNotes = true)
    {
        var now = at ?? DateTimeOffset.UtcNow;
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
        else if (hosting == LabEnvironment.HostingVmware && LabVmware.HardwareKeyHolders(design, plan).Count > 0)
        {
            RegisterScript(LabVmware.UsbScriptRelative, "USB passthrough for hardware keys (VMware Workstation)");
        }

        foreach (var step in ordered)
        {
            if (CaPreflight.Problem(project, step.Module.Id, now) != null) continue;
            RegisterScript(step.Module.Script, step.Module.Title);
            if (LabCa.IsRoot(step.Module.Id) && CaPreflight.Problem(project, LabCa.EnterpriseOf(step.Module.Id), now) == null
                && LabCa.Machine(plan, LabCa.EnterpriseOf(step.Module.Id)) != null)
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
            var note = includeNotes ? latestProgress?.Note : null;

            var (targets, commands) = CommandsForStep(mod.Id, project, plan, design, folder, now);
            var problem = CaPreflight.Problem(project, mod.Id, now);
            if (problem is not null)
                commands = [];

            RunbookScriptRef? sref = null;
            if (problem == null && !string.IsNullOrWhiteSpace(mod.Script))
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
                problem ?? mod.Concept ?? "",
                problem ?? mod.Summary,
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

        sb.AppendLine("# " + project.Name + ": as-built guide");
        sb.AppendLine();
        sb.AppendLine("> Generated " + generatedAt.ToUniversalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC by " + ReportWriter.ProductName + " " + ProjectOverviews.AppVersion + ". Foundry writes scripts and guides; it does not run them.");
        sb.AppendLine();
        if (LabDesigner.Architecture(design) != LabPresets.Custom)
            sb.AppendLine("- " + LabCompatibility.For(design, project.Hardened?.Design.Scope).Summary);
        foreach (var ca in CaState.All(project, generatedAt)) sb.AppendLine("- " + ca.Summary);
        if (CaPreflight.Applies(project)) sb.AppendLine(HardenedAssessment.Evaluate(project, generatedAt).Markdown);
        sb.AppendLine("## Overview & PKI Security Posture");
        sb.AppendLine();
        sb.AppendLine(scorecard.Comparable
            ? "- **PKI Security Posture:** " + scorecard.Score + " / " + scorecard.MaxScore + " (" + scorecard.Band + ")"
            : "- **Progress:** " + LabStops.Describe(scorecard.Parts) + ". " + LabScorecard.NotComparedYet);
        sb.AppendLine("- **Organization:** " + (string.IsNullOrWhiteSpace(project.Organization) ? "(not named)" : project.Organization));
        sb.AppendLine("- **Architecture:** " + LabDesigner.Title(LabDesigner.Architecture(design)));
        sb.AppendLine("- **Hierarchies:** " + string.Join(", ", LabHierarchies.All(design).Select(h => h.Title + " (" + h.ChainLabel + ")")));
        sb.AppendLine("- **Hosting & Connectivity:** " + LabEnvironment.HostingInfo(LabEnvironment.Hosting(design)).Title + " · " + LabEnvironment.ConnectivityInfo(LabEnvironment.Connectivity(design)).Title);
        sb.AppendLine("- **Working Directory:** `" + LabWorkspace.Folder(project) + "`");
        sb.AppendLine("- **Domain:** " + (DirectoryTarget.Domain(project) ?? "(none / standalone)"));
        sb.AppendLine("- **Completion:** " + runbook.Steps.Count(s => s.Availability == ModuleAvailability.Recorded) + " of " + runbook.Steps.Count + " planned steps recorded"
            + (runbook.Steps.Count(s => s.Availability == ModuleAvailability.InPlace) is > 0 and var inPlace ? ", " + inPlace + " in place and not checked" : ""));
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
                sb.AppendLine("| `" + m.Name + "` | " + m.Title + " | " + m.Os + " | " + (m.KnownAddress ?? "—") + " | " + net + " |");
            }

            sb.AppendLine();
        }

        Suggestions("## Still to do in this lab", scorecard.StillToDo);
        if (scorecard.Comparable)
            Suggestions("## " + LabScorecard.ProductionHeading, scorecard.ForProduction);

        void Suggestions(string heading, IReadOnlyList<ScoreItem> items)
        {
            if (items.Count == 0)
                return;
            sb.AppendLine(heading);
            sb.AppendLine();
            foreach (var rec in items)
                sb.AppendLine("- **" + rec.Title + "** (" + rec.Earned + "/" + rec.Max + " points, " + rec.Category + "): " + rec.NextTime);
            sb.AppendLine();
        }

        sb.AppendLine("## Sequential Build & Test Guide");
        sb.AppendLine();
        string? lastGroup = null;
        foreach (var original in runbook.Steps)
        {
            var step = CaPreflight.Problem(project, original.ModuleId, generatedAt) is { } problem
                ? original with { Commands = [], Concept = problem, Summary = problem, ScriptBundlePath = null, ScriptSha256 = null }
                : original;
            if (!string.Equals(lastGroup, step.GroupTitle, StringComparison.Ordinal))
            {
                lastGroup = step.GroupTitle;
                sb.AppendLine("### " + step.GroupTitle);
                sb.AppendLine();
            }

            var statusBadge = step.Availability == ModuleAvailability.Recorded
                ? "Recorded" + (step.RecordedAt is { } at ? " (" + at.ToUniversalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC)" : "")
                : step.Availability == ModuleAvailability.InPlace ? LabInPlace.Label : step.Availability.ToString();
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

    internal static bool CurrentCaCommands(LabProject project, LabRunbookDocument book)
    {
        var plan = LabInventory.Plan(project);
        var design = DesignAnswers.Latest(project.Answers);
        var folder = LabWorkspace.Folder(project);
        var now = DateTimeOffset.UtcNow;
        return book.Steps.Where(step => LabCa.IsCaStep(step.ModuleId)).All(step =>
            step.Commands.SequenceEqual(CommandsForStep(step.ModuleId, project, plan, design, folder, now).Commands));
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
        string folder, DateTimeOffset? at = null)
    {
        var cmds = new List<RunbookCommand>();
        var targets = new List<string>();
        void AddTarget(string name)
        {
            if (!string.IsNullOrWhiteSpace(name) && !targets.Contains(name, StringComparer.OrdinalIgnoreCase))
                targets.Add(name);
        }

        string Prefix(string command) =>
            command.StartsWith(".\\", StringComparison.Ordinal) ? LabHost.Location(folder) + "; " + command : command;

        switch (moduleId)
        {
            case "lab-vms":
            {
                AddTarget("Hyper-V Host");
                if (LabCommands.Vms(plan, project.HyperVHost) is { } vms)
                {
                    foreach (var l in vms.Lines)
                        cmds.Add(new RunbookCommand(l.Label ?? "Run command", l.Command is null ? "# Manual step in the VM console: no command to run." : Prefix(l.Command), l.Detail));
                }

                if (LabCommands.Addresses(plan, design.TryGetValue(DesignAnswers.QuestionVmBuild, out var vb) ? vb : null, LabWorkspace.UseDataDisk(project), folder) is { } addrs)
                {
                    foreach (var l in addrs.Lines.Where(l => !string.IsNullOrWhiteSpace(l.Command)))
                        cmds.Add(new RunbookCommand("Guest network & rename: " + l.Label, l.Command!, l.Detail));
                }

                break;
            }
            case LabVmware.Module:
            {
                AddTarget("VMware Workstation Pro host");
                if (LabVmware.Commands(design, plan) is { } vmware)
                {
                    foreach (var l in vmware.Lines)
                        cmds.Add(new RunbookCommand(l.Label, l.Command is null ? "# Manual step in VMware Workstation: no command to run." : Prefix(l.Command), l.Detail));
                }

                if (LabCommands.Addresses(plan, LabEnvironment.HostingVmware, false, folder) is { } vmwareAddrs)
                {
                    foreach (var l in vmwareAddrs.Lines.Where(l => !string.IsNullOrWhiteSpace(l.Command)))
                        cmds.Add(new RunbookCommand("Guest network & rename: " + l.Label, l.Command!, l.Detail));
                }

                break;
            }
            case "lab-server-readiness":
            {
                if (!LabEnvironment.IsVirtualized(design.TryGetValue(DesignAnswers.QuestionVmBuild, out var built) ? built : null)
                    && LabCommands.BuildSheet(plan, design) is { } sheet)
                {
                    foreach (var l in sheet.Lines)
                        cmds.Add(new RunbookCommand("Build sheet: " + l.Label, "# Install and connect as described; no command to run.", null));
                    if (LabCommands.Addresses(plan, built, false, folder) is { } manualAddrs)
                    {
                        foreach (var l in manualAddrs.Lines.Where(l => !string.IsNullOrWhiteSpace(l.Command)))
                            cmds.Add(new RunbookCommand("Guest network & rename: " + l.Label, l.Command!, l.Detail));
                    }
                }

                foreach (var m in plan.ToRead)
                {
                    AddTarget(m.Name);
                    var outFile = folder + "\\server-readiness-" + m.Name + ".json";
                    cmds.Add(new RunbookCommand(
                        m.Name + " (" + m.Title + ")",
                        LabWorkspace.CreateFolderCommand(folder) + "; " + LabHost.Location(folder) + "; .\\Get-LabServerReadiness.ps1 -IntendedRole " + m.ReadinessRole + " -OutputPath " + LabHost.PathArg(outFile)));
                }

                break;
            }
            case "lab-ad-ds-dns":
            {
                var dc = plan.Machines.FirstOrDefault(m => m.Key == LabNames.DomainController);
                if (dc is not null) AddTarget(dc.Name);
                cmds.Add(new RunbookCommand((dc?.Name ?? "Domain controller") + " · promote forest root DC",
                    LabHost.Location(folder) + "; .\\New-LabDirectory.ps1 -Lab -TargetPath " + LabHost.PathArg(folder + "\\lab-directory.target.json")));
                break;
            }
            case "lab-child-domain":
            {
                var child = plan.Machines.FirstOrDefault(m => m.Key == LabNames.ChildDomainController);
                if (child is not null) AddTarget(child.Name);
                cmds.Add(new RunbookCommand((child?.Name ?? "Child domain controller") + " · promote child DC",
                    LabHost.Location(folder) + "; .\\New-LabChildDomain.ps1 -Lab -TargetPath " + LabHost.PathArg(folder + "\\lab-directory.target.json")));
                break;
            }
            case "lab-directory-check":
            {
                var dc = plan.Machines.FirstOrDefault(m => m.Key == LabNames.DomainController);
                if (dc is not null) AddTarget(dc.Name);
                cmds.Add(new RunbookCommand((dc?.Name ?? "Domain controller") + " · verify AD DS & DNS",
                    LabHost.Location(folder) + "; .\\Get-LabDirectoryCheck.ps1 -TargetPath " + LabHost.PathArg(folder + "\\lab-directory.target.json") + " -OutputPath " + LabHost.PathArg(folder + "\\directory-check.json")));
                break;
            }
            case "lab-ad-baseline":
            {
                var dc = plan.Machines.FirstOrDefault(m => m.Key == LabNames.DomainController);
                if (dc is not null) AddTarget(dc.Name);
                cmds.Add(new RunbookCommand((dc?.Name ?? "Domain controller") + " · create OU=Tier0,OU=Admin & Tier 0 admin",
                    LabHost.Location(folder) + "; .\\New-LabTier0Baseline.ps1 -Lab -TargetPath " + LabHost.PathArg(folder + "\\lab-directory.target.json")));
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
                if (CaPreflight.Problem(project, ca, at) != null) break;
                var h = LabCa.Hierarchy(ca);
                if (LabCa.IsEnterprise(ca))
                {
                    var root = LabCa.Machine(plan, LabCa.RootOf(ca));
                    if (root is not null) AddTarget(root.Name);
                    if (LabCa.RequestLine(project, ca, at) is { } req)
                        cmds.Add(new RunbookCommand((machine?.Name ?? "Issuing CA") + " · create subordinate CA CSR", Prefix(req),
                            CaPreflight.Applies(project) ? "Keep the original request and .evidence.json on the issuer. Record the request SHA-256 independently and enter it on the root before confirming the common name. Retain all ceremony JSON files." : null));
                    if (LabCa.ApproveLineFor(project, h, at) is { Length: > 0 } approve)
                        cmds.Add(new RunbookCommand((root?.Name ?? "Offline Root CA") + " · approve & sign subordinate CSR", Prefix(approve)));
                    if (machine is not null)
                        cmds.Add(new RunbookCommand((root?.Name ?? "Offline Root CA") + " · gather root .crt, .crl, and issued .cer", LabCa.GatherLine(project, machine, h)));
                    if (root is not null && LabCa.InstallSubordinateLine(project, root, ca, at) is { Length: > 0 } completion)
                        cmds.Add(new RunbookCommand((machine?.Name ?? "Issuing CA") + " · publish root, install issued cert, and start CertSvc", Prefix(completion)));
                }
                else if (LabCa.InstallLine(project, plan, ca, at) is { } install)
                {
                    cmds.Add(new RunbookCommand((machine?.Name ?? "CA") + " · install " + LabCa.CaName(project, ca), Prefix(install)));
                }

                if (LabDesigner.Architecture(design) == LabPresets.Hardened)
                    cmds.Add(new RunbookCommand((machine?.Name ?? "CA") + " · enable CA auditing (AuditFilter 127)", LabCa.AuditLine));
                cmds.Add(new RunbookCommand((machine?.Name ?? "CA") + " · verify CertSvc & CA certificate", LabCa.Verify(project, ca)));
                if (ca == LabCa.Root && LabCa.IssuesDirectly(plan) && LabCa.InstallLine(project, plan, ca, at) != null)
                {
                    var name = LabCaNames.Root(project);
                    cmds.Add(new("Create an ECDSA P-256 request on the standalone CA", LabWorkspace.CreateFolderCommand(folder) + "; " + LabCa.TestRequestLine(folder)));
                    cmds.Add(new("Submit and record the pending request ID", LabCa.TestSubmitLine(name, folder),
                        "Stay in this elevated PowerShell session. Verify $id identifies your request before approving it."));
                    cmds.Add(new("Approve this request", LabCa.TestIssueLine));
                    cmds.Add(new("Retrieve and install the certificate", LabCa.TestRetrieveLine(name, folder)));
                    cmds.Add(new("Compare subject key and issuer signature", LabCa.TestCheck(folder),
                        LabCa.SignatureExpect(LabCa.KeyAlgorithm(project, ca) ?? "")));
                }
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
                    ocspIsMlDsa,
                    LabCommands.ExtraOcsp(project));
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
