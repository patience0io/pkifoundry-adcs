using System.Globalization;

namespace PkiFoundryAdcs.Domain;

/// <summary>Where and how the person's Hyper-V host builds the lab VMs. Foundry writes commands from it and runs none of them.</summary>
public sealed class HyperVHost
{
    public const string CreateSwitch = "create";
    public const string ExistingSwitch = "existing";

    /// <summary>create: the scripts create the internal switch P0-LabNet. existing: the VMs join a switch the host already has.</summary>
    public string SwitchMode { get; set; } = CreateSwitch;

    /// <summary>The existing switch's name. Unused when SwitchMode is create.</summary>
    public string? SwitchName { get; set; }

    /// <summary>The sysprepped server template, such as D:\Hyper-V\Templates\WS2025-Desktop.vhdx.</summary>
    public string ServerTemplate { get; set; } = "";

    /// <summary>The sysprepped Desktop Experience server template for the Tier 0 jump server when other servers use Server Core.</summary>
    public string? JumpTemplate { get; set; }

    /// <summary>The sysprepped Windows 11 template, when the design has a test client.</summary>
    public string? ClientTemplate { get; set; }

    /// <summary>The folder each VM gets its own folder under, such as D:\Hyper-V\Lab.</summary>
    public string VmRoot { get; set; } = "";

    public int MemoryGb { get; set; } = 4;

    public int Processors { get; set; } = 2;

    /// <summary>The external switch for the second adapter, when the design gives servers one on an external switch.</summary>
    public string? UplinkSwitchName { get; set; }

    /// <summary>Whether Hyper-V VMs get a dedicated D:\ data VHDX. Null follows the design's lab-data-disk setting.</summary>
    public bool? IncludeDataDisk { get; set; }

    /// <summary>Size in GB of the optional D:\ dynamic data VHDX per VM (10 to 500, default 20).</summary>
    public int? DataDiskGb { get; set; }
}

/// <summary>
/// The one-time host setup the person went through in a VM guide: the VM script saved in the lab working directory on the host,
/// by its SHA-256, and the template VHDX paths made read-only. Later guides fold those lines away; only the host check
/// runs every time. A changed script or a new template shows its line again.
/// </summary>
public sealed class HostPreparation
{
    public string? ScriptSha256 { get; set; }

    public List<string> ReadOnlyTemplates { get; set; } = [];

    /// <summary>The template VHDX paths a finished VM guide patched with the ML-DSA update, before any VM was built on them.</summary>
    public List<string> PatchedTemplates { get; set; } = [];

    /// <summary>True once a finished root CA or readiness guide created the transfer disk.</summary>
    public bool TransferDiskCreated { get; set; }

    public DateTimeOffset At { get; set; }
}

/// <summary>A lab machine the person marked as built, by machine key. Its name no longer changes.</summary>
public sealed class MachineBuild
{
    public required string Key { get; set; }

    public required string Name { get; set; }

    public required DateTimeOffset BuiltAt { get; set; }
}

public static class LabHost
{
    public const int MinMemoryGb = 1;
    public const int MaxMemoryGb = 64;
    public const int MaxProcessors = 16;

    /// <summary>True when the design mixes Server Core infrastructure servers with a Desktop Experience Tier 0 jump server.</summary>
    public static bool NeedsSeparateJumpTemplate(LabInventoryPlan plan) =>
        plan.ToBuild.Any(machine => machine.Key == LabNames.JumpServer)
        && plan.ToBuild.Any(machine => !machine.IsClient && machine.Key != LabNames.JumpServer && machine.Os.EndsWith(" Core", StringComparison.Ordinal));

    /// <summary>The template VHDX path used for one machine.</summary>
    public static string TemplateFor(HyperVHost host, LabMachine machine, LabInventoryPlan? plan = null)
    {
        if (machine.IsClient)
            return host.ClientTemplate ?? "D:\\Hyper-V\\Templates\\Win11.vhdx";
        if (machine.Key == LabNames.JumpServer && (!string.IsNullOrWhiteSpace(host.JumpTemplate) || (plan is not null && NeedsSeparateJumpTemplate(plan))))
            return !string.IsNullOrWhiteSpace(host.JumpTemplate)
                ? host.JumpTemplate
                : "D:\\Hyper-V\\Templates\\" + LabCommands.TemplateName(machine.Os) + ".vhdx";
        return host.ServerTemplate;
    }

    /// <summary>Settings to start from: the paths the examples use.</summary>
    public static HyperVHost Suggested(LabInventoryPlan plan)
    {
        var primaryServer = plan.ToBuild.FirstOrDefault(machine => !machine.IsClient && machine.Key != LabNames.JumpServer)
            ?? plan.ToBuild.FirstOrDefault(machine => !machine.IsClient);
        var jump = plan.ToBuild.FirstOrDefault(machine => machine.Key == LabNames.JumpServer);
        return new()
        {
            ServerTemplate = "D:\\Hyper-V\\Templates\\" + LabCommands.TemplateName(primaryServer?.Os) + ".vhdx",
            JumpTemplate = jump is not null && NeedsSeparateJumpTemplate(plan)
                ? "D:\\Hyper-V\\Templates\\" + LabCommands.TemplateName(jump.Os) + ".vhdx"
                : null,
            ClientTemplate = plan.ToBuild.Any(machine => machine.IsClient) ? "D:\\Hyper-V\\Templates\\Win11.vhdx" : null,
            VmRoot = "D:\\Hyper-V\\Lab",
            UplinkSwitchName = plan.UplinkSwitch == LabNetwork.ExternalSwitchPlaceholder ? null : plan.UplinkSwitch
        };
    }

    /// <summary>The switch the VMs' Lab adapter joins.</summary>
    public static string Switch(HyperVHost host) =>
        host.SwitchMode == HyperVHost.ExistingSwitch && !string.IsNullOrWhiteSpace(host.SwitchName) ? host.SwitchName.Trim() : LabNetwork.SwitchName;

    /// <summary>The switch the second adapter joins, or null when the design has none.</summary>
    public static string? Uplink(LabInventoryPlan plan, HyperVHost host) => plan.UplinkSwitch switch
    {
        null => null,
        LabNetwork.ExternalSwitchPlaceholder => string.IsNullOrWhiteSpace(host.UplinkSwitchName) ? LabNetwork.ExternalSwitchPlaceholder : host.UplinkSwitchName.Trim(),
        var named => named
    };

    /// <summary>What is wrong with the settings, or nothing. Paths are checked for form only; Foundry may not run on the host.</summary>
    public static IReadOnlyList<string> Check(HyperVHost host, LabInventoryPlan plan)
    {
        var problems = new List<string>();
        if (host.SwitchMode is not (HyperVHost.CreateSwitch or HyperVHost.ExistingSwitch))
            problems.Add("Choose how the VMs connect: create the internal switch, or use an existing one.");
        if (host.SwitchMode == HyperVHost.ExistingSwitch)
            CheckName(problems, "The existing switch", host.SwitchName);
        CheckPath(problems, "The server template", host.ServerTemplate, vhdx: true);
        if (NeedsSeparateJumpTemplate(plan) && host.JumpTemplate is not null)
            CheckPath(problems, "The jump server Desktop template", host.JumpTemplate, vhdx: true);
        if (plan.ToBuild.Any(machine => machine.IsClient))
            CheckPath(problems, "The Windows 11 template", host.ClientTemplate, vhdx: true);
        CheckPath(problems, "The VM folder", host.VmRoot, vhdx: false);
        if (host.MemoryGb is < MinMemoryGb or > MaxMemoryGb)
            problems.Add("Memory must be " + MinMemoryGb + " to " + MaxMemoryGb + " GB.");
        if (host.Processors is < 1 or > MaxProcessors)
            problems.Add("Processors must be 1 to " + MaxProcessors + ".");
        if (host.IncludeDataDisk == true && host.DataDiskGb is { } diskGb && diskGb is < LabWorkspace.MinDataDiskGb or > LabWorkspace.MaxDataDiskGb)
            problems.Add("Data disk size must be " + LabWorkspace.MinDataDiskGb + " to " + LabWorkspace.MaxDataDiskGb + " GB.");
        if (plan.UplinkSwitch == LabNetwork.ExternalSwitchPlaceholder)
            CheckName(problems, "The external switch for the second adapter", host.UplinkSwitchName);
        return problems;
    }

    private static void CheckName(List<string> problems, string what, string? name)
    {
        var trimmed = name?.Trim() ?? "";
        if (trimmed.Length == 0)
            problems.Add(what + " needs a name.");
        else if (trimmed.Length > 100 || trimmed.IndexOfAny(['\'', '"', '`', '\r', '\n']) >= 0)
            problems.Add(what + " name cannot use quotes or backticks, and is at most 100 characters.");
    }

    private static void CheckPath(List<string> problems, string what, string? path, bool vhdx)
    {
        var trimmed = path?.Trim() ?? "";
        if (trimmed.Length == 0)
        {
            problems.Add(what + " needs a path.");
            return;
        }

        var absolute = (trimmed.Length >= 3 && char.IsAsciiLetter(trimmed[0]) && trimmed[1] == ':' && trimmed[2] == '\\')
            || trimmed.StartsWith("\\\\", StringComparison.Ordinal);
        if (!absolute)
            problems.Add(what + " must be a full path, such as D:\\Hyper-V\\" + (vhdx ? "Templates\\Server.vhdx" : "Lab") + ".");
        else if (trimmed.IndexOfAny(['\'', '"', '`', '\r', '\n', '*', '?', '<', '>', '|']) >= 0)
            problems.Add(what + " cannot use quotes, backticks or wildcard characters.");
        else if (vhdx && !trimmed.EndsWith(".vhdx", StringComparison.OrdinalIgnoreCase))
            problems.Add(what + " must be a .vhdx file.");
    }

    /// <summary>Trims the settings in place, so the commands quote exactly what was checked.</summary>
    public static void Normalize(HyperVHost host)
    {
        host.SwitchName = host.SwitchMode == HyperVHost.ExistingSwitch ? host.SwitchName?.Trim() : null;
        host.ServerTemplate = host.ServerTemplate.Trim();
        host.JumpTemplate = string.IsNullOrWhiteSpace(host.JumpTemplate) ? null : host.JumpTemplate.Trim();
        host.ClientTemplate = string.IsNullOrWhiteSpace(host.ClientTemplate) ? null : host.ClientTemplate.Trim();
        host.VmRoot = host.VmRoot.Trim().TrimEnd('\\');
        host.UplinkSwitchName = string.IsNullOrWhiteSpace(host.UplinkSwitchName) ? null : host.UplinkSwitchName.Trim();
    }

    public static bool IsBuilt(LabProject project, string key) =>
        project.MachineBuilds.Any(item => item.Key == key);

    public static MachineBuild? Built(LabProject project, string key) =>
        project.MachineBuilds.LastOrDefault(item => item.Key == key);

    public static void MarkBuilt(LabProject project, LabMachine machine, DateTimeOffset now)
    {
        project.MachineBuilds.RemoveAll(item => item.Key == machine.Key);
        project.MachineBuilds.Add(new MachineBuild { Key = machine.Key, Name = machine.Name, BuiltAt = now });
    }

    /// <summary>
    /// Records the host setup a finished VM guide went through: this script on the host, this template read-only and,
    /// when the guide showed the ML-DSA update lines, patched.
    /// </summary>
    public static void MarkPrepared(LabProject project, string scriptSha256, string? template, DateTimeOffset now, bool patched = false)
    {
        var prepared = project.HostPrepared ??= new HostPreparation();
        prepared.ScriptSha256 = scriptSha256;
        if (!string.IsNullOrWhiteSpace(template) && !TemplateReadOnly(project, template))
            prepared.ReadOnlyTemplates.Add(template.Trim());
        if (patched && !string.IsNullOrWhiteSpace(template) && !TemplatePatched(project, template))
            prepared.PatchedTemplates.Add(template.Trim());
        prepared.At = now;
    }

    /// <summary>True when an earlier VM guide patched this template with the ML-DSA update.</summary>
    public static bool TemplatePatched(LabProject project, string? template) =>
        !string.IsNullOrWhiteSpace(template)
        && project.HostPrepared?.PatchedTemplates.Any(item => string.Equals(item, template.Trim(), StringComparison.OrdinalIgnoreCase)) == true;

    /// <summary>Records that a finished guide created the transfer disk, so later guides fold that line.</summary>
    public static void MarkTransferDisk(LabProject project, DateTimeOffset now)
    {
        var prepared = project.HostPrepared ??= new HostPreparation { At = now };
        prepared.TransferDiskCreated = true;
    }

    /// <summary>
    /// For a project that built VMs before Foundry kept the host setup: their templates count as read-only. The script
    /// version is unknown, so it is asked for once more. True when anything changed.
    /// </summary>
    public static bool InferPrepared(LabProject project, DateTimeOffset now)
    {
        if (project.HostPrepared is not null || project.MachineBuilds.Count == 0 || project.HyperVHost is not { } host)
            return false;
        var prepared = new HostPreparation { At = now };
        if (project.MachineBuilds.Any(item => item.Key != LabNames.Client) && !string.IsNullOrWhiteSpace(host.ServerTemplate))
            prepared.ReadOnlyTemplates.Add(host.ServerTemplate.Trim());
        if (project.MachineBuilds.Any(item => item.Key == LabNames.Client) && !string.IsNullOrWhiteSpace(host.ClientTemplate))
            prepared.ReadOnlyTemplates.Add(host.ClientTemplate.Trim());
        project.HostPrepared = prepared;
        return true;
    }

    /// <summary>True when an earlier VM guide saved this exact script on the host.</summary>
    public static bool ScriptSaved(LabProject project, string scriptSha256) =>
        string.Equals(project.HostPrepared?.ScriptSha256, scriptSha256, StringComparison.OrdinalIgnoreCase);

    /// <summary>True when an earlier VM guide made this template read-only.</summary>
    public static bool TemplateReadOnly(LabProject project, string? template) =>
        !string.IsNullOrWhiteSpace(template)
        && project.HostPrepared?.ReadOnlyTemplates.Any(item => string.Equals(item, template.Trim(), StringComparison.OrdinalIgnoreCase)) == true;

    public static void Unmark(LabProject project, string key) =>
        project.MachineBuilds.RemoveAll(item => item.Key == key);

    /// <summary>A PowerShell single-quoted string.</summary>
    public static string Quote(string value) => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";

    public static string Gb(int value) => value.ToString(CultureInfo.InvariantCulture) + "GB";
}

/// <summary>The person confirmed the lab inventory's names and addresses before building. A change to either asks again.</summary>
public sealed class InventoryConfirmation
{
    public required DateTimeOffset At { get; set; }

    /// <summary>The names and addresses as confirmed, such as LAB-DC01@10.10.10.10;LAB-ROOTCA01@offline.</summary>
    public required string Snapshot { get; set; }
}

/// <summary>
/// One thing the person did, or chose not to do, in a guide: a page done, skipped or stopped at, a VM marked built,
/// a file imported. Foundry records what the person told it, not what ran; it runs nothing. The report can use it.
/// </summary>
public sealed class ActivityEntry
{
    public required DateTimeOffset At { get; set; }

    /// <summary>What the guide was for: build, collect, or inventory.</summary>
    public required string Activity { get; set; }

    /// <summary>The machine, such as LAB-DC01, or empty.</summary>
    public string Subject { get; set; } = "";

    /// <summary>The guide page, such as Prepare the host, or empty.</summary>
    public string Step { get; set; } = "";

    /// <summary>done, skipped, stopped, cancelled, built, imported, already-built, confirmed, or not-built.</summary>
    public required string Outcome { get; set; }

    public string? Detail { get; set; }
}

public static class LabActivity
{
    public const string Build = "build";
    public const string Collect = "collect";
    public const string Forest = "forest";
    public const string Guide = "guide";
    public const string Inventory = "inventory";
    public const string Join = "join";

    /// <summary>A guide that installs a root: one tier's Enterprise Root CA, or a separate root.</summary>
    public const string Install = "install";

    /// <summary>The enterprise subordinate CA's guide: request, issue on the root, install.</summary>
    public const string Subordinate = "subordinate";

    public static void Add(LabProject project, DateTimeOffset at, string activity, string subject, string step, string outcome, string? detail = null) =>
        project.Activity.Add(new ActivityEntry { At = at, Activity = activity, Subject = subject, Step = step, Outcome = outcome, Detail = detail });

    /// <summary>The latest guide run for a machine: its entries from the last time a guide for it was opened.</summary>
    public static IReadOnlyList<ActivityEntry> LatestRun(LabProject project, string activity, string subject)
    {
        var entries = project.Activity.Where(entry => entry.Activity == activity && entry.Subject == subject).ToList();
        var start = entries.FindLastIndex(entry => entry.Outcome == "opened");
        return start < 0 ? entries : entries.Skip(start + 1).ToList();
    }

    /// <summary>The names and addresses of the machines to build, in a stable form to compare.</summary>
    public static string Snapshot(LabInventoryPlan plan) =>
        string.Join(";", plan.ToBuild.Select(machine => machine.Name + "@" + (machine.Offline ? "offline" : machine.Address ?? "none")));

    /// <summary>Whether the inventory was confirmed as it is now.</summary>
    public static bool Confirmed(LabProject project, LabInventoryPlan plan) =>
        project.InventoryConfirmed is { } confirmed && confirmed.Snapshot == Snapshot(plan);

    public static void Confirm(LabProject project, LabInventoryPlan plan, DateTimeOffset at)
    {
        project.InventoryConfirmed = new InventoryConfirmation { At = at, Snapshot = Snapshot(plan) };
        Add(project, at, Inventory, "", "Confirm names and addresses", "confirmed", Snapshot(plan));
    }
}
