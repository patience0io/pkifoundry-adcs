using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

public partial class MainWindow
{
    // This is an operator guide. Reviewing it never asserts that the template or its clones were built.
    private void OpenVmwareTemplateGuide(LabInventoryPlan plan, IReadOnlyList<MachineGroup> groups, VmwareSettings settings)
    {
        if (_project is null || groups.Count == 0) return;
        var online = LabEnvironment.VmwareOnlineUpdates(_project);
        var mlDsa = groups.Any(g => g.Id == LabMedia.GroupServers) && LabTransfer.NeedsMlDsaUpdate(_project);
        var updates = LabWorkspace.UpdatesFolder(_project);
        var targets = groups.Select(g => (
            Edition: g.Machines[0].Os,
            Path: LabVmware.TemplateFor(settings, g.Machines[0], plan),
            Snapshot: LabVmware.SnapshotFor(settings, g.Machines[0], plan))).ToList();
        var paths = string.Join("\n", targets.Select(t => $"{t.Edition}  ·  {t.Path}"));
        var names = string.Join("\n", targets.Select(t => $"{t.Edition}  ·  {t.Snapshot}"));
        var verify = "Get-FileHash -LiteralPath " + LabHost.Quote(LabMedia.DefaultIso(groups[0])) + " -Algorithm SHA256 | Format-List Path, Hash";
        var check = LabEnvironment.GuestPatchCheckCommand(isClient: false, needsMlDsa: mlDsa);
        const string generalize = """
            & {
                $vm = Get-CimInstance Win32_ComputerSystem -ErrorAction Stop
                if ($vm.PartOfDomain -or $vm.Model -notlike '*VMware*') { throw 'Use a new VMware workgroup reference VM.' }
                if (Get-NetAdapter -ErrorAction Stop | Where-Object Status -eq 'Up') { throw 'Disconnect the reference VM network adapter before Sysprep.' }
                if ((Read-Host "Type the reference VM name $env:COMPUTERNAME to generalize and shut it down") -ne $env:COMPUTERNAME) { throw 'Cancelled.' }
                & "$env:SystemRoot\System32\Sysprep\Sysprep.exe" /generalize /oobe /shutdown
            }
            """;
        var method = online ? "Temporary Internet" : "Offline media";
        var preparationNetwork = online
            ? "VMnet1 can provide host-only access, but it cannot supply Windows Update by itself. Keep the template disconnected until Patch. Use temporary NAT on its one adapter only for updates."
            : "Keep the template disconnected. Transfer verified updates by offline media.";
        var install = new List<(string Title, string Detail)>
        {
            ("Before first boot", "Verify UEFI, Secure Boot, one disconnected adapter and no shared folders. Stay in a workgroup without CA roles, lab credentials or keys."),
            ("Install Windows", "Select CD/DVD > Use ISO image file, choose the verified ISO and enable Connect at power on for the DVD drive. For Core choose the entry without Desktop Experience.\n" + paths),
            ("Mount VMware Tools", LabVmware.MountTools)
        };
        var core = targets.Any(t => t.Edition.EndsWith(" Core", StringComparison.Ordinal));
        var desktop = targets.Any(t => !t.Edition.EndsWith(" Core", StringComparison.Ordinal));
        if (core)
            install.Add(("Server Core", LabVmware.ToolsCore));
        if (desktop)
            install.Add(("Desktop Experience", LabVmware.ToolsDesktop));
        install.Add(("Verify before patching", LabVmware.VerifyTools));
        var patch = new List<(string Title, string Detail)>();
        if (online)
        {
            patch.Add(("Temporary Internet · reference VM only", "In VM > Settings > Network Adapter, switch the existing adapter to NAT and connect it. Enable Connect at power on for restarts. Use automatic guest IPv4 and DNS. Leave the lab VMnet unchanged."));
            if (core)
                patch.Add(("Server Core", "Run SConfig, select 6 (Download and Install Updates), install the current cumulative update and restart. Repeat until current."));
            if (desktop)
                patch.Add(("Desktop Experience", "Open Settings > Windows Update > Check for updates. Install the current cumulative update, restart and check again."));
            patch.Add(("Remove temporary access", "Disconnect the adapter, clear Connect at power on and switch back to Host-only. Keep it disconnected through Sysprep and the snapshot."));
        }
        else
        {
            patch.Add(("Offline media · keep the adapter disconnected", $"On a separate trusted computer, obtain the matching cumulative update and prerequisites. Verify hashes and transfer only those .msu files into {updates} inside the reference VM."));
            patch.Add(("Apply updates", "Install prerequisite checkpoints in order, then the target update. In elevated PowerShell run wusa.exe with the full quoted path to each .msu file. Wait for each installation to finish. Restart when required and after the last update. Remove the media."));
        }
        if (mlDsa)
            patch.Add(("ML-DSA", "Use " + LabTransfer.MlDsaUpdate + " or a later cumulative update and verify provider availability below."));
        var steps = new List<GuideStep>
        {
            new("Media",
                method + " · One reference VM per template. For existing templates, check VMnet and jump to Verify.\n" + paths,
                [new(new GuideAction("SOURCE", "Test-InstallationMedia", GuideKind.Check), "Verify the Windows Server ISO on the source computer", verify, verify,
                    "Replace the example ISO path and compare the hash with the publisher's checksum. "
                    + (online ? "Enable NAT only during Patch." : "Verify and transfer Windows, Tools and update media offline."))]),
            new("VMnet", "Set up this network for the lab VMs. The template can stay detached from it. Build assigns the network to online clones and removes the adapter from offline CAs.", [],
                Instructions:
                [
                    ("Set up " + settings.Vmnet + " for the lab", LabVmware.NetworkSetup(settings, plan)),
                    ("Host access (optional)", LabVmware.HostAdapter(settings, plan)),
                    ("During template preparation", preparationNetwork)
                ]),
            new("Host", "Run the Custom wizard once per edition. Use the name and location shown for each VM. Keep its folder, including any TMP- folder, until every VM is built, and for as long as a linked clone exists.", [],
                Instructions: LabVmware.TemplateWizard(settings, plan), FieldLayout: true),
            new("Install", "Install Windows and VMware Tools on each reference VM before taking its snapshot.", [],
                Instructions: install),
            new("Patch", method + " · Apply updates to each reference VM. Run the check below in elevated Windows PowerShell after restarting.",
                [new(new GuideAction("BUILDER", "Test-WindowsUpdates", GuideKind.Check), "Check updates and pending restart", check, check, "Resolve any STOP result before generalizing.")],
                new GuideStop("If the check reports STOP, correct the problem, restart and check again."),
                Instructions: patch),
            new("Generalize",
                "In each new reference VM, disconnect the installation ISO and any transfer media. Confirm the single Host-only adapter is disconnected and Connect at power on is clear. After patch checks pass, run Sysprep in elevated Windows PowerShell inside the reference VM and wait for shutdown.",
                [new(new GuideAction("BUILDER", "Start-Sysprep"), "Run Sysprep inside the reference VM", generalize, generalize,
                    "This resets machine-specific Windows settings and shuts down the reference VM. Do not boot the parent again.")]),
            new("Snapshot", "Return to Workstation after Sysprep shuts down each reference VM.", [],
                Instructions:
                [
                    ("Check the powered-off parent", "Remove installation and transfer media. Keep one disconnected Host-only adapter with Connect at power on cleared. Do not boot the parent again."),
                    ("Take the snapshot", "Select VM > Snapshot > Take Snapshot. Match each name exactly.\n" + names),
                    ("Keep the template available", "Independent full clones need it only until they are created. Allow space for each copy. Keep the VMX, disks and snapshot unchanged for as long as a linked clone exists.")
                ]),
            new("Verify",
                $"Check the VMX paths and snapshots on the host. Confirm {settings.Vmnet} is host-only with DHCP off. Adjust the vmrun path if needed.",
                targets.Select((t, index) =>
                {
                    var command = LabVmware.HostCheck(settings, t.Path, includeNetwork: index == 0);
                    return new GuideCommand(GuideActions.Host("Test-VMwareTemplate", GuideKind.Check), "Check " + t.Edition + " on the host", command, command,
                        $"Expect True and snapshot {t.Snapshot}. Correct any mismatch before Build.");
                }).ToList(), Instructions: [("Check the lab network", LabVmware.NetworkFields(plan) + "\n" + LabVmware.NetworkReview(settings))])
        };

        const string title = "Prepare VMware Workstation templates";
        var window = new ImportObservationWindow(title, "Workstation host and reference VMs", null,
            _ => ParseResult<string>.Fail(["Nothing to import."]), askForNote: false) { Owner = this };
        window.AddGuide(steps, "");
        AttachGuideDelivery(window, "prepare-vmware", title, "Workstation host and reference VMs");
        window.UseFinish("Done reviewing guide");
        var opened = DateTimeOffset.Now;
        window.ShowDialog();
        LogGuide("prepare", "VMware Workstation host", window, opened);
        SaveProject();
    }
}
