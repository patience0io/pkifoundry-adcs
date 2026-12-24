using System.Text.RegularExpressions;

namespace PkiFoundryAdcs.Domain;

public enum DeviceProbe { Unknown, Present, Absent, Failed }
public enum ServiceProbe { Unknown, Running, Stopped, Absent, Failed }
public enum ProviderProbe { Unknown, Complete, Failed }
public enum LabPlatform { Unknown, HyperV, Vmware, Physical }
public enum PlatformConfidence { Unknown, Hint, Service }
public enum UsbCapability { Unknown, Candidate, Unsupported, Unavailable, Failed }

public sealed record KeyCapabilities
{
    public LabPlatform Platform { get; init; }
    public PlatformConfidence Confidence { get; init; }
    public UsbCapability UsbPassthrough { get; init; }
    public string? MachineInstance { get; init; }
    public string? GuestName { get; init; }
    public ServiceProbe? Vmms { get; init; }
    public bool? HyperVModule { get; init; }
    public bool? VmPresent { get; init; }
    public string? VmId { get; init; }
    public bool? VirtualTpm { get; init; }
    public bool? AutomaticCheckpoints { get; init; }
    public bool? SecureBoot { get; init; }
    public bool? NetworkAttached { get; init; }

    public string HostSummary()
    {
        static string State(bool? value) => value switch { true => "on", false => "off", null => "unknown" };
        return $"{GuestName} · VMMS {Vmms ?? ServiceProbe.Unknown} · Hyper-V module {HyperVModule?.ToString() ?? "unknown"}"
            + (VmPresent == false ? " · VM missing" : $" · VM {VmId ?? "unconfirmed"} · vTPM {State(VirtualTpm)}"
                + $" · Secure Boot {State(SecureBoot)} · automatic checkpoints {State(AutomaticCheckpoints)} · switch attached {State(NetworkAttached)}");
    }
    public DeviceProbe YubicoUsb { get; init; }
    public DeviceProbe CardReader { get; init; }
    public DeviceProbe TpmProbe { get; init; }
    public ProviderProbe ProviderProbe { get; init; }
    public ServiceProbe Connector { get; init; }
    public ServiceProbe CloudHsmClient { get; init; }
    public ServiceProbe UtimacoClient { get; init; }
}

// Host and target observations have independent lifetimes. An assignment states intent only.
public sealed record KeyReadinessSnapshot(string ModuleVersion, string ProjectId, CaConfiguration? Configuration,
    string? Workloads, IReadOnlyList<KeyProviderFact>? Providers, KeyCapabilities? Capabilities);

public sealed record CapabilityResult(bool? ProviderRegistered, bool? TpmSupportsKey,
    KeyCapabilities? Guest, KeyCapabilities? Host, IReadOnlyList<string> Issues)
{
    public TpmFacts? Tpm { get; init; }
    public DateTimeOffset? ObservedAt { get; init; }
    public string? GuestHash { get; init; }
    public string? HostHash { get; init; }
    public IReadOnlyList<string> HostFindings { get; init; } = [];
    public IReadOnlyList<string> HostBlockers { get; init; } = [];
    public bool RequiresReview => Issues.Count != 0;
}

public static class KeyReadiness
{
    public const string HostRole = "lab-host";
    public const string HostModule = "lab-host-readiness";

    public static string? Validate(string version, string? role, IReadOnlyList<KeyProviderFact>? providers, KeyCapabilities? facts)
    {
        if (providers != null && providers.Any(p => p is null || string.IsNullOrWhiteSpace(p.Name)
            || p.Name.Length > 256 || p.Name.Any(char.IsControl) || p.Api is not ("csp" or "ksp")
            || p.Version != null && (version != "6" || !Regex.IsMatch(p.Version, @"\A[0-9]{1,10}(\.[0-9]{1,10}){0,3}\z"))))
            return "Invalid provider name, API or version.";
        if (facts == null)
            return role == HostRole ? "A host check needs a guest assignment." : null;
        if (version != "6" || !Enum.IsDefined(facts.Platform) || !Enum.IsDefined(facts.Confidence)
            || !Enum.IsDefined(facts.UsbPassthrough) || !Enum.IsDefined(facts.YubicoUsb)
            || !Enum.IsDefined(facts.CardReader) || !Enum.IsDefined(facts.TpmProbe)
            || !Enum.IsDefined(facts.ProviderProbe) || !Enum.IsDefined(facts.Connector)
            || !Enum.IsDefined(facts.CloudHsmClient) || !Enum.IsDefined(facts.UtimacoClient))
            return "Unsupported readiness capabilities.";
        if (facts.MachineInstance != null && (!Guid.TryParseExact(facts.MachineInstance, "D", out var uuid)
            || uuid == Guid.Empty || uuid == Guid.AllBitsSet))
            return "Invalid machine instance identifier.";
        var vmDetails = facts.VmId != null || facts.VirtualTpm != null || facts.SecureBoot != null
            || facts.AutomaticCheckpoints != null || facts.NetworkAttached != null;
        if (role == HostRole)
        {
            if (facts.Vmms is { } state && !Enum.IsDefined(state)
                || (vmDetails || facts.VmPresent != null) && (facts.HyperVModule != true || facts.Vmms != ServiceProbe.Running)
                || vmDetails && facts.VmPresent != true
                || facts.VmPresent == true && (!Guid.TryParseExact(facts.VmId, "D", out var id) || id == Guid.Empty || id == Guid.AllBitsSet))
                return "Inconsistent Hyper-V host and VM facts.";
            if (facts.GuestName is null || !Regex.IsMatch(facts.GuestName, @"\A[A-Za-z0-9][A-Za-z0-9-]{0,62}\z"))
                return "Specify the intended guest name for this host check.";
        }
        else if (vmDetails || facts.Vmms != null || facts.HyperVModule != null || facts.VmPresent != null
            || facts.GuestName != null || facts.Confidence == PlatformConfidence.Service || facts.UsbPassthrough != UsbCapability.Unknown)
            return "Host-only capabilities cannot be supplied by a guest.";
        return null;
    }

    private static bool Same(string? left, string? right) =>
        string.Equals(left?.Trim(), right?.Trim(), StringComparison.OrdinalIgnoreCase);

    public static KeyReadinessSnapshot Capture(LabProject project, ServerReadinessDocument document)
    {
        var server = document.Server;
        var guest = server?.Capabilities?.GuestName;
        CaConfiguration? config = null;
        if (project.Hardened != null && CaPreflight.Applies(project) && server != null)
        {
            var plan = LabInventory.Plan(project);
            var matches = plan.Machines.Where(m => Same(m.Name, guest ?? server.ComputerName)
                && (guest != null || m.ReadinessRole == document.IntendedRole)).ToArray();
            if (matches.Length == 1)
            {
                foreach (var hierarchy in LabHierarchies.All(project))
                {
                    var key = matches[0].Key;
                    if (key != hierarchy.RootKey && key != hierarchy.IssuingKey)
                        continue;
                    var target = new CaTarget(hierarchy.Family, key == hierarchy.RootKey ? CaTier.Root : CaTier.Issuing);
                    if (HardenedLab.ModuleFor(project, target) is { } module)
                        config = HardenedLab.Configuration(project, module);
                }
            }
        }
        return new(document.ModuleVersion, project.Id, config, ScopeKey(project),
            server?.KeyProviders, server?.Capabilities);
    }

    private static string? ScopeKey(LabProject project)
    {
        var workloads = DesignAnswers.Value(project, LabAdvisor.Question);
        return project.Hardened?.Design.Scope is { } scope
            ? System.Text.Json.JsonSerializer.Serialize(new { workloads, scope }) : workloads;
    }

    public static bool Matches(LabProject project, Observation row, CaConfiguration current)
    {
        var snapshot = row.KeyReadiness;
        return snapshot != null && snapshot.ProjectId == project.Id && snapshot.Configuration == current
            && snapshot.Workloads == ScopeKey(project)
            && (snapshot.Capabilities?.MachineInstance is not { } actual
                || current.Identity.MachineInstance is not { } expected || Same(actual, expected));
    }

    // Callers supply the review date and maximum age. Never silently map a stray file by role.
    public static CapabilityResult Evaluate(LabProject project, string module, DateTimeOffset now, TimeSpan maxAge,
        string? hostName = null) =>
        ForInstallation(project, module, now, maxAge, hostName, HardenedLab.Configuration(project, module));

    internal static CapabilityResult ForInstallation(LabProject project, string module, DateTimeOffset now,
        TimeSpan maxAge, string? hostName, CaConfiguration? config)
    {
        if (maxAge <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(maxAge));
        var issues = new List<string>();
        var plan = LabInventory.Plan(project);
        if (config == null || LabCa.Machine(plan, module) is not { } machine)
            return new(null, null, null, null, ["Select a configured CA."]);
        var name = machine.Name;
        Observation? Read(bool host)
        {
            var rows = project.Observations.Where(row => row.ModuleId == (host ? HostModule : ObservationStore.ReadinessModule)
                && Same(row.Host, host ? hostName : name) && row.Role == (host ? HostRole : machine.ReadinessRole)
                && (!host || Same(row.KeyReadiness?.Capabilities?.GuestName, name))).ToList();
            var active = rows.Where(ObservationStore.IsCurrent).ToList();
            var label = host ? hostName : name;
            if (active.Count != 1)
            {
                issues.Add(label + (active.Count == 0 ? " needs an exact readiness match." : " has conflicting readiness files."));
                return null;
            }
            var row = active[0];
            if (row.Synthetic || row.Status is not ("ok" or "partial") || !Matches(project, row, config)
                || row.ObservedAt > now || now - row.ObservedAt >= maxAge)
            {
                issues.Add(label + " needs current, non-synthetic evidence for this configuration.");
                return null;
            }
            var instance = row.KeyReadiness?.Capabilities?.MachineInstance;
            if (!host && (config.Identity.MachineInstance != null && instance == null
                || config.Identity.MachineInstance == null && rows.Any(old => old.KeyReadiness?.Capabilities?.MachineInstance is { } prior && !Same(prior, instance))))
            {
                issues.Add(name + " needs confirmation of its machine instance.");
                return null;
            }
            return row;
        }

        var guest = Read(false);
        var blockers = new List<string>();
        if (hostName == null && config.Identity.Provider?.Device == KeyDevice.VirtualTpm)
        {
            var hosts = project.Observations.Where(r => r.ModuleId == HostModule && ObservationStore.IsCurrent(r)
                && !r.Synthetic && r.KeyReadiness?.Capabilities is { Vmms: not null } caps && Same(caps.GuestName, name)
                && Matches(project, r, config) && r.ObservedAt <= now && now - r.ObservedAt < maxAge)
                .Select(r => r.Host).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (hosts.Count == 1) hostName = hosts[0];
            if (hosts.Count > 1) blockers.Add("Multiple hosts reported this guest. Assign its host.");
        }
        var hostRow = hostName == null ? null : Read(true);
        var host = hostRow?.KeyReadiness?.Capabilities;
        var findings = new List<string>();
        if (host?.AutomaticCheckpoints == true) findings.Add("Turn off automatic checkpoints for the CA VM.");
        if (host?.SecureBoot == false) findings.Add("Review Secure Boot on the CA VM.");
        if (host?.NetworkAttached == true && machine.Offline) blockers.Add("Disconnect the offline CA from its virtual switch.");
        if (config.Identity.Provider?.Device == KeyDevice.VirtualTpm)
        {
            if (host?.VmPresent == false) blockers.Add("Check the VM name and assigned host.");
            if (host?.VirtualTpm == false) blockers.Add("Enable the virtual TPM and repeat host readiness.");
            if (config.Identity.Provider.Setup?.Host != null && host != null &&
                (host.VirtualTpm == null || machine.Offline && host.NetworkAttached == null))
                blockers.Add("Confirm the assigned VM’s vTPM and any required offline isolation on the Hyper-V host.");
        }
        findings.AddRange(blockers);
        issues.AddRange(findings);
        var facts = guest?.KeyReadiness?.Capabilities;
        bool? registered = null;
        bool? supports = null;
        if (config.Identity.Provider == null)
            issues.Add("Choose a provider before checking registration.");
        if (guest != null && config.Identity.Provider is { } provider)
        {
            var registrations = guest.KeyReadiness?.Providers;
            if (registrations != null)
            {
                var matching = registrations.Where(p => p.Api == provider.Api && Same(p.Name, provider.Name)).ToArray();
                if (matching.Select(p => p.Version).Distinct().Count() > 1)
                    issues.Add("Conflicting provider versions. Repeat readiness.");
                else if (matching.Length > 0)
                    registered = true;
                else if (facts?.ProviderProbe == ProviderProbe.Complete)
                    registered = false;
            }
            if (registered != true)
                issues.Add(registered == false ? "Install the selected provider." : "Confirm provider registration.");
            if (Same(provider.Name, LabKeyStorage.TpmName) || provider.Device is KeyDevice.VirtualTpm or KeyDevice.PhysicalTpm)
            {
                supports = LabKeyStorage.TpmSupport(config.Identity.Algorithm, guest.Tpm);
                if (facts?.TpmProbe == DeviceProbe.Absent)
                {
                    issues.Add("The selected TPM is absent or disabled.");
                    if (supports == true)
                        supports = null;
                }
                if (supports != true)
                    issues.Add(supports == false ? LabKeyStorage.TpmMismatch(name, config.Identity.Algorithm, guest.Tpm)
                        : "TPM compatibility is pending.");
            }
        }
        // An incomplete recollection cannot clear an earlier confirmed conflict. Never
        // promote old positive evidence to a fresh pass, or carry a check to a new VM.
        if (config.Identity.Provider is { } selected && Same(selected.Name, LabKeyStorage.TpmName)
            && supports == null)
        {
            var prior = project.Observations
                .Where(o => o.ModuleId == ObservationStore.ReadinessModule && Same(o.Host, name)
                    && o.Role == machine.ReadinessRole && !o.Synthetic && o.ObservedAt <= now
                    && o.Status is "ok" or "partial" && Matches(project, o, config)
                    && (facts?.MachineInstance == null || Same(facts.MachineInstance, o.KeyReadiness?.Capabilities?.MachineInstance)))
                .OrderByDescending(o => o.ObservedAt)
                .FirstOrDefault(o => LabKeyStorage.TpmSupport(config.Identity.Algorithm, o.Tpm) != null);
            if (prior != null && LabKeyStorage.TpmSupport(config.Identity.Algorithm, prior.Tpm) == false)
                issues.Add("Unresolved earlier TPM mismatch for " + config.Identity.Algorithm + ". Repeat the target check.");
        }
        return new(registered, supports, facts, host, issues)
        {
            Tpm = guest?.Tpm, ObservedAt = guest?.ObservedAt, GuestHash = guest?.Sha256, HostHash = hostRow?.Sha256,
            HostFindings = findings, HostBlockers = blockers
        };
    }
}
