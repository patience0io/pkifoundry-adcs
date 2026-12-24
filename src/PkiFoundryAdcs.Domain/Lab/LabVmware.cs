using System.Globalization;
using System.Net;

namespace PkiFoundryAdcs.Domain;

/// <summary>The VMware Workstation Pro settings a design records, read from its answers with defaults filled in.</summary>
public sealed record VmwareSettings(string TemplateVmx, string TemplateSnapshot, string VmRoot, string Vmnet)
{
    /// <summary>The Desktop Experience template for a jump server among Server Core servers.</summary>
    public string JumpTemplateVmx { get; init; } = "";

    public string JumpSnapshot { get; init; } = "";

    /// <summary>template or iso for the server group.</summary>
    public string ServerMedia { get; init; } = LabMedia.Template;

    /// <summary>template or iso for the jump server group.</summary>
    public string JumpMedia { get; init; } = LabMedia.Template;

    public string ServerIso { get; init; } = "";

    public string JumpIso { get; init; } = "";

    /// <summary>The Windows 11 ISO. A Workstation Windows 11 VM is always made from an ISO in the New Virtual Machine wizard.</summary>
    public string ClientIso { get; init; } = "";
}

/// <summary>
/// VMware Workstation Pro hosting (ADR 028). Foundry writes vmrun-based commands from the design inventory and runs none
/// of them. Only operations that Workstation documents for vmrun and the .vmx file are scripted: full and linked clones from a
/// template snapshot, fixed MAC addresses in the documented manual range, the lab adapter on a custom VMnet, and USB
/// controller settings. Creating a VMnet, encrypting a VM, and adding a vTPM stay manual steps in Workstation.
/// </summary>
public static class LabVmware
{
    public const string Module = "lab-vms-vmware";
    public const string UsbScriptRelative = "build/lab/vmware-vms/Set-LabVmwareUsb.ps1";

    public const string QuestionTemplate = "lab-vmware-template";
    public const string QuestionSnapshot = "lab-vmware-snapshot";
    public const string QuestionVmRoot = "lab-vmware-vm-root";
    public const string QuestionVmnet = "lab-vmware-vmnet";

    // Host settings kept as answers without a designer question, like the four above they change only the VM lines.
    public const string QuestionJumpTemplate = "lab-vmware-jump-template";
    public const string QuestionJumpSnapshot = "lab-vmware-jump-snapshot";
    public const string QuestionServerMedia = "lab-vmware-media-servers";
    public const string QuestionJumpMedia = "lab-vmware-media-desktop";
    public const string QuestionServerIso = "lab-vmware-iso-servers";
    public const string QuestionJumpIso = "lab-vmware-iso-desktop";
    public const string QuestionClientIso = "lab-vmware-iso-client";

    /// <summary>Every answer that holds a VMware host setting. A change reopens only the VMware VMs step.</summary>
    public static readonly IReadOnlyList<string> HostQuestions =
    [
        QuestionTemplate, QuestionSnapshot, QuestionVmRoot, QuestionVmnet,
        QuestionJumpTemplate, QuestionJumpSnapshot, QuestionServerMedia, QuestionJumpMedia,
        QuestionServerIso, QuestionJumpIso, QuestionClientIso
    ];

    public const string TemplateFolder = "D:\\VMware\\Templates";
    /// <summary>The suffix of a template's default snapshot name, such as WS2025-Core-Sysprep.</summary>
    public const string SnapshotSuffix = "-Sysprep";
    public const string DefaultVmRoot = "D:\\VMware\\Lab";
    public const string DefaultVmnet = "VMnet10";

    // Workstation's manual range has 22 variable bits. Keep 00:50:56:3A for legacy IP-based
    // addresses. Each remaining fourth octet holds 1024 blocks of 64 stable machine slots.
    public const int MacBlockCount = 63 * 1024;
    private const int LegacyOctet = 0x3A;

    public static int AllocateMacBlock(string projectId, IEnumerable<int>? reserved = null)
    {
        var used = reserved?.ToHashSet();
        var first = (int)(Convert.ToUInt32(projectId[..8], 16) % MacBlockCount);
        for (var i = 0; i < MacBlockCount; i++)
        {
            var block = (first + i) % MacBlockCount;
            if (used is null || !used.Contains(block))
                return block;
        }
        throw new ArgumentException("All VMware MAC blocks are in use in this lab library.");
    }

    /// <summary>An example device for the USB lines: Yubico's vendor ID with a YubiKey 5 (OTP+FIDO+CCID) product ID. Replace it.</summary>
    public const string ExampleUsbDevice = "1050:0407";

    public static string TemplatePath(string? os) =>
        TemplateFolder + "\\" + LabCommands.TemplateName(os) + "\\" + LabCommands.TemplateName(os) + ".vmx";

    // The VMX lives on the Workstation host. Do not resolve it against the computer running Foundry.
    private static (string Name, string Folder) TemplateParts(string vmx)
    {
        var split = vmx.LastIndexOfAny(['\\', '/']);
        var name = vmx[(split + 1)..];
        if (name.EndsWith(".vmx", StringComparison.OrdinalIgnoreCase))
            name = name[..^4];
        var folder = split < 0 ? "" : vmx[..(split == 2 && vmx[1] == ':' ? 3 : split)];
        return (name, folder);
    }

    /// <summary>The default snapshot for a template: its file name and -Sysprep, such as WS2025-Core-Sysprep.</summary>
    public static string DefaultSnapshot(string templateVmx)
    {
        var name = TemplateParts(templateVmx).Name;
        return (name.Length == 0 ? "Template" : name) + SnapshotSuffix;
    }

    /// <summary>The jump server's template beside the server template's folder, named for its own template.</summary>
    private static string SiblingTemplate(string serverTemplate, string? os)
    {
        var name = LabCommands.TemplateName(os);
        var folder = serverTemplate;
        for (var up = 0; up < 2; up++)
        {
            var cut = folder.LastIndexOf('\\');
            folder = cut > 2 ? folder[..cut] : TemplateFolder;
        }

        return folder + "\\" + name + "\\" + name + ".vmx";
    }

    /// <summary>The settings for a design: the typed answers, or the example defaults when an answer is missing.</summary>
    public static VmwareSettings Settings(IReadOnlyDictionary<string, string> answers, LabInventoryPlan plan)
    {
        string Get(string id, string fallback) =>
            answers.TryGetValue(id, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : fallback;

        var primary = plan.ToBuild.FirstOrDefault(machine => !machine.IsClient && machine.Key != LabNames.JumpServer)
            ?? plan.ToBuild.FirstOrDefault(machine => !machine.IsClient);
        var template = Get(QuestionTemplate, TemplatePath(primary?.Os));
        var jump = plan.ToBuild.FirstOrDefault(machine => machine.Key == LabNames.JumpServer);
        var jumpTemplate = Get(QuestionJumpTemplate, SiblingTemplate(template, jump?.Os ?? "Windows Server 2025 Desktop Experience"));
        var groups = LabMedia.Groups(plan);
        string IsoDefault(string id) => groups.FirstOrDefault(group => group.Id == id) is { } group
            ? LabMedia.DefaultIso(group)
            : LabMedia.IsoFolder + "\\" + (id == LabMedia.GroupClient ? "Windows11.iso" : "WindowsServer2025.iso");
        return new VmwareSettings(
            template,
            Get(QuestionSnapshot, DefaultSnapshot(template)),
            Get(QuestionVmRoot, DefaultVmRoot).TrimEnd('\\'),
            Get(QuestionVmnet, DefaultVmnet))
        {
            JumpTemplateVmx = jumpTemplate,
            JumpSnapshot = Get(QuestionJumpSnapshot, DefaultSnapshot(jumpTemplate)),
            ServerMedia = LabMedia.Normalize(Get(QuestionServerMedia, LabMedia.Template)),
            JumpMedia = LabMedia.Normalize(Get(QuestionJumpMedia, LabMedia.Template)),
            ServerIso = Get(QuestionServerIso, IsoDefault(LabMedia.GroupServers)),
            JumpIso = Get(QuestionJumpIso, IsoDefault(LabMedia.GroupDesktop)),
            ClientIso = Get(QuestionClientIso, IsoDefault(LabMedia.GroupClient))
        };
    }

    /// <summary>template or iso for one machine group. The Windows 11 client is always made from its ISO.</summary>
    public static string MediaOf(VmwareSettings settings, string groupId) => groupId switch
    {
        LabMedia.GroupClient => LabMedia.Iso,
        LabMedia.GroupDesktop => settings.JumpMedia,
        _ => settings.ServerMedia
    };

    /// <summary>The ISO a machine installs from, or null when it is a clone of a template.</summary>
    public static string? IsoFor(VmwareSettings settings, LabMachine machine, LabInventoryPlan plan)
    {
        if (LabMedia.GroupOf(plan, machine) is not { } group || MediaOf(settings, group.Id) != LabMedia.Iso)
            return null;
        return group.Id switch
        {
            LabMedia.GroupClient => settings.ClientIso,
            LabMedia.GroupDesktop => settings.JumpIso,
            _ => settings.ServerIso
        };
    }

    /// <summary>The snapshot a machine's clone is made from.</summary>
    public static string SnapshotFor(VmwareSettings settings, LabMachine machine, LabInventoryPlan plan) =>
        LabMedia.GroupOf(plan, machine)?.Id == LabMedia.GroupDesktop ? settings.JumpSnapshot : settings.TemplateSnapshot;

    /// <summary>What is wrong with the typed settings, or nothing. Paths are checked for form only.</summary>
    public static IReadOnlyList<string> Check(VmwareSettings settings, LabInventoryPlan? plan = null)
    {
        var problems = new List<string>();
        var groups = plan is null ? [] : LabMedia.Groups(plan);
        if (plan is null || groups.Any(group => group.Id == LabMedia.GroupServers))
        {
            if (settings.ServerMedia == LabMedia.Iso)
                LabMedia.CheckIso(problems, "The server ISO", settings.ServerIso);
            else
            {
                CheckPath(problems, "The template VM", settings.TemplateVmx, ".vmx");
                CheckSnapshot(problems, "The template snapshot", settings.TemplateSnapshot);
            }
        }

        if (groups.Any(group => group.Id == LabMedia.GroupDesktop))
        {
            if (settings.JumpMedia == LabMedia.Iso)
                LabMedia.CheckIso(problems, "The jump server ISO", settings.JumpIso);
            else
            {
                CheckPath(problems, "The jump server template VM", settings.JumpTemplateVmx, ".vmx");
                CheckSnapshot(problems, "The jump server snapshot", settings.JumpSnapshot);
            }
        }

        if (groups.Any(group => group.Id == LabMedia.GroupClient))
            LabMedia.CheckIso(problems, "The Windows 11 ISO", settings.ClientIso);

        CheckPath(problems, "The VM folder", settings.VmRoot, null);
        if (!IsVmnet(settings.Vmnet))
            problems.Add("The lab network must be a private host-only VMnet, such as " + DefaultVmnet + ": VMnet2 to VMnet19. Not VMnet0 (bridged to your network), VMnet1 (host-only with DHCP on), or VMnet8 (Workstation's NAT network, with internet access and DHCP).");
        return problems;
    }

    private static void CheckSnapshot(List<string> problems, string what, string name)
    {
        if (name.Length is 0 or > 80 || name.IndexOfAny(['\'', '"', '`', '\r', '\n', '=']) >= 0)
            problems.Add(what + " name needs 1 to 80 characters without quotes, backticks, or =.");
    }

    /// <summary>A custom host-only network for the lab: VMnet2 to VMnet19, except VMnet8 (NAT by default).</summary>
    public static bool IsVmnet(string? name) =>
        name is not null
        && name.StartsWith("VMnet", StringComparison.OrdinalIgnoreCase)
        && int.TryParse(name.AsSpan(5), NumberStyles.None, CultureInfo.InvariantCulture, out var number)
        && number is >= 2 and <= 19 and not 8
        && name.Equals("VMnet" + number.ToString(CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);

    /// <summary>Once assigned, the project block and role slot survive renames and IP edits.</summary>
    public static string? Mac(LabMachine machine)
    {
        if (machine.Offline || machine.IsClient || machine.Source != MachineSource.Build)
            return null;
        // The MAC finds the lab adapter, so a server on the person's own network needs one as much as a planned one.
        if (machine.VmwareMacBlock is { } block)
        {
            if (block is < 0 or >= MacBlockCount || LabNetwork.Offset(machine.Key) is not int slot || slot is < 0 or >= 64)
                throw new InvalidOperationException("Invalid VMware MAC block or machine slot for " + machine.Key);
            var fourth = block / 1024;
            if (fourth >= LegacyOctet) fourth++;
            var suffix = (block % 1024) * 64 + slot;
            return $"00:50:56:{fourth:X2}:{suffix >> 8:X2}:{suffix & 255:X2}";
        }

        // Older saved labs and design-only previews use the original IP-based mapping.
        if (!IPAddress.TryParse(machine.Address, out var ip) || ip.GetAddressBytes() is not { Length: 4 } bytes)
            return null;
        return $"00:50:56:{LegacyOctet:X2}:{bytes[2]:X2}:{bytes[3]:X2}";
    }

    /// <summary>Get-NetAdapter prints MAC addresses with hyphens.</summary>
    public static string GuestMac(string mac) => mac.Replace(':', '-');

    /// <summary>Machines the script clones: every server. A Windows 11 client needs a vTPM at install time, so it is built by hand.</summary>
    public static IReadOnlyList<LabMachine> Cloned(LabInventoryPlan plan) =>
        plan.ToBuild.Where(machine => !machine.IsClient).ToList();

    /// <summary>The CA machines whose key the design keeps on a device a VM can own through USB passthrough.</summary>
    public static IReadOnlyList<LabMachine> HardwareKeyHolders(IReadOnlyDictionary<string, string> answers, LabInventoryPlan plan)
    {
        if (plan.Machines.Any(m => m.KeyProvider != null))
            return plan.ToBuild.Where(m => m.KeyProvider?.Setup?.DirectUsb == true).ToList();
        var choice = LabKeyStorage.Choice(answers);
        if (!LabKeyStorage.IsHardwareBacked(choice) || choice == LabKeyStorage.Tpm)
            return [];
        return plan.ToBuild
            .Where(machine => machine.ReadinessRole is "enterprise-ca" or "standalone-ca" or "root-ca")
            .ToList();
    }

    /// <summary>The template for one machine: the jump server's own Desktop Experience template among Server Core servers.</summary>
    public static string TemplateFor(VmwareSettings settings, LabMachine machine, LabInventoryPlan plan) =>
        LabMedia.GroupOf(plan, machine)?.Id == LabMedia.GroupDesktop ? settings.JumpTemplateVmx : settings.TemplateVmx;

    public static string VmxPath(VmwareSettings settings, LabMachine machine) =>
        settings.VmRoot + "\\" + machine.Name + "\\" + machine.Name + ".vmx";

    public static IReadOnlyList<(string Title, string Detail)> ClientWizard(VmwareSettings settings, LabMachine machine) =>
    [
        ("Guest operating system", "Select “I will install the operating system later”.\nChoose Microsoft Windows > Windows 11 x64."),
        ("Virtual machine name", machine.Name),
        ("Location", settings.VmRoot + "\\" + machine.Name),
        ("Encryption", "If prompted, encrypt the files needed for the TPM or the entire VM. Save the password securely outside Foundry."),
        ("Disk capacity", "Use at least 64 GB. Select Store virtual disk as a single file and finish with the VM powered off."),
        ("VM > Settings", "Check for 2 processor cores and 4096 MB of memory or more. Under Options > Advanced, verify UEFI and Secure Boot."),
        ("Trusted Platform Module", "If Hardware has no TPM, check Options > Access Control > Encrypt. Once encrypted, choose Hardware > Add > Trusted Platform Module."),
        ("Network Adapter", $"Keep one adapter. Select Custom > {settings.Vmnet} (host-only, DHCP off) and check Connect at power on."),
        ("CD/DVD", "Choose Use ISO image file and check Connect at power on.\n" + settings.ClientIso)
    ];

    public const string MountTools = "Sign in as local administrator and eject the Windows ISO. In Workstation choose VM > Install VMware Tools. If unavailable, mount a verified Windows VMware Tools ISO in the virtual DVD drive.";
    public const string ToolsCore = @"Exit SConfig to PowerShell. Run Get-Volume to find the VMware Tools DVD letter. If it is E, run E:\setup64.exe or E:\setup.exe, whichever is present. Choose Typical and finish setup.";
    public const string ToolsDesktop = "Choose Run setup64.exe or setup.exe in AutoPlay. If no prompt appears, open the VMware Tools DVD in File Explorer and run its installer. Choose Typical and complete setup.";
    public const string VerifyTools = "Restart. Run Get-Service VMTools in PowerShell. Check for Running before continuing. Eject the Tools DVD.";

    public static IReadOnlyList<(string Title, string Detail)> IsoInstall(VmwareSettings settings, LabMachine machine, string iso, string? target = null)
    {
        var core = machine.Os.EndsWith(" Core", StringComparison.Ordinal);
        var edition = machine.IsClient
            ? "Select Windows 11 Pro or Enterprise for domain join."
            : "Select " + machine.Os + (core ? " (the entry without Desktop Experience)" : "") + ".";
        var network = machine.Offline ? "Keep this VM offline with no network adapter."
            : $"Keep the adapter on {settings.Vmnet}. Do not switch to NAT or bridged networking for setup.";
        var steps = new List<(string Title, string Detail)>
        {
            ("Boot from the Windows ISO", "Power on " + (target ?? machine.Name) + " if needed. Click in the console and press a key at the CD/DVD prompt. If you miss it, restart with the ISO connected.\n" + iso),
            ("Install on the new disk", edition + " Choose unallocated space on the new disk. Stop if you see existing data."
                + (machine.IsClient ? "" : " Set the local Administrator password. " + network))
        };
        if (machine.IsClient)
            steps.Add((LabEnvironment.Win11AccountTitle, LabEnvironment.Win11LocalAccount(network)));
        steps.AddRange([
            ("Mount VMware Tools", MountTools),
            (core ? "Install Tools on Server Core" : "Install VMware Tools", core ? ToolsCore : ToolsDesktop),
            ("Verify and update", VerifyTools + " Install the latest applicable cumulative update from verified offline media and restart.")
        ]);
        return steps.Select((step, index) => ((index + 1) + ". " + step.Title, step.Detail)).ToList();
    }

    public static IReadOnlyList<(string Title, string Detail)> TpmSteps(VmwareSettings settings, LabMachine machine)
    {
        var network = machine.Offline ? "Confirm there is no network adapter."
            : $"Check Custom {settings.Vmnet} and verify MAC {Mac(machine)} in Network Adapter > Advanced.";
        return [
            ("1. Open the powered-off VM", "Look for " + machine.Name + " in the Workstation library. If missing, use File > Open and select "
                + VmxPath(settings, machine) + ". Keep it powered off. " + network),
            ("2. Encrypt this VM", "VM > Settings > Options > Access Control > Encrypt. If Workstation mentions a linked parent, cancel and check the VM path. "
                + "Full encryption covers the virtual disks. Fast encryption covers the files needed for the TPM. Save the password separately and wait for encryption to finish."),
            ("3. Add the virtual TPM", "In VM Settings, choose Hardware > Add > Trusted Platform Module > Finish. Click OK, then reopen Hardware and verify the TPM is listed before first boot.")
        ];
    }

    public const string ConsoleTransfer = "Use VMware Tools and check VM > Settings > Options > Guest Isolation for copy and paste. Test file transfer through the host first. If unavailable, use controlled transfer media. Keep the root offline.";

    public const string ServerResources = "2 GB RAM · 1 vCPU";

    /// <summary>Operator choices in the Workstation Custom wizard, in order. Every template is a parent VM.</summary>
    public static IReadOnlyList<(string Title, string Detail)> TemplateWizard(VmwareSettings settings, LabInventoryPlan plan)
    {
        var parents = LabMedia.Groups(plan).Where(g => MediaOf(settings, g.Id) == LabMedia.Template).ToList();
        if (parents.Count == 0) return [];
        var versions = parents.Select(g => g.Machines[0].Os.Contains("2022", StringComparison.Ordinal)
            ? "Windows Server 2022" : "Windows Server 2025").Distinct();
        var fields = new List<(string Title, string Detail)>
        {
            ("New Virtual Machine", "File > New Virtual Machine > Custom (advanced). Keep the default hardware compatibility for this host."),
            ("Guest operating system", "Select “I will install the operating system later”, then Microsoft Windows > " + string.Join(" or ", versions) + ".")
        };
        foreach (var group in parents)
        {
            var first = group.Machines[0];
            var (name, folder) = TemplateParts(TemplateFor(settings, first, plan));
            fields.Add((first.Os, $"Virtual machine name    {name}\nLocation    {folder}"));
        }
        fields.AddRange([
            ("Firmware Type", "Select UEFI and check Secure Boot."),
            ("Processor Configuration", "1 processor, 1 core per processor (1 vCPU)."),
            ("Memory", "Use 4096 MB for setup. Server VM defaults in Build · " + ServerResources + "."),
            ("Network Type", "Select “Use host-only networking”. Keep one adapter."),
            ("I/O Controller Types", "Keep LSI Logic SAS for the SCSI controller."),
            ("Select a Disk Type", "Choose NVMe if recommended. Otherwise choose SCSI."),
            ("Select a Disk", "Create a new virtual disk."),
            ("Specify Disk Capacity", "Use 60 GB. Clear “Allocate all disk space now” and select “Store virtual disk as a single file”."),
            ("Specify Disk File", "Keep the new .vmdk in this VM’s folder."),
            ("Customize Hardware", "Network Adapter > clear Connect at power on. Leave the parent unencrypted and omit the vTPM. Build assigns the lab VMnet to online clones."),
            ("Finish", "Leave the VM off. If the .vmx path differs from Media, save the actual path under Change host settings and reopen this guide.")
        ]);
        return fields;
    }

    public static string NetworkFields(LabInventoryPlan plan) => plan.Subnet is { } subnet
        ? $"Subnet IP {subnet.Address(0)}  ·  Subnet mask {subnet.SubnetMask}"
        : "Fix the lab address range in Foundry before configuring the network.";

    public static string NetworkSetup(VmwareSettings settings, LabInventoryPlan plan) =>
        $"In Edit > Virtual Network Editor, click Change Settings if needed. Select {settings.Vmnet} or use Add Network. Choose Host-only and clear Use local DHCP service.\n"
        + NetworkFields(plan)
        + (plan.Subnet == null ? "" : "\nUse these values in place of VMware’s defaults. Avoid overlap with other networks or VPNs.");

    public static string HostAdapter(VmwareSettings settings, LabInventoryPlan plan) => plan.Subnet is { } subnet
        ? $"Select Connect a host virtual adapter to this network for host access, or clear it for VM-only access. Click Apply, then OK. If enabled, check VMware Network Adapter {settings.Vmnet} in Windows. Use IPv4 {subnet.HostAddress}, mask {subnet.SubnetMask} and no default gateway."
        : "Wait for a valid lab subnet before assigning the host adapter.";

    /// <summary>The commands for the VMware step: one clone line per template, then the manual steps the script cannot do.</summary>
    public static LabCommandSet? Commands(IReadOnlyDictionary<string, string> answers, LabInventoryPlan plan)
    {
        if (plan.ToBuild.Count == 0)
            return null;
        var settings = Settings(answers, plan);
        var cloned = Cloned(plan);
        var lines = new List<LabCommandLine>
        {
            new("Configure " + settings.Vmnet + " in Virtual Network Editor", "VmwareNetworkSetup", null,
                NetworkSetup(settings, plan) + " " + HostAdapter(settings, plan) + " " + NetworkReview(settings))
        };
        var usbVms = UsbVmNames(answers, plan);

        foreach (var group in LabMedia.Groups(plan).Where(group => !group.IsClient))
        {
            var machines = group.Machines.ToList();
            var jump = group.Id == LabMedia.GroupDesktop;
            var iso = MediaOf(settings, group.Id) == LabMedia.Iso;
            lines.Add(new LabCommandLine(
                (jump ? "Tier 0 PKI jump server (Desktop Experience " + (iso ? "ISO" : "template") + "): " : "Servers" + (iso ? " (installed from the ISO)" : "") + ": ")
                    + string.Join(", ", machines.Select(machine => machine.Name)),
                jump ? "VmwareVmsFor-jump" : "VmwareVmsFor-servers",
                VmLine(settings, machines[0], plan, machines, usbVms)));
        }

        foreach (var holder in HardwareKeyHolders(answers, plan))
        {
            lines.Add(new LabCommandLine(
                holder.Name + " · USB passthrough for its hardware key, with the VM powered off. Replace " + ExampleUsbDevice + " with your device's VID:PID.",
                "VmwareUsbFor-" + holder.Name,
                UsbLine(settings, holder)));
        }

        foreach (var machine in cloned.Where(m => m.NeedsTpm))
        {
            lines.Add(new LabCommandLine(
                machine.Name + " · Encrypt and add a virtual TPM before first boot",
                "VmwareTpmNote-" + machine.Key, null,
                string.Join(Environment.NewLine, TpmSteps(settings, machine).Select(step => step.Title + " · " + step.Detail))
                    + Environment.NewLine + "After verification, power on this VM from Workstation."));
        }

        // The runbook needs the same instructions only once per edition and network arrangement.
        foreach (var group in LabMedia.Groups(plan).Where(g => MediaOf(settings, g.Id) == LabMedia.Iso))
        foreach (var targets in group.Machines.GroupBy(m => m.Offline))
        {
            var machine = targets.First();
            var iso = IsoFor(settings, machine, plan)!;
            var directions = IsoInstall(settings, machine, iso, targets.Count() > 1 ? "each VM in turn" : machine.Name);
            if (machine.IsClient)
                directions = ClientWizard(settings, machine).Concat(directions).ToList();
            lines.Add(new LabCommandLine(
                string.Join(", ", targets.Select(m => m.Name)) + (machine.IsClient
                    ? " · File > New Virtual Machine > Typical. Create an encrypted Windows 11 VM from " + iso
                    : " · Install " + machine.Os + " from " + iso),
                machine.IsClient ? "VmwareClientNote" : "VmwareInstallNote-" + machine.Key, null,
                string.Join(Environment.NewLine, directions.Select(step => step.Title + " · " + step.Detail))));
        }

        var problems = Check(settings, plan);
        var anyIso = LabMedia.Groups(plan).Any(group => !group.IsClient && MediaOf(settings, group.Id) == LabMedia.Iso);
        var note = "Run on the VMware Workstation Pro host in an elevated Windows PowerShell. "
            + (cloned.Any(m => m.SharedDisk && IsoFor(settings, m, plan) == null) ? "Keep the template VM and its snapshot while linked clones depend on them. " : "")
            + (cloned.Any(m => !m.SharedDisk && IsoFor(settings, m, plan) == null) ? "Full clones are independent of the template. Allow extra disk space and time for each copy. " : "")
            + (anyIso ? "A group installed from an ISO gets new empty VMs that boot the ISO; you install Windows in each. " : "")
            + "Configure the network manually in Virtual Network Editor. "
            + "Guest setup uses the fixed MAC assigned to each server. Keep labs with overlapping IP addresses on separate VMnets."
            + " The template, snapshot, VM folder, and VMnet come from the design's advanced Machines settings."
            + (problems.Count > 0 ? " Fix the VMware settings: " + string.Join(" ", problems) : "");
        return new LabCommandSet(note, lines, "New-LabVmwareVms.ps1 -Lab");
    }

    /// <summary>VMs that get a USB 3 controller: offline CAs that receive the USB transfer drive and CAs with a hardware key.</summary>
    public static IReadOnlyList<string> UsbVmNames(IReadOnlyDictionary<string, string> answers, LabInventoryPlan plan)
    {
        var names = new List<string>();
        if (LabTransfer.Method(answers, plan) == LabTransfer.Usb)
            names.AddRange(plan.ToBuild.Where(machine => machine.Offline).Select(machine => machine.Name));
        names.AddRange(HardwareKeyHolders(answers, plan).Select(machine => machine.Name));
        return names.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    // Scope an operator's host review to the inputs used by this group. The VM script still checks every build.
    public static string ReviewKey(VmwareSettings settings, LabInventoryPlan plan, LabMachine machine,
        string scriptHash, string folder, string? usbHash)
    {
        var iso = IsoFor(settings, machine, plan);
        return Hashing.TextSha256(System.Text.Json.JsonSerializer.Serialize(new[]
        {
            settings.Vmnet, plan.Subnet?.Cidr, settings.VmRoot, iso,
            iso is null ? TemplateFor(settings, machine, plan) : null,
            iso is null ? SnapshotFor(settings, machine, plan) : null,
            scriptHash, folder, usbHash
        }));
    }

    /// <summary>Where Workstation Pro installs vmrun by default. The VM script also looks it up in the registry.</summary>
    public const string VmrunLine = "$vmrun = Join-Path ${env:ProgramFiles(x86)} 'VMware\\VMware Workstation\\vmrun.exe'";

    // Show only NAT device entries, never port forwards or unrelated configuration.
    private const string NetworkRead = """
        & $vmrun -T ws listHostNetworks
        $nat = Join-Path $env:ProgramData 'VMware\vmnetnat.conf'
        if (Test-Path -LiteralPath $nat -PathType Leaf) {
            Select-String -LiteralPath $nat -Pattern '^\s*device\s*=' | ForEach-Object { "NAT device: " + $_.Line }
        }
        """;

    public static string NetworkReview(VmwareSettings settings) =>
        $"Check {settings.Vmnet} in Virtual Network Editor. Stop for a NAT device match, bridged networking, DHCP on or a different subnet. "
        + $"If vmrun omits {settings.Vmnet}, confirm it exists there with the planned settings. Only then type CONFIRM {settings.Vmnet} at the Build prompt.";

    public static string HostCheck(VmwareSettings settings, string template, bool includeNetwork = true) =>
        VmrunLine + Environment.NewLine
        + "Test-Path -LiteralPath " + LabHost.Quote(template) + Environment.NewLine
        + "& $vmrun -T ws listSnapshots " + LabHost.Quote(template) + Environment.NewLine
        + SpaceRead(settings.VmRoot) + Environment.NewLine
        + "'Template disks: {0:N0} GB, needed once for each full clone' -f ((Get-ChildItem -LiteralPath (Split-Path -Parent " + LabHost.Quote(template)
        + ") -Filter *.vmdk -ErrorAction SilentlyContinue | Measure-Object -Property Length -Sum).Sum / 1GB)"
        + (includeNetwork ? Environment.NewLine + NetworkRead : "");

    /// <summary>Prints the free space where the VMs go, from the nearest folder that exists.</summary>
    private static string SpaceRead(string vmRoot) =>
        "$at = " + LabHost.Quote(vmRoot) + "; while ($at -and -not (Test-Path -LiteralPath $at)) { $at = Split-Path -Parent $at }; "
        + "if ($at) { Get-Volume -FilePath $at | ForEach-Object { 'Free for the VMs: {0:N0} GB' -f ($_.SizeRemaining / 1GB) } } else { 'The drive for the VMs was not found' }";

    public static string IsoHostCheck(VmwareSettings settings, string iso, bool includeNetwork = true) =>
        VmrunLine + Environment.NewLine
        + "Test-Path -LiteralPath " + LabHost.Quote(iso) + Environment.NewLine
        + SpaceRead(settings.VmRoot)
        + (includeNetwork ? Environment.NewLine + NetworkRead : "");

    /// <summary>
    /// The VM must stay off after the clone when Workstation needs a change first: a USB device to auto-connect for a
    /// hardware key, or encryption and a vTPM.
    /// </summary>
    public static bool StartsLater(IReadOnlyDictionary<string, string> answers, LabInventoryPlan plan, LabMachine machine) =>
        machine.NeedsTpm || HardwareKeyHolders(answers, plan).Any(holder => holder.Key == machine.Key);

    /// <summary>The line that clones one VM, with -Start unless it must stay off for now.</summary>
    public static string CreateLine(IReadOnlyDictionary<string, string> answers, LabInventoryPlan plan, LabMachine machine)
    {
        var settings = Settings(answers, plan);
        var line = VmLine(settings, machine, plan, [machine], UsbVmNames(answers, plan));
        return StartsLater(answers, plan, machine) ? line : line + " -Start";
    }

    /// <summary>The line that has a powered-off VM take its hardware key at power-on.</summary>
    public static string UsbLine(VmwareSettings settings, LabMachine machine) =>
        ".\\Set-LabVmwareUsb.ps1 -Lab -VmxPath " + LabHost.Quote(VmxPath(settings, machine)) + " -AutoConnect " + ExampleUsbDevice + " -SmartCardPassthrough";

    public static string StartLine(VmwareSettings settings, LabMachine machine) =>
        Mac(machine) is { } mac
            ? ".\\New-LabVmwareVms.ps1 -Lab -StartPrepared " + LabHost.Quote(VmxPath(settings, machine))
                + " -Vmnet " + settings.Vmnet + " -ExpectedMac " + mac
            : VmrunLine + "; & $vmrun -T ws start " + LabHost.Quote(VmxPath(settings, machine)) + " gui";

    /// <summary>The New-LabVmwareVms.ps1 line for machines of one group, which share its template or ISO.</summary>
    public static string VmLine(VmwareSettings settings, LabMachine first, LabInventoryPlan plan, IReadOnlyList<LabMachine> machines, IReadOnlyList<string>? usbVms = null) =>
        IsoFor(settings, first, plan) is { } iso
            ? Line(settings, iso, null, null, machines, usbVms, plan.Subnet)
            : Line(settings, null, TemplateFor(settings, first, plan), SnapshotFor(settings, first, plan), machines, usbVms, plan.Subnet);

    /// <summary>The New-LabVmwareVms.ps1 line for machines cloned from one template.</summary>
    public static string VmLine(VmwareSettings settings, string template, IReadOnlyList<LabMachine> machines, IReadOnlyList<string>? usbVms = null) =>
        Line(settings, null, template, settings.TemplateSnapshot, machines, usbVms);

    private static string Line(VmwareSettings settings, string? iso, string? template, string? snapshot, IReadOnlyList<LabMachine> machines, IReadOnlyList<string>? usbVms, LabSubnet? subnet = null)
    {
        var line = ".\\New-LabVmwareVms.ps1 -Lab "
            + (iso is not null
                ? "-IsoPath " + LabHost.Quote(iso)
                : "-TemplateVmx " + LabHost.Quote(template!) + " -TemplateSnapshot " + LabHost.Quote(snapshot!))
            + " -VmRoot " + LabHost.Quote(settings.VmRoot);
        var allOffline = machines.All(machine => machine.Offline);
        if (!allOffline)
        {
            line += " -Vmnet " + settings.Vmnet;
            if (subnet != null)
                line += " -SubnetIP " + subnet.Address(0) + " -SubnetMask " + subnet.SubnetMask;
        }
        line += " -VmName " + string.Join(",", machines.Select(machine => machine.Name));
        var offline = machines.Where(machine => machine.Offline).Select(machine => machine.Name).ToList();
        if (offline.Count > 0 && !allOffline)
            line += " -DisconnectedVmName " + string.Join(",", offline);
        var macs = machines.Select(machine => (machine.Name, Mac: Mac(machine))).Where(item => item.Mac is not null).ToList();
        if (macs.Count > 0 && !allOffline)
            line += " -MacAddress " + string.Join(",", macs.Select(item => item.Name + "=" + item.Mac));
        var vtpm = machines.Where(m => m.NeedsTpm && !m.IsClient).Select(m => m.Name).ToList();
        if (vtpm.Count > 0)
            line += " -VtpmVmName " + string.Join(",", vtpm);
        // Without a name here the script makes an independent full clone.
        var linked = machines.Where(m => m.SharedDisk).Select(m => m.Name).ToList();
        if (iso is null && linked.Count > 0)
            line += " -LinkedVmName " + string.Join(",", linked);
        var usb = machines.Where(machine => usbVms?.Contains(machine.Name, StringComparer.OrdinalIgnoreCase) == true).Select(machine => machine.Name).ToList();
        if (usb.Count > 0)
            line += " -UsbVmName " + string.Join(",", usb);
        return line;
    }

    private static void CheckPath(List<string> problems, string what, string path, string? extension)
    {
        var absolute = (path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '\\')
            || path.StartsWith("\\\\", StringComparison.Ordinal);
        if (!absolute)
            problems.Add(what + " must be a full path, such as " + (extension is null ? DefaultVmRoot : TemplatePath(null)) + ".");
        else if (path.IndexOfAny(['\'', '"', '`', '\r', '\n', '*', '?', '<', '>', '|']) >= 0)
            problems.Add(what + " cannot use quotes, backticks, or wildcard characters.");
        else if (extension is not null && !path.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            problems.Add(what + " must be a " + extension + " file.");
    }
}
