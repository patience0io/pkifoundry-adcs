using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

/// <summary>
/// The guided VMware Workstation Pro step (ADR 028), shaped like the Hyper-V one: the host settings, the names and
/// addresses, then a Build guide per VM. The settings are the four lab-vmware-* answers, so the designer's advanced
/// Machines questions and this card edit the same values. Foundry runs none of the lines.
/// </summary>
public partial class MainWindow
{
    private bool _editingVmwareHost;

    private VmwareSettings VmwareSettingsNow(LabInventoryPlan plan) =>
        LabVmware.Settings(DesignAnswers.Latest(_project!.Answers), plan);

    /// <summary>The host editor saves the folder and network for every media configuration.</summary>
    private bool VmwareSettingsTyped() =>
        new[] { LabVmware.QuestionVmRoot, LabVmware.QuestionVmnet }
            .All(id => !string.IsNullOrWhiteSpace(DesignAnswers.Value(_project!, id)));

    private Border VmwareHostCard()
    {
        var plan = LabInventory.Plan(_project!);
        var settings = VmwareSettingsNow(plan);
        var problems = LabVmware.Check(settings, plan);
        var typed = VmwareSettingsTyped();
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = "1. The VMware Workstation host", FontSize = 15, FontWeight = FontWeights.SemiBold });

        if (!_editingVmwareHost && problems.Count == 0)
        {
            var details = new StackPanel();
            details.Children.Add(new TextBlock
            {
                Text = (typed ? "" : "Review the example settings before the first build. ") + HostPathHint,
                Foreground = typed ? (Brush)FindResource("Muted") : new SolidColorBrush(Color.FromRgb(0x9A, 0x5B, 0x00)),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 10)
            });
            void Fact(string label, string value, string? hint = null, string? id = null)
            {
                var grid = new Grid { Margin = new Thickness(0, 0, 0, 4) };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.Children.Add(new TextBlock { Text = label, Foreground = (Brush)FindResource("Muted") });
                var text = new TextBlock { TextWrapping = TextWrapping.Wrap };
                text.Inlines.Add(new System.Windows.Documents.Run(value));
                if (hint is not null)
                    text.Inlines.Add(new System.Windows.Documents.Run("  " + hint) { Foreground = (Brush)FindResource("Muted"), FontSize = 12 });
                if (id is not null)
                    AutomationProperties.SetAutomationId(text, id);
                Grid.SetColumn(text, 1);
                grid.Children.Add(text);
                details.Children.Add(grid);
            }

            Fact("Lab network", settings.Vmnet + " · Host-only · DHCP off", LabVmware.NetworkFields(plan), "VmwareVmnet");
            var networkHelp = new Expander
            {
                Header = "Set up " + settings.Vmnet + " in Virtual Network Editor",
                Content = Muted(LabVmware.NetworkSetup(settings, plan) + "\n\n" + LabVmware.HostAdapter(settings, plan), 12),
                Margin = new Thickness(0, 0, 0, 8)
            };
            AutomationProperties.SetAutomationId(networkHelp, "VmwareNetworkHelp");
            details.Children.Add(networkHelp);
            foreach (var group in LabMedia.Groups(plan))
            {
                var first = group.Machines[0];
                if (LabVmware.IsoFor(settings, first, plan) is { } iso)
                {
                    Fact(group.Title, "ISO " + iso, group.IsClient
                        ? "Built with the New Virtual Machine wizard: it needs a vTPM, which Workstation adds only to an encrypted VM."
                        : null, group.Id == LabMedia.GroupServers ? "VmwareTemplate" : null);
                }
                else
                {
                    var template = LabVmware.TemplateFor(settings, first, plan);
                    Fact(group.Title, template + " · snapshot " + LabVmware.SnapshotFor(settings, first, plan), null,
                        group.Id == LabMedia.GroupServers ? "VmwareTemplate" : null);
                }
            }
            Fact("VM folder", settings.VmRoot, null, "VmwareVmRoot");
            Fact("Server VM defaults", LabVmware.ServerResources);
            Fact("Working directory", LabWorkspace.Folder(_project!));
            var change = new Button { Content = "Change host settings", Style = Chip("ChipButtonAccent"), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            AutomationProperties.SetAutomationId(change, "VmwareHostChange");
            change.Click += (_, _) =>
            {
                _editingVmwareHost = true;
                ShowStep(_stepIndex);
            };
            details.Children.Add(change);

            if (typed && LabActivity.Confirmed(_project!, plan))
            {
                var header = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
                header.Children.Add(new TextBlock
                {
                    Text = "1. The VMware Workstation host",
                    FontSize = 14,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = TealInk,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 8, 0)
                });
                header.Children.Add(new TextBlock
                {
                    Text = settings.Vmnet + " · " + settings.VmRoot,
                    FontSize = 12,
                    Foreground = (Brush)FindResource("Muted"),
                    VerticalAlignment = VerticalAlignment.Center
                });
                details.Margin = new Thickness(0, 8, 0, 0);
                var collapsed = new Expander { Header = header, Content = details, IsExpanded = false };
                AutomationProperties.SetAutomationId(collapsed, "VmwareHostCollapse");
                return GuideCard(collapsed, "VmwareHostCard");
            }

            stack.Children.Add(details);
            return GuideCard(stack, "VmwareHostCard");
        }

        stack.Children.Add(new TextBlock
        {
            Text = "Set the media, VM folder and network once. " + HostPathHint,
            Foreground = (Brush)FindResource("Muted"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 8)
        });
        TextBlock Label(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 4) };
        TextBlock Hint(string text) => new()
        {
            Text = text,
            Foreground = (Brush)FindResource("Muted"),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0)
        };
        TextBox Row(string label, string id, string value, string help, bool? browseFile)
        {
            stack.Children.Add(Label(label));
            var box = new TextBox { Text = value, Padding = new Thickness(4, 3, 4, 3) };
            AutomationProperties.SetAutomationId(box, id);
            AutomationProperties.SetName(box, label);
            if (browseFile is { } file)
            {
                var browse = new Button { Content = "Browse…", Style = Chip("ChipButtonMuted"), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                browse.Click += (_, _) =>
                {
                    if (file)
                    {
                        var dialog = new OpenFileDialog { Filter = "VMware virtual machine (*.vmx)|*.vmx", Title = label };
                        if (dialog.ShowDialog(this) == true)
                            box.Text = dialog.FileName;
                    }
                    else
                    {
                        var dialog = new OpenFolderDialog { Title = label };
                        if (dialog.ShowDialog(this) == true)
                            box.Text = dialog.FolderName;
                    }
                };
                var dock = new DockPanel();
                DockPanel.SetDock(browse, Dock.Right);
                dock.Children.Add(browse);
                dock.Children.Add(box);
                stack.Children.Add(dock);
            }
            else
            {
                box.MaxWidth = 360;
                box.MinWidth = 240;
                box.HorizontalAlignment = HorizontalAlignment.Left;
                stack.Children.Add(box);
            }

            stack.Children.Add(Hint(help));
            return box;
        }

        // One row per machine group: a template VM and its snapshot (recommended), or an ISO to install from.
        stack.Children.Add(Label("Where each group of VMs comes from"));
        var mediaRows = new List<MediaRowState>();
        Action refreshMediaNote = () => { };
        foreach (var group in LabMedia.Groups(plan))
        {
            var jumpGroup = group.Id == LabMedia.GroupDesktop;
            var row = MediaRow(stack, "Vmware", group,
                LabVmware.MediaOf(settings, group.Id),
                "template VM (.vmx)",
                group.IsClient ? "" : jumpGroup ? settings.JumpTemplateVmx : settings.TemplateVmx,
                "VMware virtual machine (*.vmx)|*.vmx",
                jumpGroup
                    ? "A sysprepped, powered-off Desktop Experience template for the Tier 0 PKI jump server: the other servers use Server Core, so it needs its own template."
                    : "A sysprepped, powered-off template: UEFI, one network adapter, not encrypted.",
                group.IsClient ? settings.ClientIso : jumpGroup ? settings.JumpIso : settings.ServerIso,
                templateBlocked: group.IsClient
                    ? "Windows 11 needs a vTPM, which Workstation adds only to an encrypted VM, and vmrun cannot clone an encrypted template. So the client is made from its ISO in the New Virtual Machine wizard."
                    : null,
                snapshot: group.IsClient ? null : jumpGroup ? settings.JumpSnapshot : settings.TemplateSnapshot,
                changed: () => refreshMediaNote());
            if (group.Id == LabMedia.GroupServers)
            {
                // The server boxes keep the ids the UI checks have always used.
                AutomationProperties.SetAutomationId(row.TemplateBox, "VmwareTemplateBox");
                if (row.SnapshotBox is not null)
                    AutomationProperties.SetAutomationId(row.SnapshotBox, "VmwareSnapshotBox");
                // A new template name suggests its snapshot name, until the snapshot is typed by hand.
                if (row.SnapshotBox is { } snapshotBox)
                {
                    var suggested = LabVmware.DefaultSnapshot(row.TemplateBox.Text);
                    row.TemplateBox.TextChanged += (_, _) =>
                    {
                        if (snapshotBox.Text == suggested)
                            snapshotBox.Text = suggested = LabVmware.DefaultSnapshot(row.TemplateBox.Text);
                    };
                }
            }

            mediaRows.Add(row);
        }

        var mediaNote = MediaNote(mediaRows);
        refreshMediaNote = mediaNote.Refresh;
        stack.Children.Add(mediaNote.Element);
        MediaRowState? MediaFor(string id) => mediaRows.FirstOrDefault(row => row.Group.Id == id);

        var vmRoot = Row("VM folder", "VmwareVmRootBox", settings.VmRoot, "Each VM gets a folder here. A folder that already exists stops the script.", false);
        var vmnet = Row("Lab network", "VmwareVmnetBox", settings.Vmnet,
            "Choose a dedicated host-only VMnet from VMnet2 through VMnet19, excluding VMnet8. Turn off local DHCP in Virtual Network Editor. "
                + LabVmware.NetworkFields(plan), null);

        var error = new TextBlock { Style = (Style)FindResource("ErrorText"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
        AutomationProperties.SetAutomationId(error, "VmwareHostError");
        if (problems.Count > 0 && !_editingVmwareHost)
            error.Text = string.Join(Environment.NewLine, problems);
        stack.Children.Add(error);
        var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        var save = new Button { Content = "Save host settings", Style = Chip("ChipButtonPrimary") };
        AutomationProperties.SetAutomationId(save, "VmwareHostSave");
        save.Click += (_, _) =>
        {
            var servers = MediaFor(LabMedia.GroupServers);
            var jumps = MediaFor(LabMedia.GroupDesktop);
            var next = new VmwareSettings(
                (servers?.TemplateBox.Text ?? settings.TemplateVmx).Trim(),
                (servers?.SnapshotBox?.Text ?? settings.TemplateSnapshot).Trim(),
                vmRoot.Text.Trim().TrimEnd('\\'),
                vmnet.Text.Trim())
            {
                JumpTemplateVmx = (jumps?.TemplateBox.Text ?? settings.JumpTemplateVmx).Trim(),
                JumpSnapshot = (jumps?.SnapshotBox?.Text ?? settings.JumpSnapshot).Trim(),
                ServerMedia = servers?.Media ?? settings.ServerMedia,
                JumpMedia = jumps?.Media ?? settings.JumpMedia,
                ServerIso = (servers?.IsoBox.Text ?? settings.ServerIso).Trim(),
                JumpIso = (jumps?.IsoBox.Text ?? settings.JumpIso).Trim(),
                ClientIso = (MediaFor(LabMedia.GroupClient)?.IsoBox.Text ?? settings.ClientIso).Trim()
            };
            var found = LabVmware.Check(next, plan);
            if (found.Count > 0)
            {
                error.Text = string.Join(Environment.NewLine, found);
                return;
            }

            SaveVmwareSettings(next);
            _editingVmwareHost = false;
            ShowSaved("Saved the VMware host settings", "Every Build line uses them.");
            ShowStep(_stepIndex);
        };
        buttons.Children.Add(save);
        if (problems.Count == 0)
        {
            var cancel = new Button { Content = "Cancel", Style = Chip("ChipButtonMuted") };
            cancel.Click += (_, _) =>
            {
                _editingVmwareHost = false;
                ShowStep(_stepIndex);
            };
            buttons.Children.Add(cancel);
        }

        stack.Children.Add(buttons);
        return GuideCard(stack, "VmwareHostCard");
    }

    /// <summary>Stores the settings as the person's answers. A recorded VMware step reopens, as its lines changed.</summary>
    private void SaveVmwareSettings(VmwareSettings settings)
    {
        if (_project is null)
            return;
        var before = _project.Answers.ToList();
        var now = DateTimeOffset.Now;
        foreach (var (id, value) in new[]
                 {
                     (LabVmware.QuestionTemplate, settings.TemplateVmx),
                     (LabVmware.QuestionSnapshot, settings.TemplateSnapshot),
                     (LabVmware.QuestionVmRoot, settings.VmRoot),
                     (LabVmware.QuestionVmnet, settings.Vmnet),
                     (LabVmware.QuestionJumpTemplate, settings.JumpTemplateVmx),
                     (LabVmware.QuestionJumpSnapshot, settings.JumpSnapshot),
                     (LabVmware.QuestionServerMedia, settings.ServerMedia),
                     (LabVmware.QuestionJumpMedia, settings.JumpMedia),
                     (LabVmware.QuestionServerIso, settings.ServerIso),
                     (LabVmware.QuestionJumpIso, settings.JumpIso),
                     (LabVmware.QuestionClientIso, settings.ClientIso)
                 })
        {
            if (string.Equals(DesignAnswers.Value(_project, id), value, StringComparison.Ordinal))
                continue;
            _project.Answers.RemoveAll(answer => answer.QuestionId == id);
            _project.Answers.Add(new Answer { QuestionId = id, Value = value, Provenance = "human", AnsweredAt = now });
        }

        if (!string.IsNullOrEmpty(_projectPath) && ApplyAnswerChanges(before, now) is null)
            return;
        _project.UpdatedAt = now;
        SaveProject();
    }

    private static (string Step, string Short)[] VmwareBuildPages(LabMachine machine, bool fromIso)
    {
        var pages = new List<(string, string)>();
        if (!machine.IsClient) pages.Add(("Prepare the host", "Host"));
        pages.Add(("Create the VM", "Create"));
        if (!machine.IsClient && machine.NeedsTpm) pages.Add(("vTPM setup", "vTPM"));
        if (fromIso) pages.Add(("Install Windows", "Install"));
        pages.Add(("Set it up", "Set up"));
        return pages.ToArray();
    }

    /// <summary>
    /// The guide for one VMware VM: look at the host and save the script there, clone the VM (or build the Windows 11
    /// client by hand), give a hardware-key CA its USB device, then finish Windows setup and address it.
    /// </summary>
    private void VmwareBuildMachine(LabMachine machine, LabInventoryPlan plan)
    {
        if (_project is null)
            return;
        var module = _workspace.Journeys.Modules.First(item => item.Id == LabVmware.Module);
        var scriptPath = Path.Combine(_workspace.ContentRoot, (module.Script ?? "").Replace('/', Path.DirectorySeparatorChar));
        var usbScriptPath = Path.Combine(_workspace.ContentRoot, LabVmware.UsbScriptRelative.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(scriptPath))
        {
            JourneyError.Text = "The VMware script is missing from this build.";
            return;
        }

        var answers = DesignAnswers.Latest(_project.Answers);
        var settings = LabVmware.Settings(answers, plan);
        var folder = LabWorkspace.Folder(_project);
        var template = LabVmware.TemplateFor(settings, machine, plan);
        var iso = LabVmware.IsoFor(settings, machine, plan);
        var snapshotName = LabVmware.SnapshotFor(settings, machine, plan);
        var scriptSha = Hashing.FileSha256(scriptPath);
        var scriptSaved = LabHost.ScriptSaved(_project, scriptSha);
        var keyHolder = LabVmware.HardwareKeyHolders(answers, plan).Any(holder => holder.Key == machine.Key);
        var group = LabMedia.GroupOf(plan, machine)!;
        var usbHash = keyHolder && File.Exists(usbScriptPath) ? Hashing.FileSha256(usbScriptPath) : null;
        var reviewKey = LabVmware.ReviewKey(settings, plan, machine, scriptSha, folder, usbHash);
        var reviewed = !machine.IsClient && scriptSaved && (!keyHolder || usbHash != null)
            && _project.HostPrepared?.VmwareChecks.GetValueOrDefault(group.Id) == reviewKey;
        var steps = new List<GuideStep>();

        if (machine.IsClient)
        {
            steps.Add(new GuideStep(
                "Create the VM",
                "In Workstation, choose File > New Virtual Machine > Typical. Create a separate Windows 11 VM and keep it powered off until you have checked these settings.",
                [],
                new GuideStop(
                    "Already installed and configured? Verify the settings above before marking this client built.",
                    "Mark existing client built", "Stop here"),
                Acknowledge: machine.Name + " is encrypted, has a TPM and uses " + settings.Vmnet + ".",
                Instructions: LabVmware.ClientWizard(settings, machine), FieldLayout: true));
        }
        else
        {
            var look = iso != null ? LabVmware.IsoHostCheck(settings, iso, !machine.Offline)
                : LabVmware.HostCheck(settings, template, !machine.Offline);
            var hostSteps = new List<GuideCommand>
            {
                new(GuideActions.Host(iso != null ? "Test-InstallationMedia" : "Test-VMwareTemplate", GuideKind.Check), iso != null ? "Check the ISO (reads only)" : "Check the template (reads only)", look, look,
                    "Expect True. " + (iso == null ? "Find snapshot " + snapshotName + ". " : "") + "Compare the free space with what this VM needs. "
                    + (machine.Offline ? "This VM has no network adapter." : LabVmware.NetworkReview(settings))),
                SaveScriptCommand(["HOST"], scriptPath, folder, scriptSaved
                    ? "An earlier VM saved this version. Open it only if " + folder + " on the host lost the file."
                    : "Once per host. Later VMs fold this away.") with { Done = scriptSaved }
            };
            if (keyHolder && File.Exists(usbScriptPath))
                hostSteps.Add(SaveScriptCommand(["HOST"], usbScriptPath, folder, "Once per host. It sets the VM's USB device; the VM must be powered off."));
            steps.Add(new GuideStep(
                "Prepare the host",
                "On the VMware Workstation Pro host, open Windows PowerShell as an administrator. " + (scriptSaved ? "The script was saved for an earlier VM." : "Do this before the first VM.")
                    + (machine.Offline ? "" : "\n" + settings.Vmnet + " · Host-only · DHCP off · " + LabVmware.NetworkFields(plan)),
                hostSteps,
                new GuideStop(
                    "Resolve a missing source or network conflict in Workstation before creating the VM. If " + machine.Name
                        + (machine.NeedsTpm ? " already exists, go to vTPM setup and verify its settings." : " already exists, mark it built here."),
                    machine.NeedsTpm ? null : "It already exists: mark it built",
                    "Something is missing: stop here")));

            var create = LabHost.Location(folder) + "; " + LabVmware.CreateLine(answers, plan, machine);
            var startsLater = LabVmware.StartsLater(answers, plan, machine);
            var usbController = LabVmware.UsbVmNames(answers, plan).Contains(machine.Name, StringComparer.OrdinalIgnoreCase);
            var createCommands = new List<GuideCommand>
            {
                new(GuideActions.Create(machine), "Create " + machine.Name, create, create,
                    machine.Title + (iso is not null ? ". A new VM with an empty disk that boots " + iso : machine.SharedDisk ? ". A linked clone of " + snapshotName : ". Independent full clone of " + snapshotName + " (allow extra disk space and time)") + " · " + LabVmware.ServerResources
                        + (machine.Offline ? ", network adapter removed" : ", on " + settings.Vmnet + " with fixed MAC " + LabVmware.Mac(machine))
                        + (usbController ? ", virtual USB controller" : "")
                        + (machine.NeedsTpm ? ". The script requests a powered-off Workstation tab. Continue to vTPM setup before starting it."
                            : startsLater ? ". Leave it powered off for USB setup." : ". It starts when created."))
            };
            if (keyHolder)
            {
                var usb = LabHost.Location(folder) + "; " + LabVmware.UsbLine(settings, machine);
                createCommands.Add(new GuideCommand(GuideActions.Host("Set-UsbPassthrough", GuideKind.Input, machine.Name), "Give " + machine.Name + " its hardware key at power-on", usb, usb,
                    "Replace " + LabVmware.ExampleUsbDevice + " with your device's VID:PID (Device Manager > Details > Hardware Ids). The device leaves the host and every other VM while " + machine.Name + " runs. "
                        + "It backs up the .vmx and asks you to type the VM's file name."));
            }

            if (startsLater && !machine.NeedsTpm)
            {
                var mac = LabVmware.Mac(machine);
                var start = (mac is null ? "" : LabHost.Location(folder) + "; ") + LabVmware.StartLine(settings, machine);
                var hint = mac is null ? "Alternatively, use File > Open in Workstation to open " + LabVmware.VmxPath(settings, machine) + " and power it on."
                    : "The script checks the MAC before and after startup. For a manual start, verify " + mac + " in VM > Settings > Network Adapter > Advanced.";
                createCommands.Add(new GuideCommand(GuideActions.Host("Start-" + machine.Name, affects: machine.Name), "Start " + machine.Name, start, start, hint));
            }

            steps.Add(new GuideStep(
                "Create the VM",
                (reviewed ? "Host setup was reviewed earlier. Use Back to recheck it. " : "")
                    + "On the Workstation host, create " + machine.Name + " in elevated Windows PowerShell. Review the plan and follow the confirmation prompt."
                    + (usbController ? " No USB device is needed to create the VM." : "")
                    + (keyHolder ? " Configure the USB hardware key separately after creation."
                        : usbController ? " A drive is only needed later if you choose USB transfer. Copy / Paste uses the host clipboard." : "")
                    + (startsLater ? " The VM stays powered off for hardware setup." : ""),
                createCommands));
            if (machine.NeedsTpm)
            {
                steps.Add(new GuideStep("vTPM setup",
                    "On the Workstation host, prepare " + machine.Name + " before its first boot. Keep the password outside Foundry.",
                    [],
                    new GuideStop("If this VM already exists, verify its configuration before marking it built. Never replace an installed CA to change its disk type.",
                        "It already exists: mark it built", "Stop here"),
                    Acknowledge: machine.Name + " is encrypted and lists a Trusted Platform Module in Hardware.",
                    Instructions: LabVmware.TpmSteps(settings, machine)));
            }
        }

        if (iso != null)
            steps.Add(new GuideStep("Install Windows",
                "In the " + machine.Name + " console, install Windows and VMware Tools before configuring the guest.",
                [], Instructions: LabVmware.IsoInstall(settings, machine, iso)));

        var setup = new List<GuideCommand>();
        if (LabMedia.CheckMlDsaGuest(_project, plan, machine))
        {
            setup.Add(new GuideCommand(GuideActions.Guest(machine, check: true),
                "In " + machine.Name + ": check for ML-DSA (reads only)",
                LabTransfer.MlDsaCheck,
                LabTransfer.MlDsaCheck,
                "If the check says STOP, install " + LabTransfer.MlDsaUpdate + " or later"
                    + (machine.Offline ? "; the Root CA guide carries the update in." : "; copy the .msu in and run " + LabTransfer.InstallUpdateInVmFrom(_project) + ", then restart.")));
        }

        var address = LabCommands.Addresses(plan, LabEnvironment.HostingVmware, initDataDisk: LabWorkspace.UseDataDisk(_project), workDir: folder)?.Lines
            .FirstOrDefault(line => line.AutomationId == "AddressFor-" + machine.Key);
        if (address?.Command is { } addressCommand)
        {
            setup.Add(new GuideCommand(GuideActions.Guest(machine),
                machine.Address is null ? "In " + machine.Name + ": name it" : "In " + machine.Name + ": set its address and name",
                addressCommand,
                addressCommand,
                "Paste in Windows PowerShell as an administrator inside the VM. It restarts as " + machine.Name + "."
                    + (machine.IsClient ? " It needs exactly one connected adapter." : machine.Offline ? "" : " It finds the lab adapter by its fixed MAC address.")));
        }

        steps.Add(new GuideStep(
            "Set it up",
            (iso == null
                ? (machine.NeedsTpm ? "Power on " : "Open ") + machine.Name + " in Workstation. Finish Windows setup and sign in. "
                : "Sign in to " + machine.Name + " after the restart. ")
            + "In the guest, open Windows PowerShell as an administrator. Set the computer name"
            + (machine.Address is null ? "" : " and address") + ". Mark it built after it restarts.",
            setup));

        var window = new ImportObservationWindow("Build " + machine.Name, machine.Name, null, _ => ParseResult<string>.Fail(["Nothing to import."]), askForNote: false) { Owner = this };
        window.AddGuide(steps, "", startPage: reviewed ? 1 : 0);
        AttachGuideDelivery(window, "build-" + machine.Key, "Build " + machine.Name, machine.Name);
        window.UseFinish("Mark " + machine.Name + " built");
        var opened = DateTimeOffset.Now;
        var finished = window.ShowDialog() == true;
        LogGuide(LabActivity.Build, machine.Name, window, opened);
        if (!finished)
        {
            SaveProject();
            StatusText.Text = window.Ending == GuideEnding.Stopped
                ? "Stopped at " + (window.Outcomes.LastOrDefault().Step ?? "the host") + ". " + machine.Name + " is not marked built."
                : machine.Name + " is not marked built.";
            ShowStep(_stepIndex);
            return;
        }

        LabHost.MarkBuilt(_project, machine, DateTimeOffset.Now, existed: window.Ending == GuideEnding.AlreadyDone);
        if (window.Ending == GuideEnding.Finished && !machine.IsClient
            && window.Outcomes.Contains(("Prepare the host", "done")))
        {
            LabHost.MarkPrepared(_project, scriptSha, null, DateTimeOffset.Now);
            _project.HostPrepared!.VmwareChecks[group.Id] = reviewKey;
        }
        SaveProject();
        ShowSaved(machine.Name + " is marked built", "Its name stays. Collect its readiness on Read the servers when you are ready.");
        ShowStep(_stepIndex);
    }
}
