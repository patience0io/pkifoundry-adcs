namespace PkiFoundryAdcs.Domain;

/// <summary>Metadata describing one CA private key protection model for visual selection cards and reports.</summary>
public sealed record KeyProtectionModeInfo(
    string Id,
    string Title,
    string ShortTitle,
    string Summary,
    string TechnicalReality,
    int SimplicityScore,
    int ExfiltrationResistanceScore,
    string HardwareRequirement,
    string PqcSupport,
    string OnlineCaRiskNote);

/// <summary>
/// The key storage model a CA key uses: Pure Software, Quasi-Hardware (a software key that a later
/// script archives and then binds to a smart card, or a vTPM provider check), or Pure Hardware.
/// Pure Hardware is a named HSM, or a vTPM, smart card, or YubiKey when the key is minted there.
/// Foundry never downloads or installs third-party providers, and it does not verify an HSM boundary.
/// </summary>
public static class LabKeyStorage
{
    public const string Question = "ca-ksp";

    public const string QuestionName = "ca-ksp-name";

    /// <summary>ksp (CNG, the default) or csp (legacy CryptoAPI, RSA CA keys only).</summary>
    public const string QuestionApi = "ca-crypto-api";

    public const string QuestionCspName = "ca-csp-name";

    public const string KspApi = "ksp";

    public const string CspApi = "csp";

    public const string DefaultRsaCsp = "Microsoft Enhanced RSA and AES Cryptographic Provider";

    public const string StrongRsaCsp = "Microsoft Strong Cryptographic Provider";

    public const string Software = "software";

    public const string QuasiHardware = "quasi-hardware";

    /// <summary>Legacy value retained for backward compatibility with saved labs; maps into the Quasi-Hardware tier.</summary>
    public const string Tpm = "tpm";

    public const string Custom = "custom";

    /// <summary>A key generated inside a vTPM, smart card, or YubiKey, rather than created in software and bound later.</summary>
    public const string Native = "native";

    /// <summary>A provider name the collector could not classify. It is not scored as software or as an HSM.</summary>
    public const string Unrecognized = "unrecognized";

    public const string SoftwareName = "Microsoft Software Key Storage Provider";

    public const string TpmName = "Microsoft Platform Crypto Provider";

    public const string SmartCardName = "Microsoft Smart Card Key Storage Provider";

    public const string AuthorCommentaryTitle = "Software vs. hardware keys";

    public const string OnHostTitle = "On the host";

    public const string OnHostBody = "Hardware stops the key being copied, but a signed-in admin can still use it. Limit who can sign in, and log what they do.";

    public const string OffHostTitle = "Off the host";

    public const string OffHostBody = "A software key can be copied and used elsewhere, leaving no trace on the CA. A hardware key cannot leave the device.";

    public const string OnlineTitle = "Online CA";

    public const string OnlineBody = "It is on the network and signs every day, so it is the most exposed key in the PKI. Hardware is worth it here.";

    public const string OfflineTitle = "Offline root";

    public const string OfflineBody = "Air-gapped, in strict custody, and used only in witnessed ceremonies, a software root key is less exposed than an online root on hardware.";

    public static readonly IReadOnlyList<KeyProtectionModeInfo> Modes =
    [
        new(Software,
            "Pure Software (Software KSP)",
            "Pure Software",
            "Generated and stored in Microsoft Software Key Storage Provider (DPAPI on disk). Simplest backup and recovery; relies on OS/Tier 0 hardening and offline physical custody.",
            "Private key material resides in DPAPI-encrypted files on disk and enters host memory when signing. Appropriate for learning labs or tightly governed air-gapped Offline Roots; carries off-host exfiltration exposure (-10 pt deduction) on network-reachable Online Issuing CAs.",
            SimplicityScore: 5,
            ExfiltrationResistanceScore: 1,
            HardwareRequirement: "No extra hardware",
            PqcSupport: "RSA, ECDSA, ML-DSA",
            OnlineCaRiskNote: "-10 pt Online Issuing CA exfiltration deduction"),

        new(QuasiHardware,
            "Quasi-Hardware (ceremony bind)",
            "Quasi-Hardware",
            "The CA key is created in software so it can be archived, then a later script tries to bind a classical key to a smart card or checks that a vTPM provider is listed.",
            "Path A writes a ceremony archive and then binds a classical key to a smart card or YubiKey. Path B only checks that Microsoft Platform Crypto Provider is listed. A Hyper-V vTPM key travels with the VM. ML-DSA keys stay in the software KSP and do not inherit this credit.",
            SimplicityScore: 3,
            ExfiltrationResistanceScore: 4,
            HardwareRequirement: "Hyper-V vTPM or Smart Card / YubiKey",
            PqcSupport: "RSA and ECDSA only. ML-DSA stays on the software KSP.",
            OnlineCaRiskNote: "Classical bind can earn 5/8 after the step is recorded. ML-DSA still takes the software-key deduction."),

        new(Custom,
            "Pure Hardware",
            "Pure Hardware",
            "The key is minted in the hardware: an HSM, or a vTPM, smart card, or YubiKey when the key is generated there. A software key that is later bound is Quasi-Hardware, one point lower.",
            "A named provider is scored only after it is recorded or imported. Foundry does not claim the key stayed out of host memory. Minting in the device is Pure Hardware. Binding a software key afterward is not.",
            SimplicityScore: 1,
            ExfiltrationResistanceScore: 5,
            HardwareRequirement: "A provider you install",
            PqcSupport: "Depends on the vendor provider",
            OnlineCaRiskNote: "Pure hardware can earn 8/8. A software key bound later is quasi-hardware and earns 5/8. The provider name is not a FIPS attestation.")
    ];

    private static readonly KeyProtectionModeInfo NativeMode = new(
        Native,
        "Pure Hardware (minted in the device)",
        "Minted in device",
        "The key is generated inside a vTPM, smart card, or YubiKey. A software key bound afterward is quasi-hardware, one point lower on an offline root.",
        "Foundry does not verify that the key never existed in software. An imported smart-card or TPM provider starts as quasi-hardware until this is chosen.",
        SimplicityScore: 2,
        ExfiltrationResistanceScore: 5,
        HardwareRequirement: "vTPM, smart card, or YubiKey",
        PqcSupport: "Depends on the device. ML-DSA usually stays on a software KSP.",
        OnlineCaRiskNote: "A key minted in the device can earn 8/8. Quasi-hardware is 5/8.");

    public static string Choice(IReadOnlyDictionary<string, string> answers) =>
        answers.TryGetValue(Question, out var value) && value is Software or QuasiHardware or Tpm or Custom or Native ? value : Software;

    /// <summary>Maps legacy "tpm" into the canonical "quasi-hardware" display/scoring tier.</summary>
    public static string CanonicalMode(string? mode) => mode switch
    {
        Custom => Custom,
        Native => Native,
        QuasiHardware or Tpm => QuasiHardware,
        Unrecognized => Unrecognized,
        _ => Software
    };

    public static bool IsCustom(IReadOnlyDictionary<string, string> answers) => Choice(answers) == Custom;

    public static bool IsQuasiHardware(IReadOnlyDictionary<string, string> answers) => Choice(answers) is QuasiHardware or Tpm;

    public static bool IsHardwareBacked(string? mode) => CanonicalMode(mode) is QuasiHardware or Custom or Native;

    /// <summary>Minted in hardware: a named HSM, or a vTPM, smart card, or YubiKey when the key is generated there.</summary>
    public static bool IsPureHardware(string? mode) => CanonicalMode(mode) is Custom or Native;

    public static KeyProtectionModeInfo ModeInfo(string? mode)
    {
        var canonical = CanonicalMode(mode);
        if (canonical == Native)
            return NativeMode;
        return Modes.FirstOrDefault(m => m.Id == canonical) ?? Modes[0];
    }

    /// <summary>
    /// The provider name the CA install scripts pass, or null when a custom name has not been typed.
    /// Quasi-Hardware installs initially in Software KSP (so the ceremony key backup can be archived offline)
    /// and then binds to Smart Card / vTPM via Protect-LabCaKeyInHardware.ps1; legacy "tpm" uses Platform Crypto Provider directly.
    /// </summary>
    public static string? Name(IReadOnlyDictionary<string, string> answers) => Choice(answers) switch
    {
        Tpm => TpmName,
        Custom => answers.TryGetValue(QuestionName, out var typed) && !string.IsNullOrWhiteSpace(typed) ? typed.Trim() : null,
        _ => SoftwareName
    };

    public static string? Name(LabProject project) => Name(DesignAnswers.Latest(project.Answers));

    public static string Api(IReadOnlyDictionary<string, string> answers) =>
        answers.TryGetValue(QuestionApi, out var value) && value == CspApi && HasRsa(answers) ? CspApi : KspApi;

    public static bool HasRsa(IReadOnlyDictionary<string, string> answers) =>
        LabHierarchies.All(answers).Any(item => item.Family == "rsa");

    /// <summary>The provider a CA key of this algorithm should be created in.</summary>
    public static string? NameFor(IReadOnlyDictionary<string, string> answers, string keyAlgorithm)
    {
        if (keyAlgorithm.StartsWith("RSA", StringComparison.Ordinal) && Api(answers) == CspApi)
        {
            if (answers.TryGetValue(QuestionCspName, out var csp) && !string.IsNullOrWhiteSpace(csp))
                return csp.Trim();
            return DefaultRsaCsp;
        }

        if (keyAlgorithm.StartsWith("ML-DSA", StringComparison.Ordinal) && Choice(answers) == Tpm)
            return SoftwareName;
        return Name(answers);
    }

    public static string? NameFor(LabProject project, string keyAlgorithm) =>
        NameFor(DesignAnswers.Latest(project.Answers), keyAlgorithm);

    /// <summary>Inbox RSA CSPs, then every current CSP in the published catalog.</summary>
    public static IReadOnlyList<string> RsaCspChoices()
    {
        var names = new List<string> { DefaultRsaCsp, StrongRsaCsp };
        names.AddRange(CspKspCatalog.CurrentCsps().Select(item => item.Name));
        return names.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Why this provider cannot be used with the chosen key, or null.</summary>
    public static string? Problem(IReadOnlyDictionary<string, string> answers)
    {
        if (Choice(answers) == Tpm && DesignAnswers.LabKeyAlgorithm(answers) is { } key && key.StartsWith("ML-DSA", StringComparison.Ordinal))
            return "The Microsoft Platform Crypto Provider cannot hold an ML-DSA CA key. Choose the Microsoft Software Key Storage Provider, Quasi-Hardware (for classical CAs), or a custom provider that lists ML-DSA.";
        if (IsCustom(answers) && Name(answers) is null)
            return "Type the KSP name from certutil -csplist. ML-DSA and ECDSA CA keys use that CNG provider.";
        return null;
    }
}
