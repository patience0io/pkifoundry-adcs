namespace PkiFoundryAdcs.Domain;

/// <summary>A CA hierarchy the designer offers. A planned one is shown, marked, and cannot be chosen.</summary>
/// <param name="Levels">The CAs from the root down; a level with two names is two CAs side by side.</param>
public sealed record LabArchitecture(
    string Id,
    string Title,
    string Summary,
    string Teaches,
    IReadOnlyList<IReadOnlyList<string>> Levels,
    bool Available);

/// <summary>A CA key family.</summary>
/// <param name="Requires">What the family needs from the platform, or empty.</param>
public sealed record LabCryptoFamily(string Id, string Title, string Summary, string Requires);

/// <summary>An optional capability or exercise the generated scripts and guides can produce.</summary>
public sealed record LabCapability(string Id, string Title, string Group, string Adds);

/// <summary>Why a capability is on or off, so the designer can say it.</summary>
public enum CapabilityState
{
    /// <summary>Off, and the architecture does not recommend it.</summary>
    Off,

    /// <summary>On because the architecture recommends it.</summary>
    Recommended,

    /// <summary>On because the person turned it on.</summary>
    Selected,

    /// <summary>Off because the person turned off something the architecture recommends.</summary>
    Declined,

    /// <summary>On because another capability that is on needs it.</summary>
    Required,

    /// <summary>Off because this architecture or key family cannot have it.</summary>
    Unavailable
}

public sealed record CapabilityStatus(LabCapability Capability, bool On, CapabilityState State, string Label);

/// <summary>Something planned that this version does not generate, said as such rather than offered.</summary>
public sealed record PlannedCapability(string Title, string Why);

/// <summary>
/// The lab designer's model: an architecture, a key family, and optional capabilities, kept apart. Each is stored as
/// the design answers the scripts already read, so validation, generation, the report and saved labs need nothing new.
/// An architecture is a preset: it sets the hierarchy, its platform defaults and the capabilities it recommends.
/// The use cases chosen on the discovery screen recommend capabilities too (<see cref="LabAdvisor"/>).
/// A capability the person turns on or off is remembered, so a change of architecture keeps it.
/// </summary>
public static class LabDesigner
{
    /// <summary>Questions the designer answers. The design page does not ask them again.</summary>
    public const string Section = "designer";

    public const string QuestionAudit = "lab-ca-audit";
    public const string QuestionCeremony = "lab-key-ceremony";
    public const string QuestionHardening = "lab-tier0-hardening";
    public const string QuestionJumpServer = "lab-tier0-jump";
    public const string QuestionStepRatification = LabRatification.Question;
    public const string QuestionRoles = "lab-adcs-roles";
    public const string QuestionBackup = "lab-ca-backup";
    public const string QuestionAutoBackup = "lab-auto-backup";
    public const string QuestionCrlAutomation = "lab-crl-automation";
    public const string QuestionPkiAlerts = "lab-pki-alerts";
    public const string QuestionHsmSimulator = "lab-hsm-simulator";
    public const string QuestionDisasterResiliency = "lab-disaster-resiliency";
    public const string QuestionNdes = "lab-ndes";
    public const string QuestionCep = "lab-cep-ces";
    public const string QuestionBaseline = "lab-security-baseline";
    public const string QuestionCodeSigning = "lab-code-signing";
    public const string QuestionVirtualSmartCard = "lab-virtual-smart-card";
    public const string QuestionServerTls = "lab-server-tls";
    public const string QuestionKeyArchival = "lab-key-archival";
    public const string QuestionNps = "lab-nps";
    public const string QuestionKdcCheck = "lab-kdc-check";
    public const string QuestionSecondHierarchy = "lab-second-hierarchy";

    /// <summary>The capabilities the person set by hand, such as "ocsp=on,ca-audit=off"; "none" when there are none.</summary>
    public const string QuestionChoices = "lab-designer-choices";

    public const string Crl = "crl";
    public const string Ocsp = "ocsp";
    public const string ChildDomain = "child-domain";
    public const string Tier0 = "tier0";
    public const string CaAudit = "ca-audit";
    public const string KeyCeremony = "key-ceremony";
    public const string Tier0Hardening = "tier0-hardening";
    public const string Tier0Jump = "tier0-jump";
    public const string StepRatification = "step-ratification";
    public const string Roles = "adcs-roles";
    public const string Backup = "ca-backup";
    public const string AutoBackup = "auto-backup";
    public const string CrlAutomation = "crl-automation";
    public const string PkiAlerts = "pki-alerts";
    public const string HsmSimulator = "hsm-simulator";
    public const string DisasterResiliency = "disaster-resiliency";
    public const string Ndes = "ndes";
    public const string Cep = "cep-ces";
    public const string Baseline = "security-baseline";
    public const string CodeSigning = "code-signing";
    public const string VirtualSmartCard = "virtual-smart-card";
    public const string ServerTls = "tls-site";
    public const string KeyArchival = "key-archival";
    public const string Nps = "nps-vpn";
    public const string KdcCheck = "kdc-check";

    /// <summary>The group of capabilities that build a use case end to end.</summary>
    public const string UseCaseGroup = "Use cases";

    public const string PolicyThreeTier = "policy-3-tier";
    public const string MultiIssuer = "multi-issuer";

    private const string Yes = "yes";
    private const string No = "no";
    private const string NoChoices = "none";

    public static readonly IReadOnlyList<LabArchitecture> Architectures =
    [
        new(LabPresets.SingleTier, "Single-tier",
            "One online standalone root CA. No Active Directory; you issue each certificate by hand.",
            "How a request is submitted, issued by hand and read back.",
            [["Root CA · online, standalone"]], true),
        new(LabPresets.Standard, "Standard 2-tier",
            "An offline root and an enterprise issuing CA in one AD domain, with CRLs over HTTP.",
            "How a two-tier hierarchy keeps the root offline, and how a domain enrolls for certificates.",
            [["Root CA · offline"], ["Issuing CA · enterprise"]], true),
        new(LabPresets.Hardened, "Hardened 2-tier",
            "Standard with stronger keys, Server Core, a firewall that blocks both directions, and security controls on.",
            "Which controls harden a CA, what they add to the guides, and what a lab still cannot give you, such as an HSM.",
            [["Root CA · offline"], ["Issuing CA · enterprise"]], true),
        new(LabPresets.Ceremony, "Root key ceremony",
            "One offline root CA on one machine, from charter to closeout. No Active Directory and no issuing CA.",
            "How people run a root key ceremony: who does what, how long it takes, and what goes wrong.",
            [["Root CA · offline, rehearsal"]], true),
        new(PolicyThreeTier, "Policy 3-tier",
            "An offline root, an offline policy CA and an enterprise issuing CA, with certificate policies, qualified subordination and issuance restrictions.",
            "Planned. This version does not generate the policy CA.",
            [["Root CA · offline"], ["Policy CA · offline"], ["Issuing CA · enterprise"]], false),
        new(MultiIssuer, "Multi-issuer 2-tier",
            "An offline root CA with two or more enterprise issuing CAs under it.",
            "Planned. This version generates one issuing CA.",
            [["Root CA · offline"], ["Issuing CA 1", "Issuing CA 2"]], false),
        new(LabPresets.Custom, "Custom",
            "Keeps the answers you have; you choose the hierarchy on the next screen. No checklist.",
            "Whatever you design. Foundry still refuses a combination it cannot generate.",
            [], true)
    ];

    public static readonly IReadOnlyList<LabCryptoFamily> CryptoFamilies =
    [
        new("pqc", "ML-DSA", "Post-quantum signatures (FIPS 204).", "Windows Server 2025 with the 2026-05 update (" + LabTransfer.MlDsaUpdate + ")"),
        new("ecc", "ECDSA", "Elliptic-curve signatures: small keys, wide support.", ""),
        new("rsa", "RSA", "The most widely supported CA key.", "")
    ];

    public static readonly IReadOnlyList<LabCapability> Capabilities =
    [
        new(Crl, "CRL distribution point", "Revocation",
            "A PKI web server publishes CRLs and CA certificates over HTTP."),
        new(Ocsp, "Online Responder (OCSP)", "Revocation",
            "An OCSP responder answers revocation checks for the enterprise issuing CA."),
        new(ChildDomain, "Forest root and child domain", "Active Directory",
            "A second domain controller: the CAs join a child domain under the forest root."),
        new(Tier0, "Tier 0 baseline", "Active Directory",
            "A Tier0 OU and a separate Tier 0 admin account in the new forest."),
        new(Tier0Hardening, "Tier 0 hardening", "Active Directory",
            "One Group Policy on the domain controllers: extra audit, and interactive logon limited to Administrators and the Tier 0 group."),
        new(Tier0Jump, "Tier 0 PKI management jump server", "Security and operations",
            "Adds a dedicated Desktop Experience jump server (PKIJMP01) with AD CS and AD GUI tools (certsrv.msc, pkiview.msc, certtmpl.msc, RSAT) and restricts inbound RDP, WinRM, and remote management on Tier 0 PKI servers to it."),
        new(CaAudit, "CA auditing", "Security and operations",
            "Each CA guide turns on every audit category and the Certification Services audit policy."),
        new(KeyCeremony, "Witnessed root key ceremony", "Security and operations",
            "The root CA guide records the install in a transcript, with witness and sign-off steps."),
        new(StepRatification, "Witness every step", "Security and operations",
            "An independent witness ratifies every build and test step before it is recorded. Without it, a witnessed key ceremony covers only the steps that create, use or copy a CA key."),
        new(Roles, "AD CS role separation", "Security and operations",
            "Splits CA administrator from certificate manager, and takes Domain Admins and Enterprise Admins off Enroll on the lab templates."),
        new(Backup, "CA backup and recovery", "Security and operations",
            "Backs up each CA, then restores that backup on the same lab CA. A lab drill, not a production recovery procedure."),
        new(AutoBackup, "Automatic CA backups", "Security and operations",
            "Creates a gMSA and nightly Scheduled Task (certutil -backupDB + registry export + retention pruning) on online Issuing CAs without storing private key passwords."),
        new(CrlAutomation, "Automatic CRL publishing", "Security and operations",
            "Sets enterprise Base/Delta CRL cadence (Practical PKI Part 2) and installs an Event-driven + hourly Robocopy Scheduled Task to mirror CertEnroll to all PKI web shares."),
        new(PkiAlerts, "PKI email alerts & private SMTP relay", "Security and operations",
            "Adds SMTP01 (IP-restricted private lab SMTP drop relay) and hourly CA alerts for pending approval requests and upcoming CRL/CA expirations."),
        new(DisasterResiliency, "Disaster resiliency (Site A / Site B DR)", "Security and operations",
            "Adds Site B mirrored PKI servers (ISSCA-B01, PKIWEB-B01, OCSP-B01) under the shared Offline Root CA with an A/B common-template issuance and revocation failover test."),
        new(HsmSimulator, "Enterprise HSM simulator (Utimaco)", "Security and operations",
            "Adds LAB-HSM01 running Utimaco's SecurityServer simulator. The RSA and ECDSA CA keys are made in it through the Utimaco CryptoServer Key Storage Provider; an offline root gets its own simulator. With ML-DSA, the Quantum Protect simulator shows ML-DSA keys in an HSM over PKCS#11. You download the Utimaco software yourself."),
        new(Ndes, "NDES / SCEP", "Enrollment",
            "Adds LAB-NDES01, which enrolls network devices from the enterprise CA over SCEP."),
        new(Cep, "Enrollment web services (CEP/CES)", "Enrollment",
            "Adds LAB-CES01, which serves certificate enrollment policy and enrollment over HTTPS for this forest."),
        new(ServerTls, "IIS site and RDP certificates", UseCaseGroup,
            "An HTTPS site on LAB-MEM01 for a name you choose, issued after a CA manager approves it, and Remote Desktop certificates every domain computer enrolls for automatically."),
        new(VirtualSmartCard, "Virtual smart card logon", UseCaseGroup,
            "A TPM virtual smart card on each test computer, enrolled for the lab Smartcard Logon template, so you can sign in with a PIN and no reader."),
        new(KdcCheck, "Domain controller certificate check", UseCaseGroup,
            "A read-only check on each domain controller: the KDC Authentication certificate that smart card logon and Windows Hello key trust rely on, its chain, NTAuth and the CRL."),
        new(Nps, "NPS and VPN with EAP-TLS", UseCaseGroup,
            "Adds LAB-NPS01 with NPS and an IKEv2 VPN, so LAB-CL01 authenticates with a certificate through NPS. A wired 802.1X policy is staged for a real switch."),
        new(KeyArchival, "S/MIME with key archival", UseCaseGroup,
            "A test user with a mail address, a Key Recovery Agent, a Secure Email template the CA archives keys for, and a recovery drill."),
        new(CodeSigning, "Code signing template", UseCaseGroup,
            "Publishes a lab Code Signing template, and the guide signs a test script with it."),
        new(Baseline, "Windows security baseline", "Active Directory",
            "Three Group Policies cited from the Windows Server 2025 Security Baseline v2602: password and lockout, plus SMB and LDAP signing. Foundry writes them. It does not import the toolkit.")
    ];

    /// <summary>Exercises and services this version does not generate. They are listed, never offered as a choice.</summary>
    public static readonly IReadOnlyList<PlannedCapability> Planned =
    [
        new("Certificate lifecycle exercises", "Renewal and revocation drills are not generated yet. Single-tier issues one test certificate."),
        new("Dedicated DNS server build", "A separate DNS server can be planned on the design page, but you set it up yourself.")
    ];

    public static LabArchitecture ArchitectureInfo(string id) =>
        Architectures.FirstOrDefault(item => item.Id == id) ?? Architectures.Single(item => item.Id == LabPresets.Custom);

    /// <summary>The architecture the answers record. A lab without one is Custom: it has no recommendations.</summary>
    public static string Architecture(IReadOnlyDictionary<string, string> answers) =>
        answers.TryGetValue(LabPresets.Question, out var value) && Architectures.Any(item => item.Id == value && item.Available)
            ? value
            : LabPresets.Custom;

    public static string Title(string architecture) => ArchitectureInfo(architecture).Title;

    /// <summary>The key family the answers record, or null when it is not one the lab scripts can install.</summary>
    public static string? Crypto(IReadOnlyDictionary<string, string> answers) =>
        answers.TryGetValue(DesignAnswers.QuestionAlgorithm, out var value) && CryptoFamilies.Any(item => item.Id == value) ? value : null;

    public static LabCapability Capability(string id) => Capabilities.Single(item => item.Id == id);

    /// <summary>Whether the answers turn a capability on, as the scripts read them.</summary>
    public static bool IsOn(string capability, IReadOnlyDictionary<string, string> answers)
    {
        string? Answer(string id) => answers.TryGetValue(id, out var value) ? value : null;
        return capability switch
        {
            Crl => Answer(DesignAnswers.QuestionRevocation) is "crl" or "crl-ocsp",
            Ocsp => Answer(DesignAnswers.QuestionRevocation) == "crl-ocsp",
            ChildDomain => Answer(DirectoryTarget.QuestionLayout) == DirectoryTarget.LayoutChild,
            Tier0 => Answer(DirectoryTarget.QuestionOption) == DirectoryTarget.OptionTier0,
            CaAudit => Answer(QuestionAudit) == Yes,
            KeyCeremony => Answer(QuestionCeremony) == Yes,
            Tier0Hardening => Answer(QuestionHardening) == Yes,
            Tier0Jump => Answer(QuestionJumpServer) == Yes,
            StepRatification => Answer(QuestionStepRatification) == Yes,
            Roles => Answer(QuestionRoles) == Yes,
            Backup => Answer(QuestionBackup) == Yes,
            AutoBackup => Answer(QuestionAutoBackup) == Yes,
            CrlAutomation => Answer(QuestionCrlAutomation) == Yes,
            PkiAlerts => Answer(QuestionPkiAlerts) == Yes,
            HsmSimulator => Answer(QuestionHsmSimulator) == Yes,
            DisasterResiliency => Answer(QuestionDisasterResiliency) == Yes,
            Ndes => Answer(QuestionNdes) == Yes,
            Cep => Answer(QuestionCep) == Yes,
            Baseline => Answer(QuestionBaseline) == Yes,
            CodeSigning => Answer(QuestionCodeSigning) == Yes,
            VirtualSmartCard => Answer(QuestionVirtualSmartCard) == Yes,
            ServerTls => Answer(QuestionServerTls) == Yes,
            KeyArchival => Answer(QuestionKeyArchival) == Yes,
            Nps => Answer(QuestionNps) == Yes,
            KdcCheck => Answer(QuestionKdcCheck) == Yes,
            _ => false
        };
    }

    /// <summary>On in the design and possible in it: what the guides and the scripts include.</summary>
    public static bool Has(string capability, IReadOnlyDictionary<string, string> answers) =>
        IsOn(capability, answers) && Unavailable(capability, answers) is null;

    public static bool Has(string capability, LabProject project) => Has(capability, DesignAnswers.Latest(project.Answers));

    /// <summary>What an architecture recommends for a capability, or null for Custom, which recommends nothing.</summary>
    public static bool? Recommended(Catalog catalog, string architecture, string capability) =>
        LabPresets.Sets(catalog, architecture) is { Count: > 0 } sets ? IsOn(capability, sets) : null;

    /// <summary>Why the design cannot have a capability, or null when it can.</summary>
    public static string? Unavailable(string capability, IReadOnlyDictionary<string, string> answers)
    {
        var forest = answers.TryGetValue(JourneyPlanner.QuestionForest, out var mode) ? mode : null;
        var hierarchy = answers.TryGetValue(DesignAnswers.QuestionHierarchy, out var chosen) ? chosen : null;
        var effective = JourneyPlanner.EffectiveHierarchy(hierarchy, forest);
        var noAd = forest == JourneyPlanner.ForestNone || effective.StartsWith("standalone", StringComparison.Ordinal);
        var singleTier = Architecture(answers) == LabPresets.SingleTier;
        var tests = answers.TryGetValue(DesignAnswers.QuestionTestMachines, out var machines) ? machines : null;
        switch (capability)
        {
            case Ocsp when noAd:
                return singleTier
                    ? "Single-tier's root is a standalone CA. The lab's Online Responder needs an enterprise CA in Active Directory."
                    : "The lab's Online Responder needs an enterprise CA, and this design has no Active Directory.";
            case Baseline or Tier0Jump when noAd:
                return singleTier ? "Single-tier has no Active Directory." : "This design has no Active Directory.";
            case ChildDomain or Tier0 or Tier0Hardening when noAd:
                return singleTier ? "Single-tier has no Active Directory." : "This design has no Active Directory.";
            case ChildDomain or Tier0 or Tier0Hardening when forest == JourneyPlanner.ForestExisting:
                return "The lab uses an existing directory, so Foundry builds no forest to add it to.";
            case Roles or AutoBackup or CrlAutomation or PkiAlerts or DisasterResiliency or Ndes or Cep or CodeSigning or VirtualSmartCard or ServerTls or KeyArchival or Nps or KdcCheck
                when noAd || !effective.StartsWith("ad-", StringComparison.Ordinal):
                return singleTier
                    ? "Single-tier's root is a standalone CA. This needs an enterprise CA in Active Directory."
                    : "This needs an enterprise CA in Active Directory.";
            case HsmSimulator when Architecture(answers) == LabPresets.Hardened:
                return "Hardened requires generation in a real device. Simulators cannot establish custody.";
            case HsmSimulator when LabHierarchies.All(answers) is { Count: > 0 } all && all.All(item => item.IsMlDsa):
                return "Utimaco's key storage provider holds RSA and ECDSA keys, not ML-DSA, so no CA key in this ML-DSA design could go in the simulator. Add an RSA or ECDSA hierarchy.";
            case DisasterResiliency when effective != "ad-2":
                return "Site A / Site B mirrored Issuing CAs require an AD-integrated two-tier hierarchy with a shared Offline Root CA.";
            case VirtualSmartCard or KeyArchival when tests == "none":
                return "The lab builds no test computer to sign in to. Add a Windows 11 client or a member server on the design page.";
            case ServerTls when tests is not ("member" or "both"):
                return "The lab builds no member server for the IIS site. Choose a member server on the design page.";
            case Nps when tests is not ("client" or "both"):
                return "The lab builds no Windows 11 client to connect from. Choose a Windows 11 client on the design page.";
            case Nps when answers.TryGetValue(DesignAnswers.QuestionOsInstall, out var install) && install == "core":
                return "NPS needs the Desktop Experience; it is not available on Server Core. Choose Desktop Experience on the design page.";
            default:
                return null;
        }
    }

    /// <summary>The capability that needs this one on, or null.</summary>
    public static string? RequiredBy(string capability, IReadOnlyDictionary<string, string> answers)
    {
        if (capability == Crl && Has(CrlAutomation, answers))
            return Capability(CrlAutomation).Title;
        if (capability == Crl && Has(DisasterResiliency, answers))
            return Capability(DisasterResiliency).Title;
        if (capability == Crl && Has(Ocsp, answers))
            return Capability(Ocsp).Title;
        // Smart card logon checks revocation on the domain controller and on the client, so the CRL has to be there.
        if (capability == Crl && Has(VirtualSmartCard, answers))
            return Capability(VirtualSmartCard).Title;
        // EAP-TLS checks the client certificate's revocation, and the KDC check reads the CRL.
        if (capability == Crl && Has(Nps, answers))
            return Capability(Nps).Title;
        if (capability == Crl && Has(KdcCheck, answers))
            return Capability(KdcCheck).Title;
        // Each extra hierarchy publishes its own CRLs on the same web server.
        if (capability == Crl && LabHierarchies.Extras(answers).Count > 0)
            return "Parallel hierarchies";
        if (capability == Tier0 && Has(Tier0Hardening, answers))
            return Capability(Tier0Hardening).Title;
        return null;
    }

    public static IReadOnlyDictionary<string, bool> Choices(IReadOnlyDictionary<string, string> answers)
    {
        var choices = new Dictionary<string, bool>(StringComparer.Ordinal);
        if (!answers.TryGetValue(QuestionChoices, out var text))
            return choices;
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var pair = part.Split('=', 2, StringSplitOptions.TrimEntries);
            if (pair.Length == 2 && Capabilities.Any(item => item.Id == pair[0]) && pair[1] is "on" or "off")
                choices[pair[0]] = pair[1] == "on";
        }

        return choices;
    }

    private static string FormatChoices(IReadOnlyDictionary<string, bool> choices) =>
        choices.Count == 0
            ? NoChoices
            : string.Join(",", Capabilities.Where(item => choices.ContainsKey(item.Id)).Select(item => item.Id + "=" + (choices[item.Id] ? "on" : "off")));

    /// <summary>Each capability: on or off, and why, in the designer's words.</summary>
    public static IReadOnlyList<CapabilityStatus> Status(Catalog catalog, IReadOnlyDictionary<string, string> answers)
    {
        var architecture = Architecture(answers);
        var title = Title(architecture);
        var choices = Choices(answers);
        var result = new List<CapabilityStatus>();
        var useCases = LabAdvisor.CapabilitiesFor(LabAdvisor.Chosen(answers));
        foreach (var capability in Capabilities)
        {
            if (Unavailable(capability.Id, answers) is { } why)
            {
                result.Add(new(capability, false, CapabilityState.Unavailable, "Not available: " + why));
                continue;
            }

            if (RequiredBy(capability.Id, answers) is { } by)
            {
                result.Add(new(capability, true, CapabilityState.Required, "Required by " + by));
                continue;
            }

            var on = IsOn(capability.Id, answers);
            // A use case's recommendation is said first: it is the reason the person gave.
            var forUseCases = useCases.Contains(capability.Id) ? LabAdvisor.RecommendedFor(capability.Id, answers) : null;
            var recommended = forUseCases is not null ? true : Recommended(catalog, architecture, capability.Id);
            var recommendedBy = forUseCases is not null ? "Recommended for " + forUseCases : "Recommended by " + title;
            var recommends = forUseCases is not null ? "recommended for " + forUseCases : title + " recommends it";
            var chosen = choices.TryGetValue(capability.Id, out var choice) && choice == on && recommended != on;
            // Declined only when this lab recorded turning it off. A saved lab that has no answer yet
            // did not decline a capability this version just added.
            var declined = !on && recommended == true && choices.TryGetValue(capability.Id, out var picked) && !picked;
            var (state, label) = (on, recommended, chosen, declined) switch
            {
                (true, true, _, _) => (CapabilityState.Recommended, recommendedBy),
                (true, _, _, _) => (CapabilityState.Selected, "Selected by you"),
                (_, _, _, true) => (CapabilityState.Declined, "Turned off by you · " + recommends),
                _ => (CapabilityState.Off, "")
            };
            result.Add(new(capability, on, state, label));
        }

        return result;
    }

    /// <summary>
    /// Applies an architecture: its hierarchy, its defaults and its recommended capabilities. Kept: the capabilities the
    /// person chose, a name they typed, an existing directory, and any other answer they changed from the previous
    /// architecture's default.
    /// </summary>
    public static Dictionary<string, string> ChooseArchitecture(Catalog catalog, IReadOnlyDictionary<string, string> answers, string architecture)
    {
        if (!ArchitectureInfo(architecture).Available || ArchitectureInfo(architecture).Id != architecture)
            throw new ArgumentException("Architecture '" + architecture + "' is not available in this version.", nameof(architecture));

        var before = LabPresets.Sets(catalog, Architecture(answers));
        var result = LabPresets.Apply(catalog, architecture, answers);
        foreach (var (id, value) in LabPresets.Sets(catalog, architecture))
        {
            if (Owned(catalog, id) || !before.TryGetValue(id, out var previous) || !answers.TryGetValue(id, out var mine) || mine == previous || mine == value)
                continue;
            // An answer the person changed from the previous architecture's default stays, unless the new one rules it out.
            var option = catalog.Questions.FirstOrDefault(question => question.Id == id)?.Options.FirstOrDefault(item => item.Value == mine);
            if (option is null || CatalogInterpreter.Unavailable(option, result) is null)
                result[id] = mine;
        }

        // An existing directory stays for another AD architecture. Single-tier has none.
        if (answers.TryGetValue(JourneyPlanner.QuestionForest, out var forest) && forest == JourneyPlanner.ForestExisting
            && result.TryGetValue(JourneyPlanner.QuestionForest, out var next) && next == JourneyPlanner.ForestNew)
            result[JourneyPlanner.QuestionForest] = forest;

        return Resolve(catalog, ChooseCrypto(catalog, result, Crypto(result) ?? "pqc", resolve: false));
    }

    /// <summary>Sets the key family. ML-DSA needs Windows Server 2025, so it moves a 2022 lab to 2025 and says so.</summary>
    public static Dictionary<string, string> ChooseCrypto(Catalog catalog, IReadOnlyDictionary<string, string> answers, string family) =>
        ChooseCrypto(catalog, answers, family, resolve: true);

    private static Dictionary<string, string> ChooseCrypto(Catalog catalog, IReadOnlyDictionary<string, string> answers, string family, bool resolve)
    {
        if (CryptoFamilies.All(item => item.Id != family))
            throw new ArgumentException("Key family '" + family + "' has no lab script.", nameof(family));
        var result = new Dictionary<string, string>(answers, StringComparer.Ordinal) { [DesignAnswers.QuestionAlgorithm] = family };
        if (result.TryGetValue(LabHierarchies.QuestionParallel, out var parallel) && parallel is not ("" or LabHierarchies.Pending))
        {
            var formatted = LabHierarchies.Format(LabHierarchies.Order(parallel, family), family);
            result[LabHierarchies.QuestionParallel] = formatted;
        }

        if (family == "pqc" && result.TryGetValue(DesignAnswers.QuestionOsVersion, out var os) && os == "2022")
            result[DesignAnswers.QuestionOsVersion] = "2025";
        var size = DesignAnswers.KeySizeQuestion(family);
        if (!result.ContainsKey(size))
        {
            var fallback = LabPresets.Sets(catalog, Architecture(result)).TryGetValue(size, out var set)
                ? set
                : catalog.Questions.FirstOrDefault(question => question.Id == size)?.Default;
            if (fallback is not null)
                result[size] = fallback;
        }

        LabCaChoices.StartTerms(result, DateOnly.FromDateTime(DateTime.UtcNow));
        return resolve ? Resolve(catalog, result) : result;
    }

    /// <summary>
    /// Turns parallel hierarchies on or off, and records the extra families. The primary card stays the primary.
    /// Off, or a shape that is not two-tier, records an empty answer so a saved ML-DSA pair is not read again.
    /// </summary>
    public static Dictionary<string, string> SetParallel(Catalog catalog, IReadOnlyDictionary<string, string> answers, bool on, IEnumerable<string>? families = null)
    {
        var result = new Dictionary<string, string>(answers, StringComparer.Ordinal);
        if (!on || !LabHierarchies.IsTwoTier(result))
            result[LabHierarchies.QuestionParallel] = "";
        else
            result[LabHierarchies.QuestionParallel] = LabHierarchies.Format(families ?? LabHierarchies.Extras(result), Crypto(result));
        LabCaChoices.StartTerms(result, DateOnly.FromDateTime(DateTime.UtcNow));
        return Resolve(catalog, result);
    }

    /// <summary>Adds or removes one extra family. The primary family is left as the primary.</summary>
    public static Dictionary<string, string> ToggleParallel(Catalog catalog, IReadOnlyDictionary<string, string> answers, string family)
    {
        if (Crypto(answers) == family || CryptoFamilies.All(item => item.Id != family))
            return new Dictionary<string, string>(answers, StringComparer.Ordinal);
        var extras = LabHierarchies.Extras(answers).ToList();
        if (!extras.Remove(family))
            extras.Add(family);
        return SetParallel(catalog, answers, true, extras);
    }

    /// <summary>Turns a capability on or off by hand. The choice is remembered across a change of architecture.</summary>
    public static Dictionary<string, string> SetCapability(Catalog catalog, IReadOnlyDictionary<string, string> answers, string capability, bool on)
    {
        if (Capabilities.All(item => item.Id != capability))
            throw new ArgumentException("Unknown capability '" + capability + "'.", nameof(capability));
        var choices = new Dictionary<string, bool>(Choices(answers), StringComparer.Ordinal);
        // With no recommendation to fall back to, OCSP turning CRLs on must not keep them on after OCSP goes.
        if (capability is Ocsp or VirtualSmartCard or Nps or KdcCheck && on && !choices.ContainsKey(Crl) && Recommended(catalog, Architecture(answers), Crl) is null)
            choices[Crl] = IsOn(Crl, answers);
        choices[capability] = on;
        var result = new Dictionary<string, string>(answers, StringComparer.Ordinal) { [QuestionChoices] = FormatChoices(choices) };
        return Resolve(catalog, result);
    }

    /// <summary>Clears the person's capability choices, so the architecture's recommendations apply again.</summary>
    public static Dictionary<string, string> UseRecommendations(Catalog catalog, IReadOnlyDictionary<string, string> answers)
    {
        var result = new Dictionary<string, string>(answers, StringComparer.Ordinal) { [QuestionChoices] = NoChoices };
        return Resolve(catalog, result);
    }

    /// <summary>
    /// Sets one design answer, such as a checklist fix. A capability it changes counts as the person's choice;
    /// the architecture and the key family go through their own rules.
    /// </summary>
    public static Dictionary<string, string> ApplyAnswer(Catalog catalog, IReadOnlyDictionary<string, string> answers, string questionId, string value)
    {
        if (questionId == LabPresets.Question)
            return ChooseArchitecture(catalog, answers, value);
        if (questionId == DesignAnswers.QuestionAlgorithm)
            return ChooseCrypto(catalog, answers, value);
        if (questionId == LabEnvironment.QuestionHosting && LabEnvironment.IsHosting(value))
            return LabEnvironment.ChooseHosting(catalog, answers, value);
        if (questionId == LabEnvironment.QuestionConnectivity && value is LabEnvironment.ConnectivityAirGapped or LabEnvironment.ConnectivityIsolatedPrep or LabEnvironment.ConnectivityConnected)
            return LabEnvironment.ChooseConnectivity(catalog, answers, value);
        var result = new Dictionary<string, string>(answers, StringComparer.Ordinal) { [questionId] = value };
        var choices = new Dictionary<string, bool>(Choices(answers), StringComparer.Ordinal);
        foreach (var capability in Capabilities)
        {
            var now = IsOn(capability.Id, result);
            if (now != IsOn(capability.Id, answers))
                choices[capability.Id] = now;
        }

        result[QuestionChoices] = FormatChoices(choices);
        return Resolve(catalog, result);
    }

    /// <summary>
    /// Writes the capabilities into the design answers: the person's choice, else on when a chosen use case needs it,
    /// else the architecture's recommendation, else the answer already there. One the design cannot have is off; one
    /// another needs is on.
    /// </summary>
    public static Dictionary<string, string> Resolve(Catalog catalog, IReadOnlyDictionary<string, string> answers)
    {
        var result = new Dictionary<string, string>(answers, StringComparer.Ordinal);
        var architecture = Architecture(result);
        var choices = Choices(result);
        var useCases = LabAdvisor.CapabilitiesFor(LabAdvisor.Chosen(result));
        var on = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var capability in Capabilities)
        {
            on[capability.Id] = choices.TryGetValue(capability.Id, out var chosen)
                ? chosen
                : useCases.Contains(capability.Id) || (Recommended(catalog, architecture, capability.Id) ?? IsOn(capability.Id, result));
            if (Unavailable(capability.Id, result) is not null)
                on[capability.Id] = false;
        }

        if (on[Ocsp] || on[CrlAutomation] || on[DisasterResiliency] || on[VirtualSmartCard] || on[Nps] || on[KdcCheck] || LabHierarchies.Extras(result).Count > 0)
            on[Crl] = true;
        if (on[Tier0Hardening])
            on[Tier0] = true;

        result[DesignAnswers.QuestionRevocation] = on[Ocsp] ? "crl-ocsp" : on[Crl] ? "crl" : "none";
        result[DirectoryTarget.QuestionLayout] = on[ChildDomain] ? DirectoryTarget.LayoutChild : DirectoryTarget.LayoutSingle;
        result[DirectoryTarget.QuestionOption] = on[Tier0] ? DirectoryTarget.OptionTier0 : No;
        result[QuestionAudit] = on[CaAudit] ? Yes : No;
        result[QuestionCeremony] = on[KeyCeremony] ? Yes : No;
        result[QuestionHardening] = on[Tier0Hardening] ? Yes : No;
        result[QuestionJumpServer] = on[Tier0Jump] ? Yes : No;
        // A ceremony covers its key steps unless every step is chosen. A lab that turned its seals off keeps them off.
        var sealsOff = answers.GetValueOrDefault(QuestionCeremony) == Yes && answers.GetValueOrDefault(QuestionStepRatification) == No;
        result[QuestionStepRatification] = on[StepRatification] ? Yes : on[KeyCeremony] && !sealsOff ? LabSeals.KeySteps : No;
        result[QuestionRoles] = on[Roles] ? Yes : No;
        result[QuestionBackup] = on[Backup] ? Yes : No;
        result[QuestionAutoBackup] = on[AutoBackup] ? Yes : No;
        result[QuestionCrlAutomation] = on[CrlAutomation] ? Yes : No;
        result[QuestionPkiAlerts] = on[PkiAlerts] ? Yes : No;
        result[QuestionHsmSimulator] = on[HsmSimulator] ? Yes : No;
        // The simulator is the lab's hardware provider: Hardware with Utimaco's KSP, which holds RSA and ECDSA keys.
        if (on[HsmSimulator])
        {
            result[LabKeyStorage.Question] = LabKeyStorage.Custom;
            result[LabKeyStorage.QuestionName] = LabHsm.ProviderName;
            result[LabKeyStorage.QuestionApi] = LabKeyStorage.KspApi;
            result[LabKeyStorage.QuestionMlDsa] = No;
        }
        result[QuestionDisasterResiliency] = on[DisasterResiliency] ? Yes : No;
        result[QuestionNdes] = on[Ndes] ? Yes : No;
        result[QuestionCep] = on[Cep] ? Yes : No;
        result[QuestionBaseline] = on[Baseline] ? Yes : No;
        result[QuestionCodeSigning] = on[CodeSigning] ? Yes : No;
        result[QuestionVirtualSmartCard] = on[VirtualSmartCard] ? Yes : No;
        result[QuestionServerTls] = on[ServerTls] ? Yes : No;
        result[QuestionKeyArchival] = on[KeyArchival] ? Yes : No;
        result[QuestionNps] = on[Nps] ? Yes : No;
        result[QuestionKdcCheck] = on[KdcCheck] ? Yes : No;
        result[QuestionChoices] = FormatChoices(choices);
        if (LabHierarchies.AnyMlDsa(result) && result.GetValueOrDefault(DesignAnswers.QuestionOsVersion) == "2022")
            result[DesignAnswers.QuestionOsVersion] = "2025";
        if (on[Tier0] && string.IsNullOrWhiteSpace(result.GetValueOrDefault(DirectoryTarget.QuestionAdmin)))
            result[DirectoryTarget.QuestionAdmin] = "t0-admin";

        // A question a capability brings onto the page, such as the forest root name, starts at its lab default.
        // A default that depends on a capability follows it while the person has not typed their own: one domain is
        // corp.local, and with a child domain the servers join hq.corp.local under it.
        var newForest = result.GetValueOrDefault(JourneyPlanner.QuestionForest, JourneyPlanner.ForestNew) == JourneyPlanner.ForestNew;
        foreach (var question in catalog.Questions)
        {
            if (question.Section == Section || !CatalogInterpreter.IsVisible(question, result)
                || CatalogInterpreter.Default(question, result) is not { } fallback)
                continue;
            if (!result.TryGetValue(question.Id, out var current))
            {
                result[question.Id] = fallback;
                continue;
            }

            if (newForest && current != fallback && question.Defaults.Count > 0
                && CatalogInterpreter.Default(question, answers) != fallback
                && (current.Length == 0 || CatalogInterpreter.IsAnyDefault(question, current)))
                result[question.Id] = fallback;
        }

        return result;
    }

    /// <summary>
    /// Designs this version cannot generate. The design step lists them and cannot be recorded until they are gone,
    /// so no script is written for a combination that does not work.
    /// </summary>
    public static IReadOnlyList<string> Problems(IReadOnlyDictionary<string, string> answers) =>
        ProblemsBySection(answers).Select(problem => problem.Text).ToList();

    /// <summary>The same problems, each with the part of the guide that fixes it (<see cref="LabSetup"/>).</summary>
    public static IReadOnlyList<(string Section, string Text)> ProblemsBySection(IReadOnlyDictionary<string, string> answers)
    {
        var problems = new List<(string Section, string Text)>();
        var forest = answers.TryGetValue(JourneyPlanner.QuestionForest, out var mode) ? mode : null;
        var hierarchy = answers.TryGetValue(DesignAnswers.QuestionHierarchy, out var chosen) ? chosen : null;
        switch (JourneyPlanner.EffectiveHierarchy(hierarchy, forest))
        {
            case "ad-3":
                problems.Add((LabSetup.Hierarchy, "Policy 3-tier is planned: this version does not generate the policy CA. Choose another architecture, or a one- or two-tier hierarchy."));
                break;
            case "standalone-2":
                problems.Add((LabSetup.Hierarchy, forest == JourneyPlanner.ForestNone && hierarchy is not "standalone-2"
                    ? "Without Active Directory, a two-tier lab needs a standalone issuing CA, which this version does not generate. Use AD, or choose Single-tier."
                    : "A standalone two-tier hierarchy is planned: this version does not generate the standalone issuing CA. Choose another hierarchy."));
                break;
        }

        if (IsOn(Ocsp, answers) && Unavailable(Ocsp, answers) is { } why)
            problems.Add((LabSetup.Extras, "The Online Responder is on, but " + char.ToLowerInvariant(why[0]) + why[1..] + " Turn it off in the lab design."));
        if (answers.ContainsKey(LabSetup.ExistingDns))
            problems.AddRange(LabSetup.DirectoryErrors(answers).Select(text => (LabSetup.Domain, text)));
        problems.AddRange(LabCaChoices.Problems(answers).Select(text => (LabSetup.Protection, text)));
        if (LabKeyStorage.Problem(answers) is { } provider)
            problems.Add((LabSetup.Protection, provider));
        if (answers.TryGetValue(DesignAnswers.QuestionOsVersion, out var server) && server == "2022" && LabHierarchies.AnyMlDsa(answers))
            problems.Add((LabSetup.Keys, "Windows Server 2022 cannot host an ML-DSA CA. Choose Windows Server 2025."));
        return problems;
    }

    /// <summary>One line: the architecture, the CA key, and the capabilities that are on.</summary>
    public static string Describe(Catalog catalog, IReadOnlyDictionary<string, string> answers)
    {
        var parts = new List<string> { Title(Architecture(answers)) };
        var hierarchies = LabHierarchies.All(answers);
        parts.Add(hierarchies.Count > 1
            ? hierarchies.Count + " PKI hierarchies: " + string.Join(", ", hierarchies.Select(item => item.KeyAlgorithm + (item.IsPrimary ? " primary" : "")))
            : DesignAnswers.LabKeyAlgorithm(answers) ?? "no key family yet");
        var on = Status(catalog, answers).Where(item => item.On).Select(item => item.Capability.Title).ToList();
        parts.Add(on.Count == 0 ? "no optional capabilities" : string.Join(", ", on));
        return string.Join(" · ", parts);
    }

    /// <summary>
    /// Gives a lab saved before the designer the answers it now reads, keeping what it built. Hardened turned on CA
    /// auditing and the ceremony text on its own; those become answers. A capability that differs from what its
    /// architecture now recommends, such as the child domain Standard used to add, is kept as the person's choice.
    /// True when anything changed.
    /// </summary>
    public static bool Migrate(LabProject project, Catalog catalog, DateTimeOffset now)
    {
        var answers = DesignAnswers.Latest(project.Answers).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        if (answers.Count == 0)
            return false;
        // The answer keeps its date: the meaning did not change, so nothing recorded since needs another look.
        var merged = project.Answers.Where(answer => answer is { QuestionId: LabEnvironment.QuestionHosting, Value: LabEnvironment.EarlierBareMetal }).ToList();
        foreach (var answer in merged)
            answer.Value = LabEnvironment.HostingManual;
        if (merged.Count > 0)
            answers[LabEnvironment.QuestionHosting] = DesignAnswers.Value(project, LabEnvironment.QuestionHosting)!;
        if (answers.ContainsKey(QuestionChoices))
            return KeepEveryStep(project, answers, now) || merged.Count > 0;

        var architecture = Architecture(answers);
        var hardened = architecture == LabPresets.Hardened ? Yes : No;
        answers.TryAdd(QuestionAudit, hardened);
        answers.TryAdd(QuestionCeremony, hardened);
        if (WitnessedEveryStep(answers))
            answers[QuestionStepRatification] = Yes;
        var choices = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var capability in Capabilities)
        {
            if (Recommended(catalog, architecture, capability.Id) is { } recommended
                && IsOn(capability.Id, answers) != recommended
                && Unavailable(capability.Id, answers) is null)
                choices[capability.Id] = IsOn(capability.Id, answers);
        }

        answers[QuestionChoices] = FormatChoices(choices);
        foreach (var id in new[] { QuestionAudit, QuestionCeremony, QuestionChoices })
        {
            if (project.Answers.Any(answer => answer.QuestionId == id))
                continue;
            project.Answers.Add(new Answer { QuestionId = id, Value = answers[id], Provenance = Migrated, AnsweredAt = now });
        }

        // A kept capability that was only a lab default, such as the child domain layout, becomes the lab's own answer,
        // so the newer default cannot replace it when the lab opens.
        foreach (var id in choices.Keys.Select(QuestionFor).Distinct(StringComparer.Ordinal))
        {
            if (project.Answers.LastOrDefault(answer => answer.QuestionId == id) is { Provenance: DesignDefaults.Provenance } stale)
                project.Answers.Add(new Answer { QuestionId = id, Value = stale.Value, Provenance = Migrated, AnsweredAt = now });
        }

        return true;
    }

    /// <summary>True for a lab whose ceremony covers every step because that was the only scope when it was designed.</summary>
    private static bool WitnessedEveryStep(IReadOnlyDictionary<string, string> answers) =>
        answers.GetValueOrDefault(QuestionStepRatification) == Yes
        || (!answers.ContainsKey(QuestionStepRatification) && LabRatification.IsRequired(answers));

    /// <summary>
    /// Key steps became the scope of a new ceremony. A lab that already witnesses every step keeps doing so: its scope
    /// becomes the person's choice, so no later design change narrows it.
    /// </summary>
    private static bool KeepEveryStep(LabProject project, IReadOnlyDictionary<string, string> answers, DateTimeOffset now)
    {
        var choices = new Dictionary<string, bool>(Choices(answers), StringComparer.Ordinal);
        if (!WitnessedEveryStep(answers) || !choices.TryAdd(StepRatification, true))
            return false;
        project.Answers.Add(new Answer { QuestionId = QuestionChoices, Value = FormatChoices(choices), Provenance = Migrated, AnsweredAt = now });
        if (!answers.ContainsKey(QuestionStepRatification))
            project.Answers.Add(new Answer { QuestionId = QuestionStepRatification, Value = Yes, Provenance = Migrated, AnsweredAt = now });
        return true;
    }

    /// <summary>Provenance of an answer written when a lab saved before the designer is opened.</summary>
    public const string Migrated = "migrated";

    /// <summary>The design answer a capability is stored in.</summary>
    public static string QuestionFor(string capability) => capability switch
    {
        Crl or Ocsp => DesignAnswers.QuestionRevocation,
        ChildDomain => DirectoryTarget.QuestionLayout,
        Tier0 => DirectoryTarget.QuestionOption,
        CaAudit => QuestionAudit,
        KeyCeremony => QuestionCeremony,
        Tier0Hardening => QuestionHardening,
        Tier0Jump => QuestionJumpServer,
        StepRatification => QuestionStepRatification,
        Roles => QuestionRoles,
        Backup => QuestionBackup,
        AutoBackup => QuestionAutoBackup,
        CrlAutomation => QuestionCrlAutomation,
        PkiAlerts => QuestionPkiAlerts,
        HsmSimulator => QuestionHsmSimulator,
        DisasterResiliency => QuestionDisasterResiliency,
        Ndes => QuestionNdes,
        Cep => QuestionCep,
        Baseline => QuestionBaseline,
        CodeSigning => QuestionCodeSigning,
        VirtualSmartCard => QuestionVirtualSmartCard,
        ServerTls => QuestionServerTls,
        KeyArchival => QuestionKeyArchival,
        Nps => QuestionNps,
        KdcCheck => QuestionKdcCheck,
        _ => throw new ArgumentException("Unknown capability '" + capability + "'.", nameof(capability))
    };

    /// <summary>Questions the architecture or the capabilities own, so keeping an earlier answer does not apply.</summary>
    private static bool Owned(Catalog catalog, string id) =>
        id is DesignAnswers.QuestionHierarchy or JourneyPlanner.QuestionForest
        || catalog.Questions.FirstOrDefault(question => question.Id == id)?.Section == Section;
}
