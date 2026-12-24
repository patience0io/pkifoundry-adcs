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
    /// Prepare Lab Environment card: shown at the top of Create the VMs (Hyper-V and VMware Workstation) and Read
    /// the lab server (your own machines). Preserves "Understand first. Build second." without gating existing steps.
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
        var templates = LabEnvironment.TemplateGroups(design, plan, _project.HyperVHost);
        var vmware = hosting == LabEnvironment.HostingVmware;
        var settingsReady = vmware
            ? !_editingVmwareHost && LabVmware.Check(VmwareSettingsNow(plan), plan).Count == 0
            : forHyperV && !_editingHost && _project.HyperVHost != null;
        var advisories = LabEnvironment.Advisories(design, plan, _project.HyperVHost);
        var hasOfflineRoot = plan.ToBuild.Any(machine => machine.Offline);
        var stack = new StackPanel();
        var header = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        header.Children.Add(new TextBlock
        {
            Text = "Prepare lab environment",
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });
        header.Children.Add(Pill(hostingInfo.ShortTitle, StepBadge, TealInk));
        header.Children.Add(Pill(connInfo.ShortTitle, StepBadge, TealInk));
        stack.Children.Add(header);

        stack.Children.Add(new TextBlock
        {
            Text = (vmware && templates.Count == 0 ? "Create a host-only VMnet with DHCP off. "
                : forHyperV ? "Choose the media for each group in host settings. " : hostingInfo.PrepFocus + " ")
                + (connectivity == LabEnvironment.ConnectivityAirGapped
                    ? "Verify media on a separate trusted workstation and transfer it offline."
                    : connectivity == LabEnvironment.ConnectivityIsolatedPrep
                        ? "Verify media and disconnect temporary Internet access before building the lab."
                        : "Verify media before installation."),
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)FindResource("Muted"),
            Margin = new Thickness(0, 4, 0, 6)
        });

        if (hasOfflineRoot && connectivity != LabEnvironment.ConnectivityConnected)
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

        foreach (var advisory in advisories)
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

        if (templates.Count > 0 && settingsReady)
        {
            var actions = new WrapPanel { Margin = new Thickness(0, 2, 0, 6) };
            void Guide(string id, string label, Action show)
            {
                var button = new Button { Content = label, Style = Chip("ChipButtonAccent"), Margin = new Thickness(0, 0, 8, 4) };
                AutomationProperties.SetAutomationId(button, id);
                button.Click += (_, _) => show();
                actions.Children.Add(button);
            }
            if (vmware)
            {
                var allowed = connectivity != LabEnvironment.ConnectivityAirGapped;
                var offline = MediaCard(IsoGlyph, "Offline media", "VmwarePatchOffline");
                var online = MediaCard("\uE774", "Temporary Internet", "VmwarePatchOnline");
                online.IsEnabled = allowed;
                ToolTipService.SetShowOnDisabled(online, true);
                online.ToolTip = allowed ? "Use NAT only while updating the reference VM." : "The air-gapped design excludes Internet access.";
                void RefreshMethod()
                {
                    var temporary = LabEnvironment.VmwareOnlineUpdates(_project);
                    Select(offline, !temporary);
                    Select(online, temporary);
                }
                void ChooseMethod(bool temporary)
                {
                    LabEnvironment.SetVmwareUpdates(_project, temporary, DateTimeOffset.Now);
                    RefreshMethod();
                    SaveProject();
                }
                offline.Click += (_, _) => ChooseMethod(false);
                online.Click += (_, _) => ChooseMethod(true);
                RefreshMethod();
                actions.Children.Add(new TextBlock { Text = "Template updates", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
                actions.Children.Add(offline);
                online.Margin = new Thickness(0, 0, 14, 0);
                actions.Children.Add(online);
                Guide("PrepOpenVmwareGuide", "Open VMware Workstation template preparation guide",
                    () => OpenVmwareTemplateGuide(plan, templates, VmwareSettingsNow(plan)));
            }
            else
            {
                Guide("PrepOpenGuide", "Open Hyper-V template preparation guide",
                    () => OpenTemplatePrepGuide(plan, design, LabEnvironment.StrategyBuildFromIso));
                Guide("PrepValidate", "Validate existing templates",
                    () => OpenTemplatePrepGuide(plan, design, LabEnvironment.StrategyExistingVhdx));
            }
            stack.Children.Add(actions);
        }
        else if (templates.Count > 0)
            stack.Children.Add(Muted("Save host settings to open the guide for your selected templates.", 12));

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
            // Grouped, and folded by default, so the card stays short; a group's header counts what is checked.
            var items = LabEnvironment.Checklist(design, plan, currentStrategy, _project.HyperVHost);
            foreach (var group in LabEnvironment.ChecklistGroups)
            {
                var inGroup = items.Where(item => LabEnvironment.ChecklistGroup(item.Id) == group).ToList();
                if (inGroup.Count == 0)
                    continue;
                var groupStack = new StackPanel { Margin = new Thickness(20, 4, 0, 2) };
                var expander = new Expander { Content = groupStack, IsExpanded = false, Margin = new Thickness(0, 0, 0, 2) };
                AutomationProperties.SetAutomationId(expander, "PrepGroup-" + group.Split(' ')[0]);
                void Count() => expander.Header = group + " (" + inGroup.Count(item => checkedSet.Contains(item.Id)) + " of " + inGroup.Count + ")";
                foreach (var (id, text) in inGroup)
                {
                    var cb = new CheckBox
                    {
                        Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
                        IsChecked = checkedSet.Contains(id),
                        Margin = new Thickness(0, 0, 0, 4)
                    };
                    var itemId = id;
                    cb.Checked += (_, _) => { checkedSet.Add(itemId); Count(); };
                    cb.Unchecked += (_, _) => { checkedSet.Remove(itemId); Count(); };
                    checkBoxes.Add((id, cb));
                    groupStack.Children.Add(cb);
                }

                Count();
                checklistHost.Children.Add(expander);
            }
        }

        RebuildPrepChecklist(strategy);
        detailsWrap.Children.Add(checklistHost);

        detailsWrap.Children.Add(new TextBlock { Text = "Media & template provenance (optional, operator-attested)", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 2) });
        detailsWrap.Children.Add(new TextBlock
        {
            Text = "Record source media, hashes, updates and template paths for the lab reports. For VMware, include the snapshot name in the label.",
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
            r2.Children.Add(LabeledControl("File or template path", pathBox));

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
            var prep = new EnvironmentPreparation
            {
                MediaStrategy = strategy,
                DeliveryMode = _project.EnvironmentPrep?.DeliveryMode,
                CompletedChecks = checkedSet.Where(id => !vmware || !LabEnvironment.IsVmwareNetworkCheck(id)
                    || checkBoxes.Any(item => item.Id == id)).ToList(),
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

        var doneCount = checkBoxes.Count(item => item.Box.IsChecked == true);
        var mediaCount = existing?.Media.Count ?? 0;
        var summary = $"{doneCount} of {checkBoxes.Count} checks · {mediaCount} media records";
        var expander = new Expander
        {
            Header = "Preparation checklist & media provenance · " + summary,
            IsExpanded = false,
            Content = detailsWrap
        };
        AutomationProperties.SetAutomationId(expander, "PrepExpander");
        stack.Children.Add(expander);

        // Folding is a navigation aid. Confirmation of the inventory says nothing about template readiness.
        var collapsePrep = settingsReady && LabActivity.Confirmed(_project, plan) && advisories.Count == 0;
        if (collapsePrep)
        {
            stack.Children.Remove(header);
            var collapsedHeader = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            collapsedHeader.Children.Add(new TextBlock
            {
                Text = "Prepare lab environment",
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = TealInk,
                VerticalAlignment = VerticalAlignment.Center
            });
            collapsedHeader.Children.Add(Pill(hostingInfo.ShortTitle, StepBadge, TealInk));
            collapsedHeader.Children.Add(Pill(connInfo.ShortTitle, StepBadge, TealInk));
            collapsedHeader.Children.Add(Muted(" · " + summary, 12));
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
        var templates = LabEnvironment.TemplateGroups(design, plan, host);
        var hasServer = templates.Any(g => g.Id == LabMedia.GroupServers);
        var hasClient = templates.Any(g => g.IsClient);
        var separateJump = templates.Any(g => g.Id == LabMedia.GroupDesktop);
        var jumpMachine = plan.ToBuild.FirstOrDefault(machine => machine.Key == LabNames.JumpServer);
        var serverOs = plan.ToBuild.FirstOrDefault(machine => !machine.IsClient && machine.Key != LabNames.JumpServer)?.Os
            ?? plan.ToBuild.FirstOrDefault(machine => !machine.IsClient)?.Os
            ?? "Windows Server 2025";
        var mlDsa = hasServer && LabTransfer.NeedsMlDsaUpdate(_project);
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
                new(new GuideAction("SOURCE", "Test-InstallationMedia", GuideKind.Check), "Verify ISO and .msu SHA-256 hashes (reads only)",
                    "Get-FileHash -Path 'D:\\ISOs\\*.iso' -Algorithm SHA256 | Format-Table Path, Hash -AutoSize",
                    "Get-FileHash -Path 'D:\\ISOs\\*.iso' -Algorithm SHA256 | Format-Table Path, Hash -AutoSize",
                    "Compare each hash with Microsoft's published checksum before using the ISO. Record verified hashes in the Preparation & media provenance card.")
            };
            if (mlDsa)
            {
                mediaStepCommands.Add(new GuideCommand(new GuideAction("SOURCE", "Test-UpdateHashes", GuideKind.Check),
                    "Stage Checkpoint + " + LabTransfer.MlDsaUpdate + " (.msu) in " + updateFolder,
                    "Get-ChildItem -LiteralPath '" + updateFolder + "' -Filter '*.msu' | Get-FileHash -Algorithm SHA256 | Format-Table Path, Hash -AutoSize",
                    "Get-ChildItem -LiteralPath '" + updateFolder + "' -Filter '*.msu' | Get-FileHash -Algorithm SHA256 | Format-Table Path, Hash -AutoSize",
                    "Windows Server 2025 uses Checkpoint Cumulative Updates. Place both any prerequisite Checkpoint update and " + LabTransfer.MlDsaUpdate + " in one flat folder (" + updateFolder + ") so DISM sequences them automatically."));
            }

            var mediaIntro = connectivity == LabEnvironment.ConnectivityAirGapped
                ? "Fully air-gapped posture: download official Microsoft ISOs and standalone .msu updates on a separate clean workstation, verify SHA-256 hashes, move them via controlled media, and keep clean source ISOs untouched."
                : "Controlled preparation posture: obtain official Microsoft ISOs and updates, verify their SHA-256 hashes, and keep the original clean ISO files untouched. Temporary prep connectivity never changes an offline Root CA's isolation.";
            steps.Add(new GuideStep("1. Get and check the source media", mediaIntro, mediaStepCommands));

            var buildCmds = new List<GuideCommand>();
            if (File.Exists(templateScriptPath))
                buildCmds.Add(SaveScriptCommand(["HOST"], templateScriptPath, folder, "Creates a Generation 2 reference builder VM with Secure Boot enabled and Automatic Checkpoints disabled. Computes the ISO SHA-256 before creating anything."));
            var serverBuildLine = LabHost.Location(folder) + "; " + LabEnvironment.TemplateBuilderLine(
                serverTemplate,
                "D:\\ISOs\\" + LabCommands.TemplateName(serverOs) + ".iso",
                serverBuilderVm,
                isClient: false,
                prepSwitchName: null,
                memoryGb: host.MemoryGb,
                processors: host.Processors);
            if (hasServer) buildCmds.Add(new GuideCommand(GuideActions.Host("New-ServerBuilder", GuideKind.Input),
                "Create " + serverOs + " reference builder VM (disconnected by default)",
                serverBuildLine,
                serverBuildLine,
                "Replace D:\\ISOs\\... with your verified ISO path. Leaves the VM disconnected from networks; pass -SwitchName " + (prepSwitch is not null ? "'" + prepSwitch + "'" : "'<PrepSwitch>'") + " only if your posture allows temporary prep Internet."));
            if (separateJump)
            {
                var jumpBuildLine = LabHost.Location(folder) + "; " + LabEnvironment.TemplateBuilderLine(
                    jumpTemplate,
                    "D:\\ISOs\\" + LabCommands.TemplateName(jumpMachine?.Os) + ".iso",
                    jumpBuilderVm,
                    isClient: false,
                    prepSwitchName: null,
                    memoryGb: host.MemoryGb,
                    processors: host.Processors);
                buildCmds.Add(new GuideCommand(GuideActions.Host("New-DesktopBuilder", GuideKind.Input),
                    "Create Desktop Experience reference builder VM for Tier 0 PKI jump server",
                    jumpBuildLine,
                    jumpBuildLine,
                    "Select Desktop Experience during Windows Setup from the same Windows Server ISO so certsrv.msc, certtmpl.msc, and pkiview.msc are available on " + (jumpMachine?.Name ?? "PKIJMP01") + "."));
            }
            if (hasClient)
            {
                var clientBuildLine = LabHost.Location(folder) + "; " + LabEnvironment.TemplateBuilderLine(
                    clientTemplate,
                    "D:\\ISOs\\Win11.iso",
                    "TMP-WIN11",
                    isClient: true,
                    prepSwitchName: null,
                    memoryGb: Math.Max(4, host.MemoryGb),
                    processors: Math.Max(2, host.Processors));
                buildCmds.Add(new GuideCommand(GuideActions.Host("New-ClientBuilder", GuideKind.Input),
                    "Create Windows 11 reference builder VM (Gen 2 + Secure Boot + vTPM)",
                    clientBuildLine,
                    clientBuildLine,
                    "Windows 11 requires Generation 2 UEFI, Secure Boot, and virtual TPM (-EnableTpm). IMPORTANT for the template VM: at the very first OOBE screen (region/country), press Ctrl+Shift+F3 to enter Audit Mode so no user account is baked into the template VHDX (and disconnect the NIC after patching)."));
            }

            steps.Add(new GuideStep("2. " + LabEnvironment.StepReference,
                "On the Hyper-V host (elevated Windows PowerShell), create a clean reference VM for each template you need, then install Windows from the ISO.",
                buildCmds));

            var preferOfflinePatch = connectivity == LabEnvironment.ConnectivityAirGapped;
            var serverPatch = LabEnvironment.GuestPatchCommands(updateFolder, preferOffline: preferOfflinePatch, isClient: false);
            var serverPatchCheck = LabEnvironment.GuestPatchCheckCommand(isClient: false, needsMlDsa: mlDsa);
            var serverGen = LabEnvironment.GuestGeneralizeCommands(isClient: false, offlineUpdates: false);
            var guestCmds = new List<GuideCommand>();
            if (hasServer || separateJump) guestCmds.AddRange(new GuideCommand[]
            {
                new(new GuideAction("BUILDER-Server", "Update-ServerBuilder"), preferOfflinePatch ? "Patch the Server builder from offline media" : "Patch the Server builder VM (Windows Update or offline .msu folder)",
                    serverPatch,
                    serverPatch,
                    (preferOfflinePatch ? "Keep the builder disconnected. Use verified offline updates in " + updateFolder + "." : "Choose Windows Update or a verified offline .msu folder.") + " Reboot and check the patch level."),
                new(new GuideAction("BUILDER-Server", "Test-ServerUpdates", GuideKind.Check), "Check Server builder VM patch level (N-1 check, reads only)",
                    serverPatchCheck,
                    serverPatchCheck,
                    "Run inside the Server reference VM after patching and rebooting. Checks that the OS is patched within the current or previous calendar month (N / N-1, e.g. on 2026-12-17 either December or November 2026 is OK), has no pending reboot" + (mlDsa ? ", and lists ML-DSA in Microsoft Software Key Storage Provider" : "") + ". Prints a table with OK or STOP and a verdict."),
                new(new GuideAction("BUILDER-Server", "Start-ServerSysprep"), "Clean up & generalize Server builder VM with Sysprep",
                    serverGen,
                    serverGen,
                    "Run only after the N-1 patch check ends with OK. Runs DISM /StartComponentCleanup /ResetBase and Sysprep /generalize /oobe /shutdown. Wait until the VM powers off completely, do NOT boot it again, and proceed straight to Step 4 on the Hyper-V host to remove the builder VM, compact the VHDX, and lock it read-only.")
            });
            if (hasClient)
            {
                var clientPatch = LabEnvironment.GuestPatchCommands(updateFolder, preferOffline: preferOfflinePatch, isClient: true);
                var clientPatchCheck = LabEnvironment.GuestPatchCheckCommand(isClient: true, needsMlDsa: false);
                var clientGen = LabEnvironment.GuestGeneralizeCommands(isClient: true, offlineUpdates: false);
                guestCmds.Add(new GuideCommand(new GuideAction("BUILDER-Win11", "Update-ClientBuilder"),
                    preferOfflinePatch ? "Patch the Windows 11 builder in Audit Mode from offline media" : "Patch the Windows 11 builder VM (Audit Mode: Windows Update or offline .msu folder)",
                    clientPatch,
                    clientPatch,
                    "Enter Audit Mode at OOBE with Ctrl+Shift+F3, so the template holds no user account. " + (preferOfflinePatch ? "Keep it disconnected and use verified offline media." : "Choose Windows Update or offline media.") + " Avoid updating Microsoft Store apps, and reboot before running the N-1 check."));
                guestCmds.Add(new GuideCommand(new GuideAction("BUILDER-Win11", "Test-ClientUpdates", GuideKind.Check),
                    "Check Windows 11 builder VM patch level & pre-Sysprep checks (N-1, BitLocker, Reserved Storage, Audit Mode)",
                    clientPatchCheck,
                    clientPatchCheck,
                    "Confirms the Windows 11 reference VM is patched within the N / N-1 month window, has no pending reboot, has Reserved Storage clear (0x800F0975), has BitLocker / Device Encryption turned off on C: (0x80310039, because Win11 auto-enables Device Encryption when vTPM is present; run manage-bde -off C: if STOP), and is in Audit Mode."));
                guestCmds.Add(new GuideCommand(new GuideAction("BUILDER-Win11", "Start-ClientSysprep"),
                    "Clean up & generalize Windows 11 builder VM with Sysprep",
                    clientGen,
                    clientGen,
                    "Run only after the pre-Sysprep check returns OK. Verifies C: is Fully Decrypted, disables Reserved Storage, runs DISM cleanup and Sysprep /generalize /oobe /shutdown. Wait until it powers off, never boot it again, and proceed straight to Step 4 on the Hyper-V host to remove the builder VM, compact, and lock it read-only."));
            }

            steps.Add(new GuideStep("3. " + LabEnvironment.StepSysprep,
                "Repeat inside each selected builder, including any separate jump server. 1) Patch the builder VM using " + (preferOfflinePatch ? "offline media" : "Windows Update or offline media") + " and reboot, 2) verify the read-only N-1 patch check prints OK, then 3) run DISM component cleanup and Sysprep /generalize /oobe /shutdown so every lab VM gets a unique SID.",
                guestCmds,
                new GuideStop(
                    "Did the patch check say STOP? Install the current or previous month's cumulative update (N or N-1)" + (mlDsa ? " including " + LabTransfer.MlDsaUpdate : "") + ", reboot the reference VM, and re-run the check until it says OK before running DISM cleanup and Sysprep."),
                "I verified the N-1 cumulative update check returned OK (no pending reboot), ran DISM component cleanup, and Sysprep powered off each reference VM."));

            var finalizeCmds = new List<GuideCommand>();
            if (hasServer) finalizeCmds.Add(new(GuideActions.Host("Complete-ServerTemplate", GuideKind.Run), "Finalize, compact & lock Server template read-only",
                    LabEnvironment.FinalizeTemplateCommands(serverTemplate, serverBuilderVm),
                    LabEnvironment.FinalizeTemplateCommands(serverTemplate, serverBuilderVm),
                    "Removes the powered-off builder VM while keeping the generalized VHDX, compacts it with Optimize-VHD, locks IsReadOnly = $true so nothing changes it, and prints its SHA-256."));
            if (separateJump)
            {
                finalizeCmds.Add(new GuideCommand(GuideActions.Host("Complete-DesktopTemplate", GuideKind.Run),
                    "Finalize, compact & lock Desktop Experience jump server template read-only",
                    LabEnvironment.FinalizeTemplateCommands(jumpTemplate, jumpBuilderVm),
                    LabEnvironment.FinalizeTemplateCommands(jumpTemplate, jumpBuilderVm),
                    "Removes " + jumpBuilderVm + " (keeping the Desktop Experience VHDX), compacts, locks read-only, and prints its SHA-256."));
            }
            if (hasClient)
            {
                finalizeCmds.Add(new GuideCommand(GuideActions.Host("Complete-ClientTemplate", GuideKind.Run),
                    "Finalize, compact & lock Windows 11 template read-only",
                    LabEnvironment.FinalizeTemplateCommands(clientTemplate, "TMP-WIN11"),
                    LabEnvironment.FinalizeTemplateCommands(clientTemplate, "TMP-WIN11"),
                    "Removes TMP-WIN11 (keeping Win11.vhdx), compacts, locks read-only, and prints its SHA-256."));
            }

            steps.Add(new GuideStep("4. " + LabEnvironment.StepKeep,
                "Once Sysprep powers each builder VM off, remove the builder VM without booting it again, compact the VHDX, and mark it read-only so every lab build starts from the same image.",
                finalizeCmds));
        }

        // Validation step (shown for both existing-vhdx and build-from-iso)
        var validateCmds = new List<GuideCommand>();
        GuideCommand? patch = null;
        if (mlDsa && strategy == LabEnvironment.StrategyExistingVhdx && File.Exists(updateScriptPath)
            && !LabDisks.TemplateInUse(_project) && !LabHost.TemplatePatched(_project, serverTemplate))
        {
            validateCmds.Add(SaveScriptCommand(["HOST"], updateScriptPath, folder, "Patches an existing Server 2025 template offline with DISM before any VM is built on it."));
            var patchLine = LabHost.Location(folder) + "; .\\Update-LabTemplate.ps1 -Lab -TemplateVhdx " + LabHost.Quote(serverTemplate) + " -UpdateFolder " + LabHost.Quote(updateFolder);
            patch = new GuideCommand(GuideActions.Host("Update-HyperVTemplate", optional: true),
                "Optional offline update for an unused Server 2025 template",
                patchLine, patchLine,
                "Only while no VM shares this template. Stage the prerequisites and " + LabTransfer.MlDsaUpdate + " or later in " + updateFolder + ". Patch only a writable parent, then restore read-only protection and verify the final hash below.",
                Confirmation: "I confirmed the ML-DSA update on this server template.");
            validateCmds.Add(patch);
        }

        var checks = new List<(string Group, string Path, GuideCommand Command)>();
        void AddValidation(string group, string path, string edition)
        {
            var line = LabEnvironment.ValidateTemplateCommand(path, group == LabMedia.GroupClient, mlDsa && group == LabMedia.GroupServers);
            var command = new GuideCommand(GuideActions.Host("Test-HyperVTemplate", GuideKind.Check), "Validate " + edition + " template VHDX (reads only)", line, line,
                "Check for a detached base VHDX with read-only protection. Record its SHA-256 if needed.",
                Confirmation: "I verified this generalized " + edition + " template passed the checks and is read-only.");
            validateCmds.Add(command);
            checks.Add((group, path, command));
        }
        if (hasServer) AddValidation(LabMedia.GroupServers, serverTemplate, "Server");
        if (separateJump) AddValidation(LabMedia.GroupDesktop, jumpTemplate, "Desktop Experience jump server");
        if (hasClient) AddValidation(LabMedia.GroupClient, clientTemplate, "Windows 11");

        steps.Add(new GuideStep(
            strategy == LabEnvironment.StrategyBuildFromIso ? "5. " + LabEnvironment.StepCheck : LabEnvironment.StepCheck,
            "Validate each parent on the Hyper-V host before creating VMs from it. Confirm each verified template to finish. Cancel to leave without recording results.",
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
        var now = DateTimeOffset.Now;
        var verified = new List<string>();
        if (window.Ending == GuideEnding.Finished && window.Outcomes.Contains((steps[^1].Title, "done")))
        {
            foreach (var check in checks.Where(c => window.Confirmed(c.Command)))
            {
                LabHost.ConfirmTemplate(_project, check.Path, now, patched: false, readOnly: true);
                verified.Add(check.Group);
            }
            if (patch != null && window.Confirmed(patch))
                LabHost.ConfirmTemplate(_project, serverTemplate, now, patched: true, readOnly: false);
        }
        var synced = LabEnvironment.ApplyGuideOutcomes(_project, strategy, templates.Select(g => g.Id).ToList(),
            window.Outcomes, now, verified);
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
        Func<string, IReadOnlyList<GuideStep>>? rebuildSteps = null, string? family = null)
    {
        if (_project is null)
            return;
        var workDir = LabWorkspace.Folder(_project);
        var baseArtifacts = !string.IsNullOrEmpty(_projectPath)
            ? ProjectArtifacts.Folder(_project, _projectPath, "guide-scripts")
            : null;
        var exportFolder = baseArtifacts ?? Path.Combine(Path.GetTempPath(), "PkiFoundryAdcs", "guide-scripts");
        var package = GuideActions.PackagePath(guideKey, targetName, family);
        var identity = _project.Name + "  |  " + _project.Id + "  |  " + LabEnvironment.Hosting(_project)
            + (family == null ? "" : "  |  " + family);
        var transferHint = "On the server, copy its folder, with the Support folder inside it, to a local folder such as C:\\FoundryStage. "
            + "The HOST folder is for the hypervisor only. Don't keep any of them in " + LabTransfer.DiskFolder + " on the transfer disk, because the commands empty that folder.";
        var initialMode = initialModeOverride ?? LabEnvironment.DeliveryMode(_project);
        window.ConfigureDelivery(new GuideDeliveryContext(
            guideTitle,
            targetName,
            workDir,
            exportFolder,
            package,
            identity,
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
