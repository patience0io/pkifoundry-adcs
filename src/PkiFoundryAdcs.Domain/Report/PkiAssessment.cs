using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

namespace PkiFoundryAdcs.Domain;

/// <summary>Tri-state response for PKI assessment controls so unknown controls stay visible as verification telemetry.</summary>
public enum AssessAnswer
{
    Yes,
    No,
    Unsure
}

/// <summary>Operator-triaged lifecycle disposition of a CA certificate published in Active Directory.</summary>
public enum CaLifecycleStatus
{
    ActiveProduction,
    LegacyMigrating,
    DecommissionedStillTrusted,
    Unsure
}

/// <summary>An Enterprise Issuing CA discovered from Active Directory or inspected directly on the CA host.</summary>
public sealed record DiscoveredCaInfo(
    string CaName,
    string DnsHostName,
    string Algorithm,
    int ValidityYears,
    bool IsSelfSigned,
    bool LocalInspected);

/// <summary>
/// A CA certificate published in Active Directory Public Key Services
/// (TrustedRoot, NTAuth, IssuingCa, or AIA) with cryptographic risk flags and operator lifecycle triage.
/// </summary>
public sealed class AdTrustEntry
{
    public string Store { get; set; } = "IssuingCa";
    public string CaName { get; set; } = "";
    public string DnsHostName { get; set; } = "";
    public string Thumbprint { get; set; } = "";
    public string Algorithm { get; set; } = "Unknown";
    public string SignatureHash { get; set; } = "";
    public string NotBeforeUtc { get; set; } = "";
    public string NotAfterUtc { get; set; } = "";
    public int ValidityYears { get; set; }
    public bool IsSelfSigned { get; set; }
    public bool IsExpired { get; set; }
    public bool IsSha1 { get; set; }
    public bool IsWeakKey { get; set; }
    public int PublishedTemplateCount { get; set; }
    public CaLifecycleStatus LifecycleStatus { get; set; } = CaLifecycleStatus.ActiveProduction;
    public bool LocalInspected { get; set; }

    /// <summary>Per-CA key storage classification: "" (Unsure), "software", "quasi-hardware", "native" (minted in a vTPM, smart card, or YubiKey), or "custom" (named HSM).</summary>
    public string KspMode { get; set; } = "";

    /// <summary>Exact CSP/KSP provider string discovered from CertSvc\Configuration\&lt;CA&gt;\CSP\Provider (when inspected locally).</summary>
    public string KspProvider { get; set; } = "";

    /// <summary>True when KspMode / KspProvider was observed directly via -Scope LocalCa or -Scope RootAudit.</summary>
    public bool KspObserved { get; set; }

    public bool IsRootCa => IsSelfSigned || string.Equals(Store, "TrustedRoot", StringComparison.OrdinalIgnoreCase);

    public bool IsMlDsa => Algorithm.StartsWith("ML-DSA", StringComparison.OrdinalIgnoreCase);

    public bool IsClassical => Algorithm.StartsWith("RSA", StringComparison.OrdinalIgnoreCase)
        || Algorithm.StartsWith("ECDSA", StringComparison.OrdinalIgnoreCase);

    public int? NotAfterYear =>
        !string.IsNullOrWhiteSpace(NotAfterUtc) && NotAfterUtc.Length >= 4
        && int.TryParse(NotAfterUtc[..4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var yr)
            ? yr
            : null;

    public bool ExceedsRsa2048Deadline =>
        !IsExpired && string.Equals(Algorithm, "RSA-2048", StringComparison.OrdinalIgnoreCase) && NotAfterYear is > 2030;

    public bool ExceedsCnsa2035Deadline =>
        !IsExpired && IsClassical && NotAfterYear is > 2035;

    public string ValidityRangeDisplay
    {
        get
        {
            var yearsPart = ValidityYears > 0 ? $" ({ValidityYears}y)" : "";
            if (!string.IsNullOrWhiteSpace(NotBeforeUtc) && !string.IsNullOrWhiteSpace(NotAfterUtc))
                return $"{NotBeforeUtc} \u2192 {NotAfterUtc}{yearsPart}";
            if (!string.IsNullOrWhiteSpace(NotAfterUtc))
                return $"Expires {NotAfterUtc}{yearsPart}";
            return "Validity not recorded";
        }
    }

    public (string Label, string BgHex, string InkHex, string Tooltip)? CnsaTimelineBadge()
    {
        if (IsExpired)
            return ("EXPIRED", "#FEE2E2", "#991B1B", $"Certificate expired on {NotAfterUtc}. Remove from AD trust stores or renew/replace.");
        if (ExceedsRsa2048Deadline)
            return ($"Exceeds 2030 deadline ({NotAfterYear})", "#FEE2E2", "#991B1B",
                $"NIST IR 8547 Table 2 deprecates RSA and ECDSA at 112 bits or more after 2030. This RSA-2048 certificate is valid until {NotAfterUtc}.");
        if (ExceedsCnsa2035Deadline)
            return ($"Exceeds 2035 deadline ({NotAfterYear})", "#FEF3C7", "#92400E",
                $"NIST IR 8547 Table 2 disallows RSA and ECDSA at 112 bits or more after 2035. This {Algorithm} certificate is valid until {NotAfterUtc}.");
        if (IsMlDsa && string.Equals(Algorithm, "ML-DSA-87", StringComparison.OrdinalIgnoreCase))
            return ("CNSA 2.0 (ML-DSA-87)", "#CCFBF1", "#115E59", "CNSA 2.0 general-purpose signatures are ML-DSA-87.");
        if (IsMlDsa)
            return ("ML-DSA", "#CCFBF1", "#115E59", Algorithm + " is FIPS 204. CNSA 2.0 general-purpose signatures are ML-DSA-87.");
        if (IsClassical && NotAfterYear is <= 2035)
            return ($"Expires by 2035 ({NotAfterYear})", "#DCFCE7", "#166534",
                $"Valid until {NotAfterUtc}. RSA and ECDSA at 112 bits or more are still deprecated after 2030.");
        return null;
    }

    public string KspCategoryLabel() => string.IsNullOrWhiteSpace(KspMode)
        ? "KSP Unsure"
        : LabKeyStorage.CanonicalMode(KspMode) switch
        {
            LabKeyStorage.Software => "Software KSP",
            LabKeyStorage.QuasiHardware => "Software-then-hardware (vTPM / Smart Card)",
            LabKeyStorage.Custom => "Hardware / Custom HSM KSP",
            LabKeyStorage.Native => "Declared device generation",
            _ => "KSP Unsure"
        };

    public bool HasHygieneRisk =>
        IsSha1 || IsWeakKey || IsExpired || LifecycleStatus == CaLifecycleStatus.DecommissionedStillTrusted;

    public static string StoreLabelOf(string store) => store switch
    {
        "TrustedRoot" => "Trusted Root (AD)",
        "NTAuth" => "NTAuth Store",
        "IssuingCa" => "Enrollment Services",
        "AIA" => "AD AIA",
        _ => store
    };

    public static string StoreDescription(string store) => store switch
    {
        "TrustedRoot" => "CN=Certification Authorities. Pushed via AD/Group Policy into every domain member's Trusted Root Certification Authorities store. Any forgotten or legacy SHA-1 root left here is still trusted by every domain endpoint.",
        "NTAuth" => "CN=NTAuthCertificates. Authorizes certificates issued by this CA for Active Directory authentication (smart card logon, Kerberos/PKINIT, domain machine/user auth). Retired CAs left here remain trusted for AD sign-in.",
        "IssuingCa" => "CN=Enrollment Services. Advertises this Enterprise Issuing CA to domain clients for certificate enrollment and lists the certificate templates it publishes.",
        "AIA" => "CN=AIA (Authority Information Access). Pushed via AD/Group Policy into every domain member's Intermediate Certification Authorities store so clients can build certificate chains without downloading intermediate certs.",
        _ => "Active Directory Public Key Services certificate container."
    };

    public static string LifecycleLabel(CaLifecycleStatus status) => status switch
    {
        CaLifecycleStatus.ActiveProduction => "Active production",
        CaLifecycleStatus.LegacyMigrating => "Legacy / migrating",
        CaLifecycleStatus.DecommissionedStillTrusted => "Retired, but still in AD",
        _ => "Unsure / needs triage"
    };

    public IReadOnlyList<string> RiskBadges()
    {
        var list = new List<string>();
        if (IsSha1) list.Add("SHA-1");
        if (IsWeakKey) list.Add("Weak key");
        else if (string.Equals(Algorithm, "RSA-2048", StringComparison.OrdinalIgnoreCase)) list.Add("RSA-2048 (2030)");
        if (IsExpired) list.Add("Expired");
        if (LifecycleStatus == CaLifecycleStatus.DecommissionedStillTrusted) list.Add("Orphaned in AD");
        return list;
    }
}

/// <summary>One unique CA certificate grouped across all AD Public Key Services stores where it is published.</summary>
public sealed record GroupedAdTrustCa(
    string GroupKey,
    AdTrustEntry Primary,
    IReadOnlyList<string> Stores,
    IReadOnlyList<AdTrustEntry> Entries,
    bool HasDuplicateName);

/// <summary>Result of a read-only revocation reachability probe (HTTP CRL/AIA, OCSP, or certutil -verify -urlfetch).</summary>
public sealed record RevocationProbeResult(
    string Url,
    string Protocol,
    string Scope,
    bool Reachable,
    int HttpStatus,
    string Detail);

/// <summary>A published AD certificate template whose leaf key floor or CSP/hash falls below CNSA 1.0 or allows SHA-1/weak keys.</summary>
public sealed record FlaggedTemplateInfo(
    string Name,
    string Cn,
    int MinKeySize,
    string Algorithm,
    string Severity,
    string Issue);

/// <summary>An active, unrevoked, non-expired Subordinate CA (or issued) certificate recorded in a Standalone Root CA database.</summary>
public sealed record RootIssuedSubCaInfo(
    string RequestId,
    string CommonName,
    string NotBefore,
    string NotAfter,
    string Algorithm,
    string SerialNumber,
    string Thumbprint,
    string IssuerCaName);

/// <summary>One assessment control currently answered 'Unsure' that needs follow-up verification.</summary>
public sealed record UnsureControlItem(string Category, string Title, string HowToVerify);

/// <summary>Telemetry summary distinguishing script-observed facts, manual answers, confirmed gaps, and unsure items.</summary>
public sealed record AssessmentTelemetry(
    int ObservedFieldCount,
    int ConfirmedYesCount,
    int ConfirmedNoCount,
    int UnsureCount,
    int DiscoveredCaCount,
    int InspectedCaCount,
    IReadOnlyList<UnsureControlItem> UnsureItems,
    int AdTrustEntryCount = 0,
    int TrustHygieneRiskCount = 0,
    int RevocationProbeCount = 0);

/// <summary>
/// Captures an existing PKI assessment across collapsible guided sections (AD Trust &amp; CA Inventory,
/// Revocation &amp; Client Reachability, Disaster Resiliency, Per-CA Host Controls, and Tier 0 / Governance)
/// with tri-state Yes / No / Unsure telemetry and multi-JSON merging, scored on the exact same 7-pillar
/// criteria as Design &amp; Build.
/// </summary>
public sealed class PkiAssessmentProfile
{
    /// <summary>How the note about CA certificates that the root issued begins.</summary>
    public const string RootNote = "The root CA issued";

    public string Organization { get; set; } = "";
    public string EnvironmentName { get; set; } = "Existing Enterprise PKI";

    /// <summary>ad-1, ad-2, ad-3, standalone-1, standalone-2.</summary>
    public string Hierarchy { get; set; } = "ad-2";

    /// <summary>RSA-2048, RSA-3072, RSA-4096, ECDSA-P256, ECDSA-P384, ECDSA-P521, ML-DSA-44, ML-DSA-65, ML-DSA-87.</summary>
    public string KeyAlgorithm { get; set; } = "RSA-4096";

    public int RootValidityYears { get; set; } = LabCa.DefaultRootValidityYears;
    public int IssuingValidityYears { get; set; } = LabCa.DefaultIssuingValidityYears;
    public string KspMode { get; set; } = "";
    /// <summary>Optional Offline Root CA key protection mode when it differs from Online Issuing CA (empty = software offline custody).</summary>
    public string OfflineRootKeyMode { get; set; } = "";
    public string HttpCdpUrl { get; set; } = "";
    public string CeremonyMode { get; set; } = LabCeremony.ModeWitnessed;

    // Tri-state control answers (Yes / No / Unsure). Every control starts at Unsure in a fresh assessment
    // so an untouched assessment starts cleanly at 0/100 and climbs strictly from confirmed or observed facts.
    public AssessAnswer OfflineRootIsolation { get; set; } = AssessAnswer.Unsure;
    public AssessAnswer Cnsa10CryptoFloor { get; set; } = AssessAnswer.Unsure;
    public AssessAnswer CleanAdTrustStores { get; set; } = AssessAnswer.Unsure;
    public AssessAnswer HardwareKeyProtection { get; set; } = AssessAnswer.Unsure;
    public AssessAnswer OfflineRootKeyProtection { get; set; } = AssessAnswer.Unsure;
    public AssessAnswer ValidityAligned { get; set; } = AssessAnswer.Unsure;
    public AssessAnswer RootSubCaLedgerReconciled { get; set; } = AssessAnswer.Unsure;
    public AssessAnswer ParallelMlDsa { get; set; } = AssessAnswer.Unsure;
    public AssessAnswer JumpServer { get; set; } = AssessAnswer.Unsure;
    public AssessAnswer HttpCdp { get; set; } = AssessAnswer.Unsure;
    public AssessAnswer Ocsp { get; set; } = AssessAnswer.Unsure;
    public AssessAnswer PqcOcsp { get; set; } = AssessAnswer.Unsure;
    public AssessAnswer CrlAutomation { get; set; } = AssessAnswer.Unsure;
    public AssessAnswer OnNetworkRevocationVerified { get; set; } = AssessAnswer.Unsure;
    public AssessAnswer OffNetworkRevocationVerified { get; set; } = AssessAnswer.Unsure;
    public AssessAnswer RedundantHttpRevocation { get; set; } = AssessAnswer.Unsure;
    public AssessAnswer RedundantIssuingCa { get; set; } = AssessAnswer.Unsure;
    public AssessAnswer RedundantOcsp { get; set; } = AssessAnswer.Unsure;
    public AssessAnswer AutomatedDbBackup { get; set; } = AssessAnswer.Unsure;
    public AssessAnswer PracticedBackupDrill { get; set; } = AssessAnswer.Unsure;
    public AssessAnswer Tier0Hardening { get; set; } = AssessAnswer.Unsure;
    public AssessAnswer SecurityBaseline { get; set; } = AssessAnswer.Unsure;
    public AssessAnswer RoleSeparation { get; set; } = AssessAnswer.Unsure;
    public AssessAnswer DenyInboundFirewall { get; set; } = AssessAnswer.Unsure;
    public AssessAnswer StaticRpc { get; set; } = AssessAnswer.Unsure;
    public AssessAnswer KeyCeremony { get; set; } = AssessAnswer.Unsure;
    public AssessAnswer ChangeRatification { get; set; } = AssessAnswer.Unsure;
    public AssessAnswer CaAuditing { get; set; } = AssessAnswer.Unsure;
    public AssessAnswer PkiAlerting { get; set; } = AssessAnswer.Unsure;

    // Convenience bool adapters preserving compatibility with existing tests & design-mapping helpers.
    public bool HasParallelMlDsa { get => ParallelMlDsa == AssessAnswer.Yes; set => ParallelMlDsa = ToAnswer(value); }
    public bool HasJumpServer { get => JumpServer == AssessAnswer.Yes; set => JumpServer = ToAnswer(value); }
    public bool HasHttpCdp { get => HttpCdp == AssessAnswer.Yes; set => HttpCdp = ToAnswer(value); }
    public bool HasOcsp { get => Ocsp == AssessAnswer.Yes; set => Ocsp = ToAnswer(value); }
    public bool HasPqcOcsp { get => PqcOcsp == AssessAnswer.Yes; set => PqcOcsp = ToAnswer(value); }
    public bool HasCrlAutomation { get => CrlAutomation == AssessAnswer.Yes; set => CrlAutomation = ToAnswer(value); }
    public bool HasOnNetworkRevocationVerified { get => OnNetworkRevocationVerified == AssessAnswer.Yes; set => OnNetworkRevocationVerified = ToAnswer(value); }
    public bool HasOffNetworkRevocationVerified { get => OffNetworkRevocationVerified == AssessAnswer.Yes; set => OffNetworkRevocationVerified = ToAnswer(value); }
    public bool HasRedundantHttpRevocation { get => RedundantHttpRevocation == AssessAnswer.Yes; set => RedundantHttpRevocation = ToAnswer(value); }
    public bool HasRedundantIssuingCa { get => RedundantIssuingCa == AssessAnswer.Yes; set => RedundantIssuingCa = ToAnswer(value); }
    public bool HasRedundantOcsp { get => RedundantOcsp == AssessAnswer.Yes; set => RedundantOcsp = ToAnswer(value); }
    public bool HasAutomatedDbBackup { get => AutomatedDbBackup == AssessAnswer.Yes; set => AutomatedDbBackup = ToAnswer(value); }
    public bool HasPracticedBackupDrill { get => PracticedBackupDrill == AssessAnswer.Yes; set => PracticedBackupDrill = ToAnswer(value); }
    public bool HasTier0Hardening { get => Tier0Hardening == AssessAnswer.Yes; set => Tier0Hardening = ToAnswer(value); }
    public bool HasSecurityBaseline { get => SecurityBaseline == AssessAnswer.Yes; set => SecurityBaseline = ToAnswer(value); }
    public bool HasRoleSeparation { get => RoleSeparation == AssessAnswer.Yes; set => RoleSeparation = ToAnswer(value); }
    public bool HasDenyInboundFirewall { get => DenyInboundFirewall == AssessAnswer.Yes; set => DenyInboundFirewall = ToAnswer(value); }
    public bool HasStaticRpc { get => StaticRpc == AssessAnswer.Yes; set => StaticRpc = ToAnswer(value); }
    public bool HasKeyCeremony { get => KeyCeremony == AssessAnswer.Yes; set => KeyCeremony = ToAnswer(value); }
    public bool HasChangeRatification { get => ChangeRatification == AssessAnswer.Yes; set => ChangeRatification = ToAnswer(value); }
    public bool HasCaAuditing { get => CaAuditing == AssessAnswer.Yes; set => CaAuditing = ToAnswer(value); }
    public bool HasPkiAlerting { get => PkiAlerting == AssessAnswer.Yes; set => PkiAlerting = ToAnswer(value); }

    public bool DataCollectionImported { get; set; }
    public string CollectedSourceHost { get; set; } = "";
    public string CollectedAt { get; set; } = "";
    public List<string> CollectedHosts { get; set; } = [];
    public List<string> LocalCaHostsInspected { get; set; } = [];
    public List<DiscoveredCaInfo> DiscoveredCas { get; set; } = [];
    public List<AdTrustEntry> AdTrustEntries { get; set; } = [];
    public int PublishedTemplateTotal { get; set; }
    public List<FlaggedTemplateInfo> FlaggedTemplates { get; set; } = [];
    public List<RootIssuedSubCaInfo> RootIssuedSubCas { get; set; } = [];
    public int LeafSampleCount { get; set; }
    public int LeafWeakKeyCount { get; set; }
    public int LeafSha1Count { get; set; }
    public List<string> DiscoveredRevocationUrls { get; set; } = [];
    public List<RevocationProbeResult> RevocationProbes { get; set; } = [];
    public List<string> ObservedFields { get; set; } = [];
    public List<string> RawNotes { get; set; } = [];
    public List<AssessedCaKey> KeyObservations { get; set; } = [];

    // Keep answers editable, but apply the same local findings in the dashboard, score and verification list.
    public (AssessAnswer Answer, bool Software, bool Gap) KeyProtection(bool root)
    {
        var observations = KeyObservations.Where(k => k.Root == root).ToArray();
        var software = observations.Any(k => k.Software);
        var gap = observations.Any(k => k.Risk || k.Incomplete) && (root || !software);
        var answer = root ? OfflineRootKeyProtection : HardwareKeyProtection;
        if (!root && software) answer = AssessAnswer.No;
        else if (gap) answer = observations.Any(k => k.Risk) ? AssessAnswer.No : AssessAnswer.Unsure;
        return (answer, software, gap);
    }

    public int TrustHygieneRiskCount => GroupedAdTrustCas().Count(g => g.Entries.Any(e => e.HasHygieneRisk));
    public int Sha1TrustCount => GroupedAdTrustCas().Count(g => g.Entries.Any(e => e.IsSha1));
    /// <summary>
    /// Groups raw AD trust-store records by unique CA certificate (Thumbprint when known, else CA name + algorithm + expiry)
    /// so a CA published in Enrollment Services, NTAuth, and AIA appears once with all of its AD store badges, while two
    /// distinct certificates sharing the same Common Name (e.g. renewed or legacy CA) remain separate with thumbprints shown.
    /// </summary>
    public IReadOnlyList<GroupedAdTrustCa> GroupedAdTrustCas()
    {
        static string KeyFor(AdTrustEntry e) =>
            !string.IsNullOrWhiteSpace(e.Thumbprint)
                ? "TP:" + e.Thumbprint.Trim().ToUpperInvariant()
                : $"MAN:{e.CaName.Trim()}|{e.Algorithm}|{e.SignatureHash}|{e.NotAfterUtc}";

        static int StoreRank(string s) => s switch
        {
            "TrustedRoot" => 0,
            "IssuingCa" => 1,
            "NTAuth" => 2,
            "AIA" => 3,
            _ => 4
        };

        var rawGroups = AdTrustEntries
            .GroupBy(KeyFor, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var entries = g.ToList();
                var primary = entries.FirstOrDefault(e => string.Equals(e.Store, "IssuingCa", StringComparison.OrdinalIgnoreCase))
                    ?? entries.FirstOrDefault(e => string.Equals(e.Store, "TrustedRoot", StringComparison.OrdinalIgnoreCase))
                    ?? entries[0];
                var stores = entries.Select(e => e.Store)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(StoreRank)
                    .ToList();
                return (Key: g.Key, Primary: primary, Stores: (IReadOnlyList<string>)stores, Entries: (IReadOnlyList<AdTrustEntry>)entries);
            })
            .OrderBy(x => x.Stores.Contains("TrustedRoot", StringComparer.OrdinalIgnoreCase) ? 0 : x.Stores.Contains("IssuingCa", StringComparer.OrdinalIgnoreCase) ? 1 : 2)
            .ThenBy(x => x.Primary.CaName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var nameCounts = rawGroups
            .GroupBy(x => x.Primary.CaName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        return rawGroups
            .Select(x => new GroupedAdTrustCa(
                x.Key,
                x.Primary,
                x.Stores,
                x.Entries,
                nameCounts.TryGetValue(x.Primary.CaName, out var cnt) && cnt > 1))
            .ToList();
    }

    /// <summary>
    /// Rolls up per-CA KSP classifications from active (non-decommissioned, non-expired) CAs in Step B / Step D
    /// into Online Issuing CA key protection and Offline Root CA key protection independently.
    /// Uses conservative rollup across multiple online Issuing CAs (any software Issuing CA flags software).
    /// </summary>
    public void SyncKeyProtectionFromPerCaInventory()
    {
        var active = GroupedAdTrustCas()
            .Where(g => !g.Primary.IsExpired && g.Primary.LifecycleStatus != CaLifecycleStatus.DecommissionedStillTrusted)
            .ToList();
        if (active.Count == 0)
            return;

        var onlineCas = active
            .Where(g => g.Stores.Contains("IssuingCa", StringComparer.OrdinalIgnoreCase)
                || (!g.Primary.IsRootCa && g.Stores.Contains("NTAuth", StringComparer.OrdinalIgnoreCase)))
            .ToList();
        var onlineModes = onlineCas
            .Select(g => g.Entries.Select(e => e.KspMode).FirstOrDefault(m => !string.IsNullOrWhiteSpace(m)))
            .Where(m => !string.IsNullOrWhiteSpace(m))
            .Select(m => LabKeyStorage.CanonicalMode(m))
            .Where(m => m is LabKeyStorage.Software or LabKeyStorage.QuasiHardware or LabKeyStorage.Custom or LabKeyStorage.Native)
            .ToList();
        if (onlineModes.Count > 0)
        {
            if (onlineModes.Any(m => m == LabKeyStorage.Software))
            {
                KspMode = LabKeyStorage.Software;
                HardwareKeyProtection = AssessAnswer.No;
            }
            else if (onlineModes.Any(m => m == LabKeyStorage.QuasiHardware))
            {
                KspMode = LabKeyStorage.QuasiHardware;
                HardwareKeyProtection = AssessAnswer.Yes;
            }
            else if (onlineModes.All(m => m == LabKeyStorage.Native))
            {
                KspMode = LabKeyStorage.Native;
                HardwareKeyProtection = AssessAnswer.Yes;
            }
            else if (onlineModes.All(m => m is LabKeyStorage.Custom or LabKeyStorage.Native))
            {
                KspMode = LabKeyStorage.Custom;
                HardwareKeyProtection = AssessAnswer.Yes;
            }
        }

        var rootCas = active
            .Where(g => g.Primary.IsRootCa && !g.Stores.Contains("IssuingCa", StringComparer.OrdinalIgnoreCase))
            .ToList();
        var rootModes = rootCas
            .Select(g => g.Entries.Select(e => e.KspMode).FirstOrDefault(m => !string.IsNullOrWhiteSpace(m)))
            .Where(m => !string.IsNullOrWhiteSpace(m))
            .Select(m => LabKeyStorage.CanonicalMode(m))
            .Where(m => m is LabKeyStorage.Software or LabKeyStorage.QuasiHardware or LabKeyStorage.Custom or LabKeyStorage.Native)
            .ToList();
        if (rootModes.Count > 0)
        {
            if (rootModes.Any(m => m == LabKeyStorage.Software))
            {
                OfflineRootKeyMode = LabKeyStorage.Software;
                OfflineRootKeyProtection = AssessAnswer.Yes;
            }
            else if (rootModes.Any(m => m == LabKeyStorage.QuasiHardware))
            {
                OfflineRootKeyMode = LabKeyStorage.QuasiHardware;
                OfflineRootKeyProtection = AssessAnswer.Yes;
            }
            else if (rootModes.All(m => m == LabKeyStorage.Native))
            {
                OfflineRootKeyMode = LabKeyStorage.Native;
                OfflineRootKeyProtection = AssessAnswer.Yes;
            }
            else if (rootModes.All(m => m is LabKeyStorage.Custom or LabKeyStorage.Native))
            {
                OfflineRootKeyMode = LabKeyStorage.Custom;
                OfflineRootKeyProtection = AssessAnswer.Yes;
            }
        }
    }
    public int HighRiskTemplateCount => FlaggedTemplates.Count(t => string.Equals(t.Severity, "High", StringComparison.OrdinalIgnoreCase));
    public int ExpectedActiveSubCaCount
    {
        get
        {
            var activeFromTrust = AdTrustEntries.Count(e =>
                string.Equals(e.Store, "IssuingCa", StringComparison.OrdinalIgnoreCase)
                && !e.IsSelfSigned
                && !e.IsExpired
                && e.LifecycleStatus != CaLifecycleStatus.DecommissionedStillTrusted);
            if (activeFromTrust > 0) return activeFromTrust;
            var activeDisc = DiscoveredCas.Count(c => !c.IsSelfSigned);
            if (activeDisc > 0) return activeDisc;
            return HasRedundantIssuingCa ? 2 : 1;
        }
    }
    public int UnaccountedRootSubCaCount =>
        RootIssuedSubCas.Count > ExpectedActiveSubCaCount
            ? RootIssuedSubCas.Count - ExpectedActiveSubCaCount
            : 0;

    private static AssessAnswer ToAnswer(bool value) => value ? AssessAnswer.Yes : AssessAnswer.No;

    public bool IsObserved(string fieldKey) =>
        ObservedFields.Contains(fieldKey, StringComparer.OrdinalIgnoreCase);

    /// <summary>Builds telemetry counts and an actionable follow-up verification list for every 'Unsure' answer.</summary>
    public AssessmentTelemetry ComputeTelemetry()
    {
        var controls = new List<(string Category, string Title, AssessAnswer Answer, string Verify)>
        {
            ("Hierarchy and isolation", "The root CA is offline", OfflineRootIsolation, "Confirm that the root is a standalone server with no network."),
            ("Hierarchy and isolation", "Every CA the root signed is accounted for", RootSubCaLedgerReconciled, "Run Get-PkiPostureAssessment.ps1 -Scope RootAudit on the root, and account for each CA certificate it lists."),
            ("Hierarchy and isolation", "Administrators use a jump server or privileged workstation", JumpServer, "Ask where administrators connect from, and whether PKI servers refuse anything else."),
            ("Cryptography and keys", "CAs and templates use RSA-3072 or ECDSA P-384 at least", Cnsa10CryptoFloor, "Run -Scope AdInventory to read the templates, and -Scope LocalCa to sample issued certificates. CNSA 1.0 also asks for SHA-384."),
            ("Cryptography and keys", "AD trusts no SHA-1, expired or retired CA", CleanAdTrustStores, "Run -Scope AdInventory to read the AD containers."),
            ("Cryptography and keys", "An ML-DSA hierarchy is deployed or piloted", ParallelMlDsa, "Run -Scope AdInventory, and look for an ML-DSA CA."),
            ("Cryptography and keys", "Online issuing CA keys are in hardware", KeyProtection(false).Answer, "Run -Scope LocalCa on each issuing CA, and read its provider and export policy. How the key was first created needs a record of its own."),
            ("Cryptography and keys", "The offline root key's custody is confirmed", KeyProtection(true).Answer, "Run -Scope RootAudit on the root, then find the ceremony and custody records."),
            ("Cryptography and keys", "CA lifetimes fit the NIST 2030 and 2035 dates", ValidityAligned, "Check that each issuing CA expires before its root, that no RSA-2048 CA runs past 2030, and that there is a plan for 2035."),
            ("Revocation and availability", "CRLs and CA certificates are on a plain HTTP address", HttpCdp, "Look at the CDP and AIA addresses in an issued certificate, or in pkiview.msc."),
            ("Revocation and availability", "The issuing CAs have an Online Responder (OCSP)", Ocsp, "Look for an OCSP address in an issued certificate's AIA extension, and check that it answers."),
            ("Revocation and availability", "CRLs overlap and publish automatically", CrlAutomation, "Check the overlap settings, and that a failed upload is tried again."),
            ("Revocation and availability", "Revocation works from inside the network", OnNetworkRevocationVerified, "Run -Scope RevocationVerify -NetworkContext OnNetwork on a domain computer."),
            ("Revocation and availability", "Revocation works from outside the network", OffNetworkRevocationVerified, "Run -Scope RevocationVerify -NetworkContext OffNetwork on a computer off the domain and the VPN."),
            ("Outages and backups", "CRLs stay reachable if a site fails", RedundantHttpRevocation, "Find out where the CRLs are hosted, and what happens if that site fails."),
            ("Outages and backups", "Issuing CAs run at more than one site", RedundantIssuingCa, "Look in Enrollment Services for more than one issuing CA under the same root, and find out where each one is."),
            ("Outages and backups", "The CA database and registry are backed up every day", AutomatedDbBackup, "Look for a scheduled task or backup agent on each issuing CA, and check the last backup."),
            ("Outages and backups", "You restored a CA from backup in the past year", PracticedBackupDrill, "Find the record of the last restore, or schedule one on a test server."),
            ("Hardening and access", "Tier 0 accounts and logon limits are in place", Tier0Hardening, "Look at the GPOs on the Domain Controllers OU for the deny and allow logon rights."),
            ("Hardening and access", "The Windows security baseline is applied", SecurityBaseline, "Look at the GPOs linked to domain controllers and PKI servers."),
            ("Hardening and access", "AD CS role separation is on", RoleSeparation, "Run -Scope LocalCa on each issuing CA, or certutil -getreg CA\\RoleSeparationEnabled."),
            ("Hardening and access", "The host firewall blocks inbound traffic by default", DenyInboundFirewall, "Check the default inbound action in Windows Defender Firewall on the CAs and web servers."),
            ("Hardening and access", "RPC uses fixed ports on CAs and domain controllers", StaticRpc, "Look at the Endpoints value of DCOM AppID {D99E6E74-FC88-11D0-B498-00A0C90312F3} on each issuing CA."),
            ("Governance and monitoring", "Key ceremonies are documented", KeyCeremony, "Find the signed ceremony records and the custody logs for each CA key."),
            ("Governance and monitoring", "A second person approves PKI changes", ChangeRatification, "Look at recent PKI changes, and who approved them."),
            ("Governance and monitoring", "CA auditing is on", CaAuditing, "Run -Scope LocalCa on each issuing CA, or certutil -getreg CA\\AuditFilter."),
            ("Governance and monitoring", "Alerts for pending requests and expiring CRLs", PkiAlerting, "Find the alert, and check when it last fired.")
        };

        if (Ocsp == AssessAnswer.Yes)
        {
            controls.Add(("Outages and backups", "OCSP runs at more than one site", RedundantOcsp, "Check that two responders, at different sites, answer for the OCSP address."));
            if (ParallelMlDsa == AssessAnswer.Yes)
                controls.Add(("Revocation and availability", "ML-DSA certificates have their own Online Responder", PqcOcsp, "Check that a separate responder signs with ML-DSA."));
        }

        var yesCount = controls.Count(c => c.Answer == AssessAnswer.Yes);
        var noCount = controls.Count(c => c.Answer == AssessAnswer.No);
        var unsure = controls
            .Where(c => c.Answer == AssessAnswer.Unsure)
            .Select(c => new UnsureControlItem(c.Category, c.Title, c.Verify))
            .ToList();

        return new AssessmentTelemetry(
            ObservedFieldCount: ObservedFields.Count,
            ConfirmedYesCount: yesCount,
            ConfirmedNoCount: noCount,
            UnsureCount: unsure.Count,
            DiscoveredCaCount: DiscoveredCas.Count,
            InspectedCaCount: LocalCaHostsInspected.Count,
            UnsureItems: unsure,
            AdTrustEntryCount: AdTrustEntries.Count,
            TrustHygieneRiskCount: TrustHygieneRiskCount,
            RevocationProbeCount: RevocationProbes.Count);
    }

    /// <summary>Converts assessment answers into the same answer map used by LabDesigner &amp; LabCa.</summary>
    public Dictionary<string, string> ToDesignAnswers()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [DesignAnswers.QuestionHierarchy] = Hierarchy,
            [JourneyPlanner.QuestionForest] = Hierarchy.StartsWith("ad-", StringComparison.OrdinalIgnoreCase)
                ? JourneyPlanner.ForestNew
                : JourneyPlanner.ForestNone,
            [LabCa.QuestionRootValidity] = RootValidityYears.ToString(CultureInfo.InvariantCulture),
            [LabCa.QuestionIssuingValidity] = IssuingValidityYears.ToString(CultureInfo.InvariantCulture),
            [LabKeyStorage.Question] = string.IsNullOrWhiteSpace(KspMode) ? LabKeyStorage.Software : LabKeyStorage.CanonicalMode(KspMode),
            [DesignAnswers.QuestionRevocation] = HasOcsp ? "crl-ocsp" : HasHttpCdp ? "crl" : "none",
            [LabDesigner.QuestionJumpServer] = HasJumpServer ? "yes" : "no",
            [LabDesigner.QuestionCrlAutomation] = HasCrlAutomation ? "yes" : "no",
            [LabDesigner.QuestionAutoBackup] = HasAutomatedDbBackup ? "yes" : "no",
            [LabDesigner.QuestionBackup] = HasPracticedBackupDrill ? "yes" : "no",
            [LabDesigner.QuestionPkiAlerts] = HasPkiAlerting ? "yes" : "no",
            [LabDesigner.QuestionDisasterResiliency] = (HasRedundantIssuingCa || HasRedundantHttpRevocation) ? "yes" : "no",
            [LabDesigner.QuestionHardening] = HasTier0Hardening ? "yes" : "no",
            [LabDesigner.QuestionBaseline] = HasSecurityBaseline ? "yes" : "no",
            [LabDesigner.QuestionRoles] = HasRoleSeparation ? "yes" : "no",
            [LabFirewall.QuestionPosture] = HasDenyInboundFirewall ? LabFirewall.DenyInbound : LabFirewall.RoleDefaults,
            [LabFirewall.QuestionCaRpc] = HasStaticRpc ? LabFirewall.Static : LabFirewall.Dynamic,
            [LabDesigner.QuestionCeremony] = HasKeyCeremony ? "yes" : "no",
            [LabCeremony.QuestionMode] = CeremonyMode,
            [LabDesigner.QuestionAudit] = HasCaAuditing ? "yes" : "no"
        };

        if (KeyAlgorithm.StartsWith("ML-DSA", StringComparison.OrdinalIgnoreCase))
        {
            map[DesignAnswers.QuestionAlgorithm] = "pqc";
            map["ca-key-size-pqc"] = KeyAlgorithm;
        }
        else if (KeyAlgorithm.StartsWith("ECDSA", StringComparison.OrdinalIgnoreCase))
        {
            map[DesignAnswers.QuestionAlgorithm] = "ecc";
            map["ca-key-size-ecc"] = KeyAlgorithm;
        }
        else
        {
            map[DesignAnswers.QuestionAlgorithm] = "rsa";
            map["ca-key-size-rsa"] = KeyAlgorithm;
        }

        if (HasParallelMlDsa && !KeyAlgorithm.StartsWith("ML-DSA", StringComparison.OrdinalIgnoreCase))
            map[LabHierarchies.QuestionParallel] = "pqc";

        return map;
    }

    /// <summary>
    /// Parses and merges read-only JSON produced by discovery/pki-assessment/Get-PkiPostureAssessment.ps1
    /// across any combination of scopes (-Scope AdInventory, RevocationVerify, LocalCa, or All) without
    /// clobbering earlier findings or emitting false 'No' answers for uninspected sections.
    /// </summary>
    public static ParseResult<PkiAssessmentProfile> ImportJson(string json, PkiAssessmentProfile? baseline = null)
    {
        if (string.IsNullOrWhiteSpace(json))
            return ParseResult<PkiAssessmentProfile>.Fail(["The imported assessment JSON is empty."]);

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return ParseResult<PkiAssessmentProfile>.Fail(["Expected a JSON object from Get-PkiPostureAssessment.ps1."]);

            var forbidden = ForbiddenKeys.Find(root);
            if (forbidden.Count > 0)
                return ParseResult<PkiAssessmentProfile>.Fail(forbidden.Select(path => "Forbidden field " + path + ".").ToArray());

            if (!root.TryGetProperty("schemaVersion", out var schema) || schema.ValueKind != JsonValueKind.String)
                return ParseResult<PkiAssessmentProfile>.Fail(["Assessment JSON must include schemaVersion \"pki-assessment.v1\"."]);
            if (!string.Equals(schema.GetString(), "pki-assessment.v1", StringComparison.OrdinalIgnoreCase))
                return ParseResult<PkiAssessmentProfile>.Fail(["Unsupported assessment schemaVersion '" + schema.GetString() + "'. Expected 'pki-assessment.v1'."]);

            var profile = baseline ?? new PkiAssessmentProfile();
            var observed = new HashSet<string>(profile.ObservedFields, StringComparer.OrdinalIgnoreCase);

            string? Str(string name) => root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;
            bool? Bool(string name) => root.TryGetProperty(name, out var el) && el.ValueKind is JsonValueKind.True or JsonValueKind.False ? el.GetBoolean() : null;
            int? Int(string name) => root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var v) ? v : null;

            var sourceHost = Str("collectedFromHost") ?? "unknown host";
            var localCaInspected = Bool("localCaInspected")
                ?? (Bool("hasRoleSeparation") is not null || Bool("hasCaAuditing") is not null || Str("kspMode") is { Length: > 0 });
            var localCaName = Str("localCaName") ?? "";
            var localCaThumbprint = Str("localCaThumbprint") ?? "";
            var localCaIsRoot = Bool("localCaIsRoot")
                ?? string.Equals(Str("collectionScope"), "RootAudit", StringComparison.OrdinalIgnoreCase);
            var incomingKspProvider = Str("kspProvider") ?? "";
            var incomingKspRaw = Str("kspMode");
            if (root.TryGetProperty("keyObservation", out var observation))
            {
                if (Bool("localCaInspected") != true || Bool("synthetic") == true || Bool("localCaIsRoot") == null
                    || sourceHost == "unknown host" || Str("collectionScope")?.ToLowerInvariant() is not ("rootaudit" or "localca" or "all")
                    || !localCaIsRoot && string.Equals(Str("collectionScope"), "RootAudit", StringComparison.OrdinalIgnoreCase)
                    || !DateTimeOffset.TryParse(Str("collectedAtUtc"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var collected)
                    || collected > DateTimeOffset.UtcNow.AddMinutes(5))
                    throw new JsonException("Invalid local CA observation scope.");
                var key = CaKeyEvidence.AssessmentObservation(observation, sourceHost, localCaName,
                    localCaIsRoot, localCaThumbprint, incomingKspProvider, collected);
                bool SameCa(AssessedCaKey k) => k.Name.Equals(key.Name, StringComparison.OrdinalIgnoreCase)
                    && k.Host.Equals(key.Host, StringComparison.OrdinalIgnoreCase);
                if (profile.KeyObservations.Any(k => SameCa(k) && k.Root != key.Root))
                    throw new JsonException("The reported CA tier changed. Review the target before merging.");
                if (profile.KeyObservations.Any(k => SameCa(k) && k.ObservedAt > key.ObservedAt))
                    throw new JsonException("A newer observation already exists for this CA.");
                profile.KeyObservations.RemoveAll(k => SameCa(k));
                profile.KeyObservations.Add(key);
                incomingKspRaw = CspKspCatalog.Classify(incomingKspProvider);
            }
            if (!profile.CollectedHosts.Contains(sourceHost, StringComparer.OrdinalIgnoreCase))
                profile.CollectedHosts.Add(sourceHost);
            var priorLocalCount = profile.LocalCaHostsInspected.Count;
            if (localCaInspected && !localCaIsRoot && !profile.LocalCaHostsInspected.Contains(sourceHost, StringComparer.OrdinalIgnoreCase))
                profile.LocalCaHostsInspected.Add(sourceHost);

            if (Str("forestDnsName") is { Length: > 0 } forest)
            {
                profile.EnvironmentName = forest + " PKI";
                if (string.IsNullOrWhiteSpace(profile.Organization))
                    profile.Organization = forest;
                observed.Add("environment");
            }

            if (Str("hierarchy") is { Length: > 0 } hier)
            {
                profile.Hierarchy = hier;
                observed.Add("hierarchy");
                if (hier is "ad-1" or "standalone-1")
                {
                    profile.OfflineRootIsolation = AssessAnswer.No;
                    observed.Add("offlineRootIsolation");
                }
            }
            if (Str("keyAlgorithm") is { Length: > 0 } alg)
            {
                profile.KeyAlgorithm = alg;
                observed.Add("keyAlgorithm");
                if (Bool("meetsCnsa10Floor") is null && profile.Cnsa10CryptoFloor == AssessAnswer.Unsure)
                {
                    var algMeets = alg is "RSA-3072" or "RSA-4096" or "ECDSA-P384" or "ECDSA-P521"
                        || alg.StartsWith("ML-DSA", StringComparison.OrdinalIgnoreCase);
                    profile.Cnsa10CryptoFloor = algMeets ? AssessAnswer.Yes : AssessAnswer.No;
                }
            }
            if (Bool("hasParallelMlDsa") is { } pqc) { profile.HasParallelMlDsa = pqc; observed.Add("hasParallelMlDsa"); }
            if (Bool("meetsCnsa10Floor") is { } cnsa1) { profile.Cnsa10CryptoFloor = cnsa1 ? AssessAnswer.Yes : AssessAnswer.No; observed.Add("meetsCnsa10Floor"); }
            if (Int("rootValidityYears") is { } rv and >= 1 and <= 40) { profile.RootValidityYears = rv; observed.Add("rootValidityYears"); }
            if (Int("issuingValidityYears") is { } iv and >= 1 and <= 30) { profile.IssuingValidityYears = iv; observed.Add("issuingValidityYears"); }
            if (observed.Contains("rootValidityYears") || observed.Contains("issuingValidityYears"))
            {
                var tiered = profile.Hierarchy is "ad-2" or "ad-3" or "standalone-2";
                var ratioOk = !tiered || profile.IssuingValidityYears < profile.RootValidityYears;
                var rsa2048Risk = string.Equals(profile.KeyAlgorithm, "RSA-2048", StringComparison.OrdinalIgnoreCase) && DateTimeOffset.UtcNow.Year + profile.IssuingValidityYears > 2030;
                profile.ValidityAligned = (ratioOk && !rsa2048Risk) ? AssessAnswer.Yes : AssessAnswer.No;
                observed.Add("validityAligned");
            }
            if (incomingKspRaw is { Length: > 0 } ksp)
            {
                var classified = CspKspCatalog.Classify(incomingKspProvider);
                if (classified.Length > 0)
                    ksp = classified;
                if (string.Equals(ksp, LabKeyStorage.Unrecognized, StringComparison.OrdinalIgnoreCase))
                {
                    var providerNote = "Unrecognized key storage provider"
                        + (string.IsNullOrWhiteSpace(incomingKspProvider) ? "" : " '" + incomingKspProvider + "'")
                        + " on " + sourceHost + ". It is not scored as software or as an HSM.";
                    if (!profile.RawNotes.Contains(providerNote, StringComparer.Ordinal))
                        profile.RawNotes.Add(providerNote);
                    if (!localCaIsRoot && string.IsNullOrWhiteSpace(profile.KspMode))
                        profile.KspMode = LabKeyStorage.Unrecognized;
                }
                else
                {
                var canonicalKsp = LabKeyStorage.CanonicalMode(ksp);
                if (localCaIsRoot)
                {
                    profile.OfflineRootKeyMode = canonicalKsp;
                    profile.OfflineRootKeyProtection = AssessAnswer.Yes;
                    observed.Add("offlineRootKspMode");
                }
                else
                {
                    var alreadyHadKsp = observed.Contains("kspMode") && priorLocalCount > 0 && !string.IsNullOrWhiteSpace(profile.KspMode);
                    if (alreadyHadKsp && !string.Equals(profile.KspMode, canonicalKsp, StringComparison.OrdinalIgnoreCase))
                    {
                        var driftNote = $"Cross-CA KSP drift: {sourceHost} reported KSP '{(string.IsNullOrWhiteSpace(incomingKspProvider) ? canonicalKsp : incomingKspProvider)}' ({canonicalKsp}) while an earlier Issuing CA reported '{profile.KspMode}'.";
                        if (!profile.RawNotes.Contains(driftNote, StringComparer.Ordinal))
                            profile.RawNotes.Add(driftNote);
                        // Conservative merge across online Issuing CAs: software overrides hardware; software-then-hardware overrides custom.
                        if (canonicalKsp == LabKeyStorage.Software || profile.KspMode == LabKeyStorage.Software)
                            profile.KspMode = LabKeyStorage.Software;
                        else
                            profile.KspMode = LabKeyStorage.QuasiHardware;
                    }
                    else
                    {
                        profile.KspMode = canonicalKsp;
                    }
                    profile.HardwareKeyProtection = LabKeyStorage.IsHardwareBacked(profile.KspMode) ? AssessAnswer.Yes : AssessAnswer.No;
                    observed.Add("kspMode");
                    observed.Add("hardwareKeyProtection");
                }
                }
            }
            if (Bool("hasHttpCdp") is { } http) { profile.HasHttpCdp = http; observed.Add("hasHttpCdp"); }
            if (Str("httpCdpUrl") is { Length: > 0 } url) { profile.HttpCdpUrl = url; observed.Add("httpCdpUrl"); }
            if (Bool("hasOcsp") is { } ocsp) { profile.HasOcsp = ocsp; observed.Add("hasOcsp"); }
            if (Bool("hasPqcOcsp") is { } pqcOcsp) { profile.HasPqcOcsp = pqcOcsp; observed.Add("hasPqcOcsp"); }
            if (Bool("hasRedundantHttpRevocation") is { } drHttp) { profile.HasRedundantHttpRevocation = drHttp; observed.Add("hasRedundantHttpRevocation"); }
            if (Bool("hasRedundantIssuingCa") is { } drCa) { profile.HasRedundantIssuingCa = drCa; observed.Add("hasRedundantIssuingCa"); }
            if (Bool("hasRedundantOcsp") is { } drOcsp) { profile.HasRedundantOcsp = drOcsp; observed.Add("hasRedundantOcsp"); }
            if (Bool("onNetworkRevocationVerified") is { } onRev) { profile.HasOnNetworkRevocationVerified = onRev; observed.Add("onNetworkRevocationVerified"); }
            if (Bool("offNetworkRevocationVerified") is { } offRev) { profile.HasOffNetworkRevocationVerified = offRev; observed.Add("offNetworkRevocationVerified"); }

            // Local-CA-only fields: merge conservatively across multiple CA hosts (a failing CA overrides a passing one
            // and records a cross-CA drift warning so multi-CA inconsistencies are never hidden).
            void MergeLocalBool(string jsonProp, string label, Func<AssessAnswer> getter, Action<AssessAnswer> setter)
            {
                var incoming = Bool(jsonProp);
                if (incoming is null)
                    return;
                var alreadyObserved = observed.Contains(jsonProp) && priorLocalCount > 0;
                if (alreadyObserved)
                {
                    var current = getter();
                    if (current == AssessAnswer.Yes && !incoming.Value)
                    {
                        setter(AssessAnswer.No);
                        var note = $"Cross-CA drift: {sourceHost} reported {label}=false while an earlier CA reported true.";
                        if (!profile.RawNotes.Contains(note, StringComparer.Ordinal))
                            profile.RawNotes.Add(note);
                    }
                    else if (current == AssessAnswer.No && incoming.Value)
                    {
                        var note = $"Cross-CA drift: {sourceHost} reported {label}=true while an earlier CA reported false.";
                        if (!profile.RawNotes.Contains(note, StringComparer.Ordinal))
                            profile.RawNotes.Add(note);
                    }
                }
                else
                {
                    setter(incoming.Value ? AssessAnswer.Yes : AssessAnswer.No);
                }

                observed.Add(jsonProp);
            }

            MergeLocalBool("hasRoleSeparation", "RoleSeparationEnabled", () => profile.RoleSeparation, v => profile.RoleSeparation = v);
            MergeLocalBool("hasCaAuditing", "AuditFilter>=127", () => profile.CaAuditing, v => profile.CaAuditing = v);
            MergeLocalBool("hasStaticRpc", "StaticRPC", () => profile.StaticRpc, v => profile.StaticRpc = v);
            MergeLocalBool("hasAutomatedDbBackup", "AutomatedDbBackup", () => profile.AutomatedDbBackup, v => profile.AutomatedDbBackup = v);
            MergeLocalBool("hasCrlAutomation", "CrlAutomation", () => profile.CrlAutomation, v => profile.CrlAutomation = v);
            MergeLocalBool("hasPkiAlerting", "PkiHealthAlerts", () => profile.PkiAlerting, v => profile.PkiAlerting = v);

            // Merge discovered Issuing CAs list and mark any CA matching an inspected host
            if (root.TryGetProperty("discoveredIssuingCas", out var casEl) && casEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var caEl in casEl.EnumerateArray())
                {
                    if (caEl.ValueKind != JsonValueKind.Object) continue;
                    var caName = caEl.TryGetProperty("caName", out var nEl) ? nEl.GetString() ?? "" : "";
                    var dnsHost = caEl.TryGetProperty("dnsHostName", out var dEl) ? dEl.GetString() ?? "" : "";
                    var caAlg = caEl.TryGetProperty("algorithm", out var aEl) ? aEl.GetString() ?? "Unknown" : "Unknown";
                    var caVal = caEl.TryGetProperty("validityYears", out var vEl) && vEl.TryGetInt32(out var vy) ? vy : 0;
                    var caSelf = caEl.TryGetProperty("isSelfSigned", out var sEl) && sEl.ValueKind == JsonValueKind.True;
                    if (string.IsNullOrWhiteSpace(caName) && string.IsNullOrWhiteSpace(dnsHost))
                        continue;

                    var shortHost = dnsHost.Split('.')[0];
                    var matched = profile.LocalCaHostsInspected.Any(h =>
                        string.Equals(h, dnsHost, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(h, shortHost, StringComparison.OrdinalIgnoreCase))
                        || (localCaInspected && !string.IsNullOrWhiteSpace(localCaName) && string.Equals(localCaName, caName, StringComparison.OrdinalIgnoreCase));

                    var existingIdx = profile.DiscoveredCas.FindIndex(c =>
                        (!string.IsNullOrWhiteSpace(dnsHost) && string.Equals(c.DnsHostName, dnsHost, StringComparison.OrdinalIgnoreCase))
                        || string.Equals(c.CaName, caName, StringComparison.OrdinalIgnoreCase));
                    if (existingIdx >= 0)
                    {
                        var ex = profile.DiscoveredCas[existingIdx];
                        profile.DiscoveredCas[existingIdx] = ex with { LocalInspected = ex.LocalInspected || matched };
                    }
                    else
                    {
                        profile.DiscoveredCas.Add(new DiscoveredCaInfo(caName, dnsHost, caAlg, caVal, caSelf, matched));
                    }
                }
            }

            // Merge AD Trust Store entries (TrustedRoot, NTAuth, IssuingCa, AIA)
            if (root.TryGetProperty("adTrustEntries", out var trustEl) && trustEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var tEl in trustEl.EnumerateArray())
                {
                    if (tEl.ValueKind != JsonValueKind.Object) continue;
                    var store = tEl.TryGetProperty("store", out var st) ? st.GetString() ?? "IssuingCa" : "IssuingCa";
                    var caName = tEl.TryGetProperty("caName", out var cn) ? cn.GetString() ?? "" : "";
                    var dnsHost = tEl.TryGetProperty("dnsHostName", out var dn) ? dn.GetString() ?? "" : "";
                    var thumb = tEl.TryGetProperty("thumbprint", out var th) ? th.GetString() ?? "" : "";
                    var caAlg = tEl.TryGetProperty("algorithm", out var al) ? al.GetString() ?? "Unknown" : "Unknown";
                    var sigHash = tEl.TryGetProperty("signatureHash", out var sh) ? sh.GetString() ?? "" : "";
                    var nb = tEl.TryGetProperty("notBeforeUtc", out var nbEl) ? nbEl.GetString() ?? "" : "";
                    var na = tEl.TryGetProperty("notAfterUtc", out var naEl) ? naEl.GetString() ?? "" : "";
                    var vy = tEl.TryGetProperty("validityYears", out var vyEl) && vyEl.TryGetInt32(out var vyN) ? vyN : 0;
                    var isSelf = tEl.TryGetProperty("isSelfSigned", out var sfEl) && sfEl.ValueKind == JsonValueKind.True;
                    var isExp = tEl.TryGetProperty("isExpired", out var exEl) && exEl.ValueKind == JsonValueKind.True;
                    var isSha1 = tEl.TryGetProperty("isSha1", out var s1El) && s1El.ValueKind == JsonValueKind.True;
                    var isWeak = tEl.TryGetProperty("isWeakKey", out var wkEl) && wkEl.ValueKind == JsonValueKind.True;
                    var tplCnt = tEl.TryGetProperty("publishedTemplateCount", out var tcEl) && tcEl.TryGetInt32(out var tcN) ? tcN : 0;

                    var existing = profile.AdTrustEntries.FirstOrDefault(e =>
                        string.Equals(e.Store, store, StringComparison.OrdinalIgnoreCase)
                        && ((!string.IsNullOrWhiteSpace(thumb) && string.Equals(e.Thumbprint, thumb, StringComparison.OrdinalIgnoreCase))
                            || (string.IsNullOrWhiteSpace(thumb) && string.Equals(e.CaName, caName, StringComparison.OrdinalIgnoreCase))));

                    if (existing is null)
                    {
                        var defaultLifecycle = (isExp || isSha1 || isWeak)
                            ? CaLifecycleStatus.Unsure
                            : CaLifecycleStatus.ActiveProduction;
                        profile.AdTrustEntries.Add(new AdTrustEntry
                        {
                            Store = store,
                            CaName = caName,
                            DnsHostName = dnsHost,
                            Thumbprint = thumb,
                            Algorithm = caAlg,
                            SignatureHash = sigHash,
                            NotBeforeUtc = nb,
                            NotAfterUtc = na,
                            ValidityYears = vy,
                            IsSelfSigned = isSelf,
                            IsExpired = isExp,
                            IsSha1 = isSha1,
                            IsWeakKey = isWeak,
                            PublishedTemplateCount = tplCnt,
                            LifecycleStatus = defaultLifecycle
                        });
                    }
                    else
                    {
                        existing.Algorithm = caAlg;
                        existing.SignatureHash = sigHash;
                        existing.IsExpired = isExp;
                        existing.IsSha1 = isSha1;
                        existing.IsWeakKey = isWeak;
                        existing.PublishedTemplateCount = tplCnt;
                    }
                }
                if (profile.AdTrustEntries.Count > 0)
                {
                    observed.Add("adTrustEntries");
                    profile.CleanAdTrustStores = profile.TrustHygieneRiskCount == 0 ? AssessAnswer.Yes : AssessAnswer.No;
                    observed.Add("cleanAdTrustStores");
                }
            }

            // Merge published certificate template crypto-floor findings
            if (Int("publishedTemplateTotal") is { } tplTot and > 0)
                profile.PublishedTemplateTotal = Math.Max(profile.PublishedTemplateTotal, tplTot);
            if (root.TryGetProperty("flaggedTemplates", out var ftEl) && ftEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in ftEl.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    var tName = item.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                    var tCn = item.TryGetProperty("cn", out var c) ? c.GetString() ?? tName : tName;
                    var tMin = item.TryGetProperty("minKeySize", out var m) && m.TryGetInt32(out var mv) ? mv : 0;
                    var tAlg = item.TryGetProperty("algorithm", out var a) ? a.GetString() ?? "" : "";
                    var tSev = item.TryGetProperty("severity", out var sv) ? sv.GetString() ?? "Advisory" : "Advisory";
                    var tIss = item.TryGetProperty("issue", out var iss) ? iss.GetString() ?? "" : "";
                    if (string.IsNullOrWhiteSpace(tCn)) continue;
                    var idx = profile.FlaggedTemplates.FindIndex(x => string.Equals(x.Cn, tCn, StringComparison.OrdinalIgnoreCase));
                    var rec = new FlaggedTemplateInfo(tName, tCn, tMin, tAlg, tSev, tIss);
                    if (idx >= 0) profile.FlaggedTemplates[idx] = rec;
                    else profile.FlaggedTemplates.Add(rec);
                }
                if (profile.FlaggedTemplates.Count > 0)
                {
                    profile.Cnsa10CryptoFloor = AssessAnswer.No;
                    observed.Add("meetsCnsa10Floor");
                }
            }

            // Merge issued leaf certificate sample metrics from LocalCa
            if (Int("leafSampleCount") is { } ls and > 0) profile.LeafSampleCount += ls;
            if (Int("leafWeakKeyCount") is { } lwk and > 0)
            {
                profile.LeafWeakKeyCount += lwk;
                profile.Cnsa10CryptoFloor = AssessAnswer.No;
                observed.Add("meetsCnsa10Floor");
            }
            if (Int("leafSha1Count") is { } ls1 and > 0)
            {
                profile.LeafSha1Count += ls1;
                profile.Cnsa10CryptoFloor = AssessAnswer.No;
                observed.Add("meetsCnsa10Floor");
            }

            // Merge Standalone Root CA issued unrevoked SubCA ledger (-Scope RootAudit)
            if (root.TryGetProperty("rootIssuedSubCas", out var rootSubEl) && rootSubEl.ValueKind == JsonValueKind.Array)
            {
                var foundAny = false;
                foreach (var item in rootSubEl.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    var reqId = item.TryGetProperty("requestId", out var r) ? r.GetString() ?? "" : "";
                    var cn = item.TryGetProperty("commonName", out var c) ? c.GetString() ?? "" : "";
                    var nb = item.TryGetProperty("notBefore", out var nbEl) ? nbEl.GetString() ?? "" : "";
                    var na = item.TryGetProperty("notAfter", out var naEl) ? naEl.GetString() ?? "" : "";
                    var al = item.TryGetProperty("algorithm", out var aEl) ? aEl.GetString() ?? "" : "";
                    var sn = item.TryGetProperty("serialNumber", out var sEl) ? sEl.GetString() ?? "" : "";
                    var th = item.TryGetProperty("thumbprint", out var thEl) ? thEl.GetString() ?? "" : "";
                    var ic = item.TryGetProperty("issuerCaName", out var icEl) ? icEl.GetString() ?? "" : "";
                    if (string.IsNullOrWhiteSpace(cn) && string.IsNullOrWhiteSpace(sn)) continue;
                    foundAny = true;

                    var idx = profile.RootIssuedSubCas.FindIndex(x =>
                        (!string.IsNullOrWhiteSpace(sn) && string.Equals(x.SerialNumber, sn, StringComparison.OrdinalIgnoreCase))
                        || (!string.IsNullOrWhiteSpace(reqId) && string.Equals(x.RequestId, reqId, StringComparison.OrdinalIgnoreCase) && string.Equals(x.IssuerCaName, ic, StringComparison.OrdinalIgnoreCase)));
                    var rec = new RootIssuedSubCaInfo(reqId, cn, nb, na, al, sn, th, ic);
                    if (idx >= 0) profile.RootIssuedSubCas[idx] = rec;
                    else profile.RootIssuedSubCas.Add(rec);
                }

                if (foundAny)
                {
                    observed.Add("rootSubCaLedgerReconciled");
                    if (profile.UnaccountedRootSubCaCount > 0)
                    {
                        profile.RootSubCaLedgerReconciled = AssessAnswer.No;
                        var shadowNote = $"{RootNote} {Words.Count(profile.RootIssuedSubCas.Count, "CA certificate")} that nobody revoked, but AD publishes {Words.Count(profile.ExpectedActiveSubCaCount, "active issuing CA")}. {profile.UnaccountedRootSubCaCount} unaccounted for.";
                        if (!profile.RawNotes.Contains(shadowNote, StringComparer.Ordinal))
                            profile.RawNotes.Add(shadowNote);
                    }
                    else
                    {
                        profile.RootSubCaLedgerReconciled = AssessAnswer.Yes;
                    }
                }
            }

            // Re-sync LocalInspected on already-known discovered CAs & IssuingCa trust entries
            if (localCaInspected)
            {
                for (var i = 0; i < profile.DiscoveredCas.Count; i++)
                {
                    var c = profile.DiscoveredCas[i];
                    var shortHost = c.DnsHostName.Split('.')[0];
                    if (string.Equals(c.DnsHostName, sourceHost, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(shortHost, sourceHost, StringComparison.OrdinalIgnoreCase)
                        || (!string.IsNullOrWhiteSpace(localCaName) && string.Equals(c.CaName, localCaName, StringComparison.OrdinalIgnoreCase)))
                    {
                        profile.DiscoveredCas[i] = c with { LocalInspected = true };
                    }
                }
                foreach (var entry in profile.AdTrustEntries.Where(e => string.Equals(e.Store, "IssuingCa", StringComparison.OrdinalIgnoreCase)))
                {
                    var shortHost = entry.DnsHostName.Split('.')[0];
                    if (string.Equals(entry.DnsHostName, sourceHost, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(shortHost, sourceHost, StringComparison.OrdinalIgnoreCase)
                        || (!string.IsNullOrWhiteSpace(localCaName) && string.Equals(entry.CaName, localCaName, StringComparison.OrdinalIgnoreCase)))
                    {
                        entry.LocalInspected = true;
                    }
                }
            }

            // Merge discovered revocation URLs
            if (root.TryGetProperty("discoveredRevocationUrls", out var revUrlsEl) && revUrlsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var uEl in revUrlsEl.EnumerateArray())
                {
                    if (uEl.ValueKind == JsonValueKind.String && uEl.GetString() is { Length: > 0 } u
                        && !profile.DiscoveredRevocationUrls.Contains(u, StringComparer.OrdinalIgnoreCase))
                    {
                        profile.DiscoveredRevocationUrls.Add(u);
                    }
                }
            }

            // Merge revocation probe results (replacing prior probe for the same Scope + Url)
            if (root.TryGetProperty("revocationProbes", out var probesEl) && probesEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var pEl in probesEl.EnumerateArray())
                {
                    if (pEl.ValueKind != JsonValueKind.Object) continue;
                    var pUrl = pEl.TryGetProperty("url", out var u) ? u.GetString() ?? "" : "";
                    var pProto = pEl.TryGetProperty("protocol", out var pr) ? pr.GetString() ?? "HTTP" : "HTTP";
                    var pScope = pEl.TryGetProperty("scope", out var sc) ? sc.GetString() ?? "OnNetwork" : "OnNetwork";
                    var pReach = pEl.TryGetProperty("reachable", out var rc) && rc.ValueKind == JsonValueKind.True;
                    var pStatus = pEl.TryGetProperty("httpStatus", out var hs) && hs.TryGetInt32(out var stN) ? stN : 0;
                    var pDetail = pEl.TryGetProperty("detail", out var dt) ? dt.GetString() ?? "" : "";
                    if (string.IsNullOrWhiteSpace(pUrl)) continue;

                    var idx = profile.RevocationProbes.FindIndex(x =>
                        string.Equals(x.Scope, pScope, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(x.Url, pUrl, StringComparison.OrdinalIgnoreCase));
                    var item = new RevocationProbeResult(pUrl, pProto, pScope, pReach, pStatus, pDetail);
                    if (idx >= 0) profile.RevocationProbes[idx] = item;
                    else profile.RevocationProbes.Add(item);
                }
            }

            if (root.TryGetProperty("notes", out var notesEl) && notesEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in notesEl.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } text
                        && !profile.RawNotes.Contains(text, StringComparer.Ordinal))
                    {
                        profile.RawNotes.Add(text);
                    }
                }
            }

            // Attach discovered KSP/CSP provider & classification directly onto the matching CA in AdTrustEntries
            if (incomingKspRaw is { Length: > 0 } kspForCa)
            {
                var canonical = LabKeyStorage.CanonicalMode(kspForCa);
                AttachProvider(localCaThumbprint, incomingKspProvider, canonical);
            }
            // Directory inventory may arrive after the local check. Never infer a key match from a shared host or CA name.
            foreach (var key in profile.KeyObservations)
                AttachProvider(key.Thumbprint, key.Configured, CspKspCatalog.Classify(key.Configured), onlyNew: true);

            void AttachProvider(string thumbprint, string provider, string mode, bool onlyNew = false)
            {
                if (string.IsNullOrWhiteSpace(thumbprint) || string.IsNullOrEmpty(mode)) return;
                foreach (var entry in profile.AdTrustEntries.Where(e => string.Equals(e.Thumbprint, thumbprint, StringComparison.OrdinalIgnoreCase)))
                {
                    if (onlyNew && entry.LocalInspected) continue;
                    entry.KspMode = mode;
                    entry.KspProvider = provider;
                    entry.KspObserved = true;
                    entry.LocalInspected = true;
                }
                profile.SyncKeyProtectionFromPerCaInventory();
            }

            profile.DataCollectionImported = true;
            profile.CollectedSourceHost = string.Join(", ", profile.CollectedHosts);
            profile.CollectedAt = Str("collectedAtUtc") ?? DateTimeOffset.UtcNow.ToString("u", CultureInfo.InvariantCulture);
            profile.ObservedFields = observed.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
            return ParseResult<PkiAssessmentProfile>.Ok(profile);
        }
        catch (JsonException ex)
        {
            return ParseResult<PkiAssessmentProfile>.Fail(["Could not parse assessment JSON: " + ex.Message]);
        }
        catch (InvalidOperationException ex)
        {
            return ParseResult<PkiAssessmentProfile>.Fail(["Assessment JSON has a field of the wrong type. " + ex.Message]);
        }
    }

    public static string WriteHtmlReport(PkiAssessmentProfile profile, LabScorecardResult scorecard, DateTimeOffset generatedAt)
    {
        static string H(string? s) => WebUtility.HtmlEncode(s ?? "");
        var telemetry = scorecard.Telemetry ?? profile.ComputeTelemetry();
        var gaugeColor = scorecard.Score >= 75 ? "#0F766E" : scorecard.Score >= 45 ? "#D97706" : "#DC2626";
        var circ = 2.0 * Math.PI * 48.0;
        var filledArc = Math.Round(circ * Math.Clamp(scorecard.Score, 0, 100) / 100.0, 2);
        var circStr = Math.Round(circ, 2).ToString("0.##", CultureInfo.InvariantCulture);
        var filledStr = filledArc.ToString("0.##", CultureInfo.InvariantCulture);

        var groupedCas = profile.GroupedAdTrustCas();
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\">");
        sb.AppendLine("<title>PKI assessment: " + H(profile.EnvironmentName) + "</title>");
        sb.AppendLine("<style>");
        sb.AppendLine("*{box-sizing:border-box}body{font-family:'Segoe UI',system-ui,sans-serif;background:#F8FAFC;color:#0F172A;margin:0;padding:28px;line-height:1.5}");
        sb.AppendLine(".wrap{max-width:1040px;margin:0 auto}.card{background:#fff;border:1px solid #E2E8F0;border-radius:12px;padding:22px;margin-bottom:16px}");
        sb.AppendLine(".hero{display:flex;align-items:center;gap:24px;flex-wrap:wrap}.score-ring{width:116px;height:116px;flex-shrink:0}");
        sb.AppendLine(".badge{display:inline-block;padding:3px 10px;border-radius:12px;font-size:12px;font-weight:600;background:#F0FDFA;color:#0F766E;border:1px solid #99F6E4}");
        sb.AppendLine(".pill{display:inline-block;padding:2px 9px;border-radius:10px;font-size:11px;font-weight:600;background:#F1F5F9;color:#475569}");
        sb.AppendLine(".pill-teal{background:#CCFBF1;color:#115E59}.pill-green{background:#DCFCE7;color:#166534}.pill-amber{background:#FEF3C7;color:#92400E}.pill-red{background:#FEE2E2;color:#991B1B}");
        sb.AppendLine(".risk-chip{display:inline-block;padding:2px 7px;border-radius:8px;font-size:11px;font-weight:600;background:#FEE2E2;color:#991B1B;margin-right:4px}");
        sb.AppendLine(".ok-chip{display:inline-block;padding:2px 7px;border-radius:8px;font-size:11px;font-weight:600;background:#DCFCE7;color:#166534}");
        sb.AppendLine(".tgrid{display:grid;grid-template-columns:repeat(4,1fr);gap:10px;margin:14px 0}.tbox{background:#F8FAFC;border:1px solid #E2E8F0;border-radius:8px;padding:10px;text-align:center}.tval{font-size:20px;font-weight:700}.tlbl{font-size:11px;color:#64748B}");
        sb.AppendLine("table{width:100%;border-collapse:collapse;font-size:13px;margin-top:8px}th,td{text-align:left;padding:8px 10px;border-bottom:1px solid #E2E8F0}th{background:#F8FAFC;color:#475569;font-size:12px}");
        sb.AppendLine(".bar{height:8px;background:#E2E8F0;border-radius:4px;overflow:hidden;margin:4px 0 8px}.fill{height:100%;background:#0F766E}");
        sb.AppendLine(".st-Strong{color:#0F766E;font-weight:600}.st-Partial{color:#B45309;font-weight:600}.st-Gap{color:#B91C1C;font-weight:600}");
        sb.AppendLine(".warn{background:#FFFBEB;border:1px solid #FDE68A;border-radius:8px;padding:10px 14px;color:#92400E;margin-top:10px;font-size:13px}");
        sb.AppendLine(".danger{background:#FEF2F2;border:1px solid #FECACA;border-radius:8px;padding:10px 14px;color:#991B1B;margin-top:10px;font-size:13px}");
        sb.AppendLine(".dr{background:#F0FDFA;border:1px solid #99F6E4;border-radius:8px;padding:10px 14px;color:#115E59;margin-top:10px;font-size:13px}");
        sb.AppendLine(".tabbar{display:flex;align-items:center;justify-content:space-between;gap:10px;flex-wrap:wrap;margin-bottom:16px}");
        sb.AppendLine(".tabs{display:inline-flex;background:#E2E8F0;padding:4px;border-radius:10px;gap:4px}");
        sb.AppendLine(".tab-btn{border:none;background:transparent;padding:8px 16px;border-radius:8px;font-size:13px;font-weight:600;color:#475569;cursor:pointer;transition:all .15s}");
        sb.AppendLine(".tab-btn.active{background:#fff;color:#0F766E;box-shadow:0 1px 3px rgba(15,23,42,.1)}");
        sb.AppendLine(".btn-sec{border:1px solid #CBD5E1;background:#fff;color:#334155;padding:7px 12px;border-radius:8px;font-size:12px;font-weight:600;cursor:pointer}");
        sb.AppendLine(".btn-sec:hover{border-color:#0F766E;color:#0F766E}");
        sb.AppendLine(".pane{display:none}.pane.active{display:block}");
        sb.AppendLine(".subtabs{display:flex;flex-wrap:wrap;gap:6px;margin-bottom:12px}");
        sb.AppendLine(".subtab{border:1px solid #CBD5E1;background:#F8FAFC;color:#334155;padding:5px 11px;border-radius:8px;font-size:12px;font-weight:600;cursor:pointer}");
        sb.AppendLine(".subtab.active{background:#E6F1F0;border-color:#0F766E;color:#0F5C5A}");
        sb.AppendLine("details.acc{background:#fff;border:1px solid #E2E8F0;border-radius:10px;margin-bottom:10px;overflow:hidden}");
        sb.AppendLine("details.acc>summary{list-style:none;cursor:pointer;padding:13px 16px;display:flex;align-items:center;justify-content:space-between;gap:12px;font-weight:600;font-size:14px;background:#fff;user-select:none}");
        sb.AppendLine("details.acc>summary::-webkit-details-marker{display:none}");
        sb.AppendLine("details.acc>summary:hover{background:#F8FAFC}");
        sb.AppendLine("details.acc[open]>summary{border-bottom:1px solid #E2E8F0;background:#F8FAFC}");
        sb.AppendLine(".acc-body{padding:14px 16px}.chev{color:#64748B;font-size:12px;margin-right:8px;display:inline-block;transition:transform .15s}");
        sb.AppendLine("details.acc[open] .chev{transform:rotate(90deg)}");
        sb.AppendLine(".prio-item{display:flex;align-items:flex-start;gap:10px;padding:10px 12px;border:1px solid #E2E8F0;border-radius:8px;background:#F8FAFC;margin-bottom:8px;font-size:13px}");
        sb.AppendLine("@media print{body{background:#fff;padding:0}.tabbar,.subtabs,.no-print{display:none!important}.pane{display:block!important}details.acc{break-inside:avoid}}");
        sb.AppendLine("</style></head><body><div class=\"wrap\">");

        // Always-visible Hero Score + Telemetry Card
        sb.AppendLine("<div class=\"card\"><div class=\"hero\">");
        sb.AppendLine($"<div class=\"score-ring\"><svg width=\"116\" height=\"116\" viewBox=\"0 0 116 116\" role=\"img\" aria-label=\"PKI Security Posture {(scorecard.Started ? scorecard.Score + " out of 100" : "not yet scored")}\">"
            + "<circle cx=\"58\" cy=\"58\" r=\"48\" fill=\"none\" stroke=\"#E2E8F0\" stroke-width=\"10\"/>"
            + (scorecard.Score > 0
                ? $"<circle cx=\"58\" cy=\"58\" r=\"48\" fill=\"none\" stroke=\"{gaugeColor}\" stroke-width=\"10\" stroke-linecap=\"round\" stroke-dasharray=\"{filledStr} {circStr}\" transform=\"rotate(-90 58 58)\"/>"
                : "")
            + $"<text x=\"58\" y=\"56\" text-anchor=\"middle\" font-size=\"30\" font-weight=\"700\" fill=\"#0F172A\">{(scorecard.Started ? scorecard.Score : "–")}</text>"
            + "<text x=\"58\" y=\"74\" text-anchor=\"middle\" font-size=\"11\" fill=\"#64748B\">of 100</text></svg></div>");
        sb.AppendLine("<div style=\"flex:1;min-width:260px\"><span class=\"badge\">PKI Foundry for AD CS · Assessment</span>");
        sb.AppendLine("<h1 style=\"margin:8px 0 4px;font-size:24px\">" + H(profile.EnvironmentName) + "</h1>");
        sb.AppendLine("<p style=\"margin:0;color:#475569;font-size:13px\">Band: <strong>" + H(scorecard.Band) + "</strong> · " + H(scorecard.Summary)
            + " · Generated " + H(generatedAt.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture))
            + (profile.DataCollectionImported ? " · Read by script: " + H(profile.CollectedSourceHost) : " · Answered by hand") + "</p></div></div>");

        sb.AppendLine("<div class=\"tgrid\">");
        sb.AppendLine($"<div class=\"tbox\"><div class=\"tval\" style=\"color:#0F766E\">{telemetry.ObservedFieldCount}</div><div class=\"tlbl\">Read by script</div></div>");
        sb.AppendLine($"<div class=\"tbox\"><div class=\"tval\" style=\"color:#166534\">{telemetry.ConfirmedYesCount}</div><div class=\"tlbl\">Confirmed yes</div></div>");
        sb.AppendLine($"<div class=\"tbox\"><div class=\"tval\" style=\"color:#991B1B\">{telemetry.ConfirmedNoCount}</div><div class=\"tlbl\">Confirmed no</div></div>");
        sb.AppendLine($"<div class=\"tbox\"><div class=\"tval\" style=\"color:#B45309\">{telemetry.UnsureCount}</div><div class=\"tlbl\">Unsure</div></div>");
        sb.AppendLine("</div>");

        if (profile.TrustHygieneRiskCount > 0)
            sb.AppendLine($"<div class=\"danger\"><strong>What AD trusts:</strong> {Words.Count(profile.TrustHygieneRiskCount, "CA certificate")} may be a risk: SHA-1, a weak key, expired, or retired. The technical report lists them.</div>");

        if (profile.UnaccountedRootSubCaCount > 0)
            sb.AppendLine($"<div class=\"danger\"><strong>What the root signed:</strong> {Words.Count(profile.RootIssuedSubCas.Count, "CA certificate")} not revoked, but AD publishes {Words.Count(profile.ExpectedActiveSubCaCount, "active issuing CA")}. {profile.UnaccountedRootSubCaCount} unaccounted for. Find out what each one is, and revoke any that is retired or unknown.</div>");

        if (profile.FlaggedTemplates.Count > 0)
            sb.AppendLine($"<div class=\"warn\"><strong>Weak templates:</strong> {profile.FlaggedTemplates.Count} of {Words.Count(Math.Max(profile.PublishedTemplateTotal, profile.FlaggedTemplates.Count), "published template")} can issue certificates below CNSA 1.0: weak keys, SHA-1, or an old provider.</div>");

        if (scorecard.PenaltyPoints > 0 && !string.IsNullOrWhiteSpace(scorecard.PenaltyReason))
            sb.AppendLine($"<div class=\"danger\"><strong>Software key deduction (-{scorecard.PenaltyPoints} pts · base {scorecard.BaseScore} &rarr; {scorecard.Score}):</strong> {H(scorecard.PenaltyReason)}</div>");

        if (scorecard.DisasterResiliencyVerdict.Length > 0)
            sb.AppendLine("<div class=\"dr\"><strong>If a site fails:</strong> " + H(scorecard.DisasterResiliencyVerdict) + "</div>");
        if (!string.IsNullOrWhiteSpace(scorecard.ValidityAdvisory))
            sb.AppendLine("<div class=\"warn\"><strong>CA lifetimes and NIST IR 8547:</strong> " + H(scorecard.ValidityAdvisory) + "</div>");
        sb.AppendLine("</div>");

        // Build list of available technical sections for the Full Technical Report tab
        var techSections = new List<(string Id, string ShortLabel, string Title, string Badge, string BadgeClass, string BodyHtml)>();
        if (profile.KeyObservations.Count > 0)
            techSections.Add(("sec-keys", "CA keys", "CA key protection", "Local inspection", "pill",
                string.Concat(profile.KeyObservations.Select(k => "<h3>" + H(k.Title) + " · " + H(k.Status)
                    + "</h3><pre style='white-space:pre-wrap;overflow-wrap:anywhere'>" + H(k.Summary + "\n" + k.Details) + "</pre>"))));

        if (groupedCas.Count > 0)
        {
            var t = new StringBuilder();
            t.AppendLine("<table><thead><tr><th>CA</th><th>AD stores</th><th>Key and hash</th><th>Valid from and to</th><th>CSP / KSP</th><th>Risks</th><th>Disposition</th></tr></thead><tbody>");
            foreach (var g in groupedCas)
            {
                var entry = g.Primary;
                var badges = g.Entries.SelectMany(e => e.RiskBadges()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                var riskHtml = badges.Count > 0
                    ? string.Join("", badges.Select(b => $"<span class=\"risk-chip\">{H(b)}</span>"))
                    : "<span class=\"ok-chip\">Clean</span>";
                var keyInfo = string.IsNullOrWhiteSpace(entry.SignatureHash) ? entry.Algorithm : $"{entry.Algorithm} / {entry.SignatureHash}";
                var storesHtml = string.Join(" · ", g.Stores.Select(s => H(AdTrustEntry.StoreLabelOf(s))));
                var subMeta = new List<string>();
                if (!string.IsNullOrWhiteSpace(entry.DnsHostName)) subMeta.Add(entry.DnsHostName);
                if (!string.IsNullOrWhiteSpace(entry.Thumbprint)) subMeta.Add("Thumbprint: " + (entry.Thumbprint.Length > 12 ? entry.Thumbprint[..8] + "..." + entry.Thumbprint[^4..] : entry.Thumbprint));
                var subHtml = subMeta.Count > 0 ? "<br><span style=\"color:#64748B;font-size:11px\">" + H(string.Join(" · ", subMeta)) + "</span>" : "";
                var cnsaBadge = entry.CnsaTimelineBadge();
                var cnsaHtml = cnsaBadge is { } cb
                    ? $"<br><span class=\"pill\" style=\"background:{cb.BgHex};color:{cb.InkHex}\">{H(cb.Label)}</span>"
                    : "";
                var kspLabel = entry.KspCategoryLabel();
                var kspSub = !string.IsNullOrWhiteSpace(entry.KspProvider)
                    ? "<br><span style=\"color:#64748B;font-size:11px\">" + H(entry.KspProvider) + (entry.KspObserved ? " (configured)" : " (declared classification)") + "</span>"
                    : "";
                t.AppendLine($"<tr><td><strong>{H(entry.CaName)}</strong>{subHtml}</td><td>{storesHtml}</td><td>{H(keyInfo)}</td><td>{H(entry.ValidityRangeDisplay)}{cnsaHtml}</td><td>{H(kspLabel)}{kspSub}</td><td>{riskHtml}</td><td>{H(AdTrustEntry.LifecycleLabel(entry.LifecycleStatus))}</td></tr>");
            }
            t.AppendLine("</tbody></table>");
            techSections.Add((
                "sec-trust",
                $"AD ({groupedCas.Count})",
                $"CAs that AD publishes ({groupedCas.Count})",
                profile.TrustHygieneRiskCount > 0 ? Words.Count(profile.TrustHygieneRiskCount, "risk") : $"{groupedCas.Count} clean",
                profile.TrustHygieneRiskCount > 0 ? "pill-red" : "pill-green",
                t.ToString()));
        }

        if (profile.RootIssuedSubCas.Count > 0)
        {
            var t = new StringBuilder();
            t.AppendLine("<p style=\"color:#475569;font-size:13px;margin-top:0\">Active issuing CAs in AD: <strong>" + profile.ExpectedActiveSubCaCount + "</strong> · CA certificates the root issued and nobody revoked: <strong>" + profile.RootIssuedSubCas.Count + "</strong>.</p>");
            t.AppendLine("<table><thead><tr><th>Request</th><th>Common name</th><th>Algorithm</th><th>Valid until</th><th>Serial number</th></tr></thead><tbody>");
            foreach (var sub in profile.RootIssuedSubCas)
                t.AppendLine($"<tr><td>{H(sub.RequestId)}</td><td><strong>{H(sub.CommonName)}</strong></td><td>{H(sub.Algorithm)}</td><td>{H(sub.NotAfter)}</td><td style=\"font-family:Consolas,monospace;font-size:11px\">{H(sub.SerialNumber)}</td></tr>");
            t.AppendLine("</tbody></table>");
            techSections.Add((
                "sec-root",
                $"Root CA ({profile.RootIssuedSubCas.Count})",
                $"What the offline root signed ({profile.RootIssuedSubCas.Count})",
                profile.UnaccountedRootSubCaCount > 0 ? $"{profile.UnaccountedRootSubCaCount} unaccounted for" : "Matches",
                profile.UnaccountedRootSubCaCount > 0 ? "pill-red" : "pill-green",
                t.ToString()));
        }

        if (profile.FlaggedTemplates.Count > 0)
        {
            var t = new StringBuilder();
            t.AppendLine("<table><thead><tr><th>Template</th><th>Algorithm and smallest key</th><th>Severity</th><th>Finding</th></tr></thead><tbody>");
            foreach (var ft in profile.FlaggedTemplates)
                t.AppendLine($"<tr><td><strong>{H(ft.Name)}</strong></td><td>{H(ft.Algorithm)}</td><td class=\"{(ft.Severity == "High" ? "st-Gap" : "st-Partial")}\">{H(ft.Severity)}</td><td>{H(ft.Issue)}</td></tr>");
            t.AppendLine("</tbody></table>");
            techSections.Add((
                "sec-tpl",
                $"Templates ({profile.FlaggedTemplates.Count})",
                $"Weak certificate templates ({profile.FlaggedTemplates.Count})",
                profile.HighRiskTemplateCount > 0 ? $"{profile.HighRiskTemplateCount} high-risk" : $"{profile.FlaggedTemplates.Count} advisory",
                profile.HighRiskTemplateCount > 0 ? "pill-red" : "pill-amber",
                t.ToString()));
        }

        if (profile.DiscoveredCas.Count > 0)
        {
            var t = new StringBuilder();
            t.AppendLine("<table><thead><tr><th>CA</th><th>Server</th><th>Algorithm</th><th>Validity</th><th>Settings read</th></tr></thead><tbody>");
            foreach (var ca in profile.DiscoveredCas)
                t.AppendLine($"<tr><td>{H(ca.CaName)}</td><td>{H(ca.DnsHostName)}</td><td>{H(ca.Algorithm)}</td><td>{ca.ValidityYears}y</td><td>{(ca.LocalInspected ? "<span class=\"st-Strong\">Yes (scripted)</span>" : "<span class=\"st-Partial\">AD only</span>")}</td></tr>");
            t.AppendLine("</tbody></table>");
            var inspCount = profile.DiscoveredCas.Count(c => c.LocalInspected);
            techSections.Add((
                "sec-cas",
                $"Issuing CAs ({profile.DiscoveredCas.Count})",
                $"Issuing CAs found ({profile.DiscoveredCas.Count})",
                $"{inspCount} of {profile.DiscoveredCas.Count} read",
                inspCount == profile.DiscoveredCas.Count ? "pill-green" : "pill-amber",
                t.ToString()));
        }

        if (profile.RevocationProbes.Count > 0)
        {
            var t = new StringBuilder();
            t.AppendLine("<table><thead><tr><th>Context</th><th>Protocol</th><th>Address</th><th>Result</th><th>Detail</th></tr></thead><tbody>");
            foreach (var p in profile.RevocationProbes)
                t.AppendLine($"<tr><td>{H(p.Scope)}</td><td>{H(p.Protocol)}</td><td style=\"word-break:break-all\">{H(p.Url)}</td><td class=\"{(p.Reachable ? "st-Strong" : "st-Gap")}\">{(p.Reachable ? "Reachable" : "Failed")}</td><td>{H(p.Detail)}</td></tr>");
            t.AppendLine("</tbody></table>");
            var okProbes = profile.RevocationProbes.Count(p => p.Reachable);
            techSections.Add((
                "sec-probes",
                $"Revocation ({profile.RevocationProbes.Count})",
                $"Revocation checks ({profile.RevocationProbes.Count})",
                $"{okProbes} of {profile.RevocationProbes.Count} passed",
                okProbes == profile.RevocationProbes.Count ? "pill-green" : "pill-red",
                t.ToString()));
        }

        if (telemetry.UnsureItems.Count > 0)
        {
            var t = new StringBuilder();
            t.AppendLine("<p style=\"color:#475569;font-size:13px;margin-top:0\">An answer marked <strong>Unsure</strong> scores nothing until you confirm it.</p>");
            t.AppendLine("<table><thead><tr><th>Pillar</th><th>Control</th><th>How to check</th></tr></thead><tbody>");
            foreach (var item in telemetry.UnsureItems)
                t.AppendLine($"<tr><td>{H(item.Category)}</td><td><strong>{H(item.Title)}</strong></td><td>{H(item.HowToVerify)}</td></tr>");
            t.AppendLine("</tbody></table>");
            techSections.Add((
                "sec-unsure",
                $"To confirm ({telemetry.UnsureItems.Count})",
                $"Answers to confirm ({telemetry.UnsureItems.Count})",
                $"{telemetry.UnsureItems.Count} to confirm",
                "pill-amber",
                t.ToString()));
        }

        if (profile.RawNotes.Count > 0)
        {
            var t = new StringBuilder();
            t.AppendLine("<ul style=\"margin:0;padding-left:20px;font-size:13px\">");
            foreach (var note in profile.RawNotes)
                t.AppendLine("<li style=\"margin-bottom:4px\">" + H(note) + "</li>");
            t.AppendLine("</ul>");
            techSections.Add((
                "sec-notes",
                $"Notes ({profile.RawNotes.Count})",
                $"Notes and differences between CAs ({profile.RawNotes.Count})",
                Words.Count(profile.RawNotes.Count, "note"),
                "pill",
                t.ToString()));
        }

        // Top View Switcher: Executive Summary vs Full Technical Report + Print/PDF button
        sb.AppendLine("<div class=\"tabbar no-print\">");
        sb.AppendLine("<div class=\"tabs\" role=\"tablist\">");
        sb.AppendLine("<button id=\"tab-exec\" class=\"tab-btn active\" role=\"tab\" aria-selected=\"true\" onclick=\"showMainTab('exec')\">Summary</button>");
        sb.AppendLine($"<button id=\"tab-full\" class=\"tab-btn\" role=\"tab\" aria-selected=\"false\" onclick=\"showMainTab('full')\">Technical report</button>");
        sb.AppendLine("</div>");
        sb.AppendLine("<button class=\"btn-sec\" onclick=\"preparePrint()\">Print or save as PDF</button>");
        sb.AppendLine("</div>");

        // =====================================================================
        // TAB 1: EXECUTIVE SUMMARY (The seven areas open + Remediation collapsed)
        // =====================================================================
        sb.AppendLine("<div id=\"pane-exec\" class=\"pane active\">");

        sb.AppendLine("<div class=\"card\"><h2 style=\"margin-top:0;font-size:18px\">The seven areas</h2>");
        foreach (var pillar in scorecard.Pillars)
        {
            var barColor = pillar.Percent >= 80 ? "#15803D" : pillar.Percent >= 50 ? "#0F766E" : "#D97706";
            sb.AppendLine("<div style=\"margin-bottom:14px\"><div style=\"display:flex;justify-content:space-between;font-weight:600;font-size:14px\"><span>"
                + H(pillar.Name) + "</span><span>" + pillar.Earned + " / " + pillar.Max + " (" + pillar.Percent + "%)</span></div>");
            sb.AppendLine($"<div class=\"bar\"><div class=\"fill\" style=\"width:{pillar.Percent}%;background:{barColor}\"></div></div>");
            sb.AppendLine("<table><thead><tr><th>Control</th><th>Score</th><th>Status</th><th>What was found</th></tr></thead><tbody>");
            foreach (var item in pillar.Items)
                sb.AppendLine("<tr><td>" + H(item.Title) + "</td><td>" + item.Earned + "/" + item.Max + "</td><td class=\"st-" + item.Status + "\">" + item.Status + "</td><td>" + H(item.CurrentState) + "</td></tr>");
            sb.AppendLine("</tbody></table></div>");
        }
        sb.AppendLine("</div>");

        if (scorecard.Started && scorecard.NextTimeRecommendations.Count > 0)
        {
            sb.AppendLine("<details class=\"acc\">");
            sb.AppendLine($"<summary><span><span class=\"chev\">&#x25B8;</span>What to do first</span><span class=\"pill pill-teal\">{Words.Count(scorecard.NextTimeRecommendations.Count, "recommendation")}</span></summary>");
            sb.AppendLine("<div class=\"acc-body\">");
            foreach (var gap in scorecard.NextTimeRecommendations)
            {
                var gain = gap.Max - gap.Earned;
                var ptCls = gain >= 5 ? "pill-red" : gain >= 3 ? "pill-amber" : "pill-teal";
                sb.AppendLine($"<div class=\"prio-item\"><span class=\"pill {ptCls}\" style=\"white-space:nowrap\">+{gain} pts</span><div><strong>[{H(gap.Category)}] {H(gap.Title)}</strong><div style=\"color:#475569;margin-top:2px\">{H(gap.NextTime)}</div></div></div>");
            }
            sb.AppendLine("</div></details>");
        }

        sb.AppendLine("<details class=\"acc\">");
        sb.AppendLine("<summary><span><span class=\"chev\">&#x25B8;</span>" + H(LabKeyStorage.AuthorCommentaryTitle) + "</span><span class=\"pill\">Note</span></summary>");
        sb.AppendLine("<div class=\"acc-body\" style=\"font-size:13px;color:#334155\">");
        sb.AppendLine("<div style=\"display:grid;grid-template-columns:1fr 1fr;gap:10px\">");
        void Note(string title, string body) =>
            sb.AppendLine("<div style=\"border:1px solid #E2E8F0;border-radius:8px;padding:10px 12px\"><strong>" + H(title) + "</strong><div style=\"color:#64748B;margin-top:4px\">" + H(body) + "</div></div>");
        Note(LabKeyStorage.OnHostTitle, LabKeyStorage.OnHostBody);
        Note(LabKeyStorage.OffHostTitle, LabKeyStorage.OffHostBody);
        Note(LabKeyStorage.OnlineTitle, LabKeyStorage.OnlineBody);
        Note(LabKeyStorage.OfflineTitle, LabKeyStorage.OfflineBody);
        sb.AppendLine("</div></div></details>");

        if (techSections.Count > 0)
        {
            sb.AppendLine("<div class=\"card no-print\" style=\"display:flex;align-items:center;justify-content:space-between;gap:12px;flex-wrap:wrap;background:#F8FAFC\">");
            sb.AppendLine($"<div style=\"font-size:13px;color:#334155\">The <strong>technical report</strong> has the evidence: what AD trusts, templates, revocation checks, answers to confirm and differences between CAs.</div>");
            sb.AppendLine("<button class=\"btn-sec\" onclick=\"showMainTab('full')\">Open the technical report &rsaquo;</button>");
            sb.AppendLine("</div>");
        }

        sb.AppendLine("</div>"); // end pane-exec

        // =====================================================================
        // TAB 2: FULL TECHNICAL REPORT (Unified tabbed/collapsible evidence block)
        // =====================================================================
        sb.AppendLine("<div id=\"pane-full\" class=\"pane\">");

        sb.AppendLine("<div class=\"card\">");
        sb.AppendLine("<div style=\"display:flex;align-items:center;justify-content:space-between;gap:10px;flex-wrap:wrap;margin-bottom:10px\">");
        sb.AppendLine("<h2 style=\"margin:0;font-size:18px\">Evidence</h2>");
        sb.AppendLine("<div class=\"no-print\" style=\"display:flex;gap:6px\">");
        sb.AppendLine("<button class=\"btn-sec\" onclick=\"setAllTech(true)\">Expand all</button>");
        sb.AppendLine("<button class=\"btn-sec\" onclick=\"setAllTech(false)\">Collapse all</button>");
        sb.AppendLine("</div></div>");

        if (techSections.Count == 0)
        {
            sb.AppendLine("<p style=\"color:#64748B;font-size:13px;margin:0\">No script results were imported.</p>");
        }
        else
        {
            sb.AppendLine("<div class=\"subtabs no-print\">");
            sb.AppendLine("<button class=\"subtab active\" data-target=\"all\" onclick=\"selectTechSection('all',this)\">All</button>");
            foreach (var sec in techSections)
                sb.AppendLine($"<button class=\"subtab\" data-target=\"{sec.Id}\" onclick=\"selectTechSection('{sec.Id}',this)\">{H(sec.ShortLabel)}</button>");
            sb.AppendLine("</div>");

            foreach (var sec in techSections)
            {
                sb.AppendLine($"<details id=\"{sec.Id}\" class=\"acc tech-sec\">");
                sb.AppendLine($"<summary><span><span class=\"chev\">&#x25B8;</span>{sec.Title}</span><span class=\"pill {sec.BadgeClass}\">{H(sec.Badge)}</span></summary>");
                sb.AppendLine("<div class=\"acc-body\">" + sec.BodyHtml + "</div></details>");
            }
        }
        sb.AppendLine("</div>");

        // Also include collapsible The seven areas & Roadmap inside Full Report view so Full Report is complete end-to-end
        sb.AppendLine("<details class=\"acc\">");
        sb.AppendLine($"<summary><span><span class=\"chev\">&#x25B8;</span>Every control</span><span class=\"pill pill-teal\">{scorecard.Score}/100</span></summary>");
        sb.AppendLine("<div class=\"acc-body\">");
        foreach (var pillar in scorecard.Pillars)
        {
            var barColor = pillar.Percent >= 80 ? "#15803D" : pillar.Percent >= 50 ? "#0F766E" : "#D97706";
            sb.AppendLine("<div style=\"margin-bottom:14px\"><div style=\"display:flex;justify-content:space-between;font-weight:600;font-size:14px\"><span>"
                + H(pillar.Name) + "</span><span>" + pillar.Earned + " / " + pillar.Max + " (" + pillar.Percent + "%)</span></div>");
            sb.AppendLine($"<div class=\"bar\"><div class=\"fill\" style=\"width:{pillar.Percent}%;background:{barColor}\"></div></div>");
            sb.AppendLine("<table><thead><tr><th>Control</th><th>Score</th><th>Status</th><th>What was found</th></tr></thead><tbody>");
            foreach (var item in pillar.Items)
                sb.AppendLine("<tr><td>" + H(item.Title) + "</td><td>" + item.Earned + "/" + item.Max + "</td><td class=\"st-" + item.Status + "\">" + item.Status + "</td><td>" + H(item.CurrentState) + "</td></tr>");
            sb.AppendLine("</tbody></table></div>");
        }
        sb.AppendLine("</div></details>");

        sb.AppendLine("</div>"); // end pane-full

        sb.AppendLine("<script>");
        sb.AppendLine("function showMainTab(id){document.querySelectorAll('.pane').forEach(p=>p.classList.remove('active'));document.querySelectorAll('.tab-btn').forEach(b=>{b.classList.remove('active');b.setAttribute('aria-selected','false');});document.getElementById('pane-'+id).classList.add('active');var btn=document.getElementById('tab-'+id);btn.classList.add('active');btn.setAttribute('aria-selected','true');}");
        sb.AppendLine("function setAllTech(open){document.querySelectorAll('.tech-sec').forEach(d=>{d.style.display='';d.open=open;});}");
        sb.AppendLine("function selectTechSection(id,el){document.querySelectorAll('.subtab').forEach(b=>b.classList.remove('active'));if(el)el.classList.add('active');document.querySelectorAll('.tech-sec').forEach(d=>{if(id==='all'){d.style.display='';d.open=false;}else if(d.id===id){d.style.display='';d.open=true;}else{d.style.display='none';d.open=false;}});}");
        sb.AppendLine("function preparePrint(){document.querySelectorAll('details.acc').forEach(d=>{d.style.display='';d.open=true;});window.print();}");
        sb.AppendLine("</script>");
        sb.AppendLine(scorecard.Hardened?.Html);
        sb.AppendLine("</div></body></html>");
        return sb.ToString();
    }

    public static string WriteMarkdownReport(PkiAssessmentProfile profile, LabScorecardResult scorecard, DateTimeOffset generatedAt)
    {
        var telemetry = scorecard.Telemetry ?? profile.ComputeTelemetry();
        var sb = new StringBuilder();
        sb.AppendLine("# PKI assessment: " + profile.EnvironmentName);
        sb.AppendLine();
        sb.AppendLine("- **Score:** " + scorecard.Score + "/100 (" + scorecard.Band + ")"
            + (scorecard.PenaltyPoints > 0 ? $" [Base {scorecard.BaseScore} minus {scorecard.PenaltyPoints} pt Online CA Software Key Exfiltration Deduction]" : ""));
        if (scorecard.PenaltyPoints > 0 && !string.IsNullOrWhiteSpace(scorecard.PenaltyReason))
            sb.AppendLine("- **Software key deduction:** -" + scorecard.PenaltyPoints + " points. " + scorecard.PenaltyReason);
        sb.AppendLine("- **Summary:** " + scorecard.Summary);
        sb.AppendLine("- **How it was answered:** " + (profile.DataCollectionImported ? "By hand and by script (" + profile.CollectedSourceHost + ")" : "By hand"));
        sb.AppendLine($"- **Answers:** {telemetry.ObservedFieldCount} read by script · {telemetry.ConfirmedYesCount} yes · {telemetry.ConfirmedNoCount} no · {telemetry.UnsureCount} unsure");
        sb.AppendLine("- **Generated:** " + generatedAt.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture));
        if (scorecard.DisasterResiliencyVerdict.Length > 0)
            sb.AppendLine("- **If a site fails:** " + scorecard.DisasterResiliencyVerdict);
        if (profile.TrustHygieneRiskCount > 0)
            sb.AppendLine($"- **What AD trusts:** {Words.Count(profile.TrustHygieneRiskCount, "CA certificate")} may be a risk: SHA-1, a weak key, expired, or retired.");
        if (!string.IsNullOrWhiteSpace(scorecard.ValidityAdvisory))
            sb.AppendLine("- **CA lifetimes and NIST IR 8547:** " + scorecard.ValidityAdvisory);
        sb.AppendLine();

        if (profile.KeyObservations.Count > 0)
        {
            sb.AppendLine("## CA key protection").AppendLine();
            foreach (var k in profile.KeyObservations)
                sb.AppendLine("    " + (k.Title + " · " + k.Status + "\n" + k.Summary + "\n" + k.Details)
                    .Replace("\n", "\n    ")).AppendLine();
        }

        var groupedMdCas = profile.GroupedAdTrustCas();
        if (groupedMdCas.Count > 0)
        {
            sb.AppendLine("## CAs that AD publishes");
            sb.AppendLine();
            foreach (var g in groupedMdCas)
            {
                var entry = g.Primary;
                var badges = g.Entries.SelectMany(e => e.RiskBadges()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                var risk = badges.Count > 0 ? " [" + string.Join(", ", badges) + "]" : "";
                var stores = string.Join(", ", g.Stores.Select(AdTrustEntry.StoreLabelOf));
                var thumbNote = g.HasDuplicateName && !string.IsNullOrWhiteSpace(entry.Thumbprint) ? $", thumbprint `{entry.Thumbprint[..Math.Min(8, entry.Thumbprint.Length)]}`" : "";
                var cnsaNote = entry.CnsaTimelineBadge() is { } cb ? $", {cb.Label}" : "";
                var kspNote = !string.IsNullOrWhiteSpace(entry.KspProvider)
                    ? $", KSP: {entry.KspProvider} ({entry.KspCategoryLabel()})"
                    : !string.IsNullOrWhiteSpace(entry.KspMode) ? $", KSP: {entry.KspCategoryLabel()}" : "";
                sb.AppendLine($"- **{entry.CaName}** ({stores} · {entry.Algorithm} / {entry.SignatureHash}, valid {entry.ValidityRangeDisplay}{cnsaNote}{kspNote}{thumbNote}){risk}: {AdTrustEntry.LifecycleLabel(entry.LifecycleStatus)}");
            }
            sb.AppendLine();
        }

        if (profile.RootIssuedSubCas.Count > 0)
        {
            sb.AppendLine("## What the offline root signed");
            sb.AppendLine();
            sb.AppendLine($"- Expected active Issuing CAs in AD: **{profile.ExpectedActiveSubCaCount}** · Unrevoked in Root CA DB: **{profile.RootIssuedSubCas.Count}**");
            foreach (var sub in profile.RootIssuedSubCas)
                sb.AppendLine($"- **Req #{sub.RequestId} · {sub.CommonName}** ({sub.Algorithm}, expires {sub.NotAfter}, serial `{sub.SerialNumber}`)");
            sb.AppendLine();
        }

        if (profile.FlaggedTemplates.Count > 0)
        {
            sb.AppendLine("## Weak certificate templates");
            sb.AppendLine();
            foreach (var t in profile.FlaggedTemplates)
                sb.AppendLine($"- **[{t.Severity}] {t.Name}** ({t.Algorithm}): {t.Issue}");
            sb.AppendLine();
        }

        if (profile.DiscoveredCas.Count > 0)
        {
            sb.AppendLine("## Issuing CAs found");
            sb.AppendLine();
            foreach (var ca in profile.DiscoveredCas)
                sb.AppendLine($"- **{ca.CaName}** (`{ca.DnsHostName}`, {ca.Algorithm}, {ca.ValidityYears}y): {(ca.LocalInspected ? "settings read" : "AD only")}");
            sb.AppendLine();
        }

        if (profile.RevocationProbes.Count > 0)
        {
            sb.AppendLine("## Revocation checks");
            sb.AppendLine();
            foreach (var p in profile.RevocationProbes)
                sb.AppendLine($"- **[{p.Scope} · {p.Protocol}]** `{p.Url}`: **{(p.Reachable ? "Reachable" : "Failed")}** ({p.Detail})");
            sb.AppendLine();
        }

        if (telemetry.UnsureItems.Count > 0)
        {
            sb.AppendLine("## Answers to confirm");
            sb.AppendLine();
            foreach (var item in telemetry.UnsureItems)
                sb.AppendLine($"- **[Unsure · {item.Category}] {item.Title}:** {item.HowToVerify}");
            sb.AppendLine();
        }

        if (profile.RawNotes.Count > 0)
        {
            sb.AppendLine("## Notes and differences between CAs");
            sb.AppendLine();
            foreach (var note in profile.RawNotes)
                sb.AppendLine("- " + note);
            sb.AppendLine();
        }

        foreach (var pillar in scorecard.Pillars)
        {
            sb.AppendLine("## " + pillar.Name + " (" + pillar.Earned + "/" + pillar.Max + ", " + pillar.Percent + "%)");
            sb.AppendLine();
            foreach (var item in pillar.Items)
                sb.AppendLine("- **" + item.Title + "** [" + item.Status + ", " + item.Earned + "/" + item.Max + "]: " + item.CurrentState);
            sb.AppendLine();
        }
        if (scorecard.Started && scorecard.NextTimeRecommendations.Count > 0)
        {
            sb.AppendLine("## What to do first");
            sb.AppendLine();
            var idx = 1;
            foreach (var gap in scorecard.NextTimeRecommendations)
                sb.AppendLine($"{idx++}. **[{gap.Category}] {gap.Title}** (+{gap.Max - gap.Earned} pts): {gap.NextTime}");
        }
        sb.AppendLine(scorecard.Hardened?.Markdown);
        return sb.ToString();
    }
}
