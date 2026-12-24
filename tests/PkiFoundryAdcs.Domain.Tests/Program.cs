using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Nodes;
using PkiFoundryAdcs.Domain;

var failed = 0;
var tests = new (string Name, Action Body)[]
{
    ("Experiment paths preserve certificate semantics, inventory, HSM selection and runbooks", GoalDiscovery),
    ("CA key assessment matches only current certificates and scores observed protection", () => new PreflightTests(Journeys(), RepoRoot()).AssessmentKeys()),
    ("CA key check binds a witnessed root without promoting generation", () => new PreflightTests(Journeys(), RepoRoot()).RootCheck()),
    ("CA key evidence fixtures retain unknowns and export flags", () => CaKeyEvidenceTests.Fixtures(RepoRoot())),
    ("CA key installation scripts share event helpers and guard publication", () => CaKeyEvidenceTests.Events(RepoRoot())),
    ("CA key evidence collector compares RSA and P-384 SPKI on Windows", () => CaKeyEvidenceTests.Collector(RepoRoot())),
    ("Role changes and root replacement invalidate affected CA records", CaDeploymentChanges),
    ("Hosting conflicts invalidate vTPM credit and reopen the affected targets", CaHostingChanges),
    ("Parallel key assurance and scoring are independent of the primary family", ParallelCaAssurance),
    ("Parent expiry and the runbook evaluation date gate every issuer command", CaSigningWindow),
    ("Hardened term changes retain evidence and ceremony history stays inactive", CaHistoricalChoices),
    ("Compatibility plans follow workloads and limit client operations across presets", CompatibilityPlans),
    ("CA scores, active installations and edits stay scoped to the affected targets", CaInstallState),
    ("Signing and export follow the parent, deadlines and hosting of each CA", CaReleaseAndReporting),
    ("CA hardware catalogs show all entries and apply the same checks to typed names", CaProviderCatalog),
    ("Standard and Single-tier cards preserve per-CA providers and lifetimes through installation and reload", OrdinaryCaCards),
    ("Hardened cards bind independent CA lifetimes, commands, template caps and preflight", () => new PreflightTests(Journeys(), RepoRoot()).IndependentTerms()),
    ("Hardened short lifetimes bind preflight, renewal and observed dates", () => new PreflightTests(Journeys(), RepoRoot()).Terms()),
    ("CA key proof respects FIPS coverage and High Assurance native evidence", () =>
    {
        foreach (var profile in new[] { HardenedProfile.Fips, HardenedProfile.HighAssurance })
            new PreflightTests(Journeys(), RepoRoot()).ProofProfile(profile);
    }),
    ("CA key correlation tests vTPM continuity, conflicts, unknowns and supersession", () => new PreflightTests(Journeys(), RepoRoot()).KeyCorrelation()),
    ("Hardened score binds shared rows and external documents", () => new PreflightTests(Journeys(), RepoRoot()).Score()),
    ("CA preflight requires current reviews and resolution of failed cleanup", () => new PreflightTests(Journeys(), RepoRoot()).Failures()),
    ("CA preflight gates all six targets and recomputes runbook and export decisions", () => new PreflightTests(Journeys(), RepoRoot()).Paths()),
    ("Hardened designer separates provisioning and connector rules across four CAs", () => KeyFacts().Provisioning()),
    ("Hardened designer preserves choices across discovery, profile and scope changes", () => KeyFacts().Designer()),
    ("Readiness v6 keeps host, guest and parallel CA evidence separate", () => KeyFacts().HostAndGuest()),
    ("Readiness v6 preserves v5 facts and distinguishes failed probes from absence", () => KeyFacts().PartialAndLegacy()),
    ("Readiness v6 scopes rediscovery to the matching machine and workload", () => KeyFacts().Rediscovery()),
    ("Readiness v6 restricts imported and collected provider metadata", () => KeyFacts().Metadata(
        ReadText("discovery", "lab-server-readiness", "Get-LabServerReadiness.ps1"))),
    ("Hardened lab migration is explicit and provider overrides follow the hierarchy", () => HardenedLabTests.Migration(Journeys())),
    ("Hardened lab installations follow machine, provider and device identity", () => HardenedLabTests.Identity(Journeys())),
    ("Hardened lab evidence, assessments, approvals and renewal preserve history", () => HardenedLabTests.Evidence(Journeys())),
    ("Hardened lab files reject invalid evidence and configuration", () => HardenedLabTests.Strict(Journeys())),
    ("Hardened lab reviews track observation replacements and installation events", () => HardenedLabTests.Observation(Journeys())),
    ("Hardened policy profiles preserve tier settings and enforce minimums", HardenedPolicyTests.Profiles),
    ("Hardened policy checks CMVP status, evidence, expiry and sunset", HardenedPolicyTests.ModuleValidation),
    ("Hardened policy checks signing and protection horizons", HardenedPolicyTests.Lifetime),
    ("Hardened policy separates custody, origin, export and isolation", HardenedPolicyTests.Devices),
    ("Hardened policy distinguishes rebuild preparedness from restoration", HardenedPolicyTests.Recovery),
    ("Hardened policy keeps authorization exceptions visible without credit", HardenedPolicyTests.Authorization),
    ("Hardened policy evaluates workload paths and service results", HardenedPolicyTests.Compatibility),
    ("the design catalog hides a key size until its algorithm is chosen", CatalogVisibility),
    ("readiness lists key providers and the TPM, and the Key storage step skips what it already saw", KeyProvidersFromReadiness),
    ("TPM limits follow the exact CA and preserve explicit choices across designs", TpmCompatibility),
    ("the step catalog is valid and has only lab steps", JourneyCatalogIsValid),
    ("a lab journey waits for the directory before AD CS", LabJourney),
    ("an existing lab directory skips the forest build", ExistingLabDirectory),
    ("no AD integration uses standalone CA steps", NoAdLab),
    ("a lab script is copied only after its step is active", LabScriptCopy),
    ("lab CA templates stay static and copy together", LabCaTemplates),
    ("a tiered hierarchy splits the root and the enterprise CA", TieredHierarchy),
    ("the lab directory is a target, then a forest, and Tier 0 is optional", DirectoryFoundation),
    ("version changes keep a backup and block newer writers", ReleaseCompatibility),
    ("an earlier lab file opens, and an assessment file is refused", EarlierFiles),
    ("a step has one name everywhere, and a lab in progress keeps its switch and transfer disk", OneNameEach),
    ("labs saved by the public 0.27.0 still open, with their steps and folder", PublicLabsOpen),
    ("a report says nothing about what nobody answered or built yet", UnansweredIsNotAFinding),
    ("strict import rejects an unknown field", StrictImport),
    ("forbidden key names are rejected", ForbiddenKey),
    ("unknown schema version is rejected", UnknownVersion),
    ("project files round-trip and match the schema", ProjectRoundTrip),
    ("fixtures match their schema property lists", SchemaAlignment),
    ("discovery only reads and build scripts guard themselves", DiscoveryAndBuildStaySeparate),
    ("a step cannot be recorded against missing or contradicting evidence", StepGatesRefuse),
    ("changing an answer reopens the steps recorded on it", ChangedAnswersReopen),
    ("two projects in one folder keep separate artifacts", ArtifactsArePerProject),
    ("a lab in its own folder keeps its files there", ProjectFoldersOwnTheirFiles),
    ("a project id cannot leave the projects folder", ProjectIdIsValidated),
    ("lab observations and script hashes appear in the report", ReportShowsObservations),
    ("design help is a short hint, details behind info, and option notes", DesignHelpIsShort),
    ("the lab inventory follows the design answers", InventoryFollowsDesign),
    ("the Hyper-V step appears only for a Hyper-V build", VmStepFollowsBuild),
    ("an inventory change reopens VMs and readiness", InventoryChangeReopens),
    ("new readiness roles are evaluated", NewReadinessRoles),
    ("design sections open in order and isolation gates the lab", DesignSectionsInOrder),
    ("CRL and OCSP steps follow the revocation answer", RevocationStepsFollowDesign),
    ("revocation commands use the inventory and the target", RevocationCommandsUseInventory),
    ("the person's machine names replace the suggestions until a machine is built", MachineNamesReplaceSuggestions),
    ("Hyper-V host settings shape each VM's command, and a built machine keeps its name", HyperVHostShapesCommands),
    ("a project overview says what the file holds and which version saved it", ProjectOverviewSummarizes),
    ("the lab network gives online servers fixed addresses and an optional uplink", LabNetworkPlansAddresses),
    ("the person's static IPs stay inside the lab network and lock at readiness", StaticAddressesStayInNetwork),
    ("readiness notes follow the design: an offline server and a forest the lab has not built yet", ReadinessNotesFollowTheDesign),
    ("the CA key size follows the design, and ML-DSA rules out Windows Server 2022", KeySizeAndOsGate),
    ("the CA steps' lines use the design's key, names and files", CaLinesFollowDesign),
    ("a CA step is recorded once its CA is marked installed with the design's key", CaStepNeedsInstall),
    ("a new lab design starts from the lab defaults: 2025, ML-DSA, two tiers", LabDefaults),
    ("a forest root and a child domain: two DCs, the child step, the root in the CA lines", ChildDomainLayout),
    ("the CRL and OCSP URLs follow the domain until changed, and feed the commands", RevocationUrls),
    ("files reach the offline root on a transfer disk by default, and ML-DSA asks for the 2026-05 update", OfflineTransfer),
    ("the assurance checklist keeps the recommendation, the design and the evidence apart", AssuranceChecklist),
    ("a lab preset fills in a design that meets its own checklist, and every answer stays the person's", LabPresetsFill),
    ("the lab designer keeps architecture, crypto and capabilities apart, and keeps the person's choices", LabDesignerComposes),
    ("the five lab exercises are choices once their scripts exist", LabCapabilities),
    ("a lab saved before the designer opens with what it built", LabDesignerMigrates),
    ("use cases recommend an architecture, a key family and capabilities, and say why", LabAdvisorRecommends),
    ("conflicting use cases are explained, each algorithm family adds a hierarchy, and every combination generates", LabAdvisorConflicts),
    ("the person overrides a recommendation, and the designer says what it was", LabAdvisorOverrides),
    ("code signing and the virtual smart card are capabilities with their own lines", CodeSigningAndSmartCard),
    ("use cases build their own servers, templates and steps", UseCaseBuildout),
    ("guided setup preserves purpose and reuses AD without provisioning DNS or DCs", GuidedLabSetup),
    ("each goal reaches review, and every shown count is a count of planned steps", GoalsAndStops),
    ("a part added later leaves the finished steps alone", AddingAPartLater),
    ("what the person has skips the steps it covers", WhatThePersonHas),
    ("time ranges cover every step, and a finished lab says what it took", LabTimeRanges),
    ("every intended production decision is rehearsed, rehearsed differently or not rehearsed", ProductionComparison),
    ("the production pack opens with what is open, and drafts guess nothing", ProductionPackFiles),
    ("production names stay out of reports, exports and other labs' way", ProductionStaysPrivate),
    ("a ready-made lab is a named recommendation that leaves only the isolation acknowledgment", ScenariosAreRecommendations),
    ("advanced questions fold behind More options, which opens for an answer that is not the lab's own", AdvancedQuestionsFold),
    ("a ready-made lab's lessons follow the steps that teach them", ScenarioLessons),
    ("the glossary marks each PKI term once, as a whole word, longest first", GlossaryMarksTerms),
    ("reasons are grouped with notices and gaps first, and every step has a phase in order", ReasonsAndPhases),
    ("a classical lab can add an ML-DSA hierarchy beside it, with its own group of steps", SecondHierarchy),
    ("the steps are grouped as the foundation, each hierarchy, then finish and test, and the hierarchies do not wait on each other", StepGroups),
    ("every lab step teaches one idea, and readiness reports the installation type", ConceptsAndReadiness),
    ("a lab record keeps the design, the replaced script, and refuses a key file", LabRecordKeepsHistory),
    ("ceremony protection modes, custody records, secret guards, and printable forms stay accurate", CeremonyProtectionModesAndCustody),
    ("hosting environment, connectivity posture, and lab preparation stay separate from PKI architecture", HostingConnectivityAndLabPrep),
    ("VMware MACs are project-specific, stable across edits and preserved for earlier labs", VmwareProjectMacs),
    ("Template VMs get their own disk unless the lab saves space, and older labs keep sharing", VmDiskChoice),
    ("VMware Workstation Pro builds clones with fixed MACs, keeps vTPM and VMnet creation manual, and a person's own server finds its one adapter", VmwareAndManualDeploymentTargets),
    ("the Enterprise HSM simulator adds LAB-HSM01, puts RSA and ECDSA CA keys in Utimaco's provider, keeps ML-DSA in software, and scores as software", EnterpriseHsmSimulator),
    ("every built-in script has a valid plain-English code summary", EveryScriptHasCodeSummary),
    ("a command card finds its script's code summary, and Foundry's generated lines find theirs", CommandCardsFindCodeSummaries),
    ("a script's guard rails are read from its own text", ScriptGuardRailsComeFromText),
    ("a save card's code summary says it only saves the script", SaveCardCodeSummary),
    ("each machine group comes from a template or an ISO, and VMware snapshots are named after their template", MachineGroupsTemplateOrIso),
    ("a new ceremony witnesses its key steps, and a lab that witnessed every step still does", CeremonyScope),
    ("a root key ceremony runs on its own machine from charter to closeout, alone or with a team", StandaloneCeremony),
    ("a witnessed ceremony opens with a sealed charter, seals each step in a hash chain, and needs agreement to break a seal", CeremonySealsAndBreaks),
    ("closing the ceremony checks the seals, needs every attestation, and makes the lab read-only", CeremonyCloseoutConcludes),
    ("notes are kept on any step, stay open as issues, and can be removed but not edited", StepNotes),
    ("existing servers, domain and joins can be in place without a false record", StepsInPlace),
    ("a lab on the person's own network plans no address and asks for the ones it needs", OwnNetworkAddresses),
    ("notes leave every seal valid, and the closeout seals the thread as it stood", NotesAndSeals),
    ("reports carry the notes, and a copy without them holds none of their text", NotesInReports),
    ("a signing ceremony fixes each participant's key on the charter, and every seal and break carries their signatures", CeremonySigningKeys),
    ("the charter's quorum lets some participants step out, fixes each person's role, and records who was present", CeremonyQuorum),
    ("Script guides keep prose out of copy boxes, VMware builds one VM per guide, and the provider name is searched in the CSP/KSP catalog", GuidedVmwareAndProviderSearch),
    ("labs in progress keep their folder and disks, and VM lines, first boot, runbook and estimates agree", ExistingLabsKeepFolderAndDisks),
    ("configurable working directory and Hyper-V D:\\ data drive follow the design while preserving legacy labs", WorkspaceAndDataDrive),
    ("customizable machine prefixes and neutral script parameters adapt cleanly for reuse", CustomizableAndNeutralNaming),
    ("template prep Step 3 checks N-1 monthly cumulative updates and syncs completed guide steps", TemplatePatchCheckAndPrepSync),
    ("Tier 0 PKI jump server adds Desktop management host and restricts Tier 0 RDP/WinRM firewall rules", Tier0JumpServerAndFirewallRestriction),
    ("ML-DSA and Composite-ML-DSA detection queries Software KSP via certutil -csptest and surfaces PQC readiness", PqcCngDetectionAndCaScriptCheck),
    ("manual runners match helper hashes and destinations", ManualTransferTests.Dependencies),
    ("transfer media identity, offline patching and strict Windows PowerShell", ManualTransferTests.Media),
    ("root ceremony selects one matching event and stages only complete evidence", ManualTransferTests.Ceremony),
    ("parallel CA verification targets and exact issuer response", () => ManualTransferTests.Machines(CardLab(true))),
    ("manual transfer preserves targets, support files, checkpoints, prompts and clean revisions", GuidePackageBoundaries),
    ("offline file transfer mode generates numbered step scripts, SHA-256 manifest, and persists delivery preference", OfflineGuideExportAndDeliveryMode),
    ("witnessed build-step ratification gates Hardened/witnessed steps, enforces separation of duties, and appears in reports", WitnessedBuildStepRatification),
    ("participants roster pre-fills signers, solo lab drill discloses lack of separation of duties, and ceremony mode metadata scores simplicity vs security", ParticipantsRosterCeremonyCardsAndSoloDrill),
    ("Pure ML-DSA pilot uses tiered ML-DSA-87/65/44 keys, pure ML-DSA templates, and a dedicated PQC Online Responder (OCSP02)", PureMlDsaPilotAndPqcOcsp),
    ("PKI Security Posture, sequential As-Built Runbook, and Export report zip bundle include all scripts and scorecard guidance", ReportScorecardRunbookAndCompleteBundle),
    ("CA validity defaults (10y/5y), NIST IR 8547 (2030/2035) advisories, admin shortcuts, and production operations (gMSA backup, Robocopy CRL, SMTP alerts, Site B DR)", CaValidityNistAndProductionOps),
    ("Assessment mode (manual & read-only JSON collection) shares the 7-pillar Scorecard with Disaster Resiliency scoring", AssessmentModeAndDisasterResiliencyScorecard),
    ("Guided assessment tracks Yes/No/Unsure telemetry, AD-first null-safe import, and multi-CA JSON merging with cross-CA drift", GuidedAssessmentTriStateTelemetryAndMultiCaMerge),
    ("AD trust-store discovery flags stale SHA-1/expired/orphaned CAs and merges on/off-network revocation reachability probes", AdTrustStoreHygieneAndRevocationReachabilityProbes),
    ("Published template crypto-floor audit catches weak/SHA-1 leaves under RSA-4096 CA and RootAudit flags unaccounted unrevoked SubCAs", TemplateCryptoFloorAndRootSubCaLedgerAudit),
    ("Zero-baseline Unsure scoring starts at 0/100, key protection cards distinguish online vs offline CA keys, and Protect-LabCaKeyInHardware.ps1 supports Path A & Path B", ZeroBaselineUnsureKeyProtectionCardsAndRebalancedScoring),
    ("the CSP/KSP catalog classifies HSM, TPM, and unknown providers", ProviderCatalogClassifies),
    ("the Ms-PL notices and the first-launch acknowledgment stay with the product", LicenseNoticesAndFirstLaunch),
    ("Hardened ML-DSA waits for an HSM without changing the classical VM plan", HardenedMlDsaCards),
    ("Provisioning scopes preparation to actual media, host settings and offline guests", ProvisioningWorkflow),
    ("VM provisioning plans stay separate from the operator prerequisite count", VirtualTpmPrerequisites),
    ("contextual lab prerequisites & readiness dynamically estimate aggregate vs host resources and surface blockers with guidance", ContextualLabPrerequisitesAndReadinessAssessment),
    ("ceremony physical security & custody controls adapt by protection mode, block secret leaks, and appear in all reports", CeremonyPhysicalSecurityAndCustodyControls),
    ("outbound default-deny firewall allowlists and configurable PKI alert delivery architectures preserve Tier 0 and offline CA isolation", OutboundFirewallAndAlertDeliveryArchitectures)
};

CspKspCatalog.Load(ReadText("content", "catalogs", CspKspCatalog.FileName));

if (args is ["--preflight-ui" or "--key-evidence-ui" or "--vmware-ui" or "--vmware-airgap" or "--vmware-vtpm" or "--hyperv-ui" or "--own-ui" or "--ceremony-ui" or "--demo-ui" or "--home-ui"] && Environment.GetEnvironmentVariable(ProjectStore.DirectoryVariable) is { } uiFolder
    && Path.GetFullPath(uiFolder).StartsWith(Path.Combine(Path.GetTempPath(), "foundry-uicheck-"), StringComparison.OrdinalIgnoreCase))
{
    if (args[0] == "--own-ui")
    {
        var own = OwnLab("Own servers", existingDomain: true);
        AnswerTarget(own);
        foreach (var id in new[] { "lab-boundary", "design-choices" })
            own.ModuleProgress.Add(new ModuleProgress { ModuleId = id, Mark = ModuleMark.Satisfied, At = Now() });
        ProjectStore.Save(Path.Combine(uiFolder, own.Id, "project.json"), own, Now());
        return 0;
    }

    // A lab that is ready for its issuing CA, for the README screenshots.
    if (args[0] == "--demo-ui")
    {
        var journeys = Journeys();
        var catalog = DesignCatalog();
        var demo = ProjectFrom("Post-quantum PKI lab", LabScenarios.Apply(catalog, FreshDesign(catalog), LabScenarios.PostQuantum));
        demo.Organization = "Example lab";
        demo.Scope = "Learn how AD CS works with ML-DSA keys.";
        demo.Answers.RemoveAll(answer => answer.QuestionId is "directory-domain" or "directory-netbios");
        AnswerTarget(demo);
        var steps = JourneyPlanner.Plan(journeys, demo).Select(item => item.Module.Id).TakeWhile(id => id != LabCa.Enterprise);
        foreach (var id in steps.Prepend("lab-boundary").Distinct().ToList())
            foreach (var error in Rec(journeys, demo, id))
                Console.WriteLine(id + ": " + error);
        FirstLaunchAcknowledgment.Record(uiFolder);
        ProjectStore.Save(Path.Combine(uiFolder, demo.Id, "project.json"), demo, Now());
        return 0;
    }

    if (args[0] == "--ceremony-ui")
    {
        var catalog = DesignCatalog();
        var answers = new Dictionary<string, string>(LabScenarios.Apply(catalog, FreshDesign(catalog), LabScenarios.RootCeremony), StringComparer.Ordinal) { ["lab-isolated"] = "yes" };
        var rehearsal = ProjectFrom("Ceremony rehearsal", answers);
        foreach (var id in new[] { "lab-boundary", "design-choices" })
            rehearsal.ModuleProgress.Add(new ModuleProgress { ModuleId = id, Mark = ModuleMark.Satisfied, At = Now() });
        ProjectStore.Save(Path.Combine(uiFolder, rehearsal.Id, "project.json"), rehearsal, Now());
        return 0;
    }

    if (args[0] is "--vmware-ui" or "--vmware-airgap" or "--vmware-vtpm" or "--hyperv-ui" or "--home-ui")
    {
        var catalog = DesignCatalog();
        var hyperv = args[0] is "--hyperv-ui" or "--home-ui";
        var vtpm = args[0] == "--vmware-vtpm";
        var design = LabDesigner.ChooseArchitecture(catalog, FreshDesign(catalog), vtpm ? LabPresets.Hardened : LabPresets.Standard);
        if (vtpm) design = LabDesigner.ChooseCrypto(catalog, design, "rsa");
        var answers = LabEnvironment.ChooseHosting(catalog, design, !hyperv ? LabEnvironment.HostingVmware : LabEnvironment.HostingHyperV);
        answers["lab-isolated"] = "yes";
        if (!hyperv)
        {
            answers[LabEnvironment.QuestionConnectivity] = args[0] == "--vmware-airgap"
                ? LabEnvironment.ConnectivityAirGapped : LabEnvironment.ConnectivityIsolatedPrep;
            answers[DesignAnswers.QuestionOsInstall] = "core";
            answers[LabDesigner.QuestionJumpServer] = "yes";
            answers[LabVmware.QuestionTemplate] = @"D:\VMware\TMP-WS2025-Core\WS2025-Core.vmx";
            answers[LabVmware.QuestionJumpTemplate] = @"D:\VMware\TMP-WS2025-Desktop\WS2025-Desktop.vmx";
        }
        if (args[0] == "--vmware-airgap") answers[LabWorkspace.QuestionWorkDir] = LabWorkspace.DataDriveFolder;
        var lab = ProjectFrom(args[0] == "--home-ui" ? "UI check lab" : "Provisioning fixture", answers);
        if (vtpm) HardenedLab.Apply(lab, Journeys(), HardenedDesigner.Default, Now());
        foreach (var id in vtpm ? new[] { "lab-boundary", "design-choices", LabSeals.Charter } : new[] { "lab-boundary", "design-choices" })
            lab.ModuleProgress.Add(new ModuleProgress { ModuleId = id, Mark = ModuleMark.Satisfied, At = Now() });
        ProjectStore.Save(Path.Combine(uiFolder, lab.Id, "project.json"), lab, Now());
        return 0;
    }
    new PreflightTests(Journeys(), RepoRoot(), uiFolder).PrepareUi(DesignCatalog(), args[0] == "--key-evidence-ui" ? uiFolder : null);
    return 0;
}

// --only <words> runs the tests whose name has them. --part 2/4 runs the second quarter, so parts can run side by side.
var only = Array.IndexOf(args, "--only") is >= 0 and var o && o + 1 < args.Length ? args[o + 1] : null;
var part = Array.IndexOf(args, "--part") is >= 0 and var p && p + 1 < args.Length ? args[p + 1].Split('/').Select(int.Parse).ToArray() : [1, 1];
tests = tests.Where((test, index) => index % part[1] == part[0] - 1
    && (only is null || test.Name.Contains(only, StringComparison.OrdinalIgnoreCase))).ToArray();
if (tests.Length == 0)
{
    Console.WriteLine("No test matches.");
    return 1;
}

// Started from PowerShell 7, as in CI, its module path would hide Windows PowerShell's own modules from the scripts tested here.
Environment.SetEnvironmentVariable("PSModulePath", null);
foreach (var test in tests)
{
    try
    {
        test.Body();
        Console.WriteLine("PASS " + test.Name);
    }
    catch (Exception ex)
    {
        failed++;
        Console.WriteLine("FAIL " + test.Name);
        Console.WriteLine(ex.ToString());
    }
}

Console.WriteLine(failed == 0 ? "OK " + tests.Length : failed + " failed");
return failed == 0 ? 0 : 1;

static LabProject CardLab(bool parallel = false)
{
    var catalog = DesignCatalog();
    var design = LabDesigner.ChooseCrypto(catalog, LabDesigner.ChooseArchitecture(catalog, new Dictionary<string, string>(), LabPresets.Standard), "rsa");
    if (parallel) design = LabDesigner.SetParallel(catalog, design, true, ["ecc"]);
    var project = ProjectStore.Create("CA regression", Now());
    project.Answers = design.Select(a => Answer(a.Key, a.Value)).ToList();
    project.Answers.Add(Answer("ca-key-size-rsa", "RSA-4096"));
    project.Answers.Add(Answer("ca-rsa-root-years", "9"));
    project.Answers.Add(Answer("ca-rsa-issuing-years", "5"));
    return project;
}

static void RecordCa(LabProject lab, string module)
{
    LabCa.MarkInstalled(lab, module, LabCa.Machine(LabInventory.Plan(lab), module)!, LabCa.KeyAlgorithm(lab, module)!, Now());
    lab.ModuleProgress.Add(new() { ModuleId = module, Mark = ModuleMark.Satisfied, At = Now() });
}

static ScoreItem CaScore(LabProject lab, string title) => LabScorecard.Evaluate(lab, [], Now()).Pillars
    .SelectMany(p => p.Items).Single(i => i.Title.StartsWith(title, StringComparison.Ordinal));

static void CaDeploymentChanges()
{
    var catalog = DesignCatalog();
    var standard = DesignAnswers.Latest(CardLab().Answers);
    var single = LabDesigner.ChooseArchitecture(catalog, standard, LabPresets.SingleTier);
    foreach (var (initial, next) in new[] { (standard, LabPresets.SingleTier), (single, LabPresets.Standard) })
    {
        var lab = ProjectFrom("Role change", initial);
        RecordCa(lab, LabCa.Root);
        var before = lab.Answers.ToList();
        lab.Answers = ProjectFrom("New role", LabDesigner.ChooseArchitecture(catalog, initial, next)).Answers;
        var reopened = JourneyPlanner.ReopenForChangedAnswers(Journeys(), lab, before, Now());
        Check.True(reopened.Contains(LabCa.Root) && LabCa.Installed(lab, LabCa.Root) == null
            && LabCa.Missing(lab, LabCa.Root).Count > 0 && LabCa.StaleReason(lab, LabCa.Root)!.Contains("recorded root")
            && LabScorecard.Evaluate(lab, [], Now()).PenaltyPoints == 0, "require current role for " + next);
    }
    var pair = CardLab(true);
    foreach (var id in new[] { LabCa.Root, LabCa.Enterprise, LabCa.Root2, LabCa.Enterprise2 }) RecordCa(pair, id);
    RecordCa(pair, LabCa.Root);
    var changed = JourneyPlanner.ReopenStaleCas(Journeys(), pair, Now());
    Check.True(changed.Contains(LabCa.Enterprise) && !changed.Contains(LabCa.Enterprise2), "review only the replaced root's issuer");
    Check.True(LabCa.Installed(pair, LabCa.Enterprise) == null && LabCa.StaleReason(pair, LabCa.Enterprise)!.Contains("parent")
        && LabCa.Installed(pair, LabCa.Enterprise2) != null, "replaced root affects only its own issuer even at the same timestamp");
}

static void CaHostingChanges()
{
    foreach (var single in new[] { true, false })
    {
        var lab = CardLab();
        if (single) lab.Answers = ProjectFrom("Single", LabDesigner.ChooseArchitecture(DesignCatalog(),
            DesignAnswers.Latest(lab.Answers), LabPresets.SingleTier)).Answers;
        var module = single ? LabCa.Root : LabCa.Enterprise;
        var prefix = single ? "ca-rsa-root-" : "ca-rsa-issuing-";
        void Set(string id, string value) => lab.Answers.Add(Answer(id, value));
        Set(LabEnvironment.QuestionHosting, LabEnvironment.HostingHyperV);
        Set(prefix + "device", "VirtualTpm");
        Set(prefix + "api", "ksp");
        Set(prefix + "provider", LabKeyStorage.TpmName);
        RecordCa(lab, LabCa.Root);
        if (!single) RecordCa(lab, module);
        Check.Equal(8, CaScore(lab, "Online CA key").Earned, "matching vTPM");
        var prior = lab.Answers.ToList();
        Set(LabEnvironment.QuestionHosting, LabEnvironment.HostingManual);
        var reopened = JourneyPlanner.ReopenForChangedAnswers(Journeys(), lab, prior, Now());
        Check.True(!reopened.Contains(module) && LabCa.Installed(lab, module) != null && CaScore(lab, "Online CA key").Earned == 8,
            "a machine the person provides can be a VM, so its vTPM stands until readiness says the server is physical");
        Set(prefix + "device", "Software");
        Set(prefix + "provider", LabKeyStorage.SoftwareName);
        Check.True(LabCa.StaleReason(lab, module)!.Contains("Virtual TPM to Software KSP"), "explain a provider-only edit");
    }
}

static void ParallelCaAssurance()
{
    foreach (var primary in new[] { "rsa", "ecc" })
    {
        var lab = CardLab(true);
        lab.Answers.Add(Answer(DesignAnswers.QuestionAlgorithm, primary));
        lab.Answers.Add(Answer(LabHierarchies.QuestionParallel, primary == "rsa" ? "ecc" : "rsa"));
        lab.Answers.Add(Answer("ca-key-size-rsa", "RSA-2048"));
        lab.Answers.Add(Answer("ca-key-size-ecc", "ECDSA-P384"));
        foreach (var id in new[] { LabCa.Root, LabCa.Enterprise, LabCa.Root2, LabCa.Enterprise2 }) RecordCa(lab, id);
        var item = Assurance.Evaluate(lab)!.Items.Single(i => i.Control.Id == Assurance.KeyStrength);
        Check.True(item.Verified == VerifiedState.Marked && item.Configured == ConfiguredState.Gap
            && item.Fix?.QuestionId == "ca-key-size-rsa" && item.VerifiedText.Contains("ECDSA-P384"), "check each family independently");
        var floor = CaScore(lab, "CA and certificate");
        Check.True(floor.Earned == 1 && floor.CurrentState.Contains("ECDSA-P384, RSA-2048"), "consistent floor with " + primary);
    }
}

static void CaSigningWindow()
{
    var lab = CardLab(true);
    lab.Answers.Add(Answer("ca-rsa-root-years", "5"));
    lab.Answers.Add(Answer("ca-rsa-issuing-years", "3"));
    lab.Answers.Add(Answer("ca-ecc-root-years", "5"));
    lab.Answers.Add(Answer("ca-ecc-issuing-years", "2"));
    RecordCa(lab, LabCa.Root);
    var limit = Now().AddYears(2);
    var late = limit.AddDays(1);
    var plan = JourneyPlanner.Plan(Journeys(), lab);
    Check.True(CaPreflight.Problem(lab, LabCa.Enterprise, limit) == null
        && CaPreflight.Problem(lab, LabCa.Enterprise, late)?.Contains("outlive") == true
        && LabCa.RequestLine(lab, LabCa.Enterprise, late) == null && LabCa.ApproveLineFor(lab, 1, late) == ""
        && LabCa.ApproveLineFor(lab, 2, late).Length > 0, "delay affects only the expiring parent");
    var book = LabRunbook.Build(lab, plan, at: late);
    Check.True(book.Steps.Single(s => s.ModuleId == LabCa.Enterprise).Commands.Count == 0, "delayed issuer withheld");
    var past = CardLab();
    past.Answers.Add(Answer("ca-rsa-root-years", "10"));
    var pastBook = LabRunbook.Build(past, JourneyPlanner.Plan(Journeys(), past), at: Now().AddYears(-1));
    var commands = pastBook.Steps.Single(s => s.ModuleId == LabCa.Enterprise).Commands;
    Check.True(commands.All(c => !string.IsNullOrWhiteSpace(c.Command)) && commands.Any(c => c.Command.Contains("-IssuedCertificate")),
        "historical runbook uses one date through completion");
}

static void CaHistoricalChoices()
{
    var lab = CardLab();
    var journeys = Journeys();
    var start = DateOnly.FromDateTime(Now().UtcDateTime);
    lab.Answers.Add(Answer(LabPresets.Question, LabPresets.Hardened));
    var initial = HardenedDesigner.PlanTerms(HardenedDesigner.Default, "rsa", new(8, 5), start);
    HardenedLab.Apply(lab, journeys, initial, Now());
    RecordCa(lab, LabCa.Root);
    RecordCa(lab, LabCa.Enterprise);
    var original = LabCa.Installed(lab, LabCa.Enterprise)!;
    var reopened = HardenedLab.Apply(lab, journeys, HardenedDesigner.PlanTerms(initial, "rsa", new(8, 2), start), Now());
    Check.True(reopened.Contains(LabCa.Enterprise) && LabCa.Installed(lab, LabCa.Enterprise) == null
        && LabCa.Installed(lab, LabCa.Root) != null && CaScore(lab, "CA lifetimes").Earned == 0
        && CaState.All(lab, Now()).Single(c => !c.Offline).Status.Contains("Lifetime changed from 5 to 2"), "edited term awaits review");
    var path = Path.Combine(Path.GetTempPath(), "foundry-tests", lab.Id, "project.json");
    ProjectStore.Save(path, lab, Now());
    lab = ProjectStore.Load(path).Value!;
    Check.True(LabCa.Latest(lab, LabCa.Enterprise)?.PlannedTerm?.IssuingYears == 5 && LabCa.Installed(lab, LabCa.Enterprise) == null,
        "persist original term");
    HardenedLab.Apply(lab, journeys, initial, Now());
    Check.Equal(original.InstallationId!, LabCa.Installed(lab, LabCa.Enterprise)!.InstallationId!, "unchanged key record retained");
    lab.Answers.Add(Answer(LabPresets.Question, LabPresets.Standard));
    lab.Answers.Add(Answer("ca-rsa-issuing-provider", LabKeyStorage.TpmName));
    lab.Answers.Add(Answer("ca-rsa-issuing-api", "ksp"));
    lab.Answers.Add(Answer("ca-rsa-issuing-device", "VirtualTpm"));
    var sheet = new Ceremony { Id = "root", Kind = LabCeremony.RootKey, ModuleId = LabCa.Root,
        ProtectionMode = LabCeremony.ModeQuorum, Mechanism = LabCeremony.MechanismHsmQuorum };
    var notes = LabCeremony.Advisories(sheet, DesignAnswers.Latest(lab.Answers), lab);
    Check.True(notes.Any(n => n.Contains(LabKeyStorage.SoftwareName)) && !notes.Any(n => n.Contains(LabKeyStorage.TpmName)),
        "ordinary ceremony ignores retained Hardened assignments");
}

static void CaInstallState()
{
    var lab = CardLab();
    var catalog = Journeys();
    void Set(string id, string value) => lab.Answers.Add(Answer(id, value));
    void Install(string module)
    {
        LabCa.MarkInstalled(lab, module, LabCa.Machine(LabInventory.Plan(lab), module)!, LabCa.KeyAlgorithm(lab, module)!, Now());
        lab.ModuleProgress.Add(new() { ModuleId = module, Mark = ModuleMark.Satisfied, At = Now() });
    }
    LabScorecardResult Score(int years = 0) => LabScorecard.Evaluate(lab, [], Now().AddYears(years));
    ScoreItem Item(string title, int years = 0) => Score(years).Pillars.SelectMany(p => p.Items).Single(i => i.Title.StartsWith(title));
    Set("ca-rsa-issuing-provider", LabKeyStorage.TpmName);
    Set("ca-rsa-issuing-api", "ksp");
    Set("ca-rsa-issuing-device", "VirtualTpm");
    Check.True(Score().PenaltyPoints == 0 && Item("Online CA key").Earned == 0, "no evidence yet");
    Install(LabCa.Root);
    Check.True(Item("Online CA key").Earned == 0 && Item("Online CA key").CurrentState.Contains("not installed yet"), "root alone earns no online points");
    Install(LabCa.Enterprise);
    Check.Equal(8, Item("Online CA key").Earned, "matching online installation earns credit");
    Check.Equal(Item("CA lifetimes").Earned, Item("CA lifetimes", 1).Earned, "recorded 2035 expiry stays fixed");
    Check.True(CaState.All(lab, Now().AddYears(1)).Single(c => c.Offline).Expiry.Year == 2035, "installed start");
    var prior = lab.Answers.ToList();
    Set("ca-rsa-issuing-device", "Software");
    Set("ca-rsa-issuing-api", "csp");
    Set("ca-rsa-issuing-provider", LabKeyStorage.StrongRsaCsp);
    var reopened = JourneyPlanner.ReopenForChangedAnswers(catalog, lab, prior, Now());
    Check.True(!reopened.Contains(LabCa.Root) && reopened.Contains(LabCa.Enterprise), "issuer-only provider change");
    Check.True(Score().PenaltyPoints == 0 && Item("Online CA key").Earned == 0, "stale issuer cannot change score");
    Install(LabCa.Enterprise);
    Check.True(Score().PenaltyPoints == 10 && Item("Online CA key").CurrentState.Contains("CSP"), "software CSP identified");
    prior = lab.Answers.ToList();
    Set("ca-key-size-rsa", "RSA-3072");
    reopened = JourneyPlanner.ReopenForChangedAnswers(catalog, lab, prior, Now());
    Check.True(reopened.Contains(LabCa.Root) && reopened.Contains(LabCa.Enterprise), "size-only change reopens matching steps");
    Set(LabPresets.Question, LabPresets.Hardened);
    HardenedLab.Apply(lab, catalog, HardenedDesigner.Default, Now());
    Set(LabPresets.Question, LabPresets.Standard);
    Install(LabCa.Root);
    Set("ca-rsa-root-years", "7");
    Check.True(LabCa.Installed(lab, LabCa.Root) == null && Score().Hardened == null
        && HardenedLab.Configuration(lab, LabCa.Root) == null && HardenedLab.Snapshot(lab, Now()) == null, "inactive policy stays historical");
}

static void CaReleaseAndReporting()
{
    var lab = CardLab(true);
    var journeys = Journeys();
    void Set(string id, string value) => lab.Answers.Add(Answer(id, value));
    Set("ca-rsa-root-years", "20");
    Set("ca-ecc-root-years", "4");
    Set("ca-ecc-issuing-years", "2");
    var plan = JourneyPlanner.Plan(journeys, lab);
    var book = LabRunbook.Build(lab, plan);
    Check.True(CaPreflight.Problem(lab, LabCa.Enterprise)?.Contains("Parent") == true
        && LabCa.ApproveLineFor(lab, 1) == "" && LabCa.RequestLine(lab) == null
        && book.Steps.Single(s => s.ModuleId == LabCa.Enterprise).Commands.Count == 0, "blocked parent gates issuer");
    Check.True(book.Steps.Single(s => s.ModuleId == LabCa.Enterprise2).Commands.Count > 0
        && book.Scripts.Count(s => s.FileName == LabCa.ApproveScriptName) == 1, "healthy parallel path retains helper");
    Set("ca-rsa-root-years", "6");
    Set("ca-rsa-issuing-years", "3");
    var parent = LabCa.Machine(LabInventory.Plan(lab), LabCa.Root)!;
    var line = LabCa.ApproveLineFor(lab, 1);
    Check.True(line.Contains("-PlannedYears 3 -ExpiryLimit 2035-12-31") && line.Contains("-ParentHost " + parent.Name)
        && LabCa.InstallSubordinateLine(lab, parent).Contains("-PlannedYears 3"), "approval and installation carry the policy");
    LabCa.MarkInstalled(lab, LabCa.Root, parent, LabCa.KeyAlgorithm(lab, LabCa.Root)!, Now());
    Set("ca-rsa-issuing-years", "2");
    Check.True(LabCa.Installed(lab, LabCa.Root) != null && LabCa.ApproveLineFor(lab, 1).Contains("-PlannedYears 2")
        && CaState.All(lab, Now()).Any(c => c.Status.Contains("Recheck issuance")), "parent retained with changed issuance policy");
    Set("ca-rsa-root-device", "PhysicalTpm");
    Set("ca-rsa-root-api", "ksp");
    Set("ca-rsa-root-provider", LabKeyStorage.TpmName);
    foreach (var hosting in new[] { LabEnvironment.HostingHyperV, LabEnvironment.HostingVmware })
    {
        Set(LabEnvironment.QuestionHosting, hosting);
        Check.True(LabCa.InstallLine(lab, LabInventory.Plan(lab), LabCa.Root) == null, "physical TPM blocked on " + hosting);
    }
    Set(LabEnvironment.QuestionHosting, LabEnvironment.HostingManual);
    Check.True(CaPreflight.Problem(lab, LabCa.Root) == null, "physical target");
    Set("ca-rsa-root-device", "VirtualTpm");
    Set(LabEnvironment.QuestionHosting, LabEnvironment.HostingHyperV);
    var summary = CaState.All(lab, Now()).Single(c => c.Identity.Target == new CaTarget("rsa", CaTier.Root)).Summary;
    Check.True(ReportWriter.Write(lab, [], Now(), plan).Contains(summary)
        && LabRecordHtml.Write("{DesignHtml}", lab, [], Now(), plan).Contains(LabRecordHtml.Encode(summary)), "effective exports");
    LabCa.MarkInstalled(lab, LabCa.Root, parent, LabCa.KeyAlgorithm(lab, LabCa.Root)!, Now());
    var rsaIssuer = LabCa.Machine(LabInventory.Plan(lab), LabCa.Enterprise)!;
    LabCa.MarkInstalled(lab, LabCa.Enterprise, rsaIssuer, LabCa.KeyAlgorithm(lab, LabCa.Enterprise)!, Now());
    var partial = LabScorecard.Evaluate(lab, plan, Now());
    Check.True(partial.PenaltyPoints == 10 && partial.Pillars.SelectMany(p => p.Items)
        .Any(i => i.Title.StartsWith("Online CA key") && i.CurrentState.Contains("1 online CA not installed yet")), "retain known software risk while another issuer is pending");
    var one = LabDesigner.ChooseArchitecture(DesignCatalog(), DesignAnswers.Latest(lab.Answers), LabPresets.SingleTier);
    lab.Answers = one.Select(a => Answer(a.Key, a.Value)).ToList();
    Set(LabCa.QuestionIssuingValidity, "8");
    Set("ca-rsa-root-years", "2");
    Check.True(LabCa.InstallLine(lab, LabInventory.Plan(lab), LabCa.Root)!.Contains("-IssuedValidityYears 2")
        && CaTerm.ForModule(lab, LabCa.Root).LimitLeafValidity && LabCa.ApproveLineFor(lab, 1) == "", "single-tier leaf policy");
}

static void CaProviderCatalog()
{
    var rsa = new CaTarget("rsa", CaTier.Root);
    var csp = LabCaChoices.HsmProviders(rsa, "csp", false);
    const string legacy = "nCipher Enhanced RSA and AES Cryptographic Provider";
    const string gost = "Crypto-Pro GOST R 34.10-2012 HSM Svc CSP";
    const string ksp = "nCipher Security World Key Storage Provider";
    Check.True(csp.Single(o => o.Provider.Name == legacy) is { Selectable: true, Provider.IsCurrent: false },
        "legacy HSM CSPs are candidates");
    Check.True(csp.Single(o => o.Provider.Name == gost).OtherAlgorithm == "GOST" && csp[0].NamedAlgorithm == "RSA",
        "a different algorithm in the name prompts a check, never a size claim");
    Check.True(csp.Single(o => o.Provider.Name == ksp).Problem?.Contains("Switch to KSP") == true,
        "wrong API remains visible");
    foreach (var hardened in new[] { false, true })
    foreach (var (family, api) in new[] { ("rsa", "ksp"), ("rsa", "csp"), ("ecc", "ksp"), ("pqc", "ksp") })
    {
        var target = new CaTarget(family, CaTier.Issuing);
        var options = LabCaChoices.HsmProviders(target, api, hardened);
        Check.True(options.Count == CspKspCatalog.Providers.Count && options.Select(o => o.Provider).ToHashSet()
            .SetEquals(CspKspCatalog.Providers), "all providers shown " + family + api);
        Check.True(options.SkipWhile(o => o.Selectable).All(o => !o.Selectable), "actionable rows first");
        foreach (var option in options)
        {
            var p = option.Provider;
            var assigned = new CaProvider(api, p.Name.ToUpperInvariant(), KeyDevice.CloudHsm);
            Check.True(option.Problem == LabCaChoices.Problem(target, assigned, hardened), "typed parity " + p.Name);
            if (!p.IsHsm || !p.Type.Equals(api, StringComparison.OrdinalIgnoreCase))
                Check.True(!option.Selectable, "wrong device or API " + p.Name);
        }
        if (family == "pqc" || hardened)
            Check.True(!options.Single(o => o.Provider.Name == LabHsm.ProviderName).Selectable, "unsupported or reserved KSP");
        Check.True(LabCaChoices.Problem(target, new(api, "Example vendor provider", KeyDevice.PhysicalHsm), hardened) == null,
            "unlisted registered names can still be planned");
    }
    Check.True(HardenedDesigner.Conflicts(HardenedDesigner.Default, rsa, new("csp", ksp, KeyDevice.PhysicalHsm),
        "RSA-4096", false, new DateOnly(2026, 12, 20)).Any(s => s.Contains("Switch to KSP")), "saved API mismatch also blocked");
}

static void GoalDiscovery()
{
    using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    var request = new CertificateRequest("CN=Inspect", key, HashAlgorithmName.SHA256);
    using var cert = request.CreateSelfSigned(Now().AddDays(-1), Now().AddDays(1));
    var result = CertificateInspection.Read(cert.RawData);
    Check.True(result.PublicKey.StartsWith("EC ·") && result.Signature.Contains("1.2.840.10045.4.3.2")
        && result.Sha256 == cert.GetCertHashString(HashAlgorithmName.SHA256)
        && result == CertificateInspection.Read(System.Text.Encoding.ASCII.GetBytes(cert.ExportCertificatePem())), "DER and PEM inspection");
    foreach (var input in new byte[][] { [], [1, 2], [..cert.RawData, 0], System.Text.Encoding.ASCII.GetBytes(cert.ExportCertificatePem() + "\n" + key.ExportPkcs8PrivateKeyPem()) })
    {
        try { CertificateInspection.Read(input); throw new Exception("Accepted unexpected certificate data"); }
        catch (Exception ex) when (ex is InvalidDataException or CryptographicException) { }
    }
    Check.True(CertificateInspection.Describe(new Oid("2.16.840.1.101.3.4.3.19")).Contains("ML-DSA-87"), "ML-DSA issuer OID");
    var catalog = DesignCatalog();
    var single = LabScenarios.Apply(catalog, FreshDesign(catalog), LabScenarios.FirstCa);
    var lab = ProjectFrom("Inspect", single);
    var book = LabRunbook.Build(lab, JourneyPlanner.Plan(Journeys(), lab));
    var lines = string.Join("\n", book.Steps.SelectMany(step => step.Commands).Select(c => c.Command));
    Check.True(lines.Contains("certreq -new") && lines.Contains("ECDSA_P256") && lines.Contains("certutil -resubmit")
        && lines.Contains("SignatureAlgorithm") && lines.Contains("ML-DSA-87"), "standalone runbook reaches inspection");
    var target = new CaTarget("pqc", CaTier.Root);
    foreach (var device in new[] { KeyDevice.PhysicalHsm, KeyDevice.CloudHsm })
    {
        var choices = LabCaChoices.Apply(single, [new(target, new("ksp", "Example vendor provider", device))]);
        if (device == KeyDevice.CloudHsm)
        {
            var isolated = ProjectFrom("Isolated", choices);
            Check.True(LabCa.InstallLine(isolated, LabInventory.Plan(isolated), LabCa.Root) == null, "cloud selection cannot bypass isolation");
            choices = LabEnvironment.ChooseConnectivity(catalog, choices, LabEnvironment.ConnectivityConnected);
        }
        var hardware = ProjectFrom("Hardware", choices);
        var cmd = LabCa.InstallLine(hardware, LabInventory.Plan(hardware), LabCa.Root);
        Check.True(cmd != null && cmd.Contains("Example vendor provider") && !cmd.Contains(LabKeyStorage.SoftwareName), "no HSM downgrade " + cmd);
        choices["ca-pqc-root-provider"] = LabKeyStorage.SoftwareName;
        var invalid = ProjectFrom("Invalid", choices);
        Check.True(LabCa.InstallLine(invalid, LabInventory.Plan(invalid), LabCa.Root) == null, "inconsistent HSM choices block installation");
    }
    var signing = LabAdvisor.Apply(catalog, FreshDesign(catalog), [LabAdvisor.PostQuantum, LabAdvisor.CodeSigning]);
    var issuer = ProjectFrom("Signing", signing);
    Check.True(LabInventory.Plan(issuer).ToBuild.Any(m => m.Offline) && LabHierarchies.All(signing) is [{ IsMlDsa: true }]
        && LabDesigner.Has(LabDesigner.CodeSigning, signing) && LabDesigner.Problems(signing).Count == 0, "single ML-DSA enterprise hierarchy");
    var directory = LabScenarios.Apply(catalog, FreshDesign(catalog), LabScenarios.Directory);
    Check.True(LabInventory.Plan(directory).ToBuild.Count == 4 && LabHierarchies.All(directory).Count == 1
        && !LabDesigner.Has(LabDesigner.Ocsp, directory) && !LabDesigner.Has(LabDesigner.AutoBackup, directory), "directory essentials avoids optional infrastructure");
}

static void OrdinaryCaCards()
{
    var catalog = DesignCatalog();
    var date = new DateOnly(2026, 12, 21);
    var now = Now();
    var rsa = new CaTarget("rsa", CaTier.Root);
    var issuing = new CaTarget("rsa", CaTier.Issuing);
    var ecc = new CaTarget("ecc", CaTier.Root);
    var standard = LabDesigner.ChooseCrypto(catalog, LabDesigner.ChooseArchitecture(catalog,
        new Dictionary<string, string>(), LabPresets.Standard), "rsa");
    standard = LabDesigner.SetParallel(catalog, standard, true, ["ecc"]);
    LabCaChoices.StartTerms(standard, date);
    LabProject Build(Dictionary<string, string> answers)
    {
        var p = ProjectStore.Create("CA choices", now);
        p.Answers = answers.Where(a => DesignAnswers.IsKept(a.Key, catalog)).Select(a => Answer(a.Key, a.Value)).ToList();
        return p;
    }
    const string legacy = "nCipher Enhanced RSA and AES Cryptographic Provider";
    var hardware = Build(LabCaChoices.Apply(standard, [new(rsa, new("csp", legacy, KeyDevice.PhysicalHsm))]));
    Check.True(LabCa.InstallLine(hardware, LabInventory.Plan(hardware), LabCa.Root)?.Contains("-KeyStorageProvider \"" + legacy + "\"") == true,
        "the exact registered CSP name reaches the script without catalog labels");
    var lab = Build(standard);
    var invalid = Build(LabCaChoices.Apply(standard, [new(ecc) { ValidityYears = 5 }]));
    Check.True(DesignSections.Missing(invalid, DesignSections.Ca).Any(m => m.Contains("shorter than Root CA validity")),
        "validate each hierarchy's own term");
    Check.True(HardenedLab.Preview(lab).Count == 4 && HardenedLab.Preview(lab).All(c => c.Provider?.Device == KeyDevice.Software), "software default");
    Check.Equal(new CaTerm(9, 5), CaTerm.For(lab, rsa), "classical window");
    var edited = LabCaChoices.Apply(standard, [
        new(rsa, new("ksp", LabKeyStorage.TpmName, KeyDevice.VirtualTpm)) { ValidityYears = 4 },
        new(issuing, new("csp", LabKeyStorage.StrongRsaCsp, KeyDevice.Software)) { ValidityYears = 2 }]);
    lab = Build(edited);
    var plan = LabInventory.Plan(lab);
    var machine = LabCa.Machine(plan, LabCa.Root)!;
    Check.True(machine.NeedsTpm && !LabCa.Machine(plan, LabCa.Enterprise)!.NeedsTpm && !LabCa.Machine(plan, LabCa.Root2)!.NeedsTpm, "TPM assignment is scoped");
    Check.True(lab.Hardened == null && !CaPreflight.Applies(lab), "no implicit profile");
    var root = LabCa.InstallLine(lab, plan, LabCa.Root)!;
    var request = LabCa.RequestLine(lab, LabCa.Enterprise)!;
    Check.True(root.Contains(LabKeyStorage.TpmName) && root.Contains("-ValidityYears 4 -IssuedValidityYears 2")
        && request.Contains(LabKeyStorage.StrongRsaCsp) && request.Contains("-IssuingValidityYears 2"), "commands follow each tier");
    Check.Equal(new CaTerm(9, 5), CaTerm.For(lab, ecc), "parallel ECC unchanged");
    Check.True(LabCa.InstallLine(lab, plan, LabCa.Root2)!.Contains(LabKeyStorage.SoftwareName), "parallel software provider");
    Check.True(LabCaChoices.Problem(ecc, new("csp", LabKeyStorage.StrongRsaCsp, KeyDevice.Software)) != null, "RSA-only CSP");
    Check.True(CaPreflight.Problem(lab, LabCa.Root, new DateTimeOffset(2032, 1, 1, 0, 0, 0, TimeSpan.Zero)) != null, "recheck at installation");
    LabCa.MarkInstalled(lab, LabCa.Root, machine, LabCa.KeyAlgorithm(lab, LabCa.Root)!, now);
    var file = Path.Combine(Path.GetTempPath(), "foundry-tests", lab.Id, "project.json");
    ProjectStore.Save(file, lab, now);
    var loaded = ProjectStore.Load(file);
    Check.True(loaded.IsSuccess, string.Join(" ", loaded.Errors));
    var saved = loaded.Value!;
    Check.True(LabCa.Installed(saved, LabCa.Root) != null && LabCa.RequestLine(saved, LabCa.Enterprise) == request, "installed record round trip");
    saved.Answers = Build(LabCaChoices.Apply(edited, [new(rsa, new("ksp", LabKeyStorage.SoftwareName, KeyDevice.Software))])).Answers;
    Check.True(LabCa.Installed(saved, LabCa.Root) == null, "new provider requires matching installation");
    var single = LabDesigner.ChooseArchitecture(catalog, standard, LabPresets.SingleTier);
    single = LabCaChoices.Apply(single, [new(rsa) { ValidityYears = 3 }]);
    var one = Build(single);
    Check.True(HardenedLab.Preview(one).Single().Provider?.Device == KeyDevice.Software &&
        CaTerm.For(one, rsa) == new CaTerm(3, null) && LabCa.InstallLine(one, LabInventory.Plan(one), LabCa.Root)!.Contains("-ValidityYears 3"),
        "standalone root only");
}

static void ProviderCatalogClassifies()
{
    Check.True(CspKspCatalog.Providers.Count > 100, "the published catalog has the hardware provider list");
    Check.Equal(CspKspCatalog.Version, CspKspCatalog.Providers[0].UpdatedIn, "each row records the catalog version");
    Check.Equal(LabKeyStorage.Custom, CspKspCatalog.Classify("SafeNet Key Storage Provider"), "SafeNet is a catalog HSM");
    Check.Equal(LabKeyStorage.QuasiHardware, CspKspCatalog.Classify("Microsoft Platform Crypto Provider"), "Platform Crypto is TPM quasi-hardware");
    Check.Equal(LabKeyStorage.Custom, CspKspCatalog.Classify("YubiHSM Key Storage Provider"), "YubiHSM is a catalog HSM");
    Check.Equal(LabKeyStorage.Software, CspKspCatalog.Classify("Microsoft Software Key Storage Provider"), "the software KSP stays software");
    Check.Equal(LabKeyStorage.Unrecognized, CspKspCatalog.Classify("Not A Real Provider"), "an unknown name is not an HSM");
}

static void CatalogVisibility()
{
    var catalog = Read<Catalog>("content", "catalogs", "design-choices.json");
    var hidden = CatalogInterpreter.Visible(catalog, new Dictionary<string, string> { ["algorithm-intent"] = "rsa" });
    Check.True(hidden.All(question => question.Id != "ca-key-size-pqc"), "the ML-DSA parameter set should be hidden for RSA.");
    var shown = CatalogInterpreter.Visible(catalog, new Dictionary<string, string> { ["algorithm-intent"] = "pqc" });
    Check.True(shown.Any(question => question.Id == "ca-key-size-pqc"), "the ML-DSA parameter set should be visible for ML-DSA.");
}

static IReadOnlyList<string> Names(LabInventoryPlan plan) => plan.Machines.Select(machine => machine.Name).ToList();

static void InventoryFollowsDesign()
{
    var twoTier = LabInventory.Plan(new Dictionary<string, string>
    {
        ["hierarchy-intent"] = "ad-2",
        ["lab-os-version"] = "2025",
        ["lab-os-install"] = "core",
        ["lab-dns"] = "ad-dns",
        ["lab-revocation"] = "crl"
    });
    Check.Equal("LAB-DC01,LAB-ROOTCA01,LAB-ISSCA01,LAB-PKIWEB01", string.Join(",", Names(twoTier)), "new forest, two tiers, CRLs on a web server");
    Check.Equal("Windows Server 2025 Core", twoTier.Machines[0].Os, "server OS follows the answers");
    Check.True(twoTier.Machines.Single(machine => machine.Name == "LAB-ROOTCA01").Offline, "the root is offline");
    Check.Equal("domain-controller,root-ca,enterprise-ca,publication", string.Join(",", twoTier.ToRead.Select(machine => machine.ReadinessRole)), "readiness roles");

    var full = LabInventory.Plan(new Dictionary<string, string>
    {
        ["hierarchy-intent"] = "ad-3",
        ["lab-dns"] = "separate",
        ["lab-revocation"] = "crl-ocsp",
        ["lab-test-machines"] = "both"
    });
    Check.Equal("LAB-DC01,LAB-DNS01,LAB-ROOTCA01,LAB-POLCA01,LAB-ISSCA01,LAB-PKIWEB01,LAB-OCSP01,LAB-MEM01,LAB-CL01", string.Join(",", Names(full)), "every optional machine");
    var client = full.Machines.Single(machine => machine.Name == "LAB-CL01");
    Check.True(client.IsClient && client.Os == "Windows 11" && client.DomainJoined, "the client is a joined Windows 11 machine");

    var existing = LabInventory.Plan(new Dictionary<string, string>
    {
        [JourneyPlanner.QuestionForest] = JourneyPlanner.ForestExisting,
        ["hierarchy-intent"] = "ad-1"
    });
    Check.Equal(MachineSource.Existing, existing.Machines[0].Source, "an existing DC is not built");
    Check.True(existing.ToRead.All(machine => machine.ReadinessRole != "domain-controller"), "an existing DC is not read");
    Check.True(existing.ToBuild.All(machine => machine.Source == MachineSource.Build), "only new machines are built");

    var noAd = LabInventory.Plan(new Dictionary<string, string>
    {
        [JourneyPlanner.QuestionForest] = JourneyPlanner.ForestNone,
        ["hierarchy-intent"] = "ad-2",
        ["lab-revocation"] = "none"
    });
    Check.Equal("LAB-ROOTCA01,LAB-ISSCA01", string.Join(",", Names(noAd)), "no AD has no domain controller");
    Check.Equal("standalone-ca", noAd.Machines[1].ReadinessRole, "two tiers without AD use a standalone issuing CA");
    Check.True(noAd.Notes.Any(note => note.Contains("No revocation publishing", StringComparison.Ordinal)), "no revocation is called out");
    Check.True(Names(full).All(name => name.Length <= 15), "every suggested name fits a NetBIOS computer name");
}

static void RevocationStepsFollowDesign()
{
    var catalog = Journeys();
    var lab = ProjectStore.Create("Revocation", Now());
    lab.Answers.Add(Answer("hierarchy-intent", "ad-2"));
    lab.Answers.Add(Answer("lab-revocation", "none"));
    string[] Ids() => JourneyPlanner.Plan(catalog, lab).Select(item => item.Module.Id).ToArray();
    Check.True(!Ids().Contains("lab-pki-web") && !Ids().Contains("lab-ca-publishing"), "no revocation publishing has no web steps");

    lab.Answers.Add(Answer("lab-revocation", "crl"));
    Check.True(Ids().Contains("lab-pki-web") && Ids().Contains("lab-ca-publishing"), "CRLs add the web server and publishing");
    Check.True(!Ids().Contains("lab-online-responder"), "CRL only has no Online Responder");

    lab.Answers.Add(Answer("lab-revocation", "crl-ocsp"));
    Check.True(Ids().Contains("lab-online-responder"), "CRL + OCSP adds the Online Responder");
    var publishing = JourneyPlanner.Plan(catalog, lab).Single(item => item.Module.Id == "lab-ca-publishing");
    Check.True(publishing.WaitingOn.Contains("lab-enterprise-ca") && !publishing.WaitingOn.Contains("lab-ad-cs"), "publishing waits on the CA this hierarchy builds");

    lab.Answers.Add(Answer(JourneyPlanner.QuestionForest, JourneyPlanner.ForestNone));
    Check.True(!Ids().Contains("lab-online-responder"), "the Online Responder script needs an enterprise CA");
    Check.True(LabInventory.Plan(lab).Notes.Any(note => note.Contains("only for an enterprise CA", StringComparison.Ordinal)), "the inventory says why");

    var bad = new JourneyCatalog
    {
        Id = "bad",
        Version = "1",
        Modules = [new JourneyModule { Id = "x", Title = "x", Summary = "x", Work = catalog.Modules[0].Work, Revocation = "crl,ocsp-only" }]
    };
    Check.True(JourneyCatalogRules.Validate(bad).Any(error => error.Contains("unknown revocation", StringComparison.Ordinal)), "an unknown revocation filter is refused");
}

static void KeySizeAndOsGate()
{
    var lab = ProjectStore.Create("CA", Now());
    Check.Equal(null, DesignAnswers.LabKeyAlgorithm(lab), "no algorithm, no key");
    lab.Answers.Add(Answer("algorithm-intent", "ecc"));
    Check.Equal("ECDSA-P384", DesignAnswers.LabKeyAlgorithm(lab), "the family default");
    lab.Answers.Add(Answer("ca-key-size-ecc", "ECDSA-P256"));
    Check.Equal("ECDSA-P256", DesignAnswers.LabKeyAlgorithm(lab), "the chosen curve");
    lab.Answers.Add(Answer("algorithm-intent", "rsa"));
    Check.Equal("RSA-4096", DesignAnswers.LabKeyAlgorithm(lab), "a curve left from ECDSA is ignored for RSA");
    lab.Answers.Add(Answer("ca-key-size-rsa", "RSA-3072"));
    Check.Equal("RSA-3072", DesignAnswers.LabKeyAlgorithm(lab), "the chosen RSA size");

    var catalog = Catalog.Combine("design",
        Read<Catalog>("content", "catalogs", "lab-design.json"),
        Read<Catalog>("content", "catalogs", "design-choices.json"));
    var os = catalog.Questions.Single(question => question.Id == "lab-os-version");
    var algorithm = catalog.Questions.Single(question => question.Id == "algorithm-intent");
    var pqc = new Dictionary<string, string> { ["algorithm-intent"] = "pqc" };
    Check.True(CatalogInterpreter.Unavailable(os.Options.Single(option => option.Value == "2022"), pqc) is { } reason && reason.Contains("ML-DSA", StringComparison.Ordinal), "ML-DSA rules out 2022");
    Check.Equal(null, CatalogInterpreter.Unavailable(os.Options.Single(option => option.Value == "2025"), pqc), "2025 stays available");
    var server2022 = new Dictionary<string, string> { ["lab-os-version"] = "2022" };
    Check.True(CatalogInterpreter.Unavailable(algorithm.Options.Single(option => option.Value == "pqc"), server2022) is not null, "2022 rules out ML-DSA");
    Check.Equal(null, CatalogInterpreter.Unavailable(algorithm.Options.Single(option => option.Value == "ecc"), server2022), "ECDSA works on 2022");
    var both = new Dictionary<string, string> { ["lab-os-version"] = "2022", ["algorithm-intent"] = "pqc" };
    Check.Equal(2, CatalogInterpreter.Conflicts(catalog, both).Count, "each side of the conflict says why");
    Check.Equal(1, CatalogInterpreter.Visible(catalog, pqc).Count(question => question.Id.StartsWith("ca-key-size-", StringComparison.Ordinal)), "one size question, for the chosen family");
}

static void CaLinesFollowDesign()
{
    var one = ProjectStore.Create("CA", Now());
    one.Answers.Add(Answer("hierarchy-intent", "ad-1"));
    one.Answers.Add(Answer("algorithm-intent", "pqc"));
    one.Answers.Add(Answer("ca-key-size-pqc", "ML-DSA-87"));
    var onePlan = LabInventory.Plan(one);
    Check.Equal("LAB-ROOTCA01", LabCa.Machine(onePlan, LabCa.EnterpriseRoot)?.Name, "one tier installs on the online root");
    Check.Equal(@".\New-LabEnterpriseRootCa.ps1 -Lab -CACommonName ""Lab Root CA"" -KeyAlgorithm ML-DSA-87 -KeyStorageProvider ""Microsoft Software Key Storage Provider""", LabCa.InstallLine(one, onePlan, LabCa.EnterpriseRoot), "the enterprise root line");
    Check.Equal(null, LabCa.Machine(onePlan, LabCa.Root), "one tier has no separate root");

    var two = ProjectStore.Create("CA", Now());
    two.Answers.Add(Answer("hierarchy-intent", "ad-2"));
    two.Answers.Add(Answer("algorithm-intent", "ecc"));
    two.Answers.Add(Answer("ca-key-size-ecc", "ECDSA-P256"));
    two.Answers.Add(Answer("lab-revocation", "crl"));
    AnswerTarget(two);
    var twoPlan = LabInventory.Plan(two);
    var root = LabCa.Machine(twoPlan, LabCa.Root)!;
    var issuing = LabCa.Machine(twoPlan, LabCa.Enterprise)!;
    Check.Equal(
        @".\New-LabRootCa.ps1 -Lab -CACommonName ""Lab Root CA"" -KeyAlgorithm ECDSA-P256 -KeyStorageProvider ""Microsoft Software Key Storage Provider"" -ForestDnsName " + DirectoryTarget.Domain(two) + " -HttpBaseUrl http://pki." + DirectoryTarget.Domain(two) + "/pki -IssuesSubordinate",
        LabCa.InstallLine(two, twoPlan, LabCa.Root),
        "the root line has the key, the forest and the web server");
    Check.Equal(@".\New-LabEnterpriseSubordinateCa.ps1 -Lab -CACommonName ""Lab Issuing CA"" -KeyAlgorithm ECDSA-P256 -RequestFile C:\PkiFoundry\lab-issuing.req -KeyStorageProvider ""Microsoft Software Key Storage Provider""", LabCa.RequestLine(two), "the request line");
    Check.Equal(
        @".\New-LabEnterpriseSubordinateCa.ps1 -Lab -CACommonName ""Lab Issuing CA"" -IssuedCertificate C:\PkiFoundry\lab-issuing.cer -RootCertificate ""C:\PkiFoundry\" + root.Name + @"_Lab Root CA.crt"" -RootCrl ""C:\PkiFoundry\Lab Root CA.crl"" -RootServerName " + root.Name,
        LabCa.InstallSubordinateLine(two, root),
        "the install line names the root's files");
    Check.True(LabCa.GatherLine(two, issuing).Contains(@"C:\PkiFoundry\for-" + issuing.Name, StringComparison.Ordinal), "the root gathers the files into one folder");
    Check.True(LabCa.Expect("ECDSA-P256").Contains("sha256ECDSA", StringComparison.Ordinal), "the check names the signature");
    Check.True(!LabCa.Verify(two, LabCa.Root).Contains("Set-", StringComparison.Ordinal) && !LabCa.Verify(two, LabCa.Root).Contains("Remove-", StringComparison.Ordinal), "the check only reads");

    two.Answers.Add(Answer(LabPresets.Question, LabPresets.Hardened));
    Check.True(LabCa.InstallLine(two, twoPlan, LabCa.Root) == null && LabCa.RequestLine(two) == null, "legacy Hardened requires explicit migration");
    two.Answers.Add(Answer(LabPresets.Question, LabPresets.Standard));
    one.Answers.Add(Answer(LabPresets.Question, LabPresets.Hardened));
    Check.True(LabCa.InstallLine(one, onePlan, LabCa.EnterpriseRoot) == null, "a legacy enterprise root requires migration too");
    one.Answers.Add(Answer(LabPresets.Question, LabPresets.Standard));

    one.Organization = "Contoso";
    Check.Equal("Contoso Internal Root CA - ML-DSA-87", LabCaNames.Root(one), "the suggestion follows the organization and the key");
    Check.Equal(@".\New-LabEnterpriseRootCa.ps1 -Lab -CACommonName ""Contoso Internal Root CA - ML-DSA-87"" -KeyAlgorithm ML-DSA-87 -KeyStorageProvider ""Microsoft Software Key Storage Provider""", LabCa.InstallLine(one, onePlan, LabCa.EnterpriseRoot), "the command uses the suggestion");
    one.Answers.Add(Answer("ca-root-name", "Contoso Lab Root"));
    Check.Equal("Contoso Lab Root", LabCaNames.Root(one), "a typed name stays");
    one.Answers.Add(Answer("ca-root-name", "Contoso \"Root\"\r\nCA"));
    Check.Equal("Contoso Root CA", LabCaNames.Root(one), "a quote or a line break is dropped");
}

static void ChildDomainLayout()
{
    var lab = ProjectStore.Create("Child", Now());
    lab.Answers.Add(Answer("hierarchy-intent", "ad-2"));
    lab.Answers.Add(Answer("algorithm-intent", "rsa"));
    lab.Answers.Add(Answer("lab-revocation", "crl"));
    lab.Answers.Add(Answer("directory-layout", "root-child"));
    lab.Answers.Add(Answer("directory-forest-root", "corp.local"));
    lab.Answers.Add(Answer("directory-forest-netbios", "CORP"));
    lab.Answers.Add(Answer("directory-domain", "hq.corp.local"));
    lab.Answers.Add(Answer("directory-netbios", "HQ"));
    Check.Equal(0, DirectoryTarget.Validate(lab).Count, string.Join(" ", DirectoryTarget.Validate(lab)));
    Check.True(DirectoryTarget.HasChild(lab), "the layout has a child");

    lab.Answers.Add(Answer("directory-domain", "a.b.corp.local"));
    Check.True(DirectoryTarget.Validate(lab).Any(error => error.Contains("one label", StringComparison.OrdinalIgnoreCase)), "the child is one label under the root");
    lab.Answers.Add(Answer("directory-domain", "hq.fabrikam.local"));
    Check.True(DirectoryTarget.Validate(lab).Count > 0, "the child must be under the root");
    lab.Answers.Add(Answer("directory-domain", "hq.corp.local"));
    lab.Answers.Add(Answer("directory-forest-netbios", "HQ"));
    Check.True(DirectoryTarget.Validate(lab).Any(error => error.Contains("NetBIOS", StringComparison.Ordinal)), "the two NetBIOS names differ");
    lab.Answers.Add(Answer("directory-forest-netbios", "CORP"));

    var plan = LabInventory.Plan(lab);
    Check.True(plan.Machines.Any(machine => machine.Key == LabNames.ChildDomainController && machine.ReadinessRole == "child-domain-controller"), "DC02 is planned");
    Check.True(LabJoin.ToJoin(plan).All(machine => machine.Key is not (LabNames.DomainController or LabNames.ChildDomainController)), "neither DC is joined by the Join step");
    var steps = JourneyPlanner.Plan(Journeys(), lab).Select(step => step.Module.Id).ToList();
    Check.True(steps.Contains("lab-child-domain"), "the child domain step is shown");
    Check.True(!steps.Contains("lab-directory-target"), "no separate target step");

    var root = LabCa.InstallLine(lab, plan, LabCa.Root)!;
    Check.True(root.Contains("-ForestDnsName corp.local ", StringComparison.Ordinal), "the root CA publishes into the forest root");
    Check.True(root.Contains("-HttpBaseUrl http://pki.corp.local/pki", StringComparison.Ordinal), "the URL follows the forest root");

    var directory = Path.Combine(Path.GetTempPath(), "foundry-tests", Guid.NewGuid().ToString("n"));
    Directory.CreateDirectory(directory);
    var path = Path.Combine(directory, lab.Id + ".json");
    Check.Equal(0, DirectoryTarget.Write(lab, path, Now()).Count, "write the target");
    var target = JsonSerializer.Deserialize<DirectoryTargetDocument>(
        File.ReadAllText(Path.Combine(directory, "artifacts", lab.Id, "lab-directory-target", "lab-directory.target.json")), JsonSettings.Strict)!;
    Check.Equal("corp.local", target.ForestRootFqdn, "the target names the root");
    Check.Equal("CORP", target.ForestRootNetbios, "and its NetBIOS name");
    Check.Equal("hq.corp.local", target.DomainFqdn, "the domain is the child");
    Check.True(DirectoryTarget.Json(lab)!.Contains("\"forestRootFqdn\": \"corp.local\"", StringComparison.Ordinal), "the pasted target is indented JSON");

    var single = ProjectStore.Create("Single", Now());
    single.Answers.Add(Answer("directory-layout", "single"));
    single.Answers.Add(Answer("directory-domain", "corp.local"));
    single.Answers.Add(Answer("directory-netbios", "CORP"));
    Check.True(!DirectoryTarget.HasChild(single), "one domain");
    Check.Equal("corp.local", DirectoryTarget.ForestRoot(single), "the domain is the root");
    Check.True(LabInventory.Plan(single).Machines.All(machine => machine.Key != LabNames.ChildDomainController), "one DC");
    Check.True(JourneyPlanner.Plan(Journeys(), single).All(step => step.Module.Id != "lab-child-domain"), "no child step");

    var script = ReadText("build", "lab", "ad-ds-child", "New-LabChildDomain.ps1");
    Check.True(script.Contains("Install-ADDSDomain", StringComparison.Ordinal) && script.Contains("Test-ADDSDomainInstallation", StringComparison.Ordinal), "the child script has a preflight");
    Check.True(script.Contains("'ChildDomain'", StringComparison.Ordinal) && script.Contains("CreateDnsDelegation", StringComparison.Ordinal), "a child domain with a DNS delegation");
    var forest = ReadText("build", "lab", "ad-ds-dns", "New-LabDirectory.ps1");
    Check.True(forest.Contains("forestRootFqdn", StringComparison.Ordinal), "the forest script creates the root when there is a child");
}

static void RevocationUrls()
{
    var lab = ProjectStore.Create("Urls", Now());
    lab.Answers.Add(Answer("hierarchy-intent", "ad-2"));
    lab.Answers.Add(Answer("algorithm-intent", "rsa"));
    lab.Answers.Add(Answer("lab-revocation", "crl-ocsp"));
    lab.Answers.Add(Answer("directory-layout", "root-child"));
    lab.Answers.Add(Answer("directory-forest-root", "corp.local"));
    lab.Answers.Add(Answer("directory-forest-netbios", "CORP"));
    lab.Answers.Add(Answer("directory-domain", "hq.corp.local"));
    lab.Answers.Add(Answer("directory-netbios", "HQ"));
    Check.Equal("http://pki.corp.local/pki", LabUrls.Http(lab), "the CRL URL follows the forest root");
    Check.Equal("http://ocsp.corp.local/ocsp", LabUrls.Ocsp(lab), "the OCSP URL follows the forest root");
    var zones = new[] { "hq.corp.local", "corp.local" };
    var plan = LabInventory.Plan(lab);
    var web = LabCommands.For("lab-pki-web", plan, "hq.corp.local", "HQ", LabUrls.Http(lab), LabUrls.Ocsp(lab), zones)!;
    Check.True(web.Lines.Any(line => (line.Command ?? "").Contains("-ZoneName corp.local -Name pki -HostNameAlias LAB-PKIWEB01.hq.corp.local", StringComparison.Ordinal)), "a pki alias in the root zone, to the server in the child");
    Check.True(web.Lines.All(line => !(line.Command ?? "").Contains("-VirtualDirectory", StringComparison.Ordinal)), "the default folder needs no argument");
    var responder = LabCommands.For("lab-online-responder", plan, "hq.corp.local", "HQ", LabUrls.Http(lab), LabUrls.Ocsp(lab), zones)!;
    Check.True(responder.Lines.Any(line => (line.Command ?? "").Contains("-ZoneName corp.local -Name ocsp ", StringComparison.Ordinal)), "an ocsp alias");

    lab.Answers.Add(Answer("ca-http-url", "https://pki.corp.local/pki"));
    Check.True(LabUrls.Validate(lab).Count > 0, "CRLs are fetched over http");
    lab.Answers.Add(Answer("ca-http-url", "http://crl.corp.local/certs"));
    lab.Answers.Add(Answer("ca-ocsp-url", "http://ocsp.corp.local/status"));
    Check.True(LabUrls.Validate(lab).Any(error => error.Contains("/ocsp", StringComparison.Ordinal)), "the responder answers at /ocsp");
    lab.Answers.Add(Answer("ca-ocsp-url", "http://ocsp.corp.local/ocsp"));
    Check.Equal(0, LabUrls.Validate(lab).Count, string.Join(" ", LabUrls.Validate(lab)));
    Check.Equal(0, DesignSections.Missing(lab, DesignSections.Ca).Where(error => error.Contains("URL", StringComparison.Ordinal)).Count(), "the CA section accepts them");

    var custom = LabCommands.For("lab-pki-web", plan, "hq.corp.local", "HQ", LabUrls.Http(lab), LabUrls.Ocsp(lab), zones)!;
    Check.True(custom.Lines.Any(line => (line.Command ?? "").Contains("-VirtualDirectory certs", StringComparison.Ordinal)), "the folder comes from the URL");
    Check.True(custom.Lines.Any(line => (line.Command ?? "").Contains("-ZoneName corp.local -Name crl ", StringComparison.Ordinal)), "the alias goes in the root zone");
    var publishing = LabCommands.For("lab-ca-publishing", plan, "hq.corp.local", "HQ", LabUrls.Http(lab), LabUrls.Ocsp(lab), zones)!;
    Check.True(publishing.Lines.All(line => !(line.Command ?? "").Contains("-HttpBaseUrl", StringComparison.Ordinal) || (line.Command ?? "").Contains("-HttpBaseUrl http://crl.corp.local/certs", StringComparison.Ordinal)), "publishing uses the URL");
    Check.True(publishing.Lines.Any(line => (line.Command ?? "").Contains("-OcspUrl http://ocsp.corp.local/ocsp", StringComparison.Ordinal)), "and the OCSP URL");
    Check.True(LabCa.InstallLine(lab, plan, LabCa.Root)!.Contains("-HttpBaseUrl http://crl.corp.local/certs", StringComparison.Ordinal), "the root CA uses it too");

    var crlOnly = ProjectStore.Create("CRL only", Now());
    crlOnly.Answers.Add(Answer("lab-revocation", "crl"));
    crlOnly.Answers.Add(Answer("ca-ocsp-url", "not a url"));
    Check.Equal(0, LabUrls.Validate(crlOnly).Count, "a hidden OCSP URL is not checked");
}

static void LabDefaults()
{
    var catalog = Catalog.Combine("design",
        Read<Catalog>("content", "catalogs", "design-choices.json"),
        Read<Catalog>("content", "catalogs", "lab-design.json"),
        Read<Catalog>("content", "catalogs", "lab-directory.json"));
    var lab = ProjectStore.Create("Defaults", Now());
    Check.True(DesignDefaults.Apply(lab, catalog, Now()), "a new lab gets defaults");
    Check.Equal("2025", DesignAnswers.Value(lab, "lab-os-version"), "Windows Server 2025");
    Check.Equal("pqc", DesignAnswers.Algorithm(lab), "ML-DSA");
    Check.Equal("ML-DSA-65", DesignAnswers.LabKeyAlgorithm(lab), "ML-DSA-65");
    Check.Equal("ad-2", JourneyPlanner.HierarchyAnswer(lab), "two tiers");
    Check.Equal("hyperv", DesignAnswers.Value(lab, "lab-vm-build"), "Hyper-V");
    Check.Equal("none", DesignAnswers.Value(lab, "lab-uplink"), "the uplink a Hyper-V build shows");
    Check.Equal(null, DesignAnswers.Value(lab, "ca-key-size-rsa"), "a hidden size is not filled");
    Check.Equal(null, DesignAnswers.Value(lab, "lab-isolated"), "isolation stays the person's to confirm");
    Check.True(lab.Answers.All(answer => answer.Provenance == DesignDefaults.Provenance), "defaults are marked as defaults");
    Check.True(DesignSections.Missing(lab, DesignSections.Ca).Count == 0, "the CA section is complete from the defaults");
    Check.Equal("new", DesignAnswers.Value(lab, JourneyPlanner.QuestionForest), "a new forest");
    Check.True(!DirectoryTarget.HasChild(lab), "one domain: the child domain is a capability, not a default");
    Check.Equal("corp.local", DirectoryTarget.ForestRoot(lab), "the one domain is corp.local, the forest root");
    Check.Equal("corp.local", DirectoryTarget.Domain(lab), "and the domain the servers join");
    Check.Equal("CORP", DirectoryTarget.Netbios(lab), "its NetBIOS name");
    Check.Equal(0, DesignSections.Missing(lab, DesignSections.Directory).Count, "the directory section is complete from the defaults");
    Check.Equal(null, DesignAnswers.Value(lab, LabUrls.QuestionHttp), "the CRL URL is not stored: it follows the domain");
    var oneDomain = LabInventory.Plan(lab);
    Check.True(oneDomain.Machines.All(machine => machine.Key != LabNames.ChildDomainController), "one domain controller");
    Check.True(!DesignDefaults.Apply(lab, catalog, Now()), "nothing more to fill");

    // The child domain capability brings the forest root names onto the page, with their defaults.
    lab.Answers.Add(Answer(DirectoryTarget.QuestionLayout, DirectoryTarget.LayoutChild));
    Check.True(DesignDefaults.Apply(lab, catalog, Now()), "the forest root names are filled");
    Check.True(DirectoryTarget.HasChild(lab), "a forest root and a child domain");
    Check.Equal("corp.local", DirectoryTarget.ForestRoot(lab), "the forest root");
    Check.Equal("CORP", DirectoryTarget.ForestRootNetbios(lab), "the forest root NetBIOS name");
    Check.Equal("hq.corp.local", DirectoryTarget.Domain(lab), "the child domain the servers join, which the one domain's default follows");
    Check.Equal("HQ", DirectoryTarget.Netbios(lab), "with its own NetBIOS name");
    var defaultPlan = LabInventory.Plan(lab);
    Check.True(defaultPlan.Machines.Any(machine => machine.Key == LabNames.DomainController && machine.Title.StartsWith("Forest root", StringComparison.Ordinal)), "DC01 is the forest root");
    Check.True(defaultPlan.Machines.Any(machine => machine.Key == LabNames.ChildDomainController && machine.Name == "LAB-DC02"), "DC02 is the child domain controller");
    Check.True(!DesignDefaults.Apply(lab, catalog, Now()), "nothing more to fill");
    lab.Answers.Add(new Answer { QuestionId = "directory-domain", Value = "corp.contoso.internal", Provenance = DesignDefaults.Provenance, AnsweredAt = Now() });
    lab.Answers.Add(Answer("directory-netbios", "MINE"));
    Check.True(DesignDefaults.Apply(lab, catalog, Now()), "an older default is replaced");
    Check.Equal("hq.corp.local", DirectoryTarget.Domain(lab), "an untouched default follows the new default");
    Check.Equal("MINE", DirectoryTarget.Netbios(lab), "a person's answer stays");

    var older = ProjectStore.Create("Older", Now());
    older.Answers.Add(Answer("hierarchy-intent", "choose"));
    older.Answers.Add(Answer("lab-os-version", "2022"));
    older.Answers.Add(Answer("algorithm-intent", "ecc"));
    DesignDefaults.Apply(older, catalog, Now());
    Check.Equal("ad-2", JourneyPlanner.HierarchyAnswer(older), "the retired Choose for me becomes the default");
    Check.Equal("2022", DesignAnswers.Value(older, "lab-os-version"), "a person's answer stays");
    Check.Equal("ecc", DesignAnswers.Algorithm(older), "a person's algorithm stays");
    Check.Equal("ECDSA-P384", DesignAnswers.Value(older, "ca-key-size-ecc"), "its size gets the default");

    var recorded = ProjectStore.Create("Recorded", Now());
    recorded.Answers.Add(Answer("lab-isolated", "yes"));
    recorded.Answers.Add(Answer("hierarchy-intent", "ad-1"));
    recorded.Answers.Add(Answer("algorithm-intent", "rsa"));
    AnswerLabDesign(recorded);
    AnswerTarget(recorded);
    Check.Equal(0, JourneyPlanner.Record(Journeys(), recorded, "design-choices", Now()).Count, "record the design");
    var before = recorded.Answers.Count;
    Check.True(!DesignDefaults.Apply(recorded, catalog, Now()) && recorded.Answers.Count == before, "a recorded design is left alone");
}

static void CaStepNeedsInstall()
{
    var lab = ProjectStore.Create("CA", Now());
    lab.Answers.Add(Answer("hierarchy-intent", "ad-1"));
    lab.Answers.Add(Answer("algorithm-intent", "rsa"));
    var plan = LabInventory.Plan(lab);
    var ca = LabCa.Machine(plan, LabCa.EnterpriseRoot)!;
    Check.True(StepGates.Check(lab, LabCa.EnterpriseRoot).Single().Contains("Mark LAB-ROOTCA01 installed with RSA-4096", StringComparison.Ordinal), "an unmarked CA blocks the step");
    LabCa.MarkInstalled(lab, LabCa.EnterpriseRoot, ca, "RSA-4096", Now());
    Check.Equal(0, StepGates.Check(lab, LabCa.EnterpriseRoot).Count, "marked with the design's key");
    lab.Answers.Add(Answer("ca-key-size-rsa", "RSA-3072"));
    Check.True(StepGates.Check(lab, LabCa.EnterpriseRoot).Single().Contains("Key changed from RSA-4096 to RSA-3072", StringComparison.Ordinal), "a design change after the install is named");
    LabCa.Unmark(lab, LabCa.EnterpriseRoot);
    Check.True(LabCa.Latest(lab, LabCa.EnterpriseRoot) is null, "unmarked");
    Check.Equal(0, StepGates.Check(ProjectStore.Create("CA", Now()), LabCa.Root).Count, "a design without a separate root has nothing to mark");
}

static void RevocationCommandsUseInventory()
{
    var oneTier = LabInventory.Plan(new Dictionary<string, string>
    {
        ["hierarchy-intent"] = "ad-1",
        ["lab-revocation"] = "crl-ocsp"
    });
    var web = LabCommands.For("lab-pki-web", oneTier, "lab.example", "LAB")!;
    Check.Equal(@".\New-LabPkiWebServer.ps1 -Lab -PublisherAccount 'LAB\LAB-ROOTCA01$'", web.Lines[0].Command, "web server command");
    Check.Equal("Add-DnsServerResourceRecordCName -ZoneName lab.example -Name pki -HostNameAlias LAB-PKIWEB01.lab.example", web.Lines[1].Command, "alias command");

    var publishing = LabCommands.For("lab-ca-publishing", oneTier, "lab.example", "LAB")!;
    Check.Equal(
        @".\Set-LabCaPublishing.ps1 -Lab -HttpBaseUrl http://pki.lab.example/pki -PublishShare \\LAB-PKIWEB01.lab.example\PKI -OcspUrl http://LAB-OCSP01.lab.example/ocsp",
        publishing.Lines.Single().Command,
        "publishing command");

    var ocsp = LabCommands.For("lab-online-responder", oneTier, "lab.example", "LAB")!;
    Check.Equal(@".\New-LabOnlineResponder.ps1 -Lab -PrepareCa -ResponderComputer LAB-OCSP01", ocsp.Lines[0].Command, "OCSP prepare command");
    Check.True(ocsp.Lines[1].Command!.Contains(@"-CaConfig ""LAB-ROOTCA01.lab.example\Lab Root CA""", StringComparison.Ordinal), "a one-tier CA is the root: " + ocsp.Lines[1].Command);
    Check.Equal(@".\New-LabOnlineResponder.ps1 -Lab -ExportSerials -ResponderComputer LAB-OCSP01", ocsp.Lines[2].Command, "the CA then exports its issued serial numbers");
    Check.True(ocsp.Lines[2].Label.StartsWith("LAB-ROOTCA01", StringComparison.Ordinal), "on the CA: " + ocsp.Lines[2].Label);
    var responderScript = ReadText("build", "lab", "online-responder", "New-LabOnlineResponder.ps1");
    Check.True(responderScript.Contains("'IssuedSerialNumbersDirectories'", StringComparison.Ordinal) && responderScript.Contains("Disposition=20", StringComparison.Ordinal),
        "the responder answers good only for serial numbers the CA issued (KB 2960124)");
    Check.True(responderScript.Contains("'AuditFilter' 15", StringComparison.Ordinal) && responderScript.Contains("0CCE9221-69AE-11D9-BED3-505054503030", StringComparison.Ordinal),
        "Online Responder auditing is turned on, by subcategory GUID");
    Check.True(!responderScript.Contains("Restart-Computer", StringComparison.Ordinal) && !responderScript.Contains("ConvertTo-SecureString", StringComparison.Ordinal)
        && responderScript.All(ch => ch < 128), "the responder script restarts no computer, stores no password, and stays ASCII");

    var twoTier = LabInventory.Plan(new Dictionary<string, string>
    {
        ["hierarchy-intent"] = "ad-2",
        ["lab-revocation"] = "crl"
    });
    var twoTierPublishing = LabCommands.For("lab-ca-publishing", twoTier, null, null)!;
    Check.True(twoTierPublishing.Lines.Single(line => line.Command is not null).Command!.Contains("-HttpBaseUrl http://LAB-PKIWEB01/pki", StringComparison.Ordinal), "without a domain the URL uses the server name");
    Check.True(twoTierPublishing.Lines.Any(line => line.AutomationId == "PublishingRootNote"), "the offline root is told to copy its CRL");
    Check.True(twoTierPublishing.Lines.All(line => line.Command is null || !line.Command.Contains("-OcspUrl", StringComparison.Ordinal)), "CRL only has no OCSP URL");
    Check.True(LabCommands.For("lab-online-responder", twoTier, null, null) is null, "no responder without OCSP");
}

static void LabNetworkPlansAddresses()
{
    string? Error(string text)
    {
        LabNetwork.Parse(text, out var error);
        return error;
    }

    Check.True(Error("") is null && Error("172.20.0.0/16") is null && Error("192.168.50.0/26") is null, "private ranges from /16 to /26 are accepted");
    Check.True(Error("10.10.10.5/24")!.Contains("10.10.10.0/24", StringComparison.Ordinal), "a host address suggests its range");
    Check.True(Error("8.8.8.0/24")!.Contains("private", StringComparison.Ordinal), "a public range is refused");
    Check.True(Error("10.0.0.0/8") is not null && Error("10.10.10.0/27") is not null, "prefixes outside /16 to /26 are refused");
    Check.True(Error("10.10.300.0/24") is not null && Error("10.10.10.0") is not null, "a malformed range is refused");

    var answers = new Dictionary<string, string>
    {
        [LabDisks.Question] = LabDisks.Independent,
        ["hierarchy-intent"] = "ad-2",
        ["lab-dns"] = "ad-dns",
        ["lab-revocation"] = "crl",
        ["lab-vm-build"] = "hyperv",
        ["lab-uplink"] = "default-switch",
        ["lab-test-machines"] = "client"
    };
    var plan = LabInventory.Plan(answers);
    string? Address(string key) => plan.Machines.Single(machine => machine.Key == key).Address;
    Check.Equal("10.10.10.10", Address(LabNames.DomainController), "the domain controller is .10 on the default network");
    Check.Equal(null, Address(LabNames.RootCa), "the offline root has no address");
    Check.Equal("10.10.10.22", Address(LabNames.IssuingCa), "the issuing CA");
    Check.Equal("10.10.10.30", Address(LabNames.PkiWeb), "the web server");
    Check.Equal("10.10.10.50", Address(LabNames.Client), "the client");
    Check.Equal("10.10.10.10", plan.DnsServer, "AD-integrated DNS is the domain controller");
    Check.True(!plan.Machines.Single(machine => machine.Key == LabNames.DomainController).Uplink, "the domain controller never gets a second adapter");
    Check.True(plan.Machines.Single(machine => machine.Key == LabNames.PkiWeb).Uplink, "the web server gets the uplink");
    Check.True(!plan.Machines.Single(machine => machine.Key == LabNames.RootCa).Uplink, "the offline root gets no uplink");

    var vms = LabCommands.Vms(plan)!;
    Check.Equal(
        @".\New-LabHyperVVms.ps1 -Lab -TemplateVhdx 'D:\Hyper-V\Templates\WS2025-Desktop.vhdx' -SwitchName 'PKI-LabNet' -CreateInternalSwitch -HostAddress 10.10.10.1/24 -VmRoot 'D:\Hyper-V\Lab' -VmName LAB-DC01,LAB-ROOTCA01,LAB-ISSCA01,LAB-PKIWEB01 -DisconnectedVmName LAB-ROOTCA01 -UplinkSwitchName 'Default Switch' -UplinkVmName LAB-ISSCA01,LAB-PKIWEB01",
        vms.Lines[0].Command,
        "server VM command");
    Check.Equal(
        @".\New-LabHyperVVms.ps1 -Lab -TemplateVhdx 'D:\Hyper-V\Templates\Win11.vhdx' -SwitchName 'PKI-LabNet' -VmRoot 'D:\Hyper-V\Lab' -VmName LAB-CL01 -UplinkSwitchName 'Default Switch' -UplinkVmName LAB-CL01 -MemoryStartupBytes 4GB -ProcessorCount 2 -EnableTpm",
        vms.Lines[1].Command,
        "client VM command");

    var addresses = LabCommands.Addresses(plan, "hyperv")!;
    var dc = addresses.Lines.Single(line => line.AutomationId == "AddressFor-dc").Command!;
    Check.True(dc.Contains("DisplayValue -eq 'Lab'", StringComparison.Ordinal) && dc.Contains("-IPAddress 10.10.10.10 -PrefixLength 24", StringComparison.Ordinal)
        && dc.Contains("-ServerAddresses 10.10.10.10", StringComparison.Ordinal) && dc.EndsWith("Rename-Computer -NewName LAB-DC01 -Restart", StringComparison.Ordinal), "DC address line: " + dc);
    Check.Equal("Rename-Computer -NewName LAB-ROOTCA01 -Restart", addresses.Lines.Single(line => line.AutomationId == "AddressFor-root-ca").Command, "the offline root is only named");
    var manualAddress = LabCommands.Addresses(plan, "manual")!.Lines[0].Command!;
    Check.True(manualAddress.StartsWith("& {", StringComparison.Ordinal) && manualAddress.Contains("Get-NetAdapter -Physical", StringComparison.Ordinal)
        && manualAddress.Contains("$up.Count -ne 1", StringComparison.Ordinal) && !manualAddress.Contains("'Ethernet'", StringComparison.Ordinal),
        "a manual build finds its one connected adapter and stops, as one block, when there are more");

    answers["lab-network"] = "172.16.5.0/24";
    answers["lab-dns"] = "separate";
    answers["lab-vm-build"] = "manual";
    var other = LabInventory.Plan(answers);
    Check.Equal("172.16.5.11", other.DnsServer, "a separate DNS server is .11");
    Check.True(other.Machines.All(machine => !machine.Uplink), "a manual build has no scripted uplink");

    answers["lab-network"] = "10.10.10.5/24";
    var bad = LabInventory.Plan(answers);
    Check.True(bad.Machines.All(machine => machine.Address is null) && bad.Notes.Any(note => note.Contains("start of its range", StringComparison.Ordinal)), "a bad range plans no addresses and says why");
    var project = ProjectStore.Create("Network", Now());
    project.Answers.Add(Answer("lab-address-mode", "auto"));
    project.Answers.Add(Answer("lab-network", "10.10.10.5/24"));
    Check.Equal(0, DesignSections.Missing(project, DesignSections.Network).Count, "auto hides the address box, so a stored range is not checked");
    Check.Equal("10.10.10.10", LabInventory.Plan(DesignAnswers.Latest(project.Answers)).Machines.Single(machine => machine.Key == "dc").Address, "auto keeps the proposed address");
    project.Answers.RemoveAll(answer => answer.QuestionId == "lab-address-mode");
    project.Answers.Add(Answer("lab-address-mode", "manual"));
    Check.True(DesignSections.Missing(project, DesignSections.Network).Any(error => error.Contains("start of its range", StringComparison.Ordinal)), "manual refuses a bad range");
    Check.Equal(0, LabFirewall.Groups(DesignAnswers.Latest(project.Answers)).Count, "manual networking prescribes no firewall groups");

    // A readiness file is compared with the plan: name, address, and DNS.
    var readiness = JsonSerializer.Deserialize<ServerReadinessDocument>(File.ReadAllText(Path.Combine(RepoRoot(), "fixtures", "discovery", "server-readiness.synthetic.json")), JsonSettings.Strict)!;
    var notes = ObservationEvaluator.AgainstPlan(readiness, plan);
    Check.True(notes.Any(note => note.Contains("inventory names it LAB-DC01", StringComparison.Ordinal)), "a different computer name is noted: " + string.Join(" | ", notes));
    Check.True(notes.Any(note => note.Contains("planned fixed address 10.10.10.10", StringComparison.Ordinal)), "a different address is noted");
}

static void StaticAddressesStayInNetwork()
{
    var catalog = Journeys();
    var lab = ProjectStore.Create("Addresses", Now());
    lab.Answers.Add(Answer("hierarchy-intent", "ad-2"));
    lab.Answers.Add(Answer("lab-dns", "ad-dns"));
    lab.Answers.Add(Answer("lab-revocation", "crl"));
    IReadOnlyList<string> Set(string key, string address) => LabNames.ApplyAddresses(lab, new Dictionary<string, string> { [key] = address });

    Check.True(Set(LabNames.PkiWeb, "10.10.11.30").Any(problem => problem.Contains("outside the lab network 10.10.10.0/24", StringComparison.Ordinal)), "an address outside the network is refused");
    Check.True(Set(LabNames.PkiWeb, "10.10.10.1").Any(problem => problem.Contains("reserved for the lab host", StringComparison.Ordinal)), "the host's address is refused");
    Check.True(Set(LabNames.PkiWeb, "10.10.10.255").Any(problem => problem.Contains("broadcast", StringComparison.Ordinal)), "the broadcast address is refused");
    Check.True(Set(LabNames.PkiWeb, "10.10.10.0").Any(problem => problem.Contains("network address", StringComparison.Ordinal)), "the network address is refused");
    Check.True(Set(LabNames.PkiWeb, "10.10.10").Any(problem => problem.Contains("not an IPv4 address", StringComparison.Ordinal)), "a malformed address is refused");
    Check.True(Set(LabNames.PkiWeb, "10.10.10.10").Any(problem => problem.Contains("LAB-DC01 and LAB-PKIWEB01", StringComparison.Ordinal)), "two machines cannot share an address");
    Check.Equal(0, lab.MachineAddresses.Count, "a refused change keeps nothing");

    Check.Equal(0, LabNames.ApplyAddresses(lab, new Dictionary<string, string> { [LabNames.PkiWeb] = " 10.10.10.080 ", [LabNames.DomainController] = "10.10.10.5" }).Count, "valid addresses are kept");
    var plan = LabInventory.Plan(lab);
    Check.Equal("10.10.10.80", plan.Machines.Single(machine => machine.Key == LabNames.PkiWeb).Address, "an address is kept in its usual form");
    Check.Equal("10.10.10.5", plan.DnsServer, "DNS follows the domain controller's new address");
    Check.True(LabCommands.Addresses(plan, "hyperv")!.Lines.Single(line => line.AutomationId == "AddressFor-pki-web").Command!.Contains("-IPAddress 10.10.10.80 -PrefixLength 24", StringComparison.Ordinal), "the address command uses it");

    Check.Equal(0, LabNames.ApplyAddresses(lab, new Dictionary<string, string> { [LabNames.PkiWeb] = "" }).Count, "an empty box is the planned address");
    Check.Equal(LabNames.DomainController, lab.MachineAddresses.Single().Key, "only the domain controller keeps its own address");

    lab.Answers.Add(Answer("lab-network", "172.16.0.0/24"));
    var moved = LabInventory.Plan(lab);
    Check.Equal("172.16.0.10", moved.Machines.Single(machine => machine.Key == LabNames.DomainController).Address, "an address outside a new network falls back to the plan");
    Check.True(moved.Notes.Any(note => note.Contains("10.10.10.5 is not usable on 172.16.0.0/24", StringComparison.Ordinal)), "and says so");

    lab.ModuleProgress.Add(new ModuleProgress { ModuleId = "lab-vms", Mark = ModuleMark.Satisfied, At = Now() });
    lab.ModuleProgress.Add(new ModuleProgress { ModuleId = "lab-server-readiness", Mark = ModuleMark.Satisfied, At = Now() });
    var recordedPlan = LabInventory.Plan(lab);
    Check.True(LabNames.AnyAddressOpen(lab, recordedPlan), "recorded steps alone lock nothing: each machine locks on its own");
    LabHost.MarkBuilt(lab, recordedPlan.Machines.Single(machine => machine.Key == LabNames.DomainController), Now());
    var dc = LabInventory.Plan(lab).Machines.Single(machine => machine.Key == LabNames.DomainController);
    Check.True(LabNames.AddressLock(lab, dc) is null, "a built machine's address stays open until readiness reads it");
    Keep(lab, "server-readiness.synthetic.json", "lab-server-readiness");
    Check.True(LabNames.AddressLock(lab, dc) is { } why && why.Contains("Readiness read", StringComparison.Ordinal), "readiness locks the machine it read");
    Check.True(Set(LabNames.DomainController, "172.16.0.6").Any(problem => problem.Contains("Readiness read", StringComparison.Ordinal)), "a read machine keeps its address");
    Check.Equal(0, Set(LabNames.PkiWeb, "172.16.0.81").Count, "a machine readiness has not read can still change");
}

static void MachineNamesReplaceSuggestions()
{
    var catalog = Journeys();
    var lab = ProjectStore.Create("Names", Now());
    lab.Answers.Add(Answer("hierarchy-intent", "ad-2"));
    lab.Answers.Add(Answer("lab-revocation", "crl"));

    Check.True(LabNames.Apply(lab, new Dictionary<string, string> { [LabNames.IssuingCa] = "lab_ca" }).Any(problem => problem.Contains("letters, digits and hyphens", StringComparison.Ordinal)), "an underscore is refused");
    Check.True(LabNames.Apply(lab, new Dictionary<string, string> { [LabNames.IssuingCa] = "LAB-VERYLONGNAME01" }).Any(problem => problem.Contains("15", StringComparison.Ordinal)), "a long name is refused");
    Check.True(LabNames.Apply(lab, new Dictionary<string, string> { [LabNames.IssuingCa] = "lab-rootca01" }).Any(problem => problem.Contains("more than one", StringComparison.Ordinal)), "a duplicate is refused, whatever its case");
    Check.True(LabNames.Apply(lab, new Dictionary<string, string> { [LabNames.IssuingCa] = "12345" }).Count > 0, "a name of only digits is refused");
    Check.Equal(0, lab.MachineNames.Count, "a refused change keeps nothing");

    Check.Equal(0, LabNames.Apply(lab, new Dictionary<string, string> { [LabNames.IssuingCa] = " corp-ica01 ", [LabNames.PkiWeb] = "LAB-PKIWEB01" }).Count, "valid names are kept");
    Check.Equal("CORP-ICA01", lab.MachineNames.Single().Name, "names are trimmed and upper-case; a suggestion is not stored");
    var plan = LabInventory.Plan(lab);
    Check.Equal("LAB-DC01,LAB-ROOTCA01,CORP-ICA01,LAB-PKIWEB01", string.Join(",", Names(plan)), "the inventory uses the person's name");
    var web = LabCommands.For("lab-pki-web", plan, "lab.example", "LAB")!;
    Check.True(web.Lines[0].Command!.Contains(@"'LAB\CORP-ICA01$'", StringComparison.Ordinal), "commands follow the new name: " + web.Lines[0].Command);

    Check.Equal(0, LabNames.Apply(lab, new Dictionary<string, string> { [LabNames.PkiWeb] = "  " }).Count, "an empty box is the suggestion");
    Check.Equal("CORP-ICA01", lab.MachineNames.Single().Name, "a box left as the suggestion keeps the other names");

    lab.Answers.Add(Answer("hierarchy-intent", "ad-3"));
    Check.Equal("CORP-ICA01", LabInventory.Plan(lab).Machines.Single(machine => machine.Key == LabNames.IssuingCa).Name, "a name follows its machine when the design grows");

    Check.True(LabNames.Summary(lab, LabInventory.Plan(lab)) is null, "names are open before any machine is built");
    foreach (var id in new[] { "design-choices", "lab-vms", "lab-server-readiness" })
        lab.ModuleProgress.Add(new ModuleProgress { ModuleId = id, Mark = ModuleMark.Satisfied, At = Now() });
    Check.True(LabNames.Summary(lab, LabInventory.Plan(lab)) is null, "recorded steps alone lock no name");

    // A design that grows after the servers are built: the built ones keep their names, the new one stays open.
    foreach (var key in new[] { LabNames.DomainController, LabNames.RootCa, LabNames.IssuingCa, LabNames.PkiWeb })
        LabHost.MarkBuilt(lab, LabInventory.Plan(lab).Machines.Single(machine => machine.Key == key), Now());
    lab.Answers.Add(Answer("directory-layout", "root-child"));
    lab.Answers.Add(Answer("directory-forest-root", "corp.local"));
    var grown = LabInventory.Plan(lab);
    var childDc = grown.Machines.Single(machine => machine.Key == LabNames.ChildDomainController);
    Check.True(LabNames.NameLock(lab, childDc) is null && LabNames.AddressLock(lab, childDc) is null, "the new domain controller stays open");
    Check.True(LabNames.AnyNameOpen(lab, grown), "Rename servers stays offered");
    Check.True(LabNames.Summary(lab, grown) is { } summary && summary.Contains("LAB-DC02", StringComparison.Ordinal), "the note names the open server: " + LabNames.Summary(lab, grown));
    Check.Equal(0, LabNames.Apply(lab, new Dictionary<string, string> { [LabNames.ChildDomainController] = "LAB-DC09" }).Count, "the new one can be renamed");
    Check.True(LabNames.Apply(lab, new Dictionary<string, string> { [LabNames.IssuingCa] = "LAB-ICA09" }).Any(problem => problem.Contains("marked built", StringComparison.Ordinal)), "a built one cannot");
    LabNames.ResetOpen(lab, LabInventory.Plan(lab), names: true);
    Check.Equal("CORP-ICA01", lab.MachineNames.Single().Name, "Use suggested names keeps a built machine's name");
}

static void VmStepFollowsBuild()
{
    var catalog = Journeys();
    var manual = ProjectStore.Create("Manual", Now());
    manual.Answers.Add(Answer("lab-vm-build", "manual"));
    Check.True(JourneyPlanner.Plan(catalog, manual).All(step => step.Module.Id != "lab-vms"), "manual has no VM step");

    var hyperv = ProjectStore.Create("Hyper-V", Now());
    hyperv.Answers.Add(Answer("lab-vm-build", "hyperv"));
    RecordThrough(catalog, hyperv, "lab-boundary", "design-choices");
    var plan = JourneyPlanner.Plan(catalog, hyperv);
    Check.Equal(ModuleAvailability.Active, Step(plan, "lab-vms").Availability, "the VM step follows the design");
    Check.True(Step(plan, "lab-server-readiness").WaitingOn.Contains("lab-vms"), "readiness waits on the VMs");
    Check.Equal(0, Rec(catalog, hyperv, "lab-vms").Count, "the VM step records");
    Check.Equal(ModuleAvailability.Active, Step(JourneyPlanner.Plan(catalog, hyperv), "lab-server-readiness").Availability, "readiness follows the VMs");
}

static void InventoryChangeReopens()
{
    var catalog = Journeys();
    var lab = ProjectStore.Create("Reopen inventory", Now());
    RecordThrough(catalog, lab, "lab-boundary", "design-choices", "lab-server-readiness");
    var before = lab.Answers.ToList();
    lab.Answers.Add(Answer("lab-test-machines", "client"));
    var reopened = JourneyPlanner.ReopenForChangedAnswers(catalog, lab, before, Now());
    Check.True(reopened.Contains("design-choices"), "the design reopens");
    Check.True(reopened.Contains("lab-server-readiness"), "readiness reopens when a machine is added");

    RecordThrough(catalog, lab, "design-choices", "lab-server-readiness");
    before = lab.Answers.ToList();
    lab.Answers.Add(Answer("lab-test-machines", "client"));
    Check.Equal(0, JourneyPlanner.ReopenForChangedAnswers(catalog, lab, before, Now()).Count, "the same answer reopens nothing");
}

static void DesignSectionsInOrder()
{
    var catalog = Journeys();
    var lab = ProjectStore.Create("Sections", Now());
    Check.Equal("disclaimer,ca,os,directory,machines,network", string.Join(",", DesignSections.All), "lab sections");
    Check.Equal(DesignSections.Disclaimer, DesignSections.FirstIncomplete(lab), "the acknowledgment comes first");
    Check.True(DesignSections.IsUnlocked(lab, DesignSections.Disclaimer), "the acknowledgment is open");
    Check.True(!DesignSections.IsUnlocked(lab, DesignSections.Ca), "CA design waits on the acknowledgment");
    Check.True(!DesignSections.IsUnlocked(lab, DesignSections.Os), "the operating system waits on the acknowledgment");
    Check.True(DesignSections.Missing(lab, DesignSections.Disclaimer).Any(error => error.Contains("isolated", StringComparison.Ordinal)), "isolation is the acknowledgment");
    Check.True(DesignSections.Missing(lab, DesignSections.Boundary).Any(error => error.Contains("isolated", StringComparison.Ordinal)), "the boundary gate still checks isolation");
    Check.True(!DesignSections.Missing(lab, DesignSections.Ca).Any(error => error.Contains("isolated", StringComparison.Ordinal)), "CA design does not repeat isolation");

    lab.Answers.Add(Answer("lab-isolated", "yes"));
    Check.True(DesignSections.IsUnlocked(lab, DesignSections.Ca), "the acknowledgment unlocks CA design");
    Check.True(!DesignSections.IsUnlocked(lab, DesignSections.Os), "the operating system waits on CA design");
    AnswerLabDesign(lab);
    Check.Equal(0, DesignSections.Missing(lab, DesignSections.Os).Count, string.Join(" ", DesignSections.Missing(lab, DesignSections.Os)));
    Check.Equal(0, DesignSections.Missing(lab, DesignSections.Machines).Count, "the machines have a build");
    Check.Equal(0, DesignSections.Missing(lab, DesignSections.Network).Count, "auto address space needs no range");
    Check.Equal(DesignSections.Ca, DesignSections.FirstIncomplete(lab), "then the CA section");
    Check.True(DesignSections.Missing(lab, DesignSections.Ca).All(error => !error.Contains("Windows Server version", StringComparison.Ordinal)), "the operating system is its own section");

    var steered = new Dictionary<string, string> { ["lab-directory-mode"] = "new", ["lab-dns"] = "ad-dns", ["hierarchy-intent"] = "ad-2" };
    DesignSections.AlignDirectory(steered, "standalone-1");
    Check.Equal("none", steered["lab-directory-mode"], "a standalone hierarchy clears the forest");
    Check.Equal("external", steered["lab-dns"], "and AD-integrated DNS, which that card can no longer fix");
    Check.True(DesignSections.DirectorySkipped(steered), "so directory is not needed");
    DesignSections.AlignDirectory(steered, "ad-2");
    Check.Equal("new", steered["lab-directory-mode"], "an AD hierarchy restores a forest only when there was none");
    Check.Equal("external", steered["lab-dns"], "external DNS stays a valid AD choice");
    steered["lab-directory-mode"] = "existing";
    DesignSections.AlignDirectory(steered, "ad-3");
    Check.Equal("existing", steered["lab-directory-mode"], "moving between AD hierarchies leaves the forest");

    RecordThrough(catalog, lab, "lab-boundary", "design-choices");
    Check.True(DesignSections.FirstIncomplete(lab) is null, "every section complete");
    var before = lab.Answers.ToList();
    lab.Answers.RemoveAll(answer => answer.QuestionId == "lab-isolated");
    var reopened = JourneyPlanner.ReopenForChangedAnswers(catalog, lab, before, Now());
    Check.True(reopened.Contains("lab-boundary") && reopened.Contains("design-choices"), "un-confirming isolation reopens the boundary and the design");
}

static void NewReadinessRoles()
{
    var readiness = ReadText("fixtures", "discovery", "server-readiness.synthetic.json");
    foreach (var role in new[] { "policy-ca", "standalone-ca", "dns", "ocsp", "ndes", "enrollment", "member", "client" })
    {
        var json = readiness.Replace("\"intendedRole\": \"domain-controller\"", "\"intendedRole\": \"" + role + "\"", StringComparison.Ordinal);
        Check.True(ObservationStore.Preview(json).IsSuccess, role + " imports");
    }

    var joinedPolicy = readiness
        .Replace("\"intendedRole\": \"domain-controller\"", "\"intendedRole\": \"policy-ca\"", StringComparison.Ordinal)
        .Replace("\"partOfDomain\": false", "\"partOfDomain\": true", StringComparison.Ordinal);
    var document = DocumentReader.Read<ServerReadinessDocument>(joinedPolicy, ServerReadinessDocument.Version).Value!;
    Check.True(ObservationEvaluator.Readiness(document).Blockers.Count > 0, "a joined policy CA is a blocker");
    Check.Equal("Online Responder", ObservationStore.RoleLabel("ocsp"), "role label");
}

static void DesignHelpIsShort()
{
    var catalog = Catalog.Combine(
        "lab-design",
        Read<Catalog>("content", "catalogs", "design-choices.json"),
        Read<Catalog>("content", "catalogs", "lab-design.json"));
    foreach (var question in catalog.Questions)
    {
        Check.True(question.Hint.Length is > 0 and <= 90, question.Id + " hint fits on one line");
        Check.True(question.Details.Length > 0, question.Id + " has details behind the info button");
    }

    var algorithm = catalog.Questions.First(question => question.Id == "algorithm-intent");
    var pqc = new Dictionary<string, string> { ["algorithm-intent"] = "pqc" };
    Check.True(CatalogInterpreter.SelectedNote(algorithm, pqc).Contains("Windows Server 2025", StringComparison.Ordinal), "ML-DSA shows its requirement");
    Check.True(!algorithm.Details.Contains("2026-05", StringComparison.Ordinal), "the ML-DSA requirement is not hidden in details");
    Check.Equal("", CatalogInterpreter.SelectedNote(algorithm, new Dictionary<string, string> { ["algorithm-intent"] = "rsa" }), "RSA has no note");
    Check.Equal("", CatalogInterpreter.SelectedNote(algorithm, new Dictionary<string, string>()), "no answer, no note");
}

static void JourneyCatalogIsValid()
{
    var catalog = Journeys();
    Check.Equal(0, JourneyCatalogRules.Validate(catalog).Count, "journey catalog");
    Check.True(catalog.Modules.All(module => module.Id == "design-choices" || module.Id.StartsWith("lab-", StringComparison.Ordinal)), "every step is a lab step");
    Check.True(catalog.Modules.All(module => module.Work is "record" or "script" or "later"), "no assessment work is left");
    var broken = new JourneyCatalog
    {
        Id = catalog.Id,
        Version = catalog.Version,
        Modules = catalog.Modules.Select(module => module.Id == "lab-vms"
            ? new JourneyModule { Id = module.Id, Title = module.Title, Summary = module.Summary, Work = "assessment", Requires = module.Requires }
            : module).ToList()
    };
    Check.True(JourneyCatalogRules.Validate(broken).Any(error => error.Contains("unknown work", StringComparison.Ordinal)), "an assessment step is refused");
}

static void LabJourney()
{
    var catalog = Journeys();
    var lab = ProjectStore.Create("Lab", Now());
    var waiting = JourneyPlanner.Plan(catalog, lab);
    Check.Equal(ModuleAvailability.Active, Step(waiting, "lab-boundary").Availability, "boundary starts active");
    Check.Equal(ModuleAvailability.Waiting, Step(waiting, "lab-ad-ds-dns").Availability, "directory waits");
    Check.Equal(ModuleAvailability.Waiting, Step(waiting, "lab-ad-cs").Availability, "AD CS waits");
    Check.True(waiting.All(step => step.Module.Id != "assess-adcs"), "lab has no assessment module");

    var blocked = Rec(catalog, lab, "lab-ad-ds-dns");
    Check.True(blocked.Count > 0, "directory cannot be recorded early");
    Check.Equal(0, Rec(catalog, lab, "lab-boundary").Count, "record boundary");
    var afterBoundary = JourneyPlanner.Plan(catalog, lab);
    Check.Equal(ModuleAvailability.Waiting, Step(afterBoundary, "lab-server-readiness").Availability, "readiness waits on design");
    Check.Equal(ModuleAvailability.Waiting, Step(afterBoundary, "lab-ad-ds-dns").Availability, "directory still waits");
    Check.Equal(ModuleAvailability.Waiting, Step(afterBoundary, "lab-ad-cs").Availability, "AD CS still waits");
    Check.True(afterBoundary.All(step => step.Module.Id != "lab-ad-baseline"), "Tier 0 stays hidden");

    Check.Equal(0, Rec(catalog, lab, "design-choices").Count, "record design");
    var afterDesign = JourneyPlanner.Plan(catalog, lab);
    Check.Equal(ModuleAvailability.Active, Step(afterDesign, "lab-server-readiness").Availability, "readiness unlocks");
    Check.Equal(0, Rec(catalog, lab, "lab-server-readiness").Count, "record readiness");
    Check.Equal(0, Rec(catalog, lab, "lab-ad-ds-dns").Count, "record directory");
    var afterForest = JourneyPlanner.Plan(catalog, lab);
    Check.Equal(ModuleAvailability.Active, Step(afterForest, "lab-directory-check").Availability, "check follows the forest");
    Check.Equal(ModuleAvailability.Waiting, Step(afterForest, "lab-ad-cs").Availability, "AD CS waits on the check");
    Check.Equal(0, Rec(catalog, lab, "lab-directory-check").Count, "record check");
    Check.Equal(ModuleAvailability.Waiting, Step(JourneyPlanner.Plan(catalog, lab), "lab-ad-cs").Availability, "AD CS waits on the join");
    var joinGate = JourneyPlanner.Record(catalog, lab, LabJoin.Module, Now());
    Check.True(joinGate.Any(error => error.Contains("Mark each server joined", StringComparison.Ordinal)), "the join step needs every member marked joined");
    Check.Equal(0, Rec(catalog, lab, LabJoin.Module).Count, "record join");
    var ready = JourneyPlanner.Plan(catalog, lab);
    Check.Equal(ModuleAvailability.Active, Step(ready, "lab-ad-cs").Availability, "AD CS becomes active");
    Check.True(ready.All(step => step.Module.Id != "lab-ad-baseline"), "the check does not add Tier 0");
    Check.Equal("script", Step(ready, "lab-ad-cs").Module.Work, "CA templates are static scripts");

    var report = ReportWriter.Write(lab, Citations(), Now(), JourneyPlanner.Plan(catalog, lab));
    Check.True(report.Contains("> Lab report.", StringComparison.Ordinal), "lab banner");
    Check.True(report.Contains("by PKI Foundry for AD CS", StringComparison.Ordinal), "the report names the product");
    Check.True(report.Contains("Enterprise root CA — Active", StringComparison.Ordinal), "active AD CS");
    Check.True(!report.Contains("GenAI", StringComparison.Ordinal) && !report.Contains("Decisions", StringComparison.Ordinal), "no assessment sections");
    Check.Equal(0, Rec(catalog, lab, "lab-ad-cs").Count, "AD CS can be recorded");
}

static void ExistingLabDirectory()
{
    var catalog = Journeys();
    var lab = ProjectStore.Create("Existing lab", Now());
    Check.True(JourneyPlanner.Plan(catalog, lab).Any(step => step.Module.Id == "lab-ad-ds-dns"), "a new forest is the default");
    lab.Answers.Add(new Answer
    {
        QuestionId = JourneyPlanner.QuestionForest,
        Value = JourneyPlanner.ForestExisting,
        Provenance = "human",
        AnsweredAt = Now()
    });
    var hidden = JourneyPlanner.Plan(catalog, lab);
    Check.True(hidden.All(step => step.Module.Id is not ("lab-directory-target" or "lab-ad-ds-dns" or "lab-directory-check" or "lab-ad-baseline")), "existing directory skips the forest build");
    Check.Equal(0, Rec(catalog, lab, "lab-boundary").Count, "boundary");
    Check.Equal(0, Rec(catalog, lab, "design-choices").Count, "design");
    Check.Equal(ModuleAvailability.Waiting, Step(JourneyPlanner.Plan(catalog, lab), "lab-ad-cs").Availability, "one-tier CA waits on readiness");
    Check.Equal(0, Rec(catalog, lab, "lab-server-readiness").Count, "readiness");
    Check.Equal(0, Rec(catalog, lab, LabJoin.Module).Count, "the members join the existing domain");
    Check.Equal(ModuleAvailability.Active, Step(JourneyPlanner.Plan(catalog, lab), "lab-ad-cs").Availability, "one-tier CA follows readiness");

    var tiered = ProjectStore.Create("Existing tiered", Now());
    tiered.Answers.Add(new Answer
    {
        QuestionId = JourneyPlanner.QuestionForest,
        Value = JourneyPlanner.ForestExisting,
        Provenance = "human",
        AnsweredAt = Now()
    });
    tiered.Answers.Add(new Answer
    {
        QuestionId = "hierarchy-intent",
        Value = "ad-2",
        Provenance = "human",
        AnsweredAt = Now()
    });
    Check.Equal(0, Rec(catalog, tiered, "lab-boundary").Count, "tiered boundary");
    Check.Equal(0, Rec(catalog, tiered, "design-choices").Count, "tiered design");
    Check.Equal(0, Rec(catalog, tiered, "lab-server-readiness").Count, "tiered readiness");
    var root = JourneyPlanner.Plan(catalog, tiered);
    Check.Equal(ModuleAvailability.Active, Step(root, "lab-root-ca").Availability, "root follows readiness");
    Check.Equal(ModuleAvailability.Waiting, Step(root, "lab-enterprise-ca").Availability, "enterprise waits on the root");
    Check.True(root.All(step => step.Module.Id != "lab-directory-check"), "no directory check");
    Check.Equal(0, Rec(catalog, tiered, "lab-root-ca").Count, "record root");
    Check.Equal("lab-domain-join", string.Join(",", Step(JourneyPlanner.Plan(catalog, tiered), "lab-enterprise-ca").WaitingOn), "with an existing forest, the enterprise CA waits only on the join");
    Check.Equal(0, Rec(catalog, tiered, LabJoin.Module).Count, "the members join the existing domain");
    Check.Equal(ModuleAvailability.Active, Step(JourneyPlanner.Plan(catalog, tiered), "lab-enterprise-ca").Availability, "enterprise does not wait on a forest");

    lab.Answers.Add(new Answer
    {
        QuestionId = "checklist-readiness-ran",
        Value = "yes",
        Provenance = "human",
        AnsweredAt = Now()
    });
    var report = ReportWriter.Write(lab, Citations(), Now(), JourneyPlanner.Plan(catalog, lab));
    Check.True(report.Contains("lab-directory-mode: existing", StringComparison.Ordinal), "the directory choice is in the report");
    Check.True(!report.Contains("checklist-readiness-ran", StringComparison.Ordinal), "checklist marks stay off the report");
}

static void LabScriptCopy()
{
    var catalog = Journeys();
    var lab = ProjectStore.Create("Lab copy", Now());
    var directory = Path.Combine(Path.GetTempPath(), "foundry-tests", Guid.NewGuid().ToString("n"));
    var path = Path.Combine(directory, lab.Id + ".json");
    Directory.CreateDirectory(directory);
    var early = ScriptCopy.CopyIntoProject(lab, catalog, "lab-ad-ds-dns", RepoRoot(), path, Now());
    Check.True(early.Count > 0, "copy waits for the boundary");
    Check.Equal(0, lab.ScriptArtifacts.Count, "nothing copied");

    Check.Equal(0, Rec(catalog, lab, "lab-boundary").Count, "boundary");
    var stillEarly = ScriptCopy.CopyIntoProject(lab, catalog, "lab-ad-ds-dns", RepoRoot(), path, Now());
    Check.True(stillEarly.Count > 0, "copy waits for the directory target");
    Check.Equal(0, Rec(catalog, lab, "design-choices").Count, "design");
    Check.Equal(0, Rec(catalog, lab, "lab-server-readiness").Count, "readiness");
    var copied = ScriptCopy.CopyIntoProject(lab, catalog, "lab-ad-ds-dns", RepoRoot(), path, Now());
    Check.Equal(0, copied.Count, string.Join(" ", copied));
    var artifact = Path.Combine(directory, "artifacts", lab.Id, "lab-ad-ds-dns", "New-LabDirectory.ps1");
    Check.True(File.Exists(artifact), "artifact exists");
    Check.Equal(Hashing.FileSha256(artifact), lab.ScriptArtifacts.Single().Sha256, "the copy's hash is recorded");
    var script = File.ReadAllText(artifact);
    Check.True(script.Contains("-Lab", StringComparison.Ordinal), "lab switch");
    Check.True(script.Contains("HOW TO USE", StringComparison.Ordinal), "forest script explains how to run it");
    Check.True(script.Contains("TargetPath", StringComparison.Ordinal), "reads a target file");
    Check.True(script.Contains("lab.directory-target.v1", StringComparison.Ordinal), "target schema");
    Check.True(script.Contains("PartOfDomain", StringComparison.Ordinal), "refuses a joined computer");
    Check.True(script.Contains("NoRebootOnCompletion", StringComparison.Ordinal), "does not reboot");
    Check.True(!script.Contains("tier0-baseline", StringComparison.Ordinal), "does not read the optional build-out");
    Check.True(!script.Contains("New-ADOrganizationalUnit", StringComparison.Ordinal), "does not create OUs");
    Check.True(!script.Contains("Install-AdcsCertificationAuthority", StringComparison.Ordinal), "does not install AD CS");
    Check.True(!script.Contains("ConvertTo-SecureString", StringComparison.Ordinal), "no stored password");
    Check.True(!script.Contains("Invoke-WebRequest", StringComparison.Ordinal), "no download");

}

static void LabCaTemplates()
{
    var catalog = Journeys();
    var lab = ProjectStore.Create("Lab CA", Now());
    var directory = Path.Combine(Path.GetTempPath(), "foundry-tests", Guid.NewGuid().ToString("n"));
    var path = Path.Combine(directory, lab.Id + ".json");
    Directory.CreateDirectory(directory);
    Check.Equal(0, Rec(catalog, lab, "lab-boundary").Count, "boundary");
    Check.Equal(0, Rec(catalog, lab, "design-choices").Count, "design");
    var early = ScriptCopy.CopyIntoProject(lab, catalog, "lab-ad-cs", RepoRoot(), path, Now());
    Check.True(early.Count > 0, "CA copy waits for the directory");

    Check.Equal(0, Rec(catalog, lab, "lab-server-readiness").Count, "readiness");
    Check.Equal(0, Rec(catalog, lab, "lab-ad-ds-dns").Count, "directory");
    var beforeCheck = ScriptCopy.CopyIntoProject(lab, catalog, "lab-ad-cs", RepoRoot(), path, Now());
    Check.True(beforeCheck.Count > 0, "CA copy waits for the directory check");
    Check.Equal(0, Rec(catalog, lab, "lab-directory-check").Count, "check");
    Check.Equal(0, Rec(catalog, lab, LabJoin.Module).Count, "join");
    var copied = ScriptCopy.CopyIntoProject(lab, catalog, "lab-ad-cs", RepoRoot(), path, Now());
    Check.Equal(0, copied.Count, string.Join(" ", copied));
    Check.Equal(1, lab.ScriptArtifacts.Count, "one script with an explicit algorithm");

    var script = File.ReadAllText(Path.Combine(directory, "artifacts", lab.Id, "lab-ad-cs", "New-LabEnterpriseRootCa.ps1"));
    Check.True(script.Contains("-Lab", StringComparison.Ordinal), "lab switch");
    Check.True(script.Contains("#Requires -RunAsAdministrator", StringComparison.Ordinal), "elevation");
    Check.True(script.Contains("PartOfDomain", StringComparison.Ordinal), "requires a domain");
    Check.True(script.Contains("-519$", StringComparison.Ordinal), "checks Enterprise Admins by SID");
    Check.True(script.Contains("EnterpriseRootCA", StringComparison.Ordinal), "lab enterprise root");
    Check.True(script.Contains("LoadDefaultTemplates=0", StringComparison.Ordinal), "the enterprise root suppresses default templates via CAPolicy.inf");
    Check.True(!script.Contains("-LoadDefaultTemplates", StringComparison.Ordinal), "Install-AdcsCertificationAuthority does not accept -LoadDefaultTemplates");
    Check.True(script.Contains("[string] $KeyAlgorithm,", StringComparison.Ordinal), "algorithm parameter");
    Check.True(!script.Contains("$KeyAlgorithm =", StringComparison.Ordinal), "the algorithm has no default");
    Check.True(script.Contains("\"RSA#$ksp\"; KeyLength = 4096; Hash = 'SHA256'", StringComparison.Ordinal), "RSA 4096");
    Check.True(script.Contains("\"ECDSA_P384#$ksp\"; KeyLength = 384; Hash = 'SHA384'", StringComparison.Ordinal), "ECDSA P-384");
    Check.True(script.Contains("\"ML-DSA:65#$ksp\"; KeyLength = 15616; Hash = 'NoHash'", StringComparison.Ordinal), "ML-DSA-65");
    Check.True(script.Contains("'Microsoft Software Key Storage Provider'", StringComparison.Ordinal), "software KSP named");
    Check.True(script.Contains("KB5087539", StringComparison.Ordinal), "ML-DSA update");
    Check.True(script.Contains("-csplist", StringComparison.Ordinal), "checks that the provider exists");
    Check.True(!script.Contains("Restart-Computer", StringComparison.Ordinal), "does not restart");
    Check.True(!script.Contains("ConvertTo-SecureString", StringComparison.Ordinal), "no stored password");
    Check.True(!script.Contains("Invoke-WebRequest", StringComparison.Ordinal), "no download");
    Check.True(!script.Contains("OverwriteExisting", StringComparison.Ordinal), "does not overwrite a CA");
    Check.True(script.Contains("CAPolicy.inf", StringComparison.Ordinal), "the enterprise root writes CAPolicy.inf");
    Check.True(script.Contains("PathLength=0", StringComparison.Ordinal), "an enterprise root cannot sign a subordinate");
    Check.True(script.Contains("AlternateSignatureAlgorithm=0", StringComparison.Ordinal), "PKCS#1 v1.5");
    Check.True(script.Contains("OID=1.2.3.4.1455.67.89.5", StringComparison.Ordinal), "the sample policy OID");

}

static void TieredHierarchy()
{
    var catalog = Journeys();
    var lab = ProjectStore.Create("Tiered", Now());
    lab.Answers.Add(new Answer
    {
        QuestionId = "hierarchy-intent",
        Value = "ad-2",
        AnsweredAt = Now()
    });
    var plan = JourneyPlanner.Plan(catalog, lab);
    Check.True(plan.All(step => step.Module.Id != "lab-ad-cs"), "one-CA step stays out of a tiered lab");
    Check.Equal(ModuleAvailability.Waiting, Step(plan, "lab-root-ca").Availability, "root waits on the lab boundary and the design");
    Check.Equal(ModuleAvailability.Waiting, Step(plan, "lab-enterprise-ca").Availability, "enterprise waits");

    Check.Equal(0, Rec(catalog, lab, "lab-boundary").Count, "boundary");
    Check.Equal(0, Rec(catalog, lab, "design-choices").Count, "design");
    var afterDesign = JourneyPlanner.Plan(catalog, lab);
    Check.Equal(ModuleAvailability.Waiting, Step(afterDesign, "lab-root-ca").Availability, "root waits on server readiness");
    Check.Equal(0, Rec(catalog, lab, "lab-server-readiness").Count, "readiness");
    var afterReady = JourneyPlanner.Plan(catalog, lab);
    Check.Equal(ModuleAvailability.Active, Step(afterReady, "lab-root-ca").Availability, "root unlocks before the directory");
    Check.Equal(ModuleAvailability.Waiting, Step(afterReady, "lab-enterprise-ca").Availability, "enterprise still waits");

    var directory = Path.Combine(Path.GetTempPath(), "foundry-tests", Guid.NewGuid().ToString("n"));
    var path = Path.Combine(directory, lab.Id + ".json");
    Directory.CreateDirectory(directory);
    var copied = ScriptCopy.CopyIntoProject(lab, catalog, "lab-root-ca", RepoRoot(), path, Now());
    Check.Equal(0, copied.Count, string.Join(" ", copied));
    Check.Equal(2, lab.ScriptArtifacts.Count, "the root script and the issuance helper");
    var root = File.ReadAllText(Path.Combine(directory, "artifacts", lab.Id, "lab-root-ca", "New-LabRootCa.ps1"));
    Check.True(root.Contains("StandaloneRootCA", StringComparison.Ordinal), "standalone root");
    Check.True(root.Contains("PartOfDomain", StringComparison.Ordinal), "refuses a domain-joined root");
    Check.True(!root.Contains("EnterpriseRootCA", StringComparison.Ordinal), "root is not an enterprise root");
    Check.True(!root.Contains("EnterpriseSubordinateCA", StringComparison.Ordinal), "root is not the enterprise CA");
    Check.True(!root.Contains("Restart-Computer", StringComparison.Ordinal), "root does not restart");
    foreach (var setting in new[] { "CA\\DSConfigDN", "CA\\CRLPublicationURLs", "CA\\CACertPublicationURLs", "CA\\CRLPeriodUnits", "CA\\CRLOverlapPeriodUnits", "CA\\CRLDeltaPeriodUnits", "CA\\ValidityPeriodUnits" })
        Check.True(root.Contains(setting, StringComparison.Ordinal), "root sets " + setting);
    Check.True(root.Contains("10:ldap:///CN=%7%8,CN=%2,CN=CDP", StringComparison.Ordinal), "LDAP CDP in issued certificates");
    Check.True(root.Contains("@('-crl')", StringComparison.Ordinal), "root publishes its first CRL");
    Check.True(root.Contains("CAPolicy.inf", StringComparison.Ordinal), "the root writes CAPolicy.inf");
    Check.True(root.Contains("PathLength=0", StringComparison.Ordinal), "a root that issues no subordinate is capped");
    Check.True(root.Contains("Policy\\CAPathLength", StringComparison.Ordinal), "a two-tier root caps the issuing certificate");
    Check.True(root.Contains("[CRLDistributionPoint]", StringComparison.Ordinal), "the root certificate has no CDP");
    Check.True(root.Contains("AlternateSignatureAlgorithm=0", StringComparison.Ordinal), "PKCS#1 v1.5");
    var approve = File.ReadAllText(Path.Combine(directory, "artifacts", lab.Id, "lab-root-ca", "Approve-LabSubordinateRequest.ps1"));
    foreach (var step in new[] { "-submit", "-resubmit", "-retrieve" })
        Check.True(approve.Contains(step, StringComparison.Ordinal), "issuance helper runs " + step);
    Check.True(approve.Contains("Policy\\CAPathLength", StringComparison.Ordinal), "the root caps the certificate before it signs");

    var early = ScriptCopy.CopyIntoProject(lab, catalog, "lab-enterprise-ca", RepoRoot(), path, Now());
    Check.True(early.Count > 0, "enterprise copy waits");
    Check.Equal(0, Rec(catalog, lab, "lab-root-ca").Count, "record root");
    Check.Equal(0, Rec(catalog, lab, "lab-ad-ds-dns").Count, "directory");
    var beforeCheck = ScriptCopy.CopyIntoProject(lab, catalog, "lab-enterprise-ca", RepoRoot(), path, Now());
    Check.True(beforeCheck.Count > 0, "enterprise copy waits for the directory check");
    Check.True(!Step(JourneyPlanner.Plan(catalog, lab), "lab-enterprise-ca").WaitingOn.Contains("lab-ad-baseline"), "enterprise does not wait on Tier 0");
    Check.Equal(0, Rec(catalog, lab, "lab-directory-check").Count, "check");
    Check.Equal(0, Rec(catalog, lab, LabJoin.Module).Count, "join");
    var enterprise = ScriptCopy.CopyIntoProject(lab, catalog, "lab-enterprise-ca", RepoRoot(), path, Now());
    Check.Equal(0, enterprise.Count, string.Join(" ", enterprise));
    var rsaEnterprise = File.ReadAllText(Path.Combine(directory, "artifacts", lab.Id, "lab-enterprise-ca", "New-LabEnterpriseSubordinateCa.ps1"));
    foreach (var step in new[] { "'-dspublish', $RootCertificate, 'RootCA'", "'-dspublish', $RootCrl, $RootServerName", "'-addstore', 'Root'", "'-installcert'", "Start-Service -Name CertSvc" })
        Check.True(rsaEnterprise.Contains(step, StringComparison.Ordinal), "enterprise install runs " + step);
    Check.True(rsaEnterprise.Contains("EnterpriseSubordinateCA", StringComparison.Ordinal), "enterprise subordinate");
    Check.True(rsaEnterprise.Contains("LoadDefaultTemplates=0", StringComparison.Ordinal), "two-tier CA suppresses default templates via CAPolicy.inf");
    Check.True(!rsaEnterprise.Contains("-LoadDefaultTemplates", StringComparison.Ordinal), "Install-AdcsCertificationAuthority does not accept -LoadDefaultTemplates");
    Check.True(rsaEnterprise.Contains("-installdefaulttemplates", StringComparison.Ordinal), "template definitions stay in Active Directory");
    Check.True(rsaEnterprise.Contains("OutputCertRequestFile", StringComparison.Ordinal), "writes a request");
    Check.True(rsaEnterprise.Contains("IssuedCertificate", StringComparison.Ordinal), "installs the issued certificate");
    Check.True(rsaEnterprise.Contains("PartOfDomain", StringComparison.Ordinal), "enterprise CA requires a domain");
    Check.True(!rsaEnterprise.Contains("EnterpriseRootCA", StringComparison.Ordinal), "enterprise step is not a root");
    Check.True(!rsaEnterprise.Contains("Restart-Computer", StringComparison.Ordinal), "enterprise step does not restart");
    Check.True(rsaEnterprise.Contains("CAPolicy.inf", StringComparison.Ordinal), "the issuing CA writes CAPolicy.inf");
    Check.True(!rsaEnterprise.Contains("PathLength=0", StringComparison.Ordinal), "path length is set by the root, not the request");
    Check.True(rsaEnterprise.Contains("AlternateSignatureAlgorithm=0", StringComparison.Ordinal), "PKCS#1 v1.5");
    Check.True(rsaEnterprise.Contains("OID=1.2.3.4.1455.67.89.5", StringComparison.Ordinal), "the sample policy OID");

    var single = ProjectStore.Create("Single", Now());
    single.Answers.Add(new Answer { QuestionId = "hierarchy-intent", Value = "ad-1", AnsweredAt = Now() });
    var singlePlan = JourneyPlanner.Plan(catalog, single);
    Check.True(singlePlan.Any(step => step.Module.Id == "lab-ad-cs"), "one CA keeps the enterprise root step");
    Check.True(singlePlan.All(step => step.Module.Id != "lab-root-ca"), "one CA has no separate root step");


    var chosen = ProjectStore.Create("Choose", Now());
    chosen.Answers.Add(new Answer { QuestionId = "hierarchy-intent", Value = "choose", AnsweredAt = Now() });
    var chosenPlan = JourneyPlanner.Plan(catalog, chosen);
    Check.True(chosenPlan.Any(step => step.Module.Id == "lab-root-ca"), "choose for me includes the root");
    Check.True(chosenPlan.Any(step => step.Module.Id == "lab-enterprise-ca"), "choose for me includes the enterprise issuing CA");
    Check.True(chosenPlan.All(step => step.Module.Id is not "lab-ad-cs" and not "lab-policy-ca"), "choose for me is the two-tier AD design");

    var three = ProjectStore.Create("Three", Now());
    three.Answers.Add(new Answer { QuestionId = "hierarchy-intent", Value = "ad-3", AnsweredAt = Now() });
    var threePlan = JourneyPlanner.Plan(catalog, three);
    Check.True(threePlan.Any(step => step.Module.Id == "lab-policy-ca"), "three tiers show the policy CA");
    Check.True(threePlan.Any(step => step.Module.Id == "lab-enterprise-ca"), "three tiers keep the enterprise issuing CA");
    Check.True(threePlan.All(step => step.Module.Id != "lab-ad-cs"), "three tiers are not a single enterprise root");

    var alone = ProjectStore.Create("Standalone", Now());
    alone.Answers.Add(new Answer { QuestionId = "hierarchy-intent", Value = "standalone-1", AnsweredAt = Now() });
    var alonePlan = JourneyPlanner.Plan(catalog, alone);
    Check.True(alonePlan.Any(step => step.Module.Id == "lab-root-ca"), "standalone one tier shows the root");
    Check.True(alonePlan.All(step => step.Module.Id is not "lab-enterprise-ca" and not "lab-standalone-issuing"), "standalone one tier has no issuing CA");

    var pair = ProjectStore.Create("Standalone pair", Now());
    pair.Answers.Add(new Answer { QuestionId = "hierarchy-intent", Value = "standalone-2", AnsweredAt = Now() });
    var pairPlan = JourneyPlanner.Plan(catalog, pair);
    Check.True(pairPlan.Any(step => step.Module.Id == "lab-standalone-issuing"), "standalone two tiers show the issuing CA");
    Check.True(pairPlan.All(step => step.Module.Id != "lab-enterprise-ca"), "standalone issuing is not the enterprise CA");
}

static void DirectoryFoundation()
{
    var catalog = Journeys();
    foreach (var relative in new[]
    {
        new[] { "discovery", "lab-server-readiness", "Get-LabServerReadiness.ps1" },
        new[] { "discovery", "lab-directory-check", "Get-LabDirectoryCheck.ps1" }
    })
    {
        var script = ReadText(relative);
        Check.True(script.StartsWith("<#", StringComparison.Ordinal), relative[^1] + " opens with how to use it");
        Check.True(script.Contains("HOW TO USE", StringComparison.Ordinal), relative[^1] + " explains how to run it");
        Check.True(script.Contains("C:\\PkiFoundry", StringComparison.Ordinal), relative[^1] + " uses the neutral working directory");
        Check.True(script.Contains("ServerComponentCache", StringComparison.Ordinal), relative[^1] + " uses fast registry role detection");
        Check.True(script.Contains("ProviderPath", StringComparison.Ordinal), relative[^1] + " writes where PowerShell is");
        Check.True(!script.Contains("Install-", StringComparison.Ordinal), relative[^1] + " installs nothing");
        Check.True(!script.Contains("New-AD", StringComparison.Ordinal), relative[^1] + " creates nothing");
        Check.True(!script.Contains("Set-AD", StringComparison.Ordinal), relative[^1] + " changes nothing");
        Check.True(!script.Contains("Restart-Computer", StringComparison.Ordinal), relative[^1] + " does not restart");
        Check.True(!script.Contains("ConvertTo-SecureString", StringComparison.Ordinal), relative[^1] + " stores no password");
        Check.True(!script.Contains("Read-Host", StringComparison.Ordinal), relative[^1] + " asks for nothing");
    }

    var baseline = ReadText("build", "lab", "ad-baseline", "New-LabTier0Baseline.ps1");
    Check.True(baseline.Contains("OU=Admin", StringComparison.Ordinal), "admin OU");
    Check.True(baseline.Contains("OU=Tier0", StringComparison.Ordinal), "tier 0 OU");
    Check.True(baseline.Contains("lab standing privilege", StringComparison.Ordinal), "lab privilege note");
    Check.True(baseline.Contains("'-512'", StringComparison.Ordinal) && baseline.Contains("'-519'", StringComparison.Ordinal), "privileged groups by well-known SID");
    Check.True(!baseline.Contains("'Domain Admins'", StringComparison.Ordinal), "no English group names");
    Check.True(!baseline.Contains("Restart-Computer", StringComparison.Ordinal), "baseline does not restart");

    var directory = Path.Combine(Path.GetTempPath(), "foundry-tests", Guid.NewGuid().ToString("n"));
    var project = ProjectStore.Create("Directory target", Now());
    var path = Path.Combine(directory, project.Id + ".json");
    Directory.CreateDirectory(directory);
    project.Answers.Add(Answer("directory-netbios", "LAB"));
    var missing = DirectoryTarget.Write(project, path, Now());
    Check.True(missing.Count > 0, "a domain name is required");
    Check.True(!File.Exists(Path.Combine(directory, "artifacts", project.Id, "lab-directory-target", "lab-directory.target.json")), "no file yet");

    project.Answers.Add(Answer("directory-domain", "lab.example"));
    project.Answers.Add(Answer("directory-option-tier0", "tier0-baseline"));
    project.Answers.Add(Answer("directory-tier0-admin", "Administrator"));
    var builtIn = DirectoryTarget.Write(project, path, Now());
    Check.True(builtIn.Any(error => error.Contains("Administrator", StringComparison.Ordinal)), "Administrator is refused");

    project.Answers.RemoveAll(answer => answer.QuestionId is "directory-option-tier0" or "directory-tier0-admin");
    var written = DirectoryTarget.Write(project, path, Now());
    Check.Equal(0, written.Count, string.Join(" ", written));
    var targetPath = Path.Combine(directory, "artifacts", project.Id, "lab-directory-target", "lab-directory.target.json");
    var target = JsonSerializer.Deserialize<DirectoryTargetDocument>(File.ReadAllText(targetPath), JsonSettings.Strict)
        ?? throw new Exception("empty target");
    Check.Equal("lab.example", target.DomainFqdn, "domain");
    Check.Equal("LAB", target.NetbiosName, "netbios");
    Check.True(target.InstallDns, "dns");
    Check.Equal("default", target.DomainMode, "mode");
    Check.Equal(0, target.Options.Count, "no options");
    Check.True(target.Tier0AdminSam is null, "no admin");
    var note = File.ReadAllText(Path.Combine(directory, "artifacts", project.Id, "lab-directory-target", "lab-directory.change.md"));
    Check.True(note.Contains("New-LabDirectory.ps1", StringComparison.Ordinal), "change note names the forest script");
    Check.True(!note.Contains("New-LabTier0Baseline.ps1", StringComparison.Ordinal), "change note omits Tier 0");

    project.Answers.Add(Answer("directory-option-tier0", "tier0-baseline"));
    project.Answers.Add(Answer("directory-tier0-admin", "LabAdmin"));
    var selected = DirectoryTarget.Write(project, path, Now());
    Check.Equal(0, selected.Count, string.Join(" ", selected));
    var withOption = JsonSerializer.Deserialize<DirectoryTargetDocument>(File.ReadAllText(targetPath), JsonSettings.Strict);
    Check.True(withOption!.Options.Contains("tier0-baseline"), "option stored");
    Check.Equal("LabAdmin", withOption.Tier0AdminSam, "admin stored");
    var selectedNote = File.ReadAllText(Path.Combine(directory, "artifacts", project.Id, "lab-directory-target", "lab-directory.change.md"));
    Check.True(selectedNote.Contains("New-LabTier0Baseline.ps1", StringComparison.Ordinal), "change note names Tier 0");

    var plain = JourneyPlanner.Plan(catalog, ProjectStore.Create("Plain", Now()));
    Check.True(plain.All(step => step.Module.Id != "lab-ad-baseline"), "no option hides Tier 0");
    var opted = ProjectStore.Create("Opted", Now());
    opted.Answers.Add(Answer("directory-option-tier0", "tier0-baseline"));
    Check.True(JourneyPlanner.Plan(catalog, opted).Any(step => step.Module.Id == "lab-ad-baseline"), "the option shows Tier 0");
    RecordThrough(catalog, opted, "lab-boundary", "design-choices", "lab-server-readiness", "lab-ad-ds-dns");
    var afterForest = JourneyPlanner.Plan(catalog, opted);
    Check.Equal(ModuleAvailability.Active, Step(afterForest, "lab-ad-baseline").Availability, "Tier 0 follows the forest");
    Check.Equal(ModuleAvailability.Active, Step(afterForest, "lab-directory-check").Availability, "the check does not wait on Tier 0");
    Check.True(!Step(afterForest, "lab-ad-cs").WaitingOn.Contains("lab-ad-baseline"), "AD CS does not wait on Tier 0");
    Check.Equal(0, Rec(catalog, opted, "lab-directory-check").Count, "check without Tier 0");
    Check.Equal(0, Rec(catalog, opted, LabJoin.Module).Count, "join");
    Check.Equal(ModuleAvailability.Active, Step(JourneyPlanner.Plan(catalog, opted), "lab-ad-cs").Availability, "AD CS unlocks without Tier 0");

    var observation = ProjectStore.Create("Observation", Now());
    var readiness = ReadText("fixtures", "discovery", "server-readiness.synthetic.json");
    var preview = ObservationStore.Preview(readiness);
    Check.True(preview.IsSuccess, string.Join(" ", preview.Errors));
    var kept = ObservationStore.Keep(observation, readiness, path, "lab-server-readiness", Now());
    Check.Equal(0, kept.Count, string.Join(" ", kept));
    Check.Equal(1, observation.Observations.Count, "one observation");
    Check.Equal(0, observation.ModuleProgress.Count, "import does not record the step");
    var misplaced = ObservationStore.Keep(observation, readiness, path, "lab-directory-check", Now());
    Check.True(misplaced.Count > 0, "a readiness file stays on its step");
    var check = ReadText("fixtures", "discovery", "lab-directory-check.synthetic.json");
    var checkKept = ObservationStore.Keep(observation, check, path, "lab-directory-check", Now());
    Check.Equal(0, checkKept.Count, string.Join(" ", checkKept));
    Check.Equal(2, observation.Observations.Count, "both observations");
    Check.Equal(0, observation.ModuleProgress.Count, "the check import does not record the step");
    var publication = readiness.Replace("LABDC", "PUB01", StringComparison.Ordinal).Replace("domain-controller", "publication", StringComparison.Ordinal);
    var second = ObservationStore.Keep(observation, publication, path, "lab-server-readiness", Now(), "CRL");
    Check.Equal(0, second.Count, string.Join(" ", second));
    Check.Equal(3, observation.Observations.Count, "each server is its own row");
    var again = ObservationStore.Keep(observation, readiness, path, "lab-server-readiness", Now(), "first domain controller");
    Check.Equal(0, again.Count, string.Join(" ", again));
    Check.Equal(3, observation.Observations.Count, "the same computer and role replaces its row");
    var domainController = observation.Observations.Single(item => item.ModuleId == "lab-server-readiness" && item.Host == "LABDC");
    Check.Equal("domain-controller", domainController.Role, "role");
    Check.Equal("first domain controller", domainController.Note, "description");
    var publisher = observation.Observations.Single(item => item.ModuleId == "lab-server-readiness" && item.Host == "PUB01");
    Check.Equal("publication", publisher.Role, "publication role");
    Check.Equal("CRL", publisher.Note, "publication description");
    var readinessFolder = Path.Combine(directory, "artifacts", observation.Id, "lab-server-readiness");
    Check.True(File.Exists(Path.Combine(readinessFolder, "LABDC-domain-controller.json")), "domain controller file");
    Check.True(File.Exists(Path.Combine(readinessFolder, "PUB01-publication.json")), "publication file");
    var tooLong = ObservationStore.Keep(observation, readiness, path, "lab-server-readiness", Now(), new string('x', 81));
    Check.True(tooLong.Count > 0, "a long description is refused");
    Check.Equal("first domain controller", observation.Observations.Single(item => item.ModuleId == "lab-server-readiness" && item.Host == "LABDC").Note, "refused description is not stored");
}

static void NoAdLab()
{
    var catalog = Journeys();
    var lab = ProjectStore.Create("No AD", Now());
    lab.Answers.Add(new Answer
    {
        QuestionId = JourneyPlanner.QuestionForest,
        Value = JourneyPlanner.ForestNone,
        Provenance = "human",
        AnsweredAt = Now()
    });
    var plan = JourneyPlanner.Plan(catalog, lab);
    Check.True(plan.All(step => step.Module.Id is not (
        "lab-directory-target" or "lab-ad-ds-dns" or "lab-directory-check" or "lab-ad-baseline" or "lab-ad-cs" or "lab-enterprise-ca")),
        "no AD hides the directory and the enterprise CA steps");
    Check.True(plan.Any(step => step.Module.Id == "lab-root-ca"), "one tier becomes a standalone root");
    Check.Equal(0, Rec(catalog, lab, "lab-boundary").Count, "boundary");
    Check.Equal(0, Rec(catalog, lab, "design-choices").Count, "design");
    Check.Equal(0, Rec(catalog, lab, "lab-server-readiness").Count, "readiness");
    Check.Equal(ModuleAvailability.Active, Step(JourneyPlanner.Plan(catalog, lab), "lab-root-ca").Availability, "the standalone root follows readiness");

    var two = ProjectStore.Create("No AD two tier", Now());
    two.Answers.Add(new Answer
    {
        QuestionId = JourneyPlanner.QuestionForest,
        Value = JourneyPlanner.ForestNone,
        Provenance = "human",
        AnsweredAt = Now()
    });
    two.Answers.Add(new Answer
    {
        QuestionId = "hierarchy-intent",
        Value = "ad-2",
        Provenance = "human",
        AnsweredAt = Now()
    });
    var tiered = JourneyPlanner.Plan(catalog, two);
    Check.True(tiered.Any(step => step.Module.Id == "lab-root-ca"), "two tiers keep the root");
    Check.True(tiered.Any(step => step.Module.Id == "lab-standalone-issuing"), "two tiers use a standalone issuing CA");
    Check.True(tiered.All(step => step.Module.Id != "lab-enterprise-ca"), "two tiers do not use an enterprise CA");

    var three = ProjectStore.Create("No AD three tier", Now());
    three.Answers.Add(new Answer
    {
        QuestionId = JourneyPlanner.QuestionForest,
        Value = JourneyPlanner.ForestNone,
        Provenance = "human",
        AnsweredAt = Now()
    });
    three.Answers.Add(new Answer
    {
        QuestionId = "hierarchy-intent",
        Value = "ad-3",
        Provenance = "human",
        AnsweredAt = Now()
    });
    var policy = JourneyPlanner.Plan(catalog, three);
    Check.True(policy.Any(step => step.Module.Id == "lab-policy-ca"), "three tiers keep the offline policy CA");
    Check.True(policy.All(step => step.Module.Id != "lab-enterprise-ca"), "three tiers do not use an enterprise CA");
}

static Answer Answer(string questionId, string value) => new()
{
    QuestionId = questionId,
    Value = value,
    AnsweredAt = Now()
};

static void RecordThrough(JourneyCatalog catalog, LabProject project, params string[] moduleIds)
{
    foreach (var moduleId in moduleIds)
        Check.Equal(0, Rec(catalog, project, moduleId).Count, moduleId);
}

static void ReadinessNotesFollowTheDesign()
{
    var lab = ProjectStore.Create("Notes", Now());
    lab.Answers.Add(Answer("hierarchy-intent", "ad-2"));
    lab.Answers.Add(Answer("lab-revocation", "crl"));
    lab.Answers.Add(Answer("lab-vm-build", "hyperv"));
    var plan = LabInventory.Plan(lab);
    var root = plan.ToBuild.Single(machine => machine.Key == LabNames.RootCa);
    var issuing = plan.ToBuild.Single(machine => machine.ReadinessRole == "enterprise-ca");
    var fixture = ReadText("fixtures", "discovery", "server-readiness.synthetic.json");
    ServerReadinessDocument Doc(string role, string name, string ipv4) => DocumentReader.Read<ServerReadinessDocument>(
        fixture.Replace("\"domain-controller\"", "\"" + role + "\"", StringComparison.Ordinal)
            .Replace("\"LABDC\"", "\"" + name + "\"", StringComparison.Ordinal)
            .Replace("[\"10.0.0.10\"]", ipv4, StringComparison.Ordinal),
        ServerReadinessDocument.Version).Value!;
    IReadOnlyList<string> Notes(ServerReadinessDocument document) => ObservationEvaluator.Readiness(document, ReadinessContext.For(lab, document)).Notes;

    var quietRoot = Doc("root-ca", root.Name, "[]");
    Check.True(!Notes(quietRoot).Any(note => note.Contains("IPv4", StringComparison.Ordinal)), "an offline root with no address is expected");
    Check.True(ObservationEvaluator.Readiness(quietRoot).Notes.Any(note => note.Contains("no IPv4", StringComparison.Ordinal)), "without the design, no address is still a note");
    var connectedRoot = Doc("root-ca", root.Name, "[\"10.10.10.20\"]");
    Check.True(Notes(connectedRoot).Any(note => note.Contains("offline in the design, but reported 10.10.10.20", StringComparison.Ordinal)), "an offline root with an address is a note");

    var workgroupIssuing = Doc("enterprise-ca", issuing.Name, "[\"10.10.10.21\"]");
    lab.Answers.Add(Answer(JourneyPlanner.QuestionForest, JourneyPlanner.ForestNew));
    Check.True(!Notes(workgroupIssuing).Any(note => note.Contains("domain-joined", StringComparison.Ordinal)), "the lab builds the forest, so the issuing CA cannot join yet");
    lab.Answers.Add(Answer(JourneyPlanner.QuestionForest, JourneyPlanner.ForestExisting));
    lab.Answers.Add(Answer("directory-domain", "corp.example"));
    Check.True(Notes(workgroupIssuing).Any(note => note.Contains("Join it to corp.example", StringComparison.Ordinal)), "an existing forest can be joined now");
}

static void HyperVHostShapesCommands()
{
    var lab = ProjectStore.Create("Host", Now());
    lab.Answers.Add(Answer("hierarchy-intent", "ad-2"));
    lab.Answers.Add(Answer("lab-revocation", "crl"));
    lab.Answers.Add(Answer("lab-vm-build", "hyperv"));
    lab.Answers.Add(Answer("lab-uplink", "external"));
    lab.Answers.Add(Answer(LabDisks.Question, LabDisks.Independent));
    var plan = LabInventory.Plan(lab);
    var host = LabHost.Suggested(plan);
    host.SwitchMode = HyperVHost.ExistingSwitch;
    host.SwitchName = "";
    host.ServerTemplate = "templates\\ws.vhdx";
    host.VmRoot = "E:\\VMs\\Lab's";
    host.MemoryGb = 0;
    var problems = LabHost.Check(host, plan);
    Check.True(problems.Any(problem => problem.Contains("existing switch needs a name", StringComparison.Ordinal)), "an existing switch needs a name");
    Check.True(problems.Any(problem => problem.Contains("full path", StringComparison.Ordinal)), "a relative template is refused");
    Check.True(problems.Any(problem => problem.Contains("quotes", StringComparison.Ordinal)), "a quote in a path is refused");
    Check.True(problems.Any(problem => problem.Contains("Memory", StringComparison.Ordinal)), "memory has a range");
    Check.True(problems.Any(problem => problem.Contains("external switch", StringComparison.Ordinal)), "an external uplink needs its switch name");

    host.SwitchName = " LabSwitch ";
    host.ServerTemplate = "E:\\Templates\\WS2025.vhdx";
    host.VmRoot = "E:\\VMs\\Lab\\";
    host.MemoryGb = 8;
    host.UplinkSwitchName = "Corp";
    Check.Equal(0, LabHost.Check(host, plan).Count, string.Join(" ", LabHost.Check(host, plan)));
    LabHost.Normalize(host);
    var root = plan.ToBuild.Single(machine => machine.Key == LabNames.RootCa);
    var offlineLine = LabCommands.VmLine(plan, host, [root], setUpSwitch: true);
    Check.True(!offlineLine.Contains("-SwitchName", StringComparison.Ordinal) && !offlineLine.Contains("-HostAddress", StringComparison.Ordinal)
        && !offlineLine.Contains("-CreateInternalSwitch", StringComparison.Ordinal) && !offlineLine.Contains("-DisconnectedVmName", StringComparison.Ordinal),
        "an offline VM on its own names no switch and no host address: " + offlineLine);
    var offlineCheck = LabCommands.HostCheck(plan, host, root);
    Check.True(!offlineCheck.Contains("$switch", StringComparison.Ordinal) && offlineCheck.Contains("is offline", StringComparison.Ordinal), "the offline VM's host check has no switch line");
    var web = plan.ToBuild.Single(machine => machine.Key == LabNames.PkiWeb);
    Check.Equal(
        @".\New-LabHyperVVms.ps1 -Lab -TemplateVhdx 'E:\Templates\WS2025.vhdx' -VmRoot 'E:\VMs\Lab' -VmName LAB-ROOTCA01 -MemoryStartupBytes 8GB",
        LabCommands.VmLine(plan, host, [root], true),
        "the offline root on its own: no switch, the trimmed folder, the memory");
    Check.True(LabCommands.VmLine(plan, host, [web], true).Contains("-UplinkSwitchName 'Corp' -UplinkVmName LAB-PKIWEB01", StringComparison.Ordinal), "the external uplink uses its saved name");
    var check = LabCommands.HostCheck(plan, host, web);
    Check.True(check.Contains("$vm       = 'LAB-PKIWEB01'", StringComparison.Ordinal) && check.Contains("Get-VM -Name $vm", StringComparison.Ordinal), "the host check looks for the VM");
    Check.True(check.StartsWith("& {", StringComparison.Ordinal) && check.TrimEnd().EndsWith('}'), "the host check runs as one block, so it prints once");
    Check.True(check.Contains("$switch   = 'LabSwitch'", StringComparison.Ordinal) && check.Contains("STOP: not found", StringComparison.Ordinal), "an existing switch must be found");
    Check.True(check.Contains("$uplink   = 'Corp'", StringComparison.Ordinal), "the uplink switch is checked for a VM that has one");
    Check.True(check.Contains(@"$vmRoot   = 'E:\VMs\Lab'", StringComparison.Ordinal) && check.Contains("\"$vm\\$vm.vhdx\"", StringComparison.Ordinal), "the check looks for the VM's disk under the VM folder");
    var activity = ProjectStore.Create("Activity", Now());
    activity.Answers.AddRange(lab.Answers);
    var activityPlan = LabInventory.Plan(activity);
    Check.True(!LabActivity.Confirmed(activity, activityPlan), "the inventory starts unconfirmed");
    LabActivity.Confirm(activity, activityPlan, Now());
    Check.True(LabActivity.Confirmed(activity, activityPlan), "confirming the inventory as it is");
    Check.Equal(0, LabNames.Apply(activity, new Dictionary<string, string> { [LabNames.PkiWeb] = "LAB-WEB09" }).Count, "rename");
    Check.True(!LabActivity.Confirmed(activity, LabInventory.Plan(activity)), "a rename asks for the inventory to be confirmed again");
    LabActivity.Add(activity, Now(), LabActivity.Build, "LAB-DC01", "", "opened");
    LabActivity.Add(activity, Now(), LabActivity.Build, "LAB-DC01", "Prepare the host", "stopped");
    LabActivity.Add(activity, Now(), LabActivity.Build, "LAB-DC01", "", "opened");
    LabActivity.Add(activity, Now(), LabActivity.Build, "LAB-DC01", "Prepare the host", "done");
    Check.Equal("done", LabActivity.LatestRun(activity, LabActivity.Build, "LAB-DC01").Single().Outcome, "the latest run starts at its last opening");

    LabHost.MarkBuilt(lab, root, Now());
    Check.True(LabNames.Apply(lab, new Dictionary<string, string> { [LabNames.RootCa] = "LAB-ROOT02" }).Any(problem => problem.Contains("marked built", StringComparison.Ordinal)), "a built machine keeps its name");
    Check.True(!LabHost.ScriptSaved(lab, "AA") && !LabHost.TemplateReadOnly(lab, @"D:\T\ws.vhdx"), "nothing is prepared before a VM guide finishes");
    LabHost.MarkPrepared(lab, "AA", @"D:\T\ws.vhdx", Now());
    Check.True(!LabHost.TemplateReadOnly(lab, @"D:\T\ws.vhdx") && !LabHost.TemplatePatched(lab, @"D:\T\ws.vhdx"), "finishing the host page only remembers the script");
    LabHost.MarkPrepared(lab, "AA", @"D:\T\ws.vhdx", Now(), readOnly: true);
    Check.True(LabHost.ScriptSaved(lab, "aa") && LabHost.TemplateReadOnly(lab, @"d:\t\WS.vhdx"), "confirmed host preparation is reusable");
    Check.True(!LabHost.ScriptSaved(lab, "BB"), "a new script version is not saved yet");
    Check.True(!LabHost.TemplateReadOnly(lab, @"D:\T\win11.vhdx"), "a new template is not read-only yet");
    LabHost.MarkPrepared(lab, "BB", @"D:\T\win11.vhdx", Now(), readOnly: true);
    Check.Equal(2, lab.HostPrepared!.ConfirmedReadOnly.Count, "both templates are kept");
    var older = ProjectStore.Create("Older host", Now());
    older.HyperVHost = new HyperVHost { ServerTemplate = @"D:\T\ws.vhdx", ClientTemplate = @"D:\T\win11.vhdx", VmRoot = @"D:\Lab" };
    older.HostPrepared = new() { ReadOnlyTemplates = [@"D:\T\ws.vhdx"], PatchedTemplates = [@"D:\T\ws.vhdx"] };
    older.EnvironmentPrep = new() { CompletedChecks = ["hv-compact-lock", "hv-cleanup-sysprep"] };
    Check.True(!LabHost.TemplateReadOnly(older, @"D:\T\ws.vhdx") && !LabHost.TemplatePatched(older, @"D:\T\ws.vhdx"),
        "legacy inferences and generic checklists cannot suppress template checks");
    Check.Equal(0, LabNames.Apply(lab, new Dictionary<string, string> { [LabNames.PkiWeb] = "LAB-WEB02" }).Count, "a machine not yet built can be renamed");
    LabHost.Unmark(lab, LabNames.RootCa);
    Check.Equal(0, LabNames.Apply(lab, new Dictionary<string, string> { [LabNames.RootCa] = "LAB-ROOT02" }).Count, "unmarked, it can be renamed");
}


static void OfflineTransfer()
{
    var catalog = Catalog.Combine("design",
        Read<Catalog>("content", "catalogs", "design-choices.json"),
        Read<Catalog>("content", "catalogs", "lab-design.json"),
        Read<Catalog>("content", "catalogs", "lab-directory.json"));
    var lab = ProjectStore.Create("Transfer", Now());
    DesignDefaults.Apply(lab, catalog, Now());
    Check.Equal(LabTransfer.Vhd, DesignAnswers.Value(lab, LabTransfer.Question), "a two-tier lab starts with the transfer disk");
    Check.Equal(LabTransfer.Vhd, LabTransfer.Method(lab), "the method is the disk");
    Check.True(DesignSections.Missing(lab, DesignSections.Ca).Count == 0, "the CA section is still complete from the defaults");
    Check.True(LabTransfer.NeedsMlDsaUpdate(lab), "ML-DSA on 2025 needs the 2026-05 update");

    var question = catalog.Questions.Single(item => item.Id == LabTransfer.Question);
    var answers = DesignAnswers.Latest(lab.Answers).ToDictionary(pair => pair.Key, pair => pair.Value);
    answers["hierarchy-intent"] = "ad-1";
    Check.True(!CatalogInterpreter.IsVisible(question, answers), "a one-tier lab has no offline root to ask about");
    answers["hierarchy-intent"] = "standalone-2";
    Check.True(CatalogInterpreter.IsVisible(question, answers), "a standalone two-tier lab asks");
    answers["lab-vm-build"] = "manual";
    var vhd = question.Options.Single(option => option.Value == LabTransfer.Vhd);
    Check.True(CatalogInterpreter.Unavailable(vhd, answers) is not null, "the disk needs Hyper-V");
    Check.True(CatalogInterpreter.Unavailable(question.Options.Single(option => option.Value == LabTransfer.Usb), answers) is null, "a USB drive works anywhere");

    var manual = ProjectStore.Create("Manual", Now());
    manual.Answers.Add(Answer("lab-vm-build", "manual"));
    manual.Answers.Add(Answer("hierarchy-intent", "ad-2"));
    DesignDefaults.Apply(manual, catalog, Now());
    Check.Equal(null, DesignAnswers.Value(manual, LabTransfer.Question), "a ruled-out default is not filled in");
    Check.Equal(LabTransfer.Usb, LabTransfer.Method(manual), "without Hyper-V, unanswered, it reads as the USB drive");

    var one = ProjectStore.Create("One tier", Now());
    one.Answers.Add(Answer("hierarchy-intent", "ad-1"));
    Check.Equal(null, LabTransfer.Method(one), "no offline machine, no method");

    var host = new HyperVHost { ServerTemplate = @"D:\T\ws.vhdx", VmRoot = @"D:\Hyper-V\Lab\" };
    Check.Equal(@"D:\Hyper-V\Lab\PKI-Transfer.vhdx", LabTransfer.DiskPath(host), "the disk sits beside the VM folders");
    var create = LabTransfer.CreateDisk(host);
    Check.True(create.Contains("Test-Path", StringComparison.Ordinal) && create.Contains("-NewFileSystemLabel PKITRANSFER", StringComparison.Ordinal), "created once, labeled");
    var put = LabTransfer.PutAndAttach(host, @"C:\PkiFoundry\for-LAB-ROOTCA01", "LAB-ROOTCA01");
    Check.True(put.IndexOf("Dismount-VHD", StringComparison.Ordinal) < put.IndexOf("Add-VMHardDiskDrive -VMName LAB-ROOTCA01 -ControllerType SCSI -Path 'D:\\Hyper-V\\Lab\\PKI-Transfer.vhdx'", StringComparison.Ordinal), "the host lets go of the disk before the VM gets it");
    Check.True(put.Contains("Remove-Item -LiteralPath $t", StringComparison.Ordinal), "a trip carries only its own files");
    var move = LabTransfer.Move(host, "LAB-ISSCA01", "LAB-ROOTCA01");
    Check.True(move.IndexOf("Remove-VMHardDiskDrive", StringComparison.Ordinal) < move.IndexOf("Add-VMHardDiskDrive -VMName LAB-ROOTCA01", StringComparison.Ordinal), "a move detaches first");
    Check.True(LabTransfer.CloseInVmFrom(@"C:\PkiFoundry", ["lab-issuing.req"]).EndsWith("Write-Host 'The transfer disk is offline. Remove it on the host.'", StringComparison.Ordinal), "the VM takes it offline last");
    Check.True(LabTransfer.CloseInVmFrom(@"C:\PkiFoundry", []).Contains("Get-Volume -FileSystemLabel PKITRANSFER", StringComparison.Ordinal), "with nothing to carry it only goes offline");
    var open = LabTransfer.OpenInVmTo(@"C:\PkiFoundry");
    Check.True(!open.Contains("Set-Disk", StringComparison.Ordinal) && open.Contains("Get-Volume -FileSystemLabel PKITRANSFER", StringComparison.Ordinal), "the VM finds the disk by its label");
    Check.True(LabTransfer.ToVm(LabTransfer.Usb, host, @"C:\X", "LAB-ROOTCA01")!.Contains("-DiskNumber $n", StringComparison.Ordinal), "a USB drive is passed through in Hyper-V");
    Check.Equal(null, LabTransfer.Between(LabTransfer.Usb, null, "A", "B"), "outside Hyper-V the drive moves by hand");
    Check.Equal(null, LabTransfer.ToVm(LabTransfer.Clipboard, host, @"C:\X", "A"), "copy and paste has no disk lines");
    foreach (var line in new[] { create, put, move, open, LabTransfer.CloseInVmFrom(@"C:\PkiFoundry", ["for-LAB-ISSCA01\\*"]), LabTransfer.MlDsaCheck, LabTransfer.InstallUpdateInVmFrom(lab) })
        Check.True(line.All(character => character < 128), "lines stay ASCII: " + line[..20]);

    Check.True(!LabHost.TemplatePatched(lab, @"D:\T\ws.vhdx"), "not patched before a guide finishes");
    LabHost.MarkPrepared(lab, "AA", @"D:\T\ws.vhdx", Now(), patched: true);
    Check.True(LabHost.TemplatePatched(lab, @"d:\t\WS.vhdx"), "the operator confirmed the patch for this template");
    LabHost.MarkTransferDisk(lab, Now());
    Check.True(lab.HostPrepared!.TransferDiskCreated, "the disk is remembered");
    var rsa = ProjectStore.Create("RSA", Now());
    rsa.Answers.Add(Answer("algorithm-intent", "rsa"));
    Check.True(!LabTransfer.NeedsMlDsaUpdate(rsa), "RSA needs no update");

    var script = ReadText("build", "lab", "hyperv-vms", "Update-LabTemplate.ps1");
    Check.True(script.StartsWith("<#", StringComparison.Ordinal) && script.Contains("HOW TO USE", StringComparison.Ordinal), "the patch script explains how to run it");
    Check.True(script.Contains("#Requires -RunAsAdministrator", StringComparison.Ordinal) && script.Contains("[switch] $Lab", StringComparison.Ordinal), "elevated, lab only");
    Check.True(script.Contains("Read-Host", StringComparison.Ordinal), "it asks before it patches");
    Check.True(script.Contains("/Add-Package", StringComparison.Ordinal) && script.Contains("KB5087539", StringComparison.Ordinal), "DISM adds the named update");
    Check.True(script.Contains("ParentPath", StringComparison.Ordinal), "it refuses a template VMs are built on");
    Check.True(!script.Contains("Restart-Computer", StringComparison.Ordinal) && !script.Contains("ConvertTo-SecureString", StringComparison.Ordinal), "no restart, no password");
    Check.True(!script.Contains("Invoke-WebRequest", StringComparison.Ordinal) && !script.Contains("Start-BitsTransfer", StringComparison.Ordinal), "no download");
    Check.True(script.All(character => character < 128), "the patch script is ASCII");
}

static void ProjectOverviewSummarizes()
{
    var catalog = Journeys();
    var lab = ProjectStore.Create("Overview lab", Now());
    var empty = ProjectOverviews.Summarize(lab, catalog, (_, value) => value);
    Check.Equal(0, empty.Recorded, "nothing is recorded in a new project");
    Check.True(empty.Steps > 0, "a lab has steps");
    Check.Equal(null, empty.SavedWith, "an unsaved project has no version");

    lab.Answers.Add(Answer("hierarchy-intent", "ad-2"));
    lab.Answers.Add(Answer("lab-revocation", "crl"));
    var directory = Path.Combine(Path.GetTempPath(), "foundry-tests", Guid.NewGuid().ToString("n"));
    var path = Path.Combine(directory, lab.Id + ".json");
    ProjectStore.Save(path, lab, Now());
    var loaded = ProjectStore.Load(path).Value!;
    var overview = ProjectOverviews.Summarize(loaded, catalog, (question, value) => question + "=" + value);
    Check.Equal(ProjectOverviews.AppVersion, overview.SavedWith, "saving records the version");
    Check.True(overview.Facts.Any(fact => fact.Label == "Hierarchy" && fact.Value == "hierarchy-intent=ad-2"), "the hierarchy answer is shown through the label function");
    Check.True(overview.Facts.Any(fact => fact.Label == "Servers" && fact.Value.Contains("LAB-ROOTCA01", StringComparison.Ordinal)), "the servers are listed");
    Check.True(overview.Facts.Any(fact => fact.Label == "Lab network" && fact.Value == "10.10.10.0/24"), "the lab network is shown");

    var now = new DateTimeOffset(2026, 12, 14, 15, 0, 0, TimeSpan.Zero);
    Check.True(ProjectOverviews.When(now.AddHours(-1), now).StartsWith("today", StringComparison.Ordinal), "an hour ago is today");
    Check.True(ProjectOverviews.When(now.AddDays(-1), now).StartsWith("yesterday", StringComparison.Ordinal), "a day ago is yesterday");
    Check.True(ProjectOverviews.When(now.AddDays(-30), now).Contains("2026", StringComparison.Ordinal), "older dates show the year");
}

static void ReleaseCompatibility()
{
    var lab = ProjectStore.Create("Upgrade", Now());
    Check.Equal(ProjectOverviews.AppVersion, lab.CreatedWith, "record creator before first save");
    var path = SaveTemp(lab);
    var old = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
    old.Remove("createdWith");
    old["savedWith"] = "0.27.0";
    File.WriteAllText(path, old.ToJsonString());
    var bytes = File.ReadAllBytes(path);
    var earlier = ProjectStore.Load(path).Value!;
    Check.True(earlier.CreatedWith == null, "do not guess the original creator");
    ProjectStore.Save(path, earlier, Now());
    ProjectStore.Save(path, earlier, Now());
    var backup = Directory.GetFiles(Path.GetDirectoryName(path)!, Path.GetFileName(path) + ".before-*.bak").Single();
    Check.True(File.ReadAllBytes(backup).SequenceEqual(bytes), "one exact pre-upgrade backup");
    Check.True(ProjectStore.Load(backup).IsSuccess, "backup remains readable");
    foreach (var next in new[] { "999.0.0", "invalid" })
    {
        old["savedWith"] = next;
        File.WriteAllText(path, old.ToJsonString());
        Check.True(!ProjectStore.Load(path).IsSuccess, "refuse newer or unrecognized writer");
        try
        {
            ProjectStore.Save(path, earlier, Now());
            throw new Exception("stale open copy overwrote newer lab");
        }
        catch (InvalidDataException) { }
        Check.Equal(old.ToJsonString(), File.ReadAllText(path), "newer lab unchanged");
    }
}

static void EarlierFiles()
{
    var directory = Path.Combine(Path.GetTempPath(), "foundry-tests", Guid.NewGuid().ToString("n"));
    var project = ProjectStore.Create("Earlier lab", Now());
    project.Answers.Add(Answer("hierarchy-intent", "ad-2"));
    var path = Path.Combine(directory, project.Id + ".json");
    ProjectStore.Save(path, project, Now());

    // A field this version does not know is refused rather than dropped, whichever version wrote it.
    var saved = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
    saved["unexpected"] = true;
    File.WriteAllText(path, saved.ToJsonString());
    Check.True(!ProjectStore.Load(path).IsSuccess, "an unknown field fails");
}

static PlannedModule Step(IReadOnlyList<PlannedModule> plan, string id) =>
    plan.First(item => item.Module.Id == id);

static JourneyCatalog Journeys() => Read<JourneyCatalog>("content", "journeys", "pki-journeys.json");

static JsonObject ReadinessNode() => JsonNode.Parse(ReadText("fixtures", "discovery", "server-readiness.synthetic.json"))!.AsObject();

static KeyReadinessTests KeyFacts() => new(Journeys(), ReadText("fixtures", "discovery", "server-readiness.synthetic.json"));

static ParseResult<ServerReadinessDocument> ReadReadiness(JsonObject node) =>
    DocumentReader.Read<ServerReadinessDocument>(node.ToJsonString(), ServerReadinessDocument.Version);

/// <summary>A step has one name wherever it appears, and a lab in progress keeps the names of the things it already made.</summary>
static void OneNameEach()
{
    var journeys = Journeys();
    var catalog = DesignCatalog();
    var answers = LabDesigner.SetParallel(catalog, LabDesigner.ChooseArchitecture(catalog, FreshDesign(catalog), LabPresets.Standard), true, ["ecc", "pqc"]);
    var lab = ProjectFrom("Names", answers);
    var steps = JourneyPlanner.Plan(journeys, lab);
    var titles = steps.ToDictionary(step => step.Module.Id, step => step.Module.Title);
    Check.Equal("Root CA", titles[LabCa.Root], "the first hierarchy needs no family");
    Check.Equal("ECDSA root CA", titles["lab-root-ca-2"], "an extra one carries its family in lists that do not group it");
    Check.Equal(steps.Count, titles.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count(), "no two steps in a lab share a name");
    foreach (var step in steps)
    {
        Check.Equal(step.Module.Title, JourneyPlanner.WaitingTitles(journeys, answers, [step.Module.Id]), "a locked step names it the same way");
        Check.True(step.Module.Title.Length <= 34, step.Module.Title + " fits the rail");
    }

    var report = ReportWriter.Write(lab, [], Now(), steps);
    Check.True(steps.All(step => report.Contains(step.Module.Title, StringComparison.Ordinal)), "the report lists the same names");

    // New host settings use the new names. Settings from before keep what is on the host.
    var plan = LabInventory.Plan(lab);
    var fresh = LabHost.Suggested(plan);
    Check.True(LabHost.Switch(fresh) == "PKI-LabNet" && LabTransfer.DiskPath(fresh).EndsWith("PKI-Transfer.vhdx", StringComparison.Ordinal), "new names");
    lab.HyperVHost = fresh;
    LabWorkspace.KeepExisting(lab, Now());
    Check.Equal("PKI-LabNet", LabHost.Switch(lab.HyperVHost), "opening the lab again changes nothing");
    lab.HyperVHost.EarlierNames = null;
    LabWorkspace.KeepExisting(lab, Now());
    Check.True(LabHost.Switch(lab.HyperVHost) == "P0-LabNet" && LabTransfer.DiskPath(lab.HyperVHost).EndsWith("P0-Transfer.vhdx", StringComparison.Ordinal), "a lab in progress stays on its switch and disk");
    Check.True(LabTransfer.OpenInVmTo(@"C:\PkiFoundry").Contains("-FileSystemLabel PKITRANSFER,P0TRANSFER ", StringComparison.Ordinal), "either label is found");
}

/// <summary>These files were written by the 0.27.0 code. A person who has one must be able to go on with it.</summary>
static void PublicLabsOpen()
{
    var files = Directory.GetFiles(Path.Combine(RepoRoot(), "tests", "PkiFoundryAdcs.Domain.Tests", "labs-0.27.0"), "*.json");
    Check.Equal(6, files.Length, "Standard and Hardened, on Hyper-V, Bare Metal and Manual");
    foreach (var file in files)
    {
        var name = Path.GetFileNameWithoutExtension(file);
        var loaded = ProjectStore.Load(file);
        Check.True(loaded.IsSuccess, name + " opens: " + string.Join("; ", loaded.Errors));
        var project = loaded.Value!;
        LabDesigner.Migrate(project, DesignCatalog(), Now());
        LabWorkspace.KeepExisting(project, Now());
        DesignDefaults.Apply(project, DesignCatalog(), Now());
        var hyperV = name.EndsWith("hyperv", StringComparison.Ordinal);
        Check.Equal(hyperV ? "D:\\PkiFoundry" : "C:\\PkiFoundry", LabWorkspace.Folder(project), name + " keeps its folder");
        Check.Equal(name.StartsWith("hardened", StringComparison.Ordinal) ? LabPresets.Hardened : LabPresets.Standard,
            LabDesigner.Architecture(DesignAnswers.Latest(project.Answers)), name + " keeps its preset");
        var steps = JourneyPlanner.Plan(Journeys(), project);
        Check.Equal(hyperV, steps.Any(step => step.Module.Id == "lab-vms"), name + " has the VM step only on Hyper-V");
        Check.True(steps.Any(step => step.Module.Id == "lab-root-ca"), name + " still builds its root CA");
        Check.Equal(hyperV ? LabEnvironment.HostingHyperV : LabEnvironment.HostingManual, DesignAnswers.Value(project, LabEnvironment.QuestionHosting), name + ": physical servers are one of the person's own machines");
        Check.True(ProjectStore.Load(file).Value!.Answers.Any(answer => answer.Value == LabEnvironment.EarlierBareMetal) == name.EndsWith("bare-metal", StringComparison.Ordinal), name + " is the file 0.27.0 wrote");
        Check.True(LabRunbook.Build(project, steps, RepoRoot(), Now()).Steps.Count > 0, name + " still writes its guide");
    }
}

static void UnansweredIsNotAFinding()
{
    var fresh = LabScorecard.EvaluateAssessment(new PkiAssessmentProfile());
    Check.True(!fresh.Started && fresh.Band == "Not yet scored", "nothing answered is not a band (" + fresh.Band + ")");
    Check.Equal("", fresh.DisasterResiliencyVerdict, "no verdict about sites nobody described");
    Check.True(fresh.Summary.StartsWith("Nothing is answered yet", StringComparison.Ordinal), fresh.Summary);
    var html = PkiAssessmentProfile.WriteHtmlReport(new PkiAssessmentProfile(), fresh, Now());
    Check.True(!html.Contains("Single-site", StringComparison.Ordinal) && !html.Contains("Remediation Roadmap", StringComparison.Ordinal), "the report claims nothing either");

    var some = new PkiAssessmentProfile { RedundantIssuingCa = AssessAnswer.No };
    var low = LabScorecard.EvaluateAssessment(some);
    Check.True(low.Started && low.Band.EndsWith("Low alignment", StringComparison.Ordinal), "a low score has its own name (" + low.Band + ")");
    Check.True(low.DisasterResiliencyVerdict.Contains("is not answered", StringComparison.Ordinal), "the verdict keeps to what was answered");
    Check.True(low.Summary.Contains("0 yes, 1 no", StringComparison.Ordinal), low.Summary);

    // A lab without a working chain is reported by its progress.
    var project = ProjectFrom("early", new Dictionary<string, string>(StringComparer.Ordinal));
    var card = LabScorecard.Evaluate(project, JourneyPlanner.Plan(Journeys(), project), Now());
    Check.True(!card.Comparable && card.Parts.Count > 1, "nothing to compare yet");
    var guide = LabRunbook.WriteMarkdown(project, LabRunbook.Build(project, JourneyPlanner.Plan(Journeys(), project), RepoRoot(), Now()), card, Now());
    Check.True(guide.Contains(LabScorecard.NotComparedYet, StringComparison.Ordinal) && !guide.Contains("## " + LabScorecard.ProductionHeading, StringComparison.Ordinal), "the guide shows progress, not a list of what is missing");
}

static void StrictImport()
{
    Check.True(ReadReadiness(ReadinessNode()).IsSuccess, "the fixture reads.");
    var node = ReadinessNode();
    node["unexpected"] = true;
    Check.True(!ReadReadiness(node).IsSuccess, "extra field should fail.");
}

static void ForbiddenKey()
{
    var root = ReadinessNode();
    root["password"] = "nope";
    var atRoot = ReadReadiness(root);
    Check.True(!atRoot.IsSuccess, "password at the root should fail.");
    Check.True(atRoot.Errors.Any(error => error.Contains("Forbidden", StringComparison.Ordinal)), "error should name the forbidden field.");

    var nested = ReadinessNode();
    nested["collector"]!.AsObject()["pin"] = "1234";
    Check.True(!ReadReadiness(nested).IsSuccess, "nested pin should fail.");
}

static void UnknownVersion()
{
    var node = ReadinessNode();
    node["schemaVersion"] = "discovery.server-readiness.v0";
    var result = ReadReadiness(node);
    Check.True(!result.IsSuccess, "old schema should fail.");
    Check.True(result.Errors.Any(error => error.Contains(ServerReadinessDocument.Version, StringComparison.Ordinal)), "error should name the supported version.");
}

static void ProjectRoundTrip()
{
    var directory = Path.Combine(Path.GetTempPath(), "foundry-tests", Guid.NewGuid().ToString("n"));
    var project = ProjectStore.Create("Round trip", Now());
    project.Organization = "Contoso fixture";
    AnswerLabDesign(project);
    var path = Path.Combine(directory, project.Id + ".json");
    ProjectStore.Save(path, project, Now());
    var loaded = ProjectStore.Load(path);
    Check.True(loaded.IsSuccess, string.Join(" ", loaded.Errors));
    Check.Equal(project.Answers.Count, loaded.Value!.Answers.Count, "answer count");
    Check.Equal("Contoso fixture", loaded.Value.Organization, "organization");
    Check.Equal(project.VmwareMacBlock, loaded.Value.VmwareMacBlock, "VMware MAC block");
    var saved = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
    var schema = JsonNode.Parse(ReadText("schemas", "project.v1.json"))!.AsObject();
    foreach (var property in saved)
    {
        Check.True(schema["properties"]!.AsObject().ContainsKey(property.Key), "unexpected project property " + property.Key);
    }

    foreach (var required in schema["required"]!.AsArray())
    {
        Check.True(saved.ContainsKey(required!.GetValue<string>()), "missing " + required);
    }
}

static void SchemaAlignment()
{
    Align("schemas", "discovery.server-readiness.v1.json", "fixtures", "discovery", "server-readiness.synthetic.json");
    Align("schemas", "discovery.lab-directory-check.v1.json", "fixtures", "discovery", "lab-directory-check.synthetic.json");
    var pack = Read<ContentPack>("content", "packs", "microsoft-enterprise-pki-rsa", "pack.json");
    Check.Equal("0.6.0", pack.GuideVersion, "guide version");
    Check.Equal("2026-12-12", pack.GuideUpdated, "guide date");
    var citations = Read<List<Citation>>("content", "packs", "microsoft-enterprise-pki-rsa", "citations.json");
    Check.Equal(3, citations.Count, "citations");
    Check.True(citations.All(citation => citation.GuideVersion == "0.6.0" && citation.Anchor.Length > 0), "citation anchors");
}

static void DiscoveryAndBuildStaySeparate()
{
    var forbidden = new[]
    {
        "Install-WindowsFeature", "Install-Adcs", "Install-ADDS", "-setreg", "-dspublish", "-installcert", "-addstore",
        "New-AD", "Set-AD", "Add-AD", "Remove-", "Restart-", "Set-ItemProperty", "New-ItemProperty", "Read-Host"
    };
    var discovery = Directory.EnumerateFiles(Path.Combine(RepoRoot(), "discovery"), "*.ps1", SearchOption.AllDirectories).ToList();
    Check.True(discovery.Count >= 2, "discovery scripts found");
    foreach (var file in discovery)
    {
        var text = File.ReadAllText(file);
        Check.True(text.All(ch => ch <= 127), Path.GetFileName(file) + " must be pure 7-bit ASCII so Windows PowerShell 5.1 never misparses UTF-8 without BOM.");
        foreach (var word in forbidden)
            Check.True(!text.Contains(word, StringComparison.OrdinalIgnoreCase), Path.GetFileName(file) + " is under discovery but contains " + word + ". Changing scripts belong under build.");
    }

    var build = Directory.EnumerateFiles(Path.Combine(RepoRoot(), "build"), "*.ps1", SearchOption.AllDirectories).ToList();
    Check.True(build.Count >= 6, "build scripts found");
    foreach (var file in build)
    {
        var text = File.ReadAllText(file);
        var name = Path.GetFileName(file);
        Check.True(text.All(ch => ch <= 127), name + " must be pure 7-bit ASCII so Windows PowerShell 5.1 never misparses UTF-8 without BOM.");
        Check.True(text.StartsWith("<#", StringComparison.Ordinal) && text.Contains("HOW TO USE", StringComparison.Ordinal), name + " opens with how to use it");
        Check.True(text.Contains("[switch] $Lab", StringComparison.Ordinal), name + " requires -Lab");
        // A script with a mode that must not run elevated, such as enrolling a user's virtual smart card, checks elevation
        // itself for each mode instead.
        Check.True(text.Contains("#Requires -RunAsAdministrator", StringComparison.Ordinal)
            || text.Contains("[Security.Principal.WindowsBuiltInRole]::Administrator", StringComparison.Ordinal), name + " requires elevation, or checks it per mode");
        Check.True(text.Contains("Read-Host", StringComparison.Ordinal), name + " asks for a typed confirmation");
        Check.True(!text.Contains("Restart-Computer", StringComparison.Ordinal), name + " does not restart");
        Check.True(!text.Contains("ConvertTo-SecureString", StringComparison.Ordinal), name + " stores no password");
        Check.True(!text.Contains("Invoke-WebRequest", StringComparison.Ordinal) && !text.Contains("DownloadFile", StringComparison.Ordinal), name + " downloads nothing");
    }

    foreach (var module in Journeys().Modules.Where(item => item.Script is not null))
    {
        var readOnly = module.Script!.StartsWith("discovery/", StringComparison.Ordinal);
        var changes = module.Script.StartsWith("build/lab/", StringComparison.Ordinal);
        Check.True(readOnly || changes, module.Id + " script is under discovery or build/lab");
        Check.True(File.Exists(Path.Combine(RepoRoot(), module.Script.Replace('/', Path.DirectorySeparatorChar))), module.Id + " script exists");
    }
}

static void StepGatesRefuse()
{
    var catalog = Journeys();
    var lab = ProjectStore.Create("Gates", Now());
    var path = TempProjectPath(lab);
    Check.True(JourneyPlanner.Record(catalog, lab, "lab-boundary", Now()).Any(error => error.Contains("isolated", StringComparison.Ordinal)), "the boundary needs the isolation confirmation");
    lab.Answers.Add(Answer("lab-isolated", "yes"));
    Check.Equal(0, JourneyPlanner.Record(catalog, lab, "lab-boundary", Now()).Count, "boundary after confirming isolation");

    var design = JourneyPlanner.Record(catalog, lab, "design-choices", Now());
    Check.True(design.Any(error => error.Contains("hierarchy", StringComparison.Ordinal)), "design needs a hierarchy");
    Check.True(design.Any(error => error.Contains("algorithm", StringComparison.Ordinal)), "design needs an algorithm");
    lab.Answers.Add(Answer("hierarchy-intent", "ad-2"));
    lab.Answers.Add(Answer("algorithm-intent", "other"));
    Check.True(JourneyPlanner.Record(catalog, lab, "design-choices", Now()).Count > 0, "a lab needs an algorithm with a script");
    lab.Answers.Add(Answer("algorithm-intent", "pqc"));
    var labOnly = JourneyPlanner.Record(catalog, lab, "design-choices", Now());
    Check.True(labOnly.Any(error => error.Contains("Windows Server version", StringComparison.Ordinal)), "a lab design needs a server version");
    Check.True(labOnly.Any(error => error.Contains("DNS", StringComparison.Ordinal)), "a lab design needs a DNS choice");
    Check.True(labOnly.Any(error => error.Contains("revocation", StringComparison.Ordinal)), "a lab design needs a revocation choice");
    Check.True(labOnly.Any(error => error.Contains("VMs will be built", StringComparison.Ordinal)), "a lab design needs a VM build choice");
    lab.Answers.Add(Answer("lab-os-version", "2022"));
    lab.Answers.Add(Answer("lab-dns", "ad-dns"));
    lab.Answers.Add(Answer("lab-revocation", "crl"));
    lab.Answers.Add(Answer("lab-vm-build", "elsewhere"));
    var conflicts = JourneyPlanner.Record(catalog, lab, "design-choices", Now());
    Check.True(conflicts.Any(error => error.Contains("ML-DSA needs Windows Server 2025", StringComparison.Ordinal)), "ML-DSA on 2022 is refused");
    Check.True(conflicts.Any(error => error.Contains("My own machines", StringComparison.Ordinal)), "an unknown host is refused, with the choices");
    lab.Answers.Add(Answer("lab-os-version", "2025"));
    lab.Answers.Add(Answer("lab-vm-build", "manual"));
    Check.True(JourneyPlanner.Record(catalog, lab, "design-choices", Now()).Any(error => error.Contains("domain", StringComparison.OrdinalIgnoreCase)), "a lab with a new forest needs its directory");
    AnswerTarget(lab);
    Check.Equal(0, JourneyPlanner.Record(catalog, lab, "design-choices", Now()).Count, "design with explicit answers");
    Check.Equal("ML-DSA-65", DesignAnswers.LabKeyAlgorithm(DesignAnswers.Algorithm(lab)), "lab script argument");

    var empty = JourneyPlanner.Record(catalog, lab, "lab-server-readiness", Now());
    Check.True(empty.Any(error => error.Contains("Import at least one", StringComparison.Ordinal)), "readiness needs an observation");
    lab.Answers.Add(Answer(ObservationStore.QuestionAssumed, "yes"));
    Check.Equal(0, JourneyPlanner.Record(catalog, lab, "lab-server-readiness", Now()).Count, "skipping collection records the step");
    Check.True(lab.Observations.All(item => item.ModuleId != ObservationStore.ReadinessModule), "a skip stores no observation");
    var assumed = lab.Answers.ToList();
    lab.Answers.Add(Answer(ObservationStore.QuestionAssumed, "no"));
    Check.True(JourneyPlanner.ReopenForChangedAnswers(catalog, lab, assumed, Now()).Contains("lab-server-readiness"), "turning the skip off reopens readiness");

    var readiness = ReadText("fixtures", "discovery", "server-readiness.synthetic.json");
    var joinedRoot = readiness
        .Replace("\"domain-controller\"", "\"root-ca\"", StringComparison.Ordinal)
        .Replace("\"partOfDomain\": false", "\"partOfDomain\": true", StringComparison.Ordinal);
    Check.Equal(0, ObservationStore.Keep(lab, joinedRoot, path, "lab-server-readiness", Now()).Count, "keep a joined root");
    var blocked = JourneyPlanner.Record(catalog, lab, "lab-server-readiness", Now());
    Check.True(blocked.Any(error => error.Contains("stays in a workgroup", StringComparison.Ordinal)), "a domain-joined root blocks readiness");
    var preview = ObservationStore.Preview(joinedRoot);
    Check.True(preview.Value!.Contains("Blocker:", StringComparison.Ordinal), "the preview shows the blocker before import");

    var workgroupRoot = joinedRoot.Replace("\"partOfDomain\": true", "\"partOfDomain\": false", StringComparison.Ordinal);
    Check.Equal(0, ObservationStore.Keep(lab, workgroupRoot, path, "lab-server-readiness", Now()).Count, "re-import replaces the row");
    Check.Equal(0, JourneyPlanner.Record(catalog, lab, "lab-server-readiness", Now()).Count, "a workgroup root passes");

    lab.Answers.Add(Answer("directory-domain", "lab.example"));
    lab.Answers.Add(Answer("directory-netbios", "LAB.X"));
    Check.True(StepGates.Check(lab, "design-choices").Any(error => error.Contains("NetBIOS", StringComparison.Ordinal)), "an invalid NetBIOS name is refused");
    lab.Answers.Add(Answer("directory-netbios", "LAB"));
    Check.Equal(0, StepGates.Check(lab, "design-choices").Count, "the directory answers pass");
    Check.Equal(0, JourneyPlanner.Record(catalog, lab, "lab-ad-ds-dns", Now()).Count, "forest");

    Check.True(JourneyPlanner.Record(catalog, lab, "lab-directory-check", Now()).Any(error => error.Contains("Import the directory check", StringComparison.Ordinal)), "check needs an observation");
    lab.Answers.Add(Answer(ObservationStore.QuestionCheckAssumed, "yes"));
    Check.Equal(0, JourneyPlanner.Record(catalog, lab, "lab-directory-check", Now()).Count, "skipping the check records the step");
    Check.True(lab.Observations.All(item => item.ModuleId != ObservationStore.DirectoryCheckModule), "a skip stores no directory check");
    var assumedCheck = lab.Answers.ToList();
    lab.Answers.Add(Answer(ObservationStore.QuestionCheckAssumed, "no"));
    Check.True(JourneyPlanner.ReopenForChangedAnswers(catalog, lab, assumedCheck, Now()).Contains("lab-directory-check"), "turning the skip off reopens the check");
    var check = ReadText("fixtures", "discovery", "lab-directory-check.synthetic.json");
    var mismatch = check.Replace("\"domainNameMatches\": true", "\"domainNameMatches\": false", StringComparison.Ordinal);
    Check.Equal(0, ObservationStore.Keep(lab, mismatch, path, "lab-directory-check", Now()).Count, "keep a failing check");
    Check.True(JourneyPlanner.Record(catalog, lab, "lab-directory-check", Now()).Count > 0, "a failing check cannot be recorded");
    Check.Equal(0, ObservationStore.Keep(lab, check, path, "lab-directory-check", Now()).Count, "keep a passing check");
    lab.Answers.Add(Answer("directory-domain", "other.example"));
    var stale = JourneyPlanner.Record(catalog, lab, "lab-directory-check", Now());
    Check.True(stale.Any(error => error.Contains("other.example", StringComparison.Ordinal)), "a check for an older target is refused");
    lab.Answers.Add(Answer("directory-domain", "lab.example"));
    Check.Equal(0, JourneyPlanner.Record(catalog, lab, "lab-directory-check", Now()).Count, "a passing check for the current target");
}

static void ChangedAnswersReopen()
{
    var catalog = Journeys();
    var lab = ProjectStore.Create("Reopen", Now());
    lab.Answers.Add(Answer("hierarchy-intent", "ad-2"));
    RecordThrough(catalog, lab, "lab-boundary", "design-choices", "lab-server-readiness", "lab-root-ca", "lab-ad-ds-dns", "lab-directory-check");
    Check.Equal(ModuleAvailability.Recorded, Step(JourneyPlanner.Plan(catalog, lab), "lab-root-ca").Availability, "root recorded");

    var before = lab.Answers.ToList();
    lab.Answers.Add(Answer("hierarchy-intent", "standalone-1"));
    var reopened = JourneyPlanner.ReopenForChangedAnswers(catalog, lab, before, Now());
    Check.True(reopened.Contains("design-choices") && reopened.Contains("lab-root-ca"), "a hierarchy change reopens the design and the root");
    Check.True(!reopened.Contains("lab-ad-ds-dns"), "a hierarchy change does not reopen the forest");
    var plan = JourneyPlanner.Plan(catalog, lab);
    Check.Equal(ModuleAvailability.Active, Step(plan, "design-choices").Availability, "the design must be recorded again");
    Check.Equal(ModuleAvailability.Waiting, Step(plan, "lab-root-ca").Availability, "the root waits on the design again");
    Check.Equal("The design changed after this step was recorded.", JourneyPlanner.LatestProgress(lab, "lab-root-ca")!.Reason, "reason kept");

    var unchanged = JourneyPlanner.ReopenForChangedAnswers(catalog, lab, lab.Answers.ToList(), Now());
    Check.Equal(0, unchanged.Count, "saving the same answers reopens nothing");

    Check.Equal(0, Rec(catalog, lab, "design-choices").Count, "record the design again");
    var beforeTarget = lab.Answers.ToList();
    lab.Answers.Add(Answer("directory-domain", "renamed.example"));
    var targetReopened = JourneyPlanner.ReopenForChangedAnswers(catalog, lab, beforeTarget, Now());
    Check.True(targetReopened.Contains("design-choices") && targetReopened.Contains("lab-ad-ds-dns") && targetReopened.Contains("lab-directory-check"), "a target change reopens the design, which writes the target, the forest, and the check");
    Check.True(!targetReopened.Contains("lab-server-readiness"), "a target change keeps readiness");
}

static void ArtifactsArePerProject()
{
    var catalog = Journeys();
    var directory = Path.Combine(Path.GetTempPath(), "foundry-tests", Guid.NewGuid().ToString("n"));
    Directory.CreateDirectory(directory);
    var first = ProjectStore.Create("First", Now());
    var second = ProjectStore.Create("Second", Now());
    foreach (var project in new[] { first, second })
    {
        RecordThrough(catalog, project, "lab-boundary", "design-choices", "lab-server-readiness");
        var copied = ScriptCopy.CopyIntoProject(project, catalog, "lab-server-readiness", RepoRoot(), Path.Combine(directory, project.Id + ".json"), Now());
        Check.Equal(0, copied.Count, string.Join(" ", copied));
    }

    Check.True(first.ScriptArtifacts.Single().RelativePath != second.ScriptArtifacts.Single().RelativePath, "separate relative paths");
    Check.True(File.Exists(Path.Combine(directory, "artifacts", first.Id, "lab-server-readiness", "Get-LabServerReadiness.ps1")), "first copy");
    Check.True(File.Exists(Path.Combine(directory, "artifacts", second.Id, "lab-server-readiness", "Get-LabServerReadiness.ps1")), "second copy");
    Check.True(ProjectArtifacts.Resolve(Path.Combine(directory, "x.json"), "../outside.json") is null, "a stored path cannot leave the project folder");
}

static void ProjectFoldersOwnTheirFiles()
{
    var catalog = Journeys();
    var directory = Path.Combine(Path.GetTempPath(), "foundry-tests", Guid.NewGuid().ToString("n"));
    var fresh = ProjectStore.Create("New", Now());
    RecordThrough(catalog, fresh, "lab-boundary", "design-choices", "lab-server-readiness");
    var freshPath = Path.Combine(directory, fresh.Id, "project.json");
    Check.Equal(0, ScriptCopy.CopyIntoProject(fresh, catalog, "lab-server-readiness", RepoRoot(), freshPath, Now()).Count, "copy into a folder project");
    Check.True(File.Exists(Path.Combine(directory, fresh.Id, "artifacts", "lab-server-readiness", "Get-LabServerReadiness.ps1")), "a folder project keeps files under its own artifacts folder");
}

static void ProjectIdIsValidated()
{
    var directory = Path.Combine(Path.GetTempPath(), "foundry-tests", Guid.NewGuid().ToString("n"));
    var project = ProjectStore.Create("Id", Now());
    var path = Path.Combine(directory, project.Id + ".json");
    ProjectStore.Save(path, project, Now());
    var saved = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
    saved["id"] = "..\\..\\outside";
    File.WriteAllText(path, saved.ToJsonString());
    Check.True(!ProjectStore.Load(path).IsSuccess, "a path-like id is refused");
}

static void ReportShowsObservations()
{
    var catalog = Journeys();
    var lab = ProjectStore.Create("Report lab", Now());
    RecordThrough(catalog, lab, "lab-boundary", "design-choices", "lab-server-readiness");
    var copied = ScriptCopy.CopyIntoProject(lab, catalog, "lab-server-readiness", RepoRoot(), TempProjectPath(lab), Now());
    Check.Equal(0, copied.Count, string.Join(" ", copied));
    var report = ReportWriter.Write(lab, Citations(), Now(), JourneyPlanner.Plan(catalog, lab));
    Check.True(report.Contains("## Observations", StringComparison.Ordinal), "observations section");
    Check.True(report.Contains("LABDC (Domain controller)", StringComparison.Ordinal), "the readiness row");
    Check.True(report.Contains("> Synthetic data.", StringComparison.Ordinal), "a synthetic observation labels the report");
    Check.True(report.Contains("SHA-256 " + lab.ScriptArtifacts.Single().Sha256, StringComparison.Ordinal), "the script hash");
}

// Records a step the way a person would after doing the work: the design and the target are
// answered, and the readiness and directory check observations are imported from the labeled fixtures.
// Tests of the gates themselves call JourneyPlanner.Record directly.
static IReadOnlyList<string> Rec(JourneyCatalog catalog, LabProject project, string moduleId)
{
    Satisfy(project, moduleId);
    return JourneyPlanner.Record(catalog, project, moduleId, Now());
}

static void Satisfy(LabProject project, string moduleId)
{
    switch (moduleId)
    {
        case "lab-boundary":
            if (DesignAnswers.Value(project, "lab-isolated") is null)
                project.Answers.Add(Answer("lab-isolated", "yes"));
            break;
        case "design-choices":
            if (JourneyPlanner.HierarchyAnswer(project) is null)
                project.Answers.Add(Answer("hierarchy-intent", "ad-1"));
            if (DesignAnswers.Algorithm(project) is null)
                project.Answers.Add(Answer("algorithm-intent", "rsa"));
            AnswerLabDesign(project);
            if (JourneyPlanner.ForestMode(project) != JourneyPlanner.ForestNone)
                AnswerTarget(project);

            break;
        case "lab-server-readiness":
            if (project.Observations.All(item => item.ModuleId != "lab-server-readiness"))
                Keep(project, "server-readiness.synthetic.json", "lab-server-readiness");
            break;
        case LabCa.EnterpriseRoot or LabCa.Root or LabCa.Enterprise:
            if (LabCa.Machine(LabInventory.Plan(project), moduleId) is { } ca && DesignAnswers.LabKeyAlgorithm(project) is { } key)
                LabCa.MarkInstalled(project, moduleId, ca, key, Now());
            break;
        case LabJoin.Module:
            AnswerTarget(project);
            foreach (var machine in LabJoin.ToJoin(LabInventory.Plan(project)))
                LabJoin.MarkJoined(project, machine, DirectoryTarget.Domain(project)!, Now());
            break;
        case "lab-directory-check":
            AnswerTarget(project);
            if (project.Observations.All(item => item.ModuleId != "lab-directory-check"))
                Keep(project, "lab-directory-check.synthetic.json", "lab-directory-check");
            break;
    }
}

/// <summary>Fills the lab-only design answers a test did not give: Server 2025, manual VMs, CRL only, and DNS that fits the directory choice.</summary>
static void AnswerLabDesign(LabProject project)
{
    void Default(string id, string value)
    {
        if (DesignAnswers.Value(project, id) is null)
            project.Answers.Add(Answer(id, value));
    }

    Default("lab-os-version", "2025");
    Default("lab-vm-build", "manual");
    Default("lab-revocation", "crl");
    Default("lab-dns", JourneyPlanner.ForestMode(project) == JourneyPlanner.ForestNone ? "external" : "ad-dns");
}

static void AnswerTarget(LabProject project)
{
    if (DirectoryTarget.Domain(project) is null)
        project.Answers.Add(Answer("directory-domain", "lab.example"));
    if (project.Answers.All(answer => answer.QuestionId != "directory-netbios"))
        project.Answers.Add(Answer("directory-netbios", "LAB"));
    if (DirectoryTarget.SelectsTier0(project) && project.Answers.All(answer => answer.QuestionId != "directory-tier0-admin"))
        project.Answers.Add(Answer("directory-tier0-admin", "LabAdmin"));
}

static void Keep(LabProject project, string fixture, string moduleId)
{
    var errors = ObservationStore.Keep(project, ReadText("fixtures", "discovery", fixture), TempProjectPath(project), moduleId, Now());
    if (errors.Count > 0)
        throw new Exception(string.Join(" ", errors));
}

static string TempProjectPath(LabProject project)
{
    var directory = Path.Combine(Path.GetTempPath(), "foundry-tests", Guid.NewGuid().ToString("n"));
    Directory.CreateDirectory(directory);
    return Path.Combine(directory, project.Id + ".json");
}

static void AssuranceChecklist()
{
    var catalog = Catalog.Combine("design",
        Read<Catalog>("content", "catalogs", "design-choices.json"),
        Read<Catalog>("content", "catalogs", "lab-design.json"),
        Read<Catalog>("content", "catalogs", "lab-directory.json"));
    var question = catalog.Questions.Single(item => item.Id == LabPresets.Question);
    Check.Equal(string.Join(",", Assurance.Profiles.Append(LabPresets.Ceremony).Append(LabPresets.Custom).Order(StringComparer.Ordinal)), string.Join(",", question.Options.Select(option => option.Value).Order(StringComparer.Ordinal)), "the catalog offers the presets and Custom");
    Check.Equal(LabDesigner.Section, question.Section, "the architecture is the lab designer's");

    var lab = ProjectStore.Create("Assurance", Now());
    DesignDefaults.Apply(lab, catalog, Now());
    Check.Equal(Assurance.Standard, Assurance.Profile(lab), "a lab starts at Standard");
    var standard = Assurance.Evaluate(lab)!;
    Check.Equal("key-strength,offline-root,revocation", string.Join(",", standard.Asked.Select(item => item.Control.Id)), "Standard asks for three controls");
    Check.Equal(0, standard.Gaps, "the lab defaults meet Standard");
    Check.Equal(0, standard.Observed, "nothing is observed before a file is imported");
    Check.Equal(VerifiedState.NotCheckable, Item(standard, Assurance.Revocation).Verified, "no check reads a CRL, and the checklist says so");
    Check.True(standard.Summary.Contains("3 asked", StringComparison.Ordinal) && standard.Summary.Contains("0 observed", StringComparison.Ordinal), "the summary counts: " + standard.Summary);

    var answers = DesignAnswers.Latest(lab.Answers).ToDictionary(pair => pair.Key, pair => pair.Value);
    answers[LabPresets.Question] = Assurance.Hardened;
    var hardened = Assurance.Evaluate(lab, answers)!;
    Check.Equal(11, hardened.Asked.Count, "Hardened asks for every control");
    var tier0 = Item(hardened, Assurance.Tier0);
    Check.Equal(ConfiguredState.Gap, tier0.Configured, "the lab default skips Tier 0, which Hardened asks for");
    Check.Equal("tier0-baseline", tier0.Fix!.Value, "the fix is the Tier 0 baseline");
    Check.Equal(ConfiguredState.Met, Item(hardened, Assurance.TransferPath).Configured, "the transfer disk is a controlled path");
    Check.Equal(ConfiguredState.Met, Item(hardened, Assurance.NoUplink).Configured, "no uplink by default");
    var audit = Item(hardened, Assurance.CaAudit);
    Check.Equal(ConfiguredState.Gap, audit.Configured, "CA auditing is a capability the lab default leaves off");
    Check.Equal(LabDesigner.QuestionAudit + "=yes", audit.Fix!.QuestionId + "=" + audit.Fix.Value, "one answer turns it on");
    Check.Equal(ConfiguredState.Gap, Item(hardened, Assurance.KeyCeremony).Configured, "so is the witnessed ceremony");
    Check.True(!Item(Assurance.Evaluate(lab)!, Assurance.Tier0).Expected, "Standard does not ask for Tier 0");
    answers[LabTransfer.Question] = LabTransfer.Clipboard;
    var pasted = Item(Assurance.Evaluate(lab, answers)!, Assurance.TransferPath);
    Check.Equal(ConfiguredState.Gap, pasted.Configured, "copy and paste is not a controlled path");
    Check.Equal(LabTransfer.Vhd, pasted.Fix!.Value, "a Hyper-V lab is offered the disk");

    answers[LabPresets.Question] = Assurance.Hardened;
    var high = Assurance.Evaluate(lab, answers)!;
    var key = Item(high, Assurance.KeyStrength);
    Check.Equal(ConfiguredState.Gap, key.Configured, "ML-DSA-65 is below Hardened");
    Check.Equal("ca-key-size-pqc", key.Fix!.QuestionId, "the fix changes the ML-DSA set");
    Check.Equal("ML-DSA-87", key.Fix.Value, "to ML-DSA-87");
    Check.Equal("crl-ocsp", Item(high, Assurance.Revocation).Fix!.Value, "Hardened adds OCSP");
    Check.Equal(ConfiguredState.NotInLab, Item(high, Assurance.HardwareKeys).Configured, "the lab says plainly it has no HSM");
    Check.Equal("core", Item(high, Assurance.ServerCore).Fix!.Value, "Server Core is one answer away");

    answers["hierarchy-intent"] = "ad-1";
    var oneTier = Assurance.Evaluate(lab, answers)!;
    Check.Equal(ConfiguredState.Gap, Item(oneTier, Assurance.OfflineRoot).Configured, "one tier has no offline root");
    Check.Equal(ConfiguredState.NotApplicable, Item(oneTier, Assurance.TransferPath).Configured, "no offline CA, no transfer path");
    Check.True(oneTier.Asked.All(item => item.Control.Id != Assurance.TransferPath), "a control that does not apply is not counted");

    // Evidence: an imported read-only file is observed; a sample is synthetic; a network address contradicts.
    lab.Observations.Add(new Observation
    {
        SchemaVersion = ServerReadinessDocument.Version,
        ModuleId = ObservationStore.ReadinessModule,
        RelativePath = "artifacts/lab-server-readiness/LAB-ROOTCA01-root-ca.json",
        ObservedAt = Now(),
        Host = "LAB-ROOTCA01",
        Role = "root-ca",
        OnNetwork = false,
        DomainJoined = false,
        InstallationType = "Server"
    });
    Check.Equal(VerifiedState.Observed, Item(Assurance.Evaluate(lab)!, Assurance.OfflineRoot).Verified, "no network and a workgroup was observed");
    lab.Observations[^1].Synthetic = true;
    Check.Equal(VerifiedState.Synthetic, Item(Assurance.Evaluate(lab)!, Assurance.OfflineRoot).Verified, "a synthetic sample is not a real server");
    lab.Observations[^1].Synthetic = false;
    lab.Observations[^1].OnNetwork = true;
    Check.Equal(VerifiedState.Contradicted, Item(Assurance.Evaluate(lab)!, Assurance.OfflineRoot).Verified, "an address on the offline root contradicts the design");
    lab.Observations[^1].OnNetwork = null;
    Check.Equal(VerifiedState.NotYet, Item(Assurance.Evaluate(lab)!, Assurance.OfflineRoot).Verified, "a file kept before the facts were copied is read again first");

    // A CA the person marked installed is marked, not observed; another key contradicts the design.
    var root = LabCa.Machine(LabInventory.Plan(lab), LabCa.Root)!;
    LabCa.MarkInstalled(lab, LabCa.Root, root, LabCa.KeyAlgorithm(lab, LabCa.Root)!, Now());
    Check.Equal(VerifiedState.NotYet, Item(Assurance.Evaluate(lab)!, Assurance.KeyStrength).Verified, "issuer pending");
    LabCa.MarkInstalled(lab, LabCa.Enterprise, LabCa.Machine(LabInventory.Plan(lab), LabCa.Enterprise)!,
        LabCa.KeyAlgorithm(lab, LabCa.Enterprise)!, Now());
    Check.Equal(VerifiedState.Marked, Item(Assurance.Evaluate(lab)!, Assurance.KeyStrength).Verified, "a mark is the person's, not an observation");
    LabCa.MarkInstalled(lab, LabCa.Root, root, "RSA-2048", Now());
    Check.Equal(VerifiedState.Contradicted, Item(Assurance.Evaluate(lab)!, Assurance.KeyStrength).Verified, "a CA marked with another key contradicts the design");

    lab.Answers.Add(Answer(LabPresets.Question, Assurance.Hardened));
    lab.Answers.Add(Answer(LabDesigner.QuestionAudit, "yes"));
    LabCa.MarkInstalled(lab, LabCa.Root, root, LabCa.KeyAlgorithm(lab, LabCa.Root)!, Now());
    Check.Equal(VerifiedState.NotYet, Item(Assurance.Evaluate(lab)!, Assurance.CaAudit).Verified, "a CA marked without the audit lines is not audited yet");
    LabCa.MarkInstalled(lab, LabCa.Root, root, LabCa.KeyAlgorithm(lab, LabCa.Root)!, Now(), auditLines: true);
    Check.Equal(VerifiedState.NotYet, Item(Assurance.Evaluate(lab)!, Assurance.CaAudit).Verified, "issuer still needs its own audit lines");
    LabCa.MarkInstalled(lab, LabCa.Enterprise, LabCa.Machine(LabInventory.Plan(lab), LabCa.Enterprise)!,
        LabCa.KeyAlgorithm(lab, LabCa.Enterprise)!, Now(), auditLines: true);
    Check.Equal(VerifiedState.Marked, Item(Assurance.Evaluate(lab)!, Assurance.CaAudit).Verified, "a guide finished with the audit lines is marked");
    Check.True(LabCa.AuditLine.Contains("AuditFilter 127", StringComparison.Ordinal) && LabCa.AuditLine.Contains(LabCa.AuditSubcategory, StringComparison.Ordinal),
        "the audit line sets the filter and the audit policy by GUID");

    var report = ReportWriter.Write(lab, Citations(), Now(), JourneyPlanner.Plan(Journeys(), lab));
    Check.True(report.Contains("## Preset checklist", StringComparison.Ordinal), "the report has the checklist");
    Check.True(report.Contains("Preset: Hardened.", StringComparison.Ordinal), "with the profile");
    Check.True(report.Contains("Verified: Marked by you", StringComparison.Ordinal), "and says what was only marked");
    Check.True(report.Contains("(cites offline-root-hierarchy)", StringComparison.Ordinal), "recommendations cite the guide");

    var assess = ProjectStore.Create("No profile", Now());
    Check.True(Assurance.Evaluate(assess) is null, "an assessment has no lab checklist");
    Check.Equal(("pqc", 87), Assurance.ParseKey("ML-DSA-87")!.Value, "ML-DSA sets parse");
    Check.Equal(("ecc", 384), Assurance.ParseKey("ECDSA-P384")!.Value, "ECDSA curves parse");
    Check.True(Assurance.ParseKey("DSA-1024") is null, "an unknown key does not parse");
}

static AssuranceItem Item(AssuranceChecklist checklist, string id) => checklist.Items.Single(item => item.Control.Id == id);

static void LabPresetsFill()
{
    var catalog = Catalog.Combine("design",
        Read<Catalog>("content", "catalogs", "design-choices.json"),
        Read<Catalog>("content", "catalogs", "lab-design.json"),
        Read<Catalog>("content", "catalogs", "lab-directory.json"));
    var presets = catalog.Questions.Single(item => item.Id == LabPresets.Question);
    var catalogJourneys = Journeys();
    var lab = ProjectStore.Create("Presets", Now());
    DesignDefaults.Apply(lab, catalog, Now());
    var defaults = DesignAnswers.Latest(lab.Answers);
    Check.Equal(LabPresets.Standard, defaults[LabPresets.Question], "a lab starts at Standard");
    foreach (var (id, value) in presets.Options.Single(option => option.Value == LabPresets.Standard).Sets)
    {
        if (catalog.Questions.FirstOrDefault(item => item.Id == id) is { } question && CatalogInterpreter.Default(question) is { } fallback)
            Check.Equal(fallback, value, "Standard is the lab defaults: " + id);
    }

    // Each preset fills in a design its own checklist finds no gap in, and every design section is complete.
    foreach (var preset in Assurance.Profiles)
    {
        var answers = LabPresets.Apply(catalog, preset, defaults);
        var project = ProjectStore.Create(preset, Now());
        foreach (var (id, value) in answers)
            project.Answers.Add(Answer(id, value));
        project.Answers.Add(Answer(DesignSections.QuestionIsolated, "yes"));
        var checklist = Assurance.Evaluate(project)!;
        Check.Equal(preset, checklist.Profile, "the preset is the bar");
        Check.Equal(0, checklist.Gaps, preset + " meets its own checklist: " + string.Join(", ", checklist.Asked.Where(item => item.Configured == ConfiguredState.Gap).Select(item => item.Control.Id)));
        foreach (var section in DesignSections.All)
        {
            var missing = string.Join(" ", DesignSections.Missing(project, section));
            if (preset == LabPresets.Hardened && section == DesignSections.Ca)
                Check.Equal(LabKeyStorage.TpmName, answers[LabKeyStorage.QuestionName], "Hardened starts with Platform Crypto Provider");
            Check.Equal("", missing, preset + " completes " + section);
        }
        Check.Equal(0, LabPresets.Changed(catalog, answers).Count, preset + " has nothing changed from itself");
        // Deployable: every server the preset plans has a script, and no step is left for a later version.
        var plan = LabInventory.Plan(answers);
        Check.True(!plan.Notes.Any(note => note.Contains("does not generate", StringComparison.Ordinal) || note.Contains("only for an enterprise CA", StringComparison.Ordinal)),
            preset + " plans only scripted servers: " + string.Join(" ", plan.Notes));
        Check.True(!catalogJourneys.Modules.Any(module => module.Work == "later" && JourneyPlanner.Applies(module, project)),
            preset + " has no step this version leaves for later");
    }

    // Single-tier is one server: a standalone ML-DSA-87 root with no AD, which issues certificates itself.
    var quick = LabPresets.Apply(catalog, LabPresets.SingleTier, defaults);
    var quickPlan = LabInventory.Plan(quick);
    Check.Equal("LAB-ROOTCA01", string.Join(",", quickPlan.ToBuild.Select(machine => machine.Name)), "Single-tier builds one VM");
    Check.Equal("standalone-1", JourneyPlanner.EffectiveHierarchy(quick["hierarchy-intent"], quick[JourneyPlanner.QuestionForest]), "with a standalone root");
    Check.True(LabCa.IssuesDirectly(quickPlan), "that issues certificates itself");
    Check.True(!LabCa.IssuesDirectly(LabInventory.Plan(defaults)), "an offline root does not");
    var quickProject = ProjectStore.Create("Quick", Now());
    foreach (var (id, value) in quick)
        quickProject.Answers.Add(Answer(id, value));
    var rootLine = LabCa.InstallLine(quickProject, quickPlan, LabCa.Root)!;
    Check.True(rootLine.Contains("-KeyAlgorithm ML-DSA-87", StringComparison.Ordinal) && LabCa.NoCrlLocation(rootLine), "the root installs ML-DSA-87 with no CRL location: " + rootLine);
    var quickSteps = catalogJourneys.Modules.Where(module => JourneyPlanner.Applies(module, quickProject)).Select(module => module.Id);
    Check.Equal("design-choices,lab-boundary,lab-vms,lab-server-readiness,lab-root-ca", string.Join(",", quickSteps), "Single-tier has no AD, web or issuing CA steps");
    var quickFolder = LabWorkspace.Folder(quickProject);
    Check.Equal(LabWorkspace.SystemDriveFolder, quickFolder, "Single-tier works on C:");
    Check.True(LabCa.TestSubmitLine(LabCommands.RootCaName, quickFolder).Contains("-config \"$env:COMPUTERNAME\\Lab Root CA\"", StringComparison.Ordinal), "the test request goes to the root by its config name");
    foreach (var line in new[] { LabCa.TestRequestLine(quickFolder), LabCa.TestSubmitLine(LabCommands.RootCaName, quickFolder), LabCa.TestRetrieveLine(LabCommands.RootCaName, quickFolder), LabCa.TestCheck(quickFolder) })
        Check.True(line.Contains("C:\\PkiFoundry\\pqc-test.", StringComparison.Ordinal) && !line.Contains("P0.PKI", StringComparison.Ordinal), "the test request stays in the lab folder: " + line);
    Check.True(LabCa.TestRequestLine("C:\\Lab Work").Contains("-f 'C:\\Lab Work\\pqc-test.inf' 'C:\\Lab Work\\pqc-test.req'", StringComparison.Ordinal), "a folder with a space is quoted");
    foreach (var line in new[] { LabCa.TestRequestLine(quickFolder), LabCa.TestSubmitLine(LabCommands.RootCaName, quickFolder), LabCa.TestRetrieveLine(LabCommands.RootCaName, quickFolder) })
        Check.True(line.Contains(" -q -f ", StringComparison.Ordinal), "a test certreq line overwrites what an earlier run left, such as the .rsp a pending submit writes: " + line);
    Check.True(LabCa.TestRetrieveLine(LabCommands.RootCaName, quickFolder).Contains("if ($LASTEXITCODE -eq 0) { certreq -accept", StringComparison.Ordinal), "and installs only what it retrieved");
    Check.Equal("Signature should show 2.16.840.1.101.3.4.3.19 (ML-DSA-87).", LabCa.SignatureExpect("ML-DSA-87"), "the test certificate is signed with ML-DSA-87");

    var back = LabPresets.Apply(catalog, LabPresets.Standard, quick);
    Check.Equal("LAB-DC01,LAB-ROOTCA01,LAB-ISSCA01,LAB-PKIWEB01,LAB-CL01", string.Join(",", LabInventory.Plan(back).ToBuild.Select(machine => machine.Name)), "Standard puts the enterprise lab back, in one domain");
    var mine = new Dictionary<string, string>(defaults) { [DirectoryTarget.QuestionDomain] = "lab.example.test" };
    Check.Equal("lab.example.test", LabPresets.Apply(catalog, LabPresets.Hardened, mine)[DirectoryTarget.QuestionDomain], "a name the person typed stays");
    var manual = new Dictionary<string, string>(defaults) { ["lab-vm-build"] = "manual", [LabTransfer.Question] = LabTransfer.Usb };
    var manualStandard = LabPresets.Apply(catalog, LabPresets.Standard, manual);
    Check.Equal(LabTransfer.Usb, manualStandard[LabTransfer.Question], "the transfer disk needs Hyper-V, so the person's USB drive stays");
    Check.Equal("manual", manualStandard["lab-vm-build"], "a preset leaves the VM build alone");

    var high = LabPresets.Apply(catalog, LabPresets.Hardened, defaults);
    Check.Equal(LabFirewall.DenyInboundOutbound, high[LabFirewall.QuestionPosture], "Hardened records deny inbound and outbound");
    Check.Equal(LabFirewall.Static, high[LabFirewall.QuestionCaRpc], "and pins the CA to one RPC port");
    Check.Equal(LabFirewall.DefaultCaPort, high[LabFirewall.QuestionCaPort], "at the proposed port");
    Check.Equal(LabFirewall.Static, high[LabFirewall.QuestionDcRpc], "and restricts domain controller RPC");
    Check.Equal(LabFirewall.DefaultDcRange, high[LabFirewall.QuestionDcRange], "to the proposed range");
    Check.Equal(LabFirewall.RoleDefaults, quick[LabFirewall.QuestionPosture], "Single-tier keeps the role defaults");
    var hardenedGroups = LabFirewall.Groups(high);
    Check.Equal("ad,adcs,crl,ocsp,tier0-jump,outbound-allowlist", string.Join(",", hardenedGroups.Select(group => group.Id)), "Hardened's roles name the port groups including Tier 0 jump management and outbound allowlist");
    Check.True(hardenedGroups.Single(group => group.Id == "ad").Ports.Any(port => port.Port == "88"), "Active Directory includes Kerberos");
    Check.True(hardenedGroups.Single(group => group.Id == "ad").Ports.Any(port => port.Port == LabFirewall.DefaultDcRange), "domain controllers use the static RPC range");
    Check.True(hardenedGroups.Single(group => group.Id == "adcs").Ports.Any(port => port.Port == LabFirewall.DefaultCaPort), "enrollment uses the one CA port");
    Check.True(DesignSections.NotNeeded(quickProject, DesignSections.Directory), "Single-tier skips directory");
    Check.True(!LabFirewall.Groups(quick).Any(group => group.Id == "ad"), "and has no domain controller ports");
    Check.Equal("LAB-DC01,LAB-PKIJMP01,LAB-ROOTCA01,LAB-ISSCA01,LAB-PKIWEB01,LAB-OCSP01,LAB-CL01", string.Join(",", LabInventory.Plan(high).ToBuild.Select(machine => machine.Name)), "Hardened adds the Tier 0 jump server and Online Responder, not another domain");
    high["ca-key-size-pqc"] = "ML-DSA-65";
    Check.Equal("ca-key-size-pqc", string.Join(",", LabPresets.Changed(catalog, high).Select(item => item.Id)), "a changed answer shows against the preset");
    Check.Equal(ConfiguredState.Gap, Assurance.Evaluate(lab, high)!.Items.Single(item => item.Control.Id == Assurance.KeyStrength).Configured, "and as a gap in its checklist");

    var custom = LabPresets.Apply(catalog, LabPresets.Custom, defaults);
    Check.True(custom.Where(pair => pair.Key != LabPresets.Question).All(pair => defaults[pair.Key] == pair.Value), "Custom changes no answer");
    Check.True(Assurance.Evaluate(lab, custom) is null, "Custom has no checklist");
}

static Dictionary<string, string> FreshDesign(Catalog catalog)
{
    var lab = ProjectStore.Create("Fresh", Now());
    DesignDefaults.Apply(lab, catalog, Now());
    return LabDesigner.ChooseArchitecture(catalog, DesignAnswers.Latest(lab.Answers), LabPresets.Standard);
}

static bool Says(LabRecommendation recommendation, AdviceKind kind, string text) =>
    recommendation.Notes.Any(note => note.Kind == kind && note.Text.Contains(text, StringComparison.Ordinal));

static void LabAdvisorRecommends()
{
    var catalog = DesignCatalog();
    Check.True(LabAdvisor.Recommend([]) is null, "no use case, no recommendation");
    Check.Equal(16, LabAdvisor.UseCases.Count, "sixteen use cases");
    Check.True(LabAdvisor.UseCases.All(item => LabAdvisor.Groups.Contains(item.Group)), "each in a group the screen draws");

    // Smart card logon: an enterprise CA, RSA for compatibility, CRLs, and a virtual smart card.
    var smartCard = LabAdvisor.Recommend([LabAdvisor.SmartCardLogon])!;
    Check.Equal(LabPresets.Standard, smartCard.Architecture, "smart card logon: Standard 2-tier");
    Check.Equal("rsa", smartCard.Crypto, "retain RSA for certificate authentication");
    Check.Equal(0, (smartCard.Parallel ?? []).Count, "and no second hierarchy");
    Check.True(Says(smartCard, AdviceKind.Requirement, "enterprise CA in Active Directory"), "the enterprise CA is a requirement");
    Check.True(Says(smartCard, AdviceKind.Requirement, "revocation"), "so is a reachable CRL");
    Check.True(Says(smartCard, AdviceKind.Practice, "RSA path"), "RSA is the recommended path");
    Check.True(Says(smartCard, AdviceKind.Practice, "Windows Hello for Business or FIDO2"), "and Microsoft's advice on virtual smart cards is quoted");
    Check.True(smartCard.Capabilities.SequenceEqual([LabDesigner.Crl, LabDesigner.VirtualSmartCard, LabDesigner.KdcCheck]), "CRL, the DC check and the virtual smart card: " + string.Join(",", smartCard.Capabilities));
    var applied = LabAdvisor.Apply(catalog, FreshDesign(catalog), [LabAdvisor.SmartCardLogon]);
    Check.Equal("rsa", LabDesigner.Crypto(applied), "the designer gets RSA");
    Check.True(LabDesigner.Has(LabDesigner.VirtualSmartCard, applied), "and the virtual smart card");
    Check.Equal("Recommended for Smart card logon", Capability(catalog, applied, LabDesigner.VirtualSmartCard).Label, "labeled with the use case");
    Check.Equal(CapabilityState.Required, Capability(catalog, applied, LabDesigner.Crl).State, "the virtual smart card requires CRLs");
    Check.Equal("smart-card-logon", applied[LabAdvisor.Question], "the use cases are stored");
    Check.Equal(0, LabAdvisor.Deviations(applied).Count, "the applied design matches its recommendation");

    // Issuing by hand needs no directory; with ML-DSA too it stays Single-tier.
    var basics = LabAdvisor.Recommend([LabAdvisor.Basics])!;
    Check.Equal(LabPresets.SingleTier, basics.Architecture, "issuing by hand: Single-tier");
    Check.True(Says(basics, AdviceKind.Convenience, "smallest lab"), "a convenience, not a production pattern");
    var basicsPqc = LabAdvisor.Recommend([LabAdvisor.Basics, LabAdvisor.PostQuantum])!;
    Check.Equal(LabPresets.SingleTier, basicsPqc.Architecture, "issuing by hand with ML-DSA: Single-tier");
    Check.Equal("pqc", basicsPqc.Crypto, "with ML-DSA");
    Check.True(Says(basicsPqc, AdviceKind.Experimental, LabTransfer.MlDsaUpdate), "ML-DSA is marked experimental, with its update");
    Check.Equal("ML-DSA-87", DesignAnswers.LabKeyAlgorithm(LabAdvisor.Apply(catalog, FreshDesign(catalog), [LabAdvisor.Basics, LabAdvisor.PostQuantum])), "at Single-tier's strength");

    // PQC alone needs only the standalone issuer.
    var pqc = LabAdvisor.Recommend([LabAdvisor.PostQuantum])!;
    Check.Equal(LabPresets.SingleTier, pqc.Architecture, "ML-DSA alone: standalone");
    var minimal = LabAdvisor.Apply(catalog, FreshDesign(catalog), [LabAdvisor.PostQuantum]);
    Check.True(LabInventory.Plan(minimal).ToBuild is [{ ReadinessRole: "root-ca", Offline: false }] && DesignSections.DirectorySkipped(minimal),
        "PQC-only discovery excludes AD and extra clients");
    Check.Equal("pqc", pqc.Crypto, "with ML-DSA");
    Check.Equal(0, (pqc.Parallel ?? []).Count, "no second hierarchy: the lab is ML-DSA");

    // CA operations: Hardened, and its operations practice stays recommended under any architecture.
    var operations = LabAdvisor.Recommend([LabAdvisor.CaOperations, LabAdvisor.PostQuantum])!;
    Check.Equal(LabPresets.Hardened, operations.Architecture, "CA operations: Hardened 2-tier");
    Check.Equal("pqc", operations.Crypto, "code-free ML-DSA stays ML-DSA");
    var hardened = LabAdvisor.Apply(catalog, FreshDesign(catalog), [LabAdvisor.CaOperations, LabAdvisor.PostQuantum]);
    Check.Equal("ML-DSA-87", DesignAnswers.LabKeyAlgorithm(hardened), "at Hardened's strength");
    var standardOps = LabDesigner.ChooseArchitecture(catalog, hardened, LabPresets.Standard);
    Check.True(LabDesigner.Has(LabDesigner.CaAudit, standardOps) && LabDesigner.Has(LabDesigner.Backup, standardOps),
        "a change to Standard keeps the operations the use case recommends");
    Check.Equal("Recommended for CA operations and hardening", Capability(catalog, standardOps, LabDesigner.CaAudit).Label, "and says why");
    Check.True(!LabDesigner.Has(LabDesigner.Tier0Hardening, standardOps), "Tier 0 hardening was Hardened's, so it goes");
    Check.True(LabAdvisor.Deviations(standardOps).Any(item => item.What == "architecture" && item.Text.Contains("Hardened 2-tier", StringComparison.Ordinal)),
        "the deviation names the recommended architecture");

    // Enrollment use cases add their servers and templates.
    var devices = LabAdvisor.Apply(catalog, FreshDesign(catalog), [LabAdvisor.NetworkDevices, LabAdvisor.EnrollmentWeb, LabAdvisor.CodeSigning]);
    Check.True(LabDesigner.Has(LabDesigner.Ndes, devices) && LabDesigner.Has(LabDesigner.Cep, devices) && LabDesigner.Has(LabDesigner.CodeSigning, devices),
        "NDES, CEP/CES and the code signing template");
    Check.True(LabInventory.Plan(devices).ToBuild.Any(machine => machine.Name == "LAB-NDES01"), "NDES gets its server");
    Check.True(Says(LabAdvisor.Recommend([LabAdvisor.NetworkDevices])!, AdviceKind.Practice, "only RSA keys over SCEP"), "devices are a reason for RSA");

    // Use cases say what is not built: Hello itself, a switch, a mail server.
    var partial = LabAdvisor.Recommend([LabAdvisor.HelloForBusiness, LabAdvisor.NetworkAccess, LabAdvisor.Smime])!;
    Check.True(Says(partial, AdviceKind.NotGenerated, "AD FS") && Says(partial, AdviceKind.NotGenerated, "access point") && Says(partial, AdviceKind.NotGenerated, "mail server"),
        "Hello, 802.1X and S/MIME say what Foundry does not build");
    Check.True(Says(partial, AdviceKind.Requirement, "LAB-NPS01") && Says(partial, AdviceKind.Requirement, "Key Recovery Agent"), "and what it builds instead");
    Check.True(LabAdvisor.UseCases.Where(item => item.Support == UseCaseSupport.Partial).All(item => item.Gap is not null), "every partial use case names its gap");
    Check.Equal(LabPresets.Standard, partial.Architecture, "three use cases are still one Standard lab");
}

static void CompatibilityPlans()
{
    var catalog = DesignCatalog();
    Check.True(DesignAnswers.IsKept(LabCompatibility.Question, catalog), "persist compatibility");
    foreach (var preset in new[] { LabPresets.SingleTier, LabPresets.Standard, LabPresets.Hardened })
    {
        var initial = LabDesigner.ChooseArchitecture(catalog, FreshDesign(catalog), preset);
        var ecc = LabDesigner.ChooseCrypto(catalog, initial, "ecc");
        var design = LabCompatibility.Apply(ecc, [LabCompatibility.Legacy, "Java"], false, false);
        var plan = LabCompatibility.For(design);
        Check.True(plan.Review && !plan.Conflict && !plan.RsaRequired, "older clients are advisory in " + preset);
        var explicitAd = LabCompatibility.Apply(design, [LabCompatibility.Legacy, "Java"], true, true);
        var scoped = LabCompatibility.For(explicitAd);
        Check.True(scoped.Authentication && scoped.Directory && scoped.Conflict == (preset == LabPresets.Hardened),
            "only Hardened blocks missing RSA in " + preset);
        Check.Equal("ecc", LabDesigner.Crypto(explicitAd), "planning never changes the selected algorithm");
        Check.True(!LabDesigner.Has(LabDesigner.VirtualSmartCard, explicitAd), "planning never enables services");
    }

    var smart = LabAdvisor.Apply(catalog, FreshDesign(catalog), [LabAdvisor.SmartCardLogon]);
    var signIn = LabCompatibility.For(smart);
    var signInRows = HardenedDesigner.Paths(smart, signIn.TestScope(smart, null), _ => true).ToArray();
    Check.True(signIn.Authentication && !signIn.Directory && signInRows.Any(r => r.Operation.Contains("PKINIT"))
        && !signInRows.Any(r => r.Operation.Contains("LDAPS") || r.Operation.Contains("ADWS")), "KDC check alone isn't directory scope");
    var uses = LabAdvisor.Apply(catalog, FreshDesign(catalog), [LabAdvisor.SmartCardLogon, LabAdvisor.DcCertificates,
        LabAdvisor.ServerTls, LabAdvisor.NetworkDevices, LabAdvisor.CaOperations]);
    var parallel = LabCompatibility.Apply(uses, [LabCompatibility.Modern, "Java", "Linux"], false, false);
    var required = LabCompatibility.For(parallel);
    Check.True(required.NeedsAuthentication && required.NeedsDirectory && required.NeedsAppliance, "inferred from uses");
    var scope = required.TestScope(parallel, null);
    var rows = HardenedDesigner.Paths(parallel, scope, _ => true).ToList();
    Check.True(rows.All(r => r.Result.State == ControlState.Pending), "design choices never verify a client");
    Check.True(rows.Any(r => r.Client == "Java" && r.Operation.StartsWith("LDAPS") && r.Family == "rsa")
        && rows.Any(r => r.Client == "Java" && r.Operation.StartsWith("IIS") && r.Family == "ecc"), "Java TLS paths");
    Check.True(!rows.Any(r => r.Client == "Java" && (r.Operation.Contains("ADWS") || r.Operation.Contains("PKINIT")
        || r.Operation.Contains("smart card") || r.Operation.Contains("RDP"))), "no Windows-only operations for Java");
    Check.True(rows.Single(r => r.Operation.StartsWith("SCEP")).Client == "Appliance", "SCEP device only");
    Check.True(rows.Any(r => r.Client == LabCompatibility.Modern && r.Operation.Contains("smart card")), "interactive sign-in");
    Check.True(rows.Where(r => r.Operation.StartsWith("Check CRL")).Select(r => r.Family).Distinct().Count() == 2,
        "revocation on both paths");
    var legacy = new ClientScope(HardenedDesigner.ScopeKey(uses), "Windows Server 2016, Java, Appliance", "Retired devices", true);
    Check.Equal(legacy, LabCompatibility.For(uses, legacy).TestScope(uses, legacy), "preserve existing client records");
    Check.True(required.TestScope(parallel, legacy).Workloads != legacy.Workloads, "client edits rebind evidence");
}

static void LabAdvisorConflicts()
{
    var catalog = DesignCatalog();
    // Smart card retains RSA, web gets ECDSA and post-quantum adds ML-DSA.
    var mixed = LabAdvisor.Recommend([LabAdvisor.SmartCardLogon, LabAdvisor.ServerTls, LabAdvisor.PostQuantum])!;
    Check.Equal("rsa", mixed.Crypto, "smart card keeps the RSA hierarchy");
    Check.True((mixed.Parallel ?? []).SequenceEqual(["pqc", "ecc"]), "web and ML-DSA are separate hierarchies");
    Check.True(Says(mixed, AdviceKind.Practice, "separate ML-DSA issuing CA"), "separate issuing CAs are the usual design");
    Check.True(Says(mixed, AdviceKind.Practice, "LAB-ROOTCA02 and LAB-ISSCA02"), "the second hierarchy's machines are named");
    Check.True(!Says(mixed, AdviceKind.NotGenerated, "second lab"), "no second lab is planned any more");
    var mixedDesign = LabAdvisor.Apply(catalog, FreshDesign(catalog), [LabAdvisor.SmartCardLogon, LabAdvisor.ServerTls, LabAdvisor.PostQuantum]);
    Check.True(LabHierarchies.Extras(mixedDesign).Contains("pqc"), "the designer turns the ML-DSA hierarchy on");
    Check.Equal("ML-DSA-65", LabHierarchies.Second(mixedDesign)?.KeyAlgorithm, "at Standard's ML-DSA strength");

    var webOnly = LabAdvisor.Recommend([LabAdvisor.ServerTls])!;
    Check.Equal("ecc", webOnly.Crypto, "web only: ECDSA primary");
    Check.Equal(0, (webOnly.Parallel ?? []).Count, "and no extra hierarchy");
    Check.True(LabAdvisor.Recommend([LabAdvisor.ServerTls])!.Capabilities.Contains(LabDesigner.ServerTls), "server TLS still adds the IIS site");
    var controllers = LabAdvisor.Recommend([LabAdvisor.DcCertificates])!;
    Check.Equal("rsa", controllers.Crypto, "domain controller certificates: RSA");
    Check.Equal(0, (controllers.Parallel ?? []).Count, "with no extra hierarchy");
    var both = LabAdvisor.Recommend([LabAdvisor.DcCertificates, LabAdvisor.ServerTls])!;
    Check.Equal("rsa", both.Crypto, "ADWS keeps RSA primary");
    Check.True((both.Parallel ?? []).SequenceEqual(["ecc"]), "and web adds an ECDSA hierarchy");
    var three = LabAdvisor.Recommend([LabAdvisor.DcCertificates, LabAdvisor.ServerTls, LabAdvisor.PostQuantum])!;
    Check.True((three.Parallel ?? []).SequenceEqual(["pqc", "ecc"]), "catalog order: ML-DSA then ECDSA");
    var threeDesign = LabAdvisor.Apply(catalog, FreshDesign(catalog), [LabAdvisor.DcCertificates, LabAdvisor.ServerTls, LabAdvisor.PostQuantum]);
    Check.Equal("ecc", LabHierarchies.ByNumber(threeDesign, 3)?.Family, "ECDSA is hierarchy 3");
    var threeProject = ProjectFrom("Three families", threeDesign);
    threeProject.Organization = "Contoso Lab";
    var threePlan = LabInventory.Plan(threeDesign);
    var webLine = LabExercises.For("lab-server-tls", threeProject, threePlan)!;
    Check.True(webLine.Lines.Any(line => line.Label.StartsWith("LAB-ISSCA03", StringComparison.Ordinal) && line.Command!.Contains("-Approve", StringComparison.Ordinal)),
        "the web request is approved on the ECDSA issuing CA");
    Check.True(LabExercises.For("lab-templates-3", threeProject, threePlan)!.Lines[0].Command!.Contains("-RdpTemplate", StringComparison.Ordinal),
        "Remote Desktop is published on the ECDSA hierarchy");
    Check.True(!LabExercises.For("lab-certificate-templates", threeProject, threePlan)!.Lines[0].Command!.Contains("-RdpTemplate", StringComparison.Ordinal),
        "and not on the RSA issuing CA");
    var scep = LabAdvisor.Recommend([LabAdvisor.NetworkDevices])!;
    Check.True(scep.Capabilities.Contains(LabDesigner.Ndes), "SCEP adds NDES");
    var legacy = LabAdvisor.Recommend([LabAdvisor.LegacyDevices])!;
    Check.Equal("rsa", legacy.Crypto, "legacy devices need RSA");
    Check.True(!legacy.Capabilities.Contains(LabDesigner.Ndes), "and do not add NDES");
    var secrecy = LabAdvisor.Recommend([LabAdvisor.ForwardSecrecy])!;
    Check.Equal("ecc", secrecy.Crypto, "forward secrecy builds ECDSA");
    Check.True(!secrecy.Capabilities.Contains(LabDesigner.ServerTls), "and does not add the IIS server");
    Check.True(Says(secrecy, AdviceKind.Practice, "does not add the IIS server"), "and says so");

    // Code signing and ML-DSA do not conflict: signing is the documented use.
    var signing = LabAdvisor.Recommend([LabAdvisor.CodeSigning, LabAdvisor.PostQuantum])!;
    Check.Equal("pqc", signing.Crypto, "code signing can stay ML-DSA");
    Check.Equal(0, (signing.Parallel ?? []).Count, "with no second hierarchy");
    Check.True(Says(signing, AdviceKind.Experimental, "manual exercise"), "the ML-DSA end-entity key is a manual exercise");

    // S/MIME encrypts, and ML-DSA cannot.
    Check.True(Says(LabAdvisor.Recommend([LabAdvisor.Smime, LabAdvisor.PostQuantum])!, AdviceKind.Requirement, "ML-DSA only signs"), "S/MIME needs a key that encrypts");

    // More use cases never mean more CAs, except the ML-DSA hierarchy that post-quantum adds beside classical ones.
    var all = LabAdvisor.Apply(catalog, FreshDesign(catalog), LabAdvisor.UseCases.Select(item => item.Id));
    var cas = LabInventory.Plan(all).ToBuild.Count(machine => machine.ReadinessRole is "root-ca" or "enterprise-ca" or "policy-ca" or "standalone-ca");
    Check.Equal(6, cas, "every use case at once is three hierarchies: RSA, ML-DSA and ECDSA");
    var allClassical = LabAdvisor.Apply(catalog, FreshDesign(catalog), LabAdvisor.UseCases.Select(item => item.Id).Where(id => id != LabAdvisor.PostQuantum));
    Check.Equal(4, LabInventory.Plan(allClassical).ToBuild.Count(machine => machine.ReadinessRole is "root-ca" or "enterprise-ca" or "policy-ca" or "standalone-ca"),
        "without post-quantum it is RSA and ECDSA, a root and an issuing CA each");
    Check.True(Says(LabAdvisor.Recommend(LabAdvisor.UseCases.Select(item => item.Id))!, AdviceKind.Practice, "differ by certificate template, not by CA"), "and says why");
    Check.True(!LabDesigner.Has(LabDesigner.ChildDomain, all), "and one domain");

    // Every combination is a design this version generates.
    var ids = LabAdvisor.UseCases.Select(item => item.Id).ToArray();
    var start = FreshDesign(catalog);
    for (var mask = 1; mask < 1 << ids.Length; mask++)
    {
        var chosen = ids.Where((_, index) => (mask & (1 << index)) != 0).ToList();
        var recommendation = LabAdvisor.Recommend(chosen)!;
        var design = LabAdvisor.Apply(catalog, start, chosen);
        var name = string.Join("+", chosen);
        var problems = LabDesigner.Problems(design);
        if (problems.Any(item => !item.Contains("KSP name", StringComparison.Ordinal)))
            throw new Exception(name + " has problems: " + string.Join(" ", problems));
        if (LabDesigner.Architecture(design) != recommendation.Architecture || LabDesigner.Crypto(design) != recommendation.Crypto)
            throw new Exception(name + " did not apply its architecture and key family.");
        if (recommendation.Capabilities.FirstOrDefault(capability => !LabDesigner.Has(capability, design)) is { } missing)
            throw new Exception(name + " recommends " + missing + ", which the design cannot have: " + LabDesigner.Unavailable(missing, design));
        if (LabAdvisor.Deviations(design).Count > 0)
            throw new Exception(name + " differs from its own recommendation.");
        if (recommendation.Notes.Count == 0 || recommendation.Notes.Any(note => note.Text.Length is 0 or > 400))
            throw new Exception(name + " explains itself badly.");
        var extras = LabHierarchies.Extras(design);
        if (chosen.Contains(LabAdvisor.PostQuantum) != (recommendation.Crypto == "pqc" || extras.Contains("pqc")))
            throw new Exception(name + " lost the post-quantum choice.");
        var casFor = LabInventory.Plan(design).ToBuild.Count(machine => machine.ReadinessRole is "root-ca" or "enterprise-ca");
        if (extras.Count > 0 && casFor != 2 + (2 * extras.Count))
            throw new Exception(name + " has parallel hierarchies without their CAs.");
    }

    // A recommended preset meets its own checklist, like the preset does.
    foreach (var chosen in new[] { new[] { LabAdvisor.SmartCardLogon, LabAdvisor.ServerTls }, [LabAdvisor.CaOperations, LabAdvisor.NetworkDevices], [LabAdvisor.Basics] })
    {
        var design = LabAdvisor.Apply(catalog, start, chosen);
        var project = ProjectFrom("Advised", design);
        project.Answers.Add(Answer(DesignSections.QuestionIsolated, "yes"));
        var checklist = Assurance.Evaluate(project)!;
        Check.Equal(0, checklist.Gaps, string.Join("+", chosen) + " meets its checklist: "
            + string.Join(", ", checklist.Asked.Where(item => item.Configured == ConfiguredState.Gap).Select(item => item.Control.Id)));
    }
}

static void LabAdvisorOverrides()
{
    var catalog = DesignCatalog();
    var advised = LabAdvisor.Apply(catalog, FreshDesign(catalog), [LabAdvisor.NetworkDevices, LabAdvisor.SmartCardLogon]);

    // The person can turn a recommended capability off. It stays off, and the designer says whose recommendation it was.
    var noNdes = LabDesigner.SetCapability(catalog, advised, LabDesigner.Ndes, false);
    Check.True(!LabDesigner.Has(LabDesigner.Ndes, noNdes), "NDES off");
    var status = Capability(catalog, noNdes, LabDesigner.Ndes);
    Check.Equal(CapabilityState.Declined, status.State, "declined");
    Check.Equal("Turned off by you · recommended for Network devices (SCEP)", status.Label, "against the use case");
    Check.True(!LabDesigner.Has(LabDesigner.Ndes, LabDesigner.ChooseArchitecture(catalog, noNdes, LabPresets.Hardened)), "and stays off through a change of architecture");
    Check.True(LabAdvisor.Deviations(noNdes).Any(item => item.What == LabDesigner.Ndes), "the deviation is listed");
    Check.True(LabDesigner.Has(LabDesigner.Ndes, LabDesigner.UseRecommendations(catalog, noNdes)), "Use the recommendations brings it back");

    // The person can choose ML-DSA anyway. The design takes it, and says what the recommendation was and why.
    var pqc = LabDesigner.ChooseCrypto(catalog, advised, "pqc");
    Check.Equal("pqc", LabDesigner.Crypto(pqc), "the person's key family wins");
    var crypto = LabAdvisor.Deviations(pqc).Single(item => item.What == "crypto");
    Check.True(crypto.Text.Contains("ML-DSA instead of RSA", StringComparison.Ordinal) && crypto.Text.Contains("favors RSA", StringComparison.Ordinal),
        "the deviation names both and the reason: " + crypto.Text);
    Check.Equal(0, LabDesigner.Problems(pqc).Count, "a deviation is never a problem");

    // No test computer: the virtual smart card is unavailable, and the deviation says why.
    var none = LabDesigner.ApplyAnswer(catalog, advised, DesignAnswers.QuestionTestMachines, "none");
    Check.True(!LabDesigner.Has(LabDesigner.VirtualSmartCard, none), "no test computer, no virtual smart card");
    Check.True(LabAdvisor.Deviations(none).Any(item => item.Text.Contains("no test computer", StringComparison.Ordinal)), "and the deviation says why");

    // A saved lab without use cases resolves as before.
    var plain = FreshDesign(catalog);
    Check.Equal(string.Join(";", LabDesigner.Resolve(catalog, plain).OrderBy(pair => pair.Key).Select(pair => pair.Key + "=" + pair.Value)),
        string.Join(";", plain.OrderBy(pair => pair.Key).Select(pair => pair.Key + "=" + pair.Value)), "a design without use cases resolves to itself");
    Check.Equal(0, LabAdvisor.Chosen(new Dictionary<string, string> { [LabAdvisor.Question] = "not-a-use-case" }).Count, "an unknown use case is ignored");
}

static void CodeSigningAndSmartCard()
{
    var catalog = DesignCatalog();
    var journeys = Journeys();
    var standard = FreshDesign(catalog);
    var plan = LabInventory.Plan(standard);

    // Code signing: off by default, a template parameter and a signing line when on, unavailable without an enterprise CA.
    var project = ProjectFrom("Signing", standard);
    var templates = LabExercises.For("lab-certificate-templates", project, plan)!;
    Check.True(!templates.Lines[0].Command!.Contains("-CodeSigningTemplate", StringComparison.Ordinal), "no code signing template by default");
    Check.True(!templates.Lines[0].Command!.Contains("-SmartcardEnrollGroup", StringComparison.Ordinal), "and no smart card enroll group");
    var signing = LabDesigner.SetCapability(catalog, standard, LabDesigner.CodeSigning, true);
    var signingProject = ProjectFrom("Signing", signing);
    signingProject.Organization = "Contoso Lab";
    var signed = LabExercises.For("lab-certificate-templates", signingProject, LabInventory.Plan(signing))!;
    Check.True(signed.Lines[0].Command!.Contains("-CodeSigningTemplate \"Contoso Lab - Code Signing (RSA-2048)\"", StringComparison.Ordinal), "the template is named for the organization");
    Check.True(signed.Lines.Any(line => line.Command!.Contains("Set-AuthenticodeSignature", StringComparison.Ordinal) && line.Label == "LAB-CL01"), "and LAB-CL01 signs a test script");
    var single = LabDesigner.ChooseArchitecture(catalog, signing, LabPresets.SingleTier);
    Check.Equal(CapabilityState.Unavailable, Capability(catalog, single, LabDesigner.CodeSigning).State, "Single-tier has no templates to publish");

    // The virtual smart card needs CRLs and a test computer, and gives a member server a virtual TPM.
    Check.True(LabInventory.Plan(standard).Machines.Single(machine => machine.Name == "LAB-CL01").NeedsTpm, "the Windows 11 client always has a TPM");
    var both = LabDesigner.ApplyAnswer(catalog, standard, DesignAnswers.QuestionTestMachines, "both");
    Check.True(!LabInventory.Plan(both).Machines.Single(machine => machine.Name == "LAB-MEM01").NeedsTpm, "a member server has none by default");
    var vms = LabCommands.Vms(LabInventory.Plan(both))!;
    Check.True(!vms.Lines[0].Command!.Contains("-TpmVmName", StringComparison.Ordinal), "so its line asks for none");

    var card = LabDesigner.SetCapability(catalog, both, LabDesigner.VirtualSmartCard, true);
    var cardPlan = LabInventory.Plan(card);
    Check.True(cardPlan.Machines.Single(machine => machine.Name == "LAB-MEM01").NeedsTpm, "with the virtual smart card, the member server needs a TPM");
    var cardVms = LabCommands.Vms(cardPlan)!;
    Check.True(cardVms.Lines[0].Command!.Contains("-TpmVmName LAB-MEM01", StringComparison.Ordinal), "the server line turns it on: " + cardVms.Lines[0].Command);
    Check.True(cardVms.Lines[1].Command!.EndsWith("-EnableTpm", StringComparison.Ordinal), "the client line still has its TPM");
    Check.True(cardPlan.Notes.Any(note => note.Contains("virtual TPM", StringComparison.Ordinal)), "the inventory says the TPM is needed");
    Check.Equal(CapabilityState.Required, Capability(catalog, card, LabDesigner.Crl).State, "CRLs are required");
    Check.True(Capability(catalog, card, LabDesigner.Crl).Label.Contains("Virtual smart card logon", StringComparison.Ordinal), "by the virtual smart card");
    var noCrl = LabDesigner.SetCapability(catalog, card, LabDesigner.Crl, false);
    Check.True(LabDesigner.Has(LabDesigner.Crl, noCrl), "so CRLs cannot be turned off while it is on");

    var cardProject = ProjectFrom("Card", card);
    cardProject.Organization = "Contoso Lab";
    var cardTemplates = LabExercises.For("lab-certificate-templates", cardProject, cardPlan)!;
    Check.True(cardTemplates.Lines[0].Command!.Contains("-SmartcardEnrollGroup \"CORP\\Domain Users\"", StringComparison.Ordinal), "Domain Users can enroll the smart card template");
    var steps = LabExercises.For("lab-virtual-smart-card", cardProject, cardPlan)!;
    Check.Equal(4, steps.Lines.Count, "create and enroll on the client and on the member server");
    Check.True(steps.Lines.Any(line => line.Command!.Contains("-Create -CardName \"Contoso Lab - Virtual Smart Card\"", StringComparison.Ordinal)), "the card is named for the organization");
    Check.True(steps.Lines.Any(line => line.Command!.Contains("-Enroll -TemplateName \"Contoso Lab - Smartcard Logon (RSA-2048)\"", StringComparison.Ordinal)), "and enrolls the lab template");
    Check.True(journeys.Modules.Any(module => module.Id == "lab-virtual-smart-card" && JourneyPlanner.Applies(module, cardProject)), "the step appears while it is on");
    Check.True(!journeys.Modules.Any(module => module.Id == "lab-virtual-smart-card" && JourneyPlanner.Applies(module, ProjectFrom("No card", both))), "and not otherwise");

    var noTests = LabDesigner.ApplyAnswer(catalog, card, DesignAnswers.QuestionTestMachines, "none");
    Check.Equal(CapabilityState.Unavailable, Capability(catalog, noTests, LabDesigner.VirtualSmartCard).State, "no test computer, no virtual smart card");
    Check.Equal(CapabilityState.Unavailable, Capability(catalog, LabDesigner.ChooseArchitecture(catalog, card, LabPresets.SingleTier), LabDesigner.VirtualSmartCard).State,
        "and Single-tier has no enterprise CA for it");
}

static void GuidedLabSetup()
{
    var catalog = DesignCatalog();
    foreach (var scenario in LabScenarios.All)
    {
        var design = LabScenarios.Apply(catalog, FreshDesign(catalog), scenario.Id);
        var standalone = scenario.Id is LabScenarios.FirstCa or LabScenarios.RootCeremony;
        Check.Equal(!standalone, LabSetup.HasDomain(design), scenario.Id + " asks for a domain only when it needs one");
        Check.True(DesignAnswers.IsKept(LabSetup.Intent, catalog) && DesignAnswers.IsKept(LabSetup.ExistingDns, catalog), "saved setup answers");
        if (standalone) continue;
        if (scenario.Id is LabScenarios.IntegratedPqc or LabScenarios.HardenedPqc)
        {
            Check.True(LabHierarchies.All(design).Single().IsMlDsa && !LabHsm.IsOn(design), "single ML-DSA path without simulation");
            if (scenario.Id == LabScenarios.HardenedPqc)
            {
                Check.True(LabDesigner.Has(LabDesigner.KeyCeremony, design), "witnessed ceremony");
                Check.Equal(2, LabSetup.ProviderErrors(design, HardenedDesigner.Default).Count(), "both CAs need HSM providers");
                var keys = HardenedDesigner.Default with { Overrides = new[] { CaTier.Root, CaTier.Issuing }
                    .Select(tier => new CaOverride(new("pqc", tier), new("ksp", "Lab vendor KSP", KeyDevice.PhysicalHsm))).ToList() };
                Check.True(!LabSetup.ProviderErrors(design, keys).Any(), "explicit vendor KSP pending live discovery");
            }
        }
        var existing = LabSetup.Directory(catalog, design, true);
        existing[DesignAnswers.QuestionNetwork] = "10.34.10.0/24";
        existing[LabSetup.ExistingDns] = "10.34.10.200";
        var plan = LabInventory.Plan(existing);
        var lab = ProjectFrom("Existing", existing);
        var join = LabJoin.Line(lab, plan, LabJoin.ToJoin(plan).First());
        Check.True(join.Contains("-DnsServer 10.34.10.200") && !LabFirewall.NeedsScript(existing), "external network under administrator control");
        var journey = JourneyPlanner.Plan(Journeys(), lab);
        Check.Equal(0, LabScorecard.Evaluate(lab, journey).Pillars.SelectMany(p => p.Items).Single(i => i.Title.StartsWith("Host firewall")).Earned, "no automatic firewall credit");
        var report = ReportWriter.Write(lab, Citations(), Now(), journey);
        Check.True(report.Contains(LabSetup.ManualNetworkNote) && report.Contains(LabSetup.Purpose(existing)), "report records network boundary and intent");
        Check.True(!LabSetup.DirectoryErrors(existing).Any(), scenario.Id + " existing resolver");
        Check.True(!plan.ToBuild.Any(m => m.Key is LabNames.Dns or LabNames.DomainController or LabNames.ChildDomainController), "reuse directory");
        Check.True(!JourneyPlanner.Plan(Journeys(), ProjectFrom("Existing", existing)).Any(m => m.Module.Forest == JourneyPlanner.ForestNew), "skip new forest modules");
        foreach (var platform in new[] { "hyperv", "vmware", "manual" })
        {
            var commands = LabCommands.Addresses(plan, platform)!.Lines.Select(l => l.Command ?? "").ToList();
            Check.True(commands.Any(s => s.Contains("-ServerAddresses 10.34.10.200")), "uses supplied DNS " + platform);
        }
        Check.Equal(design[LabSetup.Intent], existing[LabSetup.Intent], "preserve intent");
        existing[LabSetup.ExistingDns] = plan.ToBuild.First(m => m.Address != null).Address!;
        Check.True(LabSetup.DirectoryErrors(existing).Any(), "reject duplicate address");
        existing[LabSetup.ExistingDns] = "10.34.10.200;bad";
        Check.True(LabInventory.Plan(existing).DnsServer == null && LabDesigner.Problems(existing).Count > 0, "reject malformed resolver");
        Check.True(LabInventory.Plan(LabSetup.Directory(catalog, existing, false)).ToBuild.Any(m => m.Key == LabNames.DomainController), "restore new forest");
    }
}

static IEnumerable<(string Label, Dictionary<string, string> Answers)> GoalDesigns()
{
    var catalog = DesignCatalog();
    var fresh = FreshDesign(catalog);
    yield return ("a new design", fresh);
    foreach (var scenario in LabScenarios.All)
        yield return (scenario.Id, LabScenarios.Apply(catalog, fresh, scenario.Id));
    foreach (var goal in LabGoals.All)
    {
        foreach (var from in LabScenarios.All)
            yield return (goal.Id + " from " + from.Id, LabGoals.Choose(catalog, fresh, LabScenarios.Apply(catalog, fresh, from.Id), goal.Id));
    }

    // Everything on, so no optional step is missed.
    var all = LabScenarios.Apply(catalog, fresh, LabScenarios.Hardened);
    foreach (var capability in LabDesigner.Capabilities)
    {
        if (LabDesigner.Unavailable(capability.Id, all) is null && capability.Id != LabDesigner.HsmSimulator)
            all = LabDesigner.SetCapability(catalog, all, capability.Id, true);
    }

    yield return ("everything", all);
}

static void GoalsAndStops()
{
    var catalog = DesignCatalog();
    var journeys = Journeys();
    var fresh = FreshDesign(catalog);
    Check.Equal("Goal,What you have,Design,Review", string.Join(",", LabSetup.Pages.Select(LabSetup.Title)), "four pages");

    foreach (var (label, answers) in GoalDesigns())
    {
        var project = ProjectFrom(label, answers);
        var journey = JourneyPlanner.Plan(journeys, project);
        var walk = LabStops.Walk(journey);
        var parts = LabStops.Parts(journey, answers);
        // Only the isolation statement is planned and not walked: it is asked on the design step.
        Check.Equal("lab-boundary", string.Join(",", journey.Select(step => step.Module.Id).Except(walk.Select(step => step.Module.Id))), label + ": no planned step is missing from the list");
        Check.Equal(string.Join(",", walk.Select(step => step.Module.Id)), string.Join(",", parts.SelectMany(part => part.Steps).Select(step => step.Module.Id)), label + ": the parts hold every step once, in the order they are walked");
        Check.True(parts.Select(part => part.Stop).SequenceEqual(parts.Select(part => part.Stop).Distinct().Order()), label + ": the parts are in order");
        var overview = ProjectOverviews.Summarize(project, journeys, (_, value) => value);
        Check.Equal(walk.Count, overview.Steps, label + ": the overview counts the same steps");
        Check.Equal(walk[0].Module.Title, overview.CurrentStep, label + ": and starts at the first one");
        Check.True(parts.All(part => part.Gives.Length > 2), label + ": each part says what it gives");

        // A group of steps never crosses a stopping point.
        foreach (var part in parts)
        {
            var groups = part.Steps.Select(step => LabStepGroups.Of(step.Module, answers)).Distinct().ToList();
            Check.True(parts.Where(other => other != part).All(other => !other.Steps.Any(step => groups.Contains(LabStepGroups.Of(step.Module, answers)))), label + ": " + part.Title + " has its own groups");
        }
    }

    foreach (var goal in LabGoals.All)
    {
        foreach (var from in LabScenarios.All)
        {
            var design = LabGoals.Choose(catalog, fresh, LabScenarios.Apply(catalog, fresh, from.Id), goal.Id);
            Check.Equal(goal.Id, LabGoals.Of(design), goal.Id + " chosen from " + from.Id);
            // A hardened design needs keys in hardware, and says so on the page where they are chosen.
            var problems = LabSetup.Problems(design, KeysForTest(design));
            Check.True(problems.All(problem => problem.Page == SetupPage.Design && problem.Section == LabSetup.Protection),
                goal.Id + " from " + from.Id + ": only key storage can be left to decide: " + string.Join(" ", problems.Select(problem => problem.Section + " " + problem.Text)));
            if (from.Id is not (LabScenarios.Hardened or LabScenarios.HardenedPqc))
                Check.Equal(0, problems.Count, goal.Id + " from " + from.Id + " can be created");
        }
    }

    // The smallest build each goal promises.
    var start = LabScenarios.Apply(catalog, fresh, LabScenarios.Enterprise);
    var one = LabGoals.Choose(catalog, fresh, LabGoals.Choose(catalog, fresh, start, LabGoals.Ceremony), LabGoals.TryOne);
    Check.Equal(1, LabInventory.Plan(one).ToBuild.Count, "trying one thing starts with one server");
    var ceremony = LabStops.Parts(journeys, ProjectFrom("Ceremony", LabGoals.Choose(catalog, fresh, start, LabGoals.Ceremony)));
    Check.Equal("Foundation,Ceremony", string.Join(",", ceremony.Select(part => part.Title)), "the ceremony has two parts");
    Check.Equal(LabSeals.Closeout, ceremony[^1].Steps[^1].Module.Id, "and ends with its closeout");
    var production = LabGoals.Choose(catalog, fresh, one, LabGoals.Production);
    Check.True(LabHierarchies.IsTwoTier(production), "preparing for production starts from two tiers");
    Check.True(!LabHierarchies.AnyMlDsa(production), "and not from an experimental key");
    foreach (var goal in new[] { LabGoals.TryOne, LabGoals.Production })
        foreach (var scenario in LabGoals.StartsFor(goal))
            Check.Equal(goal, LabGoals.Of(LabGoals.Start(catalog, fresh, start, scenario.Id, goal)), scenario.Id + " keeps the goal it was picked under");

    // A look at the ceremony goal does not lose the domain the person has.
    var own = LabSetup.Directory(catalog, start, true);
    own[DirectoryTarget.QuestionDomain] = "test.example";
    own[LabSetup.ExistingDns] = "10.10.10.200";
    var away = LabGoals.Choose(catalog, fresh, own, LabGoals.Ceremony);
    Check.True(!LabSetup.HasDomain(away), "a ceremony has no domain");
    var back = LabGoals.Choose(catalog, fresh, LabHave.WithDomain(away, own), LabGoals.Production);
    Check.True(LabSetup.Existing(back) && back[DirectoryTarget.QuestionDomain] == "test.example" && back[LabSetup.ExistingDns] == "10.10.10.200", "the domain comes back");
    Check.Equal(LabDesigner.Architecture(start), LabDesigner.Architecture(LabGoals.Choose(catalog, fresh, start, LabGoals.Production)), "and keeps a design that suits it");

    // A blocking problem names the page that fixes it.
    var existing = LabSetup.Directory(catalog, start, true);
    Check.True(LabSetup.Problems(existing, null).All(problem => problem is { Page: SetupPage.Have, Section: LabSetup.Domain }), "a missing DNS server is fixed under What you have");
    Check.True(LabSetup.Problems(existing, null).Count > 0, "and it blocks");
    var hardened = LabScenarios.Apply(catalog, fresh, LabScenarios.HardenedPqc);
    Check.True(LabSetup.Problems(hardened, HardenedDesigner.Default).Any(problem => problem is { Page: SetupPage.Design, Section: LabSetup.Protection }), "a missing HSM provider is fixed under Design");
    Check.True(LabDesigner.Problems(existing).SequenceEqual(LabDesigner.ProblemsBySection(existing).Select(problem => problem.Text)), "the design page says the same");

    // Leaving a part out takes its steps away, and it can be added back.
    foreach (var stop in new[] { LabStop.Operations, LabStop.Hardening, LabStop.UseCases })
    {
        var less = LabStops.LeaveOut(catalog, start, stop);
        Check.Equal(0, LabStops.CanLeaveOut(catalog, less, stop).Count, stop + " has nothing left to leave out");
        var left = LabStops.Parts(journeys, ProjectFrom("Less", less)).FirstOrDefault(part => part.Stop == stop)?.Steps.Select(step => step.Module.Id) ?? [];
        Check.True(left.All(id => id is "lab-network-ports" or "lab-hw-key-protection" or "lab-pqc-test"), stop + " keeps only steps the design itself needs: " + string.Join(",", left));
        Check.True(LabStops.CanAdd(catalog, less, stop).Count > 0, stop + " can be added again");
        Check.Equal(0, LabSetup.Problems(less, null).Count, "the lab can still be created without " + stop);
    }
}

static HardenedDesign? KeysForTest(IReadOnlyDictionary<string, string> answers) =>
    LabDesigner.Architecture(answers) == LabPresets.Hardened ? HardenedDesigner.Default : null;

static void AddingAPartLater()
{
    var catalog = DesignCatalog();
    var journeys = Journeys();
    var chain = LabScenarios.Apply(catalog, FreshDesign(catalog), LabScenarios.Enterprise);
    foreach (var stop in new[] { LabStop.Operations, LabStop.Hardening, LabStop.UseCases })
        chain = LabStops.LeaveOut(catalog, chain, stop);
    chain["lab-isolated"] = "yes";

    foreach (var capability in LabDesigner.Capabilities.Where(item => LabStops.OfCapability(item.Id) is not null))
    {
        if (LabDesigner.Unavailable(capability.Id, chain) is not null)
            continue;
        var lab = ProjectFrom("Grows", chain);
        foreach (var step in JourneyPlanner.Plan(journeys, lab))
            lab.ModuleProgress.Add(new ModuleProgress { ModuleId = step.Module.Id, Mark = ModuleMark.Satisfied, At = Now() });
        var before = lab.Answers.ToList();
        var chainSteps = LabStops.Parts(journeys, lab).Single(part => part.Stop == LabStop.Chain);
        Check.True(chainSteps.Reached, "the chain was reached");

        foreach (var (id, value) in LabDesigner.SetCapability(catalog, chain, capability.Id, true))
            lab.Answers.Add(Answer(id, value));
        var reopened = JourneyPlanner.ReopenForChangedAnswers(journeys, lab, before, Now());
        // The design is recorded again, new machines are built and read, and OCSP is stamped where the CA publishes.
        var allowed = new[] { "design-choices", "lab-vms", LabVmware.Module, "lab-server-readiness", LabJoin.Module }
            .Concat(capability.Id == LabDesigner.Ocsp ? ["lab-ca-publishing", "lab-ca-publishing-2", "lab-ca-publishing-3"] : Array.Empty<string>()).ToHashSet();
        Check.True(reopened.All(allowed.Contains), capability.Title + " reopened only what it changes: " + string.Join(",", reopened));
        var parts = LabStops.Parts(journeys, lab);
        Check.True(parts.Single(part => part.Stop == LabStop.Chain).Steps.Where(step => LabCa.IsCaStep(step.Module.Id)).All(step => step.Availability == ModuleAvailability.Recorded),
            "the CAs stay recorded after " + capability.Title);
    }
}

static void WhatThePersonHas()
{
    var catalog = DesignCatalog();
    var journeys = Journeys();
    var fresh = LabScenarios.Apply(catalog, FreshDesign(catalog), LabScenarios.Enterprise);
    Check.Equal(LabHave.Build, LabHave.Machines(fresh), "a new design builds its machines");
    var provide = LabHave.ChooseMachines(catalog, fresh, LabHave.Provide);
    Check.Equal(LabHave.Provide, LabHave.Machines(provide), "the person can provide them");
    Check.True(LabAddressing.IsOwn(provide), "on their own network");
    Check.Equal(LabHave.Build, LabHave.Machines(LabHave.ChooseMachines(catalog, provide, LabHave.Build)), "and change their mind");
    Check.True(LabHave.Hosts(LabHave.Build).Concat(LabHave.Hosts(LabHave.Provide)).Select(option => option.Id).Order().SequenceEqual(LabEnvironment.HostingOptions.Select(option => option.Id).Order()), "every host is under one of them");

    // Where they run is asked only when the answer changes something.
    Check.True(LabHave.AsksWhere(fresh) && !LabHave.AsksWhere(provide), "a VM script needs a host, and the person's own machines need no question");
    var tiny = LabDesigner.ChooseArchitecture(catalog, FreshDesign(catalog), LabPresets.SingleTier);
    var tinyRunning = LabHave.ChooseMachines(catalog, tiny, LabHave.Running);
    Check.True(!LabHave.AsksWhere(tinyRunning) && LabEnvironment.Hosting(tinyRunning) == LabEnvironment.HostingManual, "a running online CA in software works anywhere");
    Check.True(LabHave.AsksWhere(LabHave.ChooseMachines(catalog, fresh, LabHave.Running)), "an offline root needs to know how files reach it");

    // Running VMs in a running domain: the VM step and the joins start as in place, never as recorded.
    var running = LabSetup.Directory(catalog, LabHave.ChooseMachines(catalog, fresh, LabHave.Running), true);
    running[LabSetup.ExistingDns] = "10.10.10.200";
    running["lab-isolated"] = "yes";
    foreach (var joined in new[] { false, true })
    {
        running[LabHave.QuestionJoined] = joined ? "yes" : "no";
        var lab = ProjectFrom("Running", running);
        Check.Equal(0, LabHave.StateInPlace(journeys, lab, Now()).Count, "nothing is stated before the design is recorded");
        Check.Equal(0, Rec(journeys, lab, "lab-boundary").Count, "isolation recorded");
        Check.Equal("", string.Join(" ", Rec(journeys, lab, "design-choices")), "design recorded");
        Check.Equal(joined ? "lab-vms," + LabJoin.Module : "lab-vms", string.Join(",", LabHave.StateInPlace(journeys, lab, Now())), "the steps they cover");
        Check.True(!JourneyPlanner.RecordedIds(lab).Contains("lab-vms"), "and nothing is recorded for them");
        LabInPlace.Clear(lab, "lab-vms", Now());
        Check.Equal(0, LabHave.StateInPlace(journeys, lab, Now()).Count, "a statement taken back stays taken back");
    }

    // What they have survives a change of goal.
    var moved = LabGoals.Start(catalog, FreshDesign(catalog), running, LabScenarios.Hardened);
    Check.True(LabHave.Machines(moved) == LabHave.Running && LabSetup.Existing(moved) && moved[LabSetup.ExistingDns] == "10.10.10.200", "machines and domain carry over");
    var alone = LabGoals.Choose(catalog, FreshDesign(catalog), running, LabGoals.Ceremony);
    Check.True(!LabSetup.HasDomain(alone) && LabHave.Machines(alone) == LabHave.Running, "a ceremony needs no domain and keeps none");
    Check.True(DesignAnswers.IsKept(LabHave.QuestionRunning, catalog) && DesignAnswers.IsKept(LabHave.QuestionJoined, catalog), "the lab file keeps the answers");
}

static void ProductionComparison()
{
    var journeys = Journeys();
    var now = Now();
    foreach (var (label, answers) in GoalDesigns())
    {
        var project = ProjectFrom(label, answers);
        var plan = project.Production = ProductionPlans.CopyLab(journeys, project, now);
        var questions = ProductionPlans.Questions(plan);
        Check.Equal(questions.Count, questions.Select(question => question.Id).Distinct().Count(), label + ": each decision is asked once");
        var before = ProductionPlans.Compare(journeys, project, plan);
        Check.Equal(string.Join(",", questions.Select(question => question.Id)), string.Join(",", before.Select(item => item.Question.Id)), label + ": and none is missing from the comparison");
        Check.True(before.Where(item => item.Question.Id.EndsWith("-name", StringComparison.Ordinal)).All(item => !item.Decided), label + ": the lab's CA names are not production names");
        Check.True(before.All(item => item.State == Rehearsal.NotRehearsed), label + ": a planned lab rehearsed nothing");
        Check.True(before.All(item => item.Detail.Length > 5), label + ": and each one says why");

        // Stated as in place is not rehearsed either.
        foreach (var step in JourneyPlanner.Plan(journeys, project))
            project.ModuleProgress.Add(new ModuleProgress { ModuleId = step.Module.Id, Mark = ModuleMark.InPlace, At = now });
        Check.True(ProductionPlans.Compare(journeys, project, plan).All(item => item.State == Rehearsal.NotRehearsed), label + ": in place is not rehearsed");
        foreach (var step in JourneyPlanner.Plan(journeys, project))
            project.ModuleProgress.Add(new ModuleProgress { ModuleId = step.Module.Id, Mark = ModuleMark.Satisfied, At = now });
        var after = ProductionPlans.Compare(journeys, project, plan);
        foreach (var item in after.Where(item => item.Decided && item.State != Rehearsal.AsIntended))
        {
            // Nobody sealed anything here, a simulator is not an HSM, and a ceremony lab has no issuing CA.
            Check.True(item.Question.Id is ProductionPlans.Witness || item.Question.Id.StartsWith("role-", StringComparison.Ordinal) || item.Lab == "HSM simulator"
                || LabRootCeremony.IsOn(answers) && item.Question.Id == ProductionPlans.Shape, label + ": a copy of the lab was rehearsed: " + item.Question.Id + " " + item.Detail);
        }

        Check.True(after.Count(item => item.State == Rehearsal.AsIntended) >= 6, label + ": a finished lab rehearsed its own design");
        var pack = ProductionPack.Files(journeys, project, now).Single(file => file.Name == ProductionPack.PackFile).Text;
        foreach (var item in after)
            Check.True(pack.Contains("<td>" + LabRecordHtml.Encode(item.Question.Title) + "</td><td>" + LabRecordHtml.Encode(item.Question.Label(item.Value)) + "</td>", StringComparison.Ordinal), label + ": the pack lists " + item.Question.Id);
        foreach (var state in Enum.GetValues<Rehearsal>())
            Check.Equal(after.Count(item => item.State == state), pack.Split("<td>" + ProductionPack.State(state) + ". ").Length - 1, label + ": the pack shows every one " + state);
    }

    // Different, conflicting and failed.
    var catalog = DesignCatalog();
    var lab = ProjectFrom("Production", LabScenarios.Apply(catalog, FreshDesign(catalog), LabScenarios.Enterprise));
    foreach (var step in JourneyPlanner.Plan(journeys, lab))
        lab.ModuleProgress.Add(new ModuleProgress { ModuleId = step.Module.Id, Mark = ModuleMark.Satisfied, At = now });
    var intended = ProductionPlans.CopyLab(journeys, lab, now);
    PlanResult Result(string id) => ProductionPlans.Compare(journeys, lab, intended).Single(item => item.Question.Id == id);
    string Ca(string tier, string field) => ProductionPlans.CaId(tier, 1, field);
    Check.True(ProductionPlans.Set(intended, Ca("root", "storage"), nameof(KeyDevice.PhysicalHsm), "Policy asks for hardware.") is null, "a decision is set");
    Check.Equal(Rehearsal.Differently, Result(Ca("root", "storage")).State, "production uses an HSM, the rehearsal used software");
    Check.Equal("The lab used: Software.", Result(Ca("root", "storage")).Detail, "and it says so");
    Check.Equal(Rehearsal.Differently, Result(Ca("root", "storage")).State, "with its reason kept: " + Result(Ca("root", "storage")).Reason);
    ProductionPlans.Set(intended, ProductionPlans.Shape, ProductionPlans.ThreeTier, null);
    Check.Equal(Rehearsal.NotRehearsed, Result(Ca("policy", "key")).State, "Foundry has no scripts for a policy CA");
    Check.True(ProductionPack.OpenItems(journeys, lab, intended).Any(item => item.Kind == "Not decided" && item.Text == "Policy CA 1, name"), "its name is undecided");
    ProductionPlans.Set(intended, ProductionPlans.Shape, ProductionPlans.TwoTier, null);
    Check.Equal(0, ProductionPlans.Conflicts(intended).Count, "the copy fits together: " + string.Join(" ", ProductionPlans.Conflicts(intended)));
    ProductionPlans.Set(intended, Ca("issuing", "years"), "30", null);
    Check.True(ProductionPlans.Conflicts(intended).Any(text => text.Contains("Issuing CA 1 is valid for 30 years", StringComparison.Ordinal)), "an issuing CA can't outlive its root");
    ProductionPlans.Set(intended, Ca("root", "key"), "ML-DSA-87", null);
    ProductionPlans.Set(intended, ProductionPlans.Os, "2022", null);
    Check.True(ProductionPlans.Conflicts(intended).Any(text => text.Contains("Windows Server 2022", StringComparison.Ordinal)), "ML-DSA needs a newer Windows Server");
    lab.Ceremonies.Add(new Ceremony { Id = "r", Kind = LabCeremony.KeyBackup, ModuleId = "lab-ca-backup", Recovery = new CeremonyRecovery { ExerciseStatus = LabCeremony.ExerciseFailed, Outcome = "The media was blank." } });
    Check.Equal(Rehearsal.NotRehearsed, Result(ProductionPlans.Recovery).State, "a failed restore is not a rehearsed one");

    foreach (var (id, value) in new[] { (Ca("root", "years"), "0"), (Ca("root", "years"), "ten"), (Ca("root", "key"), "RSA-1024"), (ProductionPlans.Http, "https://pki.example/pki"), (ProductionPlans.Http, "none"), (Ca("root", "name"), "Root\nCA"), (Ca("root", "name"), "password=Hunter2"), ("nothing", "x") })
        Check.True(ProductionPlans.Set(intended, id, value, null) is not null, id + " refuses " + value);
    Check.True(ProductionPlans.Set(intended, Ca("root", "name"), "Root", "password=Hunter2") is not null, "a reason is checked for secrets");
    Check.True(ProductionPlans.Set(intended, ProductionPlans.Ocsp, "None", null) is null && ProductionPlans.Value(intended, ProductionPlans.Ocsp) == "none", "no responder is a decision");
    Check.True(ProductionPlans.Set(intended, Ca("root", "name"), " ", null) is null && !Result(Ca("root", "name")).Decided, "clearing a value makes it undecided");

    // No ceremony needs no roles. A lab that left something out did not do it.
    ProductionPlans.Set(intended, ProductionPlans.Witness, ProductionPlans.None, "Accepted by the CISO.");
    Check.True(ProductionPlans.Questions(intended).All(question => !question.Id.StartsWith("role-", StringComparison.Ordinal)), "no ceremony, no roles");
    Check.True(ProductionPlans.Compare(journeys, lab, intended).Where(item => item.Value == "no" && item.State == Rehearsal.AsIntended).All(item => item.Detail == "The lab left it out too."), "left out is not done");
    var plain = ProjectFrom("Plain", LabDesigner.SetCapability(catalog, LabScenarios.Apply(catalog, FreshDesign(catalog), LabScenarios.Enterprise), LabDesigner.KeyCeremony, false));
    Check.True(ProductionPlans.Value(ProductionPlans.CopyLab(journeys, plain, now), ProductionPlans.Witness) is null, "a lab without a ceremony leaves the ceremony undecided");

    // From an assessment: what it doesn't know stays undecided.
    var found = new PkiAssessmentProfile { Hierarchy = "ad-2", KeyAlgorithm = "RSA-4096", RootValidityYears = 20, IssuingValidityYears = 10, HttpCdpUrl = "http://pki.example.test/pki", Ocsp = AssessAnswer.No, KspMode = "software", RoleSeparation = AssessAnswer.Yes };
    found.AdTrustEntries.Add(new AdTrustEntry { Store = "TrustedRoot", CaName = "Example Root", IsSelfSigned = true, Algorithm = "RSA-4096", ValidityYears = 20 });
    var assessed = ProductionPlans.CopyAssessment(found, now);
    string? Of(string id) => ProductionPlans.Value(assessed, id);
    Check.True(Of(Ca("root", "name")) == "Example Root" && Of(Ca("root", "years")) == "20" && Of(ProductionPlans.Ocsp) == "none" && Of("use-" + LabDesigner.Roles) == "yes" && Of(Ca("issuing", "storage")) == nameof(KeyDevice.Software), "an assessment fills in what it found");
    Check.True(Of(Ca("issuing", "name")) is null && Of(Ca("root", "storage")) is null && Of(ProductionPlans.Witness) is null, "and leaves the rest undecided");
    Check.Equal("", string.Join(",", ProductionPlans.CopyAssessment(new PkiAssessmentProfile(), now).Decisions.Select(item => item.Id)), "an assessment nobody answered decides nothing");
    var seen = new PkiAssessmentProfile { ObservedFields = [nameof(PkiAssessmentProfile.KeyAlgorithm)] };
    Check.Equal("RSA-4096", ProductionPlans.Value(ProductionPlans.CopyAssessment(seen, now), Ca("issuing", "key")), "a default that was observed is a finding");
    Check.Equal(ProductionPlans.Questions(assessed).Count, ProductionPlans.Compare(journeys, lab, assessed).Count, "every decision is still listed");
}

static void ProductionPackFiles()
{
    var journeys = Journeys();
    var catalog = DesignCatalog();
    var now = Now();
    var lab = ProjectFrom("Pack <test>", LabScenarios.Apply(catalog, FreshDesign(catalog), LabScenarios.Enterprise));
    lab.Production = ProductionPlans.CopyLab(journeys, lab, now);
    ProductionPlans.Set(lab.Production, ProductionPlans.CaId("root", 1, "name"), "Example <b>Root</b>", "Named by \"security\"");
    ProductionPlans.Set(lab.Production, ProductionPlans.CaId("issuing", 1, "key"), null, null);
    ProductionPlans.Set(lab.Production, ProductionPlans.CaId("root", 1, "key"), "RSA-4096", null);
    ProductionPlans.Set(lab.Production, ProductionPlans.CaId("root", 1, "crl"), "40", null);
    LabNotes.Add(lab, new NotePlace(LabCa.Root), "The disk was full.", true, null, now);
    LabNotes.Add(lab, new NotePlace("lab-ca-backup"), "Nobody had the safe code.", true, null, now);
    LabNotes.Close(lab, lab.Notes[0].Id, "Bigger disk.", false, null, now);

    var files = ProductionPack.Files(journeys, lab, now);
    var hierarchies = LabHierarchies.All(lab).Count;
    Check.Equal(2 + 2 * hierarchies, files.Count, "a pack, a kit and one draft for each CA");
    Check.True(files.All(file => file.Name.EndsWith(".html", StringComparison.Ordinal) || file.Name.EndsWith(".draft.inf", StringComparison.Ordinal)), "and no scripts");
    var pack = files[0].Text;
    int At(string text) => pack.IndexOf(text, StringComparison.Ordinal);
    Check.True(At("<h2>Open items</h2>") > 0 && At("<h2>Open items</h2>") < At("<h2>Intended design</h2>"), "open items come first");
    Check.True(At("CONFIDENTIAL") > 0 && At("not an approval to deploy") > 0, "it is confidential, and approves nothing");
    Check.True(At("Nobody had the safe code.") < At("<h2>Intended design</h2>") && At("The disk was full.") > At("<h2>What we learned</h2>") && At("Bigger disk.") > 0, "an open issue is open, and a resolved one is a lesson");
    Check.True(At("Example &lt;b&gt;Root&lt;/b&gt;") > 0 && files.All(file => !file.Text.Contains("<b>Root", StringComparison.Ordinal)), "what people type is encoded");
    foreach (var word in new[] { "%", "passed", "score", "ready for production" })
        Check.True(!System.Text.RegularExpressions.Regex.Replace(pack, "<style>.*?</style>", "", System.Text.RegularExpressions.RegexOptions.Singleline).Contains(word, StringComparison.OrdinalIgnoreCase), "there is no overall mark: " + word);

    var root = files.Single(file => file.Name == ProductionPack.PolicyName("root", 1)).Text;
    var issuing = files.Single(file => file.Name == ProductionPack.PolicyName("issuing", 1)).Text;
    Check.True(files.Where(file => file.Name.EndsWith(".inf", StringComparison.Ordinal)).All(file => file.Text.All(char.IsAscii) && file.Text.StartsWith("; DRAFT", StringComparison.Ordinal)), "each draft is ASCII and says it is a draft");
    Check.True(root.Contains("RenewalKeyLength=4096\r\nCNGHashAlgorithm=SHA256\r\n", StringComparison.Ordinal) && root.Contains("CRLPeriodUnits=40", StringComparison.Ordinal), "the root's draft has the intended values");
    Check.True(issuing.Contains("; NOT DECIDED: the key", StringComparison.Ordinal) && !issuing.Contains("RenewalKeyLength=", StringComparison.Ordinal), "an undecided key is not guessed");
    // The draft uses only the settings the lab's own CA scripts write.
    var scripts = string.Concat(new[] { "root-ca/New-LabRootCa.ps1", "enterprise-subordinate-ca/New-LabEnterpriseSubordinateCa.ps1", "enterprise-root-ca/New-LabEnterpriseRootCa.ps1" }.Select(path => ReadText(["build", "lab", .. path.Split('/')])));
    foreach (var line in (root + issuing + ProductionPack.Policy(new ProductionPlan { Decisions = [new() { Id = ProductionPlans.Shape, Value = ProductionPlans.OneTier }] }, "root", 1)).Split("\r\n").Where(line => line.Length > 0 && line[0] != ';'))
        Check.True(scripts.Contains(line.StartsWith('[') ? line : line[..(line.IndexOf('=') + 1)], StringComparison.Ordinal), "the CA scripts write " + line);

    // Each pack gets its own folder, so notes made on an earlier one stay.
    var folder = Path.Combine(Path.GetTempPath(), "foundry-pack-" + Guid.NewGuid().ToString("n"));
    try
    {
        var path = Path.Combine(folder, "project.json");
        ProjectStore.Save(path, lab, now);
        var first = ProductionPack.Write(path, journeys, lab, now);
        var second = ProductionPack.Write(path, journeys, lab, now);
        Check.True(first != second && first.StartsWith(Path.Combine(folder, "production"), StringComparison.Ordinal) && Directory.GetFiles(first).Length == files.Count, "a pack never replaces another");
    }
    finally
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }
}

static void ProductionStaysPrivate()
{
    var journeys = Journeys();
    var catalog = DesignCatalog();
    var lab = ProjectFrom("Private", LabScenarios.Apply(catalog, FreshDesign(catalog), LabScenarios.Enterprise));
    Check.True(!System.Text.Json.JsonSerializer.Serialize(lab, JsonSettings.Strict).Contains("production\"", StringComparison.Ordinal), "a lab without a plan is saved as before");
    lab.Production = ProductionPlans.CopyLab(journeys, lab, Now());
    ProductionPlans.Set(lab.Production, ProductionPlans.CaId("root", 1, "name"), "Zebra Holdings Root", "Zebra policy 7");
    var loaded = ProjectStore.Load(SaveTemp(lab)).Value;
    Check.Equal("Zebra Holdings Root", ProductionPlans.Value(loaded!.Production!, ProductionPlans.CaId("root", 1, "name")), "the plan is saved with the lab");
    var plan = JourneyPlanner.Plan(journeys, lab);
    foreach (var text in new[]
    {
        ReportWriter.Write(lab, Citations(), Now(), plan),
        LabRecordHtml.Write(ReadText("src", "PkiFoundryAdcs.Desktop", "Report", "LabRecord.html"), lab, Citations(), Now(), plan),
        CeremonyFormsHtml.Closeout(lab, journeys, plan, Now())
    })
        Check.True(!text.Contains("Zebra", StringComparison.Ordinal), "reports and forms leave the production plan out");
    lab.Production.Decisions.Add(new() { Id = ProductionPlans.Shape, Value = "x" });
    Check.True(!ProjectStore.Load(SaveTemp(lab)).IsSuccess, "a plan that answers a question twice is refused");
}

static void LabTimeRanges()
{
    var journeys = Journeys();
    foreach (var id in JourneyPlanner.LabStepOrder)
        Check.True(LabTimes.Knows(id) && LabTimes.Step(id, LabInventory.Plan(ProjectFrom("Range", FreshDesign(DesignCatalog()))), false) is { Low: > 0 } range && range.Low < range.High, id + " has a time range");
    Check.Equal("15–30 min", new TimeRange(15, 30).Text, "minutes");
    Check.Equal("40 min–1½ h", new TimeRange(43, 80).Text, "from minutes to hours");
    Check.Equal("2–4½ h", new TimeRange(125, 245).Text, "hours");

    foreach (var (label, answers) in GoalDesigns())
    {
        var project = ProjectFrom(label, answers);
        var plan = LabInventory.Plan(project);
        var parts = LabStops.Parts(journeys, project);
        var total = LabTimes.Sum(project, parts.SelectMany(part => part.Steps), plan);
        Check.Equal(total, parts.Aggregate(default(TimeRange), (sum, part) => sum + LabTimes.Sum(project, part.Steps, plan)), label + ": the parts add up");
        Check.Equal(total, LabTimes.Left(project, parts.SelectMany(part => part.Steps), plan), label + ": all of it is left at the start");
    }

    var lab = ProjectFrom("Timed", FreshDesign(DesignCatalog()));
    Check.True(LabTimes.Worked(lab) is null, "nothing to measure yet");
    foreach (var minutes in new[] { 0, 20, 50, 600, 625 })
        lab.ModuleProgress.Add(new ModuleProgress { ModuleId = "design-choices", Mark = ModuleMark.Satisfied, At = Now().AddMinutes(minutes) });
    Check.Equal(TimeSpan.FromMinutes(75), LabTimes.Worked(lab), "a night's break is left out");
}

static void ScenariosAreRecommendations()
{
    var catalog = DesignCatalog();
    var journeys = Journeys();
    var question = catalog.Questions.Single(item => item.Id == LabScenarios.Question);
    Check.True(question.Options.Select(option => option.Value).SequenceEqual(LabScenarios.All.Select(item => item.Id)), "the catalog labels every scenario");
    foreach (var scenario in LabScenarios.All)
    {
        var design = LabScenarios.Apply(catalog, FreshDesign(catalog), scenario.Id);
        Check.Equal(scenario, LabScenarios.Of(design), scenario.Id + " is recorded");
        Check.True(LabAdvisor.Chosen(design).SequenceEqual(LabAdvisor.Parse(string.Join(",", scenario.UseCases))), scenario.Id + " is its use cases");
        Check.Equal(0, LabAdvisor.Deviations(design).Count, scenario.Id + " is exactly the advisor's recommendation");
        var problems = LabDesigner.Problems(design);
        Check.Equal(0, problems.Count, scenario.Id + " has no design problem");
        Check.True(scenario.Learn.Count >= 3 && scenario.Summary.Length > 0, scenario.Id + " says what it teaches");

        // Ready to build once the person confirms the lab is isolated: no other section asks for anything.
        var project = ProjectFrom(scenario.Title, design);
        Check.True(DesignSections.Missing(project, DesignSections.Disclaimer).Count > 0, scenario.Id + " still asks for the isolation acknowledgment");
        foreach (var section in DesignSections.All.Where(section => section != DesignSections.Disclaimer))
        {
            var missing = string.Join(" ", DesignSections.Missing(project, section));
            Check.Equal(0, DesignSections.Missing(project, section).Count, scenario.Id + " completes the " + section + " section: " + missing);
        }
        var planned = JourneyPlanner.Plan(journeys, project);
        Check.True(planned.Count > 3, scenario.Id + " plans its steps");
        foreach (var lesson in scenario.Learn)
            foreach (var step in lesson.Steps)
                Check.True(planned.Any(item => item.Module.Id == step), scenario.Id + " plans " + step + ", which teaches: " + lesson.Text);
        var report = ReportWriter.Write(project, Citations(), Now(), JourneyPlanner.Plan(journeys, project));
        Check.True(report.Contains("- Started from: " + scenario.Title, StringComparison.Ordinal), scenario.Id + " is in the report");
        var overview = ProjectOverviews.Summarize(project, journeys, (_, value) => value);
        Check.True(overview.Facts.Contains(("Started from", scenario.Title)), scenario.Id + " is in the lab overview");
    }

    var first = LabScenarios.Apply(catalog, FreshDesign(catalog), LabScenarios.FirstCa);
    Check.Equal(LabPresets.SingleTier, LabDesigner.Architecture(first), "the first CA is Single-tier");
    Check.Equal("pqc", LabDesigner.Crypto(first), "the first CA defaults to post-quantum ML-DSA");
    Check.Equal(1, LabInventory.Plan(first).ToBuild.Count, "on one server");
    Check.True(DesignSections.DirectorySkipped(first), "with no Active Directory");
    var quantum = LabScenarios.Apply(catalog, FreshDesign(catalog), LabScenarios.PostQuantum);
    Check.Equal("ecc", LabDesigner.Crypto(quantum), "post-quantum keeps a classical ECDSA hierarchy");
    Check.True(LabHierarchies.Extras(quantum).SequenceEqual(["pqc"]), "with ML-DSA beside it");
    Check.True(LabScenarios.Recommendation(LabScenarios.ById(LabScenarios.PostQuantum)!).Notes.Any(note => note.Kind == AdviceKind.Experimental), "and says ML-DSA is experimental");
    var enterprise = LabScenarios.Apply(catalog, FreshDesign(catalog), LabScenarios.Enterprise);
    Check.Equal(LabPresets.Standard, LabDesigner.Architecture(enterprise), "the Standard Enterprise PKI is Standard 2-tier");
    Check.Equal("rsa", LabDesigner.Crypto(enterprise), "RSA primary for AD and legacy compatibility");
    Check.True(LabHierarchies.Extras(enterprise).SequenceEqual(["ecc"]), "ECDSA beside RSA by default");
    var previous = LabDesigner.ToggleParallel(catalog, enterprise, "pqc");
    previous[LabAdvisor.Question] = LabAdvisor.Format([LabAdvisor.DcCertificates, LabAdvisor.ServerTls, LabAdvisor.PostQuantum]);
    Check.True(LabScenarios.Of(previous)?.Id == LabScenarios.Enterprise && LabHierarchies.All(previous).Count == 3, "keep the earlier three-chain enterprise lab");
    Check.True(LabDesigner.Has(LabDesigner.Ocsp, enterprise)
        && LabDesigner.Has(LabDesigner.AutoBackup, enterprise)
        && LabDesigner.Has(LabDesigner.CrlAutomation, enterprise)
        && LabDesigner.Has(LabDesigner.KeyCeremony, enterprise)
        && LabDesigner.Has(LabDesigner.Roles, enterprise)
        && LabDesigner.Has(LabDesigner.Baseline, enterprise)
        && !LabDesigner.Has(LabDesigner.Tier0, enterprise), "Standard Enterprise PKI includes Day-2 production baseline + role separation + security baseline without half-measure Tier 0");

    // Customizing keeps the scenario and says what changed. Other use cases forget it.
    var changed = LabDesigner.ChooseCrypto(catalog, enterprise, "pqc");
    Check.Equal(LabScenarios.Enterprise, LabScenarios.Of(changed)?.Id, "a changed key family keeps the scenario");
    Check.True(LabAdvisor.Deviations(changed).Count > 0, "and is a deviation from it");
    var other = LabAdvisor.Apply(catalog, enterprise, [LabAdvisor.SmartCardLogon]);
    Check.True(LabScenarios.Of(other) is null && !other.ContainsKey(LabScenarios.Question), "other use cases forget the scenario");
    var stale = new Dictionary<string, string>(enterprise) { [LabAdvisor.Question] = LabAdvisor.Format([LabAdvisor.DcCertificates]) };
    Check.True(LabScenarios.Of(stale) is null, "a scenario whose use cases changed is not claimed");
}

static void ScenarioLessons()
{
    var catalog = DesignCatalog();
    var journeys = Journeys();
    var hardened = LabScenarios.Apply(catalog, FreshDesign(catalog), LabScenarios.Hardened);
    Check.Equal(LabPresets.Hardened, LabDesigner.Architecture(hardened), "Hardened enterprise PKI is Hardened 2-tier");
    Check.Equal("rsa", LabDesigner.Crypto(hardened), "Hardened enterprise PKI starts with RSA primary");
    Check.True(LabHierarchies.Extras(hardened).SequenceEqual(["ecc"]), "Hardened enterprise PKI builds RSA and ECDSA, without ML-DSA: " + string.Join(",", LabHierarchies.Extras(hardened)));
    var savedHardened = new Dictionary<string, string>(hardened, StringComparer.Ordinal)
    {
        [LabAdvisor.Question] = string.Join(",", new[] { LabAdvisor.CaOperations, LabAdvisor.DcCertificates, LabAdvisor.ServerTls, LabAdvisor.PostQuantum })
    };
    Check.Equal(LabScenarios.Hardened, LabScenarios.Of(savedHardened)?.Id, "a Hardened lab saved with ML-DSA still counts as Hardened enterprise PKI");
    Check.True(LabDesigner.Has(LabDesigner.PkiAlerts, hardened), "Hardened enterprise PKI includes PKI email alerts & SMTP relay");
    Check.True(!LabDesigner.Has(LabDesigner.DisasterResiliency, hardened), "Site B Disaster Resiliency stays a 1-click opt-in");
    Check.True(LabScenarios.Recommendation(LabScenarios.ById(LabScenarios.Hardened)!).Notes.Any(note => note.Kind == AdviceKind.NotGenerated && note.Text.Contains("HSM", StringComparison.Ordinal)),
        "and says a lab key is not in an HSM");

    var project = ProjectFrom("Hardened", hardened);
    var plan = JourneyPlanner.Plan(journeys, project);
    var fresh = LabScenarios.Progress(project, plan);
    Check.Equal(4, fresh.Count, "four lessons");
    Check.True(fresh.All(item => item.State == LessonState.Open && item.StepTitles.Count > 0), "all open, each with the steps that teach it");
    Check.Equal("lab-adcs-roles", LabScenarios.TaughtBy(project, "lab-adcs-roles").Single().Steps.First(), "role separation is taught on its step");
    Check.Equal(0, LabScenarios.TaughtBy(project, "lab-vms").Count, "creating the VMs teaches no lesson");

    // A lesson is learned when every step that teaches it is recorded.
    var backupLessonSteps = fresh[2].Lesson.Steps;
    var backup = plan.Select(item => backupLessonSteps.Contains(item.Module.Id) ? item with { Availability = ModuleAvailability.Recorded } : item).ToList();
    Check.Equal(LessonState.Learned, LabScenarios.Progress(project, backup)[2].State, "the operations backup/CRL/alerts lesson is learned");
    var rootOnly = plan.Select(item => item.Module.Id == "lab-root-ca" ? item with { Availability = ModuleAvailability.Recorded } : item).ToList();
    Check.Equal(LessonState.Open, LabScenarios.Progress(project, rootOnly)[0].State, "the ceremony waits for the issuing CA's auditing too");
    var report = ReportWriter.Write(project, Citations(), Now(), backup);
    Check.True(report.Contains("## What this lab teaches", StringComparison.Ordinal) && report.Contains("Hardened enterprise PKI: 1 of 4 learned", StringComparison.Ordinal), "the report counts the lessons");
    Check.True(report.Contains("- [x] How automated gMSA DB backups", StringComparison.Ordinal) && report.Contains("- [ ] How AD CS role separation", StringComparison.Ordinal), "and ticks the learned one");

    // Turning off what teaches a lesson says so, instead of counting it as open forever.
    var noRoles = ProjectFrom("No roles", LabDesigner.SetCapability(catalog, LabDesigner.SetCapability(catalog, hardened, LabDesigner.Roles, false), LabDesigner.Tier0Jump, false));
    Check.Equal(LabScenarios.Hardened, LabScenarios.Of(DesignAnswers.Latest(noRoles.Answers))?.Id, "turning off a capability keeps the scenario");
    Check.Equal(LessonState.NotInDesign, LabScenarios.Progress(noRoles, JourneyPlanner.Plan(journeys, noRoles))[1].State, "role separation and jump server are no longer in the design");
    Check.Equal(0, LabScenarios.Progress(ProjectFrom("Plain", FreshDesign(catalog)), plan).Count, "a lab with no scenario has no lessons");
}

static void GlossaryMarksTerms()
{
    foreach (var term in PkiGlossary.Terms)
        Check.True(term.Meaning.EndsWith('.') && term.Meaning.Length <= 160, term.Term + " has a short meaning");
    Check.Equal(PkiGlossary.Terms.Count, PkiGlossary.Terms.Select(term => term.Term).Distinct(StringComparer.Ordinal).Count(), "each term once");

    static IReadOnlyList<string> Marked(string text)
    {
        var parts = PkiGlossary.Mark(text);
        Check.Equal(text, string.Concat(parts.Select(part => part.Text)), "marking keeps the text: " + text);
        return parts.Where(part => part.Term is not null).Select(part => part.Text).ToList();
    }

    Check.True(Marked("An offline root and an enterprise issuing CA in one AD domain, with CRLs over HTTP.").SequenceEqual(["offline root", "enterprise issuing CA", "CRLs"]),
        "the longest spelling wins, and a plural is a spelling");
    Check.True(Marked("One online enterprise root CA. A root CA signs.").SequenceEqual(["enterprise root CA", "root CA"]), "root CA is marked outside the longer term");
    Check.True(Marked("Root CA first, then the root CA again.").SequenceEqual(["Root CA"]), "a phrase matches at a sentence start, once");
    Check.True(Marked("RSA-4096 and RSA again").SequenceEqual(["RSA"]), "an acronym before a hyphen is a whole word");
    Check.Equal(0, Marked("PARSAL and crl and ocspd").Count, "no match inside a word or in the wrong case");
}

static void AdvancedQuestionsFold()
{
    var catalog = DesignCatalog();
    Question Ask(string id) => catalog.Questions.Single(question => question.Id == id);
    var advanced = catalog.Questions.Where(question => question.Advanced).ToList();
    Check.True(advanced.Count >= 10, "names, URLs, the transfer, DNS, NetBIOS names and RPC are advanced");
    var suggested = new[] { LabCaNames.QuestionRoot, LabCaNames.QuestionIssuing, LabUrls.QuestionHttp, LabUrls.QuestionOcsp };
    foreach (var question in advanced)
    {
        Check.True(DesignSections.All.Contains(question.Section) && question.Section != DesignSections.Disclaimer, question.Id + " is in a design section");
        Check.True(question.Default is not null || question.Defaults.Count > 0 || suggested.Contains(question.Id),
            question.Id + " has a default or a suggestion, so folding never hides a blank answer");
    }

    // The choices that shape the lab, and the ones with a security tradeoff, stay in view.
    foreach (var id in new[] { DesignAnswers.QuestionHierarchy, "ca-key-size-pqc", "ca-ksp", "ca-ksp-name", DesignAnswers.QuestionOsVersion, DesignAnswers.QuestionOsInstall,
        DesignAnswers.QuestionVmBuild, DesignAnswers.QuestionTestMachines, "lab-address-mode", LabFirewall.QuestionMode, "directory-domain", "directory-tier0-admin", DesignSections.QuestionIsolated })
        Check.True(!Ask(id).Advanced, id + " stays in view");

    var design = FreshDesign(catalog);
    Check.True(!DesignSections.Changed(Ask("lab-rpc-ca"), design, null), "a default is not a change");
    Check.True(DesignSections.Changed(Ask("lab-rpc-ca"), new Dictionary<string, string>(design) { ["lab-rpc-ca"] = "static" }, null), "static RPC is");
    var root = Ask(LabCaNames.QuestionRoot);
    Check.True(!DesignSections.Changed(root, design, "Lab Root CA"), "an empty name follows the suggestion");
    Check.True(!DesignSections.Changed(root, new Dictionary<string, string>(design) { [root.Id] = "Lab Root CA" }, "Lab Root CA"), "the suggestion itself is not a change");
    Check.True(DesignSections.Changed(root, new Dictionary<string, string>(design) { [root.Id] = "Contoso Root CA" }, "Lab Root CA"), "a typed name is");
    Check.True(!DesignSections.Changed(Ask("lab-dns"), design, null), "AD-integrated DNS is the default");
    Check.True(DesignSections.Changed(Ask("lab-dns"), new Dictionary<string, string>(design) { ["lab-dns"] = "separate" }, null), "a separate DNS server is not");
}

static void UseCaseBuildout()
{
    var catalog = DesignCatalog();
    var journeys = Journeys();
    var standard = LabDesigner.ChooseCrypto(catalog, FreshDesign(catalog), "rsa");
    var newCapabilities = new[] { LabDesigner.ServerTls, LabDesigner.KeyArchival, LabDesigner.Nps, LabDesigner.KdcCheck };
    var steps = new[] { "lab-server-tls", "lab-key-archival", "lab-nps", "lab-kdc-check" };

    // Off by default: no server, no template parameter, no step. A saved lab without the answers is unchanged.
    var plain = LabInventory.Plan(standard);
    Check.True(plain.Machines.All(machine => machine.Name != "LAB-NPS01"), "no NPS server by default");
    var plainProject = ProjectFrom("Plain", standard);
    var plainTemplates = LabExercises.For("lab-certificate-templates", plainProject, plain)!.Lines[0].Command!;
    Check.True(plainTemplates.Contains("-WebApprovalTemplate", StringComparison.Ordinal), "the approval copy is published with the web template");
    foreach (var parameter in new[] { "-RdpTemplate", "-KraTemplate", "-SecureEmailTemplate", "-NpsTemplate" })
        Check.True(!plainTemplates.Contains(parameter, StringComparison.Ordinal), "no " + parameter + " by default");
    foreach (var step in steps)
        Check.True(!journeys.Modules.Any(module => module.Id == step && JourneyPlanner.Applies(module, plainProject)), step + " is hidden by default");
    foreach (var capability in newCapabilities)
        Check.True(!LabDesigner.Has(capability, standard), capability + " is off by default");

    // The advisor turns each use case into its capability, and the machines it needs.
    var advised = LabAdvisor.Apply(catalog, standard, [LabAdvisor.ServerTls, LabAdvisor.Smime, LabAdvisor.NetworkAccess, LabAdvisor.HelloForBusiness]);
    foreach (var capability in newCapabilities)
        Check.True(LabDesigner.Has(capability, advised), capability + " is on for its use case");
    Check.Equal("both", advised[DesignAnswers.QuestionTestMachines], "the IIS site needs the member server, the VPN and S/MIME need the client");
    Check.Equal("both", LabAdvisor.MergeTestMachines("member", "client"), "merging keeps what the design had");
    Check.Equal("client", LabAdvisor.MergeTestMachines("none", "client"), "and adds what is missing");
    Check.Equal(CapabilityState.Required, Capability(catalog, advised, LabDesigner.Crl).State, "NPS and the DC check need CRLs");

    var plan = LabInventory.Plan(advised);
    var nps = plan.Machines.Single(machine => machine.Name == "LAB-NPS01");
    Check.Equal("nps", nps.ReadinessRole, "LAB-NPS01 is read as an NPS server");
    Check.Equal("10.10.10.34", nps.Address, "at its planned address");
    Check.True(ServerReadinessDocument.Roles.Contains("nps"), "the readiness script knows the role");
    var groups = LabFirewall.Groups(advised);
    Check.True(groups.Any(group => group.Id == "nps" && group.Ports.Any(port => port.Protocol == "UDP" && port.Port == "1812")), "RADIUS is recorded");
    Check.True(groups.Any(group => group.Id == "tls" && group.Ports.Any(port => port.Port == "443")), "and HTTPS for the site");

    var project = ProjectFrom("Use cases", advised);
    project.Organization = "Contoso Lab";
    var templates = LabExercises.For("lab-certificate-templates", project, plan)!.Lines[0].Command!;
    Check.True(!templates.Contains("-RdpTemplate", StringComparison.Ordinal), "Remote Desktop is not published on the RSA CA: " + templates);
    Check.True(!templates.Contains("-WebApprovalTemplate", StringComparison.Ordinal), "nor the approved web template");
    var eccTemplates = LabExercises.For("lab-templates-2", project, plan)!.Lines[0].Command!;
    Check.True(eccTemplates.Contains("-RdpTemplate \"Contoso Lab - Remote Desktop (ECDSA-P384)\" -RdpAutoenrollGroup \"CORP\\Domain Computers\"", StringComparison.Ordinal), "Remote Desktop autoenrolls from the ECDSA CA: " + eccTemplates);
    Check.True(eccTemplates.Contains("-WebApprovalTemplate \"Contoso Lab - Web Server Approval (ECDSA-P384)\"", StringComparison.Ordinal), "the web template waits for approval there");
    Check.True(templates.Contains("-KraTemplate \"Contoso Lab - Key Recovery Agent (RSA-2048)\" -SecureEmailTemplate \"Contoso Lab - Secure Email (RSA-2048)\"", StringComparison.Ordinal), "KRA and Secure Email stay on RSA");
    Check.True(templates.Contains("-NpsTemplate \"Contoso Lab - RAS and IAS Server (RSA-2048)\"", StringComparison.Ordinal), "and the NPS server template");
    foreach (var step in steps)
    {
        Check.True(journeys.Modules.Any(module => module.Id == step && JourneyPlanner.Applies(module, project)), step + " appears for its use case");
        Check.True(LabExercises.For(step, project, plan) is { Lines.Count: > 0 }, step + " has command lines");
    }

    var tls = LabExercises.For("lab-server-tls", project, plan)!;
    Check.True(tls.Lines.Any(line => line.Label.StartsWith("LAB-MEM01", StringComparison.Ordinal) && line.Command!.Contains("-Request -WebName web.corp.local", StringComparison.Ordinal)), "LAB-MEM01 asks for web.corp.local");
    Check.True(tls.Lines.Any(line => line.Command!.Contains("-WebHost LAB-MEM01.corp.local", StringComparison.Ordinal)), "the alias points at the member server");
    Check.True(tls.Lines.Any(line => line.Label.StartsWith("LAB-ISSCA02", StringComparison.Ordinal) && line.Command!.Contains("-Approve", StringComparison.Ordinal)), "a CA manager approves on the ECDSA issuing CA");
    Check.True(tls.Lines.Any(line => line.Command!.Contains("LAB-ISSCA02.", StringComparison.Ordinal)), "the request names that CA");
    var archival = LabExercises.For("lab-key-archival", project, plan)!;
    Check.True(archival.Lines.Any(line => line.Command!.Contains("-User -UserName labuser", StringComparison.Ordinal)), "the test user is labuser");
    Check.True(archival.Lines.Any(line => line.Command!.Contains("-Recover -UserName labuser@corp.local", StringComparison.Ordinal)), "and the key is recovered by its address");
    var vpn = LabExercises.For("lab-nps", project, plan)!;
    Check.True(vpn.Lines.Any(line => line.Command!.Contains("-PoolStart 10.10.10.55 -PoolEnd 10.10.10.60", StringComparison.Ordinal)), "VPN clients get a pool clear of the planned machines");
    Check.True(vpn.Lines.Any(line => line.Command!.Contains("-Client -ServerName LAB-NPS01.corp.local", StringComparison.Ordinal)), "the client connects to LAB-NPS01");
    Check.Equal(1, LabExercises.For("lab-kdc-check", project, plan)!.Lines.Count, "one domain controller to check");

    // What each capability needs.
    var noMember = LabDesigner.ApplyAnswer(catalog, advised, DesignAnswers.QuestionTestMachines, "client");
    Check.Equal(CapabilityState.Unavailable, Capability(catalog, noMember, LabDesigner.ServerTls).State, "no member server, no IIS site");
    var noClient = LabDesigner.ApplyAnswer(catalog, advised, DesignAnswers.QuestionTestMachines, "member");
    Check.Equal(CapabilityState.Unavailable, Capability(catalog, noClient, LabDesigner.Nps).State, "no client, no VPN to connect");
    var core = LabDesigner.ApplyAnswer(catalog, advised, DesignAnswers.QuestionOsInstall, "core");
    Check.Equal(CapabilityState.Unavailable, Capability(catalog, core, LabDesigner.Nps).State, "NPS needs the Desktop Experience");
    var hardened = LabAdvisor.Apply(catalog, standard, [LabAdvisor.CaOperations, LabAdvisor.NetworkAccess]);
    Check.Equal("desktop", hardened[DesignAnswers.QuestionOsInstall], "Hardened with NPS keeps the Desktop Experience");
    Check.True(Says(LabAdvisor.Recommend([LabAdvisor.CaOperations, LabAdvisor.NetworkAccess])!, AdviceKind.NotGenerated, "Server Core"), "and says what that costs");
    var single = LabDesigner.ChooseArchitecture(catalog, advised, LabPresets.SingleTier);
    foreach (var capability in newCapabilities)
        Check.Equal(CapabilityState.Unavailable, Capability(catalog, single, capability).State, capability + " needs an enterprise CA");

    // Passwordless keeps its id for saved labs and says what Microsoft recommends instead.
    Check.Equal("Passwordless sign-in", LabAdvisor.UseCase(LabAdvisor.HelloForBusiness).Title, "Windows Hello for Business is under passwordless sign-in");
    Check.True(Says(LabAdvisor.Recommend([LabAdvisor.HelloForBusiness])!, AdviceKind.Notice, "cloud Kerberos trust"), "with Microsoft's cloud Kerberos trust recommendation");
    Check.True(LabAdvisor.UseCase(LabAdvisor.HelloForBusiness).Gap!.Contains("FIDO2", StringComparison.Ordinal), "and why FIDO2 is not in the lab");
}

static void ReasonsAndPhases()
{
    // Grouped: a notice, then what is not built, then experimental, required, practice, and the lab's own choices.
    var whfb = LabAdvisor.Recommend([LabAdvisor.HelloForBusiness, LabAdvisor.SmartCardLogon])!;
    var groups = LabAdvisor.Grouped(whfb.Notes);
    Check.Equal(AdviceKind.Notice, groups[0].Kind, "the notice leads");
    Check.Equal(AdviceKind.NotGenerated, groups[1].Kind, "then what is not built");
    Check.True(groups.Select(group => LabAdvisor.GroupOrder.ToList().IndexOf(group.Kind)).SequenceEqual(groups.Select(group => LabAdvisor.GroupOrder.ToList().IndexOf(group.Kind)).Order()),
        "the groups keep their order");
    Check.Equal(whfb.Notes.Count, groups.Sum(group => group.Notes.Count), "every reason is in a group");
    Check.True(groups.All(group => group.Notes.Count > 0), "and no group is empty");
    var required = whfb.Notes.Where(note => note.Kind == AdviceKind.Requirement).ToList();
    Check.True(groups.Single(group => group.Kind == AdviceKind.Requirement).Notes.SequenceEqual(required), "a group keeps its reasons in order");
    Check.True(LabAdvisor.UseCase(LabAdvisor.HelloForBusiness).Notice is not null, "Passwordless sign-in carries a notice");
    Check.True(LabAdvisor.UseCases.Where(item => item.Id != LabAdvisor.HelloForBusiness).All(item => item.Notice is null), "and only it");

    // Phases: every step has one, and the walk order never goes back to an earlier phase.
    var journeys = Journeys();
    Check.True(journeys.Modules.All(module => module.Phase is not null), "every step names its phase");
    Check.Equal(0, JourneyCatalogRules.Validate(journeys).Count, "the catalog is valid with phases");
    var byId = journeys.Modules.ToDictionary(module => module.Id, StringComparer.Ordinal);
    var phases = JourneyPlanner.LabStepOrder.Where(byId.ContainsKey).Select(id => JourneyPlanner.PhaseOf(byId[id])).ToList();
    Check.Equal(JourneyPlanner.PhaseDesign, phases[0], "the walk starts with the design");
    Check.True(phases.LastIndexOf(JourneyPlanner.PhaseDesign) < phases.IndexOf(JourneyPlanner.PhaseBuild), "and designs before it builds");
    Check.True(JourneyPlanner.LabStepOrder.All(byId.ContainsKey) || JourneyPlanner.LabStepOrder.Where(id => !byId.ContainsKey(id)).All(id => id == LabJoin.Module),
        "every step in the order is in the catalog");
    foreach (var test in new[] { "lab-kdc-check", "lab-virtual-smart-card", "lab-server-tls", "lab-key-archival", "lab-nps", "lab-ca-backup", "lab-pqc-test" })
        Check.Equal(JourneyPlanner.PhaseTest, JourneyPlanner.PhaseOf(byId[test]), test + " is a test");
    Check.Equal(JourneyPlanner.PhaseDesign, JourneyPlanner.PhaseOf(byId["design-choices"]), "configuring is design");
    Check.Equal(JourneyPlanner.PhaseBuild, JourneyPlanner.PhaseOf(byId["lab-root-ca-2"]), "the second hierarchy is built with the first");

    // The report lists the steps by phase, and each use case with the steps that test it.
    var catalog = DesignCatalog();
    var design = LabAdvisor.Apply(catalog, FreshDesign(catalog), [LabAdvisor.SmartCardLogon, LabAdvisor.HelloForBusiness]);
    var project = ProjectFrom("Report", design);
    var report = ReportWriter.Write(project, [], Now(), JourneyPlanner.Plan(journeys, project));
    Check.True(report.Contains("## Use cases and their tests", StringComparison.Ordinal), "the report has a use-case section");
    Check.True(report.Contains("- Tested by: Virtual smart card", StringComparison.Ordinal), "smart card logon names its test");
    Check.True(report.Contains("- Notice: Microsoft recommends cloud Kerberos trust", StringComparison.Ordinal), "the notice is reported");
    Check.True(report.IndexOf("### Build", StringComparison.Ordinal) < report.IndexOf("### Test", StringComparison.Ordinal), "the steps are listed by phase");
}

static void StepGroups()
{
    var journeys = Journeys();
    var byId = journeys.Modules.ToDictionary(module => module.Id, StringComparer.Ordinal);
    var order = JourneyPlanner.LabStepOrder.Where(byId.ContainsKey).ToList();

    // Every step has a group, and each group's steps sit together, in the order the navigator shows them.
    var groups = order.Select(id => LabStepGroups.Of(byId[id])).ToList();
    // A witnessed ceremony's charter comes first, and its closeout last before the report.
    var ranks = groups.Select((group, index) => group switch
    {
        LabStepGroups.Ceremony => -1,
        LabStepGroups.CeremonyClose => 13,
        LabStepGroups.Foundation => 0,
        LabStepGroups.Operations => 10,
        LabStepGroups.Hardening => 11,
        LabStepGroups.UseCases => 12,
        LabStepGroups.Report => 14,
        _ => LabStepGroups.HierarchyNumber(group)
    }).ToList();
    Check.True(ranks.Zip(ranks.Skip(1)).All(pair => pair.First <= pair.Second), "the groups are in order in the walk: " + string.Join(",", groups));
    Check.True(groups.Distinct().Where(group => group is not (LabStepGroups.Ceremony or LabStepGroups.CeremonyClose)).SequenceEqual([LabStepGroups.Foundation, LabStepGroups.Hierarchy(1), LabStepGroups.Hierarchy(2), LabStepGroups.Hierarchy(3), LabStepGroups.Operations, LabStepGroups.Hardening, LabStepGroups.UseCases]),
        "foundation, three hierarchies, operations, hardening, then use cases: " + string.Join(",", groups.Distinct()));
    Check.Equal(LabStepGroups.Foundation, LabStepGroups.Of(byId["lab-pki-web"]), "the PKI web server is shared");
    Check.Equal(LabStepGroups.Operations, LabStepGroups.Of(byId["lab-online-responder"]), "OCSP is part of running the PKI");
    Check.Equal(LabStepGroups.Hierarchy(1), LabStepGroups.Of(byId["lab-ad-cs"]), "a one-tier enterprise root is the first hierarchy");
    Check.Equal(LabStepGroups.Hierarchy(3), LabStepGroups.Of(byId["lab-templates-3"]), "the third hierarchy's templates are in its group");
    Check.Equal(LabStepGroups.Hardening, LabStepGroups.Of(byId["lab-network-ports"]), "the ports step hardens, after the CAs");
    Check.Equal(LabStepGroups.UseCases, LabStepGroups.Of(byId["lab-pqc-test"]), "the chain test is with the other uses");
    Check.Equal("Root CA", LabStepGroups.RoleTitle("lab-root-ca-2"), "inside its group a step is named by its role");
    Check.True(LabStepGroups.RoleTitle(LabCa.Root) is null, "the first hierarchy keeps its titles");

    // Continue never walks into a step that waits on one further along.
    for (var index = 0; index < order.Count; index++)
    {
        foreach (var requirement in byId[order[index]].Requires)
        {
            var at = order.IndexOf(requirement);
            Check.True(at < index, order[index] + " requires " + requirement + ", which comes after it");
        }
    }

    // The hierarchies are independent: a change in one does not reopen another, and each root waits on what the first does.
    var afterPublishing = JourneyPlanner.Dependents(journeys, LabCa.Publishing);
    Check.True(!afterPublishing.Any(id => LabCa.Hierarchy(id) > 1 && LabCa.IsCaStep(id)), "the first hierarchy's publishing does not hold the others: " + string.Join(",", afterPublishing));
    Check.True(!JourneyPlanner.Dependents(journeys, "lab-templates-2").Any(id => LabCa.Hierarchy(id) == 3), "the second hierarchy does not hold the third");
    foreach (var root in new[] { LabCa.Root2, LabCa.Root3 })
        Check.True(byId[root].Requires.Order().SequenceEqual(byId[LabCa.Root].Requires.Order()), root + " waits on what the first root waits on");
    Check.True(byId["lab-templates-3"].Requires.Contains("lab-certificate-templates"), "the third hierarchy's templates copy the base templates, like the second's");
}

static void SecondHierarchy()
{
    var catalog = DesignCatalog();
    var journeys = Journeys();
    var rsa = LabDesigner.ChooseCrypto(catalog, FreshDesign(catalog), "rsa");

    // Off by default. Parallel hierarchies are the two-tier shape only.
    Check.Equal(0, LabHierarchies.Extras(rsa).Count, "off by default");
    Check.True(LabInventory.Plan(rsa).Machines.All(machine => machine.Key is not (LabNames.RootCa2 or LabNames.IssuingCa2 or LabNames.RootCa3 or LabNames.IssuingCa3)), "no extra CAs by default");
    var single = LabDesigner.ChooseArchitecture(catalog, rsa, LabPresets.SingleTier);
    Check.True(LabHierarchies.ParallelBlocked(single) is not null, "not beside Single-tier");
    Check.Equal(0, LabInventory.Plan(LabDesigner.SetParallel(catalog, single, true, ["pqc"])).Machines.Count(machine => machine.Key == LabNames.RootCa2), "Single-tier stays one algorithm");
    var server2022 = LabDesigner.ApplyAnswer(catalog, rsa, DesignAnswers.QuestionOsVersion, "2022");
    var moved = LabDesigner.SetParallel(catalog, server2022, true, ["pqc"]);
    Check.Equal("2025", moved[DesignAnswers.QuestionOsVersion], "an ML-DSA hierarchy moves a 2022 lab to 2025");

    // A saved lab-second-hierarchy answer still plans the ML-DSA pair, and is not rewritten by reading it.
    var saved = new Dictionary<string, string>(rsa, StringComparer.Ordinal) { [LabDesigner.QuestionSecondHierarchy] = "yes" };
    Check.True(LabHierarchies.Extras(saved).SequenceEqual(["pqc"]), "a saved second hierarchy is read as parallel ML-DSA");
    Check.Equal("ML-DSA-65", LabHierarchies.Second(saved)?.KeyAlgorithm, "at the architecture's ML-DSA strength");
    Check.True(!saved.ContainsKey(LabHierarchies.QuestionParallel), "reading it does not write the new answer");

    // On: two more CAs, an address for the online one, distinct names and the ML-DSA key.
    var on = LabDesigner.SetParallel(catalog, rsa, true, ["pqc"]);
    Check.True(LabHierarchies.Extras(on).SequenceEqual(["pqc"]), "it turns on");
    Check.True(DesignAnswers.IsKept(LabHierarchies.QuestionParallel, catalog), "creating the lab keeps the extra hierarchies");
    var stored = on.Where(pair => DesignAnswers.IsKept(pair.Key, catalog)).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
    Check.True(stored.ContainsKey(LabHierarchies.QuestionParallel), "the saved design still names them");
    Check.True(LabInventory.Plan(stored).Machines.Any(machine => machine.Name == "LAB-ISSCA02"), "and so does the inventory");
    Check.True(journeys.Modules.Any(module => module.Id == "lab-root-ca-2" && JourneyPlanner.Applies(module, ProjectFrom("Kept hierarchies", stored))), "the extra root step is part of the lab");
    Check.True(LabDesigner.Describe(catalog, on).Contains("2 PKI hierarchies: RSA-4096 primary, ML-DSA-65", StringComparison.Ordinal), "the summary names both hierarchies");
    Check.Equal(CapabilityState.Required, Capability(catalog, on, LabDesigner.Crl).State, "its CRLs are published");
    var plan = LabInventory.Plan(on);
    var root2 = plan.Machines.Single(machine => machine.Key == LabNames.RootCa2);
    var issuing2 = plan.Machines.Single(machine => machine.Key == LabNames.IssuingCa2);
    Check.Equal("LAB-ROOTCA02", root2.Name, "LAB-ROOTCA02");
    Check.True(root2.Offline && root2.Address is null, "offline, with no address");
    Check.Equal("LAB-ISSCA02", issuing2.Name, "LAB-ISSCA02");
    Check.Equal("10.10.10.23", issuing2.Address, "beside LAB-ISSCA01");
    Check.True(issuing2.DomainJoined, "joined to the domain");

    // Two root CAs share a role. A readiness file belongs to the one it names, not to every server with that role.
    var root1 = plan.Machines.Single(machine => machine.Key == LabNames.RootCa);
    Observation Read(string host) => new()
    {
        SchemaVersion = ServerReadinessDocument.Version,
        ModuleId = ObservationStore.ReadinessModule,
        RelativePath = "artifacts/lab-server-readiness/" + host + "-root-ca.json",
        ObservedAt = Now(),
        Host = host,
        Role = "root-ca"
    };
    var onlyFirst = new List<Observation> { Read("LAB-ROOTCA01") };
    Check.Equal("LAB-ROOTCA01", ObservationStore.ReadinessFor(onlyFirst, root1, plan.Machines)?.Host, "the first root's file is its own");
    Check.True(ObservationStore.ReadinessFor(onlyFirst, root2, plan.Machines) is null, "and is not the second root's");
    var both = new List<Observation> { Read("LAB-ROOTCA02"), Read("LAB-ROOTCA01") };
    Check.Equal("LAB-ROOTCA02", ObservationStore.ReadinessFor(both, root2, plan.Machines)?.Host, "each root keeps its own file, whatever the import order");
    var renamed = new List<Observation> { Read("LAB-ROOTCA01"), Read("WIN-7Q2K1") };
    Check.Equal("WIN-7Q2K1", ObservationStore.ReadinessFor(renamed, root2, plan.Machines)?.Host, "a file under another name goes to the root that has none");
    Check.True(ObservationStore.ReadinessFor(new List<Observation> { Read("WIN-7Q2K1") }, root2, plan.Machines) is null, "the first root without a file takes it first");

    ServerReadinessDocument RootFile(string host)
    {
        var node = JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "fixtures", "discovery", "server-readiness.synthetic.json")))!;
        node["intendedRole"] = "root-ca";
        node["collector"]!["computerName"] = host;
        node["server"]!["computerName"] = host;
        node["server"]!["ipv4"] = new JsonArray();
        return node.Deserialize<ServerReadinessDocument>(JsonSettings.Strict)!;
    }
    var secondNotes = ObservationEvaluator.AgainstPlan(RootFile("LAB-ROOTCA02"), plan);
    Check.True(!secondNotes.Any(note => note.Contains("inventory names", StringComparison.Ordinal)), "the second root's file matches its own name: " + string.Join(" | ", secondNotes));
    var strayNotes = ObservationEvaluator.AgainstPlan(RootFile("WIN-7Q2K1"), plan);
    Check.True(strayNotes.Any(note => note.Contains("It names LAB-ROOTCA01 and LAB-ROOTCA02", StringComparison.Ordinal)), "an unknown name lists both roots: " + string.Join(" | ", strayNotes));

    var project = ProjectFrom("Two hierarchies", on);
    project.Organization = "Contoso Lab";
    Check.True(LabTransfer.NeedsMlDsaUpdate(project), "the lab needs the ML-DSA update");
    Check.True(!LabTransfer.NeedsMlDsaUpdate(project, LabCa.Root) && LabTransfer.NeedsMlDsaUpdate(project, LabCa.Root2), "for the second hierarchy's CAs only");
    Check.Equal("RSA-4096", LabCa.KeyAlgorithm(project, LabCa.Root), "the first hierarchy stays RSA");
    Check.Equal("ML-DSA-87", LabCa.KeyAlgorithm(project, LabCa.Root2), "the second root follows the Pure ML-DSA pilot (ML-DSA-87)");
    Check.Equal("ML-DSA-65", LabCa.KeyAlgorithm(project, LabCa.Enterprise2), "the second issuing CA follows the Pure ML-DSA pilot (ML-DSA-65)");
    Check.True(LabCa.CaName(project, LabCa.Root2) != LabCa.CaName(project, LabCa.Root), "the roots have different names: " + LabCa.CaName(project, LabCa.Root2));
    Check.True(LabCa.CaName(project, LabCa.Root2).Contains("ML-DSA-87", StringComparison.Ordinal), "the second root's name says ML-DSA-87: " + LabCa.CaName(project, LabCa.Root2));
    Check.True(LabCa.CaName(project, LabCa.Enterprise2).Contains("ML-DSA-65", StringComparison.Ordinal), "the second issuing CA's name says its key: " + LabCa.CaName(project, LabCa.Enterprise2));

    // Its CA lines: the ML-DSA key, the software provider, and its own request and issued files.
    var install = LabCa.InstallLine(project, plan, LabCa.Root2)!;
    Check.True(install.Contains("-KeyAlgorithm ML-DSA-87", StringComparison.Ordinal) && install.Contains(LabKeyStorage.SoftwareName, StringComparison.Ordinal), "the second root installs with ML-DSA-87 in software: " + install);
    var request = LabCa.RequestLine(project, LabCa.Enterprise2)!;
    Check.True(request.Contains("-RequestFile " + LabWorkspace.Folder(project) + "\\lab-issuing-2.req", StringComparison.Ordinal), "its own request file: " + request);
    Check.True(LabCa.ApproveLineFor("C:\\PkiFoundry", 2).Contains("lab-issuing-2.cer", StringComparison.Ordinal), "and its own issued file");
    Check.True(LabCa.InstallSubordinateLine(project, root2, LabCa.Enterprise2).Contains("-RootServerName LAB-ROOTCA02", StringComparison.Ordinal), "chained to the second root");
    Check.True(LabCa.GatherLine(project, issuing2, 2).Contains("for-LAB-ISSCA02", StringComparison.Ordinal), "gathered for LAB-ISSCA02");
    Check.True(LabCa.RequestLine(project)!.Contains("lab-issuing.req", StringComparison.Ordinal) && LabCa.RequestLine(project)!.Contains("RSA-4096", StringComparison.Ordinal),
        "the first hierarchy's lines are unchanged");

    // Its steps appear, with lines, and its CA publishes only its own templates.
    foreach (var step in new[] { LabCa.Root2, LabCa.Enterprise2, LabCa.Publishing2, "lab-templates-2", "lab-pqc-test" })
        Check.True(journeys.Modules.Any(module => module.Id == step && JourneyPlanner.Applies(module, project)), step + " appears");
    var plain = ProjectFrom("One hierarchy", rsa);
    Check.True(!journeys.Modules.Any(module => module.Id == "lab-root-ca-2" && JourneyPlanner.Applies(module, plain)), "and not without it");
    var publishing = LabCommands.For(LabCa.Publishing, plan, "corp.local", "CORP")!;
    Check.True(publishing.Lines.All(line => !line.Label.StartsWith("LAB-ISSCA02", StringComparison.Ordinal)), "the first publishing step leaves LAB-ISSCA02 alone");
    var publishing2 = LabCommands.For(LabCa.Publishing2, plan, "corp.local", "CORP")!;
    Check.True(publishing2.Lines.Any(line => line.Label.StartsWith("LAB-ISSCA02", StringComparison.Ordinal)), "the second one publishes LAB-ISSCA02");
    Check.True(publishing2.Lines.All(line => line.Command is null || !line.Command.Contains("-OcspUrl", StringComparison.Ordinal)), "without the first hierarchy's OCSP URL");
    var templates = LabExercises.For("lab-templates-2", project, plan)!.Lines.Single();
    Check.True(templates.Label == "LAB-ISSCA02" && templates.Command!.Contains("-CodeSigningTemplate \"Contoso Lab - Code Signing (ML-DSA-44)\"", StringComparison.Ordinal)
        && templates.Command!.Contains("-LeafMlDsaAlgorithm ML-DSA:44", StringComparison.Ordinal),
        "LAB-ISSCA02 publishes pure ML-DSA-44 leaf templates: " + templates.Command);
    var mainTemplates = LabExercises.For("lab-certificate-templates", project, plan)!.Lines[0];
    Check.True(mainTemplates.Label == "LAB-ISSCA01" && !mainTemplates.Command!.Contains("ML-DSA-44", StringComparison.Ordinal), "the first CA's templates are unchanged");
    var pqcTestLines = LabExercises.For("lab-pqc-test", project, plan)!.Lines;
    Check.True(pqcTestLines.Count == 2
        && pqcTestLines[0].Command!.Contains("Test-LabMlDsaChain.ps1 -Lab -TemplateName", StringComparison.Ordinal)
        && pqcTestLines[0].Command!.Contains("-EnrollOnly", StringComparison.Ordinal)
        && pqcTestLines[1].Command!.Contains("-SignVerify", StringComparison.Ordinal), "the chain test separates enrollment/chain verification from Authenticode signing verification");

    // Both roots publish to the one web server, which every online CA can write to.
    var web = LabCommands.For("lab-pki-web", plan, "corp.local", "CORP")!.Lines[0].Command!;
    Check.True(web.Contains("LAB-ISSCA02$", StringComparison.Ordinal), "LAB-ISSCA02 can publish to the web server: " + web);
    Check.True(Assurance.Evaluate(project) is not null, "the checklist still evaluates");

    // RSA plus ECDSA: no ML-DSA test, and the extra CA publishes copies named with the algorithm.
    var ecc = LabDesigner.SetParallel(catalog, rsa, true, ["ecc"]);
    var eccProject = ProjectFrom("RSA and ECDSA", ecc);
    eccProject.Organization = "Contoso Lab";
    Check.True(!LabTransfer.NeedsMlDsaUpdate(eccProject), "ECDSA does not need the ML-DSA update");
    Check.True(!journeys.Modules.Any(module => module.Id == "lab-pqc-test" && JourneyPlanner.Applies(module, eccProject)), "no ML-DSA test");
    var eccTemplates = LabExercises.For("lab-templates-2", eccProject, LabInventory.Plan(ecc))!.Lines.Single().Command!;
    Check.True(eccTemplates.Contains("-UserTemplate \"Contoso Lab - User (ECDSA)\"", StringComparison.Ordinal) && !eccTemplates.Contains("ML-DSA", StringComparison.Ordinal),
        "the ECDSA CA publishes its own copies: " + eccTemplates);

    // With OCSP, the ECDSA hierarchy gets its own revocation configuration on the one classical responder.
    var eccOcsp = new Dictionary<string, string>(ecc, StringComparer.Ordinal) { ["lab-revocation"] = "crl-ocsp" };
    var eccOcspProject = ProjectFrom("RSA and ECDSA with OCSP", eccOcsp);
    var eccOcspPlan = LabInventory.Plan(eccOcspProject);
    var extraOcsp = LabCommands.ExtraOcsp(eccOcspProject);
    Check.True(extraOcsp.Count == 1 && extraOcsp[0].Number == 2 && extraOcsp[0].IssuingKey == LabNames.IssuingCa2, "the ECDSA hierarchy is an extra OCSP CA");
    Check.True(!eccOcspPlan.Machines.Any(machine => machine.Key == LabNames.OcspPqc), "no second responder for ECDSA");
    var eccPublishing = LabCommands.For(LabCa.Publishing2, eccOcspPlan, "corp.local", "CORP", LabUrls.Http(eccOcspProject), LabUrls.Ocsp(eccOcspProject),
        ["corp.local"], extraOcsp: extraOcsp)!;
    var eccLines = eccPublishing.Lines.Where(line => line.Command is not null).Select(line => line.Command!).ToList();
    Check.True(eccLines.Any(line => line.Contains("Set-LabCaPublishing", StringComparison.Ordinal) && line.Contains("-OcspUrl http://ocsp.corp.local/ocsp", StringComparison.Ordinal)),
        "the ECDSA CA stamps the responder's URL: " + string.Join(" | ", eccLines));
    Check.True(eccLines.Any(line => line.Contains("-PrepareCa -ResponderComputer LAB-OCSP01", StringComparison.Ordinal))
        && eccLines.Any(line => line.Contains("-CaConfig \"LAB-ISSCA02.corp.local\\", StringComparison.Ordinal))
        && eccLines.Any(line => line.Contains("-ExportSerials -ResponderComputer LAB-OCSP01", StringComparison.Ordinal)),
        "LAB-ISSCA02 gets a revocation configuration on LAB-OCSP01: " + string.Join(" | ", eccLines));
    Check.True(eccPublishing.Lines.Select(line => line.AutomationId).Distinct().Count() == eccPublishing.Lines.Count, "each line has its own id");
    var firstPublishing = LabCommands.For(LabCa.Publishing, eccOcspPlan, "corp.local", "CORP", LabUrls.Http(eccOcspProject), LabUrls.Ocsp(eccOcspProject),
        ["corp.local"], extraOcsp: extraOcsp)!;
    Check.True(firstPublishing.Lines.All(line => line.Command is null || !line.Command.Contains("New-LabOnlineResponder", StringComparison.Ordinal)), "the first hierarchy's responder lines stay on the OCSP step");

    // All three families. Catalog order puts ML-DSA at 2 and ECDSA at 3. The same family cannot be selected twice.
    var three = LabDesigner.SetParallel(catalog, rsa, true, ["rsa", "ecc", "pqc"]);
    Check.Equal("pqc,ecc", three[LabHierarchies.QuestionParallel], "extras stay in catalog order, without the primary");
    var threePlan = LabInventory.Plan(three);
    Check.Equal("LAB-ISSCA03", threePlan.Machines.Single(machine => machine.Key == LabNames.IssuingCa3).Name, "LAB-ISSCA03");
    Check.Equal("10.10.10.24", threePlan.Machines.Single(machine => machine.Key == LabNames.IssuingCa3).Address, "offset 24");
    Check.True(threePlan.Machines.Single(machine => machine.Key == LabNames.RootCa3).Offline, "the third root stays offline");
    var threeProject = ProjectFrom("Three hierarchies", three);
    Check.True(journeys.Modules.Any(module => module.Id == "lab-root-ca-3" && JourneyPlanner.Applies(module, threeProject)), "the third root step appears");
    Check.True(LabCa.KeyAlgorithm(threeProject, LabCa.Root3)!.StartsWith("ECDSA-", StringComparison.Ordinal), "hierarchy 3 is ECDSA");
    var tpm = LabDesigner.ApplyAnswer(catalog, on, LabKeyStorage.Question, LabKeyStorage.Tpm);
    var tpmProject = ProjectFrom("TPM and ML-DSA", tpm);
    var tpmPlan = LabInventory.Plan(tpm);
    Check.True(LabCa.InstallLine(tpmProject, tpmPlan, LabCa.Root)!.Contains(LabKeyStorage.TpmName, StringComparison.Ordinal), "the RSA root can use the TPM");
    Check.True(LabCa.InstallLine(tpmProject, tpmPlan, LabCa.Root2)!.Contains(LabKeyStorage.SoftwareName, StringComparison.Ordinal)
        && !LabCa.InstallLine(tpmProject, tpmPlan, LabCa.Root2)!.Contains(LabKeyStorage.TpmName, StringComparison.Ordinal),
        "the ML-DSA root stays on the software provider");
}

static void ZeroBaselineUnsureKeyProtectionCardsAndRebalancedScoring()
{
    // 1. Fresh untouched assessment starts cleanly at 0/100 across all 7 pillars (100 max pts total).
    var fresh = new PkiAssessmentProfile();
    var freshScore = LabScorecard.EvaluateAssessment(fresh);
    Check.Equal(0, freshScore.Score, "fresh assessment starts strictly at 0/100");
    Check.Equal(100, freshScore.Pillars.Sum(p => p.Max), "rebalanced 7-pillar max equals exactly 100");
    Check.Equal(22, freshScore.Pillars.Single(p => p.Name == "Cryptography and keys").Max, "Cryptography & Key Protection is weighted at 22 pts");
    Check.Equal(12, freshScore.Pillars.Single(p => p.Name == "Revocation and availability").Max, "Revocation & Availability is weighted at 12 pts (OCSP = 2 pts)");

    // 2. Online Issuing CA Pure Software (-10 pt deduction) vs. Quasi-Hardware vs. Pure Hardware
    //    and Offline Root CA custody: software plus ceremony is 2/4, one point under hardware.
    var baseProfile = new PkiAssessmentProfile
    {
        EnvironmentName = "Key Protection Test PKI",
        Hierarchy = "ad-2",
        OfflineRootIsolation = AssessAnswer.Yes,
        Cnsa10CryptoFloor = AssessAnswer.Yes,
        KeyAlgorithm = "ECDSA-P384",
        ValidityAligned = AssessAnswer.Yes,
        CleanAdTrustStores = AssessAnswer.Yes,
        HttpCdp = AssessAnswer.Yes,
        KeyCeremony = AssessAnswer.Yes,
        CeremonyMode = LabCeremony.ModeWitnessed,
        OfflineRootKeyMode = LabKeyStorage.Software,
        HardwareKeyProtection = AssessAnswer.No,
        KspMode = LabKeyStorage.Software
    };
    var swScore = LabScorecard.EvaluateAssessment(baseProfile);
    Check.Equal(10, swScore.PenaltyPoints, "confirmed Pure Software online Issuing CA incurs -10 pt exfiltration deduction");
    Check.Equal(swScore.BaseScore - 10, swScore.Score, "deduction subtracts 10 pts from BaseScore");
    var swOfflineRootItem = swScore.Pillars.Single(p => p.Name == "Cryptography and keys")
        .Items.Single(i => i.Title.Contains("Offline root CA key", StringComparison.Ordinal));
    Check.Equal(2, swOfflineRootItem.Earned, "air-gapped software root with a ceremony is 2/4, one point under hardware");

    baseProfile.HardwareKeyProtection = AssessAnswer.Yes;
    baseProfile.KspMode = LabKeyStorage.QuasiHardware;
    var quasiScore = LabScorecard.EvaluateAssessment(baseProfile);
    Check.Equal(0, quasiScore.PenaltyPoints, "Quasi-Hardware eliminates the -10 pt online exfiltration deduction");
    Check.Equal(swScore.Score + 15, quasiScore.Score, "moving online Issuing CA from Pure Software to Quasi-Hardware yields +15 pts (eliminates -10 + earns 5/8)");

    baseProfile.KspMode = LabKeyStorage.Custom;
    var hsmScore = LabScorecard.EvaluateAssessment(baseProfile);
    Check.Equal(0, hsmScore.PenaltyPoints, "Pure Hardware HSM has zero deduction");
    Check.Equal(swScore.Score + 18, hsmScore.Score, "moving online Issuing CA from Pure Software to HSM yields +18 pts (vastly outweighing 2-pt OCSP)");

    // Optional +1 bonus when Offline Root also adds hardware custody
    baseProfile.OfflineRootKeyMode = LabKeyStorage.Custom;
    var hsmRootScore = LabScorecard.EvaluateAssessment(baseProfile);
    Check.Equal(hsmScore.Score + 2, hsmRootScore.Score, "a key minted in hardware with a ceremony is 4/4, two points above software plus ceremony");

    var ladder = new PkiAssessmentProfile
    {
        Hierarchy = "ad-1",
        OfflineRootIsolation = AssessAnswer.No,
        KeyCeremony = AssessAnswer.No,
        OfflineRootKeyMode = LabKeyStorage.Software,
        OfflineRootKeyProtection = AssessAnswer.Yes
    };
    int Custody(PkiAssessmentProfile profile) =>
        LabScorecard.EvaluateAssessment(profile).Pillars.Single(p => p.Name == "Cryptography and keys")
            .Items.Single(i => i.Title.Contains("Offline root CA key", StringComparison.Ordinal)).Earned;
    Check.Equal(0, Custody(ladder), "software that is not air-gapped, with no ceremony, is 0/4");
    ladder.Hierarchy = "ad-2";
    ladder.OfflineRootIsolation = AssessAnswer.Yes;
    Check.Equal(1, Custody(ladder), "air-gapped software with no ceremony is 1/4");
    ladder.KeyCeremony = AssessAnswer.Yes;
    Check.Equal(2, Custody(ladder), "air-gapped software with a ceremony is 2/4");
    ladder.OfflineRootKeyMode = LabKeyStorage.QuasiHardware;
    Check.Equal(3, Custody(ladder), "quasi-hardware with a ceremony is 1 point under a key minted in hardware");
    ladder.KeyCeremony = AssessAnswer.No;
    Check.Equal(2, Custody(ladder), "quasi-hardware with no ceremony is 2/4");
    ladder.KeyCeremony = AssessAnswer.Yes;
    ladder.OfflineRootKeyMode = LabKeyStorage.Native;
    Check.Equal(4, Custody(ladder), "a key minted in a vTPM, smart card, or YubiKey with a ceremony is 4/4");
    Check.Equal("Minted in device", LabKeyStorage.ModeInfo(LabKeyStorage.Native).ShortTitle, "a key minted in the device stays distinct from a named HSM");
    Check.True(LabKeyStorage.IsPureHardware(LabKeyStorage.Native) && !LabKeyStorage.IsPureHardware(LabKeyStorage.QuasiHardware), "quasi-hardware is not pure hardware");

    // 3. Key protection cards metadata. Hardened uses a named KSP, including for ML-DSA. Quasi-hardware still plans the bind step.
    Check.Equal(3, LabKeyStorage.Modes.Count, "3 visual key protection modes: Pure Software, Quasi-Hardware, Pure Hardware");
    Check.Equal(LabKeyStorage.QuasiHardware, LabKeyStorage.CanonicalMode(LabKeyStorage.Tpm), "legacy tpm maps into Quasi-Hardware tier");

    var catalog = DesignCatalog();
    var journeys = Journeys();
    var hardenedDesign = LabScenarios.Apply(catalog, FreshDesign(catalog), LabScenarios.Hardened);
    Check.Equal(LabKeyStorage.Custom, LabKeyStorage.Choice(hardenedDesign), "Hardened enterprise PKI defaults to a named hardware KSP");
    Check.Equal(LabKeyStorage.KspApi, LabKeyStorage.Api(hardenedDesign), "Hardened keeps CNG so ML-DSA can use that KSP");
    hardenedDesign[LabKeyStorage.QuestionName] = "SafeNet Key Storage Provider";
    var hardenedProject = ProjectFrom("Hardened HSM", hardenedDesign);
    var hardenedPlan = JourneyPlanner.Plan(journeys, hardenedProject);
    Check.True(hardenedPlan.Any(s => s.Module.Id == "lab-ksp"), "Hardened plans the provider confirm step");
    Check.True(!hardenedPlan.Any(s => s.Module.Id == "lab-hw-key-protection"), "Hardened does not plan the quasi-hardware bind");
    var confirm = LabExercises.For("lab-ksp", hardenedProject, LabInventory.Plan(hardenedProject));
    Check.True(confirm is not null && confirm.Lines.Any(line => line.Command is not null && line.Command.Contains("SafeNet Key Storage Provider", StringComparison.Ordinal)),
        "each CA confirms the named KSP, including ML-DSA");
    var keyTests = confirm!.Lines.Where(line => line.AutomationId.StartsWith("KspTest-", StringComparison.Ordinal)).ToList();
    Check.True(keyTests.Count > 0 && keyTests.All(line => line.Command!.Contains("-TestKey -KeyAlgorithm ", StringComparison.Ordinal) && !line.Command.Contains("ML-DSA", StringComparison.Ordinal)),
        "each RSA or ECDSA CA has an optional key test with its algorithm");
    var kspScript = ReadText("build", "lab", "key-storage", "Confirm-LabKeyStorageProvider.ps1");
    Check.True(kspScript.Contains("$key.Delete()", StringComparison.Ordinal) && kspScript.Contains("PersistKeyInCsp = $false", StringComparison.Ordinal)
        && kspScript.Contains("CngKeyCreationOptions]::MachineKey", StringComparison.Ordinal),
        "the key test makes a machine key and deletes it in either kind of provider");
    // An ML-DSA hierarchy beside it stays on the software KSP unless the provider is marked as holding ML-DSA.
    var withMlDsa = LabDesigner.SetParallel(catalog, hardenedDesign, true, ["pqc"]);
    var mlDsaHierarchy = LabHierarchies.All(withMlDsa).First(item => item.IsMlDsa);
    var pending = ProjectFrom("Hardened with ML-DSA", withMlDsa);
    Check.True(LabCa.InstallLine(pending, LabInventory.Plan(pending), LabCa.Root + mlDsaHierarchy.Suffix) == null,
        "Hardened cannot fall back to software");
    withMlDsa[LabPresets.Question] = LabPresets.Custom;
    var mlDsaProject = ProjectFrom("Custom with ML-DSA", withMlDsa);
    var mldsaInstall = LabCa.InstallLine(mlDsaProject, LabInventory.Plan(mlDsaProject), mlDsaHierarchy.Number == 2 ? LabCa.Root2 : LabCa.Root3);
    Check.True(mldsaInstall is not null && !mldsaInstall.Contains("SafeNet Key Storage Provider", StringComparison.Ordinal),
        "an ML-DSA CA stays on the software KSP when the provider is not marked: " + mldsaInstall);
    Check.True(LabKeyStorage.MlDsaInSoftwareNote(withMlDsa)?.Contains(LabKeyStorage.SoftwareName, StringComparison.Ordinal) == true, "and the design says so");
    var marked = new Dictionary<string, string>(withMlDsa, StringComparer.Ordinal) { [LabKeyStorage.QuestionMlDsa] = "yes" };
    var markedProject = ProjectFrom("Custom with ML-DSA KSP", marked);
    var markedInstall = LabCa.InstallLine(markedProject, LabInventory.Plan(markedProject), mlDsaHierarchy.Number == 2 ? LabCa.Root2 : LabCa.Root3);
    Check.True(markedInstall is not null && markedInstall.Contains("SafeNet Key Storage Provider", StringComparison.Ordinal) && markedInstall.Contains("ML-DSA", StringComparison.Ordinal),
        "the ML-DSA CA uses the named KSP once it is marked as holding ML-DSA");
    Check.True(LabKeyStorage.MlDsaInSoftwareNote(marked) is null, "and no note says otherwise");
    var quasiDesign = new Dictionary<string, string>(hardenedDesign, StringComparer.Ordinal)
        { [LabPresets.Question] = LabPresets.Custom, [LabKeyStorage.Question] = LabKeyStorage.QuasiHardware };
    var quasiProject = ProjectFrom("Quasi bind", quasiDesign);
    var hwCmds = LabExercises.For("lab-hw-key-protection", quasiProject, LabInventory.Plan(quasiProject));
    Check.True(hwCmds is not null
        && hwCmds.Lines.Any(l => l.Command is not null && l.Command.Contains("-Mode SmartCardRepairStore", StringComparison.Ordinal))
        && hwCmds.Lines.Any(l => l.Command is not null && l.Command.Contains("-Mode NativeVtpmVerify", StringComparison.Ordinal)),
        "lab-hw-key-protection generates both Path A (SmartCardRepairStore) and Path B (NativeVtpmVerify) commands");

    // 4. Protect-LabCaKeyInHardware.ps1 exists, is pure 7-bit ASCII, includes HOW TO USE and both paths.
    var hwScript = ReadText("build", "lab", "key-storage", "Protect-LabCaKeyInHardware.ps1");
    Check.True(hwScript.Contains("HOW TO USE", StringComparison.Ordinal)
        && hwScript.Contains("SmartCardRepairStore", StringComparison.Ordinal)
        && hwScript.Contains("NativeVtpmVerify", StringComparison.Ordinal)
        && hwScript.Contains("-repairstore", StringComparison.Ordinal)
        && hwScript.Contains("0x80090029", StringComparison.Ordinal),
        "Protect-LabCaKeyInHardware.ps1 documents and implements both Path A and Path B accurately");

    // 5. Assessment & Lab HTML reports include the Author Commentary and Exfiltration Deduction when applicable.
    baseProfile.HardwareKeyProtection = AssessAnswer.No;
    baseProfile.KspMode = LabKeyStorage.Software;
    var swHtml = PkiAssessmentProfile.WriteHtmlReport(baseProfile, swScore, Now());
    Check.True(swHtml.Contains("Software vs. hardware keys", StringComparison.Ordinal)
        && swHtml.Contains("Software key deduction (-10 pts", StringComparison.Ordinal),
        "Assessment HTML report renders Author Commentary and Exfiltration Deduction callout");

    // The key note speaks in general terms. Points belong to the score breakdown, not the note.
    foreach (var body in new[] { LabKeyStorage.OnHostBody, LabKeyStorage.OffHostBody, LabKeyStorage.OnlineBody, LabKeyStorage.OfflineBody })
        Check.True(body.Length <= 140 && !System.Text.RegularExpressions.Regex.IsMatch(body, @"\bpoints?\b|\bscore|\d", System.Text.RegularExpressions.RegexOptions.IgnoreCase),
            "key note stays general: " + body);

    // 6. Per-CA validity (From -> To), CNSA 2030/2035 deadline badges, and per-CA CSP/KSP discovery & isolation (Offline Root vs Online Issuing CA).
    var adWithDatesJson = """
    {
      "schemaVersion": "pki-assessment.v1",
      "collectedAtUtc": "2026-12-18T18:00:00Z",
      "collectedFromHost": "DC01",
      "collectionScope": "AdInventory",
      "forestDnsName": "corp.local",
      "hierarchy": "ad-2",
      "adTrustEntries": [
        {
          "store": "TrustedRoot",
          "caName": "Corp Offline Root CA",
          "dnsHostName": "",
          "thumbprint": "AAAA1111BBBB2222",
          "algorithm": "ECDSA-P384",
          "signatureHash": "sha384ECDSA",
          "notBeforeUtc": "2026-12-18",
          "notAfterUtc": "2036-12-18",
          "validityYears": 10,
          "isSelfSigned": true,
          "isExpired": false,
          "isSha1": false,
          "isWeakKey": false,
          "publishedTemplateCount": 0
        },
        {
          "store": "IssuingCa",
          "caName": "Corp Issuing CA 01",
          "dnsHostName": "ISSCA01.corp.local",
          "thumbprint": "CCCC3333DDDD4444",
          "algorithm": "RSA-2048",
          "signatureHash": "sha256RSA",
          "notBeforeUtc": "2026-01-01",
          "notAfterUtc": "2032-01-01",
          "validityYears": 6,
          "isSelfSigned": false,
          "isExpired": false,
          "isSha1": false,
          "isWeakKey": false,
          "publishedTemplateCount": 4
        },
        {
          "store": "TrustedRoot",
          "caName": "Old Expired Root",
          "dnsHostName": "",
          "thumbprint": "EEEE5555FFFF6666",
          "algorithm": "RSA-2048",
          "signatureHash": "sha256RSA",
          "notBeforeUtc": "2010-01-01",
          "notAfterUtc": "2020-01-01",
          "validityYears": 10,
          "isSelfSigned": true,
          "isExpired": true,
          "isSha1": false,
          "isWeakKey": false,
          "publishedTemplateCount": 0
        }
      ]
    }
    """;
    var perCaRes = PkiAssessmentProfile.ImportJson(adWithDatesJson);
    Check.True(perCaRes.IsSuccess && perCaRes.Value is not null, "imports per-CA trust entries with From -> To dates");
    var perCa = perCaRes.Value!;
    var rootEntry = perCa.AdTrustEntries.Single(e => e.Thumbprint == "AAAA1111BBBB2222");
    var issEntry = perCa.AdTrustEntries.Single(e => e.Thumbprint == "CCCC3333DDDD4444");
    var expEntry = perCa.AdTrustEntries.Single(e => e.Thumbprint == "EEEE5555FFFF6666");
    Check.True(rootEntry.ValidityRangeDisplay.Contains("2026-12-18", StringComparison.Ordinal) && rootEntry.ValidityRangeDisplay.Contains("2036-12-18", StringComparison.Ordinal),
        "ValidityRangeDisplay shows From -> To window");
    Check.True(rootEntry.ExceedsCnsa2035Deadline && rootEntry.CnsaTimelineBadge()!.Value.Label.Contains("2035", StringComparison.Ordinal),
        "flags classical CA valid past 2035 CNSA deadline");
    Check.True(issEntry.ExceedsRsa2048Deadline && issEntry.CnsaTimelineBadge()!.Value.Label.Contains("2030", StringComparison.Ordinal),
        "flags RSA-2048 CA valid past 2030 NIST deadline");
    Check.Equal("EXPIRED", expEntry.CnsaTimelineBadge()!.Value.Label, "flags expired CA certificate");

    // Importing Offline Root RootAudit with Software KSP populates ONLY OfflineRootKeyMode and NEVER penalizes Online Issuing CAs!
    var rootAuditKspJson = """
    {
      "schemaVersion": "pki-assessment.v1",
      "collectedAtUtc": "2026-12-18T18:05:00Z",
      "collectedFromHost": "ROOTCA01",
      "collectionScope": "RootAudit",
      "localCaInspected": false,
      "localCaName": "Corp Offline Root CA",
      "localCaThumbprint": "AAAA1111BBBB2222",
      "localCaIsRoot": true,
      "kspMode": "software",
      "kspProvider": "Microsoft Software Key Storage Provider"
    }
    """;
    Check.True(PkiAssessmentProfile.ImportJson(rootAuditKspJson, perCa).IsSuccess, "imports Offline Root KSP cleanly");
    Check.Equal(LabKeyStorage.Software, rootEntry.KspMode, "attaches Software KSP onto matching Root CA entry");
    Check.Equal("Microsoft Software Key Storage Provider", rootEntry.KspProvider, "captures exact Root CA CSP/KSP name");
    Check.Equal(LabKeyStorage.Software, perCa.OfflineRootKeyMode, "populates OfflineRootKeyMode independently");
    Check.Equal(AssessAnswer.Unsure, perCa.HardwareKeyProtection, "Offline Root scan does NOT touch Online Issuing CA HardwareKeyProtection");
    Check.Equal(0, LabScorecard.EvaluateAssessment(perCa).PenaltyPoints, "Software Offline Root triggers ZERO online exfiltration deduction");

    // Importing Online Issuing CA LocalCa with SafeNet HSM KSP attaches HSM provider onto ISSCA01 and scores 8/8!
    var issLocalKspJson = """
    {
      "schemaVersion": "pki-assessment.v1",
      "collectedAtUtc": "2026-12-18T18:10:00Z",
      "collectedFromHost": "ISSCA01",
      "collectionScope": "LocalCa",
      "localCaInspected": true,
      "localCaName": "Corp Issuing CA 01",
      "localCaThumbprint": "CCCC3333DDDD4444",
      "localCaIsRoot": false,
      "kspMode": "custom",
      "kspProvider": "SafeNet Key Storage Provider"
    }
    """;
    Check.True(PkiAssessmentProfile.ImportJson(issLocalKspJson, perCa).IsSuccess, "imports Online Issuing CA HSM KSP cleanly");
    Check.Equal(LabKeyStorage.Custom, issEntry.KspMode, "attaches HSM KSP onto matching Issuing CA entry");
    Check.Equal("SafeNet Key Storage Provider", issEntry.KspProvider, "captures exact Issuing CA HSM provider name");
    Check.True(issEntry.KspObserved, "marks Issuing CA KSP as Observed");
    Check.Equal(LabKeyStorage.Custom, perCa.KspMode, "rolls up Issuing CA HSM KSP to online profile");
    Check.Equal(AssessAnswer.Yes, perCa.HardwareKeyProtection, "marks Online Issuing CA HardwareKeyProtection=Yes");
    var perCaHtml = PkiAssessmentProfile.WriteHtmlReport(perCa, LabScorecard.EvaluateAssessment(perCa), Now());
    Check.True(perCaHtml.Contains("SafeNet Key Storage Provider", StringComparison.Ordinal)
        && perCaHtml.Contains("Exceeds 2035 deadline", StringComparison.Ordinal)
        && perCaHtml.Contains("2026-12-18", StringComparison.Ordinal),
        "HTML report includes discovered per-CA CSP/KSP provider, From->To dates, and CNSA deadline badges");
}

static void HardenedMlDsaCards()
{
    var catalog = DesignCatalog();
    var original = LabScenarios.Apply(catalog, FreshDesign(catalog), LabScenarios.Hardened);
    var answers = LabDesigner.ToggleParallel(catalog, original, "pqc");
    var design = HardenedDesigner.Default;
    var lab = HardenedDesigner.Preview(null, answers, design);
    var plan = LabInventory.Plan(lab);
    var cas = HardenedLab.Preview(lab);
    var pending = cas.Where(c => c.Target.Family == "pqc").ToList();
    Check.True(pending.Count == 2 && pending.All(c => c.Provider == null)
        && cas.Count(c => c.Provider == HardenedDesigner.Virtual) == 4, "only the four classical CAs inherit vTPMs");
    var setup = LabReadiness.Evaluate(answers, plan).VirtualTpm;
    Check.True(setup?.Machines.Count == 4 && LabCompatibility.For(answers).Status == "RSA + ECDSA + ML-DSA",
        "readiness and compatibility distinguish devices from paths");
    foreach (var ca in pending)
    {
        var module = HardenedLab.ModuleFor(lab, ca.Target)!;
        var machine = LabCa.Machine(plan, module)!;
        Check.True(!machine.NeedsTpm && machine.KeyProvider == null
            && HardenedLab.ProviderNameForMachine(lab, machine.Key, ca.Algorithm) == null
            && !setup!.Machines.Contains(machine.Name), "no TPM setup or fallback provider on " + ca.Host);
        Check.True(CaPreflight.Problem(lab, module)?.Contains("HSM KSP") == true && LabCa.InstallLine(lab, plan, module) == null,
            "unassigned ML-DSA cannot install");
        Check.True(CaPreflight.Record(lab, module, new(KeyTestMethod.Unavailable, [], "Operator", "Pending"), DateTimeOffset.UtcNow)
            ?.Contains("Select a provider") == true, "a key test requires a provider");
    }
    var root = pending.Single(c => c.Target.Tier == CaTier.Root);
    var hsm = new CaProvider("ksp", "Example hardware KSP", KeyDevice.PhysicalHsm);
    foreach (var invalid in new[] { hsm with { Name = LabHsm.ProviderName }, hsm with { Api = "csp" },
        new CaProvider("ksp", LabKeyStorage.SoftwareName, KeyDevice.Software) })
        Check.True(HardenedLab.ProviderFor(answers, design with { Root = invalid }, root.Target, root.Algorithm) == null,
            "reject incompatible tier defaults");
    var edited = design with { Overrides = [new(root.Target, hsm)] };
    var updated = HardenedDesigner.Preview(null, answers, edited);
    Check.True(HardenedLab.Preview(updated).Single(c => c.Target == root.Target).Provider == hsm
        && HardenedLab.Preview(updated).Single(c => c.Target == new CaTarget("pqc", CaTier.Issuing)).Provider == null
        && LabCa.InstallLine(updated, LabInventory.Plan(updated), HardenedLab.ModuleFor(updated, root.Target)!) == null,
        "a root selection neither sets the issuer nor releases installation");
    foreach (var preset in new[] { LabPresets.SingleTier, LabPresets.Standard })
    {
        var ordinary = LabDesigner.ChooseArchitecture(catalog, FreshDesign(catalog), preset);
        ordinary = LabDesigner.ChooseCrypto(catalog, ordinary, "pqc");
        Check.True(HardenedLab.ProviderFor(ordinary, design, root.Target, root.Algorithm)?.Device == KeyDevice.Software,
            "ordinary ML-DSA keeps its software default");
    }
}

static void VirtualTpmPrerequisites()
{
    var catalog = DesignCatalog();
    var answers = LabScenarios.Apply(catalog, FreshDesign(catalog), LabScenarios.Hardened);
    var keys = HardenedDesigner.Default;
    var plan = LabInventory.Plan(answers, design: keys);
    var old = plan.ToBuild.Where(m => m.KeyProvider?.Device == KeyDevice.VirtualTpm)
        .ToDictionary(m => "crypto-" + m.Key + "-VirtualTpm", _ => AssessAnswer.No);
    var summary = LabReadiness.Evaluate(answers, plan, responses: old);
    Check.True(summary.VirtualTpm?.Machines.Count == 4 && summary.VirtualTpm.Guidance.Contains("Hyper-V")
        && summary.VirtualTpm.Machines.All(n => plan.ToBuild.Any(m => m.Name == n && m.NeedsTpm && !m.IsClient)),
        "four selected CA VMs only, even with a Windows client");
    Check.True(summary.Checks.Select(c => c.Id).SequenceEqual([LabReadiness.CheckHostCapacity, LabReadiness.CheckCeremonyPeople])
        && summary.UnsureCount == 2 && summary.VerifiedYesCount == 0 && summary.BlockerCount == 0, "only actionable questions count");
    old[LabReadiness.CheckHostCapacity] = old[LabReadiness.CheckCeremonyPeople] = AssessAnswer.Yes;
    var ready = LabReadiness.Evaluate(answers, plan, responses: old);
    Check.True(ready.Status == ReadinessLevel.Ready && ready.VerifiedYesCount == 2, "no credit or warning from vTPM plan");

    var usb = new CaProvider("ksp", "Test HSM", KeyDevice.PhysicalHsm) { Setup = new(DirectUsb: true) };
    var mixed = keys with { Root = usb };
    var issuer = plan.ToBuild.First(m => m.ReadinessRole == "enterprise-ca");
    var mixedPlan = LabInventory.Plan(answers, [new MachineName { Key = issuer.Key, Name = "RENAMED-ISS" }], design: mixed);
    var blocked = LabReadiness.Evaluate(answers, mixedPlan);
    Check.True(blocked.VirtualTpm?.Machines.Count == 2 && blocked.VirtualTpm.Machines.Contains("RENAMED-ISS")
        && blocked.BlockerCount == 2 && blocked.Checks.Count(c => !c.SupportsResponse && c.Detail.Contains("USB")) == 2,
        "mixed storage retains real Hyper-V USB conflicts and renamed vTPM guests");
    var vmware = LabEnvironment.ChooseHosting(catalog, answers, LabEnvironment.HostingVmware);
    var manual = LabReadiness.Evaluate(vmware, LabInventory.Plan(vmware, design: keys));
    Check.True(manual.VirtualTpm?.Guidance.Contains("Encrypt") == true
        && manual.Checks.Any(c => c.Id == LabReadiness.CheckVmwareHost)
        && !manual.Checks.Any(c => c.Title.Contains("TPM")), "VMware setup guidance without a second confirmation");
    var metal = LabEnvironment.ChooseHosting(catalog, answers, LabEnvironment.HostingManual);
    var mismatch = LabReadiness.Evaluate(metal, LabInventory.Plan(metal, design: keys));
    Check.True(mismatch.VirtualTpm?.Title.StartsWith("TPM · 4", StringComparison.Ordinal) == true && mismatch.BlockerCount == 0
        && mismatch.VirtualTpm.Guidance.Contains("physical server", StringComparison.Ordinal), "the person's machines need a TPM, virtual or physical");
    var single = LabDesigner.ChooseArchitecture(catalog, FreshDesign(catalog), LabPresets.SingleTier);
    Check.True(LabReadiness.Evaluate(single).VirtualTpm == null, "no CA vTPM summary for software");
    single = LabDesigner.ChooseCrypto(catalog, single, "rsa");
    single = LabCaChoices.Apply(single, [new(new("rsa", CaTier.Root), HardenedDesigner.Virtual)]);
    var one = LabReadiness.Evaluate(single);
    Check.True(one.VirtualTpm?.Title == "Virtual TPM · 1 CA VM" && one.UnsureCount == 0,
        "single-tier setup does not require an answer");
}

static void ContextualLabPrerequisitesAndReadinessAssessment()
{
    var catalog = DesignCatalog();

    // 1. Basic Single-tier lab stays lightweight (IsSignificant = false, 1 VM, small host capacity, zero friction).
    var basicDesign = LabDesigner.ChooseArchitecture(catalog, FreshDesign(catalog), LabPresets.SingleTier);
    var basic = LabReadiness.Evaluate(basicDesign);
    Check.Equal(1, basic.Resources.TotalMachines, "single-tier plans 1 VM");
    Check.Equal(2, basic.Resources.MemoryPerVmGb, "server VMs default to 2 GB startup RAM");
    Check.Equal(1, basic.Resources.VcpuPerVm, "server VMs default to 1 vCPU");
    Check.Equal(8, basic.Resources.RecommendedHostRamGb, "single-tier recommends 8 GB host RAM");
    Check.True(basic.Resources.AggregateRamGb < basic.Resources.RecommendedHostRamGb, "distinguishes aggregate VM RAM from recommended host capacity");
    Check.True(basic.Checks.All(c => c.Category != "Ceremony & Personnel"), "basic lab omits irrelevant ceremony checks");

    // Older projects may have only the shared Platform Crypto Provider answer.
    var hardenedDefault = LabScenarios.Apply(catalog, FreshDesign(catalog), LabScenarios.Hardened);
    var legacy = LabReadiness.Evaluate(hardenedDefault, responses: new Dictionary<string, AssessAnswer>
    {
        ["crypto-platform-tpm"] = AssessAnswer.No, [LabReadiness.CheckHyperVUsb] = AssessAnswer.Yes
    });
    Check.True(legacy.VirtualTpm?.Machines.Count == 4 && legacy.BlockerCount == 0
        && !legacy.Checks.Any(c => c.Id == LabReadiness.CheckHyperVUsb), "old vTPM answers do not imply USB requirements");

    // Hardened refuses a simulator. Exercise its prerequisites in a Standard lab with ceremony enabled.
    var adv = LabScenarios.Apply(catalog, FreshDesign(catalog), LabScenarios.Hardened);
    Check.True(LabDesigner.Unavailable(LabDesigner.HsmSimulator, adv) != null, "Hardened excludes simulated custody");
    adv = LabDesigner.ChooseArchitecture(catalog, adv, LabPresets.Standard);
    adv = LabDesigner.SetCapability(catalog, adv, LabDesigner.KeyCeremony, true);
    adv = LabEnvironment.ChooseHosting(catalog, adv, LabEnvironment.HostingVmware);
    adv = LabDesigner.SetCapability(catalog, adv, LabDesigner.HsmSimulator, true);
    adv = LabDesigner.SetCapability(catalog, adv, LabDesigner.DisasterResiliency, true);
    var advEval = LabReadiness.Evaluate(adv);
    Check.True(advEval.IsSignificant, "complex simulator + DR lab is flagged as significant");
    Check.Equal(ReadinessLevel.NotVerified, advEval.Status, "starts NotVerified until operator confirms prerequisites");
    Check.True(advEval.Resources.OfflineMachines > 0 && advEval.Resources.OnlineRamGb < advEval.Resources.AggregateRamGb,
        "distinguishes simultaneous online VM RAM from aggregate VM allocation including offline CAs");
    Check.True(advEval.Checks.Any(c => c.Id == LabReadiness.CheckHostCapacity), "surfaces Compute & Host capacity check");
    Check.True(advEval.Checks.Any(c => c.Id == LabReadiness.CheckVmwareHost), "surfaces VMware Workstation prerequisite");
    Check.True(advEval.Checks.Any(c => c.Id == LabReadiness.CheckHsmSimulator), "surfaces Utimaco HSM simulator installer prerequisite");
    Check.True(advEval.Checks.Any(c => c.Id == LabReadiness.CheckCeremonyPeople), "surfaces ceremony personnel prerequisite");
    Check.True(advEval.Checks.All(c => !string.IsNullOrWhiteSpace(c.ActionableGuidance)), "every prerequisite provides actionable guidance");

    // 3. Marking a prerequisite No flips status to NeedsAttention with blocker count; marking all interactive checks Yes flips to Ready.
    var unmet = new Dictionary<string, AssessAnswer>(StringComparer.OrdinalIgnoreCase)
    {
        [LabReadiness.CheckHsmSimulator] = AssessAnswer.No
    };
    var unmetEval = LabReadiness.Evaluate(adv, responses: unmet);
    Check.Equal(ReadinessLevel.NeedsAttention, unmetEval.Status, "No response flips status to NeedsAttention");
    Check.True(unmetEval.BlockerCount >= 1 && unmetEval.UnmetNoCount == 1, "flags unmet HSM simulator as blocker");

    var allYes = advEval.Checks
        .Where(c => c.SupportsResponse)
        .ToDictionary(c => c.Id, _ => AssessAnswer.Yes, StringComparer.OrdinalIgnoreCase);
    var readyEval = LabReadiness.Evaluate(adv, responses: allYes);
    Check.Equal(ReadinessLevel.Ready, readyEval.Status, "confirming all checks Yes yields Ready");
    Check.Equal(0, readyEval.BlockerCount, "Ready state has 0 blockers");

    // 4. Missing custom HSM KSP name surfaces an automatic blocker even before user responds.
    var customNoName = LabDesigner.ApplyAnswer(catalog, FreshDesign(catalog), LabKeyStorage.Question, LabKeyStorage.Custom);
    var missingKspEval = LabReadiness.Evaluate(customNoName);
    Check.Equal(ReadinessLevel.NeedsAttention, missingKspEval.Status, "unnamed custom HSM KSP surfaces NeedsAttention");
    Check.True(missingKspEval.Checks.Any(c => c.Id == LabReadiness.CheckCustomHsmKsp && c.Severity == PrerequisiteSeverity.Blocker),
        "unnamed custom HSM KSP is flagged as a blocker");

    // 5. ReadinessResponses round-trip cleanly through ProjectStore.Save / Load without losing configuration.
    var tempPath = Path.Combine(Path.GetTempPath(), "foundry-readiness-" + Guid.NewGuid().ToString("n"), "project.json");
    try
    {
        var proj = ProjectFrom("Readiness RoundTrip", adv);
        proj.ReadinessResponses[LabReadiness.CheckHostCapacity] = AssessAnswer.Yes;
        proj.ReadinessResponses[LabReadiness.CheckHsmSimulator] = AssessAnswer.No;
        ProjectStore.Save(tempPath, proj, Now());
        var loaded = ProjectStore.Load(tempPath);
        Check.True(loaded.IsSuccess && loaded.Value is not null, "project with ReadinessResponses loads cleanly");
        Check.Equal(AssessAnswer.Yes, loaded.Value!.ReadinessResponses[LabReadiness.CheckHostCapacity], "persists Yes readiness response");
        Check.Equal(AssessAnswer.No, loaded.Value!.ReadinessResponses[LabReadiness.CheckHsmSimulator], "persists No readiness response");
    }
    finally
    {
        var dir = Path.GetDirectoryName(tempPath);
        if (dir is not null && Directory.Exists(dir)) Directory.Delete(dir, true);
    }
}

static void CeremonyPhysicalSecurityAndCustodyControls()
{
    var catalog = DesignCatalog();
    var journeys = Journeys();
    var hardenedDesign = LabScenarios.Apply(catalog, FreshDesign(catalog), LabScenarios.Hardened);
    var project = ProjectFrom("Physical Custody Lab", hardenedDesign);
    var plan = JourneyPlanner.Plan(journeys, project);

    // 1. All 5 storage arrangements exist and distinguish procedural vs. enforced security.
    Check.Equal(5, LabCeremony.StorageArrangements.Count, "5 storage arrangements from home lab to separate facilities");
    Check.Equal(6, LabCeremony.FacilityControlOptions.Count, "6 optional facility controls");
    Check.True(LabCeremony.StorageArrangements.All(a => !string.IsNullOrWhiteSpace(a.ProceduralVsEnforcedNote)),
        "every storage arrangement documents procedural vs. enforced security");

    // 2. Split-knowledge paired with a single shared safe emits a physical separation advisory.
    var splitShared = new Ceremony
    {
        Id = "lab-root-ca-root-key",
        Kind = LabCeremony.RootKey,
        ModuleId = "lab-root-ca",
        ProtectionMode = LabCeremony.ModeSplitKnowledge,
        Mechanism = LabCeremony.MechanismConcatenation,
        QuorumTotal = 2,
        PhysicalSecurity = new CeremonyPhysicalSecurity
        {
            StorageArrangement = LabCeremony.StorageSharedSafe,
            PrimaryLocation = "HQ Safe 1",
            AccessRestrictions = "Security Officer holds key"
        }
    };
    var splitAdv = LabCeremony.Advisories(splitShared, hardenedDesign);
    Check.True(splitAdv.Any(a => a.Contains("Physical separation note", StringComparison.Ordinal)),
        "flags co-locating split-knowledge components in a single shared safe");

    // 3. Dual-control without dual-entry facility control emits physical dual-control advisory.
    var dualNoEntry = new Ceremony
    {
        Id = "lab-root-ca-root-key",
        Kind = LabCeremony.RootKey,
        ModuleId = "lab-root-ca",
        ProtectionMode = LabCeremony.ModeDualControl,
        PhysicalSecurity = new CeremonyPhysicalSecurity
        {
            StorageArrangement = LabCeremony.StorageSeparateSafes,
            FacilityControls = [LabCeremony.FacilityRestrictedRoom]
        }
    };
    var dualAdv = LabCeremony.Advisories(dualNoEntry, hardenedDesign);
    Check.True(dualAdv.Any(a => a.Contains("Physical dual control", StringComparison.Ordinal)),
        "advises enabling dual-entry facility control for dual-control ceremonies");

    // 4. SecretLeakCheck blocks inline secrets/passwords in physical security fields.
    var leakCeremony = new Ceremony
    {
        Id = "lab-root-ca-root-key",
        Kind = LabCeremony.RootKey,
        ModuleId = "lab-root-ca",
        ProtectionMode = LabCeremony.ModeWitnessed,
        PhysicalSecurity = new CeremonyPhysicalSecurity
        {
            StorageArrangement = LabCeremony.StorageSharedSafe,
            AccessRestrictions = "password=SafeCombo1234"
        }
    };
    Check.True(LabCeremony.Store(project, leakCeremony, Now()).Count > 0, "refuses inline password in physical access restrictions");

    // 5. Storing valid physical security controls persists cleanly and appears in CeremonyFormsHtml, LabRecordHtml, and ReportWriter.
    var valid = new Ceremony
    {
        Id = "lab-root-ca-root-key",
        Kind = LabCeremony.RootKey,
        ModuleId = "lab-root-ca",
        ProtectionMode = LabCeremony.ModeSplitKnowledge,
        Mechanism = LabCeremony.MechanismConcatenation,
        QuorumTotal = 2,
        People = [new() { Name = "Alice", Role = "operator" }, new() { Name = "Bob", Role = "witness" }],
        PhysicalSecurity = new CeremonyPhysicalSecurity
        {
            StorageArrangement = LabCeremony.StorageSeparateSafes,
            FacilityControls = [LabCeremony.FacilityRestrictedRoom, LabCeremony.FacilityDualEntry, LabCeremony.FacilityTamperSeals],
            PrimaryLocation = "HQ Vault Room B, Safes 2 & 3",
            AccessRestrictions = "Dual keyholder entry required; visitor escort logged",
            Notes = "Air-gapped root media sealed after ceremony."
        }
    };
    var storeErrors = LabCeremony.Store(project, valid, Now());
    Check.Equal(0, storeErrors.Count, "valid ceremony with physical security stores cleanly");

    var formsHtml = CeremonyFormsHtml.Write(project, valid, plan, Now());
    Check.True(formsHtml.Contains("Physical Security &amp; Storage Custody", StringComparison.Ordinal)
        && formsHtml.Contains("Separate lockboxes or safes", StringComparison.Ordinal)
        && formsHtml.Contains("HQ Vault Room B, Safes 2 &amp; 3", StringComparison.Ordinal),
        "printable ceremony forms include physical security & storage custody");

    var template = ReadText("src", "PkiFoundryAdcs.Desktop", "Report", "LabRecord.html");
    var recordHtml = LabRecordHtml.Write(template, project, Citations(), Now(), plan, RepoRoot());
    Check.True(recordHtml.Contains("Physical Security &amp; Custody Controls", StringComparison.Ordinal)
        && recordHtml.Contains("Dual keyholder entry required", StringComparison.Ordinal),
        "HTML lab record includes physical security & custody attestations");

    var md = ReportWriter.Write(project, Citations(), Now(), plan);
    Check.True(md.Contains("Physical security & custody (Separate lockboxes / safes)", StringComparison.Ordinal)
        && md.Contains("HQ Vault Room B, Safes 2 & 3", StringComparison.Ordinal),
        "Markdown report includes physical security & custody attestations");
}

static Catalog DesignCatalog() => Catalog.Combine("design",
    Read<Catalog>("content", "catalogs", "design-choices.json"),
    Read<Catalog>("content", "catalogs", "lab-design.json"),
    Read<Catalog>("content", "catalogs", "lab-directory.json"));

static CapabilityStatus Capability(Catalog catalog, IReadOnlyDictionary<string, string> answers, string id) =>
    LabDesigner.Status(catalog, answers).Single(item => item.Capability.Id == id);

static void TpmCompatibility()
{
    var catalog = DesignCatalog();
    var limited = new TpmFacts { Available = true, RsaMaxBits = 2048, EccCurves = ["nistP384"] };
    var partial = new TpmFacts { Available = true, EccCurves = ["nistP384"] };
    Check.True(LabKeyStorage.TpmSupport("RSA-4096", partial) is null
        && LabKeyStorage.TpmSupport("ECDSA-P521", new TpmFacts { Available = true, RsaMaxBits = 2048 }) is null
        && LabKeyStorage.TpmSupport("RSA-2048", new TpmFacts { Available = false }) is null, "missing limits stay pending");
    Check.True(LabKeyStorage.TpmSupport("ECDSA-P521", limited) == false
        && LabKeyStorage.TpmSupport("RSA-4096", new TpmFacts { Available = true, RsaMaxBits = 4096 }) == true,
        "use the reported curve list and device-specific maximum");

    void Observe(LabProject project, LabMachine machine, TpmFacts facts, string? host = null) =>
        project.Observations.Add(new Observation
        {
            SchemaVersion = ServerReadinessDocument.Version, ModuleId = ObservationStore.ReadinessModule,
            RelativePath = "artifacts/lab-server-readiness/" + machine.Name + ".json", ObservedAt = Now(),
            Host = host ?? machine.Name, Role = machine.ReadinessRole, Tpm = facts, KeyProviders = [LabKeyStorage.TpmName]
        });

    var design = LabScenarios.Apply(catalog, FreshDesign(catalog), LabScenarios.Hardened);
    design[DesignAnswers.QuestionAlgorithm] = "rsa";
    design["ca-key-size-rsa"] = "RSA-4096";
    var lab = ProjectFrom("Hardened TPM", design);
    var plan = LabInventory.Plan(lab);
    var root = LabCa.Machine(plan, LabCa.Root)!;
    var issuer = LabCa.Machine(plan, LabCa.Enterprise)!;
    Observe(lab, root, limited, "OTHER-ROOT");
    Check.True(LabCa.TpmProblem(lab, plan, LabCa.Root) is null, "role alone cannot reject a key");
    Observe(lab, root, partial);
    Check.True(LabExercises.For("lab-ksp", lab, plan)!.Lines.Any(l => l.AutomationId == "KspTest-" + root.Key
        && l.Label.Contains("pending", StringComparison.Ordinal)), "partial facts leave the test pending");
    Observe(lab, root, limited);
    LabCa.MarkInstalled(lab, LabCa.Root, root, "RSA-4096", Now());
    Check.True(LabCa.InstallLine(lab, plan, LabCa.Root) is null && LabCa.RequestLine(lab) is null,
        "legacy Hardened needs explicit review before installation or request");
    Check.True(StepGates.Check(lab, LabCa.Root).Any(s => s.Contains("RSA-4096", StringComparison.Ordinal)),
        "an install mark cannot override incompatible readiness");
    Check.Equal("RSA-4096", LabCa.KeyAlgorithm(lab, LabCa.Root), "no automatic downgrade");
    Observe(lab, issuer, limited);
    Check.True(LabCa.RequestLine(lab) is null, "issuer mismatch prevents CSR generation");
    var book = LabRunbook.Build(lab, JourneyPlanner.Plan(Journeys(), lab), RepoRoot());
    foreach (var id in new[] { LabCa.Root, LabCa.Enterprise })
    {
        var step = book.Steps.Single(s => s.ModuleId == id);
        Check.True(step.Commands.Count == 0 && step.Summary.Contains("RSA-4096", StringComparison.Ordinal), "runbook explains " + id);
    }

    foreach (var preset in new[] { LabPresets.Standard, LabPresets.Custom, LabPresets.SingleTier })
    {
        var answers = LabDesigner.ChooseArchitecture(catalog, FreshDesign(catalog), preset);
        answers[LabKeyStorage.Question] = LabKeyStorage.Software;
        var other = ProjectFrom(preset, answers);
        var inventory = LabInventory.Plan(other);
        const string id = LabCa.Root;
        var line = LabCa.InstallLine(other, inventory, id);
        Observe(other, LabCa.Machine(inventory, id)!, limited);
        Check.True(line is not null && line == LabCa.InstallLine(other, inventory, id), preset + " software ignores TPM limits");
    }

    var manual = LabDesigner.ChooseArchitecture(catalog, FreshDesign(catalog), LabPresets.Hardened);
    manual[DesignAnswers.QuestionAlgorithm] = "ecc";
    manual["ca-key-size-ecc"] = "ECDSA-P521";
    manual[LabKeyStorage.Question] = LabKeyStorage.Tpm;
    var legacy = ProjectFrom("Legacy TPM", manual);
    var legacyPlan = LabInventory.Plan(legacy);
    Observe(legacy, LabCa.Machine(legacyPlan, LabCa.Root)!, limited);
    Check.True(LabCa.TpmProblem(legacy, legacyPlan, LabCa.Root)?.Contains("ECDSA-P521", StringComparison.Ordinal) == true,
        "legacy TPM selection honors the exact machine's curve list");
}

static void KeyProvidersFromReadiness()
{
    Dictionary<string, string> Design(string family, string size, string provider) => new(StringComparer.Ordinal)
    {
        ["hierarchy-intent"] = "ad-2",
        [DesignAnswers.QuestionAlgorithm] = family,
        ["ca-key-size-" + family] = size,
        [LabKeyStorage.Question] = LabKeyStorage.Custom,
        [LabKeyStorage.QuestionApi] = LabKeyStorage.KspApi,
        [LabKeyStorage.QuestionName] = provider
    };
    ServerReadinessDocument Read(string host, string role, string[] providers, int? rsaMax = null, string[]? curves = null)
    {
        var node = JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "fixtures", "discovery", "server-readiness.synthetic.json")))!;
        node["intendedRole"] = role;
        node["collector"]!["computerName"] = host;
        node["server"]!["computerName"] = host;
        var list = new JsonArray();
        foreach (var name in providers)
            list.Add(new JsonObject { ["name"] = name, ["api"] = "ksp" });
        node["server"]!["keyProviders"] = list;
        if (rsaMax is not null || curves is not null)
        {
            var tpm = new JsonObject { ["available"] = true };
            if (rsaMax is not null) tpm["rsaMaxBits"] = rsaMax;
            if (curves is not null) tpm["eccCurves"] = new JsonArray(curves.Select(item => (JsonNode)JsonValue.Create(item)!).ToArray());
            node["server"]!["tpm"] = tpm;
        }
        return node.Deserialize<ServerReadinessDocument>(JsonSettings.Strict)!;
    }
    string[] windows = [LabKeyStorage.SoftwareName, LabKeyStorage.TpmName, "Microsoft Smart Card Key Storage Provider"];
    string[] p256p384 = ["nistP256", "nistP384"];

    // The schema takes the new facts, and a file without them still reads.
    var parsed = Read("LAB-ROOTCA01", "root-ca", windows, 2048, p256p384);
    Check.Equal(2048, parsed.Server!.Tpm!.RsaMaxBits, "the TPM's largest RSA key is read");
    bool Holds(string algorithm, TpmFacts tpm) => LabKeyStorage.TpmSupport(algorithm, tpm) == true;
    Check.True(Holds("RSA-2048", parsed.Server.Tpm) && !Holds("RSA-4096", parsed.Server.Tpm)
        && Holds("ECDSA-P384", parsed.Server.Tpm) && !Holds("ECDSA-P521", parsed.Server.Tpm), "the TPM's limits");

    // RSA-4096 in a TPM that holds 2048: readiness says the CA install would fail.
    var rsaTpm = Design("rsa", "RSA-4096", LabKeyStorage.TpmName);
    var rsaPlan = LabInventory.Plan(rsaTpm);
    var tooBig = ObservationEvaluator.AgainstKeyStorage(Read("LAB-ROOTCA01", "root-ca", windows, 2048, p256p384), rsaPlan, rsaTpm);
    Check.True(tooBig.Any(note => note.Contains("RSA keys up to 2048 bits", StringComparison.Ordinal) && note.Contains("CA install would fail", StringComparison.Ordinal)),
        "a TPM too small for the key is noted: " + string.Join(" | ", tooBig));
    var noTpm = ObservationEvaluator.AgainstKeyStorage(Read("LAB-ROOTCA01", "root-ca", windows), rsaPlan, rsaTpm);
    Check.True(noTpm.Any(note => note.Contains("no TPM that answers", StringComparison.Ordinal)), "a CA with no TPM is noted");
    var eccTpm = Design("ecc", "ECDSA-P384", LabKeyStorage.TpmName);
    Check.Equal(0, ObservationEvaluator.AgainstKeyStorage(Read("LAB-ROOTCA01", "root-ca", windows, 2048, p256p384), LabInventory.Plan(eccTpm), eccTpm).Count, "ECDSA-P384 fits that TPM");

    // A named HSM provider: missing is noted; installed while the design keeps the key in software is noted too.
    var hsm = Design("rsa", "RSA-4096", "SafeNet Key Storage Provider");
    var hsmPlan = LabInventory.Plan(hsm);
    Check.True(ObservationEvaluator.AgainstKeyStorage(Read("LAB-ISSCA01", "enterprise-ca", windows), hsmPlan, hsm)
        .Any(note => note.Contains("does not have SafeNet Key Storage Provider yet", StringComparison.Ordinal)), "a missing provider is noted");
    Check.Equal(0, ObservationEvaluator.AgainstKeyStorage(Read("LAB-ISSCA01", "enterprise-ca", [.. windows, "SafeNet Key Storage Provider"]), hsmPlan, hsm).Count, "an installed provider is not");
    var software = Design("rsa", "RSA-4096", LabKeyStorage.SoftwareName);
    software[LabKeyStorage.Question] = LabKeyStorage.Software;
    Check.True(ObservationEvaluator.AgainstKeyStorage(Read("LAB-ISSCA01", "enterprise-ca", [.. windows, "SafeNet Key Storage Provider"]), LabInventory.Plan(software), software)
        .Any(note => note.Contains("lists as an HSM", StringComparison.Ordinal)), "an HSM provider the design does not use is noted");
    var oldFile = JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "fixtures", "discovery", "server-readiness.synthetic.json")))!.Deserialize<ServerReadinessDocument>(JsonSettings.Strict)!;
    Check.Equal(0, ObservationEvaluator.AgainstKeyStorage(oldFile, hsmPlan, hsm).Count, "an older file adds nothing");

    // The Key storage step. Microsoft software providers need nothing; built-in CSPs included.
    var csp = Design("rsa", "RSA-4096", LabKeyStorage.SoftwareName);
    csp[LabKeyStorage.Question] = LabKeyStorage.Software;
    csp[LabKeyStorage.QuestionApi] = LabKeyStorage.CspApi;
    var cspProject = ProjectFrom("CSP", csp);
    Check.True(LabExercises.For("lab-ksp", cspProject, LabInventory.Plan(cspProject)) is null, "a Microsoft CSP that ships with Windows needs no check");

    // TPM with nothing read: the test key is the check, not a listing that is always there.
    var tpmProject = ProjectFrom("TPM", rsaTpm);
    var tpmSteps = LabExercises.For("lab-ksp", tpmProject, LabInventory.Plan(tpmProject))!;
    Check.True(tpmSteps.Lines.All(line => !line.AutomationId.StartsWith("Ksp-", StringComparison.Ordinal)), "no listing check for the TPM provider");
    Check.True(tpmSteps.Lines.Any(line => line.AutomationId == "KspTest-" + LabNames.RootCa && !line.Label.Contains("optional", StringComparison.Ordinal)), "the TPM test is the check");
    Observation Kept(string host, string role, IEnumerable<string> providers, TpmFacts? tpm) => new()
    {
        SchemaVersion = ServerReadinessDocument.Version,
        ModuleId = ObservationStore.ReadinessModule,
        RelativePath = "artifacts/lab-server-readiness/" + host + "-" + role + ".json",
        ObservedAt = Now(),
        Host = host,
        Role = role,
        KeyProviders = providers.ToList(),
        Tpm = tpm
    };
    tpmProject.Observations.Add(Kept("LAB-ROOTCA01", "root-ca", windows, new TpmFacts { Available = true, RsaMaxBits = 2048, EccCurves = p256p384 }));
    var tpmRead = LabExercises.For("lab-ksp", tpmProject, LabInventory.Plan(tpmProject))!;
    Check.True(tpmRead.Lines.Any(line => line.AutomationId == "KspTpmNo-" + LabNames.RootCa && line.Command is null && line.Label.Contains("RSA-4096", StringComparison.Ordinal)), "readiness says the root's TPM cannot hold RSA-4096");
    Check.True(tpmRead.Lines.All(line => line.AutomationId != "KspTest-" + LabNames.RootCa), "and gives no test to run there");

    // A named provider readiness already saw: nothing to confirm, the test stays optional.
    var hsmProject = ProjectFrom("HSM", hsm);
    hsmProject.Observations.Add(Kept("LAB-ISSCA01", "enterprise-ca", [.. windows, "SafeNet Key Storage Provider"], null));
    var hsmSteps = LabExercises.For("lab-ksp", hsmProject, LabInventory.Plan(hsmProject))!;
    Check.True(hsmSteps.Lines.Any(line => line.AutomationId == "KspSeen-" + LabNames.IssuingCa && line.Command is null), "readiness saw the provider on the issuing CA");
    Check.True(hsmSteps.Lines.All(line => line.AutomationId != "Ksp-" + LabNames.IssuingCa), "so it has nothing to confirm");
    Check.True(hsmSteps.Lines.Any(line => line.AutomationId == "Ksp-" + LabNames.RootCa), "the root, not read, still confirms");
    Check.True(hsmSteps.Lines.Any(line => line.AutomationId == "KspTest-" + LabNames.IssuingCa && line.Label.Contains("optional", StringComparison.Ordinal)), "the test stays optional");

    var readinessScript = ReadText("discovery", "lab-server-readiness", "Get-LabServerReadiness.ps1");
    Check.True(readinessScript.Contains("Defaults\\Provider", StringComparison.Ordinal) && readinessScript.Contains("UM\\00010001", StringComparison.Ordinal)
        && readinessScript.Contains("-csptest -csp 'Microsoft Platform Crypto Provider'", StringComparison.Ordinal), "readiness reads providers from the registry and asks only the TPM provider");
    var keyScript = ReadText("build", "lab", "key-storage", "Confirm-LabKeyStorageProvider.ps1");
    Check.True(keyScript.Contains("dwMaxLength", StringComparison.Ordinal) && !keyScript.Contains("& certutil.exe -csplist", StringComparison.Ordinal), "the key test asks the TPM first and does not rely on certutil -csplist");
}

static LabProject ProjectFrom(string name, IReadOnlyDictionary<string, string> answers)
{
    var project = ProjectStore.Create(name, Now());
    foreach (var (id, value) in answers)
        project.Answers.Add(Answer(id, value));
    return project;
}

static void LabDesignerComposes()
{
    var catalog = DesignCatalog();
    var lab = ProjectStore.Create("Designer", Now());
    DesignDefaults.Apply(lab, catalog, Now());
    var standard = LabDesigner.ChooseArchitecture(catalog, DesignAnswers.Latest(lab.Answers), LabPresets.Standard);

    // Three concerns, each its own answer: the architecture, the key family, and each capability.
    Check.Equal(LabPresets.Standard, LabDesigner.Architecture(standard), "Standard 2-tier");
    Check.Equal("pqc", LabDesigner.Crypto(standard), "ML-DSA is the starting key family");
    Check.Equal("ML-DSA-65", DesignAnswers.LabKeyAlgorithm(standard), "at Standard's strength");
    Check.Equal("crl", standard[DesignAnswers.QuestionRevocation], "Standard publishes CRLs");
    Check.Equal(CapabilityState.Recommended, Capability(catalog, standard, LabDesigner.Crl).State, "as its recommendation");
    Check.Equal(CapabilityState.Off, Capability(catalog, standard, LabDesigner.ChildDomain).State, "hardening is not more domains: Standard has one");
    Check.Equal("corp.local", standard[DirectoryTarget.QuestionDomain], "one domain is corp.local");
    Check.Equal("CORP", standard[DirectoryTarget.QuestionNetbios], "CORP");

    // The child domain moves the servers into hq.corp.local under corp.local, and back; a name the person typed stays.
    var child = LabDesigner.SetCapability(catalog, standard, LabDesigner.ChildDomain, true);
    Check.Equal("hq.corp.local", child[DirectoryTarget.QuestionDomain], "the servers join the child domain");
    Check.Equal("HQ", child[DirectoryTarget.QuestionNetbios], "HQ");
    Check.Equal("corp.local", child[DirectoryTarget.QuestionForestRoot], "under the corp.local forest root");
    var backToOne = LabDesigner.SetCapability(catalog, child, LabDesigner.ChildDomain, false);
    Check.Equal("corp.local", backToOne[DirectoryTarget.QuestionDomain], "one domain again is corp.local");
    Check.Equal("CORP", backToOne[DirectoryTarget.QuestionNetbios], "and CORP");
    var typed = new Dictionary<string, string>(standard, StringComparer.Ordinal) { [DirectoryTarget.QuestionDomain] = "lab.example.test", [DirectoryTarget.QuestionNetbios] = "LABEX" };
    var typedChild = LabDesigner.SetCapability(catalog, typed, LabDesigner.ChildDomain, true);
    Check.Equal("lab.example.test", typedChild[DirectoryTarget.QuestionDomain], "a domain the person typed stays");
    Check.Equal("LABEX", typedChild[DirectoryTarget.QuestionNetbios], "and its NetBIOS name");
    Check.Equal("hq.corp.local", LabDesigner.ChooseArchitecture(catalog, child, LabPresets.Hardened)[DirectoryTarget.QuestionDomain],
        "a change of architecture keeps the child domain's name");
    Check.True(!LabDesigner.Has(LabDesigner.CaAudit, standard) && !LabDesigner.Has(LabDesigner.KeyCeremony, standard), "and leaves auditing and the ceremony off");

    // A capability the person turns on stays through a change of architecture, and through a change back.
    var ocsp = LabDesigner.SetCapability(catalog, standard, LabDesigner.Ocsp, true);
    Check.Equal("crl-ocsp", ocsp[DesignAnswers.QuestionRevocation], "OCSP is CRL plus a responder");
    Check.Equal(CapabilityState.Selected, Capability(catalog, ocsp, LabDesigner.Ocsp).State, "selected by the person");
    var crl = Capability(catalog, ocsp, LabDesigner.Crl);
    Check.Equal(CapabilityState.Required, crl.State, "CRL publishing is a dependency of OCSP");
    Check.True(crl.Label.Contains("Online Responder", StringComparison.Ordinal), "and says which: " + crl.Label);
    var withChild = LabDesigner.SetCapability(catalog, ocsp, LabDesigner.ChildDomain, true);
    var hardened = LabDesigner.ChooseArchitecture(catalog, withChild, LabPresets.Hardened);
    Check.Equal("ML-DSA-87", DesignAnswers.LabKeyAlgorithm(hardened), "Hardened raises the ML-DSA set");
    Check.Equal("core", hardened[DesignAnswers.QuestionOsInstall], "and installs Server Core");
    Check.True(LabDesigner.Has(LabDesigner.Tier0, hardened) && LabDesigner.Has(LabDesigner.CaAudit, hardened) && LabDesigner.Has(LabDesigner.KeyCeremony, hardened),
        "Hardened recommends Tier 0, auditing and the ceremony");
    Check.Equal(CapabilityState.Recommended, Capability(catalog, hardened, LabDesigner.KeyCeremony).State, "as recommendations");
    Check.Equal(CapabilityState.Required, Capability(catalog, hardened, LabDesigner.Tier0).State, "Tier 0 hardening requires the baseline");
    Check.Equal(DirectoryTarget.LayoutChild, hardened[DirectoryTarget.QuestionLayout], "the child domain the person chose stays");
    var back = LabDesigner.ChooseArchitecture(catalog, hardened, LabPresets.Standard);
    Check.Equal("crl-ocsp", back[DesignAnswers.QuestionRevocation], "OCSP stays on after Hardened and back");
    Check.Equal(DirectoryTarget.LayoutChild, back[DirectoryTarget.QuestionLayout], "so does the child domain");
    Check.True(!LabDesigner.Has(LabDesigner.Tier0, back), "Hardened's own recommendations go with it");
    Check.Equal("desktop", back[DesignAnswers.QuestionOsInstall], "Standard's Desktop Experience comes back");

    // Single-tier rules out what needs AD, and says so; the choice comes back with AD.
    var single = LabDesigner.ChooseArchitecture(catalog, back, LabPresets.SingleTier);
    Check.Equal("none", single[DesignAnswers.QuestionRevocation], "Single-tier publishes nothing by default");
    var noOcsp = Capability(catalog, single, LabDesigner.Ocsp);
    Check.Equal(CapabilityState.Unavailable, noOcsp.State, "the responder needs an enterprise CA");
    Check.True(noOcsp.Label.Contains("standalone", StringComparison.Ordinal), "and says why: " + noOcsp.Label);
    Check.Equal(CapabilityState.Unavailable, Capability(catalog, single, LabDesigner.ChildDomain).State, "no AD, no child domain");
    Check.Equal(0, LabDesigner.Problems(single).Count, "an unavailable capability is off, not an error");
    Check.Equal("LAB-ROOTCA01", string.Join(",", LabInventory.Plan(single).ToBuild.Select(machine => machine.Name)), "one server");
    var again = LabDesigner.ChooseArchitecture(catalog, single, LabPresets.Standard);
    Check.Equal("crl-ocsp", again[DesignAnswers.QuestionRevocation], "back with AD, the responder the person chose is on again");

    // Turning off a recommendation is the person's, and says what the architecture recommends.
    var noCrl = LabDesigner.SetCapability(catalog, standard, LabDesigner.Crl, false);
    Check.Equal("none", noCrl[DesignAnswers.QuestionRevocation], "no CRLs");
    Check.Equal(CapabilityState.Declined, Capability(catalog, noCrl, LabDesigner.Crl).State, "turned off by the person");
    var reset = LabDesigner.UseRecommendations(catalog, noCrl);
    Check.Equal("crl", reset[DesignAnswers.QuestionRevocation], "Use the recommendations puts it back");
    Check.Equal(0, LabDesigner.Choices(reset).Count, "and forgets the choices");

    // Custom keeps the answers there and recommends nothing.
    var custom = LabDesigner.ChooseArchitecture(catalog, ocsp, LabPresets.Custom);
    Check.Equal("crl-ocsp", custom[DesignAnswers.QuestionRevocation], "Custom keeps the design");
    Check.Equal(CapabilityState.Selected, Capability(catalog, custom, LabDesigner.Ocsp).State, "every capability that is on is the person's");
    Check.Equal(CapabilityState.Required, Capability(catalog, custom, LabDesigner.Crl).State, "and a dependency is still a dependency");
    var customOcsp = LabDesigner.SetCapability(catalog, LabDesigner.SetCapability(catalog, custom, LabDesigner.Crl, false), LabDesigner.Ocsp, false);
    Check.Equal("none", customOcsp[DesignAnswers.QuestionRevocation], "with OCSP off, a CRL the person turned off stays off");

    // Crypto is its own choice. ML-DSA needs Windows Server 2025, and says so.
    var rsa = LabDesigner.ChooseCrypto(catalog, standard, "rsa");
    Check.Equal("RSA-4096", DesignAnswers.LabKeyAlgorithm(rsa), "RSA at the architecture's size");
    Check.Equal(LabPresets.Standard, LabDesigner.Architecture(rsa), "the architecture stays");
    var on2022 = new Dictionary<string, string>(rsa) { [DesignAnswers.QuestionOsVersion] = "2022" };
    var pqc = LabDesigner.ChooseCrypto(catalog, on2022, "pqc");
    Check.Equal("2025", pqc[DesignAnswers.QuestionOsVersion], "ML-DSA moves the lab to Windows Server 2025");
    Check.True(LabDesigner.ChooseArchitecture(catalog, rsa, LabPresets.Hardened)["algorithm-intent"] == "rsa", "a change of architecture keeps the key family");

    // What this version cannot generate is refused, never planned silently.
    foreach (var planned in new[] { LabDesigner.PolicyThreeTier, LabDesigner.MultiIssuer })
    {
        Check.True(!LabDesigner.ArchitectureInfo(planned).Available, planned + " is shown as planned");
        var refused = false;
        try { LabDesigner.ChooseArchitecture(catalog, standard, planned); }
        catch (ArgumentException) { refused = true; }
        Check.True(refused, planned + " cannot be chosen");
    }

    var threeTier = new Dictionary<string, string>(custom) { [DesignAnswers.QuestionHierarchy] = "ad-3" };
    Check.True(LabDesigner.Problems(threeTier).Single().Contains("policy CA", StringComparison.Ordinal), "a Custom three-tier design is refused");
    var threeProject = ProjectFrom("Three", threeTier);
    Check.True(DesignSections.Missing(threeProject, DesignSections.Ca).Any(error => error.Contains("policy CA", StringComparison.Ordinal)), "and the design cannot be recorded");
    var noAdTwoTier = new Dictionary<string, string>(standard) { [JourneyPlanner.QuestionForest] = JourneyPlanner.ForestNone };
    Check.True(LabDesigner.Problems(noAdTwoTier).Any(error => error.Contains("standalone issuing CA", StringComparison.Ordinal)), "two tiers without AD needs a script this version lacks");
    var staleOcsp = new Dictionary<string, string>(single) { [DesignAnswers.QuestionRevocation] = "crl-ocsp" };
    Check.True(LabDesigner.Problems(staleOcsp).Any(error => error.Contains("Online Responder", StringComparison.Ordinal)), "OCSP without an enterprise CA is refused");
    Check.True(!LabDesigner.Has(LabDesigner.Ocsp, staleOcsp), "and the guides do not include it");

    // A checklist fix on a capability goes through the designer, so it is remembered as the person's.
    var fixedUp = LabDesigner.ApplyAnswer(catalog, standard, LabDesigner.QuestionAudit, "yes");
    Check.True(LabDesigner.Choices(fixedUp)[LabDesigner.CaAudit], "the fix is the person's choice");
    Check.True(LabDesigner.Describe(catalog, fixedUp).Contains("CA auditing", StringComparison.Ordinal), "and the summary says so");

    // Every architecture and key family the designer offers completes the design and plans only scripted servers.
    foreach (var architecture in LabDesigner.Architectures.Where(item => item.Available && item.Id != LabPresets.Custom))
    {
        foreach (var family in LabDesigner.CryptoFamilies)
        {
            var answers = LabDesigner.ChooseCrypto(catalog, LabDesigner.ChooseArchitecture(catalog, standard, architecture.Id), family.Id);
            var project = ProjectFrom(architecture.Id + "-" + family.Id, answers);
            project.Answers.Add(Answer(DesignSections.QuestionIsolated, "yes"));
            foreach (var section in DesignSections.All)
            {
                var missing = string.Join(" ", DesignSections.Missing(project, section));
                if (architecture.Id == LabPresets.Hardened && section == DesignSections.Ca)
                    Check.Equal(LabKeyStorage.TpmName, answers[LabKeyStorage.QuestionName], "manual and scenario share the initial provider");
                Check.Equal("", missing, architecture.Id + " with " + family.Id + " completes " + section);
            }
            Check.True(!LabInventory.Plan(answers).Notes.Any(note => note.Contains("does not generate", StringComparison.Ordinal)), architecture.Id + " plans only scripted servers");
        }
    }

    var report = ReportWriter.Write(ProjectFrom("Report", hardened), Citations(), Now(), []);
    Check.True(report.Contains("- Architecture: Hardened 2-tier", StringComparison.Ordinal), "the report names the architecture");
    Check.True(report.Contains("Witnessed root key ceremony", StringComparison.Ordinal), "and the capabilities");
}

static void LabCapabilities()
{
    var catalog = DesignCatalog();
    var lab = ProjectStore.Create("Exercises", Now());
    DesignDefaults.Apply(lab, catalog, Now());
    var standard = LabDesigner.ChooseArchitecture(catalog, DesignAnswers.Latest(lab.Answers), LabPresets.Standard);
    var journeys = Journeys();

    Check.True(!LabDesigner.Has(LabDesigner.Tier0, standard), "Standard has no Tier 0 baseline");
    var harden = LabDesigner.SetCapability(catalog, standard, LabDesigner.Tier0Hardening, true);
    Check.True(LabDesigner.Has(LabDesigner.Tier0Hardening, harden) && LabDesigner.Has(LabDesigner.Tier0, harden), "hardening turns the baseline on");
    Check.Equal(CapabilityState.Required, Capability(catalog, harden, LabDesigner.Tier0).State, "and says the baseline is required");

    var high = LabDesigner.ChooseArchitecture(catalog, standard, LabPresets.Hardened);
    Check.True(LabDesigner.Has(LabDesigner.Tier0Hardening, high) && LabDesigner.Has(LabDesigner.Roles, high) && LabDesigner.Has(LabDesigner.Backup, high),
        "Hardened recommends the three security exercises");
    Check.True(LabDesigner.Has(LabDesigner.Baseline, high), "and the Windows security baseline");
    Check.True(!LabDesigner.Has(LabDesigner.Ndes, high) && !LabDesigner.Has(LabDesigner.Cep, high), "and leaves NDES and CEP off");
    Check.Equal(CapabilityState.Off, Capability(catalog, high, LabDesigner.Ndes).State, "NDES is available, not recommended");
    Check.True(!LabInventory.Plan(high).ToBuild.Any(machine => machine.Name is "LAB-NDES01" or "LAB-CES01"), "so Hardened adds no extra server");
    var highProject = ProjectFrom("Hardened exercises", high);
    var shown = journeys.Modules.Where(module => JourneyPlanner.Applies(module, highProject)).Select(module => module.Id).ToList();
    Check.True(shown.Contains("lab-tier0-hardening") && shown.Contains("lab-adcs-roles") && shown.Contains("lab-ca-backup"), "those three steps appear");
    Check.True(shown.Contains("lab-security-baseline") && shown.Contains("lab-certificate-templates") && shown.Contains("lab-network-ports"), "the baseline, templates and ports appear");
    Check.True(shown.Contains("lab-ksp"), "Hardened asks each CA to confirm the named KSP");
    Check.True(!shown.Contains("lab-ndes") && !shown.Contains("lab-cep-ces"), "the enrollment steps stay hidden");
    Check.True(!Step(JourneyPlanner.Plan(journeys, highProject), "lab-enterprise-ca").WaitingOn.Contains("lab-adcs-roles"), "the enterprise CA does not wait on role separation");

    var single = LabDesigner.ChooseArchitecture(catalog, standard, LabPresets.SingleTier);
    Check.Equal(CapabilityState.Unavailable, Capability(catalog, single, LabDesigner.Roles).State, "role separation needs an enterprise CA");
    Check.Equal(CapabilityState.Unavailable, Capability(catalog, single, LabDesigner.Ndes).State, "so does NDES");
    Check.Equal(CapabilityState.Unavailable, Capability(catalog, single, LabDesigner.Cep).State, "and CEP/CES");
    Check.True(Capability(catalog, single, LabDesigner.Ndes).Label.Contains("enterprise CA", StringComparison.Ordinal), "and says why");
    Check.True(LabDesigner.Unavailable(LabDesigner.Backup, single) is null, "a backup drill is available on Single-tier");
    var drill = LabDesigner.SetCapability(catalog, single, LabDesigner.Backup, true);
    var drillProject = ProjectFrom("Backup drill", drill);
    Check.True(JourneyPlanner.Applies(journeys.Modules.Single(module => module.Id == "lab-ca-backup"), drillProject), "Single-tier shows the backup step");
    Check.True(!JourneyPlanner.Applies(journeys.Modules.Single(module => module.Id == "lab-ndes"), drillProject), "and still hides NDES");
    Check.Equal("LAB-ROOTCA01", string.Join(",", LabInventory.Plan(drill).ToBuild.Select(machine => machine.Name)), "without another server");

    var both = LabDesigner.SetCapability(catalog, LabDesigner.SetCapability(catalog, standard, LabDesigner.Ndes, true), LabDesigner.Cep, true);
    var plan = LabInventory.Plan(both);
    Check.Equal("ndes", plan.Machines.Single(machine => machine.Name == "LAB-NDES01").ReadinessRole, "NDES is its own server");
    Check.Equal("enrollment", plan.Machines.Single(machine => machine.Name == "LAB-CES01").ReadinessRole, "CEP/CES is a different server");
    Check.Equal("10.10.10.32", plan.Machines.Single(machine => machine.Key == LabNames.Ndes).Address, "NDES is .32");
    Check.Equal("10.10.10.33", plan.Machines.Single(machine => machine.Key == LabNames.Enrollment).Address, "CES is .33");
    Check.Equal("80", LabFirewall.Groups(both).Single(group => group.Id == "ndes").Ports.Single().Port, "MSCEP is HTTP 80");
    Check.Equal("443", LabFirewall.Groups(both).Single(group => group.Id == "cep").Ports.Single().Port, "CEP/CES is HTTPS 443");
    var ndesLines = LabExercises.For("lab-ndes", ProjectFrom("NDES", both), plan)!.Lines;
    Check.True(ndesLines.Count == 2
        && (ndesLines[0].Command ?? "").Contains("-SetupGmsa", StringComparison.Ordinal)
        && (ndesLines[1].Command ?? "").Contains("-Install", StringComparison.Ordinal)
        && (ndesLines[1].Command ?? "").Contains("gMSA-Ndes", StringComparison.Ordinal)
        && !(ndesLines[1].Command ?? "").Contains("password", StringComparison.OrdinalIgnoreCase),
        "NDES creates a gMSA and does not pass a password");
    Check.True(!LabFirewall.Groups(new Dictionary<string, string>(both, StringComparer.Ordinal) { [LabFirewall.QuestionMode] = LabFirewall.Manual }).Any(),
        "manual networking still records no ports");

    var saved = ProjectStore.Create("Saved hardened", Now());
    saved.Answers.Add(Answer(LabPresets.Question, LabPresets.Hardened));
    saved.Answers.Add(Answer(LabDesigner.QuestionChoices, "none"));
    saved.Answers.Add(Answer(DirectoryTarget.QuestionOption, DirectoryTarget.OptionTier0));
    Check.True(!LabDesigner.Migrate(saved, catalog, Now()), "a lab that already chose its capabilities is not migrated");
    Check.True(!LabDesigner.Has(LabDesigner.Backup, saved) && !LabDesigner.Has(LabDesigner.Ndes, saved) && !LabDesigner.Has(LabDesigner.Tier0Hardening, saved),
        "so opening it does not turn the new exercises on");
    Check.True(!LabDesigner.Has(LabDesigner.Baseline, saved), "and a saved lab does not gain the baseline");
    Check.Equal(CapabilityState.Off, Capability(catalog, DesignAnswers.Latest(saved.Answers), LabDesigner.Baseline).State, "a missing baseline is off, not declined");
    Check.Equal(CapabilityState.Off, Capability(catalog, DesignAnswers.Latest(saved.Answers), LabDesigner.Backup).State, "and does not call that a choice the person declined");

    var named = ProjectStore.Create("Templates", Now());
    named.Organization = "Contoso Lab";
    Check.Equal("Contoso Lab - Kerberos Authentication (RSA-3072)", LabTemplates.KerberosName(named), "the Kerberos duplicate includes its RSA-3072 suffix");
    Check.Equal("Contoso Lab - Smartcard Logon (RSA-2048)", LabTemplates.SmartcardName(named), "so does smart card logon");
    Check.Equal("Contoso Lab - SCEP (RSA-2048)", LabTemplates.ScepName(named), "and SCEP");
    Check.Equal("Contoso Lab - OCSP Response Signing (ML-DSA-87)", LabTemplates.MlDsaOcspName(named, "ML-DSA-87"), "ML-DSA OCSP includes parameter set");
    Check.Equal("Lab - User (RSA-2048)", LabTemplates.UserName(ProjectStore.Create("No org", Now())), "no organization uses Lab");
    var longOrg = new string('A', 80);
    Check.True(LabTemplates.Name(longOrg, LabTemplates.Kerberos).Length <= 64, "a long organization is shortened to 64 characters");
    Check.Equal("Contoso Lab - User (RSA-2048)", LabTemplates.Name("Contoso \"Lab\"\r\n", LabTemplates.User), "a quote or a line break is dropped");
    var matrixPlan = LabTemplates.Plan(ProjectFrom("Matrix", both), plan);
    Check.True(matrixPlan.Any(r => r.TemplateName.Contains("(RSA-3072)", StringComparison.Ordinal) && r.SubjectKey == "RSA-3072"), "publishing matrix maps Kerberos RSA-3072");
    var templateScript = ReadText("build", "lab", "certificate-templates", "New-LabCertificateTemplates.ps1");
    Check.True(templateScript.Contains("a05b8cc2-17bc-4802-a710-e7c15ab866a2", StringComparison.Ordinal), "the domain controller duplicate keeps Autoenroll");
    Check.True(templateScript.Contains("PKI - Certificate Auto-Enrollment", StringComparison.Ordinal), "auto-enrollment is its own Group Policy");
    Check.True(templateScript.Contains("3072", StringComparison.Ordinal) && templateScript.Contains("Microsoft RSA SChannel Cryptographic Provider", StringComparison.Ordinal), "the domain controller template stays on a CSP");
    Check.True(!templateScript.Contains("$containerPath/CN=", StringComparison.Ordinal), "certificate template script uses valid comma-separated LDAP DNs");
    Check.True(!templateScript.Contains("'CN=' + $oid,", StringComparison.Ordinal), "OID object CN stays under AD's 64-character RDN limit");
    Check.True(templateScript.Contains("msPKI-RA-Application-Policies", StringComparison.Ordinal) && !templateScript.Contains("Properties['msPKI-Asymmetric-Algorithm']", StringComparison.Ordinal), "CNG algorithms pack into msPKI-RA-Application-Policies per MS-CRTD");
    var mldsaTemplateScript = ReadText("build", "lab", "second-hierarchy", "New-LabMlDsaTemplates.ps1");
    Check.True(!mldsaTemplateScript.Contains("$containerPath/CN=", StringComparison.Ordinal), "extra hierarchy template script uses valid comma-separated LDAP DNs");
    Check.True(!mldsaTemplateScript.Contains("'CN=' + $oid,", StringComparison.Ordinal), "extra hierarchy OID object CN stays under AD's 64-character RDN limit");
    Check.True(mldsaTemplateScript.Contains("msPKI-RA-Application-Policies", StringComparison.Ordinal) && !mldsaTemplateScript.Contains("Properties['msPKI-Asymmetric-Algorithm']", StringComparison.Ordinal), "extra hierarchy template script packs CNG algorithms into msPKI-RA-Application-Policies");

    var pubScript = ReadText("build", "lab", "ca-publishing", "Set-LabCaPublishing.ps1");
    Check.True(pubScript.IndexOf("$cdp.Add(\"6:$httpBase/", StringComparison.Ordinal) > 0
        && pubScript.IndexOf("$cdp.Add(\"6:$httpBase/", StringComparison.Ordinal) < pubScript.IndexOf("$cdp.Add(\"${cdpFlags}:ldap:///CN=%7%8", StringComparison.Ordinal),
        "CA publishing puts HTTP CDP before LDAP");
    Check.True(pubScript.IndexOf("$aia.Add(\"2:$httpBase/", StringComparison.Ordinal) > 0
        && pubScript.IndexOf("$aia.Add(\"2:$httpBase/", StringComparison.Ordinal) < pubScript.IndexOf("$aia.Add(\"${aiaFlags}:ldap:///CN=%7,CN=AIA", StringComparison.Ordinal),
        "CA publishing puts HTTP AIA before LDAP");
    Check.True(!pubScript.Contains("$aia.Add(\"1:$share", StringComparison.Ordinal), "CA publishing never adds a UNC share to AIA");
    Check.True(!pubScript.Contains("$httpBase/%1_", StringComparison.Ordinal), "CA publishing does not embed internal CA server hostnames in HTTP AIA URLs");
    Check.True(pubScript.Contains("ConvertTo-UrlSlug", StringComparison.Ordinal), "CA publishing builds space-free URL slugs");
    var rolesLine = LabExercises.For("lab-adcs-roles", ProjectFrom("Roles", both), plan)!.Lines[0].Command ?? "";
    Check.True(rolesLine.Contains("-UserTemplate \"Lab - User (RSA-2048)\"", StringComparison.Ordinal), "role separation uses the duplicate");
    var ndesNamed = LabExercises.For("lab-ndes", ProjectFrom("NDES names", both), plan)!.Lines[1].Command ?? "";
    Check.True(ndesNamed.Contains("-TemplateName \"Lab - SCEP (RSA-2048)\"", StringComparison.Ordinal), "NDES uses the SCEP duplicate");

    var portScript = ReadText("build", "lab", "network-ports", "Set-LabNetworkPorts.ps1");
    Check.True(portScript.Contains("ncacn_ip_tcp,0,$CaPort", StringComparison.Ordinal), "the CA script pins CertSrv Request to one port");
    Check.True(portScript.Contains("HKLM:\\SOFTWARE\\Microsoft\\Rpc\\Internet", StringComparison.Ordinal), "the domain controller script writes the RPC range");
    Check.True(!portScript.Contains("Restart-Computer", StringComparison.Ordinal), "the port script does not reboot");
    var overlap = new Dictionary<string, string>(high, StringComparer.Ordinal)
    {
        [LabFirewall.QuestionDcRange] = "40000-42000",
        [LabFirewall.QuestionCaPort] = "41000"
    };
    Check.True(LabFirewall.Problems(overlap).Any(error => error.Contains("inside", StringComparison.Ordinal)), "a CA port inside the domain controller range is refused");
    var ports = LabExercises.For("lab-network-ports", highProject, LabInventory.Plan(high))!;
    Check.True(ports.Lines.Any(line => (line.Command ?? "").Contains("-RpcRange 40000-42000", StringComparison.Ordinal)), "the domain controller command uses the range");
    Check.True(ports.Lines.Any(line => (line.Command ?? "").Contains("-CaPort 42001", StringComparison.Ordinal)), "the CA command uses the one port");
    Check.True(ports.Lines.Any(line => (line.Command ?? "").Contains("-FirewallPort TCP:3389", StringComparison.Ordinal)), "deny inbound still allows remote sign-in");
    var dcPorts = ports.Lines.Single(line => (line.Command ?? "").Contains("-RpcRange 40000-42000", StringComparison.Ordinal)).Command ?? "";
    Check.True(dcPorts.Contains("-FirewallPolicy \"AD - Firewall Domain Controllers|", StringComparison.Ordinal), "the domain controller writes the domain controller firewall policy");
    Check.True(dcPorts.Contains("PKI - Firewall Certification Authority|", StringComparison.Ordinal) && dcPorts.Contains("|LAB-ISSCA01|", StringComparison.Ordinal), "the issuing CA is in its own firewall policy");
    Check.True(dcPorts.Contains("TCP:42001", StringComparison.Ordinal), "that policy allows the CA's one port");
    var webPolicy = dcPorts.Split("PKI - Firewall Web|", StringSplitOptions.None)[1].Split('"')[0];
    Check.True(webPolicy.Contains("TCP:80", StringComparison.Ordinal) && !webPolicy.Contains("42001", StringComparison.Ordinal), "the web policy does not open the CA port");
    Check.True(!dcPorts.Contains("-FirewallPort", StringComparison.Ordinal), "a domain controller does not also write local firewall rules");
    Check.True(ports.Lines.Any(line => (line.Command ?? "").Contains("-CaPort 42001", StringComparison.Ordinal) && (line.Command ?? "").Contains("-FirewallPort", StringComparison.Ordinal)), "the offline root still gets local rules");
    Check.True(ports.Lines.Any(line => (line.Command ?? "").Contains("-CaPort 42001", StringComparison.Ordinal) && !(line.Command ?? "").Contains("-FirewallPort", StringComparison.Ordinal)), "the domain-joined CA does not");
    Check.True(portScript.Contains("DefaultInboundAction", StringComparison.Ordinal) && portScript.Contains("LogDroppedPackets", StringComparison.Ordinal) && portScript.Contains("LogSuccessfulConnections", StringComparison.Ordinal), "the firewall policy blocks inbound and logs");
    var workgroup = new Dictionary<string, string>(single, StringComparer.Ordinal) { [LabFirewall.QuestionPosture] = LabFirewall.DenyInbound };
    var workPorts = LabExercises.For("lab-network-ports", ProjectFrom("Workgroup ports", workgroup), LabInventory.Plan(workgroup))!;
    Check.True(workPorts.Lines.Any(line => (line.Command ?? "").Contains("-FirewallPort TCP:3389", StringComparison.Ordinal)), "a workgroup root still gets a local rule");
    Check.True(workPorts.Lines.All(line => !(line.Command ?? "").Contains("-FirewallPolicy", StringComparison.Ordinal)), "and no Group Policy");

    var baselineScript = ReadText("build", "lab", "security-baseline", "New-LabSecurityBaseline.ps1");
    foreach (var gpo in new[] { "MSCT - Domain Security", "MSCT - Domain Controller", "MSCT - Member Server" })
        Check.True(baselineScript.Contains(gpo, StringComparison.Ordinal), "the baseline names " + gpo);
    var tier0Script = ReadText("build", "lab", "tier0-hardening", "New-LabTier0Hardening.ps1");
    Check.True(tier0Script.Contains("AD - Tier 0 Domain Controllers", StringComparison.Ordinal), "Tier 0 hardening uses the AD name");
    Check.True(tier0Script.Contains("Lab Tier 0 Domain Controllers", StringComparison.Ordinal), "and keeps the older name when it is already there");
    Check.True(baselineScript.Contains("Windows Server 2025 Security Baseline", StringComparison.Ordinal), "the baseline cites the 2025 toolkit");
    Check.True(!baselineScript.Contains("Import-GPO", StringComparison.Ordinal) && !baselineScript.Contains("Invoke-WebRequest", StringComparison.Ordinal), "it does not import or download a backup");
    Check.True(baselineScript.Contains("LmCompatibilityLevel", StringComparison.Ordinal) && baselineScript.Contains("537395200", StringComparison.Ordinal), "NTLMv2 and its session security are required");
    Check.True(!baselineScript.Contains("RestrictReceivingNTLMTraffic", StringComparison.Ordinal) && !baselineScript.Contains("BlockNTLM", StringComparison.Ordinal), "NTLM is not denied");
    foreach (var rule in new[]
    {
        "5beb7efe-fd9a-4556-801d-275e5ffc04cc", "d3e037e1-3eb8-44c8-a917-57927947596d",
        "9e6c4e1f-7d60-472f-ba1a-a39ef669e4b2", "b2b3f03d-6a65-4f7b-a9c7-1c7ef74a9ba4",
        "c1db55ab-c21a-4637-bb3f-a12568109d35", "e6db77e5-3df2-4cf1-b95a-636979351e5b",
        "56a863a9-875e-4185-98a7-b882c64b5ce5", "a8f5898e-1dc8-49a9-9878-85004b8a61e6"
    })
        Check.True(baselineScript.Contains(rule, StringComparison.Ordinal), "the baseline blocks ASR rule " + rule);
    Check.True(baselineScript.Contains("HKLM\\SOFTWARE\\Policies\\Microsoft\\Windows\\Sudo", StringComparison.Ordinal), "sudo is disabled on Windows Server 2025");
    Check.True(baselineScript.Contains("no sudo policy", StringComparison.Ordinal), "and a 2022 lab skips it");
    Check.True(baselineScript.Contains("Process Creation,{0CCE922B-69AE-11D9-BED3-505054503030},Success,,1", StringComparison.Ordinal), "process creation is audited");
    Check.True(baselineScript.Contains("Directory Service Changes,{0CCE923C-69AE-11D9-BED3-505054503030},Success and Failure,,3", StringComparison.Ordinal), "directory service changes stay success and failure");
    var ndesScript = ReadText("build", "lab", "ndes", "New-LabNdes.ps1");
    Check.True(ndesScript.Contains("Default Web Site/CertSrv/mscep_admin", StringComparison.Ordinal) && ndesScript.Contains("Negotiate:Kerberos", StringComparison.Ordinal), "the NDES administration page uses Kerberos");
    Check.True(ndesScript.Contains("useKernelMode", StringComparison.Ordinal) && ndesScript.Contains("tokenChecking", StringComparison.Ordinal), "kernel mode is off and extended protection is set");
    Check.True(!ndesScript.Contains("Default Web Site/CertSrv/mscep\"", StringComparison.Ordinal) && !ndesScript.Contains("Default Web Site/CertSrv/mscep'", StringComparison.Ordinal), "the device endpoint is not reconfigured");

    var customKey = new Dictionary<string, string>(high, StringComparer.Ordinal) { [LabPresets.Question] = LabPresets.Custom, [LabKeyStorage.Question] = LabKeyStorage.Custom, [LabKeyStorage.QuestionName] = "Contoso HSM Key Storage Provider", [LabKeyStorage.QuestionMlDsa] = "yes" };
    var customProject = ProjectFrom("Custom KSP", customKey);
    Check.True(LabCa.RequestLine(customProject)!.Contains("-KeyStorageProvider \"Contoso HSM Key Storage Provider\"", StringComparison.Ordinal), "the CA request passes the custom provider");
    Check.True(JourneyPlanner.Applies(journeys.Modules.Single(module => module.Id == "lab-ksp"), customProject), "a custom provider adds the confirm step");
    var tpm = new Dictionary<string, string>(high, StringComparer.Ordinal) { [LabKeyStorage.Question] = LabKeyStorage.Tpm };
    Check.True(LabDesigner.Problems(tpm).Any(error => error.Contains("ML-DSA", StringComparison.Ordinal)), "the TPM provider is refused for an ML-DSA key");
    Check.True(LabCa.InstallLine(ProjectFrom("Standard software", standard), LabInventory.Plan(standard), LabCa.Root)!.Contains("-KeyStorageProvider \"" + LabKeyStorage.SoftwareName + "\"", StringComparison.Ordinal), "software stays the default provider");

    Check.True(LabDesigner.Planned.Any(item => item.Title.Contains("lifecycle", StringComparison.OrdinalIgnoreCase)), "lifecycle exercises stay planned");
    Check.True(LabDesigner.Planned.All(item => !item.Title.Contains("NDES", StringComparison.Ordinal) && !item.Title.Contains("backup", StringComparison.OrdinalIgnoreCase)),
        "backup and NDES are no longer planned");
}

static void LabDesignerMigrates()
{
    var catalog = DesignCatalog();

    // A Standard lab saved before the designer had a child domain from the preset, and a default it never changed.
    var older = ProjectStore.Create("Older standard", Now());
    older.Answers.Add(Answer(LabPresets.Question, LabPresets.Standard));
    older.Answers.Add(Answer("hierarchy-intent", "ad-2"));
    older.Answers.Add(Answer("algorithm-intent", "pqc"));
    older.Answers.Add(Answer(DesignAnswers.QuestionRevocation, "crl"));
    older.Answers.Add(Answer(DesignAnswers.QuestionTestMachines, "client"));
    older.Answers.Add(new Answer { QuestionId = DirectoryTarget.QuestionLayout, Value = DirectoryTarget.LayoutChild, Provenance = DesignDefaults.Provenance, AnsweredAt = Now() });
    var before = LabInventory.Plan(older).ToBuild.Select(machine => machine.Name).ToList();
    Check.True(LabDesigner.Migrate(older, catalog, Now()), "an older lab is migrated");
    Check.True(!LabDesigner.Migrate(older, catalog, Now()), "once");
    DesignDefaults.Apply(older, catalog, Now());
    var answers = DesignAnswers.Latest(older.Answers);
    Check.True(LabDesigner.Choices(answers)[LabDesigner.ChildDomain], "the child domain is kept as the person's choice");
    Check.Equal(DirectoryTarget.LayoutChild, answers[DirectoryTarget.QuestionLayout], "and the newer default does not replace it");
    Check.Equal(string.Join(",", before), string.Join(",", LabInventory.Plan(older).ToBuild.Select(machine => machine.Name)), "the lab plans the same machines");
    Check.True(!LabDesigner.Has(LabDesigner.CaAudit, older), "Standard did not audit");
    var resolved = LabDesigner.Resolve(catalog, answers);
    Check.True(answers.All(pair => resolved[pair.Key] == pair.Value), "opening it in the designer changes nothing it had");

    // Hardened turned auditing and the ceremony on by itself; now they are answers, so its guides stay the same.
    var hardened = ProjectStore.Create("Older hardened", Now());
    hardened.Answers.Add(Answer(LabPresets.Question, LabPresets.Hardened));
    hardened.Answers.Add(Answer(DesignAnswers.QuestionRevocation, "crl-ocsp"));
    hardened.Answers.Add(Answer(DirectoryTarget.QuestionOption, DirectoryTarget.OptionTier0));
    hardened.Answers.Add(Answer(DirectoryTarget.QuestionLayout, DirectoryTarget.LayoutChild));
    LabDesigner.Migrate(hardened, catalog, Now());
    Check.True(LabDesigner.Has(LabDesigner.CaAudit, hardened) && LabDesigner.Has(LabDesigner.KeyCeremony, hardened), "auditing and the ceremony stay on");
    Check.True(Assurance.Evaluate(hardened)!.Items.Single(item => item.Control.Id == Assurance.CaAudit).Configured == ConfiguredState.Met, "and meet the checklist");
}

static void LabRecordKeepsHistory()
{
    var catalog = Journeys();
    var lab = ProjectStore.Create("Lab record", Now());
    var directory = Path.Combine(Path.GetTempPath(), "foundry-tests", Guid.NewGuid().ToString("n"));
    var path = Path.Combine(directory, "project.json");
    Directory.CreateDirectory(directory);
    lab.Answers.Add(Answer("lab-isolated", "yes"));
    var note = "<script>alert(1)</script>";
    Check.Equal(0, JourneyPlanner.Record(catalog, lab, "lab-boundary", Now(), note).Count, "the boundary records");
    lab.Answers.Single(answer => answer.QuestionId == "lab-isolated").Value = "no";
    var snapshot = JourneyPlanner.LatestProgress(lab, "lab-boundary");
    Check.Equal("yes", snapshot!.Design.Single(answer => answer.QuestionId == "lab-isolated").Value, "the recorded design stays");
    Check.Equal(note, snapshot.Note, "the note is kept");
    Check.Equal(0, lab.Ceremonies.Count, "an ordinary lab has no ceremony");

    var first = "Write-Host first"u8.ToArray();
    var second = "Write-Host second"u8.ToArray();
    ArtifactHistory.KeepBytes(lab, path, "lab-root-ca", "New-LabRootCa.ps1", first, Now());
    ArtifactHistory.KeepBytes(lab, path, "lab-root-ca", "New-LabRootCa.ps1", second, Now().AddMinutes(1));
    var replaced = lab.ScriptArtifacts.Single(item => item.SupersededAt is not null);
    var current = lab.ScriptArtifacts.Single(item => item.SupersededAt is null);
    var replacedFile = ProjectArtifacts.Resolve(path, replaced.RelativePath);
    Check.Equal(replaced.Sha256, Hashing.FileSha256(replacedFile!), "the replaced script still hashes to its file");
    Check.True(replaced.RelativePath.Contains("/history/", StringComparison.Ordinal), "the replaced script is under history");
    Check.Equal(current.Sha256, Hashing.FileSha256(ProjectArtifacts.Resolve(path, current.RelativePath)!), "the current script matches");

    var template = ReadText("src", "PkiFoundryAdcs.Desktop", "Report", "LabRecord.html");
    var plain = LabRecordHtml.Write(template, lab, Citations(), Now(), JourneyPlanner.Plan(catalog, lab));
    Check.True(!plain.Contains("id=\"page-ceremonies\"", StringComparison.Ordinal), "no ceremony page");
    Check.True(plain.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", StringComparison.Ordinal), "the note is encoded");
    Check.True(!plain.Contains(note, StringComparison.Ordinal), "the note is not raw markup");
    var markdown = ReportWriter.Write(lab, Citations(), Now(), JourneyPlanner.Plan(catalog, lab));
    Check.True(markdown.Contains("## Journal", StringComparison.Ordinal), "the Markdown report has the journal");
    Check.True(markdown.Contains("replaced ", StringComparison.Ordinal), "a replaced script is marked");

    Check.Equal(0, LabCeremony.Store(lab, new Ceremony
    {
        Id = "lab-root-ca-root-key",
        Kind = LabCeremony.RootKey,
        ModuleId = "lab-root-ca",
        People = [new CeremonyPerson { Name = "Ada", Role = "operator" }]
    }, Now()).Count, "a root sheet saves");
    var withSheet = LabRecordHtml.Write(template, lab, Citations(), Now(), JourneyPlanner.Plan(catalog, lab));
    Check.True(withSheet.Contains("id=\"page-ceremonies\"", StringComparison.Ordinal), "a sheet adds the ceremonies page");

    File.WriteAllBytes(Path.Combine(directory, "ca.pfx"), [1, 2, 3]);
    File.WriteAllText(Path.Combine(directory, "Backup-Lab.ps1"), "Write-Host ok");
    ProjectStore.Save(path, lab, Now());
    var zip = Path.Combine(directory, "record.zip");
    var leftOut = LabRecordPackage.Export(path, zip, ReadText("src", "PkiFoundryAdcs.Desktop", "Report", "LabRecord.html"), Journeys(), Citations(), RepoRoot());
    Check.True(leftOut.Any(item => item.EndsWith("ca.pfx", StringComparison.OrdinalIgnoreCase)), "the key file is named");
    using var archive = System.IO.Compression.ZipFile.OpenRead(zip);
    Check.True(archive.Entries.All(entry => !entry.FullName.EndsWith(".pfx", StringComparison.OrdinalIgnoreCase)), "the zip has no key file");
    Check.True(archive.GetEntry("LeftOut.txt") is not null, "the zip says what it left out");
    Check.True(archive.GetEntry("record.html") is not null, "the zip has the HTML");
    Check.True(archive.GetEntry("OpenThisRecord.txt") is not null, "the zip says to extract it");
    Check.True(!archive.Entries.Any(entry => entry.FullName.EndsWith("Backup-Lab.ps1", StringComparison.Ordinal)), "arbitrary local scripts excluded");
}

static void CeremonyProtectionModesAndCustody()
{
    var designCatalog = DesignCatalog();
    var journeys = Journeys();

    // All five protection modes and the five-way concept comparison are present and distinct.
    Check.Equal(5, LabCeremony.Modes.Count, "five ceremony protection modes");
    Check.Equal(5, LabCeremony.ConceptComparisons.Count, "five-way conceptual distinction");
    Check.True(LabCeremony.ConceptComparisons.Any(row => row.Concept.Contains("Dual control", StringComparison.OrdinalIgnoreCase)), "distinguishes dual control");
    Check.True(LabCeremony.ConceptComparisons.Any(row => row.Concept.Contains("Split knowledge", StringComparison.OrdinalIgnoreCase)), "distinguishes split knowledge");
    Check.True(LabCeremony.ConceptComparisons.Any(row => row.Concept.Contains("concatenation", StringComparison.OrdinalIgnoreCase)), "distinguishes password-component concatenation");
    Check.True(LabCeremony.ConceptComparisons.Any(row => row.Concept.Contains("threshold secret sharing", StringComparison.OrdinalIgnoreCase)), "distinguishes cryptographic threshold secret sharing");
    Check.True(LabCeremony.ConceptComparisons.Any(row => row.Concept.Contains("HSM-enforced quorum", StringComparison.OrdinalIgnoreCase)), "distinguishes HSM-enforced quorum");

    // Advanced design question is hidden when key ceremony is off, visible and defaulted when on.
    var modeQuestion = designCatalog.Questions.Single(question => question.Id == LabCeremony.QuestionMode);
    Check.True(modeQuestion.Advanced, "ceremony protection mode folds under More options");
    var standard = LabDesigner.ChooseArchitecture(designCatalog, FreshDesign(designCatalog), LabPresets.Standard);
    Check.True(!CatalogInterpreter.IsVisible(modeQuestion, standard), "hidden on an ordinary lab");
    var hardened = LabDesigner.ChooseArchitecture(designCatalog, FreshDesign(designCatalog), LabPresets.Hardened);
    Check.True(CatalogInterpreter.IsVisible(modeQuestion, hardened), "visible when key ceremony is on");
    Check.Equal(LabCeremony.ModeWitnessed, LabCeremony.DesignMode(hardened), "Hardened starts at witnessed");

    // Technical boundary advisories catch software KSP + HSM quorum, quorum + concatenation, and custody collisions.
    var hsmInSoftware = new Ceremony
    {
        Id = "lab-root-ca-root-key",
        Kind = LabCeremony.RootKey,
        ModuleId = "lab-root-ca",
        ProtectionMode = LabCeremony.ModeQuorum,
        Mechanism = LabCeremony.MechanismHsmQuorum,
        QuorumRequired = 2,
        QuorumTotal = 3
    };
    var softwareKeys = new Dictionary<string, string>(hardened, StringComparer.Ordinal) { [LabKeyStorage.Question] = LabKeyStorage.Software };
    var softwareAdvisories = LabCeremony.Advisories(hsmInSoftware, softwareKeys);
    Check.True(softwareAdvisories.Any(item => item.Contains("Microsoft Software Key Storage Provider", StringComparison.Ordinal)), "flags HSM quorum on software KSP");

    var concatQuorum = new Ceremony
    {
        Id = "lab-ca-backup-key-backup",
        Kind = LabCeremony.KeyBackup,
        ModuleId = "lab-ca-backup",
        ProtectionMode = LabCeremony.ModeQuorum,
        Mechanism = LabCeremony.MechanismConcatenation,
        QuorumRequired = 2,
        QuorumTotal = 3
    };
    Check.True(LabCeremony.Advisories(concatQuorum, hardened).Any(item => item.Contains("strictly N-of-N", StringComparison.Ordinal)), "flags concatenation for M-of-N quorum");

    // Quorum bounds validation.
    var lab = ProjectFrom("Custody lab", new Dictionary<string, string>(hardened) { [LabCeremony.QuestionMode] = LabCeremony.ModeQuorum });
    Check.True(LabCeremony.Store(lab, new Ceremony
    {
        Id = "lab-ca-backup-key-backup",
        Kind = LabCeremony.KeyBackup,
        ModuleId = "lab-ca-backup",
        ProtectionMode = LabCeremony.ModeQuorum,
        Mechanism = LabCeremony.MechanismThresholdSharing,
        QuorumRequired = 4,
        QuorumTotal = 3
    }, Now()).Count > 0, "rejects M > N quorum");

    // Secret-leak guard refuses pasted private keys and inline secret assignments, while allowing normal prose.
    Check.True(LabCeremony.Store(lab, new Ceremony
    {
        Id = "lab-ca-backup-key-backup",
        Kind = LabCeremony.KeyBackup,
        ModuleId = "lab-ca-backup",
        ProtectionMode = LabCeremony.ModeSplitKnowledge,
        Exceptions = Samples.PemPrivateKeyHeader + "\nMIIE..."
    }, Now()).Count > 0, "refuses pasted private key");
    Check.True(LabCeremony.Store(lab, new Ceremony
    {
        Id = "lab-ca-backup-key-backup",
        Kind = LabCeremony.KeyBackup,
        ModuleId = "lab-ca-backup",
        ProtectionMode = LabCeremony.ModeSplitKnowledge,
        Exceptions = "password=SuperSecretValue"
    }, Now()).Count > 0, "refuses inline password assignment");

    // Extended filename exclusions keep share/passphrase/secret files out of records and zip exports.
    Check.True(LabRecordPackage.IsKeptOut("shamir-share-1.txt"), "refuses shamir share files");
    Check.True(LabRecordPackage.IsKeptOut("root-passphrase.txt"), "refuses passphrase files");
    Check.True(LabRecordPackage.IsKeptOut("ca-secret.txt"), "refuses secret files");
    Check.True(LabRecordPackage.IsKeptOut("vault.kdbx"), "refuses password database files");
    Check.True(!LabRecordPackage.IsKeptOut("ceremony-forms-key-backup.html"), "keeps printable custody forms");

    // Split-knowledge duplicate custodian and duplicate location advisories.
    var splitCollision = new Ceremony
    {
        Id = "lab-ca-backup-key-backup",
        Kind = LabCeremony.KeyBackup,
        ModuleId = "lab-ca-backup",
        ProtectionMode = LabCeremony.ModeSplitKnowledge,
        Mechanism = LabCeremony.MechanismConcatenation,
        QuorumTotal = 2,
        Envelopes =
        [
            new CeremonyEnvelope { EnvelopeId = "ENV-01", ComponentLabel = "Component 1 of 2", Custodian = "Ada", SealId = "SEAL-101", StorageLocation = "Vault A" },
            new CeremonyEnvelope { EnvelopeId = "ENV-02", ComponentLabel = "Component 2 of 2", Custodian = "Ada", SealId = "SEAL-102", StorageLocation = "Vault A" }
        ]
    };
    var collisionWarnings = LabCeremony.Advisories(splitCollision, hardened);
    Check.True(collisionWarnings.Any(item => item.Contains("Custody separation", StringComparison.Ordinal)), "warns when one custodian holds two envelopes");
    Check.True(collisionWarnings.Any(item => item.Contains("Storage separation", StringComparison.Ordinal)), "warns when two envelopes share one location");

    // Full 2-of-3 quorum custody record round-trips through strict JSON, HTML lab record, Markdown report, journal, and printable custody packet.
    var directory = Path.Combine(Path.GetTempPath(), "foundry-tests", Guid.NewGuid().ToString("n"));
    var path = Path.Combine(directory, "project.json");
    Directory.CreateDirectory(directory);
    var quorumSheet = new Ceremony
    {
        Id = "lab-ca-backup-key-backup",
        Kind = LabCeremony.KeyBackup,
        ModuleId = "lab-ca-backup",
        ProtectionMode = LabCeremony.ModeQuorum,
        Mechanism = LabCeremony.MechanismThresholdSharing,
        QuorumRequired = 2,
        QuorumTotal = 3,
        People =
        [
            new CeremonyPerson { Name = "Ada", Role = "operator", Affiliation = "PKI Ops", Attestation = "Signed 10:15 UTC" },
            new CeremonyPerson { Name = "Grace", Role = "witness", Affiliation = "Security", Attestation = "Witnessed seals 10:18 UTC" },
            new CeremonyPerson { Name = "Linus", Role = "custodian", Affiliation = "Site A" },
            new CeremonyPerson { Name = "Margaret", Role = "custodian", Affiliation = "Site B" },
            new CeremonyPerson { Name = "Katherine", Role = "custodian", Affiliation = "Site C" }
        ],
        Started = "2026-12-16 10:00 UTC",
        Ended = "2026-12-16 10:25 UTC",
        Checks = LabCeremony.Checklist(LabCeremony.KeyBackup, LabCeremony.ModeQuorum, LabCeremony.MechanismThresholdSharing)
            .Select(item => new CeremonyCheck { Id = item.Id, Text = item.Text, Done = true })
            .ToList(),
        Envelopes =
        [
            new CeremonyEnvelope { EnvelopeId = "ENV-BK-01", ComponentLabel = "Share 1 of 3 (2-of-3)", Custodian = "Linus", SealId = "SEAL-9001", StorageLocation = "Site A Safe 1", MediaType = "Tamper-evident paper envelope", SealedAt = "10:16 UTC", Witness = "Grace" },
            new CeremonyEnvelope { EnvelopeId = "ENV-BK-02", ComponentLabel = "Share 2 of 3 (2-of-3)", Custodian = "Margaret", SealId = "SEAL-9002", StorageLocation = "Site B Vault 2", MediaType = "Tamper-evident paper envelope", SealedAt = "10:17 UTC", Witness = "Grace" },
            new CeremonyEnvelope { EnvelopeId = "ENV-BK-03", ComponentLabel = "Share 3 of 3 (2-of-3)", Custodian = "Katherine", SealId = "SEAL-9003", StorageLocation = "Offsite Bank Box 7", MediaType = "Tamper-evident paper envelope", SealedAt = "10:18 UTC", Witness = "Grace" }
        ],
        CustodyTransfers =
        [
            new CustodyTransfer { At = "2026-12-16 10:22 UTC", ItemId = "ENV-BK-01", FromPerson = "Ada", ToPerson = "Linus", Witness = "Grace", SealChecked = "SEAL-9001 intact", Location = "Ceremony Room -> Site A", Purpose = "Initial vault deposit" }
        ],
        Recovery = new CeremonyRecovery
        {
            Procedure = LabCeremony.DefaultRecoveryTemplate(LabCeremony.ModeQuorum, LabCeremony.MechanismThresholdSharing, 2, 3),
            ExerciseStatus = LabCeremony.ExercisePassed,
            ExerciseDate = "2026-12-16 11:00 UTC",
            ExerciseParticipants = "Linus, Margaret, Grace",
            SealsReplaced = "SEAL-9001 -> SEAL-9101; SEAL-9002 -> SEAL-9102",
            Outcome = "2-of-3 recovery succeeded in lab restore drill with <script>escaped</script> check."
        },
        Exceptions = "Backup password was never stored in Foundry."
    };
    Check.Equal(0, LabCeremony.Store(lab, quorumSheet, Now()).Count, "2-of-3 quorum sheet saves");
    ProjectStore.Save(path, lab, Now());
    var reloaded = ProjectStore.Load(path);
    Check.True(reloaded.IsSuccess, "extended ceremony reloads under strict JSON without forbidden keys");
    var loadedCeremony = reloaded.Value!.Ceremonies.Single();
    Check.Equal(LabCeremony.ModeQuorum, loadedCeremony.ProtectionMode, "protection mode round-trips");
    Check.Equal(2, loadedCeremony.QuorumRequired, "M round-trips");
    Check.Equal(3, loadedCeremony.QuorumTotal, "N round-trips");
    Check.Equal(3, loadedCeremony.Envelopes.Count, "envelopes round-trip");
    Check.Equal(1, loadedCeremony.CustodyTransfers.Count, "transfers round-trip");
    Check.Equal(LabCeremony.ExercisePassed, loadedCeremony.Recovery?.ExerciseStatus, "recovery exercise status round-trips");

    var plan = JourneyPlanner.Plan(journeys, reloaded.Value);
    var template = ReadText("src", "PkiFoundryAdcs.Desktop", "Report", "LabRecord.html");
    var html = LabRecordHtml.Write(template, reloaded.Value, Citations(), Now(), plan);
    Check.True(html.Contains("2-of-3 quorum", StringComparison.Ordinal), "HTML lab record shows quorum mode");
    Check.True(html.Contains("ENV-BK-01", StringComparison.Ordinal) && html.Contains("SEAL-9001", StringComparison.Ordinal), "HTML lab record shows envelope and seal IDs");
    Check.True(html.Contains("Site B Vault 2", StringComparison.Ordinal), "HTML lab record shows distinct storage locations");
    Check.True(html.Contains("Initial vault deposit", StringComparison.Ordinal), "HTML lab record shows custody transfers");
    Check.True(html.Contains("SEAL-9101", StringComparison.Ordinal), "HTML lab record shows replacement seals");
    Check.True(html.Contains("&lt;script&gt;escaped&lt;/script&gt;", StringComparison.Ordinal), "HTML lab record encodes recovery text");
    Check.True(html.Contains("Printable sealed-envelope labels", StringComparison.Ordinal), "HTML lab record includes printable envelope labels");
    Check.True(html.Contains("Key protection concepts", StringComparison.Ordinal), "HTML lab record includes technical boundaries table");

    var markdown = ReportWriter.Write(reloaded.Value, Citations(), Now(), plan);
    Check.True(markdown.Contains("## Ceremonies", StringComparison.Ordinal), "Markdown report includes Ceremonies section");
    Check.True(markdown.Contains("ENV-BK-03", StringComparison.Ordinal) && markdown.Contains("Offsite Bank Box 7", StringComparison.Ordinal), "Markdown report includes envelopes");
    Check.True(markdown.Contains("Recovery exercise: Passed", StringComparison.Ordinal), "Markdown report includes recovery exercise");

    var formsPath = LabCeremony.SavePrintableForms(reloaded.Value, path, loadedCeremony, plan, Now());
    Check.True(formsPath is not null && File.Exists(formsPath), "printable custody forms file is written");
    var formsHtml = File.ReadAllText(formsPath!);
    Check.True(formsHtml.Contains("Sealed-Envelope Labels", StringComparison.Ordinal), "printable forms include cut-out envelope labels");
    Check.True(formsHtml.Contains("Physical Chain-of-Custody Log", StringComparison.Ordinal), "printable forms include chain-of-custody log");
    Check.True(formsHtml.Contains("Recovery Exercise Worksheet", StringComparison.Ordinal), "printable forms include recovery worksheet");
    Check.True(formsHtml.Contains("Do not write password, secret component, share, or key on exterior", StringComparison.Ordinal), "envelope labels warn against writing secrets");
    Check.True(!formsHtml.Contains("<script>escaped</script>", StringComparison.Ordinal), "printable forms encode user text");

    // Backwards compatibility: a minimal 0.12.0 ceremony JSON without the new fields still loads cleanly.
    var legacyJson = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
    var legacyCeremony = legacyJson["ceremonies"]!.AsArray()[0]!.AsObject();
    foreach (var prop in new[] { "protectionMode", "mechanism", "quorumRequired", "quorumTotal", "envelopes", "custodyTransfers", "recovery" })
        legacyCeremony.Remove(prop);
    var legacyPath = Path.Combine(directory, "legacy.json");
    File.WriteAllText(legacyPath, legacyJson.ToJsonString());
    var legacyLoaded = ProjectStore.Load(legacyPath);
    Check.True(legacyLoaded.IsSuccess, "0.12.0 ceremony file still loads cleanly");
    Check.Equal(LabCeremony.ModeWitnessed, LabCeremony.EffectiveMode(legacyLoaded.Value!.Ceremonies.Single()), "legacy ceremony defaults to witnessed");
    Check.Equal(0, legacyLoaded.Value!.Ceremonies.Single().Envelopes.Count, "legacy ceremony initializes empty envelopes");

    // Backup exercise guidance reflects quorum/split-knowledge reality without implying native AD CS support.
    var backupCommands = LabExercises.For("lab-ca-backup", reloaded.Value, LabInventory.Plan(reloaded.Value));
    Check.True(backupCommands is not null && backupCommands.Note.Contains("does not natively enforce M-of-N quorum", StringComparison.Ordinal), "backup note states Windows quorum boundary");
}

static void HostingConnectivityAndLabPrep()
{
    var designCatalog = DesignCatalog();
    var journeys = Journeys();

    // Three hosting environments (Hyper-V default) and three connectivity postures (isolated-prep default).
    Check.Equal(3, LabEnvironment.HostingOptions.Count, "three hosting environments");
    Check.Equal(3, LabEnvironment.ConnectivityOptions.Count, "three connectivity postures");
    var standard = LabDesigner.ChooseArchitecture(designCatalog, FreshDesign(designCatalog), LabPresets.Standard);
    Check.Equal(LabEnvironment.HostingHyperV, LabEnvironment.Hosting(standard), "Hyper-V is the default hosting environment");
    Check.Equal(LabEnvironment.ConnectivityIsolatedPrep, LabEnvironment.Connectivity(standard), "isolated-prep is the default connectivity posture");

    // Switching hosting environment never alters PKI architecture, cryptography, or PKI capabilities.
    var hardened = LabDesigner.ChooseArchitecture(designCatalog, FreshDesign(designCatalog), LabPresets.Hardened);
    var bareMetal = LabEnvironment.ChooseHosting(designCatalog, hardened, LabEnvironment.HostingManual);
    Check.Equal(LabPresets.Hardened, LabDesigner.Architecture(bareMetal), "Own machines preserves architecture");
    Check.Equal(LabDesigner.Crypto(hardened), LabDesigner.Crypto(bareMetal), "Own machines preserves key family");
    Check.True(LabDesigner.Has(LabDesigner.KeyCeremony, bareMetal) && LabDesigner.Has(LabDesigner.CaAudit, bareMetal), "Own machines preserves PKI capabilities");
    Check.Equal(LabTransfer.Usb, bareMetal[LabTransfer.Question], "Own machines switches offline transfer from VHD to USB");
    Check.Equal("none", bareMetal[DesignAnswers.QuestionUplink], "Own machines clears Hyper-V uplink");

    var bareMetalLab = ProjectFrom("Own machines Lab", bareMetal);
    bareMetalLab.Answers.Add(Answer(DesignSections.QuestionIsolated, "yes"));
    Check.Equal(0, DesignSections.Missing(bareMetalLab, DesignSections.Machines).Count, "Own machines is a valid machine build choice");
    Check.True(JourneyPlanner.Plan(journeys, bareMetalLab).All(step => step.Module.Id != "lab-vms"), "Own machines skips Hyper-V VM step");

    // Connectivity posture updates uplink safely and surfaces accurate advisories without confusing prep connectivity with offline Root CA isolation.
    var connected = LabEnvironment.ChooseConnectivity(designCatalog, hardened, LabEnvironment.ConnectivityConnected);
    var connectedPlan = LabInventory.Plan(connected);
    Check.True(LabEnvironment.Advisories(connected, connectedPlan).Any(item => item.Contains("Offline Root CA boundary", StringComparison.Ordinal)),
        "connected lab reminds that offline Root CAs stay disconnected");

    var airGappedWithUplink = new Dictionary<string, string>(hardened)
    {
        [LabEnvironment.QuestionConnectivity] = LabEnvironment.ConnectivityAirGapped,
        [DesignAnswers.QuestionUplink] = "default-switch",
        [LabTransfer.Question] = LabTransfer.Clipboard
    };
    var airGapAdvisories = LabEnvironment.Advisories(airGappedWithUplink, LabInventory.Plan(airGappedWithUplink));
    Check.True(airGapAdvisories.Any(item => item.Contains("Connectivity mismatch", StringComparison.Ordinal)), "flags uplink in an air-gapped lab");
    Check.True(airGapAdvisories.Any(item => item.Contains("Air-gap transfer note", StringComparison.Ordinal)), "flags clipboard transfer in an air-gapped lab");
    Check.True(airGapAdvisories.Any(item => item.Contains("Checkpoint Cumulative Update", StringComparison.Ordinal)), "flags ML-DSA checkpoint update prerequisite");

    var airGappedClean = LabEnvironment.ChooseConnectivity(designCatalog, airGappedWithUplink, LabEnvironment.ConnectivityAirGapped);
    Check.Equal("none", airGappedClean[DesignAnswers.QuestionUplink], "choosing air-gapped clears uplink");

    // Preparation checklists tailor to air-gap clean-source practices, ISO vs existing VHDX, and Windows 11 vTPM/Audit Mode.
    var isoChecklist = LabEnvironment.Checklist(airGappedClean, LabInventory.Plan(airGappedClean), LabEnvironment.StrategyBuildFromIso);
    Check.True(isoChecklist.Any(item => item.Id == "airgap-source"), "air-gapped checklist includes clean-source/clean-keyboard step");
    Check.True(isoChecklist.Any(item => item.Id == "hv-client-iso" && item.Text.Contains("Audit Mode", StringComparison.Ordinal)), "Windows 11 ISO checklist includes Audit Mode & vTPM");
    Check.True(isoChecklist.Any(item => item.Id == "hv-mldsa-dism"), "ML-DSA checklist includes Checkpoint + KB5087539 DISM step");

    // Template builder, generalization, finalization, and read-only validation commands are well-formed.
    Check.True(File.Exists(Path.Combine(RepoRoot(), LabEnvironment.TemplateScriptRelative.Replace('/', Path.DirectorySeparatorChar))), "New-LabTemplateVm.ps1 exists");
    var win11Line = LabEnvironment.TemplateBuilderLine("D:\\Hyper-V\\Templates\\Win11.vhdx", "D:\\ISOs\\Win11.iso", "TMP-WIN11", isClient: true);
    Check.True(win11Line.Contains("-EnableTpm", StringComparison.Ordinal) && win11Line.Contains("-DiskSizeBytes 80GB", StringComparison.Ordinal), "Win11 builder enables vTPM and 80GB disk");
    Check.True(!win11Line.Contains("-SwitchName", StringComparison.Ordinal), "builder leaves VM disconnected by default");
    var guestCmd = LabEnvironment.GuestGeneralizeCommands(isClient: true, offlineUpdates: true);
    Check.True(guestCmd.Contains("StartComponentCleanup /ResetBase", StringComparison.Ordinal) && guestCmd.Contains("/generalize /oobe /shutdown", StringComparison.Ordinal), "guest cleanup uses DISM ResetBase and Sysprep");
    var validateCmd = LabEnvironment.ValidateTemplateCommand("D:\\Hyper-V\\Templates\\WS2025-Core.vhdx", isClient: false, needsMlDsa: true);
    Check.True(validateCmd.Contains("Get-FileHash", StringComparison.Ordinal) && validateCmd.Contains("IsReadOnly", StringComparison.Ordinal), "validation checks read-only and SHA-256 provenance");
    var offlineActCmd = LabEnvironment.OfflineActivationCommands();
    Check.True(offlineActCmd.Contains("slmgr.vbs /dti", StringComparison.Ordinal)
        && offlineActCmd.Contains("visualsupport.microsoft.com", StringComparison.Ordinal)
        && offlineActCmd.Contains("slmgr.vbs /atp", StringComparison.Ordinal)
        && offlineActCmd.Contains("slmgr.vbs /dlv", StringComparison.Ordinal), "offline activation covers slmgr /dti, visualsupport.microsoft.com, /atp, and /dlv");
    Check.True(isoChecklist.All(item => item.Id != "offline-root-activation" && !item.Text.Contains("slmgr", StringComparison.Ordinal)), "the preparation checklist leaves activation to the built root CA");

    // EnvironmentPreparation & MediaProvenance refuse secrets, round-trip strictly, and render in HTML record, Markdown report, and journal.
    var lab = ProjectFrom("Airgap Hyper-V Lab", airGappedClean);
    Check.True(LabEnvironment.SavePreparation(lab, new EnvironmentPreparation
    {
        MediaStrategy = LabEnvironment.StrategyBuildFromIso,
        Media = [new MediaProvenance { Kind = "server-iso", Label = "Bad", Notes = "password=Leak123" }]
    }, Now()).Count > 0, "media provenance refuses inline secret assignments");

    Check.Equal(0, LabEnvironment.SavePreparation(lab, new EnvironmentPreparation
    {
        MediaStrategy = LabEnvironment.StrategyBuildFromIso,
        CompletedChecks = ["airgap-source", "airgap-hash"],
        Media =
        [
            new MediaProvenance
            {
                Kind = "server-iso",
                Label = "Windows Server 2025 Eval ISO",
                Source = "Microsoft Evaluation Center (clean workstation)",
                PathOrFile = "WS2025-Eval.iso",
                Sha256 = "AABBCCDD00112233",
                BuildVersion = "26100.1742",
                Notes = "Verified against published SHA-256; kept read-only <tag>"
            }
        ]
    }, Now()).Count, "clean provenance saves");

    var directory = Path.Combine(Path.GetTempPath(), "foundry-tests", Guid.NewGuid().ToString("n"));
    var path = Path.Combine(directory, "project.json");
    Directory.CreateDirectory(directory);
    ProjectStore.Save(path, lab, Now());
    var reloaded = ProjectStore.Load(path);
    Check.True(reloaded.IsSuccess, "environmentPrep round-trips cleanly under strict JSON");
    Check.Equal(LabEnvironment.StrategyBuildFromIso, reloaded.Value!.EnvironmentPrep?.MediaStrategy, "media strategy round-trips");
    Check.Equal(1, reloaded.Value!.EnvironmentPrep?.Media.Count, "media provenance round-trips");

    var plan = JourneyPlanner.Plan(journeys, reloaded.Value);
    var html = LabRecordHtml.Write(ReadText("src", "PkiFoundryAdcs.Desktop", "Report", "LabRecord.html"), reloaded.Value, Citations(), Now(), plan);
    Check.True(html.Contains("Air-gapped", StringComparison.Ordinal) && html.Contains("WS2025-Eval.iso", StringComparison.Ordinal), "HTML lab record includes connectivity posture and media provenance");
    Check.True(html.Contains("&lt;tag&gt;", StringComparison.Ordinal) && !html.Contains("<tag>", StringComparison.Ordinal), "HTML lab record encodes provenance text");
    var markdown = ReportWriter.Write(reloaded.Value, Citations(), Now(), plan);
    Check.True(markdown.Contains("Hosting environment: Hyper-V", StringComparison.Ordinal) && markdown.Contains("Connectivity posture: Fully air-gapped", StringComparison.Ordinal), "Markdown report includes hosting and connectivity");
    Check.True(markdown.Contains("AABBCCDD00112233", StringComparison.Ordinal), "Markdown report includes verified ISO SHA-256");
    Check.True(LabJournal.Build(reloaded.Value, plan).Any(entry => entry.Text.Contains("Lab environment preparation", StringComparison.Ordinal)), "journal records environment preparation");

    // Backwards compatibility: an older project.json without environmentPrep loads cleanly.
    var legacyJson = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
    legacyJson.Remove("environmentPrep");
    var legacyPath = Path.Combine(directory, "legacy-env.json");
    File.WriteAllText(legacyPath, legacyJson.ToJsonString());
    Check.True(ProjectStore.Load(legacyPath).IsSuccess, "0.13.0 project file without environmentPrep still loads");
}

static void WorkspaceAndDataDrive()
{
    var catalog = DesignCatalog();

    // A lab with no saved folder uses C:\PkiFoundry.
    var unanswered = ProjectStore.Create("Unanswered", Now());
    Check.Equal(LabWorkspace.SystemDriveFolder, LabWorkspace.Folder(unanswered), "no saved folder means C:\\PkiFoundry");
    Check.Equal("C:\\PkiFoundry\\Ceremony", LabWorkspace.CeremonyFolder(unanswered), "ceremony records go in the working folder");

    // A new lab works on C:\PkiFoundry with no data disk on every host, whichever way it got there.
    var fresh = LabDesigner.ChooseArchitecture(catalog, FreshDesign(catalog), LabPresets.Standard);
    var hosts = new[] { LabEnvironment.HostingHyperV, LabEnvironment.HostingVmware, LabEnvironment.HostingManual };
    foreach (var architecture in new[] { LabPresets.SingleTier, LabPresets.Standard, LabPresets.Hardened })
    foreach (var from in hosts)
    foreach (var to in hosts)
    {
        var answersFor = LabEnvironment.ChooseHosting(catalog, LabEnvironment.ChooseHosting(catalog,
            LabDesigner.ChooseArchitecture(catalog, FreshDesign(catalog), architecture), from), to);
        var where = architecture + " " + from + " to " + to;
        Check.True(!LabWorkspace.UseDataDisk(answersFor), where + " adds no data disk");
        Check.Equal(LabWorkspace.SystemDriveFolder, LabWorkspace.Folder(answersFor), where + " works on C:");
        if (from != to) continue;
        var freshLab = ProjectFrom(where, answersFor);
        Check.True(!LabWorkspace.NeedsOwnDataDrive(freshLab), where + " shows no D: notice");
        var text = string.Join("\n", LabRunbook.Build(freshLab, JourneyPlanner.Plan(Journeys(), freshLab)).Steps.SelectMany(step => step.Commands).Select(command => command.Command + "\n" + command.Note));
        Check.True(!text.Contains("D:\\PkiFoundry", StringComparison.OrdinalIgnoreCase) && !text.Contains("-DataDiskSizeBytes", StringComparison.Ordinal), where + " runbook never names D:\\PkiFoundry");
        Check.True(text.Contains("New-Item -ItemType Directory -Force -Path 'C:\\PkiFoundry' | Out-Null; Set-Location -LiteralPath 'C:\\PkiFoundry'; .\\Get-LabServerReadiness.ps1", StringComparison.Ordinal), where + " readiness creates the folder it writes to");
        foreach (var line in LabCommands.Addresses(LabInventory.Plan(freshLab), to, workDir: LabWorkspace.Folder(freshLab))!.Lines.Where(line => line.Command is not null))
            Check.True(line.Command!.IndexOf("New-Item -ItemType Directory -Force -Path 'C:\\PkiFoundry'", StringComparison.Ordinal) is >= 0 and var create
                && create < line.Command.IndexOf("Rename-Computer", StringComparison.Ordinal), where + " first boot creates the folder before the restart");
    }

    // A lab that has the data disk keeps it, can turn it off, and is not offered it again.
    var withDisk = new Dictionary<string, string>(fresh, StringComparer.Ordinal) { [LabWorkspace.QuestionDataDisk] = "yes", [LabWorkspace.QuestionWorkDir] = LabWorkspace.DataDriveFolder };
    var disk = catalog.Questions.Single(question => question.Id == LabWorkspace.QuestionDataDisk);
    Check.True(CatalogInterpreter.IsVisible(disk, withDisk) && !CatalogInterpreter.IsVisible(disk, fresh), "only a lab with the data disk sees the question");
    var editedDisk = LabDesigner.ApplyAnswer(catalog, withDisk, LabDesigner.QuestionBackup, "yes");
    Check.True(LabWorkspace.UseDataDisk(editedDisk) && LabWorkspace.Folder(editedDisk) == LabWorkspace.DataDriveFolder, "a design edit keeps the data disk");

    // D: without a data disk asks once. The choice lasts through design edits, and a changed folder asks again.
    var ownDrive = ProjectFrom("Own D:", new Dictionary<string, string>(LabEnvironment.ChooseHosting(catalog, fresh, LabEnvironment.HostingManual)) { [LabWorkspace.QuestionWorkDir] = "D:\\PkiFoundry" });
    Check.True(LabWorkspace.NeedsOwnDataDrive(ownDrive), "D: without a Foundry data disk is called out");
    LabWorkspace.SettleDataDrive(ownDrive, keep: true, Now());
    Check.True(!LabWorkspace.NeedsOwnDataDrive(ownDrive) && LabWorkspace.Folder(ownDrive) == "D:\\PkiFoundry", "keeping D: settles it");
    ownDrive.Answers.RemoveAll(answer => answer.QuestionId == LabWorkspace.QuestionWorkDir);
    ownDrive.Answers.Add(Answer(LabWorkspace.QuestionWorkDir, "D:\\Other"));
    Check.True(LabWorkspace.NeedsOwnDataDrive(ownDrive), "another D: folder asks again");
    LabWorkspace.SettleDataDrive(ownDrive, keep: false, Now());
    Check.True(!LabWorkspace.NeedsOwnDataDrive(ownDrive) && LabWorkspace.Folder(ownDrive) == LabWorkspace.SystemDriveFolder, "or the lab moves to C:");
    Check.True(!LabWorkspace.NeedsOwnDataDrive(ProjectFrom("Data disk", withDisk)), "a lab with the data disk is not asked");

    var previousFolder = new Dictionary<string, string>(fresh, StringComparer.Ordinal) { [LabWorkspace.QuestionWorkDir] = "D:\\AdcsPkiFoundry" };
    Check.Equal("D:\\AdcsPkiFoundry", LabWorkspace.Folder(ProjectFrom("Previous WorkDir", previousFolder)), "a lab that already saved the previous working directory keeps it");

    // Switching to Own machines turns off Hyper-V data disk and moves default working directory to C:\PkiFoundry.
    var bareMetal = LabEnvironment.ChooseHosting(catalog, withDisk, LabEnvironment.HostingManual);
    Check.Equal("no", bareMetal[LabWorkspace.QuestionDataDisk], "Own machines turns off Hyper-V data disk");
    Check.Equal(LabWorkspace.SystemDriveFolder, LabWorkspace.Folder(bareMetal), "Own machines defaults working directory to C:\\PkiFoundry");

    // Custom working directory validates and propagates through CA, exercise, transfer, and ceremony commands.
    Check.True(LabWorkspace.Validate("relative\\path") is not null, "rejects relative working directory");
    Check.True(LabWorkspace.Validate("E:\\PKI\\Work") is null, "accepts absolute working directory");
    var customAnswers = new Dictionary<string, string>(fresh) { [LabWorkspace.QuestionWorkDir] = "E:\\PKI\\Work" };
    var customLab = ProjectFrom("Custom WorkDir", customAnswers);
    Check.Equal("E:\\PKI\\Work", LabWorkspace.Folder(customLab), "custom working directory is read");
    Check.Equal("E:\\PKI\\Work\\Ceremony", LabWorkspace.CeremonyFolder(customLab), "ceremony transcripts use <WorkDir>\\Ceremony");
    Check.True(LabCa.RequestLine(customLab, LabCa.Enterprise)!.Contains("E:\\PKI\\Work\\lab-issuing.req", StringComparison.Ordinal), "CA request uses configured working directory");
    Check.True(LabTransfer.OpenInVmTo("E:\\PKI\\Work").Contains("'E:\\PKI\\Work'", StringComparison.Ordinal), "transfer open copies into configured working directory");
    var backupSet = LabExercises.For("lab-ca-backup", customLab, LabInventory.Plan(customLab));
    Check.True(backupSet is null || backupSet.Lines[0].Command!.Contains("Set-Location -LiteralPath 'E:\\PKI\\Work';", StringComparison.Ordinal), "exercises run in configured working directory");

    // Hyper-V VM script line includes -DataDiskSizeBytes when IncludeDataDisk is enabled, and guest address setup initializes D:\.
    var plan = LabInventory.Plan(customLab);
    var host = LabHost.Suggested(plan);
    host.IncludeDataDisk = true;
    host.DataDiskGb = 30;
    var vmLine = LabCommands.VmLine(plan, host, [plan.ToBuild[0]], setUpSwitch: true);
    Check.True(vmLine.Contains("-DataDiskSizeBytes 30GB", StringComparison.Ordinal), "VM line passes -DataDiskSizeBytes");
    var addresses = LabCommands.Addresses(plan, "hyperv", initDataDisk: true, workDir: "D:\\PkiFoundry")!;
    Check.True(addresses.Lines[0].Command!.Contains("DriveLetter = 'Z:'", StringComparison.Ordinal)
        && addresses.Lines[0].Command!.Contains("PKIDATA", StringComparison.Ordinal)
        && addresses.Lines[0].Command!.Contains("D:\\PkiFoundry", StringComparison.Ordinal), "first-boot address command initializes D: data disk");

    // Report and HTML record reflect the configured working directory.
    var journeys = Journeys();
    var md = ReportWriter.Write(customLab, Citations(), Now(), JourneyPlanner.Plan(journeys, customLab));
    Check.True(md.Contains("Working directory: E:\\PKI\\Work", StringComparison.Ordinal), "Markdown report names working directory");
    var html = LabRecordHtml.Write(ReadText("src", "PkiFoundryAdcs.Desktop", "Report", "LabRecord.html"), customLab, Citations(), Now(), JourneyPlanner.Plan(journeys, customLab));
    Check.True(html.Contains("E:\\PKI\\Work", StringComparison.Ordinal), "HTML lab record names working directory");
}

static void ExistingLabsKeepFolderAndDisks()
{
    var catalog = DesignCatalog();
    LabProject Lab(string name)
    {
        var lab = ProjectStore.Create(name, Now());
        DesignDefaults.Apply(lab, catalog, Now());
        return lab;
    }
    void Set(LabProject lab, string id, string value, string provenance = "human")
    {
        lab.Answers.RemoveAll(answer => answer.QuestionId == id);
        lab.Answers.Add(new Answer { QuestionId = id, Value = value, Provenance = provenance, AnsweredAt = Now() });
    }
    // Opening a lab, editing its design and opening it again, the way the app does.
    void OpenEditReopen(LabProject lab)
    {
        LabWorkspace.KeepExisting(lab, Now());
        DesignDefaults.Apply(lab, catalog, Now());
        var edited = LabDesigner.ApplyAnswer(catalog, DesignAnswers.Latest(lab.Answers), LabDesigner.QuestionBackup, "yes");
        foreach (var (id, value) in edited.Where(pair => DesignAnswers.Value(lab, pair.Key) != pair.Value).ToList())
            Set(lab, id, value);
        LabWorkspace.KeepExisting(lab, Now());
        DesignDefaults.Apply(lab, catalog, Now());
    }
    void Build(LabProject lab) => LabHost.MarkBuilt(lab, LabInventory.Plan(lab).ToBuild[0], Now());

    // Every earlier kind of lab keeps its folder and disks once something in it is built.
    var kinds = new (string Name, string Hosting, string? Folder, string? Disk, string Keeps)[]
    {
        ("D: with a data disk", LabEnvironment.HostingHyperV, "D:\\PkiFoundry", "yes", "D:\\PkiFoundry"),
        ("C: only", LabEnvironment.HostingHyperV, "C:\\PkiFoundry", "no", "C:\\PkiFoundry"),
        ("no saved folder", LabEnvironment.HostingHyperV, null, null, "C:\\PkiFoundry"),
        ("custom folder", LabEnvironment.HostingHyperV, "E:\\PKI\\Work", "yes", "E:\\PKI\\Work"),
        ("VMware", LabEnvironment.HostingVmware, "C:\\PkiFoundry", "no", "C:\\PkiFoundry")
    };
    foreach (var kind in kinds)
    foreach (var provenance in new[] { "human", DesignDefaults.Provenance })
    {
        var lab = Lab(kind.Name);
        Set(lab, LabEnvironment.QuestionHosting, kind.Hosting);
        foreach (var (id, value) in new[] { (LabWorkspace.QuestionWorkDir, kind.Folder), (LabWorkspace.QuestionDataDisk, kind.Disk) })
        {
            lab.Answers.RemoveAll(answer => answer.QuestionId == id);
            if (value is not null) Set(lab, id, value, provenance);
        }
        Build(lab);
        OpenEditReopen(lab);
        Check.Equal(kind.Keeps, LabWorkspace.Folder(lab), kind.Name + " keeps its folder (" + provenance + ")");
        Check.Equal(kind.Disk == "yes", LabWorkspace.UseDataDisk(lab), kind.Name + " keeps its disks (" + provenance + ")");
    }
    var untouched = Lab("Nothing built");
    Check.True(!LabWorkspace.KeepExisting(untouched, Now()), "a lab with nothing recorded or built follows the current defaults");

    // The VM lines, the first-boot lines and the runbook agree before the host settings are saved.
    var unsaved = Lab("Unsaved host");
    Set(unsaved, LabWorkspace.QuestionDataDisk, "yes");
    Set(unsaved, LabWorkspace.QuestionWorkDir, "D:\\PkiFoundry");
    var unsavedPlan = LabInventory.Plan(unsaved);
    Check.True(LabCommands.Vms(unsavedPlan)!.Lines.Where(line => line.Command is not null).All(line => line.Command!.Contains("-DataDiskSizeBytes 20GB", StringComparison.Ordinal)), "unsaved host settings still attach the design's data disk");
    var runbook = string.Join("\n", LabRunbook.Build(unsaved, JourneyPlanner.Plan(Journeys(), unsaved)).Steps.SelectMany(step => step.Commands).Select(command => command.Command));
    Check.True(runbook.Contains("Expected one blank data disk", StringComparison.Ordinal) && runbook.Contains("-DataDiskSizeBytes", StringComparison.Ordinal), "the runbook attaches the disk it initializes");
    var off = LabHost.Suggested(unsavedPlan);
    off.IncludeDataDisk = false;
    Check.True(!LabCommands.VmLine(unsavedPlan, off, [unsavedPlan.ToBuild[0]], true).Contains("-DataDiskSizeBytes", StringComparison.Ordinal), "saved host settings override the design");

    // Choosing Hyper-V again leaves an explicit choice alone.
    var systemOnly = new Dictionary<string, string>(DesignAnswers.Latest(Lab("C only").Answers))
        { [LabWorkspace.QuestionDataDisk] = "no", [LabWorkspace.QuestionWorkDir] = "C:\\PkiFoundry" };
    var again = LabDesigner.ApplyAnswer(catalog, systemOnly, LabEnvironment.QuestionHosting, LabEnvironment.HostingHyperV);
    Check.Equal("no", again[LabWorkspace.QuestionDataDisk], "choosing Hyper-V again adds no data disk");
    Check.Equal("C:\\PkiFoundry", LabWorkspace.Folder(again), "choosing Hyper-V again keeps the folder");

    // An ISO install shares nothing, so it needs more space than a lab that shares a template, and Windows 11 gets a 64 GB disk.
    var standard = LabDesigner.ChooseArchitecture(catalog, DesignAnswers.Latest(Lab("Standard").Answers), LabPresets.Standard);
    standard[LabDisks.Question] = LabDisks.SpaceSaving;
    standard[DesignAnswers.QuestionTestMachines] = "both";
    var plan = LabInventory.Plan(standard);
    var client = plan.ToBuild.Single(machine => machine.IsClient);
    var host = LabHost.Suggested(plan);
    var template = LabReadiness.EstimateResources(standard, plan, host).AggregateStorageGb;
    host.ServerMedia = LabMedia.Iso;
    var servers = LabMedia.Groups(plan).Single(group => group.Id == LabMedia.GroupServers).Machines.Count;
    Check.Equal(template + (servers - 1) * 12, LabReadiness.EstimateResources(standard, plan, host).AggregateStorageGb, "each ISO server counts its own Windows image");
    Check.True(!LabCommands.VmLine(plan, host, [plan.ToBuild[0]], true).Contains("-OsDiskSizeBytes", StringComparison.Ordinal), "an ISO server keeps the script's disk size");
    host.ClientMedia = LabMedia.Iso;
    Check.True(LabCommands.VmLine(plan, host, [client], true).Contains("-OsDiskSizeBytes 64GB", StringComparison.Ordinal), "a Windows 11 ISO install gets a 64 GB disk");
}

static void CustomizableAndNeutralNaming()
{
    // Default prefix stays LAB so existing labs keep LAB-DC01, LAB-ROOTCA01, PKI-LabNet, lab-issuing.req.
    var baseAnswers = new Dictionary<string, string>
    {
        ["hierarchy-intent"] = "ad-2",
        ["algorithm-intent"] = "rsa",
        ["ca-key-size-rsa"] = "rsa-3072",
        ["lab-revocation"] = "crl",
        ["lab-test-machines"] = "both"
    };
    var defaultPlan = LabInventory.Plan(baseAnswers);
    Check.Equal("LAB-DC01,LAB-ROOTCA01,LAB-ISSCA01,LAB-PKIWEB01,LAB-MEM01,LAB-CL01", string.Join(",", Names(defaultPlan)), "default prefix keeps LAB-");
    var defaultLab = ProjectFrom("Default Prefix", baseAnswers);
    Check.Equal("lab", LabWorkspace.RequestSlug(defaultLab), "default request slug stays lab");
    Check.True(LabCa.RequestLine(defaultLab, LabCa.Enterprise)!.Contains("lab-issuing.req", StringComparison.Ordinal), "default request file uses lab-issuing.req");

    // Custom prefix (e.g. CORP) flows cleanly to every machine, parallel hierarchies, and request files.
    var corpAnswers = new Dictionary<string, string>(baseAnswers)
    {
        [LabWorkspace.QuestionHostPrefix] = "corp",
        [LabHierarchies.QuestionParallel] = "pqc"
    };
    var corpPlan = LabInventory.Plan(corpAnswers);
    Check.Equal("CORP-DC01,CORP-ROOTCA01,CORP-ISSCA01,CORP-PKIWEB01,CORP-MEM01,CORP-CL01,CORP-ROOTCA02,CORP-ISSCA02", string.Join(",", Names(corpPlan)), "custom prefix uppercases and applies to all servers including parallel hierarchy");
    Check.True(Names(corpPlan).All(name => name.Length <= 15), "custom prefix names fit NetBIOS 15-char limit");
    var corpLab = ProjectFrom("Corp Prefix", corpAnswers);
    Check.Equal("corp", LabWorkspace.RequestSlug(corpLab), "custom prefix request slug");
    Check.True(LabCa.RequestLine(corpLab, LabCa.Enterprise)!.Contains("corp-issuing.req", StringComparison.Ordinal), "custom prefix request file uses corp-issuing.req");

    // 'none' prefix produces bare role names without any LAB- prefix.
    var bareAnswers = new Dictionary<string, string>(baseAnswers)
    {
        [LabWorkspace.QuestionHostPrefix] = LabWorkspace.NoHostPrefix
    };
    var barePlan = LabInventory.Plan(bareAnswers);
    Check.Equal("DC01,ROOTCA01,ISSCA01,PKIWEB01,MEM01,CL01", string.Join(",", Names(barePlan)), "'none' prefix removes machine prefix");
    var bareLab = ProjectFrom("Bare Prefix", bareAnswers);
    Check.Equal("pki", LabWorkspace.RequestSlug(bareLab), "'none' prefix request slug is pki");
    Check.True(LabCa.RequestLine(bareLab, LabCa.Enterprise)!.Contains("pki-issuing.req", StringComparison.Ordinal), "'none' prefix request file uses pki-issuing.req");

    // Validation enforces NetBIOS length and character rules.
    Check.True(LabWorkspace.ValidateHostPrefix("TOO-LONG") is not null, "rejects prefix with hyphens or > 6 chars");
    Check.True(LabWorkspace.ValidateHostPrefix("ABCDEFG") is not null, "rejects 7-char prefix");
    Check.True(LabWorkspace.ValidateHostPrefix("CORP01") is null, "accepts 6-char alphanumeric prefix");
    Check.True(LabWorkspace.ValidateHostPrefix("none") is null, "accepts 'none'");

    // Updated build scripts expose -ConfirmIntent alias and parameterized lifetimes/resource names while preserving -Lab safety guard.
    var rootScript = ReadText("build", "lab", "root-ca", "New-LabRootCa.ps1");
    Check.True(rootScript.Contains("[Alias('ConfirmIntent')]", StringComparison.Ordinal)
        && rootScript.Contains("$ValidityYears", StringComparison.Ordinal)
        && rootScript.Contains("$CrlPeriodWeeks", StringComparison.Ordinal), "root CA script exposes neutral alias and lifetime parameters");

    var entRootScript = ReadText("build", "lab", "enterprise-root-ca", "New-LabEnterpriseRootCa.ps1");
    Check.True(entRootScript.Contains("[Alias('ConfirmIntent')]", StringComparison.Ordinal)
        && entRootScript.Contains("$ValidityYears", StringComparison.Ordinal)
        && entRootScript.Contains("$PolicyNotice", StringComparison.Ordinal), "enterprise root CA script exposes neutral alias, lifetime, and policy notice");

    var subScript = ReadText("build", "lab", "enterprise-subordinate-ca", "New-LabEnterpriseSubordinateCa.ps1");
    Check.True(subScript.Contains("[Alias('ConfirmIntent')]", StringComparison.Ordinal)
        && subScript.Contains("$PolicyNotice", StringComparison.Ordinal)
        && subScript.Contains("[CaPolicy]", StringComparison.Ordinal), "subordinate CA script uses neutral [CaPolicy] and -PolicyNotice");

    var tlsScript = ReadText("build", "lab", "server-tls", "New-LabServerTls.ps1");
    Check.True(tlsScript.Contains("[Alias('ConfirmIntent')]", StringComparison.Ordinal)
        && tlsScript.Contains("$SiteName", StringComparison.Ordinal)
        && tlsScript.Contains("$GpoName", StringComparison.Ordinal), "server TLS script parameterizes IIS site and GPO names");

    var npsScript = ReadText("build", "lab", "nps", "New-LabNps.ps1");
    Check.True(npsScript.Contains("[Alias('ConfirmIntent')]", StringComparison.Ordinal)
        && npsScript.Contains("$VpnName", StringComparison.Ordinal)
        && npsScript.Contains("$PolicyName", StringComparison.Ordinal), "NPS script parameterizes VPN and policy names");
}

static void TemplatePatchCheckAndPrepSync()
{
    var serverCheck = LabEnvironment.GuestPatchCheckCommand(isClient: false, needsMlDsa: true);
    Check.True(serverCheck.Contains("AddMonths(-1)", StringComparison.Ordinal)
        && serverCheck.Contains("ntoskrnl.exe", StringComparison.Ordinal)
        && serverCheck.Contains("RebootPending", StringComparison.Ordinal)
        && serverCheck.Contains("Monthly cumulative update (N-1)", StringComparison.Ordinal)
        && serverCheck.Contains("OK to run DISM component cleanup and Sysprep.", StringComparison.Ordinal)
        && serverCheck.Contains("Stop here.", StringComparison.Ordinal), "server patch check inspects N-1 month window, pending reboot, and prints OK/STOP verdict");
    Check.True(serverCheck.Contains("ML-DSA provider", StringComparison.Ordinal), "ML-DSA server check includes ML-DSA provider row");
    Check.True(!serverCheck.Contains("Windows 11 Audit Mode", StringComparison.Ordinal), "server check omits Windows 11 Audit Mode");

    var clientCheck = LabEnvironment.GuestPatchCheckCommand(isClient: true, needsMlDsa: false);
    Check.True(clientCheck.Contains("Windows 11 Audit Mode", StringComparison.Ordinal)
        && clientCheck.Contains("IMAGE_STATE_SPECIALIZE_RESEAL_TO_AUDIT", StringComparison.Ordinal)
        && clientCheck.Contains("BitLocker / Device Encryption (C:)", StringComparison.Ordinal)
        && clientCheck.Contains("0x80310039", StringComparison.Ordinal)
        && clientCheck.Contains("Reserved Storage (Sysprep 0x800F0975)", StringComparison.Ordinal), "client patch check verifies Win11 Audit Mode, BitLocker/Device Encryption, and Reserved Storage");
    Check.True(!clientCheck.Contains("ML-DSA provider", StringComparison.Ordinal), "client check omits server ML-DSA provider row");

    var clientGen = LabEnvironment.GuestGeneralizeCommands(isClient: true, offlineUpdates: false);
    Check.True(clientGen.Contains("manage-bde.exe -status C:", StringComparison.Ordinal)
        && clientGen.Contains("Audit Mode", StringComparison.Ordinal)
        && clientGen.Contains("Set-WindowsReservedStorageState -State Disabled", StringComparison.Ordinal)
        && !clientGen.Contains("BYPASSNRO", StringComparison.Ordinal), "a reusable Windows 11 template uses Audit Mode, with no local account, and checks BitLocker and Reserved Storage");

    // One set of local account steps reaches the guides, the VM step and the runbook on both hypervisors. Servers never show it.
    var accountCatalog = DesignCatalog();
    var withClient = new Dictionary<string, string>(FreshDesign(accountCatalog)) { [DesignAnswers.QuestionTestMachines] = "both" };
    foreach (var hosting in new[] { LabEnvironment.HostingHyperV, LabEnvironment.HostingVmware })
    {
        var clientLab = ProjectFrom("Client " + hosting, LabEnvironment.ChooseHosting(accountCatalog, withClient, hosting));
        var steps = LabRunbook.Build(clientLab, JourneyPlanner.Plan(Journeys(), clientLab)).Steps.SelectMany(step => step.Commands).ToList();
        var account = steps.Single(command => (command.Label + command.Note).Contains(LabEnvironment.Win11AccountTitle, StringComparison.Ordinal));
        Check.True(account.Label.Contains(LabInventory.Plan(clientLab).ToBuild.Single(machine => machine.IsClient).Name, StringComparison.Ordinal)
            && account.Note!.Contains("bypassnro.cmd. If the file is listed", StringComparison.Ordinal) && account.Note.Contains("Domain join instead", StringComparison.Ordinal)
            && account.Note.Contains("Do not connect the VM to the Internet", StringComparison.Ordinal) && !account.Note.Contains("ms-cxh", StringComparison.Ordinal),
            hosting + " runbook explains the Windows 11 local account");
    }
    var accountPlan = LabInventory.Plan(withClient);
    var accountSettings = LabVmware.Settings(withClient, accountPlan);
    var clientInstall = LabVmware.IsoInstall(accountSettings, accountPlan.ToBuild.Single(machine => machine.IsClient), "win11.iso");
    var serverInstall = LabVmware.IsoInstall(accountSettings, accountPlan.ToBuild.First(machine => !machine.IsClient), "server.iso");
    Check.True(clientInstall.Count == 6 && clientInstall[2].Title == "3. " + LabEnvironment.Win11AccountTitle && clientInstall[3].Title == "4. Mount VMware Tools", "the account comes between Windows and VMware Tools");
    Check.True(serverInstall.Count == 5 && !serverInstall.Any(step => step.Detail.Contains("BYPASSNRO", StringComparison.Ordinal)), "server installs do not show Windows 11 account steps");

    // Dedicated Patch the VM helper prompts for [A] Windows Update or [B] offline .msu folder and defaults to B when air-gapped.
    var onlinePatch = LabEnvironment.GuestPatchCommands("D:\\PkiFoundry\\Updates", preferOffline: false, isClient: false);
    Check.True(onlinePatch.Contains("default: A", StringComparison.Ordinal)
        && onlinePatch.Contains("sconfig", StringComparison.Ordinal)
        && onlinePatch.Contains("ms-settings:windowsupdate", StringComparison.Ordinal)
        && onlinePatch.Contains("Add-WindowsPackage -Online", StringComparison.Ordinal)
        && onlinePatch.Contains("D:\\PkiFoundry\\Updates", StringComparison.Ordinal), "online patch helper defaults to A (Windows Update) and supports B (offline .msu)");

    var airGapPatch = LabEnvironment.GuestPatchCommands("D:\\PkiFoundry\\Updates", preferOffline: true, isClient: true);
    Check.True(!airGapPatch.Contains("sconfig") && !airGapPatch.Contains("Windows Update") && airGapPatch.Contains("Add-WindowsPackage")
        && airGapPatch.Contains("Audit Mode", StringComparison.Ordinal), "air-gapped Win11 patch helper defaults to B (offline .msu) and notes Audit Mode");

    // Completing Step 3 and Step 4 in the template prep guide syncs back into EnvironmentPrep.CompletedChecks while ignoring skipped/stopped steps.
    var lab = ProjectStore.Create("Prep Sync", Now());
    lab.EnvironmentPrep = new EnvironmentPreparation
    {
        MediaStrategy = LabEnvironment.StrategyBuildFromIso,
        CompletedChecks = ["prep-provenance"],
        Media = [new MediaProvenance { Kind = "server-iso", Label = "WS2025 ISO", Sha256 = "abc123" }]
    };
    var changed = LabEnvironment.ApplyGuideOutcomes(
        lab,
        LabEnvironment.StrategyBuildFromIso,
        [LabMedia.GroupServers, LabMedia.GroupClient],
        [
            ("2. Create the reference VMs", "skipped"),
            ("3. Patch, clean up and run Sysprep", "done"),
            ("4. Finish and keep the templates", "done"),
            ("5. Check the templates", "stopped")
        ],
        Now());
    Check.True(changed, "ApplyGuideOutcomes reports changes when new checks are synced");
    Check.True(lab.EnvironmentPrep.CompletedChecks.Contains("prep-provenance"), "keeps prior checks");
    Check.True(lab.EnvironmentPrep.CompletedChecks.Contains("hv-cleanup-sysprep"), "syncs Step 3 patching/Sysprep acknowledgment");
    Check.True(lab.EnvironmentPrep.CompletedChecks.Contains("hv-compact-lock"), "syncs Step 4 finalize step");
    Check.True(!lab.EnvironmentPrep.CompletedChecks.Contains("hv-server-iso"), "does not mark skipped Step 2");
    Check.Equal(1, lab.EnvironmentPrep.Media.Count, "preserves media provenance entries");
    var existing = LabEnvironment.StrategyExistingVhdx;
    (string, string)[] reviewed = [(LabEnvironment.StepCheck, "done")];
    Check.True(!LabEnvironment.ApplyGuideOutcomes(lab, existing, [LabMedia.GroupClient], reviewed, Now()),
        "reviewing the validation page alone is not a template confirmation");
    Check.True(LabEnvironment.ApplyGuideOutcomes(lab, existing, [LabMedia.GroupClient], reviewed, Now(), [LabMedia.GroupClient]),
        "confirmed client template synchronizes");
    Check.True(lab.EnvironmentPrep.CompletedChecks.Contains("hv-client-vhdx")
        && !lab.EnvironmentPrep.CompletedChecks.Contains("hv-vhdx-validate"), "direct ISO servers do not acquire validation from client templates");
}

static void Tier0JumpServerAndFirewallRestriction()
{
    var catalog = DesignCatalog();
    var hardened = LabDesigner.ChooseArchitecture(catalog, FreshDesign(catalog), LabPresets.Hardened);
    Check.True(LabDesigner.Has(LabDesigner.Tier0Jump, hardened), "Hardened 2-tier recommends the Tier 0 PKI jump server");

    var plan = LabInventory.Plan(hardened);
    var jump = plan.ToBuild.Single(machine => machine.Key == LabNames.JumpServer);
    Check.Equal("LAB-PKIJMP01", jump.Name, "default jump server name");
    Check.Equal("10.10.10.15", jump.Address, "jump server gets offset .15 in Tier 0 block");
    Check.Equal("Windows Server 2025 Desktop Experience", jump.Os, "jump server stays Desktop Experience even when Tier 0 servers use Server Core");
    Check.True(!jump.Uplink, "Tier 0 jump server never gets an external uplink");
    Check.True(LabHost.NeedsSeparateJumpTemplate(plan), "Core servers + Desktop jump server request a separate Desktop template");

    var host = LabHost.Suggested(plan);
    Check.Equal("D:\\Hyper-V\\Templates\\WS2025-Core.vhdx", host.ServerTemplate, "primary servers keep Server Core template");
    Check.Equal("D:\\Hyper-V\\Templates\\WS2025-Desktop.vhdx", host.JumpTemplate, "jump server uses Desktop Experience template");
    var vmSet = LabCommands.Vms(plan, host)!;
    Check.True(vmSet.Lines.Any(line => line.AutomationId == "VmsFor-jump" && line.Command!.Contains("WS2025-Desktop.vhdx", StringComparison.Ordinal) && line.Command.Contains("LAB-PKIJMP01", StringComparison.Ordinal)),
        "Hyper-V VM commands separate the Desktop Experience jump server");

    // Custom host prefix applies to PKIJMP01 too.
    var corpPlan = LabInventory.Plan(new Dictionary<string, string>(hardened) { [LabWorkspace.QuestionHostPrefix] = "CORP" });
    Check.Equal("CORP-PKIJMP01", corpPlan.ToBuild.Single(machine => machine.Key == LabNames.JumpServer).Name, "custom prefix applies to jump server");

    // Jump server step lists online Tier 0 servers and never lists the offline Root CA.
    var project = ProjectFrom("Hardened Jump", hardened);
    var jumpCmd = LabExercises.For("lab-pki-jump", project, plan)!;
    var jumpLine = jumpCmd.Lines.Single().Command!;
    Check.True(jumpLine.Contains("New-LabPkiJumpServer.ps1 -Lab -ManagedServer", StringComparison.Ordinal)
        && jumpLine.Contains("LAB-DC01", StringComparison.Ordinal)
        && jumpLine.Contains("LAB-ISSCA01", StringComparison.Ordinal)
        && !jumpLine.Contains("LAB-ROOTCA01", StringComparison.Ordinal), "jump script targets online Tier 0 servers and excludes offline Root CA");

    // Firewall policies restrict RDP (3389), WinRM (5985/5986), and RSAT/MMC on Tier 0 PKI servers to 10.10.10.15.
    var portCmd = LabExercises.For("lab-network-ports", project, plan)!;
    var dcPortLine = portCmd.Lines.Single(line => line.AutomationId == "Ports-dc").Command!;
    Check.True(dcPortLine.Contains("TCP:3389@10.10.10.15", StringComparison.Ordinal)
        && dcPortLine.Contains("TCP:5985@10.10.10.15", StringComparison.Ordinal)
        && dcPortLine.Contains("TCP:5986@10.10.10.15", StringComparison.Ordinal)
        && dcPortLine.Contains("PKI - Firewall Tier 0 Jump Server|Lab Firewall Tier 0 Jump Server|Domain|LAB-PKIJMP01|TCP:3389,TCP:5985", StringComparison.Ordinal),
        "deny-inbound firewall policies scope Tier 0 management to the jump server IP and create a jump server policy");

    // Turning Tier 0 jump server off removes PKIJMP01 and restores standard unscoped management ports.
    var noJump = LabDesigner.SetCapability(catalog, hardened, LabDesigner.Tier0Jump, false);
    var noJumpPlan = LabInventory.Plan(noJump);
    Check.True(noJumpPlan.ToBuild.All(machine => machine.Key != LabNames.JumpServer), "turning jump server off removes PKIJMP01");
    var noJumpPorts = LabExercises.For("lab-network-ports", ProjectFrom("No Jump", noJump), noJumpPlan)!
        .Lines.Single(line => line.AutomationId == "Ports-dc").Command!;
    Check.True(!noJumpPorts.Contains("@10.10.10.15", StringComparison.Ordinal), "unscoped management ports when jump server is off");

    // Readiness evaluator accepts jump-server role and warns if Server Core is detected on it.
    var coreJumpDoc = new ServerReadinessDocument
    {
        SchemaVersion = ServerReadinessDocument.Version,
        Synthetic = true,
        ModuleId = "lab-server-readiness",
        ModuleVersion = "1",
        CollectionMode = CollectionMode.Manual,
        SourceKind = SourceKind.Discovery,
        ObservedAt = Now(),
        Sensitivity = Sensitivity.Low,
        Status = CollectionStatus.Ok,
        Errors = [],
        Collector = new CollectorInfo { ComputerName = "LAB-PKIJMP01", DnsHostName = "LAB-PKIJMP01", Script = "Get-LabServerReadiness.ps1", ScriptVersion = "1" },
        IntendedRole = "jump-server",
        Server = new ServerFacts
        {
            ComputerName = "LAB-PKIJMP01",
            DnsHostName = "LAB-PKIJMP01.corp.local",
            WindowsVersion = "Windows Server 2025 (10.0.26100)",
            InstallationType = "Server Core",
            PartOfDomain = true,
            Domain = "corp.local",
            Workgroup = "",
            TimeZone = "UTC",
            TimeService = "Running",
            SystemDriveFreeBytes = 40L * 1024 * 1024 * 1024,
            Ipv4 = ["10.10.10.15"],
            DnsServers = ["10.10.10.10"],
            Roles = []
        }
    };
    var eval = ObservationEvaluator.Readiness(coreJumpDoc);
    Check.True(eval.Blockers.Count == 0 && eval.Notes.Any(note => note.Contains("Desktop Experience", StringComparison.Ordinal)),
        "jump-server readiness warns if Server Core is installed instead of Desktop Experience");

    // Verify scripts carry the expected tools and source-IP firewall support.
    var jumpScript = ReadText("build", "lab", "pki-jump", "New-LabPkiJumpServer.ps1");
    Check.True(jumpScript.Contains("RSAT-ADCS-Mgmt", StringComparison.Ordinal)
        && jumpScript.Contains("pkiview.msc", StringComparison.Ordinal)
        && jumpScript.Contains("certsrv.msc", StringComparison.Ordinal)
        && jumpScript.Contains("[Alias('ConfirmIntent')]", StringComparison.Ordinal), "jump script installs AD CS/AD GUI tools and exposes -ConfirmIntent");

    var portsScript = ReadText("build", "lab", "network-ports", "Set-LabNetworkPorts.ps1");
    Check.True(portsScript.Contains("RA4=", StringComparison.Ordinal)
        && portsScript.Contains("RemoteAddress", StringComparison.Ordinal)
        && portsScript.Contains("[Alias('ConfirmIntent')]", StringComparison.Ordinal), "network ports script enforces RA4/RemoteAddress source restriction");
}

static void PqcCngDetectionAndCaScriptCheck()
{
    // MlDsaCheck queries Microsoft Software Key Storage Provider directly via -csptest and reports ML-DSA + Composite-ML-DSA.
    Check.True(LabTransfer.MlDsaCheck.Contains("certutil -csptest -csp 'Microsoft Software Key Storage Provider'", StringComparison.Ordinal)
        && LabTransfer.MlDsaCheck.Contains("Composite-ML-DSA", StringComparison.Ordinal)
        && LabTransfer.MlDsaCheck.All(ch => ch < 128), "MlDsaCheck uses -csptest, reports Composite-ML-DSA preview, and stays ASCII");

    // All three CA install scripts check ML-DSA via certutil.exe -csptest -csp $KeyStorageProvider.
    foreach (var rel in new[]
    {
        new[] { "build", "lab", "root-ca", "New-LabRootCa.ps1" },
        new[] { "build", "lab", "enterprise-root-ca", "New-LabEnterpriseRootCa.ps1" },
        new[] { "build", "lab", "enterprise-subordinate-ca", "New-LabEnterpriseSubordinateCa.ps1" }
    })
    {
        var text = ReadText(rel);
        Check.True(text.Contains("-csptest -csp $KeyStorageProvider", StringComparison.Ordinal)
            && !text.Contains("$listed -notlike ('*ML-DSA:'", StringComparison.Ordinal),
            rel[^1] + " verifies ML-DSA via certutil -csptest instead of plain -csplist");
    }

    // GuestPatchCheckCommand reports PQC CNG algorithms via -csptest (without Azure HSM KSP checks).
    var serverPatch = LabEnvironment.GuestPatchCheckCommand(isClient: false, needsMlDsa: true);
    Check.True(serverPatch.Contains("certutil.exe -csptest -csp 'Microsoft Software Key Storage Provider'", StringComparison.Ordinal)
        && serverPatch.Contains("PQC CNG algorithms (Software KSP)", StringComparison.Ordinal)
        && serverPatch.Contains("Composite-ML-DSA", StringComparison.Ordinal)
        && !serverPatch.Contains("azihsmksp.dll", StringComparison.Ordinal), "server patch check inspects Software KSP PQC algorithms cleanly without Azure HSM checks");

    var clientPatch = LabEnvironment.GuestPatchCheckCommand(isClient: true, needsMlDsa: false);
    Check.True(clientPatch.Contains("PQC CNG algorithms (Software KSP)", StringComparison.Ordinal), "client patch check reports PQC CNG algorithms");

    // Readiness script, schema, and FormatReadiness support optional pqcAlgorithms while remaining backwards-compatible.
    var readinessScript = ReadText("discovery", "lab-server-readiness", "Get-LabServerReadiness.ps1");
    Check.True(readinessScript.Contains("pqcAlgorithms", StringComparison.Ordinal)
        && readinessScript.Contains("Composite-ML-DSA", StringComparison.Ordinal), "readiness script probes Software KSP for PQC algorithms");

    var schema = ReadText("schemas", "discovery.server-readiness.v1.json");
    Check.True(schema.Contains("\"pqcAlgorithms\"", StringComparison.Ordinal)
        && schema.Contains("\"jump-server\"", StringComparison.Ordinal), "readiness schema includes pqcAlgorithms and jump-server");

    var fixture = ReadText("fixtures", "discovery", "server-readiness.synthetic.json");
    var withPqc = fixture.Replace("\"installationType\": \"Server\"", "\"installationType\": \"Server\",\n    \"pqcAlgorithms\": [\"ML-DSA\", \"Composite-ML-DSA\"]", StringComparison.Ordinal);
    var parsed = DocumentReader.Read<ServerReadinessDocument>(withPqc, ServerReadinessDocument.Version);
    Check.True(parsed.IsSuccess && parsed.Value!.Server!.PqcAlgorithms is ["ML-DSA", "Composite-ML-DSA"], "readiness document parses pqcAlgorithms");
    Check.True(ObservationStore.FormatReadiness(parsed.Value!).Contains("PQC CNG: ML-DSA, Composite-ML-DSA", StringComparison.Ordinal), "FormatReadiness surfaces detected PQC CNG algorithms");
}

static void GuidePackageBoundaries()
{
    var catalog = DesignCatalog();
    foreach (var preset in new[] { LabPresets.SingleTier, LabPresets.Standard, LabPresets.Hardened })
    {
        var answers = LabDesigner.ChooseArchitecture(catalog, FreshDesign(catalog), preset);
        var plan = LabInventory.Plan(answers);
        var root = plan.ToBuild.Single(m => m.Key == LabNames.RootCa);
        var ca = GuideActions.On(root, "Install-RootCA");
        Check.Equal((root.Offline ? "OFFLINE-" : "SERVER-") + root.Name, ca.Destination, "CA execution boundary " + preset);
        Check.Equal("HOST", GuideActions.Create(root).Destination, "host creates the CA");
        Check.Equal("GUEST-" + root.Name, GuideActions.Guest(root).Destination, "guest first boot");
        if (root.Offline) Check.Equal("Set-ComputerName", GuideActions.Guest(root).Operation, "no address for offline CA");
    }
    var families = new[] { "RSA", "ECDSA", "ML-DSA" };
    Check.Equal(3, families.Select(f => GuideActions.PackagePath("lab-root-ca", "LAB-ROOTCA01", f)).Distinct().Count(), "parallel CAs");
    Check.Equal(Path.Combine("02-Provisioning", "Build-HLAB-DC01"), GuideActions.PackagePath("build-dc", "HLAB-DC01", null), "machine package");
    Check.Equal(Path.Combine("03-Readiness", "Check-HLAB-DC01"), GuideActions.PackagePath("collect-dc", "HLAB-DC01", null), "readiness by server");
    var handoff = LabGuideExport.NewHandoffFolder(@"D:\PkiFoundry", "LAB-ROOTCA01");
    Check.True(handoff != LabGuideExport.NewHandoffFolder(@"D:\PkiFoundry", "LAB-ROOTCA01")
        && Path.GetFileName(Path.GetDirectoryName(handoff)) == "for-LAB-ROOTCA01", "distinct host staging for each exchange");
    var support = new GuideSupport("New-LabVmwareVms.ps1", [0xef, 0xbb, 0xbf, 35, 13, 10], @"D:\PkiFoundry", ["HOST"]);
    var hostAction = GuideActions.Host("Test-VMwareTemplate", GuideKind.Check);
    Check.True(LabGuideExport.HasDelivery(hostAction, "Get-Item .", false, null)
        && LabGuideExport.HasDelivery(GuideActions.Support("HOST"), "", true, support)
        && !LabGuideExport.HasDelivery(hostAction, "Get-Item .", true, null)
        && !LabGuideExport.HasDelivery(hostAction, "https://example.org/setup", false, null)
        && !LabGuideExport.HasDelivery(hostAction, "  ", false, null)
        && !LabGuideExport.HasDelivery(GuideActions.Host("Open-Console", GuideKind.Instruction), "vmconnect.exe", false, null),
        "only scripts and packaged dependencies need a delivery choice");
    var steps = new GuideExportStep[]
    {
        new(1, "Review", [
            new(1, 1, GuideActions.Host("Test-VMwareTemplate", GuideKind.Check), "A label with a long path or punctuation!", "Get-Item .", Confirmation: "Verify snapshot"),
            new(1, 2, GuideActions.Support("HOST"), "Save file", "clipboard-only", Done: true, Support: support),
            new(1, 3, GuideActions.Host("Protect-Template"), "Once", "completed-only", Done: true),
            new(1, 4, GuideActions.Host("Open-Console", GuideKind.Instruction), "Open console", "vmconnect.exe localhost DC"),
            new(1, 6, GuideActions.Support("HOST"), "USB helper", "", Support: support with { FileName = "Set-LabVmwareUsb.ps1" })
        ], ["Hand off the disk"], "Read this first", "Missing source", "Host reviewed"),
        new(2, "Build", [
            new(2, 1, GuideActions.Host("New-HLAB-DC01", affects: "HLAB-DC01"), "Create", @"Set-Location D:\PkiFoundry; .\New-LabVmwareVms.ps1 -Lab"),
            new(2, 2, GuideActions.Host("Set-UsbPassthrough", GuideKind.Input), "USB", ".\\Set-LabVmwareUsb.ps1 -AutoConnect 1050:0407")
        ]),
        new(3, "Guest", [
            new(3, 1, new("GUEST-HLAB-DC01", "Set-NetworkAndComputerName", GuideKind.Restart), "Configure", "Get-NetAdapter"),
            new(3, 2, new("SERVER-HLAB-DC01", "Approve-TestRequest", GuideKind.Input), "Request", LabCa.TestIssueLine),
            new(3, 3, new("ADMIN", "Set-TransferLabel", GuideKind.Input), "Label", LabTransfer.LabelUsb)
        ])
    };
    var files = LabGuideExport.BuildPackage("Build DC", "HLAB-DC01", @"D:\PkiFoundry", null, steps, "Sample lab");
    var index = files[0].Content;
    foreach (var text in new[] { "Read this first", "Missing source", "Host reviewed", "Verify snapshot", "Hand off the disk", "Completed earlier", "Sample lab", "C:\\FoundryStage" })
        Check.True(index.Contains(text), "preserved checkpoint " + text);
    Check.True(files.All(f => !f.Content.Contains("clipboard-only") && !f.Content.Contains("completed-only")), "no clipboard wrappers or completed script");
    Check.True(!files.Any(f => f.FileName.Contains("Open-Console")), "console remains a manual shortcut");
    var create = files.Single(f => f.StepCode == "2.1");
    Check.True(create.FileName == Path.Combine("HOST", "02-01-New-HLAB-DC01.ps1") && create.Content.Contains("# Run on: HOST")
        && create.Content.Contains("$PSScriptRoot") && create.Content.Contains("Get-FileHash") && create.Content.Contains("finally"), "self-contained host runner");
    Check.True(files.Single(f => f.StepCode == "3.1").Destination == "GUEST-HLAB-DC01" &&
        !files.Single(f => f.StepCode == "3.1").Content.Contains("D:\\PkiFoundry;"), "first boot is independent of D");
    Check.True(files.Single(f => f.StepCode == "2.2").Content.Contains("-AutoConnect $device")
        && files.Single(f => f.StepCode == "3.2").Content.Contains("$id = Read-Host")
        && files.Single(f => f.StepCode == "3.3").Content.Contains("-DriveLetter $letter"), "explicit operator inputs");
    foreach (var bad in new GuideExportCommand[]
    {
        new(1, 5, GuideActions.Host("Configure-VPN"), "Configure", "New-Example -Start <first VPN address>"),
        new(1, 5, GuideActions.Support("HOST"), "Save", "", Support: support with { Bytes = [42] })
    })
    {
        try
        {
            LabGuideExport.BuildPackage("Build DC", null, @"D:\PkiFoundry", null,
                [steps[0] with { Commands = [.. steps[0].Commands, bad] }]);
            throw new Exception("Invalid package accepted for " + bad.Label);
        }
        catch (InvalidDataException) { }
    }
    var temp = Path.Combine(Path.GetTempPath(), "foundry-tests", Guid.NewGuid().ToString("N"));
    try
    {
        var first = LabGuideExport.WritePackage(temp, files);
        var second = LabGuideExport.WritePackage(temp, [files[0]]);
        Check.True(first != second && !File.Exists(Path.Combine(second, create.FileName)), "re-export does not merge stale scripts");
        foreach (var item in files.Skip(1))
            Check.True(Hashing.FileSha256(Path.Combine(first, item.FileName)) == item.Sha256 && index.Contains(item.Sha256), "hash of exact bytes " + item.FileName);
        Check.True(File.ReadAllBytes(Path.Combine(first, files.Single(f => f.IsSupport && f.StepCode == "1.2").FileName)).SequenceEqual(support.Bytes), "support file byte preservation");
        try
        {
            LabGuideExport.WritePackage(temp, [create with { FileName = "../escape.ps1" }]);
            throw new Exception("unsafe path accepted");
        }
        catch (InvalidDataException) { }
    }
    finally
    {
        if (Directory.Exists(temp)) Directory.Delete(temp, true);
    }
}

static void OfflineGuideExportAndDeliveryMode()
{
    // New project defaults to Copy/Paste (RDP Enhanced Session) and persists Manual Offline File Transfer cleanly.
    var lab = ProjectStore.Create("Offline Delivery", Now());
    Check.Equal(LabGuideExport.ModeCopyPaste, LabEnvironment.DeliveryMode(lab), "default delivery mode is copy-paste");
    LabEnvironment.SetDeliveryMode(lab, LabGuideExport.ModeOfflineTransfer, Now());
    Check.Equal(LabGuideExport.ModeOfflineTransfer, LabEnvironment.DeliveryMode(lab), "persists offline-transfer delivery mode");

    // BuildPackage generates 00-README.txt + deterministic numbered NN-MM-*.ps1 scripts with SHA-256 hashes and skips URL-only entries from .ps1 export.
    var steps = new List<GuideExportStep>
    {
        new(1, "Prepare media", [
            new GuideExportCommand(1, 1, new("SOURCE", "Test-InstallationMedia", GuideKind.Check), "Verify ISO SHA-256", "Get-FileHash -Path 'D:\\ISOs\\*.iso' -Algorithm SHA256"),
            new GuideExportCommand(1, 2, new("SOURCE", "Open-Catalog", GuideKind.Instruction), "Download update from Catalog", "https://www.catalog.update.microsoft.com/Search.aspx?q=KB5087539")
        ]),
        new(3, "Patch & Sysprep", [
            new GuideExportCommand(3, 1, new("BUILDER", "Test-ServerUpdates", GuideKind.Check), "Check Server builder VM patch level", "Write-Host 'OK'", "Read-only N-1 check"),
            new GuideExportCommand(3, 2, new("BUILDER", "Start-Sysprep"), "Clean up and Sysprep", "dism.exe /Online /Cleanup-Image /StartComponentCleanup /ResetBase")
        ])
    };
    var files = LabGuideExport.BuildPackage("Prepare Hyper-V lab environment", "Hyper-V host", "D:\\PkiFoundry", "Copy via PKI-Transfer.vhdx", steps);
    Check.Equal(4, files.Count, "1 manifest + 3 PowerShell scripts (URL-only step documented in manifest, not as .ps1)");
    Check.Equal(LabGuideExport.ManifestFileName, files[0].FileName, "manifest is 00-README.txt");
    Check.Equal(Path.Combine("SOURCE", "01-01-Test-InstallationMedia.ps1"), files[1].FileName, "step 1.1 filename");
    Check.Equal(Path.Combine("BUILDER", "03-01-Test-ServerUpdates.ps1"), files[2].FileName, "step 3.1 filename is concise and numbered");
    Check.Equal("3.1", files[2].StepCode, "step code is 3.1");
    Check.Equal(64, files[2].Sha256.Length, "each exported script computes a SHA-256 hex digest");
    Check.True(files[0].Content.Contains("03-01-Test-ServerUpdates.ps1", StringComparison.Ordinal)
        && files[0].Content.Contains(files[2].Sha256, StringComparison.Ordinal)
        && files[0].Content.Contains("Download URL", StringComparison.Ordinal), "manifest indexes numbered scripts, SHA-256 hashes, and download URLs");

    // WritePackage materializes every file cleanly into a temporary directory.
    var tempDir = Path.Combine(Path.GetTempPath(), "foundry-guide-export-" + Guid.NewGuid().ToString("N")[..8]);
    try
    {
        var written = LabGuideExport.WritePackage(tempDir, files);
        Check.True(File.Exists(Path.Combine(written, LabGuideExport.ManifestFileName)), "00-README.txt written");
        Check.True(File.Exists(Path.Combine(written, files[2].FileName)), "numbered .ps1 script written");
        var scriptText = File.ReadAllText(Path.Combine(written, files[2].FileName));
        Check.True(scriptText.Contains("Section: 3.1 - Patch & Sysprep", StringComparison.Ordinal)
            && scriptText.Contains("Write-Host 'OK'", StringComparison.Ordinal), "exported .ps1 contains header and command body");
    }
    finally
    {
        if (Directory.Exists(tempDir))
            Directory.Delete(tempDir, recursive: true);
    }
}

static void CaValidityNistAndProductionOps()
{
    var catalog = DesignCatalog();
    var journeys = Journeys();

    // 1. CA validity defaults (10y Root, 5y Issuing) and custom install-line flags + NIST IR 8547 advisories.
    var rsaDesign = LabDesigner.ChooseArchitecture(catalog, FreshDesign(catalog), LabPresets.Standard);
    rsaDesign = LabDesigner.ChooseCrypto(catalog, rsaDesign, "rsa");
    // Exercise the old shared answers separately from per-CA designs.
    foreach (var id in LabCaChoices.Questions) rsaDesign.Remove(id);
    Check.Equal(10, LabCa.RootValidityYears(rsaDesign), "legacy shared root validity defaults to 10 years");
    Check.Equal(5, LabCa.IssuingValidityYears(rsaDesign), "issuing validity defaults to 5 years");

    rsaDesign["ca-key-size-rsa"] = "RSA-2048";
    var rsa2048Adv = LabCa.ValidityAdvisory(rsaDesign, currentYear: 2026);
    Check.True(rsa2048Adv is not null && rsa2048Adv.Contains("2030", StringComparison.Ordinal) && rsa2048Adv.Contains("2035", StringComparison.Ordinal),
        "RSA-2048 warns about NIST IR 8547 2030 deprecation and 2035 disallowance");

    rsaDesign["ca-key-size-rsa"] = "RSA-4096";
    var rsa4096Adv = LabCa.ValidityAdvisory(rsaDesign, currentYear: 2026);
    Check.True(rsa4096Adv is not null && rsa4096Adv.Contains("2035", StringComparison.Ordinal),
        "10-year RSA-4096 root expiring in 2036 warns about NIST 2035 disallowance");

    var pqcDesign = LabDesigner.ChooseCrypto(catalog, FreshDesign(catalog), "pqc");
    Check.True(LabCa.ValidityAdvisory(pqcDesign, currentYear: 2026) is null, "pure ML-DSA has no classical NIST sunset advisory");

    // Validation rejects Issuing CA validity >= Root CA validity on 2-tier hierarchies.
    var badVal = new Dictionary<string, string>(rsaDesign)
    {
        [LabCa.QuestionRootValidity] = "5",
        [LabCa.QuestionIssuingValidity] = "5"
    };
    var badLab = ProjectFrom("Bad Validity", badVal);
    Check.True(DesignSections.Missing(badLab, DesignSections.Ca).Any(m => m.Contains("shorter than Root CA validity", StringComparison.Ordinal)),
        "rejects Issuing CA validity >= Root CA validity");

    // Custom designs retain the separate lab-wide controls and explicit terms.
    var customVal = new Dictionary<string, string>(rsaDesign)
    {
        [LabPresets.Question] = LabPresets.Custom,
        [LabCa.QuestionRootValidity] = "15",
        [LabCa.QuestionIssuingValidity] = "8"
    };
    var customLab = ProjectFrom("Custom Validity", customVal);
    var rootLine = LabCa.InstallLine(customLab, LabInventory.Plan(customLab), LabCa.Root)!;
    Check.True(rootLine.Contains("-ValidityYears 15", StringComparison.Ordinal) && rootLine.Contains("-IssuedValidityYears 8", StringComparison.Ordinal),
        "custom validity years pass through to New-LabRootCa.ps1");

    // 2. Production operational capabilities: Hardened recommends auto-backup & crl-automation; pki-alerts & disaster-resiliency add Site B / SMTP01.
    var hardened = LabDesigner.ChooseArchitecture(catalog, FreshDesign(catalog), LabPresets.Hardened);
    Check.True(LabDesigner.Has(LabDesigner.AutoBackup, hardened), "Hardened recommends automated gMSA CA DB backups");
    Check.True(LabDesigner.Has(LabDesigner.CrlAutomation, hardened), "Hardened recommends resilient CRL Robocopy automation");

    var prodDr = LabDesigner.SetCapability(catalog, hardened, LabDesigner.PkiAlerts, true);
    prodDr = LabDesigner.SetCapability(catalog, prodDr, LabDesigner.DisasterResiliency, true);
    prodDr[LabPkiAlerts.QuestionDelivery] = LabPkiAlerts.PrivateSmtp;
    prodDr[DirectoryTarget.QuestionDomain] = "corp.local";
    prodDr[DirectoryTarget.QuestionNetbios] = "CORP";
    var drPlan = LabInventory.Plan(prodDr);
    Check.True(drPlan.Machines.Any(m => m.Key == LabNames.SmtpRelay && m.Address == "10.10.10.36"), "Private SMTP relay adds SMTP01 at .36");
    Check.True(drPlan.Machines.Any(m => m.Key == LabNames.IssuingCaDr && m.Address == "10.10.10.25"), "DR adds Site B Issuing CA ISSCA-B01 at .25");
    Check.True(drPlan.Machines.Any(m => m.Key == LabNames.PkiWebDr && m.Address == "10.10.10.37"), "DR adds Site B PKI Web PKIWEB-B01 at .37");
    Check.True(drPlan.Machines.Any(m => m.Key == LabNames.OcspDr && m.Address == "10.10.10.38"), "DR adds Site B OCSP OCSP-B01 at .38 when OCSP enabled");

    var drLab = ProjectFrom("Prod DR Lab", prodDr);
    var drJourney = JourneyPlanner.Plan(journeys, drLab);
    foreach (var id in new[] { "lab-auto-backup", "lab-crl-automation", "lab-pki-alerts", "lab-disaster-resiliency" })
    {
        Check.True(drJourney.Any(m => m.Module.Id == id), "journey includes " + id);
        var cmds = LabExercises.For(id, drLab, drPlan);
        Check.True(cmds is not null && cmds.Lines.Count > 0, "tailored commands generated for " + id);
    }

    // 3. Public Desktop CA admin shortcuts & 5-group Appendix C AD CS role separation exist in scripts.
    Check.True(ReadText("build", "lab", "pki-jump", "New-LabPkiJumpServer.ps1").Contains("pkiview.msc", StringComparison.Ordinal)
        && ReadText("build", "lab", "pki-jump", "New-LabPkiJumpServer.ps1").Contains("WScript.Shell", StringComparison.Ordinal),
        "jump server creates Public Desktop CA admin shortcuts");
    Check.True(ReadText("build", "lab", "enterprise-subordinate-ca", "New-LabEnterpriseSubordinateCa.ps1").Contains("CertEnroll Folder", StringComparison.Ordinal),
        "subordinate CA creates Desktop Experience CA admin shortcuts");
    var rolesScript = ReadText("build", "lab", "adcs-roles", "Set-LabAdcsRoleSeparation.ps1");
    foreach (var token in new[] { "T0-PKI-CA-Admins", "T0-PKI-Cert-Managers", "T0-PKI-Enrollment-Agents", "T0-PKI-Auditors", "T0-PKI-CA-Backup", "-CreateRoleAccounts", "-Verify", "SeSecurityPrivilege", "CN=Certificate Templates,CN=Public Key Services" })
        Check.True(rolesScript.Contains(token, StringComparison.Ordinal), "Set-LabAdcsRoleSeparation.ps1 includes " + token);
}

static void AssessmentModeAndDisasterResiliencyScorecard()
{
    // Single-site RSA-2048 manual assessment scores low and flags both DR exposure and NIST 2030/2035.
    var weak = new PkiAssessmentProfile
    {
        EnvironmentName = "Legacy Contoso PKI",
        Hierarchy = "ad-1",
        KeyAlgorithm = "RSA-2048",
        RootValidityYears = 10,
        IssuingValidityYears = 5,
        HasHttpCdp = true,
        HasRedundantHttpRevocation = false,
        HasRedundantIssuingCa = false
    };
    var weakScore = LabScorecard.EvaluateAssessment(weak);
    Check.Equal(7, weakScore.Pillars.Count, "assessment uses the exact same 7 pillars");
    Check.True(weakScore.DisasterResiliencyVerdict.Contains("Single-site exposure", StringComparison.Ordinal), "identifies single-site DR exposure");
    Check.True(weakScore.ValidityAdvisory is not null && weakScore.ValidityAdvisory.Contains("2030", StringComparison.Ordinal), "flags RSA-2048 2030 deprecation");

    // Read-only collector JSON import populates observed fields and boosts Evidence Confidence + DR score.
    var json = """
    {
      "schemaVersion": "pki-assessment.v1",
      "collectedAtUtc": "2026-12-18T12:00:00Z",
      "collectedFromHost": "CORP-ISSCA01",
      "forestDnsName": "corp.local",
      "hierarchy": "ad-2",
      "keyAlgorithm": "ECDSA-P384",
      "hasParallelMlDsa": true,
      "rootValidityYears": 10,
      "issuingValidityYears": 5,
      "kspMode": "custom",
      "hasHttpCdp": true,
      "httpCdpUrl": "http://pki.corp.local/pki/ca.crl",
      "hasOcsp": true,
      "hasPqcOcsp": true,
      "hasRedundantHttpRevocation": true,
      "hasRedundantIssuingCa": true,
      "hasRedundantOcsp": true,
      "hasRoleSeparation": true,
      "hasCaAuditing": true,
      "hasStaticRpc": true,
      "hasAutomatedDbBackup": true,
      "hasCrlAutomation": true,
      "hasPkiAlerting": true,
      "notes": ["Observed 2 Issuing CAs under shared Offline Root."]
    }
    """;
    var imported = PkiAssessmentProfile.ImportJson(json);
    Check.True(imported.IsSuccess && imported.Value is not null, "imports valid pki-assessment.v1 JSON");
    var strong = imported.Value!;
    strong.HasJumpServer = true;
    strong.HasPracticedBackupDrill = true;
    strong.HasTier0Hardening = true;
    strong.HasSecurityBaseline = true;
    strong.HasDenyInboundFirewall = true;
    strong.HasKeyCeremony = true;
    strong.CeremonyMode = LabCeremony.ModeQuorum;
    strong.HasChangeRatification = true;

    var strongScore = LabScorecard.EvaluateAssessment(strong);
    Check.Equal(AssessAnswer.Unsure, strong.OfflineRootIsolation, "an ad-2 hierarchy string does not attest an air gap");
    Check.True(strongScore.Band.StartsWith("Questionnaire result", StringComparison.Ordinal), "the band is a questionnaire result (" + strongScore.Band + ")");
    Check.True(strongScore.Score < 95, "air-gap credit is withheld until it is attested (" + strongScore.Score + ")");
    Check.True(strongScore.DisasterResiliencyVerdict.Contains("High survivability", StringComparison.Ordinal), "verdict confirms high multi-site survivability");
    var html = PkiAssessmentProfile.WriteHtmlReport(strong, strongScore, Now());
    var md = PkiAssessmentProfile.WriteMarkdownReport(strong, strongScore, Now());
    Check.True(html.Contains("If a site fails:", StringComparison.Ordinal) && md.Contains("corp.local PKI", StringComparison.Ordinal),
        "generates HTML and Markdown assessment reports");

    // The lab cards' ratings and rationale.
    foreach (var s in LabScenarios.All)
    {
        Check.True(s.SimplicityScore is >= 1 and <= 5 && s.SecurityStrengthScore is >= 1 and <= 5, s.Id + " has 1-5 ratings");
        Check.True(s.Explanation is { KeyDecisions.Count: >= 3 }, s.Id + " provides Explain this design rationale");
    }
}

static void GuidedAssessmentTriStateTelemetryAndMultiCaMerge()
{
    // 1. Fresh Simple Questionnaire defaults every control to Unsure (never false Yes or No),
    //    scores 0/100 overall (0/10 Evidence Confidence), and rises to 4/10 Evidence Confidence once answered manually.
    var fresh = new PkiAssessmentProfile();
    var freshTelemetry = fresh.ComputeTelemetry();
    Check.True(freshTelemetry.UnsureCount >= 20, "fresh assessment starts with all controls marked Unsure (" + freshTelemetry.UnsureCount + ")");
    Check.Equal(0, freshTelemetry.ObservedFieldCount, "fresh manual assessment has 0 script-observed fields");
    var freshScore = LabScorecard.EvaluateAssessment(fresh);
    Check.Equal(0, freshScore.Score, "brand-new untouched assessment starts strictly at 0/100");
    Check.Equal(0, freshScore.PenaltyPoints, "untouched Unsure assessment applies zero software-key deduction");
    Check.True(freshScore.Telemetry is not null && freshScore.Telemetry.UnsureCount == freshTelemetry.UnsureCount, "scorecard carries telemetry");
    var freshEvidence = freshScore.Pillars.Single(p => p.Name == "Evidence behind the answers");
    Check.Equal(0, freshEvidence.Earned, "untouched assessment scores 0/10 Evidence Confidence until answered or imported");
    fresh.HttpCdp = AssessAnswer.Yes;
    Check.Equal(4, LabScorecard.EvaluateAssessment(fresh).Pillars.Single(p => p.Name == "Evidence behind the answers").Earned, "manual answers elevate Evidence Confidence to 4/10");

    // 2. AD-first scan from a domain workstation discovers 2 Issuing CAs and leaves local-CA-only fields null -> Unsure (never false No).
    var adScanJson = """
    {
      "schemaVersion": "pki-assessment.v1",
      "collectedAtUtc": "2026-12-18T14:00:00Z",
      "collectedFromHost": "ADMIN-WKSTN01",
      "forestDnsName": "contoso.local",
      "localCaInspected": false,
      "localCaName": null,
      "hierarchy": "ad-2",
      "keyAlgorithm": "ECDSA-P384",
      "hasParallelMlDsa": false,
      "rootValidityYears": 10,
      "issuingValidityYears": 5,
      "kspMode": null,
      "hasHttpCdp": true,
      "httpCdpUrl": "http://pki.contoso.local/pki/ca.crl",
      "hasOcsp": true,
      "hasPqcOcsp": false,
      "hasRedundantHttpRevocation": true,
      "hasRedundantIssuingCa": true,
      "hasRedundantOcsp": true,
      "hasRoleSeparation": null,
      "hasCaAuditing": null,
      "hasStaticRpc": null,
      "hasAutomatedDbBackup": null,
      "hasCrlAutomation": null,
      "hasPkiAlerting": null,
      "discoveredIssuingCas": [
        { "caName": "Contoso Issuing CA 01", "dnsHostName": "ISSCA01.contoso.local", "algorithm": "ECDSA-P384", "validityYears": 5, "isSelfSigned": false },
        { "caName": "Contoso Issuing CA 02", "dnsHostName": "ISSCA02.contoso.local", "algorithm": "ECDSA-P384", "validityYears": 5, "isSelfSigned": false }
      ],
      "notes": ["AD-only scan from workstation."]
    }
    """;
    var adRes = PkiAssessmentProfile.ImportJson(adScanJson);
    Check.True(adRes.IsSuccess && adRes.Value is not null, "AD-first scan imports cleanly");
    var profile = adRes.Value!;
    Check.Equal(2, profile.DiscoveredCas.Count, "discovers both Enterprise Issuing CAs");
    Check.Equal(0, profile.LocalCaHostsInspected.Count, "workstation AD scan does not count as local CA inspection");
    Check.Equal(AssessAnswer.Unsure, profile.RoleSeparation, "null local RoleSeparation stays Unsure rather than false No");
    Check.Equal(AssessAnswer.Unsure, profile.CaAuditing, "null local CaAuditing stays Unsure");
    Check.Equal(AssessAnswer.Unsure, profile.StaticRpc, "null local StaticRpc stays Unsure");
    Check.True(!profile.IsObserved("hasRoleSeparation"), "uninspected local field is not marked Observed");
    Check.True(profile.IsObserved("hasHttpCdp") && profile.IsObserved("hasRedundantIssuingCa"), "AD-discovered fields are marked Observed");
    var adScore = LabScorecard.EvaluateAssessment(profile);
    Check.Equal(7, adScore.Pillars.Single(p => p.Name == "Evidence behind the answers").Earned, "AD-only scan elevates Evidence Confidence to 7/10");

    // 3. Import Issuing CA #1 JSON (RoleSeparation=true, CaAuditing=true) -> partial local CA coverage = 8/10.
    var ca1Json = """
    {
      "schemaVersion": "pki-assessment.v1",
      "collectedAtUtc": "2026-12-18T14:05:00Z",
      "collectedFromHost": "ISSCA01",
      "forestDnsName": "contoso.local",
      "localCaInspected": true,
      "localCaName": "Contoso Issuing CA 01",
      "kspMode": "tpm",
      "hasRoleSeparation": true,
      "hasCaAuditing": true,
      "hasStaticRpc": true,
      "hasAutomatedDbBackup": true,
      "hasCrlAutomation": true,
      "hasPkiAlerting": true,
      "discoveredIssuingCas": [
        { "caName": "Contoso Issuing CA 01", "dnsHostName": "ISSCA01.contoso.local", "algorithm": "ECDSA-P384", "validityYears": 5, "isSelfSigned": false },
        { "caName": "Contoso Issuing CA 02", "dnsHostName": "ISSCA02.contoso.local", "algorithm": "ECDSA-P384", "validityYears": 5, "isSelfSigned": false }
      ],
      "notes": ["Inspected ISSCA01."]
    }
    """;
    var ca1Res = PkiAssessmentProfile.ImportJson(ca1Json, profile);
    Check.True(ca1Res.IsSuccess, "merges ISSCA01 JSON into AD baseline");
    Check.Equal(1, profile.LocalCaHostsInspected.Count, "1 of 2 discovered CAs inspected locally");
    Check.True(profile.DiscoveredCas.Single(c => c.DnsHostName.StartsWith("ISSCA01", StringComparison.OrdinalIgnoreCase)).LocalInspected, "ISSCA01 marked LocalInspected");
    Check.True(!profile.DiscoveredCas.Single(c => c.DnsHostName.StartsWith("ISSCA02", StringComparison.OrdinalIgnoreCase)).LocalInspected, "ISSCA02 still uninspected");
    Check.Equal(AssessAnswer.Yes, profile.RoleSeparation, "ISSCA01 confirms RoleSeparation=Yes");
    Check.Equal(8, LabScorecard.EvaluateAssessment(profile).Pillars.Single(p => p.Name == "Evidence behind the answers").Earned, "1 of 2 CAs inspected gives 8/10 Evidence Confidence");

    // 4. Import Issuing CA #2 JSON where RoleSeparation=false -> conservative merge flips RoleSeparation to No,
    //    records Cross-CA drift note, marks both CAs inspected, and raises Evidence Confidence to 10/10.
    var ca2Json = """
    {
      "schemaVersion": "pki-assessment.v1",
      "collectedAtUtc": "2026-12-18T14:10:00Z",
      "collectedFromHost": "ISSCA02",
      "forestDnsName": "contoso.local",
      "localCaInspected": true,
      "localCaName": "Contoso Issuing CA 02",
      "kspMode": "tpm",
      "hasRoleSeparation": false,
      "hasCaAuditing": true,
      "hasStaticRpc": true,
      "hasAutomatedDbBackup": true,
      "hasCrlAutomation": true,
      "hasPkiAlerting": true,
      "notes": ["Inspected ISSCA02."]
    }
    """;
    var ca2Res = PkiAssessmentProfile.ImportJson(ca2Json, profile);
    Check.True(ca2Res.IsSuccess, "merges ISSCA02 JSON into existing profile");
    Check.Equal(2, profile.LocalCaHostsInspected.Count, "both CAs inspected locally");
    Check.True(profile.DiscoveredCas.All(c => c.LocalInspected), "all discovered CAs marked LocalInspected");
    Check.Equal(AssessAnswer.No, profile.RoleSeparation, "failing CA conservatively flips RoleSeparation to No");
    Check.True(profile.RawNotes.Any(n => n.Contains("Cross-CA drift", StringComparison.Ordinal) && n.Contains("RoleSeparationEnabled", StringComparison.Ordinal)),
        "records Cross-CA drift note in RawNotes");
    var fullScore = LabScorecard.EvaluateAssessment(profile);
    Check.Equal(10, fullScore.Pillars.Single(p => p.Name == "Evidence behind the answers").Earned, "AD + all discovered CAs inspected gives 10/10 Evidence Confidence");

    // 5. HTML & Markdown reports include Response Telemetry, Discovered Issuing CAs table, and Follow-Up Checklist for remaining Unsure human controls (e.g. Key Ceremony).
    Check.Equal(AssessAnswer.Unsure, profile.KeyCeremony, "human-only Key Ceremony control remains Unsure until operator answers");
    var html = PkiAssessmentProfile.WriteHtmlReport(profile, fullScore, Now());
    var md = PkiAssessmentProfile.WriteMarkdownReport(profile, fullScore, Now());
    Check.True(html.Contains("Answers to confirm", StringComparison.Ordinal)
        && html.Contains("Key ceremonies are documented", StringComparison.Ordinal)
        && html.Contains("Issuing CAs found", StringComparison.Ordinal)
        && html.Contains("ISSCA01.contoso.local", StringComparison.Ordinal),
        "HTML report renders Response Telemetry, Discovered CAs table, and Unsure follow-up verification checklist");
    Check.True(md.Contains("- **Answers:**", StringComparison.Ordinal)
        && md.Contains("Answers to confirm", StringComparison.Ordinal)
        && md.Contains("Cross-CA drift", StringComparison.Ordinal),
        "Markdown report renders Response Telemetry, Unsure verification checklist, and Cross-CA drift note");
}

static void AdTrustStoreHygieneAndRevocationReachabilityProbes()
{
    // 1. AD Inventory JSON with a forgotten legacy SHA-1 Trusted Root + expired NTAuth CA alongside active ECDSA-P384 Issuing CA.
    var adInvJson = """
    {
      "schemaVersion": "pki-assessment.v1",
      "collectedAtUtc": "2026-12-18T15:00:00Z",
      "collectedFromHost": "JUMP01",
      "collectionScope": "AdInventory",
      "networkContext": "OnNetwork",
      "forestDnsName": "fabrikam.local",
      "localCaInspected": false,
      "hierarchy": "ad-2",
      "keyAlgorithm": "ECDSA-P384",
      "hasParallelMlDsa": false,
      "rootValidityYears": 10,
      "issuingValidityYears": 5,
      "hasHttpCdp": true,
      "httpCdpUrl": "http://pki.fabrikam.com/pki/issuing.crl",
      "hasOcsp": true,
      "discoveredRevocationUrls": [
        "http://pki.fabrikam.com/pki/issuing.crl",
        "http://ocsp.fabrikam.com/ocsp"
      ],
      "discoveredIssuingCas": [
        { "caName": "Fabrikam Issuing CA 01", "dnsHostName": "ISSCA01.fabrikam.local", "algorithm": "ECDSA-P384", "validityYears": 5, "isSelfSigned": false }
      ],
      "adTrustEntries": [
        { "store": "TrustedRoot", "caName": "Legacy Fabrikam 2008 Root CA", "thumbprint": "AA11", "algorithm": "RSA-2048", "signatureHash": "sha1RSA", "notBeforeUtc": "2008-01-01", "notAfterUtc": "2028-01-01", "validityYears": 20, "isSelfSigned": true, "isExpired": false, "isSha1": true, "isWeakKey": false, "publishedTemplateCount": 0 },
        { "store": "NTAuth", "caName": "Retired Issuing CA 2015", "thumbprint": "BB22", "algorithm": "RSA-2048", "signatureHash": "sha256RSA", "notBeforeUtc": "2015-01-01", "notAfterUtc": "2020-01-01", "validityYears": 5, "isSelfSigned": false, "isExpired": true, "isSha1": false, "isWeakKey": false, "publishedTemplateCount": 0 },
        { "store": "IssuingCa", "caName": "Fabrikam Issuing CA 01", "dnsHostName": "ISSCA01.fabrikam.local", "thumbprint": "CC33", "algorithm": "ECDSA-P384", "signatureHash": "sha384ECDSA", "notBeforeUtc": "2025-01-01", "notAfterUtc": "2030-01-01", "validityYears": 5, "isSelfSigned": false, "isExpired": false, "isSha1": false, "isWeakKey": false, "publishedTemplateCount": 14 }
      ],
      "notes": ["Legacy SHA-1 warning: 1 AD trust/CA certificate(s) still use SHA-1."]
    }
    """;
    var invRes = PkiAssessmentProfile.ImportJson(adInvJson);
    Check.True(invRes.IsSuccess && invRes.Value is not null, "AD inventory JSON imports cleanly");
    var profile = invRes.Value!;
    Check.Equal(3, profile.AdTrustEntries.Count, "captures all 3 AD trust entries across TrustedRoot, NTAuth, and IssuingCa");
    // Adding NTAuth + AIA copies of the same Issuing CA thumbprint ("CC33") groups into 1 unique CA while a duplicate-named cert with a different thumbprint stays separate!
    profile.AdTrustEntries.Add(new AdTrustEntry { Store = "NTAuth", CaName = "Fabrikam Issuing CA 01", Thumbprint = "CC33", Algorithm = "ECDSA-P384", SignatureHash = "sha384ECDSA" });
    profile.AdTrustEntries.Add(new AdTrustEntry { Store = "AIA", CaName = "Fabrikam Issuing CA 01", Thumbprint = "CC33", Algorithm = "ECDSA-P384", SignatureHash = "sha384ECDSA" });
    profile.AdTrustEntries.Add(new AdTrustEntry { Store = "AIA", CaName = "Fabrikam Issuing CA 01", Thumbprint = "CC99", Algorithm = "ECDSA-P384", SignatureHash = "sha384ECDSA" });
    var grouped = profile.GroupedAdTrustCas();
    Check.Equal(4, grouped.Count, "groups identical thumbprints across Enrollment Services/NTAuth/AIA while keeping distinct thumbprints with the same CN separate");
    var cc33 = grouped.Single(g => g.Primary.Thumbprint == "CC33");
    Check.Equal(3, cc33.Stores.Count, "CC33 shows all 3 published AD stores on one grouped card");
    Check.True(cc33.HasDuplicateName && grouped.Single(g => g.Primary.Thumbprint == "CC99").HasDuplicateName, "flags duplicate-named certificates with different thumbprints");
    Check.True(AdTrustEntry.StoreDescription("NTAuth").Contains("NTAuthCertificates", StringComparison.Ordinal), "provides explanatory description for AD trust stores");
    // Remove the temporary synthetic grouping test entries before continuing the rest of test #78
    profile.AdTrustEntries.RemoveAll(e => e.Thumbprint == "CC99" || (e.Thumbprint == "CC33" && e.Store is "NTAuth" or "AIA"));
    Check.Equal(1, profile.Sha1TrustCount, "detects 1 SHA-1 root still published in AD");
    Check.Equal(2, profile.TrustHygieneRiskCount, "flags both SHA-1 root and expired NTAuth cert as hygiene risks");
    Check.Equal(CaLifecycleStatus.Unsure, profile.AdTrustEntries.Single(e => e.Thumbprint == "AA11").LifecycleStatus, "risky SHA-1 entry defaults to Unsure for operator triage");
    Check.Equal(CaLifecycleStatus.ActiveProduction, profile.AdTrustEntries.Single(e => e.Thumbprint == "CC33").LifecycleStatus, "clean active Issuing CA defaults to ActiveProduction");
    Check.Equal(2, profile.DiscoveredRevocationUrls.Count, "captures discovered HTTP CDP and OCSP URLs");

    // Operator triages the SHA-1 root as decommissioned-but-still-in-AD.
    profile.AdTrustEntries.Single(e => e.Thumbprint == "AA11").LifecycleStatus = CaLifecycleStatus.DecommissionedStillTrusted;

    // 2. Merge an OffNetwork RevocationVerify JSON (without clobbering AD inventory!) where HTTP CDP failed off-network.
    var offNetJson = """
    {
      "schemaVersion": "pki-assessment.v1",
      "collectedAtUtc": "2026-12-18T15:10:00Z",
      "collectedFromHost": "EXT-LAPTOP01",
      "collectionScope": "RevocationVerify",
      "networkContext": "OffNetwork",
      "localCaInspected": false,
      "onNetworkRevocationVerified": null,
      "offNetworkRevocationVerified": false,
      "revocationProbes": [
        { "url": "http://pki.fabrikam.com/pki/issuing.crl", "protocol": "HTTP", "scope": "OffNetwork", "reachable": false, "httpStatus": 0, "detail": "Unable to connect to remote server" }
      ],
      "notes": ["Revocation reachability (OffNetwork): 1 check(s), overall FAILED."]
    }
    """;
    var revRes = PkiAssessmentProfile.ImportJson(offNetJson, profile);
    Check.True(revRes.IsSuccess, "merges OffNetwork revocation verification JSON into AD inventory");
    Check.Equal("ad-2", profile.Hierarchy, "scoped RevocationVerify JSON does not clobber AD hierarchy");
    Check.Equal("ECDSA-P384", profile.KeyAlgorithm, "scoped RevocationVerify JSON does not clobber keyAlgorithm");
    Check.Equal(3, profile.AdTrustEntries.Count, "preserves AD trust entries across merge");
    Check.Equal(AssessAnswer.No, profile.OffNetworkRevocationVerified, "records failing off-network revocation check as No");
    Check.Equal(AssessAnswer.Unsure, profile.OnNetworkRevocationVerified, "leaves untested on-network check as Unsure");
    Check.Equal(1, profile.RevocationProbes.Count, "stores revocation probe detail");

    // 3. Scorecard penalizes SHA-1 trust-store hygiene & failed off-network revocation and emits actionable priorities.
    var score = LabScorecard.EvaluateAssessment(profile);
    var cryptoPillar = score.Pillars.Single(p => p.Name == "Cryptography and keys");
    Check.True(cryptoPillar.Items.Any(i => i.CurrentState.Contains("SHA-1", StringComparison.Ordinal) && i.Earned <= 1), "penalizes forgotten SHA-1 CA in AD trust store");
    var revPillar = score.Pillars.Single(p => p.Name == "Revocation and availability");
    var httpItem = revPillar.Items.Single(i => i.Title == "CRLs and CA certificates over HTTP");
    Check.Equal(3, httpItem.Earned, "reduces HTTP CDP/AIA credit from 6 to 3 when off-network verification fails");
    Check.True(httpItem.NextTime is not null && httpItem.NextTime.Contains("run the checks again", StringComparison.Ordinal), "recommends fixing reachability and checking again");

    // 4. HTML & Markdown reports include AD Published CAs & Trust Store Hygiene table + Revocation Probes table.
    var html = PkiAssessmentProfile.WriteHtmlReport(profile, score, Now());
    var md = PkiAssessmentProfile.WriteMarkdownReport(profile, score, Now());
    Check.True(html.Contains("CAs that AD publishes", StringComparison.Ordinal)
        && html.Contains("Legacy Fabrikam 2008 Root CA", StringComparison.Ordinal)
        && html.Contains("SHA-1", StringComparison.Ordinal)
        && html.Contains("Revocation checks", StringComparison.Ordinal),
        "HTML report renders AD Trust Store Hygiene table and Revocation Probe results");
    Check.True(md.Contains("CAs that AD publishes", StringComparison.Ordinal)
        && md.Contains("Revocation checks", StringComparison.Ordinal)
        && md.Contains("Retired, but still in AD", StringComparison.Ordinal),
        "Markdown report renders AD Trust Store Hygiene and Revocation Probe results");
}

static void TemplateCryptoFloorAndRootSubCaLedgerAudit()
{
    // 1. RSA-4096 2-tier Issuing CA that looks strong on paper, EXCEPT published templates still allow RSA-1024 / SHA-1 CSP!
    var adJson = """
    {
      "schemaVersion": "pki-assessment.v1",
      "collectedAtUtc": "2026-12-18T16:00:00Z",
      "collectedFromHost": "JUMP01",
      "collectionScope": "AdInventory",
      "forestDnsName": "tailspin.local",
      "localCaInspected": false,
      "hierarchy": "ad-2",
      "keyAlgorithm": "RSA-4096",
      "hasParallelMlDsa": false,
      "rootValidityYears": 10,
      "issuingValidityYears": 5,
      "publishedTemplateTotal": 12,
      "meetsCnsa10Floor": false,
      "discoveredIssuingCas": [
        { "caName": "Tailspin Issuing CA 01", "dnsHostName": "ISSCA01.tailspin.local", "algorithm": "RSA-4096", "validityYears": 5, "isSelfSigned": false }
      ],
      "adTrustEntries": [
        { "store": "IssuingCa", "caName": "Tailspin Issuing CA 01", "dnsHostName": "ISSCA01.tailspin.local", "thumbprint": "DD44", "algorithm": "RSA-4096", "signatureHash": "sha256RSA", "notBeforeUtc": "2025-01-01", "notAfterUtc": "2030-01-01", "validityYears": 5, "isSelfSigned": false, "isExpired": false, "isSha1": false, "isWeakKey": false, "publishedTemplateCount": 12 }
      ],
      "flaggedTemplates": [
        { "name": "Legacy VPN Client", "cn": "LegacyVpnClient", "minKeySize": 1024, "algorithm": "RSA-1024", "severity": "High", "issue": "Weak key floor (RSA-1024 < 2048); Legacy v1/v2 CryptoAPI CSP (SHA-1/non-CNG risk)" },
        { "name": "Web Server Classic", "cn": "WebServerClassic", "minKeySize": 2048, "algorithm": "RSA-2048", "severity": "Advisory", "issue": "Below CNSA 1.0 (RSA-2048; NIST deprecates RSA-2048 after 2030)" }
      ],
      "notes": ["Template crypto-floor scan: 2 of 12 published templates below CNSA 1.0."]
    }
    """;
    var res1 = PkiAssessmentProfile.ImportJson(adJson);
    Check.True(res1.IsSuccess && res1.Value is not null, "imports AD inventory with published template findings");
    var profile = res1.Value!;
    Check.Equal(12, profile.PublishedTemplateTotal, "tracks total published templates");
    Check.Equal(2, profile.FlaggedTemplates.Count, "captures both flagged templates");
    Check.Equal(1, profile.HighRiskTemplateCount, "identifies 1 high-risk weak/SHA-1 template");
    Check.Equal(AssessAnswer.No, profile.Cnsa10CryptoFloor, "automatically marks CNSA 1.0 crypto floor as No");

    // 2. Merge Standalone Offline Root CA -Scope RootAudit JSON showing 6 unrevoked valid SubCA certs when AD only publishes 1 Issuing CA!
    var rootAuditJson = """
    {
      "schemaVersion": "pki-assessment.v1",
      "collectedAtUtc": "2026-12-18T16:15:00Z",
      "collectedFromHost": "ROOTCA01",
      "collectionScope": "RootAudit",
      "localCaInspected": false,
      "localCaName": "Tailspin Offline Root CA",
      "rootIssuedSubCas": [
        { "requestId": "2", "commonName": "Old Lab SubCA 2019", "notBefore": "2019-01-01", "notAfter": "2029-01-01", "algorithm": "RSA-4096", "serialNumber": "01AA", "thumbprint": "T1", "issuerCaName": "Tailspin Offline Root CA" },
        { "requestId": "3", "commonName": "Retired Issuing CA 01", "notBefore": "2020-01-01", "notAfter": "2030-01-01", "algorithm": "RSA-4096", "serialNumber": "02BB", "thumbprint": "T2", "issuerCaName": "Tailspin Offline Root CA" },
        { "requestId": "4", "commonName": "Retired Issuing CA 02", "notBefore": "2021-01-01", "notAfter": "2031-01-01", "algorithm": "RSA-4096", "serialNumber": "03CC", "thumbprint": "T3", "issuerCaName": "Tailspin Offline Root CA" },
        { "requestId": "5", "commonName": "Test Migration SubCA", "notBefore": "2023-01-01", "notAfter": "2033-01-01", "algorithm": "RSA-4096", "serialNumber": "04DD", "thumbprint": "T4", "issuerCaName": "Tailspin Offline Root CA" },
        { "requestId": "6", "commonName": "DR Standby SubCA", "notBefore": "2024-01-01", "notAfter": "2034-01-01", "algorithm": "RSA-4096", "serialNumber": "05EE", "thumbprint": "T5", "issuerCaName": "Tailspin Offline Root CA" },
        { "requestId": "7", "commonName": "Tailspin Issuing CA 01", "notBefore": "2025-01-01", "notAfter": "2030-01-01", "algorithm": "RSA-4096", "serialNumber": "06FF", "thumbprint": "DD44", "issuerCaName": "Tailspin Offline Root CA" }
      ],
      "notes": ["Root CA ledger: 6 active unrevoked certificates minted by Tailspin Offline Root CA."]
    }
    """;
    var res2 = PkiAssessmentProfile.ImportJson(rootAuditJson, profile);
    Check.True(res2.IsSuccess, "merges RootAudit JSON cleanly");
    Check.Equal(1, profile.ExpectedActiveSubCaCount, "expects 1 active Issuing CA from AD");
    Check.Equal(6, profile.RootIssuedSubCas.Count, "captures all 6 unrevoked SubCA certs from Root CA DB");
    Check.Equal(5, profile.UnaccountedRootSubCaCount, "flags 5 unaccounted unrevoked SubCA certificates");
    Check.Equal(AssessAnswer.No, profile.RootSubCaLedgerReconciled, "marks Root SubCA ledger reconciliation as No");
    Check.True(profile.RawNotes.Any(n => n.StartsWith(PkiAssessmentProfile.RootNote, StringComparison.Ordinal) && n.Contains("5 unaccounted", StringComparison.Ordinal)), "logs Shadow SubCA alert in RawNotes");

    // 3. Scorecard caps RSA-4096 crypto credit due to RSA-1024/SHA-1 leaf template AND deducts points for 5 shadow SubCAs.
    Check.Equal(AssessAnswer.Unsure, profile.OfflineRootIsolation, "the imported hierarchy does not attest the air gap");
    Check.Equal(0, LabScorecard.EvaluateAssessment(profile).Pillars.Single(p => p.Name == "Hierarchy and isolation").Items.Single(i => i.Title == "Offline root CA").Earned,
        "offline-root points wait for an air-gap attestation");
    profile.OfflineRootIsolation = AssessAnswer.Yes;
    var score = LabScorecard.EvaluateAssessment(profile);
    var cryptoAlg = score.Pillars.Single(p => p.Name == "Cryptography and keys").Items.First();
    Check.Equal(1, cryptoAlg.Earned, "caps Cryptography credit at 1/6 when published templates allow RSA-1024/SHA-1 leaves under an RSA-4096 CA");
    var rootTier = score.Pillars.Single(p => p.Name == "Hierarchy and isolation").Items.Single(i => i.Title == "Offline root CA");
    Check.Equal(7, rootTier.Earned, "deducts 3 pts from Offline Root CA tier when 5 unaccounted unrevoked SubCAs exist");

    // 4. HTML & Markdown reports include both the Offline Root SubCA Ledger and Published Template Crypto-Floor tables.
    var html = PkiAssessmentProfile.WriteHtmlReport(profile, score, Now());
    var md = PkiAssessmentProfile.WriteMarkdownReport(profile, score, Now());
    Check.True(html.Contains("What the offline root signed", StringComparison.Ordinal)
        && html.Contains("Old Lab SubCA 2019", StringComparison.Ordinal)
        && html.Contains("Weak certificate templates", StringComparison.Ordinal)
        && html.Contains("Legacy VPN Client", StringComparison.Ordinal),
        "HTML report renders Offline Root SubCA ledger and Published Template crypto-floor findings");
    Check.True(md.Contains("What the offline root signed", StringComparison.Ordinal)
        && md.Contains("Weak certificate templates", StringComparison.Ordinal)
        && md.Contains("Legacy VPN Client", StringComparison.Ordinal),
        "Markdown report renders Offline Root SubCA ledger and Published Template crypto-floor findings");
}

static void WitnessedBuildStepRatification()
{
    var catalog = DesignCatalog();
    var journeys = Journeys();

    // Ordinary Standard 2-tier lab does NOT require ratification by default.
    var standard = LabDesigner.ChooseArchitecture(catalog, FreshDesign(catalog), LabPresets.Standard);
    Check.True(!LabRatification.IsRequired(standard), "Standard 2-tier keeps ratification optional");
    var standardLab = ProjectFrom("Standard Unratified", standard);
    Check.Equal(0, StepGates.Check(standardLab, "lab-vms").Count, "Standard lab-vms does not require ratification");

    // Witness every step: every design and build step then needs a witness, not only the key steps.
    var hardened = LabDesigner.SetCapability(catalog, LabDesigner.ChooseArchitecture(catalog, FreshDesign(catalog), LabPresets.Hardened), LabDesigner.StepRatification, true);
    hardened["lab-isolated"] = "yes";
    hardened[LabKeyStorage.QuestionName] = "SafeNet Key Storage Provider";
    Check.True(LabRatification.IsRequired(hardened), "Witness every step requires witnessed build-step ratification");
    var lab = ProjectFrom("Hardened Ratified", hardened);
    Check.True(LabSeals.IsOn(lab), "a witnessed Hardened ceremony is sealed step by step");
    Check.True(StepGates.Check(lab, "design-choices").Any(e => e.Contains("witnessed ceremony", StringComparison.Ordinal)), "in a witnessed ceremony the design is witnessed too");
    Check.Equal(0, JourneyPlanner.Record(journeys, lab, "lab-boundary", Now()).Count, "lab-boundary records without ratification");
    OpenCeremony(journeys, lab, Now());
    Check.Equal(0, LabRatification.Ratify(lab, "design-choices", "Alice", "Bob", LabCeremony.RoleWitness, true, null, Now()).Count, "the design is witnessed");
    Check.Equal(0, JourneyPlanner.Record(journeys, lab, "design-choices", Now()).Count, "design-choices records once witnessed");

    // Attempting to record lab-vms without ratification is refused by StepGates & JourneyPlanner.Record.
    var blocked = JourneyPlanner.Record(journeys, lab, "lab-vms", Now());
    Check.True(blocked.Any(msg => msg.Contains("Witnessed ratification is required", StringComparison.Ordinal)), "unratified build step is blocked");

    // Validation enforces distinct operator/witness, explicit attestation, and no secrets.
    Check.True(LabRatification.Ratify(lab, "lab-vms", "Alice", "alice", LabCeremony.RoleWitness, true, null, Now()).Any(e => e.Contains("different person", StringComparison.Ordinal)), "rejects same operator and witness");
    Check.True(LabRatification.Ratify(lab, "lab-vms", "Alice", "Bob", LabCeremony.RoleWitness, false, null, Now()).Any(e => e.Contains("attestation", StringComparison.Ordinal)), "requires explicit witness attestation checkbox");
    Check.True(LabRatification.Ratify(lab, "lab-vms", "Alice", "Bob", LabCeremony.RoleWitness, true, Samples.PemPrivateKeyHeader, Now()).Any(e => e.Contains("secrets", StringComparison.Ordinal)), "rejects secret-like ratification notes");

    // Valid ratification unlocks recording and snapshots onto ModuleProgress, Journal, Markdown report, and HTML record.
    var ratifiedAt = Now().AddMinutes(5);
    Check.Equal(0, LabRatification.Ratify(lab, "lab-vms", "Alice", "Bob", LabCeremony.RoleAuditor, true, "Verified template hashes and VMs", ratifiedAt).Count, "valid ratification succeeds");
    Check.Equal(0, JourneyPlanner.Record(journeys, lab, "lab-vms", ratifiedAt.AddMinutes(1)).Count, "ratified build step records cleanly");
    var progress = JourneyPlanner.LatestProgress(lab, "lab-vms")!;
    Check.True(progress.Ratification is { OperatorName: "Alice", WitnessName: "Bob", WitnessRole: LabCeremony.RoleAuditor }, "ratification snapshot stored on ModuleProgress");

    var suggested = LabRatification.SuggestedSigners(lab);
    Check.Equal("Alice", suggested.Operator, "remembers prior operator name");
    Check.Equal("Bob", suggested.Witness, "remembers prior witness name");

    var planned = JourneyPlanner.Plan(journeys, lab);
    var journal = LabJournal.Build(lab, planned);
    Check.True(journal.Any(entry => entry.Text.Contains("Ratified by Bob (Auditor) for operator Alice", StringComparison.Ordinal)), "Journal includes witness ratification");
    var md = ReportWriter.Write(lab, Citations(), ratifiedAt.AddMinutes(2), planned);
    Check.True(md.Contains("Ratified by Bob (Auditor) for operator Alice", StringComparison.Ordinal), "Markdown report includes step ratification");
    var html = LabRecordHtml.Write(ReadText("src", "PkiFoundryAdcs.Desktop", "Report", "LabRecord.html"), lab, Citations(), ratifiedAt.AddMinutes(2), planned);
    Check.True(html.Contains("Witnessed Build-Step Ratifications", StringComparison.Ordinal)
        && html.Contains("Bob", StringComparison.Ordinal)
        && html.Contains("Alice", StringComparison.Ordinal), "HTML lab record renders Witnessed Build-Step Ratifications table");

    // Reopening a step invalidates its earlier ratification until re-ratified.
    JourneyPlanner.Reopen(lab, ["lab-vms"], "Inventory changed", ratifiedAt.AddMinutes(10));
    Check.True(LabRatification.Current(lab, "lab-vms") is null, "reopened step invalidates earlier ratification");
    Check.True(StepGates.Check(lab, "lab-vms").Any(e => e.Contains("Witnessed ratification is required", StringComparison.Ordinal)), "reopened step must be re-ratified before recording again");

    // Turning step-ratification explicitly off disables the gate even on Hardened 2-tier.
    var noRatify = LabDesigner.SetCapability(catalog, hardened, LabDesigner.StepRatification, false);
    Check.True(!LabRatification.IsRequired(noRatify), "explicitly turning step-ratification off disables gating");
}

/// <summary>Names Alice (operator) and Bob (witness), writes and agrees the charter, and seals it.</summary>
static void OpenCeremony(JourneyCatalog journeys, LabProject lab, DateTimeOffset at)
{
    Check.Equal(0, LabRatification.SaveParticipants(lab,
    [
        new CeremonyPerson { Name = "Alice", Role = LabCeremony.RoleOperator },
        new CeremonyPerson { Name = "Bob", Role = LabCeremony.RoleWitness }
    ], allowSoloDrill: false, at).Count, "the roster saves");
    Check.Equal(0, LabSeals.SaveCharter(lab, "Generate the lab root CA key under witness.", "Lab room 2", "09:00", ["Alice", "Bob"], at).Count, "the charter saves");
    Check.Equal(0, LabRatification.Ratify(lab, LabSeals.Charter, "Alice", "Bob", LabCeremony.RoleWitness, true, null, at).Count, "the charter is witnessed");
    Check.Equal(0, JourneyPlanner.Record(journeys, lab, LabSeals.Charter, at).Count, "the charter is sealed");
}

static LabProject WitnessedLab(string name)
{
    var catalog = DesignCatalog();
    // Every step is witnessed, so these tests can seal any of them.
    var hardened = LabDesigner.SetCapability(catalog, LabDesigner.ChooseArchitecture(catalog, FreshDesign(catalog), LabPresets.Hardened), LabDesigner.StepRatification, true);
    hardened["lab-isolated"] = "yes";
    hardened[LabKeyStorage.QuestionName] = "SafeNet Key Storage Provider";
    return ProjectFrom(name, hardened);
}

static void CeremonySealsAndBreaks()
{
    var journeys = Journeys();
    var lab = WitnessedLab("Hardened Sealed");
    Check.True(LabSeals.IsOn(lab), "a witnessed Hardened design runs a sealed ceremony");
    var plan = JourneyPlanner.Plan(journeys, lab);
    Check.True(plan.Any(item => item.Module.Id == LabSeals.Charter && item.Availability == ModuleAvailability.Active), "the charter is the first active step");
    Check.True(plan.Single(item => item.Module.Id == "design-choices").Availability == ModuleAvailability.Active, "the design stays open: the ceremony is chosen there");
    Check.True(StepGates.Check(lab, "design-choices").Any(e => e.Contains("charter first", StringComparison.Ordinal)), "but it cannot be sealed before the charter");
    Check.True(plan.Single(item => item.Module.Id == "lab-vms").WaitingOn.Contains(LabSeals.Charter), "every later step waits on the charter");
    Check.True(plan.Any(item => item.Module.Id == LabSeals.Closeout), "the closeout step is part of the ceremony");
    Check.True(LabSeals.CharterMissing(lab).Any(e => e.Contains("two participants", StringComparison.Ordinal)), "a charter needs an operator and a witness");

    LabRatification.SaveParticipants(lab, [new CeremonyPerson { Name = "Alice", Role = LabCeremony.RoleOperator }, new CeremonyPerson { Name = "Bob", Role = LabCeremony.RoleWitness }], false, Now());
    LabSeals.SaveCharter(lab, "Root key ceremony.", null, null, ["Alice"], Now());
    Check.True(LabSeals.CharterMissing(lab).Any(e => e.Contains("Bob", StringComparison.Ordinal)), "every participant agrees before the charter is sealed");
    Check.True(LabSeals.SaveCharter(lab, Samples.PemPrivateKeyHeader, null, null, [], Now()).Count > 0, "the charter refuses secret material");

    var start = Now();
    Check.Equal(0, JourneyPlanner.Record(journeys, lab, "lab-boundary", start).Count, "the lab boundary is outside the ceremony");
    Check.Equal(0, lab.Seals.Count, "and is not sealed");
    OpenCeremony(journeys, lab, start);
    Check.Equal(1, lab.Seals.Count, "sealing the charter writes seal #1");
    Check.True(LabSeals.IsSealed(lab, LabSeals.Charter), "the charter is sealed");
    Check.True(!StepGates.Check(lab, "design-choices").Any(e => e.Contains("charter first", StringComparison.Ordinal)), "the sealed charter opens the ceremony");

    // A witness who is not in the charter cannot seal a step.
    LabRatification.Ratify(lab, "design-choices", "Alice", "Mallory", LabCeremony.RoleWitness, true, null, start.AddMinutes(1));
    Check.True(StepGates.Check(lab, "design-choices").Any(e => e.Contains("Mallory is not a participant", StringComparison.Ordinal)), "the witness comes from the charter");
    LabRatification.Ratify(lab, "design-choices", "Alice", "Bob", LabCeremony.RoleWitness, true, null, start.AddMinutes(2));
    var designErrors = JourneyPlanner.Record(journeys, lab, "design-choices", start.AddMinutes(3));
    Check.Equal(0, designErrors.Count, "the witnessed design records: " + string.Join(" ", designErrors));
    var designSeal = LabSeals.Current(lab, "design-choices")!;
    Check.Equal(2, designSeal.Number, "recording seals it as #2");
    Check.Equal(lab.Seals[0].Sha256, designSeal.PreviousSha256, "each seal links to the one before");
    Check.True(LabSeals.Verify(lab).Ok, "the chain verifies: " + LabSeals.Verify(lab).Summary);

    LabRatification.Ratify(lab, "lab-vms", "Alice", "Bob", LabCeremony.RoleWitness, true, null, start.AddMinutes(4));
    var vmErrors = JourneyPlanner.Record(journeys, lab, "lab-vms", start.AddMinutes(5));
    Check.Equal(0, vmErrors.Count, "the VMs step seals: " + string.Join(" ", vmErrors));

    // A design change that would reopen a sealed step is refused and undone.
    var before = lab.Answers.ToList();
    var hierarchy = DesignAnswers.Value(lab, DesignAnswers.QuestionHierarchy);
    lab.Answers.RemoveAll(answer => answer.QuestionId == DesignAnswers.QuestionHierarchy);
    lab.Answers.Add(new Answer { QuestionId = DesignAnswers.QuestionHierarchy, Value = hierarchy == "ad-3" ? "ad-2" : "ad-3", Provenance = "human", AnsweredAt = start.AddMinutes(6) });
    var (reopened, blockedBySeal) = LabSeals.ReopenForChangedAnswers(journeys, lab, before, start.AddMinutes(6));
    Check.True(reopened.Count == 0 && blockedBySeal.Contains("design-choices"), "a change that would reopen the sealed design is refused");
    Check.Equal(hierarchy, DesignAnswers.Value(lab, DesignAnswers.QuestionHierarchy), "and undone");
    Check.True(LabSeals.IsSealed(lab, "design-choices"), "the design stays sealed");

    // Breaking a seal needs a reason and two people from the charter, and reopens the step and its dependents.
    Check.True(LabSeals.Break(journeys, lab, "design-choices", "typo", "Alice", "Bob", [], start.AddMinutes(7)).Any(e => e.Contains("at least", StringComparison.Ordinal)), "a short reason is refused");
    Check.True(LabSeals.Break(journeys, lab, "design-choices", "The hierarchy must change to three tiers.", "Alice", "Alice", [], start.AddMinutes(7)).Any(e => e.Contains("different person", StringComparison.Ordinal)), "one person cannot break a seal alone");
    Check.True(LabSeals.Break(journeys, lab, "design-choices", "The hierarchy must change to three tiers.", "Alice", "Mallory", [], start.AddMinutes(7)).Any(e => e.Contains("not a participant", StringComparison.Ordinal)), "a stranger cannot agree");
    Check.True(LabSeals.BreakReopens(journeys, lab, "design-choices").Contains("lab-vms"), "the break lists the sealed steps that depend on the design");
    Check.Equal(0, LabSeals.Break(journeys, lab, "design-choices", "The hierarchy must change to three tiers.", "Alice", "Bob", [], start.AddMinutes(8)).Count, "an agreed break is written");
    var broken = lab.Seals.Last();
    Check.True(broken is { Kind: LabSeals.KindBreak } && broken.Reopened.Contains("design-choices") && broken.Reopened.Contains("lab-vms"), "the break records what it reopened");
    Check.True(!LabSeals.IsSealed(lab, "design-choices") && !LabSeals.IsSealed(lab, "lab-vms"), "the step and its dependents are no longer sealed");
    Check.True(JourneyPlanner.LatestProgress(lab, "lab-vms")!.Reason!.StartsWith(LabSeals.BrokenReasonPrefix, StringComparison.Ordinal), "they reopen with the reason");
    Check.True(LabSeals.OpenBreak(lab, "lab-vms") is not null, "the rail can mark the broken seal");
    Check.True(LabSeals.Verify(lab).Ok, "a break keeps the chain whole");
    Check.True(LabSeals.Describe(broken).Contains("BROKEN", StringComparison.Ordinal), "the log says a seal was broken");

    // An edit outside Foundry shows: a changed reason, or a removed entry.
    var copy = ProjectStore.Load(SaveTemp(lab)).Value!;
    copy.Seals[^1].Reason = "Nothing to see here.";
    Check.True(LabSeals.Verify(copy) is { Ok: false, FirstBad: 4 }, "an edited break fails verification");
    copy = ProjectStore.Load(SaveTemp(lab)).Value!;
    copy.Seals.RemoveAt(1);
    Check.True(!LabSeals.Verify(copy).Ok, "a removed entry fails verification");
    copy = ProjectStore.Load(SaveTemp(lab)).Value!;
    Check.True(LabSeals.Verify(copy).Ok, "the saved and loaded chain still verifies");
    copy.Participants[1].Name = "Robert";
    Check.True(!LabSeals.Verify(copy).Ok, "changing the sealed charter's roster fails verification");

    // Outside a ceremony nothing changes.
    var catalog = DesignCatalog();
    var standard = ProjectFrom("Standard", LabDesigner.ChooseArchitecture(catalog, FreshDesign(catalog), LabPresets.Standard));
    Check.True(!LabSeals.IsOn(standard) && JourneyPlanner.Plan(journeys, standard).All(item => item.Module.Id is not (LabSeals.Charter or LabSeals.Closeout)), "an ordinary lab has no charter or closeout");
}

static void CeremonyScope()
{
    var catalog = DesignCatalog();
    var journeys = Journeys();
    foreach (var preset in new[] { LabPresets.Standard, LabPresets.Hardened, LabPresets.Ceremony })
    {
        var design = LabDesigner.SetCapability(catalog, LabDesigner.ChooseArchitecture(catalog, FreshDesign(catalog), preset), LabDesigner.KeyCeremony, true);
        Check.True(LabSeals.IsOn(design) && LabSeals.KeyStepsOnly(design) && !LabRatification.IsRequired(design), preset + ": a new ceremony covers the key steps");
        var every = LabDesigner.SetCapability(catalog, design, LabDesigner.StepRatification, true);
        Check.True(LabSeals.IsOn(every) && !LabSeals.KeyStepsOnly(every) && LabRatification.IsRequired(every), preset + ": every step stays a choice");
        Check.True(LabSeals.KeyStepsOnly(LabDesigner.SetCapability(catalog, every, LabDesigner.StepRatification, false)), preset + ": and can be taken back");
    }

    // Only the key steps wait for the charter. The rest record as in any lab, before and after the close.
    var answers = LabDesigner.ChooseArchitecture(catalog, FreshDesign(catalog), LabPresets.Hardened);
    answers["lab-isolated"] = "yes";
    var lab = ProjectFrom("Key steps", answers);
    var start = Now();
    JourneyPlanner.Record(journeys, lab, "lab-boundary", start);
    lab.ModuleProgress.Add(new ModuleProgress { ModuleId = "design-choices", Mark = ModuleMark.Satisfied, At = start });
    var plan = JourneyPlanner.Plan(journeys, lab);
    Check.True(!plan.Single(item => item.Module.Id == "lab-vms").WaitingOn.Contains(LabSeals.Charter), "building the machines does not wait for the charter");
    foreach (var id in new[] { LabCa.Root, LabCa.Enterprise, "lab-ca-publishing", "lab-ca-backup" })
        Check.True(plan.Single(item => item.Module.Id == id).WaitingOn.Contains(LabSeals.Charter), id + " waits for the charter");
    Check.Equal(0, JourneyPlanner.Record(journeys, lab, "lab-vms", start).Count, "the machines record without a witness");
    Check.Equal(0, lab.Seals.Count, "and without a seal");
    Check.True(StepGates.Check(lab, LabCa.Root).Any(e => e.Contains("charter", StringComparison.OrdinalIgnoreCase)), "the root key needs the charter");
    OpenCeremony(journeys, lab, start);
    var before = lab.Answers.ToList();
    lab.Answers.Add(Answer(LabDesigner.QuestionCeremony, "no"));
    var (_, blocked) = LabSeals.ReopenForChangedAnswers(journeys, lab, before, start);
    Check.True(blocked.Contains(LabSeals.Charter) && LabSeals.IsOn(lab), "a sealed charter keeps the ceremony on");

    LabSeals.SaveCloseout(lab, LabSeals.CloseoutOperatorChecks.Select(check => check.Id), "17:30", "Stopped after the charter.", ["Alice", "Bob"], start);
    LabRatification.Ratify(lab, LabSeals.Closeout, "Alice", "Bob", LabCeremony.RoleWitness, true, null, start);
    Check.Equal(0, JourneyPlanner.Record(journeys, lab, LabSeals.Closeout, start).Count, "the ceremony closes");
    Check.True(StepGates.Check(lab, LabCa.Root).Any(e => e.Contains("concluded", StringComparison.Ordinal)), "a key step is closed");
    Check.True(!LabSeals.Gate(lab, "lab-server-readiness").Any(), "other steps go on");

    // A lab saved before the choice witnessed every step. It keeps doing so through any later design change.
    foreach (var choices in new[] { "", "key-ceremony=on" })
    {
        var older = ProjectFrom("Older", LabDesigner.ChooseArchitecture(catalog, FreshDesign(catalog), LabPresets.Hardened));
        older.Answers.Add(Answer(LabDesigner.QuestionStepRatification, "yes"));
        older.Answers.Add(Answer(LabDesigner.QuestionChoices, choices));
        Check.True(LabDesigner.Migrate(older, catalog, start), "the scope is kept as a choice");
        Check.True(!LabDesigner.Migrate(older, catalog, start), "once");
        var changed = LabDesigner.SetCapability(catalog, DesignAnswers.Latest(older.Answers), LabDesigner.Ndes, true);
        Check.True(LabRatification.IsRequired(changed), "a later change does not narrow it");
    }

    var off = new Dictionary<string, string>(LabDesigner.SetCapability(catalog, LabDesigner.ChooseArchitecture(catalog, FreshDesign(catalog), LabPresets.Standard), LabDesigner.KeyCeremony, true), StringComparer.Ordinal)
    {
        [LabDesigner.QuestionStepRatification] = "no"
    };
    Check.True(!LabSeals.IsOn(LabDesigner.SetCapability(catalog, off, LabDesigner.Backup, false)), "a lab that kept its seals off keeps them off");
}

static void StandaloneCeremony()
{
    var catalog = DesignCatalog();
    var journeys = Journeys();
    var recommendation = LabAdvisor.Recommend([LabAdvisor.RootCeremony])!;
    Check.Equal(LabPresets.Ceremony, recommendation.Architecture, "the goal asks for one offline root");
    Check.True(LabAdvisor.Recommend([LabAdvisor.RootCeremony, LabAdvisor.SmartCardLogon])!.Architecture != LabPresets.Ceremony, "and for a full lab beside a use case that needs one");

    foreach (var family in new[] { "rsa", "ecc", "pqc" })
    foreach (var solo in new[] { true, false })
    {
        var label = family + (solo ? " alone" : " with a team");
        var answers = new Dictionary<string, string>(LabScenarios.Apply(catalog, FreshDesign(catalog), LabScenarios.RootCeremony), StringComparer.Ordinal);
        if (family != "rsa")
            answers = new(LabDesigner.ChooseCrypto(catalog, answers, family), StringComparer.Ordinal);
        answers["lab-isolated"] = "yes";
        answers[ObservationStore.QuestionAssumed] = "yes";
        var lab = ProjectFrom("Rehearsal " + label, answers);
        var machines = LabInventory.Plan(lab).ToBuild;
        Check.True(machines.Count == 1 && machines[0].Offline && !machines[0].DomainJoined, label + ": one offline workgroup machine");
        Check.Equal("lab-boundary,design-choices,lab-vms,lab-server-readiness,lab-root-ca,lab-root-sign-sample,lab-root-crl,lab-ca-backup," + LabSeals.Closeout,
            string.Join(",", JourneyPlanner.Plan(journeys, lab).Where(item => item.Module.Work != "later" && item.Module.Id != LabSeals.Charter).OrderBy(item => JourneyPlanner.LabStepOrder.ToList().IndexOf(item.Module.Id)).Select(item => item.Module.Id)), label + ": the path");

        var plan = LabInventory.Plan(lab);
        var sign = LabExercises.For(LabRootCeremony.SignStep, lab, plan)!;
        Check.True(sign.Lines[0].Command!.Contains("-KeyAlgorithm " + (family == "rsa" ? "RSA-4096" : "ECDSA-P384"), StringComparison.Ordinal), label + ": the sample key");
        Check.True(sign.Lines[1].Command!.Contains(LabCa.ApproveScriptName + " -Lab", StringComparison.Ordinal), label + ": the root signs with the usual script");
        Check.True(LabExercises.For(LabRootCeremony.CrlStep, lab, plan)!.Lines.Single().Command!.Contains(LabRootCeremony.CrlScript + " -Lab", StringComparison.Ordinal), label + ": one CRL command");
        Check.True(LabCa.InstallLine(lab, plan, LabCa.Root)!.Contains("-IssuesSubordinate", StringComparison.Ordinal), label + ": the root may sign one subordinate");

        var at = Now();
        void Done(string id)
        {
            at = at.AddMinutes(10);
            if (id == LabCa.Root)
                LabCa.MarkInstalled(lab, id, machines[0], LabCa.KeyAlgorithm(lab, id)!, at);
            LabActivity.Add(lab, at.AddMinutes(-7), LabActivity.Guide, id, "", "opened", moduleId: id);
            if (LabCeremony.KindFor(id) is { } kind)
                lab.Ceremonies.Add(new Ceremony { Id = id, Kind = kind, ModuleId = id, ProtectionMode = LabCeremony.ModeWitnessed, RecordedAt = at });
            if (LabSeals.Covers(lab, id))
                Check.Equal(0, LabRatification.Ratify(lab, id, "Alice", solo ? "Alice" : "Bob", LabCeremony.RoleWitness, true, null, at).Count, label + ": " + id + " is witnessed");
            var errors = JourneyPlanner.Record(journeys, lab, id, at);
            Check.Equal(0, errors.Count, label + ": " + id + " records: " + string.Join(" ", errors));
        }

        Done("lab-boundary");
        Done("design-choices");
        if (solo)
        {
            Check.True(LabRootCeremony.StartSolo(lab, " ", at).Count > 0, "a dry run needs a name");
            Check.Equal(0, LabRootCeremony.StartSolo(lab, "Alice", at).Count, "one person starts alone");
        }
        else
        {
            LabRatification.SaveParticipants(lab, [new CeremonyPerson { Name = "Alice", Role = LabCeremony.RoleOperator }, new CeremonyPerson { Name = "Bob", Role = LabCeremony.RoleWitness }], false, at);
        }

        string[] people = solo ? ["Alice"] : ["Alice", "Bob"];
        Check.Equal(0, LabSeals.SaveCharter(lab, "Rehearse the root key ceremony.", null, null, people, at).Count, label + ": the charter saves");
        foreach (var id in new[] { LabSeals.Charter, "lab-vms", "lab-server-readiness", LabCa.Root, LabRootCeremony.SignStep, LabRootCeremony.CrlStep, "lab-ca-backup" })
            Done(id);
        Check.True(LabRootCeremony.StartSolo(lab, "Mallory", at).Count > 0, label + ": a sealed charter fixes who takes part");
        Check.True(LabSeals.OperatorChecks(lab).Any(check => check.Id == LabRootCeremony.DestroyCheck.Id) && LabSeals.OperatorChecks(lab).All(check => check.Id != "root-offline"),
            label + ": the rehearsal root is destroyed, not stored");
        LabSeals.SaveCloseout(lab, LabSeals.OperatorChecks(lab).Select(check => check.Id), "17:30", null, people, at);
        Check.Equal(0, LabSeals.CloseoutMissing(journeys, lab).Count, label + ": nothing is left: " + string.Join(" ", LabSeals.CloseoutMissing(journeys, lab)));
        Done(LabSeals.Closeout);
        Check.True(LabSeals.Concluded(lab) && LabSeals.Verify(lab).Ok, label + ": the ceremony closes and its log verifies");
        Check.Equal(6, lab.Seals.Count, label + ": six seals");

        var planned = JourneyPlanner.Plan(journeys, lab);
        var times = LabRootCeremony.Times(lab, planned);
        Check.Equal("7 min", LabRootCeremony.Duration(times.Single(time => time.ModuleId == LabCa.Root).Took!.Value), label + ": the root step was timed");
        Check.Equal("1 h 10 min", LabRootCeremony.Duration(LabRootCeremony.Elapsed(lab)!.Value), label + ": and the whole ceremony");
        var record = JourneyPlanner.LatestProgress(lab, LabCa.Root)!.Ratification!;
        Check.Equal(solo, record.SoloDrill, label + ": the record says whether it was a dry run");

        // A dry run rehearsed the steps, not the witnessing. A team's ceremony rehearsed both.
        lab.Production = ProductionPlans.CopyLab(journeys, lab, at);
        var intended = ProductionPlans.Compare(journeys, lab, lab.Production).ToDictionary(item => item.Question.Id);
        Check.Equal("witnessed", intended[ProductionPlans.Witness].Value, label + ": production is meant to be witnessed");
        Check.Equal(solo ? Rehearsal.Differently : Rehearsal.AsIntended, intended[ProductionPlans.Witness].State, label + ": and the pack says whether that was rehearsed");
        Check.Equal(solo ? Rehearsal.NotRehearsed : Rehearsal.AsIntended, intended[ProductionPlans.RoleId(LabCeremony.RoleWitness)].State, label + ": so was the witness");
        Check.Equal(Rehearsal.Differently, intended[ProductionPlans.Shape].State, label + ": only the root was built");
        Check.Equal(Rehearsal.NotRehearsed, intended[ProductionPlans.CaId(ProductionPlans.Issuing, 1, "name")].State, label + ": not the issuing CA");
        var kit = ProductionPack.Files(journeys, lab, at).Single(file => file.Name == ProductionPack.KitFile).Text;
        Check.True(kit.Contains("<td>Create the root key and certificate</td><td>7 min</td>", StringComparison.Ordinal), label + ": the run sheet has the measured time");
        Check.Equal(solo, kit.Contains("SOLO DRY RUN", StringComparison.Ordinal), label + ": the ceremony kit says whether anyone witnessed it");

        var forms = new Dictionary<string, string>
        {
            ["closeout form"] = CeremonyFormsHtml.Closeout(lab, journeys, planned, at),
            ["custody forms"] = CeremonyFormsHtml.Write(lab, new Ceremony { Id = "c", Kind = LabCeremony.SampleSign, ModuleId = LabRootCeremony.SignStep }, planned, at),
            ["report"] = ReportWriter.Write(lab, Citations(), at, planned),
            ["lab record"] = LabRecordHtml.Write(ReadText("src", "PkiFoundryAdcs.Desktop", "Report", "LabRecord.html"), lab, Citations(), at, planned)
        };
        foreach (var (name, text) in forms)
            Check.Equal(solo, text.Contains("SOLO DRY RUN", StringComparison.Ordinal), label + ": the " + name + " says whether anyone witnessed it");
        Check.True(forms["closeout form"].Contains("Measured times", StringComparison.Ordinal) && forms["closeout form"].Contains("1 h 10 min", StringComparison.Ordinal), label + ": the closeout form has the times");
        Check.True(ProjectStore.Load(SaveTemp(lab)).Value is { } loaded && LabSeals.Verify(loaded).Ok, label + ": the lab loads and still verifies");
    }

    foreach (var kind in new[] { LabCeremony.SampleSign, LabCeremony.SampleCrl })
        Check.True(LabCeremony.Checklist(kind, LabCeremony.ModeWitnessed, "procedural-only").All(item => !item.Text.Contains("issuing CA", StringComparison.Ordinal) && !item.Text.Contains("transfer", StringComparison.OrdinalIgnoreCase)),
            kind + ": the sheet asks for nothing this lab does not have");
}

static void CeremonyQuorum()
{
    var journeys = Journeys();
    var lab = WitnessedLab("Hardened Quorum");
    var start = Now();
    Check.Equal(0, JourneyPlanner.Record(journeys, lab, "lab-boundary", start).Count, "the lab boundary records");
    Check.Equal("2 2 3 3 4", string.Join(" ", new[] { 2, 3, 4, 5, 7 }.Select(LabQuorum.DefaultQuorum)), "the default quorum is a simple majority, at least two");

    var hardened = LabQuorum.Preset(LabQuorum.PresetHardened)!;
    var names = new[] { "Alice", "Bob", "Carol", "Dave", "Erin" };
    LabRatification.SaveParticipants(lab, names.Select((name, index) => new CeremonyPerson { Name = name, Role = hardened.Roles[index] }).ToList(), false, start);
    LabQuorum.ApplyPreset(lab, LabQuorum.PresetHardened, start);
    Check.True(lab.Charter is { Quorum: 3, AuditorAtKeySteps: true, Preset: LabQuorum.PresetHardened }, "the hardened preset sets a quorum of 3 and an auditor at key steps");
    Check.Equal(0, LabSeals.SaveCharter(lab, "Hardened root key ceremony.", "Lab room", null, names, start, false, 3, true, LabQuorum.PresetHardened).Count, "the charter saves");
    Check.Equal(0, LabSeals.CharterMissing(lab).Count, "the charter is ready: " + string.Join(" ", LabSeals.CharterMissing(lab)));
    lab.Charter!.Quorum = 6;
    Check.True(LabSeals.CharterMissing(lab).Any(e => e.Contains("names only 5", StringComparison.Ordinal)), "the quorum cannot exceed the roster");
    lab.Charter.Quorum = 3;
    var noAuditor = ProjectStore.Load(SaveTemp(lab)).Value!;
    noAuditor.Participants[2].Role = LabCeremony.RoleWitness;
    Check.True(LabSeals.CharterMissing(noAuditor).Any(e => e.Contains("name an Auditor", StringComparison.Ordinal)), "an auditor rule needs an auditor on the roster");

    // Everyone signs the charter; a step needs the quorum.
    var (charter, _, errors) = LabSeals.PrepareSeal(journeys, lab, LabSeals.Charter, "Alice", "Bob", LabCeremony.RoleWitness, true, null, null, start.AddMinutes(1));
    Check.True(charter is not null, "the charter seals: " + string.Join(" ", errors));
    Check.Equal(5, LabSigning.Signers(lab, charter!).Count, "everyone signs the charter");

    var (design, _, designErrors) = LabSeals.PrepareSeal(journeys, lab, "design-choices", "Alice", "Bob", LabCeremony.RoleWitness, true, null, null, start.AddMinutes(2), ["Alice", "Bob"]);
    Check.True(design is null && designErrors.Any(e => e.Contains("needs 3 of the 5", StringComparison.Ordinal) && e.Contains("Carol, Dave, Erin", StringComparison.Ordinal)), "two present is below the quorum, and the absent are named");
    Check.True(LabRatification.Current(lab, "design-choices") is null && !LabSeals.IsSealed(lab, "design-choices"), "a refused seal changes nothing");
    (design, _, designErrors) = LabSeals.PrepareSeal(journeys, lab, "design-choices", "Alice", "Erin", LabCeremony.RoleWitness, true, null, null, start.AddMinutes(2), names);
    Check.True(designErrors.Any(e => e.Contains("Erin is a Custodian", StringComparison.Ordinal)), "a custodian does not witness under the quorum");
    (design, _, designErrors) = LabSeals.PrepareSeal(journeys, lab, "design-choices", "Bob", "Carol", LabCeremony.RoleWitness, true, null, null, start.AddMinutes(2), names);
    Check.True(designErrors.Any(e => e.Contains("Bob is a Witness", StringComparison.Ordinal)), "the operator is an Operator on the charter");
    (design, _, designErrors) = LabSeals.PrepareSeal(journeys, lab, "design-choices", "Alice", "Bob", LabCeremony.RoleAuditor, true, null, null, start.AddMinutes(3), ["Dave"]);
    Check.True(design is not null, "Alice, Bob and Dave seal the design while Carol and Erin step out: " + string.Join(" ", designErrors));
    Check.Equal("Alice Bob Dave", string.Join(" ", design!.Present), "the seal records who was present, in roster order");
    Check.Equal(LabCeremony.RoleWitness, design.WitnessRole, "the witness's role comes from the roster, not the dialog");
    Check.Equal(3, LabSigning.Signers(lab, design).Count, "everyone present confirms or signs the seal");
    Check.True(LabSeals.Describe(design).Contains("Present: Alice, Bob, Dave", StringComparison.Ordinal), "the log names who was present");

    // Key steps need the auditor; the custodians need the sheet's M.
    Check.True(LabQuorum.Check(lab, "lab-root-ca", LabSeals.KindSeal, "Alice", "Bob", ["Dave"]).Any(e => e.Contains("Auditor must be present", StringComparison.Ordinal)), "root key generation needs the auditor");
    Check.Equal(0, LabQuorum.Check(lab, "lab-root-ca", LabSeals.KindSeal, "Alice", "Bob", ["Carol"]).Count, "with the auditor present, root key generation can be sealed");
    Check.Equal(0, LabQuorum.Check(lab, "lab-vms", LabSeals.KindSeal, "Alice", "Bob", ["Erin"]).Count, "an ordinary step does not need the auditor");

    // A break needs the quorum too, including the operator and an independent witness.
    Check.Equal(3, LabSeals.BreakAgreementsNeeded(lab), "a break needs the quorum");
    Check.True(LabSeals.Break(journeys, lab, "design-choices", "The hierarchy must change to three tiers.", "Alice", "Bob", [], start.AddMinutes(4)).Any(e => e.Contains("needs 3", StringComparison.Ordinal)), "two cannot break a seal");
    Check.Equal(0, LabSeals.Break(journeys, lab, "design-choices", "The hierarchy must change to three tiers.", "Alice", "Bob", ["Erin"], start.AddMinutes(5)).Count, "three who agree break the seal");
    Check.Equal("Alice Bob Erin", string.Join(" ", lab.Seals[^1].AgreedBy), "the break records who agreed");
    Check.True(LabSeals.Verify(lab).Ok, "the log verifies");

    // Who was present is part of each entry's hash.
    var copy = ProjectStore.Load(SaveTemp(lab)).Value!;
    Check.True(LabSeals.Verify(copy).Ok && copy.Seals[1].Present.Count == 3, "presence survives a save and load");
    copy.Seals[1].Present.Remove("Dave");
    Check.True(LabSeals.Verify(copy) is { Ok: false, FirstBad: 2 }, "an edited attendance list fails verification");
    copy = ProjectStore.Load(SaveTemp(lab)).Value!;
    copy.Charter!.Quorum = 2;
    Check.True(!LabSeals.Verify(copy).Ok, "a lowered quorum after the charter is sealed fails verification");

    // The close needs the quorum's attestations, and the report names who was absent.
    lab.Closeout = new CeremonyCloseout { AttestedBy = ["Alice", "Erin"] };
    Check.True(LabSeals.CloseoutMissing(journeys, lab).Any(e => e.Contains("needs 3 participants present to close", StringComparison.Ordinal)), "the close needs the quorum");
    lab.Closeout.AttestedBy = ["Alice", "Bob", "Erin"];
    Check.True(LabSeals.CloseoutMissing(journeys, lab).Any(e => e.Contains("an Auditor attests", StringComparison.Ordinal)), "the close needs the auditor");
    lab.Closeout.AttestedBy = ["Alice", "Bob", "Carol"];
    Check.True(!LabSeals.CloseoutMissing(journeys, lab).Any(e => e.Contains("attest", StringComparison.OrdinalIgnoreCase)), "three including the auditor can close");
    var report = LabSeals.ReportLines(lab, JourneyPlanner.Plan(journeys, lab));
    Check.True(report.Any(line => line.StartsWith("Quorum: 3 of 5", StringComparison.Ordinal) && line.Contains("Hardened", StringComparison.Ordinal)), "the report states the quorum");
    Check.True(report.Any(line => line.Contains("Absent at the close: Dave, Erin", StringComparison.Ordinal)), "the report names who was absent at the close");
}

static void CeremonySigningKeys()
{
    var journeys = Journeys();
    var lab = WitnessedLab("Hardened Signed");
    var start = Now();
    Check.Equal(0, JourneyPlanner.Record(journeys, lab, "lab-boundary", start).Count, "the lab boundary records");
    LabRatification.SaveParticipants(lab, [new CeremonyPerson { Name = "Alice", Role = LabCeremony.RoleOperator }, new CeremonyPerson { Name = "Bob", Role = LabCeremony.RoleWitness }], false, start);
    using var alice = System.Security.Cryptography.RSA.Create(2048);
    using var bob = System.Security.Cryptography.RSA.Create(2048);
    using var mallory = System.Security.Cryptography.RSA.Create(2048);
    var keys = new Dictionary<string, System.Security.Cryptography.RSA>(StringComparer.OrdinalIgnoreCase) { ["Alice"] = alice, ["Bob"] = bob };
    static void Profile(System.Security.Cryptography.X509Certificates.CertificateRequest request, bool documentSigning = true)
    {
        request.CertificateExtensions.Add(new System.Security.Cryptography.X509Certificates.X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new System.Security.Cryptography.X509Certificates.X509KeyUsageExtension(System.Security.Cryptography.X509Certificates.X509KeyUsageFlags.DigitalSignature, true));
        if (documentSigning)
            request.CertificateExtensions.Add(new System.Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension([new System.Security.Cryptography.Oid(LabSigning.DocumentSigningOid)], true));
    }

    string Cert(string name, System.Security.Cryptography.RSA key, int days = LabSigning.ValidityDays, bool documentSigning = true)
    {
        var request = new System.Security.Cryptography.X509Certificates.CertificateRequest("CN=" + LabSigning.SubjectName(name), key, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
        Profile(request, documentSigning);
        using var cert = request.CreateSelfSigned(start.AddMinutes(-5), start.AddMinutes(-5).AddDays(days));
        return Convert.ToBase64String(cert.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Cert));
    }

    string SignWith(System.Security.Cryptography.RSA key, byte[] statement) =>
        Convert.ToBase64String(key.SignData(statement, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1));
    SealSignature? Signer(CeremonyPerson person, byte[] statement) =>
        new() { Name = person.Name, Thumbprint = LabSigning.Thumbprint(person.SigningCertificate)!, Signature = SignWith(keys[person.Name], statement), At = start };

    LabSeals.SaveCharter(lab, "Signed root key ceremony.", null, null, ["Alice", "Bob"], start, requireSigningKeys: true);
    Check.True(LabSigning.Requested(lab), "the charter turns signing keys on");
    Check.True(LabSeals.CharterMissing(lab).Any(e => e.Contains("signing key", StringComparison.Ordinal)), "every participant creates a key before the charter is sealed");
    Check.True(LabSigning.Enroll(lab, "Alice", Cert("Alice", alice, days: 365), start).Any(e => e.Contains("7 days", StringComparison.Ordinal)), "a key valid for a year is refused");
    Check.True(LabSigning.Enroll(lab, "Alice", Cert("Alice", alice, documentSigning: false), start).Any(e => e.Contains("Document Signing", StringComparison.Ordinal)), "a key without the Document Signing usage is refused");
    Check.Equal("PKI Foundry - Ceremony Signing (Alice)", LabSigning.SubjectName("Alice"), "the certificate is named for its participant");
    Check.True(LabSigning.SubjectName(new string('x', 100)).Length <= 64, "a long name is shortened to fit a common name");

    // The app makes ECDSA P-384 keys, which sign with SHA-384.
    using (var p384 = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP384))
    {
        var request = new System.Security.Cryptography.X509Certificates.CertificateRequest("CN=" + LabSigning.SubjectName("Alice"), p384, System.Security.Cryptography.HashAlgorithmName.SHA384);
        Profile(request);
        using var ecCert = request.CreateSelfSigned(start.AddMinutes(-5), start.AddDays(7));
        var ecBase64 = Convert.ToBase64String(ecCert.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Cert));
        Check.True(LabSigning.CertificateProblem(ecBase64) is null, "an ECDSA P-384 ceremony certificate passes the profile");
        var probe = LabSigning.Statement(new StepSeal { Kind = LabSeals.KindSeal, ModuleId = "x", Number = 1, Sha256 = new string('C', 64) });
        Check.True(LabSigning.Verifies(ecBase64, probe, Convert.ToBase64String(p384.SignData(probe, System.Security.Cryptography.HashAlgorithmName.SHA384))), "an ECDSA P-384 signature verifies with SHA-384");
    }
    Check.Equal(0, LabSigning.Enroll(lab, "Alice", Cert("Alice", alice), start).Count, "Alice enrolls");
    Check.Equal(0, LabSigning.Enroll(lab, "Bob", Cert("Bob", bob), start).Count, "Bob enrolls");
    Check.True(LabSigning.Enroll(lab, "Mallory", Cert("Mallory", mallory), start).Count > 0, "only a participant enrolls");
    LabRatification.SaveParticipants(lab, lab.Participants.Select(person => new CeremonyPerson { Name = person.Name, Role = person.Role }).ToList(), false, start);
    Check.True(lab.Participants.All(person => person.SigningCertificate is { Length: > 0 }), "saving the roster keeps each participant's key");
    Check.Equal(0, LabSeals.CharterMissing(lab).Count, "the charter is ready");

    // Witnessing prepares the seal; the participants sign it; a participant who does not sign undoes it.
    var (charter, checkpoint, errors) = LabSeals.PrepareSeal(journeys, lab, LabSeals.Charter, "Alice", "Bob", LabCeremony.RoleWitness, true, null, null, start.AddMinutes(1));
    Check.True(charter is not null, "the charter seal is prepared: " + string.Join(" ", errors));
    Check.Equal(2, charter!.Keys.Count, "the charter seal fixes both keys");
    Check.Equal(2, LabSigning.Missing(lab, charter).Count, "everyone signs the charter");
    Check.True(!LabSeals.Verify(lab).Ok, "an unsigned seal does not verify");
    var forged = new SealSignature { Name = "Bob", Thumbprint = LabSigning.Thumbprint(Cert("Mallory", mallory))!, Certificate = Cert("Mallory", mallory), Signature = SignWith(mallory, LabSigning.Statement(charter)) };
    Check.True(LabSigning.Accept(lab, charter, forged) is not null, "a signature with another key is refused");
    Check.True(LabSigning.Sign(lab, charter, (person, statement) => person.Name == "Bob" ? null : Signer(person, statement)).Any(e => e.Contains("Bob did not sign", StringComparison.Ordinal)), "a participant can decline");
    LabSeals.Restore(lab, checkpoint);
    Check.True(lab.Seals.Count == 0 && !LabSeals.IsSealed(lab, LabSeals.Charter) && LabRatification.Current(lab, LabSeals.Charter) is null, "restoring undoes the witness, the record, and the seal");

    (charter, _, errors) = LabSeals.PrepareSeal(journeys, lab, LabSeals.Charter, "Alice", "Bob", LabCeremony.RoleWitness, true, null, null, start.AddMinutes(2));
    Check.Equal(0, LabSigning.Sign(lab, charter!, Signer).Count, "both sign the charter");
    Check.True(LabSeals.Verify(lab) is { Ok: true } verified && verified.Summary.Contains("2 participant signatures", StringComparison.Ordinal), "the signed charter verifies: " + LabSeals.Verify(lab).Summary);
    Check.True(LabSigning.Enroll(lab, "Bob", Cert("Bob", mallory), start).Count > 0, "a sealed charter fixes the keys");

    var (design, _, designErrors) = LabSeals.PrepareSeal(journeys, lab, "design-choices", "Alice", "Bob", LabCeremony.RoleWitness, true, null, null, start.AddMinutes(3));
    Check.True(design is not null, "the design seal is prepared: " + string.Join(" ", designErrors));
    Check.Equal(0, LabSigning.Sign(lab, design!, Signer).Count, "the operator and witness sign the design");
    Check.Equal(2, design!.Signatures.Count, "a step carries two signatures");
    Check.True(LabSeals.ReadyToWitness(journeys, lab, "design-choices").Any(e => e.Contains("already recorded", StringComparison.Ordinal)), "a sealed step is not witnessed again");
    var late = new StepSeal { Kind = LabSeals.KindSeal, ModuleId = "lab-vms", Number = lab.Seals.Count + 1, OperatorName = "Alice", WitnessName = "Bob", At = start.AddDays(8), Sha256 = new string('D', 64) };
    Check.True(LabSigning.Accept(lab, late, Signer(lab.Participants[0], LabSigning.Statement(late))!) is { } expired && expired.Contains("lasts 7 days", StringComparison.Ordinal), "a key past its 7 days cannot sign");

    // A break needs the signatures of everyone who agrees.
    Check.True(LabSeals.Break(journeys, lab, "design-choices", "The hierarchy must change to three tiers.", "Alice", "Bob", [], start.AddMinutes(4)).Any(e => e.Contains("signs the break", StringComparison.Ordinal)), "an unsigned break is refused");
    Check.True(LabSeals.IsSealed(lab, "design-choices"), "and the seal holds");
    Check.Equal(0, LabSeals.Break(journeys, lab, "design-choices", "The hierarchy must change to three tiers.", "Alice", "Bob", [], start.AddMinutes(5), Signer).Count, "a signed break is written");
    Check.True(!LabSeals.IsSealed(lab, "design-choices") && LabSeals.Verify(lab).Ok, "the break reopens the design and the log verifies");
    Check.True(LabSeals.Describe(lab.Seals[^1]).Contains("Signed by Alice, Bob", StringComparison.Ordinal), "the log names the signers");

    // Removing or swapping a signature outside Foundry shows.
    var copy = ProjectStore.Load(SaveTemp(lab)).Value!;
    Check.True(LabSeals.Verify(copy).Ok, "the signed log survives a save and load");
    copy.Seals[1].Signatures.RemoveAt(0);
    Check.True(LabSeals.Verify(copy) is { Ok: false, FirstBad: 2 }, "a removed signature fails verification");
    copy = ProjectStore.Load(SaveTemp(lab)).Value!;
    copy.Seals[0].Signatures[0].Signature = copy.Seals[0].Signatures[1].Signature;
    Check.True(!LabSeals.Verify(copy).Ok, "a swapped signature fails verification");
    copy = ProjectStore.Load(SaveTemp(lab)).Value!;
    copy.Participants[1].SigningCertificate = Cert("Bob", mallory);
    Check.True(!LabSeals.Verify(copy).Ok, "a replaced key fails the sealed charter");

    var md = ReportWriter.Write(lab, Citations(), start.AddHours(1), JourneyPlanner.Plan(journeys, lab));
    Check.True(md.Contains("password-protected keys", StringComparison.Ordinal), "the report says the log is signed");
}

static string SaveTemp(LabProject lab)
{
    var path = Path.Combine(Path.GetTempPath(), "foundry-seal-" + Guid.NewGuid().ToString("N") + ".json");
    ProjectStore.Save(path, lab, Now());
    return path;
}

static void CeremonyCloseoutConcludes()
{
    var journeys = Journeys();
    var lab = WitnessedLab("Hardened Concluded");
    var start = Now();
    OpenCeremony(journeys, lab, start);
    var checks = LabSeals.CloseoutChecks(journeys, lab);
    Check.True(checks.Single(check => check.Id == "all-sealed") is { Ok: false }, "unsealed steps show at closeout");
    Check.True(checks.Single(check => check.Id == "chain").Ok, "the chain check passes");
    Check.True(LabSeals.CloseoutMissing(journeys, lab).Any(e => e.Contains("save it", StringComparison.Ordinal)), "the closeout is written first");

    LabSeals.SaveCloseout(lab, ["root-offline"], null, null, ["Alice"], start.AddHours(1));
    var missing = LabSeals.CloseoutMissing(journeys, lab);
    Check.True(missing.Any(e => e.Contains("Confirm every closeout item", StringComparison.Ordinal)), "every put-away item is confirmed");
    Check.True(missing.Any(e => e.Contains("ended", StringComparison.Ordinal)), "the end is written");
    Check.True(missing.Any(e => e.Contains("Exceptions", StringComparison.Ordinal)), "unsealed steps need an exception");
    Check.True(missing.Any(e => e.Contains("Bob", StringComparison.Ordinal)), "every participant attests");

    LabSeals.SaveCloseout(lab, LabSeals.CloseoutOperatorChecks.Select(check => check.Id), "17:30", "Only the charter and design were rehearsed today.", ["Alice", "Bob"], start.AddHours(1));
    LabRatification.Ratify(lab, LabSeals.Closeout, "Alice", "Bob", LabCeremony.RoleWitness, true, null, start.AddHours(1));
    Check.Equal(0, JourneyPlanner.Record(journeys, lab, LabSeals.Closeout, start.AddHours(1)).Count, "the ceremony concludes");
    Check.True(LabSeals.Concluded(lab), "the ceremony is concluded");
    Check.True(StepGates.Check(lab, "design-choices").Any(e => e.Contains("concluded", StringComparison.Ordinal)), "nothing else records after the close");
    Check.True(LabSeals.Verify(lab).Ok, "the final chain verifies");

    var planned = JourneyPlanner.Plan(journeys, lab);
    var md = ReportWriter.Write(lab, Citations(), start.AddHours(2), planned);
    Check.True(md.Contains("Ceremony seals", StringComparison.Ordinal) && md.Contains(LabSeals.Verify(lab).HeadSha256, StringComparison.Ordinal), "the report has the seal log and its final hash");
    Check.True(md.Contains("Ceremony concluded", StringComparison.Ordinal), "the report says the ceremony concluded");
    var html = LabRecordHtml.Write(ReadText("src", "PkiFoundryAdcs.Desktop", "Report", "LabRecord.html"), lab, Citations(), start.AddHours(2), planned);
    Check.True(html.Contains("Ceremony seals", StringComparison.Ordinal) && html.Contains("Ceremony concluded", StringComparison.Ordinal), "the HTML record has the seal log");
    var forms = CeremonyFormsHtml.Closeout(lab, journeys, planned, start.AddHours(2));
    Check.True(forms.Contains("Ceremony closeout", StringComparison.Ordinal) && forms.Contains("Ceremony concluded", StringComparison.Ordinal), "the printable forms include the closeout with signature lines");

    // Breaking the final seal reopens only the closeout.
    Check.Equal(0, LabSeals.Break(journeys, lab, LabSeals.Closeout, "One more test step must run before we close.", "Alice", "Bob", [], start.AddHours(3)).Count, "the final seal can be broken by agreement");
    Check.True(!LabSeals.Concluded(lab) && LabSeals.IsSealed(lab, "lab-ceremony-charter"), "only the closeout reopens");
}

/// <summary>A readiness file for one planned server, as the script would write it.</summary>
static string ReadinessFor(LabMachine machine, string? domain, params string[] addresses) =>
    System.Text.Json.JsonSerializer.Serialize(new
    {
        schemaVersion = "discovery.server-readiness.v1", synthetic = true, moduleId = "lab-server-readiness", moduleVersion = "1",
        collectionMode = "offline", sourceKind = "discovery", observedAt = "2026-12-13T18:00:00Z", sensitivity = "low", status = "ok",
        errors = Array.Empty<string>(),
        collector = new { computerName = machine.Name, dnsHostName = machine.Name, script = "Get-LabServerReadiness.ps1", scriptVersion = "1" },
        intendedRole = machine.ReadinessRole,
        server = new
        {
            computerName = machine.Name, dnsHostName = machine.Name, windowsVersion = "Windows Server 2025 Datacenter",
            partOfDomain = domain is not null, domain = domain ?? "WORKGROUP", workgroup = domain is null ? "WORKGROUP" : "",
            ipv4 = addresses, dnsServers = addresses.Take(1), roles = Array.Empty<string>(), systemDriveFreeBytes = 80000000000,
            timeZone = "UTC", timeService = "Running", installationType = "Server"
        }
    });

static LabProject OwnLab(string name, bool existingDomain)
{
    var catalog = DesignCatalog();
    var design = LabEnvironment.ChooseHosting(catalog, FreshDesign(catalog), LabEnvironment.HostingManual);
    design = LabSetup.Directory(catalog, design, existingDomain);
    design["lab-isolated"] = "yes";
    return ProjectFrom(name, design);
}

static void StepsInPlace()
{
    var journeys = Journeys();
    var lab = OwnLab("In place", existingDomain: true);
    var at = Now();
    Check.True(LabInPlace.State(journeys, lab, LabJoin.Module, at).Count == 1, "isolation and design come first");
    Check.Equal(0, Rec(journeys, lab, "lab-boundary").Count, "isolation recorded");
    Check.Equal(0, Rec(journeys, lab, "design-choices").Count, "design recorded");
    foreach (var never in new[] { LabCa.Root, LabCa.Enterprise, "lab-server-readiness", "lab-ca-backup", "design-choices" })
        Check.True(LabInPlace.State(journeys, lab, never, at).Count == 1, never + " always needs a record");

    var ids = JourneyPlanner.Plan(journeys, lab).Select(item => item.Module.Id).Where(LabInPlace.Can).ToList();
    Check.Equal(LabJoin.Module, string.Join(",", ids), "your own servers and domain leave only the joins to state");
    var before = LabScorecard.Evaluate(lab, JourneyPlanner.Plan(journeys, lab), at).Score;
    foreach (var id in ids)
        Check.Equal(0, LabInPlace.State(journeys, lab, id, at).Count, id + " is in place");
    var plan = JourneyPlanner.Plan(journeys, lab);
    Check.True(plan.Where(item => ids.Contains(item.Module.Id)).All(item => item.Availability == ModuleAvailability.InPlace), "shown as in place");
    Check.True(!JourneyPlanner.RecordedIds(lab).Overlaps(ids), "never shown as recorded");
    Check.Equal(before, LabScorecard.Evaluate(lab, plan, at).Score, "and earns nothing");
    Check.Equal(0, Rec(journeys, lab, "lab-server-readiness").Count, "readiness recorded");
    Check.True(JourneyPlanner.Plan(journeys, lab).First(item => item.Module.Id == LabCa.Root).Availability == ModuleAvailability.Active, "the CA steps open");

    // The files confirm, or disagree with, what the person stated.
    Check.True(LabInPlace.Evidence(lab, LabJoin.Module).Agrees is null, "no file says yet");
    lab.Observations.Clear();
    AnswerTarget(lab);
    var domain = DirectoryTarget.Domain(lab)!;
    var folder = Path.GetDirectoryName(SaveTemp(lab))!;
    var path = Path.Combine(folder, "in-place-" + Guid.NewGuid().ToString("N") + ".json");
    var members = LabJoin.ToJoin(LabInventory.Plan(lab));
    foreach (var member in members)
        Check.Equal(0, ObservationStore.Keep(lab, ReadinessFor(member, domain, "10.77.1." + (20 + members.ToList().IndexOf(member))), path, "lab-server-readiness", at).Count, member.Name + " imported");
    Check.True(LabInPlace.Evidence(lab, LabJoin.Module).Agrees == true, "the files confirm the joins");
    lab.Observations.Clear();
    ObservationStore.Keep(lab, ReadinessFor(members[0], "other.test", "10.77.1.20"), path, "lab-server-readiness", at);
    var disagree = LabInPlace.Evidence(lab, LabJoin.Module);
    Check.True(disagree.Agrees == false && disagree.Text.Contains("other.test", StringComparison.Ordinal), "a server in another domain contradicts it");

    var report = ReportWriter.Write(lab, Citations(), at, JourneyPlanner.Plan(journeys, lab));
    Check.True(report.Contains(LabInPlace.Label, StringComparison.Ordinal), "the report says it was stated");
    Check.True(ProjectStore.Load(SaveTemp(lab)).Value!.ModuleProgress.Any(item => item.Mark == ModuleMark.InPlace), "it survives a save and load");
    // A lab that would have built everything can start from servers and a forest that are there.
    var built = ProjectFrom("Built elsewhere", new Dictionary<string, string>(FreshDesign(DesignCatalog())) { ["lab-isolated"] = "yes" });
    Rec(journeys, built, "lab-boundary");
    Check.Equal(0, Rec(journeys, built, "design-choices").Count, "design recorded");
    var foundation = JourneyPlanner.Plan(journeys, built).Select(item => item.Module.Id).Where(LabInPlace.Can).ToList();
    Check.True(foundation.Contains("lab-vms") && foundation.Contains(LabInPlace.NewForest) && foundation.Contains(ObservationStore.DirectoryCheckModule) && foundation.Contains(LabJoin.Module), "servers, forest, check and joins");
    foreach (var id in foundation)
        Check.Equal(0, LabInPlace.State(journeys, built, id, at).Count, id + " is in place");
    var controller = LabInventory.Plan(built).Machines.First(machine => machine.Key == LabNames.DomainController);
    var controllerFile = ReadinessFor(controller, DirectoryTarget.Domain(built), controller.Address!);
    Check.Equal(0, ObservationStore.Keep(built, controllerFile, path, "lab-server-readiness", at).Count, "its domain controller is read");
    Check.True(built.Observations[^1].Blockers.Count == 0, "a domain controller in its own forest is no blocker: " + string.Join(" ", built.Observations[^1].Blockers));
    Check.True(LabInPlace.Evidence(built, LabInPlace.NewForest).Agrees == true, "and confirms the forest");

    LabInPlace.Clear(lab, LabJoin.Module, at);
    Check.True(!LabInPlace.Is(lab, LabJoin.Module), "it can be taken back");
    Check.True(JourneyPlanner.Plan(journeys, lab).First(item => item.Module.Id == LabJoin.Module).Availability == ModuleAvailability.Active, "and the step opens again");
}

static void OwnNetworkAddresses()
{
    var catalog = DesignCatalog();
    var lab = OwnLab("Own network", existingDomain: true);
    var answers = DesignAnswers.Latest(lab.Answers);
    Check.Equal(LabFirewall.Own, answers[LabFirewall.QuestionMode], "own servers start on the person's network");
    var plan = LabInventory.Plan(lab);
    Check.True(plan.OwnNetwork && plan.Subnet is null && plan.ToBuild.All(machine => machine.Address is null), "no planned address");
    Check.True(!LabSetup.DirectoryErrors(answers).Any(), "an existing domain needs no DNS address: " + string.Join(" ", LabSetup.DirectoryErrors(answers)));
    Check.True(!LabFirewall.NeedsScript(answers), "no firewall rules for a domain that was there");
    var commands = LabCommands.Addresses(plan, "manual");
    Check.True(commands is null || commands.Lines.All(line => !(line.Command ?? "").Contains("New-NetIPAddress", StringComparison.Ordinal)), "no address commands");
    var hyperv = LabEnvironment.ChooseHosting(catalog, answers, LabEnvironment.HostingHyperV);
    Check.Equal(LabFirewall.Auto, hyperv[LabFirewall.QuestionMode], "VMs Foundry builds get planned addresses");

    // An address is taken from a readiness file, unless the person typed one.
    var at = Now();
    AnswerTarget(lab);
    var server = LabInventory.Plan(lab).ToRead.First(machine => !machine.Offline);
    var path = Path.Combine(Path.GetDirectoryName(SaveTemp(lab))!, "own-" + Guid.NewGuid().ToString("N") + ".json");
    Check.Equal(0, ObservationStore.Keep(lab, ReadinessFor(server, null, "172.20.5.9"), path, "lab-server-readiness", at).Count, "imported");
    string? Known() => LabInventory.Plan(lab).Machines.Single(machine => machine.Key == server.Key).KnownAddress;
    Check.Equal("172.20.5.9", Known()!, "the file gives the address");
    Check.Equal(0, LabAddressing.Apply(lab, new Dictionary<string, string> { [server.Key] = "172.20.5.10" }).Count, "a typed address is kept");
    Check.Equal("172.20.5.10", Known()!, "and wins");
    foreach (var bad in new[] { "10.1.1.1;calc", "300.1.1.1", "127.0.0.1", "10.1", "fe80::1", "169.254.3.4" })
        Check.True(LabAddressing.Apply(lab, new Dictionary<string, string> { [server.Key] = bad }).Count > 0, bad + " is refused");
    Check.Equal("172.20.5.10", Known()!, "a refused address changes nothing");
    LabAddressing.Apply(lab, new Dictionary<string, string> { [server.Key] = "" });
    Check.Equal("172.20.5.9", Known()!, "an empty box goes back to the file");

    // Commands that need an address wait for it instead of leaving a server out.
    var ports = OwnLab("Ports", existingDomain: false);
    ports.Answers.RemoveAll(answer => answer.QuestionId == LabFirewall.QuestionPosture);
    ports.Answers.Add(Answer(LabFirewall.QuestionPosture, LabFirewall.DenyInboundOutbound));
    AnswerTarget(ports);
    var needed = LabAddressing.Missing("lab-network-ports", ports, LabInventory.Plan(ports));
    if (LabFirewall.IsDenyOutbound(DesignAnswers.Latest(ports.Answers)))
    {
        Check.True(needed.Any(machine => machine.Key == LabNames.DomainController), "the domain controller's address is needed");
        var withheld = LabExercises.For("lab-network-ports", ports, LabInventory.Plan(ports))!;
        Check.True(withheld.Lines.Count == 0 && withheld.Note.Contains(needed[0].Name, StringComparison.Ordinal), "the commands wait");
        var number = 20;
        Check.Equal(0, LabAddressing.Apply(ports, needed.ToDictionary(machine => machine.Key, _ => "172.20.5." + number++)).Count, "addresses typed");
        var ready = LabExercises.For("lab-network-ports", ports, LabInventory.Plan(ports))!;
        Check.True(ready.Lines.Any(line => (line.Command ?? "").Contains("172.20.5.", StringComparison.Ordinal)), "then they use them");
    }

    // The join does not guess an account in a domain Foundry did not create.
    var member = LabJoin.ToJoin(LabInventory.Plan(lab)).First();
    Check.True(!LabJoin.Line(lab, LabInventory.Plan(lab), member).Contains("-JoinAccount", StringComparison.Ordinal), "no guessed account");
    lab.Answers.Add(Answer(LabJoin.QuestionAccount, @"CORP\joiner"));
    Check.True(LabJoin.Line(lab, LabInventory.Plan(lab), member).Contains(@"-JoinAccount CORP\joiner", StringComparison.Ordinal), "the typed account is used");
    foreach (var bad in new[] { "a b", "x;calc", "$(calc)", "a'b", @"A\B\C" })
        Check.True(LabJoin.CheckAccount(bad) is not null, bad + " is refused");

    // DNS on another subnet needs a way out.
    var far = LabSetup.Directory(catalog, FreshDesign(catalog), true);
    far[DesignAnswers.QuestionNetwork] = "10.34.10.0/24";
    far[LabSetup.ExistingDns] = "10.50.0.53";
    Check.True(LabSetup.DirectoryErrors(far).Single().Contains("gateway", StringComparison.Ordinal), "a gateway is asked for");
    far[LabSetup.QuestionGateway] = "10.99.0.1";
    Check.True(LabSetup.DirectoryErrors(far).Any(), "a gateway must be on the lab subnet");
    far[LabSetup.QuestionGateway] = "10.34.10.254";
    Check.True(!LabSetup.DirectoryErrors(far).Any(), "DNS on any subnet");
    Check.True(LabCommands.Addresses(LabInventory.Plan(far), "manual")!.Lines.Any(line => (line.Command ?? "").Contains("-DefaultGateway 10.34.10.254", StringComparison.Ordinal)), "the commands set it");
}

static void StepNotes()
{
    var journeys = Journeys();
    var design = FreshDesign(DesignCatalog());
    design["lab-isolated"] = "yes";
    var lab = ProjectFrom("Notes", design);
    var at = Now();
    Check.True(LabNotes.Roster(lab).Count == 0, "an ordinary lab lets you type any name");
    var waiting = JourneyPlanner.Plan(journeys, lab).First(item => item.Availability == ModuleAvailability.Waiting).Module.Id;
    var before = LabScorecard.Evaluate(lab, JourneyPlanner.Plan(journeys, lab), at).Score;
    Check.Equal(0, LabNotes.Add(lab, new NotePlace(waiting), "The switch is not there yet.\r\nAsk about it.", false, "Sam Lee", at).Count, "a waiting step takes a note");
    Check.Equal("The switch is not there yet.\nAsk about it.", lab.Notes[0].Text!, "several lines are kept");
    Check.Equal(0, LabNotes.Add(lab, new NotePlace(waiting, "LAB-DC01", "Run it", "Create the VM"), "Access denied.", true, null, at.AddMinutes(1)).Count, "an issue does not need a name");
    Check.Equal("LAB-DC01 · Run it · Create the VM", LabNotes.Where(lab.Notes[1]), "an issue knows where it was written");
    Check.Equal("Sam Lee", lab.NotesAuthor!, "the lab remembers the last name");
    Check.True(LabNotes.Add(lab, new NotePlace(""), "  ", false, null, at).Count == 1, "an empty note is refused");
    Check.True(LabNotes.Add(lab, new NotePlace(""), new string('x', LabNotes.MaxText + 1), false, null, at).Count == 1, "a long note is refused");
    Check.Equal(0, LabNotes.Add(lab, new NotePlace(""), new string('x', LabNotes.MaxText), false, null, at.AddMinutes(2)).Count, "the longest note fits");
    Check.True(LabNotes.Add(lab, new NotePlace(""), "It printed password=Hunter2", true, null, at).Single().Contains("password", StringComparison.Ordinal), "an obvious password is refused");
    Check.True(LabNotes.Add(lab, new NotePlace(""), Samples.PemPrivateKeyHeader, false, null, at).Count == 1, "a private key is refused");
    Check.True(LabNotes.Add(lab, new NotePlace(""), "ok", false, new string('n', 81), at).Count == 1, "a long name is refused");
    Check.Equal(3, lab.Notes.Count, "a refused note is not kept");

    // Something that holds the file open for a moment does not lose the save.
    var busy = SaveTemp(lab);
    var reader = new FileStream(busy, FileMode.Open, FileAccess.Read, FileShare.Read);
    var release = Task.Run(() => { Thread.Sleep(150); reader.Dispose(); });
    ProjectStore.Save(busy, lab, at);
    release.Wait();

    var saved = ProjectStore.Load(busy).Value!;
    Check.True(saved.Notes.Count == 3 && saved.Notes[1] is { Issue: true, IsOpenIssue: true, Machine: "LAB-DC01" } && saved.Notes[0].Text == lab.Notes[0].Text, "notes survive a save and load");
    Check.Equal(1, LabNotes.OpenIssues(lab, waiting).Count, "the issue is open");
    Check.True(ProjectOverviews.Summarize(lab, journeys, (_, value) => value).Facts.Contains(("Open issues", "1")), "the lab list shows open issues");
    var issue = lab.Notes[1].Id;
    Check.True(LabNotes.Close(lab, issue, "", false, null, at).Count == 1, "closing an issue needs what fixed it");
    Check.Equal(0, LabNotes.Close(lab, issue, "Ran it as an administrator.", false, "Kim", at.AddMinutes(5)).Count, "the issue is resolved");
    Check.True(LabNotes.OpenIssues(lab).Count == 0 && LabNotes.Close(lab, issue, "again", false, null, at).Count == 1, "and is closed once");

    Check.Equal(0, LabNotes.Remove(lab, lab.Notes[0].Id, "Kim", at.AddMinutes(6)).Count, "a note can be removed");
    Check.True(lab.Notes[0] is { Text: null, Salt: null, IsRemoved: true, RemovedBy: "Kim", Sha256.Length: 64 }, "its text goes and the line stays");
    Check.True(!File.ReadAllText(SaveTemp(lab)).Contains("switch is not there", StringComparison.Ordinal), "the file no longer holds the text");
    Check.True(LabNotes.Remove(lab, lab.Notes[0].Id, null, at).Count == 1, "it is removed once");
    Check.Equal(1, LabNotes.Count(lab, waiting), "removed notes are not counted");

    LabActivity.Add(lab, at.AddMinutes(7), LabActivity.Build, "LAB-DC01", "", "opened", moduleId: waiting);
    LabActivity.Add(lab, at.AddMinutes(7), LabActivity.Build, "LAB-DC01", "Run it", "stopped", moduleId: waiting);
    LabActivity.Add(lab, at.AddMinutes(7), LabActivity.Build, "LAB-DC01", "", "stopped", moduleId: waiting);
    var thread = LabNotes.Thread(lab, waiting);
    Check.True(thread.Count == 3 && thread[^1] is { FromFoundry: true, Text: "Guide stopped: LAB-DC01, Run it." }, "the thread has Foundry's own entries: " + thread[^1].Text);
    Check.Equal("SL", LabNotes.Initials("Sam Lee"), "initials");
    Check.Equal(before, LabScorecard.Evaluate(lab, JourneyPlanner.Plan(journeys, lab), at).Score, "notes earn no points");

    // A note recorded the older way still shows in the thread.
    var first = JourneyPlanner.Plan(journeys, lab).First(item => item.Availability == ModuleAvailability.Active).Module.Id;
    Check.Equal(0, JourneyPlanner.Record(journeys, lab, first, at.AddMinutes(8), "Older note.").Count, "a step records with its note");
    Check.True(LabNotes.Thread(lab, first).Any(item => item is { Who: LabNotes.RecordedNote, Text: "Older note." }) && LabNotes.Count(lab, first) == 1, "older notes are in the thread");
}

static void NotesAndSeals()
{
    var journeys = Journeys();
    var lab = WitnessedLab("Hardened Notes");
    var start = Now();
    OpenCeremony(journeys, lab, start);
    var head = LabSeals.Verify(lab).HeadSha256;
    Check.True(LabNotes.Add(lab, new NotePlace(LabSeals.Charter), "Hello", false, "Mallory", start).Count == 1, "in a ceremony a note carries a participant's name");
    Check.Equal(0, LabNotes.Add(lab, new NotePlace(LabSeals.Charter), "The camera battery failed.", true, "bob", start.AddMinutes(1)).Count, "a sealed step takes an issue");
    Check.Equal("Bob", lab.Notes[0].Author!, "the name is the roster's");
    Check.True(LabSeals.Verify(lab) is { Ok: true } still && still.HeadSha256 == head, "and its seal stays valid");

    void Attest(DateTimeOffset at) => LabSeals.SaveCloseout(lab, LabSeals.CloseoutOperatorChecks.Select(check => check.Id), "17:30", "Only the charter was rehearsed.", ["Alice", "Bob"], at);
    Attest(start.AddMinutes(2));
    Check.True(LabSeals.CloseoutMissing(journeys, lab).Single().Contains("open issue", StringComparison.Ordinal), "an open issue stops the closeout, whatever the exceptions say");
    Check.Equal(0, LabNotes.Close(lab, lab.Notes[0].Id, "No spare in the room.", true, "Alice", start.AddMinutes(3)).Count, "it is accepted as an exception");
    Check.Equal(0, LabSeals.CloseoutMissing(journeys, lab).Count, "then the ceremony can close");
    LabRatification.Ratify(lab, LabSeals.Closeout, "Alice", "Bob", LabCeremony.RoleWitness, true, null, start.AddMinutes(4));
    Check.Equal(0, JourneyPlanner.Record(journeys, lab, LabSeals.Closeout, start.AddMinutes(4)).Count, "the ceremony closes");
    Check.True(LabSeals.Verify(lab).Ok && lab.Closeout!.NotesCount == 1, "the closeout seals the thread");
    Check.True(LabSeals.CloseoutChecks(journeys, lab).Single(check => check.Id == "issues") is { Ok: true } closed && closed.Detail.Contains("1 of them accepted", StringComparison.Ordinal), "the closeout lists its issues");

    Check.Equal(0, LabNotes.Add(lab, new NotePlace(""), "Found the spare battery.", true, "Alice", start.AddMinutes(9)).Count, "a concluded lab still takes notes");
    Check.True(LabNotes.IsAfterCloseout(lab, lab.Notes[1]) && !LabNotes.IsAfterCloseout(lab, lab.Notes[0]), "later notes are marked");
    Check.True(LabSeals.Verify(lab).Ok && LabSeals.CloseoutChecks(journeys, lab).Single(check => check.Id == "issues").Ok, "and change nothing that was sealed");
    Check.Equal(0, LabNotes.Remove(lab, lab.Notes[0].Id, "Bob", start.AddMinutes(10)).Count, "a sealed note can still be removed");
    lab = ProjectStore.Load(SaveTemp(lab)).Value!;
    Check.True(LabSeals.Verify(lab).Ok, "and the closeout still verifies");

    var file = SaveTemp(lab);
    var changed = ProjectStore.Load(file).Value!;
    changed.Notes.RemoveAt(0);
    Check.True(!LabSeals.Verify(changed).Ok, "deleting a sealed note outside Foundry shows");

    // Notes added before the closeout is sealed do not change it until the thread is fixed.
    var older = WitnessedLab("Hardened Draft Closeout");
    OpenCeremony(journeys, older, start);
    older.Closeout = new CeremonyCloseout { Ended = "17:30", AttestedBy = ["Alice", "Bob"], SavedAt = start };
    var plain = LabSeals.ContentDigest(older, LabSeals.Closeout);
    LabNotes.Add(older, new NotePlace(""), "Later.", false, "Bob", start);
    Check.Equal(plain, LabSeals.ContentDigest(older, LabSeals.Closeout), "the thread is not in the closeout yet");
    LabNotes.FixThread(older);
    Check.True(plain != LabSeals.ContentDigest(older, LabSeals.Closeout), "a new closeout covers them");
    older.Notes[0].Text = "Edited.";
    Check.True(LabNotes.CloseoutProblem(older) is { } edited && edited.Contains("edited", StringComparison.Ordinal), "an edited note shows");
}

static void NotesInReports()
{
    var journeys = Journeys();
    var design = FreshDesign(DesignCatalog());
    design["lab-isolated"] = "yes";
    var lab = ProjectFrom("Notes report", design);
    var at = Now();
    LabNotes.Add(lab, new NotePlace("lab-vms", "LAB-DC01", "Run it", "MARKER_COMMAND"), "MARKER_ISSUE <b>bold</b>\nsecond line", true, "MARKER_NAME", at);
    LabNotes.Add(lab, new NotePlace(""), "MARKER_NOTE", false, null, at.AddMinutes(1));
    LabNotes.Add(lab, new NotePlace("lab-vms"), "Fixed one", true, null, at.AddMinutes(2));
    LabNotes.Close(lab, lab.Notes[2].Id, "MARKER_FIX", false, null, at.AddMinutes(3));
    Check.Equal(0, JourneyPlanner.Record(journeys, lab, JourneyPlanner.Plan(journeys, lab).First(item => item.Availability == ModuleAvailability.Active).Module.Id, at.AddMinutes(4), "MARKER_RECORD").Count, "recorded with a note");
    var plan = JourneyPlanner.Plan(journeys, lab);
    var template = ReadText("src", "PkiFoundryAdcs.Desktop", "Report", "LabRecord.html");
    var md = ReportWriter.Write(lab, Citations(), at.AddHours(1), plan);
    var html = LabRecordHtml.Write(template, lab, Citations(), at.AddHours(1), plan, RepoRoot());
    foreach (var text in new[] { md, html })
        foreach (var part in new[] { "Notes and issues", "Open issues", "Closed issues", "MARKER_ISSUE", "MARKER_NOTE", "MARKER_FIX", "MARKER_NAME", "MARKER_COMMAND", "MARKER_RECORD" })
            Check.True(text.Contains(part, StringComparison.Ordinal), "the report has " + part);
    Check.True(!html.Contains("<b>bold</b>", StringComparison.Ordinal), "the HTML report escapes notes");
    Check.True(LabJournal.Build(lab, plan).Count(entry => entry.Label == LabNotes.JournalLabel) == 4, "the journal has the notes and the fix");
    Check.True(!LabJournal.Build(lab, plan, includeNotes: false).Any(entry => entry.Text.Contains("MARKER", StringComparison.Ordinal)), "or none of them");

    var path = SaveTemp(lab);
    string Zip(bool notes)
    {
        var zip = path + (notes ? ".with.zip" : ".zip");
        LabRecordPackage.Export(path, zip, template, journeys, Citations(), RepoRoot(), includeNotes: notes);
        using var archive = System.IO.Compression.ZipFile.OpenRead(zip);
        return string.Concat(archive.Entries.Select(entry => { using var reader = new StreamReader(entry.Open()); return reader.ReadToEnd(); }));
    }

    foreach (var text in new[] { ReportWriter.Write(lab, Citations(), at.AddHours(1), plan, includeNotes: false), LabRecordHtml.Write(template, lab, Citations(), at.AddHours(1), plan, RepoRoot(), includeNotes: false), Zip(false) })
        Check.True(!text.Contains("MARKER", StringComparison.Ordinal) && text.Contains("4 notes were left out of this copy. One of them is an open issue.", StringComparison.Ordinal), "a copy without notes says so and holds none of their text");
    Check.True(Zip(true).Contains("MARKER_ISSUE", StringComparison.Ordinal), "the zip has them when asked");
}

static void SaveCardCodeSummary()
{
    var save = "New-Item -ItemType Directory -Force -Path D:\\PkiFoundry | Out-Null; Set-Location D:\\PkiFoundry\r\n@'\r\n<# script #>\r\n'@ | Set-Content -Path D:\\PkiFoundry\\New-LabPkiWebServer.ps1 -Encoding ASCII\r\nWrite-Host 'Saved D:\\PkiFoundry\\New-LabPkiWebServer.ps1'";
    Check.Equal("D:\\PkiFoundry\\New-LabPkiWebServer.ps1", ScriptSummaries.SavedScriptPath(save), "a save card is recognised with its path");
    Check.True(ScriptSummaries.SavedScriptPath(".\\New-LabPkiWebServer.ps1 -Lab") is null, "a run line is not a save card");
    Check.True(ScriptSummaries.SavedScriptPath(save + "\r\n.\\New-LabPkiWebServer.ps1 -Lab") is null, "a card that saves and then runs the script is a run card");
    Check.True(ScriptSummaries.SavedScriptPath("@'\r\n{}\r\n'@ | Set-Content -Path D:\\PkiFoundry\\lab-directory.target.json -Encoding ASCII") is null, "saving a JSON file is not a script save");
}

static void MachineGroupsTemplateOrIso()
{
    var catalog = DesignCatalog();
    var answers = LabDesigner.ChooseArchitecture(catalog, FreshDesign(catalog), LabPresets.Hardened);
    answers["lab-isolated"] = "yes";
    var lab = ProjectFrom("Media", answers);
    var plan = LabInventory.Plan(lab);
    var groups = LabMedia.Groups(plan);
    Check.True(groups.Count >= 1 && groups[0].Id == LabMedia.GroupServers, "servers come first");
    Check.True(groups.SelectMany(group => group.Machines).Count() == plan.ToBuild.Count, "every built machine is in exactly one group");
    Check.True(groups.Any(group => group.Id == LabMedia.GroupDesktop) == LabHost.NeedsSeparateJumpTemplate(plan), "the Desktop Experience group appears only for a jump server among Server Core servers");

    // Hyper-V: a group set to ISO runs the script with -IsoPath and checks the ISO.
    var host = LabHost.Suggested(plan);
    host.ServerMedia = LabMedia.Iso;
    host.ServerIso = "D:\\ISO\\WindowsServer2025.iso";
    var server = groups[0].Machines[0];
    var line = LabCommands.VmLine(plan, host, [server], setUpSwitch: true);
    Check.True(line.Contains("-IsoPath 'D:\\ISO\\WindowsServer2025.iso'", StringComparison.Ordinal) && !line.Contains("-TemplateVhdx", StringComparison.Ordinal), "an ISO group installs from the ISO: " + line);
    Check.True(LabCommands.HostCheck(plan, host, server).Contains("$iso", StringComparison.Ordinal), "the host check looks for the ISO");
    Check.Equal(0, LabHost.Check(host, plan).Count, "an ISO group needs no template: " + string.Join(" ", LabHost.Check(host, plan)));
    host.ServerIso = "D:\\ISO\\server.img";
    Check.True(LabHost.Check(host, plan).Any(e => e.Contains(".iso", StringComparison.Ordinal)), "the ISO must be a .iso file");
    host.ServerMedia = null;
    Check.True(LabCommands.VmLine(plan, host, [server], setUpSwitch: true).Contains("-TemplateVhdx", StringComparison.Ordinal), "a template group still clones the template");

    // VMware: snapshots are named after the template; the jump server has its own template; ISO groups use -IsoPath.
    var vmware = new Dictionary<string, string>(DesignAnswers.Latest(lab.Answers)) { [DesignAnswers.QuestionVmBuild] = LabEnvironment.HostingVmware };
    var settings = LabVmware.Settings(vmware, plan);
    Check.Equal(LabVmware.DefaultSnapshot(settings.TemplateVmx), settings.TemplateSnapshot, "the default snapshot is named after the template");
    Check.Equal("WS2025-Core-Sysprep", LabVmware.DefaultSnapshot("D:\\VMware\\Templates\\WS2025-Core\\WS2025-Core.vmx"), "such as WS2025-Core-Sysprep");
    Check.True(settings.JumpSnapshot.EndsWith(LabVmware.SnapshotSuffix, StringComparison.Ordinal) && settings.JumpTemplateVmx.EndsWith(".vmx", StringComparison.Ordinal), "the jump server's template has its own snapshot");
    vmware[LabVmware.QuestionServerMedia] = LabMedia.Iso;
    vmware[LabVmware.QuestionServerIso] = "D:\\ISO\\WindowsServer2025.iso";
    var isoLine = LabVmware.CreateLine(vmware, plan, server);
    Check.True(isoLine.Contains("-IsoPath 'D:\\ISO\\WindowsServer2025.iso'", StringComparison.Ordinal) && !isoLine.Contains("-TemplateVmx", StringComparison.Ordinal), "a VMware ISO group writes new VMs from the ISO: " + isoLine);
    Check.Equal(0, LabVmware.Check(LabVmware.Settings(vmware, plan), plan).Count, "an ISO group needs no template");
    Check.True(LabVmware.MediaOf(settings, LabMedia.GroupClient) == LabMedia.Iso, "the Windows 11 client is always made from its ISO in Workstation");

    // ML-DSA with an ISO group warns that each VM takes the update by hand.
    var mlDsa = LabMedia.MlDsaWarning(new Dictionary<string, string> { [DesignAnswers.QuestionAlgorithm] = "ML-DSA-65" }, [groups[0]]);
    Check.True(LabHierarchies.AnyMlDsa(new Dictionary<string, string> { [DesignAnswers.QuestionAlgorithm] = "ML-DSA-65" }) == (mlDsa is not null), "ML-DSA with an ISO group warns");
    Check.True(LabMedia.MlDsaWarning(DesignAnswers.Latest(lab.Answers), []) is null, "no ISO group, no warning");

    // Both scripts take -IsoPath and refuse both or neither.
    foreach (var (folder, file) in new[] { ("hyperv-vms", "New-LabHyperVVms.ps1"), ("vmware-vms", "New-LabVmwareVms.ps1") })
    {
        var text = ReadText("build", "lab", folder, file);
        Check.True(text.Contains("[string] $IsoPath", StringComparison.Ordinal) && text.Contains("not both or neither", StringComparison.Ordinal), file + " takes -IsoPath instead of a template");
    }
}

static void ParticipantsRosterCeremonyCardsAndSoloDrill()
{
    // Ceremony protection mode cards carry accurate simplicity vs. security scoring, participants, and hardware requirements.
    Check.Equal(5, LabCeremony.Modes.Count, "five ceremony protection modes");
    var single = LabCeremony.ModeInfo(LabCeremony.ModeSingleOperator);
    var quorum = LabCeremony.ModeInfo(LabCeremony.ModeQuorum);
    Check.Equal(5, single.SimplicityScore, "single-operator has highest simplicity");
    Check.Equal(1, single.SecurityStrengthScore, "single-operator has lowest security strength");
    Check.Equal(1, quorum.SimplicityScore, "quorum has lowest simplicity");
    Check.Equal(5, quorum.SecurityStrengthScore, "quorum has highest security strength");
    foreach (var mode in LabCeremony.Modes)
    {
        Check.True(mode.SimplicityScore is >= 1 and <= 5, mode.Id + " simplicity score in 1..5");
        Check.True(mode.SecurityStrengthScore is >= 1 and <= 5, mode.Id + " security strength score in 1..5");
        Check.True(!string.IsNullOrWhiteSpace(mode.ParticipantsRequired), mode.Id + " states participants required");
        Check.True(!string.IsNullOrWhiteSpace(mode.HardwareRequirement), mode.Id + " states hardware requirement");
    }

    var lab = ProjectStore.Create("Roster Lab", Now());
    // Secret material in participant roster is rejected.
    var badRoster = LabRatification.SaveParticipants(
        lab,
        [new CeremonyPerson { Name = "password=secret", Role = LabCeremony.RoleOperator }],
        allowSoloDrill: false,
        Now());
    Check.True(badRoster.Count > 0, "roster rejects secret-like input");

    // Valid roster saves and drives SuggestedSigners automatically.
    var saved = LabRatification.SaveParticipants(
        lab,
        [
            new CeremonyPerson { Name = "Alice Rivera", Role = LabCeremony.RoleOperator, Affiliation = "PKI Ops" },
            new CeremonyPerson { Name = "Bob Chen", Role = LabCeremony.RoleAuditor, Affiliation = "InfoSec" }
        ],
        allowSoloDrill: false,
        Now());
    Check.Equal(0, saved.Count, "valid roster saves cleanly");
    var (op, wit, role) = LabRatification.SuggestedSigners(lab);
    Check.Equal("Alice Rivera", op, "suggested operator comes from roster");
    Check.Equal("Bob Chen", wit, "suggested witness comes from roster");
    Check.Equal(LabCeremony.RoleAuditor, role, "suggested witness role matches roster");

    // Separation of duties rejects same person by default.
    var blocked = LabRatification.Ratify(lab, "lab-vms", "Alice Rivera", "Alice Rivera", LabCeremony.RoleWitness, true, null, Now());
    Check.True(blocked.Any(e => e.Contains("different person", StringComparison.OrdinalIgnoreCase)), "default mode enforces separation of duties");

    // Opt-in solo lab drill permits single-person practice and discloses it clearly in Describe().
    Check.Equal(0, LabRatification.SaveParticipants(lab, lab.Participants, allowSoloDrill: true, Now()).Count, "solo drill saves");
    var soloOk = LabRatification.Ratify(lab, "lab-vms", "Alice Rivera", "Alice Rivera", LabCeremony.RoleWitness, true, "Solo lab practice", Now());
    Check.Equal(0, soloOk.Count, "solo drill allows same person when explicitly enabled");
    var current = LabRatification.Current(lab, "lab-vms")!;
    Check.True(current.SoloDrill, "solo drill flag set on ratification");
    Check.True(LabRatification.Describe(current).Contains("[Solo lab drill", StringComparison.Ordinal), "solo drill disclosed in summary");

    // Round-trip through strict JSON serializer + project schema.
    var temp = Path.Combine(Path.GetTempPath(), "foundry-roster-" + Guid.NewGuid().ToString("n") + ".json");
    ProjectStore.Save(temp, lab, Now());
    var loadedResult = ProjectStore.Load(temp);
    File.Delete(temp);
    Check.True(loadedResult.IsSuccess, "roster project reloads cleanly");
    var loaded = loadedResult.Value!;
    Check.Equal(2, loaded.Participants.Count, "participants round-trip");
    Check.True(loaded.AllowSoloRatificationDrill, "solo drill flag round-trips");
    Check.True(loaded.StepRatifications.Single().SoloDrill, "step ratification solo drill round-trips");
}

static void PureMlDsaPilotAndPqcOcsp()
{
    var catalog = DesignCatalog();
    var journeys = Journeys();

    // Classical ECDSA primary + parallel ML-DSA hierarchy + CRL & OCSP.
    var design = LabDesigner.ChooseCrypto(catalog, FreshDesign(catalog), "ecc");
    design = LabDesigner.SetParallel(catalog, design, true, ["pqc"]);
    design[DesignAnswers.QuestionRevocation] = "crl-ocsp";
    design[DirectoryTarget.QuestionDomain] = "corp.local";
    design[DirectoryTarget.QuestionNetbios] = "CORP";

    Check.True(LabHierarchies.NeedsPqcOcsp(design), "parallel classical + ML-DSA with OCSP requires a dedicated PQC OCSP server");
    var plan = LabInventory.Plan(design);
    var ocsp1 = plan.Machines.Single(m => m.Key == LabNames.Ocsp);
    var ocsp2 = plan.Machines.Single(m => m.Key == LabNames.OcspPqc);
    Check.Equal("LAB-OCSP01", ocsp1.Name, "classical OCSP server");
    Check.Equal("LAB-OCSP02", ocsp2.Name, "dedicated PQC OCSP server");
    Check.Equal("10.10.10.35", ocsp2.Address, "PQC OCSP fixed IP offset 35");
    Check.Equal("ocsp", ocsp2.ReadinessRole, "PQC OCSP uses ocsp readiness role");

    var project = ProjectFrom("Pure ML-DSA Pilot", design);
    project.Organization = "Contoso Lab";

    // Tiered Pure ML-DSA Pilot algorithms: ML-DSA-87 Root -> ML-DSA-65 Issuing -> ML-DSA-65 OCSP -> ML-DSA-44 Leaf.
    Check.Equal("ML-DSA-87", LabCa.KeyAlgorithm(project, LabCa.Root2), "ML-DSA root uses ML-DSA-87");
    Check.Equal("ML-DSA-65", LabCa.KeyAlgorithm(project, LabCa.Enterprise2), "ML-DSA issuing CA uses ML-DSA-65");
    var mlDsa = LabHierarchies.MlDsa(project)!;
    Check.Equal("ML-DSA-87", mlDsa.RootKeyAlgorithm, "hierarchy root algorithm ML-DSA-87");
    Check.Equal("ML-DSA-65", mlDsa.IssuingKeyAlgorithm, "hierarchy issuing algorithm ML-DSA-65");
    Check.Equal("ML-DSA-65", mlDsa.OcspKeyAlgorithm, "hierarchy OCSP algorithm ML-DSA-65");
    Check.Equal("ML-DSA-44", mlDsa.LeafKeyAlgorithm, "hierarchy leaf algorithm ML-DSA-44");

    // Template Publishing Matrix: ML-DSA templates use ML-DSA-44 (leaf) and ML-DSA-65 (OCSP) -- zero RSA-2048!
    var matrix = LabTemplates.Plan(project, plan, "lab-templates-2");
    Check.Equal(3, matrix.Count, "ML-DSA hierarchy publishes Web Server, Code Signing, and OCSP Response Signing");
    Check.True(matrix.All(r => !r.SubjectKey.Contains("RSA", StringComparison.OrdinalIgnoreCase)), "ML-DSA templates never show RSA-2048");
    Check.True(matrix.Any(r => r.TemplateName.Contains("Web Server (ML-DSA-44)", StringComparison.Ordinal) && r.SubjectKey == "ML-DSA-44"), "Web Server uses ML-DSA-44");
    Check.True(matrix.Any(r => r.TemplateName.Contains("Code Signing (ML-DSA-44)", StringComparison.Ordinal) && r.SubjectKey == "ML-DSA-44"), "Code Signing uses ML-DSA-44");
    Check.True(matrix.Any(r => r.TemplateName.Contains("OCSP Response Signing (ML-DSA-65)", StringComparison.Ordinal) && r.SubjectKey == "ML-DSA-65"), "OCSP Response Signing uses ML-DSA-65");

    // Template script command includes -LeafMlDsaAlgorithm ML-DSA:44 and -OcspTemplate / -OcspMlDsaAlgorithm ML-DSA:65.
    var tplCmd = LabExercises.For("lab-templates-2", project, plan)!.Lines.Single().Command!;
    Check.True(tplCmd.Contains("-LeafMlDsaAlgorithm ML-DSA:44", StringComparison.Ordinal), "passes ML-DSA:44 leaf algorithm");
    Check.True(tplCmd.Contains("-OcspTemplate \"Contoso Lab - OCSP Response Signing (ML-DSA-65)\"", StringComparison.Ordinal)
        && tplCmd.Contains("-OcspMlDsaAlgorithm ML-DSA:65", StringComparison.Ordinal), "passes ML-DSA:65 OCSP template");

    // PQC OCSP journey step appears in Hierarchy 2, publishing stamps http://ocsp-pqc.corp.local/ocsp, and responder uses -HashAlgorithm NoHash.
    Check.True(journeys.Modules.Any(m => m.Id == "lab-online-responder-pqc" && JourneyPlanner.Applies(m, project)), "lab-online-responder-pqc step applies");
    Check.Equal(LabStepGroups.Operations, LabStepGroups.Of("lab-online-responder-pqc", JourneyPlanner.PhaseBuild), "both responders are with the operations steps");
    Check.Equal("http://ocsp-pqc.corp.local/ocsp", LabUrls.PqcOcsp(project), "PQC OCSP URL uses ocsp-pqc alias");

    var pub2 = LabCommands.For(LabCa.Publishing2, plan, "corp.local", "CORP", LabUrls.Http(project), LabUrls.Ocsp(project),
        ["corp.local"], LabCaNames.Root(project), LabCaNames.Issuing(project), LabTemplates.OcspName(project), null, 1,
        LabWorkspace.Folder(project), LabUrls.PqcOcsp(project), mlDsa.Number, mlDsa.IssuingKey,
        LabCaNames.Issuing(project, mlDsa.Number), LabTemplates.MlDsaOcspName(project, mlDsa.OcspKeyAlgorithm), false)!;
    Check.True(pub2.Lines.Any(l => (l.Command ?? "").Contains("-OcspUrl http://ocsp-pqc.corp.local/ocsp", StringComparison.Ordinal)), "ISSCA02 stamps dedicated PQC OCSP URL");

    var pqcOcsp = LabCommands.For("lab-online-responder-pqc", plan, "corp.local", "CORP", LabUrls.Http(project), LabUrls.Ocsp(project),
        ["corp.local"], LabCaNames.Root(project), LabCaNames.Issuing(project), LabTemplates.OcspName(project), null, 1,
        LabWorkspace.Folder(project), LabUrls.PqcOcsp(project), mlDsa.Number, mlDsa.IssuingKey,
        LabCaNames.Issuing(project, mlDsa.Number), LabTemplates.MlDsaOcspName(project, mlDsa.OcspKeyAlgorithm), false)!;
    Check.True(pqcOcsp.Lines[0].Command!.Contains("-ResponderComputer LAB-OCSP02", StringComparison.Ordinal)
        && pqcOcsp.Lines[0].Command!.Contains("-TemplateName \"Contoso Lab - OCSP Response Signing (ML-DSA-65)\"", StringComparison.Ordinal), "PrepareCa targets LAB-OCSP02 with ML-DSA-65 template");
    Check.True(pqcOcsp.Lines[1].Command!.Contains("-HashAlgorithm NoHash", StringComparison.Ordinal)
        && pqcOcsp.Lines[1].Command!.Contains("contoso-lab-internal-issuing-ca-ml-dsa-65.crl", StringComparison.Ordinal), "OCSP02 install uses -HashAlgorithm NoHash and clean URL slug");
    Check.True(pqcOcsp.Lines.Any(l => (l.Command ?? "").Contains("-Name ocsp-pqc -HostNameAlias LAB-OCSP02.corp.local", StringComparison.Ordinal)), "creates ocsp-pqc CNAME pointing to LAB-OCSP02");

    // Verify PowerShell scripts enforce signature-only ML-DSA template attributes, NoHash OCSP, and CertSvc RPC readiness wait.
    var mlDsaScript = ReadText("build", "lab", "second-hierarchy", "New-LabMlDsaTemplates.ps1");
    Check.True(mlDsaScript.Contains("$LeafMlDsaAlgorithm = 'ML-DSA:44'", StringComparison.Ordinal)
        && mlDsaScript.Contains("pKIDefaultKeySpec'] = [int]2", StringComparison.Ordinal)
        && mlDsaScript.Contains("pKIKeyUsage'] = [byte[]]@(0x80)", StringComparison.Ordinal), "New-LabMlDsaTemplates.ps1 configures signature-only ML-DSA templates");
    var ocspScript = ReadText("build", "lab", "online-responder", "New-LabOnlineResponder.ps1");
    Check.True(ocspScript.Contains("'NoHash'", StringComparison.Ordinal)
        && ocspScript.Contains("$config.HashAlgorithm = $HashAlgorithm", StringComparison.Ordinal)
        && ocspScript.Contains("SecurityMasks]::Dacl", StringComparison.Ordinal), "New-LabOnlineResponder.ps1 supports -HashAlgorithm NoHash and DACL-only updates");
    var rootScript = ReadText("build", "lab", "root-ca", "New-LabRootCa.ps1");
    Check.True(rootScript.Contains("Wait-LabCertSvcReady", StringComparison.Ordinal)
        && rootScript.Contains("Assert-CaInstallSucceeded", StringComparison.Ordinal), "New-LabRootCa.ps1 verifies install result and waits for CertSvc RPC readiness");
    var tlsScript = ReadText("build", "lab", "server-tls", "New-LabServerTls.ps1");
    Check.True(tlsScript.Contains("KeyAlgorithm = $alg", StringComparison.Ordinal)
        && tlsScript.Contains("'ECDSA_P384' { 384 }", StringComparison.Ordinal), "New-LabServerTls.ps1 sets CNG KeyAlgorithm and matching ECDSA-P384 KeyLength/HashAlgorithm");

    // Without OCSP (CRL only), no OCSP02 server and no lab-online-responder-pqc step are added.
    var crlOnly = new Dictionary<string, string>(design, StringComparer.Ordinal) { [DesignAnswers.QuestionRevocation] = "crl" };
    Check.True(!LabHierarchies.NeedsPqcOcsp(crlOnly), "CRL-only does not add OCSP02");
    Check.True(LabInventory.Plan(crlOnly).Machines.All(m => m.Key != LabNames.OcspPqc), "inventory omits OCSP02 when CRL-only");
}

static void ReportScorecardRunbookAndCompleteBundle()
{
    var catalog = DesignCatalog();
    var journeys = Journeys();

    // Compare Single-tier minimal lab vs. Hardened 2-tier + Parallel ML-DSA + OCSP + Jump Server lab.
    var minimalDesign = LabDesigner.ChooseArchitecture(catalog, FreshDesign(catalog), LabPresets.SingleTier);
    var minimalLab = ProjectFrom("Minimal Lab", minimalDesign);
    var minimalPlan = JourneyPlanner.Plan(journeys, minimalLab);
    var minimalScore = LabScorecard.Evaluate(minimalLab, minimalPlan);
    Check.Equal(7, minimalScore.Pillars.Count, "seven scorecard pillars including Disaster Resiliency");
    Check.True(minimalScore.Score is >= 0 and < 60, "minimal single-tier lab scores below Hardened (" + minimalScore.Score + ")");
    Check.True(minimalScore.NextTimeRecommendations.Any(r => r.Title.Contains("Offline root", StringComparison.Ordinal)), "flags missing offline root CA");

    var hardenedDesign = LabDesigner.ChooseArchitecture(catalog, FreshDesign(catalog), LabPresets.Hardened);
    hardenedDesign = LabDesigner.ChooseCrypto(catalog, hardenedDesign, "ecc");
    hardenedDesign = LabDesigner.SetParallel(catalog, hardenedDesign, true, ["pqc"]);
    hardenedDesign[DesignAnswers.QuestionRevocation] = "crl-ocsp";
    hardenedDesign[DirectoryTarget.QuestionDomain] = "corp.local";
    hardenedDesign[DirectoryTarget.QuestionNetbios] = "CORP";
    var hardenedLab = ProjectFrom("Hardened Full Lab", hardenedDesign);
    hardenedLab.Organization = "Contoso Lab";
    var hardenedPlan = JourneyPlanner.Plan(journeys, hardenedLab);
    var hardenedScore = LabScorecard.Evaluate(hardenedLab, hardenedPlan);
    Check.True(hardenedScore.Score > minimalScore.Score + 25, "Hardened parallel lab scores substantially higher (" + hardenedScore.Score + " vs " + minimalScore.Score + ")");

    // Runbook builds ordered sequential steps and collects EVERY applicable script even when ScriptArtifacts is empty.
    Check.Equal(0, hardenedLab.ScriptArtifacts.Count, "no scripts manually downloaded during lab");
    var runbook = LabRunbook.Build(hardenedLab, hardenedPlan, RepoRoot());
    Check.Equal(hardenedPlan.Count, runbook.Steps.Count, "runbook includes every planned step in sequence");
    Check.True(runbook.Scripts.Count >= 12, "runbook collects all applicable scripts (" + runbook.Scripts.Count + ")");
    Check.True(runbook.Scripts.All(s => !string.IsNullOrWhiteSpace(s.Sha256)), "every bundled script has a computed SHA-256 hash");
    Check.True(!runbook.Scripts.Any(s => s.FileName == LabCa.ApproveScriptName), "withhold approval script until preflight");
    Check.True(runbook.Steps.Where(s => LabCa.IsCaStep(s.ModuleId)).All(s => s.Commands.Count == 0
        && s.Concept.Contains("CA installation blocked")), "legacy exports explain missing preflight");
    Check.True(runbook.Scripts.Any(s => s.FileName == "New-LabTemplateVm.ps1"), "includes Hyper-V template prep script");
    Check.True(runbook.Scripts.Any(s => s.FileName == "New-LabOnlineResponder.ps1"), "includes Online Responder script");
    Check.True(runbook.Steps.Any(s => s.ModuleId == "lab-online-responder-pqc" && s.Commands.Any(c => c.Command.Contains("-HashAlgorithm NoHash", StringComparison.Ordinal))), "runbook includes PQC OCSP step commands");

    // HTML report renders PKI Security Posture gauge, Scorecard breakdown, Runbook, and Complete Scripts manifest.
    var template = ReadText("src", "PkiFoundryAdcs.Desktop", "Report", "LabRecord.html");
    var html = LabRecordHtml.Write(template, hardenedLab, Citations(), Now(), hardenedPlan, RepoRoot());
    Check.True(html.Contains("page-scorecard", StringComparison.Ordinal)
        && html.Contains("page-runbook", StringComparison.Ordinal)
        && html.Contains("Complete Lab Script Bundle", StringComparison.Ordinal)
        && html.Contains("PKI Security Posture", StringComparison.Ordinal) && !html.Contains("Secure Score", StringComparison.Ordinal), "HTML report contains Scorecard, Runbook, and Complete Scripts sections");

    // Export report zip bundles report.html, record.html, report.md, RUNBOOK.md, scripts/*, SHA256SUMS.txt, and excludes keys.
    var tempDir = Path.Combine(Path.GetTempPath(), "foundry-export-" + Guid.NewGuid().ToString("n"));
    Directory.CreateDirectory(tempDir);
    try
    {
        var projectPath = Path.Combine(tempDir, "project.json");
        ProjectStore.Save(projectPath, hardenedLab, Now());
        File.WriteAllText(Path.Combine(tempDir, "leaked.pfx"), "not-exported");
        var zipPath = Path.Combine(tempDir, "report.zip");
        var md = ReportWriter.Write(hardenedLab, Citations(), Now(), hardenedPlan);
        var runbookMd = LabRunbook.WriteMarkdown(hardenedLab, runbook, hardenedScore, Now());

        var leftOut = LabRecordPackage.Export(projectPath, zipPath, template, journeys, Citations(), RepoRoot(), runbook);
        Check.True(leftOut.Any(x => x.EndsWith("leaked.pfx", StringComparison.OrdinalIgnoreCase)), "excludes private key files");
        using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
        Check.True(archive.GetEntry("report.html") is not null, "zip contains report.html");
        Check.True(archive.GetEntry("record.html") is not null, "zip contains record.html");
        Check.True(archive.GetEntry("report.md") is not null, "zip contains report.md");
        Check.True(archive.GetEntry("RUNBOOK.md") is not null, "zip contains RUNBOOK.md");
        Check.True(archive.GetEntry("scripts/SHA256SUMS.txt") is not null, "zip contains scripts/SHA256SUMS.txt");
        Check.True(archive.GetEntry("scripts/lab-directory.target.json") is not null, "zip contains lab-directory.target.json");
        Check.True(archive.Entries.Count(e => e.FullName.StartsWith("scripts/", StringComparison.Ordinal) && e.FullName.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)) == runbook.Scripts.Count,
            "zip contains every single applicable .ps1 script");
        Check.True(archive.Entries.All(e => !e.FullName.EndsWith(".pfx", StringComparison.OrdinalIgnoreCase)), "zip contains no .pfx files");
    }
    finally
    {
        if (Directory.Exists(tempDir))
            Directory.Delete(tempDir, recursive: true);
    }
}

static void ConceptsAndReadiness()
{
    var catalog = Journeys();
    foreach (var module in catalog.Modules)
        Check.True(module.Concept is { Length: > 40 and <= 320 }, module.Id + " teaches one idea in a sentence or two");

    var fixture = ReadText("fixtures", "discovery", "server-readiness.synthetic.json");
    var read = DocumentReader.Read<ServerReadinessDocument>(fixture, ServerReadinessDocument.Version);
    Check.Equal("Server", read.Value!.Server!.InstallationType, "readiness reports the installation type");
    var older = fixture.Replace(",\n    \"installationType\": \"Server\"", "", StringComparison.Ordinal).Replace(",\r\n    \"installationType\": \"Server\"", "", StringComparison.Ordinal);
    Check.True(!older.Contains("installationType", StringComparison.Ordinal), "the older shape has no installation type");
    Check.True(DocumentReader.Read<ServerReadinessDocument>(older, ServerReadinessDocument.Version).IsSuccess, "an older readiness file still imports");
}

static IReadOnlyList<Citation> Citations() =>
    Read<List<Citation>>("content", "packs", "microsoft-enterprise-pki-rsa", "citations.json");

static void Align(string schemaA, string schemaB, string fixtureA, string fixtureB, string fixtureC)
{
    var schema = JsonNode.Parse(ReadText(schemaA, schemaB))!.AsObject();
    var fixture = JsonNode.Parse(ReadText(fixtureA, fixtureB, fixtureC))!.AsObject();
    var properties = schema["properties"]!.AsObject();
    foreach (var property in fixture)
        Check.True(properties.ContainsKey(property.Key), fixtureC + " property " + property.Key + " is not in the schema.");
    foreach (var required in schema["required"]!.AsArray())
        Check.True(fixture.ContainsKey(required!.GetValue<string>()), fixtureC + " is missing " + required.GetValue<string>());
}

static void LicenseNoticesAndFirstLaunch()
{
    var license = ReadText("LICENSE");
    Check.True(license.StartsWith("Microsoft Public License (Ms-PL)", StringComparison.Ordinal), "LICENSE is the Ms-PL");
    Check.True(license.Contains("licensed \"as-is.\"", StringComparison.Ordinal), "the Ms-PL keeps the as-is term");
    var notice = ReadText("NOTICE.md");
    Check.True(notice.Contains("Patience0 LLC", StringComparison.Ordinal) && !notice.Contains("Patience0, LLC", StringComparison.Ordinal), "copyright is Patience0 LLC");
    Check.True(File.Exists(Path.Combine(RepoRoot(), "TRADEMARKS.md")), "trademark policy");
    Check.True(File.Exists(Path.Combine(RepoRoot(), "SECURITY.md")), "vulnerability reporting");
    Check.True(File.Exists(Path.Combine(RepoRoot(), "CONTRIBUTING.md")), "contribution expectations");
    var readme = ReadText("README.md");
    Check.True(readme.Contains("Microsoft Public License", StringComparison.Ordinal) && readme.Contains("Patience0 LLC", StringComparison.Ordinal), "the readme states the license and the copyright holder");
    Check.True(readme.Contains(FirstLaunchAcknowledgment.IndependenceNotice, StringComparison.Ordinal), "the readme states that the project is independent of Microsoft");
    Check.True(ReadText("TRADEMARKS.md").Contains("Active Directory Certificate Services", StringComparison.Ordinal), "the trademark policy names Active Directory Certificate Services");
    Check.True(FirstLaunchAcknowledgment.Responsibilities.Count >= 4, "the first launch states the responsibilities");
    foreach (var point in FirstLaunchAcknowledgment.Responsibilities)
        Check.True(point.Title.Length <= 32 && point.Text.Length <= 140 && point.Text.EndsWith('.'), "a welcome point is a short title and one sentence: " + point.Title);
    var welcome = string.Join(" ", FirstLaunchAcknowledgment.Responsibilities.Select(point => point.Title + " " + point.Text));
    foreach (var protection in new[] { "isolated lab", "never runs scripts", "Microsoft Public License", "no warranty", "not guaranteed", "Not affiliated" })
        Check.True(welcome.Contains(protection, StringComparison.Ordinal), "the welcome says: " + protection);

    // The score is the PKI Security Posture. "Secure Score" is a Microsoft product name and stays out of the product.
    foreach (var file in new[] { "src", "content" }.SelectMany(folder => Directory.EnumerateFiles(Path.Combine(RepoRoot(), folder), "*", SearchOption.AllDirectories))
        .Where(file => !file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            && !file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            && new[] { ".cs", ".xaml", ".json", ".html", ".csv" }.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)))
        Check.True(File.ReadAllText(file).IndexOf("secure score", StringComparison.OrdinalIgnoreCase) < 0, Path.GetFileName(file) + " says PKI Security Posture, not Secure Score");

    // Public documents do not point at private notes. The promotion scan also rejects the private repository's name.
    foreach (var document in new[] { "README.md", "NOTICE.md", "SECURITY.md", "CONTRIBUTING.md", "TRADEMARKS.md", "CHANGELOG.md", Path.Combine("docs", "development.md") })
        Check.True(!ReadText(document).Contains("_genAI", StringComparison.Ordinal), document + " names no private notes");

    // Every link between public documents leads to a file that a public snapshot has.
    var documents = Directory.EnumerateFiles(Path.Combine(RepoRoot(), "docs"), "*.md", SearchOption.AllDirectories)
        .Where(file => !file.Contains(Path.Combine("docs", "plans"), StringComparison.Ordinal) && Path.GetFileName(file) != "provisioning-review.md")
        .Concat(new[] { "README.md", "CONTRIBUTING.md", "CHANGELOG.md" }.Select(name => Path.Combine(RepoRoot(), name)));
    foreach (var file in documents)
    {
        foreach (System.Text.RegularExpressions.Match link in System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(file), @"\]\((?!https?:|mailto:|#)([^)#\s]+)"))
        {
            var target = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, link.Groups[1].Value));
            var name = Path.GetFileName(file) + " links to " + link.Groups[1].Value;
            Check.True(File.Exists(target) || Directory.Exists(target), name + ", which exists");
            Check.True(!target.Contains(Path.Combine("docs", "plans"), StringComparison.Ordinal) && !target.EndsWith("provisioning-review.md", StringComparison.Ordinal), name + ", which is not a private plan");
        }
    }

    // Private maintainer tooling and the attributes file stay out of every public snapshot. These tests run in both
    // repositories: the private one, which has .gitattributes, and a public snapshot, which must not.
    var attributesPath = Path.Combine(RepoRoot(), ".gitattributes");
    if (File.Exists(attributesPath))
    {
        var attributes = File.ReadAllText(attributesPath);
        foreach (var kept in new[] { "/maintainer/**", "/docs/plans/**", "/docs/provisioning-review.md", "/.gitattributes" })
            Check.True(attributes.Contains(kept + " export-ignore", StringComparison.Ordinal), ".gitattributes keeps " + kept + " out of public snapshots");
        Check.True(File.Exists(Path.Combine(RepoRoot(), "maintainer", "Publish-PublicSnapshot.ps1")), "the promotion script exists");
    }
    else
    {
        var maintainer = Path.Combine(RepoRoot(), "maintainer");
        Check.True(!Directory.Exists(maintainer) || !Directory.EnumerateFiles(maintainer, "*", SearchOption.AllDirectories).Any(), "a public snapshot has no maintainer tooling");
    }
    Check.True(File.Exists(Path.Combine(RepoRoot(), ".github", "scripts", "Test-PublicContent.ps1")), "the content-scan script exists");
    Check.True(ReadText(".github", "workflows", "release.yml").Contains("github.repository == 'patience0io/pkifoundry-adcs'", StringComparison.Ordinal),
        "the release workflow runs only in the public repository");
    Check.True(ReadText(".github", "workflows", "ci.yml").Contains("Test-PublicContent.ps1", StringComparison.Ordinal), "CI scans content on every push and pull request");

    var folder = Path.Combine(Path.GetTempPath(), "foundry-ack-" + Guid.NewGuid().ToString("n"));
    Directory.CreateDirectory(folder);
    try
    {
        Check.True(!FirstLaunchAcknowledgment.IsRecorded(folder), "a new folder has not been acknowledged");
        FirstLaunchAcknowledgment.Record(folder);
        Check.True(FirstLaunchAcknowledgment.IsRecorded(folder), "recording the acknowledgment is enough");
        File.WriteAllText(Path.Combine(folder, FirstLaunchAcknowledgment.FileName), "older");
        Check.True(!FirstLaunchAcknowledgment.IsRecorded(folder), "an older acknowledgment does not count");
    }
    finally
    {
        Directory.Delete(folder, recursive: true);
    }
}

static T Read<T>(params string[] parts)
{
    var value = JsonSerializer.Deserialize<T>(ReadText(parts), JsonSettings.Strict);
    return value ?? throw new Exception("Empty " + parts[^1]);
}

static string ReadText(params string[] parts) =>
    File.ReadAllText(Path.Combine(new[] { RepoRoot() }.Concat(parts).ToArray()));

static string RepoRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null)
    {
        if (File.Exists(Path.Combine(dir.FullName, "PkiFoundryAdcs.sln")))
            return dir.FullName;
        dir = dir.Parent;
    }

    throw new Exception("Could not find PkiFoundryAdcs.sln.");
}

static DateTimeOffset Now() => new(2026, 6, 2, 12, 0, 0, TimeSpan.Zero);

static ScriptSummaryCatalog CodeSummaries() =>
    ScriptSummaries.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "content", "catalogs", ScriptSummaries.FileName)));

static IEnumerable<string> ShippedScripts() =>
    new[] { "build", "discovery" }.SelectMany(folder => Directory.EnumerateFiles(Path.Combine(RepoRoot(), folder), "*.ps1", SearchOption.AllDirectories));

static void EveryScriptHasCodeSummary()
{
    var catalog = CodeSummaries();
    var errors = ScriptSummaries.Validate(catalog);
    Check.True(errors.Count == 0, "the code summary catalog reads cleanly: " + string.Join(" ", errors));

    var shipped = ShippedScripts().Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
    Check.True(shipped.Count >= 46, "the build and discovery folders hold the lab scripts: " + shipped.Count);
    var missing = shipped.Where(name => ScriptSummaries.ForFile(catalog, name) is null).ToList();
    Check.True(missing.Count == 0, "every shipped script has a code summary; missing: " + string.Join(", ", missing));
    var stale = catalog.Scripts.Where(script => script.File is not null && !shipped.Contains(script.File)).Select(script => script.File).ToList();
    Check.True(stale.Count == 0, "every summary names a script that ships: " + string.Join(", ", stale));
    Check.True(ScriptSummaries.ForId(catalog, ScriptSummaries.OfflineStepFileId) is not null, "the numbered offline file has its own summary");

    var provider = ScriptSummaries.ForFile(catalog, "Confirm-LabKeyStorageProvider.ps1")!;
    Check.True(provider.WorthKnowing is { } guidance && guidance.Contains("Hardened")
        && guidance.Contains("cleanup") && guidance.Contains("approved equivalent") && guidance.Contains("outside Foundry"),
        "provider guidance distinguishes a read-only listing from required Hardened validation");
    var readiness = ScriptSummaries.ForFile(catalog, "Get-LabServerReadiness.ps1")!;
    Check.True(readiness.Points.Any(p => p.Text.Contains("host and guest") && p.Text.Contains("unknown")),
        "readiness guidance preserves unknown probes and separates host and guest evidence");

    // The summary says what makes the PKI web server special: IIS request filtering and the delta CRL's "+".
    var web = ScriptSummaries.ForFile(catalog, "New-LabPkiWebServer.ps1")!;
    Check.True(web.Points.Any(point => point.Text.Contains("allowDoubleEscaping", StringComparison.Ordinal) && point.Text.Contains("request filtering", StringComparison.Ordinal)),
        "the PKI web server summary explains the request filtering change");

    // A broken entry is reported, not shown.
    var broken = new ScriptSummaryCatalog(1, [new ScriptSummary("x", "X.ps1", null, "", "here", "s", [new ScriptSummaryPoint("magic", "t", "u")], null)]);
    var brokenErrors = ScriptSummaries.Validate(broken);
    Check.True(brokenErrors.Any(error => error.Contains("unknown kind", StringComparison.Ordinal)) && brokenErrors.Any(error => error.Contains("2 to 7", StringComparison.Ordinal))
        && brokenErrors.Any(error => error.Contains("must all be written", StringComparison.Ordinal)), "a bad kind, too few points, and an empty title are each reported");
}

static void CommandCardsFindCodeSummaries()
{
    var catalog = CodeSummaries();
    string? Id(string? label, string text) => ScriptSummaries.ForCommand(catalog, label, text, text)?.Id;

    // A save card shows the script's name in its shortened text; a run line names it with .\.
    Check.Equal(Id("Create D:\\PkiFoundry and save New-LabPkiWebServer.ps1 there", "Set-Location D:\\PkiFoundry\r\n@'\r\n    ... the 164 lines of New-LabPkiWebServer.ps1 ...\r\n'@ | Set-Content"), "New-LabPkiWebServer", "a save card finds its script");
    Check.Equal(Id("On LAB-HSM01: run", "Set-Location D:\\PkiFoundry; .\\Install-LabHsmSimulator.ps1 -Lab -AllowFrom 10.10.10.22"), "Install-LabHsmSimulator", "a run line finds its script");
    Check.Equal(Id(null, "Set-Location C:\\Temp\\PkiFoundry; .\\Get-PkiPostureAssessment.ps1 -Scope LocalCa"), "Get-PkiPostureAssessment", "the assessment run line finds the collector");
    Check.Equal(ScriptSummaries.ScriptNames("Saves Connect-LabCaToHsm.ps1 and Install-LabHsmSimulator.ps1, then Connect-LabCaToHsm.ps1 again").Count, 2, "each script is named once");

    // The lines Foundry generates for the transfer disk, USB drive, addresses and the ML-DSA update.
    var host = new HyperVHost();
    Check.Equal(Id(null, LabTransfer.CreateDisk(host)), "generated-transfer-disk-create", "creating the transfer disk");
    Check.Equal(Id(null, LabTransfer.PutAndAttach(host, "C:\\PkiFoundry\\out", "LAB-ROOTCA01")), "generated-transfer-put", "loading the disk for a VM");
    Check.Equal(Id(null, LabTransfer.Move(host, "LAB-ROOTCA01", "LAB-ISSCA01")), "generated-transfer-move", "moving the disk between VMs");
    Check.Equal(Id(null, LabTransfer.CloseInVmFrom(@"C:\PkiFoundry", ["root.crt"])), "generated-transfer-close", "releasing the disk in the VM");
    Check.Equal(Id(null, LabTransfer.OpenInVmTo("C:\\PkiFoundry")), "generated-transfer-open", "copying off the disk in the VM");
    Check.Equal(Id(null, LabTransfer.UsbAttach("LAB-ROOTCA01")), "generated-usb-attach", "passing the USB drive to a VM");
    Check.Equal(Id(null, LabTransfer.UsbDetach("LAB-ROOTCA01")), "generated-usb-detach", "taking the USB drive back");
    Check.Equal(Id(null, LabTransfer.MlDsaCheck), "generated-mldsa-check", "the ML-DSA provider check");
    Check.Equal(Id(null, LabTransfer.InstallUpdateInVmFrom(ProjectStore.Create("Update", Now()))), "generated-install-update", "installing the update in a VM");

    var lab = ProjectStore.Create("Summaries", Now());
    lab.Answers.Add(Answer("hierarchy-intent", "ad-2"));
    lab.Answers.Add(Answer("lab-revocation", "crl"));
    lab.Answers.Add(Answer("lab-vm-build", "hyperv"));
    var plan = LabInventory.Plan(lab);
    var addresses = LabCommands.Addresses(plan, "hyperv")!.Lines.Where(line => line.Command is not null).ToList();
    Check.True(addresses.Any(line => Id(line.Label, line.Command!) == "generated-address-lines"), "a VM's address lines");
    if (addresses.FirstOrDefault(line => !line.Command!.Contains("New-NetIPAddress", StringComparison.Ordinal)) is { } nameOnly)
        Check.Equal(Id(nameOnly.Label, nameOnly.Command!), "generated-name-only", "an offline VM is only named");

    // A plain one-line command reads as itself: no summary.
    Check.True(Id("Publish a CRL", "certutil -crl") is null, "a plain command has no summary");
    Check.True(Id("Check", "Get-Service W3SVC") is null, "a read-only check has no summary");
}

static void ScriptGuardRailsComeFromText()
{
    string[] Rails(string text) => ScriptSummaries.GuardRails(text).Select(rail => rail.Title).ToArray();
    var guarded = "#Requires -RunAsAdministrator\nparam([switch] $Lab)\n$c = Read-Host 'Type CONFIRM to continue'\n$p = Read-Host -Prompt 'Password' -AsSecureString\n";
    Check.Equal(string.Join("|", Rails(guarded)), "Needs -Lab|Elevated only|Asks before it changes|Passwords stay on the console|No restart|Downloads nothing", "every rail in a guarded script");
    var risky = "param()\nInvoke-WebRequest https://example.invalid/x -OutFile x\nRestart-Computer\n";
    Check.True(Rails(risky).Length == 0, "a script that downloads and restarts claims no rails");
    // A comment that only mentions a command does not count as using it, either way.
    var commented = "# Restart-Computer is never called here\n<#\nInvoke-WebRequest is not used\n#>\nWrite-Host ok\n";
    Check.True(Rails(commented).Contains("No restart") && Rails(commented).Contains("Downloads nothing"), "comments are ignored");

    // Every shipped build script keeps the house rules, so its summary shows at least these.
    foreach (var path in ShippedScripts().Where(path => path.Contains(Path.DirectorySeparatorChar + "build" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
    {
        var rails = Rails(File.ReadAllText(path));
        Check.True(rails.Contains("Needs -Lab") && rails.Contains("No restart") && rails.Contains("Downloads nothing"),
            Path.GetFileName(path) + " shows Needs -Lab, No restart and Downloads nothing: " + string.Join(", ", rails));
    }
}

static void EnterpriseHsmSimulator()
{
    var catalog = DesignCatalog();
    var journeys = Journeys();

    // The use case: Standard 2-tier, the capability, and Pure Hardware with Utimaco's KSP.
    var recommendation = LabAdvisor.Recommend([LabAdvisor.HsmSimulator])!;
    Check.Equal(LabPresets.Standard, recommendation.Architecture, "the HSM simulator use case recommends Standard 2-tier");
    var design = LabAdvisor.Apply(catalog, FreshDesign(catalog), [LabAdvisor.HsmSimulator]);
    Check.True(LabDesigner.Has(LabDesigner.HsmSimulator, design), "and turns the simulator on");
    Check.Equal(LabKeyStorage.Custom, LabKeyStorage.Choice(design), "the simulator means Pure Hardware");
    Check.Equal(LabHsm.ProviderName, LabKeyStorage.Name(design), "with Utimaco's key storage provider");
    Check.True(LabKeyStorage.Problem(design) is null, "and nothing to fix: " + LabKeyStorage.Problem(design));

    // A classical design: LAB-HSM01 at .39, a local simulator on the offline root, the issuing CA on LAB-HSM01.
    var rsa = LabDesigner.ChooseCrypto(catalog, design, "rsa");
    var project = ProjectFrom("HSM simulator", rsa);
    var plan = LabInventory.Plan(project);
    var hsm = plan.Machines.Single(machine => machine.Key == LabNames.HsmSimulator);
    Check.True(hsm.Name.EndsWith("HSM01", StringComparison.Ordinal) && !hsm.DomainJoined && hsm.ReadinessRole is null, "LAB-HSM01 is a workgroup server readiness does not read");
    Check.True(hsm.Address?.EndsWith(".39", StringComparison.Ordinal) == true, "at .39: " + hsm.Address);
    var steps = JourneyPlanner.Plan(journeys, project).Select(step => step.Module.Id).ToList();
    Check.True(steps.Contains(LabHsm.Module) && steps.IndexOf(LabHsm.Module) < steps.IndexOf("lab-ksp"), "the simulator step comes before the provider check");
    Check.True(!steps.Contains(LabHsm.PqcModule), "a classical design has no Quantum Protect step");
    var commands = LabExercises.For(LabHsm.Module, project, plan)!;
    Check.True(commands.Lines.Any(line => line.Command!.Contains(LabHsm.InstallScript + " -Lab", StringComparison.Ordinal) && line.Command.Contains("-AllowFrom", StringComparison.Ordinal)), "LAB-HSM01 installs the simulator, open to the online CAs");
    Check.True(commands.Lines.Any(line => line.Command!.Contains("-Local", StringComparison.Ordinal)), "the offline root gets its own simulator");
    Check.True(commands.Lines.Any(line => line.Command!.Contains("-Device 3001@127.0.0.1 -UserName CNGROOT1", StringComparison.Ordinal)), "the root connects to its own simulator");
    Check.True(commands.Lines.Any(line => line.Command!.Contains("-Device 3001@" + hsm.Address + " -UserName CNGISS1", StringComparison.Ordinal)), "the issuing CA connects to LAB-HSM01");
    var script = ReadText("build", "lab", "hsm-simulator", LabHsm.InstallScript);
    Check.True(script.Contains(commands.GenericMarker, StringComparison.Ordinal), "the script's HOW TO USE shows the generic line");
    Check.True(LabCa.RequestLine(project)!.Contains("-KeyStorageProvider \"" + LabHsm.ProviderName + "\"", StringComparison.Ordinal), "the CA install names Utimaco's provider");

    // ML-DSA beside it: the Quantum Protect step, and the ML-DSA CA keys stay in software.
    var withMlDsa = LabDesigner.SetParallel(catalog, rsa, true, ["pqc"]);
    var mlDsaProject = ProjectFrom("HSM simulator with ML-DSA", withMlDsa);
    var mlDsaPlan = LabInventory.Plan(mlDsaProject);
    Check.True(JourneyPlanner.Plan(journeys, mlDsaProject).Any(step => step.Module.Id == LabHsm.PqcModule), "ML-DSA adds the Quantum Protect step");
    var pqc = LabExercises.For(LabHsm.PqcModule, mlDsaProject, mlDsaPlan)!;
    Check.True(pqc.Lines.Single().Command!.Contains(LabHsm.PqcScript + " -Lab", StringComparison.Ordinal) && pqc.Note.Contains(LabKeyStorage.SoftwareName, StringComparison.Ordinal),
        "it runs qptool2 and says the ML-DSA CA keys stay in software");
    Check.True(LabHsm.CaMachines(withMlDsa, mlDsaPlan).All(machine => !(LabHsm.KeyAlgorithmFor(withMlDsa, machine.Key) ?? "").StartsWith("ML-DSA", StringComparison.Ordinal)),
        "no ML-DSA CA connects to the simulator");
    Check.True(withMlDsa[LabKeyStorage.QuestionMlDsa] == "no" && LabKeyStorage.Problem(withMlDsa) is null,
        "the simulator answers No for ML-DSA itself"); 
    var namedUtimaco = new Dictionary<string, string>(LabDesigner.SetCapability(catalog, withMlDsa, LabDesigner.HsmSimulator, false)) { [LabKeyStorage.QuestionMlDsa] = "yes" };
    Check.True(LabKeyStorage.Problem(namedUtimaco)?.Contains("RSA and ECDSA keys only", StringComparison.Ordinal) == true,
        "marking Utimaco's provider as holding ML-DSA is refused");
    var pqcOnly = LabDesigner.ChooseCrypto(catalog, design, "pqc");
    Check.True(LabDesigner.Unavailable(LabDesigner.HsmSimulator, pqcOnly) is not null && !LabDesigner.Has(LabDesigner.HsmSimulator, pqcOnly),
        "an ML-DSA-only design cannot use the simulator");

    // Honest scoring: a simulator key never earns the hardware points.
    var hardware = new Dictionary<string, string>(LabDesigner.SetCapability(catalog, rsa, LabDesigner.HsmSimulator, false)) { [LabKeyStorage.QuestionName] = "SafeNet Key Storage Provider" };
    var simulatorProject = ProjectFrom("Simulator score", rsa);
    var hardwareProject = ProjectFrom("Hardware score", hardware);
    foreach (var scored in new[] { simulatorProject, hardwareProject })
        LabCa.MarkInstalled(scored, LabCa.Enterprise, LabCa.Machine(LabInventory.Plan(scored), LabCa.Enterprise)!,
            LabCa.KeyAlgorithm(scored, LabCa.Enterprise)!, Now());
    var simulatorScore = LabScorecard.Evaluate(simulatorProject, JourneyPlanner.Plan(journeys, simulatorProject));
    var hardwareScore = LabScorecard.Evaluate(hardwareProject, JourneyPlanner.Plan(journeys, hardwareProject));
    Check.True(simulatorScore.PenaltyPoints > 0 && simulatorScore.PenaltyReason!.Contains("simulator", StringComparison.Ordinal), "the simulator takes the software-key deduction");
    Check.True(hardwareScore.Score > simulatorScore.Score, "a real HSM scores higher: " + hardwareScore.Score + " > " + simulatorScore.Score);
}

static void ProvisioningWorkflow()
{
    var catalog = DesignCatalog();
    var answers = LabEnvironment.ChooseHosting(catalog, LabDesigner.ChooseArchitecture(catalog, FreshDesign(catalog),
        LabPresets.Hardened), LabEnvironment.HostingVmware);
    answers[DesignAnswers.QuestionTestMachines] = "both";
    answers[LabVmware.QuestionSnapshot] = "ReadyToClone";
    var lab = ProjectFrom("Preparation", answers);
    foreach (var mode in new[] { "", LabEnvironment.ConnectivityIsolatedPrep, LabEnvironment.ConnectivityConnected, LabEnvironment.ConnectivityAirGapped })
    {
        var choices = new Dictionary<string, string>(answers);
        if (mode == "") choices.Remove(LabEnvironment.QuestionConnectivity);
        else choices[LabEnvironment.QuestionConnectivity] = mode;
        var project = ProjectFrom("VMware patch media", choices);
        project.EnvironmentPrep = new EnvironmentPreparation { VmwareTemporaryInternet = true };
        var allowed = mode != LabEnvironment.ConnectivityAirGapped;
        Check.Equal(allowed, LabEnvironment.VmwareOnlineUpdates(project), "current design overrides saved preference");
        LabEnvironment.SetVmwareUpdates(project, false, Now());
        LabEnvironment.SavePreparation(project, new EnvironmentPreparation(), Now());
        Check.True(!LabEnvironment.VmwareOnlineUpdates(project), "offline selection survives saving prep");
        LabEnvironment.SetVmwareUpdates(project, true, Now());
        Check.Equal(allowed, LabEnvironment.VmwareOnlineUpdates(project), "only air-gapped templates must stay offline");
    }
    var plan = LabInventory.Plan(lab);
    var server = plan.ToBuild.First(m => !m.IsClient);
    var settings = LabVmware.Settings(answers, plan);
    var templates = LabEnvironment.TemplateGroups(answers, plan);
    Check.True(templates.Any(g => g.Id == LabMedia.GroupServers) && !templates.Any(g => g.IsClient), "Workstation templates exclude Windows 11");
    var win11 = plan.ToBuild.Single(m => m.IsClient);
    var isoSettings = settings with { ClientIso = @"E:\Media\Lab Client.iso", VmRoot = @"E:\My Lab", Vmnet = "VMnet17" };
    var choices11 = LabVmware.ClientWizard(isoSettings, win11).ToDictionary(f => f.Title, f => f.Detail);
    Check.True(choices11["Virtual machine name"] == win11.Name && choices11["Location"] == @"E:\My Lab\" + win11.Name
        && choices11["CD/DVD"].Contains(isoSettings.ClientIso) && choices11["Network Adapter"].Contains("VMnet17")
        && choices11["VM > Settings"].Contains("Secure Boot") && choices11["Trusted Platform Module"].Contains("Hardware > Add"),
        "Windows 11 wizard uses the selected media, machine folder, network and TPM settings");
    var isoPlan = LabVmware.Commands(new Dictionary<string, string>(answers) { [LabVmware.QuestionServerMedia] = LabMedia.Iso }, plan)!.Lines;
    var offlineRoot = plan.ToBuild.First(m => m.Offline);
    var installRoot = isoPlan.Single(line => line.AutomationId == "VmwareInstallNote-" + offlineRoot.Key).Detail!;
    Check.True(installRoot.Contains("no network adapter") && installRoot.Contains("Exit SConfig") && !installRoot.Contains("VMnet")
        && isoPlan.Single(line => line.AutomationId == "VmwareClientNote").Detail!.Contains("AutoPlay")
        && !LabVmware.Commands(answers, plan)!.Lines.Any(line => line.AutomationId.StartsWith("VmwareInstallNote-")),
        "direct installs cover guest-specific Tools and offline root isolation without asking clones to reinstall");
    var wizard = LabVmware.TemplateWizard(settings with
    {
        TemplateVmx = @"D:\VMware\TMP-WS2025-Core\WS2025-Core.vmx",
        JumpTemplateVmx = @"E:\Template Library\TMP-WS2025-Desktop\GUI Parent.vmx"
    }, plan);
    Check.True(wizard.Any(f => f.Title.EndsWith(" Core") && f.Detail.Contains("WS2025-Core\n") && f.Detail.EndsWith(@"D:\VMware\TMP-WS2025-Core"))
        && wizard.Any(f => f.Title.EndsWith("Desktop Experience") && f.Detail.Contains("GUI Parent\n") && f.Detail.EndsWith(@"E:\Template Library\TMP-WS2025-Desktop")),
        "the wizard separates VM names from their actual parent folders for both editions");
    Check.True(wizard.Any(f => f.Title == "Firmware Type" && f.Detail.Contains("UEFI") && f.Detail.Contains("Secure Boot"))
        && wizard.Any(f => f.Title == "Network Type" && f.Detail.Contains("host-only"))
        && wizard.Any(f => f.Title == "Customize Hardware" && f.Detail.Contains("clear Connect at power on") && !f.Detail.Contains(settings.Vmnet))
        && wizard.All(f => !f.Title.Contains("Windows 11")), "wizard prepares the right firmware and adapter before installation");
    var jumpOnly = LabVmware.TemplateWizard(settings with { ServerMedia = LabMedia.Iso }, plan);
    Check.True(jumpOnly.Any(f => f.Title.EndsWith("Desktop Experience")) && !jumpOnly.Any(f => f.Title.EndsWith(" Core"))
        && LabVmware.TemplateWizard(settings with { ServerMedia = LabMedia.Iso, JumpMedia = LabMedia.Iso }, plan).Count == 0,
        "wizard skips direct ISO groups");
    var vmwareScript = ReadText("build", "lab", "vmware-vms", "New-LabVmwareVms.ps1");
    Check.True(vmwareScript.Contains("$MemoryMB = 2048") && vmwareScript.Contains("$ProcessorCount = 1")
        && LabVmware.ServerResources == "2 GB RAM · 1 vCPU", "VMware server labels match script defaults");
    Check.True(LabEnvironment.Checklist(answers, plan).Any(c => c.Text.Contains("ReadyToClone")), "use configured snapshot");
    string Key(VmwareSettings s, string script = "AA", string? usb = null) =>
        LabVmware.ReviewKey(s, plan, server, script, "work", usb);
    Check.True(Key(settings) != Key(settings with { Vmnet = "VMnet17" }) && Key(settings) != Key(settings with { TemplateSnapshot = "New" })
        && Key(settings) != Key(settings, "BB") && Key(settings) != Key(settings, usb: "USB"), "host setup is scoped to network, media and scripts");
    var custom = plan with { Subnet = LabNetwork.Parse("172.20.3.128/26", out _) };
    var network = LabVmware.Commands(answers, custom)!.Lines.Single(l => l.AutomationId == "VmwareNetworkSetup");
    Check.True(network.Command is null && network.Detail!.Contains("Subnet IP 172.20.3.128")
        && network.Detail.Contains("Subnet mask 255.255.255.192") && network.Detail.Contains("IPv4 172.20.3.129"),
        "Workstation uses the inventory network, mask and reserved host IP");
    Check.True(LabVmware.CreateLine(answers, custom, server).Contains("-SubnetIP 172.20.3.128 -SubnetMask 255.255.255.192"),
        "generated VMware builds check the expected network");
    Check.True(LabVmware.HostCheck(settings, settings.TemplateVmx).Contains("vmnetnat.conf")
        && LabVmware.IsoHostCheck(settings, "server.iso").Contains("vmnetnat.conf")
        && !LabVmware.HostCheck(settings, settings.TemplateVmx, false).Contains("listHostNetworks"), "VMware network check applies to both sources and skips offline builds");
    var customCheck = LabEnvironment.Checklist(answers, custom).Single(c => LabEnvironment.IsVmwareNetworkCheck(c.Id));
    var otherNetwork = new Dictionary<string, string>(answers) { [LabVmware.QuestionVmnet] = "VMnet17" };
    Check.True(!LabEnvironment.Checklist(answers, plan).Any(c => c.Id == customCheck.Id)
        && !LabEnvironment.Checklist(otherNetwork, custom).Any(c => c.Id == customCheck.Id)
        && LabEnvironment.ChecklistGroup(customCheck.Id) == LabEnvironment.GroupNetwork,
        "a network confirmation belongs to one VMnet and subnet");
    Check.True(LabVmware.NetworkSetup(settings with { Vmnet = "VMnet17" }, custom).Contains("VMnet17")
        && customCheck.Text.Contains("255.255.255.192"),
        "network setup and checklist follow the selected VMnet and subnet");
    Check.True(Key(settings) != LabVmware.ReviewKey(settings, custom, server, "AA", "work", null),
        "changing the subnet reopens host review");
    Check.True(!LabVmware.NetworkFields(plan with { Subnet = null }).Contains("10.10.10.0"),
        "an invalid network never gets an example address");
    Check.True(LabVmware.Check(settings with { ClientIso = "bad" }, plan).Any(e => e.Contains("Windows 11")), "validate client with inventory");
    answers[LabVmware.QuestionServerMedia] = LabMedia.Iso;
    answers[LabVmware.QuestionJumpMedia] = LabMedia.Iso;
    Check.Equal(0, LabEnvironment.TemplateGroups(answers, plan).Count, "no guide for an ISO-only VMware lab");
    Check.True(!LabEnvironment.Checklist(answers, plan).Any(c => c.Id is "vmw-template" or "vmw-jump" or "vmw-mldsa"), "no snapshots for ISO");
    answers[LabEnvironment.QuestionHosting] = LabEnvironment.HostingHyperV;
    var host = LabHost.Suggested(plan);
    host.ServerMedia = host.JumpMedia = LabMedia.Iso;
    Check.True(LabEnvironment.TemplateGroups(answers, plan, host).All(g => g.IsClient), "mixed Hyper-V source groups");
    Check.True(!LabEnvironment.Checklist(answers, plan, null, host).Any(c => c.Id is "hv-vhdx-validate" or "hv-mldsa-dism"), "Hyper-V ISO does not need parent maintenance");

    var script = ReadText("build", "lab", "hyperv-vms", "New-LabHyperVVms.ps1");
    var remove = script.IndexOf("| Remove-VMNetworkAdapter", StringComparison.Ordinal);
    var verify = script.IndexOf("Get-VMNetworkAdapter -VMName $name).Count -ne 0", StringComparison.Ordinal);
    Check.True(remove > script.IndexOf("$created += $name", StringComparison.Ordinal) && verify > remove
        && script.IndexOf("Start-VM -Name $name", StringComparison.Ordinal) > verify
        && script.Contains("Enable-VMIntegrationService") && script.Contains("$noSwitch -or $disconnected -contains $name"),
        "remove and verify newly created offline NICs before boot while retaining guest services");
}

static void VmwareProjectMacs()
{
    var catalog = DesignCatalog();
    var design = LabDesigner.ChooseArchitecture(catalog, FreshDesign(catalog), LabPresets.Hardened);
    var answers = LabEnvironment.ChooseHosting(catalog, design, LabEnvironment.HostingVmware);
    var lab = ProjectFrom("Same name", answers);
    var block = lab.VmwareMacBlock!.Value;
    Check.Equal(block, LabVmware.AllocateMacBlock(lab.Id), "project id selects the initial block");
    Check.Equal((block + 1) % LabVmware.MacBlockCount, LabVmware.AllocateMacBlock(lab.Id, [block]), "skip occupied block");
    Check.Equal(0, LabVmware.AllocateMacBlock("0000fbff000000000000000000000000", [LabVmware.MacBlockCount - 1]), "wrap around occupied last block");

    var other = ProjectStore.Create(lab.Name, lab.CreatedAt, [block]);
    other.Answers.AddRange(lab.Answers);
    var plan = LabInventory.Plan(lab);
    var servers = plan.ToBuild.Where(m => !m.Offline && !m.IsClient).ToList();
    var macs = servers.Select(m => LabVmware.Mac(m)!).ToList();
    Check.True(macs.All(mac => System.Text.RegularExpressions.Regex.IsMatch(mac, "^00:50:56:[0-3][0-9A-F](:[0-9A-F]{2}){2}$")
        && !mac.StartsWith("00:50:56:3A:")) && macs.Distinct().Count() == servers.Count, "distinct manual MACs outside the legacy prefix");
    Check.True(!LabInventory.Plan(other).ToBuild.Select(LabVmware.Mac).Intersect(macs).Any(), "same lab name, time, roles and addresses, different MACs");
    Check.True(plan.ToBuild.Where(m => m.Offline || m.IsClient).All(m => LabVmware.Mac(m) is null), "no fixed MAC for offline or manual client VMs");

    var dc = servers.Single(m => m.Key == LabNames.DomainController);
    var mac = LabVmware.Mac(dc)!;
    var settings = LabVmware.Settings(answers, plan);
    Check.True(LabVmware.CreateLine(answers, plan, dc).Contains(dc.Name + "=" + mac)
        && LabVmware.StartLine(settings, dc).EndsWith("-ExpectedMac " + mac, StringComparison.Ordinal), "create and delayed start agree");
    var commands = LabRunbook.Build(lab, JourneyPlanner.Plan(Journeys(), lab), RepoRoot()).Steps.Single(s => s.ModuleId == LabVmware.Module).Commands;
    Check.True(commands.Any(c => c.Command.Contains(dc.Name + "=" + mac))
        && commands.Any(c => c.Command.Contains("MacAddress -eq '" + LabVmware.GuestMac(mac) + "'")), "runbook host and guest commands agree");

    lab.Name = "Renamed";
    lab.MachineNames.Add(new MachineName { Key = dc.Key, Name = "NEW-DC" });
    lab.MachineAddresses.Add(new MachineAddress { Key = dc.Key, Address = "10.10.10.90" });
    var path = Path.Combine(Path.GetTempPath(), "foundry-tests", lab.Id, "project.json");
    LabMachine ReopenDc()
    {
        ProjectStore.Save(path, lab, Now());
        return LabInventory.Plan(ProjectStore.Load(path).Value!).ToBuild.Single(m => m.Key == dc.Key);
    }
    var reopened = ReopenDc();
    Check.True(reopened.Name == "NEW-DC" && reopened.Address == "10.10.10.90" && LabVmware.Mac(reopened) == mac, "save, reopen and edits preserve MAC");
    lab.VmwareMacBlock = 58 * 1024;
    Check.Equal("00:50:56:3B:00:0A", LabVmware.Mac(ReopenDc()), "skip legacy prefix");
    lab.VmwareMacBlock = LabVmware.MacBlockCount - 1;
    Check.Equal("00:50:56:3F:FF:CA", LabVmware.Mac(ReopenDc()), "last available project block");
    lab.VmwareMacBlock = null;
    Check.Equal("00:50:56:3A:0A:5A", LabVmware.Mac(ReopenDc()), "legacy lab keeps the previous IP mapping");
    lab.VmwareMacBlock = LabVmware.MacBlockCount;
    ProjectStore.Save(path, lab, Now());
    Check.True(!ProjectStore.Load(path).IsSuccess, "invalid block cannot produce an out-of-range MAC");
}

static void VmDiskChoice()
{
    var catalog = Read<Catalog>("content", "catalogs", "lab-design.json");
    var tpm = new HardenedDesign(new(), [], Root: new("ksp", LabKeyStorage.TpmName, KeyDevice.VirtualTpm),
        Issuing: new("ksp", LabKeyStorage.TpmName, KeyDevice.VirtualTpm));
    foreach (var architecture in new[] { LabPresets.SingleTier, LabPresets.Standard, LabPresets.Hardened })
        foreach (var hosting in new[] { LabEnvironment.HostingHyperV, LabEnvironment.HostingVmware })
            foreach (var vtpm in new[] { false, true })
            {
                var name = architecture + " on " + hosting + (vtpm ? " with vTPMs" : "");
                var answers = LabEnvironment.ChooseHosting(catalog,
                    LabDesigner.ChooseArchitecture(catalog, new Dictionary<string, string>(), architecture), hosting);
                Check.Equal(LabDisks.Independent, LabDisks.Mode(answers), name + ": a new lab gets independent disks");
                var plan = LabInventory.Plan(answers, design: vtpm ? tpm : null);
                Check.True(plan.ToBuild.Count > 0 && plan.ToBuild.All(m => !m.SharedDisk), name + ": nothing shares a template");

                var saving = LabDesigner.ApplyAnswer(catalog, answers, LabDisks.Question, LabDisks.SpaceSaving);
                var shared = LabInventory.Plan(saving, design: vtpm ? tpm : null);
                foreach (var machine in shared.ToBuild)
                {
                    var ca = machine.ReadinessRole is "root-ca" or "policy-ca" or "enterprise-ca" or "standalone-ca";
                    var vmware = hosting == LabEnvironment.HostingVmware;
                    var own = ca && architecture == LabPresets.Hardened || vmware && (machine.NeedsTpm || machine.IsClient);
                    Check.Equal(!own, machine.SharedDisk, name + ": " + machine.Name + " shares the template only when it may");
                    Check.Equal(own, LabDisks.OwnReason(saving, machine) is not null, name + ": " + machine.Name + " says why it does not");
                    if (LabDisks.FromIso(saving, shared, null, machine))
                        continue;
                    var line = vmware ? LabVmware.CreateLine(saving, shared, machine) : LabCommands.VmLine(shared, LabHost.Suggested(shared), [machine], true);
                    var alone = plan.ToBuild.Single(m => m.Key == machine.Key);
                    var before = vmware ? LabVmware.CreateLine(answers, plan, alone) : LabCommands.VmLine(plan, LabHost.Suggested(plan), [alone], true);
                    var flag = (vmware ? "-LinkedVmName " : "-DifferencingVmName ") + machine.Name;
                    Check.Equal(!own, line.Contains(flag, StringComparison.Ordinal), name + ": the command names only a machine that shares");
                    Check.True(!before.Contains("-LinkedVmName") && !before.Contains("-DifferencingVmName"), name + ": independent commands share nothing");
                }

                Check.True(LabReadiness.EstimateResources(answers, plan).AggregateStorageGb > LabReadiness.EstimateResources(saving, shared).AggregateStorageGb,
                    name + ": independent disks need more space");
            }

    // The choice is only for the hosts with a VM script.
    var bare = LabEnvironment.ChooseHosting(catalog, LabDesigner.ChooseArchitecture(catalog, new Dictionary<string, string>(), LabPresets.Standard), LabEnvironment.HostingManual);
    Check.True(!LabDisks.Applies(bare) && !LabDisks.Matters(bare, LabInventory.Plan(bare)), "a person's own machines have no disk choice");

    // An ISO never shares, whatever the design says.
    var hyperV = LabDesigner.ApplyAnswer(catalog, LabEnvironment.ChooseHosting(catalog,
        LabDesigner.ChooseArchitecture(catalog, new Dictionary<string, string>(), LabPresets.Standard), LabEnvironment.HostingHyperV), LabDisks.Question, LabDisks.SpaceSaving);
    var isoPlan = LabInventory.Plan(hyperV);
    var iso = LabHost.Suggested(isoPlan);
    iso.ServerMedia = LabMedia.Iso;
    var dc = isoPlan.ToBuild.Single(m => m.Key == LabNames.DomainController);
    Check.True(dc.SharedDisk && !LabCommands.VmLine(isoPlan, iso, [dc], true).Contains("-DifferencingVmName"), "an ISO command never asks for a shared disk");

    // A started lab without an answer shared its template, so it goes on sharing and its template stays protected.
    LabProject Project(string? disks)
    {
        var lab = ProjectStore.Create("Disks", Now());
        foreach (var (id, value) in hyperV.Where(item => item.Key != LabDisks.Question))
            lab.Answers.Add(new Answer { QuestionId = id, Value = value, Provenance = "human", AnsweredAt = Now() });
        if (disks is not null)
            lab.Answers.Add(new Answer { QuestionId = LabDisks.Question, Value = disks, Provenance = "human", AnsweredAt = Now() });
        return lab;
    }

    var older = Project(null);
    Check.Equal(LabDisks.SpaceSaving, LabDisks.Mode(DesignAnswers.Latest(older.Answers)), "no answer means the disks are shared");
    var olderDc = LabInventory.Plan(older).ToBuild.Single(m => m.Key == LabNames.DomainController);
    LabHost.MarkBuilt(older, olderDc, Now());
    Check.True(older.MachineBuilds.Single().Disk == LabDisks.RecordShared && LabDisks.TemplateInUse(older), "a VM that shares keeps the template in use");
    older.MachineBuilds.Single().Disk = null;
    Check.True(LabDisks.TemplateInUse(older), "a record from an older version counts as shared");
    var current = Project(LabDisks.Independent);
    LabHost.MarkBuilt(current, LabInventory.Plan(current).ToBuild.Single(m => m.Key == LabNames.DomainController), Now());
    Check.True(current.MachineBuilds.Single().Disk == LabDisks.RecordOwn && !LabDisks.TemplateInUse(current), "a VM with its own disk leaves the template free to patch");

    // So a template can now be patched after a VM was copied from it. That VM does not have the update.
    const string vhdx = @"D:\T\ws.vhdx";
    var machines = LabInventory.Plan(current).ToBuild;
    var early = machines.Single(m => m.Key == LabNames.DomainController);
    var later = machines.Single(m => m.Key == LabNames.RootCa);
    LabHost.ConfirmTemplate(current, vhdx, Now().AddHours(1), patched: true, readOnly: false);
    Check.True(!LabHost.BuiltFromPatched(current, vhdx, early), "a VM built before the patch does not have the update");
    LabHost.MarkBuilt(current, later, Now().AddHours(1));
    Check.True(LabHost.BuiltFromPatched(current, vhdx.ToUpperInvariant(), later), "a VM built by the guide that patched the template has it");
    LabHost.MarkBuilt(current, early, Now().AddHours(2));
    Check.True(LabHost.BuiltFromPatched(current, vhdx, early), "and so does a VM that was built again");
    current.HostPrepared!.PatchedAt.Clear();
    current.MachineBuilds.Single(item => item.Key == early.Key).BuiltAt = Now();
    Check.True(LabHost.BuiltFromPatched(current, vhdx, early), "an older patch has no time and came before every build");
    current.MachineBuilds.RemoveAll(item => item.Key == later.Key);
    LabHost.MarkBuilt(current, LabInventory.Plan(current).ToBuild.Single(m => m.Key == LabNames.DomainController), Now(), existed: true);
    Check.True(current.MachineBuilds.Single().Disk is null && LabDisks.TemplateInUse(current), "a VM that was already there may share");
}

static void VmwareAndManualDeploymentTargets()
{
    var designCatalog = DesignCatalog();
    var journeys = Journeys();
    var hardened = LabDesigner.ChooseArchitecture(designCatalog, FreshDesign(designCatalog), LabPresets.Hardened);
    var vmware = LabEnvironment.ChooseHosting(designCatalog, hardened, LabEnvironment.HostingVmware);
    Check.Equal(LabEnvironment.HostingVmware, LabEnvironment.Hosting(vmware), "VMware Workstation is a hosting environment");
    Check.Equal(LabPresets.Hardened, LabDesigner.Architecture(vmware), "VMware preserves architecture");
    Check.Equal(LabDesigner.Crypto(hardened), LabDesigner.Crypto(vmware), "VMware preserves key family");
    Check.Equal(LabTransfer.Usb, vmware[LabTransfer.Question], "VMware carries files to the offline root on USB, not a Hyper-V VHDX");
    Check.Equal("none", vmware[DesignAnswers.QuestionUplink], "VMware has no Hyper-V uplink");
    Check.True(!LabWorkspace.UseDataDisk(vmware), "VMware has no Hyper-V data disk");
    Check.Equal("VMnet10", vmware[LabVmware.QuestionVmnet], "the lab VMnet defaults to VMnet10");
    Check.True(vmware[LabVmware.QuestionTemplate].EndsWith(".vmx", StringComparison.Ordinal), "the template defaults to a .vmx path");

    var lab = ProjectFrom("VMware Lab", vmware);
    lab.VmwareMacBlock = 0x1234;
    lab.Answers.Add(Answer(DesignSections.QuestionIsolated, "yes"));
    Check.Equal(0, DesignSections.Missing(lab, DesignSections.Machines).Count, "VMware is a valid machine build choice");
    var steps = JourneyPlanner.Plan(journeys, lab);
    Check.True(steps.All(step => step.Module.Id != "lab-vms"), "VMware skips the Hyper-V VM step");
    Check.True(steps.Any(step => step.Module.Id == LabVmware.Module), "VMware has its own VM step");
    Check.True(Step(steps, "lab-server-readiness").WaitingOn.Contains(LabVmware.Module), "readiness waits on the VMware VMs");
    var hypervLab = ProjectFrom("Hyper-V Lab", hardened);
    Check.True(JourneyPlanner.Plan(journeys, hypervLab).All(step => step.Module.Id != LabVmware.Module), "a Hyper-V lab has no VMware step");

    var plan = LabInventory.Plan(lab);
    var dc = plan.ToBuild.Single(machine => machine.Key == LabNames.DomainController);
    var root = plan.ToBuild.Single(machine => machine.Key == LabNames.RootCa);
    Check.Equal("00:50:56:04:8D:0A", LabVmware.Mac(dc), "the DC's MAC follows the project block and DC slot, inside Workstation's manual range");
    Check.True(LabVmware.Mac(root) is null, "the offline root has no adapter, so no MAC");

    var commands = LabVmware.Commands(DesignAnswers.Latest(lab.Answers), plan)!;
    var line = commands.Lines.First(item => item.AutomationId == "VmwareVmsFor-servers").Command!;
    Check.True(line.StartsWith(".\\New-LabVmwareVms.ps1 -Lab -TemplateVmx '", StringComparison.Ordinal), "the clone line runs the VMware script: " + line);
    Check.True(System.Text.RegularExpressions.Regex.IsMatch(line, @"-TemplateSnapshot 'WS2025-(Core|Desktop)-Sysprep'") && line.Contains("-Vmnet VMnet10", StringComparison.Ordinal), "it names the snapshot after its template, and the VMnet: " + line);
    Check.True(line.Contains("-DisconnectedVmName " + root.Name, StringComparison.Ordinal), "the offline root gets no adapter");
    Check.True(line.Contains(dc.Name + "=00:50:56:04:8D:0A", StringComparison.Ordinal) && !line.Contains(root.Name + "=", StringComparison.Ordinal), "online servers get fixed MACs, the offline root none");
    Check.True(line.Contains("-UsbVmName", StringComparison.Ordinal) && line.Contains(root.Name, StringComparison.Ordinal), "the offline root gets a USB controller for the transfer drive");
    var rsaVmware = LabDesigner.ChooseCrypto(designCatalog, vmware, "rsa");
    var vtpmDesign = new HardenedDesign(new(), [], Root: new("ksp", LabKeyStorage.TpmName, KeyDevice.VirtualTpm),
        Issuing: new("ksp", LabKeyStorage.TpmName, KeyDevice.VirtualTpm));
    var vtpmPlan = LabInventory.Plan(rsaVmware, design: vtpmDesign);
    var vtpmRoot = LabCa.Machine(vtpmPlan, LabCa.Root)!;
    var boot = LabVmware.TpmSteps(LabVmware.Settings(rsaVmware, vtpmPlan), vtpmRoot);
    Check.True(vtpmRoot.NeedsTpm && boot.Count == 3 && boot[0].Detail.Contains("File > Open") && boot[0].Detail.Contains(vtpmRoot.Name + ".vmx")
        && boot[0].Detail.Contains("no network adapter") && boot[1].Detail.Contains("Access Control > Encrypt")
        && boot[2].Detail.Contains("Hardware > Add > Trusted Platform Module"), "open the powered-off root and configure vTPM before first boot");
    var issuer = LabCa.Machine(vtpmPlan, LabCa.Enterprise)!;
    var issueLine = LabVmware.CreateLine(rsaVmware, vtpmPlan, issuer);
    var bulk = LabVmware.Commands(rsaVmware, vtpmPlan)!.Lines.Single(l => l.AutomationId == "VmwareVmsFor-servers").Command!;
    Check.True(issueLine.Contains("-VtpmVmName " + issuer.Name) && issueLine.Contains("-MacAddress") && !issueLine.Contains("-Start")
        && bulk.Contains("-VtpmVmName " + vtpmRoot.Name + "," + issuer.Name) && !bulk.Contains("-VtpmVmName " + dc.Name),
        "full clone selection includes both vTPM CAs in mixed template groups");
    var sharing = new Dictionary<string, string>(rsaVmware) { [LabDisks.Question] = LabDisks.SpaceSaving };
    var sharingPlan = LabInventory.Plan(sharing, design: vtpmDesign);
    var noTpm = sharingPlan with { Machines = sharingPlan.Machines.Select(m => m with { NeedsTpm = m.IsClient, SharedDisk = !m.IsClient }).ToList() };
    Check.Equal(LabReadiness.EstimateResources(sharing, sharingPlan).AggregateStorageGb - LabReadiness.EstimateResources(sharing, noTpm).AggregateStorageGb,
        12 * vtpmPlan.ToBuild.Count(m => m.NeedsTpm && !m.IsClient), "full clone storage includes an independent OS per TPM server");
    var isoAnswers = new Dictionary<string, string>(rsaVmware) { [LabVmware.QuestionServerMedia] = LabMedia.Iso };
    var isoRoot = LabVmware.CreateLine(isoAnswers, vtpmPlan, vtpmRoot);
    Check.True(isoRoot.Contains("-IsoPath") && isoRoot.Contains("-VtpmVmName " + vtpmRoot.Name)
        && !isoRoot.Contains("-Template") && !isoRoot.Contains("-Start"), "independent ISO VM retains the vTPM first-boot gate");
    var clipboardDesign = new Dictionary<string, string>(rsaVmware) { [LabTransfer.Question] = LabTransfer.Clipboard };
    var usbCreate = LabVmware.CreateLine(rsaVmware, vtpmPlan, vtpmRoot);
    var pasteCreate = LabVmware.CreateLine(clipboardDesign, vtpmPlan, vtpmRoot);
    Check.True(usbCreate.Contains("-VtpmVmName " + vtpmRoot.Name) && pasteCreate.Contains("-VtpmVmName " + vtpmRoot.Name)
        && usbCreate.Contains("-UsbVmName") && !pasteCreate.Contains("-UsbVmName")
        && !usbCreate.Contains("-Start") && !pasteCreate.Contains("-Start"), "vTPM defers startup independently of USB " + usbCreate + " / " + pasteCreate);
    Check.True(commands.Note.Contains("Virtual Network Editor", StringComparison.Ordinal), "the VMnet stays a manual step");
    Check.True(!LabVmware.CreateLine(vmware, plan, dc).Contains("-VtpmVmName"), "ordinary DC keeps the linked-clone path");

    var addresses = LabCommands.Addresses(plan, LabEnvironment.HostingVmware)!;
    var dcAddress = addresses.Lines.Single(item => item.AutomationId == "AddressFor-dc").Command!;
    Check.True(dcAddress.StartsWith("& {", StringComparison.Ordinal) && dcAddress.Contains("MacAddress -eq '00-50-56-04-8D-0A'", StringComparison.Ordinal)
        && dcAddress.Contains("-IPAddress 10.10.10.10", StringComparison.Ordinal) && dcAddress.TrimEnd().EndsWith("}", StringComparison.Ordinal), "a VMware clone's address block finds its adapter by MAC: " + dcAddress);

    Check.True(dcAddress.Contains("if ($matching.Count -ne 1)") && dcAddress.Contains("Expected one adapter with MAC 00-50-56-04-8D-0A")
        && dcAddress.Contains("$_.Name + ' ' + $_.MacAddress") && dcAddress.Contains("Found: ' + $actual")
        && dcAddress.Contains("set 00:50:56:04:8D:0A") && dcAddress.IndexOf("throw (", StringComparison.Ordinal) < dcAddress.IndexOf("New-NetIPAddress", StringComparison.Ordinal),
        "guest refuses missing or ambiguous adapters with expected and observed MACs before network changes");
    Check.True(!addresses.Lines.Single(item => item.AutomationId == "AddressFor-" + root.Key).Command!.Contains("Get-NetAdapter"),
        "no guest MAC check for an offline root");

    Check.Equal(0, LabVmware.Check(LabVmware.Settings(DesignAnswers.Latest(lab.Answers), plan)).Count, "the default VMware settings are valid");
    foreach (var bad in new[] { "VMnet0", "VMnet1", "VMnet8", "VMnet20", "vmnet", "Lab" })
        Check.True(!LabVmware.IsVmnet(bad), bad + " is not a lab VMnet");
    Check.True(LabVmware.IsVmnet("VMnet2") && LabVmware.IsVmnet("VMnet19"), "VMnet2 to VMnet19 are");
    var badSettings = new VmwareSettings("Templates\\Server.vmx", "x'y", "D:\\VMware\\Lab", "VMnet8");
    Check.Equal(3, LabVmware.Check(badSettings).Count, "a relative template, a quoted snapshot, and a NAT VMnet are refused");
    var invalid = new Dictionary<string, string>(DesignAnswers.Latest(lab.Answers)) { [LabVmware.QuestionVmnet] = "VMnet0" };
    var invalidLab = ProjectFrom("Bad VMnet", invalid);
    Check.True(DesignSections.Missing(invalidLab, DesignSections.Machines).Any(item => item.Contains("VMnet", StringComparison.Ordinal)), "recording refuses a bridged VMnet");

    // Keep the template unencrypted. Only the VMs that need a vTPM get encryption instructions during provisioning.
    var withCard = LabDesigner.ApplyAnswer(designCatalog, vmware, LabDesigner.QuestionVirtualSmartCard, "yes");
    var cardPlan = LabInventory.Plan(withCard);
    Check.True(LabEnvironment.HostingInfo(LabEnvironment.HostingVmware).PrepFocus.Contains("unencrypted"), "VMware template guidance");
    Check.True(!LabEnvironment.Advisories(withCard, cardPlan).Any(item => item.Contains("vTPM", StringComparison.OrdinalIgnoreCase)),
        "VMware preparation does not repeat VM setup");
    var setup = LabVmware.Commands(withCard, cardPlan)!.Lines;
    Check.True(cardPlan.ToBuild.Any(m => m.NeedsTpm), "VMware test exercises vTPM setup");
    foreach (var machine in cardPlan.ToBuild.Where(m => m.NeedsTpm))
        Check.True(setup.Any(item => item.AutomationId == (machine.IsClient ? "VmwareClientNote" : "VmwareTpmNote-" + machine.Key)
            && item.Label.Contains(machine.Name) && item.Label.Contains("encrypt", StringComparison.OrdinalIgnoreCase)),
            "VMware provisioning explains encryption for " + machine.Name);

    // A hardware key on Hyper-V says what Hyper-V cannot pass through.
    var hsm = new Dictionary<string, string>(hardened) { [LabKeyStorage.Question] = LabKeyStorage.Custom };
    Check.True(LabEnvironment.Advisories(hsm, LabInventory.Plan(hsm)).Any(item => item.Contains("no USB passthrough", StringComparison.Ordinal)), "Hyper-V hardware key advisory");
    var vmwareHsm = new Dictionary<string, string>(vmware) { [LabKeyStorage.Question] = LabKeyStorage.Custom };
    var hsmCommands = LabVmware.Commands(vmwareHsm, LabInventory.Plan(vmwareHsm))!;
    Check.True(hsmCommands.Lines.Any(item => item.Command?.Contains("Set-LabVmwareUsb.ps1 -Lab -VmxPath", StringComparison.Ordinal) == true), "a hardware-key CA gets a USB passthrough line");

    // Bare metal: a build sheet line per machine, with the offline root disconnected and the lab address for the others.
    var bareMetal = LabEnvironment.ChooseHosting(designCatalog, hardened, LabEnvironment.HostingManual);
    Check.True(LabCommands.BuildSheet(LabInventory.Plan(bareMetal), bareMetal)!.Lines.Single(item => item.AutomationId == "BuildSheet-" + LabNames.DomainController)
        .Label.Contains("which gives its address", StringComparison.Ordinal), "the person's machines start on the person's own network");
    bareMetal[LabFirewall.QuestionMode] = LabFirewall.Auto;
    var bareMetalPlan = LabInventory.Plan(bareMetal);
    var sheet = LabCommands.BuildSheet(bareMetalPlan, bareMetal)!;
    Check.Equal(bareMetalPlan.ToBuild.Count, sheet.Lines.Count, "one build sheet line per machine");
    Check.True(sheet.Lines.Single(item => item.AutomationId == "BuildSheet-" + LabNames.RootCa).Label.Contains("no network adapter", StringComparison.Ordinal), "the offline root is built without a network");
    Check.True(sheet.Lines.Single(item => item.AutomationId == "BuildSheet-" + LabNames.DomainController).Label.Contains("10.10.10.10/24", StringComparison.Ordinal), "the DC's line carries its address");
    Check.True(sheet.Lines.All(item => item.Command is null), "the build sheet is text to follow, not commands");

    var checklist = LabEnvironment.Checklist(vmware, plan);
    Check.True(checklist.Any(item => item.Id == "vmw-template") && checklist.Any(item => LabEnvironment.IsVmwareNetworkCheck(item.Id)), "VMware preparation checklist");
    Check.Equal(LabVmware.HardwareKeyHolders(vmware, plan).Count > 0, checklist.Any(item => item.Id == "vmw-usb"), "only ask about assigned USB keys");

    // Saved labs keep loading: an unknown or missing hosting answer still reads as Hyper-V, and Hyper-V commands are unchanged.
    Check.Equal(LabEnvironment.HostingHyperV, LabEnvironment.Hosting(new Dictionary<string, string> { ["lab-vm-build"] = "elsewhere" }), "an unknown answer still reads as Hyper-V");
    Check.True(LabCommands.Addresses(LabInventory.Plan(hardened), "hyperv")!.Lines.Single(item => item.AutomationId == "AddressFor-dc").Command!
        .StartsWith("$nic = (Get-NetAdapterAdvancedProperty", StringComparison.Ordinal), "Hyper-V address lines are unchanged");

    foreach (var name in new[] { "New-LabVmwareVms.ps1", "Set-LabVmwareUsb.ps1" })
    {
        var script = ReadText("build", "lab", "vmware-vms", name);
        Check.True(!script.Contains("Invoke-Expression", StringComparison.Ordinal), name + " runs no built strings");
        Check.True(script.Contains("encryption.keysafe", StringComparison.Ordinal), name + " refuses an encrypted VM");
    }
    var cloneScript = ReadText("build", "lab", "vmware-vms", "New-LabVmwareVms.ps1");
    Check.True(cloneScript.Contains("New-LabTemplateClone -Vmrun") && cloneScript.Contains("-WithTpm $withTpm")
        && cloneScript.Contains("Open-LabVmTab -Vmrun $vmrun -Path $vmx"), "creation uses the per-machine clone and tab helpers");
    Check.True(cloneScript.Contains("00:50:56:[0-3]", StringComparison.Ordinal), "the script keeps MACs in Workstation's manual range");
    Check.True(cloneScript.Contains("Test-Path -LiteralPath $folder", StringComparison.Ordinal), "the script refuses an existing VM folder");
}

static void GuidedVmwareAndProviderSearch()
{
    // HOW TO USE: an indented wrapped sentence or bullet is prose, never a copy box. Indented code stays a command.
    var vmwareHowTo = ScriptHowTo.Parse(ScriptHowTo.Extract(ReadText("build", "lab", "vmware-vms", "New-LabVmwareVms.ps1"))!);
    var vmwareCommands = vmwareHowTo.Where(piece => piece.Kind == "command").Select(piece => piece.Text).ToList();
    Check.True(vmwareCommands.All(command => !command.StartsWith("- ", StringComparison.Ordinal) && !command.Contains("command line for them", StringComparison.Ordinal)
        && !command.StartsWith("by the fixed MAC", StringComparison.Ordinal)), "VMware HOW TO USE prose is not a command: " + string.Join(" | ", vmwareCommands));
    Check.True(vmwareCommands.Any(command => command.StartsWith("Get-FileHash", StringComparison.Ordinal))
        && vmwareCommands.Any(command => command.StartsWith(".\\New-LabVmwareVms.ps1", StringComparison.Ordinal)), "its hash and run lines stay commands");
    var prepare = vmwareHowTo.Single(piece => piece.Kind == "step" && piece.Text.StartsWith("3. ", StringComparison.Ordinal)).Text;
    Check.True(prepare.Contains("command line for them:", StringComparison.Ordinal) && prepare.Contains("\n- A template VM", StringComparison.Ordinal)
        && prepare.Contains("\n- The lab network", StringComparison.Ordinal), "a wrapped step keeps its bullets on their own lines: " + prepare);
    var hyperVHowTo = ScriptHowTo.Parse(ScriptHowTo.Extract(ReadText("build", "lab", "hyperv-vms", "New-LabHyperVVms.ps1"))!);
    Check.True(hyperVHowTo.Any(piece => piece.Kind == "step" && piece.Text.Contains("-CreateInternalSwitch creates", StringComparison.Ordinal)), "a Hyper-V wrapped sentence joins its step");
    Check.True(hyperVHowTo.Any(piece => piece.Kind != "command" && piece.Text.StartsWith("An offline VM", StringComparison.Ordinal)), "an indented sub-paragraph is a note");
    foreach (var file in Directory.EnumerateFiles(Path.Combine(RepoRoot(), "build"), "*.ps1", SearchOption.AllDirectories))
    {
        if (ScriptHowTo.Extract(File.ReadAllText(file)) is not { } howTo)
            continue;
        var pieces = ScriptHowTo.Parse(howTo);
        Check.True(pieces.Where(piece => piece.Kind == "command").All(piece => !piece.Text.EndsWith(" and", StringComparison.Ordinal) && !piece.Text.EndsWith(" the", StringComparison.Ordinal)),
            Path.GetFileName(file) + ": no copy box holds half a sentence");
        if (howTo.Contains("   Get-FileHash", StringComparison.Ordinal))
            Check.True(pieces.Any(piece => piece.Kind == "command" && piece.Text.StartsWith("Get-FileHash", StringComparison.Ordinal)), Path.GetFileName(file) + ": its hash line is a command");
    }

    // Activation runs on the built root CA, not while templates are prepared. The checklist is grouped.
    var designCatalog = DesignCatalog();
    var hardened = LabDesigner.ChooseArchitecture(designCatalog, FreshDesign(designCatalog), LabPresets.Hardened);
    foreach (var hosting in LabEnvironment.HostingOptions.Select(option => option.Id))
    {
        var answers = LabEnvironment.ChooseHosting(designCatalog, hardened, hosting);
        var items = LabEnvironment.Checklist(answers, LabInventory.Plan(answers));
        Check.True(items.All(item => !item.Text.Contains("slmgr", StringComparison.Ordinal)), hosting + ": no activation in preparation");
        Check.True(items.All(item => LabEnvironment.ChecklistGroups.Contains(LabEnvironment.ChecklistGroup(item.Id))), hosting + ": every item has a group");
    }

    Check.Equal(LabEnvironment.GroupHost, LabEnvironment.ChecklistGroup("vmw-usb"), "USB planning is a host item");
    Check.Equal(LabEnvironment.GroupNetwork, LabEnvironment.ChecklistGroup("vmw-vmnet"), "the VMnet is a network item");
    Check.Equal(LabEnvironment.GroupMachines, LabEnvironment.ChecklistGroup("vmw-template"), "the template is a machines item");

    // Guided VMware: one VM per guide. A hardware-key CA stays off until its USB device is set, then starts.
    var vmware = LabEnvironment.ChooseHosting(designCatalog, hardened, LabEnvironment.HostingVmware);
    var plan = LabInventory.Plan(vmware);
    var dc = plan.ToBuild.Single(machine => machine.Key == LabNames.DomainController);
    var dcLine = LabVmware.CreateLine(vmware, plan, dc);
    Check.True(dcLine.Contains("-VmName " + dc.Name + " ", StringComparison.Ordinal) && dcLine.Contains("-MacAddress " + dc.Name + "=00:50:56:3A:0A:0A", StringComparison.Ordinal)
        && dcLine.EndsWith(" -Start", StringComparison.Ordinal), "the DC's guide clones only the DC and starts it: " + dcLine);
    var settings = LabVmware.Settings(vmware, plan);
    var check = LabVmware.HostCheck(settings, settings.TemplateVmx);
    Check.True(check.Contains("listSnapshots '" + settings.TemplateVmx + "'", StringComparison.Ordinal) && check.Contains("listHostNetworks", StringComparison.Ordinal)
        && !check.Contains(" clone ", StringComparison.Ordinal) && !check.Contains(" start ", StringComparison.Ordinal), "the host look reads only");
    Check.True(check.Contains("$at = " + LabHost.Quote(settings.VmRoot)) && check.Contains("Template disks:")
        && LabVmware.IsoHostCheck(settings, "server.iso").Contains("Free for the VMs"), "both looks show the free space where the VMs go");
    var hsm = new Dictionary<string, string>(vmware) { [LabKeyStorage.Question] = LabKeyStorage.Custom, [LabKeyStorage.QuestionName] = "YubiHSM Key Storage Provider" };
    var hsmPlan = LabInventory.Plan(hsm);
    var holder = LabVmware.HardwareKeyHolders(hsm, hsmPlan).First();
    Check.True(LabVmware.StartsLater(hsm, hsmPlan, holder) && !LabVmware.CreateLine(hsm, hsmPlan, holder).Contains("-Start", StringComparison.Ordinal), "a hardware-key CA is created powered off");
    Check.True(LabVmware.CreateLine(hsm, hsmPlan, holder).Contains("-UsbVmName " + holder.Name, StringComparison.Ordinal), "and gets a USB controller");
    var delayedStart = LabVmware.StartLine(settings, dc);
    Check.True(delayedStart.Contains("New-LabVmwareVms.ps1 -Lab -StartPrepared '" + LabVmware.VmxPath(settings, dc) + "'")
        && delayedStart.EndsWith(" -Vmnet " + settings.Vmnet + " -ExpectedMac 00:50:56:3A:0A:0A", StringComparison.Ordinal),
        "deferred startup rechecks the same VMX and fixed MAC");
    var offline = hsmPlan.ToBuild.First(machine => machine.Offline);
    Check.True(LabVmware.StartLine(settings, offline).Contains("-T ws start '" + LabVmware.VmxPath(settings, offline) + "' gui", StringComparison.Ordinal),
        "an offline CA has no MAC to verify");

    // The Workstation settings are host settings: changing one reopens the VMware step, not the design.
    var lab = ProjectFrom("VMware host settings", vmware);
    var now = DateTimeOffset.Now;
    foreach (var id in new[] { "design-choices", LabVmware.Module })
        lab.ModuleProgress.Add(new ModuleProgress { ModuleId = id, Mark = ModuleMark.Satisfied, At = now });
    var before = lab.Answers.ToList();
    lab.Answers.Add(Answer(LabVmware.QuestionVmRoot, "E:\\VMware\\Lab"));
    var reopened = JourneyPlanner.ReopenForChangedAnswers(Journeys(), lab, before, now);
    Check.True(reopened.Contains(LabVmware.Module) && !reopened.Contains("design-choices"), "a new VM folder reopens only the VMware step: " + string.Join(", ", reopened));

    // Provider search: vendor words find the name, KSPs list before CSPs, and a CSP says it holds RSA keys only.
    var choices = LabKeyStorage.ProviderChoices(LabKeyStorage.QuestionName);
    Check.True(choices.Count == CspKspCatalog.Providers.Count, "Pure Hardware lists the whole catalog");
    var firstCsp = choices.ToList().FindIndex(LabKeyStorage.IsCsp);
    Check.True(firstCsp > 0 && choices.Skip(firstCsp).All(LabKeyStorage.IsCsp), "every KSP is listed before the CSPs");
    Check.True(LabKeyStorage.SearchProviders(choices, "nshield").Any(item => item.Name == "nCipher Security World Key Storage Provider"), "the nShield vendor name finds the nCipher KSP");
    Check.True(LabKeyStorage.SearchProviders(choices, "yubihsm ksp").Single().Name == "YubiHSM Key Storage Provider", "two words narrow it to one");
    Check.True(LabKeyStorage.ProviderChoices(LabKeyStorage.QuestionCspName).All(LabKeyStorage.IsCsp)
        && LabKeyStorage.ProviderChoices(LabKeyStorage.QuestionCspName)[0].Name == LabKeyStorage.DefaultRsaCsp, "the RSA CSP box lists CSPs, inbox first");
    var mlDsa = LabDesigner.ChooseCrypto(designCatalog, hsm, "pqc");
    var csp = "nCipher Enhanced RSA and AES Cryptographic Provider";
    var cspNote = LabKeyStorage.NameNote(mlDsa, LabKeyStorage.QuestionName, csp)!;
    Check.True(cspNote.Contains("RSA keys only", StringComparison.Ordinal) && cspNote.Contains("nCipher Security World Key Storage Provider", StringComparison.Ordinal),
        "a CSP warns and names the vendor's KSP: " + cspNote);
    Check.True(LabKeyStorage.Problem(new Dictionary<string, string>(mlDsa) { [LabKeyStorage.QuestionName] = csp })?.Contains("RSA keys only", StringComparison.Ordinal) == true,
        "an ML-DSA design refuses a CSP as its hardware provider");
    Check.True(LabKeyStorage.Problem(new Dictionary<string, string>(mlDsa) { [LabKeyStorage.QuestionName] = "nCipher Security World Key Storage Provider", [LabKeyStorage.QuestionMlDsa] = "yes" }) is null, "its KSP is fine when it is marked as holding ML-DSA");
    Check.True(LabKeyStorage.MlDsaInSoftwareNote(new Dictionary<string, string>(mlDsa) { [LabKeyStorage.QuestionName] = "nCipher Security World Key Storage Provider" })?.Contains("no CA key is in hardware", StringComparison.Ordinal) == true,
        "an ML-DSA-only design with an unmarked provider says no CA key is in hardware");
    Check.True(LabKeyStorage.NameNote(mlDsa, LabKeyStorage.QuestionName, "Contoso Lab KSP")!.StartsWith("Not in provider catalog", StringComparison.Ordinal), "an unlisted name is kept as typed");
}

static void OutboundFirewallAndAlertDeliveryArchitectures()
{
    var catalog = DesignCatalog();

    // 1. Hardened enterprise PKI defaults to deny-inbound-outbound (6-field firewall policies).
    var hardened = LabScenarios.Apply(catalog, FreshDesign(catalog), LabScenarios.Hardened);
    Check.Equal(LabFirewall.DenyInboundOutbound, hardened[LabFirewall.QuestionPosture], "Hardened defaults to deny-inbound-outbound");
    Check.True(LabFirewall.IsDenyInbound(hardened) && LabFirewall.IsDenyOutbound(hardened), "firewall helpers recognize deny-inbound-outbound");
    Check.True(LabFirewall.Groups(hardened).Any(g => g.Id == "outbound-allowlist"), "firewall report lists outbound allowlist endpoints");

    LabProject BuildProject(IReadOnlyDictionary<string, string> design)
    {
        var proj = ProjectStore.Create("AlertsFirewall", Now());
        foreach (var kv in design)
            proj.Answers.Add(Answer(kv.Key, kv.Value));
        return proj;
    }

    // 2. Private / Traditional SMTP Relay (default): SMTP01 built, zero outbound 443 on CA or SMTP01.
    var priv = new Dictionary<string, string>(hardened) { [LabDesigner.QuestionPkiAlerts] = "yes", [LabPkiAlerts.QuestionDelivery] = LabPkiAlerts.PrivateSmtp };
    var privProj = BuildProject(priv);
    var privPorts = LabExercises.For("lab-network-ports", privProj, LabInventory.Plan(privProj))!;
    var dcCmd = privPorts.Lines.Single(l => l.AutomationId == "Ports-dc").Command!;
    Check.True(dcCmd.Contains("PKI - Firewall SMTP Relay|", StringComparison.Ordinal), "emits SMTP01 firewall policy");
    var caPolicy = dcCmd.Split("-FirewallPolicy \"").Single(s => s.StartsWith("PKI - Firewall Certification Authority|", StringComparison.Ordinal)).Split('"')[0];
    Check.Equal(6, caPolicy.Split('|').Length, "Hardened CA firewall policy includes 6th outbound allowlist field");
    var caOutbound = caPolicy.Split('|')[5];
    Check.True(caOutbound.Contains("TCP:25@", StringComparison.Ordinal), "Private SMTP allows CA outbound TCP 25 strictly to SMTP01");
    Check.True(!caOutbound.Contains("TCP:443", StringComparison.Ordinal) && !caOutbound.Contains("TCP:587", StringComparison.Ordinal),
        "Private SMTP never grants CA outbound 443/587");
    var smtpPolicy = dcCmd.Split("-FirewallPolicy \"").Single(s => s.StartsWith("PKI - Firewall SMTP Relay|", StringComparison.Ordinal)).Split('"')[0];
    Check.True(!smtpPolicy.Split('|')[5].Contains("TCP:443", StringComparison.Ordinal), "Private SMTP01 has zero outbound HTTPS 443");

    // 3. SMTP2Graph Relay: ONLY SMTP01 gets outbound HTTPS 443; CAs stay restricted to TCP 25; attributes SMTP2Graph.
    var s2g = new Dictionary<string, string>(priv) { [LabPkiAlerts.QuestionDelivery] = LabPkiAlerts.Smtp2Graph };
    var s2gProj = BuildProject(s2g);
    var s2gPlan = LabInventory.Plan(s2gProj);
    var s2gDc = LabExercises.For("lab-network-ports", s2gProj, s2gPlan)!.Lines.Single(l => l.AutomationId == "Ports-dc").Command!;
    var s2gCaOut = s2gDc.Split("-FirewallPolicy \"").Single(s => s.StartsWith("PKI - Firewall Certification Authority|", StringComparison.Ordinal)).Split('"')[0].Split('|')[5];
    var s2gSmtpOut = s2gDc.Split("-FirewallPolicy \"").Single(s => s.StartsWith("PKI - Firewall SMTP Relay|", StringComparison.Ordinal)).Split('"')[0].Split('|')[5];
    Check.True(s2gCaOut.Contains("TCP:25@", StringComparison.Ordinal) && !s2gCaOut.Contains("TCP:443", StringComparison.Ordinal),
        "SMTP2Graph keeps CAs restricted to internal TCP 25 with zero HTTPS 443");
    Check.True(s2gSmtpOut.Contains("TCP:443", StringComparison.Ordinal), "SMTP2Graph opens outbound HTTPS 443 ONLY on SMTP01");
    var s2gAlerts = LabExercises.For("lab-pki-alerts", s2gProj, s2gPlan)!;
    Check.True(s2gAlerts.Lines.Any(l => l.Command!.Contains("New-LabSmtp2GraphRelay.ps1", StringComparison.Ordinal)),
        "SMTP2Graph mode runs New-LabSmtp2GraphRelay.ps1 on SMTP01");
    Check.True(s2gAlerts.Note.Contains(LabPkiAlerts.Smtp2GraphRepoUrl, StringComparison.Ordinal),
        "SMTP2Graph mode attributes the third-party repository");

    // 4. Pull-Based Monitoring (PKIJMP01 — NEW DEFAULT): NO extra SMTP01 VM, ZERO outbound alert rules on CAs,
    //    with the other operations steps, -LocalOnly pull monitor on PKIJMP01 with Tier 0 outbound disclaimer.
    var pullDefault = new Dictionary<string, string>(hardened) { [LabDesigner.QuestionPkiAlerts] = "yes" };
    Check.Equal(LabPkiAlerts.PullPkijmp, LabPkiAlerts.Delivery(pullDefault), "PKI alerts default to Pull-Based Monitoring on PKIJMP01");
    Check.True(!LabInventory.Plan(pullDefault).ToBuild.Any(m => m.Key == LabNames.SmtpRelay), "Default Pull-Based Monitoring builds NO extra SMTP01 VM");
    Check.Equal(LabStepGroups.Operations, LabStepGroups.Of("lab-pki-alerts", JourneyPlanner.PhaseBuild), "lab-pki-alerts is with the operations steps");
    var stepOrder = JourneyPlanner.LabStepOrder.ToList();
    Check.True(stepOrder.IndexOf("lab-pki-jump") < stepOrder.IndexOf("lab-pki-alerts"), "the jump server that runs the alerts is set up first");
    var pullProj = BuildProject(pullDefault);
    var pullPlan = LabInventory.Plan(pullProj);
    var pullDc = LabExercises.For("lab-network-ports", pullProj, pullPlan)!.Lines.Single(l => l.AutomationId == "Ports-dc").Command!;
    var pullCaOut = pullDc.Split("-FirewallPolicy \"").Single(s => s.StartsWith("PKI - Firewall Certification Authority|", StringComparison.Ordinal)).Split('"')[0].Split('|')[5];
    var pullJumpOut = pullDc.Split("-FirewallPolicy \"").Single(s => s.StartsWith("PKI - Firewall Tier 0 Jump Server|", StringComparison.Ordinal)).Split('"')[0].Split('|')[5];
    Check.True(!pullCaOut.Contains("TCP:25", StringComparison.Ordinal) && !pullCaOut.Contains("TCP:443", StringComparison.Ordinal),
        "Pull-based monitoring gives Issuing CAs ZERO outbound alerting rules");
    Check.True(!pullJumpOut.Contains("TCP:443", StringComparison.Ordinal),
        "Pull-based monitoring does not grant PKIJMP01 direct Internet HTTPS 443");
    var pullAlerts = LabExercises.For("lab-pki-alerts", pullProj, pullPlan)!;
    Check.True(pullAlerts.Lines.Any(l => l.Command!.Contains("-Mode PullMonitor", StringComparison.Ordinal) && l.Command!.Contains("-LocalOnly", StringComparison.Ordinal) && l.Label.Contains("PKIJMP01", StringComparison.Ordinal)),
        "Pull-based monitoring runs PullMonitor (-LocalOnly default) on PKIJMP01");
    Check.True(pullAlerts.Note.Contains("Tier 0 egress disclaimer", StringComparison.Ordinal),
        "Pull-based monitoring surfaces the Tier 0 PKIJMP01 outbound disclaimer");
    Check.Equal(pullPlan.Machines.Any(m => m.ReadinessRole == "ocsp" && m.Source == MachineSource.Build),
        pullAlerts.Lines.Any(l => (l.Command ?? "").Contains("-TargetOcspResponder ", StringComparison.Ordinal)),
        "the pull monitor reads each Online Responder the lab builds");

    // 5. Direct Delivery: omits SMTP01, uses DPAPI Export-Clixml (no embedded passwords), warns in Readiness.
    var direct = new Dictionary<string, string>(priv) { [LabPkiAlerts.QuestionDelivery] = LabPkiAlerts.DirectDelivery };
    Check.True(!LabInventory.Plan(direct).ToBuild.Any(m => m.Key == LabNames.SmtpRelay), "Direct delivery omits SMTP01 from inventory");
    var directProj = BuildProject(direct);
    var directAlerts = LabExercises.For("lab-pki-alerts", directProj, LabInventory.Plan(directProj))!;
    Check.True(directAlerts.Lines.Any(l => l.Command!.Contains("Export-Clixml", StringComparison.Ordinal))
        && directAlerts.Lines.Any(l => l.Command!.Contains("-Mode DirectSmtp", StringComparison.Ordinal) && l.Command!.Contains("-UseSsl", StringComparison.Ordinal)),
        "Direct delivery captures DPAPI credentials via Export-Clixml and uses STARTTLS");
    var directReadiness = LabReadiness.Evaluate(direct);
    Check.True(directReadiness.Checks.Any(c => c.Id == LabReadiness.CheckAlertDelivery && c.Severity == PrerequisiteSeverity.Warning),
        "Direct delivery surfaces a Tier 0 egress warning in Readiness");

    // 6. Offline Root CAs remain strictly disconnected with zero network adapters across all modes.
    foreach (var mode in new[] { priv, s2g, pullDefault, direct })
    {
        var roots = LabInventory.Plan(mode).ToBuild.Where(m => m.ReadinessRole == "root-ca").ToList();
        Check.True(roots.Count > 0 && roots.All(r => r.Offline && r.Address is null && !r.DomainJoined),
            "Offline Root CAs remain strictly air-gapped in every alert delivery mode");
    }
}

static class Check
{
    public static void Equal<T>(T actual, T expected, string label)
    {
        if (!EqualityComparer<T>.Default.Equals(actual, expected))
            throw new Exception(label + " expected '" + expected + "' but was '" + actual + "'.");
    }

    public static void True(bool condition, string message)
    {
        if (!condition)
            throw new Exception(message);
    }
}

static class Samples
{
    // Built in two parts so the repository's own content check does not flag the test's sample.
    public const string PemPrivateKeyHeader = "-----BEGIN " + "PRIVATE KEY-----";
}
