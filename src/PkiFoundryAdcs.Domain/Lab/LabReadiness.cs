namespace PkiFoundryAdcs.Domain;

/// <summary>Lightweight overall readiness state for a planned lab configuration.</summary>
public enum ReadinessLevel
{
    /// <summary>Relevant prerequisites appear satisfied and no blockers are detected.</summary>
    Ready,

    /// <summary>One or more prerequisites are unmet or a configuration blocker was detected.</summary>
    NeedsAttention,

    /// <summary>Prerequisites have not yet been confirmed and no hard blocker was detected.</summary>
    NotVerified
}

/// <summary>Distinguishes genuine deployment blockers from non-blocking warnings or informational notes.</summary>
public enum PrerequisiteSeverity
{
    Blocker,
    Warning,
    Info
}

/// <summary>
/// Distinguishes aggregate VM allocations from realistic recommended host capacity
/// (accounting for offline CAs staying powered off and typical lab CPU oversubscription).
/// </summary>
public sealed record LabResourceEstimate(
    int TotalMachines,
    int OnlineMachines,
    int OfflineMachines,
    int ServerMachines,
    int ClientMachines,
    int MemoryPerVmGb,
    int VcpuPerVm,
    int AggregateVcpu,
    int AggregateRamGb,
    int OnlineRamGb,
    int AggregateStorageGb,
    int RecommendedHostCores,
    int RecommendedHostRamGb,
    int RecommendedHostStorageGb)
{
    public string VmSummary =>
        OfflineMachines > 0
            ? $"{TotalMachines} VMs ({OnlineMachines} online, {OfflineMachines} offline)"
            : TotalMachines == 1 ? "1 VM" : $"{TotalMachines} VMs";

    public string AggregateSummary =>
        $"{AggregateRamGb} GB RAM ({OnlineRamGb} GB online) · {AggregateVcpu} vCPU · ~{AggregateStorageGb} GB thin disk";

    public string RecommendedHostSummary =>
        $"{RecommendedHostRamGb} GB+ RAM · {RecommendedHostCores}+ cores · {RecommendedHostStorageGb} GB+ free SSD";
}

/// <summary>One contextual prerequisite derived dynamically from the active lab configuration.</summary>
public sealed record LabPrerequisiteCheck(
    string Id,
    string Category,
    string Title,
    string Detail,
    PrerequisiteSeverity Severity,
    bool SupportsResponse,
    AssessAnswer Response,
    string ActionableGuidance,
    bool YesMeansUnmet = false)
{
    /// <summary>True when this check is satisfied by the current response.</summary>
    public bool IsSatisfied => SupportsResponse && (YesMeansUnmet ? Response == AssessAnswer.No : Response == AssessAnswer.Yes);

    /// <summary>True when this check represents an active blocker or an unmet answer.</summary>
    public bool IsUnmet =>
        (Severity == PrerequisiteSeverity.Blocker && !IsSatisfied)
        || (SupportsResponse && (YesMeansUnmet ? Response == AssessAnswer.Yes : Response == AssessAnswer.No));
}

/// <summary>Planned VM configuration, never an operator response or discovery result.</summary>
public sealed record VirtualTpmSetup(string Title, string Guidance, IReadOnlyList<string> Machines);

/// <summary>Contextual readiness evaluation derived directly from design answers, inventory, and optional operator responses.</summary>
public sealed record LabReadinessSummary(
    ReadinessLevel Status,
    bool IsSignificant,
    string Headline,
    LabResourceEstimate Resources,
    IReadOnlyList<LabPrerequisiteCheck> Checks,
    int BlockerCount,
    int WarningCount,
    int VerifiedYesCount,
    int UnmetNoCount,
    int UnsureCount)
{
    public VirtualTpmSetup? VirtualTpm { get; init; }
}

/// <summary>
/// Derives contextual lab prerequisites, aggregate vs. recommended host resource estimates, and actionable
/// guidance directly from the lab's existing design answers and inventory plan — never a separate hardcoded checklist.
/// </summary>
public static class LabReadiness
{
    public const string CheckHostCapacity = "host-capacity";
    public const string CheckHyperVUsb = "hosting-hyperv-usb";
    public const string CheckVmwareHost = "hosting-vmware";
    public const string CheckPhysicalHost = "hosting-physical";
    public const string CheckMlDsaOs = "crypto-mldsa-os";
    public const string CheckHsmSimulator = "crypto-hsm-simulator";
    public const string CheckCustomHsmKsp = "crypto-custom-hsm";
    public const string CheckQuasiHardware = "crypto-quasi-hw";
    public const string CheckCeremonyPeople = "ceremony-personnel";
    public const string CheckCeremonyPhysical = "ceremony-physical";
    public const string CheckAlertDelivery = "alerts-delivery";

    public static LabReadinessSummary Evaluate(
        IReadOnlyDictionary<string, string> answers,
        LabInventoryPlan? plan = null,
        HyperVHost? host = null,
        IReadOnlyDictionary<string, AssessAnswer>? responses = null)
    {
        plan ??= LabInventory.Plan(answers);
        var resources = EstimateResources(answers, plan, host);
        var checks = new List<LabPrerequisiteCheck>();

        AssessAnswer ResponseOf(string id, AssessAnswer fallback = AssessAnswer.Unsure) =>
            responses is not null && responses.TryGetValue(id, out var ans) ? ans : fallback;

        var hosting = LabEnvironment.Hosting(answers);
        var connectivity = LabEnvironment.Connectivity(answers);
        var architecture = LabDesigner.Architecture(answers);
        var kspChoice = LabKeyStorage.Choice(answers);
        var kspCanonical = LabKeyStorage.CanonicalMode(kspChoice);
        var assigned = plan.ToBuild.Where(m => m.KeyProvider != null).ToList();
        var isPlatformTpm = assigned.Count == 0 ? LabKeyStorage.IsPlatformCrypto(answers) : assigned.Any(m => m.NeedsTpm);
        var hierarchies = LabHierarchies.All(answers);
        var hasMlDsa = hierarchies.Any(h => h.IsMlDsa);
        var hasOfflineCa = plan.ToBuild.Any(m => m.Offline);
        var virtualTpm = PlanVirtualTpm(plan, hosting);
        var hasHsmSim = LabHsm.IsOn(answers);
        var hasDr = LabDesigner.Has(LabDesigner.DisasterResiliency, answers);
        var hasVsc = LabDesigner.Has(LabDesigner.VirtualSmartCard, answers);
        var hasCeremony = LabDesigner.Has(LabDesigner.KeyCeremony, answers);
        var hasRatification = LabDesigner.Has(LabDesigner.StepRatification, answers);
        var ceremonyMode = LabCeremony.DesignMode(answers);
        var ceremonyInfo = LabCeremony.ModeInfo(ceremonyMode);
        var osVersion = answers.TryGetValue(DesignAnswers.QuestionOsVersion, out var v) ? v : "2025";

        // 1. Compute & Host Capacity (surfaced for multi-VM labs)
        if (resources.TotalMachines >= 4 || resources.RecommendedHostRamGb >= 16)
        {
            var resp = ResponseOf(CheckHostCapacity);
            checks.Add(new LabPrerequisiteCheck(
                CheckHostCapacity,
                "Compute & Host",
                "Host meets the recommended capacity",
                $"Aggregate: {resources.VmSummary} ({resources.AggregateSummary}). Offline CAs stay powered off between signing ceremonies.",
                resp == AssessAnswer.No ? PrerequisiteSeverity.Blocker : PrerequisiteSeverity.Warning,
                SupportsResponse: true,
                Response: resp,
                ActionableGuidance: "Server VMs already default to the 2 GB / 1 vCPU lab minimum. Turn off Site B DR or extra parallel hierarchies under Customize lab, or split VMs across hosts."));
        }

        // 2. Deployment Platform (only critical platform constraints)
        if (hosting == LabEnvironment.HostingVmware)
        {
            var resp = ResponseOf(CheckVmwareHost);
            checks.Add(new LabPrerequisiteCheck(
                CheckVmwareHost,
                "Deployment Platform",
                "VMware Workstation Pro, unencrypted template snapshot & host-only VMnet ready",
                "Requires VMware Workstation Pro (vmrun.exe), a powered-off unencrypted UEFI template snapshot, and a host-only VMnet with DHCP off in Virtual Network Editor.",
                resp == AssessAnswer.No ? PrerequisiteSeverity.Blocker : PrerequisiteSeverity.Warning,
                SupportsResponse: true,
                Response: resp,
                ActionableGuidance: "Create a host-only VMnet (DHCP off) in Virtual Network Editor and snapshot a powered-off unencrypted UEFI template before running New-LabVmwareVms.ps1."));
        }
        else if (hosting != LabEnvironment.HostingHyperV)
        {
            var label = LabEnvironment.HostingInfo(hosting).Title;
            var resp = ResponseOf(CheckPhysicalHost);
            checks.Add(new LabPrerequisiteCheck(
                CheckPhysicalHost,
                "Deployment Platform",
                $"{label} hosts ({resources.TotalMachines}), isolated network & transfer media ready",
                $"Requires {Words.Count(resources.TotalMachines, "UEFI/GPT host")} on an isolated switch or VLAN"
                    + (hasOfflineCa ? " plus a USB drive labeled PKITRANSFER for the offline Root CA." : "."),
                resp == AssessAnswer.No ? PrerequisiteSeverity.Warning : PrerequisiteSeverity.Info,
                SupportsResponse: true,
                Response: resp,
                ActionableGuidance: "Use the machine build sheet on Read the servers to prepare each host with one connected lab NIC."));
        }

        // 3. Cryptography, Providers & Hardware
        if (hasMlDsa)
        {
            var osBlocked = osVersion == "2022";
            var resp = osBlocked ? AssessAnswer.No : ResponseOf(CheckMlDsaOs);
            checks.Add(new LabPrerequisiteCheck(
                CheckMlDsaOs,
                "Cryptography & Hardware",
                $"Windows Server 2025 with {LabTransfer.MlDsaUpdate} for ML-DSA",
                osBlocked
                    ? "ML-DSA requires Windows Server 2025, but the lab OS is set to 2022."
                    : $"ML-DSA CA keys require Windows Server 2025 patched with {LabTransfer.MlDsaUpdate} or newer.",
                osBlocked || resp == AssessAnswer.No ? PrerequisiteSeverity.Blocker : PrerequisiteSeverity.Warning,
                SupportsResponse: !osBlocked,
                Response: resp,
                ActionableGuidance: osBlocked
                    ? "Switch OS version to Windows Server 2025 in Configure the lab, or remove the ML-DSA hierarchy."
                    : $"Patch your Windows Server 2025 template with {LabTransfer.MlDsaUpdate}+ before cloning VMs."));
        }

        if (assigned.Count > 0)
        {
            foreach (var machine in assigned.Where(m => m.KeyProvider?.Device != KeyDevice.Software))
            {
                var provider = machine.KeyProvider!;
                var key = "crypto-" + machine.Key + "-" + provider.Device;
                var conflict = provider.Setup?.DirectUsb == true && hosting == LabEnvironment.HostingHyperV
                    ? "Hyper-V cannot attach direct USB. Choose a supported connection."
                    : provider.Device == KeyDevice.PhysicalTpm && hosting is LabEnvironment.HostingHyperV or LabEnvironment.HostingVmware
                        ? "Choose a virtual TPM, or provide your own physical machine."
                        : null;
                if (conflict == null && machine.NeedsTpm && virtualTpm != null) continue;
                var title = provider.Device switch
                {
                    KeyDevice.PhysicalHsm => "Physical HSM available",
                    KeyDevice.CloudHsm => "Cloud HSM access available",
                    KeyDevice.PhysicalTpm => "Physical TPM available",
                    _ => "Review key storage"
                };
                var response = conflict == null ? ResponseOf(key) : AssessAnswer.No;
                checks.Add(new LabPrerequisiteCheck(key, "CA hardware",
                    machine.Name + " · " + (conflict == null ? title : "Incompatible device"),
                    conflict ?? HardenedDesigner.Guidance(provider),
                    response == AssessAnswer.No ? PrerequisiteSeverity.Blocker : PrerequisiteSeverity.Warning,
                    SupportsResponse: conflict == null, Response: response,
                    ActionableGuidance: conflict == null ? "Check the provider and key support during server readiness." : ""));
            }
        }
        else if (hasHsmSim)
        {
            var resp = ResponseOf(CheckHsmSimulator);
            checks.Add(new LabPrerequisiteCheck(
                CheckHsmSimulator,
                "Cryptography & Hardware",
                "Utimaco SecurityServer simulator .msi & SHA-256 hash ready",
                "Foundry never downloads vendor software. Download Utimaco SecurityServer"
                    + (hasMlDsa ? " (+ Quantum Protect for ML-DSA)" : "")
                    + " from Utimaco's support portal into " + LabHsm.InstallerFolder + ".",
                resp == AssessAnswer.No ? PrerequisiteSeverity.Blocker : PrerequisiteSeverity.Warning,
                SupportsResponse: true,
                Response: resp,
                ActionableGuidance: "Download the simulator from Utimaco's support portal with its SHA-256 hash, or disable Enterprise HSM simulator under Customize lab."));
        }
        else if (kspCanonical == LabKeyStorage.Custom && !isPlatformTpm)
        {
            var kspProblem = LabKeyStorage.Problem(answers);
            var missingName = LabKeyStorage.Name(answers) is null;
            var resp = (kspProblem is not null || missingName) ? AssessAnswer.No : ResponseOf(CheckCustomHsmKsp);
            checks.Add(new LabPrerequisiteCheck(
                CheckCustomHsmKsp,
                "Cryptography & Hardware",
                "Hardware HSM & vendor CNG Key Storage Provider ready",
                kspProblem ?? $"Hardware uses '{LabKeyStorage.Name(answers)}'. Install the vendor KSP on each classical CA so certutil -csplist lists it.",
                (kspProblem is not null || missingName || resp == AssessAnswer.No) ? PrerequisiteSeverity.Blocker : PrerequisiteSeverity.Warning,
                SupportsResponse: kspProblem is null && !missingName,
                Response: resp,
                ActionableGuidance: "Install your vendor HSM KSP on each CA server, or switch to Microsoft Platform Crypto Provider (vTPM) / software-then-hardware on Configure the lab."));
        }
        else if (kspCanonical == LabKeyStorage.QuasiHardware && !isPlatformTpm)
        {
            var resp = ResponseOf(CheckQuasiHardware);
            checks.Add(new LabPrerequisiteCheck(
                CheckQuasiHardware,
                "Cryptography & Hardware",
                "vTPM Virtual Smart Card or YubiKey PIV for software-then-hardware key binding",
                "Software-then-hardware archives the software ceremony backup offline, then binds classical CA keys to a TPM Virtual Smart Card or YubiKey PIV via certutil -repairstore.",
                resp == AssessAnswer.No ? PrerequisiteSeverity.Warning : PrerequisiteSeverity.Info,
                SupportsResponse: true,
                Response: resp,
                ActionableGuidance: "Enable vTPM on classical CA VMs (automatic on Hyper-V) or use software for a zero-hardware lab."));
        }

        // A planned virtual TPM does not imply a physical USB device.
        if (hosting == LabEnvironment.HostingHyperV)
        {
            var needsUsbQuestion = hasVsc || (assigned.Count == 0 && !isPlatformTpm
                && (kspCanonical == LabKeyStorage.Custom && !hasHsmSim || kspCanonical == LabKeyStorage.QuasiHardware));
            if (needsUsbQuestion)
            {
                var usbResp = ResponseOf(CheckHyperVUsb, AssessAnswer.No);
                checks.Add(new LabPrerequisiteCheck(
                    CheckHyperVUsb,
                    "Deployment Platform",
                    "Do you require USB passthrough for a physical security key or HSM?",
                    "Hyper-V does not pass physical USB devices (such as a YubiHSM 2) directly into a VM. Network HSMs, Hyper-V vTPM (Microsoft Platform Crypto Provider), and RDP Enhanced Session smart card redirection work without USB passthrough.",
                    usbResp == AssessAnswer.Yes ? PrerequisiteSeverity.Warning : PrerequisiteSeverity.Info,
                    SupportsResponse: true,
                    Response: usbResp,
                    ActionableGuidance: "Switch Hosting environment to VMware Workstation Pro for physical USB passthrough, or keep Hyper-V with vTPM / RDP smart card redirection / a network HSM.",
                    YesMeansUnmet: true));
            }
        }

        // 4. Ceremony & Personnel (only when multi-person ceremony or ratification is active)
        if (hasCeremony || hasRatification)
        {
            var needsMultiPerson = hasRatification || ceremonyMode != LabCeremony.ModeSingleOperator;
            if (needsMultiPerson)
            {
                var resp = ResponseOf(CheckCeremonyPeople);
                checks.Add(new LabPrerequisiteCheck(
                    CheckCeremonyPeople,
                    "Ceremony & Personnel",
                    $"Participants available · {ceremonyInfo.ParticipantsRequired}",
                    hasCeremony
                        ? $"{ceremonyInfo.ShortTitle} ceremony and/or witnessed ratification uses separation of duties."
                        : "Witnessed step ratification expects 2 distinct people (Operator + Independent Witness).",
                    resp == AssessAnswer.No ? PrerequisiteSeverity.Warning : PrerequisiteSeverity.Info,
                    SupportsResponse: true,
                    Response: resp,
                    ActionableGuidance: "Have a second participant act as Independent Witness. Or turn on 'Solo lab drill' on the ratification card if practicing alone."));
            }

            if (hasCeremony && ceremonyMode is LabCeremony.ModeDualControl or LabCeremony.ModeSplitKnowledge or LabCeremony.ModeQuorum)
            {
                var resp = ResponseOf(CheckCeremonyPhysical);
                checks.Add(new LabPrerequisiteCheck(
                    CheckCeremonyPhysical,
                    "Ceremony & Personnel",
                    $"Physical custody supplies ({ceremonyInfo.HardwareRequirement})",
                    $"{ceremonyInfo.Title} records tamper-evident seals and physical storage arrangements (home lab virtual storage is also supported).",
                    resp == AssessAnswer.No ? PrerequisiteSeverity.Warning : PrerequisiteSeverity.Info,
                    SupportsResponse: true,
                    Response: resp,
                    ActionableGuidance: "For home/virtual labs, choose 'Home / virtual lab' in the ceremony sheet's Physical Security section. Enterprise vaults are never required."));
            }
        }

        // 5. PKI Alert Delivery (only when external egress or third-party relay is selected)
        if (LabDesigner.Has(LabDesigner.PkiAlerts, answers))
        {
            var alertOpt = LabPkiAlerts.Option(answers);
            if (alertOpt.Id == LabPkiAlerts.Smtp2Graph)
            {
                var resp = ResponseOf(CheckAlertDelivery);
                checks.Add(new LabPrerequisiteCheck(
                    CheckAlertDelivery,
                    "Alert Delivery",
                    "SMTP2Graph package, Entra Mail.Send app & SMTP01 HTTPS 443 egress ready",
                    alertOpt.NetworkPrerequisite + " " + alertOpt.AuthPrerequisite,
                    resp == AssessAnswer.No ? PrerequisiteSeverity.Warning : PrerequisiteSeverity.Info,
                    SupportsResponse: true,
                    Response: resp,
                    ActionableGuidance: "Download SMTP2Graph from " + LabPkiAlerts.Smtp2GraphRepoUrl + " with its SHA-256 hash, or switch to Private SMTP Relay (zero Internet egress) under Network settings."));
            }
            else if (alertOpt.Id == LabPkiAlerts.DirectDelivery)
            {
                var resp = ResponseOf(CheckAlertDelivery, AssessAnswer.No);
                checks.Add(new LabPrerequisiteCheck(
                    CheckAlertDelivery,
                    "Alert Delivery",
                    "Direct alert delivery grants Tier 0 Issuing CAs outbound egress",
                    alertOpt.SecurityTradeoff,
                    resp == AssessAnswer.Yes ? PrerequisiteSeverity.Info : PrerequisiteSeverity.Warning,
                    SupportsResponse: true,
                    Response: resp,
                    ActionableGuidance: "Prefer Private SMTP Relay, SMTP2Graph on SMTP01, or Pull-Based Monitoring from PKIJMP01 so Issuing CAs stay under strict deny-outbound rules."));
            }
        }

        var isSignificant = resources.TotalMachines >= 4
            || architecture == LabPresets.Hardened
            || assigned.Any(m => m.KeyProvider?.Device is not (KeyDevice.Software or KeyDevice.VirtualTpm))
            || checks.Any(c => c.Severity == PrerequisiteSeverity.Blocker)
            || kspCanonical != LabKeyStorage.Software
            || hasHsmSim
            || hosting != LabEnvironment.HostingHyperV
            || hasDr
            || hasMlDsa
            || hasVsc
            || hasCeremony
            || hasRatification
            || connectivity == LabEnvironment.ConnectivityAirGapped;

        var blockers = checks.Count(c => c.Severity == PrerequisiteSeverity.Blocker);
        var warnings = checks.Count(c => c.Severity == PrerequisiteSeverity.Warning);
        var satisfiedCount = checks.Count(c => c.IsSatisfied);
        var unmetCount = checks.Count(c => c.IsUnmet);
        var unsureCount = checks.Count(c => c.SupportsResponse && c.Response == AssessAnswer.Unsure);
        var interactiveCount = checks.Count(c => c.SupportsResponse);

        ReadinessLevel status;
        string headline;
        if (blockers > 0 || unmetCount > 0)
        {
            status = ReadinessLevel.NeedsAttention;
            headline = blockers switch
            {
                0 => unmetCount == 1 ? "One prerequisite needs attention." : $"{unmetCount} prerequisites need attention.",
                1 => "Resolve one blocker before deployment.",
                _ => $"Resolve {blockers} blockers before deployment."
            };
        }
        else if (interactiveCount == 0 || (unsureCount == 0 && satisfiedCount == interactiveCount))
        {
            status = ReadinessLevel.Ready;
            headline = "Ready to create the lab. Verify the machines during setup.";
        }
        else
        {
            status = ReadinessLevel.NotVerified;
            headline = (unsureCount == 1 ? "One item" : $"{unsureCount} items") + " to review. You can continue and check later.";
        }

        return new LabReadinessSummary(
            Status: status,
            IsSignificant: isSignificant,
            Headline: headline,
            Resources: resources,
            Checks: checks,
            BlockerCount: blockers,
            WarningCount: warnings,
            VerifiedYesCount: satisfiedCount,
            UnmetNoCount: unmetCount,
            UnsureCount: unsureCount) { VirtualTpm = virtualTpm };
    }

    private static VirtualTpmSetup? PlanVirtualTpm(LabInventoryPlan plan, string hosting)
    {
        // Use the same VM flags as provisioning. Windows 11 and smart card test machines
        // must not inflate the CA count. VMware also needs manual setup for those guests.
        var targets = plan.ToBuild.Where(m => m.NeedsTpm && (hosting != LabEnvironment.HostingHyperV
            || m.KeyProvider?.Setup?.DirectUsb != true)).ToArray();
        var cas = targets.Where(m => m.ReadinessRole is "root-ca" or "enterprise-ca" or "policy-ca" or "standalone-ca").ToArray();
        var machines = hosting == LabEnvironment.HostingVmware ? targets : cas;
        if (machines.Length == 0) return null;
        var role = machines.Length == cas.Length ? "CA " : "";
        // Your own machine can be physical, so its TPM can be too.
        var title = (hosting == LabEnvironment.HostingManual ? "TPM" : "Virtual TPM") + $" · {machines.Length} {role}" + (hosting == LabEnvironment.HostingManual ? machines.Length == 1 ? "machine" : "machines" : machines.Length == 1 ? "VM" : "VMs");
        var guidance = hosting switch
        {
            LabEnvironment.HostingHyperV => "The Hyper-V script adds each vTPM. Check host and guest readiness before CA installation.",
            LabEnvironment.HostingVmware => "Encrypt each listed VM in VMware Workstation and add a vTPM manually before first start.",
            _ => "On a VM, add a vTPM on its host. On a physical server, turn on the TPM in its firmware. Then check server readiness."
        };
        return new(title, guidance, machines.Select(m => m.Name).ToArray());
    }

    public static LabResourceEstimate EstimateResources(
        IReadOnlyDictionary<string, string> answers,
        LabInventoryPlan plan,
        HyperVHost? host = null)
    {
        var toBuild = plan.ToBuild;
        var total = toBuild.Count;
        var offline = toBuild.Count(m => m.Offline);
        var online = total - offline;
        var clients = toBuild.Count(m => m.IsClient);
        var servers = total - clients;

        var memPerVm = host is { MemoryGb: >= LabHost.MinMemoryGb and <= LabHost.MaxMemoryGb }
            ? host.MemoryGb
            : 2;
        var vcpuPerVm = host is { Processors: >= 1 and <= LabHost.MaxProcessors }
            ? host.Processors
            : 1;

        var aggregateRam = 0;
        var onlineRam = 0;
        var aggregateVcpu = 0;
        var onlineVcpu = 0;
        foreach (var m in toBuild)
        {
            var vmRam = m.IsClient ? Math.Max(4, memPerVm) : memPerVm;
            var vmCpu = m.IsClient ? Math.Max(2, vcpuPerVm) : vcpuPerVm;
            aggregateRam += vmRam;
            aggregateVcpu += vmCpu;
            if (!m.Offline)
            {
                onlineRam += vmRam;
                onlineVcpu += vmCpu;
            }
        }

        var includeDataDisk = LabWorkspace.UseDataDisk(answers, host);
        // Each template counts once. A machine with its own disk, from an ISO or a copy of the template, counts another image.
        var hosting = LabEnvironment.Hosting(answers);
        var vmware = hosting == LabEnvironment.HostingVmware ? LabVmware.Settings(answers, plan) : null;
        var templatesGb = 0;
        var ownImagesGb = 0;
        foreach (var group in LabMedia.Groups(plan))
        {
            var imageGb = group.IsClient ? 18 : 12;
            var iso = vmware is not null
                ? LabVmware.MediaOf(vmware, group.Id) == LabMedia.Iso
                : hosting != LabEnvironment.HostingHyperV || host is not null && LabHost.MediaOf(host, group.Id) == LabMedia.Iso;
            if (!iso)
                templatesGb += imageGb;
            ownImagesGb += imageGb * group.Machines.Count(m => iso || !m.SharedDisk);
        }
        var aggregateStorageGb = Math.Max(15, templatesGb + ownImagesGb + total * (includeDataDisk ? 4 : 3));

        var hostOsOverhead = online >= 5 ? 4 : 2;
        var recRam = RoundUpRamTier(onlineRam + hostOsOverhead);
        var rawHostCores = (int)Math.Ceiling(onlineVcpu / 3.0) + 1;
        var recCores = rawHostCores <= 2 ? 2 : rawHostCores <= 4 ? 4 : rawHostCores <= 6 ? 6 : rawHostCores <= 8 ? 8 : rawHostCores <= 12 ? 12 : 16;
        var recStorage = Math.Max(30, (int)(Math.Ceiling(aggregateStorageGb * 1.15 / 10.0) * 10));

        return new LabResourceEstimate(
            TotalMachines: total,
            OnlineMachines: online,
            OfflineMachines: offline,
            ServerMachines: servers,
            ClientMachines: clients,
            MemoryPerVmGb: memPerVm,
            VcpuPerVm: vcpuPerVm,
            AggregateVcpu: aggregateVcpu,
            AggregateRamGb: aggregateRam,
            OnlineRamGb: onlineRam,
            AggregateStorageGb: aggregateStorageGb,
            RecommendedHostCores: recCores,
            RecommendedHostRamGb: recRam,
            RecommendedHostStorageGb: recStorage);
    }

    private static int RoundUpRamTier(int gb) => gb switch
    {
        <= 8 => 8,
        <= 12 => 12,
        <= 16 => 16,
        <= 24 => 24,
        <= 32 => 32,
        <= 48 => 48,
        <= 64 => 64,
        <= 96 => 96,
        _ => 128
    };
}
