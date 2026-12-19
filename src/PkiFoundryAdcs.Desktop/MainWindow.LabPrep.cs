using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Prepare Lab Environment card: shown at the top of Create the lab VMs (Hyper-V) and Read the lab server
    /// (Bare Metal / Manual / Other). Preserves "Understand first. Build second." without gating existing steps.
    /// </summary>
    private Border EnvironmentPrepCard(bool forHyperV)
    {
        var design = DesignAnswers.Latest(_project!.Answers);
        var plan = LabInventory.Plan(_project);
        var hosting = LabEnvironment.Hosting(design);
        var hostingInfo = LabEnvironment.HostingInfo(hosting);
        var connectivity = LabEnvironment.Connectivity(design);
        var connInfo = LabEnvironment.ConnectivityInfo(connectivity);
        var existing = _project.EnvironmentPrep;
        var strategy = existing?.MediaStrategy ?? LabEnvironment.StrategyExistingVhdx;
        var hasClient = plan.ToBuild.Any(machine => machine.IsClient);
        var hasOfflineRoot = plan.ToBuild.Any(machine => machine.Offline);
        var separateJump = LabHost.NeedsSeparateJumpTemplate(plan);
        var serverOs = plan.ToBuild.FirstOrDefault(machine => !machine.IsClient && machine.Key != LabNames.JumpServer)?.Os
            ?? plan.ToBuild.FirstOrDefault(machine => !machine.IsClient)?.Os
            ?? "Windows Server 2025";
        var isCore = serverOs.EndsWith(" Core", StringComparison.Ordinal);
        var mlDsa = LabTransfer.NeedsMlDsaUpdate(_project);

        var stack = new StackPanel();
        var header = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        header.Children.Add(new TextBlock
        {
            Text = forHyperV ? "0. Prepare lab environment" : "Prepare lab environment",
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });
        header.Children.Add(Pill(hostingInfo.ShortTitle, StepBadge, TealInk));
        header.Children.Add(Pill(connInfo.ShortTitle, StepBadge, TealInk));
        stack.Children.Add(header);

        stack.Children.Add(new TextBlock
        {
            Text = hostingInfo.PrepFocus + " " + connInfo.PrepGuidance,
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)FindResource("Muted"),
            Margin = new Thickness(0, 4, 0, 6)
        });

        if (hasOfflineRoot)
        {
            stack.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x34, 0x7A, 0x78)),
                BorderThickness = new Thickness(3, 0, 0, 0),
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(0, 0, 0, 6),
                Child = new TextBlock
                {
                    Text = LabEnvironment.RootCaIsolationReminder,
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 12
                }
            });
        }

        foreach (var advisory in LabEnvironment.Advisories(design, plan, _project.HyperVHost))
        {
            stack.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xF4, 0xD6)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xC9, 0x8A, 0x1B)),
                BorderThickness = new Thickness(3, 0, 0, 0),
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(0, 0, 0, 6),
                Child = new TextBlock { Text = advisory, TextWrapping = TextWrapping.Wrap, FontSize = 12 }
            });
        }

        RadioButton? existingRadio = null;
        RadioButton? buildIsoRadio = null;
        if (forHyperV)
        {
            stack.Children.Add(new TextBlock
            {
                Text = "Edition & image plan: " + serverOs
                    + (isCore
                        ? " (Server Core lowers attack surface for hardened CAs; manage via PowerShell)."
                        : " (Desktop Experience includes local GUI tools and is required if the lab adds NPS).")
                    + (separateJump ? " The dedicated Tier 0 PKI jump server uses a Desktop Experience template for certsrv.msc, certtmpl.msc, and pkiview.msc." : "")
                    + (hasClient ? " This design also builds a Windows 11 client (requires Generation 2, UEFI Secure Boot, and virtual TPM 2.0)." : ""),
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
                Foreground = (Brush)FindResource("Muted"),
                Margin = new Thickness(0, 0, 0, 6)
            });

            var stratPanel = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
            existingRadio = new RadioButton
            {
                GroupName = "PrepMediaStrategy",
                IsChecked = strategy != LabEnvironment.StrategyBuildFromIso,
                Content = "I already have reusable generalized (sysprepped) template VHDX file(s) — validate and proceed",
                Margin = new Thickness(0, 2, 0, 4)
            };
            AutomationProperties.SetAutomationId(existingRadio, "PrepStrategyExisting");
            buildIsoRadio = new RadioButton
            {
                GroupName = "PrepMediaStrategy",
                IsChecked = strategy == LabEnvironment.StrategyBuildFromIso,
                Content = "Build reusable template VHDX(s) from Windows ISO installation media first",
                Margin = new Thickness(0, 0, 0, 4)
            };
            AutomationProperties.SetAutomationId(buildIsoRadio, "PrepStrategyIso");
            stratPanel.Children.Add(existingRadio);
            stratPanel.Children.Add(buildIsoRadio);
            stack.Children.Add(stratPanel);

            var guideBar = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            var openGuide = new Button
            {
                Content = "Open Hyper-V template preparation guide",
                Style = Chip("ChipButtonAccent"),
                Margin = new Thickness(0, 0, 8, 4),
                ToolTip = "Step-by-step commands to build, patch (including Checkpoint + LCU updates), Sysprep, compact, lock read-only, and validate reusable template VHDXs."
            };
            AutomationProperties.SetAutomationId(openGuide, "PrepOpenGuide");
            openGuide.Click += (_, _) =>
            {
                var chosen = buildIsoRadio.IsChecked == true ? LabEnvironment.StrategyBuildFromIso : LabEnvironment.StrategyExistingVhdx;
                OpenTemplatePrepGuide(plan, design, chosen);
            };
            guideBar.Children.Add(openGuide);
            stack.Children.Add(guideBar);
        }

        // Expandable preparation checklist + media provenance tracker (collapsed by default for quick Hyper-V existing-VHDX flow)
        var detailsWrap = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        var checklistHost = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        var checkBoxes = new List<(string Id, CheckBox Box)>();
        var checkedSet = new HashSet<string>(existing?.CompletedChecks ?? [], StringComparer.Ordinal);

        void RebuildPrepChecklist(string currentStrategy)
        {
            foreach (var (id, box) in checkBoxes)
            {
                if (box.IsChecked == true)
                    checkedSet.Add(id);
                else
                    checkedSet.Remove(id);
            }

            checkBoxes.Clear();
            checklistHost.Children.Clear();
            foreach (var (id, text) in LabEnvironment.Checklist(design, plan, currentStrategy))
            {
                var cb = new CheckBox
                {
                    Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
                    IsChecked = checkedSet.Contains(id),
                    Margin = new Thickness(0, 0, 0, 4)
                };
                checkBoxes.Add((id, cb));
                checklistHost.Children.Add(cb);
            }
        }

        RebuildPrepChecklist(strategy);
        if (existingRadio is not null && buildIsoRadio is not null)
        {
            existingRadio.Checked += (_, _) => RebuildPrepChecklist(LabEnvironment.StrategyExistingVhdx);
            buildIsoRadio.Checked += (_, _) => RebuildPrepChecklist(LabEnvironment.StrategyBuildFromIso);
        }

        detailsWrap.Children.Add(new TextBlock { Text = "Preparation & clean-source checklist", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
        detailsWrap.Children.Add(checklistHost);

        detailsWrap.Children.Add(new TextBlock { Text = "Media & template provenance (optional, operator-attested)", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 2) });
        detailsWrap.Children.Add(new TextBlock
        {
            Text = "Document official ISO names, verified SHA-256 hashes, Checkpoint/LCU .msu builds, and reusable template VHDX paths. Included in the HTML lab record and Markdown report.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)FindResource("Muted"),
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 6)
        });

        var mediaHost = new StackPanel();
        var mediaReaders = new List<Func<MediaProvenance>>();
        void AddMediaRow(MediaProvenance? item)
        {
            var row = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC)),
                BorderBrush = (Brush)FindResource("Line"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(0, 0, 0, 6)
            };
            var inner = new StackPanel();
            var r1 = new UniformGrid { Columns = 2 };
            var kindBox = new ComboBox
            {
                ItemsSource = LabEnvironment.MediaKinds.Select(k => new KeyValuePair<string, string>(k.Id, k.Label)).ToList(),
                DisplayMemberPath = "Value",
                SelectedValuePath = "Key",
                SelectedValue = item?.Kind ?? "server-iso",
                Margin = new Thickness(0, 2, 8, 4)
            };
            var labelBox = new TextBox { Text = item?.Label ?? "", Margin = new Thickness(0, 2, 0, 4) };
            r1.Children.Add(LabeledControl("Media kind", kindBox));
            r1.Children.Add(LabeledControl("Label (e.g. WS2025 Eval ISO)", labelBox));

            var r2 = new UniformGrid { Columns = 2 };
            var sourceBox = new TextBox { Text = item?.Source ?? "", Margin = new Thickness(0, 2, 8, 4) };
            var pathBox = new TextBox { Text = item?.PathOrFile ?? "", Margin = new Thickness(0, 2, 0, 4) };
            r2.Children.Add(LabeledControl("Trusted source (e.g. Microsoft Eval / Catalog)", sourceBox));
            r2.Children.Add(LabeledControl("Filename or VHDX path", pathBox));

            var r3 = new UniformGrid { Columns = 2 };
            var shaBox = new TextBox { Text = item?.Sha256 ?? "", FontFamily = new FontFamily("Consolas"), Margin = new Thickness(0, 2, 8, 4) };
            var buildBox = new TextBox { Text = item?.BuildVersion ?? "", Margin = new Thickness(0, 2, 0, 4) };
            r3.Children.Add(LabeledControl("Verified SHA-256", shaBox));
            r3.Children.Add(LabeledControl("OS / update build (e.g. 26100.32860)", buildBox));

            var notesBox = new TextBox { Text = item?.Notes ?? "", Margin = new Thickness(0, 2, 0, 4) };
            inner.Children.Add(r1);
            inner.Children.Add(r2);
            inner.Children.Add(r3);
            inner.Children.Add(LabeledControl("Transfer / verification notes", notesBox));

            Func<MediaProvenance> reader = () => new MediaProvenance
            {
                Kind = kindBox.SelectedValue as string ?? "server-iso",
                Label = labelBox.Text,
                Source = sourceBox.Text,
                PathOrFile = pathBox.Text,
                Sha256 = shaBox.Text,
                BuildVersion = buildBox.Text,
                Notes = notesBox.Text
            };
            var remove = new Button
            {
                Content = "Remove media entry",
                Style = Chip("ChipButtonMuted"),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 2, 0, 0)
            };
            remove.Click += (_, _) =>
            {
                mediaReaders.Remove(reader);
                mediaHost.Children.Remove(row);
            };
            inner.Children.Add(remove);
            row.Child = inner;
            mediaReaders.Add(reader);
            mediaHost.Children.Add(row);
        }

        foreach (var entry in existing?.Media ?? [])
            AddMediaRow(entry);

        detailsWrap.Children.Add(mediaHost);
        var prepActions = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        var addMedia = new Button
        {
            Content = "Add media / template provenance",
            Style = Chip("ChipButtonMuted"),
            Margin = new Thickness(0, 0, 8, 4)
        };
        AutomationProperties.SetAutomationId(addMedia, "PrepAddMedia");
        addMedia.Click += (_, _) => AddMediaRow(null);

        var savePrep = new Button
        {
            Content = "Save preparation record",
            Style = Chip("ChipButtonAccent"),
            Margin = new Thickness(0, 0, 8, 4)
        };
        AutomationProperties.SetAutomationId(savePrep, "PrepSave");
        savePrep.Click += (_, _) =>
        {
            if (_project is null)
                return;
            var currentStrategy = buildIsoRadio?.IsChecked == true ? LabEnvironment.StrategyBuildFromIso : LabEnvironment.StrategyExistingVhdx;
            var prep = new EnvironmentPreparation
            {
                MediaStrategy = currentStrategy,
                DeliveryMode = _project.EnvironmentPrep?.DeliveryMode,
                CompletedChecks = checkBoxes.Where(item => item.Box.IsChecked == true).Select(item => item.Id).ToList(),
                Media = mediaReaders.Select(reader => reader()).ToList()
            };
            var errors = LabEnvironment.SavePreparation(_project, prep, DateTimeOffset.Now);
            if (errors.Count > 0)
            {
                JourneyError.Text = string.Join(Environment.NewLine, errors);
                return;
            }

            JourneyError.Text = "";
            SaveProject();
            ShowSaved("Preparation record saved", "Saved with the lab and included in the HTML lab record.");
            ShowStep(_stepIndex);
        };
        prepActions.Children.Add(addMedia);
        prepActions.Children.Add(savePrep);
        detailsWrap.Children.Add(prepActions);

        var doneCount = existing?.CompletedChecks.Count ?? 0;
        var mediaCount = existing?.Media.Count ?? 0;
        var summarySuffix = (doneCount > 0 || mediaCount > 0)
            ? " (" + doneCount + " checked, " + mediaCount + " provenance logged)"
            : "";
        var expander = new Expander
        {
            Header = "Preparation checklist & media provenance" + summarySuffix,
            IsExpanded = !forHyperV
                || connectivity == LabEnvironment.ConnectivityAirGapped
                || strategy == LabEnvironment.StrategyBuildFromIso
                || mediaCount > 0,
            Content = detailsWrap
        };
        AutomationProperties.SetAutomationId(expander, "PrepExpander");
        stack.Children.Add(expander);

        // Optional offline Windows activation guidance for air-gapped Root/Policy CAs + member server/client note
        var actStack = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        actStack.Children.Add(new TextBlock
        {
            Text = "Run these commands on the built offline Root / Policy CA VM after creating it — never on a pre-Sysprep template VHDX. " + LabEnvironment.OfflineActivationSummary,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 6)
        });
        actStack.Children.Add(new TextBlock
        {
            Text = LabEnvironment.MemberActivationNote,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Foreground = (Brush)FindResource("Muted"),
            Margin = new Thickness(0, 0, 0, 6)
        });
        var actCmdText = LabEnvironment.OfflineActivationCommands();
        var actBox = new TextBox
        {
            Text = actCmdText,
            IsReadOnly = true,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            Background = new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC)),
            BorderBrush = (Brush)FindResource("Line"),
            Padding = new Thickness(8, 6, 8, 6),
            Margin = new Thickness(0, 0, 0, 6)
        };
        actStack.Children.Add(actBox);
        var copyAct = new Button
        {
            Content = "Copy offline activation commands",
            Style = Chip("ChipButtonMuted"),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        AutomationProperties.SetAutomationId(copyAct, "PrepCopyOfflineActivation");
        copyAct.Click += (_, _) =>
        {
            Clipboard.SetText(actCmdText);
            StatusText.Text = "Copied offline activation commands (slmgr.vbs /ipk, /dti, /atp, /dlv) to clipboard.";
        };
        actStack.Children.Add(copyAct);
        var actExpander = new Expander
        {
            Header = hasOfflineRoot
                ? "Optional: Offline activation for air-gapped Root / Policy CAs (slmgr.vbs /dti -> visualsupport.microsoft.com)"
                : "Optional: Offline activation note (air-gapped servers & member/client licensing)",
            IsExpanded = false,
            Margin = new Thickness(0, 6, 0, 0),
            Content = actStack
        };
        AutomationProperties.SetAutomationId(actExpander, "PrepOfflineActivation");
        stack.Children.Add(actExpander);

        if (mlDsa && forHyperV)
        {
            stack.Children.Add(new TextBlock
            {
                Text = "Reusable template tip: patch the Windows Server 2025 template offline once with Update-LabTemplate.ps1 (Checkpoint + " + LabTransfer.MlDsaUpdate + ") before locking it read-only, so every differencing VM in this and future labs starts ML-DSA ready.",
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)FindResource("Muted"),
                FontSize = 11.5,
                Margin = new Thickness(0, 6, 0, 0)
            });
        }

        // Collapse Step 0 cleanly once the operator has saved host settings + confirmed inventory (or already logged prep checks while on Step 1/2).
        var collapsePrep = forHyperV && _project.HyperVHost is not null
            && (LabActivity.Confirmed(_project, plan) || doneCount > 0);
        if (collapsePrep)
        {
            stack.Children.Remove(header);
            var collapsedHeader = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            collapsedHeader.Children.Add(new TextBlock
            {
                Text = "\u2713 0. Prepare lab environment",
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = TealInk,
                VerticalAlignment = VerticalAlignment.Center
            });
            collapsedHeader.Children.Add(Pill(hostingInfo.ShortTitle, StepBadge, TealInk));
            collapsedHeader.Children.Add(Pill(connInfo.ShortTitle, StepBadge, TealInk));
            if (doneCount > 0 || mediaCount > 0)
            {
                collapsedHeader.Children.Add(new TextBlock
                {
                    Text = " · " + doneCount + " checked, " + mediaCount + " provenance",
                    FontSize = 12,
                    Foreground = (Brush)FindResource("Muted"),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            stack.Margin = new Thickness(0, 10, 0, 0);
            var collapsed = new Expander
            {
                Header = collapsedHeader,
                Content = stack,
                IsExpanded = false
            };
            AutomationProperties.SetAutomationId(collapsed, "EnvironmentPrepCollapse");
            return GuideCard(collapsed, "EnvironmentPrepCard");
        }

        return GuideCard(stack, "EnvironmentPrepCard");
    }

    private void OpenTemplatePrepGuide(LabInventoryPlan plan, IReadOnlyDictionary<string, string> design, string strategy)
    {
        if (_project is null)
            return;
        var host = _project.HyperVHost ?? LabHost.Suggested(plan);
        var connectivity = LabEnvironment.Connectivity(design);
        var hasClient = plan.ToBuild.Any(machine => machine.IsClient);
        var separateJump = LabHost.NeedsSeparateJumpTemplate(plan);
        var jumpMachine = plan.ToBuild.FirstOrDefault(machine => machine.Key == LabNames.JumpServer);
        var serverOs = plan.ToBuild.FirstOrDefault(machine => !machine.IsClient && machine.Key != LabNames.JumpServer)?.Os
            ?? plan.ToBuild.FirstOrDefault(machine => !machine.IsClient)?.Os
            ?? "Windows Server 2025";
        var mlDsa = LabTransfer.NeedsMlDsaUpdate(_project);
        var folder = LabWorkspace.Folder(_project);
        var updateFolder = LabWorkspace.UpdatesFolder(_project);
        var templateScriptPath = Path.Combine(_workspace.ContentRoot, LabEnvironment.TemplateScriptRelative.Replace('/', Path.DirectorySeparatorChar));
        var updateScriptPath = Path.Combine(_workspace.ContentRoot, LabEnvironment.UpdateScriptRelative.Replace('/', Path.DirectorySeparatorChar));

        var serverTemplate = string.IsNullOrWhiteSpace(host.ServerTemplate) ? LabHost.Suggested(plan).ServerTemplate : host.ServerTemplate;
        var jumpTemplate = string.IsNullOrWhiteSpace(host.JumpTemplate) ? LabHost.Suggested(plan).JumpTemplate ?? "D:\\Hyper-V\\Templates\\WS2025-Desktop.vhdx" : host.JumpTemplate!;
        var clientTemplate = string.IsNullOrWhiteSpace(host.ClientTemplate) ? "D:\\Hyper-V\\Templates\\Win11.vhdx" : host.ClientTemplate!;
        var serverBuilderVm = "TMP-" + LabCommands.TemplateName(serverOs);
        var jumpBuilderVm = "TMP-" + LabCommands.TemplateName(jumpMachine?.Os ?? "Windows Server 2025 Desktop Experience");
        var prepSwitch = connectivity == LabEnvironment.ConnectivityAirGapped ? null : "Default Switch";

        var steps = new List<GuideStep>();

        if (strategy == LabEnvironment.StrategyBuildFromIso)
        {
            var mediaStepCommands = new List<GuideCommand>
            {
                new("Verify ISO and .msu SHA-256 hashes (reads only)",
                    "Get-FileHash -Path 'D:\\ISOs\\*.iso' -Algorithm SHA256 | Format-Table Path, Hash -AutoSize",
                    "Get-FileHash -Path 'D:\\ISOs\\*.iso' -Algorithm SHA256 | Format-Table Path, Hash -AutoSize",
                    "Compare each hash with Microsoft's published checksum before using the ISO. Record verified hashes in the Preparation & media provenance card.")
            };
            if (mlDsa)
            {
                mediaStepCommands.Add(new GuideCommand(
                    "Stage Checkpoint + " + LabTransfer.MlDsaUpdate + " (.msu) in " + updateFolder,
                    "Get-ChildItem -LiteralPath '" + updateFolder + "' -Filter '*.msu' | Get-FileHash -Algorithm SHA256 | Format-Table Path, Hash -AutoSize",
                    "Get-ChildItem -LiteralPath '" + updateFolder + "' -Filter '*.msu' | Get-FileHash -Algorithm SHA256 | Format-Table Path, Hash -AutoSize",
                    "Windows Server 2025 uses Checkpoint Cumulative Updates. Place both any prerequisite Checkpoint update and " + LabTransfer.MlDsaUpdate + " in one flat folder (" + updateFolder + ") so DISM sequences them automatically."));
            }

            var mediaIntro = connectivity == LabEnvironment.ConnectivityAirGapped
                ? "Fully air-gapped posture: download official Microsoft ISOs and standalone .msu updates on a separate clean workstation, verify SHA-256 hashes, move them via controlled media, and keep clean source ISOs untouched."
                : "Controlled preparation posture: obtain official Microsoft ISOs and updates, verify their SHA-256 hashes, and keep the original clean ISO files untouched. Temporary prep connectivity never changes an offline Root CA's isolation.";
            steps.Add(new GuideStep("1. Acquire & verify clean source media", mediaIntro, mediaStepCommands));

            var buildCmds = new List<GuideCommand>();
            if (File.Exists(templateScriptPath))
                buildCmds.Add(SaveScriptCommand(templateScriptPath, folder, "Creates a Generation 2 reference builder VM with Secure Boot enabled and Automatic Checkpoints disabled. Computes the ISO SHA-256 before creating anything."));
            var serverBuildLine = "Set-Location " + folder + "; " + LabEnvironment.TemplateBuilderLine(
                serverTemplate,
                "D:\\ISOs\\" + LabCommands.TemplateName(serverOs) + ".iso",
                serverBuilderVm,
                isClient: false,
                prepSwitchName: null,
                memoryGb: host.MemoryGb,
                processors: host.Processors);
            buildCmds.Add(new GuideCommand(
                "Create " + serverOs + " reference builder VM (disconnected by default)",
                serverBuildLine,
                serverBuildLine,
                "Replace D:\\ISOs\\... with your verified ISO path. Leaves the VM disconnected from networks; pass -SwitchName " + (prepSwitch is not null ? "'" + prepSwitch + "'" : "'<PrepSwitch>'") + " only if your posture allows temporary prep Internet."));
            if (separateJump)
            {
                var jumpBuildLine = "Set-Location " + folder + "; " + LabEnvironment.TemplateBuilderLine(
                    jumpTemplate,
                    "D:\\ISOs\\" + LabCommands.TemplateName(jumpMachine?.Os) + ".iso",
                    jumpBuilderVm,
                    isClient: false,
                    prepSwitchName: null,
                    memoryGb: host.MemoryGb,
                    processors: host.Processors);
                buildCmds.Add(new GuideCommand(
                    "Create Desktop Experience reference builder VM for Tier 0 PKI jump server",
                    jumpBuildLine,
                    jumpBuildLine,
                    "Select Desktop Experience during Windows Setup from the same Windows Server ISO so certsrv.msc, certtmpl.msc, and pkiview.msc are available on " + (jumpMachine?.Name ?? "PKIJMP01") + "."));
            }
            if (hasClient)
            {
                var clientBuildLine = "Set-Location " + folder + "; " + LabEnvironment.TemplateBuilderLine(
                    clientTemplate,
                    "D:\\ISOs\\Win11.iso",
                    "TMP-WIN11",
                    isClient: true,
                    prepSwitchName: null,
                    memoryGb: host.MemoryGb,
                    processors: host.Processors);
                buildCmds.Add(new GuideCommand(
                    "Create Windows 11 reference builder VM (Gen 2 + Secure Boot + vTPM)",
                    clientBuildLine,
                    clientBuildLine,
                    "Windows 11 requires Generation 2 UEFI, Secure Boot, and virtual TPM (-EnableTpm). IMPORTANT for the template VM: at the very first OOBE screen (region/country), press Ctrl+Shift+F3 to enter Audit Mode so no user account is baked into the template VHDX (and disconnect the NIC after patching). " + LabEnvironment.Win11LocalAccountNote));
            }

            steps.Add(new GuideStep("2. Create Generation 2 reference builder VM(s)",
                "On the Hyper-V host (elevated Windows PowerShell), create a clean reference VM for each template you need, then install Windows from the ISO.",
                buildCmds));

            var preferOfflinePatch = connectivity == LabEnvironment.ConnectivityAirGapped;
            var serverPatch = LabEnvironment.GuestPatchCommands(updateFolder, preferOffline: preferOfflinePatch, isClient: false);
            var serverPatchCheck = LabEnvironment.GuestPatchCheckCommand(isClient: false, needsMlDsa: mlDsa);
            var serverGen = LabEnvironment.GuestGeneralizeCommands(isClient: false, offlineUpdates: false);
            var guestCmds = new List<GuideCommand>
            {
                new("Patch the Server builder VM (Windows Update or offline .msu folder)",
                    serverPatch,
                    serverPatch,
                    "Prompts you to choose [A] online Windows Update (sconfig on Server Core; Settings -> Windows Update on Desktop) or [B] offline .msu folder via Add-WindowsPackage (defaults to " + (preferOfflinePatch ? "B for air-gapped" : "A") + ", folder " + updateFolder + "). Reboot the builder VM after patching, then run the N-1 check below."),
                new("Check Server builder VM patch level (N-1 check, reads only)",
                    serverPatchCheck,
                    serverPatchCheck,
                    "Run inside the Server reference VM after patching and rebooting. Checks that the OS is patched within the current or previous calendar month (N / N-1, e.g. on 2026-12-17 either December or November 2026 is OK), has no pending reboot" + (mlDsa ? ", and lists ML-DSA in Microsoft Software Key Storage Provider" : "") + ". Prints a table with OK or STOP and a verdict."),
                new("Clean up & generalize Server builder VM with Sysprep",
                    serverGen,
                    serverGen,
                    "Run only after the N-1 patch check ends with OK. Runs DISM /StartComponentCleanup /ResetBase and Sysprep /generalize /oobe /shutdown. Wait until the VM powers off completely, do NOT boot it again, and proceed straight to Step 4 on the Hyper-V host to remove the builder VM, compact the VHDX, and lock it read-only.")
            };
            if (hasClient)
            {
                var clientPatch = LabEnvironment.GuestPatchCommands(updateFolder, preferOffline: preferOfflinePatch, isClient: true);
                var clientPatchCheck = LabEnvironment.GuestPatchCheckCommand(isClient: true, needsMlDsa: false);
                var clientGen = LabEnvironment.GuestGeneralizeCommands(isClient: true, offlineUpdates: false);
                guestCmds.Add(new GuideCommand(
                    "Patch the Windows 11 builder VM (Audit Mode: Windows Update or offline .msu folder)",
                    clientPatch,
                    clientPatch,
                    "Enter Audit Mode at OOBE with Ctrl+Shift+F3 (or disconnect the NIC and press Shift+F10 -> OOBE\\BYPASSNRO if completing OOBE with a local account). Choose [A] Windows Update or [B] offline .msu folder, avoid updating Microsoft Store apps, and reboot before running the N-1 check."));
                guestCmds.Add(new GuideCommand(
                    "Check Windows 11 builder VM patch level & pre-Sysprep checks (N-1, BitLocker, Reserved Storage, Audit Mode)",
                    clientPatchCheck,
                    clientPatchCheck,
                    "Confirms the Windows 11 reference VM is patched within the N / N-1 month window, has no pending reboot, has Reserved Storage clear (0x800F0975), has BitLocker / Device Encryption turned off on C: (0x80310039 — Win11 auto-enables Device Encryption when vTPM is present; run manage-bde -off C: if STOP), and is in Audit Mode."));
                guestCmds.Add(new GuideCommand(
                    "Clean up & generalize Windows 11 builder VM with Sysprep",
                    clientGen,
                    clientGen,
                    "Run only after the pre-Sysprep check returns OK. Verifies C: is Fully Decrypted, disables Reserved Storage, runs DISM cleanup and Sysprep /generalize /oobe /shutdown. Wait until it powers off, never boot it again, and proceed straight to Step 4 on the Hyper-V host to remove the builder VM, compact, and lock it read-only."));
            }

            steps.Add(new GuideStep("3. Patch, clean up & generalize with Sysprep",
                "1) Patch the builder VM (Windows Update or offline .msu folder) and reboot, 2) verify the read-only N-1 patch check prints OK, then 3) run DISM component cleanup and Sysprep /generalize /oobe /shutdown so every lab VM gets a unique SID.",
                guestCmds,
                new GuideStop(
                    "Did the patch check say STOP? Install the current or previous month's cumulative update (N or N-1)" + (mlDsa ? " including " + LabTransfer.MlDsaUpdate : "") + ", reboot the reference VM, and re-run the check until it says OK before running DISM cleanup and Sysprep."),
                "I verified the N-1 cumulative update check returned OK (no pending reboot), ran DISM component cleanup, and Sysprep powered off the reference builder VM(s)."));

            var finalizeCmds = new List<GuideCommand>
            {
                new("Finalize, compact & lock Server template read-only",
                    LabEnvironment.FinalizeTemplateCommands(serverTemplate, serverBuilderVm),
                    LabEnvironment.FinalizeTemplateCommands(serverTemplate, serverBuilderVm),
                    "Removes the powered-off builder VM while keeping the generalized VHDX, compacts it with Optimize-VHD, locks IsReadOnly = $true for differencing disks, and prints its SHA-256.")
            };
            if (separateJump)
            {
                finalizeCmds.Add(new GuideCommand(
                    "Finalize, compact & lock Desktop Experience jump server template read-only",
                    LabEnvironment.FinalizeTemplateCommands(jumpTemplate, jumpBuilderVm),
                    LabEnvironment.FinalizeTemplateCommands(jumpTemplate, jumpBuilderVm),
                    "Removes " + jumpBuilderVm + " (keeping the Desktop Experience VHDX), compacts, locks read-only, and prints its SHA-256."));
            }
            if (hasClient)
            {
                finalizeCmds.Add(new GuideCommand(
                    "Finalize, compact & lock Windows 11 template read-only",
                    LabEnvironment.FinalizeTemplateCommands(clientTemplate, "TMP-WIN11"),
                    LabEnvironment.FinalizeTemplateCommands(clientTemplate, "TMP-WIN11"),
                    "Removes TMP-WIN11 (keeping Win11.vhdx), compacts, locks read-only, and prints its SHA-256."));
            }

            steps.Add(new GuideStep("4. Finalize & preserve reusable template(s)",
                "Once Sysprep powers each builder VM off, remove the builder VM without booting it again, compact the VHDX, and mark it read-only so future lab builds can safely share it via differencing disks.",
                finalizeCmds));
        }

        // Validation step (shown for both existing-vhdx and build-from-iso)
        var validateCmds = new List<GuideCommand>
        {
            new("Validate Server template VHDX (reads only)",
                LabEnvironment.ValidateTemplateCommand(serverTemplate, isClient: false, needsMlDsa: mlDsa),
                LabEnvironment.ValidateTemplateCommand(serverTemplate, isClient: false, needsMlDsa: mlDsa),
                "Confirms the file is a base VHDX (not differencing), unmounted, not attached directly as a VM OS disk, checks IsReadOnly, and prints its SHA-256 provenance hash.")
        };
        if (separateJump)
        {
            validateCmds.Add(new GuideCommand(
                "Validate Desktop Experience jump server template VHDX (reads only)",
                LabEnvironment.ValidateTemplateCommand(jumpTemplate, isClient: false, needsMlDsa: false),
                LabEnvironment.ValidateTemplateCommand(jumpTemplate, isClient: false, needsMlDsa: false),
                "Confirms the Desktop Experience VHDX for " + (jumpMachine?.Name ?? "PKIJMP01") + " is a read-only base VHDX and prints its SHA-256."));
        }
        if (hasClient)
        {
            validateCmds.Add(new GuideCommand(
                "Validate Windows 11 template VHDX (reads only)",
                LabEnvironment.ValidateTemplateCommand(clientTemplate, isClient: true, needsMlDsa: false),
                LabEnvironment.ValidateTemplateCommand(clientTemplate, isClient: true, needsMlDsa: false),
                "Confirms the Windows 11 VHDX is ready for Generation 2 + Secure Boot + vTPM differencing VMs and prints its SHA-256."));
        }

        if (mlDsa && strategy == LabEnvironment.StrategyExistingVhdx && File.Exists(updateScriptPath))
        {
            validateCmds.Add(SaveScriptCommand(updateScriptPath, folder, "Patches an existing Server 2025 template offline with DISM before any VM is built on it."));
            var patchLine = "Set-Location " + folder + "; .\\Update-LabTemplate.ps1 -Lab -TemplateVhdx " + LabHost.Quote(serverTemplate) + " -UpdateFolder " + LabHost.Quote(updateFolder);
            validateCmds.Add(new GuideCommand(
                "Optional: patch Server 2025 template offline for ML-DSA (" + LabTransfer.MlDsaUpdate + ")",
                patchLine,
                patchLine,
                "Place Checkpoint + " + LabTransfer.MlDsaUpdate + " .msu files in " + updateFolder + ". Clear IsReadOnly while patching, then set IsReadOnly back to $true before creating VMs."));
        }

        steps.Add(new GuideStep(
            strategy == LabEnvironment.StrategyBuildFromIso ? "5. Validate reusable template(s)" : "Validate existing template VHDX(s)",
            "Run this read-only check on the Hyper-V host before creating differencing-disk VMs. Record the SHA-256 hash in the Media & template provenance section. (Optional offline Windows activation belongs on the built offline Root / Policy CA VM in the Root CA step — never on a pre-Sysprep template.)",
            validateCmds,
            new GuideStop("Did the template check say STOP? Fix any STOP line (VHDX format, differencing chain, mounted disk, or VM attachment) before creating lab VMs.")));

        var window = new ImportObservationWindow(
            "Prepare Hyper-V lab environment",
            "Hyper-V host",
            null,
            _ => ParseResult<string>.Fail(["Nothing to import."]),
            askForNote: false)
        { Owner = this };
        window.AddGuide(steps, "");
        AttachGuideDelivery(window, "prepare-hyperv", "Prepare Hyper-V lab environment", "Hyper-V host / builder VMs");
        window.UseFinish("Done reviewing preparation guide");
        var opened = DateTimeOffset.Now;
        window.ShowDialog();
        LogGuide("prepare", "Hyper-V host", window, opened);
        var synced = LabEnvironment.ApplyGuideOutcomes(_project, strategy, hasClient, window.Outcomes, DateTimeOffset.Now);
        SaveProject();
        if (synced)
            ShowStep(_stepIndex);
    }

    /// <summary>
    /// Configures the Copy/Paste (RDP Enhanced Session) vs. Manual Offline File Transfer prerequisite bar
    /// on any guide window and persists mode changes on the project.
    /// </summary>
    private void AttachGuideDelivery(
        ImportObservationWindow window,
        string guideKey,
        string guideTitle,
        string? targetName,
        string? initialModeOverride = null,
        Func<string, IReadOnlyList<GuideStep>>? rebuildSteps = null)
    {
        if (_project is null)
            return;
        var workDir = LabWorkspace.Folder(_project);
        var baseArtifacts = !string.IsNullOrEmpty(_projectPath)
            ? ProjectArtifacts.Folder(_project, _projectPath, "guide-scripts")
            : null;
        var exportFolder = Path.Combine(
            baseArtifacts ?? Path.Combine(Path.GetTempPath(), "PkiFoundryAdcs", "guide-scripts"),
            LabGuideExport.Slug(guideKey, 48));
        var hosting = LabEnvironment.Hosting(_project);
        var transferHint = hosting == LabEnvironment.HostingHyperV
            ? "Copy this folder onto your transfer VHDX (" + LabTransfer.DiskName + ") or USB drive (" + LabTransfer.Label + ") and place it in " + workDir + " inside the VM, then run each numbered script with tab completion (e.g. .\\03-01<Tab>)."
            : "Copy this folder onto your USB transfer drive (" + LabTransfer.Label + ") and place it in " + workDir + " on the target machine, then run each numbered script in order.";
        var initialMode = initialModeOverride ?? LabEnvironment.DeliveryMode(_project);
        window.ConfigureDelivery(new GuideDeliveryContext(
            guideTitle,
            targetName,
            workDir,
            exportFolder,
            transferHint,
            initialMode,
            mode =>
            {
                LabEnvironment.SetDeliveryMode(_project, mode, DateTimeOffset.Now);
                SaveProject();
            },
            rebuildSteps));
    }
}
