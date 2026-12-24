namespace PkiFoundryAdcs.Domain;

/// <summary>One group of lab machines that share install media: the same template, or the same ISO.</summary>
/// <param name="Id">servers, desktop, or client.</param>
/// <param name="TemplateName">The template's usual name, such as WS2025-Core or Win11.</param>
public sealed record MachineGroup(string Id, string Title, string Hint, string TemplateName, IReadOnlyList<LabMachine> Machines)
{
    public bool IsClient => Id == LabMedia.GroupClient;
}

/// <summary>
/// Where each group of lab VMs comes from: a sysprepped template (the default, quick to repeat) or an ISO that the
/// person installs from in each VM. The groups are the Server Core or Desktop Experience servers, a Desktop
/// Experience jump server among Server Core servers, and the Windows 11 client. Only groups the inventory has appear.
/// </summary>
public static class LabMedia
{
    public const string Template = "template";
    public const string Iso = "iso";

    public const string GroupServers = "servers";
    public const string GroupDesktop = "desktop";
    public const string GroupClient = "client";

    public const string IsoFolder = "D:\\ISO";

    /// <summary>Windows 11 needs a disk of at least 64 GB. The VM scripts default to 60 GB, which suits a server.</summary>
    public const int ClientDiskGb = 64;

    public const string TemplatesPreferred =
        "Templates are recommended. A sysprepped, patched template makes every VM the same in minutes, and a rebuilt lab comes out identical. "
        + "With an ISO you install Windows and its updates in each VM yourself.";

    /// <summary>The groups the inventory needs, in order: servers, the jump server's Desktop Experience group, the client.</summary>
    public static IReadOnlyList<MachineGroup> Groups(LabInventoryPlan plan)
    {
        var separateJump = LabHost.NeedsSeparateJumpTemplate(plan);
        var servers = plan.ToBuild.Where(machine => !machine.IsClient && (!separateJump || machine.Key != LabNames.JumpServer)).ToList();
        var jump = separateJump ? plan.ToBuild.Where(machine => machine.Key == LabNames.JumpServer).ToList() : [];
        var clients = plan.ToBuild.Where(machine => machine.IsClient).ToList();

        var groups = new List<MachineGroup>();
        if (servers.Count > 0)
        {
            var name = LabCommands.TemplateName(servers[0].Os);
            var core = name.EndsWith("-Core", StringComparison.Ordinal);
            groups.Add(new MachineGroup(
                GroupServers,
                core ? "Server Core servers" : "Desktop Experience servers",
                servers.Count + " server" + (servers.Count == 1 ? "" : "s") + ": " + string.Join(", ", servers.Select(machine => machine.Name)),
                name,
                servers));
        }

        if (jump.Count > 0)
        {
            groups.Add(new MachineGroup(
                GroupDesktop,
                "Desktop Experience jump server",
                string.Join(", ", jump.Select(machine => machine.Name)) + ": the consoles (certsrv.msc, certtmpl.msc, pkiview.msc) need the desktop",
                LabCommands.TemplateName(jump[0].Os),
                jump));
        }

        if (clients.Count > 0)
        {
            groups.Add(new MachineGroup(
                GroupClient,
                "Windows 11 client",
                string.Join(", ", clients.Select(machine => machine.Name)) + ": the test client, with a virtual TPM",
                "Win11",
                clients));
        }

        return groups;
    }

    /// <summary>The group a machine belongs to, or null when it is not built.</summary>
    public static MachineGroup? GroupOf(LabInventoryPlan plan, LabMachine machine) =>
        Groups(plan).FirstOrDefault(group => group.Machines.Any(item => item.Key == machine.Key));

    /// <summary>An example ISO path for a group, such as D:\ISO\WindowsServer2025.iso.</summary>
    public static string DefaultIso(MachineGroup group) =>
        IsoFolder + "\\" + (group.IsClient
            ? "Windows11.iso"
            : group.TemplateName.StartsWith("WS2022", StringComparison.Ordinal) ? "WindowsServer2022.iso" : "WindowsServer2025.iso");

    public static string Normalize(string? media) =>
        string.Equals(media?.Trim(), Iso, StringComparison.OrdinalIgnoreCase) ? Iso : Template;

    /// <summary>Check the guests that issue, respond or exercise ML-DSA. Shared media is prepared once.</summary>
    public static bool CheckMlDsaGuest(LabProject project, LabInventoryPlan plan, LabMachine machine)
    {
        if (machine.IsClient || !LabTransfer.NeedsMlDsaUpdate(project)) return false;
        var pqc = LabHierarchies.All(project).FirstOrDefault(h => h.IsMlDsa);
        return pqc != null && (machine.Key == pqc.RootKey || machine.Key == pqc.IssuingKey
            || machine.Key == LabNames.OcspPqc || machine.Key == LabNames.Ocsp && pqc.IsPrimary
            || machine.Key == LabNames.Member && !plan.ToBuild.Any(m => m.IsClient));
    }

    /// <summary>
    /// A warning for a design that installs some VMs from an ISO and builds ML-DSA: each such VM needs the ML-DSA update
    /// installed by hand, where a patched template carries it to every clone. Null when it does not apply.
    /// </summary>
    public static string? MlDsaWarning(IReadOnlyDictionary<string, string> answers, IEnumerable<MachineGroup> isoGroups)
    {
        var groups = isoGroups.Where(group => group.Id == GroupServers).ToList();
        if (groups.Count == 0 || !LabHierarchies.AnyMlDsa(answers))
            return null;
        return "This design builds ML-DSA, which needs the 2026-05 cumulative update (" + LabTransfer.MlDsaUpdate + ") or later on Windows Server 2025. "
            + "With an ISO, install it in each of " + string.Join(", ", groups.SelectMany(group => group.Machines).Select(machine => machine.Name))
            + " before its CA or check step. A patched template carries it to every VM.";
    }

    /// <summary>Adds what is wrong with an ISO path, checked for form only. Foundry may not run on the host.</summary>
    public static void CheckIso(List<string> problems, string what, string? path)
    {
        var trimmed = path?.Trim() ?? "";
        if (trimmed.Length == 0)
        {
            problems.Add(what + " needs an ISO path.");
            return;
        }

        var absolute = (trimmed.Length >= 3 && char.IsAsciiLetter(trimmed[0]) && trimmed[1] == ':' && trimmed[2] == '\\')
            || trimmed.StartsWith("\\\\", StringComparison.Ordinal);
        if (!absolute)
            problems.Add(what + " must be a full path, such as " + IsoFolder + "\\WindowsServer2025.iso.");
        else if (trimmed.IndexOfAny(['\'', '"', '`', '\r', '\n', '*', '?', '<', '>', '|']) >= 0)
            problems.Add(what + " cannot use quotes, backticks or wildcard characters.");
        else if (!trimmed.EndsWith(".iso", StringComparison.OrdinalIgnoreCase))
            problems.Add(what + " must be a .iso file.");
    }
}
