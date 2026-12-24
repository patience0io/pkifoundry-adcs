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
/// The key storage model a CA key uses: Software, software-then-hardware (a software key that a later
/// script archives and then binds to a smart card, or a vTPM provider check), or hardware.
/// Hardware is a named HSM, or a vTPM, smart card, or YubiKey when the key is minted there.
/// Foundry never downloads or installs third-party providers, and it does not verify an HSM boundary.
/// </summary>
public static class LabKeyStorage
{
    public const string Question = "ca-ksp";

    public const string QuestionName = "ca-ksp-name";

    /// <summary>ksp (CNG, the default) or csp (legacy CryptoAPI, RSA CA keys only).</summary>
    public const string QuestionApi = "ca-crypto-api";

    public const string QuestionCspName = "ca-csp-name";

    /// <summary>Whether the named hardware provider holds ML-DSA keys through CNG: "yes" or "no" (the default).</summary>
    public const string QuestionMlDsa = "ca-ksp-mldsa";

    public const string KspApi = "ksp";

    public const string CspApi = "csp";

    public const string DefaultRsaCsp = "Microsoft Enhanced RSA and AES Cryptographic Provider";

    public const string StrongRsaCsp = "Microsoft Strong Cryptographic Provider";

    public const string Software = "software";

    public const string QuasiHardware = "quasi-hardware";

    /// <summary>Legacy value retained for backward compatibility with saved labs; maps into the software-then-hardware tier.</summary>
    public const string Tpm = "tpm";

    public const string Custom = "custom";

    /// <summary>A key generated inside a vTPM, smart card, or YubiKey, rather than created in software and bound later.</summary>
    public const string Native = "native";

    /// <summary>A provider name the collector could not classify. It is not scored as software or as an HSM.</summary>
    public const string Unrecognized = "unrecognized";

    public const string SoftwareName = "Microsoft Software Key Storage Provider";

    public const string TpmName = "Microsoft Platform Crypto Provider";

    public const string PlatformCryptoDisclaimer =
        "Keys minted in Microsoft Platform Crypto Provider (vTPM) are non-recoverable in the event of VM or hardware failure. "
        + "This works well for highly redundant or authentication-only CAs (re-issued from an Offline Root); choose software-then-hardware "
        + "(archived ceremony backup + Smart Card / vSC) or a clusterable HSM if you require private-key recovery.";

    public static bool IsPlatformCrypto(IReadOnlyDictionary<string, string> answers) =>
        string.Equals(Name(answers), TpmName, StringComparison.OrdinalIgnoreCase);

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
            "Software (software KSP)",
            "Software",
            "Generated and stored in Microsoft Software Key Storage Provider (DPAPI on disk). Simplest backup and recovery; relies on OS/Tier 0 hardening and offline physical custody.",
            "Private key material resides in DPAPI-encrypted files on disk and enters host memory when signing. It suits a learning lab, or an offline root in strict custody. On an online issuing CA, anyone who controls the server can copy the key and use it elsewhere.",
            SimplicityScore: 5,
            ExfiltrationResistanceScore: 1,
            HardwareRequirement: "No extra hardware",
            PqcSupport: "RSA, ECDSA, ML-DSA",
            OnlineCaRiskNote: "On an online CA, this key can be copied and used elsewhere."),

        new(QuasiHardware,
            "Software-then-hardware (ceremony bind)",
            "Software, then hardware",
            "The CA key is created in software so it can be archived, then a later script tries to bind a classical key to a smart card or checks that a vTPM provider is listed.",
            "Path A writes a ceremony archive and then binds a classical key to a smart card or YubiKey. Path B only checks that Microsoft Platform Crypto Provider is listed. A Hyper-V vTPM key travels with the VM. ML-DSA keys stay in the software KSP and do not inherit this credit.",
            SimplicityScore: 3,
            ExfiltrationResistanceScore: 4,
            HardwareRequirement: "Hyper-V vTPM or Smart Card / YubiKey",
            PqcSupport: "RSA and ECDSA only. ML-DSA stays on the software KSP.",
            OnlineCaRiskNote: "The key existed in software first. ML-DSA keys stay in software."),

        new(Custom,
            "Hardware",
            "Hardware",
            "The key is minted in the hardware: an HSM, or a vTPM, smart card, or YubiKey when the key is generated there. A software key that is later bound is software-then-hardware, one point lower.",
            "A named provider is scored only after it is recorded or imported. Foundry does not claim the key stayed out of host memory. Minting in the device is hardware. Binding a software key afterward is not.",
            SimplicityScore: 1,
            ExfiltrationResistanceScore: 5,
            HardwareRequirement: "A provider you install",
            PqcSupport: "RSA and ECDSA. ML-DSA only when the provider is marked as holding it; otherwise ML-DSA stays on the software KSP.",
            OnlineCaRiskNote: "The strongest choice for an online CA. A provider name does not prove FIPS validation.")
    ];

    private static readonly KeyProtectionModeInfo NativeMode = new(
        Native,
        "Hardware (created in the device)",
        "Minted in device",
        "The key is generated inside a vTPM, smart card, or YubiKey. A software key bound afterward is software-then-hardware, one point lower on an offline root.",
        "Foundry does not verify that the key never existed in software. An imported smart-card or TPM provider starts as software-then-hardware until this is chosen.",
        SimplicityScore: 2,
        ExfiltrationResistanceScore: 5,
        HardwareRequirement: "vTPM, smart card, or YubiKey",
        PqcSupport: "Depends on the device. ML-DSA usually stays on a software KSP.",
        OnlineCaRiskNote: "Strong for an online CA. Foundry does not check where the key was created.");

    public static string Choice(IReadOnlyDictionary<string, string> answers) =>
        LabHsm.IsOn(answers) ? Custom
        : answers.TryGetValue(Question, out var value) && value is Software or QuasiHardware or Tpm or Custom or Native ? value : Software;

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
    /// Software-then-hardware installs initially in Software KSP (so the ceremony key backup can be archived offline)
    /// and then binds to Smart Card / vTPM via Protect-LabCaKeyInHardware.ps1; legacy "tpm" uses Platform Crypto Provider directly.
    /// </summary>
    public static string? Name(IReadOnlyDictionary<string, string> answers) => Choice(answers) switch
    {
        Tpm => TpmName,
        Custom when LabHsm.IsOn(answers) => LabHsm.ProviderName,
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
        // A named hardware provider holds an ML-DSA CA key only when it is marked as holding ML-DSA. Few HSM providers do
        // through CNG; Utimaco's documents RSA and ECDSA only.
        if (keyAlgorithm.StartsWith("ML-DSA", StringComparison.Ordinal) && Choice(answers) == Custom && !HoldsMlDsa(answers))
            return SoftwareName;
        return Name(answers);
    }

    /// <summary>Whether the named hardware provider is marked as holding ML-DSA keys, and its vendor does not document otherwise.</summary>
    public static bool HoldsMlDsa(IReadOnlyDictionary<string, string> answers) =>
        Choice(answers) == Custom
        && answers.TryGetValue(QuestionMlDsa, out var value) && value == "yes"
        && !LabHsm.LacksMlDsa(Name(answers));

    /// <summary>
    /// With a named hardware provider that does not hold ML-DSA, the ML-DSA CA keys stay in the Microsoft Software Key
    /// Storage Provider. The sentence that says so on the design page and in the lab record, or null when none do.
    /// </summary>
    public static string? MlDsaInSoftwareNote(IReadOnlyDictionary<string, string> answers)
    {
        if (Choice(answers) != Custom || HoldsMlDsa(answers) || !LabHierarchies.All(answers).Any(item => item.IsMlDsa))
            return null;
        var provider = Name(answers) ?? "the named provider";
        var onlyMlDsa = LabHierarchies.All(answers).All(item => item.IsMlDsa);
        return "The ML-DSA CA keys stay in the " + SoftwareName + ": " + provider
            + (LabHsm.LacksMlDsa(provider) ? " holds RSA and ECDSA keys only." : " is not marked as holding ML-DSA keys.")
            + (onlyMlDsa
                ? " Every hierarchy here is ML-DSA, so no CA key is in hardware, and the lab scores them as software keys. Mark the provider if its vendor documents ML-DSA in its KSP."
                : " The RSA and ECDSA CA keys use " + provider + ".");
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

    /// <summary>
    /// The providers a name box offers, in the order they are listed: for the hardware name, every catalog KSP and
    /// then every catalog CSP (current before legacy); for the RSA CSP name, the inbox RSA CSPs and then the catalog CSPs.
    /// </summary>
    public static IReadOnlyList<CspKspProvider> ProviderChoices(string questionId)
    {
        static int Rank(CspKspProvider item) =>
            (IsCsp(item) ? 2 : 0) + (item.IsCurrent ? 0 : 1);
        if (questionId == QuestionCspName)
        {
            var inbox = new[] { DefaultRsaCsp, StrongRsaCsp }
                .Select(name => new CspKspProvider(name, "Microsoft", "CSP", "Software", "Current", ""));
            return inbox
                .Concat(CspKspCatalog.Providers.Where(IsCsp).OrderBy(item => item.IsCurrent ? 0 : 1).ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase))
                .DistinctBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        return CspKspCatalog.Providers
            .OrderBy(Rank)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static bool IsCsp(CspKspProvider provider) => string.Equals(provider.Type, "CSP", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Providers whose name or vendor holds every word typed, such as "nshield", "entrust ksp", or "yubi". Blank text
    /// returns them all.
    /// </summary>
    public static IReadOnlyList<CspKspProvider> SearchProviders(IReadOnlyList<CspKspProvider> choices, string? text)
    {
        var words = (text ?? "").Split([' ', '\t', ',', '(', ')', '/'], StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
            return choices;
        return choices
            .Where(item => words.All(word =>
                item.Name.Contains(word, StringComparison.OrdinalIgnoreCase)
                || item.Vendor.Contains(word, StringComparison.OrdinalIgnoreCase)
                || string.Equals(item.Type, word, StringComparison.OrdinalIgnoreCase)
                || item.Category.Contains(word, StringComparison.OrdinalIgnoreCase)))
            .ToList();
    }

    /// <summary>One line for a provider in a list: vendor, type, and what the type means for the key families.</summary>
    public static string Describe(CspKspProvider provider) =>
        provider.Vendor
        + " · " + provider.Type + (provider.Category is "" or "Software" ? "" : " · " + provider.Category)
        + (provider.IsCurrent ? "" : " · legacy")
        + (IsCsp(provider) ? " · RSA only" : "");

    /// <summary>
    /// What the typed provider name means, for the line under a name box: the catalog entry it matches, a warning that a
    /// CSP holds RSA keys only, or that the name is not in the catalog and is used as typed. Null for a blank box.
    /// </summary>
    public static string? NameNote(IReadOnlyDictionary<string, string> answers, string questionId, string? typed)
    {
        if (questionId == QuestionName && LabHsm.IsOn(answers))
            return "Set by the Enterprise HSM simulator: " + LabHsm.ProviderName + " holds the RSA and ECDSA CA keys. Turn the simulator off under Customize lab to name another provider."
                + (MlDsaInSoftwareNote(answers) is not null ? " The ML-DSA CA keys stay in the " + SoftwareName + "." : "");
        if (string.IsNullOrWhiteSpace(typed))
            return null;
        var name = typed.Trim();
        var known = ProviderChoices(questionId).FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
        if (known is null)
            return "Not in provider catalog " + CspKspCatalog.Version + ". Foundry uses the name as typed; certutil -csplist on each CA must list it exactly.";
        var note = "Catalog " + CspKspCatalog.Version + ": " + Describe(known) + ".";
        if (questionId == QuestionName && IsCsp(known))
        {
            var other = LabHierarchies.All(answers).Where(item => item.Family != "rsa").Select(item => item.FamilyTitle).ToList();
            note += other.Count > 0
                ? " A CryptoAPI CSP holds RSA keys only, so the " + string.Join(" and ", other) + " CA keys cannot use it. Choose a KSP."
                : " A CryptoAPI CSP holds RSA keys only. A KSP (CNG) also covers ECDSA and ML-DSA.";
            if (VendorKsp(known) is { } ksp)
                note += " " + known.Vendor + " also lists " + ksp.Name + ".";
        }

        if (questionId == QuestionName && MlDsaInSoftwareNote(answers) is { } software)
            note += " " + software;
        return note;
    }

    /// <summary>A current KSP from the same vendor as a CSP, to suggest in its place.</summary>
    private static CspKspProvider? VendorKsp(CspKspProvider csp) =>
        CspKspCatalog.Providers.FirstOrDefault(item =>
            !IsCsp(item) && item.IsCurrent && string.Equals(item.Vendor, csp.Vendor, StringComparison.OrdinalIgnoreCase));

    /// <summary>The key algorithm of one CA in the design: a root's or an issuing CA's, by machine key. Null for any other machine.</summary>
    public static string? AlgorithmFor(IReadOnlyDictionary<string, string> answers, string machineKey)
    {
        foreach (var hierarchy in LabHierarchies.All(answers))
        {
            if (machineKey == hierarchy.RootKey)
                return hierarchy.RootKeyAlgorithm;
            if (machineKey == hierarchy.IssuingKey)
                return hierarchy.IssuingKeyAlgorithm;
        }

        return null;
    }

    /// <summary>
    /// A Microsoft software provider that ships with Windows Server, such as the Microsoft Software Key Storage Provider.
    /// It is always there, so there is nothing to confirm. The Platform Crypto Provider and the smart card providers
    /// ship with Windows too, but they depend on a TPM or a card, so they are not counted here.
    /// </summary>
    public static bool IsBuiltInSoftware(string? provider) => CspKspCatalog.Classify(provider) == Software;

    /// <summary>The CNG curve name certutil reports for an ECDSA key algorithm, such as nistP384 for ECDSA-P384. Null for another algorithm.</summary>
    public static string? CurveName(string algorithm) => algorithm switch
    {
        "ECDSA-P256" => "nistP256",
        "ECDSA-P384" => "nistP384",
        "ECDSA-P521" => "nistP521",
        _ => null
    };

    // Readiness v5 can return only one family. Missing limits are inconclusive.
    public static bool? TpmSupport(string algorithm, TpmFacts? tpm)
    {
        if (algorithm.StartsWith("ML-DSA-", StringComparison.Ordinal))
            return false;
        if (tpm is not { Available: true })
            return null;
        if (algorithm.StartsWith("RSA-", StringComparison.Ordinal) && int.TryParse(algorithm[4..], out var bits))
            return tpm.RsaMaxBits is > 0 ? bits <= tpm.RsaMaxBits.Value : null;
        return CurveName(algorithm) is { } curve && tpm.EccCurves is { Count: > 0 } curves
            ? curves.Contains(curve, StringComparer.OrdinalIgnoreCase) : null;
    }

    public static string TpmMismatch(string host, string algorithm, TpmFacts? tpm) =>
        host + " cannot use " + algorithm + " with the Microsoft Platform Crypto Provider. "
        + (tpm is { Available: true } ? "Readiness reported " + TpmLimits(tpm) + ". " : "")
        + "The CA install would fail. Choose a compatible provider or a key allowed by the workload, policy and signing lifetime.";

    /// <summary>The limits in words, such as "RSA keys up to 2048 bits and the ECDSA curves nistP256, nistP384".</summary>
    public static string TpmLimits(TpmFacts tpm) =>
        (tpm.RsaMaxBits is > 0 ? "RSA keys up to " + tpm.RsaMaxBits + " bits" : "an unknown RSA limit")
        + (tpm.EccCurves is { Count: > 0 } curves ? " and the ECDSA curves " + string.Join(", ", curves) : " and unknown ECDSA curves");

    /// <summary>Why this provider cannot be used with the chosen key, or null.</summary>
    public static string? Problem(IReadOnlyDictionary<string, string> answers)
    {
        if (Choice(answers) == Tpm && DesignAnswers.LabKeyAlgorithm(answers) is { } key && key.StartsWith("ML-DSA", StringComparison.Ordinal))
            return "The Microsoft Platform Crypto Provider cannot hold an ML-DSA CA key. Choose the Microsoft Software Key Storage Provider, software-then-hardware (for classical CAs), or a custom provider that lists ML-DSA.";
        if (IsCustom(answers) && Name(answers) is null)
            return "Type the KSP name from certutil -csplist. ECDSA CA keys use that CNG provider, and ML-DSA CA keys too when you mark that it holds them.";
        if (IsCustom(answers) && answers.TryGetValue(QuestionMlDsa, out var mlDsa) && mlDsa == "yes" && LabHsm.LacksMlDsa(Name(answers)))
            return Name(answers) + " holds RSA and ECDSA keys only, so it cannot hold an ML-DSA CA key. Answer No to whether it holds ML-DSA keys; the ML-DSA CA keys then stay in the " + SoftwareName + ".";
        if (IsCustom(answers) && CspKspCatalog.Find(Name(answers)) is { } named && IsCsp(named)
            && LabHierarchies.All(answers).Where(item => item.Family != "rsa").Select(item => item.FamilyTitle).ToList() is { Count: > 0 } other)
            return named.Name + " is a CryptoAPI CSP, which holds RSA keys only. The " + string.Join(" and ", other) + " CA keys need a KSP (CNG): choose one in Hardware key storage provider.";
        return null;
    }
}
