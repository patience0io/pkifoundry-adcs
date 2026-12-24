namespace PkiFoundryAdcs.Domain;

/// <summary>One person the operator named on a ceremony sheet. Foundry did not see them.</summary>
public sealed class CeremonyPerson
{
    public required string Name { get; set; }

    /// <summary>operator, witness, auditor, custodian, or security-officer.</summary>
    public required string Role { get; set; }

    /// <summary>Optional team, organization, or identifier recorded by the operator.</summary>
    public string? Affiliation { get; set; }

    /// <summary>Optional operator-typed attestation note or sign-off time.</summary>
    public string? Attestation { get; set; }

    /// <summary>
    /// In a signing ceremony: the public certificate of the participant's ceremony key, base64 DER. The private key stays
    /// in the Windows key store where it was created, behind its password. Never a private key.
    /// </summary>
    public string? SigningCertificate { get; set; }
}

/// <summary>One line of a ceremony checklist, as the operator left it.</summary>
public sealed class CeremonyCheck
{
    public required string Id { get; set; }

    public required string Text { get; set; }

    public bool Done { get; set; }
}

/// <summary>
/// Metadata for one sealed envelope, tamper-evident bag, or hardware token controlled by a custodian.
/// Records identifiers, roles, seals, and storage locations only — never secret components, passwords, or keys.
/// </summary>
public sealed class CeremonyEnvelope
{
    /// <summary>Unique envelope or container identifier, such as ENV-ROOT-01.</summary>
    public required string EnvelopeId { get; set; }

    /// <summary>Logical component or share label, such as "Component 1 of 2" or "Share 1 of 3 (2-of-3)".</summary>
    public required string ComponentLabel { get; set; }

    /// <summary>Independent custodian responsible for this envelope or token.</summary>
    public required string Custodian { get; set; }

    /// <summary>Tamper-evident seal serial number, such as SEAL-849201.</summary>
    public string? SealId { get; set; }

    /// <summary>Distinct physical storage location, such as "Vault Safe B, Drawer 2".</summary>
    public string? StorageLocation { get; set; }

    /// <summary>Physical carrier, such as "Tamper-evident paper envelope" or "HSM operator smart card".</summary>
    public string? MediaType { get; set; }

    /// <summary>Operator-typed time when the envelope was sealed.</summary>
    public string? SealedAt { get; set; }

    /// <summary>Witness who observed sealing and verified the seal identifier.</summary>
    public string? Witness { get; set; }
}

/// <summary>One recorded chain-of-custody handoff for an envelope, transfer disk, or hardware token.</summary>
public sealed class CustodyTransfer
{
    /// <summary>Operator-typed date and time of the handoff.</summary>
    public required string At { get; set; }

    /// <summary>Envelope ID, seal ID, or media identifier transferred.</summary>
    public required string ItemId { get; set; }

    public required string FromPerson { get; set; }

    public required string ToPerson { get; set; }

    public string? Witness { get; set; }

    /// <summary>Seal check note, such as "SEAL-849201 intact" or "Re-sealed with SEAL-849350".</summary>
    public string? SealChecked { get; set; }

    public string? Location { get; set; }

    public string? Purpose { get; set; }
}

/// <summary>Documented physical security, storage arrangement, and facility controls for offline CA operations. Never holds combinations, PINs, or secrets.</summary>
public sealed class CeremonyPhysicalSecurity
{
    /// <summary>home-lab-none, shared-safe, envelopes-shared-safe, separate-safes, or separate-facilities.</summary>
    public string? StorageArrangement { get; set; }

    /// <summary>Selected facility control IDs (e.g., restricted-room, escort-required, dual-entry, cctv-or-log, rf-airgap-check, tamper-seals).</summary>
    public List<string> FacilityControls { get; set; } = [];

    /// <summary>Primary physical storage location or safe identifier (e.g., "Home lab safe" or "HQ Vault Room B, Safe 2").</summary>
    public string? PrimaryLocation { get; set; }

    /// <summary>Who holds physical keys/access and what access restrictions apply (never record combinations or PINs).</summary>
    public string? AccessRestrictions { get; set; }

    /// <summary>Optional physical security notes, custodian summary, or home-lab equivalence notes.</summary>
    public string? Notes { get; set; }
}

/// <summary>Metadata describing one physical storage arrangement and its procedural vs. enforced security boundary.</summary>
public sealed record StorageArrangementInfo(
    string Id,
    string Title,
    string ShortTitle,
    string Summary,
    string ProceduralVsEnforcedNote);

/// <summary>Metadata describing one optional physical facility control for key ceremonies.</summary>
public sealed record FacilityControlInfo(string Id, string Label, string Hint);

/// <summary>Documented recovery procedure and optional recovery exercise result. Never holds secret values.</summary>
public sealed class CeremonyRecovery
{
    /// <summary>How custodians assemble components, shares, or quorum tokens to recover or activate the key.</summary>
    public string? Procedure { get; set; }

    /// <summary>not-run, planned, passed, or failed.</summary>
    public string? ExerciseStatus { get; set; }

    /// <summary>Operator-typed date/time when the recovery exercise ran or is scheduled.</summary>
    public string? ExerciseDate { get; set; }

    /// <summary>Custodians and witnesses who participated in the recovery exercise.</summary>
    public string? ExerciseParticipants { get; set; }

    /// <summary>Seals broken during the exercise and replacement seal identifiers applied afterward.</summary>
    public string? SealsReplaced { get; set; }

    /// <summary>Observed exercise outcome, timing, or follow-up actions.</summary>
    public string? Outcome { get; set; }
}

/// <summary>Metadata describing an optional ceremony protection mode.</summary>
public sealed record CeremonyModeInfo(
    string Id,
    string Title,
    string ShortTitle,
    string Summary,
    string TechnicalReality,
    string DefaultMechanism,
    bool UsesEnvelopes,
    bool UsesQuorum,
    int SimplicityScore,
    int SecurityStrengthScore,
    string ParticipantsRequired,
    string HardwareRequirement);

/// <summary>Metadata describing how protection is enforced in practice.</summary>
public sealed record CeremonyMechanismInfo(
    string Id,
    string Title,
    string Summary,
    string WindowsAdcsReality);

/// <summary>One row of the educational comparison between key protection concepts.</summary>
public sealed record CeremonyConceptComparison(
    string Concept,
    string WhatItMeans,
    string SoftwareAdcsReality,
    string TypicalEnforcement);

/// <summary>
/// A ceremony sheet the operator filled in. It is operator-attested. Foundry does not fetch the transcript from the CA,
/// and it does not treat the sheet as proof that the commands ran.
/// </summary>
public sealed class Ceremony
{
    public required string Id { get; set; }

    /// <summary>root-key, issuing-sign, crl-sign, key-backup, and in a rehearsal sample-sign and sample-crl.</summary>
    public required string Kind { get; set; }

    public required string ModuleId { get; set; }

    /// <summary>single-operator, witnessed, dual-control, split-knowledge, or quorum. Null for sheets saved before 0.13.0.</summary>
    public string? ProtectionMode { get; set; }

    /// <summary>procedural-only, password-concatenation, threshold-secret-sharing, or hsm-quorum.</summary>
    public string? Mechanism { get; set; }

    /// <summary>Threshold M required for quorum recovery or activation (such as 2 in 2-of-3).</summary>
    public int? QuorumRequired { get; set; }

    /// <summary>Total components or shares N distributed across custodians (such as 3 in 2-of-3).</summary>
    public int? QuorumTotal { get; set; }

    public List<CeremonyPerson> People { get; set; } = [];

    /// <summary>The start the operator typed, kept as they typed it.</summary>
    public string? Started { get; set; }

    /// <summary>The end the operator typed, kept as they typed it.</summary>
    public string? Ended { get; set; }

    public List<CeremonyCheck> Checks { get; set; } = [];

    public string? Exceptions { get; set; }

    /// <summary>The transcript hash the operator copied from the CA. Foundry did not compute it.</summary>
    public string? TranscriptHash { get; set; }

    /// <summary>An optional file the operator imported, relative to the lab folder.</summary>
    public string? EvidencePath { get; set; }

    public string? EvidenceSha256 { get; set; }

    /// <summary>Metadata for sealed envelopes, bags, or tokens. Never holds actual secret components.</summary>
    public List<CeremonyEnvelope> Envelopes { get; set; } = [];

    /// <summary>Recorded chain-of-custody transfers for envelopes, transfer media, or tokens.</summary>
    public List<CustodyTransfer> CustodyTransfers { get; set; } = [];

    /// <summary>Documented recovery procedure and optional recovery exercise record.</summary>
    public CeremonyRecovery? Recovery { get; set; }

    /// <summary>Optional physical security, storage arrangement, and facility controls for offline CA operations.</summary>
    public CeremonyPhysicalSecurity? PhysicalSecurity { get; set; }

    public DateTimeOffset RecordedAt { get; set; }
}

/// <summary>The ceremony sheets, protection modes, custody records, and technical boundaries.</summary>
public static class LabCeremony
{
    public const string RootKey = "root-key";
    public const string IssuingSign = "issuing-sign";
    public const string CrlSign = "crl-sign";
    public const string KeyBackup = "key-backup";

    /// <summary>A rehearsal root signs a sample subordinate request.</summary>
    public const string SampleSign = "sample-sign";

    /// <summary>A rehearsal root revokes the sample certificate and signs a CRL.</summary>
    public const string SampleCrl = "sample-crl";

    /// <summary>Optional advanced design answer selecting the lab's default ceremony protection mode.</summary>
    public const string QuestionMode = "lab-ceremony-mode";

    public const string ModeSingleOperator = "single-operator";
    public const string ModeWitnessed = "witnessed";
    public const string ModeDualControl = "dual-control";
    public const string ModeSplitKnowledge = "split-knowledge";
    public const string ModeQuorum = "quorum";

    public const string MechanismProcedural = "procedural-only";
    public const string MechanismConcatenation = "password-concatenation";
    public const string MechanismThresholdSharing = "threshold-secret-sharing";
    public const string MechanismHsmQuorum = "hsm-quorum";

    public const string ExerciseNotRun = "not-run";
    public const string ExercisePlanned = "planned";
    public const string ExercisePassed = "passed";
    public const string ExerciseFailed = "failed";

    public const string StorageHomeLab = "home-lab-none";
    public const string StorageSharedSafe = "shared-safe";
    public const string StorageEnvelopesSharedSafe = "envelopes-shared-safe";
    public const string StorageSeparateSafes = "separate-safes";
    public const string StorageSeparateFacilities = "separate-facilities";

    public const string FacilityRestrictedRoom = "restricted-room";
    public const string FacilityEscortRequired = "escort-required";
    public const string FacilityDualEntry = "dual-entry";
    public const string FacilityCctvOrLog = "cctv-or-log";
    public const string FacilityRfAirgapCheck = "rf-airgap-check";
    public const string FacilityTamperSeals = "tamper-seals";

    public static readonly IReadOnlyList<StorageArrangementInfo> StorageArrangements =
    [
        new(StorageHomeLab,
            "Home / virtual lab (no physical safe, virtual media only)",
            "Home / virtual lab",
            "Offline Root VM and transfer disk live on a single lab host without physical safes. Appropriate for learning and rehearsal.",
            "Procedural rehearsal only: relies on host isolation and operator discipline rather than physical vault hardware."),
        new(StorageSharedSafe,
            "Shared lockbox or safe",
            "Shared lockbox / safe",
            "Offline CA backup media, transfer disk, or tokens are kept together in one locked container or safe.",
            "Basic physical deterrence: protects against casual theft, but anyone who can open the single lockbox can reach all stored items unless a dual-lock safe is enforced."),
        new(StorageEnvelopesSharedSafe,
            "Separate sealed envelopes in a shared safe",
            "Sealed envelopes in shared safe",
            "Each custodian's component or token is sealed in its own tamper-evident envelope inside one shared safe.",
            "Procedural tamper evidence: broken seals expose unauthorized access during audits, but physical co-location in one safe means a single safe compromise reaches every envelope."),
        new(StorageSeparateSafes,
            "Separate lockboxes or safes",
            "Separate lockboxes / safes",
            "Independent custodians store their sealed envelopes, backup media, or HSM cards in distinct safes with separate access controls.",
            "Physically separated custody: no single safe compromise exposes all components. Cryptographic M-of-N enforcement still requires an HSM or external threshold secret-sharing tool."),
        new(StorageSeparateFacilities,
            "Separate secure facilities / vaults",
            "Separate secure facilities",
            "Custodian components, offline Root media, and HSM quorum tokens are distributed across physically separate buildings or secure vault sites.",
            "Highest physical & disaster survivability: protects against both single-site physical compromise and facility disaster. Pair with HSM hardware quorum to enforce M-of-N cryptographically.")
    ];

    public static readonly IReadOnlyList<FacilityControlInfo> FacilityControlOptions =
    [
        new(FacilityRestrictedRoom, "Restricted-access ceremony room / locked area", "Badge, key, or locked room limits ceremony attendance to authorized participants."),
        new(FacilityEscortRequired, "Visitor / vendor escort & sign-in log", "Non-custodians or observers are escorted and logged in and out."),
        new(FacilityDualEntry, "Two-person room / safe entry (dual custody)", "Physical safe or ceremony area requires two authorized people to enter or unlock."),
        new(FacilityCctvOrLog, "Ceremony video recording or physical access log", "Physical room access and ceremony actions are recorded for independent audit."),
        new(FacilityRfAirgapCheck, "Air-gap & no-network physical verification", "Verified disconnected NICs / no wireless or unauthorized USB devices before key operations."),
        new(FacilityTamperSeals, "Tamper-evident bags & seal IDs verified", "Tamper-evident seals inspected before opening and replacement seal IDs logged afterward.")
    ];

    public static StorageArrangementInfo StorageArrangementInfoOf(string? id) =>
        StorageArrangements.FirstOrDefault(item => item.Id == id) ?? StorageArrangements[0];

    public static string DefaultStorageForMode(string? mode) => mode switch
    {
        ModeQuorum => StorageSeparateFacilities,
        ModeSplitKnowledge => StorageSeparateSafes,
        ModeDualControl => StorageEnvelopesSharedSafe,
        ModeWitnessed => StorageSharedSafe,
        _ => StorageHomeLab
    };

    public static string FacilityControlLabel(string id) =>
        FacilityControlOptions.FirstOrDefault(item => item.Id == id)?.Label ?? id;

    public const string NoSecretsNotice =
        "Record identifiers, roles, seal numbers, and storage locations only. Never type passwords, secret components, Shamir shares, PINs, or private key material into Foundry.";

    public const string RoleOperator = "operator";
    public const string RoleWitness = "witness";
    public const string RoleAuditor = "auditor";
    public const string RoleCustodian = "custodian";
    public const string RoleSecurityOfficer = "security-officer";

    public static readonly IReadOnlyList<string> Roles =
    [
        RoleOperator,
        RoleWitness,
        RoleAuditor,
        RoleCustodian,
        RoleSecurityOfficer
    ];

    public static readonly IReadOnlyList<(string Id, string Label)> ExerciseStatuses =
    [
        (ExerciseNotRun, "Not run"),
        (ExercisePlanned, "Planned"),
        (ExercisePassed, "Passed"),
        (ExerciseFailed, "Failed")
    ];

    public static readonly IReadOnlyList<CeremonyModeInfo> Modes =
    [
        new(ModeSingleOperator,
            "Standard single-operator ceremony",
            "Single-operator",
            "One operator performs and logs the ceremony steps for an ordinary or solo lab.",
            "Procedural logging only. Provides no separation of duties or multiperson control; appropriate for quick learning labs, not production root CAs.",
            MechanismProcedural,
            UsesEnvelopes: false,
            UsesQuorum: false,
            SimplicityScore: 5,
            SecurityStrengthScore: 1,
            ParticipantsRequired: "1 person",
            HardwareRequirement: "No extra hardware"),
        new(ModeWitnessed,
            "Witnessed ceremony",
            "Witnessed",
            "One operator runs the commands while an independent witness verifies each step, transcript, and hash.",
            "Procedural observation. A witness deters mistakes and unauthorized changes, but Windows and software AD CS do not enforce witness presence technically.",
            MechanismProcedural,
            UsesEnvelopes: false,
            UsesQuorum: false,
            SimplicityScore: 4,
            SecurityStrengthScore: 2,
            ParticipantsRequired: "2 people (Operator + Witness)",
            HardwareRequirement: "No extra hardware"),
        new(ModeDualControl,
            "Dual-control ceremony",
            "Dual control",
            "Two authorized individuals must be present and act together to access the CA, unlock media, or authorize key operations.",
            "Procedural and physical in software AD CS (for example, two-person safe or console access). Windows software KSP cannot cryptographically require two people to sign in simultaneously; hardware-enforced dual control requires an HSM.",
            MechanismProcedural,
            UsesEnvelopes: false,
            UsesQuorum: false,
            SimplicityScore: 3,
            SecurityStrengthScore: 3,
            ParticipantsRequired: "2+ people (Dual presence)",
            HardwareRequirement: "Optional dual-lock safe (HSM for hardware enforcement)"),
        new(ModeSplitKnowledge,
            "Split-knowledge secret custody",
            "Split knowledge",
            "Independent custodians each control a separate secret component, placed into separately sealed envelopes stored in distinct secure locations, so no single person knows the whole secret.",
            "Software AD CS Backup-CA and Restore-CA accept only one console password. In a software lab, custodians can practice N-of-N password-component concatenation at the console (every component is required; losing one prevents recovery), or use an external cryptographic secret-sharing tool. Windows and AD CS do not natively implement split knowledge.",
            MechanismConcatenation,
            UsesEnvelopes: true,
            UsesQuorum: false,
            SimplicityScore: 2,
            SecurityStrengthScore: 4,
            ParticipantsRequired: "2-3+ custodians (N-of-N)",
            HardwareRequirement: "Tamper-evident envelopes & separate safes"),
        new(ModeQuorum,
            "M-of-N quorum (such as 2-of-3)",
            "M-of-N quorum",
            "Any M of N independent custodians must cooperate to authorize key use or reconstruct a recovery secret, tolerating up to N minus M unavailable custodians.",
            "Software-based AD CS and Windows KSP do not natively support M-of-N quorum authorization or threshold secret sharing. True M-of-N requires either an HSM with native hardware quorum (operator cards or PED keys) or an external cryptographic threshold secret-sharing tool (such as Shamir's Secret Sharing) for backup passphrases. Simple password concatenation is strictly N-of-N and cannot provide a 2-of-3 threshold.",
            MechanismThresholdSharing,
            UsesEnvelopes: true,
            UsesQuorum: true,
            SimplicityScore: 1,
            SecurityStrengthScore: 5,
            ParticipantsRequired: "3+ custodians (e.g. 2-of-3)",
            HardwareRequirement: "HSM (native quorum) or external threshold tool")
    ];

    public static readonly IReadOnlyList<CeremonyMechanismInfo> Mechanisms =
    [
        new(MechanismProcedural,
            "Procedural and physical controls only",
            "Witness observation, sign-in logs, tamper-evident seals, and physical vault separation without cryptographic enforcement.",
            "Supported in any software lab as human and physical process; not technically enforced by Windows or AD CS."),
        new(MechanismConcatenation,
            "Password-component concatenation (N-of-N at console)",
            "Each custodian independently enters their own password segment into the same console prompt without viewing other segments, then seals their component separately.",
            "Usable with software AD CS Backup-CA and Restore-CA, but strictly N-of-N (all parts required, no threshold redundancy, partial length/entropy known per holder) and not enforced by Windows."),
        new(MechanismThresholdSharing,
            "External cryptographic threshold secret sharing (M-of-N)",
            "An external, audited cryptographic tool splits a backup passphrase into N mathematical shares where any M reconstruct it and M minus 1 reveal nothing (for example, Shamir's Secret Sharing).",
            "Not built into Windows or AD CS. Requires external cryptographic tooling outside Foundry; Windows still receives one reconstructed passphrase at Restore-CA."),
        new(MechanismHsmQuorum,
            "HSM-enforced M-of-N quorum authorization",
            "A hardware security module requires M of N physical operator cards, smart cards, or PED keys to activate or recover the CA private key inside hardware.",
            "Requires a real HSM and its custom Key Storage Provider. Never provided by Microsoft Software Key Storage Provider or a standard TPM.")
    ];

    /// <summary>Crisp five-way distinction required for accurate PKI ceremony education.</summary>
    public static readonly IReadOnlyList<CeremonyConceptComparison> ConceptComparisons =
    [
        new("Dual control",
            "Two authorized people must act together so neither can perform a sensitive action alone. Does not require dividing a secret.",
            "Procedural/physical only on software AD CS (two-person presence, dual-lock safe). Not cryptographically enforced by Windows software KSP.",
            "Two-person console access, dual-custody physical vault, or HSM dual-operator login."),
        new("Split knowledge",
            "A secret is divided so no single custodian possesses the complete secret; each custodian controls one component in a separately sealed envelope in a distinct location.",
            "Not natively enforced by Windows or AD CS. Can be practiced procedurally with separate sealed envelopes and distinct locations.",
            "Independent custodians, tamper-evident envelopes with seal IDs, separate secure storage."),
        new("Simple password-component concatenation",
            "Custodians each choose and enter one segment of a backup password (Part 1 + Part 2) at the console. Strictly N-of-N: losing any segment blocks recovery, and each holder knows part of the password.",
            "Works procedurally with AD CS Backup-CA / Restore-CA single-password prompts, but is not threshold secret sharing and provides zero M-of-N fault tolerance.",
            "Sequential masked console entry by independent custodians into one SecureString prompt."),
        new("Cryptographic threshold secret sharing",
            "Mathematical M-of-N scheme (such as Shamir's Secret Sharing) producing N shares where any M reconstruct the secret and fewer than M leak no information.",
            "Not built into Windows or AD CS. Requires an external cryptographic tool outside Foundry to split and reconstruct a backup passphrase.",
            "Audited offline threshold-sharing utility + N separately sealed custodian envelopes."),
        new("HSM-enforced quorum authorization",
            "Tamper-resistant hardware enforces M-of-N physical card or token presentation before the CA private key can be activated, signed with, or recovered.",
            "Requires an HSM and its vendor Key Storage Provider (custom KSP). Software-based AD CS and Microsoft Software KSP cannot provide HSM quorum.",
            "FIPS 140-3 Level 3 HSM with M-of-N operator card set / PED keys.")
    ];

    public static string? KindFor(string moduleId) => moduleId switch
    {
        "lab-ad-cs" or "lab-root-ca" or "lab-root-ca-2" or "lab-root-ca-3" => RootKey,
        "lab-enterprise-ca" or "lab-enterprise-ca-2" or "lab-enterprise-ca-3" => IssuingSign,
        "lab-ca-publishing" or "lab-ca-publishing-2" or "lab-ca-publishing-3" => CrlSign,
        "lab-ca-backup" => KeyBackup,
        LabRootCeremony.SignStep => SampleSign,
        LabRootCeremony.CrlStep => SampleCrl,
        _ => null
    };

    public static string Title(string kind) => kind switch
    {
        RootKey => "Root CA key generation",
        IssuingSign => "Issuing CA signing",
        CrlSign => "Offline CRL signing",
        KeyBackup => "CA key backup",
        SampleSign => "Subordinate CA signing",
        SampleCrl => "CRL signing",
        _ => kind
    };

    public static CeremonyModeInfo ModeInfo(string? mode) =>
        Modes.FirstOrDefault(item => item.Id == mode) ?? Modes.Single(item => item.Id == ModeWitnessed);

    public static CeremonyMechanismInfo MechanismInfo(string? mechanism) =>
        Mechanisms.FirstOrDefault(item => item.Id == mechanism) ?? Mechanisms.Single(item => item.Id == MechanismProcedural);

    public static string RoleLabel(string role) => role switch
    {
        "operator" => "Operator",
        "witness" => "Witness",
        "auditor" => "Auditor",
        "custodian" => "Custodian",
        "security-officer" => "Security officer",
        _ => role
    };

    public static string ExerciseStatusLabel(string? status) =>
        ExerciseStatuses.FirstOrDefault(item => item.Id == status).Label ?? "Not run";

    /// <summary>The default protection mode from the lab's design answers.</summary>
    public static string DesignMode(IReadOnlyDictionary<string, string> answers)
    {
        if (answers.TryGetValue(QuestionMode, out var value) && Modes.Any(item => item.Id == value))
            return value;
        return LabDesigner.Has(LabDesigner.KeyCeremony, answers) ? ModeWitnessed : ModeSingleOperator;
    }

    public static string DesignMode(LabProject project) => DesignMode(DesignAnswers.Latest(project.Answers));

    public static string EffectiveMode(Ceremony ceremony) =>
        Modes.Any(item => item.Id == ceremony.ProtectionMode) ? ceremony.ProtectionMode! : ModeWitnessed;

    public static string EffectiveMechanism(Ceremony ceremony)
    {
        if (Mechanisms.Any(item => item.Id == ceremony.Mechanism))
            return ceremony.Mechanism!;
        return ModeInfo(EffectiveMode(ceremony)).DefaultMechanism;
    }

    public static string DescribeMode(Ceremony ceremony)
    {
        var mode = EffectiveMode(ceremony);
        var info = ModeInfo(mode);
        if (mode == ModeQuorum && ceremony.QuorumRequired is > 0 && ceremony.QuorumTotal is > 0)
            return ceremony.QuorumRequired + "-of-" + ceremony.QuorumTotal + " quorum";
        if (mode == ModeSplitKnowledge && ceremony.QuorumTotal is > 1)
            return info.ShortTitle + " (" + ceremony.QuorumTotal + " components)";
        return info.ShortTitle;
    }

    public static IReadOnlyList<(string Id, string Text)> Checklist(string kind) => Checklist(kind, ModeWitnessed, null);

    public static IReadOnlyList<(string Id, string Text)> Checklist(string kind, string? protectionMode, string? mechanism = null)
    {
        var mode = Modes.Any(item => item.Id == protectionMode) ? protectionMode! : ModeWitnessed;
        var items = new List<(string Id, string Text)>();
        switch (kind)
        {
            case RootKey:
                if (mode == ModeSingleOperator)
                {
                    items.AddRange(
                    [
                        ("operator-logged", "The operator recorded start and end times for this single-operator lab ceremony."),
                        ("transcript", "The transcript was started before the CA was installed."),
                        ("hash", "The transcript hash was written down from the CA."),
                        ("sealed", "Any key backup was handled according to the lab procedure."),
                        ("stayed", "No copy of the private key or password was placed in Foundry.")
                    ]);
                }
                else
                {
                    items.AddRange(
                    [
                        ("present", "Two people were present for the key generation."),
                        ("read-aloud", "The witness read each command before it was pasted."),
                        ("transcript", "The transcript was started before the CA was installed."),
                        ("hash", "The transcript hash was written down from the CA."),
                        ("sealed", "Any key backup was sealed before anyone left."),
                        ("stayed", "No copy of the key left the room.")
                    ]);
                }

                break;
            case IssuingSign:
                items.AddRange(
                [
                    ("request", "The request file is the one this lab generated."),
                    ("signed", "The offline root signed that request."),
                    ("carried", "The issued certificate came back on the transfer disk."),
                    ("witness", mode == ModeSingleOperator ? "The single operator recorded the signing step." : "A witness saw the signing."),
                    ("time", "The sheet records when the root signed it."),
                    ("installed", "The issuing CA was installed from that certificate.")
                ]);
                break;
            case SampleSign:
                items.AddRange(
                [
                    ("request", "The request's SHA-256 matched the one written down before signing."),
                    ("name", "The name in the request was read aloud before the root signed it."),
                    ("signed", "The root signed that request and no other."),
                    ("checked", "The check confirmed a CA certificate with path length 0."),
                    ("witness", mode == ModeSingleOperator ? "The single operator recorded the signing step." : "A witness saw the signing."),
                    ("time", "The sheet records when the root signed it.")
                ]);
                break;
            case SampleCrl:
                items.AddRange(
                [
                    ("serial", "The serial number revoked is the sample certificate's."),
                    ("signed", "The root signed a new CRL."),
                    ("listed", "The CRL lists that serial number."),
                    ("dates", "The CRL's this-update and next-update dates were written down."),
                    ("hash", "The CRL's SHA-256 was written down."),
                    ("witness", mode == ModeSingleOperator ? "The single operator recorded the CRL signing." : "A witness saw the signing.")
                ]);
                break;
            case CrlSign:
                items.AddRange(
                [
                    ("online", "The root was brought online only to sign."),
                    ("signed", "The offline root signed the CRL."),
                    ("published", "The CRL was copied to the publication point."),
                    ("witness", mode == ModeSingleOperator ? "The single operator recorded the CRL signing." : "A witness saw the signing."),
                    ("time", "The publication time was written down."),
                    ("offline", "The root was taken offline again.")
                ]);
                break;
            case KeyBackup:
                items.AddRange(
                [
                    ("taken", "The backup was taken on the CA."),
                    ("password", "The password was typed at the console and was not stored."),
                    ("sealed", "The backup was sealed or copied to the transfer disk."),
                    ("custodian", "Custodian responsibility is named."),
                    ("restore", "The restore drill was run, or an exception says why not."),
                    ("left-out", "The backup file and secret components were not copied into this lab record.")
                ]);
                break;
            default:
                return [];
        }

        if (mode == ModeDualControl)
        {
            items.Add(("dual-presence", "Two authorized controllers remained present together throughout the sensitive operation."));
            items.Add(("dual-access", "Physical media, vault, or console access required both controllers; neither acted alone."));
        }
        else if (mode == ModeSplitKnowledge)
        {
            items.Add(("split-independent", "Each custodian created and entered their own secret component without exposing it to others."));
            items.Add(("split-envelopes", "Each component was sealed in its own tamper-evident envelope with a unique envelope and seal ID."));
            items.Add(("split-locations", "Sealed envelopes were routed to distinct secure storage locations with custody transfers logged."));
        }
        else if (mode == ModeQuorum)
        {
            items.Add(("quorum-boundary", mechanism == MechanismHsmQuorum
                ? "HSM quorum activation (M-of-N operator cards or PED keys) was confirmed on the custom HSM KSP."
                : "External M-of-N threshold secret sharing (not Windows native) was used and its boundary was noted."));
            items.Add(("quorum-shares", "All N shares or tokens were issued to independent custodians in separately sealed containers."));
            items.Add(("quorum-separation", "No single custodian or physical storage location holds M shares or tokens."));
            items.Add(("quorum-recovery", "The M-of-N recovery procedure is documented and a recovery exercise is recorded or scheduled."));
        }

        return items;
    }

    /// <summary>A starter recovery procedure text matched to the protection mode and mechanism.</summary>
    public static string DefaultRecoveryTemplate(string? protectionMode, string? mechanism, int? quorumRequired, int? quorumTotal)
    {
        var mode = Modes.Any(item => item.Id == protectionMode) ? protectionMode! : ModeWitnessed;
        var mech = Mechanisms.Any(item => item.Id == mechanism) ? mechanism! : ModeInfo(mode).DefaultMechanism;
        var m = quorumRequired ?? 2;
        var n = quorumTotal ?? (mode == ModeQuorum ? 3 : 2);
        return (mode, mech) switch
        {
            (ModeQuorum, MechanismHsmQuorum) =>
                "1. Convene at least " + m + " of " + n + " independent custodians plus a witness.\n"
                + "2. Retrieve sealed HSM operator cards or PED keys from distinct storage locations and verify every seal ID against the custody log.\n"
                + "3. Present the " + m + "-of-" + n + " quorum to the HSM to authorize CA key activation or recovery.\n"
                + "4. Verify CA service health and signing capability, then re-seal every card in new tamper-evident envelopes, record replacement seal IDs, and log return transfers.",
            (ModeQuorum, _) =>
                "1. Convene at least " + m + " of " + n + " independent custodians plus a witness, and retrieve the offline CA backup medium.\n"
                + "2. Verify tamper-evident seal IDs on each custodian's envelope before opening and log custody handoffs.\n"
                + "3. Reconstruct the backup passphrase on an offline, trusted workstation using the external M-of-N threshold secret-sharing tool (Windows/AD CS does not perform threshold reconstruction natively).\n"
                + "4. Enter the reconstructed passphrase at the Restore-CA console prompt without saving it to disk or Foundry.\n"
                + "5. Clear temporary memory/buffers, place shares into fresh sealed envelopes with new seal IDs, and return each envelope to its distinct storage location.",
            (ModeSplitKnowledge, _) =>
                "1. Convene all " + n + " independent custodians plus a witness, and retrieve the offline CA backup medium.\n"
                + "2. Verify every envelope's tamper-evident seal ID against this ceremony record before breaking seals.\n"
                + "3. At the Restore-CA console prompt, each custodian enters only their own secret component in agreed order without observing other components (N-of-N concatenation; every component is required).\n"
                + "4. Verify CA restoration, then seal each custodian's component into a new tamper-evident envelope with a new seal ID and log return transfers to distinct secure locations.",
            (ModeDualControl, _) =>
                "1. Both authorized controllers assemble at the secure location and verify backup media seal integrity.\n"
                + "2. Both controllers remain present while restoring or activating the CA and verifying the transcript hash.\n"
                + "3. Re-seal the backup medium, record the new seal ID, and log custody return.",
            _ =>
                "1. Retrieve the CA backup medium and verify its integrity.\n"
                + "2. Run Restore-CA at the CA console (with a witness present when required) and type the backup password without storing it.\n"
                + "3. Verify CertSvc starts and signs as expected, then return the backup medium to secure storage."
        };
    }

    /// <summary>
    /// Non-blocking educational and technical-accuracy advisories for a ceremony sheet.
    /// Flags mismatches between claimed protection modes and software AD CS capabilities, or custody separation gaps.
    /// </summary>
    public static IReadOnlyList<string> Advisories(Ceremony ceremony, IReadOnlyDictionary<string, string>? designAnswers = null, LabProject? project = null)
    {
        var list = new List<string>();
        var mode = EffectiveMode(ceremony);
        var mechanism = EffectiveMechanism(ceremony);
        var ksp = designAnswers is not null ? LabKeyStorage.Choice(designAnswers) : null;

        CaProvider? assigned = null;
        if (designAnswers != null && (LabCaChoices.HasProviders(designAnswers) || project != null && CaPreflight.Applies(project))
            && LabHierarchies.ByNumber(designAnswers, LabCa.Hierarchy(ceremony.ModuleId)) is { } h)
        {
            var issuer = ceremony.Kind == IssuingSign;
            assigned = HardenedLab.ProviderFor(designAnswers, project?.Hardened?.Design,
                new(h.Family, issuer ? CaTier.Issuing : CaTier.Root), issuer ? h.IssuingKeyAlgorithm : h.RootKeyAlgorithm);
            ksp = LabCaChoices.Mode(assigned);
        }
        if (mechanism == MechanismHsmQuorum && ksp is LabKeyStorage.Native or LabKeyStorage.Software or LabKeyStorage.QuasiHardware or LabKeyStorage.Tpm)
        {
            var provider = assigned?.Name ?? ksp switch
            {
                LabKeyStorage.QuasiHardware => "Software-then-hardware (Microsoft Software Key Storage Provider ceremony + Smart Card / vTPM)",
                LabKeyStorage.Tpm => "Microsoft Platform Crypto Provider (TPM)",
                _ => "Microsoft Software Key Storage Provider"
            };
            list.Add("Technical boundary: this lab uses " + provider + ", not a FIPS 140-3 HSM. Windows KSPs cannot enforce HSM M-of-N quorum authorization. Use this sheet to plan or rehearse HSM custody procedures, or switch the design to hardware (HSM).");
        }

        if (mode == ModeQuorum && mechanism == MechanismConcatenation)
        {
            list.Add("Technical boundary: simple password-component concatenation is strictly N-of-N (all parts required) and cannot implement a true M-of-N threshold such as 2-of-3. True M-of-N requires external cryptographic threshold secret sharing (for example, Shamir's Secret Sharing) or an HSM with native quorum.");
        }

        if (mode == ModeQuorum && mechanism == MechanismProcedural)
        {
            list.Add("Technical boundary: procedural controls alone do not cryptographically enforce an M-of-N threshold. Choose external cryptographic threshold secret sharing or HSM-enforced quorum to document the real enforcement mechanism.");
        }

        if (mode == ModeQuorum && ceremony.QuorumRequired is { } req && ceremony.QuorumTotal is { } total && req == total)
        {
            list.Add("Quorum note: " + req + "-of-" + total + " requires every custodian to be available (N-of-N). Consider M < N, such as 2-of-3, if you want resilience when one custodian or envelope is unavailable.");
        }

        if (mode is ModeSplitKnowledge or ModeQuorum && ceremony.Envelopes.Count > 0)
        {
            var duplicateCustodians = ceremony.Envelopes
                .Where(item => !string.IsNullOrWhiteSpace(item.Custodian))
                .GroupBy(item => item.Custodian.Trim(), StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Count() > 1)
                .Select(group => group.Key)
                .ToList();
            if (duplicateCustodians.Count > 0)
            {
                list.Add("Custody separation: " + string.Join(", ", duplicateCustodians) + " holds more than one sealed envelope. Independent custodians should each hold at most one component or share.");
            }

            var duplicateLocations = ceremony.Envelopes
                .Where(item => !string.IsNullOrWhiteSpace(item.StorageLocation))
                .GroupBy(item => item.StorageLocation!.Trim(), StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Count() > 1)
                .Select(group => group.Key)
                .ToList();
            if (duplicateLocations.Count > 0)
            {
                list.Add("Storage separation: multiple sealed envelopes share storage location '" + string.Join("', '", duplicateLocations) + "'. Store each component or share in a distinct secure location.");
            }

            if (ceremony.QuorumTotal is { } expectedTotal && ceremony.Envelopes.Count < expectedTotal)
            {
                list.Add("Envelope count: " + ceremony.Envelopes.Count + " of " + expectedTotal + " expected sealed envelopes are documented.");
            }
        }

        if (ceremony.PhysicalSecurity is { } phys)
        {
            if (mode is ModeSplitKnowledge or ModeQuorum && phys.StorageArrangement is StorageSharedSafe or StorageEnvelopesSharedSafe)
            {
                list.Add("Physical separation note: " + ModeInfo(mode).ShortTitle + " is paired with '"
                    + StorageArrangementInfoOf(phys.StorageArrangement).ShortTitle
                    + "'. Co-locating all shares or components in one safe gives procedural tamper evidence only. Use separate safes or separate facilities in production.");
            }

            if (mode == ModeDualControl && phys.StorageArrangement is not null and not StorageHomeLab
                && !phys.FacilityControls.Contains(FacilityDualEntry, StringComparer.OrdinalIgnoreCase))
            {
                list.Add("Physical dual control: consider enabling 'Two-person room / safe entry (dual custody)' under Facility Controls so physical safe access matches dual-control ceremony policy.");
            }
        }

        return list;
    }

    public static Ceremony? For(LabProject project, string moduleId)
    {
        var kind = KindFor(moduleId);
        return kind is null
            ? null
            : project.Ceremonies.LastOrDefault(item => item.ModuleId == moduleId && item.Kind == kind);
    }

    /// <summary>Saves the sheet for its step, replacing an earlier sheet of the same kind. Returns what is wrong with it.</summary>
    public static IReadOnlyList<string> Store(LabProject project, Ceremony ceremony, DateTimeOffset now)
    {
        if (KindFor(ceremony.ModuleId) != ceremony.Kind)
            return ["That step does not take this ceremony."];

        var errors = new List<string>();
        if (ceremony.ProtectionMode is { Length: > 0 } rawMode && Modes.All(item => item.Id != rawMode))
            errors.Add("Unknown ceremony protection mode '" + rawMode + "'.");
        if (ceremony.Mechanism is { Length: > 0 } rawMech && Mechanisms.All(item => item.Id != rawMech))
            errors.Add("Unknown ceremony enforcement mechanism '" + rawMech + "'.");

        var mode = ceremony.ProtectionMode is { Length: > 0 } ? ceremony.ProtectionMode : null;
        if (mode == ModeQuorum)
        {
            var req = ceremony.QuorumRequired ?? 2;
            var total = ceremony.QuorumTotal ?? 3;
            if (req < 2 || total < req || total > 15)
                errors.Add("Quorum M-of-N must satisfy 2 <= M <= N <= 15 (for example, 2-of-3).");
            ceremony.QuorumRequired = req;
            ceremony.QuorumTotal = total;
        }
        else if (mode == ModeSplitKnowledge)
        {
            var total = ceremony.QuorumTotal ?? 2;
            if (total < 2 || total > 15)
                errors.Add("Split-knowledge custody requires between 2 and 15 components.");
            ceremony.QuorumRequired = null;
            ceremony.QuorumTotal = total;
        }
        else
        {
            ceremony.QuorumRequired = null;
            ceremony.QuorumTotal = null;
        }

        var leakErrors = SecretLeakCheck(ceremony);
        errors.AddRange(leakErrors);
        if (errors.Count > 0)
            return errors;

        ceremony.ProtectionMode = mode;
        ceremony.Mechanism = Blank(ceremony.Mechanism);
        ceremony.People = (ceremony.People ?? [])
            .Where(person => !string.IsNullOrWhiteSpace(person.Name))
            .Select(person => new CeremonyPerson
            {
                Name = person.Name.Trim(),
                Role = string.IsNullOrWhiteSpace(person.Role) ? "operator" : person.Role.Trim(),
                Affiliation = Blank(person.Affiliation),
                Attestation = Blank(person.Attestation)
            })
            .ToList();
        ceremony.Envelopes = (ceremony.Envelopes ?? [])
            .Where(env => !string.IsNullOrWhiteSpace(env.EnvelopeId) || !string.IsNullOrWhiteSpace(env.Custodian) || !string.IsNullOrWhiteSpace(env.ComponentLabel))
            .Select((env, index) => new CeremonyEnvelope
            {
                EnvelopeId = Blank(env.EnvelopeId) ?? "ENV-" + (index + 1).ToString("D2", System.Globalization.CultureInfo.InvariantCulture),
                ComponentLabel = Blank(env.ComponentLabel) ?? "Component " + (index + 1),
                Custodian = Blank(env.Custodian) ?? "(unassigned)",
                SealId = Blank(env.SealId),
                StorageLocation = Blank(env.StorageLocation),
                MediaType = Blank(env.MediaType),
                SealedAt = Blank(env.SealedAt),
                Witness = Blank(env.Witness)
            })
            .ToList();
        ceremony.CustodyTransfers = (ceremony.CustodyTransfers ?? [])
            .Where(transfer => !string.IsNullOrWhiteSpace(transfer.ItemId) || !string.IsNullOrWhiteSpace(transfer.FromPerson) || !string.IsNullOrWhiteSpace(transfer.ToPerson))
            .Select(transfer => new CustodyTransfer
            {
                At = Blank(transfer.At) ?? LabJournal.Stamp(now) + " UTC",
                ItemId = Blank(transfer.ItemId) ?? "(item)",
                FromPerson = Blank(transfer.FromPerson) ?? "(unknown)",
                ToPerson = Blank(transfer.ToPerson) ?? "(unknown)",
                Witness = Blank(transfer.Witness),
                SealChecked = Blank(transfer.SealChecked),
                Location = Blank(transfer.Location),
                Purpose = Blank(transfer.Purpose)
            })
            .ToList();
        ceremony.Recovery = NormalizeRecovery(ceremony.Recovery);
        ceremony.PhysicalSecurity = NormalizePhysicalSecurity(ceremony.PhysicalSecurity);
        ceremony.Started = Blank(ceremony.Started);
        ceremony.Ended = Blank(ceremony.Ended);
        ceremony.Exceptions = Blank(ceremony.Exceptions);
        ceremony.TranscriptHash = Blank(ceremony.TranscriptHash)?.Replace(" ", "", StringComparison.Ordinal);
        ceremony.RecordedAt = now;
        ceremony.Id = ceremony.ModuleId + "-" + ceremony.Kind;
        project.Ceremonies.RemoveAll(item => item.ModuleId == ceremony.ModuleId && item.Kind == ceremony.Kind);
        project.Ceremonies.Add(ceremony);
        project.UpdatedAt = now;
        return [];
    }

    /// <summary>
    /// Refuses ceremony text that looks like pasted private key material or an explicit secret assignment.
    /// Foundry never stores passwords, secret components, shares, or private keys in ceremony records.
    /// </summary>
    public static IReadOnlyList<string> SecretLeakCheck(Ceremony ceremony)
    {
        var fields = new List<(string Label, string? Value)>
        {
            ("Exceptions", ceremony.Exceptions),
            ("Transcript hash", ceremony.TranscriptHash),
            ("Recovery procedure", ceremony.Recovery?.Procedure),
            ("Recovery outcome", ceremony.Recovery?.Outcome),
            ("Seals replaced", ceremony.Recovery?.SealsReplaced),
            ("Physical primary location", ceremony.PhysicalSecurity?.PrimaryLocation),
            ("Physical access restrictions", ceremony.PhysicalSecurity?.AccessRestrictions),
            ("Physical security notes", ceremony.PhysicalSecurity?.Notes)
        };
        foreach (var person in ceremony.People ?? [])
            fields.Add(("Participant " + person.Name, person.Attestation));
        foreach (var env in ceremony.Envelopes ?? [])
        {
            fields.Add(("Envelope " + env.EnvelopeId, env.ComponentLabel));
            fields.Add(("Envelope " + env.EnvelopeId + " location", env.StorageLocation));
            fields.Add(("Envelope " + env.EnvelopeId + " seal", env.SealId));
        }

        foreach (var transfer in ceremony.CustodyTransfers ?? [])
        {
            fields.Add(("Transfer " + transfer.ItemId, transfer.Purpose));
            fields.Add(("Transfer " + transfer.ItemId + " seal", transfer.SealChecked));
        }

        var errors = new List<string>();
        foreach (var (label, value) in fields)
        {
            if (string.IsNullOrWhiteSpace(value))
                continue;
            if (LooksLikeSecretMaterial(value))
                errors.Add(label + " looks like private key material or an inline password/secret assignment. Remove it: Foundry never stores passwords, secret components, shares, or private keys.");
        }

        return errors;
    }

    public static bool LooksLikeSecretMaterial(string text)
    {
        if (text.Contains("-----BEGIN", StringComparison.OrdinalIgnoreCase)
            && (text.Contains("PRIVATE KEY", StringComparison.OrdinalIgnoreCase)
                || text.Contains("PGP PRIVATE", StringComparison.OrdinalIgnoreCase)))
            return true;

        var markers = new[] { "password=", "passphrase=", "privatekey=", "private_key=", "private-key=", "secret_component=", "secret-component=", "shamir_share=", "shamir-share=" };
        foreach (var marker in markers)
        {
            var idx = text.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (idx >= 0 && idx + marker.Length < text.Length && !char.IsWhiteSpace(text[idx + marker.Length]))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Copies an operator-supplied file next to the step and records its hash. A key, password, or secret file is refused.
    /// The previous evidence file, when its hash differs, moves under history/.
    /// </summary>
    public static IReadOnlyList<string> KeepEvidence(LabProject project, string projectFilePath, Ceremony ceremony, string sourcePath, DateTimeOffset now)
    {
        if (LabRecordPackage.IsKeptOut(sourcePath))
            return ["That file looks like key material, a password, or a secret share. It stays out of the lab record."];
        if (!File.Exists(sourcePath))
            return ["That file is not there."];

        var folder = ProjectArtifacts.Folder(project, projectFilePath, ceremony.ModuleId);
        if (folder is null)
            return ["The lab file has no folder."];

        var safe = SafeName(Path.GetFileName(sourcePath));
        var ceremonyFolder = Path.Combine(folder, "ceremony");
        Directory.CreateDirectory(ceremonyFolder);
        var destination = Path.Combine(ceremonyFolder, safe);
        var relative = ProjectArtifacts.RelativeFolder(project, projectFilePath, ceremony.ModuleId) + "/ceremony/" + safe;
        var bytes = File.ReadAllBytes(sourcePath);
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        if (ceremony.EvidencePath is { Length: > 0 } earlier
            && !string.Equals(earlier, relative, StringComparison.OrdinalIgnoreCase)
            && ceremony.EvidenceSha256 is { Length: > 0 } earlierHash
            && !string.Equals(earlierHash, hash, StringComparison.OrdinalIgnoreCase))
        {
            var old = ProjectArtifacts.Resolve(projectFilePath, earlier);
            if (old is not null && File.Exists(old))
                ArtifactHistory.MoveAside(old, earlierHash);
        }

        File.WriteAllBytes(destination, bytes);
        ceremony.EvidencePath = relative;
        ceremony.EvidenceSha256 = hash;
        ceremony.RecordedAt = now;
        project.UpdatedAt = now;
        return [];
    }

    /// <summary>
    /// Writes a self-contained offline printable HTML packet (custody forms, cut-out sealed-envelope labels,
    /// chain-of-custody log, and recovery exercise worksheet) into the step's ceremony folder.
    /// </summary>
    public static string? SavePrintableForms(
        LabProject project,
        string projectFilePath,
        Ceremony ceremony,
        IReadOnlyList<PlannedModule> journey,
        DateTimeOffset now)
    {
        var folder = ProjectArtifacts.Folder(project, projectFilePath, ceremony.ModuleId);
        if (folder is null)
            return null;
        var ceremonyFolder = Path.Combine(folder, "ceremony");
        Directory.CreateDirectory(ceremonyFolder);
        var path = Path.Combine(ceremonyFolder, "ceremony-forms-" + SafeName(ceremony.Kind) + ".html");
        var html = CeremonyFormsHtml.Write(project, ceremony, journey, now);
        File.WriteAllText(path, html, new System.Text.UTF8Encoding(false));
        return path;
    }

    private static CeremonyRecovery? NormalizeRecovery(CeremonyRecovery? recovery)
    {
        if (recovery is null)
            return null;
        var procedure = Blank(recovery.Procedure);
        var status = Blank(recovery.ExerciseStatus);
        if (status is not null && ExerciseStatuses.All(item => item.Id != status))
            status = ExerciseNotRun;
        var date = Blank(recovery.ExerciseDate);
        var participants = Blank(recovery.ExerciseParticipants);
        var seals = Blank(recovery.SealsReplaced);
        var outcome = Blank(recovery.Outcome);
        if (procedure is null && date is null && participants is null && seals is null && outcome is null
            && (status is null || status == ExerciseNotRun))
            return null;
        return new CeremonyRecovery
        {
            Procedure = procedure,
            ExerciseStatus = status ?? ExerciseNotRun,
            ExerciseDate = date,
            ExerciseParticipants = participants,
            SealsReplaced = seals,
            Outcome = outcome
        };
    }

    private static CeremonyPhysicalSecurity? NormalizePhysicalSecurity(CeremonyPhysicalSecurity? phys)
    {
        if (phys is null)
            return null;
        var arrangement = Blank(phys.StorageArrangement);
        if (arrangement is not null && StorageArrangements.All(item => item.Id != arrangement))
            arrangement = StorageHomeLab;
        var controls = (phys.FacilityControls ?? [])
            .Where(id => FacilityControlOptions.Any(opt => opt.Id == id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var location = Blank(phys.PrimaryLocation);
        var access = Blank(phys.AccessRestrictions);
        var notes = Blank(phys.Notes);
        if (arrangement is null && controls.Count == 0 && location is null && access is null && notes is null)
            return null;
        return new CeremonyPhysicalSecurity
        {
            StorageArrangement = arrangement ?? StorageHomeLab,
            FacilityControls = controls,
            PrimaryLocation = location,
            AccessRestrictions = access,
            Notes = notes
        };
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string SafeName(string name)
    {
        var safe = new string(name.Select(ch => char.IsLetterOrDigit(ch) || ch is '.' or '-' or '_' ? ch : '_').ToArray());
        if (safe is "" or "." or "..")
            safe = "evidence";
        return safe.Length > 80 ? safe[..80] : safe;
    }
}
