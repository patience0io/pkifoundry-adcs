using System.Globalization;

namespace PkiFoundryAdcs.Domain;

/// <summary>One hosting environment choice offered early in Design a Lab.</summary>
public sealed record HostingOption(
    string Id,
    string Title,
    string ShortTitle,
    string Summary,
    string PrepFocus);

/// <summary>One connectivity and security posture offered early in Design a Lab.</summary>
public sealed record ConnectivityOption(
    string Id,
    string Title,
    string ShortTitle,
    string Summary,
    string PrepGuidance,
    string OperationalBoundary);

/// <summary>One trusted installation ISO, offline update package, or reusable template VHDX documented by the operator.</summary>
public sealed class MediaProvenance
{
    /// <summary>server-iso, client-iso, update-msu, server-template, or client-template.</summary>
    public required string Kind { get; set; }

    public required string Label { get; set; }

    public string? Source { get; set; }

    public string? PathOrFile { get; set; }

    public string? Sha256 { get; set; }

    public string? BuildVersion { get; set; }

    public string? AcquiredAt { get; set; }

    public string? Notes { get; set; }
}

/// <summary>Optional operator-recorded environment preparation plan and media provenance. Foundry runs nothing.</summary>
public sealed class EnvironmentPreparation
{
    /// <summary>existing-vhdx or build-from-iso (Hyper-V), or physical-media / custom-hypervisor.</summary>
    public string MediaStrategy { get; set; } = LabEnvironment.StrategyExistingVhdx;

    /// <summary>Preferred guide command delivery mode: copy-paste (RDP Enhanced Session, default) or offline-transfer (numbered .ps1 scripts for VHDX/USB).</summary>
    public string? DeliveryMode { get; set; }

    /// <summary>Template patch source only. This grants no operational network access.</summary>
    public bool? VmwareTemporaryInternet { get; set; }

    /// <summary>IDs of preparation checklist items the operator marked done.</summary>
    public List<string> CompletedChecks { get; set; } = [];

    /// <summary>Documented source ISOs, offline update packages, and reusable template VHDX provenance.</summary>
    public List<MediaProvenance> Media { get; set; } = [];

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// Hosting environment, connectivity posture, and environment-preparation workflows.
/// Keeps platform hosting and preparation connectivity separate from PKI architecture decisions and from the
/// operational isolation requirements of an offline Root CA. Foundry writes guidance and scripts; it runs none.
/// </summary>
public static class LabEnvironment
{
    /// <summary>Hosting environment uses the existing lab-vm-build answer so saved labs and steps stay aligned.</summary>
    public const string QuestionHosting = DesignAnswers.QuestionVmBuild;

    public const string QuestionConnectivity = "lab-connectivity";

    public const string HostingHyperV = "hyperv";
    public const string HostingVmware = "vmware";

    /// <summary>Any machine the person provides: a physical server, or a VM on another hypervisor.</summary>
    public const string HostingManual = "manual";

    /// <summary>0.27.0 saved physical servers as their own answer. They get the same steps, so they read as the one above.</summary>
    public const string EarlierBareMetal = "bare-metal";

    public const string ConnectivityAirGapped = "air-gapped";
    public const string ConnectivityIsolatedPrep = "isolated-prep";
    public const string ConnectivityConnected = "connected";

    public const string StrategyExistingVhdx = "existing-vhdx";
    public const string StrategyBuildFromIso = "build-from-iso";

    public const string TemplateScriptRelative = "build/lab/hyperv-vms/New-LabTemplateVm.ps1";
    public const string UpdateScriptRelative = "build/lab/hyperv-vms/Update-LabTemplate.ps1";

    public const string RootCaIsolationReminder =
        "Temporary connectivity during image preparation never changes the operational isolation of an offline Root CA. "
        + "An offline Root CA stays off the network (no network adapter, workgroup only) and receives only verified files via controlled transfer media.";

    public const string ActivationPortalUrl = "https://visualsupport.microsoft.com";

    public const string OfflineActivationSummary =
        "Optional in short-lived labs, required for long-lived or production offline Root/Policy CAs: because an offline CA stays in a workgroup off the network, "
        + "it cannot use KMS or Active Directory-Based Activation (ADBA). Activate licensed Retail/MAK media offline with slmgr.vbs (/ipk, /dti, then "
        + ActivationPortalUrl + " on another device that is online, then /atp and /dlv). Evaluation media expires after 180 days (hourly shutdowns) unless converted to a licensed edition first.";

    public const string MemberActivationNote =
        "Member servers, domain controllers, and Windows 11 clients: you can skip activation for short-lived labs, but leaving servers or clients unactivated "
        + "(without KMS/ADBA, offline MAK activation, or controlled outbound access to Microsoft activation endpoints) will eventually cause hourly shutdowns on Evaluation editions or loss of normal access.";

    public const string Win11AccountTitle = "Create a local administrator";

    /// <summary>
    /// How to finish Windows 11 setup with a local account on a network without Internet access. It follows what setup
    /// shows, because BYPASSNRO is missing from some builds. A reusable template uses Audit Mode instead, with no account.
    /// </summary>
    public static string Win11LocalAccount(string keepIsolated) =>
        keepIsolated + "\n"
        + "Setup stops at the network page: press Shift+F10 and run dir %windir%\\System32\\oobe\\bypassnro.cmd. If the file is listed, run OOBE\\BYPASSNRO. After the restart, choose I don't have internet.\n"
        + "Setup offers work or school sign-in: choose Sign-in options, then Domain join instead. This needs Windows 11 Pro or Enterprise.\n"
        + "Create the local administrator and store its password outside Foundry.\n"
        + "Neither works: stop and use different installation media. Do not connect the VM to the Internet.";

    /// <summary>The same steps for a Hyper-V VM, from a template or an ISO.</summary>
    public static readonly string Win11LocalAccountHyperV =
        Win11LocalAccount("Keep the VM on the lab switch. Do not add the Default Switch or an external switch to get past setup.");

    public static readonly IReadOnlyList<HostingOption> HostingOptions =
    [
        new(HostingHyperV,
            "Hyper-V",
            "Hyper-V",
            "Gen 2 VMs from a read-only template VHDX or an ISO.",
            "Prepares reusable sysprepped template VHDXs, verifies GPT/Secure Boot/vTPM, creates an internal virtual switch, and provisions the VMs. USB devices reach a VM only through RDP Enhanced Session redirection."),
        new(HostingVmware,
            "VMware Workstation Pro",
            "VMware Workstation",
            "VMs cloned from a template or installed from an ISO, with USB passthrough.",
            "In the Virtual Network Editor, create a host-only VMnet with DHCP off. For cloning, leave the UEFI server template unencrypted and take a snapshot after Sysprep shuts it down."),
        new(HostingManual,
            "My own machines",
            "My own machines",
            "Physical servers, or VMs on another hypervisor. You install Windows.",
            "Check each machine's firmware and TPM, keep the lab on its own switch or VLAN, and label a USB drive for the offline CA.")
    ];

    public static readonly IReadOnlyList<ConnectivityOption> ConnectivityOptions =
    [
        new(ConnectivityAirGapped,
            "Fully air-gapped / offline",
            "Air-gapped",
            "No direct Internet access during preparation or lab operation. Clean-source acquisition, SHA-256 verification, offline patching, and controlled transfers.",
            "Acquire official ISOs and Checkpoint + Latest Cumulative .msu updates on a separate clean workstation, verify SHA-256 hashes, move them via controlled media, patch templates offline with DISM, and keep clean source media untouched.",
            "No Internet uplink on the lab host or lab VMs. Offline Root CA remains strictly disconnected."),
        new(ConnectivityIsolatedPrep,
            "Isolated lab (controlled Internet during prep)",
            "Isolated + prep net",
            "Use temporary, controlled Internet access only to acquire media and patch reusable templates; keep operational lab VMs isolated with no Internet uplink.",
            "Download trusted Microsoft ISOs and updates during template preparation only, generalize with Sysprep, lock templates read-only, and disconnect any preparation switch before creating lab VMs.",
            "Operational lab VMs run on an isolated internal network with no uplink. Offline Root CA never receives a network adapter."),
        new(ConnectivityConnected,
            "Connected environment",
            "Connected",
            "Lab host and online lab servers may use controlled outbound connectivity (such as Hyper-V Default Switch NAT) for testing and updates.",
            "Obtain trusted Microsoft ISOs and updates directly, validate hashes, and still build clean generalized read-only templates so future labs remain reproducible.",
            "Even in a connected lab, an offline Root CA still gets no network adapter and stays strictly air-gapped.")
    ];

    public static readonly IReadOnlyList<(string Id, string Label)> MediaKinds =
    [
        ("server-iso", "Windows Server ISO"),
        ("client-iso", "Windows 11 ISO"),
        ("update-msu", "Cumulative / Checkpoint .msu"),
        ("server-template", "Reusable Server template VHDX"),
        ("vmware-template", "VMware VMX and snapshot"),
        ("client-template", "Reusable Windows 11 template VHDX")
    ];

    public static bool IsHosting(string? value) => value is HostingHyperV or HostingVmware or HostingManual;

    /// <summary>True when Foundry writes VM provisioning scripts for the hosting environment (Hyper-V or VMware Workstation).</summary>
    public static bool IsVirtualized(string? value) => value is HostingHyperV or HostingVmware;

    public static string Hosting(IReadOnlyDictionary<string, string> answers) =>
        answers.GetValueOrDefault(QuestionHosting) switch
        {
            EarlierBareMetal => HostingManual,
            { } value when IsHosting(value) => value,
            _ => HostingHyperV
        };

    public static string Hosting(LabProject project) => Hosting(DesignAnswers.Latest(project.Answers));

    public static HostingOption HostingInfo(string? id) =>
        HostingOptions.FirstOrDefault(item => item.Id == id) ?? HostingOptions[0];

    public static string Connectivity(IReadOnlyDictionary<string, string> answers) =>
        answers.TryGetValue(QuestionConnectivity, out var value) && value is ConnectivityAirGapped or ConnectivityIsolatedPrep or ConnectivityConnected
            ? value
            : ConnectivityIsolatedPrep;

    public static bool VmwareOnlineUpdates(LabProject project) =>
        Connectivity(project) != ConnectivityAirGapped && (project.EnvironmentPrep?.VmwareTemporaryInternet ?? true);

    public static void SetVmwareUpdates(LabProject project, bool online, DateTimeOffset now)
    {
        var prep = project.EnvironmentPrep ??= new EnvironmentPreparation();
        prep.VmwareTemporaryInternet = online && Connectivity(project) != ConnectivityAirGapped;
        prep.UpdatedAt = project.UpdatedAt = now;
    }

    public static string Connectivity(LabProject project) => Connectivity(DesignAnswers.Latest(project.Answers));

    public static ConnectivityOption ConnectivityInfo(string? id) =>
        ConnectivityOptions.FirstOrDefault(item => item.Id == id) ?? ConnectivityOptions[1];

    public static string MediaKindLabel(string kind) =>
        MediaKinds.FirstOrDefault(item => item.Id == kind).Label ?? kind;

    /// <summary>
    /// Updates the hosting environment without changing PKI architecture, key family, or PKI capabilities.
    /// Adjusts host-specific defaults (VHD transfer disk, Hyper-V uplink, and Hyper-V data disk) when leaving Hyper-V.
    /// </summary>
    public static Dictionary<string, string> ChooseHosting(Catalog catalog, IReadOnlyDictionary<string, string> answers, string hosting)
    {
        if (!IsHosting(hosting))
            throw new ArgumentException("Unknown hosting environment '" + hosting + "'.", nameof(hosting));

        var result = new Dictionary<string, string>(answers, StringComparer.Ordinal)
        {
            [QuestionHosting] = hosting
        };
        if (hosting != Hosting(answers))
            result[LabFirewall.QuestionMode] = LabAddressing.ModeFor(hosting, answers.GetValueOrDefault(LabFirewall.QuestionMode));
        if (hosting != HostingHyperV)
        {
            result[DesignAnswers.QuestionUplink] = "none";
            result[LabWorkspace.QuestionDataDisk] = "no";
            if (!result.TryGetValue(LabWorkspace.QuestionWorkDir, out var curDir)
                || string.Equals(curDir, LabWorkspace.DataDriveFolder, StringComparison.OrdinalIgnoreCase))
                result[LabWorkspace.QuestionWorkDir] = LabWorkspace.SystemDriveFolder;
            if (result.TryGetValue(LabTransfer.Question, out var transfer) && transfer == LabTransfer.Vhd)
                result[LabTransfer.Question] = LabTransfer.Usb;
        }
        // Hyper-V keeps the lab's own disk and folder. It never adds a data disk.
        else if (!result.ContainsKey(LabTransfer.Question))
        {
            result[LabTransfer.Question] = LabTransfer.Vhd;
        }

        return LabDesigner.Resolve(catalog, result);
    }

    /// <summary>
    /// Updates the connectivity posture without changing PKI architecture or key family.
    /// Air-gapped and isolated-prep clear any Hyper-V VM uplink so operational lab VMs stay isolated.
    /// </summary>
    public static Dictionary<string, string> ChooseConnectivity(Catalog catalog, IReadOnlyDictionary<string, string> answers, string connectivity)
    {
        if (connectivity is not (ConnectivityAirGapped or ConnectivityIsolatedPrep or ConnectivityConnected))
            throw new ArgumentException("Unknown connectivity posture '" + connectivity + "'.", nameof(connectivity));

        var result = new Dictionary<string, string>(answers, StringComparer.Ordinal)
        {
            [QuestionConnectivity] = connectivity
        };
        if (connectivity is ConnectivityAirGapped or ConnectivityIsolatedPrep)
            result[DesignAnswers.QuestionUplink] = "none";
        return LabDesigner.Resolve(catalog, result);
    }

    /// <summary>Preparation advisories only. VM provisioning covers vTPMs and Key storage covers each CA's provider.</summary>
    public static IReadOnlyList<string> Advisories(IReadOnlyDictionary<string, string> answers, LabInventoryPlan plan, HyperVHost? host = null)
    {
        var list = new List<string>();
        var hosting = Hosting(answers);
        var connectivity = Connectivity(answers);
        var hasOfflineRoot = plan.ToBuild.Any(machine => machine.Offline);
        var uplink = answers.TryGetValue(DesignAnswers.QuestionUplink, out var up) ? up : "none";

        if (connectivity == ConnectivityAirGapped && uplink is not (null or "" or "none"))
            list.Add("Connectivity mismatch: the lab is set to Fully air-gapped, but servers have an operational uplink (" + uplink + "). Set the lab uplink to None in Network.");
        else if (connectivity == ConnectivityIsolatedPrep && uplink is not (null or "" or "none"))
            list.Add("Isolation note: 'Isolated lab (controlled Internet during prep)' is meant to keep operational lab VMs off the Internet. Consider setting the VM uplink to None once template preparation finishes.");

        if (connectivity == ConnectivityConnected && hasOfflineRoot)
            list.Add("Offline Root CA boundary: even in a connected lab, offline Root CAs (" + string.Join(", ", plan.ToBuild.Where(m => m.Offline).Select(m => m.Name)) + ") stay strictly disconnected with no network adapter.");

        if (connectivity == ConnectivityAirGapped && hasOfflineRoot && LabTransfer.Method(answers, plan) == LabTransfer.Clipboard)
            list.Add("Air-gap transfer note: copy-and-paste through the console leaves an interactive channel open. Prefer " + (hosting == HostingHyperV ? "the transfer disk" : "a dedicated USB drive labeled " + LabTransfer.Label) + ".");

        if (hosting == HostingHyperV && host is { SwitchMode: HyperVHost.ExistingSwitch } && connectivity != ConnectivityConnected)
            list.Add("Switch check: verify existing switch '" + LabHost.Switch(host) + "' is Internal or Private (not External) so lab VMs stay isolated from your production network.");

        if (hosting == HostingHyperV && (plan.ToBuild.Any(m => m.KeyProvider != null)
            ? plan.ToBuild.Any(m => m.KeyProvider?.Setup?.DirectUsb == true)
            : LabKeyStorage.IsPureHardware(LabKeyStorage.Choice(answers))))
            list.Add("Hardware key note: Hyper-V has no USB passthrough. A YubiKey or smart card reaches a VM only through Enhanced Session (RDP) smart card redirection, which a YubiHSM 2 is not covered by. Choose VMware Workstation Pro or Bare Metal to test a USB token or HSM that the CA owns directly.");

        if ((!IsVirtualized(hosting) || connectivity == ConnectivityAirGapped) && LabHierarchies.AnyMlDsa(answers) && answers.GetValueOrDefault(DesignAnswers.QuestionOsVersion) != "2022")
            list.Add("ML-DSA media prerequisite: Windows Server 2025 needs " + LabTransfer.MlDsaUpdate + " (" + LabTransfer.MlDsaBuild + ") plus any prerequisite Checkpoint Cumulative Update in one flat folder (" + LabWorkspace.UpdatesFolder(answers) + ") before installation.");

        return list;
    }

    public static IReadOnlyList<MachineGroup> TemplateGroups(IReadOnlyDictionary<string, string> answers,
        LabInventoryPlan plan, HyperVHost? host = null)
    {
        var groups = LabMedia.Groups(plan);
        if (Hosting(answers) == HostingVmware)
        {
            var settings = LabVmware.Settings(answers, plan);
            return groups.Where(g => LabVmware.MediaOf(settings, g.Id) == LabMedia.Template).ToList();
        }
        if (Hosting(answers) != HostingHyperV) return [];
        host ??= LabHost.Suggested(plan);
        return groups.Where(g => LabHost.MediaOf(host, g.Id) == LabMedia.Template).ToList();
    }

    /// <summary>Tailored preparation checklist for the hosting environment, connectivity posture, and OS mix.</summary>
    public static IReadOnlyList<(string Id, string Text)> Checklist(
        IReadOnlyDictionary<string, string> answers,
        LabInventoryPlan plan,
        string? mediaStrategy = null, HyperVHost? host = null)
    {
        var hosting = Hosting(answers);
        var connectivity = Connectivity(answers);
        var strategy = mediaStrategy is StrategyExistingVhdx or StrategyBuildFromIso ? mediaStrategy : StrategyExistingVhdx;
        var hasClient = plan.ToBuild.Any(machine => machine.IsClient);
        var hasOffline = plan.ToBuild.Any(machine => machine.Offline);
        var serverOs = plan.ToBuild.FirstOrDefault(machine => !machine.IsClient)?.Os ?? "Windows Server 2025";
        var isCore = serverOs.EndsWith(" Core", StringComparison.Ordinal);
        var mlDsa = LabHierarchies.AnyMlDsa(answers) && answers.GetValueOrDefault(DesignAnswers.QuestionOsVersion) != "2022";

        var templates = TemplateGroups(answers, plan, host);
        var serverTemplate = templates.Any(g => g.Id == LabMedia.GroupServers);
        var items = new List<(string Id, string Text)>();
        if (connectivity == ConnectivityAirGapped)
        {
            items.Add(("airgap-source", "Acquired official Microsoft ISOs and standalone .msu updates on a separate, trusted clean workstation (clean-source / clean-keyboard)."));
            items.Add(("airgap-hash", "Verified SHA-256 checksums of every ISO and update file before moving them into the air-gapped environment and logged provenance."));
            items.Add(("airgap-transfer", "Moved verified media via controlled, clean transfer media and preserved unmodified clean source ISOs separately."));
        }
        else if (connectivity == ConnectivityIsolatedPrep)
        {
            items.Add(("prep-boundary", "Kept any Internet access limited to media and template preparation and disconnected temporary uplinks before building lab machines."));
            items.Add(("prep-provenance", "Verified source ISO/update SHA-256 hashes and kept clean original installation media untouched for future rebuilds."));
        }
        else
        {
            items.Add(("conn-provenance", "Acquired official Microsoft installation media and documented ISO/template provenance."));
        }

        if (hosting == HostingHyperV)
        {
            hasClient = templates.Any(g => g.IsClient);
            if (templates.Count > 0 && strategy == StrategyBuildFromIso)
            {
                if (serverTemplate) items.Add(("hv-server-iso", "Built a Generation 2 (UEFI/GPT, Secure Boot) " + serverOs + " reference VM from trusted ISO media"
                    + (isCore ? " (Server Core selected for smaller attack surface)." : " (Desktop Experience selected).")));
                if (hasClient)
                    items.Add(("hv-client-iso", "Built a Generation 2 Windows 11 reference VM with UEFI, Secure Boot, and virtual TPM 2.0 enabled, customized in Audit Mode (Ctrl+Shift+F3) without baking in a user account."));
                items.Add(("hv-cleanup-sysprep", "Applied updates, ran DISM /StartComponentCleanup /ResetBase, generalized with sysprep /generalize /oobe /shutdown, and did not reboot the builder VM."));
                items.Add(("hv-compact-lock", "Removed the builder VM (keeping the VHDX), verified no checkpoints (.avhdx), compacted with Optimize-VHD, and marked the template VHDX read-only."));
            }
            else
            {
                if (serverTemplate) items.Add(("hv-vhdx-validate", "Validated existing generalized (sysprepped) " + serverOs + " VHDX: Generation 2 GPT, unmounted, no .avhdx checkpoints, and marked read-only."));
                if (hasClient)
                    items.Add(("hv-client-vhdx", "Validated generalized Windows 11 VHDX (Generation 2 GPT, read-only) and confirmed target VMs will enable Secure Boot and vTPM."));
            }

            var updateDir = LabWorkspace.UpdatesFolder(answers);
            if (templates.Any(g => g.Id == LabMedia.GroupDesktop))
                items.Add(("hv-jump", "Validated the separate Desktop Experience jump server template."));
            if (mlDsa && serverTemplate)
                items.Add(("hv-mldsa-dism", "Staged Windows Server 2025 Checkpoint Cumulative Update + " + LabTransfer.MlDsaUpdate + " (.msu) in " + updateDir + " and patched the server template offline with Update-LabTemplate.ps1 before locking read-only."));

            items.Add(("hv-switch", "Confirmed Hyper-V switch isolation (" + LabNetwork.SwitchName + " internal switch or isolated private/internal switch) with no accidental External bridge."));
        }
        else if (hosting == HostingVmware)
        {
            var vmware = LabVmware.Settings(answers, plan);
            foreach (var group in templates)
            {
                var first = group.Machines[0];
                items.Add((group.Id == LabMedia.GroupDesktop ? "vmw-jump" : "vmw-template",
                    $"Verified the powered-off, generalized {group.Title} template at {LabVmware.TemplateFor(vmware, first, plan)} with snapshot {LabVmware.SnapshotFor(vmware, first, plan)}."));
            }
            if (hasClient)
                items.Add(("vmw-client", "Planned the Windows 11 client as a VM created with the New Virtual Machine wizard: Windows 11 needs a vTPM, and Workstation adds a vTPM only to an encrypted VM, so the client is not a clone of the server template."));
            // A previous generic network check did not confirm the subnet and mask.
            if (plan.Subnet is { } subnet && LabVmware.IsVmnet(vmware.Vmnet))
                items.Add(($"vmw-vmnet-{vmware.Vmnet.ToUpperInvariant()}-{subnet.Cidr}",
                    $"Verified {vmware.Vmnet} in Virtual Network Editor. Host-only · DHCP off · " + LabVmware.NetworkFields(plan)));
            if (LabVmware.HardwareKeyHolders(answers, plan).Count > 0)
                items.Add(("vmw-usb", "Listed the USB vendor and product IDs (VID:PID) of each YubiKey, YubiHSM, or smart card reader to test, and planned which single VM owns each device: a passed-through device leaves the host and every other VM."));
            items.Add(("vmw-vbs", "Checked whether Hyper-V or virtualization-based security is on for this host. Workstation then runs in Host VBS Mode (15.5.5 or later): no nested virtualization, and VMs may run slower."));
            if (mlDsa && serverTemplate)
                items.Add(("vmw-mldsa", "Installed " + LabTransfer.MlDsaUpdate + " and any prerequisite Checkpoint Cumulative Update in the template VM before Sysprep and the snapshot, so every clone starts patched."));
        }
        else
        {
            items.Add(("man-uefi", "Prepared " + serverOs + " machines with UEFI and Secure Boot, from clean installation media. A cloned VM comes from a template generalized with Sysprep."));
            if (hasClient)
                items.Add(("man-client", "Prepared a Windows 11 test machine with UEFI, Secure Boot and TPM 2.0. On a VM, that is a virtual TPM."));
            items.Add(("man-network", "Connected the lab machines to their own switch or VLAN, with no route to production."));
            if (mlDsa)
                items.Add(("man-mldsa", "Staged " + LabTransfer.MlDsaUpdate + " and any prerequisite Checkpoint Cumulative Update in " + LabWorkspace.UpdatesFolder(answers) + " for offline installation."));
        }

        if (hasOffline)
        {
            items.Add(("offline-root-airgap", "Confirmed the offline Root CA has no network adapter attached and prepared " + (hosting == HostingHyperV ? LabTransfer.DiskName + " or USB " + LabTransfer.Label : "a dedicated USB drive labeled " + LabTransfer.Label) + " for controlled transfers"
                + (hosting == HostingVmware ? ", connected to the offline VM through USB passthrough only while files move." : ".")));
        }

        return items;
    }

    public const string GroupMedia = "Media and provenance";
    public const string GroupMachines = "Templates and machines";
    public const string GroupNetwork = "Network and isolation";
    public const string GroupHost = "Host and hardware keys";

    /// <summary>The section a preparation checklist item is shown under, in this order.</summary>
    public static readonly IReadOnlyList<string> ChecklistGroups = [GroupMedia, GroupMachines, GroupNetwork, GroupHost];

    public static bool IsVmwareNetworkCheck(string id) =>
        id == "vmw-vmnet" || id.StartsWith("vmw-vmnet-", StringComparison.Ordinal);

    public static string ChecklistGroup(string id) => id switch
    {
        _ when id.StartsWith("airgap-", StringComparison.Ordinal) || id.StartsWith("prep-", StringComparison.Ordinal) || id == "conn-provenance" => GroupMedia,
        _ when IsVmwareNetworkCheck(id) => GroupNetwork,
        "hv-switch" or "man-network" or "offline-root-airgap" => GroupNetwork,
        "vmw-usb" or "vmw-vbs" => GroupHost,
        _ => GroupMachines
    };

    /// <summary>Formats the New-LabTemplateVm.ps1 command to create a Generation 2 reference builder VM from an ISO.</summary>
    public static string TemplateBuilderLine(
        string templateVhdx,
        string isoPath,
        string builderVmName,
        bool isClient,
        string? prepSwitchName = null,
        int memoryGb = 4,
        int processors = 2)
    {
        var sizeGb = isClient ? 80 : 60;
        var line = ".\\New-LabTemplateVm.ps1 -Lab -VmName " + LabHost.Quote(builderVmName)
            + " -TemplateVhdx " + LabHost.Quote(templateVhdx)
            + " -IsoPath " + LabHost.Quote(isoPath)
            + " -DiskSizeBytes " + sizeGb.ToString(CultureInfo.InvariantCulture) + "GB";
        if (memoryGb != 4)
            line += " -MemoryStartupBytes " + LabHost.Gb(memoryGb);
        if (processors != 2)
            line += " -ProcessorCount " + processors.ToString(CultureInfo.InvariantCulture);
        if (isClient)
            line += " -EnableTpm";
        if (!string.IsNullOrWhiteSpace(prepSwitchName))
            line += " -SwitchName " + LabHost.Quote(prepSwitchName.Trim());
        return line + " -Start";
    }

    /// <summary>
    /// Interactive in-guest patching helper to run inside a reference builder VM BEFORE the N-1 patch check and Sysprep.
    /// Prompts the operator to choose (A) online Windows Update (sconfig on Server Core, Windows Update Settings on
    /// Desktop / Windows 11) or (B) offline .msu folder installation via Add-WindowsPackage -Online -NoRestart (with
    /// SHA-256 display). Air-gapped builders have only the offline path. Never restarts automatically.
    /// </summary>
    public static string GuestPatchCommands(string? updateFolder = null, bool preferOffline = false, bool isClient = false)
    {
        var updates = string.IsNullOrWhiteSpace(updateFolder) ? LabWorkspace.SystemDriveFolder + "\\Updates" : updateFolder;

        var lines = new List<string>
        {
            "& {",
            "    $defaultDir = " + LabHost.Quote(updates),
            "    Write-Host 'Patch this reference builder VM before running the N-1 check and Sysprep:'",
            "    Write-Host \"  " + (preferOffline ? "" : "[B] ") + "Offline .msu folder via DISM Add-WindowsPackage (default folder: $defaultDir)\""
        };
        if (!preferOffline)
            lines.Add("    Write-Host '  [A] Online Windows Update (sconfig Option 6 on Server Core, or Windows Update Settings on Desktop/Win11)'");
        if (isClient)
            lines.Add("    Write-Host '  Windows 11 note: stay in Audit Mode (Ctrl+Shift+F3) and avoid updating Microsoft Store apps before Sysprep.' -ForegroundColor Cyan");
        if (!preferOffline)
            lines.AddRange(new[]
        {
            "    $choice = Read-Host 'Choose patching method [A/B] (default: A)'",
            "    if ([string]::IsNullOrWhiteSpace($choice)) { $choice = 'A' }",
            "    switch ($choice.Trim().ToUpperInvariant()) {",
            "        'A' {",
            "            $installType = (Get-ItemProperty -LiteralPath 'HKLM:\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion' -Name InstallationType -ErrorAction SilentlyContinue).InstallationType",
            "            if ([string]$installType -eq 'Server Core') {",
            "                Write-Host 'Server Core detected. Opening sconfig (choose Option 6 to download and install updates, then reboot when prompted)...'",
            "                sconfig",
            "            } else {",
            "                Write-Host 'Starting Windows Update scan and opening Settings, Windows Update. Install the latest cumulative update and reboot when prompted.'",
            "                try { Start-Process -FilePath 'UsoClient.exe' -ArgumentList 'StartInteractiveScan' -ErrorAction SilentlyContinue } catch {}",
            "                Start-Process 'ms-settings:windowsupdate'",
            "            }",
            "        }",
            "        'B' {"
        });
        lines.AddRange(new[]
        {
            "            $dir = Read-Host \"Offline .msu folder path (Enter for $defaultDir)\"",
            "            if ([string]::IsNullOrWhiteSpace($dir)) { $dir = $defaultDir }",
            "            if (-not (Test-Path -LiteralPath $dir -PathType Container)) { throw \"Update folder not found: $dir\" }",
            "            $msus = @(Get-ChildItem -LiteralPath $dir -Filter '*.msu' -File)",
            "            if ($msus.Count -eq 0) { throw \"No .msu files found in $dir\" }",
            "            $msus | Get-FileHash -Algorithm SHA256 | Format-Table Path, Hash -AutoSize",
            "            Add-WindowsPackage -Online -PackagePath $dir -NoRestart",
            "            Write-Host 'Offline updates applied. Reboot this builder VM yourself (Restart-Computer) before running the N-1 check and Sysprep.' -ForegroundColor Green",
        });
        if (!preferOffline)
            lines.AddRange(["        }", "        default { throw 'Choose A or B.' }", "    }"]);
        lines.Add("}");
        return string.Join("\r\n", lines);
    }

    /// <summary>
    /// Read-only in-guest check to run inside a reference builder VM before DISM cleanup and Sysprep.
    /// Verifies administrator elevation, OS build, N / N-1 monthly cumulative update freshness relative to the
    /// VM's current month (e.g., on 2026-12-17, December 2026 or November 2026 is OK; older reports STOP),
    /// no pending reboot, optional ML-DSA provider presence, and Windows 11 Audit Mode. Changes nothing.
    /// </summary>
    public static string GuestPatchCheckCommand(bool isClient, bool needsMlDsa)
    {
        var lines = new List<string>
        {
            "& {",
            "    $now   = Get-Date",
            "    $minMo = (Get-Date -Year $now.Year -Month $now.Month -Day 1).AddMonths(-1)",
            "    $cv    = Get-ItemProperty 'HKLM:\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion'",
            "    $build = \"$($cv.CurrentBuild).$($cv.UBR)\"",
            "    $osName = try { (Get-CimInstance Win32_OperatingSystem -ErrorAction Stop).Caption } catch { $null }",
            "    if ([string]::IsNullOrWhiteSpace($osName)) {",
            "        $osName = $cv.ProductName",
            "        if ([int]$cv.CurrentBuild -ge 22000 -and $osName -notlike '*Server*') { $osName = $osName -replace 'Windows 10', 'Windows 11' }",
            "    }",
            "    $admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(544)",
            "    $coreDates = @('ntoskrnl.exe','crypt32.dll','lsasrv.dll','kernel32.dll') | ForEach-Object {",
            "        $f = Get-Item \"$env:windir\\System32\\$_\" -ErrorAction SilentlyContinue",
            "        if ($f) { $f.LastWriteTime }",
            "    }",
            "    $patchDate = ($coreDates | Sort-Object -Descending | Select-Object -First 1)",
            "    $kb = try { Get-CimInstance Win32_QuickFixEngineering -ErrorAction Stop | Sort-Object InstalledOn -Descending | Select-Object -First 1 } catch { $null }",
            "    $cbsRollup = Get-ChildItem 'HKLM:\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Component Based Servicing\\Packages' -ErrorAction SilentlyContinue |",
            "        Where-Object { $_.PSChildName -like 'Package_for_RollupFix*' } | ForEach-Object {",
            "            $p = Get-ItemProperty $_.PSPath -ErrorAction SilentlyContinue",
            "            if ($p -and $p.CurrentState -in 112, 128) {",
            "                $ft = ([int64]$p.InstallTimeHigh -shl 32) -bor ([uint32]$p.InstallTimeLow)",
            "                [pscustomobject]@{ Name = $_.PSChildName; Installed = [DateTime]::FromFileTime($ft) }",
            "            }",
            "        } | Sort-Object Installed -Descending | Select-Object -First 1",
            "    $reboot = (Test-Path 'HKLM:\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Component Based Servicing\\RebootPending') -or",
            "              (Test-Path 'HKLM:\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\WindowsUpdate\\Auto Update\\RebootRequired')",
            "    $resActive = try { (Get-ItemProperty -LiteralPath 'HKLM:\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\ReserveManager' -Name ActiveScenario -ErrorAction Stop).ActiveScenario } catch { 0 }",
            "    $resState = try { (Get-WindowsReservedStorageState -ErrorAction Stop).State } catch { '' }",
            "    $resStatus = if ([int]$resActive -ne 0) { 'STOP: Reserved Storage ActiveScenario is locked (Sysprep 0x800F0975). Pause Windows Update, disconnect NIC, set ReserveManager ActiveScenario=0, reboot, then run Set-WindowsReservedStorageState -State Disabled.' } elseif ([string]$resState -eq 'Enabled') { 'WARN: Reserved Storage is Enabled (run Set-WindowsReservedStorageState -State Disabled before Sysprep)' } elseif ([string]$resState -eq 'Disabled') { 'OK (Disabled)' } else { 'OK' }",
            "    $kspTest = try { certutil.exe -csptest -csp 'Microsoft Software Key Storage Provider' 2>&1 | Out-String } catch { '' }",
            "    $pqcFound = @(@('ML-DSA','Composite-ML-DSA','ML-KEM','Composite-ML-KEM') | Where-Object { $kspTest -match ('(?m)^\\s*' + [regex]::Escape($_) + '\\s*$') })",
            "    $hasMlDsa = $pqcFound -contains 'ML-DSA'",
            "    $pqcLabel = if ($pqcFound.Count -gt 0) { $pqcFound -join ', ' } else { 'none detected in Software KSP' }",
            "    $lcuLabel = if ($kb) { \"$($kb.HotFixID) ($($kb.Description))\" } elseif ($cbsRollup) { $cbsRollup.Name } else { 'none listed' }",
            "    $n1Status = if ($null -eq $patchDate) {",
            "        'STOP: could not read OS binary timestamps'",
            "    } elseif ($patchDate -ge $minMo) {",
            "        \"OK ($($patchDate.ToString('yyyy-MM-dd')) is within $($minMo.ToString('yyyy-MM'))..$($now.ToString('yyyy-MM')))\"",
            "    } else {",
            "        \"STOP: latest OS patch build is $($patchDate.ToString('yyyy-MM-dd')), older than $($minMo.ToString('yyyy-MM')) (N-1). Install the latest monthly cumulative update and reboot.\"",
            "    }",
            "    $row  = { param($check, $status) [pscustomobject]@{ Check = $check; Status = $status } }",
            "    $rows = @(",
            "        & $row 'Running as administrator' $(if ($admin) { 'OK' } else { 'STOP: open PowerShell as an administrator' })",
            "        & $row 'OS build' \"$osName $($cv.DisplayVersion) (build $build)\"",
            "        & $row 'Server date (N / N-1 window)' \"$($now.ToString('yyyy-MM-dd')) (accepts $($minMo.ToString('yyyy-MM')) or $($now.ToString('yyyy-MM')))\"",
            "        & $row 'Latest HotFix / RollupFix' $lcuLabel",
            "        & $row 'Monthly cumulative update (N-1)' $n1Status",
            "        & $row 'PQC CNG algorithms (Software KSP)' $pqcLabel",
            "        & $row 'Pending reboot' $(if ($reboot) { 'STOP: reboot this builder VM before DISM cleanup and Sysprep' } else { 'OK (no reboot pending)' })",
            "        & $row 'Reserved Storage (Sysprep 0x800F0975)' $resStatus"
        };
        if (needsMlDsa)
        {
            lines.Add("        & $row 'ML-DSA provider (" + LabTransfer.MlDsaUpdate + ")' $(if ($hasMlDsa) { 'OK: ML-DSA listed in Microsoft Software Key Storage Provider' + $(if ($pqcFound -contains 'Composite-ML-DSA') { ' (+ Composite-ML-DSA in CNG)' } else { '' }) } else { 'STOP: no ML-DSA in Microsoft Software Key Storage Provider. Install " + LabTransfer.MlDsaUpdate + " (" + LabTransfer.MlDsaBuild + ") or later, then reboot.' })");
        }
        if (isClient)
        {
            lines.Add("        & $row 'BitLocker / Device Encryption (C:)' $(if ((manage-bde.exe -status C: 2>&1 | Out-String) -like '*Fully Decrypted*') { 'OK (C: Fully Decrypted)' } else { 'STOP: BitLocker / Device Encryption is on for C: (Sysprep 0x80310039). Run manage-bde -off C: and wait until Fully Decrypted.' })");
            lines.Add("        & $row 'Windows 11 Audit Mode' $(if ((Get-ItemProperty 'HKLM:\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Setup\\State' -ErrorAction SilentlyContinue).ImageState -eq 'IMAGE_STATE_SPECIALIZE_RESEAL_TO_AUDIT') { 'OK (Audit Mode - no personal account baked in)' } else { 'WARN: not in Audit Mode (a local account is baked into the template; press Ctrl+Shift+F3 at OOBE when rebuilding, and check setuperr.log if Store Appx blocks Sysprep)' })");
        }

        lines.Add("    )");
        lines.Add("    Write-Host (($rows | Format-Table -AutoSize -Wrap | Out-String).Trim())");
        lines.Add("    $stops = @($rows | Where-Object { $_.Status -like 'STOP*' })");
        lines.Add("    if ($stops.Count -gt 0) {");
        lines.Add("        Write-Host ''");
        lines.Add("        Write-Host 'Stop here. Fix each STOP line above before running DISM cleanup and Sysprep.' -ForegroundColor Yellow");
        lines.Add("    } else {");
        lines.Add("        Write-Host ''");
        lines.Add("        Write-Host 'OK to run DISM component cleanup and Sysprep.' -ForegroundColor Green");
        lines.Add("    }");
        lines.Add("}");
        return string.Join("\r\n", lines);
    }

    // The template guide's steps. Finishing one ticks its line in the preparation checklist.
    public const string StepReference = "Create the reference VMs";

    public const string StepSysprep = "Patch, clean up and run Sysprep";

    public const string StepKeep = "Finish and keep the templates";

    public const string StepCheck = "Check the templates";

    /// <summary>
    /// Syncs completed Hyper-V preparation guide steps back into the project's EnvironmentPreparation checklist
    /// without removing any previously recorded checks or media provenance entries.
    /// </summary>
    public static bool ApplyGuideOutcomes(
        LabProject project,
        string strategy,
        IReadOnlyCollection<string> templateGroups,
        IReadOnlyList<(string Step, string Outcome)> outcomes,
        DateTimeOffset now,
        IReadOnlyCollection<string>? verified = null)
    {
        var toAdd = new List<string>();
        foreach (var (step, outcome) in outcomes)
        {
            if (!string.Equals(outcome, "done", StringComparison.OrdinalIgnoreCase))
                continue;
            if (step.Contains(StepReference, StringComparison.Ordinal))
            {
                if (templateGroups.Contains(LabMedia.GroupServers))
                    toAdd.Add("hv-server-iso");
                if (templateGroups.Contains(LabMedia.GroupClient))
                    toAdd.Add("hv-client-iso");
            }
            else if (step.Contains(StepSysprep, StringComparison.Ordinal))
            {
                toAdd.Add("hv-cleanup-sysprep");
            }
            else if (step.Contains(StepKeep, StringComparison.Ordinal))
            {
                toAdd.Add("hv-compact-lock");
            }
            else if (step.Contains(StepCheck, StringComparison.Ordinal) && verified != null)
            {
                if (strategy == StrategyExistingVhdx)
                {
                    if (templateGroups.Contains(LabMedia.GroupServers) && verified.Contains(LabMedia.GroupServers))
                        toAdd.Add("hv-vhdx-validate");
                    if (templateGroups.Contains(LabMedia.GroupClient) && verified.Contains(LabMedia.GroupClient))
                        toAdd.Add("hv-client-vhdx");
                }
                if (templateGroups.Contains(LabMedia.GroupDesktop) && verified.Contains(LabMedia.GroupDesktop))
                    toAdd.Add("hv-jump");
            }
        }

        if (toAdd.Count == 0)
            return false;

        var prep = project.EnvironmentPrep ?? new EnvironmentPreparation { MediaStrategy = strategy };
        var changed = prep.MediaStrategy != strategy && strategy is StrategyExistingVhdx or StrategyBuildFromIso;
        if (changed) prep.MediaStrategy = strategy;
        foreach (var id in toAdd)
        {
            if (!prep.CompletedChecks.Contains(id, StringComparer.Ordinal))
            {
                prep.CompletedChecks.Add(id);
                changed = true;
            }
        }

        if (!changed && project.EnvironmentPrep is not null)
            return false;

        prep.UpdatedAt = now;
        project.EnvironmentPrep = prep;
        project.UpdatedAt = now;
        return true;
    }

    /// <summary>
    /// In-guest cleanup and generalization commands (Microsoft Learn documented sequence) to run inside the reference
    /// builder VM before shutting it down and locking the template VHDX read-only.
    /// </summary>
    public static string GuestGeneralizeCommands(bool isClient, bool offlineUpdates, string? updateFolder = null)
    {
        var updates = string.IsNullOrWhiteSpace(updateFolder) ? LabWorkspace.SystemDriveFolder + "\\Updates" : updateFolder;
        var lines = new List<string>();
        if (offlineUpdates)
        {
            lines.Add("# Optional: install offline Checkpoint + Latest Cumulative .msu updates placed in " + updates);
            lines.Add("Add-WindowsPackage -Online -PackagePath '" + updates + "' -NoRestart");
            lines.Add("");
        }

        if (isClient)
        {
            lines.Add("# Windows 11 note: press Ctrl+Shift+F3 at the first OOBE screen to enter Audit Mode so no user account is baked into the template.");
            lines.Add("# Each VM made from the template creates its own local administrator at first start.");
            lines.Add("# Avoid manually updating Microsoft Store apps before Sysprep.");
            lines.Add("# Pre-Sysprep guards: confirm BitLocker/Device Encryption is off (0x80310039) and disable Reserved Storage (0x800F0975).");
            lines.Add("if ((manage-bde.exe -status C: 2>&1 | Out-String) -notlike '*Fully Decrypted*') { throw 'BitLocker / Device Encryption is active on C: (Sysprep 0x80310039). Run manage-bde -off C: and wait until Fully Decrypted before Sysprep.' }");
            lines.Add("try { Set-WindowsReservedStorageState -State Disabled -ErrorAction Stop | Out-Null } catch { Write-Host 'Note: could not disable Reserved Storage (if Sysprep fails with 0x800F0975, pause Windows Update, clear ReserveManager ActiveScenario=0, reboot, and retry).' -ForegroundColor Yellow }");
            lines.Add("");
        }

        lines.Add("# Reclaim component store space before generalizing");
        lines.Add("dism.exe /Online /Cleanup-Image /StartComponentCleanup /ResetBase");
        lines.Add("");
        lines.Add("# Generalize and shut down. Do NOT boot this reference VM again after shutdown.");
        lines.Add("Start-Process -FilePath 'C:\\Windows\\System32\\Sysprep\\sysprep.exe' -ArgumentList '/generalize /oobe /shutdown' -Wait");
        return string.Join("\r\n", lines);
    }

    /// <summary>
    /// Host-side commands to remove the powered-off reference builder VM (keeping the generalized VHDX),
    /// compact unused space, print its SHA-256 for provenance, and lock it read-only for reuse.
    /// </summary>
    public static string FinalizeTemplateCommands(string templateVhdx, string builderVmName)
    {
        var quotedPath = LabHost.Quote(templateVhdx);
        var quotedVm = LabHost.Quote(builderVmName);
        return string.Join("\r\n",
        [
            "$vm = Get-VM -Name " + quotedVm + " -ErrorAction SilentlyContinue",
            "if ($vm -and $vm.State -ne 'Off') { throw 'Wait for Sysprep to shut down the reference VM completely before finalizing.' }",
            "if ($vm -and (Get-VMSnapshot -VM $vm -ErrorAction SilentlyContinue)) { throw 'Remove/merge VM checkpoints first so no .avhdx files remain.' }",
            "if ($vm) { Remove-VM -Name " + quotedVm + " -Force }",
            "Optimize-VHD -Path " + quotedPath + " -Mode Full",
            "Set-ItemProperty -LiteralPath " + quotedPath + " -Name IsReadOnly -Value $true",
            "Get-FileHash -LiteralPath " + quotedPath + " -Algorithm SHA256 | Format-List Path, Hash"
        ]);
    }

    /// <summary>
    /// Read-only PowerShell validation block for any reusable template VHDX: checks existence, VHDX format,
    /// no parent/differencing chain, not mounted, not directly owned by a VM, read-only attribute, and SHA-256 hash.
    /// Changes nothing.
    /// </summary>
    public static string ValidateTemplateCommand(string templateVhdx, bool isClient, bool needsMlDsa)
    {
        var quoted = LabHost.Quote(templateVhdx);
        var lines = new List<string>
        {
            "& {",
            "    $path = " + quoted,
            "    $row  = { param($check, $status) [pscustomobject]@{ Check = $check; Status = $status } }",
            "    $exists = Test-Path -LiteralPath $path -PathType Leaf",
            "    if (-not $exists) { Write-Host \"STOP: template not found at $path\" -ForegroundColor Yellow; return }",
            "    $item = Get-Item -LiteralPath $path",
            "    $vhd  = Get-VHD -Path $item.FullName",
            "    $owners = @(Get-VM | Get-VMHardDiskDrive | Where-Object { $_.Path -ieq $item.FullName } | ForEach-Object { $_.VMName } | Sort-Object -Unique)",
            "    $hash = (Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash",
            "    $rows = @(",
            "        & $row 'File format' $(if ($item.Extension -ieq '.vhdx' -and $vhd.VhdFormat -eq 'VHDX') { 'OK (VHDX)' } else { 'STOP: must be .vhdx' })",
            "        & $row 'Base disk (not differencing)' $(if ([string]::IsNullOrEmpty($vhd.ParentPath)) { \"OK ($($vhd.VhdType), $([math]::Round($vhd.FileSize/1GB,1)) GB on disk)\" } else { 'STOP: template is itself a differencing disk' })",
            "        & $row 'Not mounted on host' $(if ($null -eq $vhd.DiskNumber) { 'OK' } else { \"STOP: mounted as disk $($vhd.DiskNumber)\" })",
            "        & $row 'Not directly attached as a VM OS disk' $(if ($owners.Count -eq 0) { 'OK' } else { \"STOP: attached to $($owners -join ', ')\" })",
            "        & $row 'Read-only protection' $(if ($item.IsReadOnly) { 'OK: read-only' } else { 'WARN: writable; lock read-only before building lab VMs' })",
            "        & $row 'SHA-256 provenance' $hash",
            "    )",
            "    Write-Host (($rows | Format-Table -AutoSize -Wrap | Out-String).Trim())"
        };
        if (isClient)
            lines.Add("    Write-Host 'Windows 11 note: target VMs must use Generation 2, Secure Boot, and virtual TPM (-EnableTpm).' -ForegroundColor Cyan");
        if (needsMlDsa)
            lines.Add("    Write-Host 'ML-DSA note: ensure " + LabTransfer.MlDsaUpdate + " (" + LabTransfer.MlDsaBuild + ") + checkpoint update were applied via Update-LabTemplate.ps1 before locking read-only.' -ForegroundColor Cyan");
        lines.Add("}");
        return string.Join("\r\n", lines);
    }

    /// <summary>
    /// Console-safe offline Windows Server activation commands (using cscript so output prints cleanly on both
    /// Server Core and Desktop Experience without GUI popups). Never stores a product key.
    /// </summary>
    public static string OfflineActivationCommands() => string.Join("\r\n",
    [
        "# 1. (If licensed Retail/MAK key is not yet installed; Evaluation media must be converted via DISM /Online /Set-Edition first)",
        "#    Type your product key at the offline CA console. Never store product keys in Foundry:",
        "cscript //nologo $env:windir\\System32\\slmgr.vbs /ipk <YOUR-PRODUCT-KEY>",
        "",
        "# 2. Display the Installation ID (IID) on the offline Root/Policy CA:",
        "cscript //nologo $env:windir\\System32\\slmgr.vbs /dti",
        "",
        "# 3. On a separate Internet-connected device (browser or phone), open " + ActivationPortalUrl,
        "#    (or call the Microsoft Activation Center), enter the Installation ID, and obtain the Confirmation ID (CID).",
        "",
        "# 4. Apply the Confirmation ID on the offline CA (continuous digits, no hyphens or spaces):",
        "cscript //nologo $env:windir\\System32\\slmgr.vbs /atp <CONFIRMATION-ID>",
        "",
        "# 5. Verify License Status reports Licensed:",
        "cscript //nologo $env:windir\\System32\\slmgr.vbs /dlv"
    ]);

    /// <summary>Saves or updates an environment preparation record on the project, refusing secret-like fields.</summary>
    public static IReadOnlyList<string> SavePreparation(LabProject project, EnvironmentPreparation prep, DateTimeOffset now)
    {
        var errors = new List<string>();
        foreach (var item in prep.Media ?? [])
        {
            if ((!string.IsNullOrWhiteSpace(item.Notes) && LabCeremony.LooksLikeSecretMaterial(item.Notes))
                || (!string.IsNullOrWhiteSpace(item.Source) && LabCeremony.LooksLikeSecretMaterial(item.Source)))
            {
                errors.Add("Media provenance entry '" + item.Label + "' looks like private key material or an inline password. Remove it.");
            }
        }

        if (errors.Count > 0)
            return errors;

        prep.MediaStrategy = prep.MediaStrategy is StrategyExistingVhdx or StrategyBuildFromIso ? prep.MediaStrategy : StrategyExistingVhdx;
        if (string.IsNullOrWhiteSpace(prep.DeliveryMode))
            prep.DeliveryMode = project.EnvironmentPrep?.DeliveryMode;
        prep.DeliveryMode = LabGuideExport.NormalizeMode(prep.DeliveryMode);
        prep.VmwareTemporaryInternet ??= project.EnvironmentPrep?.VmwareTemporaryInternet;
        if (Connectivity(project) == ConnectivityAirGapped && prep.VmwareTemporaryInternet == true)
            prep.VmwareTemporaryInternet = false;
        prep.CompletedChecks = (prep.CompletedChecks ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).ToList();
        prep.Media = (prep.Media ?? [])
            .Where(item => !string.IsNullOrWhiteSpace(item.Label) || !string.IsNullOrWhiteSpace(item.PathOrFile) || !string.IsNullOrWhiteSpace(item.Sha256))
            .Select(item => new MediaProvenance
            {
                Kind = string.IsNullOrWhiteSpace(item.Kind) ? "server-iso" : item.Kind.Trim(),
                Label = string.IsNullOrWhiteSpace(item.Label) ? MediaKindLabel(item.Kind) : item.Label.Trim(),
                Source = Blank(item.Source),
                PathOrFile = Blank(item.PathOrFile),
                Sha256 = Blank(item.Sha256)?.Replace(" ", "", StringComparison.Ordinal),
                BuildVersion = Blank(item.BuildVersion),
                AcquiredAt = Blank(item.AcquiredAt),
                Notes = Blank(item.Notes)
            })
            .ToList();
        prep.UpdatedAt = now;
        project.EnvironmentPrep = prep;
        project.UpdatedAt = now;
        return [];
    }

    /// <summary>Preferred guide command delivery mode for this project (defaults to Copy/Paste).</summary>
    public static string DeliveryMode(LabProject? project) =>
        LabGuideExport.NormalizeMode(project?.EnvironmentPrep?.DeliveryMode);

    /// <summary>Persists the operator's preferred guide command delivery mode without clearing existing preparation records.</summary>
    public static void SetDeliveryMode(LabProject project, string mode, DateTimeOffset now)
    {
        var normalized = LabGuideExport.NormalizeMode(mode);
        var prep = project.EnvironmentPrep ?? new EnvironmentPreparation();
        if (string.Equals(prep.DeliveryMode, normalized, StringComparison.Ordinal))
            return;
        prep.DeliveryMode = normalized;
        prep.UpdatedAt = now;
        project.EnvironmentPrep = prep;
        project.UpdatedAt = now;
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
