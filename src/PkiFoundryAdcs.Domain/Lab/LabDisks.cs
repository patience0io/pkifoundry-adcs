namespace PkiFoundryAdcs.Domain;

/// <summary>
/// Whether the VMs made from a template each get their own disk or share the template. A VM with its own disk keeps
/// working when the template is moved, changed or deleted. A VM that shares it is a Hyper-V differencing disk or a
/// VMware linked clone: it takes little space, and breaks if the template changes. A lab from before this choice has
/// no answer and shares, as it did then.
/// </summary>
public static class LabDisks
{
    public const string Question = "lab-vm-disks";
    public const string Independent = "independent";
    public const string SpaceSaving = "space-saving";

    /// <summary>What a built machine's record says about its disk.</summary>
    public const string RecordOwn = "own";
    public const string RecordShared = "shared";

    /// <summary>Only the hosts Foundry has VM scripts for offer the choice.</summary>
    public static bool Applies(IReadOnlyDictionary<string, string> answers) =>
        LabEnvironment.Hosting(answers) is LabEnvironment.HostingHyperV or LabEnvironment.HostingVmware;

    public static string Mode(IReadOnlyDictionary<string, string> answers) =>
        answers.TryGetValue(Question, out var value) && value == Independent ? Independent : SpaceSaving;

    /// <summary>
    /// True when a machine made from a template shares it. A CA in a Hardened lab never does, so its keys and state do
    /// not sit on a disk other VMs depend on. Neither does a VMware machine with a vTPM: Workstation encrypts it, and an
    /// encrypted VM cannot be a linked clone of an unencrypted template.
    /// </summary>
    public static bool Shares(IReadOnlyDictionary<string, string> answers, LabMachine machine) =>
        machine.Source == MachineSource.Build && Applies(answers) && Mode(answers) == SpaceSaving && OwnReason(answers, machine) is null;

    /// <summary>The kind of machine this is when it gets its own disk even in space-saving mode, or null when it can share.</summary>
    public static string? OwnReason(IReadOnlyDictionary<string, string> answers, LabMachine machine)
    {
        if (LabEnvironment.Hosting(answers) == LabEnvironment.HostingVmware && machine.IsClient)
            return "clients installed from an ISO";
        if (LabEnvironment.Hosting(answers) == LabEnvironment.HostingVmware && machine.NeedsTpm)
            return "servers with a vTPM";
        return IsCa(machine) && LabDesigner.Architecture(answers) == LabPresets.Hardened ? "CAs in a Hardened lab" : null;
    }

    private static bool IsCa(LabMachine machine) =>
        machine.ReadinessRole is "root-ca" or "policy-ca" or "enterprise-ca" or "standalone-ca";

    /// <summary>True when the machine installs from an ISO, so no template is involved. Hyper-V's choice is in its host settings.</summary>
    public static bool FromIso(IReadOnlyDictionary<string, string> answers, LabInventoryPlan plan, HyperVHost? host, LabMachine machine) =>
        LabEnvironment.Hosting(answers) == LabEnvironment.HostingVmware
            ? LabVmware.IsoFor(LabVmware.Settings(answers, plan), machine, plan) is not null
            : host is not null && LabHost.IsoFor(host, machine, plan) is not null;

    /// <summary>True when at least one machine to build comes from a template, so the choice changes something.</summary>
    public static bool Matters(IReadOnlyDictionary<string, string> answers, LabInventoryPlan plan, HyperVHost? host = null) =>
        Applies(answers) && plan.ToBuild.Any(machine => !FromIso(answers, plan, host, machine));

    /// <summary>
    /// What to record for a machine that was just built, or null when Foundry cannot say: the VM was there already, or
    /// the person built it outside Foundry's scripts.
    /// </summary>
    public static string? RecordFor(LabProject project, LabMachine machine)
    {
        var answers = DesignAnswers.Latest(project.Answers);
        var plan = LabInventory.Plan(project);
        if (!Applies(answers) || plan.ToBuild.FirstOrDefault(item => item.Key == machine.Key) is not { } planned)
            return null;
        return planned.SharedDisk && !FromIso(answers, plan, project.HyperVHost, planned) ? RecordShared : RecordOwn;
    }

    /// <summary>
    /// True when a built server may still depend on its template, so the template must not change. A machine with no
    /// record counts: it was built before Foundry kept one, when every VM shared.
    /// </summary>
    public static bool TemplateInUse(LabProject project) =>
        project.MachineBuilds.Any(item => item.Key != LabNames.Client && item.Disk != RecordOwn);
}
