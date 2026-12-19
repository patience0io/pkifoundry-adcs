namespace PkiFoundryAdcs.Domain;

/// <summary>Structured architectural explanation shown behind "? Explain this design" for a preset.</summary>
public sealed record LabScenarioExplanation(
    string WhyThisDesign,
    IReadOnlyList<string> KeyDecisions,
    string WhatIsLeftOut);

/// <summary>A ready-made lab: a name, what it teaches, its simplicity vs. security ratings (1–5), and the use cases whose recommendation builds it.</summary>
/// <param name="ShortTitle">The lab name's start, such as "First CA" in "First CA lab - 2026-12-16 0943".</param>
/// <param name="Learn">What the lab's guides show, one lesson each.</param>
public sealed record LabScenario(
    string Id,
    string Title,
    string ShortTitle,
    string Summary,
    IReadOnlyList<LabLesson> Learn,
    IReadOnlyList<string> UseCases,
    int SimplicityScore = 3,
    int SecurityStrengthScore = 3,
    string Duration = "",
    string? CryptoOverride = null,
    IReadOnlyList<string>? ExtraCapabilities = null,
    LabScenarioExplanation? Explanation = null);

/// <summary>One thing a ready-made lab teaches, and the steps whose guides teach it.</summary>
public sealed record LabLesson(string Text, IReadOnlyList<string> Steps);

public enum LessonState
{
    /// <summary>A step that teaches it is still to record.</summary>
    Open,

    /// <summary>Every step that teaches it is recorded.</summary>
    Learned,

    /// <summary>The design no longer has the steps that teach it, such as after a capability was turned off.</summary>
    NotInDesign
}

/// <summary>A lesson in one lab: whether it is learned, and the titles of the planned steps that teach it.</summary>
public sealed record LessonProgress(LabLesson Lesson, LessonState State, IReadOnlyList<string> StepTitles);

/// <summary>
/// Ready-made labs for exploring PKI. A scenario is a named recommendation, not a mode: applying one runs the
/// advisor on its use cases and records the scenario beside them. The design is then an ordinary lab design, so
/// the designer, the design page, the checks and the generated scripts treat it like any other.
/// The scenario is kept while the use cases are still the scenario's. Choosing other use cases forgets it.
/// </summary>
public static class LabScenarios
{
    /// <summary>The answer that records which scenario a lab started from.</summary>
    public const string Question = "lab-scenario";

    public const string FirstCa = "first-ca";
    public const string PostQuantum = "post-quantum";
    public const string Enterprise = "enterprise-pki";
    public const string Hardened = "harden-a-ca";

    public static readonly IReadOnlyList<LabScenario> All =
    [
        new(FirstCa, "My first certificate authority", "First CA",
            "One standalone ML-DSA-87 root CA on one server, with no Active Directory. The smallest lab that issues a post-quantum certificate.",
            [
                new("What a root CA is: a key pair and a self-signed certificate that every chain ends at.", ["lab-root-ca"]),
                new("How a certificate request is made, issued by hand on the CA, then retrieved and installed.", ["lab-root-ca"]),
                new("Where a CA tells clients to find its CRL and its certificate (CDP and AIA).", ["lab-root-ca"])
            ],
            [LabAdvisor.Basics, LabAdvisor.PostQuantum],
            SimplicityScore: 5,
            SecurityStrengthScore: 1,
            Duration: "< 1 h",
            Explanation: new LabScenarioExplanation(
                "Designed for maximum simplicity: one Windows Server 2025 standalone CA with zero Active Directory dependencies so you can learn the mechanics of key generation, certificate requests, manual issuance, and post-quantum ML-DSA-87 signatures in under an hour.",
                [
                    "Single-tier standalone Root CA on 1 VM — no Domain Controller, no IIS web server, no complex networking.",
                    "Defaults to ML-DSA-87 (FIPS 204) on Windows Server 2025 so you immediately experience post-quantum cryptography without extra hierarchies.",
                    "Manual certificate approval workflow demonstrates how a CA inspects, signs, and exports a certificate request end to end."
                ],
                "Intentionally omits Active Directory auto-enrollment, an offline root tier, HTTP revocation publishing, hardening, and disaster resiliency. Not suitable for production; use Standard or Hardened Enterprise PKI when designing a real hierarchy.")),

        new(PostQuantum, "Explore post-quantum PKI", "Post-quantum",
            "An ML-DSA hierarchy beside a classical ECDSA one in a lab domain, so the two chains can be compared.",
            [
                new("How an ML-DSA root and issuing CA are built beside an ECDSA P-384 hierarchy.", ["lab-root-ca-2", "lab-enterprise-ca-2"]),
                new("What the ML-DSA chain test checks, and why Windows sign-in and web TLS stay on the classical chain.", ["lab-pqc-test", "lab-server-tls"]),
                new("How each hierarchy publishes its own CRLs and CA certificates over HTTP.", ["lab-ca-publishing", "lab-ca-publishing-2"])
            ],
            [LabAdvisor.PostQuantum, LabAdvisor.ServerTls],
            SimplicityScore: 3,
            SecurityStrengthScore: 2,
            Duration: "1-2 h",
            Explanation: new LabScenarioExplanation(
                "A focused post-quantum experimentation sandbox: pairs a classical ECDSA P-384 two-tier hierarchy beside Microsoft's Phase 1 Pure ML-DSA pilot (ML-DSA-87 root -> ML-DSA-65 issuing -> ML-DSA-44 leaf) so you can compare classical and post-quantum chains side by side.",
                [
                    "ECDSA P-384 handles Windows domain sign-in, IIS TLS, and Remote Desktop where ML-DSA is not yet universally supported.",
                    "Pure ML-DSA hierarchy tests ML-DSA-44 code signing, certutil -verify -urlfetch, and Authenticode signature inspection on Windows 11.",
                    "Keeps Desktop Experience and minimal operational overhead so you can focus purely on cryptography and chain behavior."
                ],
                "Intentionally keeps operational controls light (no OCSP, no Role Separation, no Tier 0 hardening, no RSA legacy hierarchy, no automated DB backups). Graduate to Standard or Hardened Enterprise PKI for full production operations.")),

        new(Enterprise, "Standard Enterprise PKI", "Standard Enterprise PKI",
            "A 2-tier lab preset with RSA, ML-DSA, and ECDSA hierarchies, OCSP, CRL sync, gMSA backups, role separation, a security baseline, auditing, and witnessed ceremonies.",
            [
                new("How an offline root signs enterprise issuing CAs across RSA, ECDSA, and ML-DSA hierarchies.", ["lab-root-ca", "lab-enterprise-ca", "lab-enterprise-ca-2", "lab-enterprise-ca-3"]),
                new("How OCSP, resilient Robocopy CRL publishing, and automated gMSA DB backups keep Day-2 PKI reliable.", ["lab-online-responder", "lab-crl-automation", "lab-auto-backup"]),
                new("How 5-group AD CS role separation and Windows Security Baseline GPOs protect daily PKI operations.", ["lab-adcs-roles", "lab-security-baseline"]),
                new("How certificate templates, KDC checks, IIS TLS, and ML-DSA code signing coexist cleanly.", ["lab-certificate-templates", "lab-kdc-check", "lab-server-tls", "lab-pqc-test"])
            ],
            [LabAdvisor.DcCertificates, LabAdvisor.ServerTls, LabAdvisor.PostQuantum],
            SimplicityScore: 2,
            SecurityStrengthScore: 3,
            Duration: "1-4 h",
            ExtraCapabilities:
            [
                LabDesigner.Ocsp,
                LabDesigner.CrlAutomation,
                LabDesigner.AutoBackup,
                LabDesigner.Backup,
                LabDesigner.CaAudit,
                LabDesigner.KeyCeremony,
                LabDesigner.Roles,
                LabDesigner.Baseline
            ],
            Explanation: new LabScenarioExplanation(
                "Models what a real enterprise needs on Day 2 without jumping all the way to Server Core, a dedicated Tier 0 jump server, and strict deny-inbound firewall lockdown. Builds all three parallel two-tier hierarchies (RSA + ML-DSA + ECDSA) alongside OCSP, automated backups, resilient CRL mirroring, 5-role AD CS RBAC separation, Windows Security Baselines, auditing, and witnessed ceremonies.",
                [
                    "RSA-4096 (Primary): Maintains full backward compatibility for Domain Controllers (KDC/ADWS), legacy enterprise apps, and older network appliances.",
                    "ML-DSA 87->65->44 (Parallel + dedicated PQC OCSP02): A separate post-quantum hierarchy for testing ML-DSA certificates and revocation beside the classical chains, ahead of the NIST IR 8547 2030 and 2035 transition dates.",
                    "ECDSA P-384 (Parallel): Serves modern classical IIS TLS, Remote Desktop, and workloads where RSA certificates are no longer preferred or accepted.",
                    "Day-2 enterprise controls built in: OCSP + PQC OCSP, Practical PKI Part 2 CRL schedule + Robocopy sync, nightly gMSA CA DB backups, backup/restore drill, Appendix C 5-group AD CS Role Separation (T0-PKI-CA-Admins, T0-PKI-Cert-Managers, T0-PKI-Enrollment-Agents, T0-PKI-Auditors, T0-PKI-CA-Backup), Windows Security Baseline GPOs, CA auditing, and witnessed root key ceremonies."
                ],
                "Intentionally avoids half-measure Tier 0 setup: leaves full Tier 0 OU + DC logon restriction GPO, Server Core + PKIJMP01 jump server, deny-inbound host firewall/static RPC, witnessed step ratification, SMTP alerting, Site B Disaster Resiliency, and HSM KSP to Hardened Enterprise PKI.")),

        new(Hardened, "Hardened Enterprise PKI", "Hardened Enterprise PKI",
            "Full Tier 0 defense-in-depth across all 3 hierarchies (RSA + ECDSA + ML-DSA): Server Core, PKI Jump Server, role separation, deny-inbound firewall, alerts, and witnessed governance.",
            [
                new("How a witnessed key ceremony, step ratification, and CA auditing govern Tier 0 CA keys.", ["lab-root-ca", "lab-enterprise-ca"]),
                new("How AD CS role separation and a dedicated Tier 0 PKI jump server isolate administration.", ["lab-adcs-roles", "lab-pki-jump"]),
                new("How automated gMSA DB backups, resilient Robocopy CRL sync, and SMTP alerts protect operations.", ["lab-auto-backup", "lab-crl-automation", "lab-pki-alerts", "lab-ca-backup"]),
                new("How Tier 0 hardening, Windows Security Baselines, and deny-inbound firewall/static RPC lock down PKI hosts.", ["lab-tier0-hardening", "lab-security-baseline", "lab-network-ports"])
            ],
            [LabAdvisor.CaOperations, LabAdvisor.DcCertificates, LabAdvisor.ServerTls, LabAdvisor.PostQuantum],
            SimplicityScore: 1,
            SecurityStrengthScore: 5,
            Duration: "2-6 h",
            ExtraCapabilities:
            [
                LabDesigner.PkiAlerts
            ],
            Explanation: new LabScenarioExplanation(
                "The fullest lab preset. It pairs RSA, ECDSA, and ML-DSA hierarchies with a named hardware KSP, Tier 0 isolation, Server Core CAs, a Desktop Experience jump server, role separation, a deny-inbound firewall, static RPC, and alerting. You name the KSP, including for ML-DSA.",
                [
                    "Three hierarchies side by side: RSA-4096 (AD and legacy compatibility), ECDSA P-384 (modern TLS and RDP), and ML-DSA 87->65->44 with a dedicated PQC OCSP02 for post-quantum testing ahead of the NIST IR 8547 transition dates.",
                    "Pure Hardware by default: you install a KSP and type its certutil -csplist name. That name is used for the RSA, ECDSA, and ML-DSA CAs. ML-DSA requires CNG, so the provider has to list ML-DSA.",
                    "Tier 0 administration: Server Core CAs & DCs with inbound RDP/WinRM/RSAT restricted strictly to PKIJMP01, full Appendix C 5-group AD CS Role Separation (T0-PKI-CA-Admins, T0-PKI-Cert-Managers, T0-PKI-Enrollment-Agents, T0-PKI-Auditors, T0-PKI-CA-Backup), Tier 0 DC logon restriction GPO, and MSCT Security Baselines.",
                    "Operational controls: Witnessed Key Ceremonies, per-step Witnessed Ratification, CA Auditing (AuditFilter 127), nightly gMSA CA DB backups, Event-driven Robocopy CRL sync, and private IP-restricted SMTP alerting (SMTP01)."
                ],
                "Leaves Site A/B Disaster Resiliency (ISSCA-B01, PKIWEB-B01, OCSP-B01) as a 1-click opt-in under Customize lab to keep workstation RAM manageable. The preset does not pick a vendor KSP for you."))
    ];

    public static LabScenario? ById(string? id) => All.FirstOrDefault(item => item.Id == id);

    /// <summary>The advisor's recommendation for the scenario's use cases.</summary>
    public static LabRecommendation Recommendation(LabScenario scenario) =>
        LabAdvisor.Recommend(scenario.UseCases) ?? throw new InvalidOperationException("A scenario has use cases.");

    /// <summary>The design a scenario starts from: the advisor's recommendation for its use cases, scenario defaults, and the scenario recorded.</summary>
    public static Dictionary<string, string> Apply(Catalog catalog, IReadOnlyDictionary<string, string> answers, string id)
    {
        var scenario = ById(id) ?? throw new ArgumentException("Unknown scenario " + id + ".", nameof(id));
        var result = LabAdvisor.Apply(catalog, answers, scenario.UseCases);
        if (!string.IsNullOrWhiteSpace(scenario.CryptoOverride))
            result = LabDesigner.ChooseCrypto(catalog, result, scenario.CryptoOverride);
        if (scenario.ExtraCapabilities is { Count: > 0 })
        {
            foreach (var cap in scenario.ExtraCapabilities)
            {
                if (LabDesigner.Unavailable(cap, result) is null && !LabDesigner.IsOn(cap, result))
                    result = LabDesigner.SetCapability(catalog, result, cap, true);
            }
        }
        if (scenario.Id == Hardened)
        {
            result[LabKeyStorage.Question] = LabKeyStorage.Custom;
            result[LabKeyStorage.QuestionApi] = LabKeyStorage.KspApi;
        }
        result[Question] = scenario.Id;
        return result;
    }

    /// <summary>
    /// How far a lab is through its scenario's lessons. A lesson is learned when every planned step that teaches it is
    /// recorded. A lesson whose steps the design no longer plans is not in the design. Empty for a lab with no scenario.
    /// </summary>
    public static IReadOnlyList<LessonProgress> Progress(LabProject project, IReadOnlyList<PlannedModule> plan)
    {
        if (Of(DesignAnswers.Latest(project.Answers)) is not { } scenario)
            return [];
        return scenario.Learn.Select(lesson =>
        {
            var steps = plan.Where(item => lesson.Steps.Contains(item.Module.Id)).ToList();
            var state = steps.Count == 0
                ? LessonState.NotInDesign
                : steps.All(item => item.Availability == ModuleAvailability.Recorded) ? LessonState.Learned : LessonState.Open;
            return new LessonProgress(lesson, state, steps.Select(item => item.Module.Title).ToList());
        }).ToList();
    }

    /// <summary>The scenario lessons a step teaches, for the step's page. Empty when the lab has no scenario.</summary>
    public static IReadOnlyList<LabLesson> TaughtBy(LabProject project, string stepId) =>
        Of(DesignAnswers.Latest(project.Answers)) is { } scenario ? scenario.Learn.Where(lesson => lesson.Steps.Contains(stepId)).ToList() : [];

    /// <summary>The scenario a design started from, while its use cases are still the scenario's; otherwise null.</summary>
    public static LabScenario? Of(IReadOnlyDictionary<string, string> answers)
    {
        if (!answers.TryGetValue(Question, out var id) || ById(id) is not { } scenario)
            return null;
        var chosen = LabAdvisor.Chosen(answers);
        return chosen.Count == scenario.UseCases.Count && scenario.UseCases.All(chosen.Contains) ? scenario : null;
    }

    /// <summary>
    /// The score this design would reach if every planned step were recorded as designed.
    /// It is a projection for the Explore PKI cards, not a certification of a built CA.
    /// </summary>
    public static LabScorecardResult ProjectedScore(JourneyCatalog journeys, IReadOnlyDictionary<string, string> design)
    {
        var now = DateTimeOffset.UtcNow;
        var preview = ProjectStore.Create("Preset Preview", now);
        foreach (var pair in design)
            preview.Answers.Add(new Answer { QuestionId = pair.Key, Value = pair.Value, Provenance = "preset", AnsweredAt = now });
        var planned = JourneyPlanner.Plan(journeys, preview);
        var completed = planned.Select(item => item with { Availability = ModuleAvailability.Recorded }).ToList();
        var inventory = LabInventory.Plan(preview);
        var audit = LabDesigner.Has(LabDesigner.CaAudit, design);
        foreach (var step in completed.Where(item => LabCa.IsCaStep(item.Module.Id)))
        {
            var machine = LabCa.Machine(inventory, step.Module.Id);
            var key = LabCa.KeyAlgorithm(preview, step.Module.Id);
            if (machine is not null && key is not null)
                LabCa.MarkInstalled(preview, step.Module.Id, machine, key, now, audit);
        }

        if (completed.Any(item => item.Module.Id == ObservationStore.ReadinessModule))
        {
            preview.Observations.Add(new Observation
            {
                SchemaVersion = ServerReadinessDocument.Version,
                ModuleId = ObservationStore.ReadinessModule,
                RelativePath = "artifacts/projected-readiness.json",
                ObservedAt = now,
                Sha256 = "projected",
                Status = "ready",
                Synthetic = false,
                Note = "Projected. This file is not a server export."
            });
        }

        if (completed.Any(item => item.Module.Id == ObservationStore.DirectoryCheckModule))
        {
            preview.Observations.Add(new Observation
            {
                SchemaVersion = DirectoryCheckDocument.Version,
                ModuleId = ObservationStore.DirectoryCheckModule,
                RelativePath = "artifacts/projected-directory.json",
                ObservedAt = now,
                Sha256 = "projected",
                Status = "ready",
                Synthetic = false,
                Note = "Projected. This file is not a server export."
            });
        }

        return LabScorecard.Evaluate(preview, completed);
    }
}
