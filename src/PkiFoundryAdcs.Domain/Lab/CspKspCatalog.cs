namespace PkiFoundryAdcs.Domain;

/// <summary>One CSP or KSP name from the published provider catalog.</summary>
public sealed record CspKspProvider(
    string Name,
    string Vendor,
    string Type,
    string Category,
    string Status,
    string UpdatedIn)
{
    public bool IsCurrent => string.Equals(Status, "Current", StringComparison.OrdinalIgnoreCase);

    public bool IsHsm => string.Equals(Category, "HSM", StringComparison.OrdinalIgnoreCase);

    public bool IsHardwareBacked => Category is "HSM" or "Smart Card" or "TPM";
}

/// <summary>
/// The published list of hardware CSP and KSP names. Microsoft software providers are classified in code.
/// A name in this catalog is hardware-backed. A name in neither place stays unrecognized.
/// </summary>
public static class CspKspCatalog
{
    public const string FileName = "csp-ksp-providers.csv";

    public const string Version = "0.25.0";

    private static readonly string[] SoftwareNames =
    [
        "Microsoft Software Key Storage Provider",
        "Microsoft Strong Cryptographic Provider",
        "Microsoft Enhanced Cryptographic Provider v1.0",
        "Microsoft Enhanced RSA and AES Cryptographic Provider",
        "Microsoft Base Cryptographic Provider v1.0",
        "Microsoft RSA SChannel Cryptographic Provider",
        "Microsoft DH SChannel Cryptographic Provider",
        "Microsoft Exchange Cryptographic Provider v1.0"
    ];

    public static IReadOnlyList<CspKspProvider> Providers { get; private set; } = [];

    public static bool IsLoaded => Providers.Count > 0;

    public static void Load(string csv)
    {
        var rows = new List<CspKspProvider>();
        foreach (var raw in csv.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("providerName,", StringComparison.Ordinal))
                continue;
            var parts = line.Split(',');
            if (parts.Length < 5)
                continue;
            rows.Add(new CspKspProvider(
                parts[0].Trim(),
                parts[1].Trim(),
                parts[2].Trim(),
                parts[3].Trim(),
                parts[4].Trim(),
                parts[^1].Trim()));
        }

        Providers = rows;
    }

    public static CspKspProvider? Find(string? providerName) =>
        string.IsNullOrWhiteSpace(providerName)
            ? null
            : Providers.FirstOrDefault(item => string.Equals(item.Name, providerName.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// software, quasi-hardware, custom (a catalog HSM), or unrecognized.
    /// Empty when the name is blank.
    /// </summary>
    public static string Classify(string? providerName)
    {
        if (string.IsNullOrWhiteSpace(providerName))
            return "";
        var name = providerName.Trim();
        if (SoftwareNames.Any(item => string.Equals(item, name, StringComparison.OrdinalIgnoreCase)))
            return LabKeyStorage.Software;
        var known = Find(name);
        if (known is not null)
            return known.IsHsm ? LabKeyStorage.Custom : LabKeyStorage.QuasiHardware;
        if (name.Contains("Platform Crypto Provider", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Smart Card Key Storage Provider", StringComparison.OrdinalIgnoreCase))
            return LabKeyStorage.QuasiHardware;
        return IsLoaded ? LabKeyStorage.Unrecognized : "";
    }

    /// <summary>Current HSM key storage providers, for the design picker.</summary>
    public static IReadOnlyList<CspKspProvider> CurrentHsmKsps() =>
        Providers.Where(item => item.IsHsm && item.IsCurrent && string.Equals(item.Type, "KSP", StringComparison.OrdinalIgnoreCase))
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>Current CryptoAPI CSPs. RSA CA keys can use these. ECDSA and ML-DSA cannot.</summary>
    public static IReadOnlyList<CspKspProvider> CurrentCsps() =>
        Providers.Where(item => item.IsCurrent && string.Equals(item.Type, "CSP", StringComparison.OrdinalIgnoreCase))
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
}
