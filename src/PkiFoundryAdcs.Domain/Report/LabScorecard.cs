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
    public HardenedAssessment? Hardened { get; init; }

    /// <summary>Raw 7-pillar score before any explicit exfiltration-risk deduction.</summary>
    public int BaseScore { get; init; }

    /// <summary>Explicit negative risk deduction applied (e.g., 10 pts for Online Enterprise Issuing CA on software keys).</summary>
    public int PenaltyPoints { get; init; }

    /// <summary>Plain-English explanation of any applied deduction, or null when none applies.</summary>
    public string? PenaltyReason { get; init; }

    /// <summary>Plain-English datacenter/region failure survivability summary.</summary>
    public string DisasterResiliencyVerdict { get; init; } = "";

    /// <summary>NIST IR 8547 (2030/2035) CA certificate lifetime advisory when applicable, or null.</summary>
    public string? ValidityAdvisory { get; init; }

    /// <summary>False when nothing is answered, recorded or imported yet, so there is nothing to score.</summary>
    public bool Started { get; init; } = true;

    /// <summary>A lab with a working chain can be compared with a production PKI. Before that, a report shows its progress.</summary>
    public bool Comparable { get; init; } = true;

    /// <summary>The lab's parts and how far each is. Empty for an assessment.</summary>
    public IReadOnlyList<LabPart> Parts { get; init; } = [];

    /// <summary>What this lab planned and has not recorded yet.</summary>
    public IReadOnlyList<ScoreItem> StillToDo => NextTimeRecommendations.Where(item => item.Category == LabScorecard.Execution).ToList();

    /// <summary>What a production PKI would add to this design.</summary>
    public IReadOnlyList<ScoreItem> ForProduction => NextTimeRecommendations.Where(item => item.Category != LabScorecard.Execution).ToList();

    /// <summary>Response and script-collection telemetry for Assessment Mode (null for Build labs).</summary>
    public AssessmentTelemetry? Telemetry { get; init; }
}

/// <summary>
/// Evaluates a PKI lab or existing AD CS assessment across seven engineering pillars (0–100), including
/// separate Online Issuing CA vs. Offline Root CA private key protection, Disaster Resiliency (datacenter/region
/// failure survivability), and NIST IR 8547 CA lifetime alignment.
/// Scores strictly award 0 for 'Unsure' in Assessment mode (so fresh assessments start at 0/100) and apply an
/// explicit -10 pt exfiltration deduction when an Online CA is confirmed on software keys (never deducted
/// for an air-gapped Offline Root CA).
/// </summary>
public static class LabScorecard
{
    public const int OnlineSoftwareKeyPenalty = 10;

    public const string Execution = "Build and tests";

    /// <summary>The heading above what a report compares with production, and the sentence before a lab has a chain.</summary>
    public const string ProductionHeading = "For a production PKI";

    public const string NotComparedYet = "The comparison with a production PKI starts when this lab has a working chain.";

    public static LabScorecardResult Evaluate(LabProject project, IReadOnlyList<PlannedModule> journey, DateTimeOffset? at = null)
    {
        var now = at ?? DateTimeOffset.UtcNow;
        var design = DesignAnswers.Latest(project.Answers);
        var plan = LabInventory.Plan(project);
        var hierarchies = LabHierarchies.All(design);
        var forest = JourneyPlanner.ForestMode(project) ?? JourneyPlanner.ForestNew;
        var hierarchy = JourneyPlanner.EffectiveHierarchy(JourneyPlanner.HierarchyAnswer(project), forest);
        var revocation = DesignAnswers.Value(project, DesignAnswers.QuestionRevocation);
        var kspChoice = LabKeyStorage.CanonicalMode(LabKeyStorage.Choice(design));
        var assigned = LabCaChoices.HasProviders(design);
        var cas = CaState.All(project, now);
        var online = cas.Where(c => !c.Offline).ToArray();
        var offline = cas.Where(c => c.Offline).ToArray();
        var recorded = online.Where(c => c.Install != null).ToArray();
        string Weakest(IEnumerable<CaState> group) => group.Where(c => c.Install != null)
            .Select(c => LabCaChoices.Mode(c.Identity.Provider)).OrderBy(mode => mode == LabKeyStorage.Software ? 0 : 1)
            .FirstOrDefault() ?? LabKeyStorage.Software;
        if (assigned) kspChoice = Weakest(online);
        var terms = CaPreflight.Applies(project) && project.Hardened != null || LabCaChoices.Applies(design)
            ? hierarchies.Select(h => (h.KeyAlgorithm, h.IsClassical, Term: CaTerm.For(project, new(h.Family, CaTier.Root)))).ToList()
            : [];
        var primaryTerm = terms.FirstOrDefault().Term;
        var classical = cas.Where(c => c.Classical).ToArray();
        var last = classical.OrderByDescending(c => c.Expiry).FirstOrDefault();
        var advisory = last?.Expiry.Year > 2030
            ? $"{last.Identity.Host} · {(last.Observed ? "Observed" : "Projected")} expiry {last.Expiry:yyyy-MM-dd}. Review the 2030 and 2035 classical transition milestones."
            : null;
        var complete = cas.Length > 0 && cas.All(c => c.Install != null);
        var onlineComplete = recorded.Length > 0 && recorded.Length == online.Length;
        var unknownProvider = assigned && recorded.Any(c => c.Identity.Provider is not { } p
            || p.Device == KeyDevice.Unknown && LabCaChoices.Mode(p) == LabKeyStorage.Software);
        var knownSoftware = recorded.Any(c => c.Identity.Provider?.Device is KeyDevice.Software or KeyDevice.Simulator);
        var hasDr = LabDesigner.Has(LabDesigner.DisasterResiliency, design);
        var caRecorded = cas.Any(c => c.Install != null);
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
            CryptoConfirmed = complete,
            ValidityConfirmed = complete,
            PendingOffline = offline.Any(c => c.Install == null),
            PendingOnline = online.Length - recorded.Length,
            SoftwareApi = recorded.FirstOrDefault(c => c.Identity.Provider?.Device == KeyDevice.Software)?.Identity.Provider?.Api.ToUpperInvariant(),
            OnlineKspConfirmed = kspChoice == LabKeyStorage.QuasiHardware ? onlineComplete && bindRecorded : (onlineComplete && !unknownProvider) || knownSoftware,
            HasActiveDirectory = forest != JourneyPlanner.ForestNone,
            HasJumpServer = LabDesigner.Has(LabDesigner.Tier0Jump, design),
            PrimaryKeyAlgorithm = DesignAnswers.LabKeyAlgorithm(design) ?? "",
            HasMlDsa = hierarchies.Any(h => h.IsMlDsa),
            HasClassical = hierarchies.Any(h => h.IsClassical),
            ClassicalAlgorithmsSummary = string.Join(", ", hierarchies.Where(h => h.IsClassical).Select(h => h.KeyAlgorithm).Order(StringComparer.Ordinal)),
            ClassicalBelowFloor = classical.Any(c => c.Identity.Algorithm is "RSA-2048" or "ECDSA-P256"),
            RootValidityYears = primaryTerm?.RootYears ?? LabCa.RootValidityYears(design),
            IssuingValidityYears = primaryTerm?.IssuingYears ?? LabCa.IssuingValidityYears(design),
            ValidityAdvisory = advisory,
            FamilyTerms = terms.Count == 0 ? null : string.Join(" · ", terms.Select(t =>
                $"{t.KeyAlgorithm} root {t.Term.RootYears}y" + (t.Term.IssuingYears is { } years ? $" / issuing {years}y" : ""))),
            ValidityAlignedFailed = cas.Any(c => c.Problem != null),
            Rsa2048BeyondLimit = classical.Any(c => c.Identity.Algorithm == "RSA-2048" && c.Expiry > CaTerm.Rsa2048Limit),
            KspMode = kspChoice,
            OfflineRootKspMode = assigned ? Weakest(offline) : LabHsm.IsOn(design) ? LabKeyStorage.Software : kspChoice,
            CustomKspName = assigned ? string.Join(", ", recorded.Select(c => c.Identity.Provider?.Name).Distinct())
                : LabKeyStorage.Name(project),
            KeysInHsmSimulator = kspChoice == LabKeyStorage.Custom && LabHsm.IsOn(design),
            MlDsaKeysInSoftware = !assigned && LabKeyStorage.MlDsaInSoftwareNote(design) is not null,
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
            HasDenyInboundFirewall = LabFirewall.NeedsScript(design) && LabFirewall.IsDenyInbound(design),
            HasStaticRpc = LabFirewall.NeedsScript(design) && ((design.TryGetValue(LabFirewall.QuestionCaRpc, out var caRpc) && caRpc == LabFirewall.Static)
                || (design.TryGetValue(LabFirewall.QuestionDcRpc, out var dcRpc) && dcRpc == LabFirewall.Static)),
            HasKeyCeremony = LabDesigner.Has(LabDesigner.KeyCeremony, design),
            CeremonyMode = LabCeremony.DesignMode(design),
            RatificationRequired = LabRatification.IsRequired(project),
            KeyStepsWitnessed = LabSeals.IsOn(design) && LabSeals.KeyStepsOnly(design),
            RatifiedStepCount = project.StepRatifications.Count,
            SoloDrillCount = project.StepRatifications.Count(r => r.SoloDrill),
            HasCaAuditing = complete && cas.All(c => c.Install!.AuditLines),
            HasPkiAlerting = LabDesigner.Has(LabDesigner.PkiAlerts, design),
            JumpServerName = plan.Machines.FirstOrDefault(m => m.Key == LabNames.JumpServer)?.Name ?? "PKIJMP01"
        };

        var parts = LabStops.Parts(journey, design);

        // 7. Execution & Verification Coverage (10 pts) for Build Labs
        var execItems = new List<ScoreItem>();
        var totalSteps = journey.Count;
        var recordedSteps = journey.Count(s => s.Availability == ModuleAvailability.Recorded);
        var pctSteps = totalSteps == 0 ? 0 : (double)recordedSteps / totalSteps;
        var stepEarned = (int)Math.Round(pctSteps * 6.0, MidpointRounding.AwayFromZero);
        execItems.Add(new ScoreItem(
            Execution,
            "Planned steps recorded",
            stepEarned,
            6,
            stepEarned >= 6 ? ScoreStatus.Strong : stepEarned >= 3 ? ScoreStatus.Partial : ScoreStatus.Gap,
            recordedSteps + " of " + totalSteps + " planned lab steps recorded (" + (int)Math.Round(pctSteps * 100) + "%).",
            recordedSteps < totalSteps ? "Finish and record the last " + Words.Count(totalSteps - recordedSteps, "step") + "." : null));

        var realObs = project.Observations.Count(o => ObservationStore.IsCurrent(o) && !o.Synthetic);
        var syntheticObs = project.Observations.Count(o => ObservationStore.IsCurrent(o) && o.Synthetic);
        var testSteps = journey.Where(s => JourneyPlanner.PhaseOf(s.Module) == JourneyPlanner.PhaseTest).ToList();
        var recordedTests = testSteps.Count(s => s.Availability == ModuleAvailability.Recorded);
        var evEarned = (realObs > 0 ? 2 : 0) + (testSteps.Count > 0 && recordedTests == testSteps.Count ? 2 : recordedTests > 0 ? 1 : 0);
        execItems.Add(new ScoreItem(
            Execution,
            "Server evidence and tests",
            evEarned,
            4,
            evEarned == 4 ? ScoreStatus.Strong : evEarned > 0 ? ScoreStatus.Partial : ScoreStatus.Gap,
            Words.Count(realObs, "file") + " imported from your servers"
                + (syntheticObs > 0 ? " (" + syntheticObs + " synthetic)" : "")
                + "; " + recordedTests + " of " + Words.Count(testSteps.Count, "test") + " recorded.",
            evEarned == 4
                ? null
                : "Import a readiness or directory check from your own servers, and finish the tests."));

        return EvaluateCore(profile, new ScorePillar(Execution, execItems.Sum(i => i.Earned), execItems.Sum(i => i.Max), execItems), isAssessment: false, hardened: CaPreflight.Applies(project),
                started: recordedSteps > 0 || caRecorded || realLabFile)
            with
            {
                Hardened = CaPreflight.Applies(project) ? HardenedAssessment.Evaluate(project, now) : null,
                Parts = parts,
                Comparable = parts.FirstOrDefault(part => part.Stop == LabStop.Chain) is not { Reached: false }
            };
    }

    /// <summary>
    /// Scores an existing AD CS PKI assessment using the exact same six architecture, cryptography, revocation,
    /// disaster resiliency, hardening, and governance criteria as Design &amp; Build labs, paired with an
    /// Evidence Confidence pillar. Every 'Unsure' control scores 0 so untouched assessments start cleanly at 0/100.
    /// </summary>
    public static LabScorecardResult EvaluateAssessment(PkiAssessmentProfile assessment, LabProject? scope = null)
    {
        if (scope != null && !CaPreflight.Applies(scope)) scope = null;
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

        var online = assessment.KeyProtection(false);
        var roots = assessment.KeyProtection(true);
        if (online.Software)
        {
            effectiveKsp = LabKeyStorage.Software;
            onlineKspConfirmed = true;
        }
        if (roots.Software) effectiveOfflineRootKsp = LabKeyStorage.Software;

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
            OnlineKeyGap = online.Gap,
            RootKeyGap = roots.Gap,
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
            HttpCdpUrl = string.IsNullOrWhiteSpace(assessment.HttpCdpUrl) ? "address not given" : assessment.HttpCdpUrl,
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
            JumpServerName = "a jump server or privileged workstation",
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
            evState = "Read by script from AD and every CA found ("
                + assessment.CollectedSourceHost + "; " + telemetry.UnsureCount + " marked Unsure).";
            evNext = telemetry.UnsureCount > 0
                ? "Check the " + Words.Count(telemetry.UnsureCount, "answer") + " marked Unsure. The report lists how."
                : null;
        }
        else if (hasLocalCa)
        {
            evEarned = 8;
            evStatus = ScoreStatus.Partial;
            evState = $"Read by script from AD and {assessment.LocalCaHostsInspected.Count} of {Words.Count(assessment.DiscoveredCas.Count, "issuing CA")} ({assessment.CollectedSourceHost}).";
            evNext = "Run Get-PkiPostureAssessment.ps1 on the other issuing CAs and import the results, to see where they differ.";
        }
        else if (hasAdScan)
        {
            evEarned = 7;
            evStatus = ScoreStatus.Partial;
            evState = "AD was read by script (" + assessment.CollectedSourceHost + "). No CA's own settings were.";
            evNext = "Run Get-PkiPostureAssessment.ps1 on each issuing CA, or answer for it by hand.";
        }
        else if (hasAnyManualAnswer)
        {
            evEarned = 4;
            evStatus = ScoreStatus.Partial;
            evState = $"Manual answers only ({telemetry.ConfirmedYesCount} Yes, {telemetry.ConfirmedNoCount} No, {telemetry.UnsureCount} Unsure).";
            evNext = "Sections 1, 2 and 4 have read-only scripts that can confirm the answers.";
        }
        else
        {
            evEarned = 0;
            evStatus = ScoreStatus.Gap;
            evState = "Not started.";
            evNext = "Answer what you know, or run the read-only AD script in section 1.";
        }

        evItems.Add(new ScoreItem(
            "Evidence behind the answers",
            "How the answers were checked",
            evEarned,
            10,
            evStatus,
            evState,
            evNext));

        var started = hasAnyManualAnswer || hasAdScan || hasLocalCa || telemetry.ObservedFieldCount > 0;
        var result = EvaluateCore(snapshot, new ScorePillar("Evidence behind the answers", evEarned, 10, evItems), isAssessment: true, hardened: scope != null, started: started);
        return result with
        {
            Started = started,
            Summary = Answered(result, telemetry, started),
            DisasterResiliencyVerdict = SiteLoss(assessment.RedundantHttpRevocation, assessment.RedundantIssuingCa),
            Telemetry = telemetry,
            Hardened = scope == null ? null : HardenedAssessment.Evaluate(scope, DateTimeOffset.UtcNow)
        };
    }

    /// <summary>An unanswered control is not a finding, so the summary counts answers and says what the rest score.</summary>
    private static string Answered(LabScorecardResult result, AssessmentTelemetry telemetry, bool started)
    {
        if (!started)
            return "Nothing is answered yet. Answer the controls you know, or import a read-only collection.";
        var answered = telemetry.ConfirmedYesCount + telemetry.ConfirmedNoCount;
        var total = answered + telemetry.UnsureCount;
        return FormattableString.Invariant($"Score {result.Score}/100 ({result.Band}){Penalty(result.BaseScore, result.PenaltyPoints)}. {answered} of {total} controls answered: {telemetry.ConfirmedYesCount} yes, {telemetry.ConfirmedNoCount} no.")
            + (telemetry.UnsureCount > 0 ? " An unsure control scores 0 until it is answered." : "");
    }

    private static string Penalty(int baseScore, int points) =>
        points > 0 ? FormattableString.Invariant($" (base {baseScore} minus {points} for an online CA key in software)") : "";

    /// <summary>What a site outage takes down, from the answers given. Nothing is said about what nobody answered.</summary>
    private static string SiteLoss(AssessAnswer http, AssessAnswer issuing) => (http, issuing) switch
    {
        (AssessAnswer.Unsure, AssessAnswer.Unsure) => "",
        (AssessAnswer.Unsure, AssessAnswer.Yes) => "A second site can issue certificates. Whether CRLs and OCSP survive a site outage is not answered.",
        (AssessAnswer.Unsure, _) => "Issuance stops if the issuing CA's site fails. Whether CRLs and OCSP survive a site outage is not answered.",
        (AssessAnswer.Yes, AssessAnswer.Unsure) => "Existing certificates keep validating if one site fails. Whether new ones can be issued is not answered.",
        (_, AssessAnswer.Unsure) => "CRLs and OCSP are in one site, so its failure breaks validation. Whether new certificates can be issued is not answered.",
        _ => SiteLoss(http == AssessAnswer.Yes, issuing == AssessAnswer.Yes)
    };

    private static string SiteLoss(bool http, bool issuing) => (http, issuing) switch
    {
        (true, true) => "High survivability: CRLs, OCSP and new certificates all survive the loss of one site.",
        (true, false) => "Existing certificates keep validating if site A fails. New certificates wait until the only issuing CA is back.",
        (false, true) => "Site B can issue certificates, but CRLs and OCSP are in one site, so its failure breaks validation.",
        _ => "Single-site exposure: if the site fails, CRLs, OCSP and new certificates all stop."
    };

    private static LabScorecardResult EvaluateCore(PkiPostureSnapshot s, ScorePillar seventhPillar, bool isAssessment, bool hardened, bool started)
    {
        // =========================================================================
        // 1. CA Hierarchy & Isolation (15 pts)
        // =========================================================================
        var hierarchyItems = new List<ScoreItem>();
        var isTieredOffline = s.HierarchyConfirmed && s.Hierarchy is "ad-2" or "ad-3" or "standalone-2" or LabRootCeremony.Hierarchy;
        int rootEarned;
        ScoreStatus rootStatus;
        string rootState;
        string? rootNext;
        if (!s.HierarchyConfirmed)
        {
            rootEarned = 0;
            rootStatus = ScoreStatus.Gap;
            rootState = isAssessment
                ? "Unsure. A hierarchy read from AD does not show that the root is offline."
                : "Not recorded. The design hierarchy is not counted until a CA step is recorded or a real readiness or directory file is imported.";
            rootNext = isAssessment
                ? "Attest the air gap in the assessment. Importing ad-2 or ad-3 does not prove the root is offline."
                : "Record the CA install, or import a readiness or directory check that is not a synthetic sample.";
        }
        else if (!isTieredOffline)
        {
            rootEarned = 3;
            rootStatus = ScoreStatus.Gap;
            rootState = "The root key is on a networked server (" + s.Hierarchy + ").";
            rootNext = "Move to two tiers, with the root on a workgroup server that has no network.";
        }
        else if (isAssessment && s.RootLedgerMismatch)
        {
            rootEarned = 7;
            rootStatus = ScoreStatus.Partial;
            rootState = s.UnaccountedRootSubCaCount > 0
                ? $"The root is offline ({s.Hierarchy}), but it signed {Words.Count(s.UnaccountedRootSubCaCount, "CA certificate")} that nobody accounted for or revoked."
                : $"The root is offline ({s.Hierarchy}), but nobody checked what it signed against the CAs in use.";
            rootNext = "Run -Scope RootAudit on the root. Find out what each CA certificate is, and revoke any that is retired or unknown.";
        }
        else
        {
            rootEarned = 10;
            rootStatus = ScoreStatus.Strong;
            rootState = "The root CA is offline (" + s.Hierarchy + ").";
            rootNext = null;
        }
        hierarchyItems.Add(new ScoreItem("Hierarchy and isolation", "Offline root CA", rootEarned, 10, rootStatus, rootState, rootNext));

        hierarchyItems.Add(new ScoreItem(
            "Hierarchy and isolation",
            "Jump server for administrators",
            s.HasJumpServer ? 5 : 0,
            5,
            s.HasJumpServer ? ScoreStatus.Strong : ScoreStatus.Gap,
            s.HasJumpServer
                ? "Administrators manage PKI servers from " + s.JumpServerName + "."
                : "No jump server.",
            s.HasJumpServer
                ? null
                : "Add a jump server, and accept RDP, WinRM and remote tools only from its address. The CAs can then run Server Core."));

        // =========================================================================
        // 2. Cryptography & Key Protection (22 pts)
        //    - CA & leaf cryptographic floor (CNSA 1.0 / 2.0): 6 pts
        //    - CA validity, NIST 2030/2035 longevity & AD trust hygiene: 4 pts
        //    - Online Issuing CA private key protection (exfiltration resistance): 8 pts
        //    - Offline Root CA key protection & custody: 4 pts (software plus ceremony is 2; software-then-hardware is 1 under a key minted in hardware)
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
                ? "Unsure. CA and template algorithms are not confirmed."
                : "Not recorded. Pending matching installations for all CAs.";
            algNext = isAssessment
                ? "Confirm active CA and template cryptography, or run -Scope AdInventory. CNSA 1.0 is RSA 3072 or larger, ECDSA P-384, and SHA-384. CNSA 2.0 signatures are ML-DSA-87."
                : "Record the CA install. RSA-2048 leaves and SHA-256 RSA signatures are a compatibility limit, not a CNSA 1.0 pass.";
        }
        else
        {
            if (s.ClassicalBelowFloor)
            {
                algEarned = 1;
                algStatus = ScoreStatus.Gap;
                algState = $"Classical CA keys ({s.ClassicalAlgorithmsSummary}) include a baseline algorithm.";
                algNext = "Review the RSA-2048 or ECDSA P-256 hierarchy against client requirements and the transition plan.";
            }
            else if (s.HasMlDsa && s.HasClassical)
            {
                algEarned = 6;
                algStatus = ScoreStatus.Strong;
                algState = "Classical CAs (" + s.ClassicalAlgorithmsSummary
                    + ") beside an ML-DSA pilot: ML-DSA-87 root, ML-DSA-65 issuing CA, ML-DSA-44 certificates.";
                algNext = null;
            }
            else if (s.HasMlDsa)
            {
                algEarned = 5;
                algStatus = ScoreStatus.Strong;
                algState = "An ML-DSA hierarchy (" + s.PrimaryKeyAlgorithm + ").";
                algNext = "Run it beside an RSA or ECDSA hierarchy, so domain sign-in and older clients still work.";
            }
            else if (s.PrimaryKeyAlgorithm is "ECDSA-P384" or "ECDSA-P521" or "RSA-4096" or "RSA-3072")
            {
                algEarned = 4;
                algStatus = ScoreStatus.Partial;
                algState = "Strong classical CAs (" + s.ClassicalAlgorithmsSummary + "), and no post-quantum hierarchy yet.";
                algNext = "Pilot an ML-DSA hierarchy beside it, before the NIST IR 8547 dates in 2030 and 2035. It needs Windows Server 2025 with KB5087539 or later.";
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
                    algState = $"The CA uses {s.PrimaryKeyAlgorithm}, but {Words.Count(s.HighRiskLeafCryptoCount, "template or certificate", "templates or certificates")} allow keys under 2048 bits, SHA-1 or an old provider.";
                    algNext = "Unpublish or upgrade legacy or weak leaf templates. CNSA 1.0 asks for RSA 3072 or larger, or ECDSA P-384, with SHA-384. RSA-2048 leaves are a compatibility limit.";
                }
                else
                {
                    algEarned = Math.Min(algEarned, 3);
                    algStatus = ScoreStatus.Partial;
                    algState = s.FlaggedTemplateCount > 0
                        ? $"The CA uses {s.PrimaryKeyAlgorithm}, but {Words.Count(s.FlaggedTemplateCount, "published template")} can issue RSA-2048 or ECDSA P-256, below CNSA 1.0."
                        : "CA or leaf cryptography does not meet the CNSA 1.0 floor (RSA 3072 or larger, ECDSA P-384, SHA-384) across active templates.";
                    algNext = "Raise published templates toward RSA 3072 or ECDSA P-384 with SHA-384. CNSA 2.0 signatures are ML-DSA-87, not every ML-DSA size. RSA-2048 leaves remain a compatibility limit.";
                }
            }
        }
        cryptoItems.Add(new ScoreItem("Cryptography and keys", "CA and certificate algorithms", algEarned, 6, algStatus, algState, algNext));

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
                ? "Unsure. CA lifetimes and what AD trusts are not confirmed."
                : "Not recorded. Pending matching installations for all CA lifetimes.";
            valNext = isAssessment
                ? "Confirm CA lifetimes and run -Scope AdInventory. NIST IR 8547 Table 2 deprecates RSA and ECDSA at 112 bits or more after 2030 and disallows them after 2035."
                : "Record the CA install before this design's lifetimes are counted.";
        }
        else
        {
            var validRatio = !isTieredOffline || s.IssuingValidityYears < s.RootValidityYears;
            var lifetimes = s.FamilyTerms ?? $"Root {s.RootValidityYears}y / Issuing {s.IssuingValidityYears}y";
            var hasRsa2048 = s.FamilyTerms != null ? s.Rsa2048BeyondLimit :
                string.Equals(s.PrimaryKeyAlgorithm, "RSA-2048", StringComparison.OrdinalIgnoreCase);
            if (!validRatio || s.ValidityAlignedFailed)
            {
                valEarned = 1;
                valStatus = ScoreStatus.Gap;
                valState = $"{lifetimes} · Review the CA lifetime ratio and transition dates.";
                valNext = "Keep the issuer shorter than its root. Plan RSA and ECDSA expiry by the end of 2035 and Hardened RSA-2048 by the end of 2030.";
            }
            else if (s.ValidityAdvisory is not null && hasRsa2048)
            {
                valEarned = 1;
                valStatus = ScoreStatus.Gap;
                valState = $"{lifetimes} with RSA-2048 crosses NIST IR 8547's 2030 deprecation milestone.";
                valNext = "Eliminate RSA-2048 before 2030 (use RSA-3072/4096 or ECDSA P-384 and plan ML-DSA before NIST's 2035 classical disallowance).";
            }
            else if (s.ValidityAdvisory is not null && !s.HasMlDsa)
            {
                valEarned = 3;
                valStatus = ScoreStatus.Partial;
                valState = $"{lifetimes} · Review the classical certificate transition window.";
                valNext = "Plan a parallel ML-DSA hierarchy or shorter classical transition window before NIST IR 8547 disallows all RSA/ECDSA after 2035.";
            }
            else
            {
                valEarned = 4;
                valStatus = ScoreStatus.Strong;
                valState = isTieredOffline
                    ? $"{lifetimes} fits the NIST IR 8547 dates."
                    : $"CA validity {s.RootValidityYears}y fits the NIST IR 8547 dates.";
                valNext = null;
            }

            if (s.TrustHygieneRiskCount > 0)
            {
                valEarned = s.Sha1TrustCount > 0 ? Math.Min(valEarned, 1) : Math.Max(1, valEarned - 2);
                valStatus = s.Sha1TrustCount > 0 ? ScoreStatus.Gap : ScoreStatus.Partial;
                valState = s.Sha1TrustCount > 0
                    ? $"AD still trusts {Words.Count(s.Sha1TrustCount, "SHA-1 CA certificate")}, out of {Words.Count(s.TrustHygieneRiskCount, "risk")} found."
                    : $"AD still trusts {Words.Count(s.TrustHygieneRiskCount, "CA certificate")} that may be a risk: expired, a weak key, or retired.";
                valNext = "Remove them from the Certification Authorities and NTAuth containers, once you know that nothing depends on them.";
            }
        }
        cryptoItems.Add(new ScoreItem("Cryptography and keys", s.TrustHygieneRiskCount > 0 ? "CA lifetimes and what AD trusts" : "CA lifetimes", valEarned, 4, valStatus, valState, valNext));

        // Online Issuing CA Private Key Protection (Exfiltration Resistance) — 8 pts (+ explicit -10 pt deduction if confirmed software!)
        int onlineKeyEarned;
        ScoreStatus onlineKeyStatus;
        string onlineKeyState;
        string? onlineKeyNext;
        int penaltyPoints = 0;
        string? penaltyReason = null;

        if (hardened)
        {
            onlineKeyEarned = 0;
            onlineKeyStatus = ScoreStatus.Gap;
            onlineKeyState = "Online custody is assessed separately under Hardened.";
            onlineKeyNext = "Review matched custody evidence.";
        }
        else if (s.OnlineKeyGap)
        {
            onlineKeyEarned = 0;
            onlineKeyStatus = ScoreStatus.Gap;
            onlineKeyState = "Local CA key inspection is incomplete or found a conflict or unsafe export policy.";
            onlineKeyNext = "Review CA key protection and repeat LocalCa after resolving the finding.";
        }
        else if (!s.OnlineKspConfirmed)
        {
            onlineKeyEarned = 0;
            onlineKeyStatus = ScoreStatus.Gap;
            onlineKeyState = isAssessment
                ? "Unsure. A Yes without a named provider is not scored as an HSM, and an unrecognized provider is not scored as software or hardware."
                : "Not recorded. Software-then-hardware credit waits until the bind step is recorded. Software or a named custom provider is counted only after a CA install is recorded. ML-DSA stays on the software KSP.";
            onlineKeyNext = isAssessment
                ? "Name the provider from -Scope LocalCa. A catalog HSM is hardware. A smart card or TPM provider starts as software-then-hardware until you record that the key was minted in the device. Any other name stays unrecognized."
                : "Record the online CA installations. For a later hardware bind, also record the binding step.";
        }
        else
        {
            var canonicalOnline = LabKeyStorage.CanonicalMode(s.KspMode);
            if (canonicalOnline == LabKeyStorage.Native)
            {
                onlineKeyEarned = 8;
                onlineKeyStatus = ScoreStatus.Strong;
                onlineKeyState = "Online hardware storage was recorded. An installation record alone cannot verify in-device key generation.";
                onlineKeyNext = "A software key bound to the device afterward is software-then-hardware and scores 5/8. A named HSM is the same 8/8.";
            }
            else if (canonicalOnline == LabKeyStorage.Custom && s.KeysInHsmSimulator)
            {
                onlineKeyEarned = 0;
                onlineKeyStatus = ScoreStatus.Gap;
                onlineKeyState = "The online CA keys are in Utimaco's HSM simulator. It behaves like the HSM but is software on a lab server, with no physical protection, and its ADMIN key is the same on every install. It is scored as a software key.";
                onlineKeyNext = "A real HSM with the same provider earns 8/8. The setup steps are the same.";
                penaltyPoints = OnlineSoftwareKeyPenalty;
                penaltyReason = "The online CA key is in an HSM simulator, which is software. The online software-key deduction applies.";
            }
            else if (canonicalOnline == LabKeyStorage.Custom && s.MlDsaKeysInSoftware)
            {
                onlineKeyEarned = 0;
                onlineKeyStatus = ScoreStatus.Gap;
                onlineKeyState = "The classical CA keys use " + (s.CustomKspName ?? "the named provider") + ", but it does not hold ML-DSA, so the online ML-DSA CA key stays in the Microsoft Software Key Storage Provider.";
                onlineKeyNext = "Use a provider that holds ML-DSA keys through CNG and mark it so, or leave ML-DSA out of a design meant to keep every CA key in hardware.";
                penaltyPoints = OnlineSoftwareKeyPenalty;
                penaltyReason = "An online ML-DSA CA remains on the Microsoft Software Key Storage Provider. The named hardware provider does not cover it.";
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
                onlineKeyState = "A classical software-then-hardware bind does not cover ML-DSA. Those keys stay in the software KSP, so the online software-key deduction still applies.";
                onlineKeyNext = "Use a PQC-capable HSM before treating an ML-DSA online CA as hardware-backed. A vTPM key also travels with the VM.";
                penaltyPoints = OnlineSoftwareKeyPenalty;
                penaltyReason = "An online ML-DSA CA remains on the Microsoft Software Key Storage Provider. The classical software-then-hardware bind does not remove the software-key deduction.";
            }
            else if (canonicalOnline == LabKeyStorage.QuasiHardware)
            {
                onlineKeyEarned = 5;
                onlineKeyStatus = ScoreStatus.Partial;
                onlineKeyState = "Software-then-hardware protection recorded for a classical key. A provider check alone cannot establish how the key was generated.";
                onlineKeyNext = "A FIPS 140-3 HSM is a separate choice. Foundry does not install the vendor provider.";
            }
            else
            {
                onlineKeyEarned = 0;
                onlineKeyStatus = ScoreStatus.Gap;
                onlineKeyState = "Software " + (s.SoftwareApi ?? "KSP") + " on an online CA. The key file can be copied off the server and used elsewhere, with no record. " + OnlineSoftwareKeyPenalty + " points are taken off.";
                onlineKeyNext = "Use an HSM, smart card or vTPM for the issuing CA keys. That scores 5 to 8 points here, and removes the " + OnlineSoftwareKeyPenalty + "-point deduction.";
                penaltyPoints = OnlineSoftwareKeyPenalty;
                penaltyReason = "An online CA key is in software (" + (s.SoftwareApi ?? "KSP") + "), so it can be copied and used to sign certificates that the CA never records. A smart card, vTPM or HSM removes the deduction. An offline root's key is scored on its own.";
            }
        }
        if (!hardened && s.PendingOnline > 0)
            onlineKeyState = $"{Words.Count(s.PendingOnline, "online CA")} not installed yet. " + (penaltyPoints > 0 ? onlineKeyState : "No hardware credit until all online installations match.");
        cryptoItems.Add(new ScoreItem("Cryptography and keys", "Online CA keys", onlineKeyEarned, 8, onlineKeyStatus, onlineKeyState, onlineKeyNext));

        // Offline Root CA Key Protection & Custody — 4 pts. Software with a ceremony is 2. Software-then-hardware is 1 under a key minted in the device or an HSM.
        int offlineRootKeyEarned;
        ScoreStatus offlineRootKeyStatus;
        string offlineRootKeyState;
        string? offlineRootKeyNext;
        if (hardened)
        {
            offlineRootKeyEarned = 0;
            offlineRootKeyStatus = ScoreStatus.Gap;
            offlineRootKeyState = "Offline custody is assessed separately under Hardened.";
            offlineRootKeyNext = "Review matched custody evidence.";
        }
        else if (!s.HierarchyConfirmed || s.PendingOffline)
        {
            offlineRootKeyEarned = 0;
            offlineRootKeyStatus = ScoreStatus.Gap;
            offlineRootKeyState = isAssessment
                ? "Unsure. Offline root custody is not counted until the air gap is attested."
                : "Pending matching offline root installations.";
            offlineRootKeyNext = isAssessment
                ? "Attest the air gap, then record offline root key custody. An ad-2 hierarchy string is not that attestation."
                : "Record every current offline root installation.";
        }
        else if (!isTieredOffline)
        {
            offlineRootKeyEarned = 0;
            offlineRootKeyStatus = ScoreStatus.Gap;
            offlineRootKeyState = "The root is not offline. Software with no ceremony is 0/4 until the root is offline.";
            offlineRootKeyNext = "Air-gap the root. Software with no ceremony is then 1/4, and a ceremony makes it 2/4, one point under hardware.";
        }
        else if (s.RootKeyGap)
        {
            offlineRootKeyEarned = 0;
            offlineRootKeyStatus = ScoreStatus.Gap;
            offlineRootKeyState = "Root key inspection is incomplete or found a conflict or unsafe export policy.";
            offlineRootKeyNext = "Review CA key protection and repeat RootAudit after resolving the finding.";
        }
        else if (isAssessment && s.OfflineRootKeyUnprotected)
        {
            offlineRootKeyEarned = 0;
            offlineRootKeyStatus = ScoreStatus.Gap;
            offlineRootKeyState = "Offline root key custody was answered No.";
            offlineRootKeyNext = "Air-gapped software with no ceremony is 1/4. A ceremony makes software 2/4. Software-then-hardware is 3/4. A key minted in the device or an HSM is 4/4.";
        }
        else
        {
            var pure = LabKeyStorage.IsPureHardware(s.OfflineRootKspMode);
            var quasi = LabKeyStorage.CanonicalMode(s.OfflineRootKspMode) == LabKeyStorage.QuasiHardware;
            if (pure && s.HasKeyCeremony)
            {
                offlineRootKeyEarned = 4;
                offlineRootKeyStatus = ScoreStatus.Strong;
                offlineRootKeyState = "Air-gapped root. Hardware custody and a ceremony are recorded. Generation requires independent evidence.";
                offlineRootKeyNext = null;
            }
            else if (quasi && s.HasKeyCeremony)
            {
                offlineRootKeyEarned = 3;
                offlineRootKeyStatus = ScoreStatus.Partial;
                offlineRootKeyState = "Air-gapped root. Software-then-hardware provider or binding recorded. Original generation is unverified. That is 1 point under a key minted in the device or an HSM.";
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
                offlineRootKeyState = "Air-gapped root with recorded hardware custody. No witnessed ceremony yet.";
                offlineRootKeyNext = "Record the key ceremony. That is the last point.";
            }
            else if (quasi)
            {
                offlineRootKeyEarned = 2;
                offlineRootKeyStatus = ScoreStatus.Partial;
                offlineRootKeyState = "Air-gapped software-then-hardware key, and no witnessed ceremony yet. Software-then-hardware is 1 point under a key minted in the device.";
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
                offlineRootKeyNext = "Choose software, software-then-hardware, or a key minted in the device. Software with no ceremony is 1/4.";
            }
        }
        cryptoItems.Add(new ScoreItem("Cryptography and keys", "Offline root CA key", offlineRootKeyEarned, 4, offlineRootKeyStatus, offlineRootKeyState, offlineRootKeyNext));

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
            ? (isAssessment ? "No HTTP address confirmed." : "No HTTP address for CRLs.")
            : revReachFailed
                ? $"CRLs and CA certificates are on HTTP ({s.HttpCdpUrl}), but a check failed ("
                    + string.Join(" and ", new[] { s.OnNetworkRevocationFailed ? "inside the network" : null, s.OffNetworkRevocationFailed ? "outside the network" : null }.Where(x => x is not null)) + ")."
                : (isAssessment
                    ? "CRLs and CA certificates are on plain HTTP (" + s.HttpCdpUrl + "), so computers outside the domain and network can reach them."
                    : "A web server publishes CRLs and CA certificates over HTTP (" + s.HttpCdpUrl + ").");
        var httpCdpNext = !s.HasHttpCdp
            ? (isAssessment
                ? "Publish CRLs and CA certificates at a plain HTTP address with no spaces. A web server, object storage or CDN works."
                : "Add a PKI web server, so computers outside the domain and network can reach CRLs and CA certificates.")
            : revReachFailed
                ? "Check DNS, the CDN and firewall rules, and that HTTP comes before LDAP in the certificate. Then run the checks again, inside and outside the network."
                : null;
        revItems.Add(new ScoreItem(
            "Revocation and availability",
            isAssessment ? "CRLs and CA certificates over HTTP" : "CRLs and CA certificates over HTTP",
            httpCdpEarned,
            6,
            httpCdpStatus,
            httpCdpState,
            httpCdpNext));

        revItems.Add(new ScoreItem(
            "Revocation and availability",
            "Automatic CRL publishing",
            s.HasCrlAutomation ? 4 : (s.HasHttpCdp ? 1 : 0),
            4,
            s.HasCrlAutomation ? ScoreStatus.Strong : s.HasHttpCdp ? ScoreStatus.Partial : ScoreStatus.Gap,
            s.HasCrlAutomation
                ? (isAssessment
                    ? "CRLs overlap, and a failed upload is tried again."
                    : "CRLs overlap, and a scheduled task copies them to the web servers after each publish and every hour.")
                : "The CA copies CRLs itself, once, with no retry.",
            s.HasCrlAutomation
                ? null
                : (isAssessment
                    ? "Publish each CRL well before the last one expires, and retry failed uploads, so a short outage never leaves an expired CRL."
                    : "Turn on automatic CRL publishing, so a web server restart never leaves an expired CRL.")));

        int ocspEarned = s.HasOcsp ? (s.NeedsPqcOcsp && !s.HasPqcOcsp ? 1 : 2) : 0;
        var ocspStatus = ocspEarned == 2 ? ScoreStatus.Strong : ocspEarned > 0 ? ScoreStatus.Partial : ScoreStatus.Gap;
        var ocspState = s.HasOcsp
            ? (s.HasPqcOcsp
                ? "One Online Responder for RSA and ECDSA, and one for ML-DSA."
                : "An Online Responder answers for one certificate at a time.")
            : "No Online Responder. Clients use CRLs.";
        revItems.Add(new ScoreItem(
            "Revocation and availability",
            "Online Responder (OCSP)",
            ocspEarned,
            2,
            ocspStatus,
            ocspState,
            ocspEarned == 2 ? null : "Optional: add an Online Responder, and a separate one for ML-DSA."));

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
                ? "CRLs" + (s.HasRedundantOcsp ? " and OCSP" : "") + " are at more than one site, so certificates already issued keep working if one fails."
                : "CRLs" + (s.HasRedundantOcsp ? " and OCSP" : "") + " are at site A and site B, so certificates already issued keep working if one fails.")
            : s.HasHttpCdp
                ? "CRLs are at one site. If it fails, certificates already issued stop working."
                : "No HTTP address for CRLs.";
        drItems.Add(new ScoreItem(
            "Outages and backups",
            "CRLs and OCSP at two sites",
            revSurvEarned,
            7,
            revSurvStatus,
            revSurvState,
            revSurvEarned == 7
                ? null
                : (isAssessment
                    ? "Put CRLs, and OCSP if you use it, at more than one site. Replicated storage, a CDN or a second web server works. Losing them hurts more than pausing new certificates."
                    : "Add a web server and OCSP responder at site B, behind DNS or a load balancer. Losing CRLs hurts more than pausing new certificates.")));

        drItems.Add(new ScoreItem(
            "Outages and backups",
            "Issuing CAs at two sites",
            s.HasRedundantIssuingCa ? 4 : 0,
            4,
            s.HasRedundantIssuingCa ? ScoreStatus.Strong : ScoreStatus.Gap,
            s.HasRedundantIssuingCa
                ? "Issuing CAs at both sites share one offline root, so either can issue the same certificates."
                : "One issuing CA. If its site fails, nothing new is issued until it is back.",
            s.HasRedundantIssuingCa
                ? null
                : "Add an issuing CA at site B under the same root, and test that both issue from the same templates."));

        var drBackupEarned = (s.HasAutomatedDbBackup ? 2 : 0) + (s.HasPracticedBackupDrill ? 2 : 0);
        drItems.Add(new ScoreItem(
            "Outages and backups",
            "Automatic CA backups and a restore test",
            drBackupEarned,
            4,
            drBackupEarned == 4 ? ScoreStatus.Strong : drBackupEarned > 0 ? ScoreStatus.Partial : ScoreStatus.Gap,
            (s.HasAutomatedDbBackup ? "The CA database and registry are backed up every day" : "No daily CA backup")
                + "; " + (s.HasPracticedBackupDrill ? "a restore was tested." : "no restore was tested."),
            drBackupEarned == 4
                ? null
                : "Turn on automatic CA backups, and test restoring a CA, with its key, regularly."));

        // =========================================================================
        // 5. Hardening & Access Control (14 pts)
        // =========================================================================
        var hardenItems = new List<ScoreItem>();
        var tier0Earned = s.HasTier0Hardening ? 4 : (!isAssessment && !s.HasActiveDirectory ? 2 : 0);
        hardenItems.Add(new ScoreItem(
            "Hardening and access",
            "Tier 0 accounts and logon limits",
            tier0Earned,
            4,
            s.HasTier0Hardening ? ScoreStatus.Strong : ScoreStatus.Gap,
            s.HasTier0Hardening ? "Tier 0 has its own OU and account, and a GPO limits who signs in to domain controllers." : "No Tier 0 accounts or logon limits.",
            s.HasTier0Hardening ? null : "Give Tier 0 its own accounts, and limit who signs in to domain controllers. Someone who controls one controls the PKI."));

        hardenItems.Add(new ScoreItem(
            "Hardening and access",
            "Windows security baseline",
            s.HasSecurityBaseline ? 3 : 0,
            3,
            s.HasSecurityBaseline ? ScoreStatus.Strong : ScoreStatus.Gap,
            s.HasSecurityBaseline ? "The Microsoft baseline GPOs apply to the domain, domain controllers and member servers." : "No security baseline.",
            s.HasSecurityBaseline ? null : "Apply the Microsoft baseline GPOs. They cover NTLMv2, SMB signing and LDAP signing."));

        hardenItems.Add(new ScoreItem(
            "Hardening and access",
            "AD CS role separation",
            s.HasRoleSeparation ? 3 : 0,
            3,
            s.HasRoleSeparation ? ScoreStatus.Strong : ScoreStatus.Gap,
            s.HasRoleSeparation ? "Role separation is on, with separate groups for CA administrators and certificate managers." : "Role separation is off. One person can change the CA and approve certificates.",
            s.HasRoleSeparation ? null : "Turn on role separation, so no account is both CA administrator and certificate manager."));

        var netEarned = (s.HasDenyInboundFirewall ? 2 : 0) + (s.HasStaticRpc ? 2 : 0);
        hardenItems.Add(new ScoreItem(
            "Hardening and access",
            "Host firewall and fixed RPC ports",
            netEarned,
            4,
            netEarned == 4 ? ScoreStatus.Strong : netEarned > 0 ? ScoreStatus.Partial : ScoreStatus.Gap,
            s.HasDenyInboundFirewall
                ? "The host firewall blocks inbound traffic by default" + (s.HasStaticRpc ? ", and RPC uses fixed ports." : ". RPC still uses the dynamic range.")
                : "The host firewall uses the Windows defaults.",
            netEarned == 4 ? null : "Block inbound traffic by default, and give RPC fixed ports, so only PKI traffic gets in."));

        // =========================================================================
        // 6. Governance, Monitoring & Auditability (12 pts)
        // =========================================================================
        var govItems = new List<ScoreItem>();
        var (cerEarned, cerStatus, cerState, cerNext) = !s.HasKeyCeremony
            ? (0, ScoreStatus.Gap, "No key ceremony or custody records.", "Hold a key ceremony with at least one witness, and keep the signed records.")
            : s.CeremonyMode switch
            {
                LabCeremony.ModeDualControl or LabCeremony.ModeSplitKnowledge or LabCeremony.ModeQuorum =>
                    (5, ScoreStatus.Strong, LabCeremony.ModeInfo(s.CeremonyMode).Title + " ceremony.", (string?)null),
                LabCeremony.ModeWitnessed =>
                    (4, ScoreStatus.Partial, "Witnessed ceremony.", "For the root key backup, consider dual control or split knowledge."),
                _ =>
                    (2, ScoreStatus.Partial, "One person ran the ceremony.", "Add a witness.")
            };
        govItems.Add(new ScoreItem("Governance and monitoring", "Key ceremony and custody", cerEarned, 5, cerStatus, cerState, cerNext));

        int ratEarned = s.RatificationRequired
            ? (s.SoloDrillCount > 0 ? 1 : 3)
            : s.KeyStepsWitnessed ? (s.SoloDrillCount > 0 ? 1 : 2)
            : (s.RatifiedStepCount > 0 ? 1 : 0);
        govItems.Add(new ScoreItem(
            "Governance and monitoring",
            "A second person approves changes",
            ratEarned,
            3,
            ratEarned == 3 ? ScoreStatus.Strong : ratEarned > 0 ? ScoreStatus.Partial : ScoreStatus.Gap,
            s.RatificationRequired
                ? (s.SoloDrillCount > 0
                    ? "Step ratification enabled (" + s.RatifiedStepCount + " ratified; " + s.SoloDrillCount + " in Solo lab drill mode)."
                    : "Independent witness ratification required (" + s.RatifiedStepCount + " ratified).")
                : s.KeyStepsWitnessed ? (s.SoloDrillCount > 0
                    ? "Solo dry run: one person took both roles, so nothing was independently witnessed."
                    : "A witness seals the key steps (" + s.RatifiedStepCount + " so far). Other steps are recorded without one.")
                : "Nobody else has to approve a change.",
            ratEarned == 3 ? null : "Have a second person approve each change."));

        var monEarned = (s.HasCaAuditing ? 2 : 0) + (s.HasPkiAlerting ? 2 : 0);
        govItems.Add(new ScoreItem(
            "Governance and monitoring",
            "CA auditing and alerts",
            monEarned,
            4,
            monEarned == 4 ? ScoreStatus.Strong : monEarned > 0 ? ScoreStatus.Partial : ScoreStatus.Gap,
            (s.HasCaAuditing ? "CA auditing is on" : "CA auditing is off")
                + "; " + (s.HasPkiAlerting ? "alerts cover pending requests and expiring CRLs." : "no alerts for pending requests or expiring CRLs."),
            monEarned == 4 ? null : "Set AuditFilter to 127, and send alerts for pending requests and expiring CRLs."));

        var pillars = new List<ScorePillar>
        {
            MakePillar("Hierarchy and isolation", hierarchyItems),
            MakePillar("Cryptography and keys", cryptoItems),
            MakePillar("Revocation and availability", revItems),
            MakePillar("Outages and backups", drItems),
            MakePillar("Hardening and access", hardenItems),
            MakePillar("Governance and monitoring", govItems),
            seventhPillar
        };

        var totalEarned = pillars.Sum(p => p.Earned);
        var totalMax = pillars.Sum(p => p.Max);
        var baseScore = totalMax == 0 ? 0 : (int)Math.Round(totalEarned * 100.0 / totalMax, MidpointRounding.AwayFromZero);
        var normalized = Math.Max(0, baseScore - penaltyPoints);
        var prefix = isAssessment ? "Questionnaire result: " : "Design projection: ";
        var band = !started ? "Not yet scored" : prefix + (normalized switch
        {
            >= 85 => "High alignment",
            >= 70 => "Partial alignment",
            >= 45 => "Early",
            _ => "Low alignment"
        });

        var drVerdict = SiteLoss(s.HasRedundantHttpRevocation, s.HasRedundantIssuingCa);

        var gaps = pillars
            .SelectMany(p => p.Items)
            .Where(i => i.NextTime is not null)
            .OrderByDescending(i => i.Max - i.Earned)
            .ToList();

        int Count(ScoreStatus status) => pillars.SelectMany(p => p.Items).Count(i => i.Status == status);
        var strong = Count(ScoreStatus.Strong);
        var missing = Count(ScoreStatus.Gap);
        var summary = FormattableString.Invariant($"Score {normalized}/100 ({band}){Penalty(baseScore, penaltyPoints)}. {strong} strong {(strong == 1 ? "control" : "controls")}, {Count(ScoreStatus.Partial)} partial, {missing} missing.");

        return new LabScorecardResult(normalized, 100, band, summary, pillars, gaps)
        {
            BaseScore = baseScore,
            PenaltyPoints = penaltyPoints,
            PenaltyReason = penaltyReason,
            DisasterResiliencyVerdict = drVerdict,
            Started = started,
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
        public bool PendingOffline { get; init; }
        public int PendingOnline { get; init; }
        public string? SoftwareApi { get; init; }
        public bool OnlineKeyGap { get; init; }
        public bool RootKeyGap { get; init; }
        public bool HasActiveDirectory { get; init; } = true;
        public bool HasJumpServer { get; init; }
        public string PrimaryKeyAlgorithm { get; init; } = "";
        public bool HasMlDsa { get; init; }
        public bool HasClassical { get; init; }
        public bool ClassicalBelowFloor { get; init; }
        public string ClassicalAlgorithmsSummary { get; init; } = "";
        public int RootValidityYears { get; init; } = LabCa.DefaultRootValidityYears;
        public int IssuingValidityYears { get; init; } = LabCa.DefaultIssuingValidityYears;
        public string? ValidityAdvisory { get; init; }
        public string? FamilyTerms { get; init; }
        public bool Rsa2048BeyondLimit { get; init; }
        public string KspMode { get; init; } = LabKeyStorage.Software;
        public string OfflineRootKspMode { get; init; } = LabKeyStorage.Software;
        public bool OfflineRootKeyConfirmed { get; init; }
        public bool OfflineRootKeyUnprotected { get; init; }
        public string? CustomKspName { get; init; }

        /// <summary>The named provider is the Utimaco HSM simulator: software with no physical protection.</summary>
        public bool KeysInHsmSimulator { get; init; }

        /// <summary>A named hardware provider that does not hold ML-DSA, so the ML-DSA CA keys stay in the software KSP.</summary>
        public bool MlDsaKeysInSoftware { get; init; }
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

        /// <summary>A witnessed ceremony that covers only the steps that create, use or copy a CA key.</summary>
        public bool KeyStepsWitnessed { get; init; }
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
