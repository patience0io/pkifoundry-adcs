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
    string? CryptoOverride = null,
    IReadOnlyList<string>? ExtraCapabilities = null,
    LabScenarioExplanation? Explanation = null)
{
    /// <summary>Use-case sets an earlier version of this lab had, so a lab saved then still counts as this lab.</summary>
    public IReadOnlyList<IReadOnlyList<string>> EarlierUseCases { get; init; } = [];
}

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
    public const string RootCeremony = "root-ceremony";
    public const string IntegratedPqc = "integrated-pqc";
    public const string HardenedPqc = "hardened-pqc";
    public const string PostQuantum = "post-quantum";
    public const string Directory = "directory-essentials";
    public const string Enterprise = "enterprise-pki";
    public const string Hardened = "harden-a-ca";

    public static readonly IReadOnlyList<LabScenario> All =
    [
        new(FirstCa, "Standalone ML-DSA root", "Standalone ML-DSA",
            "Issue a certificate by hand and compare its ECDSA public key with its ML-DSA-87 issuer signature on one workgroup server.",
            [
                new("What a root CA is: a key pair and a self-signed certificate that every chain ends at.", ["lab-root-ca"]),
                new("How a certificate request is made, issued by hand on the CA, then retrieved and installed.", ["lab-root-ca"]),
                new("How the ECDSA P-256 subject key differs from the ML-DSA issuer signature in pqc-test.cer.", ["lab-root-ca"])
            ],
            [LabAdvisor.Basics, LabAdvisor.PostQuantum],
            SimplicityScore: 5,
            SecurityStrengthScore: 1,
            Explanation: new LabScenarioExplanation(
                "Run the whole experiment on one isolated Windows Server 2025 machine. The online standalone root signs the test certificate directly.",
                [
                    "Use the software KSP for a first run or select a compatible hardware provider before creating the lab.",
                    "Review and approve the pending request locally with certreq and certutil.",
                    "Look for signature OID 2.16.840.1.101.3.4.3.19 on the default certificate. Its ECDSA key does not test ML-DSA leaf signing."
                ],
                "For template enrollment and a separate issuing CA, choose AD-integrated ML-DSA. This exercise does not establish TLS compatibility or production readiness.")),

        new(RootCeremony, "Root key ceremony", "Root ceremony",
            "Practice the people and the procedure on one offline machine: charter, root key, signing, CRL, key backup and closeout. Run it alone as a dry run, or with your team under seal.",
            [
                new("How a charter fixes who takes part and in which role before anything happens.", [LabSeals.Charter]),
                new("How the root key is made under a transcript, in front of a witness.", [LabCa.Root]),
                new("How a root signs an issuing CA's request, and what to compare before it does.", [LabRootCeremony.SignStep]),
                new("How an offline root revokes a certificate and signs a CRL.", [LabRootCeremony.CrlStep]),
                new("How the key is backed up and restored, and how the ceremony is closed.", ["lab-ca-backup", LabSeals.Closeout])
            ],
            [LabAdvisor.RootCeremony],
            SimplicityScore: 4,
            SecurityStrengthScore: 3,
            Explanation: new LabScenarioExplanation(
                "A ceremony fails on people and procedure more often than on commands. This rehearses only that, on one machine, so you can run it again until it goes well.",
                [
                    "One person can do a dry run first. Every record and printed form then says so.",
                    "A team runs the same steps, with each one witnessed and sealed.",
                    "Foundry measures how long each step takes, for the run sheet of the real ceremony."
                ],
                "There is no issuing CA, no Active Directory and no CRL publication. The root's key is destroyed at the close and must never be trusted in production.")),

        new(IntegratedPqc, "AD-integrated ML-DSA", "AD ML-DSA",
            "Practice code signing with an offline root and enterprise issuer. Add a classical hierarchy separately for sign-in or legacy clients.",
            [
                new("Create the offline ML-DSA root.", ["lab-root-ca"]),
                new("Install the enterprise issuing CA.", ["lab-enterprise-ca"]),
                new("Publish the chain and revocation information.", ["lab-ca-publishing"])
            ],
            [LabAdvisor.PostQuantum, LabAdvisor.CodeSigning],
            Explanation: new("Practice AD enrollment for signing.", ["Offline root", "Enterprise issuer", "One ML-DSA chain"], "Add RSA for legacy workloads.")),

        new(HardenedPqc, "Hardened ML-DSA", "Hardened ML-DSA",
            "Rehearse a witnessed offline root ceremony and enterprise issuance. Both CAs need an ML-DSA capable hardware KSP. Arrange vendor access and recovery before starting.",
            [
                new("Prepare the witnessed ceremony.", ["lab-ceremony-charter"]),
                new("Generate the root key in a local HSM.", ["lab-root-ca"]),
                new("Verify the enterprise issuer and provider.", ["lab-enterprise-ca"])
            ],
            [LabAdvisor.PostQuantum, LabAdvisor.CodeSigning, LabAdvisor.CaOperations],
            Explanation: new("Practice controlled issuance.", ["Local root HSM", "Compatible issuer KSP", "Witnessed ceremony"], "Verify vendor support and recovery separately.")),

        // Retained for existing comparison labs.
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
            Explanation: new LabScenarioExplanation(
                "A focused post-quantum experimentation sandbox: pairs a classical ECDSA P-384 two-tier hierarchy beside Microsoft's Phase 1 Pure ML-DSA pilot (ML-DSA-87 root → ML-DSA-65 issuing → ML-DSA-44 leaf) so you can compare classical and post-quantum chains side by side.",
                [
                    "ECDSA P-384 handles Windows domain sign-in, IIS TLS, and Remote Desktop where ML-DSA is not yet universally supported.",
                    "Pure ML-DSA hierarchy tests ML-DSA-44 code signing, certutil -verify -urlfetch, and Authenticode signature inspection on Windows 11.",
                    "Keeps Desktop Experience and minimal operational overhead so you can focus purely on cryptography and chain behavior."
                ],
                "Intentionally keeps operational controls light (no OCSP, no Role Separation, no Tier 0 hardening, no RSA legacy hierarchy, no automated DB backups). Graduate to Enterprise PKI or Hardened enterprise PKI for full production operations.")),

        new(Directory, "Domain controller enrollment", "AD enrollment",
            "Issue an RSA certificate to a domain controller and inspect it. One domain and one CA hierarchy.",
            [
                new("Build a root and keep it offline after signing.", ["lab-root-ca"]),
                new("Enroll through a domain-integrated issuing CA.", ["lab-enterprise-ca"]),
                new("Check the domain controller certificate.", ["lab-kdc-check"])
            ],
            [LabAdvisor.DcCertificates],
            Explanation: new LabScenarioExplanation(
                "Start with the components needed for directory enrollment. Keep additional services optional.",
                [
                    "An offline root signs the enterprise issuing CA.",
                    "A single RSA hierarchy serves the domain.",
                    "HTTP publication gives clients a revocation path."
                ],
                "Add OCSP, backup exercises or another algorithm in the designer when the experiment needs them.")),

        new(Enterprise, "Enterprise PKI", "Enterprise PKI",
            "A two-tier lab with RSA and ECDSA hierarchies, OCSP, CRL sync, gMSA backups, role separation, a security baseline, auditing, and witnessed ceremonies.",
            [
                new("How an offline root signs enterprise issuing CAs across RSA and ECDSA hierarchies.", ["lab-root-ca", "lab-enterprise-ca", "lab-enterprise-ca-2"]),
                new("How OCSP, resilient Robocopy CRL publishing, and automated gMSA DB backups keep Day-2 PKI reliable.", ["lab-online-responder", "lab-crl-automation", "lab-auto-backup"]),
                new("How 5-group AD CS role separation and Windows Security Baseline GPOs protect daily PKI operations.", ["lab-adcs-roles", "lab-security-baseline"]),
                new("How certificate templates, KDC checks and IIS TLS work together.", ["lab-certificate-templates", "lab-kdc-check", "lab-server-tls"])
            ],
            [LabAdvisor.DcCertificates, LabAdvisor.ServerTls],
            SimplicityScore: 2,
            SecurityStrengthScore: 3,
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
                "Practice certificate lifecycle operations across two enterprise hierarchies.",
                [
                    "Keep an RSA path for directory and legacy workloads.",
                    "Test ECDSA with the intended TLS clients.",
                    "Practice revocation, auditing, role separation and recovery."
                ],
                "Add a parallel ML-DSA hierarchy in Cryptography when needed. Use Hardened for dedicated Tier 0 administration."))
            {
                EarlierUseCases = [[LabAdvisor.DcCertificates, LabAdvisor.ServerTls, LabAdvisor.PostQuantum]]
            },

        new(Hardened, "Hardened enterprise PKI", "Hardened enterprise PKI",
            "Full Tier 0 defense-in-depth across RSA and ECDSA hierarchies with every CA key in a named hardware provider: Server Core, PKI Jump Server, role separation, deny-inbound firewall, alerts, and witnessed governance.",
            [
                new("How a witnessed key ceremony, step ratification, and CA auditing govern Tier 0 CA keys.", ["lab-root-ca", "lab-enterprise-ca"]),
                new("How AD CS role separation and a dedicated Tier 0 PKI jump server isolate administration.", ["lab-adcs-roles", "lab-pki-jump"]),
                new("How automated gMSA DB backups, resilient Robocopy CRL sync, and SMTP alerts protect operations.", ["lab-auto-backup", "lab-crl-automation", "lab-pki-alerts", "lab-ca-backup"]),
                new("How Tier 0 hardening, Windows Security Baselines, and deny-inbound firewall/static RPC lock down PKI hosts.", ["lab-tier0-hardening", "lab-security-baseline", "lab-network-ports"])
            ],
            [LabAdvisor.CaOperations, LabAdvisor.DcCertificates, LabAdvisor.ServerTls],
            SimplicityScore: 1,
            SecurityStrengthScore: 5,
            ExtraCapabilities:
            [
                LabDesigner.PkiAlerts
            ],
            Explanation: new LabScenarioExplanation(
                "The fullest lab preset. It pairs RSA and ECDSA hierarchies with Microsoft Platform Crypto Provider (vTPM) by default, Tier 0 isolation, Server Core CAs, a Desktop Experience jump server, role separation, a deny-inbound firewall, static RPC, and alerting. Check hardware compatibility before deployment. Simulators do not satisfy Hardened custody requirements.",
                [
                    "Two hierarchies side by side: RSA-4096 (AD and legacy compatibility) and ECDSA P-384 (modern TLS and RDP). ML-DSA is left out because few hardware KSPs hold ML-DSA keys through CNG yet; choose AD-integrated ML-DSA to try it.",
                    "Plan vTPM on Hyper-V or encrypted VMware VMs. Check each CA key size, review host custody and document recovery. Choose a recoverable HSM where restoration is required.",
                    "Tier 0 administration: Server Core CAs & DCs with inbound RDP/WinRM/RSAT restricted strictly to PKIJMP01, full Appendix C 5-group AD CS Role Separation (T0-PKI-CA-Admins, T0-PKI-Cert-Managers, T0-PKI-Enrollment-Agents, T0-PKI-Auditors, T0-PKI-CA-Backup), Tier 0 DC logon restriction GPO, and MSCT Security Baselines.",
                    "Operational controls: Witnessed Key Ceremonies, per-step Witnessed Ratification, CA Auditing (AuditFilter 127), nightly gMSA CA DB backups, Event-driven Robocopy CRL sync, and private IP-restricted SMTP alerting (SMTP01)."
                ],
                "Leaves Site A/B Disaster Resiliency (ISSCA-B01, PKIWEB-B01, OCSP-B01) as a 1-click opt-in under Customize lab to keep workstation RAM manageable, and leaves out ML-DSA. Swap Microsoft Platform Crypto Provider for a vendor HSM KSP in Foundation → Configure the lab if desired."))
            {
                // Before 0.28.0 this lab also had an ML-DSA hierarchy.
                EarlierUseCases = [[LabAdvisor.CaOperations, LabAdvisor.DcCertificates, LabAdvisor.ServerTls, LabAdvisor.PostQuantum]]
            }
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
        if (scenario.Id == Directory)
            result = LabDesigner.ApplyAnswer(catalog, result, DesignAnswers.QuestionTestMachines, "none");
        if (scenario.Id == Hardened)
        {
            result[LabKeyStorage.Question] = LabKeyStorage.Custom;
            result[LabKeyStorage.QuestionApi] = LabKeyStorage.KspApi;
            result[LabKeyStorage.QuestionName] = LabKeyStorage.TpmName;
        }
        result[Question] = scenario.Id;
        result[LabSetup.Intent] = id is Hardened or HardenedPqc ? LabSetup.Rehearsal : LabSetup.Experiment;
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
        bool Same(IReadOnlyList<string> set) => chosen.Count == set.Count && set.All(chosen.Contains);
        return Same(scenario.UseCases) || scenario.EarlierUseCases.Any(Same) ? scenario : null;
    }
}
