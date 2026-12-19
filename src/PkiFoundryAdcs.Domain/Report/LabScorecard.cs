using System.Globalization;

namespace PkiFoundryAdcs.Domain;

public enum ScoreStatus
{
    Strong,
    Partial,
    Gap
}

public sealed record ScoreItem(
    string Category,
    string Title,
    int Earned,
    int Max,
    ScoreStatus Status,
    string CurrentState,
    string? NextTime);

public sealed record ScorePillar(
    string Name,
    int Earned,
    int Max,
    IReadOnlyList<ScoreItem> Items)
{
    public int Percent => Max == 0 ? 0 : (int)Math.Round(Earned * 100.0 / Max, MidpointRounding.AwayFromZero);
}

public sealed record LabScorecardResult(
    int Score,
    int MaxScore,
    string Band,
    string Summary,
    IReadOnlyList<ScorePillar> Pillars,
    IReadOnlyList<ScoreItem> NextTimeRecommendations)
{
    /// <summary>Raw 7-pillar score before any explicit exfiltration-risk deduction.</summary>
    public int BaseScore { get; init; }

    /// <summary>Explicit negative risk deduction applied (e.g., 10 pts for Online Enterprise Issuing CA on Pure Software keys).</summary>
    public int PenaltyPoints { get; init; }

    /// <summary>Plain-English explanation of any applied deduction, or null when none applies.</summary>
    public string? PenaltyReason { get; init; }

    /// <summary>Plain-English datacenter/region failure survivability summary.</summary>
    public string DisasterResiliencyVerdict { get; init; } = "";

    /// <summary>NIST IR 8547 (2030/2035) CA certificate lifetime advisory when applicable, or null.</summary>
    public string? ValidityAdvisory { get; init; }

    /// <summary>Response and script-collection telemetry for Assessment Mode (null for Build labs).</summary>
    public AssessmentTelemetry? Telemetry { get; init; }
}

/// <summary>
/// Evaluates a PKI lab or existing AD CS assessment across seven engineering pillars (0–100), including
/// separate Online Issuing CA vs. Offline Root CA private key protection, Disaster Resiliency (datacenter/region
/// failure survivability), and NIST IR 8547 CA lifetime alignment.
/// Scores strictly award 0 for 'Unsure' in Assessment mode (so fresh assessments start at 0/100) and apply an
/// explicit -10 pt exfiltration deduction when an Online CA is confirmed on Pure Software keys (never deducted
/// for an air-gapped Offline Root CA).
/// </summary>
public static class LabScorecard
{
    public const int OnlineSoftwareKeyPenalty = 10;

    public static LabScorecardResult Evaluate(LabProject project, IReadOnlyList<PlannedModule> journey)
    {
        var design = DesignAnswers.Latest(project.Answers);
        var plan = LabInventory.Plan(project);
        var hierarchies = LabHierarchies.All(design);
        var forest = JourneyPlanner.ForestMode(project) ?? JourneyPlanner.ForestNew;
        var hierarchy = JourneyPlanner.EffectiveHierarchy(JourneyPlanner.HierarchyAnswer(project), forest);
        var revocation = DesignAnswers.Value(project, DesignAnswers.QuestionRevocation);
        var kspChoice = LabKeyStorage.CanonicalMode(LabKeyStorage.Choice(design));

        var hasDr = LabDesigner.Has(LabDesigner.DisasterResiliency, design);
        var caRecorded = project.CaInstalls.Count > 0
            || journey.Any(step => step.Availability == ModuleAvailability.Recorded && LabCa.IsCaStep(step.Module.Id));
        var realLabFile = project.Observations.Any(item =>
            ObservationStore.IsCurrent(item)
            && !item.Synthetic
            && item.ModuleId is ObservationStore.ReadinessModule or ObservationStore.DirectoryCheckModule);
        var bindRecorded = journey.Any(step =>
            step.Module.Id == "lab-hw-key-protection" && step.Availability == ModuleAvailability.Recorded);
        var profile = new PkiPostureSnapshot
        {
            Hierarchy = hierarchy,
            HierarchyConfirmed = caRecorded || realLabFile,
            CryptoConfirmed = caRecorded,
            ValidityConfirmed = caRecorded,
            OnlineKspConfirmed = kspChoice == LabKeyStorage.QuasiHardware ? bindRecorded : caRecorded,
            HasActiveDirectory = forest != JourneyPlanner.ForestNone,
            HasJumpServer = LabDesigner.Has(LabDesigner.Tier0Jump, design),
            PrimaryKeyAlgorithm = DesignAnswers.LabKeyAlgorithm(design) ?? "",
            HasMlDsa = hierarchies.Any(h => h.IsMlDsa),
            HasClassical = hierarchies.Any(h => h.IsClassical),
            ClassicalAlgorithmsSummary = string.Join(", ", hierarchies.Where(h => h.IsClassical).Select(h => h.KeyAlgorithm)),
            RootValidityYears = LabCa.RootValidityYears(design),
            IssuingValidityYears = LabCa.IssuingValidityYears(design),
            ValidityAdvisory = LabCa.ValidityAdvisory(design),
            KspMode = kspChoice,
            OfflineRootKspMode = kspChoice,
            CustomKspName = LabKeyStorage.Name(project),
            HasHttpCdp = plan.Machines.Any(m => m.ReadinessRole == "publication"),
            HttpCdpUrl = LabUrls.Http(project),
            HasOcsp = revocation == "crl-ocsp" && plan.Machines.Any(m => m.Key == LabNames.Ocsp),
            HasPqcOcsp = plan.Machines.Any(m => m.Key == LabNames.OcspPqc),
            NeedsPqcOcsp = LabHierarchies.NeedsPqcOcsp(design),
            HasCrlAutomation = LabDesigner.Has(LabDesigner.CrlAutomation, design),
            HasRedundantHttpRevocation = hasDr && plan.Machines.Any(m => m.Key == LabNames.PkiWebDr),
            HasRedundantIssuingCa = hasDr && plan.Machines.Any(m => m.Key == LabNames.IssuingCaDr),
            HasRedundantOcsp = hasDr && plan.Machines.Any(m => m.Key == LabNames.OcspDr),
            HasAutomatedDbBackup = LabDesigner.Has(LabDesigner.AutoBackup, design),
            HasPracticedBackupDrill = LabDesigner.Has(LabDesigner.Backup, design),
            HasTier0Hardening = LabDesigner.Has(LabDesigner.Tier0Hardening, design),
            HasSecurityBaseline = LabDesigner.Has(LabDesigner.Baseline, design),
            HasRoleSeparation = LabDesigner.Has(LabDesigner.Roles, design),
            HasDenyInboundFirewall = design.TryGetValue(LabFirewall.QuestionPosture, out var fw) && fw == LabFirewall.DenyInbound,
            HasStaticRpc = (design.TryGetValue(LabFirewall.QuestionCaRpc, out var caRpc) && caRpc == LabFirewall.Static)
                || (design.TryGetValue(LabFirewall.QuestionDcRpc, out var dcRpc) && dcRpc == LabFirewall.Static),
            HasKeyCeremony = LabDesigner.Has(LabDesigner.KeyCeremony, design),
            CeremonyMode = LabCeremony.DesignMode(design),
            RatificationRequired = LabRatification.IsRequired(project),
            RatifiedStepCount = project.StepRatifications.Count,
            SoloDrillCount = project.StepRatifications.Count(r => r.SoloDrill),
            HasCaAuditing = project.CaInstalls.Any(c => c.AuditLines),
            HasPkiAlerting = LabDesigner.Has(LabDesigner.PkiAlerts, design),
            JumpServerName = plan.Machines.FirstOrDefault(m => m.Key == LabNames.JumpServer)?.Name ?? "PKIJMP01"
        };

        // 7. Execution & Verification Coverage (10 pts) for Build Labs
        var execItems = new List<ScoreItem>();
        var totalSteps = journey.Count;
        var recordedSteps = journey.Count(s => s.Availability == ModuleAvailability.Recorded);
        var pctSteps = totalSteps == 0 ? 0 : (double)recordedSteps / totalSteps;
        var stepEarned = (int)Math.Round(pctSteps * 6.0, MidpointRounding.AwayFromZero);
        execItems.Add(new ScoreItem(
            "Execution & Verification",
            "Planned build & test step completion",
            stepEarned,
            6,
            stepEarned >= 6 ? ScoreStatus.Strong : stepEarned >= 3 ? ScoreStatus.Partial : ScoreStatus.Gap,
            recordedSteps + " of " + totalSteps + " planned lab steps recorded (" + (int)Math.Round(pctSteps * 100) + "%).",
            recordedSteps < totalSteps ? "Complete and record the remaining " + (totalSteps - recordedSteps) + " step(s) so the as-built record is 100% attested." : null));

        var realObs = project.Observations.Count(o => ObservationStore.IsCurrent(o) && !o.Synthetic);
        var syntheticObs = project.Observations.Count(o => ObservationStore.IsCurrent(o) && o.Synthetic);
        var testSteps = journey.Where(s => JourneyPlanner.PhaseOf(s.Module) == JourneyPlanner.PhaseTest).ToList();
        var recordedTests = testSteps.Count(s => s.Availability == ModuleAvailability.Recorded);
        var evEarned = (realObs > 0 ? 2 : 0) + (testSteps.Count > 0 && recordedTests == testSteps.Count ? 2 : recordedTests > 0 ? 1 : 0);
        execItems.Add(new ScoreItem(
            "Execution & Verification",
            "Real server evidence & end-to-end validation tests",
            evEarned,
            4,
            evEarned == 4 ? ScoreStatus.Strong : evEarned > 0 ? ScoreStatus.Partial : ScoreStatus.Gap,
            realObs + " real observation file(s) imported"
                + (syntheticObs > 0 ? " (" + syntheticObs + " synthetic)" : "")
                + "; " + recordedTests + " of " + testSteps.Count + " validation test step(s) recorded.",
            evEarned == 4
                ? null
                : "Import real readiness/directory check JSON from your VMs (no synthetic fixtures) and complete all Finish & Test exercises (KDC, Server TLS, ML-DSA chain, Smart Card, DR)."));

        return EvaluateCore(profile, new ScorePillar("Execution & Verification", execItems.Sum(i => i.Earned), execItems.Sum(i => i.Max), execItems), isAssessment: false);
    }

    /// <summary>
    /// Scores an existing AD CS PKI assessment using the exact same six architecture, cryptography, revocation,
    /// disaster resiliency, hardening, and governance criteria as Design &amp; Build labs, paired with an
    /// Evidence Confidence pillar. Every 'Unsure' control scores 0 so untouched assessments start cleanly at 0/100.
    /// </summary>
    public static LabScorecardResult EvaluateAssessment(PkiAssessmentProfile assessment)
    {
        var designMap = assessment.ToDesignAnswers();
        var primaryAlg = DesignAnswers.LabKeyAlgorithm(designMap) ?? assessment.KeyAlgorithm;
        var isMlDsa = primaryAlg.StartsWith("ML-DSA", StringComparison.OrdinalIgnoreCase) || assessment.HasParallelMlDsa;
        var isClassical = primaryAlg.StartsWith("RSA", StringComparison.OrdinalIgnoreCase) || primaryAlg.StartsWith("ECDSA", StringComparison.OrdinalIgnoreCase);

        var hierarchyConfirmed = assessment.OfflineRootIsolation != AssessAnswer.Unsure;

        var cryptoConfirmed = assessment.Cnsa10CryptoFloor != AssessAnswer.Unsure
            || assessment.ParallelMlDsa == AssessAnswer.Yes
            || assessment.IsObserved("keyAlgorithm")
            || assessment.IsObserved("meetsCnsa10Floor")
            || assessment.FlaggedTemplates.Count > 0
            || assessment.LeafWeakKeyCount > 0
            || assessment.LeafSha1Count > 0;

        var validityConfirmed = assessment.ValidityAligned != AssessAnswer.Unsure
            || assessment.CleanAdTrustStores != AssessAnswer.Unsure
            || assessment.IsObserved("rootValidityYears")
            || assessment.IsObserved("issuingValidityYears")
            || assessment.IsObserved("validityAligned")
            || assessment.TrustHygieneRiskCount > 0;

        var namedKsp = string.IsNullOrWhiteSpace(assessment.KspMode)
            ? ""
            : LabKeyStorage.CanonicalMode(assessment.KspMode);
        var effectiveKsp = namedKsp is LabKeyStorage.Software or LabKeyStorage.QuasiHardware or LabKeyStorage.Custom or LabKeyStorage.Native
            ? namedKsp
            : "";
        var onlineKspConfirmed = effectiveKsp.Length > 0
            && (assessment.IsObserved("kspMode") || assessment.HardwareKeyProtection != AssessAnswer.Unsure);

        var effectiveOfflineRootKsp = !string.IsNullOrWhiteSpace(assessment.OfflineRootKeyMode)
            ? LabKeyStorage.CanonicalMode(assessment.OfflineRootKeyMode)
            : LabKeyStorage.Software;

        var offlineRootKeyConfirmed = assessment.OfflineRootKeyProtection != AssessAnswer.Unsure
            || !string.IsNullOrWhiteSpace(assessment.OfflineRootKeyMode)
            || assessment.HasKeyCeremony;

        var showAdvisory = validityConfirmed
            || cryptoConfirmed
            || string.Equals(assessment.KeyAlgorithm, "RSA-2048", StringComparison.OrdinalIgnoreCase);

        var snapshot = new PkiPostureSnapshot
        {
            Hierarchy = assessment.Hierarchy,
            HierarchyConfirmed = hierarchyConfirmed,
            CryptoConfirmed = cryptoConfirmed,
            ValidityConfirmed = validityConfirmed,
            OnlineKspConfirmed = onlineKspConfirmed,
            HasActiveDirectory = assessment.Hierarchy.StartsWith("ad-", StringComparison.OrdinalIgnoreCase),
            HasJumpServer = assessment.HasJumpServer,
            PrimaryKeyAlgorithm = primaryAlg,
            HasMlDsa = isMlDsa,
            HasClassical = isClassical,
            ClassicalAlgorithmsSummary = isClassical ? primaryAlg : "",
            RootValidityYears = assessment.RootValidityYears,
            IssuingValidityYears = assessment.IssuingValidityYears,
            ValidityAdvisory = showAdvisory ? LabCa.ValidityAdvisory(designMap) : null,
            KspMode = effectiveKsp,
            OfflineRootKspMode = effectiveOfflineRootKsp,
            OfflineRootKeyConfirmed = offlineRootKeyConfirmed,
            OfflineRootKeyUnprotected = assessment.OfflineRootKeyProtection == AssessAnswer.No,
            CustomKspName = effectiveKsp == LabKeyStorage.Custom
                ? (string.IsNullOrWhiteSpace(assessment.KspMode) ? "custom provider" : "named custom provider")
                : null,
            HasHttpCdp = assessment.HasHttpCdp,
            HttpCdpUrl = string.IsNullOrWhiteSpace(assessment.HttpCdpUrl) ? "HTTP CDP/AIA configured" : assessment.HttpCdpUrl,
            HasOcsp = assessment.HasOcsp,
            HasPqcOcsp = assessment.HasPqcOcsp,
            NeedsPqcOcsp = isMlDsa && isClassical && assessment.HasOcsp,
            HasCrlAutomation = assessment.HasCrlAutomation,
            HasRedundantHttpRevocation = assessment.HasRedundantHttpRevocation,
            HasRedundantIssuingCa = assessment.HasRedundantIssuingCa,
            HasRedundantOcsp = assessment.HasRedundantOcsp,
            HasAutomatedDbBackup = assessment.HasAutomatedDbBackup,
            HasPracticedBackupDrill = assessment.HasPracticedBackupDrill,
            HasTier0Hardening = assessment.HasTier0Hardening,
            HasSecurityBaseline = assessment.HasSecurityBaseline,
            HasRoleSeparation = assessment.HasRoleSeparation,
            HasDenyInboundFirewall = assessment.HasDenyInboundFirewall,
            HasStaticRpc = assessment.HasStaticRpc,
            HasKeyCeremony = assessment.HasKeyCeremony,
            CeremonyMode = assessment.CeremonyMode,
            RatificationRequired = assessment.HasChangeRatification,
            RatifiedStepCount = assessment.HasChangeRatification ? 1 : 0,
            SoloDrillCount = 0,
            HasCaAuditing = assessment.HasCaAuditing,
            HasPkiAlerting = assessment.HasPkiAlerting,
            JumpServerName = "Tier 0 PKI jump host",
            Sha1TrustCount = assessment.Sha1TrustCount,
            TrustHygieneRiskCount = assessment.TrustHygieneRiskCount + (assessment.CleanAdTrustStores == AssessAnswer.No && assessment.TrustHygieneRiskCount == 0 ? 1 : 0),
            OnNetworkRevocationFailed = assessment.OnNetworkRevocationVerified == AssessAnswer.No,
            OffNetworkRevocationFailed = assessment.OffNetworkRevocationVerified == AssessAnswer.No,
            Cnsa10FloorFailed = assessment.Cnsa10CryptoFloor == AssessAnswer.No || assessment.FlaggedTemplates.Count > 0 || assessment.LeafWeakKeyCount > 0 || assessment.LeafSha1Count > 0,
            HighRiskLeafCryptoCount = assessment.HighRiskTemplateCount + assessment.LeafWeakKeyCount + assessment.LeafSha1Count,
            FlaggedTemplateCount = assessment.FlaggedTemplates.Count,
            UnaccountedRootSubCaCount = assessment.UnaccountedRootSubCaCount,
            RootLedgerMismatch = assessment.UnaccountedRootSubCaCount > 0 || assessment.RootSubCaLedgerReconciled == AssessAnswer.No,
            ValidityAlignedFailed = assessment.ValidityAligned == AssessAnswer.No
        };

        var telemetry = assessment.ComputeTelemetry();
        var evItems = new List<ScoreItem>();
        var hasLocalCa = assessment.LocalCaHostsInspected.Count > 0;
        var hasAdScan = assessment.DataCollectionImported;
        var allDiscoveredInspected = assessment.DiscoveredCas.Count == 0
            || assessment.DiscoveredCas.All(c => c.LocalInspected);
        var hasAnyManualAnswer = telemetry.ConfirmedYesCount > 0 || telemetry.ConfirmedNoCount > 0;

        int evEarned;
        ScoreStatus evStatus;
        string evState;
        string? evNext;
        if (hasLocalCa && allDiscoveredInspected)
        {
            evEarned = 10;
            evStatus = ScoreStatus.Strong;
            evState = "Verified via read-only script collection across AD and local CA host(s) ("
                + assessment.CollectedSourceHost + "; " + telemetry.UnsureCount + " control(s) marked Unsure).";
            evNext = telemetry.UnsureCount > 0
                ? "Verify the " + telemetry.UnsureCount + " governance/operational item(s) marked 'Unsure' (see Verification Checklist)."
                : null;
        }
        else if (hasLocalCa)
        {
            evEarned = 8;
            evStatus = ScoreStatus.Partial;
            evState = $"AD + {assessment.LocalCaHostsInspected.Count} of {assessment.DiscoveredCas.Count} discovered Issuing CA(s) inspected locally ({assessment.CollectedSourceHost}).";
            evNext = "Run Get-PkiPostureAssessment.ps1 on the remaining uninspected Issuing CA(s) and import their JSON to detect cross-CA configuration drift.";
        }
        else if (hasAdScan)
        {
            evEarned = 7;
            evStatus = ScoreStatus.Partial;
            evState = "Forest-wide AD scan imported (" + assessment.CollectedSourceHost + "), but local CA host settings (RoleSeparation, AuditFilter, KSP, Tasks) were not collected directly from a CA.";
            evNext = "Optionally run Get-PkiPostureAssessment.ps1 on each discovered Issuing CA to verify local CA settings objectively, or answer them manually.";
        }
        else if (hasAnyManualAnswer)
        {
            evEarned = 4;
            evStatus = ScoreStatus.Partial;
            evState = $"Manual answers only ({telemetry.ConfirmedYesCount} Yes, {telemetry.ConfirmedNoCount} No, {telemetry.UnsureCount} Unsure).";
            evNext = "Open Section 1 (AD CA Inventory), Section 2 (Revocation Verify), or Section 4 (Per-CA Host Controls) to run targeted read-only scripts and import objective JSON evidence.";
        }
        else
        {
            evEarned = 0;
            evStatus = ScoreStatus.Gap;
            evState = $"Not yet started (0 Yes, 0 No, {telemetry.UnsureCount} Unsure — every 'Unsure' control scores 0 until confirmed).";
            evNext = "Answer the Yes / No controls or open Section 1 (Guided assessment) to run the read-only AD inventory script and begin scoring.";
        }

        evItems.Add(new ScoreItem(
            "Assessment Evidence Confidence",
            "Scripted collection depth & response certainty",
            evEarned,
            10,
            evStatus,
            evState,
            evNext));

        var result = EvaluateCore(snapshot, new ScorePillar("Assessment Evidence Confidence", evEarned, 10, evItems), isAssessment: true);
        return result with { Telemetry = telemetry };
    }

    private static LabScorecardResult EvaluateCore(PkiPostureSnapshot s, ScorePillar seventhPillar, bool isAssessment)
    {
        // =========================================================================
        // 1. CA Hierarchy & Isolation (15 pts)
        // =========================================================================
        var hierarchyItems = new List<ScoreItem>();
        var isTieredOffline = s.HierarchyConfirmed && s.Hierarchy is "ad-2" or "ad-3" or "standalone-2";
        int rootEarned;
        ScoreStatus rootStatus;
        string rootState;
        string? rootNext;
        if (!s.HierarchyConfirmed)
        {
            rootEarned = 0;
            rootStatus = ScoreStatus.Gap;
            rootState = isAssessment
                ? "Unsure — an Active Directory hierarchy string does not show that the root is air-gapped."
                : "Not recorded. The design hierarchy is not counted until a CA step is recorded or a real readiness or directory file is imported.";
            rootNext = isAssessment
                ? "Attest the air gap in the assessment. Importing ad-2 or ad-3 does not prove the root is offline."
                : "Record the CA install, or import a readiness or directory check that is not a synthetic sample.";
        }
        else if (!isTieredOffline)
        {
            rootEarned = 3;
            rootStatus = ScoreStatus.Gap;
            rootState = "Single-tier online CA keeps root signing keys on a network-connected host (" + s.Hierarchy + ").";
            rootNext = "Move to a two-tier hierarchy with a workgroup, air-gapped Offline Root CA so root keys stay off the network.";
        }
        else if (isAssessment && s.RootLedgerMismatch)
        {
            rootEarned = 7;
            rootStatus = ScoreStatus.Partial;
            rootState = s.UnaccountedRootSubCaCount > 0
                ? $"Offline Root CA ({s.Hierarchy}), but Root DB ledger shows {s.UnaccountedRootSubCaCount} unaccounted unrevoked SubCA certificate(s) beyond active AD Issuing CAs."
                : $"Offline Root CA ({s.Hierarchy}), but issued SubCA ledger has not been reconciled against active Issuing CAs.";
            rootNext = "Audit the Offline Root CA database (certutil -view -restrict Disposition=20 / -Scope RootAudit) and revoke any retired, duplicate, or unaccounted Subordinate CA certificates.";
        }
        else
        {
            rootEarned = 10;
            rootStatus = ScoreStatus.Strong;
            rootState = "Offline Root CA isolates trust anchor keys from the network (" + s.Hierarchy + ").";
            rootNext = null;
        }
        hierarchyItems.Add(new ScoreItem("CA Hierarchy & Isolation", "Offline Root CA tier", rootEarned, 10, rootStatus, rootState, rootNext));

        hierarchyItems.Add(new ScoreItem(
            "CA Hierarchy & Isolation",
            "Dedicated Tier 0 PKI management jump server",
            s.HasJumpServer ? 5 : 0,
            5,
            s.HasJumpServer ? ScoreStatus.Strong : ScoreStatus.Gap,
            s.HasJumpServer
                ? "Dedicated Desktop Experience jump server (" + s.JumpServerName + ") isolates GUI/RSAT admin traffic to Tier 0 PKI hosts."
                : "No dedicated Tier 0 PKI jump server configured or confirmed.",
            s.HasJumpServer
                ? null
                : "Add a Tier 0 PKI jump server (Desktop Experience) and run Tier 0 servers on Server Core with inbound RDP/WinRM/RSAT scoped strictly to its IP."));

        // =========================================================================
        // 2. Cryptography & Key Protection (22 pts)
        //    - CA & leaf cryptographic floor (CNSA 1.0 / 2.0): 6 pts
        //    - CA validity, NIST 2030/2035 longevity & AD trust hygiene: 4 pts
        //    - Online Issuing CA private key protection (exfiltration resistance): 8 pts
        //    - Offline Root CA key protection & custody: 4 pts (software plus ceremony is 2; quasi-hardware is 1 under a key minted in hardware)
        // =========================================================================
        var cryptoItems = new List<ScoreItem>();
        int algEarned;
        ScoreStatus algStatus;
        string algState;
        string? algNext;
        if (!s.CryptoConfirmed)
        {
            algEarned = 0;
            algStatus = ScoreStatus.Gap;
            algState = isAssessment
                ? "Unsure — CA algorithms and published leaf template crypto floors have not been confirmed yet."
                : "Not recorded. The design algorithm is not counted until a CA install is recorded.";
            algNext = isAssessment
                ? "Confirm active CA and template cryptography, or run -Scope AdInventory. CNSA 1.0 is RSA 3072 or larger, ECDSA P-384, and SHA-384. CNSA 2.0 signatures are ML-DSA-87."
                : "Record the CA install. RSA-2048 leaves and SHA-256 RSA signatures are a compatibility limit, not a CNSA 1.0 pass.";
        }
        else
        {
            if (s.HasMlDsa && s.HasClassical)
            {
                algEarned = 6;
                algStatus = ScoreStatus.Strong;
                algState = "Parallel classical (" + s.ClassicalAlgorithmsSummary
                    + ") + Pure ML-DSA pilot (ML-DSA-87 root -> ML-DSA-65 issuing -> ML-DSA-44 leaf).";
                algNext = null;
            }
            else if (s.HasMlDsa)
            {
                algEarned = 5;
                algStatus = ScoreStatus.Strong;
                algState = "Pure ML-DSA post-quantum hierarchy (" + s.PrimaryKeyAlgorithm + ").";
                algNext = "For enterprise migration drills, pair ML-DSA beside a classical ECDSA/RSA hierarchy so AD sign-in and legacy clients remain supported.";
            }
            else if (s.PrimaryKeyAlgorithm is "ECDSA-P384" or "ECDSA-P521" or "RSA-4096" or "RSA-3072")
            {
                algEarned = 4;
                algStatus = ScoreStatus.Partial;
                algState = "Strong classical CA cryptography (" + s.PrimaryKeyAlgorithm + "), no post-quantum hierarchy yet.";
                algNext = "Add a parallel Pure ML-DSA pilot hierarchy (Windows Server 2025 + KB5087539+) ahead of NIST IR 8547's 2030/2035 transition deadlines.";
            }
            else
            {
                algEarned = 1;
                algStatus = ScoreStatus.Gap;
                algState = string.IsNullOrWhiteSpace(s.PrimaryKeyAlgorithm) ? "No CA key algorithm recorded yet." : "Legacy/baseline algorithm (" + s.PrimaryKeyAlgorithm + ").";
                algNext = "Upgrade CA keys from RSA-2048 (deprecated after 2030 under NIST IR 8547) to ECDSA P-384 or RSA-4096 and pilot ML-DSA.";
            }

            if (isAssessment && s.Cnsa10FloorFailed)
            {
                if (s.HighRiskLeafCryptoCount > 0)
                {
                    algEarned = Math.Min(algEarned, 1);
                    algStatus = ScoreStatus.Gap;
                    algState = $"Leaf crypto-floor violation: CA uses {s.PrimaryKeyAlgorithm}, but {s.HighRiskLeafCryptoCount} published template(s)/sampled leaf cert(s) allow weak (<2048) keys or SHA-1/legacy CSPs.";
                    algNext = "Unpublish or upgrade legacy or weak leaf templates. CNSA 1.0 asks for RSA 3072 or larger, or ECDSA P-384, with SHA-384. RSA-2048 leaves are a compatibility limit.";
                }
                else
                {
                    algEarned = Math.Min(algEarned, 3);
                    algStatus = ScoreStatus.Partial;
                    algState = s.FlaggedTemplateCount > 0
                        ? $"CA uses {s.PrimaryKeyAlgorithm}, but {s.FlaggedTemplateCount} published template(s) fall below the CNSA 1.0 leaf floor (RSA-2048 or ECDSA P-256)."
                        : "CA or leaf cryptography does not meet the CNSA 1.0 floor (RSA 3072 or larger, ECDSA P-384, SHA-384) across active templates.";
                    algNext = "Raise published templates toward RSA 3072 or ECDSA P-384 with SHA-384. CNSA 2.0 signatures are ML-DSA-87, not every ML-DSA size. RSA-2048 leaves remain a compatibility limit.";
                }
            }
        }
        cryptoItems.Add(new ScoreItem("Cryptography & Key Protection", "CA & leaf cryptographic floor (CNSA 1.0 / 2.0)", algEarned, 6, algStatus, algState, algNext));

        // CA Lifetime & NIST IR 8547 alignment + AD Trust Hygiene (4 pts)
        int valEarned;
        ScoreStatus valStatus;
        string valState;
        string? valNext;
        if (!s.ValidityConfirmed)
        {
            valEarned = 0;
            valStatus = ScoreStatus.Gap;
            valState = isAssessment
                ? "Unsure — CA certificate lifetimes and AD trust-store hygiene have not been confirmed yet."
                : "Not recorded. Design lifetimes are not counted until a CA install is recorded.";
            valNext = isAssessment
                ? "Confirm CA lifetimes and run -Scope AdInventory. NIST IR 8547 Table 2 deprecates RSA and ECDSA at 112 bits or more after 2030 and disallows them after 2035."
                : "Record the CA install before this design's lifetimes are counted.";
        }
        else
        {
            var validRatio = !isTieredOffline || s.IssuingValidityYears < s.RootValidityYears;
            var hasRsa2048 = string.Equals(s.PrimaryKeyAlgorithm, "RSA-2048", StringComparison.OrdinalIgnoreCase);
            if (!validRatio || s.ValidityAlignedFailed)
            {
                valEarned = 1;
                valStatus = ScoreStatus.Gap;
                valState = $"Root ({s.RootValidityYears}y) / Issuing ({s.IssuingValidityYears}y): CA validity ratio or NIST 2030/2035 lifecycle is not aligned.";
                valNext = "Set Issuing CA validity shorter than Root CA validity (default: 10-year Root, 5-year Issuing CA) and retire RSA-2048 before 2030.";
            }
            else if (s.ValidityAdvisory is not null && hasRsa2048)
            {
                valEarned = 1;
                valStatus = ScoreStatus.Gap;
                valState = $"Root {s.RootValidityYears}y / Issuing {s.IssuingValidityYears}y with RSA-2048 crosses NIST IR 8547's 2030 deprecation milestone.";
                valNext = "Eliminate RSA-2048 before 2030 (use RSA-3072/4096 or ECDSA P-384 and plan ML-DSA before NIST's 2035 classical disallowance).";
            }
            else if (s.ValidityAdvisory is not null && !s.HasMlDsa)
            {
                valEarned = 3;
                valStatus = ScoreStatus.Partial;
                valState = $"Root {s.RootValidityYears}y / Issuing {s.IssuingValidityYears}y: healthy tier ratio, but classical CA lifetime extends past NIST's 2035 disallowance milestone.";
                valNext = "Plan a parallel ML-DSA hierarchy or shorter classical transition window before NIST IR 8547 disallows all RSA/ECDSA after 2035.";
            }
            else
            {
                valEarned = 4;
                valStatus = ScoreStatus.Strong;
                valState = isTieredOffline
                    ? $"Root {s.RootValidityYears}y / Issuing {s.IssuingValidityYears}y aligned with lifecycle & NIST IR 8547 transition planning."
                    : $"CA validity {s.RootValidityYears}y aligned with NIST IR 8547 transition planning.";
                valNext = null;
            }

            if (s.TrustHygieneRiskCount > 0)
            {
                valEarned = s.Sha1TrustCount > 0 ? Math.Min(valEarned, 1) : Math.Max(1, valEarned - 2);
                valStatus = s.Sha1TrustCount > 0 ? ScoreStatus.Gap : ScoreStatus.Partial;
                valState = s.Sha1TrustCount > 0
                    ? $"AD Trust Store Alert: {s.Sha1TrustCount} legacy SHA-1 CA certificate(s) ({s.TrustHygieneRiskCount} total risk item(s)) are still published/trusted in Active Directory."
                    : $"AD Trust Store Hygiene: {s.TrustHygieneRiskCount} expired, weak-key, or decommissioned CA certificate(s) remain published in Active Directory.";
                valNext = "Audit and remove stale SHA-1, expired, or decommissioned CA certificates from AD Trusted Root (CN=Certification Authorities) and NTAuth stores after confirming zero active dependent endpoints.";
            }
        }
        cryptoItems.Add(new ScoreItem("Cryptography & Key Protection", s.TrustHygieneRiskCount > 0 ? "CA validity, NIST longevity & AD trust hygiene" : "CA validity & NIST 2030/2035 longevity", valEarned, 4, valStatus, valState, valNext));

        // Online Issuing CA Private Key Protection (Exfiltration Resistance) — 8 pts (+ explicit -10 pt deduction if confirmed Pure Software!)
        int onlineKeyEarned;
        ScoreStatus onlineKeyStatus;
        string onlineKeyState;
        string? onlineKeyNext;
        int penaltyPoints = 0;
        string? penaltyReason = null;

        if (!s.OnlineKspConfirmed)
        {
            onlineKeyEarned = 0;
            onlineKeyStatus = ScoreStatus.Gap;
            onlineKeyState = isAssessment
                ? "Unsure. A Yes without a named provider is not scored as an HSM, and an unrecognized provider is not scored as software or hardware."
                : "Not recorded. Quasi-hardware credit waits until the bind step is recorded. Software or a named custom provider is counted only after a CA install is recorded. ML-DSA stays on the software KSP.";
            onlineKeyNext = isAssessment
                ? "Name the provider from -Scope LocalCa. A catalog HSM is pure hardware. A smart card or TPM provider starts as quasi-hardware until you record that the key was minted in the device. Any other name stays unrecognized."
                : "Record the CA install. For quasi-hardware, also record Protect-LabCaKeyInHardware.ps1. That script starts from a software key.";
        }
        else
        {
            var canonicalOnline = LabKeyStorage.CanonicalMode(s.KspMode);
            if (canonicalOnline == LabKeyStorage.Native)
            {
                onlineKeyEarned = 8;
                onlineKeyStatus = ScoreStatus.Strong;
                onlineKeyState = "The online CA key was marked as minted in a vTPM, smart card, or YubiKey. Foundry did not verify that it was never a software key first.";
                onlineKeyNext = "A software key bound to the device afterward is quasi-hardware and scores 5/8. A named HSM is the same 8/8.";
            }
            else if (canonicalOnline == LabKeyStorage.Custom)
            {
                onlineKeyEarned = 8;
                onlineKeyStatus = ScoreStatus.Strong;
                onlineKeyState = "A custom provider was named (" + (s.CustomKspName ?? "custom provider") + "). Foundry did not verify that the key was generated inside an HSM or that it stayed out of host memory.";
                onlineKeyNext = "Confirm the vendor KSP with certutil -csplist on the CA. A name alone is not a FIPS 140-3 attestation.";
            }
            else if (canonicalOnline == LabKeyStorage.QuasiHardware && s.HasMlDsa)
            {
                onlineKeyEarned = 0;
                onlineKeyStatus = ScoreStatus.Gap;
                onlineKeyState = "A classical quasi-hardware bind does not cover ML-DSA. Those keys stay in the software KSP, so the online software-key deduction still applies.";
                onlineKeyNext = "Use a PQC-capable HSM before treating an ML-DSA online CA as hardware-backed. A vTPM key also travels with the VM.";
                penaltyPoints = OnlineSoftwareKeyPenalty;
                penaltyReason = "An online ML-DSA CA remains on the Microsoft Software Key Storage Provider. The classical quasi-hardware bind does not remove the software-key deduction.";
            }
            else if (canonicalOnline == LabKeyStorage.QuasiHardware)
            {
                onlineKeyEarned = 5;
                onlineKeyStatus = ScoreStatus.Partial;
                onlineKeyState = "Quasi-hardware was recorded for a classical key: a software ceremony archive, then a smart-card bind or a vTPM provider check. A vTPM key travels with the VM. This is not an HSM, and it does not mean the key never entered host memory.";
                onlineKeyNext = "A FIPS 140-3 HSM is a separate choice. Foundry does not install the vendor provider.";
            }
            else
            {
                onlineKeyEarned = 0;
                onlineKeyStatus = ScoreStatus.Gap;
                onlineKeyState = "Pure Software KSP on an online CA (DPAPI on disk): vulnerable to off-host private key exfiltration (Risk 2 — loss of all signing audit visibility). Triggers -" + OnlineSoftwareKeyPenalty + " pt exfiltration deduction.";
                onlineKeyNext = "Move online Issuing CA keys to Quasi-Hardware (Smart Card / TPM Virtual Smart Card via Protect-LabCaKeyInHardware.ps1, or native Hyper-V vTPM for disposable Issuing CAs) or a FIPS 140-3 HSM to remove the -" + OnlineSoftwareKeyPenalty + " pt deduction and earn +5 to +8 pts.";
                penaltyPoints = OnlineSoftwareKeyPenalty;
                penaltyReason = "Online CA private key uses Pure Software KSP (DPAPI on disk), leaving the key exposed to off-host exfiltration (Risk 2 — forging certificates off-box with zero CA audit logs). Switching to Quasi-Hardware (Smart Card / vTPM) or a FIPS 140-3 HSM removes this deduction immediately. An offline root is scored on its own 4-point custody item: software with a ceremony is 2/4, one point under a hardware root.";
            }
        }
        cryptoItems.Add(new ScoreItem("Cryptography & Key Protection", "Online CA key protection (exfiltration resistance)", onlineKeyEarned, 8, onlineKeyStatus, onlineKeyState, onlineKeyNext));

        // Offline Root CA Key Protection & Custody — 4 pts. Software with a ceremony is 2. Quasi-hardware is 1 under a key minted in the device or an HSM.
        int offlineRootKeyEarned;
        ScoreStatus offlineRootKeyStatus;
        string offlineRootKeyState;
        string? offlineRootKeyNext;
        if (!s.HierarchyConfirmed)
        {
            offlineRootKeyEarned = 0;
            offlineRootKeyStatus = ScoreStatus.Gap;
            offlineRootKeyState = isAssessment
                ? "Unsure. Offline root custody is not counted until the air gap is attested."
                : "Not recorded. Offline root custody is not counted until the hierarchy is recorded.";
            offlineRootKeyNext = isAssessment
                ? "Attest the air gap, then record offline root key custody. An ad-2 hierarchy string is not that attestation."
                : "Record the CA install or import a real readiness or directory file before offline root custody is counted.";
        }
        else if (!isTieredOffline)
        {
            offlineRootKeyEarned = 0;
            offlineRootKeyStatus = ScoreStatus.Gap;
            offlineRootKeyState = "No air-gapped Offline Root. Software with no ceremony is 0/4 until the root is offline.";
            offlineRootKeyNext = "Air-gap the root. Software with no ceremony is then 1/4, and a ceremony makes it 2/4, one point under hardware.";
        }
        else if (isAssessment && s.OfflineRootKeyUnprotected)
        {
            offlineRootKeyEarned = 0;
            offlineRootKeyStatus = ScoreStatus.Gap;
            offlineRootKeyState = "Offline root key custody was answered No.";
            offlineRootKeyNext = "Air-gapped software with no ceremony is 1/4. A ceremony makes software 2/4. Quasi-hardware is 3/4. A key minted in the device or an HSM is 4/4.";
        }
        else
        {
            var pure = LabKeyStorage.IsPureHardware(s.OfflineRootKspMode);
            var quasi = LabKeyStorage.CanonicalMode(s.OfflineRootKspMode) == LabKeyStorage.QuasiHardware;
            if (pure && s.HasKeyCeremony)
            {
                offlineRootKeyEarned = 4;
                offlineRootKeyStatus = ScoreStatus.Strong;
                offlineRootKeyState = "Air-gapped root. The key was minted in hardware (an HSM, or a vTPM, smart card, or YubiKey) and a ceremony is recorded.";
                offlineRootKeyNext = null;
            }
            else if (quasi && s.HasKeyCeremony)
            {
                offlineRootKeyEarned = 3;
                offlineRootKeyStatus = ScoreStatus.Partial;
                offlineRootKeyState = "Air-gapped root. Quasi-hardware: the key was created in software and then bound. That is 1 point under a key minted in the device or an HSM.";
                offlineRootKeyNext = "Mint the key in the vTPM, smart card, or HSM instead of binding a software key if you want the last point.";
            }
            else if (s.HasKeyCeremony)
            {
                offlineRootKeyEarned = 2;
                offlineRootKeyStatus = ScoreStatus.Partial;
                offlineRootKeyState = "Air-gapped software key with a witnessed ceremony. One point is withheld because the root has no hardware protection.";
                offlineRootKeyNext = "A key minted in a vTPM, smart card, or HSM is 4/4 with the same ceremony. Binding a software key afterward is 3/4.";
            }
            else if (pure)
            {
                offlineRootKeyEarned = 3;
                offlineRootKeyStatus = ScoreStatus.Partial;
                offlineRootKeyState = "Air-gapped root with a key minted in hardware, and no witnessed ceremony yet.";
                offlineRootKeyNext = "Record the key ceremony. That is the last point.";
            }
            else if (quasi)
            {
                offlineRootKeyEarned = 2;
                offlineRootKeyStatus = ScoreStatus.Partial;
                offlineRootKeyState = "Air-gapped quasi-hardware key, and no witnessed ceremony yet. Quasi-hardware is 1 point under a key minted in the device.";
                offlineRootKeyNext = "Record the ceremony, or mint the key in the device instead of binding a software key.";
            }
            else if (!isAssessment || s.OfflineRootKeyConfirmed)
            {
                offlineRootKeyEarned = 1;
                offlineRootKeyStatus = ScoreStatus.Gap;
                offlineRootKeyState = "Air-gapped software key, and no witnessed ceremony.";
                offlineRootKeyNext = "A ceremony raises this to 2/4. Hardware protection is still 1 point higher than that software score.";
            }
            else
            {
                offlineRootKeyEarned = 0;
                offlineRootKeyStatus = ScoreStatus.Gap;
                offlineRootKeyState = "The root is attested offline. Key custody is still Unsure.";
                offlineRootKeyNext = "Choose software, quasi-hardware, or a key minted in the device. Software with no ceremony is 1/4.";
            }
        }
        cryptoItems.Add(new ScoreItem("Cryptography & Key Protection", "Offline Root CA key protection & custody", offlineRootKeyEarned, 4, offlineRootKeyStatus, offlineRootKeyState, offlineRootKeyNext));

        // =========================================================================
        // 3. Revocation & Availability (12 pts)
        //    - HTTP CDP/AIA: 6 pts
        //    - Resilient CRL schedule & automation: 4 pts
        //    - OCSP / PQC OCSP: 2 pts (valuable availability enhancement; never outweighs hardware key protection!)
        // =========================================================================
        var revItems = new List<ScoreItem>();
        var revReachFailed = isAssessment && s.HasHttpCdp && (s.OnNetworkRevocationFailed || s.OffNetworkRevocationFailed);
        var httpCdpEarned = !s.HasHttpCdp ? 0 : revReachFailed ? 3 : 6;
        var httpCdpStatus = httpCdpEarned == 6 ? ScoreStatus.Strong : httpCdpEarned > 0 ? ScoreStatus.Partial : ScoreStatus.Gap;
        var httpCdpState = !s.HasHttpCdp
            ? (isAssessment ? "No external HTTP revocation endpoint confirmed yet." : "No external HTTP revocation publication endpoint configured.")
            : revReachFailed
                ? $"HTTP CDP/AIA configured ({s.HttpCdpUrl}), but client reachability verification failed ("
                    + string.Join(" & ", new[] { s.OnNetworkRevocationFailed ? "on-network" : null, s.OffNetworkRevocationFailed ? "off-network" : null }.Where(x => x is not null)) + ")."
                : (isAssessment
                    ? "Plain HTTP CDP/AIA publication configured (" + s.HttpCdpUrl + ") so off-network and non-domain endpoints can validate CRLs and AIA."
                    : "Dedicated PKI web server publishes HTTP-first, space-free CRLs and CA certificates (" + s.HttpCdpUrl + ").");
        var httpCdpNext = !s.HasHttpCdp
            ? (isAssessment
                ? "Publish CRLs and AIA certificates over plain HTTP using a dedicated external endpoint (e.g., Azure Blob Storage/CDN, AWS S3/CloudFront, reverse proxy, or web server) with space-free URLs."
                : "Add a dedicated IIS PKI web server so off-network and non-domain clients can validate CRLs and AIA over plain HTTP.")
            : revReachFailed
                ? "Fix failing HTTP CDP/AIA reachability (verify DNS/CDN/firewall rules, ensure http:// precedes ldap:// in CDP extensions, and re-run certutil -verify -urlfetch on-network and off-network)."
                : null;
        revItems.Add(new ScoreItem(
            "Revocation & Availability",
            isAssessment ? "External HTTP CDP/AIA endpoint" : "Dedicated HTTP CDP/AIA publication server",
            httpCdpEarned,
            6,
            httpCdpStatus,
            httpCdpState,
            httpCdpNext));

        revItems.Add(new ScoreItem(
            "Revocation & Availability",
            isAssessment ? "Resilient CRL schedule & automated publishing" : "Resilient CRL schedule & Robocopy sync",
            s.HasCrlAutomation ? 4 : (s.HasHttpCdp ? 1 : 0),
            4,
            s.HasCrlAutomation ? ScoreStatus.Strong : s.HasHttpCdp ? ScoreStatus.Partial : ScoreStatus.Gap,
            s.HasCrlAutomation
                ? (isAssessment
                    ? "Defined Base/Delta CRL overlap cadence paired with automated, retry-capable CRL publishing (e.g., Blob/S3 upload pipeline, Event-driven Robocopy, or scheduled sync)."
                    : "Explicit Base/Delta CRL overlap cadence (Practical PKI Part 2) + Event-driven/hourly Robocopy Scheduled Task mirroring to PKI web shares.")
                : "Relies on default CertSvc direct SMB publishing without retry automation or documented Offline Root CRL cadence.",
            s.HasCrlAutomation
                ? null
                : (isAssessment
                    ? "Implement a defined Base/Delta CRL overlap schedule and automated retry-capable publishing (e.g., cloud storage upload pipeline, Event-driven Robocopy, or scheduled sync) so transient outages never leave stale CRLs."
                    : "Enable Resilient CRL schedule & Robocopy sync (CertSvc Event 64/65/72 + hourly fallback) so transient web server reboots never leave stale CRLs.")));

        int ocspEarned = s.HasOcsp ? (s.NeedsPqcOcsp && !s.HasPqcOcsp ? 1 : 2) : 0;
        var ocspStatus = ocspEarned == 2 ? ScoreStatus.Strong : ocspEarned > 0 ? ScoreStatus.Partial : ScoreStatus.Gap;
        var ocspState = s.HasOcsp
            ? (s.HasPqcOcsp
                ? "Classical Online Responder (OCSP01) + dedicated PQC ML-DSA Online Responder (OCSP02, NoHash)."
                : "Online Responder serves low-latency signed revocation responses.")
            : "CRL-only or no Online Responder confirmed.";
        revItems.Add(new ScoreItem(
            "Revocation & Availability",
            "Online Responder (OCSP / PQC OCSP)",
            ocspEarned,
            2,
            ocspStatus,
            ocspState,
            ocspEarned == 2 ? null : "Optionally add an Online Responder (OCSP) for low-latency revocation checks (with a dedicated PQC OCSP responder for ML-DSA hierarchies)."));

        // =========================================================================
        // 4. Disaster Resiliency & Business Continuity (15 pts)
        // =========================================================================
        var drItems = new List<ScoreItem>();
        int revSurvEarned = s.HasRedundantHttpRevocation
            ? (s.HasOcsp && !s.HasRedundantOcsp ? 5 : 7)
            : (s.HasHttpCdp ? 2 : 0);
        var revSurvStatus = revSurvEarned == 7 ? ScoreStatus.Strong : revSurvEarned >= 4 ? ScoreStatus.Partial : ScoreStatus.Gap;
        var revSurvState = s.HasRedundantHttpRevocation
            ? (isAssessment
                ? "Multi-site HTTP CDP/AIA survivability configured" + (s.HasRedundantOcsp ? " alongside multi-site OCSP redundancy" : "") + "; existing endpoints keep validating during a datacenter/region failure."
                : "Multi-site HTTP CDP/AIA redundancy configured (Site A + Site B PKI web" + (s.HasRedundantOcsp ? " and Site A + Site B OCSP" : "") + "); existing endpoints survive a site failure.")
            : s.HasHttpCdp
                ? "Single-site HTTP CDP/AIA only — a datacenter/region failure breaks CRL/OCSP revocation checks for existing certificates."
                : "No HTTP revocation endpoints confirmed yet.";
        drItems.Add(new ScoreItem(
            "Disaster Resiliency & Business Continuity",
            "Multi-site HTTP CRL / OCSP survivability",
            revSurvEarned,
            7,
            revSurvStatus,
            revSurvState,
            revSurvEarned == 7
                ? null
                : (isAssessment
                    ? "Host HTTP CDP/AIA across multiple regions or sites (e.g., geo-redundant Azure Blob/AWS S3 + CDN, GSLB/load-balanced web servers, or redundant reverse proxies) and pair with multi-site OCSP if used — losing HTTP revocation impacts existing certificates far more severely than pausing new issuance."
                    : "Deploy redundant Site B HTTP CDP/AIA (PKIWEB-B01) and OCSP (OCSP-B01) behind DNS/load-balancing — losing HTTP revocation impacts existing certificates much more severely than pausing new issuance.")));

        drItems.Add(new ScoreItem(
            "Disaster Resiliency & Business Continuity",
            "Redundant Site A / Site B Issuing CAs",
            s.HasRedundantIssuingCa ? 4 : 0,
            4,
            s.HasRedundantIssuingCa ? ScoreStatus.Strong : ScoreStatus.Gap,
            s.HasRedundantIssuingCa
                ? "Active-Active Site A & Site B Issuing CAs under the shared Offline Root CA support seamless A/B template issuance and clean disposability."
                : "Single Issuing CA only — new certificate issuance pauses during a datacenter/region outage (acceptable only if your RTO tolerates issuance downtime).",
            s.HasRedundantIssuingCa
                ? null
                : "Add a secondary Site B Issuing CA (ISSCA-B01) signed by the same Offline Root CA and verify A/B issuance from common templates."));

        var drBackupEarned = (s.HasAutomatedDbBackup ? 2 : 0) + (s.HasPracticedBackupDrill ? 2 : 0);
        drItems.Add(new ScoreItem(
            "Disaster Resiliency & Business Continuity",
            "Automated CA DB backups (gMSA) & recovery drill",
            drBackupEarned,
            4,
            drBackupEarned == 4 ? ScoreStatus.Strong : drBackupEarned > 0 ? ScoreStatus.Partial : ScoreStatus.Gap,
            (s.HasAutomatedDbBackup ? "Daily gMSA Scheduled Task backs up CA DB + registry without storing key passwords" : "No automated daily CA DB backup task")
                + "; " + (s.HasPracticedBackupDrill ? "backup/restore drill practiced." : "no backup/restore drill recorded."),
            drBackupEarned == 4
                ? null
                : "Configure nightly gMSA CA DB + registry backups (New-LabAutomatedCaBackup.ps1) and rehearse full CA key + DB recovery regularly."));

        // =========================================================================
        // 5. Hardening & Access Control (14 pts)
        // =========================================================================
        var hardenItems = new List<ScoreItem>();
        var tier0Earned = s.HasTier0Hardening ? 4 : (!isAssessment && !s.HasActiveDirectory ? 2 : 0);
        hardenItems.Add(new ScoreItem(
            "Hardening & Access Control",
            "Tier 0 Active Directory baseline & logon hardening",
            tier0Earned,
            4,
            s.HasTier0Hardening ? ScoreStatus.Strong : ScoreStatus.Gap,
            s.HasTier0Hardening ? "Dedicated Tier 0 admin OU, Tier 0 admin account, and DC logon restriction GPO enabled." : "Tier 0 hardening GPO is not enabled or confirmed.",
            s.HasTier0Hardening ? null : "Enable Tier 0 hardening to isolate administrative accounts and restrict interactive logon on Domain Controllers (critical defense against Risk 1 on-host abuse)."));

        hardenItems.Add(new ScoreItem(
            "Hardening & Access Control",
            "Windows Security Baseline (MSCT GPOs)",
            s.HasSecurityBaseline ? 3 : 0,
            3,
            s.HasSecurityBaseline ? ScoreStatus.Strong : ScoreStatus.Gap,
            s.HasSecurityBaseline ? "MSCT Domain, Domain Controller, and Member Server security baseline GPOs configured (NTLMv2, SMB/LDAP signing)." : "Security baseline GPOs are not included or confirmed.",
            s.HasSecurityBaseline ? null : "Enable Windows Security Baseline GPOs for NTLMv2, SMB signing, LDAP signing, and server hardening."));

        hardenItems.Add(new ScoreItem(
            "Hardening & Access Control",
            "AD CS role separation (CA Admin vs. Cert Manager)",
            s.HasRoleSeparation ? 3 : 0,
            3,
            s.HasRoleSeparation ? ScoreStatus.Strong : ScoreStatus.Gap,
            s.HasRoleSeparation ? "RoleSeparationEnabled enforced with separate CA Admin and Certificate Manager groups." : "AD CS role separation is not enabled or confirmed (one admin can both configure the CA and approve/issue certificates).",
            s.HasRoleSeparation ? null : "Enable AD CS Role Separation so no single account holds both CA Administrator and Certificate Manager privileges."));

        var netEarned = (s.HasDenyInboundFirewall ? 2 : 0) + (s.HasStaticRpc ? 2 : 0);
        hardenItems.Add(new ScoreItem(
            "Hardening & Access Control",
            "Host firewall segmentation & static RPC ports",
            netEarned,
            4,
            netEarned == 4 ? ScoreStatus.Strong : netEarned > 0 ? ScoreStatus.Partial : ScoreStatus.Gap,
            s.HasDenyInboundFirewall
                ? "Per-role deny-inbound Windows Firewall policy enabled" + (s.HasStaticRpc ? " with static RPC port pinning." : " (dynamic RPC ports).")
                : "Default permissive host firewall rules (no per-role deny-inbound segmentation confirmed).",
            netEarned == 4 ? null : "Turn on deny-inbound per-role Firewall rules and pin static CA/DC RPC ports so only required PKI traffic is permitted."));

        // =========================================================================
        // 6. Governance, Monitoring & Auditability (12 pts)
        // =========================================================================
        var govItems = new List<ScoreItem>();
        var (cerEarned, cerStatus, cerState, cerNext) = !s.HasKeyCeremony
            ? (0, ScoreStatus.Gap, "No formal Key Ceremony sheets or physical custody controls enabled.", "Enable Key Ceremony mode (Witnessed, Dual-Control, Split-Knowledge, or M-of-N Quorum) to document custody, transcripts, and witness attestations.")
            : s.CeremonyMode switch
            {
                LabCeremony.ModeDualControl or LabCeremony.ModeSplitKnowledge or LabCeremony.ModeQuorum =>
                    (5, ScoreStatus.Strong, LabCeremony.ModeInfo(s.CeremonyMode).Title + " ceremony governance configured.", (string?)null),
                LabCeremony.ModeWitnessed =>
                    (4, ScoreStatus.Partial, "Witnessed ceremony configured.", "Consider Dual-Control or Split-Knowledge custody envelopes for offline Root CA backup media."),
                _ =>
                    (2, ScoreStatus.Partial, "Single-operator ceremony enabled.", "Upgrade to Witnessed or Dual-Control ceremonies for independent verification.")
            };
        govItems.Add(new ScoreItem("Governance, Monitoring & Auditability", "Key Ceremony & physical custody controls", cerEarned, 5, cerStatus, cerState, cerNext));

        int ratEarned = s.RatificationRequired
            ? (s.SoloDrillCount > 0 ? 1 : 3)
            : (s.RatifiedStepCount > 0 ? 1 : 0);
        govItems.Add(new ScoreItem(
            "Governance, Monitoring & Auditability",
            "Witnessed change ratification (separation of duties)",
            ratEarned,
            3,
            ratEarned == 3 ? ScoreStatus.Strong : ratEarned > 0 ? ScoreStatus.Partial : ScoreStatus.Gap,
            s.RatificationRequired
                ? (s.SoloDrillCount > 0
                    ? "Step ratification enabled (" + s.RatifiedStepCount + " ratified; " + s.SoloDrillCount + " in Solo lab drill mode)."
                    : "Independent witness ratification required (" + s.RatifiedStepCount + " ratified).")
                : "Change/step witness ratification is optional or not enforced.",
            ratEarned == 3 ? null : "Enforce witnessed ratification with a distinct Operator and Independent Witness for separation of duties."));

        var monEarned = (s.HasCaAuditing ? 2 : 0) + (s.HasPkiAlerting ? 2 : 0);
        govItems.Add(new ScoreItem(
            "Governance, Monitoring & Auditability",
            "CA auditing (AuditFilter 127) & operational email alerts",
            monEarned,
            4,
            monEarned == 4 ? ScoreStatus.Strong : monEarned > 0 ? ScoreStatus.Partial : ScoreStatus.Gap,
            (s.HasCaAuditing ? "CA auditing (AuditFilter 127) enabled" : "CA auditing not enabled or confirmed")
                + "; " + (s.HasPkiAlerting ? "proactive alerts configured for pending approvals & CRL expiry via IP-restricted SMTP relay." : "no automated alerts for pending approvals or expiring CRLs."),
            monEarned == 4 ? null : "Enable full CA auditing (AuditFilter 127) and configure automated alerting for pending certificate approvals and upcoming Issuing/Root CRL expirations."));

        var pillars = new List<ScorePillar>
        {
            MakePillar("CA Hierarchy & Isolation", hierarchyItems),
            MakePillar("Cryptography & Key Protection", cryptoItems),
            MakePillar("Revocation & Availability", revItems),
            MakePillar("Disaster Resiliency & Business Continuity", drItems),
            MakePillar("Hardening & Access Control", hardenItems),
            MakePillar("Governance, Monitoring & Auditability", govItems),
            seventhPillar
        };

        var totalEarned = pillars.Sum(p => p.Earned);
        var totalMax = pillars.Sum(p => p.Max);
        var baseScore = totalMax == 0 ? 0 : (int)Math.Round(totalEarned * 100.0 / totalMax, MidpointRounding.AwayFromZero);
        var normalized = Math.Max(0, baseScore - penaltyPoints);
        var prefix = isAssessment ? "Questionnaire result: " : "Design projection: ";
        var band = prefix + (normalized switch
        {
            >= 85 => "High alignment",
            >= 70 => "Partial alignment",
            >= 45 => "Early",
            _ => "Not yet scored"
        });

        var drVerdict = (s.HasRedundantHttpRevocation, s.HasRedundantIssuingCa) switch
        {
            (true, true) => "High survivability — both HTTP revocation (CRL/OCSP) and new certificate issuance survive a datacenter/region outage via Site B.",
            (true, false) => "Revocation-resilient — existing certificates keep validating via redundant HTTP CDP/OCSP if Site A fails, while new certificate issuance pauses until the single Issuing CA recovers.",
            (false, true) => "Issuance-redundant but revocation-exposed — Site B can issue certificates, but single-site HTTP CDP/OCSP risks breaking existing endpoints during a Site A outage.",
            _ => "Single-site exposure — a datacenter/region failure takes down both HTTP CRL/OCSP revocation endpoints (breaking existing endpoints) and new certificate issuance."
        };

        var gaps = pillars
            .SelectMany(p => p.Items)
            .Where(i => i.NextTime is not null)
            .OrderByDescending(i => i.Max - i.Earned)
            .ToList();

        var penaltyFragment = penaltyPoints > 0
            ? $" (base {baseScore} minus {penaltyPoints} pt Online CA Software Key Exfiltration Deduction)"
            : "";
        var summary = string.Format(
            CultureInfo.InvariantCulture,
            "Score {0}/100 ({1}){2}. {3} strong control(s), {4} partial, {5} gap(s) identified.",
            normalized,
            band,
            penaltyFragment,
            pillars.SelectMany(p => p.Items).Count(i => i.Status == ScoreStatus.Strong),
            pillars.SelectMany(p => p.Items).Count(i => i.Status == ScoreStatus.Partial),
            pillars.SelectMany(p => p.Items).Count(i => i.Status == ScoreStatus.Gap));

        return new LabScorecardResult(normalized, 100, band, summary, pillars, gaps)
        {
            BaseScore = baseScore,
            PenaltyPoints = penaltyPoints,
            PenaltyReason = penaltyReason,
            DisasterResiliencyVerdict = drVerdict,
            ValidityAdvisory = s.ValidityAdvisory
        };

        static ScorePillar MakePillar(string name, List<ScoreItem> items) =>
            new(name, items.Sum(i => i.Earned), items.Sum(i => i.Max), items);
    }

    private sealed class PkiPostureSnapshot
    {
        public string Hierarchy { get; init; } = "ad-2";
        public bool HierarchyConfirmed { get; init; }
        public bool CryptoConfirmed { get; init; }
        public bool ValidityConfirmed { get; init; }
        public bool OnlineKspConfirmed { get; init; }
        public bool HasActiveDirectory { get; init; } = true;
        public bool HasJumpServer { get; init; }
        public string PrimaryKeyAlgorithm { get; init; } = "";
        public bool HasMlDsa { get; init; }
        public bool HasClassical { get; init; }
        public string ClassicalAlgorithmsSummary { get; init; } = "";
        public int RootValidityYears { get; init; } = LabCa.DefaultRootValidityYears;
        public int IssuingValidityYears { get; init; } = LabCa.DefaultIssuingValidityYears;
        public string? ValidityAdvisory { get; init; }
        public string KspMode { get; init; } = LabKeyStorage.Software;
        public string OfflineRootKspMode { get; init; } = LabKeyStorage.Software;
        public bool OfflineRootKeyConfirmed { get; init; }
        public bool OfflineRootKeyUnprotected { get; init; }
        public string? CustomKspName { get; init; }
        public bool HasHttpCdp { get; init; }
        public string HttpCdpUrl { get; init; } = "";
        public bool HasOcsp { get; init; }
        public bool HasPqcOcsp { get; init; }
        public bool NeedsPqcOcsp { get; init; }
        public bool HasCrlAutomation { get; init; }
        public bool HasRedundantHttpRevocation { get; init; }
        public bool HasRedundantIssuingCa { get; init; }
        public bool HasRedundantOcsp { get; init; }
        public bool HasAutomatedDbBackup { get; init; }
        public bool HasPracticedBackupDrill { get; init; }
        public bool HasTier0Hardening { get; init; }
        public bool HasSecurityBaseline { get; init; }
        public bool HasRoleSeparation { get; init; }
        public bool HasDenyInboundFirewall { get; init; }
        public bool HasStaticRpc { get; init; }
        public bool HasKeyCeremony { get; init; }
        public string CeremonyMode { get; init; } = LabCeremony.ModeWitnessed;
        public bool RatificationRequired { get; init; }
        public int RatifiedStepCount { get; init; }
        public int SoloDrillCount { get; init; }
        public bool HasCaAuditing { get; init; }
        public bool HasPkiAlerting { get; init; }
        public string JumpServerName { get; init; } = "PKIJMP01";
        public int Sha1TrustCount { get; init; }
        public int TrustHygieneRiskCount { get; init; }
        public bool OnNetworkRevocationFailed { get; init; }
        public bool OffNetworkRevocationFailed { get; init; }
        public bool Cnsa10FloorFailed { get; init; }
        public int HighRiskLeafCryptoCount { get; init; }
        public int FlaggedTemplateCount { get; init; }
        public int UnaccountedRootSubCaCount { get; init; }
        public bool RootLedgerMismatch { get; init; }
        public bool ValidityAlignedFailed { get; init; }
    }
}
