using System.Diagnostics;
using System.IO;
using System.Windows.Automation;

var root = RepoRoot();
var checkKeys = args.Contains("--hardened");
var checkStandard = args.Contains("--ca-cards");
var checkPreflight = args.Contains("--preflight");
var checkEvidence = args.Contains("--key-evidence");
var exe = args.Length > 0 && !args[0].StartsWith("--")
    ? args[0]
    : Path.Combine(root, "src", "PkiFoundryAdcs.Desktop", "bin", "Release", "net10.0-windows", "PkiFoundryAdcs.exe");
if (!File.Exists(exe))
    throw new Exception("Build the Release desktop app before the UI check. Missing " + exe);

// The app inherits this, so the check's labs go to a folder of their own and never fill the person's lab list.
var projects = Path.Combine(Path.GetTempPath(), "foundry-uicheck-" + Guid.NewGuid().ToString("n"));
Environment.SetEnvironmentVariable("FOUNDRY_LABS_DIR", projects);
// A saved page scale must not change this check. 1 is 100%.
Environment.SetEnvironmentVariable("FOUNDRY_UI_SCALE", "1");
// Sizes below are WPF units. This process has to see the window's real pixels to scale them.
Shots.SetProcessDPIAware();
var airGapVmware = args.Contains("--vmware-airgap");
var vtpmVmware = args.Contains("--vmware-vtpm");
var checkNotes = args.Contains("--notes");
var checkOwn = args.Contains("--own");
var checkCeremony = args.Contains("--ceremony");
var checkProduction = args.Contains("--production");
var checkSecondLab = args.Contains("--second-lab");
var provisioning = checkCeremony || checkProduction || vtpmVmware || airGapVmware || checkNotes || checkOwn || args.Contains("--vmware") || args.Contains("--hyperv");
if (checkPreflight || checkEvidence || provisioning || checkSecondLab)
{
    // Use the matching configuration even when CI overrides BaseOutputPath.
    var relative = Path.GetRelativePath(Path.Combine(root, "tests", "PkiFoundryAdcs.UiCheck"), AppContext.BaseDirectory);
    var seed = Path.GetFullPath(Path.Combine(root, "tests", "PkiFoundryAdcs.Domain.Tests", relative, "..", "net10.0", "PkiFoundryAdcs.Domain.Tests.exe"));
    var mode = checkSecondLab ? "--home-ui" : checkCeremony || checkProduction ? "--ceremony-ui" : checkOwn ? "--own-ui" : vtpmVmware ? "--vmware-vtpm" : airGapVmware ? "--vmware-airgap" : provisioning ? args.Contains("--vmware") ? "--vmware-ui" : "--hyperv-ui"
        : checkEvidence ? "--key-evidence-ui" : "--preflight-ui";
    using var setup = Process.Start(new ProcessStartInfo(seed, mode) { UseShellExecute = false, CreateNoWindow = true })!;
    setup.WaitForExit();
    if (setup.ExitCode != 0) throw new Exception("Could not prepare the temporary lab.");
}
using var process = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true })
    ?? throw new Exception("The desktop app did not start.");

try
{
    // The app opens on the Welcome Gate (Assess vs. Design & Build). Verify both hero cards, then enter Design & Build.
    var window = WaitFor(() => FindMain(process.Id), "main window");
    AcceptFirstLaunchIfShown(process.Id);
    _ = WaitFor(() => FindById(process.Id, "WelcomeDesignBuild"), "the welcome gate");
    _ = ById(window, "WelcomeAssess");
    _ = ById(window, "LicenseLink");
    Click(ById(window, "WelcomeDesignBuild"));

    // Home screen: the ready-made labs under Explore PKI, and Design my lab. No lab is saved yet, so there
    // is nothing to continue.
    _ = WaitFor(() => FindById(process.Id, "Scenario-first-ca"), "the home screen");
    if (provisioning)
    {
        var vmware = vtpmVmware || airGapVmware || args.Contains("--vmware");
        var module = vmware ? "lab-vms-vmware" : "lab-vms";
        AutomationElement Field(string id) => WaitFor(() => FindById(process.Id, id), id);
        AutomationElement Guide() => WaitFor(() => FindPreview(process.Id), "guide");
        void Next() => Click(ById(Guide(), "GuideNext"));
        void RequireInstructionsOnly()
        {
            var guide = Guide();
            foreach (var id in new[] { "GuideDeliveryCopyPaste", "GuideDeliveryOffline", "GuideGenerated" })
                if (guide.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id)) != null)
                    throw new Exception("Unexpected " + id + " on an instruction page");
            if (ReadText(ById(guide, "FooterText")).Contains("paste", StringComparison.OrdinalIgnoreCase))
                throw new Exception("Unexpected paste prompt on an instruction page");
        }
        void Close()
        {
            Click(ById(Guide(), "CancelImportButton"));
            WaitFor(() => FindPreview(process.Id) == null ? FindMain(process.Id) : null, "closed guide");
        }
        Click(Field("RecentOpen-0"));
        if (checkCeremony)
        {
            CheckCeremony(process.Id, Field, Guide);
            Console.WriteLine("PASS a root key ceremony rehearsal opens alone, seals only its key steps and says it was not witnessed");
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
            return 0;
        }
        if (checkProduction)
        {
            CheckProduction(process.Id, projects, Field);
            Console.WriteLine("PASS an intended design is kept, compared with the lab and written as a pack that is never replaced");
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
            return 0;
        }
        if (checkOwn)
        {
            CheckOwn(process.Id, Field);
            Console.WriteLine("PASS own servers, network and domain reach the CA steps with no planned address and no false record");
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
            return 0;
        }
        Click(Field("Step-" + module));
        WaitForText(() => RequireMain(process.Id), "JourneyStatus-" + module, "Active");
        if (checkNotes)
        {
            CheckNotes(process.Id, projects, Field, Guide);
            Console.WriteLine("PASS notes on waiting, open and recorded steps, in a guide, in the designer and in the report");
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
            return 0;
        }
        if (vtpmVmware)
        {
            Click(Field("ConfirmInventory"));
            Click(Field("BuildFor-root-ca"));
            Click(ById(Guide(), "GuideDeliveryCopyPaste"));
            Next();
            WaitForText(Guide, "GuideCommand-2-1", "-VtpmVmName LAB-ROOTCA01");
            if (ReadText(ById(Guide(), "GuideCommand-2-1")).Contains("-Start")) throw new Exception("Root auto-starts");
            Click(ById(Guide(), "GuideDeliveryOffline"));
            WaitForText(Guide, "GuideGenerated", "LAB-ROOTCA01");
            var index = Directory.GetFiles(projects, "00-README.txt", SearchOption.AllDirectories).Single();
            var rootDirections = File.ReadAllText(index);
            if (!rootDirections.Contains("Access Control > Encrypt") || !rootDirections.Contains("Hardware > Add > Trusted Platform Module")
                || rootDirections.Contains("Start-LAB-ROOTCA01.ps1")) throw new Exception("Unsafe manual vTPM sequence");
            Next();
            WaitForText(Guide, "GuideInstruction-3-1", "LAB-ROOTCA01.vmx");
            WaitForText(Guide, "GuideInstruction-3-2", "Access Control > Encrypt");
            WaitForText(Guide, "GuideInstruction-3-3", "Hardware > Add > Trusted Platform Module");
            if (ById(Guide(), "GuideNext").Current.IsEnabled || ById(Guide(), "GuideAlreadyDone").Current.IsEnabled)
                throw new Exception("Missing vTPM confirmation");
            RequireInstructionsOnly();
            Snap(Guide(), "workstation-vtpm");
            Toggle(ById(Guide(), "GuideAck-3"));
            Next();
            WaitForText(Guide, "SubtitleText", "Power on LAB-ROOTCA01");
            WaitForText(Guide, "GuideGenerated", "LAB-ROOTCA01");
            Close();
            ParseTransferScripts(projects);
            Console.WriteLine("PASS VMware powered-off Hardened root, manual package and guided encryption and vTPM setup");
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
            return 0;
        }
        if (!vmware)
        {
            if (FindById(process.Id, "HostIncludeDataDisk") != null) throw new Exception("A new lab offers the D: data disk");
            Click(Field("HostSave"));
        }
        else
        {
            if (airGapVmware)
            {
                WaitForText(() => RequireMain(process.Id), "DataDriveNotice", "Foundry adds no data disk");
                Snap(RequireMain(process.Id), "data-drive-notice");
                Click(Field("DataDriveKeep"));
                WaitFor(() => FindById(process.Id, "DataDriveNotice") == null ? FindMain(process.Id) : null, "settled D: notice");
            }
            if (Field("VmwarePatchOnline").Current.IsEnabled == airGapVmware)
                throw new Exception("Internet patch selection did not respect connectivity.");
            if (!airGapVmware) Click(Field("VmwarePatchOffline"));
            Click(Field("PrepOpenVmwareGuide"));
            Click(ById(Guide(), "GuideStep-5"));
            WaitForText(Guide, "GuideInstruction-5-2", "wusa.exe");
            Snap(Guide(), "workstation-offline");
            Close();
            if (airGapVmware)
            {
                Snap(RequireMain(process.Id), "workstation-airgap");
                Click(Field("VmwareHostChange"));
                Click(Field("VmwareMedia-servers-iso"));
                Click(Field("VmwareHostSave"));
                Click(Field("ConfirmInventory"));
                Click(Field("BuildFor-root-ca"));
                Next();
                WaitForText(Guide, "GuideCommand-2-1", "-IsoPath");
                Next();
                WaitForText(Guide, "GuideInstruction-3-2", "no network adapter");
                WaitForText(Guide, "GuideInstruction-3-4", "Exit SConfig");
                RequireInstructionsOnly();
                Snap(Guide(), "workstation-root-iso");
                Next();
                _ = ById(Guide(), "GuideDeliveryOffline");
                Close();
                Console.WriteLine("PASS VMware air-gapped selection, offline guide and Server Core ISO installation");
                process.Kill(entireProcessTree: true);
                process.WaitForExit();
                return 0;
            }
            Click(Field("VmwarePatchOnline"));
            Click(Field("VmwareHostChange"));
            SetText(Field("VmwareSnapshotBox"), "Lab-Verified-Snapshot");
            Click(Field("VmwareHostSave"));
            RequireCollapsed(Field("VmwareNetworkHelp"));
            WaitForText(() => RequireMain(process.Id), "VmwareVmnet", "255.255.255.0");
        }
        RequireCollapsed(Field("PrepExpander"));
        Snap(RequireMain(process.Id), module + "-prep");
        Click(Field(vmware ? "PrepOpenVmwareGuide" : "PrepOpenGuide"));
        WaitForText(Guide, "GuideCommand-1-1", "Get-FileHash");
        Snap(Guide(), module + "-media");
        Click(ById(Guide(), "GuideDeliveryOffline"));
        WaitForText(Guide, "GuideCommand-1-1", "Test-InstallationMedia.ps1");
        Click(ById(Guide(), "GuideDeliveryCopyPaste"));
        WaitForText(Guide, "GuideCommand-1-1", "Get-FileHash");
        if (vmware)
        {
            Next();
            WaitForText(Guide, "GuideInstruction-2-1", "Subnet IP 10.10.10.0");
            WaitForText(Guide, "GuideInstruction-2-2", "10.10.10.1");
            WaitForText(Guide, "GuideInstruction-2-3", "VMnet1 ");
            RequireInstructionsOnly();
            Snap(Guide(), "workstation-settings");
            Next();
            WaitForText(Guide, "GuideInstruction-3-3", @"D:\VMware\TMP-WS2025-Core");
            WaitForText(Guide, "GuideInstruction-3-4", @"D:\VMware\TMP-WS2025-Desktop");
            WaitForText(Guide, "GuideInstruction-3-5", "Secure Boot");
            WaitForText(Guide, "GuideInstruction-3-8", "Use host-only networking");
            WaitForText(Guide, "GuideInstruction-3-9", "LSI Logic SAS");
            WaitForText(Guide, "GuideInstruction-3-10", "NVMe");
            WaitForText(Guide, "GuideInstruction-3-11", "Create a new virtual disk");
            WaitForText(Guide, "GuideInstruction-3-12", "60 GB");
            WaitForText(Guide, "GuideInstruction-3-14", "clear Connect at power on");
            RequireInstructionsOnly();
            Snap(Guide(), "workstation-wizard");
            Next();
            WaitForText(Guide, "GuideInstruction-4-2", "Use ISO image file");
            WaitForText(Guide, "GuideInstruction-4-3", "VM > Install VMware Tools");
            WaitForText(Guide, "GuideInstruction-4-4", "setup64.exe");
            WaitForText(Guide, "GuideInstruction-4-5", "AutoPlay");
            WaitForText(Guide, "GuideInstruction-4-6", "Get-Service VMTools");
            RequireInstructionsOnly();
            Snap(Guide(), "workstation-install");
            Next();
            WaitForText(Guide, "GuideCommand-5-1", "Get-Date");
            WaitForText(Guide, "GuideInstruction-5-1", "NAT");
            WaitForText(Guide, "GuideInstruction-5-4", "Disconnect");
            Snap(Guide(), "workstation-online");
            Next();
            WaitForText(Guide, "GuideCommand-6-1", "/generalize /oobe /shutdown");
            Next();
            WaitForText(Guide, "GuideInstruction-7-2", "Lab-Verified-Snapshot");
            RequireInstructionsOnly();
            Snap(Guide(), "workstation-snapshot");
            Next();
            WaitForText(Guide, "GuideCommand-8-1", "listSnapshots");
            WaitForText(Guide, "GuideCommand-8-2", "TMP-WS2025-Desktop");
            WaitForText(Guide, "GuideInstruction-8-1", "Subnet mask 255.255.255.0");
            WaitForText(Guide, "GuideCommand-8-1", "vmnetnat.conf");
            WaitForText(Guide, "GuideInstruction-8-1", "CONFIRM VMnet10");
            Snap(Guide(), "workstation-verify");
        }
        Close();
        if (!vmware)
        {
            Click(Field("PrepValidate"));
            // Both parents are required. The optional ML-DSA patch stays unchecked.
            WaitForText(Guide, "GuideCommand-1-3", "Get-VHD");
            Toggle(ById(Guide(), "ConfirmCommand-1-3"));
            if (ById(Guide(), "ConfirmImportButton").Current.IsEnabled) throw new Exception("Client validation was skipped");
            Toggle(ById(Guide(), "ConfirmCommand-1-4"));
            Click(ById(Guide(), "ConfirmImportButton"));
            WaitFor(() => FindPreview(process.Id) == null ? FindMain(process.Id) : null, "recorded VHDX confirmation");
        }
        Click(Field("ConfirmInventory"));
        RequireCollapsed(Field("EnvironmentPrepCollapse"));
        RequireCollapsed(Field("ConfirmCardCollapse"));
        RequireCollapsed(Field(vmware ? "VmwareHostCollapse" : "HostCardCollapse"));
        Snap(RequireMain(process.Id), module + "-compact");
        Click(Field("BuildFor-dc"));
        WaitForText(Guide, "GuideCommand-1-1", vmware ? "listSnapshots" : "Get-VM");
        Click(ById(Guide(), "GuideDeliveryOffline"));
        WaitForText(Guide, "GuideCommand-1-1", vmware ? "Test-VMwareTemplate.ps1" : "Test-HyperVHost.ps1");
        WaitForText(Guide, "GuideCommand-1-2", "Included in Support");
        var readme = Directory.EnumerateFiles(projects, "00-README.txt", SearchOption.AllDirectories)
            .Single(path => path.Contains("Build-LAB-DC01", StringComparison.OrdinalIgnoreCase));
        var package = Path.GetDirectoryName(readme)!;
        var host = Path.Combine(package, "HOST");
        var guest = Path.Combine(package, "GUEST-LAB-DC01");
        var dep = vmware ? "New-LabVmwareVms.ps1" : "New-LabHyperVVms.ps1";
        if (!File.Exists(Path.Combine(host, "Support", dep)) || Directory.GetFiles(host, "01-02-*.ps1").Length != 0
            || !File.ReadAllText(Path.Combine(host, "02-01-New-LAB-DC01.ps1")).Contains("$PSScriptRoot")
            || Directory.GetFiles(guest, "*Set-NetworkAndComputerName.ps1").Length != 1
            || !File.ReadAllText(readme).Contains("SHA-256"))
            throw new Exception("Invalid host and guest manual transfer package");
        var directions = File.ReadAllText(readme);
        if (directions.Contains("Type or paste into the console") || directions.Contains("Turn on View > Enhanced session"))
            throw new Exception("Manual build still instructs the operator to paste commands.");
        WaitForText(Guide, "GuideRevision", Path.GetFileName(package));
        Snap(Guide(), module + "-transfer");
        Click(ById(Guide(), "GuideStep-3"));
        WaitForText(Guide, "FooterText", "Return to step 1");
        if (ById(Guide(), "ConfirmImportButton").Current.IsEnabled) throw new Exception("Direct navigation bypassed host review");
        Click(ById(Guide(), "GuideStep-1"));
        RequireCollapsed(ById(Guide(), "GuideInspect-1-1"), true);
        WaitForText(Guide, "GuideFullPlaintext-1-1", "# Run on: HOST");
        Click(ById(Guide(), "GuideDeliveryCopyPaste"));
        WaitForText(Guide, "GuideCommand-1-1", vmware ? "listSnapshots" : "Get-VM");
        if (!vmware)
        {
            WaitForText(Guide, "GuideCommand-1-4", "Update-LabTemplate.ps1");
            RequireCollapsed(ById(Guide(), "GuideDone-1-5"));
        }
        Next();
        string? plannedMac = null;
        if (vmware)
        {
            WaitForText(Guide, "GuideCommand-2-1", "=00:50:56:");
            var create = ReadText(ById(Guide(), "GuideCommand-2-1"));
            plannedMac = System.Text.RegularExpressions.Regex.Match(create, "00:50:56:[0-3][0-9A-F](:[0-9A-F]{2}){2}").Value;
            if (plannedMac.Length == 0 || plannedMac.StartsWith("00:50:56:3A:"))
                throw new Exception("Missing project-specific VM MAC in " + create);
        }
        Next();
        if (plannedMac != null) WaitForText(Guide, "GuideCommand-3-1", "Expected one adapter with MAC " + plannedMac.Replace(':', '-'));
        Click(ById(Guide(), "ConfirmImportButton"));
        RequireCollapsed(Field("BuiltMachines"));
        Click(Field("BuildFor-pki-web"));
        if (vmware) WaitForText(Guide, "GuideCommand-2-1", "New-LabVmwareVms.ps1");
        else WaitForText(Guide, "GuideCommand-1-1", "LAB-PKIWEB01");
        Close();
        if (!vmware)
        {
            Click(Field("BuildFor-client"));
            Click(ById(Guide(), "GuideStep-3"));
            WaitForText(Guide, "GuideInstruction-3-1", "Domain join instead");
            WaitForText(Guide, "GuideCommand-3-1", "vmconnect.exe");
            Snap(Guide(), "hyperv-client-account");
            Close();
        }
        if (vmware)
        {
            Click(Field("BuildFor-client"));
            _ = WaitFor(() => FindById(process.Id, "GuideAck-1"), "Windows 11 encryption and TPM confirmation");
            WaitForText(Guide, "GuideInstruction-1-3", @"D:\VMware\Lab\LAB-CL01");
            WaitForText(Guide, "GuideInstruction-1-7", "Trusted Platform Module");
            WaitForText(Guide, "GuideInstruction-1-8", "VMnet10");
            WaitForText(Guide, "GuideInstruction-1-9", "Windows11.iso");
            RequireInstructionsOnly();
            Snap(Guide(), "workstation-client-iso");
            if (ById(Guide(), "GuideAlreadyDone").Current.IsEnabled || ById(Guide(), "GuideNext").Current.IsEnabled)
                throw new Exception("Existing VM bypassed TPM confirmation");
            Click(ById(Guide(), "GuideSkip"));
            WaitForText(Guide, "GuideInstruction-2-1", "Windows11.iso");
            WaitForText(Guide, "GuideInstruction-2-3", "Domain join instead");
            WaitForText(Guide, "GuideInstruction-2-5", "AutoPlay");
            RequireInstructionsOnly();
            Snap(Guide(), "workstation-client-install");
            Next();
            WaitForText(Guide, "FooterText", "Return to step 1");
            if (ById(Guide(), "ConfirmImportButton").Current.IsEnabled) throw new Exception("Skipped TPM confirmation");
            Click(ById(Guide(), "GuideStep-1"));
            Toggle(ById(Guide(), "GuideAck-1"));
            if (!ById(Guide(), "GuideAlreadyDone").Current.IsEnabled) throw new Exception("Confirmed VM still blocked");
            Next();
            Next();
            WaitForText(Guide, "GuideCommand-3-1", "Rename-Computer");
            Click(ById(Guide(), "GuideDeliveryOffline"));
            WaitForText(Guide, "GuideCommand-3-1", "03-01-Set-NetworkAndComputerName.ps1");
            var clientIndex = Directory.EnumerateFiles(projects, "00-README.txt", SearchOption.AllDirectories)
                .Single(path => path.Contains("Build-LAB-CL01", StringComparison.OrdinalIgnoreCase));
            var clientSteps = File.ReadAllText(clientIndex);
            if (!clientSteps.Contains("Windows11.iso") || !clientSteps.Contains("Install VMware Tools") || !clientSteps.Contains("Domain join instead"))
                throw new Exception("Manual client package omitted ISO instructions");
            Click(ById(Guide(), "GuideStep-1"));
            RequireInstructionsOnly();
            Click(ById(Guide(), "GuideStep-3"));
            Click(ById(Guide(), "GuideDeliveryCopyPaste"));
            WaitForText(Guide, "GuideCommand-3-1", "Rename-Computer");
            Close();
            if (!Field("Pipeline-LAB-CL01-1").Current.Name.StartsWith("Create")
                || !Field("Pipeline-LAB-CL01-2").Current.Name.StartsWith("Install"))
                throw new Exception("Windows 11 progress does not match the manual wizard");
        }
        Click(Field("RecordContinueButton"));
        Click(Field("ImportFor-domain-controller"));
        WaitForText(Guide, vmware ? "GuideCommand-1-1" : "GuideCommand-1-2", "lines of Get-LabServerReadiness.ps1");
        Click(ById(Guide(), "GuideDeliveryOffline"));
        WaitForText(Guide, "GuideGenerated", "readiness");
        var dcReadiness = Directory.EnumerateFiles(projects, "*-Get-ServerReadiness.ps1", SearchOption.AllDirectories)
            .Single(path => path.Contains("Check-LAB-DC01", StringComparison.OrdinalIgnoreCase));
        if (File.ReadAllText(dcReadiness).Contains("Set-Clipboard"))
            throw new Exception("Manual readiness still requires a shared clipboard.");
        Click(ById(Guide(), "GuideNext"));
        Click(ById(Guide(), "GuideNext"));
        var importMode = WaitFor(() => FindById(process.Id, "ImportModeFile"), "file import mode");
        if (!((SelectionItemPattern)importMode.GetCurrentPattern(SelectionItemPattern.Pattern)).Current.IsSelected)
            throw new Exception("Manual readiness should default to choosing a file.");
        Close();
        Click(Field("ImportFor-root-ca"));
        Click(ById(Guide(), "GuideDeliveryOffline"));
        WaitForText(Guide, "GuideGenerated", "readiness");
        var rootIndex = Directory.EnumerateFiles(projects, "00-README.txt", SearchOption.AllDirectories)
            .Single(path => path.Contains("Check-LAB-ROOTCA01", StringComparison.OrdinalIgnoreCase));
        var manifest = File.ReadAllText(rootIndex);
        if (!manifest.Contains("OFFLINE-LAB-ROOTCA01") || !manifest.Contains("Get-ServerReadiness.ps1"))
            throw new Exception("Missing offline readiness actions");
        var rootFiles = Directory.EnumerateFiles(Path.GetDirectoryName(rootIndex)!, "*.ps1", SearchOption.AllDirectories);
        if (!rootFiles.Any(path => File.ReadAllText(path).Contains("Verified Get-LabServerReadiness.ps1 SHA-256")))
            throw new Exception("Root readiness does not verify the received collector");
        if (rootFiles.Where(path => !path.Contains("\\Support\\")).Any(path => File.ReadAllText(path).Contains("Set-Clipboard")))
            throw new Exception("Manual evidence handoff depends on a clipboard.");
        Snap(Guide(), module + "-offline-readiness");
        if (vmware)
        {
            Click(ById(Guide(), "GuideDeliveryCopyPaste"));
            WaitForText(Guide, "SubtitleText", "Guest Isolation");
            WaitForText(Guide, "GuideCommand-1-1", "Get-LabServerReadiness.ps1");
        }
        Close();
        ParseTransferScripts(projects);
        Console.WriteLine("PASS " + module + " template guide, compact preparation and build, manual packages, host review and guest readiness");
        process.Kill(entireProcessTree: true);
        process.WaitForExit();
        return 0;
    }
    if (checkEvidence)
    {
        const string module = "lab-root-ca";
        AutomationElement MainField(string id) => WaitFor(() => FindById(process.Id, id), id);
        AutomationElement DialogField(string id) => WaitFor(() => FindOwned(process.Id, id), id);
        void OpenKeyPanel()
        {
            var section = MainField("InstalledKey-" + module);
            var pattern = (ExpandCollapsePattern)section.GetCurrentPattern(ExpandCollapsePattern.Pattern);
            if (pattern.Current.ExpandCollapseState == ExpandCollapseState.Collapsed) pattern.Expand();
        }
        void ApplyEvidence()
        {
            Click(DialogField("ApplyKeys"));
            WaitFor(() => FindOwned(process.Id, "ApplyKeys") == null ? FindMain(process.Id) : null, "saved key evidence");
            OpenKeyPanel();
        }
        Click(MainField("RecentOpen-0"));
        Click(MainField("Step-" + module));
        OpenKeyPanel();
        Click(MainField("CheckRoot-" + module));
        SetText(DialogField("RootObservation"), Path.Combine(projects, "observation.json"));
        SetText(DialogField("RootEvent"), Path.Combine(projects, "root.json"));
        ((TogglePattern)DialogField("RootWitnessed").GetCurrentPattern(TogglePattern.Pattern)).Toggle();
        SetText(DialogField("RootOperator"), "Operator");
        SetText(DialogField("RootWitness"), "Witness");
        ApplyEvidence();
        foreach (var control in new[] { "Custody", "Generation", "Export" })
        {
            Click(MainField("ReviewKey-" + module + "-" + control));
            SetText(DialogField("KeyReviewer"), "Operator");
            SetText(DialogField("KeyProofReference"), "TestProof");
            if (control == "Generation")
            {
                ChooseOption(DialogField("KeyProofKind"), "Provider creation record and matched ceremony");
                SetText(DialogField("KeyWitness"), "Witness");
            }
            void Confirm(string id) => ((TogglePattern)DialogField(id).GetCurrentPattern(TogglePattern.Pattern)).Toggle();
            Confirm("KeyMatched");
            if (control == "Generation") Confirm("KeyCreated");
            if (control == "Export") Confirm("KeyHistory");
            ApplyEvidence();
            WaitForText(() => RequireMain(process.Id), "KeyStatus-" + module + "-" + control, "Verified");
        }
        Console.WriteLine("PASS Simulated root observation, installation event and independent custody, generation and export reviews");
        process.Kill(entireProcessTree: true);
        process.WaitForExit();
        return 0;
    }
    if (checkPreflight)
    {
        Click(WaitFor(() => FindById(process.Id, "RecentOpen-0"), "the simulated lab"));
        foreach (var module in new[] { "lab-root-ca", "lab-root-ca-2", "lab-root-ca-3" })
        {
            Click(WaitFor(() => FindById(process.Id, "Step-" + module), module));
            var released = module == "lab-root-ca";
            WaitForText(() => RequireMain(process.Id), "PreflightStatus-" + module, released ? "released" : "blocked");
            if (released)
            {
                Click(ById(RequireMain(process.Id), "ManualSteps"));
                Click(WaitFor(() => FindById(process.Id, "CodeSummary-Step-" + module), "script summary"));
                WaitFor(() => FindOwned(process.Id, "CodeSummaryPoint-0"), "script explanation");
                Snap(WaitFor(() => FindOwned(process.Id, "CodeSummaryDialog"), "script summary window"), "help-script");
                Click(WaitFor(() => FindOwned(process.Id, "CodeSummaryClose"), "return to CA preflight"));
                WaitFor(() => FindOwned(process.Id, "CodeSummaryDialog") == null ? FindMain(process.Id) : null, "close script explanation");
                Click(ById(RequireMain(process.Id), "CaInstallFor-" + module));
                AutomationElement Guide() => WaitFor(() => FindPreview(process.Id), "released root guide");
                Click(ById(Guide(), "GuideDeliveryOffline"));
                WaitForText(Guide, "GuideGenerated", "Install");
                var index = Directory.EnumerateFiles(projects, "00-README.txt", SearchOption.AllDirectories)
                    .Single(path => path.Contains("05-CertificationAuthorities") && File.ReadAllText(path).Contains("Install-RootCA.ps1"));
                var scripts = Directory.GetFiles(Path.GetDirectoryName(index)!, "*.ps1", SearchOption.AllDirectories);
                string Runner(string name) => scripts.SingleOrDefault(p => p.EndsWith("-" + name + ".ps1", StringComparison.Ordinal))
                    ?? throw new Exception("Missing " + name + " in " + string.Join(", ", scripts.Select(Path.GetFileName)));
                var evidence = Runner("Get-CAKeyEvidence");
                if (!File.ReadAllText(evidence).Contains("Verified Get-LabCaKeyEvidence.ps1 SHA-256")
                    || !File.ReadAllText(Runner("Install-RootCA")).Contains("Verified New-LabRootCa.ps1 SHA-256")
                    || !File.ReadAllText(Runner("Receive-CeremonyEvidence")).Contains("Get-FileHash")
                    || !File.ReadAllText(Runner("Export-CeremonyEvidence")).Contains("ca-root-")
                    || string.CompareOrdinal(Path.GetFileName(evidence), Path.GetFileName(Runner("Stop-CeremonyRecord"))) >= 0)
                    throw new Exception("Missing or misplaced root ceremony evidence");
                Snap(Guide(), "released-root-transfer");
                Click(ById(Guide(), "CancelImportButton"));
                WaitFor(() => FindPreview(process.Id) == null ? FindMain(process.Id) : null, "closed root guide");
                ParseTransferScripts(projects);
            }
            var policy = ById(RequireMain(process.Id), "HardenedPolicyPanel");
            var pattern = (ExpandCollapsePattern)policy.GetCurrentPattern(ExpandCollapsePattern.Pattern);
            pattern.Expand();
            WaitForText(() => RequireMain(process.Id), "HardenedAssessment", "Compatibility");
            pattern.Collapse();
            if (ById(RequireMain(process.Id), "CaInstallFor-" + module).Current.IsEnabled != released)
                throw new Exception("Unexpected install control for " + module);
        }
        Console.WriteLine("PASS CA preflight enables only the reviewed root");
        process.Kill(entireProcessTree: true);
        process.WaitForExit();
        return 0;
    }
    // The guide has four pages, from Goal to Review.
    void WalkSetup()
    {
        foreach (var page in new[] { "Goal", "Have", "Design" })
        {
            WaitFor(() => FindById(process.Id, "Setup-" + page) is { } chip && chip.Current.HelpText == "Open" ? chip : null, page);
            Click(ById(RequireMain(process.Id), "SetupNext"));
        }
        Click(WaitFor(() => FindById(process.Id, "DesignerContinue"), "review"));
    }
    if (args.Contains("--guided"))
    {
        AutomationElement Field(string id) => WaitFor(() => FindById(process.Id, id), id);
        AutomationElement Open(string page) => WaitFor(() => FindById(process.Id, "Setup-" + page) is { } chip && chip.Current.HelpText == "Open" ? chip : null, page + " open");
        int Number(string id) => int.Parse(System.Text.RegularExpressions.Regex.Match(ReadText(Field(id)), @"\d+").Value, System.Globalization.CultureInfo.InvariantCulture);
        // The panel, the footer and the stopping points count the same planned steps.
        void Review(string goal, string shot)
        {
            Open("Review");
            var stops = new[] { "Foundation", "Chain", "Operations", "Hardening", "UseCases" }
                .Select(id => FindById(process.Id, "StopRow-" + id)).OfType<AutomationElement>().Select(ReadText)
                .Select(text => System.Text.RegularExpressions.Regex.Match(text, @"(\d+) steps?")).Where(match => match.Success)
                .Sum(match => int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));
            var shown = System.Text.RegularExpressions.Regex.Match(ReadText(Field("SummarySteps")), @"(\d+) guided steps").Groups[1].Value;
            if (stops == 0 || stops != Number("PlanSteps") || shown != stops.ToString(System.Globalization.CultureInfo.InvariantCulture))
                throw new Exception($"{goal}: the stopping points hold {stops} steps, the panel says {ReadText(Field("PlanSteps"))} and the footer {shown}.");
            Snap(RequireMain(process.Id), shot);
        }

        if (CanSize(process.Id, 1280, 860)) SizeWindow(process.Id, 1280, 860);
        Click(Field("Scenario-integrated-pqc"));
        Click(Field("ScenarioStart"));
        Open("Goal");
        WaitForHelp(process.Id, "Goal-try", "Selected");
        WaitForHelp(process.Id, "Start-integrated-pqc", "Selected");
        Field("PlanFirstStop");
        Snap(RequireMain(process.Id), "goal");
        // Notes take the plan's place while they are open.
        Toggle(Field("DesignNotesButton"));
        SetText(Field("NotesBox"), "Ask who holds the root key.");
        Click(Field("NotesAdd"));
        WaitForText(() => RequireMain(process.Id), "NotesText-1", "Ask who holds the root key.");
        WaitGone(process.Id, "PlanSteps");
        Snap(RequireMain(process.Id), "setup");
        Toggle(Field("DesignNotesButton"));
        Field("PlanSteps");

        // Pages open in any order. What the person has changes the plan.
        Click(Field("Setup-Review"));
        Review("try one thing", "review-try");
        Click(Field("Setup-Have"));
        Open("Have");
        var machinesBefore = Number("PlanMachines");
        Snap(RequireMain(process.Id), "have");
        Click(Field("Directory-Existing"));
        Click(Field("Have-running"));
        WaitForHelp(process.Id, "Have-running", "Selected");
        WaitForText(() => RequireMain(process.Id), "PlanMachines", "you have running");
        WaitForText(() => RequireMain(process.Id), "PlanSteps", "1 in place already");
        if (Number("PlanMachines") >= machinesBefore) throw new Exception("An existing domain still plans its domain controller.");
        Toggle(Field("HaveJoined"));
        WaitForText(() => RequireMain(process.Id), "PlanSteps", "2 in place already");
        // A missing DNS server stops this page, not the last one.
        Click(Field("SetupNext"));
        WaitForText(() => RequireMain(process.Id), "SetupProblem", "DNS server");
        Open("Have");
        SetText(Field("SetupField-lab-network"), "10.34.10.0/24");
        SetText(Field("SetupField-lab-existing-dns"), "10.34.10.200");
        WaitGone(process.Id, "SetupProblem");
        Snap(RequireMain(process.Id), "existing");
        Click(Field("Addresses-own"));
        WaitFor(() => FindById(process.Id, "SetupField-lab-network") is null ? FindById(process.Id, "Addresses-planned") : null, "no subnet on the person's network");
        Snap(RequireMain(process.Id), "existing-own");
        Click(Field("Addresses-planned"));
        Field("SetupField-lab-network");
        Click(Field("SetupNext"));
        Open("Design");
        Click(Field("SetupChange-keys"));
        Field("Crypto-pqc");
        Snap(RequireMain(process.Id), "design-keys");
        Click(Field("SetupToggle"));
        Field("Architecture-standard");
        Click(Field("SetupToggle"));
        Open("Design");
        Click(Field("SetupBack"));
        if (((ValuePattern)Field("SetupField-lab-existing-dns").GetCurrentPattern(ValuePattern.Pattern)).Current.Value != "10.34.10.200")
            throw new Exception("Directory selection lost.");

        // Each goal reaches Review in four pages. A ceremony needs no domain, and what the person has stays.
        Click(Field("Setup-Goal"));
        Click(Field("Goal-ceremony"));
        WaitForHelp(process.Id, "Goal-ceremony", "Selected");
        WaitForText(() => RequireMain(process.Id), "PlanMachines", "1 machine you have running");
        Snap(RequireMain(process.Id), "goal-ceremony");
        Click(Field("SetupNext"));
        Open("Have");
        if (FindById(process.Id, "Directory-Existing") is not null) throw new Exception("A ceremony asks for a domain.");
        Click(Field("SetupNext"));
        Open("Design");
        Click(Field("SetupNext"));
        Review("ceremony", "review-ceremony");
        WaitForText(() => RequireMain(process.Id), "StopRow-Chain", "Ceremony");
        Click(Field("Setup-Goal"));
        Click(Field("Goal-production"));
        WaitForHelp(process.Id, "Goal-production", "Selected");
        WaitForText(() => RequireMain(process.Id), "SummaryKey", "Standard 2-tier");
        WaitForText(() => RequireMain(process.Id), "SummaryKey", "RSA");
        Snap(RequireMain(process.Id), "goal-production");
        Click(Field("Setup-Have"));
        WaitForHelp(process.Id, "Directory-Existing", "Selected");
        if (((ValuePattern)Field("SetupField-lab-existing-dns").GetCurrentPattern(ValuePattern.Pattern)).Current.Value != "10.34.10.200")
            throw new Exception("The ceremony goal lost the existing domain.");
        Click(Field("Setup-Design"));
        Open("Design");
        OpenRows();
        Click(Field("Setup-Goal"));
        Click(Field("Start-enterprise-pki"));
        WaitForHelp(process.Id, "Start-enterprise-pki", "Selected");
        WaitForHelp(process.Id, "Goal-production", "Selected");
        Click(Field("Setup-Review"));
        Review("production", "review-production");
        var all = Number("PlanSteps");
        Click(Field("StopAction-Operations"));
        WaitFor(() => Number("PlanSteps") < all ? FindMain(process.Id) : null, "fewer steps without operations");
        Review("production without operations", "review-less");
        WalkBack();
        WalkSetup();
        Field("ProjectNameBox");
        Click(Field("NameBackButton"));

        // A missing HSM provider stops the Design page. Review links back to it.
        Click(Field("HomeButton"));
        Click(Field("WelcomeDesignBuild"));
        Click(Field("Scenario-hardened-pqc"));
        Click(Field("ScenarioStart"));
        Open("Goal");
        Click(Field("SetupNext"));
        Open("Have");
        Click(Field("SetupNext"));
        Open("Design");
        Click(Field("SetupNext"));
        Field("SetupProblem");
        Open("Design");
        Snap(RequireMain(process.Id), "missing-hsm");
        Click(Field("Setup-Review"));
        Open("Review");
        if (Field("DesignerContinue").Current.IsEnabled) throw new Exception("Missing HSM KSP accepted.");
        Snap(RequireMain(process.Id), "review-blocked");
        Click(Field("SetupFix-protection"));
        Open("Design");
        Field("CaCard-pqc");
        Snap(RequireMain(process.Id), "design-protection");
        OpenRows();

        void OpenRows()
        {
            foreach (var (row, inside) in new[] { ("hierarchy", "Architecture-standard"), ("keys", "Crypto-rsa"), ("extras", "CapabilityGroup-Revocation"), ("protection", "") })
            {
                if (Field("SetupChange-" + row).Current.Name.StartsWith("Done", StringComparison.Ordinal)) Click(Field("SetupChange-" + row));
                Click(WaitFor(() => FindById(process.Id, "SetupChange-" + row) is { } change && change.Current.Name.StartsWith("Change", StringComparison.Ordinal) ? change : null, row + " closed"));
                WaitFor(() => FindById(process.Id, "SetupChange-" + row) is { } change && change.Current.Name.StartsWith("Done", StringComparison.Ordinal) ? change : null, row + " open");
                if (inside.Length > 0) Field(inside);
            }
        }

        void WalkBack()
        {
            foreach (var page in new[] { "Design", "Have", "Goal" })
            {
                Click(Field("SetupBack"));
                Open(page);
            }
        }
        Console.WriteLine("PASS three goals in four pages, matching counts, what the person has, stopping points, advanced round trip, HSM requirements");
        process.Kill(entireProcessTree: true);
        process.WaitForExit();
        return 0;
    }
    // The start page and the assessment: every section and its guided window open, and an answer reaches the score.
    if (args.Contains("--assess"))
    {
        AutomationElement Field(string id) => WaitFor(() => FindById(process.Id, id), id);
        AutomationElement Named(string name) => WaitFor(() => RequireMain(process.Id).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, name)), name);
        Click(Field("HomeButton"));
        Field("WelcomeAssess");
        Snap(RequireMain(process.Id), "start");
        Click(Field("WelcomeAssess"));
        Field("AssessExportButton");
        var sections = new[] { "sec-ca", "sec-rev", "sec-dr", "sec-host", "sec-gov" };
        foreach (var id in sections)
        {
            WaitForText(() => RequireMain(process.Id), "AssessStatus_" + id, "unsure");
            if (Field("AssessToggle_" + id).Current.Name.EndsWith("collapsed", StringComparison.Ordinal)) Click(Field("AssessToggle_" + id));
            Snap(RequireMain(process.Id), "assess-" + id);
            Click(Field("AssessGuide_" + id));
            var dialog = WaitFor(() => FindOwned(process.Id, "AssessDialog"), "the guided window of " + id);
            Snap(dialog, "guide-" + id);
            Click(WaitFor(() => FindOwned(process.Id, "AssessDialogClose"), "its Close button"));
            WaitFor(() => FindOwned(process.Id, "AssessDialog") == null ? FindMain(process.Id) : null, "close " + id);
        }

        Click(Named("CRLs stay reachable if a site fails: Yes"));
        Named("CRLs stay reachable if a site fails: Yes, selected");
        WaitForText(() => RequireMain(process.Id), "AssessStatus_sec-dr", "1/4 answered");
        Snap(RequireMain(process.Id), "answered");
        Click(Field("AssessResetButton"));
        WaitForText(() => RequireMain(process.Id), "AssessStatus_sec-dr", "0/4 answered");
        Click(Field("AssessToBuildButton"));
        WaitFor(() => FindById(process.Id, "SetupToggle") ?? FindById(process.Id, "Scenario-first-ca"), "a lab design from the assessment");
        Snap(RequireMain(process.Id), "to-build");
        Console.WriteLine("PASS Start page, every assessment section and guided window, answers and reset");
        process.Kill(entireProcessTree: true);
        process.WaitForExit();
        return 0;
    }

    if (args.Contains("--versions"))
    {
        Click(ById(RequireMain(process.Id), "InstalledVersions"));
        var version = WaitFor(() => FindOwned(process.Id, "VersionRunning"), "version information");
        if (!version.Current.Name.Contains("Running")) throw new Exception("Running version missing.");
        Snap(WaitFor(() => FindOwned(process.Id, "CaPopup"), "release dialog"), "versions");
        Click(WaitFor(() => FindOwned(process.Id, "ApplyKeys"), "close versions"));
        WaitFor(() => FindById(process.Id, "Scenario-first-ca"), "home after versions");
        Console.WriteLine("PASS installed versions footer and release dialog");
        process.Kill(entireProcessTree: true);
        process.WaitForExit();
        return 0;
    }
    if (args.Contains("--goals"))
    {
        AutomationElement Field(string id) => WaitFor(() => FindById(process.Id, id), id);
        AutomationElement Popup(string id) => WaitFor(() => FindOwned(process.Id, id), id);
        foreach (var (width, height) in new[] { (1280, 720), (1366, 768) })
            if (CanSize(process.Id, width, height))
                CheckPageFits(process.Id, width, height, "HomeDesigner", "lab experiments", "goals");
        Snap(RequireMain(process.Id), "goals");
        Click(Field("HomeButton"));
        Click(Field("WelcomeAssess"));
        Click(Field("AssessInspect"));
        Popup("InspectOpen");
        Click(Popup("ApplyKeys"));
        Click(Field("HomeButton"));
        Click(Field("WelcomeDesignBuild"));
        Click(Field("Scenario-directory-essentials"));
        WaitForText(() => RequireMain(process.Id), "ScenarioArchitecture", "RSA");
        Snap(RequireMain(process.Id), "directory");
        Click(Field("ScenarioBrowse"));
        Click(Field("Scenario-first-ca"));
        WaitForText(() => RequireMain(process.Id), "ScenarioBuilds", "1 machine · no Active Directory");
        Snap(RequireMain(process.Id), "single");
        Click(Field("ScenarioHardware"));
        if (Popup("Storage-Software").Current.IsEnabled || Popup("KeyDevice-VirtualTpm").Current.IsEnabled)
            throw new Exception("PQC hardware path offered software or a TPM.");
        Click(Popup("ApplyKeys"));
        SetText(Popup("ProviderCatalog"), "Example vendor provider");
        Click(Popup("ApplyKeys"));
        WaitForName(process.Id, "CaCard-pqc", "Physical HSM");
        Snap(RequireMain(process.Id), "hsm");
        Click(Field("UseCasesButton"));
        Click(Field("UseCase-pqc"));
        WaitForText(() => RequireMain(process.Id), "AdviceKey", "ECDSA");
        if (Field("DiscoveryUse").Current.IsEnabled) throw new Exception("Hardware choice silently dropped");
        Click(Field("DiscoverySkip"));
        WaitForName(process.Id, "CaCard-pqc", "Physical HSM");
        Click(Field("HomeButton"));
        Click(Field("WelcomeDesignBuild"));
        Click(Field("HomeUseCases"));
        Click(Field("UseCase-pqc"));
        WaitForText(() => RequireMain(process.Id), "AdviceKey", "ML-DSA");
        WaitForText(() => RequireMain(process.Id), "AdviceMachines", "1 machine · no Active Directory");
        Snap(RequireMain(process.Id), "advice");
        Click(Field("HomeButton"));
        Click(Field("WelcomeDesignBuild"));
        Click(Field("Scenario-first-ca"));
        Click(Field("ScenarioSigning"));
        WaitForText(() => RequireMain(process.Id), "SummaryKey", "ML-DSA");
        Click(Field("HomeButton"));
        Click(Field("WelcomeDesignBuild"));
        Click(Field("Scenario-first-ca"));
        Click(Field("ScenarioStart"));
        WalkSetup();
        Field("ProjectNameBox");
        Click(Field("CreateProjectButton"));
        Click(Popup("ReadinessProceedButton"));
        Field("NavReport");
        Console.WriteLine("PASS zero-deployment inspection, AD enrollment, standalone hardware routing and PQC advice");
        process.Kill(entireProcessTree: true);
        process.WaitForExit();
        return 0;
    }
    if (args.Contains("--providers"))
    {
        AutomationElement Field(string id) => WaitFor(() => FindById(process.Id, id), id);
        AutomationElement Popup(string id) => WaitFor(() => FindOwned(process.Id, id), id);
        AutomationElement Option(AutomationElement combo, string name) => WaitFor(() =>
            combo.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, name)), name);
        const string legacy = "nCipher Enhanced RSA and AES Cryptographic Provider";
        const string ksp = "nCipher Security World Key Storage Provider";
        const string gost = "Crypto-Pro GOST R 34.10-2012 HSM Svc CSP";
        Click(Field("HomeDesigner"));
        Click(Field("Architecture-standard"));
        Click(Field("Crypto-rsa"));
        if (CanSize(process.Id, 1280, 1040)) SizeWindow(process.Id, 1280, 1040);
        var toggle = (ExpandCollapsePattern)Field("CaCard-rsa").GetCurrentPattern(ExpandCollapsePattern.Pattern);
        if (toggle.Current.ExpandCollapseState == ExpandCollapseState.Collapsed) toggle.Expand();
        Click(Field("Edit_rsaRoot"));
        Click(Popup("Storage-Hardware"));
        Click(Popup("KeyDevice-PhysicalHsm"));
        Click(Popup("Api-csp"));
        var combo = Popup("ProviderCatalog");
        var dropdown = (ExpandCollapsePattern)combo.GetCurrentPattern(ExpandCollapsePattern.Pattern);
        if (!string.IsNullOrWhiteSpace(ReadText(combo))) throw new Exception("Unexpected default provider " + ReadText(combo));
        dropdown.Expand();
        var candidate = Option(combo, legacy);
        if (!candidate.Current.IsEnabled || !candidate.Current.HelpText.Contains("Legacy")
            || !candidate.Current.HelpText.Contains("RSA-4096")) throw new Exception("Legacy provider missing warning " + candidate.Current.HelpText);
        if (Option(combo, ksp).Current.IsEnabled || Option(combo, "Microsoft Platform Crypto Provider").Current.IsEnabled)
            throw new Exception("Incompatible KSP or TPM offered for HSM CSP.");
        var caution = Option(combo, gost);
        if (!caution.Current.HelpText.Contains("GOST") || !caution.Current.HelpText.Contains("Verify RSA-4096"))
            throw new Exception("Missing algorithm caution.");
        var providerRows = combo.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem));
        var count = File.ReadLines(Path.Combine(root, "content", "catalogs", "csp-ksp-providers.csv")).Count(line => !string.IsNullOrWhiteSpace(line)) - 1;
        if (providerRows.Count != count) throw new Exception($"Expected {count} catalog entries, found {providerRows.Count}.");
        Snap(RequireMain(process.Id), "providers-csp");
        if (caution.TryGetCurrentPattern(ScrollItemPattern.Pattern, out var scroll) && scroll is ScrollItemPattern scrollItem)
        {
            scrollItem.ScrollIntoView();
            Snap(RequireMain(process.Id), "providers-warnings");
        }
        dropdown.Collapse();
        SetText(combo, ksp);
        Click(Popup("ApplyKeys"));
        WaitFor(() => FindOwned(process.Id, "ProviderHint") is { } hint && ReadText(hint).Contains("Switch to KSP") ? hint : null,
            "typed API mismatch");
        ChooseOption(combo, legacy);
        if (ReadText(combo) != legacy) throw new Exception("Catalog labels leaked into provider name " + ReadText(combo));
        Click(Popup("ApplyKeys"));
        WaitForName(process.Id, "Edit_rsaRoot", "Physical HSM");
        Click(Field("Edit_rsaRoot"));
        if (ReadText(Popup("ProviderCatalog")) != legacy) throw new Exception("Legacy CSP name not retained.");
        Snap(Popup("CaPopup"), "provider-selected");
        Click(Popup("Api-ksp"));
        combo = Popup("ProviderCatalog");
        if (!string.IsNullOrWhiteSpace(ReadText(combo))) throw new Exception("Stale CSP after API change.");
        ChooseOption(combo, ksp);
        if (ReadText(combo) != ksp) throw new Exception("KSP selection failed.");
        Click(Popup("CancelKeys"));
        Console.WriteLine($"PASS {count} hardware catalog rows, legacy CSP round trip, API change and typed restrictions");
        process.Kill(entireProcessTree: true);
        process.WaitForExit();
        return 0;
    }
    if (args.Contains("--designer-help"))
    {
        AutomationElement Field(string id) => WaitFor(() => FindById(process.Id, id), id);
        AutomationElement Popup(string id) => WaitFor(() => FindOwned(process.Id, id), id);
        ExpandCollapsePattern CardToggle(string id) => (ExpandCollapsePattern)Field(id).GetCurrentPattern(ExpandCollapsePattern.Pattern);
        void Explain(string id, string? shot = null, string? expected = null)
        {
            var disabled = !Field(id).Current.IsEnabled;
            var button = Field("Explain-" + id);
            var label = button.Current.Name;
            if (!button.Current.IsEnabled || !label.StartsWith("Explain ")) throw new Exception("Unavailable help on " + id);
            Click(button);
            var dialog = Popup("DesignerHelpDialog");
            var title = ReadText(Popup("DesignerHelpTitle"));
            if (label != "Explain " + title || string.IsNullOrWhiteSpace(ReadText(Popup("DesignerHelpLead")))
                || string.IsNullOrWhiteSpace(ReadText(Popup("DesignerHelpWorthKnowing")))
                || !Popup("DesignerHelpPoint-0").Current.HelpText.Contains(expected ?? ""))
                throw new Exception("Incorrect help for " + id + " · " + title);
            if (disabled && !Popup("DesignerHelpPoint-2").Current.HelpText.Contains("RSA path"))
                throw new Exception("Disabled choice did not explain the RSA requirement.");
            if (shot != null) Snap(dialog, shot);
            Click(Popup("DesignerHelpClose"));
            WaitFor(() => FindOwned(process.Id, "DesignerHelpDialog") == null ? FindMain(process.Id) : null, "close " + id);
        }

        Click(Field("Scenario-harden-a-ca"));
        Click(Field("ScenarioCustomize"));
        if (CanSize(process.Id, 1280, 800)) SizeWindow(process.Id, 1280, 800);
        Field("Explain-Profile-Fips");
        Snap(RequireMain(process.Id), "designer-help");
        foreach (var id in new[] { "Architecture-single-tier", "Architecture-standard", "Architecture-hardened",
            "Crypto-rsa", "Crypto-ecc", "Crypto-pqc", "Profile-Hardened", "Profile-HighAssurance", "LabEnvironment" })
            Explain(id);
        Explain("Profile-Fips", "help-fips");
        Explain("CaCard-rsa", "help-rsa", "Microsoft Platform Crypto Provider");
        Explain("CaCard-ecc", expected: "ECDSA");
        foreach (var id in new[] { "CaCard-rsa", "CaCard-ecc", "LabEnvironment" })
            if (CardToggle(id).Current.ExpandCollapseState != ExpandCollapseState.Collapsed)
                throw new Exception("Opening help expanded " + id);
        WaitForHelp(process.Id, "Profile-Hardened", "Selected");
        WaitForHelp(process.Id, "Architecture-hardened", "Selected");
        WaitForHelp(process.Id, "Crypto-rsa", "Selected");
        WaitForHelp(process.Id, "Crypto-ecc", "Also");
        Click(Field("Crypto-pqc"));
        Explain("CaCard-pqc", "help-mldsa", "compatible HSM");
        Snap(RequireMain(process.Id), "designer-help-parallel");
        CardToggle("LabEnvironment").Expand();
        foreach (var id in new[] { "Hosting-hyperv", "Hosting-vmware", "Hosting-manual",
            "Connectivity-air-gapped", "Connectivity-isolated-prep", "Connectivity-connected" })
            Explain(id);
        // A new lab copies the template. Space-saving names the CAs that still get their own disk.
        WaitForHelp(process.Id, "Disks-independent", "Selected");
        Explain("Disks-independent", expected: "GB");
        Explain("Disks-space-saving", expected: "GB");
        if (FindById(process.Id, "DiskOwnNote") != null) throw new Exception("Independent disks list exceptions.");
        Click(Field("Disks-space-saving"));
        WaitForHelp(process.Id, "Disks-space-saving", "Selected");
        WaitForText(() => RequireMain(process.Id), "DiskOwnNote", "CAs in a Hardened lab (LAB-ROOTCA01, ");
        Snap(RequireMain(process.Id), "designer-disks");
        Click(Field("Disks-independent"));
        WaitForHelp(process.Id, "Disks-independent", "Selected");
        if (CardToggle("LabEnvironment").Current.ExpandCollapseState != ExpandCollapseState.Expanded)
            throw new Exception("Help collapsed the environment.");
        CardToggle("LabEnvironment").Collapse();
        Click(Field("Parallel-hierarchies"));
        WaitForHelp(process.Id, "Parallel-hierarchies", "Off");
        if (Field("Crypto-ecc").Current.IsEnabled) throw new Exception("Expected the RSA workload restriction.");
        Explain("Crypto-ecc", "help-disabled");
        WaitForHelp(process.Id, "Crypto-rsa", "Selected");
        Click(Field("Architecture-standard"));
        WaitForHelp(process.Id, "Architecture-standard", "Selected");
        Click(Field("Crypto-rsa"));
        Explain("CaCard-rsa", expected: "Software");
        Click(Field("Architecture-single-tier"));
        WaitForHelp(process.Id, "Architecture-single-tier", "Selected");
        Click(Field("Crypto-rsa"));
        Explain("CaCard-rsa", "help-single", "Software");
        Click(Field("Architecture-custom"));
        foreach (var id in new[] { "KeyProtection-software", "KeyProtection-quasi-hardware", "KeyProtection-custom" })
            Explain(id);
        CardToggle("LabEnvironment").Expand();
        Click(Field("Hosting-manual"));
        WaitForHelp(process.Id, "Hosting-manual", "Selected");
        if (FindById(process.Id, "Disks-independent") != null) throw new Exception("My own machines offers VM disks.");
        Console.WriteLine("PASS Designer help for architecture, key families, security profiles, CA plans, environment and custom key storage");
        process.Kill(entireProcessTree: true);
        process.WaitForExit();
        return 0;
    }
    if (args.Contains("--mldsa"))
    {
        AutomationElement Field(string id) => WaitFor(() => FindById(process.Id, id), id);
        AutomationElement Popup(string id) => WaitFor(() => FindOwned(process.Id, id), id);
        // Add the optional ML-DSA hierarchy to the classical Enterprise pair.
        Click(Field("Scenario-enterprise-pki"));
        Click(Field("ScenarioCustomize"));
        Click(Field("Crypto-pqc"));
        WaitForName(process.Id, "CaCard-pqc", "ML-DSA-87 → ML-DSA-65");
        foreach (var width in new[] { 1280, 1190 })
        {
            if (!CanSize(process.Id, width, 800)) continue;
            SizeWindow(process.Id, width, 800);
            Snap(RequireMain(process.Id), "standard-mldsa-" + width);
            WaitFor(() =>
            {
                var pqc = Field("CaCard-pqc").Current.BoundingRectangle;
                var rsa = Field("CaCard-rsa").Current.BoundingRectangle;
                var ecc = Field("CaCard-ecc").Current.BoundingRectangle;
                return pqc.Height > 0 && pqc.Height <= rsa.Height + 1 && pqc.Height <= ecc.Height + 1
                    && Math.Abs(pqc.Top - rsa.Top) <= 1 && Math.Abs(pqc.Top - ecc.Top) <= 1
                    ? FindMain(process.Id) : null;
            }, "three single-line CA headers at " + width);
        }
        ((ExpandCollapsePattern)Field("CaCard-pqc").GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
        WaitForName(process.Id, "Algorithm-pqc", "ML-DSA-87 → ML-DSA-65");
        ((ExpandCollapsePattern)Field("CaCard-pqc").GetCurrentPattern(ExpandCollapsePattern.Pattern)).Collapse();
        Click(Field("HomeButton"));
        Click(Field("WelcomeDesignBuild"));
        Click(Field("Scenario-harden-a-ca"));
        Click(Field("ScenarioCustomize"));
        if (CanSize(process.Id, 1280, 800)) SizeWindow(process.Id, 1280, 800);
        Click(Field("Crypto-pqc"));
        WaitForName(process.Id, "CaCard-pqc", "Choose HSM");
        var toggle = (ExpandCollapsePattern)Field("CaCard-pqc").GetCurrentPattern(ExpandCollapsePattern.Pattern);
        if (toggle.Current.ExpandCollapseState != ExpandCollapseState.Collapsed)
            throw new Exception("ML-DSA should start compact.");
        Snap(RequireMain(process.Id), "mldsa-cards");
        toggle.Expand();
        WaitForName(process.Id, "Edit_pqcRoot", "Choose HSM");
        WaitForName(process.Id, "Edit_pqcIssuing", "Choose HSM");
        WaitForName(process.Id, "ClientScope", "RSA + ECDSA + ML-DSA");
        if (CanSize(process.Id, 1280, 960)) SizeWindow(process.Id, 1280, 960);
        Snap(RequireMain(process.Id), "mldsa-expanded");
        var pending = Field("CaCard-pqc");
        if (pending.Current.Name.Contains("vTPM")) throw new Exception("ML-DSA inherited a vTPM.");
        foreach (var family in new[] { "rsa", "ecc" })
        {
            var card = Field("CaCard-" + family);
            if (!card.Current.Name.Contains("vTPM") || card.Current.BoundingRectangle.Height >= pending.Current.BoundingRectangle.Height)
                throw new Exception("Incorrect or stretched " + family + " card.");
        }
        Click(Field("Edit_pqcRoot"));
        foreach (var id in new[] { "Storage-Software", "KeyDevice-VirtualTpm", "KeyDevice-PhysicalTpm", "KeyDevice-CloudHsm", "Api-csp" })
            if (Popup(id).Current.IsEnabled) throw new Exception("Unexpected ML-DSA root option " + id);
        ChooseOption(Popup("ProviderCatalog"), "nCipher Security World Key Storage Provider");
        Click(Popup("ApplyKeys"));
        WaitForName(process.Id, "CaCard-pqc", "Root Physical HSM");
        WaitForName(process.Id, "CaCard-pqc", "Issuer needs HSM");
        Snap(RequireMain(process.Id), "mldsa-mixed");
        Console.WriteLine("PASS Standard and Hardened ML-DSA beside RSA and ECDSA, compact cards and independent HSM choices");
        process.Kill(entireProcessTree: true);
        process.WaitForExit();
        return 0;
    }
    if (args.Contains("--prerequisites"))
    {
        AutomationElement Field(string id) => WaitFor(() => FindById(process.Id, id), id);
        AutomationElement Popup(string id) => WaitFor(() => FindOwned(process.Id, id), id);
        Click(Field("Scenario-harden-a-ca"));
        Click(Field("ScenarioStart"));
        WalkSetup();
        Field("ProjectNameBox");
        Click(Field("CreateProjectButton"));
        var setup = Popup("ReadinessVirtualTpm");
        if (!setup.Current.Name.Contains("4 CA VMs") || !setup.Current.HelpText.Contains("LAB-ISSCA02"))
            throw new Exception("Missing CA setup summary.");
        var dialog = Popup("LabReadinessDialog");
        Snap(dialog, "prerequisites");
        var choices = dialog.FindAll(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
            new PropertyCondition(AutomationElement.NameProperty, "Unsure")));
        if (choices.Count != 2 || !ReadText(Popup("ReadinessCounts")).Contains("2 unsure"))
            throw new Exception($"Expected two questions, found {choices.Count} Unsure buttons and {ReadText(Popup("ReadinessCounts"))}.");
        ((ExpandCollapsePattern)setup.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
        Click(Popup("Readiness-host-capacity-Yes"));
        Click(Popup("Readiness-ceremony-personnel-Yes"));
        WaitFor(() => FindOwned(process.Id, "ReadinessCounts") is { } item && ReadText(item).Contains("2 ready")
            ? item : null, "two answered prerequisites");
        if (((ExpandCollapsePattern)Popup("ReadinessVirtualTpm").GetCurrentPattern(ExpandCollapsePattern.Pattern))
            .Current.ExpandCollapseState != ExpandCollapseState.Expanded) throw new Exception("Setup details collapsed on answer.");
        Snap(Popup("LabReadinessDialog"), "prerequisites-expanded");
        Click(Popup("ReadinessProceedButton"));
        Field("NavReport");
        Console.WriteLine("PASS Hardened lab creation with four planned vTPMs and two real prerequisites");
        process.Kill(entireProcessTree: true);
        process.WaitForExit();
        return 0;
    }
    if (args.Contains("--compatibility"))
    {
        AutomationElement Control(string id) => WaitFor(() => FindById(process.Id, id), id);
        AutomationElement DialogControl(string id) => WaitFor(() => FindOwned(process.Id, id), id);
        Click(Control("HomeUseCases"));
        Click(Control("UseCase-smart-card-logon"));
        WaitForText(() => RequireMain(process.Id), "AdviceKey", "RSA-");
        Click(Control("UseCase-server-tls"));
        WaitForText(() => RequireMain(process.Id), "AdviceHierarchies", "2 PKI hierarchies");
        Click(Control("DiscoveryUse"));
        WaitForHelp(process.Id, "ClientScope", "Certificate authentication");
        if (Control("ClientScope").Current.HelpText.Contains("Active Directory"))
            throw new Exception("Smart card logon alone should not add LDAP tests.");
        Click(Control("ClientScope"));
        if (DialogControl("Client-Authentication").Current.IsEnabled)
            throw new Exception("The selected smart card use case must stay included.");
        Click(DialogControl("Client-Directory"));
        Click(DialogControl("ApplyKeys"));
        WaitForHelp(process.Id, "ClientScope", "Active Directory");
        Click(Control("Parallel-hierarchies"));
        WaitForHelp(process.Id, "Parallel-hierarchies", "Off");
        Click(Control("Crypto-ecc"));
        WaitForName(process.Id, "ClientScope", "Review recommended");
        if (!Control("DesignerContinue").Current.IsEnabled) throw new Exception("Standard advice should not block.");
        Click(Control("Architecture-hardened"));
        WaitForText(() => RequireMain(process.Id), "SummaryArchitecture", "Hardened 2-tier");
        if (Control("Crypto-ecc").Current.IsEnabled && !Control("Crypto-rsa").Current.IsEnabled)
            throw new Exception("RSA remediation must stay available.");
        Click(Control("Crypto-rsa"));
        WaitForName(process.Id, "ClientScope", "Compatibility · RSA");
        Click(Control("DesignerContinue"));
        Control("ProjectNameBox");
        Console.WriteLine("PASS Use case inference, filtered sign-in scope, advisory Standard and Hardened RSA path");
        process.Kill(entireProcessTree: true);
        process.WaitForExit();
        return 0;
    }
    if (checkKeys || checkStandard)
    {
        Click(ById(window, "HomeDesigner"));
        Click(WaitFor(() => FindById(process.Id, checkStandard ? "Architecture-standard" : "Architecture-hardened"), "lab preset"));
        Click(WaitFor(() => FindById(process.Id, "CustomizeLab"), "Customize lab"));
        WaitForText(() => RequireMain(process.Id), "Capability-ca-audit", "CA auditing");
        Click(ById(RequireMain(process.Id), "CustomizeLab"));
        AutomationElement Field(string id) => WaitFor(() => FindById(process.Id, id), id);
        AutomationElement Popup(string id) => WaitFor(() => FindOwned(process.Id, id), id);
        void Apply()
        {
            Click(Popup("ApplyKeys"));
            WaitFor(() => FindOwned(process.Id, "ApplyKeys") == null ? FindMain(process.Id) : null, "close popup");
        }
        Click(Field("Crypto-rsa"));
        void Expand(string family)
        {
            var card = Field("CaCard-" + family);
            var toggle = (ExpandCollapsePattern)card.GetCurrentPattern(ExpandCollapsePattern.Pattern);
            if (toggle.Current.ExpandCollapseState == ExpandCollapseState.Collapsed) toggle.Expand();
        }
        if (CanSize(process.Id, 1280, 800)) SizeWindow(process.Id, 1280, 800);
        Snap(RequireMain(process.Id), checkStandard ? "compact-standard" : "compact-hardened");
        var env = (ExpandCollapsePattern)Field("LabEnvironment").GetCurrentPattern(ExpandCollapsePattern.Pattern);
        if (env.Current.ExpandCollapseState != ExpandCollapseState.Collapsed) throw new Exception("Environment should start compact.");
        env.Expand();
        Field("Hosting-hyperv");
        env.Collapse();
        Expand("rsa");
        var classical = Math.Min(10, 2035 - DateTime.UtcNow.Year) + " years";
        WaitForName(process.Id, "Term-rsaRoot", classical);
        if (checkStandard)
        {
            Click(Field("ClientScope"));
            Click(Popup("Client-Legacy"));
            Apply();
            WaitForHelp(process.Id, "ClientScope", "Legacy Windows");
            WaitForName(process.Id, "Edit_rsaRoot", "Software");
            WaitForName(process.Id, "Edit_rsaIssuing", "Software");
            Click(Field("Edit_rsaIssuing"));
            if (!Popup("Storage-Software").Current.IsEnabled) throw new Exception("Software disabled.");
            Click(Popup("Api-csp"));
            ChooseOption(Popup("ProviderCatalog"), "Microsoft Strong Cryptographic Provider");
            Snap(Popup("CaPopup"), "standard-software");
            Apply();
            Click(Field("Edit_rsaRoot"));
            Click(Popup("Storage-Hardware"));
            if (Popup("KeyDevice-PhysicalTpm").Current.IsEnabled) throw new Exception("Physical TPM offered on a VM.");
            Click(Popup("KeyDevice-VirtualTpm"));
            Apply();
            WaitForName(process.Id, "Edit_rsaRoot", "Virtual TPM");
            WaitForName(process.Id, "Edit_rsaIssuing", "Software");
            Click(Field("Term-rsaRoot"));
            if (Popup("Years-Root-10").Current.IsEnabled) throw new Exception("Expiry beyond 2035.");
            Click(Popup("Years-Root-4"));
            Apply();
            WaitForName(process.Id, "Term-rsaRoot", "4 years");
            WaitForName(process.Id, "Term-rsaIssuing", "2 years");
            WaitForText(() => RequireMain(process.Id), "SummarySteps", "Mixed CA storage");
            WaitForName(process.Id, "CaCard-rsa", "Root vTPM · 4 yr");
            WaitForName(process.Id, "CaCard-rsa", "Issuer Software · 2 yr");
            Snap(RequireMain(process.Id), "standard-cards");
            Click(Field("Architecture-single-tier"));
            WaitForText(() => RequireMain(process.Id), "SummaryArchitecture", "Single-tier");
            Click(Field("Crypto-ecc"));
            Expand("ecc");
            WaitForName(process.Id, "Edit_eccRoot", "Software");
            WaitForHelp(process.Id, "ClientScope", "Legacy Windows");
            Click(Field("ClientScope"));
            Click(Popup("Client-Legacy"));
            Apply();
            WaitForName(process.Id, "ClientScope", "ECDSA");
            if (FindById(process.Id, "Parallel-hierarchies") != null || FindById(process.Id, "Parallel-reason") != null)
                throw new Exception("Single-tier should hide parallel controls and guidance.");
            if (FindById(process.Id, "Term-eccIssuing") != null) throw new Exception("Unexpected issuer.");
            Click(Field("Term-eccRoot"));
            if (FindOwned(process.Id, "Years-Issuing-2") != null) throw new Exception("Unexpected issuing term.");
            Click(Popup("Years-Root-5"));
            Apply();
            WaitForName(process.Id, "Term-eccRoot", "5 years");
            Snap(RequireMain(process.Id), "single-cards");
            Console.WriteLine("PASS Standard and Single-tier CA cards, independent storage, software CSP and root-only terms");
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
            return 0;
        }
        Click(Field("Term-rsaRoot"));
        if (Popup("Years-Root-10").Current.IsEnabled) throw new Exception("Hardened RSA crosses 2035.");
        Click(Popup("Size-RSA-2048"));
        WaitFor(() => Popup("Years-Root-3").Current.HelpText == "Selected" ? Popup("Years-Root-3") : null, "short RSA term");
        if (Popup("Years-Root-5").Current.IsEnabled || Popup("Years-Issuing-3").Current.IsEnabled)
            throw new Exception("Invalid RSA terms are available.");
        Snap(Popup("CaPopup"), "hardened-term");
        Apply();
        WaitForName(process.Id, "Term-rsaRoot", "3 years");
        WaitForName(process.Id, "Term-rsaIssuing", "2 years");
        Click(Field("Parallel-hierarchies"));
        WaitForHelp(process.Id, "Parallel-hierarchies", "On");
        Click(Field("Crypto-ecc"));
        ((ExpandCollapsePattern)Field("CaCard-rsa").GetCurrentPattern(ExpandCollapsePattern.Pattern)).Collapse();
        Field("CaCard-ecc");
        Thread.Sleep(300);
        Snap(RequireMain(process.Id), "compact-parallel");
        Expand("rsa");
        Expand("ecc");
        WaitForName(process.Id, "Term-eccRoot", classical);
        WaitForName(process.Id, "Term-rsaRoot", "3 years");
        Click(Field("Term-eccIssuing"));
        Click(Popup("Years-Root-3"));
        WaitFor(() => Popup("Years-Issuing-2").Current.HelpText == "Selected" ? Popup("Years-Issuing-2") : null, "shortened issuer");
        Click(Popup("CancelKeys"));
        WaitFor(() => FindOwned(process.Id, "ApplyKeys") == null ? FindMain(process.Id) : null, "cancel validity change");
        WaitForName(process.Id, "Term-eccRoot", classical);
        WaitForName(process.Id, "Term-eccIssuing", "5 years");
        Click(Field("Profile-Fips"));
        WaitForHelp(process.Id, "Profile-Fips", "Selected");
        WaitForName(process.Id, "Term-eccRoot", classical);
        WaitForName(process.Id, "Term-rsaRoot", "3 years");
        Snap(RequireMain(process.Id), "hardened-profiles");
        Click(Field("Profile-HighAssurance"));
        WaitForText(() => RequireMain(process.Id), "SummarySteps", "High Assurance");
        Click(Field("ClientScope"));
        Click(Popup("Client-Legacy"));
        Click(Popup("CancelKeys"));
        WaitFor(() => FindOwned(process.Id, "ApplyKeys") == null ? FindMain(process.Id) : null, "cancel scope");
        WaitForHelp(process.Id, "ClientScope", "Modern Windows");
        if (Field("ClientScope").Current.HelpText.Contains("Legacy Windows")) throw new Exception("Cancel changed the plan.");
        Click(Field("ClientScope"));
        Click(Popup("Client-ThirdParty"));
        ((TogglePattern)Popup("Client-Java").GetCurrentPattern(TogglePattern.Pattern)).Toggle();
        Click(Popup("Client-Directory"));
        Snap(Popup("CaPopup"), "client-scope");
        Apply();
        WaitForHelp(process.Id, "ClientScope", "Java");
        WaitForHelp(process.Id, "ClientScope", "Active Directory");
        Click(Field("Edit_rsaRoot"));
        foreach (var id in new[] { "Storage-Software", "KeyDevice-VirtualTpm", "KeyDevice-PhysicalTpm", "KeyDevice-CloudHsm" })
        {
            var item = Popup(id);
            if (item.Current.IsEnabled || string.IsNullOrWhiteSpace(item.Current.HelpText))
                throw new Exception("Missing accessible restriction for " + id);
        }
        ChooseOption(Popup("ProviderCatalog"), "nCipher Security World Key Storage Provider");
        Snap(Popup("CaPopup"), "hardened-storage");
        Apply();
        WaitForName(process.Id, "Edit_rsaRoot", "Physical HSM");
        Click(Field("Edit_eccIssuing"));
        if (Popup("Api-csp").Current.IsEnabled) throw new Exception("Legacy CSP available for ECDSA.");
        Click(Popup("CancelKeys"));
        WaitFor(() => FindOwned(process.Id, "ApplyKeys") == null ? FindMain(process.Id) : null, "close ECC provider");
        Click(Field("DesignerContinue"));
        Field("ProjectNameBox");
        Console.WriteLine("PASS Security profiles, parallel CA terms, compatibility plan, CSP/KSP catalog and accessible storage restrictions");
        process.Kill(entireProcessTree: true);
        process.WaitForExit();
        return 0;
    }
    if (checkSecondLab)
    {
        CheckSecondLab(process, projects);
        Console.WriteLine("PASS Saved labs, ready-made labs, a second lab with an offline root, and removing labs");
        process.Kill(entireProcessTree: true);
        process.WaitForExit();
        return 0;
    }
    foreach (var id in new[] { "Scenario-integrated-pqc", "Scenario-hardened-pqc", "Scenario-directory-essentials", "Scenario-enterprise-pki", "Scenario-harden-a-ca", "HomeUseCases", "HomeDesigner" })
        _ = ById(window, id);
    foreach (var gone in new[] { "Recent-0", "HomeAllLabs" })
    {
        if (FindById(process.Id, gone) is not null)
            throw new Exception(gone + " should not be on a first start's home screen.");
    }
    WaitForHelp(process.Id, "Scenario-integrated-pqc", "offline root");
    WaitForText(() => RequireMain(process.Id), "ScenarioFacts-first-ca", "No AD");
    WaitForText(() => RequireMain(process.Id), "ScenarioFacts-hardened-pqc", "Witnessed");
    WaitForText(() => RequireMain(process.Id), "ScenarioFacts-enterprise-pki", "RSA + ECDSA");
    WaitForText(() => RequireMain(process.Id), "ScenarioFacts-harden-a-ca", "RSA + ECDSA");
    Snap(RequireMain(process.Id), "00-home");
    foreach (var (width, height) in new[] { (1280, 720), (1366, 768), (1920, 1080) })
    {
        if (CanSize(process.Id, width, height))
            CheckPageFits(process.Id, width, height, "HomeDesigner", "home screen", "00-home");
    }

    // Design my lab: the discovery screen, what the lab should let you do. Nothing is recommended until a use case is chosen.
    Click(ById(RequireMain(process.Id), "HomeUseCases"));
    _ = WaitFor(() => FindById(process.Id, "UseCase-smart-card-logon"), "the discovery screen");
    _ = ById(RequireMain(process.Id), "HomeButton");
    _ = ById(window, "AdviceEmpty");
    if (ById(window, "DiscoveryUse").Current.IsEnabled)
        throw new Exception("There is nothing to use until a use case is chosen.");
    WaitForHelp(process.Id, "UseCase-whfb", "Notice");
    WaitForHelp(process.Id, "UseCase-pqc", "Experimental");

    // Smart card logon keeps RSA and server TLS adds a parallel ECDSA hierarchy.
    Click(ById(RequireMain(process.Id), "UseCase-smart-card-logon"));
    WaitForHelp(process.Id, "UseCase-smart-card-logon", "Selected");
    Click(ById(RequireMain(process.Id), "UseCase-server-tls"));
    WaitForText(() => RequireMain(process.Id), "AdviceArchitecture", "Standard 2-tier");
    WaitForText(() => RequireMain(process.Id), "AdviceKey", "RSA-");
    WaitForText(() => RequireMain(process.Id), "AdviceWhy", "RSA");
    WaitForHelp(process.Id, "Algo-ecc", "Included");
    WaitForHelp(process.Id, "Algo-rsa", "Included");
    Click(ById(RequireMain(process.Id), "UseCase-dc-certificates"));
    WaitForHelp(process.Id, "Algo-rsa", "Included");
    WaitForText(() => RequireMain(process.Id), "AdviceHierarchies", "2 PKI hierarchies");
    WaitForText(() => RequireMain(process.Id), "AdviceHierarchiesCas", "RSA primary");
    WaitForText(() => RequireMain(process.Id), "AdviceHierarchiesCas", "ECDSA");
    Click(ById(RequireMain(process.Id), "UseCase-dc-certificates"));
    WaitForText(() => RequireMain(process.Id), "AdviceHierarchies", "2 PKI hierarchies");
    WaitForHelp(process.Id, "Algo-rsa", "Included");
    WaitForText(() => RequireMain(process.Id), "AdviceKey", "RSA-");
    // What is not built stays on the recommendation. Host names and the steps are on the design screen.
    WaitForHelp(process.Id, "AdviceNote-0", "Not built");
    WaitForText(() => RequireMain(process.Id), "AdviceNote-0", "No physical cards");
    _ = WaitFor(() => FindById(process.Id, "AdviceGroup-Not-built"), "the Not built group");
    if (FindById(process.Id, "AdviceMore") is not null)
        throw new Exception("The reasons should all show, with no Show all reasoning button.");
    Snap(RequireMain(process.Id), "00a-discovery");
    foreach (var (width, height) in new[] { (1280, 720), (1366, 768), (1536, 864), (1440, 900), (1920, 1080) })
    {
        if (CanSize(process.Id, width, height))
            CheckPageFits(process.Id, width, height, "DiscoveryUse", "discovery screen", "00-discovery");
    }
    Maximize(process.Id);

    // ML-DSA adds a third path.
    Click(ById(RequireMain(process.Id), "UseCase-pqc"));
    WaitForText(() => RequireMain(process.Id), "AdviceHierarchies", "3 PKI hierarchies");
    WaitForText(() => RequireMain(process.Id), "AdviceHierarchiesCas", "RSA primary");
    WaitForHelp(process.Id, "Algo-mldsa", "Experimental");
    WaitForText(() => RequireMain(process.Id), "AdviceHierarchiesCas", "ML-DSA");
    WaitForText(() => RequireMain(process.Id), "AdviceKey", "RSA-");
    WaitForHelp(process.Id, "AdviceNote-1", "Experimental");
    WaitForText(() => RequireMain(process.Id), "AdviceNote-1", "ML-DSA");
    if (FindById(process.Id, "AdviceCompanion") is not null)
        throw new Exception("A mixed choice builds a second hierarchy, not a second lab.");
    Snap(RequireMain(process.Id), "00b-discovery-mixed");
    Click(ById(RequireMain(process.Id), "UseCase-pqc"));
    WaitGone(process.Id, "AdviceGroup-Experimental");
    WaitForText(() => RequireMain(process.Id), "AdviceHierarchies", "2 PKI hierarchies");

    // Use it: the designer opens on that design and says what it was recommended for.
    Click(ById(RequireMain(process.Id), "DiscoveryUse"));
    WaitForText(() => RequireMain(process.Id), "SummaryKey", "RSA-");
    WaitForText(() => RequireMain(process.Id), "DesignerIntro", "Recommended for Smart card logon and Server TLS (IIS, RDP)");
    WaitForHelp(process.Id, "Crypto-rsa", "Selected");
    WaitForHelp(process.Id, "Crypto-ecc", "Also");
    Click(ById(RequireMain(process.Id), "CustomizeLab"));
    WaitForText(() => RequireMain(process.Id), "Tag-virtual-smart-card", "Virtual smart card logon");
    WaitForText(() => RequireMain(process.Id), "CapabilityState-virtual-smart-card", "Recommended for Smart card logon");
    WaitForText(() => RequireMain(process.Id), "CapabilityState-crl", "Required by Virtual smart card logon");
    Click(ById(RequireMain(process.Id), "CustomizeLab"));

    // The person can choose ML-DSA anyway. The designer takes it and says what changed from the recommendation.
    Click(ById(RequireMain(process.Id), "Crypto-pqc"));
    WaitForText(() => RequireMain(process.Id), "DesignerDeviations", "Parallel hierarchies differ");
    Snap(RequireMain(process.Id), "00c-designer-recommended");

    // Back to the use cases, which are still chosen; Skip starts a design by hand from the lab defaults.
    Click(ById(RequireMain(process.Id), "UseCasesButton"));
    WaitForHelp(process.Id, "UseCase-smart-card-logon", "Selected");
    Click(ById(RequireMain(process.Id), "DiscoverySkip"));
    _ = WaitFor(() => FindById(process.Id, "Architecture-standard"), "the lab designer");
    WaitForText(() => RequireMain(process.Id), "DesignerIntro", "Choose a hierarchy and key family");
    WaitForText(() => RequireMain(process.Id), "UseCasesButton", "Start from use cases");
    window = RequireMain(process.Id);
    if (!Selected(ById(window, "UiScale")).Contains("100%", StringComparison.Ordinal))
        throw new Exception("The page scale should stay at 100% for this check.");
    _ = ById(window, "UnsignedBanner");
    WaitForText(() => RequireMain(process.Id), "ProductName", "PKI Foundry for AD CS");
    WaitForText(() => RequireMain(process.Id), "ProductFoot", "PKI Foundry for AD CS");
    foreach (var card in new[] { "Architecture-single-tier", "Architecture-standard", "Architecture-hardened", "Architecture-custom", "Crypto-pqc", "Crypto-ecc", "Crypto-rsa" })
    {
        if (!ById(window, card).Current.IsEnabled)
            throw new Exception(card + " should be a choice.");
    }

    // The start screen offers only what this version generates: no planned architectures, no planned list.
    foreach (var gone in new[] { "Architecture-policy-3-tier", "Architecture-multi-issuer", "PlannedCapabilities", "Preset-standard", "Goal-assess-existing", "Goal-lab" })
    {
        if (FindById(process.Id, gone) is not null)
            throw new Exception(gone + " should not be on the start screen.");
    }

    WaitForText(() => RequireMain(process.Id), "OpenLabsButton", "Open a lab file");

    // A new lab starts at Standard 2-tier with ML-DSA: one domain, an offline root, an issuing CA and CRLs.
    WaitForText(() => RequireMain(process.Id), "SummaryArchitecture", "Standard 2-tier");
    WaitForText(() => RequireMain(process.Id), "SummaryKey", "ML-DSA-65");
    WaitForText(() => RequireMain(process.Id), "SummaryMachines", "5 machines · one AD domain");
    WaitForHelp(process.Id, "SummaryMachines", "LAB-ISSCA01");
    WaitForHelp(process.Id, "Crypto-pqc", "KB5087539");
    WaitForText(() => RequireMain(process.Id), "CryptoNote", "not a production recommendation");
    // The capabilities stay folded until the person asks to customize the lab.
    if (FindById(process.Id, "Capability-ocsp") is not null)
        throw new Exception("The capabilities should be folded behind Customize lab.");
    Snap(RequireMain(process.Id), "01b-lab-designer");

    // The whole start screen fits without scrolling at common window sizes: 1920x1080 at 150% and 125% scaling, a
    // 1366x768 laptop, 1440x900, and a full HD window. Sizes are WPF units; a scaled display uses more pixels.
    foreach (var (width, height) in new[] { (1280, 720), (1366, 768), (1536, 864), (1440, 900), (1920, 1080) })
    {
        if (CanSize(process.Id, width, height))
            CheckDesignerFits(process.Id, width, height);
    }
    Maximize(process.Id);

    // Parallel hierarchies names both, and the CAs each one builds. Turn it off again so the lab under test stays one.
    Click(ById(RequireMain(process.Id), "Parallel-hierarchies"));
    WaitForHelp(process.Id, "Parallel-hierarchies", "On");
    Click(ById(RequireMain(process.Id), "Crypto-rsa"));
    WaitForText(() => RequireMain(process.Id), "SummaryHierarchies", "2 PKI hierarchies");
    WaitForHelp(process.Id, "SummaryHierarchies", "ML-DSA primary");
    WaitForHelp(process.Id, "SummaryHierarchies", "RSA");
    WaitForHelp(process.Id, "SummaryHierarchies", "LAB-ROOTCA02");
    WaitForHelp(process.Id, "SummaryHierarchies", "LAB-ISSCA02");
    Click(ById(RequireMain(process.Id), "Crypto-rsa"));
    WaitGone(process.Id, "SummaryHierarchies");
    Click(ById(RequireMain(process.Id), "Parallel-hierarchies"));
    WaitForHelp(process.Id, "Parallel-hierarchies", "Off");
    WaitForText(() => RequireMain(process.Id), "SummaryKey", "ML-DSA-65");

    Click(ById(RequireMain(process.Id), "CustomizeLab"));
    WaitForText(() => RequireMain(process.Id), "Tag-crl", "CRL distribution point");
    WaitForText(() => RequireMain(process.Id), "CapabilityState-crl", "Recommended by Standard 2-tier");
    foreach (var row in new[] { ("Capability-tier0-hardening", "Tier 0 hardening"), ("Capability-adcs-roles", "AD CS role separation"), ("Capability-ca-backup", "CA backup"), ("Capability-ndes", "NDES"), ("Capability-cep-ces", "CEP/CES") })
        WaitForText(() => RequireMain(process.Id), row.Item1, row.Item2);

    // OCSP is the person's choice, and CRL publishing becomes its required dependency.
    Toggle(ById(RequireMain(process.Id), "Capability-ocsp"));
    WaitForText(() => RequireMain(process.Id), "CapabilityState-ocsp", "Selected by you");
    WaitForText(() => RequireMain(process.Id), "CapabilityState-crl", "Required by Online Responder");
    if (ById(RequireMain(process.Id), "Capability-crl").Current.IsEnabled)
        throw new Exception("CRL publishing should stay on while OCSP needs it.");
    WaitForHelp(process.Id, "SummaryMachines", "LAB-OCSP01");
    WaitForText(() => RequireMain(process.Id), "Tag-ocsp", "Online Responder");
    Snap(RequireMain(process.Id), "01d-designer-customize");

    // Hardened recommends its own capabilities. It does not add a domain.
    Click(ById(RequireMain(process.Id), "Architecture-hardened"));
    WaitForText(() => RequireMain(process.Id), "SummaryArchitecture", "Hardened 2-tier");
    WaitForText(() => RequireMain(process.Id), "CapabilityState-tier0", "Required by Tier 0 hardening");
    WaitForText(() => RequireMain(process.Id), "CapabilityState-key-ceremony", "Recommended by Hardened 2-tier");
    WaitForText(() => RequireMain(process.Id), "CapabilityState-tier0-hardening", "Recommended by Hardened 2-tier");
    WaitForText(() => RequireMain(process.Id), "CapabilityState-adcs-roles", "Recommended by Hardened 2-tier");
    WaitForText(() => RequireMain(process.Id), "CapabilityState-ca-backup", "Recommended by Hardened 2-tier");
    var ndes = ById(RequireMain(process.Id), "Capability-ndes");
    if (!ndes.Current.IsEnabled)
        throw new Exception("NDES should be a choice on an enterprise CA.");
    if (ndes.GetCurrentPattern(TogglePattern.Pattern) is TogglePattern ndesToggle && ndesToggle.Current.ToggleState == ToggleState.On)
        throw new Exception("Hardened should leave NDES off until it is chosen.");
    WaitForText(() => RequireMain(process.Id), "SummaryKey", "ML-DSA-87");
    WaitForText(() => RequireMain(process.Id), "SummaryMachines", "one AD domain");

    // A recommendation turned off shows in the summary as struck through, and comes back with Use the recommendations.
    Toggle(ById(RequireMain(process.Id), "Capability-ca-audit"));
    WaitForText(() => RequireMain(process.Id), "CapabilityState-ca-audit", "Turned off by you");
    WaitForHelp(process.Id, "Tag-ca-audit", "Turned off by you");
    Click(WaitFor(() => FindById(process.Id, "UseRecommendations"), "Use the recommendations"));
    WaitForText(() => RequireMain(process.Id), "CapabilityState-ca-audit", "Recommended by Hardened 2-tier");
    // That cleared the OCSP choice too, which Hardened recommends anyway.
    WaitForText(() => RequireMain(process.Id), "CapabilityState-ocsp", "Recommended by Hardened 2-tier");
    Toggle(ById(RequireMain(process.Id), "Capability-ca-audit"));
    WaitForText(() => RequireMain(process.Id), "CapabilityState-ca-audit", "Turned off by you");

    // Single-tier has no AD: OCSP is not available, and says why.
    Click(ById(RequireMain(process.Id), "Architecture-single-tier"));
    WaitForText(() => RequireMain(process.Id), "SummaryArchitecture", "Single-tier");
    WaitForText(() => RequireMain(process.Id), "CapabilityState-ocsp", "standalone CA");
    if (ById(RequireMain(process.Id), "Capability-ocsp").Current.IsEnabled)
        throw new Exception("OCSP should not be a choice without an enterprise CA.");
    WaitForText(() => RequireMain(process.Id), "CapabilityState-ndes", "enterprise CA");
    if (ById(RequireMain(process.Id), "Capability-ndes").Current.IsEnabled)
        throw new Exception("NDES should not be a choice without an enterprise CA.");
    if (!ById(RequireMain(process.Id), "Capability-ca-backup").Current.IsEnabled)
        throw new Exception("A CA backup drill should be available on Single-tier.");
    WaitForText(() => RequireMain(process.Id), "SummaryMachines", "1 machine · no Active Directory");
    Snap(RequireMain(process.Id), "01c-designer-single-tier");

    // Back on Standard, auditing stays off as the person left it, which is also Standard's default. OCSP is a choice again.
    Click(ById(RequireMain(process.Id), "Architecture-standard"));
    WaitForText(() => RequireMain(process.Id), "SummaryArchitecture", "Standard 2-tier");
    Toggle(ById(RequireMain(process.Id), "Capability-ocsp"));
    WaitForText(() => RequireMain(process.Id), "CapabilityState-ocsp", "Selected by you");
    WaitForHelp(process.Id, "SummaryMachines", "LAB-OCSP01");

    // NDES adds a server only while it is on. Turn it off again so the lab under test stays as it was.
    Toggle(ById(RequireMain(process.Id), "Capability-ndes"));
    WaitForHelp(process.Id, "SummaryMachines", "LAB-NDES01");
    Toggle(ById(RequireMain(process.Id), "Capability-ndes"));
    _ = WaitFor(() => FindById(process.Id, "SummaryMachines") is { } machines && !machines.Current.HelpText.Contains("LAB-NDES01", StringComparison.Ordinal) ? machines : null,
        "NDES removed from the inventory");

    // The key family is its own choice. This lab uses RSA, on a Custom hierarchy chosen on the design page.
    Click(ById(RequireMain(process.Id), "Crypto-rsa"));
    WaitForText(() => RequireMain(process.Id), "SummaryKey", "RSA-4096");
    WaitGone(process.Id, "CryptoNote");
    Click(ById(RequireMain(process.Id), "Architecture-custom"));
    WaitForText(() => RequireMain(process.Id), "SummaryArchitecture", "Custom");
    WaitForHelp(process.Id, "Architecture-custom", "Selected");
    WaitForText(() => RequireMain(process.Id), "CapabilityState-ocsp", "Selected by you");
    Snap(RequireMain(process.Id), "01e-designer-custom");
    Click(ById(RequireMain(process.Id), "DesignerContinue"));
    var suggested = ReadText(ById(RequireMain(process.Id), "ProjectNameBox"));
    if (!System.Text.RegularExpressions.Regex.IsMatch(suggested, @"^Custom lab - \d{4}-\d{2}-\d{2} \d{4}$"))
        throw new Exception("The suggested lab name should be the architecture and the time. It was: " + suggested);
    WaitForText(() => RequireMain(process.Id), "ChosenPresetSummary", "Online Responder (OCSP)");
    SetText(ById(RequireMain(process.Id), "ProjectNameBox"), "UI check lab");
    Click(ById(RequireMain(process.Id), "CreateProjectButton"));
    Click(WaitFor(() => FindOwned(process.Id, "ReadinessProceedButton"), "prerequisites"));
    WaitForText(() => RequireMain(process.Id), "SubtitleText", "Custom lab");
    WaitForText(() => RequireMain(process.Id), "SubtitleText", "isolated lab");
    // The lab opens on the design page. Before you build is first, and a waiting step such as VMs stays closed.
    WaitForText(() => RequireMain(process.Id), "StepStatus-design-choices", "Current");
    if (FindById(process.Id, "StepStatus-lab-boundary") is not null)
        throw new Exception("The lab boundary should be part of the design page, not its own step.");
    SetText(ById(RequireMain(process.Id), "OrganizationBox"), "Lab fixture");
    SetText(ById(RequireMain(process.Id), "ScopeBox"), "Isolated lab");

    // Typing marks the step unsaved. Save confirms with a toast; Discard asks, then puts back what was saved.
    WaitForText(() => RequireMain(process.Id), "UnsavedChanges", "Unsaved changes");
    // The toast lasts a few seconds, so look for it directly. WaitForText searches the page several times a look.
    var saving = RequireMain(process.Id);
    Click(ById(saving, "SaveProjectButton"));
    WaitFor(() => TryFind(saving, TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "SaveToast")) is { } toast
        && ReadText(toast).Contains("Saved", StringComparison.Ordinal) ? toast : null, "the saved toast");
    Snap(RequireMain(process.Id), "02b-saved-toast");
    WaitGone(process.Id, "UnsavedChanges");
    SetText(ById(RequireMain(process.Id), "ScopeBox"), "Throwaway scope");
    WaitForText(() => RequireMain(process.Id), "UnsavedChanges", "Unsaved changes");
    Snap(RequireMain(process.Id), "02a-unsaved");
    var discarding = Task.Run(() => Click(ById(RequireMain(process.Id), "DiscardChangesButton")));
    var discardQuestion = WaitFor(() => FindOwned(process.Id, "ChoiceDialog"), "the discard question");
    Click(ById(discardQuestion, "ChoicePrimary"));
    if (!discarding.Wait(TimeSpan.FromSeconds(15)))
        throw new Exception("Discard did not finish.");
    WaitForText(() => RequireMain(process.Id), "ScopeBox", "Isolated lab");
    WaitGone(process.Id, "UnsavedChanges");
    if (!ById(RequireMain(process.Id), "Section-ca").Current.HelpText.Contains("Finish Before you build first", StringComparison.Ordinal))
        throw new Exception("CA design should stay locked until the acknowledgment is saved.");
    if (!ById(RequireMain(process.Id), "Section-os").Current.HelpText.Contains("Finish Before you build first", StringComparison.Ordinal))
        throw new Exception("Operating system should name the acknowledgment, the section that has to be finished first.");
    if (FindById(process.Id, "LabDesignSummary") is not null)
        throw new Exception("The lab design stays hidden until the acknowledgment is saved.");
    WaitForText(() => RequireMain(process.Id), "StepStatus-lab-vms", "Locked");
    Click(ById(RequireMain(process.Id), "Step-lab-vms"));
    WaitForText(() => RequireMain(process.Id), "StatusText", "waiting on");
    WaitForText(() => RequireMain(process.Id), "JourneyStatus-lab-vms", "Locked");
    if (FindById(process.Id, "LockedStepBanner") is null)
        throw new Exception("Locked steps should display the read-only LockedStepBanner.");
    if (ById(RequireMain(process.Id), "RecordStepButton").Current.IsEnabled)
        throw new Exception("RecordStepButton must stay disabled when viewing a locked step.");
    Click(ById(RequireMain(process.Id), "Step-design-choices"));
    WaitForText(() => RequireMain(process.Id), "StepStatus-design-choices", "Current");
    // Until the person chooses, the inventory is open only on a page at least 1440 units wide. Then open it.
    {
        var main = RequireMain(process.Id);
        var units = main.Current.BoundingRectangle.Width / WindowScale(main);
        var shown = FindById(process.Id, "InventoryScroller") is not null;
        if (shown != units >= 1460 && Math.Abs(units - 1440) > 20)
            throw new Exception("At " + units.ToString("0") + " units wide the inventory should be " + (units >= 1440 ? "open" : "hidden") + ".");
        if (!shown)
            Click(ById(main, "SidePaneToggle"));
    }
    WaitForText(() => RequireMain(process.Id), "Inventory-LAB-DC01", "LAB-DC01");
    Snap(RequireMain(process.Id), "02-design-lab-section");

    Click(ById(RequireMain(process.Id), "SectionDone-disclaimer"));
    WaitForText(() => RequireMain(process.Id), "SectionError-disclaimer", "isolated from production");
    Toggle(WaitFor(() => FindById(process.Id, "Question-lab-isolated"), "isolation confirmation"));
    Click(ById(RequireMain(process.Id), "SectionDone-disclaimer"));
    WaitFor(() => FindById(process.Id, "SectionDone-ca"), "CA design to open");

    // The designer's choices are a summary here, never asked again.
    WaitForText(() => RequireMain(process.Id), "LabDesignSummary", "Custom · RSA-4096 · CRL distribution point, Online Responder (OCSP)");
    foreach (var asked in new[] { "Question-lab-preset", "Question-algorithm-intent", "Question-lab-revocation", "Question-directory-layout", "Question-directory-option-tier0" })
    {
        if (FindById(process.Id, asked) is not null)
            throw new Exception(asked + " is the lab designer's. The design page should not ask it again.");
    }

    // Reference text sits behind an info button that screen readers can read; the hint stays visible.
    var info = WaitFor(() => FindById(process.Id, "Info-hierarchy-intent"), "hierarchy info button");
    if (!info.Current.HelpText.Contains("A Custom lab chooses it here", StringComparison.Ordinal))
        throw new Exception("The hierarchy info button does not carry its details.");
    WaitForText(() => RequireMain(process.Id), "Hint-hierarchy-intent", "reopens the CA steps");

    // A Custom lab chooses its hierarchy here, from the lab default of two tiers, marked as the default.
    foreach (var (question, expected) in new[] { ("hierarchy-intent", "2 tiers"), ("ca-key-size-rsa", "4096") })
    {
        var chosen = Selected(ById(RequireMain(process.Id), "Question-" + question));
        if (!chosen.Contains(expected, StringComparison.Ordinal))
            throw new Exception(question + " should start at " + expected + ". It shows: " + chosen);
    }
    var hierarchyCombo = ById(RequireMain(process.Id), "Question-hierarchy-intent");
    ((ExpandCollapsePattern)hierarchyCombo.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
    var defaultTier = WaitFor(() => hierarchyCombo.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "Option-hierarchy-intent-ad-2")), "the two-tier option");
    if (defaultTier.Current.HelpText != "The lab default")
        throw new Exception("The two-tier option should be marked as the lab default.");
    if (hierarchyCombo.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, "Not answered")) is not null
        || hierarchyCombo.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "Option-hierarchy-intent-choose")) is not null)
        throw new Exception("A lab hierarchy should offer neither Not answered nor Choose for me.");
    var threeTier = hierarchyCombo.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "Option-hierarchy-intent-ad-3"));
    if (threeTier is null || !threeTier.Current.Name.Contains("planned", StringComparison.Ordinal))
        throw new Exception("The three-tier hierarchy should say it is planned.");
    Snap(RequireMain(process.Id), "02d-lab-defaults");
    ((ExpandCollapsePattern)hierarchyCombo.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Collapse();
    // The CA names, the URLs and the transfer are under More options, folded while they are the lab's own.
    WaitForText(() => RequireMain(process.Id), "MoreCount-ca", "at the lab defaults");
    if (!ById(RequireMain(process.Id), "More-ca").Current.Name.EndsWith("collapsed", StringComparison.Ordinal) || FindById(process.Id, "Question-ca-root-name") is not null)
        throw new Exception("More options should start folded in CA design.");
    Click(ById(RequireMain(process.Id), "More-ca"));
    _ = WaitFor(() => FindById(process.Id, "Question-ca-root-name"), "the root CA name under More options");
    // Two tiers have an offline root, so the design asks how files reach it: the transfer disk unless changed.
    if (!Selected(WaitFor(() => FindById(process.Id, "Question-ca-offline-transfer"), "the offline transfer question")).Contains("Transfer disk", StringComparison.Ordinal))
        throw new Exception("The offline root should start with the transfer disk.");

    ChooseOn(process.Id, "Question-hierarchy-intent", "AD integrated | 1 tier: online enterprise root CA");
    WaitGone(process.Id, "Question-ca-offline-transfer");
    // The key family changes in the lab design, which opens in place.
    Click(ById(RequireMain(process.Id), "LabDesignToggle"));
    Click(WaitFor(() => FindById(process.Id, "Crypto-pqc"), "the key families"));
    WaitForHelp(process.Id, "Crypto-pqc", "Selected");
    WaitForText(() => RequireMain(process.Id), "CryptoNote", "not a production recommendation");
    WaitFor(() => FindById(process.Id, "Question-ca-key-size-pqc"), "the ML-DSA parameter set");
    // Where the key is kept is a card in the lab design. Hardware and back leaves the lab with a software key.
    WaitForHelp(process.Id, "KeyProtection-software", "Selected");
    Click(ById(RequireMain(process.Id), "KeyProtection-custom"));
    WaitForHelp(process.Id, "KeyProtection-custom", "Selected");
    Click(ById(RequireMain(process.Id), "KeyProtection-software"));
    WaitForHelp(process.Id, "KeyProtection-software", "Selected");
    Snap(RequireMain(process.Id), "02e-design-page-designer");
    // The operating system stays locked until CA design is finished, so finish it while it still uses ML-DSA.
    Click(ById(RequireMain(process.Id), "SectionDone-ca"));
    // ML-DSA rules out Windows Server 2022: the option stays listed, turned off, with the reason.
    var osCombo = WaitFor(() => FindById(process.Id, "Question-lab-os-version"), "the OS version");
    ((ExpandCollapsePattern)osCombo.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
    var server2022 = WaitFor(() => osCombo.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "Option-lab-os-version-2022")), "the 2022 option");
    if (server2022.Current.IsEnabled || !server2022.Current.Name.Contains("ML-DSA, which needs 2025", StringComparison.Ordinal))
        throw new Exception("Windows Server 2022 should be off while the CA design uses ML-DSA. It reads: " + server2022.Current.Name);
    Snap(RequireMain(process.Id), "02c-2022-ruled-out");
    ((ExpandCollapsePattern)osCombo.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Collapse();
    Click(ById(RequireMain(process.Id), "Section-ca"));
    Click(WaitFor(() => FindById(process.Id, "Crypto-rsa"), "RSA in the lab design"));
    WaitGone(process.Id, "Question-ca-key-size-pqc");
    ChooseOn(process.Id, "Question-ca-key-size-rsa", "3072 bits");
    WaitForText(() => RequireMain(process.Id), "Inventory-LAB-ROOTCA01", "LAB-ROOTCA01");
    WaitForText(() => RequireMain(process.Id), "Inventory-LAB-PKIWEB01", "LAB-PKIWEB01");
    WaitForText(() => RequireMain(process.Id), "Inventory-LAB-OCSP01", "LAB-OCSP01");
    // The URLs follow the domain until the person types their own.
    WaitForText(() => RequireMain(process.Id), "Question-ca-http-url", "http://pki.corp.local/pki");
    WaitForText(() => RequireMain(process.Id), "Question-ca-ocsp-url", "http://ocsp.corp.local/ocsp");
    WaitForText(() => RequireMain(process.Id), "Follows-ca-http-url", "Follows the forest root");
    Snap(RequireMain(process.Id), "03a-revocation-urls");
    // Done saves a URL the person typed. It does not wait for the Save button or for Record.
    SetText(ById(RequireMain(process.Id), "Question-ca-http-url"), "http://crl.corp.local/certs");
    Click(ById(RequireMain(process.Id), "SectionDone-ca"));
    Click(WaitFor(() => FindById(process.Id, "Section-ca"), "the CA section again"));
    WaitForText(() => RequireMain(process.Id), "Question-ca-http-url", "http://crl.corp.local/certs");
    WaitForText(() => RequireMain(process.Id), "MoreCount-ca", "1 not at the lab default");
    WaitForHelp(process.Id, "More-ca", "CRL and CA certificate URL");
    SetText(ById(RequireMain(process.Id), "Question-ca-http-url"), "http://pki.corp.local/pki");
    Click(ById(RequireMain(process.Id), "SectionDone-ca"));
    WaitForText(() => RequireMain(process.Id), "SectionSummary-ca", "RSA");
    Click(WaitFor(() => FindById(process.Id, "SectionDone-os"), "the operating system section"));

    // Directory: DNS, and one domain by default. The child domain is a capability in the lab design.
    // DNS and the NetBIOS names are under More options.
    Click(WaitFor(() => FindById(process.Id, "More-directory"), "More options in Directory"));
    ChooseOn(process.Id, "Question-lab-dns", "AD-integrated DNS on the domain controller");
    // One domain is corp.local (CORP). With the child domain, the servers join hq.corp.local (HQ) under it.
    WaitForExact(process.Id, "Question-directory-domain", "corp.local");
    WaitForExact(process.Id, "Question-directory-netbios", "CORP");
    if (FindById(process.Id, "Inventory-LAB-DC02") is not null)
        throw new Exception("A lab should start with one domain.");
    Toggle(ById(RequireMain(process.Id), "Capability-child-domain"));
    WaitForExact(process.Id, "Question-directory-forest-root", "corp.local");
    WaitForExact(process.Id, "Question-directory-domain", "hq.corp.local");
    WaitForExact(process.Id, "Question-directory-netbios", "HQ");
    WaitForText(() => RequireMain(process.Id), "Inventory-LAB-DC02", "LAB-DC02");
    WaitFor(() => FindById(process.Id, "StepStatus-lab-child-domain"), "the child domain step");
    Snap(RequireMain(process.Id), "03b-directory-child");
    // This check carries on with one domain, which its directory check sample was collected from.
    Toggle(ById(RequireMain(process.Id), "Capability-child-domain"));
    WaitGone(process.Id, "Question-directory-forest-root");
    WaitForExact(process.Id, "Question-directory-domain", "corp.local");
    Click(ById(RequireMain(process.Id), "LabDesignToggle"));
    WaitGone(process.Id, "Capability-child-domain");
    SetText(ById(RequireMain(process.Id), "Question-directory-domain"), "lab.example");
    SetText(ById(RequireMain(process.Id), "Question-directory-netbios"), "LAB");
    Click(ById(RequireMain(process.Id), "SectionDone-directory"));
    WaitForText(() => RequireMain(process.Id), "SectionSummary-directory", "lab.example");
    WaitGone(process.Id, "Inventory-LAB-DC02");
    WaitGone(process.Id, "StepStatus-lab-child-domain");

    // Machines, then network. Auto hides the address box. The uplink follows the Hyper-V build.
    ChooseOn(process.Id, "Question-lab-vm-build", "Hyper-V script (from a sysprepped VHDX)");
    ChooseOn(process.Id, "Question-lab-test-machines", "A Windows 11 client");
    WaitForText(() => RequireMain(process.Id), "Inventory-LAB-CL01", "LAB-CL01");
    Click(ById(RequireMain(process.Id), "SectionDone-machines"));
    WaitForText(() => RequireMain(process.Id), "SectionSummary-machines", "Hyper-V script");
    if (!Selected(WaitFor(() => FindById(process.Id, "Question-lab-address-mode"), "the address mode")).Contains("Auto", StringComparison.Ordinal))
        throw new Exception("The lab should propose its address space.");
    if (FindById(process.Id, "Question-lab-network") is not null)
        throw new Exception("Auto should hide the address box.");
    WaitFor(() => FindById(process.Id, "Question-lab-uplink"), "the uplink, which follows a Hyper-V build");
    if (!Selected(ById(RequireMain(process.Id), "Question-lab-firewall")).Contains("Role defaults", StringComparison.Ordinal))
        throw new Exception("A new lab should record role defaults.");
    // RPC planning is under More options.
    if (FindById(process.Id, "Question-lab-rpc-dc") is not null)
        throw new Exception("RPC planning should be folded under More options.");
    Snap(RequireMain(process.Id), "03g-network-folded");
    Click(ById(RequireMain(process.Id), "More-network"));
    WaitFor(() => FindById(process.Id, "Question-lab-rpc-dc"), "domain controller RPC, because this lab has one");
    ChooseOn(process.Id, "Question-lab-rpc-dc", "Plan a static RPC range for the domain controllers");
    WaitForText(() => RequireMain(process.Id), "Question-lab-rpc-dc-range", "40000-42000");
    ChooseOn(process.Id, "Question-lab-rpc-ca", "Pin CertSrv Request to one TCP port");
    WaitForText(() => RequireMain(process.Id), "Question-lab-rpc-ca-port", "42001");
    ChooseOn(process.Id, "Question-lab-rpc-dc", "Dynamic RPC (Windows default)");
    ChooseOn(process.Id, "Question-lab-rpc-ca", "Dynamic RPC (Windows default)");
    WaitGone(process.Id, "Question-lab-rpc-dc-range");
    WaitGone(process.Id, "Question-lab-rpc-ca-port");
    Click(ById(RequireMain(process.Id), "SectionDone-network"));
    Snap(RequireMain(process.Id), "03-design-complete");

    // With every section complete the design is ready, so Record and continue replaces Record step.
    if (FindById(process.Id, "RecordStepButton") is { Current.IsOffscreen: false })
        throw new Exception("Record step should give way to Record and continue on a step that is ready.");
    Click(ById(RequireMain(process.Id), "RecordContinueButton"));
    WaitForText(() => RequireMain(process.Id), "StepStatus-design-choices", "Done");
    WaitForText(() => RequireMain(process.Id), "JourneyStatus-lab-vms", "Active");
    // The VM step is guided: host settings first, then Build per VM. Build waits for the host settings.
    if (ById(RequireMain(process.Id), "BuildFor-dc").Current.IsEnabled)
        throw new Exception("Build should wait for the host settings.");
    SetText(ById(RequireMain(process.Id), "HostServerTemplate"), @"templates\ws.vhdx");
    Click(ById(RequireMain(process.Id), "HostSave"));
    WaitForText(() => RequireMain(process.Id), "HostError", "full path");
    SetText(ById(RequireMain(process.Id), "HostServerTemplate"), @"D:\Hyper-V\Templates\WS2025-Desktop.vhdx");
    SetText(ById(RequireMain(process.Id), "HostMemory"), "6");
    Snap(RequireMain(process.Id), "03-host");
    Click(ById(RequireMain(process.Id), "HostSave"));
    WaitForText(() => RequireMain(process.Id), "HostSwitch", "Internal switch PKI-LabNet");
    WaitForText(() => RequireMain(process.Id), "BuildProgress", "0 of 5 built");

    // Names and addresses are confirmed before the first build, since a built VM keeps its name.
    if (ById(RequireMain(process.Id), "BuildFor-dc").Current.IsEnabled)
        throw new Exception("Build should wait for the names and addresses to be confirmed.");
    WaitForText(() => RequireMain(process.Id), "ConfirmWarning", "rename servers and change static IPs");
    Click(ById(RequireMain(process.Id), "ConfirmInventory"));
    WaitForText(() => RequireMain(process.Id), "ConfirmState", "Confirmed");

    // A host check that says STOP ends the guide there, and the row says so.
    var stopping = Task.Run(() => Click(ById(RequireMain(process.Id), "BuildFor-root-ca")));
    var stopWindow = WaitFor(() => FindPreview(process.Id), "the root CA build guide");
    Click(ById(stopWindow, "GuideStop"));
    if (!stopping.Wait(TimeSpan.FromSeconds(15)))
        throw new Exception("Stop did not close the guide.");
    WaitForText(() => RequireMain(process.Id), "Pipeline-LAB-ROOTCA01-1", "Host: stopped here");
    WaitForText(() => RequireMain(process.Id), "Pipeline-LAB-ROOTCA01-2", "Create: not reached");
    WaitForText(() => RequireMain(process.Id), "BuildState-root-ca", "Not built");

    // Build walks one VM: prepare the host, create the VM, set it up, then mark it built.
    var building = Task.Run(() => Click(ById(RequireMain(process.Id), "BuildFor-dc")));
    var buildWindow = WaitFor(() => FindPreview(process.Id), "the build guide");
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-1-1", "$vm       = 'LAB-DC01'");
    if (Environment.GetEnvironmentVariable("FOUNDRY_UICHECK_SHOTS") is { Length: > 0 } shotFolder)
        File.WriteAllText(Path.Combine(shotFolder, "hostcheck-LAB-DC01.ps1"), ReadText(ById(buildWindow, "GuideCommand-1-1")));
    WaitForText(() => FindPreview(process.Id)!, "PasteWarning", "Paste into Notepad first");
    Snap(buildWindow, "03c-host-check");
    Toggle(ById(buildWindow, "ConfirmCommand-1-3"));
    Click(ById(buildWindow, "GuideNext"));
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-2-1", "-CreateInternalSwitch -HostAddress 10.10.10.1/24 -VmRoot 'D:\\Hyper-V\\Lab' -VmName LAB-DC01 -MemoryStartupBytes 6GB -Start");
    Click(ById(buildWindow, "GuideNext"));
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-3-2", "Rename-Computer -NewName LAB-DC01 -Restart");
    Snap(buildWindow, "03d-build-guide");
    // The guide is owned by the main window: no taskbar button of its own, and its title bar on the screen.
    var guideWindow = Shots.TopWindows(process.Id).SingleOrDefault(item => item.Title == "Build LAB-DC01")
        ?? throw new Exception("The build guide is not a top-level window of the app.");
    if (guideWindow.AppWindow)
        throw new Exception("The build guide has its own taskbar button: " + guideWindow);
    if (guideWindow.Top < Shots.WorkTop() || guideWindow.Bottom > Shots.WorkBottom())
        throw new Exception("The build guide is not on the screen: " + guideWindow);
    Click(ById(buildWindow, "ConfirmImportButton"));
    if (!building.Wait(TimeSpan.FromSeconds(15)))
        throw new Exception("The build guide did not close.");
    RequireCollapsed(WaitFor(() => FindById(process.Id, "BuiltMachines"), "built group"), true);
    WaitForText(() => RequireMain(process.Id), "BuildState-dc", "Built");
    WaitForText(() => RequireMain(process.Id), "Inventory-LAB-DC01", "built");
    WaitForText(() => RequireMain(process.Id), "Pipeline-LAB-DC01-1", "Host: done");
    WaitForText(() => RequireMain(process.Id), "Pipeline-LAB-DC01-2", "Create: done");
    WaitForText(() => RequireMain(process.Id), "Pipeline-LAB-DC01-3", "Set up: done");
    Snap(RequireMain(process.Id), "03e-vms-built");

    // The folder, the script and the read-only template are one-time: the next VM's guide folds them, and keeps the host check.
    var nextBuild = Task.Run(() => Click(ById(RequireMain(process.Id), "BuildFor-pki-web")));
    var nextWindow = WaitFor(() => FindPreview(process.Id), "the second build guide");
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-1-1", "$vm       = 'LAB-PKIWEB01'");
    WaitFor(() => FindPreview(process.Id)?.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "GuideDone-1-2")), "the saved script, folded");
    WaitFor(() => FindPreview(process.Id)?.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "GuideDone-1-3")), "the read-only template, folded");
    Snap(nextWindow, "03f-host-prepared");
    Click(ById(nextWindow, "CancelImportButton"));
    if (!nextBuild.Wait(TimeSpan.FromSeconds(15)))
        throw new Exception("The second build guide did not close.");
    WaitForText(() => RequireMain(process.Id), "BuildState-pki-web", "Not built");

    // The per-VM commands, the script and the address rows sit in Manual steps.
    Click(ById(RequireMain(process.Id), "ManualSteps"));
    WaitForText(() => RequireMain(process.Id), "VmsFor-servers", "LAB-DC01, LAB-ROOTCA01, LAB-PKIWEB01, LAB-OCSP01");
    WaitForText(() => RequireMain(process.Id), "InventoryAddress-dc", "10.10.10.10");
    WaitForText(() => RequireMain(process.Id), "AddressFor-dc", "LAB-DC01 · 10.10.10.10");
    // Each server's commands sit in a collapsed row with Copy on it; Expand all opens every row.
    if (FindById(process.Id, "Copy-AddressFor-dc") is null)
        throw new Exception("The domain controller's address row has no Copy button.");
    Click(ById(RequireMain(process.Id), "ExpandAll-addresses"));
    WaitForText(() => RequireMain(process.Id), "ExpandAll-addresses", "Collapse all");

    // Static IPs can change too, but only inside the design's lab network.
    Click(ById(RequireMain(process.Id), "InventoryChangeIps"));
    SetText(WaitFor(() => FindById(process.Id, "InventoryIp-pki-web"), "web server address box"), "192.168.1.30");
    Click(ById(RequireMain(process.Id), "InventorySaveIps"));
    WaitForText(() => RequireMain(process.Id), "InventoryNameError", "outside the lab network 10.10.10.0/24");
    Snap(RequireMain(process.Id), "03c-change-ips");
    SetText(ById(RequireMain(process.Id), "InventoryIp-pki-web"), "10.10.10.80");
    Click(ById(RequireMain(process.Id), "InventorySaveIps"));
    WaitForText(() => RequireMain(process.Id), "InventoryAddress-pki-web", "10.10.10.80");
    WaitForText(() => RequireMain(process.Id), "AddressFor-pki-web", "LAB-PKIWEB01 · 10.10.10.80");
    Click(ById(RequireMain(process.Id), "InventoryResetIps"));
    WaitForText(() => RequireMain(process.Id), "AddressFor-pki-web", "LAB-PKIWEB01 · 10.10.10.30");
    Snap(RequireMain(process.Id), "03a-vms");

    // Until a machine is built, the person can rename it. A bad name is refused; a good one flows into the commands.
    Click(ById(RequireMain(process.Id), "InventoryRename"));
    SetText(WaitFor(() => FindById(process.Id, "InventoryName-pki-web"), "web server name box"), "LAB_WEB");
    if (ById(RequireMain(process.Id), "InventoryName-dc").Current.IsEnabled)
        throw new Exception("A VM marked built should keep its name.");
    Click(ById(RequireMain(process.Id), "InventorySaveNames"));
    WaitForText(() => RequireMain(process.Id), "InventoryNameError", "letters, digits and hyphens");
    Snap(RequireMain(process.Id), "03b-rename-servers");
    SetText(ById(RequireMain(process.Id), "InventoryName-pki-web"), "lab-web01");
    Click(ById(RequireMain(process.Id), "InventorySaveNames"));
    WaitForText(() => RequireMain(process.Id), "Inventory-LAB-WEB01", "LAB-WEB01");
    WaitForText(() => RequireMain(process.Id), "VmsFor-servers", "LAB-DC01, LAB-ROOTCA01, LAB-WEB01, LAB-OCSP01");
    WaitForText(() => RequireMain(process.Id), "ConfirmWarning", "changed since you confirmed");
    Click(ById(RequireMain(process.Id), "InventoryResetNames"));
    WaitForText(() => RequireMain(process.Id), "VmsFor-servers", "LAB-DC01, LAB-ROOTCA01, LAB-PKIWEB01, LAB-OCSP01");
    foreach (var step in new[] { "lab-pki-web", "lab-ca-publishing", "lab-online-responder" })
        WaitForText(() => RequireMain(process.Id), "StepStatus-" + step, "Locked");
    WaitForText(() => RequireMain(process.Id), "VmsFor-clients", "LAB-CL01");
    Click(ById(RequireMain(process.Id), "RecordContinueButton"));

    WaitForText(() => RequireMain(process.Id), "JourneyStatus-lab-server-readiness", "Active");
    // Recording the VM step leaves names open: each built VM keeps its own.
    _ = WaitFor(() => FindById(process.Id, "InventoryRename"), "Rename servers after the VM step");
    WaitForText(() => RequireMain(process.Id), "ReadinessFor-enterprise-ca", "Not imported yet");
    WaitForText(() => RequireMain(process.Id), "ReadinessProgress", "0 of 5 servers imported");
    if (FindById(process.Id, "ManualSteps") is null || FindById(process.Id, "ToggleScript-lab-server-readiness") is not null)
        throw new Exception("The readiness script tools should be folded into Manual steps.");
    Click(ById(RequireMain(process.Id), "RecordStepButton"));
    WaitForText(() => RequireMain(process.Id), "JourneyError", "Import at least one server readiness observation");
    Toggle(ById(RequireMain(process.Id), "SkipReadinessCollection"));
    WaitFor(() => FindById(process.Id, "RecordContinueButton") is { Current.IsOffscreen: false } ready ? ready : null, "record and continue after skipping collection");
    WaitForText(() => RequireMain(process.Id), "ReadinessProgress", "Collection skipped");
    Toggle(ById(RequireMain(process.Id), "SkipReadinessCollection"));
    WaitFor(() => FindById(process.Id, "RecordStepButton") is { Current.IsOffscreen: false } record ? record : null, "record step after turning the skip off");
    Click(ById(RequireMain(process.Id), "RecordStepButton"));
    WaitForText(() => RequireMain(process.Id), "JourneyError", "Import at least one server readiness observation");

    var sample = ById(RequireMain(process.Id), "ImportSample-lab-server-readiness");
    var sampling = Task.Run(() => Click(sample));
    var samplePreview = WaitFor(() => FindPreview(process.Id), "readiness preview");
    if (!ReadText(ById(samplePreview, "PreviewBody")).Contains("Synthetic: yes", StringComparison.Ordinal))
        throw new Exception("The readiness preview did not mark the sample as synthetic.");
    Click(ById(samplePreview, "ConfirmImportButton"));
    if (!sampling.Wait(TimeSpan.FromSeconds(15)))
        throw new Exception("Sample import did not finish.");
    WaitForText(() => RequireMain(process.Id), "StatusText", "The step is not recorded");
    WaitForText(() => RequireMain(process.Id), "ReadinessFor-domain-controller", "Imported from LABDC");
    WaitForText(() => RequireMain(process.Id), "Inventory-LAB-DC01", "read");
    // Each readiness row has Collect: a guide through putting the script on the server, running it, and importing.
    var rowImport = FindById(process.Id, "ImportFor-enterprise-ca")
        ?? throw new Exception("The enterprise CA readiness row has no Collect button.");
    var pasting = Task.Run(() => Click(rowImport));
    var pasteWindow = WaitFor(() => FindPreview(process.Id), "the collect guide");
    // The VMs step named and addressed it, so the guide opens its Hyper-V console instead.
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-1-1", "vmconnect.exe localhost LAB-ROOTCA01");
    if (ReadText(ById(FindPreview(process.Id)!, "GuideCommand-1-2")).Contains("Rename-Computer", StringComparison.Ordinal))
        throw new Exception("The readiness guide should not repeat the name and address step.");
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-1-2", "lines of Get-LabServerReadiness.ps1");
    Snap(pasteWindow, "04a-collect-step1");
    Click(ById(pasteWindow, "GuideNext"));
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-2-1", @"-IntendedRole enterprise-ca -OutputPath C:\PkiFoundry\server-readiness-LAB-ROOTCA01.json");
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-2-1", "Set-Clipboard");
    Click(ById(pasteWindow, "GuideNext"));
    // The last page imports: Paste JSON first, with the command that puts that server's file on the clipboard.
    pasteWindow = WaitFor(() => FindPreview(process.Id) is { } open && open.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "ImportPasteBox")) is not null ? open : null, "the import page");
    if (!ReadText(ById(pasteWindow, "ClipboardCommand")).Contains(@"server-readiness-LAB-ROOTCA01.json -Raw | Set-Clipboard", StringComparison.Ordinal))
        throw new Exception("The clipboard command does not name the root CA's file: " + ReadText(ById(pasteWindow, "ClipboardCommand")));
    SetText(ById(pasteWindow, "ImportPasteBox"), "not json");
    WaitForText(() => FindPreview(process.Id)!, "ImportCheck", "cannot be imported");
    if (ById(pasteWindow, "ConfirmImportButton").Current.IsEnabled)
        throw new Exception("Import is offered for text that is not an observation.");
    SetText(ById(pasteWindow, "ImportPasteBox"), "\uFEFF  " + File.ReadAllText(Path.Combine(root, "fixtures", "discovery", "server-readiness.synthetic.json")) + "\r\n");
    WaitForText(() => FindPreview(process.Id)!, "ImportCheck", "collected for Domain controller");
    if (!ById(pasteWindow, "ConfirmImportButton").Current.IsEnabled)
        throw new Exception("Import is not offered for pasted readiness JSON.");
    Snap(pasteWindow, "04b-import-paste");
    Click(ById(pasteWindow, "CancelImportButton"));
    if (!pasting.Wait(TimeSpan.FromSeconds(15)))
        throw new Exception("The import window did not close.");
    WaitFor(() => FindById(process.Id, "Findings-ReadinessFor-domain-controller"), "the domain controller's notes on its row");
    if (FindById(process.Id, "ObservationTable") is not null)
        throw new Exception("The lab readiness step should not show the imported-servers table.");
    Snap(RequireMain(process.Id), "04-readiness");
    Click(WaitFor(() => FindById(process.Id, "RecordContinueButton"), "record and continue after import"));
    WaitForText(() => RequireMain(process.Id), "JourneyStatus-lab-ad-ds-dns", "Active");
    // New forest opens with a guided popup card; the target paste, script tools and hashes fold into Manual steps.
    WaitFor(() => FindById(process.Id, "ForestGuide-lab-ad-ds-dns"), "the New forest guide button");
    Click(ById(RequireMain(process.Id), "ManualSteps"));
    WaitForText(() => RequireMain(process.Id), "TargetFile-lab-ad-ds-dns", "lab-directory.target.json");
    Click(ById(RequireMain(process.Id), "CopyScript-lab-ad-ds-dns"));
    WaitForText(() => RequireMain(process.Id), "StatusText", "did not run it");
    WaitForText(() => RequireMain(process.Id), "ScriptHashes-lab-ad-ds-dns", "New-LabDirectory.ps1");
    var adcs = ReadText(ById(RequireMain(process.Id), "StepStatus-lab-ad-cs"));
    if (!adcs.Contains("Locked", StringComparison.Ordinal))
        throw new Exception("AD CS became active before the directory lab was recorded. Status: " + adcs);

    // The forest, then its check, then Join: each member server joins the new domain, guided one at a time.
    Click(WaitFor(() => FindById(process.Id, "RecordContinueButton"), "record the forest"));
    WaitForText(() => RequireMain(process.Id), "JourneyStatus-lab-directory-check", "Active");
    Click(ById(RequireMain(process.Id), "RecordStepButton"));
    WaitForText(() => RequireMain(process.Id), "JourneyError", "Import the directory check");
    // "In place" replaced the old way to skip the check. Only a lab that already used that skip still shows it.
    if (FindById(process.Id, "SkipDirectoryCheck") is not null)
        throw new Exception("A new lab offers the old way to skip the directory check.");
    var checkSample = Task.Run(() => Click(ById(RequireMain(process.Id), "ImportSample-lab-directory-check")));
    Click(ById(WaitFor(() => FindPreview(process.Id), "the directory check preview"), "ConfirmImportButton"));
    if (!checkSample.Wait(TimeSpan.FromSeconds(15)))
        throw new Exception("The directory check import did not finish.");
    Click(WaitFor(() => FindById(process.Id, "RecordContinueButton"), "record the check"));
    WaitForText(() => RequireMain(process.Id), "JoinProgress", "0 of 4 joined");
    if (ReadText(ById(RequireMain(process.Id), "StepStatus-lab-ad-cs")).Contains("Locked", StringComparison.Ordinal) is false)
        throw new Exception("AD CS should stay locked until the Join step is recorded.");
    var joining = Task.Run(() => Click(ById(RequireMain(process.Id), "JoinFor-root-ca")));
    var joinWindow = WaitFor(() => FindPreview(process.Id), "the join guide");
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-1-1", "vmconnect.exe localhost LAB-ROOTCA01");
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-1-2", "lines of Join-LabDomain.ps1");
    Click(ById(joinWindow, "GuideNext"));
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-2-1", @".\Join-LabDomain.ps1 -Lab -DomainName lab.example -ExpectedName LAB-ROOTCA01 -DnsServer 10.10.10.10 -JoinAccount LAB\Administrator");
    Snap(joinWindow, "06a-join-guide");
    Click(ById(joinWindow, "GuideNext"));
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-3-1", "Restart-Computer");
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-3-2", "PartOfDomain");
    Click(ById(joinWindow, "ConfirmImportButton"));
    if (!joining.Wait(TimeSpan.FromSeconds(15)))
        throw new Exception("The join guide did not close.");
    RequireCollapsed(WaitFor(() => FindById(process.Id, "JoinedMachines"), "joined group"), true);
    WaitForText(() => RequireMain(process.Id), "JoinState-root-ca", "Joined");
    WaitForText(() => RequireMain(process.Id), "Pipeline-LAB-ROOTCA01-3", "Check: done");
    WaitForText(() => RequireMain(process.Id), "JoinProgress", "1 of 4 joined");
    WaitForText(() => RequireMain(process.Id), "Inventory-LAB-ROOTCA01", "joined");
    Click(ById(RequireMain(process.Id), "RecordStepButton"));
    WaitForText(() => RequireMain(process.Id), "JourneyError", "Not marked yet: LAB-PKIWEB01");
    Snap(RequireMain(process.Id), "06-join");
    // Each server locks on its own: the built domain controller and the joined root keep their names, the rest stay open.
    WaitForText(() => RequireMain(process.Id), "InventoryNamesLocked", "LAB-PKIWEB01, LAB-OCSP01, LAB-CL01 are not built yet");
    Click(ById(RequireMain(process.Id), "InventoryRename"));
    var dcName = WaitFor(() => FindById(process.Id, "InventoryName-dc"), "the domain controller's name box");
    if (dcName.Current.IsEnabled || !dcName.Current.HelpText.Contains("so its name", StringComparison.Ordinal))
        throw new Exception("A built server's name should stay locked. Help: " + dcName.Current.HelpText);
    if (ById(RequireMain(process.Id), "InventoryName-root-ca").Current.IsEnabled)
        throw new Exception("A joined server's name should stay locked.");
    if (!ById(RequireMain(process.Id), "InventoryName-pki-web").Current.IsEnabled)
        throw new Exception("A server that is not built yet should stay renamable.");
    Snap(RequireMain(process.Id), "06b-rename-open-servers");
    Click(ById(RequireMain(process.Id), "InventoryCancelNames"));
    foreach (var member in new[] { "pki-web", "ocsp", "client" })
    {
        var marking = Task.Run(() => Click(ById(RequireMain(process.Id), "JoinFor-" + member)));
        var memberGuide = WaitFor(() => FindPreview(process.Id), "the join guide for " + member);
        Click(ById(memberGuide, "GuideNext"));
        Click(WaitFor(() => FindPreview(process.Id)?.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "GuideAlreadyDone")), "already joined"));
        if (!marking.Wait(TimeSpan.FromSeconds(15)))
            throw new Exception("The join guide for " + member + " did not close.");
        RequireCollapsed(WaitFor(() => FindById(process.Id, "JoinedMachines"), "joined group"), true);
        WaitForText(() => RequireMain(process.Id), "JoinState-" + member, "Joined");
    }

    // AD CS: one card for the enterprise root, with the design's key, and a guide that runs its line.
    // The PKI web server is shared, so it closes the foundation; the CA is the first step of the hierarchy's group.
    Click(WaitFor(() => FindById(process.Id, "RecordContinueButton"), "record the join"));
    WaitForText(() => RequireMain(process.Id), "StepStatus-lab-pki-web", "Current");
    WaitForText(() => RequireMain(process.Id), "StepBreadcrumb", "Foundation");
    Click(ById(RequireMain(process.Id), "Step-lab-ad-cs"));
    WaitForText(() => RequireMain(process.Id), "StepBreadcrumb", "RSA hierarchy");
    WaitForText(() => RequireMain(process.Id), "CaProgress", "RSA 3072-bit, signed with SHA-256");
    WaitForText(() => RequireMain(process.Id), "CaState-lab-ad-cs", "Not installed");
    Click(ById(RequireMain(process.Id), "RecordStepButton"));
    WaitForText(() => RequireMain(process.Id), "JourneyError", "Mark LAB-ROOTCA01 installed with RSA-3072");
    var installing = Task.Run(() => Click(ById(RequireMain(process.Id), "CaInstallFor-lab-ad-cs")));
    var caGuide = WaitFor(() => FindPreview(process.Id), "the CA guide");
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-1-2", "lines of New-LabEnterpriseRootCa.ps1");
    Click(ById(caGuide, "GuideNext"));
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-2-1", "-CACommonName \"Lab fixture Internal Root CA - RSA 3072\" -KeyAlgorithm RSA-3072");
    Snap(caGuide, "07a-ca-guide");
    Click(ById(caGuide, "GuideNext"));
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-3-1", "Get-Service CertSvc");
    Click(ById(caGuide, "ConfirmImportButton"));
    if (!installing.Wait(TimeSpan.FromSeconds(15)))
        throw new Exception("The CA guide did not close.");
    WaitForText(() => RequireMain(process.Id), "CaState-lab-ad-cs", "RSA-3072");
    WaitForText(() => RequireMain(process.Id), "Pipeline-LAB-ROOTCA01-3", "Check: done");
    Snap(RequireMain(process.Id), "07-ad-cs");

    // The second lab, and the pages between labs, are --second-lab. It starts from a saved lab, so both can run at once.
    process.CloseMainWindow();
    if (!process.WaitForExit(8000))
        process.Kill(entireProcessTree: true);
    Console.WriteLine("UI check passed.");
    return 0;
}
catch (Exception ex)
{
    Console.WriteLine("UI check failed: " + ex);
    try
    {
        if (FindMain(process.Id) is { } failedWindow)
            Snap(failedWindow, "zz-failure");
    }
    catch (Exception snapEx)
    {
        Console.WriteLine("Snap failed: " + snapEx.Message);
    }

    try
    {
        Dump(process.Id);
    }
    catch (Exception dumpEx)
    {
        Console.WriteLine("Dump failed: " + dumpEx.Message);
    }

    if (!process.HasExited)
        process.Kill(entireProcessTree: true);
    return 1;
}
finally
{
    try
    {
        if (Directory.Exists(projects))
            Directory.Delete(projects, recursive: true);
    }
    catch (IOException)
    {
        // The app may still hold a file for a moment. The folder is in temp.
    }
}

/// <summary>
/// Saves a PNG of the window when FOUNDRY_UICHECK_SHOTS names a folder. For looking at layout changes; the check passes either way.
/// </summary>
/// <summary>Notes on any step and inside a guide (ADR 034): added, reported, resolved, removed, and still there after a restart of the page.</summary>
static void CheckCeremony(int processId, Func<string, AutomationElement> Field, Func<AutomationElement> Guide)
{
    AutomationElement Main() => RequireMain(processId);
    AutomationElement Dialog() => WaitFor(() => FindById(processId, "SealStepWindow") ?? TryFind(AutomationElement.RootElement, TreeScope.Descendants,
        new AndCondition(new PropertyCondition(AutomationElement.ProcessIdProperty, processId), new PropertyCondition(AutomationElement.AutomationIdProperty, "SealStepWindow"))), "the seal dialog");

    // The charter offers a dry run before anyone is named.
    Click(Field("Step-lab-ceremony-charter"));
    WaitForText(Main, "SoloDryRunText", "nothing was witnessed");
    SetText(Field("SoloName"), "");
    Click(Field("SoloStart"));
    WaitForText(Main, "SoloError", "Enter your name");
    SetText(Field("SoloName"), "Sam Lee");
    Snap(Main(), "ceremony-solo-offer");
    Click(Field("SoloStart"));
    WaitForText(Main, "SoloDryRunText", "You take every role");
    WaitForText(Main, "CeremonyBannerText", "Solo dry run, not witnessed");
    SetText(Field("CharterPurpose"), "Rehearse the root key ceremony.");
    Toggle(Field("CharterAgree-Sam Lee"));
    Click(Field("CharterSave"));
    Click(Field("WitnessAndSeal"));
    Toggle(ById(Dialog(), "SealAttest"));
    Click(ById(Dialog(), "SealContinue"));
    Toggle(WaitFor(() => TryFind(Dialog(), TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "Agree-Sam Lee")), "the person who agrees"));
    Click(ById(Dialog(), "SealConfirm"));
    WaitForText(Main, "CeremonyBannerText", "1 of 6 key steps sealed");
    Snap(Main(), "ceremony-charter-sealed");

    // A step outside the ceremony is recorded, not sealed.
    Click(Field("Step-lab-server-readiness"));
    if (FindById(processId, "WitnessAndSeal") != null) throw new Exception("Reading the server asks for a seal.");

    // The signing step's guide hands over both scripts. It is a preview until the root is installed.
    Click(Field("Step-lab-root-sign-sample"));
    WaitForText(Main, "JourneyStatus-lab-root-sign-sample", "Locked");
    Snap(Main(), "ceremony-sign-step");
    Click(Field("StepGuide-lab-root-sign-sample"));
    WaitFor(() => FindPreview(processId), "the signing guide");
    Snap(Guide(), "ceremony-sign-guide");
    Click(ById(Guide(), "CancelImportButton"));
    WaitFor(() => FindPreview(processId) == null ? FindMain(processId) : null, "closed guide");
    Click(Field("Step-lab-root-crl"));
    WaitForText(Main, "JourneyStatus-lab-root-crl", "Locked");
    Click(Field("Step-lab-ceremony-closeout"));
    _ = Field("CloseoutItem-rehearsal-keys");
    if (FindById(processId, "CloseoutItem-root-offline") != null) throw new Exception("A rehearsal root is stored instead of destroyed.");
    Snap(Main(), "ceremony-closeout");
}

static void CheckProduction(int processId, string projects, Func<string, AutomationElement> Field)
{
    AutomationElement Main() => RequireMain(processId);
    string[] Packs() => Directory.GetFiles(projects, "production-pack.html", SearchOption.AllDirectories);

    // This lab has another goal, so its report page offers the comparison.
    Click(Field("NavReport"));
    Click(Field("ProductionOffer"));
    WaitForText(Main, "ProductionNotice", "not an approval to deploy");
    if (FindById(processId, "ProductionWrite") != null) throw new Exception("A pack is offered before there is a design.");
    Snap(Main(), "production-start");
    Click(Field("ProductionFromLab"));
    WaitForText(Main, "ProductionSummary", "not rehearsed");
    WaitForText(Main, "PlanState-hierarchy", "Not rehearsed");
    Snap(Main(), "production-design");

    // A CA's own group. A wrong value is not kept, and the message goes away once it is right.
    RequireCollapsed(Field("PlanGroup-Root-CA"), expand: true);
    SetText(Field("Plan-root-1-name"), "password=Hunter2");
    WaitForText(Main, "PlanError-root-1-name", "Not kept.");
    SetText(Field("Plan-root-1-name"), "Zebra Root CA");
    WaitFor(() => FindById(processId, "PlanError-root-1-name") == null ? Main() : null, "no error once the name is right");
    SetText(Field("PlanReason-root-1-name"), "Agreed by security.");
    ChooseOption(Field("Plan-root-1-storage"), "Not decided");
    WaitForText(Main, "ProductionOpen", "not decided");
    Snap(Main(), "production-root");
    SizeWindow(processId, 1280, 860);
    Snap(Main(), "production-narrow");

    // The shape decides which CAs are asked about.
    ChooseOption(Field("Plan-hierarchy"), "Offline root, policy CA and enterprise issuing CA");
    _ = Field("PlanGroup-Policy-CA");
    Click(Field("ProductionWrite"));
    WaitFor(() => Packs().Length == 1 ? Main() : null, "the pack");
    var pack = File.ReadAllText(Packs()[0]);
    if (!pack.Contains("Zebra Root CA", StringComparison.Ordinal) || !pack.Contains("Agreed by security.", StringComparison.Ordinal) || pack.Contains("Hunter2", StringComparison.Ordinal))
        throw new Exception("The pack does not hold what was typed.");
    if (Directory.GetFiles(Path.GetDirectoryName(Packs()[0])!, "CAPolicy-*.draft.inf").Length != 3) throw new Exception("Three tiers need three CAPolicy drafts.");
    Click(Field("ProductionWrite"));
    WaitFor(() => Packs().Length == 2 ? Main() : null, "a second pack beside the first");
    Snap(Main(), "production-written");

    // The report never shows it, and the design is still there after leaving the page.
    Click(Field("NavReport"));
    RequireCollapsed(Field("RawMarkdownExpander"), expand: true);
    if (ReadText(Field("ReportBox")).Contains("Zebra", StringComparison.Ordinal)) throw new Exception("The report holds a production name.");
    Click(Field("Step-production"));
    if (ReadText(Field("Plan-root-1-name")) != "Zebra Root CA") throw new Exception("The intended name was not kept.");
}

static void CheckOwn(int processId, Func<string, AutomationElement> Field)
{
    AutomationElement Main() => RequireMain(processId);
    // No server has a planned address, and the person can type one.
    Click(Field("InventoryChangeIps"));
    SetText(Field("InventoryIp-pki-web"), "10.1");
    Click(Field("InventorySaveIps"));
    WaitForText(Main, "InventoryNameError", "not an IPv4 address");
    SetText(Field("InventoryIp-pki-web"), "172.20.5.30");
    Click(Field("InventorySaveIps"));
    WaitForText(Main, "InventoryAddress-pki-web", "172.20.5.30");

    // The joins were done another way. Stating it opens the CA steps, once the servers were read.
    Click(Field("Step-lab-domain-join"));
    Click(Field("InPlaceState"));
    WaitForText(Main, "JourneyStatus-lab-domain-join", "In place, stated by you");
    WaitForText(Main, "InPlaceEvidence", "nothing confirms it yet");
    Click(Field("Step-lab-server-readiness"));
    WaitForText(Main, "StepStatus-lab-domain-join", "In place");
    Snap(Main(), "own-in-place");
    Toggle(Field("SkipReadinessCollection"));
    Click(Field("RecordContinueButton"));
    Click(Field("Step-lab-root-ca"));
    WaitForText(Main, "JourneyStatus-lab-root-ca", "Active");

    // Taking it back opens the step. One server is joined another way, and the account is the person's.
    Click(Field("Step-lab-domain-join"));
    Click(Field("InPlaceClear"));
    WaitForText(Main, "JourneyStatus-lab-domain-join", "Active");
    SetText(Field("JoinAccount"), "CORP\\joiner;x");
    Click(Field("JoinAccountSave"));
    WaitForText(Main, "JourneyError", "Never a password");
    SetText(Field("JoinAccount"), "CORP\\joiner");
    Click(Field("JoinAccountSave"));
    Click(Field("AlreadyJoinedFor-pki-web"));
    WaitForText(Main, "JoinProgress", "1 of ");
    WaitForText(Main, "StepRailCount", "2/8 done");
    Snap(Main(), "own-join");

    // The last foundation step reaches the first stopping point. The step list marks it, and the next page says so.
    WaitForText(Main, "Stop-Foundation", "Stopping point: Foundation");
    Click(Field("InPlaceState"));
    WaitForText(Main, "JourneyStatus-lab-domain-join", "In place, stated by you");
    Click(Field("Step-lab-pki-web"));
    Click(Field("RecordContinueButton"));
    WaitForText(Main, "Stop-Foundation", "Reached: Foundation");
    WaitForText(Main, "StopReached", "Foundation");
    WaitForText(Main, "JourneyStatus-lab-root-ca", "Active");
    Snap(Main(), "own-stop");
    Click(Field("StopRecord"));
    Click(Field("Step-lab-pki-web"));
    WaitForText(Main, "StopReached", "Foundation");
    Click(Field("StopAdd"));
    Field("Architecture-standard");
    Snap(Main(), "own-stop-add");
}

static void CheckNotes(int processId, string projects, Func<string, AutomationElement> Field, Func<AutomationElement> Guide)
{
    string File() => string.Concat(Directory.EnumerateFiles(projects, "project.json", SearchOption.AllDirectories).Select(path =>
    {
        // Share everything: a plain read would block the app's save.
        using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        return reader.ReadToEnd();
    }));
    void Saved(string text, bool there = true) =>
        WaitFor(() => File().Contains(text, StringComparison.Ordinal) == there ? FindMain(processId) : null, (there ? "saved: " : "gone: ") + text);
    AutomationElement Main() => RequireMain(processId);

    // An open step. The note is in the file at once.
    Toggle(Field("NotesButton"));
    SetText(Field("NotesBox"), "Using the spare host.");
    SetText(Field("NotesName"), "Sam Lee");
    Click(Field("NotesAdd"));
    Saved("Using the spare host.");
    WaitForText(Main, "StepNotes-lab-vms", "1");
    Snap(Main(), "notes-step");

    // Text that is not added stays with its step. A waiting step takes an issue.
    SetText(Field("NotesBox"), "Not added yet");
    Click(Field("Step-lab-enterprise-ca"));
    WaitForText(Main, "JourneyStatus-lab-enterprise-ca", "Locked");
    WaitFor(() => ReadText(Field("NotesBox")).Length == 0 ? FindMain(processId) : null, "an empty box on another step");
    Click(Field("NotesReport"));
    WaitForText(Main, "NotesError", "Write what went wrong");
    SetText(Field("NotesBox"), "password=Hunter2");
    Click(Field("NotesReport"));
    WaitForText(Main, "NotesError", "looks like it contains a password");
    SetText(Field("NotesBox"), "Nobody knows where the backup goes.");
    Click(Field("NotesReport"));
    Saved("Nobody knows where the backup goes.");
    Click(Field("Step-lab-vms"));
    WaitFor(() => ReadText(Field("NotesBox")) == "Not added yet" ? FindMain(processId) : null, "the text kept on the first step");
    SetText(Field("NotesBox"), "");

    // Inside a guide: the page and the machine go with the issue. Stopping without a report asks for one.
    Click(Field("HostSave"));
    Click(Field("ConfirmInventory"));
    Click(Field("BuildFor-dc"));
    Toggle(ById(Guide(), "GuideNotesButton"));
    WaitForText(Guide, "NotesWhere", "LAB-DC01");
    SetText(ById(Guide(), "NotesBox"), "The host has no virtual switch.");
    Snap(Guide(), "notes-guide");
    Click(ById(Guide(), "NotesReport"));
    Saved("The host has no virtual switch.");
    Click(ById(Guide(), "CancelImportButton"));
    WaitFor(() => FindPreview(processId) == null ? FindMain(processId) : null, "closed guide");
    Click(Field("BuildFor-dc"));
    var stop = WaitFor(() =>
    {
        for (var n = 0; n < 4; n++)
        {
            if (TryFind(Guide(), TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "GuideStop")) is { } found)
                return found;
            Click(ById(Guide(), "GuideStep-" + (n + 1)));
        }
        return null;
    }, "a stop button");
    Click(stop);
    Click(Field("NotesOfferDismiss"));
    Snap(Main(), "notes-offer");

    // Resolve one from the list of open issues, then remove a note.
    Click(Field("NotesFilterIssues"));
    WaitForText(Main, "NotesText-1", "Nobody knows");
    Click(Field("NotesResolve-1"));
    Click(Field("NotesConfirm"));
    WaitForText(Main, "NotesAnswerError", "Write what fixed it");
    SetText(Field("NotesAnswer"), "It goes on the encrypted USB drive.");
    Snap(Main(), "notes-resolve");
    Click(Field("NotesConfirm"));
    Saved("It goes on the encrypted USB drive.");
    WaitForText(Main, "NotesText-1", "no virtual switch");
    Click(Field("NotesFilterStep"));
    WaitForText(Main, "NotesText-1", "Using the spare host.");
    Click(Field("NotesRemove-1"));
    Click(Field("NotesConfirm"));
    Saved("Using the spare host.", there: false);
    WaitForText(Main, "NotesText-1", "Text removed by Sam Lee");

    // The report has the notes until the box is cleared.
    Click(Field("NavReport"));
    WaitForText(Main, "NotesWhere", "The whole lab");
    Snap(Main(), "notes-report");
    Toggle(Field("NotesButton"));
    Toggle(Field("ReportNotesBox"));
    Click(Field("CloseProjectButton"));

    // Closed and opened again.
    Click(Field("WelcomeDesignBuild"));
    Click(Field("RecentOpen-0"));
    Click(Field("Step-lab-vms"));
    Toggle(Field("NotesButton"));
    Click(Field("NotesFilterIssues"));
    WaitForText(Main, "NotesText-1", "no virtual switch");
    if (!File().Contains("\"machine\": \"LAB-DC01\"", StringComparison.Ordinal))
        throw new Exception("The issue lost its machine.");
}

static void Snap(AutomationElement window, string name)
{
    var folder = Environment.GetEnvironmentVariable("FOUNDRY_UICHECK_SHOTS");
    if (string.IsNullOrWhiteSpace(folder))
        return;
    Thread.Sleep(400);
    Shots.SetProcessDPIAware();
    var bounds = window.Current.BoundingRectangle;
    var width = (int)bounds.Width;
    var height = (int)bounds.Height;
    var screen = Shots.GetDC(IntPtr.Zero);
    var memory = Shots.CreateCompatibleDC(screen);
    var bitmap = Shots.CreateCompatibleBitmap(screen, width, height);
    var old = Shots.SelectObject(memory, bitmap);
    // Draw the app's own window. A copy of the screen would take in whatever else the person has open.
    Shots.PrintWindow(new IntPtr(window.Current.NativeWindowHandle), memory, 2);
    Shots.SelectObject(memory, old);
    var source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(
        bitmap, IntPtr.Zero, System.Windows.Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
    Shots.DeleteObject(bitmap);
    Shots.DeleteDC(memory);
    Shots.ReleaseDC(IntPtr.Zero, screen);
    Directory.CreateDirectory(folder);
    var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
    encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(source));
    using var file = File.Create(Path.Combine(folder, name + ".png"));
    encoder.Save(file);
}

// Parse the emitted PowerShell in Windows PowerShell 5.1. No deployment code is executed.
static void ParseTransferScripts(string projects)
{
    var info = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
    info.Environment["FOUNDRY_CHECK_FOLDER"] = projects;
    info.ArgumentList.Add("-NoProfile");
    info.ArgumentList.Add("-NonInteractive");
    info.ArgumentList.Add("-Command");
    info.ArgumentList.Add("""
        $ErrorActionPreference = 'Stop'
        $files = @(Get-ChildItem -LiteralPath $env:FOUNDRY_CHECK_FOLDER -Filter *.ps1 -File -Recurse | Where-Object FullName -like '*\guide-scripts\*')
        if (!$files.Count) { throw 'No scripts exported' }
        foreach ($file in $files) {
            $errors = $null
            $null = [Management.Automation.Language.Parser]::ParseFile($file.FullName, [ref]$null, [ref]$errors)
            if ($errors) { Write-Output "$file $errors"; exit 1 }
        }
        Write-Output "Parsed $($files.Count) exported PowerShell files"
        """);
    using var parser = Process.Start(info)!;
    var result = parser.StandardOutput.ReadToEnd();
    parser.WaitForExit();
    if (parser.ExitCode != 0) throw new Exception("Exported PowerShell check failed. " + result);
    Console.WriteLine(result.Trim());
}

static void RequireCollapsed(AutomationElement element, bool expand = false)
{
    var pattern = (ExpandCollapsePattern)element.GetCurrentPattern(ExpandCollapsePattern.Pattern);
    if (pattern.Current.ExpandCollapseState != ExpandCollapseState.Collapsed)
        throw new Exception("Expected collapsed " + element.Current.AutomationId);
    if (expand) pattern.Expand();
}

static void Toggle(AutomationElement element)
{
    if (!element.TryGetCurrentPattern(TogglePattern.Pattern, out var pattern) || pattern is not TogglePattern toggle)
        throw new Exception("The element does not toggle.");
    toggle.Toggle();
}

static void ChooseOn(int processId, string automationId, string label) =>
    ChooseOption(WaitFor(() => FindById(processId, automationId), automationId), label);

/// <summary>Waits until an element's text is exactly this, such as a domain name that another name contains.</summary>
static void WaitForExact(int processId, string automationId, string text)
{
    _ = WaitFor(() => FindById(processId, automationId) is { } element && ReadText(element) == text ? element : null, automationId + " reading " + text);
}

/// <summary>Waits until an element's help text, such as a summary's machine names, contains the text.</summary>
static void WaitForHelp(int processId, string automationId, string part)
{
    _ = WaitFor(() => FindById(processId, automationId) is { } element && element.Current.HelpText.Contains(part, StringComparison.Ordinal) ? element : null,
        automationId + " help text with " + part);
}

/// <summary>
/// Sizes the window to this many WPF units. On a scaled display a unit is more than one pixel, so the resize uses the
/// window's own DPI. Checks that the lab designer is whole on screen there: its page does not scroll, and Continue is
/// inside the window. Saves a screenshot at each size.
/// </summary>
static void SizeWindow(int processId, int width, int height)
{
    var until = DateTime.UtcNow.AddSeconds(15);
    var scale = 1.0;
    var targetWidth = (double)width;
    var targetHeight = (double)height;
    while (DateTime.UtcNow < until)
    {
        var window = RequireMain(processId);
        scale = WindowScale(window);
        targetWidth = width * scale;
        targetHeight = height * scale;
        var pattern = (WindowPattern)window.GetCurrentPattern(WindowPattern.Pattern);
        if (pattern.Current.WindowVisualState != WindowVisualState.Normal)
            pattern.SetWindowVisualState(WindowVisualState.Normal);
        var transform = (TransformPattern)window.GetCurrentPattern(TransformPattern.Pattern);
        transform.Move(0, 0);
        transform.Resize(targetWidth, targetHeight);
        var bounds = window.Current.BoundingRectangle;
        if (Math.Abs(bounds.Width - targetWidth) < 2 && Math.Abs(bounds.Height - targetHeight) < 2)
            return;
        Thread.Sleep(200);
    }

    var last = RequireMain(processId).Current.BoundingRectangle;
    throw new Exception("Timed out waiting for the window at " + width + "x" + height
        + " (" + targetWidth + "x" + targetHeight + " px at " + scale + "x). It is " + last.Width + "x" + last.Height + ".");
}

/// <summary>How many screen pixels one WPF unit is on this window. 1 at 100%, 1.5 at 150%.</summary>
static double WindowScale(AutomationElement window)
{
    var dpi = Shots.GetDpiForWindow(new IntPtr(window.Current.NativeWindowHandle));
    return dpi >= 96 ? dpi / 96.0 : 1;
}

/// <summary>A size in WPF units fits when the scaled window is no larger than this monitor.</summary>
static bool CanSize(int processId, int width, int height)
{
    var scale = WindowScale(RequireMain(processId));
    return width * scale <= Shots.GetSystemMetrics(0) + 2 && height * scale <= Shots.GetSystemMetrics(1) + 2;
}

static void CheckDesignerFits(int processId, int width, int height)
{
    SizeWindow(processId, width, height);
    var go = WaitFor(() => FindById(processId, "DesignerContinue"), "Continue at " + width + "x" + height);
    Thread.Sleep(400);
    Snap(RequireMain(processId), "01a-designer-" + width + "x" + height);
    var walker = TreeWalker.ControlViewWalker;
    var node = walker.GetParent(ById(RequireMain(processId), "Architecture-standard"));
    while (node is not null && !node.TryGetCurrentPattern(ScrollPattern.Pattern, out _))
        node = walker.GetParent(node);
    if (node is null)
        throw new Exception("The lab designer is not in a scrolling page.");
    var scroll = (ScrollPattern)node.GetCurrentPattern(ScrollPattern.Pattern);
    var page = node.Current.BoundingRectangle;
    var button = go.Current.BoundingRectangle;
    if (go.Current.IsOffscreen || button.Top < page.Bottom - 1 || button.Bottom > RequireMain(processId).Current.BoundingRectangle.Bottom)
        throw new Exception("The persistent designer footer is missing or overlaps the page.");
    if (scroll.Current.VerticallyScrollable)
        throw new Exception("At " + width + "x" + height + " the lab designer needs scrolling: Continue ends at " + button.Bottom + ", the page at " + page.Bottom + ".");
}

static void Maximize(int processId)
{
    ((WindowPattern)RequireMain(processId).GetCurrentPattern(WindowPattern.Pattern)).SetWindowVisualState(WindowVisualState.Maximized);
    Thread.Sleep(400);
}

/// <summary>From the start page, or a lab that just closed, to the page with the ready-made labs.</summary>
static void GoHome(int processId)
{
    if (FindById(processId, "HomeDesigner") is null)
        Click(WaitFor(() => FindById(processId, "WelcomeDesignBuild"), "the start page"));
    _ = WaitFor(() => FindById(processId, "HomeDesigner"), "the home screen");
}

/// <summary>
/// The pages between labs, then a second lab: an offline root, ML-DSA and the transfer disk, with every architecture
/// tried on its design page. Then the list of saved labs, where both labs are removed.
/// </summary>
static void CheckSecondLab(Process process, string projects)
{
    // Home lists the lab to continue, and the ready-made labs explain themselves before anything is created.
    WalkScenarios(process.Id, projects);
    GoHome(process.Id);
    Click(ById(RequireMain(process.Id), "HomeDesigner"));
    _ = WaitFor(() => FindById(process.Id, "Architecture-standard"), "the lab designer after a closed lab");
    // A second lab keeps the defaults: two tiers with an offline root, ML-DSA on Windows Server 2025, and the transfer disk.
    // The designer starts again from Standard 2-tier, folded, not from the last lab's choices.
    WaitForText(() => RequireMain(process.Id), "SummaryArchitecture", "Standard 2-tier");
    if (ById(RequireMain(process.Id), "SummaryMachines").Current.HelpText.Contains("LAB-OCSP01", StringComparison.Ordinal)
        || FindById(process.Id, "Tag-ocsp") is not null || FindById(process.Id, "Capability-ocsp") is not null)
        throw new Exception("The designer kept the last lab's Online Responder, or opened its capabilities.");
    Click(ById(RequireMain(process.Id), "DesignerContinue"));
    SetText(ById(RequireMain(process.Id), "ProjectNameBox"), "UI check transfer");
    Click(ById(RequireMain(process.Id), "CreateProjectButton"));
    Click(WaitFor(() => FindOwned(process.Id, "ReadinessProceedButton"), "prerequisites"));
    WaitForText(() => RequireMain(process.Id), "TitleText", "UI check transfer");
    // The new project's design starts from its own defaults, never from the answers the last project left on screen.
    WaitForText(() => RequireMain(process.Id), "Inventory-LAB-ISSCA01", "LAB-ISSCA01");
    if (FindById(process.Id, "Inventory-LAB-OCSP01") is not null || FindById(process.Id, "Inventory-LAB-DC02") is not null)
        throw new Exception("The new project shows the last project's Online Responder or child domain.");
    SetText(ById(RequireMain(process.Id), "OrganizationBox"), "Transfer fixture");
    SetText(ById(RequireMain(process.Id), "ScopeBox"), "Isolated lab");
    Toggle(WaitFor(() => FindById(process.Id, "Question-lab-isolated"), "isolation confirmation"));
    // The tick re-renders the section, so Done is clicked until CA design opens. A new lab folds More options again.
    WaitFor(() =>
    {
        if (FindById(process.Id, "More-ca") is { } more)
            return more;
        if (FindById(process.Id, "SectionError-disclaimer") is { } disclaimerError && disclaimerError.Current.Name.Length > 0)
            throw new Exception("The acknowledgment did not finish: " + disclaimerError.Current.Name);
        if (FindById(process.Id, "SectionDone-disclaimer") is { } disclaimer)
            Click(disclaimer);
        return null;
    }, "More options in CA design");
    if (!ById(RequireMain(process.Id), "More-ca").Current.Name.EndsWith("collapsed", StringComparison.Ordinal))
        throw new Exception("A new lab should fold More options again.");
    Click(ById(RequireMain(process.Id), "More-ca"));
    _ = WaitFor(() => FindById(process.Id, "Question-ca-offline-transfer"), "the offline transfer question");
    Snap(RequireMain(process.Id), "08a-offline-transfer");

    // The design's idea sits at the top; question details stay behind the info button.
    WaitForText(() => RequireMain(process.Id), "Concept-design-choices", "expensive to change later");
    if (FindById(process.Id, "Question-hierarchy-intent") is not null)
        throw new Exception("Standard 2-tier sets the hierarchy; only a Custom lab asks for it.");

    // Standard is the lab defaults, so its folded checklist finds nothing to fix.
    WaitForText(() => RequireMain(process.Id), "LabDesignSummary", "Standard 2-tier · ML-DSA-65 · CRL distribution point");
    WaitForText(() => RequireMain(process.Id), "AssuranceSummary", "Checklist for Standard: 3 asked · 3 in the design · 0 observed");
    if (FindById(process.Id, "Assurance-offline-root") is not null)
        throw new Exception("The checklist starts folded to its summary.");

    // Single-tier is one server: a standalone ML-DSA-87 root with no AD, so the directory section is not needed.
    Click(ById(RequireMain(process.Id), "LabDesignToggle"));
    Click(WaitFor(() => FindById(process.Id, "Architecture-single-tier"), "the architectures"));
    WaitGone(process.Id, "Inventory-LAB-ISSCA01");
    WaitGone(process.Id, "Inventory-LAB-DC01");
    WaitForText(() => RequireMain(process.Id), "Inventory-LAB-ROOTCA01", "LAB-ROOTCA01");
    WaitForText(() => RequireMain(process.Id), "SectionSummary-directory", "Not needed");
    // The steps follow the answers on screen: one root, no web server, no domain.
    WaitGone(process.Id, "StepStatus-lab-pki-web");
    WaitGone(process.Id, "StepStatus-lab-ad-ds-dns");
    WaitFor(() => FindById(process.Id, "StepStatus-lab-root-ca"), "the root CA step");
    WaitForText(() => RequireMain(process.Id), "AssuranceSummary", "Checklist for Single-tier: 1 asked · 1 in the design");
    // A preset lab keeps its key size on the CA card; the summary names it.
    WaitForText(() => RequireMain(process.Id), "LabDesignSummary", "Single-tier · ML-DSA-87");
    Snap(RequireMain(process.Id), "08g-preset-single-tier");

    // Hardened builds the enterprise lab back with the Online Responder and Tier 0, and meets its own checklist.
    Click(ById(RequireMain(process.Id), "Architecture-hardened"));
    WaitForText(() => RequireMain(process.Id), "Inventory-LAB-ISSCA01", "LAB-ISSCA01");
    WaitForText(() => RequireMain(process.Id), "Inventory-LAB-OCSP01", "LAB-OCSP01");
    WaitFor(() => FindById(process.Id, "StepStatus-lab-online-responder"), "the OCSP step");
    WaitFor(() => FindById(process.Id, "StepStatus-lab-ad-baseline"), "the Tier 0 step");
    WaitForText(() => RequireMain(process.Id), "AssuranceSummary", "Checklist for Hardened: 11 asked");
    if (ById(RequireMain(process.Id), "AssuranceSummary").Current.Name.Contains("gap", StringComparison.Ordinal))
        throw new Exception("Hardened should meet its own checklist.");
    Click(ById(RequireMain(process.Id), "AssuranceToggle"));
    WaitFor(() => FindById(process.Id, "Assurance-ca-audit"), "the open checklist");
    if (!ById(RequireMain(process.Id), "Assurance-tier0-admin").Current.HelpText.StartsWith("In the design", StringComparison.Ordinal))
        throw new Exception("Hardened should choose the Tier 0 baseline.");
    if (!ById(RequireMain(process.Id), "Assurance-ca-audit").Current.HelpText.StartsWith("In the design", StringComparison.Ordinal))
        throw new Exception("CA auditing is a capability Hardened turns on.");
    if (!ById(RequireMain(process.Id), "Assurance-hardware-keys").Current.HelpText.StartsWith("Not in this lab", StringComparison.Ordinal))
        throw new Exception("The lab should say plainly that it has no HSM.");

    // Turning a recommendation off is the person's choice: the designer says so, and the checklist offers it back.
    Toggle(ById(RequireMain(process.Id), "Capability-ca-audit"));
    WaitForText(() => RequireMain(process.Id), "CapabilityState-ca-audit", "Turned off by you");
    WaitFor(() => ById(RequireMain(process.Id), "Assurance-ca-audit").Current.HelpText.StartsWith("Gap", StringComparison.Ordinal) ? RequireMain(process.Id) : null, "the auditing gap");
    Click(WaitFor(() => FindById(process.Id, "AssuranceFix-ca-audit"), "the auditing fix"));
    WaitForText(() => RequireMain(process.Id), "CapabilityState-ca-audit", "Recommended by Hardened 2-tier");

    Snap(RequireMain(process.Id), "08h-preset-hardened");

    // A classical Hardened lab can add an ML-DSA hierarchy: its steps are their own group in the step rail, closed
    // until it is opened, with what it waits on under its name.
    Click(ById(RequireMain(process.Id), "Crypto-rsa"));
    Click(WaitFor(() => FindById(process.Id, "Parallel-hierarchies"), "parallel hierarchies"));
    Click(ById(RequireMain(process.Id), "Crypto-pqc"));
    WaitForName(process.Id, "Group-hierarchy-2", "ML-DSA hierarchy, 0 of 4 done, collapsed");
    // The extra root waits on what the first root waits on, not on the first hierarchy: it is locked exactly when that one is.
    var firstRootLocked = ReadText(ById(RequireMain(process.Id), "StepStatus-lab-root-ca")).Contains("Locked", StringComparison.Ordinal);
    WaitForText(() => RequireMain(process.Id), "GroupNote-hierarchy-2", firstRootLocked ? "Waits on" : "LAB-ROOTCA02 \u00B7 LAB-ISSCA02 \u00B7 ML-DSA-87");
    if (FindById(process.Id, "StepScroller") is not null || FindById(process.Id, "LaneLabel") is not null || FindById(process.Id, "Phase-build") is not null)
        throw new Exception("The old step bar, its lanes and its phase band should be gone.");
    WaitForText(() => RequireMain(process.Id), "StepBreadcrumb", "Foundation");
    WaitForText(() => RequireMain(process.Id), "StepBreadcrumb", "Configure the lab");
    Click(ById(RequireMain(process.Id), "Group-hierarchy-2"));
    WaitForName(process.Id, "Group-hierarchy-2", "expanded");
    WaitForText(() => RequireMain(process.Id), "StepStatus-lab-root-ca-2", firstRootLocked ? "Locked" : "Pending");
    WaitFor(() => FindById(process.Id, "Step-lab-enterprise-ca-2"), "the extra issuing CA's step");
    WaitFor(() => FindById(process.Id, "Step-lab-pqc-test"), "the ML-DSA chain test");
    WaitForText(() => RequireMain(process.Id), "InventoryHierarchy2", "ML-DSA-87");
    WaitForText(() => RequireMain(process.Id), "Inventory-LAB-ISSCA02", "LAB-ISSCA02");
    {
        var rail = ById(RequireMain(process.Id), "StepRail").Current.BoundingRectangle;
        var root2 = ById(RequireMain(process.Id), "Step-lab-root-ca-2").Current.BoundingRectangle;
        var root1 = ById(RequireMain(process.Id), "Step-lab-root-ca").Current.BoundingRectangle;
        if (!(root2.Top > root1.Bottom - 2) || root2.Left < rail.Left - 1 || root2.Right > rail.Right + 1)
            throw new Exception("The second root should be in the rail, under the first hierarchy's steps.");
    }
    Snap(RequireMain(process.Id), "08i-second-hierarchy");

    // A third family is a third group. On a laptop the rail keeps every group, the inventory starts hidden, and the
    // page keeps most of the width.
    Click(ById(RequireMain(process.Id), "Crypto-ecc"));
    WaitForName(process.Id, "Group-hierarchy-3", "ECDSA hierarchy, 0 of 4 done");
    {
        // On a laptop, or on this screen when 1366x768 does not fit its scale. The inventory hides itself on a narrow
        // window, and the person can hide it on a wide one.
        var sized = CanSize(process.Id, 1366, 768);
        if (sized)
            SizeWindow(process.Id, 1366, 768);
        if (FindById(process.Id, "InventoryScroller") is not null)
            Click(ById(RequireMain(process.Id), "SidePaneToggle"));
        WaitGone(process.Id, "InventoryScroller");
        var scale = WindowScale(RequireMain(process.Id));
        var rail = ById(RequireMain(process.Id), "StepRail").Current.BoundingRectangle;
        var side = ById(RequireMain(process.Id), "SidePaneToggle").Current.BoundingRectangle;
        var page = (side.Left - rail.Right) / scale;
        if (page < 700)
            throw new Exception("On a laptop the page should keep at least 700 units beside the rail and the inventory; it has " + page.ToString("0") + ".");
        Snap(RequireMain(process.Id), "08j-three-hierarchies-laptop");
        if (sized)
            Maximize(process.Id);
        if (FindById(process.Id, "InventoryScroller") is null)
            Click(ById(RequireMain(process.Id), "SidePaneToggle"));
        WaitFor(() => FindById(process.Id, "InventoryScroller"), "the inventory, open again");
    }
    Snap(RequireMain(process.Id), "08k-three-hierarchies");
    Click(ById(RequireMain(process.Id), "Crypto-ecc"));
    WaitGone(process.Id, "Group-hierarchy-3");
    Click(ById(RequireMain(process.Id), "Parallel-hierarchies"));
    WaitGone(process.Id, "Group-hierarchy-2");
    WaitGone(process.Id, "Step-lab-root-ca-2");
    Click(ById(RequireMain(process.Id), "Crypto-pqc"));
    // Hardened ML-DSA waits for a real HSM provider, which --mldsa checks. This lab carries on as Standard, and
    // keeps the auditing the fix above chose, so the root CA guide below adds the audit lines.
    Click(ById(RequireMain(process.Id), "Architecture-standard"));
    WaitForText(() => RequireMain(process.Id), "LabDesignSummary", "Standard 2-tier · ML-DSA-65");
    WaitForText(() => RequireMain(process.Id), "CapabilityState-ca-audit", "Selected by you");
    Click(ById(RequireMain(process.Id), "LabDesignToggle"));

    Click(ById(RequireMain(process.Id), "SectionDone-ca"));
    Click(WaitFor(() => FindById(process.Id, "SectionDone-os"), "the operating system section"));
    Click(WaitFor(() => FindById(process.Id, "SectionDone-directory"), "the directory section"));
    Click(WaitFor(() => FindById(process.Id, "SectionDone-machines"), "the machines section"));
    Click(WaitFor(() => FindById(process.Id, "SectionDone-network"), "the network section"));
    Click(WaitFor(() => FindById(process.Id, "RecordContinueButton"), "record the design"));
    WaitForText(() => RequireMain(process.Id), "JourneyStatus-lab-vms", "Active");
    WaitForText(() => RequireMain(process.Id), "Concept-lab-vms", "no network adapter");
    WaitForText(() => RequireMain(process.Id), "AssuranceSide", "Checklist: Standard");
    SetText(ById(RequireMain(process.Id), "HostServerTemplate"), @"D:\Hyper-V\Templates\WS2025-Desktop.vhdx");
    Click(ById(RequireMain(process.Id), "HostSave"));
    WaitForText(() => RequireMain(process.Id), "HostSwitch", "Internal switch PKI-LabNet");
    Click(ById(RequireMain(process.Id), "ConfirmInventory"));
    WaitForText(() => RequireMain(process.Id), "ConfirmState", "Confirmed");

    // Before the first VM, the host gets the ML-DSA update into the template, and each server checks it.
    var rootBuild = Task.Run(() => Click(ById(RequireMain(process.Id), "BuildFor-root-ca")));
    var rootBuildWindow = WaitFor(() => FindPreview(process.Id), "the offline root's build guide");
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-1-3", "lines of Update-LabTemplate.ps1");
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-1-4", @".\Update-LabTemplate.ps1 -Lab -TemplateVhdx 'D:\Hyper-V\Templates\WS2025-Desktop.vhdx'");
    Snap(rootBuildWindow, "08b-mldsa-template");
    // Next waits until the read-only template is confirmed.
    for (var number = 1; number <= 6; number++)
        if (rootBuildWindow.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "ConfirmCommand-1-" + number)) is { } confirm)
            Toggle(confirm);
    Click(ById(rootBuildWindow, "GuideNext"));
    Click(ById(rootBuildWindow, "GuideNext"));
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-3-2", "certutil -csptest");
    Click(ById(rootBuildWindow, "CancelImportButton"));
    if (!rootBuild.Wait(TimeSpan.FromSeconds(15)))
        throw new Exception("The offline root's build guide did not close.");

    // Inspect the actual exported file rather than the short command shown on its card.
    void InspectGuideFile(string card, string text)
    {
        var inspect = WaitFor(() => FindById(process.Id, "GuideInspect-" + card), "inspection for " + card);
        RequireCollapsed(inspect, true);
        WaitForText(() => FindPreview(process.Id)!, "GuideFullPlaintext-" + card, text);
    }

    // The offline root's readiness travels on the transfer disk in both directions.
    Click(ById(RequireMain(process.Id), "RecordContinueButton"));
    WaitForText(() => RequireMain(process.Id), "JourneyStatus-lab-server-readiness", "Active");
    var rootCollect = Task.Run(() => Click(ById(RequireMain(process.Id), "ImportFor-root-ca")));
    var rootCollectWindow = WaitFor(() => FindPreview(process.Id), "the offline root's collect guide");
    InspectGuideFile("1-1", "-NewFileSystemLabel PKITRANSFER");
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-1-2", "Included in Support");
    InspectGuideFile("1-3", "Add-VMHardDiskDrive -VMName LAB-ROOTCA01 -ControllerType SCSI");
    Snap(rootCollectWindow, "08c-readiness-disk-in");
    Click(ById(rootCollectWindow, "GuideNext"));
    InspectGuideFile("2-2", "Get-Volume -FileSystemLabel PKITRANSFER");
    Click(ById(rootCollectWindow, "GuideNext"));
    InspectGuideFile("3-2", "Set-Disk -IsOffline $true");
    InspectGuideFile("3-3", "Remove-VMHardDiskDrive");
    Snap(rootCollectWindow, "08d-readiness-disk-out");
    Click(ById(rootCollectWindow, "CancelImportButton"));
    if (!rootCollect.Wait(TimeSpan.FromSeconds(15)))
        throw new Exception("The offline root's collect guide did not close.");

    // The root CA guide: the scripts go on the disk, the root opens it, checks ML-DSA, installs, and gives it back.
    var transferSample = Task.Run(() => Click(ById(RequireMain(process.Id), "ImportSample-lab-server-readiness")));
    Click(ById(WaitFor(() => FindPreview(process.Id), "the readiness sample"), "ConfirmImportButton"));
    if (!transferSample.Wait(TimeSpan.FromSeconds(15)))
        throw new Exception("The readiness sample import did not finish.");
    // The sample is the domain controller's, so nothing has verified the offline root yet, and the side pane says so.
    WaitForText(() => RequireMain(process.Id), "AssuranceSide-offline-root", "Offline root CA · planned");
    // The forest steps come next in the foundation; the offline root opens its hierarchy's group and does not wait on them.
    Click(WaitFor(() => FindById(process.Id, "RecordContinueButton"), "record readiness"));
    WaitForText(() => RequireMain(process.Id), "StepBreadcrumb", "Foundation");
    Click(ById(RequireMain(process.Id), "Step-lab-root-ca"));
    WaitForText(() => RequireMain(process.Id), "JourneyStatus-lab-root-ca", "Active");
    // Hardened shows the sheet. A lab without the capability shows the button that opens it.
    if (FindById(process.Id, "CeremonySheet") is null)
        Click(WaitFor(() => FindById(process.Id, "CeremonyAdd"), "the button that adds a ceremony record"));
    _ = WaitFor(() => FindById(process.Id, "CeremonySheet"), "the ceremony record on the root step");
    var rootInstall = Task.Run(() => Click(WaitFor(() => FindById(process.Id, "CaInstallFor-lab-root-ca"), "the root CA's Install")));
    var rootCaWindow = WaitFor(() => FindPreview(process.Id), "the root CA guide");
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-1-2", "Included in Support");
    InspectGuideFile("1-5", "Add-VMHardDiskDrive -VMName LAB-ROOTCA01");
    Snap(rootCaWindow, "08e-root-ca-disk");
    Click(ById(rootCaWindow, "GuideNext"));
    InspectGuideFile("2-2", "Get-Volume -FileSystemLabel PKITRANSFER");
    Click(ById(rootCaWindow, "GuideNext"));
    InspectGuideFile("3-2", @"Add-WindowsPackage -Online -PackagePath 'C:\PkiFoundry\Updates' -NoRestart");
    Click(ById(rootCaWindow, "GuideNext"));
    InspectGuideFile("4-1", "-KeyAlgorithm ML-DSA-87");
    Click(ById(rootCaWindow, "GuideNext"));
    // CA auditing goes on before the check.
    InspectGuideFile("5-1", @"certutil -setreg CA\AuditFilter 127");
    InspectGuideFile("5-2", @"certutil -getreg CA\AuditFilter");
    InspectGuideFile("5-4", "Get-LabCaKeyEvidence.ps1");
    InspectGuideFile("5-5", "Evidence collection skipped");
    InspectGuideFile("5-6", "Remove-VMHardDiskDrive");
    Snap(rootCaWindow, "08f-root-ca-disk-back");
    Click(ById(rootCaWindow, "CancelImportButton"));
    if (!rootInstall.Wait(TimeSpan.FromSeconds(15)))
        throw new Exception("The root CA guide did not close.");

    // Open a lab lists both labs this check made, newest first, with an overview of the selected one.
    Click(ById(RequireMain(process.Id), "CloseProjectButton"));
    _ = WaitFor(() => FindById(process.Id, "Recent-0"), "the start page after close, with a lab to continue");
    WaitForText(() => RequireMain(process.Id), "OpenLabsButton", "Open a saved lab (2)");
    Click(ById(RequireMain(process.Id), "OpenLabsButton"));
    _ = WaitFor(() => FindMain(process.Id) is { } main && main.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "ProjectList")) is not null ? main : null, "the open-project page");
    WaitForText(() => RequireMain(process.Id), "OverviewName", "UI check");
    WaitForText(() => RequireMain(process.Id), "OverviewFact-Savedwith", "PKI Foundry for AD CS 0.");
    SetText(ById(RequireMain(process.Id), "ProjectFilter"), "check lab");
    WaitForText(() => RequireMain(process.Id), "OverviewName", "UI check lab");
    WaitForText(() => RequireMain(process.Id), "OverviewProgress", "steps recorded");
    WaitForText(() => RequireMain(process.Id), "OverviewFact-Servers", "LAB-DC01");
    SetText(ById(RequireMain(process.Id), "ProjectFilter"), "");
    WaitForText(() => RequireMain(process.Id), "OverviewName", "UI check lab");
    Snap(RequireMain(process.Id), "05-open-project");

    // Ctrl or Shift chooses several labs. Remove then names them all and deletes them together.
    var rows = ById(RequireMain(process.Id), "ProjectList").FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem));
    if (rows.Count != 2)
        throw new Exception("Expected the two labs this check made, found " + rows.Count + ".");
    foreach (AutomationElement row in rows)
        ((SelectionItemPattern)row.GetCurrentPattern(SelectionItemPattern.Pattern)).AddToSelection();
    WaitForText(() => RequireMain(process.Id), "OverviewName", "2 labs selected");
    WaitForText(() => RequireMain(process.Id), "RemoveProjectButton", "Remove 2 labs");
    if (ById(RequireMain(process.Id), "LoadProjectButton").Current.IsEnabled)
        throw new Exception("Open should wait for a single lab.");
    Snap(RequireMain(process.Id), "05a-several-selected");
    var removing = Task.Run(() => Click(ById(RequireMain(process.Id), "RemoveProjectButton")));
    var removeQuestion = WaitFor(() => FindOwned(process.Id, "ChoiceDialog"), "the remove question");
    WaitForText(() => removeQuestion, "ChoiceMessage", "UI check transfer");
    Click(ById(removeQuestion, "ChoicePrimary"));
    if (!removing.Wait(TimeSpan.FromSeconds(15)))
        throw new Exception("Remove did not finish.");
    WaitForText(() => RequireMain(process.Id), "StatusText", "Removed 2 labs.");
    if (Directory.EnumerateFiles(projects, "*.json", SearchOption.AllDirectories).Any())
        throw new Exception("Both lab folders should be gone.");
}

/// <summary>
/// Home after the first lab: it is the lab to continue. Each ready-made lab says what it teaches and builds, and what
/// to read first. Start this lab names it, and Back returns to it. Customize first opens the designer with it.
/// </summary>
static void WalkScenarios(int processId, string projects)
{
    WaitForText(() => RequireMain(processId), "Recent-0", "UI check lab");
    WaitForHelp(processId, "Recent-0", "steps");
    _ = ById(RequireMain(processId), "RecentOpen-0");
    WaitForText(() => RequireMain(processId), "HomeAllLabs", "All labs (1)");
    Snap(RequireMain(processId), "00d-home-recent");

    Click(ById(RequireMain(processId), "Scenario-first-ca"));
    WaitForText(() => RequireMain(processId), "ScenarioTitle", "Standalone ML-DSA root");
    WaitForText(() => RequireMain(processId), "ScenarioArchitecture", "Single-tier");
    WaitForText(() => RequireMain(processId), "ScenarioBuilds", "1 machine · no Active Directory");
    WaitForHelp(processId, "ScenarioBuilds", "LAB-ROOTCA01");
    WaitForText(() => RequireMain(processId), "ScenarioLearn-0", "root CA");
    WaitForText(() => RequireMain(processId), "ScenarioBoundary", "apart from production");
    _ = ById(RequireMain(processId), "AdviceGroup-Experimental");
    Snap(RequireMain(processId), "00e-scenario-first-ca");
    Click(ById(RequireMain(processId), "ScenarioCustomize"));
    Click(WaitFor(() => FindById(processId, "DesignerContinue"), "advanced design"));
    WaitForText(() => RequireMain(processId), "ChosenPresetTitle", "Standalone ML-DSA root");
    WaitForText(() => RequireMain(processId), "ProjectNameBox", "Standalone ML-DSA lab - ");
    Click(ById(RequireMain(processId), "NameBackButton"));
    Click(WaitFor(() => FindById(processId, "HomeButton"), "designer"));
    Click(WaitFor(() => FindById(processId, "WelcomeDesignBuild"), "welcome"));
    Click(WaitFor(() => FindById(processId, "Scenario-integrated-pqc"), "the home screen"));
    WaitForText(() => RequireMain(processId), "ScenarioTitle", "AD-integrated ML-DSA");
    _ = WaitFor(() => FindById(processId, "AdviceGroup-Experimental"), "the experimental notes");
    WaitForText(() => RequireMain(processId), "ScenarioArchitecture", "Windows Server 2025");
    Snap(RequireMain(processId), "00f-scenario-post-quantum");
    Click(ById(RequireMain(processId), "ScenarioCustomize"));
    WaitForText(() => RequireMain(processId), "DesignerIntro", "Started from AD-integrated ML-DSA");
    WaitForText(() => RequireMain(processId), "SummaryKey", "ML-DSA");
    Click(ById(RequireMain(processId), "Crypto-rsa"));
    WaitForText(() => RequireMain(processId), "DesignerDeviations", "Changed from the ready-made lab");
    Snap(RequireMain(processId), "00g-designer-from-scenario");
    Click(ById(RequireMain(processId), "HomeButton"));
    Click(WaitFor(() => FindById(processId, "WelcomeDesignBuild"), "welcome"));
    _ = WaitFor(() => FindById(processId, "Recent-0"), "the home screen");

    // A lab started from a ready-made lab lists its lessons on the report page, none learned yet.
    Click(ById(RequireMain(processId), "Scenario-harden-a-ca"));
    WaitForText(() => RequireMain(processId), "ScenarioTitle", "Hardened enterprise PKI");
    WaitForText(() => RequireMain(processId), "ScenarioArchitecture", "Hardened 2-tier");
    _ = WaitFor(() => FindById(processId, "AdviceGroup-Not-built"), "the note that a lab key is not in an HSM");
    WaitForText(() => RequireMain(processId), "ScenarioLearn-1", "role separation");
    Snap(RequireMain(processId), "00h-scenario-harden");
    Click(ById(RequireMain(processId), "ScenarioCustomize"));
    Click(WaitFor(() => FindById(processId, "DesignerContinue"), "advanced design"));
    SetText(WaitFor(() => FindById(processId, "ProjectNameBox"), "the name page"), "UI check hardened");
    Click(ById(RequireMain(processId), "CreateProjectButton"));
    Click(WaitFor(() => FindOwned(processId, "ReadinessProceedButton"), "prerequisites"));
    WaitForText(() => RequireMain(processId), "TitleText", "UI check hardened");
    // Leaving Configure saves it, which needs an organization and a lab description.
    // A witnessed lab opens on its charter.
    Click(WaitFor(() => FindById(processId, "Step-design-choices"), "the design step"));
    SetText(WaitFor(() => FindById(processId, "OrganizationBox"), "the organization"), "Hardened fixture");
    SetText(ById(RequireMain(processId), "ScopeBox"), "Lessons on the report page.");
    Click(WaitFor(() => FindById(processId, "NavReport"), "the report row"));
    WaitForText(() => RequireMain(processId), "LessonsHeading", "0 OF 4 LEARNED");
    WaitForText(() => RequireMain(processId), "Lesson-1", "role separation");
    WaitForHelp(processId, "Lesson-1", "Open");
    RequireCollapsed(ById(RequireMain(processId), "RawMarkdownExpander"), expand: true);
    WaitForText(() => RequireMain(processId), "ReportBox", "## What this lab teaches");
    WaitForText(() => RequireMain(processId), "ReportBox", "- Started from: Hardened enterprise PKI");
    Click(ById(RequireMain(processId), "SaveHtmlButton"));
    WaitForText(() => RequireMain(processId), "StatusText", "record.html");
    Snap(RequireMain(processId), "00i-hardened-report");
    Click(ById(RequireMain(processId), "CloseProjectButton"));
    WaitForText(() => RequireMain(processId), "Recent-0", "UI check hardened");
    // The rest of this check counts the two labs it makes, so this one goes.
    foreach (var file in Directory.EnumerateFiles(projects, "*.json", SearchOption.AllDirectories)
        .Where(file => File.ReadAllText(file).Contains("UI check hardened", StringComparison.Ordinal)).ToList())
    {
        // Each lab has a folder of its own under the check's lab folder; never remove that folder itself.
        var folder = Path.GetDirectoryName(file)!;
        if (!string.Equals(Path.GetFullPath(folder).TrimEnd('\\'), Path.GetFullPath(projects).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            Directory.Delete(folder, recursive: true);
    }
}

/// <summary>
/// Sizes the window and checks a start page there: its last button is on screen at every size, and from 1366x768 up
/// the page does not scroll. Saves a screenshot at each size.
/// </summary>
static void CheckPageFits(int processId, int width, int height, string buttonId, string what, string shot)
{
    SizeWindow(processId, width, height);
    var go = WaitFor(() => FindById(processId, buttonId), buttonId + " at " + width + "x" + height);
    Thread.Sleep(400);
    Snap(RequireMain(processId), shot + "-" + width + "x" + height);
    var walker = TreeWalker.ControlViewWalker;
    var node = walker.GetParent(go);
    while (node is not null && !node.TryGetCurrentPattern(ScrollPattern.Pattern, out _))
        node = walker.GetParent(node);
    if (node is null)
        throw new Exception("The " + what + " is not in a scrolling page.");
    var scroll = (ScrollPattern)node.GetCurrentPattern(ScrollPattern.Pattern);
    var page = node.Current.BoundingRectangle;
    var button = go.Current.BoundingRectangle;
    if (button.Bottom > page.Bottom)
        throw new Exception("At " + width + "x" + height + " " + buttonId + " is below the page: it ends at " + button.Bottom + ", the page at " + page.Bottom + ".");
    if (!scroll.Current.VerticallyScrollable)
        return;
    // From 1366x768 up the page does not scroll. Below that, scrolling is fine when a taller window will be checked.
    if (height >= 768)
        throw new Exception("At " + width + "x" + height + " the " + what + " needs scrolling.");
    if (CanSize(processId, 1366, 768))
        return;
    // This display cannot open a 768-tall window. The part still hidden has to fit in the height that window would add.
    var view = scroll.Current.VerticalViewSize;
    var hidden = view > 0 && view < 100 ? page.Height * (100.0 / view - 1) : page.Height;
    var hiddenUnits = hidden / WindowScale(RequireMain(processId));
    if (hiddenUnits > 768 - height + 1)
        throw new Exception("At " + width + "x" + height + " the " + what + " needs scrolling: " + hiddenUnits.ToString("0") + " units are hidden, and a 768-tall window only adds " + (768 - height) + ".");
}

/// <summary>A fresh UI-check folder has not recorded the first-launch acknowledgment. Accept it when it is showing.</summary>
static void AcceptFirstLaunchIfShown(int processId)
{
    var until = DateTime.UtcNow.AddSeconds(8);
    while (DateTime.UtcNow < until)
    {
        if (FindById(processId, "WelcomeDesignBuild") is not null)
            return;
        if (FindOwned(processId, "FirstLaunchAccept") is { } accept)
        {
            CheckWelcome(processId);
            Click(accept);
            return;
        }

        Thread.Sleep(200);
    }
}

/// <summary>The first-start welcome: its title, five points, and the full license one click away.</summary>
static void CheckWelcome(int processId)
{
    var dialog = WaitFor(() => FindOwned(processId, "FirstLaunchDialog"), "the welcome dialog");
    WaitForText(() => dialog, "FirstLaunchTitle", "Welcome to PKI Foundry for AD CS");
    foreach (var (index, part) in new[] { (0, "test labs"), (1, "control"), (2, "as-is"), (3, "Community"), (4, "Independent") })
        WaitForText(() => dialog, "FirstLaunchPoint-" + index, part);
    if (FindOwned(processId, "FirstLaunchPoint-5") is not null)
        throw new Exception("The welcome should have five points.");
    Snap(dialog, "00-welcome");

    var opening = Task.Run(() => Click(ById(dialog, "FirstLaunchLicense")));
    var license = WaitFor(() => FindOwned(processId, "LicenseWindow"), "the license window");
    var text = ReadText(ById(license, "LicenseText"));
    if (!text.StartsWith("Microsoft Public License (Ms-PL)", StringComparison.Ordinal) || !text.Contains("licensed \"as-is.\"", StringComparison.Ordinal))
        throw new Exception("The license window should show the full Ms-PL, not: " + text[..Math.Min(120, text.Length)]);
    ((WindowPattern)license.GetCurrentPattern(WindowPattern.Pattern)).Close();
    if (!opening.Wait(TimeSpan.FromSeconds(10)))
        throw new Exception("The license window did not close.");
}

static AutomationElement? FindMain(int processId)
{
    var condition = new AndCondition(
        new PropertyCondition(AutomationElement.ProcessIdProperty, processId),
        new PropertyCondition(AutomationElement.AutomationIdProperty, "MainWindow"));
    return AutomationElement.RootElement.FindFirst(TreeScope.Children, condition);
}

static AutomationElement? FindPreview(int processId)
{
    var byId = new PropertyCondition(AutomationElement.AutomationIdProperty, "ImportPreviewWindow");
    if (TryFind(FindMain(processId), TreeScope.Descendants, byId) is { } owned)
        return owned;

    return TryFind(
        AutomationElement.RootElement,
        TreeScope.Descendants,
        new AndCondition(new PropertyCondition(AutomationElement.ProcessIdProperty, processId), byId));
}

static AutomationElement WaitFor(Func<AutomationElement?> find, string description)
{
    var until = DateTime.UtcNow.AddSeconds(20);
    while (DateTime.UtcNow < until)
    {
        var found = find();
        if (found is not null)
            return found;
        Thread.Sleep(200);
    }

    throw new Exception("Timed out waiting for " + description + ".");
}

/// <summary>A window the app owns, such as a question dialog, by its automation id.</summary>
static AutomationElement? FindOwned(int processId, string automationId)
{
    var byId = new PropertyCondition(AutomationElement.AutomationIdProperty, automationId);
    // The question is owned by the main window. While it is opening, a deep search can fail; try again on the next poll.
    if (TryFind(FindMain(processId), TreeScope.Descendants, byId) is { } inside)
        return inside;

    var top = new AndCondition(new PropertyCondition(AutomationElement.ProcessIdProperty, processId), byId);
    return TryFind(AutomationElement.RootElement, TreeScope.Children, top)
        ?? TryFind(AutomationElement.RootElement, TreeScope.Descendants, top);
}

/// <summary>FindFirst throws when a window is still opening. The caller polls, so a miss is tried again.</summary>
static AutomationElement? TryFind(AutomationElement? root, TreeScope scope, Condition condition)
{
    if (root is null)
        return null;
    try
    {
        return root.FindFirst(scope, condition);
    }
    catch (System.Runtime.InteropServices.COMException)
    {
        return null;
    }
}

static void WaitGone(int processId, string automationId)
{
    var until = DateTime.UtcNow.AddSeconds(15);
    while (DateTime.UtcNow < until)
    {
        if (FindById(processId, automationId) is null)
            return;
        Thread.Sleep(200);
    }

    throw new Exception(automationId + " is still shown.");
}

/// <summary>
/// An element by its automation id. A step that is not on screen may be in a closed group of the step rail: the rail's
/// groups are opened and the search is tried again.
/// </summary>
static AutomationElement? FindById(int processId, string automationId)
{
    var found = FindMain(processId)?.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, automationId));
    if (found is not null || !IsRailStep(automationId) || FindMain(processId) is not { } main || !OpenRailGroups(main))
        return found;
    return main.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, automationId));
}

static bool IsRailStep(string automationId) =>
    automationId.StartsWith("Step-", StringComparison.Ordinal) || automationId.StartsWith("StepStatus-", StringComparison.Ordinal);

/// <summary>Opens every closed group in the step rail. True when one was opened.</summary>
static bool OpenRailGroups(AutomationElement main)
{
    var opened = false;
    // Each click redraws the rail, so look again after every one.
    for (var tries = 0; tries < 10; tries++)
    {
        var rail = TryFind(main, TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "StepRail"));
        if (rail is null)
            return opened;
        AutomationElement? closed = null;
        foreach (AutomationElement button in rail.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)))
        {
            if (button.Current.AutomationId.StartsWith("Group-", StringComparison.Ordinal) && button.Current.Name.EndsWith("collapsed", StringComparison.Ordinal))
            {
                closed = button;
                break;
            }
        }

        if (closed is null)
            return opened;
        Click(closed);
        opened = true;
        Thread.Sleep(150);
    }

    return opened;
}

static void WaitForName(int processId, string automationId, string part)
{
    var until = DateTime.UtcNow.AddSeconds(15);
    var last = "";
    while (DateTime.UtcNow < until)
    {
        if (FindById(processId, automationId) is { } element)
        {
            last = element.Current.Name;
            if (last.Contains(part, StringComparison.Ordinal))
                return;
        }

        Thread.Sleep(200);
    }

    throw new Exception("Timed out waiting for the name of " + automationId + " to contain \"" + part + "\". Last: " + last);
}

static void ChooseOption(AutomationElement combo, string optionName)
{
    if (combo.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var expandPattern) && expandPattern is ExpandCollapsePattern expand)
        expand.Expand();
    var option = WaitFor(
        () => combo.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, optionName)),
        "option " + optionName);
    if (option.GetCurrentPattern(SelectionItemPattern.Pattern) is not SelectionItemPattern selection)
        throw new Exception("No selection pattern on option " + optionName);
    selection.Select();
    try
    {
        if (combo.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var collapsePattern) && collapsePattern is ExpandCollapsePattern collapse)
            collapse.Collapse();
    }
    catch (ElementNotAvailableException)
    {
        // A design answer re-renders the questions, so the combo box may already be gone.
    }
}

// Windows can leave the main window out of the tree for a moment while a dialog closes.
static AutomationElement RequireMain(int processId)
{
    var until = DateTime.UtcNow.AddSeconds(5);
    while (true)
    {
        if (FindMain(processId) is { } main) return main;
        if (DateTime.UtcNow > until) throw new Exception("Main window disappeared.");
        Thread.Sleep(100);
    }
}

static void WaitForText(Func<AutomationElement> window, string automationId, string part)
{
    var until = DateTime.UtcNow.AddSeconds(15);
    string last = "";
    while (DateTime.UtcNow < until)
    {
        var root = window();
        OpenCapabilityGroups(root, automationId);
        var element = root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, automationId));
        if (element is null && IsRailStep(automationId) && OpenRailGroups(root))
            element = window().FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, automationId));
        if (element is not null)
        {
            last = ReadText(element);
            if (last.Contains(part, StringComparison.Ordinal))
                return;
        }

        Thread.Sleep(200);
    }

    throw new Exception("Timed out waiting for " + automationId + " to contain \"" + part + "\". Last text: " + last);
}

static void OpenCapabilityGroups(AutomationElement root, string automationId)
{
    if (automationId.StartsWith("Capability-", StringComparison.Ordinal) || automationId.StartsWith("CapabilityState-", StringComparison.Ordinal))
    {
        foreach (AutomationElement section in root.FindAll(TreeScope.Descendants, new PropertyCondition(
            AutomationElement.ControlTypeProperty, ControlType.Group)))
        {
            if (section.Current.AutomationId.StartsWith("CapabilityGroup-", StringComparison.Ordinal)
                && section.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var pattern)
                && pattern is ExpandCollapsePattern { Current.ExpandCollapseState: ExpandCollapseState.Collapsed } expander)
                expander.Expand();
        }
    }
}

static AutomationElement ById(AutomationElement root, string automationId)
{
    OpenCapabilityGroups(root, automationId);
    return root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, automationId))
        ?? throw new Exception("Missing " + automationId + ".");
}

static void Click(AutomationElement element)
{
    if (element.GetCurrentPattern(InvokePattern.Pattern) is not InvokePattern invoke)
        throw new Exception("No invoke pattern on " + element.Current.AutomationId);
    invoke.Invoke();
}

static void SetText(AutomationElement element, string text)
{
    if (element.GetCurrentPattern(ValuePattern.Pattern) is not ValuePattern value)
        throw new Exception("No value pattern on " + element.Current.AutomationId);
    value.SetValue(text);
}

static string Selected(AutomationElement combo) =>
    combo.GetCurrentPattern(SelectionPattern.Pattern) is SelectionPattern selection && selection.Current.GetSelection() is { Length: > 0 } items
        ? items[0].Current.Name
        : "";

static string ReadText(AutomationElement element)
{
    if (element.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern) && pattern is ValuePattern value)
        return value.Current.Value;
    if (element.TryGetCurrentPattern(TextPattern.Pattern, out var textPattern) && textPattern is TextPattern text)
        return text.DocumentRange.GetText(-1) ?? "";
    return element.Current.Name;
}

static void Dump(int processId)
{
    var window = FindMain(processId);
    if (window is null)
    {
        Console.WriteLine("Main window was not found.");
        return;
    }

    var elements = window.FindAll(TreeScope.Descendants, Condition.TrueCondition);
    var count = 0;
    foreach (AutomationElement element in elements)
    {
        var id = element.Current.AutomationId;
        if (string.IsNullOrEmpty(id))
            continue;
        Console.WriteLine(id + " | " + element.Current.ControlType.ProgrammaticName);
        if (++count == 80)
            break;
    }
}

static string RepoRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null)
    {
        if (File.Exists(Path.Combine(dir.FullName, "PkiFoundryAdcs.sln")))
            return dir.FullName;
        dir = dir.Parent;
    }

    throw new Exception("Could not find PkiFoundryAdcs.sln.");
}

static class Shots
{
    private delegate bool EnumWindowsProc(IntPtr window, IntPtr data);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr data);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, System.Text.StringBuilder text, int max);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);

    private struct Rect { public int Left, Top, Right, Bottom; }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SystemParametersInfo(uint action, uint param, out Rect rect, uint ini);

    public sealed record TopWindow(string Title, bool AppWindow, int Top, int Bottom);

    /// <summary>The primary screen's work area top and bottom, in pixels, as window rectangles are.</summary>
    public static int WorkTop() => SystemParametersInfo(0x30, 0, out var area, 0) ? area.Top : 0;

    public static int WorkBottom() => SystemParametersInfo(0x30, 0, out var area, 0) ? area.Bottom : int.MaxValue;

    /// <summary>The app's visible top-level windows, with whether each has a taskbar button of its own.</summary>
    public static IReadOnlyList<TopWindow> TopWindows(int processId)
    {
        var found = new List<TopWindow>();
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out var owner);
            if (owner != processId || !IsWindowVisible(window))
                return true;
            var title = new System.Text.StringBuilder(256);
            GetWindowText(window, title, title.Capacity);
            GetWindowRect(window, out var r);
            const long AppWindowStyle = 0x40000;
            found.Add(new TopWindow(title.ToString(), (GetWindowLongPtr(window, -20).ToInt64() & AppWindowStyle) != 0, r.Top, r.Bottom));
            return true;
        }, IntPtr.Zero);
        return found;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr window, IntPtr target, uint flags);

    [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr window);
    [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
    [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr window);
    [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr item);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr item);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
}
