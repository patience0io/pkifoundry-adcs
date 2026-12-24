namespace PkiFoundryAdcs.Domain;

/// <summary>What the design says about a control.</summary>
public enum ConfiguredState
{
    /// <summary>The design's answers meet what the profile asks.</summary>
    Met,

    /// <summary>The design's answers fall short; a different answer would meet it.</summary>
    Gap,

    /// <summary>Something a person does, such as a key ceremony. The design has no answer for it.</summary>
    Procedure,

    /// <summary>The lab scripts cannot do it, such as an HSM. Said plainly rather than implied.</summary>
    NotInLab,

    /// <summary>The design has nothing it applies to, such as a transfer path without an offline CA.</summary>
    NotApplicable
}

/// <summary>What is known about a control on the machines, kept apart from what the design says.</summary>
public enum VerifiedState
{
    /// <summary>An imported read-only file showed it.</summary>
    Observed,

    /// <summary>Only a labeled synthetic sample showed it. Not a real server.</summary>
    Synthetic,

    /// <summary>An imported file, or a mark, shows something else.</summary>
    Contradicted,

    /// <summary>The person marked a guide done that does it. Foundry did not read it.</summary>
    Marked,

    /// <summary>Nothing shows it yet.</summary>
    NotYet,

    /// <summary>No Foundry check reads it. The text says how to look.</summary>
    NotCheckable
}

/// <summary>The answer that would meet a control, offered as a button. Choosing it is the person's.</summary>
public sealed record AssuranceFix(string QuestionId, string Value, string Label);

/// <param name="From">The first profile that asks for the control. Every profile above it asks too.</param>
/// <param name="CitationIds">Guide citations from the content pack that back the recommendation.</param>
public sealed record AssuranceControl(string Id, string Title, string Why, string From, IReadOnlyList<string> CitationIds);

/// <param name="Expected">The chosen profile asks for this control.</param>
/// <param name="Recommendation">Foundry guidance: what the chosen profile asks, or what the control's own profile asks.</param>
public sealed record AssuranceItem(
    AssuranceControl Control,
    bool Expected,
    string Recommendation,
    ConfiguredState Configured,
    string ConfiguredText,
    VerifiedState Verified,
    string VerifiedText,
    AssuranceFix? Fix);

public sealed record AssuranceChecklist(string Profile, IReadOnlyList<AssuranceItem> Items)
{
    /// <summary>The controls the profile asks for that apply to this design.</summary>
    public IReadOnlyList<AssuranceItem> Asked =>
        Items.Where(item => item.Expected && item.Configured != ConfiguredState.NotApplicable).ToList();

    public int InDesign => Asked.Count(item => item.Configured == ConfiguredState.Met);

    public int Gaps => Asked.Count(item => item.Configured == ConfiguredState.Gap);

    public int Observed => Asked.Count(item => item.Verified == VerifiedState.Observed);

    public int Marked => Asked.Count(item => item.Verified == VerifiedState.Marked);

    /// <summary>One line, such as "4 asked · 3 in the design · 1 gap · 1 observed".</summary>
    public string Summary
    {
        get
        {
            var parts = new List<string> { Asked.Count + " asked", InDesign + " in the design" };
            if (Gaps > 0)
                parts.Add(Gaps + (Gaps == 1 ? " gap" : " gaps"));
            parts.Add(Observed + " observed");
            if (Marked > 0)
                parts.Add(Marked + " marked by you");
            return string.Join(" · ", parts);
        }
    }
}

/// <summary>
/// The lab preset is a design answer and the bar the lab is held to (Custom sets no bar). It gates no step.
/// The checklist keeps three things apart for each control: what the profile recommends (Foundry guidance), what
/// the design configures (the person's answers), and what is verified (imported read-only files), with the controls
/// a person only marked done, and the ones no check reads, said as such.
/// </summary>
public static class Assurance
{
    public const string SingleTier = LabPresets.SingleTier;
    public const string Standard = LabPresets.Standard;
    public const string Hardened = LabPresets.Hardened;

    public static readonly IReadOnlyList<string> Profiles = [SingleTier, Standard, Hardened];

    public static int Rank(string profile) => profile switch
    {
        SingleTier => 0,
        Standard => 1,
        Hardened => 2,
        _ => -1
    };

    public static string Title(string profile) => profile switch
    {
        SingleTier => "Single-tier",
        Standard => "Standard",
        Hardened => "Hardened",
        _ => profile
    };

    /// <summary>The next profile up, or null at Hardened.</summary>
    public static string? Next(string profile) => Rank(profile) is var rank and >= 0 and < 2 ? Profiles[rank + 1] : null;

    /// <summary>The bar the chosen preset sets, or null for Custom or no preset.</summary>
    public static string? Profile(IReadOnlyDictionary<string, string> answers) =>
        answers.TryGetValue(LabPresets.Question, out var value) && Rank(value) >= 0 ? value : null;

    public static string? Profile(LabProject project) => Profile(DesignAnswers.Latest(project.Answers));

    public const string OfflineRoot = "offline-root";
    public const string KeyStrength = "key-strength";
    public const string Revocation = "revocation";
    public const string TransferPath = "offline-transfer";
    public const string NoUplink = "no-uplink";
    public const string Tier0 = "tier0-admin";
    public const string CaAudit = "ca-audit";
    public const string ServerCore = "server-core";
    public const string HardwareKeys = "hardware-keys";
    public const string KeyCeremony = "key-ceremony";
    public const string RoleSeparation = "role-separation";

    /// <summary>Every control, in the order the profiles add them.</summary>
    public static readonly IReadOnlyList<AssuranceControl> Controls =
    [
        new(KeyStrength, "CA key strength",
            "The CA key signs everything below it for years. Its size sets how long those signatures stay out of reach; ML-DSA keeps them out of reach of a future quantum computer.",
            SingleTier, ["rsa-ca-key-size"]),
        new(OfflineRoot, "Offline root CA",
            "A root that never joins a network can be reached only at its console, so its key is the hardest to steal. If an issuing CA is lost, the root revokes it and issues another.",
            Standard, ["offline-root-hierarchy"]),
        new(Revocation, "Published revocation",
            "Revocation is how a lost key or a mis-issued certificate stops being trusted. A client that cannot fetch a CRL, or ask an OCSP responder, cannot tell.",
            Standard, ["http-cdp-for-non-domain"]),
        new(TransferPath, "Controlled path to the offline CA",
            "The offline root still needs files: requests in, certificates and CRLs out. A disk you attach and detach opens that path only while a transfer is under way.",
            Hardened, []),
        new(NoUplink, "No internet path from the lab",
            "A lab with no route to the internet cannot leak a key or pull in malware, and it shows what an offline root really needs.",
            Hardened, []),
        new(Tier0, "Separate Tier 0 admin",
            "Whoever controls the domain controls an enterprise CA. A separate Tier 0 account keeps that power away from the account used every day.",
            Hardened, []),
        new(CaAudit, "CA auditing on",
            "With auditing on, each CA writes an event for every request, issuance, revocation and configuration change, so someone can later show who did what.",
            Hardened, []),
        new(ServerCore, "Server Core on the CAs",
            "Server Core leaves out the desktop, the browser and most of the GUI, so a CA has less to patch and less to attack.",
            Hardened, []),
        new(HardwareKeys, "Hardware-protected CA keys",
            "A hardware security module keeps the private key inside tamper-resistant hardware. A copy of the server's disk no longer copies the key.",
            Hardened, []),
        new(KeyCeremony, "Witnessed root key ceremony",
            "A scripted ceremony with witnesses shows that the root key was made once, on the intended machine, and that nobody kept a copy.",
            Hardened, []),
        new(RoleSeparation, "CA role separation",
            "Splitting CA administration from certificate management means no one person can both change the CA and approve what it issues.",
            Hardened, [])
    ];

    public static string Label(ConfiguredState state) => state switch
    {
        ConfiguredState.Met => "In the design",
        ConfiguredState.Gap => "Gap",
        ConfiguredState.Procedure => "Your procedure",
        ConfiguredState.NotInLab => "Not in this lab",
        _ => "Not applicable"
    };

    public static string Label(VerifiedState state) => state switch
    {
        VerifiedState.Observed => "Observed",
        VerifiedState.Synthetic => "Synthetic sample only",
        VerifiedState.Contradicted => "Contradicted",
        VerifiedState.Marked => "Marked by you",
        VerifiedState.NotYet => "Not yet",
        _ => "Not checked by Foundry"
    };

    /// <summary>The controls a profile adds to the one below it.</summary>
    public static IReadOnlyList<AssuranceControl> AddedBy(string profile) =>
        Controls.Where(control => control.From == profile).ToList();

    /// <summary>The checklist for the saved answers, or null without a lab project or a profile.</summary>
    public static AssuranceChecklist? Evaluate(LabProject project) =>
        Evaluate(project, DesignAnswers.Latest(project.Answers));

    /// <summary>The checklist for a set of answers, such as the ones on the design page, against the project's evidence.</summary>
    public static AssuranceChecklist? Evaluate(LabProject project, IReadOnlyDictionary<string, string> answers)
    {
        if (Profile(answers) is not { } profile)
            return null;
        var plan = LabInventory.Plan(answers, project.MachineNames, project.MachineAddresses);
        var items = Controls.Select(control => Item(control, profile, project, answers, plan)).ToList();
        return new AssuranceChecklist(profile, items);
    }

    private static AssuranceItem Item(AssuranceControl control, string profile, LabProject project, IReadOnlyDictionary<string, string> answers, LabInventoryPlan plan)
    {
        var expected = Rank(profile) >= Rank(control.From);
        // A control the profile does not ask for is measured against its own profile, so the comparison still reads.
        var bar = expected ? profile : control.From;
        string? Answer(string id) => answers.TryGetValue(id, out var value) ? value : null;

        switch (control.Id)
        {
            case KeyStrength:
            {
                var (rsa, ecc, pqc) = Minimum(bar);
                var recommendation = bar == Hardened
                    ? "RSA 4096, ECDSA P-384 or P-521, or ML-DSA-87, as CNSA 2.0 asks of new signing keys."
                    : "RSA " + rsa + " or larger, ECDSA P-" + ecc + " or larger, or ML-DSA-" + pqc + " or larger.";
                var paths = LabHierarchies.All(answers).OrderBy(h => h.Family, StringComparer.Ordinal).ToList();
                if (paths.Count == 0 || paths.Any(h => ParseKey(h.KeyAlgorithm) == null))
                    return new(control, expected, recommendation, ConfiguredState.Gap, "No CA key is chosen yet.", VerifiedState.NotYet, "", null);
                int MinimumSize(string family) => family switch { "rsa" => rsa, "ecc" => ecc, _ => pqc };
                var weak = paths.Where(h => ParseKey(h.KeyAlgorithm)!.Value.Size < MinimumSize(h.Family)).ToArray();
                var summary = string.Join(", ", paths.Select(h => h.KeyAlgorithm));
                var preview = HardenedDesigner.Preview(project, answers, project.Hardened?.Design);
                var (verified, verifiedText) = KeyEvidence(preview);
                if (weak.Length == 0)
                    return new(control, expected, recommendation, ConfiguredState.Met, summary, verified, verifiedText, null);
                var family = weak[0].Family;
                var fixValue = family switch { "rsa" => "RSA-" + rsa, "ecc" => "ECDSA-P" + ecc, _ => "ML-DSA-" + pqc };
                return new(control, expected, recommendation, ConfiguredState.Gap,
                    summary + " · Below recommendation: " + string.Join(", ", weak.Select(h => h.KeyAlgorithm)),
                    verified, verifiedText, new AssuranceFix(DesignAnswers.KeySizeQuestion(family), fixValue, "Use " + fixValue));
            }

            case OfflineRoot:
            {
                const string recommendation = "Keep the root offline, in a workgroup, and let an issuing CA do the daily work.";
                var offline = plan.ToBuild.Where(machine => machine.Offline && machine.ReadinessRole is "root-ca" or "policy-ca").ToList();
                if (offline.Count == 0)
                {
                    var noAd = Answer(JourneyPlanner.QuestionForest) == JourneyPlanner.ForestNone;
                    return new(control, expected, recommendation, ConfiguredState.Gap, "One tier: the root CA is online and issues certificates itself.",
                        VerifiedState.NotYet, "", new AssuranceFix(DesignAnswers.QuestionHierarchy, noAd ? "standalone-2" : "ad-2", "Use two tiers"));
                }

                var (verified, verifiedText) = OfflineEvidence(project, offline, plan.Machines);
                return new(control, expected, recommendation, ConfiguredState.Met,
                    string.Join(", ", offline.Select(machine => machine.Name)) + " has no network in the design.", verified, verifiedText, null);
            }

            case Revocation:
            {
                var wantsOcsp = bar == Hardened;
                var recommendation = wantsOcsp
                    ? "Publish CRLs over HTTP and run an OCSP responder, so clients get a fresh answer."
                    : "Publish CRLs over HTTP where every client can fetch them.";
                var answer = Answer(DesignAnswers.QuestionRevocation);
                const string verifiedText = "No read-only check fetches the CRL yet. On a client, certutil -verify -urlfetch on an issued certificate fetches each URL.";
                var met = answer is "crl-ocsp" || (answer is "crl" && !wantsOcsp);
                var configured = answer switch
                {
                    "crl" => "CRLs over HTTP.",
                    "crl-ocsp" => "CRLs over HTTP and OCSP.",
                    "none" => "Nothing is published.",
                    _ => "Not answered."
                };
                return new(control, expected, recommendation, met ? ConfiguredState.Met : ConfiguredState.Gap, configured,
                    VerifiedState.NotCheckable, verifiedText,
                    met ? null : wantsOcsp ? new AssuranceFix(DesignAnswers.QuestionRevocation, "crl-ocsp", "Add OCSP") : new AssuranceFix(DesignAnswers.QuestionRevocation, "crl", "Publish CRLs"));
            }

            case TransferPath:
            {
                const string recommendation = "Carry files to the offline CA on a disk you attach for each transfer and detach after.";
                var method = LabTransfer.Method(answers, plan);
                if (method is null)
                    return new(control, expected, recommendation, ConfiguredState.NotApplicable, "No offline CA in this design.", VerifiedState.NotCheckable, "", null);
                if (method == LabTransfer.Clipboard)
                {
                    var hyperV = Answer(DesignAnswers.QuestionVmBuild) == "hyperv";
                    return new(control, expected, recommendation, ConfiguredState.Gap, "Copy and paste: the path is open whenever a console session is.",
                        VerifiedState.NotYet, "",
                        new AssuranceFix(LabTransfer.Question, hyperV ? LabTransfer.Vhd : LabTransfer.Usb, hyperV ? "Use the transfer disk" : "Use a USB drive"));
                }

                var marked = method == LabTransfer.Vhd && project.HostPrepared?.TransferDiskCreated == true;
                return new(control, expected, recommendation, ConfiguredState.Met, "Files travel on " + LabTransfer.Describe(method) + ".",
                    marked ? VerifiedState.Marked : method == LabTransfer.Vhd ? VerifiedState.NotYet : VerifiedState.NotCheckable,
                    marked
                        ? "An operator marked a transfer-disk handoff complete in readiness or root installation. Detachment has not been independently checked."
                        : method == LabTransfer.Vhd ? "The root CA guide creates the disk and detaches it." : "Unplug the drive after each move; nothing reads that.",
                    null);
            }

            case NoUplink:
            {
                const string recommendation = "Give the lab no route to the internet. Updates come in on the template.";
                const string unchecked_ = "Readiness does not test outbound access. From a lab VM, Test-NetConnection www.microsoft.com -Port 443 should fail.";
                var hosting = Answer(DesignAnswers.QuestionVmBuild);
                if (hosting != "hyperv")
                {
                    var where = hosting == LabEnvironment.HostingVmware
                        ? "VMware VMs: keep the lab VMnet host-only, with no NAT and no bridge, and give no VM a second adapter."
                        : "Your own machines: keep their lab switch or VLAN off the internet, and patch from verified offline media.";
                    return new(control, expected, recommendation, ConfiguredState.Procedure, where,
                        VerifiedState.NotCheckable, unchecked_, null);
                }

                var uplink = Answer(DesignAnswers.QuestionUplink);
                var connectivity = LabEnvironment.Connectivity(answers);
                if (uplink is null or "none")
                {
                    var note = connectivity == LabEnvironment.ConnectivityAirGapped
                        ? "No uplink: the lab switch is private (fully air-gapped posture)."
                        : connectivity == LabEnvironment.ConnectivityIsolatedPrep
                            ? "No uplink: the lab switch is private (controlled Internet only during template prep; operational VMs stay offline)."
                            : "No uplink: the lab switch is private.";
                    return new(control, expected, recommendation, ConfiguredState.Met, note, VerifiedState.NotCheckable, unchecked_, null);
                }

                return new(control, expected, recommendation, ConfiguredState.Gap, "The lab has an uplink to the host's network.", VerifiedState.NotCheckable, unchecked_,
                    new AssuranceFix(DesignAnswers.QuestionUplink, "none", "Use no uplink"));
            }

            case Tier0:
            {
                const string recommendation = "Create a separate Tier 0 admin account in its own OU, and use it only on Tier 0 systems.";
                if (Answer(JourneyPlanner.QuestionForest) is { } forest && forest != JourneyPlanner.ForestNew)
                    return new(control, expected, recommendation, ConfiguredState.NotApplicable,
                        forest == JourneyPlanner.ForestNone ? "No AD integration." : "The lab uses an existing directory; its admins are yours to separate.",
                        VerifiedState.NotCheckable, "", null);
                if (Answer(DirectoryTarget.QuestionOption) != "tier0-baseline")
                    return new(control, expected, recommendation, ConfiguredState.Gap, "The design skips the Tier 0 baseline.", VerifiedState.NotYet, "",
                        new AssuranceFix(DirectoryTarget.QuestionOption, "tier0-baseline", "Add the Tier 0 baseline"));
                var check = project.Observations.LastOrDefault(item => item.ModuleId == ObservationStore.DirectoryCheckModule);
                var (verified, text) = check?.Tier0Present switch
                {
                    true => (check.Synthetic ? VerifiedState.Synthetic : VerifiedState.Observed,
                        (check.Synthetic ? "A synthetic directory check" : "The directory check") + " found OU=Tier0 and the admin (" + Day(check.ObservedAt) + ")."),
                    false => (VerifiedState.NotYet, "The directory check did not find OU=Tier0 and the admin yet."),
                    _ => (VerifiedState.NotYet, "Run the directory check after the Tier 0 baseline.")
                };
                return new(control, expected, recommendation, ConfiguredState.Met, "The design adds the Tier 0 baseline.", verified, text, null);
            }

            case CaAudit:
            {
                const string recommendation = "Audit every CA event (AuditFilter 127) and turn on the Certification Services audit policy.";
                if (!LabDesigner.IsOn(LabDesigner.CaAudit, answers))
                    return new(control, expected, recommendation, ConfiguredState.Gap, "CA auditing is off in the lab design.", VerifiedState.NotYet, "",
                        new AssuranceFix(LabDesigner.QuestionAudit, "yes", "Turn on CA auditing"));
                var (verified, text) = AuditEvidence(HardenedDesigner.Preview(project, answers, project.Hardened?.Design));
                return new(control, expected, recommendation, ConfiguredState.Met, "The CA guides include the audit lines.", verified, text, null);
            }

            case ServerCore:
            {
                const string recommendation = "Install the CAs on Server Core.";
                var cas = plan.ToBuild.Where(machine => machine.ReadinessRole is "root-ca" or "policy-ca" or "enterprise-ca" or "standalone-ca").ToList();
                if (Answer(DesignAnswers.QuestionOsInstall) != "core")
                    return new(control, expected, recommendation, ConfiguredState.Gap, "The servers use the Desktop Experience.", VerifiedState.NotYet, "",
                        new AssuranceFix(DesignAnswers.QuestionOsInstall, "core", "Use Server Core"));
                var (verified, text) = CoreEvidence(project, cas, plan.Machines);
                return new(control, expected, recommendation, ConfiguredState.Met, "The servers use Server Core.", verified, text, null);
            }

            case HardwareKeys:
                if (CaPreflight.Applies(project))
                {
                    var decisions = HardenedLab.Preview(project).Select(c => c.Host + " · " +
                        (CaPreflight.Problem(project, HardenedLab.ModuleFor(project, c.Target)!) ?? "Preflight released."));
                    return new(control, expected, "Review each CA before installation.", ConfiguredState.Procedure,
                        string.Join(" ", decisions), VerifiedState.NotYet, "Preflight cannot prove installed key custody.", null);
                }
                var selected = HardenedLab.Preview(HardenedDesigner.Preview(project, answers, null));
                var storage = selected.Select(c => $"{c.Host} · {c.Provider?.Api.ToUpperInvariant()} · {c.Provider?.Name}");
                return new(control, expected, "Check where each CA generated its key and how it protects exports.",
                    selected.Any(c => c.Provider?.Device is KeyDevice.PhysicalHsm or KeyDevice.CloudHsm or KeyDevice.VirtualTpm or KeyDevice.PhysicalTpm)
                        ? ConfiguredState.Procedure : ConfiguredState.NotInLab,
                    string.Join(" / ", storage), VerifiedState.NotCheckable,
                    "Provider selection alone cannot verify installed key custody.", null);

            case KeyCeremony:
            {
                const string recommendation = "Install the root as a scripted ceremony: two people present, each line read and logged, the log signed, and the key backup sealed.";
                if (!LabDesigner.IsOn(LabDesigner.KeyCeremony, answers))
                    return new(control, expected, recommendation, ConfiguredState.Gap, "The root CA is installed without a ceremony.", VerifiedState.NotCheckable, "",
                        new AssuranceFix(LabDesigner.QuestionCeremony, "yes", "Add the ceremony"));
                var mode = LabCeremony.DesignMode(answers);
                var modeInfo = LabCeremony.ModeInfo(mode);
                var configuredText = mode == LabCeremony.ModeWitnessed
                    ? "The root CA guide records a transcript and adds the witness steps; the witnesses and the signatures are yours."
                    : "The root CA guide records a transcript with protection mode '" + modeInfo.Title + "'; attendance, seals, custody, and any external secret sharing or HSM quorum stay outside Foundry.";
                return new(control, expected, recommendation, ConfiguredState.Met, configuredText,
                    VerifiedState.NotCheckable, "The transcript and its hash stay on the root CA, in " + LabWorkspace.CeremonyFolder(project) + ". Ceremony sheets and custody records are operator-attested, never proof.", null);
            }

            default:
                return new(control, expected,
                    "Give CA Administrator and Certificate Manager to different people, then turn on role separation (certutil -setreg CA\\RoleSeparationEnabled 1).",
                    ConfiguredState.Procedure, "Not in the lab guides: with one admin account, role separation locks you out of managing the CA.",
                    VerifiedState.NotCheckable, "certutil -getreg CA\\RoleSeparationEnabled reads it on a CA.", null);
        }
    }

    private static (int Rsa, int Ecc, int Pqc) Minimum(string profile) => profile switch
    {
        SingleTier => (2048, 256, 44),
        Standard => (3072, 256, 44),
        _ => (4096, 384, 87)
    };

    /// <summary>A lab -KeyAlgorithm as its family and size: RSA-3072 is rsa 3072, ECDSA-P384 ecc 384, ML-DSA-65 pqc 65.</summary>
    public static (string Family, int Size)? ParseKey(string? key)
    {
        if (key is null)
            return null;
        if (key.StartsWith("RSA-", StringComparison.Ordinal) && int.TryParse(key[4..], out var bits))
            return ("rsa", bits);
        if (key.StartsWith("ECDSA-P", StringComparison.Ordinal) && int.TryParse(key[7..], out var curve))
            return ("ecc", curve);
        if (key.StartsWith("ML-DSA-", StringComparison.Ordinal) && int.TryParse(key[7..], out var level))
            return ("pqc", level);
        return null;
    }

    private static string Day(DateTimeOffset at) => at.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private static (VerifiedState, string) KeyEvidence(LabProject project)
    {
        var marked = new List<string>();
        var pending = new List<string>();
        foreach (var ca in HardenedLab.Preview(project))
        {
            var module = HardenedLab.ModuleFor(project, ca.Target)!;
            if (LabCa.Latest(project, module) is { } record && record.KeyAlgorithm != ca.Algorithm)
                return (VerifiedState.Contradicted, $"{ca.Host} was recorded with {record.KeyAlgorithm}. The design requires {ca.Algorithm}.");
            if (LabCa.Installed(project, module) == null) pending.Add(ca.Host);
            else marked.Add($"{ca.Host} · {ca.Algorithm}");
        }
        if (marked.Count == 0) return (VerifiedState.NotYet, "No matching CA installation recorded yet.");
        var detail = "Recorded by you · " + string.Join(", ", marked);
        return pending.Count == 0 ? (VerifiedState.Marked, detail)
            : (VerifiedState.NotYet, detail + ". Pending · " + string.Join(", ", pending));
    }

    private static (VerifiedState, string) OfflineEvidence(LabProject project, IReadOnlyList<LabMachine> offline, IReadOnlyList<LabMachine> machines)
    {
        var seen = new List<Observation>();
        foreach (var machine in offline)
        {
            var read = ObservationStore.CurrentReadinessFor(project, machine, machines);
            if (read is null)
                return (VerifiedState.NotYet, "Read " + machine.Name + " on Read the servers.");
            if (read.OnNetwork == true)
                return (VerifiedState.Contradicted, (read.Host ?? machine.Name) + " reported a network address when it was read. Disconnect it and read it again.");
            if (read.DomainJoined == true)
                return (VerifiedState.Contradicted, (read.Host ?? machine.Name) + " was joined to a domain when it was read.");
            if (read.OnNetwork is null || read.DomainJoined is null)
                return (VerifiedState.NotYet, "Open Read the servers so Foundry reads " + machine.Name + "'s kept file again.");
            seen.Add(read);
        }

        var names = string.Join(", ", seen.Select(item => item.Host));
        var when = Day(seen.Max(item => item.ObservedAt));
        return seen.Any(item => item.Synthetic)
            ? (VerifiedState.Synthetic, "A synthetic sample for " + names + " showed no network and a workgroup. Read the real server.")
            : (VerifiedState.Observed, names + " reported no network and a workgroup when read (" + when + ").");
    }

    private static (VerifiedState, string) CoreEvidence(LabProject project, IReadOnlyList<LabMachine> cas, IReadOnlyList<LabMachine> machines)
    {
        var seen = new List<Observation>();
        foreach (var machine in cas)
        {
            var read = ObservationStore.CurrentReadinessFor(project, machine, machines);
            if (read is null)
                return (VerifiedState.NotYet, "Read " + machine.Name + " on Read the servers.");
            if (read.InstallationType is null)
                return (VerifiedState.NotYet, machine.Name + "'s readiness file does not say. Readiness script version 3 reports the installation type.");
            if (!string.Equals(read.InstallationType, "Server Core", StringComparison.OrdinalIgnoreCase))
                return (VerifiedState.Contradicted, (read.Host ?? machine.Name) + " reported " + read.InstallationType + ", not Server Core.");
            seen.Add(read);
        }

        if (seen.Count == 0)
            return (VerifiedState.NotYet, "");
        var names = string.Join(", ", seen.Select(item => item.Host));
        return seen.Any(item => item.Synthetic)
            ? (VerifiedState.Synthetic, "A synthetic sample for " + names + " said Server Core. Read the real server.")
            : (VerifiedState.Observed, names + " reported Server Core when read (" + Day(seen.Max(item => item.ObservedAt)) + ").");
    }

    private static (VerifiedState, string) AuditEvidence(LabProject project)
    {
        var current = HardenedLab.Preview(project)
            .Select(c => LabCa.Installed(project, HardenedLab.ModuleFor(project, c.Target)!)).ToArray();
        if (current.Length == 0 || current.Any(i => i == null))
            return (VerifiedState.NotYet, "Record matching installations for all CAs before confirming audit settings.");
        var without = current.OfType<CaInstall>().Where(item => !item.AuditLines).Select(item => item.Name).ToList();
        if (without.Count > 0)
            return (VerifiedState.NotYet, string.Join(", ", without) + (without.Count == 1 ? " was" : " were")
                + " marked without the audit lines. Run them on the CA: " + LabCa.AuditLine);
        return (VerifiedState.Marked, "You finished " + string.Join(", ", current.Select(item => item!.Name))
            + " with the audit lines. " + LabCa.AuditCheck + " reads them back; the filter should be 0x7f.");
    }
}

/// <summary>
/// Lab presets: the architecture the lab designer records. Each puts a coherent set of answers in the design, from the
/// catalog option's sets: the hierarchy, platform defaults, key sizes for each family, and the capabilities it
/// recommends. Every answer it puts there can be inspected and changed. Custom puts nothing there.
/// </summary>
public static class LabPresets
{
    public const string Question = "lab-preset";

    public const string SingleTier = "single-tier";
    public const string Standard = "standard";
    public const string Hardened = "hardened";
    public const string Custom = "custom";

    /// <summary>One offline root on one machine, for rehearsing the ceremony. It sets no checklist bar.</summary>
    public const string Ceremony = "root-ceremony";

    /// <summary>
    /// The answers with a preset applied. Every choice the preset names is set, unless another answer rules it out,
    /// such as the transfer disk without the Hyper-V build. A name it sets, such as the domain, replaces only an empty
    /// answer, the default, or another preset's name: a name the person typed stays.
    /// </summary>
    public static Dictionary<string, string> Apply(Catalog catalog, string preset, IReadOnlyDictionary<string, string> answers)
    {
        var result = new Dictionary<string, string>(answers, StringComparer.Ordinal) { [Question] = preset };
        if (Option(catalog, preset) is not { } option || catalog.Questions.FirstOrDefault(question => question.Id == Question) is not { } presetQuestion)
            return result;

        foreach (var (id, value) in option.Sets)
        {
            // The forest choice is drawn by the window, not the catalog; a preset sets it as it is.
            if (catalog.Questions.FirstOrDefault(question => question.Id == id) is not { } target)
            {
                result[id] = value;
                continue;
            }

            if (target.Type == QuestionType.Text)
            {
                var current = result.TryGetValue(id, out var shown) ? shown : null;
                var replaceable = string.IsNullOrWhiteSpace(current)
                    || CatalogInterpreter.IsAnyDefault(target, current)
                    || presetQuestion.Options.Any(other => other.Sets.TryGetValue(id, out var theirs) && theirs == current);
                if (!replaceable)
                    continue;
            }

            result[id] = value;
        }

        foreach (var (id, value) in option.Sets)
        {
            var ruledOut = catalog.Questions.FirstOrDefault(question => question.Id == id)?.Options.FirstOrDefault(item => item.Value == value) is { } chosen
                && CatalogInterpreter.Unavailable(chosen, result) is not null;
            if (!ruledOut)
                continue;
            if (answers.TryGetValue(id, out var before))
                result[id] = before;
            else
                result.Remove(id);
        }

        return result;
    }

    /// <summary>The answers a preset sets, by question. Empty for Custom or an unknown preset.</summary>
    public static IReadOnlyDictionary<string, string> Sets(Catalog catalog, string preset) =>
        Option(catalog, preset)?.Sets ?? new Dictionary<string, string>();

    /// <summary>
    /// The choices on the design page that differ from the chosen preset. Names are not compared, and neither are the
    /// designer's own answers: the lab designer says how each capability differs.
    /// </summary>
    public static IReadOnlyList<Question> Changed(Catalog catalog, IReadOnlyDictionary<string, string> answers)
    {
        if (!answers.TryGetValue(Question, out var preset) || Option(catalog, preset) is not { } option)
            return [];
        return catalog.Questions
            .Where(question => question.Type == QuestionType.Single
                && question.Section != LabDesigner.Section
                && option.Sets.TryGetValue(question.Id, out var value)
                && CatalogInterpreter.IsVisible(question, answers)
                && answers.TryGetValue(question.Id, out var current)
                && current != value
                && question.Options.FirstOrDefault(item => item.Value == value) is { } wanted
                && CatalogInterpreter.Unavailable(wanted, answers) is null)
            .ToList();
    }

    private static QuestionOption? Option(Catalog catalog, string preset) =>
        catalog.Questions.FirstOrDefault(question => question.Id == Question)?.Options.FirstOrDefault(option => option.Value == preset && option.Sets.Count > 0);
}
