using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

public partial class MainWindow
{
    private static readonly HashSet<string> ExerciseGuideModules = new(StringComparer.Ordinal)
    {
        "lab-tier0-hardening",
        "lab-pki-jump",
        "lab-adcs-roles",
        "lab-ca-backup",
        "lab-auto-backup",
        "lab-crl-automation",
        "lab-pki-alerts",
        "lab-disaster-resiliency",
        "lab-ndes",
        "lab-cep-ces",
        "lab-certificate-templates",
        "lab-security-baseline",
        "lab-network-ports",
        "lab-ksp",
        "lab-hw-key-protection",
        "lab-virtual-smart-card",
        "lab-server-tls",
        "lab-key-archival",
        "lab-nps",
        "lab-kdc-check",
        "lab-templates-2",
        "lab-templates-3",
        "lab-pqc-test",
        LabRootCeremony.SignStep,
        LabRootCeremony.CrlStep,
        LabHsm.Module,
        LabHsm.PqcModule
    };

    private static readonly HashSet<string> RevocationGuideModules = new(StringComparer.Ordinal)
    {
        "lab-pki-web",
        "lab-ca-publishing",
        "lab-ca-publishing-2",
        "lab-ca-publishing-3",
        "lab-online-responder",
        "lab-online-responder-pqc"
    };

    private bool IsGenericScriptGuided(string moduleId, LabInventoryPlan plan)
    {
        if (_project is null)
            return false;
        if (moduleId == "lab-ad-baseline")
            return true;
        if (!ExerciseGuideModules.Contains(moduleId) && !RevocationGuideModules.Contains(moduleId))
            return false;
        return ResolveGuideCommands(moduleId, plan) is not null;
    }

    private LabCommandSet? ResolveGuideCommands(string moduleId, LabInventoryPlan plan)
    {
        if (_project is null)
            return null;

        if (moduleId == "lab-ad-baseline")
        {
            var folder = LabWorkspace.Folder(_project);
            var dc = plan.Machines.FirstOrDefault(m => m.Key == LabNames.DomainController);
            var dcName = dc?.Name ?? "Domain controller";
            return new LabCommandSet(
                "Run on " + dcName + " in an elevated Windows PowerShell after rebooting into the new forest. Creates OU=Tier0,OU=Admin and the separate Tier 0 admin account.",
                [
                    new LabCommandLine(
                        dcName,
                        "Guide-ad-baseline",
                        ".\\New-LabTier0Baseline.ps1 -Lab -TargetPath " + LabHost.PathArg(folder + "\\lab-directory.target.json"),
                        "Reads lab-directory.target.json and prompts for the Tier 0 admin password directly in Windows.")
                ],
                "-TargetPath ");
        }

        if (moduleId == "lab-ca-backup" && LabExercises.For(moduleId, _project, plan) is { } backup)
        {
            var cas = plan.ToBuild.Where(m => m.ReadinessRole is "root-ca" or "enterprise-ca" or "standalone-ca" or "policy-ca");
            return backup with { Lines = cas.SelectMany(ca => backup.Lines.Select(l => l with { RunOn = ca.Name })).ToList() };
        }

        if (ExerciseGuideModules.Contains(moduleId))
            return LabExercises.For(moduleId, _project, plan);

        if (RevocationGuideModules.Contains(moduleId))
            return BuildRevocationCommands(moduleId, plan);

        return null;
    }

    private LabCommandSet? BuildRevocationCommands(string moduleId, LabInventoryPlan plan)
    {
        if (_project is null)
            return null;
        var signing = LabHierarchies.Signing(_project);
        var mlDsa = LabHierarchies.MlDsa(_project);
        var ocspIsMlDsa = signing is { IsMlDsa: true };
        var ocspTemplate = ocspIsMlDsa
            ? LabTemplates.MlDsaOcspName(_project, signing!.OcspKeyAlgorithm)
            : LabTemplates.OcspName(_project);
        return LabCommands.For(
            moduleId,
            plan,
            DirectoryTarget.Domain(_project),
            DirectoryTarget.Netbios(_project),
            LabUrls.Http(_project),
            LabUrls.Ocsp(_project),
            [DirectoryTarget.Domain(_project), DirectoryTarget.ForestRoot(_project)],
            signing is { Number: > 1 } ? LabCaNames.Root(_project, signing.Number) : LabCaNames.Root(_project),
            signing is { Number: > 1 } ? LabCaNames.Issuing(_project, signing.Number) : LabCaNames.Issuing(_project),
            ocspTemplate,
            signing is { Number: > 1 } ? signing.IssuingKey : null,
            signing?.Number ?? 1,
            LabWorkspace.Folder(_project),
            mlDsa is not null ? LabUrls.PqcOcsp(_project) : null,
            mlDsa?.Number,
            mlDsa?.IssuingKey,
            mlDsa is not null ? LabCaNames.Issuing(_project, mlDsa.Number) : null,
            mlDsa is not null ? LabTemplates.MlDsaOcspName(_project, mlDsa.OcspKeyAlgorithm) : null,
            ocspIsMlDsa,
            LabCommands.ExtraOcsp(_project));
    }

    private static LabMachine? ResolveLineMachine(LabCommandLine line, LabInventoryPlan plan, IReadOnlyList<LabMachine>? fallback = null)
    {
        if (line.RunOn != null)
            return plan.Machines.FirstOrDefault(m => string.Equals(m.Name, line.RunOn, StringComparison.OrdinalIgnoreCase));
        if (line.AutomationId is "Guide-ad-baseline" or "Exercise-tier0" or "PkiWebAlias" or "OcspAlias" or "OcspPqcAlias")
            return plan.Machines.FirstOrDefault(m => m.Key == LabNames.DomainController);
        return fallback is { Count: 1 } ? fallback[0] : null;
    }

    private static List<LabMachine> InferTargetMachines(LabCommandSet commands, LabInventoryPlan plan, string? scriptName = null)
    {
        var matched = new List<LabMachine>();
        foreach (var line in commands.Lines)
        {
            if (string.IsNullOrWhiteSpace(line.Command))
                continue;
            if (!string.IsNullOrWhiteSpace(scriptName)
                && !line.Command.Contains(scriptName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var machine = ResolveLineMachine(line, plan);
            if (machine is not null
                && !matched.Any(existing => string.Equals(existing.Key, machine.Key, StringComparison.OrdinalIgnoreCase)))
            {
                matched.Add(machine);
            }
        }

        return matched;
    }

    private Border ScriptStepGuideCard(PlannedModule planned, LabInventoryPlan plan, bool isPreview)
    {
        var moduleId = planned.Module.Id;
        var commands = ResolveGuideCommands(moduleId, plan)!;
        var scriptFile = string.IsNullOrWhiteSpace(planned.Module.Script) ? null : Path.GetFileName(planned.Module.Script);
        var scriptTargets = InferTargetMachines(commands, plan, scriptFile);
        var allTargets = InferTargetMachines(commands, plan);
        // The HSM step runs two scripts from one folder: the simulator install, then each CA's connect script.
        var targets = scriptTargets.Count > 0 && moduleId != LabHsm.Module ? scriptTargets : allTargets;
        var run = LabActivity.LatestRun(_project!, LabActivity.Guide, moduleId);
        var finishedEntry = run.LastOrDefault(entry => entry.Step.Length == 0 && entry.Outcome is "done" or "already-done");

        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = planned.Module.Title,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold
        });
        var summary = new TextBlock
        {
            Text = commands.Note,
            Foreground = (Brush)FindResource("Muted"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 10)
        };
        AutomationProperties.SetAutomationId(summary, "StepGuideSummary-" + moduleId);
        stack.Children.Add(summary);

        var dot = new System.Windows.Shapes.Ellipse
        {
            Width = 10,
            Height = 10,
            Margin = new Thickness(2, 6, 12, 0),
            VerticalAlignment = VerticalAlignment.Top,
            Fill = finishedEntry is null ? StepBadge : Teal,
            ToolTip = finishedEntry is null ? "Guide not finished yet" : "Guide finished"
        };

        var targetLabel = targets.Count > 0
            ? string.Join(", ", targets.Select(m => m.Name))
            : "Target server";
        var targetDetail = targets.Count == 1
            ? targets[0].Title
            : commands.Lines.Count(l => l.Command is not null) + " tailored command" + (commands.Lines.Count(l => l.Command is not null) == 1 ? "" : "s");

        var name = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 0, 3) };
        name.Inlines.Add(new System.Windows.Documents.Run(targetLabel) { FontWeight = FontWeights.SemiBold });
        name.Inlines.Add(new System.Windows.Documents.Run("  " + targetDetail) { Foreground = (Brush)FindResource("Muted"), FontSize = 12 });

        var state = new TextBlock
        {
            Text = isPreview
                ? "Locked \u00B7 read-only preview"
                : finishedEntry is null
                    ? "Ready to run"
                    : "Guide done " + ProjectOverviews.When(finishedEntry.At, DateTimeOffset.Now),
            Foreground = (Brush)FindResource("Muted"),
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 3, 12, 3),
            TextWrapping = TextWrapping.NoWrap
        };
        AutomationProperties.SetAutomationId(state, "StepGuideState-" + moduleId);

        var open = new Button
        {
            Content = isPreview ? "Preview guide" : finishedEntry is null ? "Open guide" : "Guide",
            Style = Chip(isPreview ? "ChipButtonMuted" : finishedEntry is null ? "ChipButtonPrimary" : "ChipButtonAccent"),
            Margin = new Thickness(0),
            ToolTip = isPreview
                ? "Read-only preview of this step's guide, commands, and verification. No progress is saved while this step is locked."
                : "Step-by-step guide with script delivery (Copy/Paste or Manual Offline File Transfer), tailored commands, and verification."
        };
        AutomationProperties.SetAutomationId(open, "StepGuide-" + moduleId);
        open.Click += (_, _) => OpenScriptStepGuide(planned, plan, commands, targets, isPreview);

        var row = new DockPanel { Margin = new Thickness(0, 8, 0, 8) };
        row.Children.Add(dot);
        var parts = new WrapPanel { Orientation = Orientation.Horizontal };
        parts.Children.Add(name);
        if (GuidePipeline(LabActivity.Guide, moduleId) is { } pipeline)
        {
            pipeline.Margin = new Thickness(12, 3, 0, 3);
            parts.Children.Add(pipeline);
        }

        parts.Children.Add(state);
        // The code summary sits beside Open guide, so the script can be understood before the guide hands it out.
        if (CodeSummaryWindow.ForFile(scriptFile, "Guide-" + moduleId) is { } explain)
        {
            explain.Margin = new Thickness(0, 0, 8, 0);
            explain.VerticalAlignment = VerticalAlignment.Center;
            parts.Children.Add(explain);
        }

        parts.Children.Add(open);
        row.Children.Add(parts);
        stack.Children.Add(new Border { BorderBrush = CommandLine, BorderThickness = new Thickness(0, 1, 0, 0), Child = row });

        if (LabCa.IsTemplates(moduleId))
        {
            var matrix = LabTemplates.Plan(_project!, plan, moduleId);
            if (matrix.Count > 0)
                stack.Children.Add(BuildTemplatePublishingMatrix(matrix));
        }

        return GuideCard(stack, "StepGuideCard-" + moduleId);
    }

    private FrameworkElement BuildTemplatePublishingMatrix(IReadOnlyList<TemplatePublicationRow> rows)
    {
        var wrap = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC)),
            BorderBrush = (Brush)FindResource("Line"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 6, 0, 2)
        };
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock
        {
            Text = "Templates published by this step (" + rows.Count + ")",
            FontWeight = FontWeights.SemiBold,
            FontSize = 12.5,
            Margin = new Thickness(0, 0, 0, 6)
        });

        var table = new Grid();
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2.4, GridUnitType.Star) });
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.8, GridUnitType.Star) });

        var muted = (Brush)FindResource("Muted");
        void AddTableRow(int rowIndex, string c0, string c1, string c2, string c3, bool header = false)
        {
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var values = new[] { c0, c1, c2, c3 };
            for (var col = 0; col < 4; col++)
            {
                var tb = new TextBlock
                {
                    Text = values[col],
                    FontSize = header ? 11 : 11.5,
                    FontWeight = header ? FontWeights.SemiBold : col == 0 ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = header ? muted : col == 2 ? TealInk : Brushes.Black,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, rowIndex == 0 ? 0 : 4, 10, header ? 4 : 2)
                };
                Grid.SetRow(tb, rowIndex);
                Grid.SetColumn(tb, col);
                table.Children.Add(tb);
            }
        }

        AddTableRow(0, "Template name", "Published on CA", "CA chain", "Subject key & provider", header: true);
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            AddTableRow(i + 1, r.TemplateName, r.TargetCa, r.CaChain, r.SubjectKey + " · " + r.Provider);
        }

        panel.Children.Add(table);
        wrap.Child = panel;
        AutomationProperties.SetAutomationId(wrap, "TemplatePublishingMatrix");
        return wrap;
    }

    private void OpenScriptStepGuide(
        PlannedModule planned,
        LabInventoryPlan plan,
        LabCommandSet commands,
        IReadOnlyList<LabMachine> targets,
        bool isPreview)
    {
        if (_project is null)
            return;

        var moduleId = planned.Module.Id;
        var scriptPath = Path.Combine(_workspace.ContentRoot, (planned.Module.Script ?? "").Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(scriptPath))
        {
            JourneyError.Text = "The script for " + planned.Module.Title + " is missing from this build.";
            return;
        }

        var folder = LabWorkspace.Folder(_project);
        var hyperV = DesignAnswers.Value(_project, DesignAnswers.QuestionVmBuild) == "hyperv";
        var scriptName = Path.GetFileName(scriptPath);

        // Only connect to and copy the script file onto servers that actually invoke scriptName.
        // Secondary servers that only run one-liners (e.g., DNS CNAME on DC01 or code-signing smoke test on CL01)
        // get their own clear vmconnect + inline command right when they are needed on Page 2 or Page 3.
        var scriptTargets = InferTargetMachines(commands, plan, scriptName);
        if (scriptTargets.Count == 0)
            scriptTargets = targets.ToList();
        var scriptTargetKeys = scriptTargets.Select(m => m.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var allTargets = InferTargetMachines(commands, plan);
        var nonScriptTargets = allTargets.Where(m => !scriptTargetKeys.Contains(m.Key)).ToList();

        var scriptTargetNames = scriptTargets.Count > 0
            ? string.Join(scriptTargets.Count == 2 ? " and " : ", ", scriptTargets.Select(m => m.Name))
            : "the target server";

        var responderTargets = InferTargetMachines(commands, plan, "New-LabOnlineResponder.ps1");
        var primaryDestinations = scriptTargets.Select(GuideActions.Destination).Distinct().ToArray();
        if (primaryDestinations.Length == 0) primaryDestinations = ["ADMIN"];
        var page1 = new List<GuideCommand>();
        if (hyperV)
        {
            foreach (var machine in scriptTargets)
            {
                var console = "vmconnect.exe localhost " + machine.Name;
                page1.Add(new GuideCommand(GuideActions.Console(machine),
                    "On Hyper-V host: open " + machine.Name + " (" + machine.Title + ")",
                    console,
                    console,
                    "Sign in with administrative rights. Turn on View > Enhanced session for clipboard paste, or switch delivery mode above to Manual offline file transfer."));
            }
        }

        if ((moduleId is "lab-ad-baseline" or "lab-tier0-hardening") && DirectoryTarget.Json(_project) is { } targetJson)
        {
            var saveTarget = "New-Item -ItemType Directory -Force -Path " + LabHost.Quote(folder) + " | Out-Null; " + LabHost.Location(folder) + Environment.NewLine
                + "@'" + Environment.NewLine + targetJson + Environment.NewLine + "'@ | Set-Content -LiteralPath " + LabHost.Quote(folder + "\\lab-directory.target.json") + " -Encoding ASCII";
            page1.Add(new GuideCommand(GuideActions.Support(primaryDestinations),
                "On " + scriptTargetNames + ": ensure lab-directory.target.json is in " + folder,
                saveTarget,
                saveTarget,
                "Skip if lab-directory.target.json is already in " + folder + " from the New forest step.",
                Support: new GuideSupport("lab-directory.target.json", System.Text.Encoding.UTF8.GetBytes(targetJson), folder, primaryDestinations)));
        }

        var saveCmd = SaveScriptCommand(primaryDestinations,
            scriptPath,
            folder,
            "Run on " + scriptTargetNames + " only. Saves " + scriptName + " into " + folder
                + (nonScriptTargets.Count > 0
                    ? ". Do NOT copy this script to " + string.Join(", ", nonScriptTargets.Select(m => m.Name)) + " (only needed for inline commands later)."
                    : ".")
                + " To inspect the script before copying, expand 'Inspect full plaintext' below.");
        page1.Add(saveCmd with { Label = "On " + scriptTargetNames + ": save " + scriptName + " into " + folder });

        if (LabCa.IsPublishing(moduleId) && responderTargets.Count > 0)
        {
            var responder = Path.Combine(_workspace.ContentRoot, "build", "lab", "online-responder", "New-LabOnlineResponder.ps1");
            if (!File.Exists(responder))
            {
                JourneyError.Text = "The Online Responder helper is missing from this build.";
                return;
            }
            page1.Add(SaveScriptCommand(responderTargets.Select(GuideActions.Destination).ToArray(), responder, folder,
                "Required on the issuing CA and its Online Responder."));
            foreach (var machine in responderTargets.Where(m => scriptTargetKeys.Add(m.Key)))
                scriptTargets.Add(machine);
            nonScriptTargets.RemoveAll(m => scriptTargetKeys.Contains(m.Key));
        }

        // The rehearsal root signs the sample with the script a full lab's root uses.
        if (moduleId == LabRootCeremony.SignStep)
        {
            var approve = Path.Combine(_workspace.ContentRoot, "build", "lab", "root-ca", LabCa.ApproveScriptName);
            if (!File.Exists(approve))
            {
                JourneyError.Text = "The signing script is missing from this build.";
                return;
            }
            page1.Add(SaveScriptCommand(primaryDestinations, approve, folder,
                "Signs the request on the root. A full lab uses the same script for its issuing CA.")
                with { Label = "On " + scriptTargetNames + ": save " + LabCa.ApproveScriptName + " into " + folder });
        }

        // The HSM step also runs Connect-LabCaToHsm.ps1 on each CA, from the same folder.
        if (moduleId == LabHsm.Module && Path.GetDirectoryName(scriptPath) is { } hsmFolder)
        {
            var connectUsers = InferTargetMachines(commands, plan, LabHsm.ConnectScript);
            if (connectUsers.Count > 0)
            {
                var connectNames = string.Join(connectUsers.Count == 2 ? " and " : ", ", connectUsers.Select(m => m.Name));
                foreach (var machine in connectUsers.Where(m => scriptTargetKeys.Add(m.Key)))
                {
                    scriptTargets.Add(machine);
                    if (hyperV)
                        page1.Add(new GuideCommand(GuideActions.Console(machine),
                            "On Hyper-V host: open " + machine.Name + " (" + machine.Title + ")",
                            "vmconnect.exe localhost " + machine.Name,
                            "vmconnect.exe localhost " + machine.Name,
                            "Sign in with administrative rights, then save " + LabHsm.ConnectScript + " as below."));
                }

                var connectSave = SaveScriptCommand(connectUsers.Select(GuideActions.Destination).ToArray(), Path.Combine(hsmFolder, LabHsm.ConnectScript), folder,
                    "Run on " + connectNames + " only. Saves " + LabHsm.ConnectScript + " into " + folder + ". To inspect the script before copying, expand 'Inspect full plaintext' below.");
                page1.Add(connectSave with { Label = "On " + connectNames + ": save " + LabHsm.ConnectScript + " into " + folder });
            }
        }

        // The PKI alerts step also runs New-LabSmtpRelay.ps1 or New-LabSmtp2GraphRelay.ps1 on SMTP01, from the same folder.
        if (moduleId == "lab-pki-alerts" && Path.GetDirectoryName(scriptPath) is { } alertsFolder)
        {
            foreach (var smtpScript in new[] { "New-LabSmtpRelay.ps1", "New-LabSmtp2GraphRelay.ps1" })
            {
                var smtpUsers = InferTargetMachines(commands, plan, smtpScript);
                if (smtpUsers.Count == 0)
                    continue;
                var smtpNames = string.Join(smtpUsers.Count == 2 ? " and " : ", ", smtpUsers.Select(m => m.Name));
                foreach (var machine in smtpUsers.Where(m => scriptTargetKeys.Add(m.Key)))
                {
                    scriptTargets.Add(machine);
                    if (hyperV)
                        page1.Add(new GuideCommand(GuideActions.Console(machine),
                            "On Hyper-V host: open " + machine.Name + " (" + machine.Title + ")",
                            "vmconnect.exe localhost " + machine.Name,
                            "vmconnect.exe localhost " + machine.Name,
                            "Sign in with administrative rights, then save " + smtpScript + " as below."));
                }

                var smtpSave = SaveScriptCommand(smtpUsers.Select(GuideActions.Destination).ToArray(), Path.Combine(alertsFolder, smtpScript), folder,
                    "Run on " + smtpNames + " only. Saves " + smtpScript + " into " + folder + ". To inspect the script before copying, expand 'Inspect full plaintext' below.");
                page1.Add(smtpSave with { Label = "On " + smtpNames + ": save " + smtpScript + " into " + folder });
            }
        }

        var page2 = new List<GuideCommand>();
        var page3 = new List<GuideCommand>();
        var openedLaterKeys = new HashSet<string>(scriptTargetKeys, StringComparer.OrdinalIgnoreCase);

        void MaybeAddVmConnect(List<GuideCommand> dest, LabMachine? machine, string reason)
        {
            if (!hyperV || machine is null || openedLaterKeys.Contains(machine.Key))
                return;
            openedLaterKeys.Add(machine.Key);
            var console = "vmconnect.exe localhost " + machine.Name;
            dest.Add(new GuideCommand(GuideActions.Console(machine),
                "On Hyper-V host: open " + machine.Name + " (" + machine.Title + ") for " + reason,
                console,
                console,
                "Follow the next command on " + machine.Name + "."));
        }

        foreach (var line in commands.Lines)
        {
            if (string.IsNullOrWhiteSpace(line.Command))
                continue;

            var cmd = line.Command.Trim();
            var lineMachine = ResolveLineMachine(line, plan, scriptTargets);
            var usesScript = cmd.Contains(scriptName, StringComparison.OrdinalIgnoreCase);
            var isReadOnlyVerify = GuideActions.Verification(line.AutomationId);

            var runnable = cmd.StartsWith(".\\", StringComparison.Ordinal)
                ? LabHost.Location(folder) + "; " + cmd
                : cmd;

            var rawLabel = string.IsNullOrWhiteSpace(line.Label) ? "Run command" : line.Label.Trim();
            string titled;
            if (lineMachine is not null)
            {
                if (string.Equals(rawLabel, lineMachine.Name, StringComparison.OrdinalIgnoreCase))
                    titled = "On " + lineMachine.Name + " (" + lineMachine.Title + "): " + (usesScript ? "run " + scriptName : "run verification test");
                else if (rawLabel.StartsWith(lineMachine.Name, StringComparison.OrdinalIgnoreCase))
                    titled = "On " + rawLabel;
                else
                    titled = "On " + lineMachine.Name + ": " + rawLabel;
            }
            else
            {
                titled = rawLabel;
            }

            var detail = line.Detail
                ?? (lineMachine is not null
                    ? "Run in an elevated Windows PowerShell session on " + lineMachine.Name
                        + (!usesScript && !scriptTargetKeys.Contains(lineMachine.Key) ? " (a built-in command, so no script file is needed on " + lineMachine.Name + ")." : ".")
                    : "Run in an elevated Windows PowerShell session on the server named above.");

            var guideCmd = new GuideCommand(GuideActions.Module(moduleId, lineMachine, line.AutomationId, isReadOnlyVerify), titled, runnable, runnable, detail);

            if (isReadOnlyVerify && page2.Count > 0)
            {
                MaybeAddVmConnect(page3, lineMachine, "verification");
                page3.Add(guideCmd);
            }
            else
            {
                MaybeAddVmConnect(page2, lineMachine, "the inline command below");
                page2.Add(guideCmd);
            }
        }

        // Only add a default verify check when the step did not already emit its own verification commands on Page 3.
        var verifyMachine = PickVerifyMachine(moduleId, scriptTargets, plan);
        var hasDedicatedVerify = page3.Any(c => !c.Copy.StartsWith("vmconnect.exe", StringComparison.OrdinalIgnoreCase));
        if (moduleId is "lab-ndes" or "lab-auto-backup" or "lab-crl-automation")
        {
            foreach (var target in GuideActions.VerifyTargets(moduleId, scriptTargets))
                page3.Add(DefaultVerifyCommand(moduleId, folder, target));
        }
        else if (!hasDedicatedVerify || LabCa.IsTemplates(moduleId))
        {
            var hasPrimaryVerify = page3.Any(c => !c.Copy.StartsWith("vmconnect.exe", StringComparison.OrdinalIgnoreCase)
                && (verifyMachine is null || c.Action.Destination == GuideActions.Destination(verifyMachine)));
            if (!hasPrimaryVerify)
                page3.Insert(0, DefaultVerifyCommand(moduleId, folder, verifyMachine));
        }

        var page1Intro = "Open elevated Windows PowerShell on the destinations shown below. Use " + folder + " as the working folder."
            + (nonScriptTargets.Count > 0
                ? " (" + string.Join(", ", nonScriptTargets.Select(m => m.Name)) + " only runs an inline command later and does not need " + scriptName + " copied to it.)"
                : "")
            + (isPreview ? " (Preview mode: inspect these commands now; run and record once prerequisites are complete.)" : "");

        if (moduleId == "lab-pki-alerts")
        {
            var alertOpt = LabPkiAlerts.Option(DesignAnswers.Latest(_project.Answers));
            page1Intro = "Alert delivery architecture: " + alertOpt.Title + " (" + alertOpt.Badge + "). "
                + alertOpt.Summary + Environment.NewLine + Environment.NewLine
                + (alertOpt.Id == LabPkiAlerts.PullPkijmp
                    ? LabPkiAlerts.PkijmpOutboundDisclaimer + Environment.NewLine + Environment.NewLine
                    : "")
                + page1Intro;
        }

        var runIntro = commands.Note;
        if (LabCa.IsTemplates(moduleId))
        {
            var matrix = LabTemplates.Plan(_project, plan, moduleId);
            if (matrix.Count > 0)
            {
                runIntro += Environment.NewLine + Environment.NewLine
                    + "Templates published by this step: "
                    + string.Join("; ", matrix.Select(r => r.TemplateName + " → " + r.TargetCa + " (" + r.SubjectKey + " / " + r.CaChain + " chain)")) + ".";
            }
        }

        var steps = new List<GuideStep>
        {
            new("Put the script on it",
                page1Intro,
                page1),
            new("Run it",
                runIntro,
                page2,
                new GuideStop(
                    "Did the script say \"Refusing to continue\"? Fix what it reports and run it again. If you already completed this step on the lab servers, finish the guide instead.",
                    "Already completed: finish guide",
                    "It refused: stop here")),
            new("Verify",
                "Confirm the expected state on each named server before closing the guide" + (isPreview ? " (Preview mode: no progress will be saved)." : ", then ratify (if enabled) and click Record step."),
                page3)
        };

        var title = (isPreview ? "[Preview] " : "") + planned.Module.Title;
        var guideTargets = scriptTargets.Count == 0 ? scriptTargetNames : string.Join(", ", scriptTargets.Select(m => m.Name));
        var window = new ImportObservationWindow(title, guideTargets, null, _ => ParseResult<string>.Fail(["Nothing to import."]), askForNote: false) { Owner = this };
        window.AddGuide(steps, "");
        AttachGuideDelivery(window, moduleId, planned.Module.Title, guideTargets);
        window.UseFinish(isPreview ? "Close preview" : "Done with " + planned.Module.Title);
        var opened = DateTimeOffset.Now;
        var finished = window.ShowDialog() == true;
        if (isPreview)
            return;

        LogGuide(LabActivity.Guide, moduleId, window, opened);
        SaveProject();
        if (finished || window.Ending == GuideEnding.AlreadyDone)
            ShowSaved("Finished guide for " + planned.Module.Title, "Click Record step when you are ready to continue.");
        else
            StatusText.Text = "Closed the guide for " + planned.Module.Title + ".";
        ShowStep(_stepIndex);
    }

    private static LabMachine? PickVerifyMachine(string moduleId, IReadOnlyList<LabMachine> scriptTargets, LabInventoryPlan plan) => moduleId switch
    {
        "lab-online-responder" => plan.Machines.FirstOrDefault(m => m.Key == LabNames.Ocsp) ?? scriptTargets.LastOrDefault(),
        "lab-online-responder-pqc" => plan.Machines.FirstOrDefault(m => m.Key == LabNames.OcspPqc) ?? scriptTargets.LastOrDefault(),
        "lab-pki-web" => plan.Machines.FirstOrDefault(m => m.Key == LabNames.PkiWeb) ?? scriptTargets.FirstOrDefault(),
        "lab-pki-jump" => plan.Machines.FirstOrDefault(m => m.Key == LabNames.JumpServer) ?? scriptTargets.FirstOrDefault(),
        _ => scriptTargets.FirstOrDefault()
    };

    private static GuideCommand DefaultVerifyCommand(string moduleId, string folder, LabMachine? target = null)
    {
        var prefix = target is null ? "" : "On " + target.Name + ": ";
        var action = GuideActions.Module(moduleId, target, "Verify", true);
        return moduleId switch
        {
            "lab-pki-web" => new GuideCommand(action,
                prefix + "Verify IIS site & PKI share (reads only)",
                "Get-Service W3SVC; Get-SmbShare -Name PKI -ErrorAction SilentlyContinue; Get-WebBinding -Name 'Default Web Site'",
                "Get-Service W3SVC; Get-SmbShare -Name PKI -ErrorAction SilentlyContinue; Get-WebBinding -Name 'Default Web Site'",
                "W3SVC should be Running and the PKI virtual directory / share should exist."),
            "lab-ca-publishing" or "lab-ca-publishing-2" or "lab-ca-publishing-3" => new GuideCommand(action,
                prefix + "Verify published CDP/AIA URLs & fresh CRL (reads only)",
                "certutil -getreg CA\\CRLPublicationURLs; certutil -getreg CA\\CACertPublicationURLs",
                "certutil -getreg CA\\CRLPublicationURLs; certutil -getreg CA\\CACertPublicationURLs",
                "Confirm HTTP/LDAP CDP and AIA extensions match your design."),
            "lab-online-responder" => new GuideCommand(action,
                prefix + "Verify Online Responder service (reads only)",
                "Get-Service OcspSvc, W3SVC | Format-Table Name, Status -AutoSize",
                "Get-Service OcspSvc, W3SVC | Format-Table Name, Status -AutoSize",
                "Both OcspSvc and W3SVC should be Running."),
            "lab-online-responder-pqc" => new GuideCommand(action,
                prefix + "Verify PQC Online Responder service & ML-DSA signing cert (reads only)",
                "Get-Service OcspSvc, W3SVC | Format-Table Name, Status -AutoSize; Get-ChildItem Cert:\\LocalMachine\\My | Select-Object Subject, @{n='Key';e={$_.PublicKey.Oid.Value}}, @{n='Sig';e={$_.SignatureAlgorithm.Value}}",
                "Get-Service OcspSvc, W3SVC | Format-Table Name, Status -AutoSize; Get-ChildItem Cert:\\LocalMachine\\My | Select-Object Subject, @{n='Key';e={$_.PublicKey.Oid.Value}}, @{n='Sig';e={$_.SignatureAlgorithm.Value}}",
                "OcspSvc and W3SVC should be Running and the OCSP signing certificate should show ML-DSA-65 (2.16.840.1.101.3.4.3.18)."),
            "lab-certificate-templates" or "lab-templates-2" or "lab-templates-3" => new GuideCommand(action,
                prefix + "Verify published CA templates (reads only)",
                "Get-CATemplate | Format-Table Name, Oid -AutoSize",
                "Get-CATemplate | Format-Table Name, Oid -AutoSize",
                "Only your intentionally published lab templates should appear in the CA issuance list."),
            "lab-pki-jump" => new GuideCommand(action,
                prefix + "Verify RSAT AD CS & AD tools on jump server (reads only)",
                "Get-Command certsrv.msc, certtmpl.msc, pkiview.msc, dsa.msc -ErrorAction SilentlyContinue | Format-Table Name, Source -AutoSize",
                "Get-Command certsrv.msc, certtmpl.msc, pkiview.msc, dsa.msc -ErrorAction SilentlyContinue | Format-Table Name, Source -AutoSize",
                "All four management consoles should resolve cleanly on the Desktop Experience jump server."),
            "lab-network-ports" => new GuideCommand(action,
                prefix + "Verify Foundry firewall rules (reads only)",
                "Get-NetFirewallRule -DisplayName 'Lab PKI*' -ErrorAction SilentlyContinue | Format-Table DisplayName, Direction, Action, Enabled -AutoSize",
                "Get-NetFirewallRule -DisplayName 'Lab PKI*' -ErrorAction SilentlyContinue | Format-Table DisplayName, Direction, Action, Enabled -AutoSize",
                "Confirm expected inbound allow rules are active and scoped as planned."),
            "lab-ad-baseline" => new GuideCommand(action,
                prefix + "Verify Tier 0 OU & admin account (reads only)",
                "Get-ADOrganizationalUnit -Filter 'Name -eq \"Tier0\"' | Format-Table Name, DistinguishedName -AutoSize",
                "Get-ADOrganizationalUnit -Filter 'Name -eq \"Tier0\"' | Format-Table Name, DistinguishedName -AutoSize",
                "Confirm OU=Tier0,OU=Admin exists in Active Directory."),
            "lab-tier0-hardening" => new GuideCommand(action,
                prefix + "Verify Tier 0 GPO link on Domain Controllers OU (reads only)",
                "Get-GPO -All | Where-Object DisplayName -like '*Tier 0*' | Format-Table DisplayName, GpoStatus, ModificationTime -AutoSize",
                "Get-GPO -All | Where-Object DisplayName -like '*Tier 0*' | Format-Table DisplayName, GpoStatus, ModificationTime -AutoSize",
                "Confirm the Tier 0 hardening GPO exists and is enabled."),
            "lab-security-baseline" => new GuideCommand(action,
                prefix + "Verify MSCT security baseline GPOs (reads only)",
                "Get-GPO -All | Where-Object DisplayName -like 'MSCT*' | Format-Table DisplayName, GpoStatus, ModificationTime -AutoSize",
                "Get-GPO -All | Where-Object DisplayName -like 'MSCT*' | Format-Table DisplayName, GpoStatus, ModificationTime -AutoSize",
                "All three MSCT baseline GPOs should appear and be enabled."),
            "lab-adcs-roles" => new GuideCommand(action,
                prefix + "Verify Common Criteria role separation & 5-group Appendix C delegation (reads only)",
                "certutil -getreg CA\\RoleSeparationEnabled; Get-ADGroup -Filter 'Name -like \"T0-PKI-*\"' | Format-Table Name, DistinguishedName -AutoSize",
                "certutil -getreg CA\\RoleSeparationEnabled; Get-ADGroup -Filter 'Name -like \"T0-PKI-*\"' | Format-Table Name, DistinguishedName -AutoSize",
                "RoleSeparationEnabled should be 1 and all 5 Tier 0 PKI RBAC groups (CA-Admins, Cert-Managers, Enrollment-Agents, Auditors, CA-Backup) should appear."),
            "lab-ndes" => new GuideCommand(action,
                prefix + "Verify NDES / MSCEP IIS application (reads only)",
                "Get-Service W3SVC; Get-WebApplication -Site 'Default Web Site' -Name 'CertSrv*' -ErrorAction SilentlyContinue | Format-Table Path, ApplicationPool -AutoSize",
                "Get-Service W3SVC; Get-WebApplication -Site 'Default Web Site' -Name 'CertSrv*' -ErrorAction SilentlyContinue | Format-Table Path, ApplicationPool -AutoSize",
                "W3SVC should be Running and the MSCEP application should be registered."),
            "lab-cep-ces" => new GuideCommand(action,
                prefix + "Verify CEP/CES IIS web applications (reads only)",
                "Get-Service W3SVC; Get-WebApplication -Site 'Default Web Site' | Where-Object Path -match 'ADPolicyProvider|CES_' | Format-Table Path, ApplicationPool -AutoSize",
                "Get-Service W3SVC; Get-WebApplication -Site 'Default Web Site' | Where-Object Path -match 'ADPolicyProvider|CES_' | Format-Table Path, ApplicationPool -AutoSize",
                "Both ADPolicyProvider (CEP) and CES_* applications should appear under Default Web Site."),
            "lab-auto-backup" => new GuideCommand(action,
                prefix + "Verify automated gMSA CA DB backup task (reads only)",
                "Get-ScheduledTask -TaskName 'ADCS-Automated-DB-Backup' | Get-ScheduledTaskInfo | Format-List TaskName, LastRunTime, LastTaskResult, NextRunTime",
                "Get-ScheduledTask -TaskName 'ADCS-Automated-DB-Backup' | Get-ScheduledTaskInfo | Format-List TaskName, LastRunTime, LastTaskResult, NextRunTime",
                "Confirm ADCS-Automated-DB-Backup is registered (LastTaskResult 0 after triggering Start-ScheduledTask)."),
            "lab-crl-automation" => new GuideCommand(action,
                prefix + "Verify resilient Robocopy CRL sync task & log (reads only)",
                "Get-ScheduledTask -TaskName 'ADCS-Resilient-CRL-Sync' | Get-ScheduledTaskInfo; Get-Content -Path " + LabHost.Quote(folder + "\\crl-robocopy-sync.log") + " -Tail 15 -ErrorAction SilentlyContinue",
                "Get-ScheduledTask -TaskName 'ADCS-Resilient-CRL-Sync' | Get-ScheduledTaskInfo; Get-Content -Path " + LabHost.Quote(folder + "\\crl-robocopy-sync.log") + " -Tail 15 -ErrorAction SilentlyContinue",
                "Confirm ADCS-Resilient-CRL-Sync succeeded (exit 0-7) and mirrored *.crl/*.crt to all PKI web shares."),
            "lab-pki-alerts" => new GuideCommand(action,
                prefix + "Verify PKI health alert task, log & Event Log / SmtpDrop (reads only)",
                "Get-ScheduledTask -TaskName 'ADCS-PKI-Health-Alerts' | Get-ScheduledTaskInfo; Get-Content -Path " + LabHost.Quote(folder + "\\pki-alerts.log") + " -Tail 15 -ErrorAction SilentlyContinue; Get-EventLog -LogName Application -Source 'PKI-Foundry-Alerts' -Newest 5 -ErrorAction SilentlyContinue | Format-Table TimeGenerated, EntryType, Message -Wrap; Get-ChildItem -Path " + LabHost.Quote(folder + "\\SmtpDrop") + " -Filter '*.eml' -ErrorAction SilentlyContinue",
                "Get-ScheduledTask -TaskName 'ADCS-PKI-Health-Alerts' | Get-ScheduledTaskInfo; Get-Content -Path " + LabHost.Quote(folder + "\\pki-alerts.log") + " -Tail 15 -ErrorAction SilentlyContinue; Get-EventLog -LogName Application -Source 'PKI-Foundry-Alerts' -Newest 5 -ErrorAction SilentlyContinue | Format-Table TimeGenerated, EntryType, Message -Wrap; Get-ChildItem -Path " + LabHost.Quote(folder + "\\SmtpDrop") + " -Filter '*.eml' -ErrorAction SilentlyContinue",
                "Confirm ADCS-PKI-Health-Alerts is registered and inspect pki-alerts.log, Application Event Log (PKI-Foundry-Alerts), or SmtpDrop for the test alert."),
            "lab-disaster-resiliency" => new GuideCommand(action,
                prefix + "Review Site A / Site B Disaster Resiliency test summary (reads only)",
                "Get-Content -Path " + LabHost.Quote(folder + "\\disaster-resiliency-test.txt") + " -ErrorAction SilentlyContinue",
                "Get-Content -Path " + LabHost.Quote(folder + "\\disaster-resiliency-test.txt") + " -ErrorAction SilentlyContinue",
                "Confirm both Site A and Site B HTTP endpoints and A/B template issuance reported [PASS]."),
            _ => new GuideCommand(action,
                prefix + "Check working directory artifacts (reads only)",
                "Get-ChildItem -LiteralPath " + LabHost.Quote(folder) + " | Format-Table Name, Length, LastWriteTime -AutoSize",
                "Get-ChildItem -LiteralPath " + LabHost.Quote(folder) + " | Format-Table Name, Length, LastWriteTime -AutoSize",
                "Confirm expected scripts and output files are present in " + folder + ".")
        };
    }
}
