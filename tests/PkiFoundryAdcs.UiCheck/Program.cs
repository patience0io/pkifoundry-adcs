using System.Diagnostics;
using System.IO;
using System.Windows.Automation;

var root = RepoRoot();
var exe = args.Length > 0
    ? args[0]
    : Path.Combine(root, "src", "PkiFoundryAdcs.Desktop", "bin", "Release", "net10.0-windows", "PkiFoundryAdcs.exe");
if (!File.Exists(exe))
    throw new Exception("Build the Release desktop app before the UI check. Missing " + exe);

// The app inherits this, so the check's labs go to a folder of their own and never fill the person's lab list.
var projects = Path.Combine(Path.GetTempPath(), "foundry-uicheck-" + Guid.NewGuid().ToString("n"));
Environment.SetEnvironmentVariable("FOUNDRY_LABS_DIR", projects);
// A saved page scale must not change this check. 1 is 100%.
Environment.SetEnvironmentVariable("FOUNDRY_UI_SCALE", "1");
// Sizes below are WPF units. This process has to see the window's real pixels to scale them.
Shots.SetProcessDPIAware();
using var process = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true })
    ?? throw new Exception("The desktop app did not start.");

try
{
    // The app opens on the Welcome Gate (Assess vs. Design & Build). Verify both hero cards, then enter Design & Build.
    var window = WaitFor(() => FindMain(process.Id), "main window");
    AcceptFirstLaunchIfShown(process.Id);
    _ = WaitFor(() => FindById(process.Id, "WelcomeDesignBuild"), "the welcome gate");
    _ = ById(window, "WelcomeAssess");
    _ = ById(window, "LicenseLink");
    Click(ById(window, "WelcomeDesignBuild"));

    // Home screen: the ready-made labs under Explore PKI, and Design my lab. No lab is saved yet, so there
    // is nothing to continue.
    _ = WaitFor(() => FindById(process.Id, "Scenario-first-ca"), "the home screen");
    foreach (var id in new[] { "Scenario-post-quantum", "Scenario-enterprise-pki", "Scenario-harden-a-ca", "HomeUseCases", "HomeDesigner" })
        _ = ById(window, id);
    foreach (var gone in new[] { "Recent-0", "HomeAllLabs" })
    {
        if (FindById(process.Id, gone) is not null)
            throw new Exception(gone + " should not be on a first start's home screen.");
    }
    WaitForHelp(process.Id, "Scenario-post-quantum", "Projected score");
    WaitForText(() => RequireMain(process.Id), "ScenarioFacts-first-ca", "1 machine · no Active Directory");
    WaitForText(() => RequireMain(process.Id), "ScenarioFacts-post-quantum", "ECDSA + ML-DSA hierarchies");
    WaitForText(() => RequireMain(process.Id), "ScenarioFacts-enterprise-pki", "RSA + ML-DSA + ECDSA hierarchies");
    WaitForText(() => RequireMain(process.Id), "ScenarioFacts-harden-a-ca", "RSA + ML-DSA + ECDSA hierarchies");
    Snap(RequireMain(process.Id), "00-home");
    foreach (var (width, height) in new[] { (1280, 720), (1366, 768), (1920, 1080) })
    {
        if (CanSize(process.Id, width, height))
            CheckPageFits(process.Id, width, height, "HomeDesigner", "home screen", "00-home");
    }

    // Design my lab: the discovery screen, what the lab should let you do. Nothing is recommended until a use case is chosen.
    Click(ById(RequireMain(process.Id), "HomeUseCases"));
    _ = WaitFor(() => FindById(process.Id, "UseCase-smart-card-logon"), "the discovery screen");
    _ = ById(RequireMain(process.Id), "HomeButton");
    _ = ById(window, "AdviceEmpty");
    if (ById(window, "DiscoveryUse").Current.IsEnabled)
        throw new Exception("There is nothing to use until a use case is chosen.");
    WaitForHelp(process.Id, "UseCase-whfb", "Notice");
    WaitForHelp(process.Id, "UseCase-pqc", "Experimental");

    // Smart card logon and server TLS: one Standard 2-tier lab on ECDSA P-384. Nothing chosen needs RSA.
    Click(ById(RequireMain(process.Id), "UseCase-smart-card-logon"));
    WaitForHelp(process.Id, "UseCase-smart-card-logon", "Selected");
    Click(ById(RequireMain(process.Id), "UseCase-server-tls"));
    WaitForText(() => RequireMain(process.Id), "AdviceArchitecture", "Standard 2-tier");
    WaitForText(() => RequireMain(process.Id), "AdviceKey", "ECDSA-");
    WaitForText(() => RequireMain(process.Id), "AdviceWhy", "ECDSA P-384");
    WaitForHelp(process.Id, "Algo-ecc", "Included");
    WaitForHelp(process.Id, "Algo-rsa", "Optional");
    Click(ById(RequireMain(process.Id), "UseCase-dc-certificates"));
    WaitForHelp(process.Id, "Algo-rsa", "Required");
    WaitForText(() => RequireMain(process.Id), "AdviceHierarchies", "2 PKI hierarchies");
    WaitForText(() => RequireMain(process.Id), "AdviceHierarchiesCas", "RSA primary");
    WaitForText(() => RequireMain(process.Id), "AdviceHierarchiesCas", "ECDSA");
    Click(ById(RequireMain(process.Id), "UseCase-dc-certificates"));
    WaitGone(process.Id, "AdviceHierarchies");
    WaitForHelp(process.Id, "Algo-rsa", "Optional");
    WaitForText(() => RequireMain(process.Id), "AdviceKey", "ECDSA-");
    // What is not built stays on the recommendation. Host names and the steps are on the design screen.
    WaitForHelp(process.Id, "AdviceNote-0", "Not built");
    WaitForText(() => RequireMain(process.Id), "AdviceNote-0", "No physical cards");
    _ = WaitFor(() => FindById(process.Id, "AdviceGroup-Not-built"), "the Not built group");
    if (FindById(process.Id, "AdviceMore") is not null)
        throw new Exception("The reasons should all show, with no Show all reasoning button.");
    Snap(RequireMain(process.Id), "00a-discovery");
    foreach (var (width, height) in new[] { (1280, 720), (1366, 768), (1536, 864), (1440, 900), (1920, 1080) })
    {
        if (CanSize(process.Id, width, height))
            CheckPageFits(process.Id, width, height, "DiscoveryUse", "discovery screen", "00-discovery");
    }
    Maximize(process.Id);

    // Add ML-DSA: the classical hierarchy stays ECDSA, and an ML-DSA hierarchy goes beside it.
    Click(ById(RequireMain(process.Id), "UseCase-pqc"));
    WaitForText(() => RequireMain(process.Id), "AdviceHierarchies", "2 PKI hierarchies");
    WaitForText(() => RequireMain(process.Id), "AdviceHierarchiesCas", "ECDSA primary");
    WaitForHelp(process.Id, "Algo-mldsa", "Experimental");
    WaitForText(() => RequireMain(process.Id), "AdviceHierarchiesCas", "ML-DSA");
    WaitForText(() => RequireMain(process.Id), "AdviceKey", "ECDSA-");
    WaitForHelp(process.Id, "AdviceNote-1", "Experimental");
    WaitForText(() => RequireMain(process.Id), "AdviceNote-1", "ML-DSA");
    if (FindById(process.Id, "AdviceCompanion") is not null)
        throw new Exception("A mixed choice builds a second hierarchy, not a second lab.");
    Snap(RequireMain(process.Id), "00b-discovery-mixed");
    Click(ById(RequireMain(process.Id), "UseCase-pqc"));
    WaitGone(process.Id, "AdviceGroup-Experimental");
    WaitGone(process.Id, "AdviceHierarchies");

    // Use it: the designer opens on that design and says what it was recommended for.
    Click(ById(RequireMain(process.Id), "DiscoveryUse"));
    WaitForText(() => RequireMain(process.Id), "SummaryKey", "ECDSA-");
    WaitForText(() => RequireMain(process.Id), "DesignerIntro", "Recommended for Smart card logon and Server TLS (IIS, RDP)");
    WaitForHelp(process.Id, "Crypto-ecc", "Selected");
    WaitForText(() => RequireMain(process.Id), "Tag-virtual-smart-card", "Virtual smart card logon");
    Click(ById(RequireMain(process.Id), "CustomizeLab"));
    WaitForText(() => RequireMain(process.Id), "CapabilityState-virtual-smart-card", "Recommended for Smart card logon");
    WaitForText(() => RequireMain(process.Id), "CapabilityState-crl", "Required by Virtual smart card logon");
    Click(ById(RequireMain(process.Id), "CustomizeLab"));

    // The person can choose ML-DSA anyway. The designer takes it and says what changed from the recommendation.
    Click(ById(RequireMain(process.Id), "Crypto-pqc"));
    WaitForText(() => RequireMain(process.Id), "DesignerDeviations", "ML-DSA instead of ECDSA");
    Snap(RequireMain(process.Id), "00c-designer-recommended");

    // Back to the use cases, which are still chosen; Skip starts a design by hand from the lab defaults.
    Click(ById(RequireMain(process.Id), "UseCasesButton"));
    WaitForHelp(process.Id, "UseCase-smart-card-logon", "Selected");
    Click(ById(RequireMain(process.Id), "DiscoverySkip"));
    _ = WaitFor(() => FindById(process.Id, "Architecture-standard"), "the lab designer");
    WaitForText(() => RequireMain(process.Id), "DesignerIntro", "Choose an architecture and a key family");
    WaitForText(() => RequireMain(process.Id), "UseCasesButton", "Start from use cases");
    window = RequireMain(process.Id);
    if (!Selected(ById(window, "UiScale")).Contains("100%", StringComparison.Ordinal))
        throw new Exception("The page scale should stay at 100% for this check.");
    _ = ById(window, "UnsignedBanner");
    WaitForText(() => RequireMain(process.Id), "ProductName", "PKI Foundry for AD CS");
    WaitForText(() => RequireMain(process.Id), "ProductFoot", "PKI Foundry for AD CS");
    foreach (var card in new[] { "Architecture-single-tier", "Architecture-standard", "Architecture-hardened", "Architecture-custom", "Crypto-pqc", "Crypto-ecc", "Crypto-rsa" })
    {
        if (!ById(window, card).Current.IsEnabled)
            throw new Exception(card + " should be a choice.");
    }

    // The start screen offers only what this version generates: no planned architectures, no planned list.
    foreach (var gone in new[] { "Architecture-policy-3-tier", "Architecture-multi-issuer", "PlannedCapabilities", "Preset-standard", "Goal-assess-existing", "Goal-lab" })
    {
        if (FindById(process.Id, gone) is not null)
            throw new Exception(gone + " should not be on the start screen.");
    }

    WaitForText(() => RequireMain(process.Id), "OpenLabsButton", "Open a lab file");

    // A new lab starts at Standard 2-tier with ML-DSA: one domain, an offline root, an issuing CA and CRLs.
    WaitForText(() => RequireMain(process.Id), "SummaryArchitecture", "Standard 2-tier");
    WaitForText(() => RequireMain(process.Id), "SummaryKey", "ML-DSA-65");
    WaitForText(() => RequireMain(process.Id), "SummaryMachines", "5 machines · one AD domain");
    WaitForHelp(process.Id, "SummaryMachines", "LAB-ISSCA01");
    WaitForHelp(process.Id, "Crypto-pqc", "KB5087539");
    WaitForText(() => RequireMain(process.Id), "CryptoNote", "not a production recommendation");
    WaitForText(() => RequireMain(process.Id), "Tag-crl", "CRL distribution point");
    // The capabilities stay folded until the person asks to customize the lab.
    if (FindById(process.Id, "Capability-ocsp") is not null)
        throw new Exception("The capabilities should be folded behind Customize lab.");
    Snap(RequireMain(process.Id), "01b-lab-designer");

    // The whole start screen fits without scrolling at common window sizes: 1920x1080 at 150% and 125% scaling, a
    // 1366x768 laptop, 1440x900, and a full HD window. Sizes are WPF units; a scaled display uses more pixels.
    foreach (var (width, height) in new[] { (1280, 720), (1366, 768), (1536, 864), (1440, 900), (1920, 1080) })
    {
        if (CanSize(process.Id, width, height))
            CheckDesignerFits(process.Id, width, height);
    }
    Maximize(process.Id);

    // Parallel hierarchies names both, and the CAs each one builds. Turn it off again so the lab under test stays one.
    Click(ById(RequireMain(process.Id), "Parallel-hierarchies"));
    WaitForHelp(process.Id, "Parallel-hierarchies", "On");
    Click(ById(RequireMain(process.Id), "Crypto-rsa"));
    WaitForText(() => RequireMain(process.Id), "SummaryHierarchies", "2 PKI hierarchies");
    WaitForText(() => RequireMain(process.Id), "SummaryHierarchiesCas", "ML-DSA primary");
    WaitForText(() => RequireMain(process.Id), "SummaryHierarchiesCas", "RSA");
    WaitForText(() => RequireMain(process.Id), "SummaryHierarchiesCas", "LAB-ROOTCA02");
    WaitForText(() => RequireMain(process.Id), "SummaryHierarchiesCas", "LAB-ISSCA02");
    Click(ById(RequireMain(process.Id), "Crypto-rsa"));
    WaitGone(process.Id, "SummaryHierarchies");
    Click(ById(RequireMain(process.Id), "Parallel-hierarchies"));
    WaitForHelp(process.Id, "Parallel-hierarchies", "Off");
    WaitForText(() => RequireMain(process.Id), "SummaryKey", "ML-DSA-65");

    Click(ById(RequireMain(process.Id), "CustomizeLab"));
    WaitForText(() => RequireMain(process.Id), "CapabilityState-crl", "Recommended by Standard 2-tier");
    foreach (var row in new[] { ("Capability-tier0-hardening", "Tier 0 hardening"), ("Capability-adcs-roles", "AD CS role separation"), ("Capability-ca-backup", "CA backup"), ("Capability-ndes", "NDES"), ("Capability-cep-ces", "CEP/CES") })
        WaitForText(() => RequireMain(process.Id), row.Item1, row.Item2);

    // OCSP is the person's choice, and CRL publishing becomes its required dependency.
    Toggle(ById(RequireMain(process.Id), "Capability-ocsp"));
    WaitForText(() => RequireMain(process.Id), "CapabilityState-ocsp", "Selected by you");
    WaitForText(() => RequireMain(process.Id), "CapabilityState-crl", "Required by Online Responder");
    if (ById(RequireMain(process.Id), "Capability-crl").Current.IsEnabled)
        throw new Exception("CRL publishing should stay on while OCSP needs it.");
    WaitForHelp(process.Id, "SummaryMachines", "LAB-OCSP01");
    WaitForText(() => RequireMain(process.Id), "Tag-ocsp", "Online Responder");
    Snap(RequireMain(process.Id), "01d-designer-customize");

    // Hardened recommends its own capabilities. It does not add a domain.
    Click(ById(RequireMain(process.Id), "Architecture-hardened"));
    WaitForText(() => RequireMain(process.Id), "SummaryArchitecture", "Hardened 2-tier");
    WaitForText(() => RequireMain(process.Id), "CapabilityState-tier0", "Required by Tier 0 hardening");
    WaitForText(() => RequireMain(process.Id), "CapabilityState-key-ceremony", "Recommended by Hardened 2-tier");
    WaitForText(() => RequireMain(process.Id), "CapabilityState-tier0-hardening", "Recommended by Hardened 2-tier");
    WaitForText(() => RequireMain(process.Id), "CapabilityState-adcs-roles", "Recommended by Hardened 2-tier");
    WaitForText(() => RequireMain(process.Id), "CapabilityState-ca-backup", "Recommended by Hardened 2-tier");
    var ndes = ById(RequireMain(process.Id), "Capability-ndes");
    if (!ndes.Current.IsEnabled)
        throw new Exception("NDES should be a choice on an enterprise CA.");
    if (ndes.GetCurrentPattern(TogglePattern.Pattern) is TogglePattern ndesToggle && ndesToggle.Current.ToggleState == ToggleState.On)
        throw new Exception("Hardened should leave NDES off until it is chosen.");
    WaitForText(() => RequireMain(process.Id), "SummaryKey", "ML-DSA-87");
    WaitForText(() => RequireMain(process.Id), "SummaryMachines", "one AD domain");

    // A recommendation turned off shows in the summary as struck through, and comes back with Use the recommendations.
    Toggle(ById(RequireMain(process.Id), "Capability-ca-audit"));
    WaitForText(() => RequireMain(process.Id), "CapabilityState-ca-audit", "Turned off by you");
    WaitForHelp(process.Id, "Tag-ca-audit", "Turned off by you");
    Click(WaitFor(() => FindById(process.Id, "UseRecommendations"), "Use the recommendations"));
    WaitForText(() => RequireMain(process.Id), "CapabilityState-ca-audit", "Recommended by Hardened 2-tier");
    // That cleared the OCSP choice too, which Hardened recommends anyway.
    WaitForText(() => RequireMain(process.Id), "CapabilityState-ocsp", "Recommended by Hardened 2-tier");
    Toggle(ById(RequireMain(process.Id), "Capability-ca-audit"));
    WaitForText(() => RequireMain(process.Id), "CapabilityState-ca-audit", "Turned off by you");

    // Single-tier has no AD: OCSP is not available, and says why.
    Click(ById(RequireMain(process.Id), "Architecture-single-tier"));
    WaitForText(() => RequireMain(process.Id), "SummaryArchitecture", "Single-tier");
    WaitForText(() => RequireMain(process.Id), "CapabilityState-ocsp", "standalone CA");
    if (ById(RequireMain(process.Id), "Capability-ocsp").Current.IsEnabled)
        throw new Exception("OCSP should not be a choice without an enterprise CA.");
    WaitForText(() => RequireMain(process.Id), "CapabilityState-ndes", "enterprise CA");
    if (ById(RequireMain(process.Id), "Capability-ndes").Current.IsEnabled)
        throw new Exception("NDES should not be a choice without an enterprise CA.");
    if (!ById(RequireMain(process.Id), "Capability-ca-backup").Current.IsEnabled)
        throw new Exception("A CA backup drill should be available on Single-tier.");
    WaitForText(() => RequireMain(process.Id), "SummaryMachines", "1 machine · no Active Directory");
    Snap(RequireMain(process.Id), "01c-designer-single-tier");

    // Back on Standard, auditing stays off as the person left it, which is also Standard's default. OCSP is a choice again.
    Click(ById(RequireMain(process.Id), "Architecture-standard"));
    WaitForText(() => RequireMain(process.Id), "SummaryArchitecture", "Standard 2-tier");
    Toggle(ById(RequireMain(process.Id), "Capability-ocsp"));
    WaitForText(() => RequireMain(process.Id), "CapabilityState-ocsp", "Selected by you");
    WaitForHelp(process.Id, "SummaryMachines", "LAB-OCSP01");

    // NDES adds a server only while it is on. Turn it off again so the lab under test stays as it was.
    Toggle(ById(RequireMain(process.Id), "Capability-ndes"));
    WaitForHelp(process.Id, "SummaryMachines", "LAB-NDES01");
    Toggle(ById(RequireMain(process.Id), "Capability-ndes"));
    _ = WaitFor(() => FindById(process.Id, "SummaryMachines") is { } machines && !machines.Current.HelpText.Contains("LAB-NDES01", StringComparison.Ordinal) ? machines : null,
        "NDES removed from the inventory");

    // The key family is its own choice. This lab uses RSA, on a Custom hierarchy chosen on the design page.
    Click(ById(RequireMain(process.Id), "Crypto-rsa"));
    WaitForText(() => RequireMain(process.Id), "SummaryKey", "RSA-4096");
    WaitGone(process.Id, "CryptoNote");
    Click(ById(RequireMain(process.Id), "Architecture-custom"));
    WaitForText(() => RequireMain(process.Id), "SummaryArchitecture", "Custom");
    WaitForHelp(process.Id, "Architecture-custom", "Selected");
    WaitForText(() => RequireMain(process.Id), "CapabilityState-ocsp", "Selected by you");
    Snap(RequireMain(process.Id), "01e-designer-custom");
    Click(ById(RequireMain(process.Id), "DesignerContinue"));
    var suggested = ReadText(ById(RequireMain(process.Id), "ProjectNameBox"));
    if (!System.Text.RegularExpressions.Regex.IsMatch(suggested, @"^Custom lab - \d{4}-\d{2}-\d{2} \d{4}$"))
        throw new Exception("The suggested lab name should be the architecture and the time. It was: " + suggested);
    WaitForText(() => RequireMain(process.Id), "ChosenPresetSummary", "Online Responder (OCSP)");
    SetText(ById(RequireMain(process.Id), "ProjectNameBox"), "UI check lab");
    Click(ById(RequireMain(process.Id), "CreateProjectButton"));
    WaitForText(() => RequireMain(process.Id), "SubtitleText", "Custom lab");
    WaitForText(() => RequireMain(process.Id), "SubtitleText", "isolated lab");
    // The lab opens on the design page. Before you build is first, and a waiting step such as VMs stays closed.
    WaitForText(() => RequireMain(process.Id), "StepStatus-design-choices", "Current");
    if (FindById(process.Id, "StepStatus-lab-boundary") is not null)
        throw new Exception("The lab boundary should be part of the design page, not its own step.");
    SetText(ById(RequireMain(process.Id), "OrganizationBox"), "Lab fixture");
    SetText(ById(RequireMain(process.Id), "ScopeBox"), "Isolated lab");

    // Typing marks the step unsaved. Save confirms with a toast; Discard asks, then puts back what was saved.
    WaitForText(() => RequireMain(process.Id), "UnsavedChanges", "Unsaved changes");
    Click(ById(RequireMain(process.Id), "SaveProjectButton"));
    WaitForText(() => RequireMain(process.Id), "SaveToast", "Saved");
    Snap(RequireMain(process.Id), "02b-saved-toast");
    WaitGone(process.Id, "UnsavedChanges");
    SetText(ById(RequireMain(process.Id), "ScopeBox"), "Throwaway scope");
    WaitForText(() => RequireMain(process.Id), "UnsavedChanges", "Unsaved changes");
    Snap(RequireMain(process.Id), "02a-unsaved");
    var discarding = Task.Run(() => Click(ById(RequireMain(process.Id), "DiscardChangesButton")));
    var discardQuestion = WaitFor(() => FindOwned(process.Id, "ChoiceDialog"), "the discard question");
    Click(ById(discardQuestion, "ChoicePrimary"));
    if (!discarding.Wait(TimeSpan.FromSeconds(15)))
        throw new Exception("Discard did not finish.");
    WaitForText(() => RequireMain(process.Id), "ScopeBox", "Isolated lab");
    WaitGone(process.Id, "UnsavedChanges");
    if (!ById(RequireMain(process.Id), "Section-ca").Current.HelpText.Contains("Finish Before you build first", StringComparison.Ordinal))
        throw new Exception("CA design should stay locked until the acknowledgment is saved.");
    if (!ById(RequireMain(process.Id), "Section-os").Current.HelpText.Contains("Finish Before you build first", StringComparison.Ordinal))
        throw new Exception("Operating system should name the acknowledgment, the section that has to be finished first.");
    if (FindById(process.Id, "LabDesignSummary") is not null)
        throw new Exception("The lab design stays hidden until the acknowledgment is saved.");
    WaitForText(() => RequireMain(process.Id), "StepStatus-lab-vms", "Locked");
    Click(ById(RequireMain(process.Id), "Step-lab-vms"));
    WaitForText(() => RequireMain(process.Id), "StatusText", "waiting on");
    WaitForText(() => RequireMain(process.Id), "JourneyStatus-lab-vms", "Locked");
    if (FindById(process.Id, "LockedStepBanner") is null)
        throw new Exception("Locked steps should display the read-only LockedStepBanner.");
    if (ById(RequireMain(process.Id), "RecordStepButton").Current.IsEnabled)
        throw new Exception("RecordStepButton must stay disabled when viewing a locked step.");
    Click(ById(RequireMain(process.Id), "Step-design-choices"));
    WaitForText(() => RequireMain(process.Id), "StepStatus-design-choices", "Current");
    // Until the person chooses, the inventory is open only on a page at least 1440 units wide. Then open it.
    {
        var main = RequireMain(process.Id);
        var units = main.Current.BoundingRectangle.Width / WindowScale(main);
        var shown = FindById(process.Id, "InventoryScroller") is not null;
        if (shown != units >= 1460 && Math.Abs(units - 1440) > 20)
            throw new Exception("At " + units.ToString("0") + " units wide the inventory should be " + (units >= 1440 ? "open" : "hidden") + ".");
        if (!shown)
            Click(ById(main, "SidePaneToggle"));
    }
    WaitForText(() => RequireMain(process.Id), "Inventory-LAB-DC01", "LAB-DC01");
    Snap(RequireMain(process.Id), "02-design-lab-section");

    Click(ById(RequireMain(process.Id), "SectionDone-disclaimer"));
    WaitForText(() => RequireMain(process.Id), "SectionError-disclaimer", "isolated from production");
    Toggle(WaitFor(() => FindById(process.Id, "Question-lab-isolated"), "isolation confirmation"));
    Click(ById(RequireMain(process.Id), "SectionDone-disclaimer"));
    WaitFor(() => FindById(process.Id, "SectionDone-ca"), "CA design to open");

    // The designer's choices are a summary here, never asked again.
    WaitForText(() => RequireMain(process.Id), "LabDesignSummary", "Custom · RSA-4096 · CRL distribution point, Online Responder (OCSP)");
    foreach (var asked in new[] { "Question-lab-preset", "Question-algorithm-intent", "Question-lab-revocation", "Question-directory-layout", "Question-directory-option-tier0" })
    {
        if (FindById(process.Id, asked) is not null)
            throw new Exception(asked + " is the lab designer's. The design page should not ask it again.");
    }

    // Reference text sits behind an info button that screen readers can read; the hint stays visible.
    var info = WaitFor(() => FindById(process.Id, "Info-hierarchy-intent"), "hierarchy info button");
    if (!info.Current.HelpText.Contains("A Custom lab chooses it here", StringComparison.Ordinal))
        throw new Exception("The hierarchy info button does not carry its details.");
    WaitForText(() => RequireMain(process.Id), "Hint-hierarchy-intent", "reopens the CA steps");

    // A Custom lab chooses its hierarchy here, from the lab default of two tiers, marked as the default.
    foreach (var (question, expected) in new[] { ("hierarchy-intent", "2 tiers"), ("ca-key-size-rsa", "4096") })
    {
        var chosen = Selected(ById(RequireMain(process.Id), "Question-" + question));
        if (!chosen.Contains(expected, StringComparison.Ordinal))
            throw new Exception(question + " should start at " + expected + ". It shows: " + chosen);
    }
    var hierarchyCombo = ById(RequireMain(process.Id), "Question-hierarchy-intent");
    ((ExpandCollapsePattern)hierarchyCombo.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
    var defaultTier = WaitFor(() => hierarchyCombo.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "Option-hierarchy-intent-ad-2")), "the two-tier option");
    if (defaultTier.Current.HelpText != "The lab default")
        throw new Exception("The two-tier option should be marked as the lab default.");
    if (hierarchyCombo.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, "Not answered")) is not null
        || hierarchyCombo.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "Option-hierarchy-intent-choose")) is not null)
        throw new Exception("A lab hierarchy should offer neither Not answered nor Choose for me.");
    var threeTier = hierarchyCombo.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "Option-hierarchy-intent-ad-3"));
    if (threeTier is null || !threeTier.Current.Name.Contains("planned", StringComparison.Ordinal))
        throw new Exception("The three-tier hierarchy should say it is planned.");
    Snap(RequireMain(process.Id), "02d-lab-defaults");
    ((ExpandCollapsePattern)hierarchyCombo.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Collapse();
    // The CA names, the URLs and the transfer are under More options, folded while they are the lab's own.
    WaitForText(() => RequireMain(process.Id), "MoreCount-ca", "at the lab defaults");
    if (!ById(RequireMain(process.Id), "More-ca").Current.Name.EndsWith("collapsed", StringComparison.Ordinal) || FindById(process.Id, "Question-ca-root-name") is not null)
        throw new Exception("More options should start folded in CA design.");
    Click(ById(RequireMain(process.Id), "More-ca"));
    _ = WaitFor(() => FindById(process.Id, "Question-ca-root-name"), "the root CA name under More options");
    // Two tiers have an offline root, so the design asks how files reach it: the transfer disk unless changed.
    if (!Selected(WaitFor(() => FindById(process.Id, "Question-ca-offline-transfer"), "the offline transfer question")).Contains("Transfer disk", StringComparison.Ordinal))
        throw new Exception("The offline root should start with the transfer disk.");

    ChooseOn(process.Id, "Question-hierarchy-intent", "AD integrated | 1 tier — online enterprise root CA");
    WaitGone(process.Id, "Question-ca-offline-transfer");
    // The key family changes in the lab design, which opens in place.
    Click(ById(RequireMain(process.Id), "LabDesignToggle"));
    Click(WaitFor(() => FindById(process.Id, "Crypto-pqc"), "the key families"));
    WaitForHelp(process.Id, "Crypto-pqc", "Selected");
    WaitForText(() => RequireMain(process.Id), "CryptoNote", "not a production recommendation");
    WaitFor(() => FindById(process.Id, "Question-ca-key-size-pqc"), "the ML-DSA parameter set");
    if (!Selected(ById(RequireMain(process.Id), "Question-ca-ksp")).Contains("Microsoft Software Key Storage Provider", StringComparison.Ordinal))
        throw new Exception("The CA key should start in the Microsoft Software Key Storage Provider.");
    ChooseOn(process.Id, "Question-ca-ksp", "Pure Hardware");
    WaitFor(() => FindById(process.Id, "Question-ca-ksp-name"), "the custom provider name");
    ChooseOn(process.Id, "Question-ca-ksp", "Microsoft Software Key Storage Provider");
    WaitGone(process.Id, "Question-ca-ksp-name");
    Snap(RequireMain(process.Id), "02e-design-page-designer");
    // The operating system stays locked until CA design is finished, so finish it while it still uses ML-DSA.
    Click(ById(RequireMain(process.Id), "SectionDone-ca"));
    // ML-DSA rules out Windows Server 2022: the option stays listed, turned off, with the reason.
    var osCombo = WaitFor(() => FindById(process.Id, "Question-lab-os-version"), "the OS version");
    ((ExpandCollapsePattern)osCombo.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
    var server2022 = WaitFor(() => osCombo.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "Option-lab-os-version-2022")), "the 2022 option");
    if (server2022.Current.IsEnabled || !server2022.Current.Name.Contains("ML-DSA, which needs 2025", StringComparison.Ordinal))
        throw new Exception("Windows Server 2022 should be off while the CA design uses ML-DSA. It reads: " + server2022.Current.Name);
    Snap(RequireMain(process.Id), "02c-2022-ruled-out");
    ((ExpandCollapsePattern)osCombo.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Collapse();
    Click(ById(RequireMain(process.Id), "Section-ca"));
    Click(WaitFor(() => FindById(process.Id, "Crypto-rsa"), "RSA in the lab design"));
    WaitGone(process.Id, "Question-ca-key-size-pqc");
    ChooseOn(process.Id, "Question-ca-key-size-rsa", "3072 bits");
    WaitForText(() => RequireMain(process.Id), "Inventory-LAB-ROOTCA01", "LAB-ROOTCA01");
    WaitForText(() => RequireMain(process.Id), "Inventory-LAB-PKIWEB01", "LAB-PKIWEB01");
    WaitForText(() => RequireMain(process.Id), "Inventory-LAB-OCSP01", "LAB-OCSP01");
    // The URLs follow the domain until the person types their own.
    WaitForText(() => RequireMain(process.Id), "Question-ca-http-url", "http://pki.corp.local/pki");
    WaitForText(() => RequireMain(process.Id), "Question-ca-ocsp-url", "http://ocsp.corp.local/ocsp");
    WaitForText(() => RequireMain(process.Id), "Follows-ca-http-url", "Follows the forest root");
    Snap(RequireMain(process.Id), "03a-revocation-urls");
    // Done saves a URL the person typed. It does not wait for the Save button or for Record.
    SetText(ById(RequireMain(process.Id), "Question-ca-http-url"), "http://crl.corp.local/certs");
    Click(ById(RequireMain(process.Id), "SectionDone-ca"));
    Click(WaitFor(() => FindById(process.Id, "Section-ca"), "the CA section again"));
    WaitForText(() => RequireMain(process.Id), "Question-ca-http-url", "http://crl.corp.local/certs");
    WaitForText(() => RequireMain(process.Id), "MoreCount-ca", "1 not at the lab default");
    WaitForHelp(process.Id, "More-ca", "CRL and CA certificate URL");
    SetText(ById(RequireMain(process.Id), "Question-ca-http-url"), "http://pki.corp.local/pki");
    Click(ById(RequireMain(process.Id), "SectionDone-ca"));
    WaitForText(() => RequireMain(process.Id), "SectionSummary-ca", "RSA");
    Click(WaitFor(() => FindById(process.Id, "SectionDone-os"), "the operating system section"));

    // Directory: DNS, and one domain by default. The child domain is a capability in the lab design.
    // DNS and the NetBIOS names are under More options.
    Click(WaitFor(() => FindById(process.Id, "More-directory"), "More options in Directory"));
    ChooseOn(process.Id, "Question-lab-dns", "AD-integrated DNS on the domain controller");
    // One domain is corp.local (CORP). With the child domain, the servers join hq.corp.local (HQ) under it.
    WaitForExact(process.Id, "Question-directory-domain", "corp.local");
    WaitForExact(process.Id, "Question-directory-netbios", "CORP");
    if (FindById(process.Id, "Inventory-LAB-DC02") is not null)
        throw new Exception("A lab should start with one domain.");
    Toggle(ById(RequireMain(process.Id), "Capability-child-domain"));
    WaitForExact(process.Id, "Question-directory-forest-root", "corp.local");
    WaitForExact(process.Id, "Question-directory-domain", "hq.corp.local");
    WaitForExact(process.Id, "Question-directory-netbios", "HQ");
    WaitForText(() => RequireMain(process.Id), "Inventory-LAB-DC02", "LAB-DC02");
    WaitFor(() => FindById(process.Id, "StepStatus-lab-child-domain"), "the child domain step");
    Snap(RequireMain(process.Id), "03b-directory-child");
    // This check carries on with one domain, which its directory check sample was collected from.
    Toggle(ById(RequireMain(process.Id), "Capability-child-domain"));
    WaitGone(process.Id, "Question-directory-forest-root");
    WaitForExact(process.Id, "Question-directory-domain", "corp.local");
    Click(ById(RequireMain(process.Id), "LabDesignToggle"));
    WaitGone(process.Id, "Capability-child-domain");
    SetText(ById(RequireMain(process.Id), "Question-directory-domain"), "lab.example");
    SetText(ById(RequireMain(process.Id), "Question-directory-netbios"), "LAB");
    Click(ById(RequireMain(process.Id), "SectionDone-directory"));
    WaitForText(() => RequireMain(process.Id), "SectionSummary-directory", "lab.example");
    WaitGone(process.Id, "Inventory-LAB-DC02");
    WaitGone(process.Id, "StepStatus-lab-child-domain");

    // Machines, then network. Auto hides the address box. The uplink follows the Hyper-V build.
    ChooseOn(process.Id, "Question-lab-vm-build", "Hyper-V script (from a sysprepped VHDX)");
    ChooseOn(process.Id, "Question-lab-test-machines", "A Windows 11 client");
    WaitForText(() => RequireMain(process.Id), "Inventory-LAB-CL01", "LAB-CL01");
    Click(ById(RequireMain(process.Id), "SectionDone-machines"));
    WaitForText(() => RequireMain(process.Id), "SectionSummary-machines", "Hyper-V script");
    if (!Selected(WaitFor(() => FindById(process.Id, "Question-lab-address-mode"), "the address mode")).Contains("Auto", StringComparison.Ordinal))
        throw new Exception("The lab should propose its address space.");
    if (FindById(process.Id, "Question-lab-network") is not null)
        throw new Exception("Auto should hide the address box.");
    WaitFor(() => FindById(process.Id, "Question-lab-uplink"), "the uplink, which follows a Hyper-V build");
    if (!Selected(ById(RequireMain(process.Id), "Question-lab-firewall")).Contains("Role defaults", StringComparison.Ordinal))
        throw new Exception("A new lab should record role defaults.");
    // RPC planning is under More options.
    if (FindById(process.Id, "Question-lab-rpc-dc") is not null)
        throw new Exception("RPC planning should be folded under More options.");
    Snap(RequireMain(process.Id), "03g-network-folded");
    Click(ById(RequireMain(process.Id), "More-network"));
    WaitFor(() => FindById(process.Id, "Question-lab-rpc-dc"), "domain controller RPC, because this lab has one");
    ChooseOn(process.Id, "Question-lab-rpc-dc", "Plan a static RPC range for the domain controllers");
    WaitForText(() => RequireMain(process.Id), "Question-lab-rpc-dc-range", "40000-42000");
    ChooseOn(process.Id, "Question-lab-rpc-ca", "Pin CertSrv Request to one TCP port");
    WaitForText(() => RequireMain(process.Id), "Question-lab-rpc-ca-port", "42001");
    ChooseOn(process.Id, "Question-lab-rpc-dc", "Dynamic RPC (Windows default)");
    ChooseOn(process.Id, "Question-lab-rpc-ca", "Dynamic RPC (Windows default)");
    WaitGone(process.Id, "Question-lab-rpc-dc-range");
    WaitGone(process.Id, "Question-lab-rpc-ca-port");
    Click(ById(RequireMain(process.Id), "SectionDone-network"));
    Snap(RequireMain(process.Id), "03-design-complete");

    // With every section complete the design is ready, so Record and continue replaces Record step.
    if (FindById(process.Id, "RecordStepButton") is { Current.IsOffscreen: false })
        throw new Exception("Record step should give way to Record and continue on a step that is ready.");
    Click(ById(RequireMain(process.Id), "RecordContinueButton"));
    WaitForText(() => RequireMain(process.Id), "StepStatus-design-choices", "Done");
    WaitForText(() => RequireMain(process.Id), "JourneyStatus-lab-vms", "Active");
    // The VM step is guided: host settings first, then Build per VM. Build waits for the host settings.
    if (ById(RequireMain(process.Id), "BuildFor-dc").Current.IsEnabled)
        throw new Exception("Build should wait for the host settings.");
    SetText(ById(RequireMain(process.Id), "HostServerTemplate"), @"templates\ws.vhdx");
    Click(ById(RequireMain(process.Id), "HostSave"));
    WaitForText(() => RequireMain(process.Id), "HostError", "full path");
    SetText(ById(RequireMain(process.Id), "HostServerTemplate"), @"D:\Hyper-V\Templates\WS2025-Desktop.vhdx");
    SetText(ById(RequireMain(process.Id), "HostMemory"), "6");
    Snap(RequireMain(process.Id), "03-host");
    Click(ById(RequireMain(process.Id), "HostSave"));
    WaitForText(() => RequireMain(process.Id), "HostSwitch", "Internal switch P0-LabNet");
    WaitForText(() => RequireMain(process.Id), "BuildProgress", "0 of 5 built");

    // Names and addresses are confirmed before the first build, since a built VM keeps its name.
    if (ById(RequireMain(process.Id), "BuildFor-dc").Current.IsEnabled)
        throw new Exception("Build should wait for the names and addresses to be confirmed.");
    WaitForText(() => RequireMain(process.Id), "ConfirmWarning", "rename servers and change static IPs");
    Click(ById(RequireMain(process.Id), "ConfirmInventory"));
    WaitForText(() => RequireMain(process.Id), "ConfirmState", "Confirmed");

    // A host check that says STOP ends the guide there, and the row says so.
    var stopping = Task.Run(() => Click(ById(RequireMain(process.Id), "BuildFor-root-ca")));
    var stopWindow = WaitFor(() => FindPreview(process.Id), "the root CA build guide");
    Click(ById(stopWindow, "GuideStop"));
    if (!stopping.Wait(TimeSpan.FromSeconds(15)))
        throw new Exception("Stop did not close the guide.");
    WaitForText(() => RequireMain(process.Id), "Pipeline-LAB-ROOTCA01-1", "Host: stopped here");
    WaitForText(() => RequireMain(process.Id), "Pipeline-LAB-ROOTCA01-2", "Create: not reached");
    WaitForText(() => RequireMain(process.Id), "BuildState-root-ca", "Not built");

    // Build walks one VM: prepare the host, create the VM, set it up, then mark it built.
    var building = Task.Run(() => Click(ById(RequireMain(process.Id), "BuildFor-dc")));
    var buildWindow = WaitFor(() => FindPreview(process.Id), "the build guide");
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-1-1", "$vm       = 'LAB-DC01'");
    if (Environment.GetEnvironmentVariable("FOUNDRY_UICHECK_SHOTS") is { Length: > 0 } shotFolder)
        File.WriteAllText(Path.Combine(shotFolder, "hostcheck-LAB-DC01.ps1"), ReadText(ById(buildWindow, "GuideCommand-1-1")));
    WaitForText(() => FindPreview(process.Id)!, "PasteWarning", "Paste into Notepad first");
    Snap(buildWindow, "03c-host-check");
    Click(ById(buildWindow, "GuideNext"));
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-2-1", "-CreateInternalSwitch -HostAddress 10.10.10.1/24 -VmRoot 'D:\\Hyper-V\\Lab' -VmName LAB-DC01 -MemoryStartupBytes 6GB -Start");
    Click(ById(buildWindow, "GuideSkip"));
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-3-2", "Rename-Computer -NewName LAB-DC01 -Restart");
    Snap(buildWindow, "03d-build-guide");
    // The guide is owned by the main window: no taskbar button of its own, and its title bar on the screen.
    var guideWindow = Shots.TopWindows(process.Id).SingleOrDefault(item => item.Title == "Build LAB-DC01")
        ?? throw new Exception("The build guide is not a top-level window of the app.");
    if (guideWindow.AppWindow)
        throw new Exception("The build guide has its own taskbar button: " + guideWindow);
    if (guideWindow.Top < Shots.WorkTop() || guideWindow.Bottom > Shots.WorkBottom())
        throw new Exception("The build guide is not on the screen: " + guideWindow);
    Click(ById(buildWindow, "ConfirmImportButton"));
    if (!building.Wait(TimeSpan.FromSeconds(15)))
        throw new Exception("The build guide did not close.");
    WaitForText(() => RequireMain(process.Id), "BuildState-dc", "Built");
    WaitForText(() => RequireMain(process.Id), "Inventory-LAB-DC01", "built");
    WaitForText(() => RequireMain(process.Id), "Pipeline-LAB-DC01-1", "Host: done");
    WaitForText(() => RequireMain(process.Id), "Pipeline-LAB-DC01-2", "Create: skipped");
    WaitForText(() => RequireMain(process.Id), "Pipeline-LAB-DC01-3", "Set up: done");
    Snap(RequireMain(process.Id), "03e-vms-built");

    // The folder, the script and the read-only template are one-time: the next VM's guide folds them, and keeps the host check.
    var nextBuild = Task.Run(() => Click(ById(RequireMain(process.Id), "BuildFor-pki-web")));
    var nextWindow = WaitFor(() => FindPreview(process.Id), "the second build guide");
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-1-1", "$vm       = 'LAB-PKIWEB01'");
    WaitFor(() => FindPreview(process.Id)?.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "GuideDone-1-2")), "the saved script, folded");
    WaitFor(() => FindPreview(process.Id)?.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "GuideDone-1-3")), "the read-only template, folded");
    Snap(nextWindow, "03f-host-prepared");
    Click(ById(nextWindow, "CancelImportButton"));
    if (!nextBuild.Wait(TimeSpan.FromSeconds(15)))
        throw new Exception("The second build guide did not close.");
    WaitForText(() => RequireMain(process.Id), "BuildState-pki-web", "Not built");

    // The per-VM commands, the script and the address rows sit in Manual steps.
    Click(ById(RequireMain(process.Id), "ManualSteps"));
    WaitForText(() => RequireMain(process.Id), "VmsFor-servers", "LAB-DC01, LAB-ROOTCA01, LAB-PKIWEB01, LAB-OCSP01");
    WaitForText(() => RequireMain(process.Id), "InventoryAddress-dc", "10.10.10.10");
    WaitForText(() => RequireMain(process.Id), "AddressFor-dc", "LAB-DC01 · 10.10.10.10");
    // Each server's commands sit in a collapsed row with Copy on it; Expand all opens every row.
    if (FindById(process.Id, "Copy-AddressFor-dc") is null)
        throw new Exception("The domain controller's address row has no Copy button.");
    Click(ById(RequireMain(process.Id), "ExpandAll-addresses"));
    WaitForText(() => RequireMain(process.Id), "ExpandAll-addresses", "Collapse all");

    // Static IPs can change too, but only inside the design's lab network.
    Click(ById(RequireMain(process.Id), "InventoryChangeIps"));
    SetText(WaitFor(() => FindById(process.Id, "InventoryIp-pki-web"), "web server address box"), "192.168.1.30");
    Click(ById(RequireMain(process.Id), "InventorySaveIps"));
    WaitForText(() => RequireMain(process.Id), "InventoryNameError", "outside the lab network 10.10.10.0/24");
    Snap(RequireMain(process.Id), "03c-change-ips");
    SetText(ById(RequireMain(process.Id), "InventoryIp-pki-web"), "10.10.10.80");
    Click(ById(RequireMain(process.Id), "InventorySaveIps"));
    WaitForText(() => RequireMain(process.Id), "InventoryAddress-pki-web", "10.10.10.80");
    WaitForText(() => RequireMain(process.Id), "AddressFor-pki-web", "LAB-PKIWEB01 · 10.10.10.80");
    Click(ById(RequireMain(process.Id), "InventoryResetIps"));
    WaitForText(() => RequireMain(process.Id), "AddressFor-pki-web", "LAB-PKIWEB01 · 10.10.10.30");
    Snap(RequireMain(process.Id), "03a-vms");

    // Until a machine is built, the person can rename it. A bad name is refused; a good one flows into the commands.
    Click(ById(RequireMain(process.Id), "InventoryRename"));
    SetText(WaitFor(() => FindById(process.Id, "InventoryName-pki-web"), "web server name box"), "LAB_WEB");
    if (ById(RequireMain(process.Id), "InventoryName-dc").Current.IsEnabled)
        throw new Exception("A VM marked built should keep its name.");
    Click(ById(RequireMain(process.Id), "InventorySaveNames"));
    WaitForText(() => RequireMain(process.Id), "InventoryNameError", "letters, digits and hyphens");
    Snap(RequireMain(process.Id), "03b-rename-servers");
    SetText(ById(RequireMain(process.Id), "InventoryName-pki-web"), "lab-web01");
    Click(ById(RequireMain(process.Id), "InventorySaveNames"));
    WaitForText(() => RequireMain(process.Id), "Inventory-LAB-WEB01", "LAB-WEB01");
    WaitForText(() => RequireMain(process.Id), "VmsFor-servers", "LAB-DC01, LAB-ROOTCA01, LAB-WEB01, LAB-OCSP01");
    WaitForText(() => RequireMain(process.Id), "ConfirmWarning", "changed since you confirmed");
    Click(ById(RequireMain(process.Id), "InventoryResetNames"));
    WaitForText(() => RequireMain(process.Id), "VmsFor-servers", "LAB-DC01, LAB-ROOTCA01, LAB-PKIWEB01, LAB-OCSP01");
    foreach (var step in new[] { "lab-pki-web", "lab-ca-publishing", "lab-online-responder" })
        WaitForText(() => RequireMain(process.Id), "StepStatus-" + step, "Locked");
    WaitForText(() => RequireMain(process.Id), "VmsFor-clients", "LAB-CL01");
    Click(ById(RequireMain(process.Id), "RecordContinueButton"));

    WaitForText(() => RequireMain(process.Id), "JourneyStatus-lab-server-readiness", "Active");
    // Recording the VM step leaves names open: each built VM keeps its own.
    _ = WaitFor(() => FindById(process.Id, "InventoryRename"), "Rename servers after the VM step");
    WaitForText(() => RequireMain(process.Id), "ReadinessFor-enterprise-ca", "Not imported yet");
    WaitForText(() => RequireMain(process.Id), "ReadinessProgress", "0 of 5 servers imported");
    if (FindById(process.Id, "ManualSteps") is null || FindById(process.Id, "ToggleScript-lab-server-readiness") is not null)
        throw new Exception("The readiness script tools should be folded into Manual steps.");
    Click(ById(RequireMain(process.Id), "RecordStepButton"));
    WaitForText(() => RequireMain(process.Id), "JourneyError", "Import at least one server readiness observation");
    Toggle(ById(RequireMain(process.Id), "SkipReadinessCollection"));
    WaitFor(() => FindById(process.Id, "RecordContinueButton") is { Current.IsOffscreen: false } ready ? ready : null, "record and continue after skipping collection");
    WaitForText(() => RequireMain(process.Id), "ReadinessProgress", "Collection skipped");
    Toggle(ById(RequireMain(process.Id), "SkipReadinessCollection"));
    WaitFor(() => FindById(process.Id, "RecordStepButton") is { Current.IsOffscreen: false } record ? record : null, "record step after turning the skip off");
    Click(ById(RequireMain(process.Id), "RecordStepButton"));
    WaitForText(() => RequireMain(process.Id), "JourneyError", "Import at least one server readiness observation");

    var sample = ById(RequireMain(process.Id), "ImportSample-lab-server-readiness");
    var sampling = Task.Run(() => Click(sample));
    var samplePreview = WaitFor(() => FindPreview(process.Id), "readiness preview");
    if (!ReadText(ById(samplePreview, "PreviewBody")).Contains("Synthetic: yes", StringComparison.Ordinal))
        throw new Exception("The readiness preview did not mark the sample as synthetic.");
    Click(ById(samplePreview, "ConfirmImportButton"));
    if (!sampling.Wait(TimeSpan.FromSeconds(15)))
        throw new Exception("Sample import did not finish.");
    WaitForText(() => RequireMain(process.Id), "StatusText", "The step is not recorded");
    WaitForText(() => RequireMain(process.Id), "ReadinessFor-domain-controller", "Imported from LABDC");
    WaitForText(() => RequireMain(process.Id), "Inventory-LAB-DC01", "read");
    // Each readiness row has Collect: a guide through putting the script on the server, running it, and importing.
    var rowImport = FindById(process.Id, "ImportFor-enterprise-ca")
        ?? throw new Exception("The enterprise CA readiness row has no Collect button.");
    var pasting = Task.Run(() => Click(rowImport));
    var pasteWindow = WaitFor(() => FindPreview(process.Id), "the collect guide");
    // The VMs step named and addressed it, so the guide opens its Hyper-V console instead.
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-1-1", "vmconnect.exe localhost LAB-ROOTCA01");
    if (ReadText(ById(FindPreview(process.Id)!, "GuideCommand-1-2")).Contains("Rename-Computer", StringComparison.Ordinal))
        throw new Exception("The readiness guide should not repeat the name and address step.");
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-1-2", "lines of Get-LabServerReadiness.ps1");
    Snap(pasteWindow, "04a-collect-step1");
    Click(ById(pasteWindow, "GuideNext"));
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-2-1", @"-IntendedRole enterprise-ca -OutputPath C:\Temp\P0.PKI\server-readiness-LAB-ROOTCA01.json");
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-2-1", "Set-Clipboard");
    Click(ById(pasteWindow, "GuideNext"));
    // The last page imports: Paste JSON first, with the command that puts that server's file on the clipboard.
    pasteWindow = WaitFor(() => FindPreview(process.Id) is { } open && open.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "ImportPasteBox")) is not null ? open : null, "the import page");
    if (!ReadText(ById(pasteWindow, "ClipboardCommand")).Contains(@"server-readiness-LAB-ROOTCA01.json -Raw | Set-Clipboard", StringComparison.Ordinal))
        throw new Exception("The clipboard command does not name the root CA's file: " + ReadText(ById(pasteWindow, "ClipboardCommand")));
    SetText(ById(pasteWindow, "ImportPasteBox"), "not json");
    WaitForText(() => FindPreview(process.Id)!, "ImportCheck", "cannot be imported");
    if (ById(pasteWindow, "ConfirmImportButton").Current.IsEnabled)
        throw new Exception("Import is offered for text that is not an observation.");
    SetText(ById(pasteWindow, "ImportPasteBox"), "\uFEFF  " + File.ReadAllText(Path.Combine(root, "fixtures", "discovery", "server-readiness.synthetic.json")) + "\r\n");
    WaitForText(() => FindPreview(process.Id)!, "ImportCheck", "collected for Domain controller");
    if (!ById(pasteWindow, "ConfirmImportButton").Current.IsEnabled)
        throw new Exception("Import is not offered for pasted readiness JSON.");
    Snap(pasteWindow, "04b-import-paste");
    Click(ById(pasteWindow, "CancelImportButton"));
    if (!pasting.Wait(TimeSpan.FromSeconds(15)))
        throw new Exception("The import window did not close.");
    WaitFor(() => FindById(process.Id, "Findings-ReadinessFor-domain-controller"), "the domain controller's notes on its row");
    if (FindById(process.Id, "ObservationTable") is not null)
        throw new Exception("The lab readiness step should not show the imported-servers table.");
    Snap(RequireMain(process.Id), "04-readiness");
    Click(WaitFor(() => FindById(process.Id, "RecordContinueButton"), "record and continue after import"));
    WaitForText(() => RequireMain(process.Id), "JourneyStatus-lab-ad-ds-dns", "Active");
    // New forest opens with a guided popup card; the target paste, script tools and hashes fold into Manual steps.
    WaitFor(() => FindById(process.Id, "ForestGuide-lab-ad-ds-dns"), "the New forest guide button");
    Click(ById(RequireMain(process.Id), "ManualSteps"));
    WaitForText(() => RequireMain(process.Id), "TargetFile-lab-ad-ds-dns", "lab-directory.target.json");
    Click(ById(RequireMain(process.Id), "CopyScript-lab-ad-ds-dns"));
    WaitForText(() => RequireMain(process.Id), "StatusText", "did not run it");
    WaitForText(() => RequireMain(process.Id), "ScriptHashes-lab-ad-ds-dns", "New-LabDirectory.ps1");
    var adcs = ReadText(ById(RequireMain(process.Id), "StepStatus-lab-ad-cs"));
    if (!adcs.Contains("Locked", StringComparison.Ordinal))
        throw new Exception("AD CS became active before the directory lab was recorded. Status: " + adcs);

    // The forest, then its check, then Join: each member server joins the new domain, guided one at a time.
    Click(WaitFor(() => FindById(process.Id, "RecordContinueButton"), "record the forest"));
    WaitForText(() => RequireMain(process.Id), "JourneyStatus-lab-directory-check", "Active");
    Click(ById(RequireMain(process.Id), "RecordStepButton"));
    WaitForText(() => RequireMain(process.Id), "JourneyError", "Import the directory check");
    Toggle(ById(RequireMain(process.Id), "SkipDirectoryCheck"));
    WaitFor(() => FindById(process.Id, "RecordContinueButton") is { Current.IsOffscreen: false } ready ? ready : null, "record and continue after skipping the check");
    Toggle(ById(RequireMain(process.Id), "SkipDirectoryCheck"));
    WaitFor(() => FindById(process.Id, "RecordStepButton") is { Current.IsOffscreen: false } record ? record : null, "record step after turning the check skip off");
    var checkSample = Task.Run(() => Click(ById(RequireMain(process.Id), "ImportSample-lab-directory-check")));
    Click(ById(WaitFor(() => FindPreview(process.Id), "the directory check preview"), "ConfirmImportButton"));
    if (!checkSample.Wait(TimeSpan.FromSeconds(15)))
        throw new Exception("The directory check import did not finish.");
    Click(WaitFor(() => FindById(process.Id, "RecordContinueButton"), "record the check"));
    WaitForText(() => RequireMain(process.Id), "JoinProgress", "0 of 4 joined");
    if (ReadText(ById(RequireMain(process.Id), "StepStatus-lab-ad-cs")).Contains("Locked", StringComparison.Ordinal) is false)
        throw new Exception("AD CS should stay locked until the Join step is recorded.");
    var joining = Task.Run(() => Click(ById(RequireMain(process.Id), "JoinFor-root-ca")));
    var joinWindow = WaitFor(() => FindPreview(process.Id), "the join guide");
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-1-1", "vmconnect.exe localhost LAB-ROOTCA01");
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-1-2", "lines of Join-LabDomain.ps1");
    Click(ById(joinWindow, "GuideNext"));
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-2-1", @".\Join-LabDomain.ps1 -Lab -DomainName lab.example -ExpectedName LAB-ROOTCA01 -DnsServer 10.10.10.10 -JoinAccount LAB\Administrator");
    Snap(joinWindow, "06a-join-guide");
    Click(ById(joinWindow, "GuideNext"));
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-3-1", "Restart-Computer");
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-3-2", "PartOfDomain");
    Click(ById(joinWindow, "ConfirmImportButton"));
    if (!joining.Wait(TimeSpan.FromSeconds(15)))
        throw new Exception("The join guide did not close.");
    WaitForText(() => RequireMain(process.Id), "JoinState-root-ca", "Joined");
    WaitForText(() => RequireMain(process.Id), "Pipeline-LAB-ROOTCA01-3", "Check: done");
    WaitForText(() => RequireMain(process.Id), "JoinProgress", "1 of 4 joined");
    WaitForText(() => RequireMain(process.Id), "Inventory-LAB-ROOTCA01", "joined");
    Click(ById(RequireMain(process.Id), "RecordStepButton"));
    WaitForText(() => RequireMain(process.Id), "JourneyError", "Not marked yet: LAB-PKIWEB01");
    Snap(RequireMain(process.Id), "06-join");
    // Each server locks on its own: the built domain controller and the joined root keep their names, the rest stay open.
    WaitForText(() => RequireMain(process.Id), "InventoryNamesLocked", "LAB-PKIWEB01, LAB-OCSP01, LAB-CL01 are not built yet");
    Click(ById(RequireMain(process.Id), "InventoryRename"));
    var dcName = WaitFor(() => FindById(process.Id, "InventoryName-dc"), "the domain controller's name box");
    if (dcName.Current.IsEnabled || !dcName.Current.HelpText.Contains("so its name", StringComparison.Ordinal))
        throw new Exception("A built server's name should stay locked. Help: " + dcName.Current.HelpText);
    if (ById(RequireMain(process.Id), "InventoryName-root-ca").Current.IsEnabled)
        throw new Exception("A joined server's name should stay locked.");
    if (!ById(RequireMain(process.Id), "InventoryName-pki-web").Current.IsEnabled)
        throw new Exception("A server that is not built yet should stay renamable.");
    Snap(RequireMain(process.Id), "06b-rename-open-servers");
    Click(ById(RequireMain(process.Id), "InventoryCancelNames"));
    foreach (var member in new[] { "pki-web", "ocsp", "client" })
    {
        var marking = Task.Run(() => Click(ById(RequireMain(process.Id), "JoinFor-" + member)));
        var memberGuide = WaitFor(() => FindPreview(process.Id), "the join guide for " + member);
        Click(ById(memberGuide, "GuideNext"));
        Click(WaitFor(() => FindPreview(process.Id)?.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "GuideAlreadyDone")), "already joined"));
        if (!marking.Wait(TimeSpan.FromSeconds(15)))
            throw new Exception("The join guide for " + member + " did not close.");
        WaitForText(() => RequireMain(process.Id), "JoinState-" + member, "Joined");
    }

    // AD CS: one card for the enterprise root, with the design's key, and a guide that runs its line.
    // The PKI web server is shared, so it closes the foundation; the CA is the first step of the hierarchy's group.
    Click(WaitFor(() => FindById(process.Id, "RecordContinueButton"), "record the join"));
    WaitForText(() => RequireMain(process.Id), "StepStatus-lab-pki-web", "Current");
    WaitForText(() => RequireMain(process.Id), "StepBreadcrumb", "Foundation");
    Click(ById(RequireMain(process.Id), "Step-lab-ad-cs"));
    WaitForText(() => RequireMain(process.Id), "StepBreadcrumb", "RSA hierarchy");
    WaitForText(() => RequireMain(process.Id), "CaProgress", "RSA 3072-bit, signed with SHA-256");
    WaitForText(() => RequireMain(process.Id), "CaState-lab-ad-cs", "Not installed");
    Click(ById(RequireMain(process.Id), "RecordStepButton"));
    WaitForText(() => RequireMain(process.Id), "JourneyError", "Mark LAB-ROOTCA01 installed with RSA-3072");
    var installing = Task.Run(() => Click(ById(RequireMain(process.Id), "CaInstallFor-lab-ad-cs")));
    var caGuide = WaitFor(() => FindPreview(process.Id), "the CA guide");
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-1-2", "lines of New-LabEnterpriseRootCa.ps1");
    Click(ById(caGuide, "GuideNext"));
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-2-1", "-CACommonName \"Lab fixture Internal Root CA - RSA 3072\" -KeyAlgorithm RSA-3072");
    Snap(caGuide, "07a-ca-guide");
    Click(ById(caGuide, "GuideNext"));
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-3-1", "Get-Service CertSvc");
    Click(ById(caGuide, "ConfirmImportButton"));
    if (!installing.Wait(TimeSpan.FromSeconds(15)))
        throw new Exception("The CA guide did not close.");
    WaitForText(() => RequireMain(process.Id), "CaState-lab-ad-cs", "RSA-3072");
    WaitForText(() => RequireMain(process.Id), "Pipeline-LAB-ROOTCA01-3", "Check: done");
    Snap(RequireMain(process.Id), "07-ad-cs");


    // Home lists the lab to continue, and the ready-made labs explain themselves before anything is created.
    CloseLab(process.Id, () => WalkScenarios(process.Id, projects));
    // A second lab keeps the defaults: two tiers with an offline root, ML-DSA on Windows Server 2025, and the transfer disk.
    // The designer starts again from Standard 2-tier, folded, not from the last lab's choices.
    WaitForText(() => RequireMain(process.Id), "SummaryArchitecture", "Standard 2-tier");
    if (ById(RequireMain(process.Id), "SummaryMachines").Current.HelpText.Contains("LAB-OCSP01", StringComparison.Ordinal)
        || FindById(process.Id, "Tag-ocsp") is not null || FindById(process.Id, "Capability-ocsp") is not null)
        throw new Exception("The designer kept the last lab's Online Responder, or opened its capabilities.");
    Click(ById(RequireMain(process.Id), "DesignerContinue"));
    SetText(ById(RequireMain(process.Id), "ProjectNameBox"), "UI check transfer");
    Click(ById(RequireMain(process.Id), "CreateProjectButton"));
    WaitForText(() => RequireMain(process.Id), "TitleText", "UI check transfer");
    // The new project's design starts from its own defaults, never from the answers the last project left on screen.
    WaitForText(() => RequireMain(process.Id), "Inventory-LAB-ISSCA01", "LAB-ISSCA01");
    if (FindById(process.Id, "Inventory-LAB-OCSP01") is not null || FindById(process.Id, "Inventory-LAB-DC02") is not null)
        throw new Exception("The new project shows the last project's Online Responder or child domain.");
    SetText(ById(RequireMain(process.Id), "OrganizationBox"), "Transfer fixture");
    SetText(ById(RequireMain(process.Id), "ScopeBox"), "Isolated lab");
    Toggle(WaitFor(() => FindById(process.Id, "Question-lab-isolated"), "isolation confirmation"));
    // The tick re-renders the section, so Done is clicked until CA design opens. A new lab folds More options again.
    WaitFor(() =>
    {
        if (FindById(process.Id, "More-ca") is { } more)
            return more;
        if (FindById(process.Id, "SectionError-disclaimer") is { } disclaimerError && disclaimerError.Current.Name.Length > 0)
            throw new Exception("The acknowledgment did not finish: " + disclaimerError.Current.Name);
        if (FindById(process.Id, "SectionDone-disclaimer") is { } disclaimer)
            Click(disclaimer);
        return null;
    }, "More options in CA design");
    if (!ById(RequireMain(process.Id), "More-ca").Current.Name.EndsWith("collapsed", StringComparison.Ordinal))
        throw new Exception("A new lab should fold More options again.");
    Click(ById(RequireMain(process.Id), "More-ca"));
    _ = WaitFor(() => FindById(process.Id, "Question-ca-offline-transfer"), "the offline transfer question");
    Snap(RequireMain(process.Id), "08a-offline-transfer");

    // The design's idea sits at the top; question details stay behind the info button.
    WaitForText(() => RequireMain(process.Id), "Concept-design-choices", "expensive to change later");
    if (FindById(process.Id, "Question-hierarchy-intent") is not null)
        throw new Exception("Standard 2-tier sets the hierarchy; only a Custom lab asks for it.");

    // Standard is the lab defaults, so its folded checklist finds nothing to fix.
    WaitForText(() => RequireMain(process.Id), "LabDesignSummary", "Standard 2-tier · ML-DSA-65 · CRL distribution point");
    WaitForText(() => RequireMain(process.Id), "AssuranceSummary", "Checklist for Standard: 3 asked · 3 in the design · 0 observed");
    if (FindById(process.Id, "Assurance-offline-root") is not null)
        throw new Exception("The checklist starts folded to its summary.");

    // Single-tier is one server: a standalone ML-DSA-87 root with no AD, so the directory section is not needed.
    Click(ById(RequireMain(process.Id), "LabDesignToggle"));
    Click(WaitFor(() => FindById(process.Id, "Architecture-single-tier"), "the architectures"));
    WaitGone(process.Id, "Inventory-LAB-ISSCA01");
    WaitGone(process.Id, "Inventory-LAB-DC01");
    WaitForText(() => RequireMain(process.Id), "Inventory-LAB-ROOTCA01", "LAB-ROOTCA01");
    WaitForText(() => RequireMain(process.Id), "SectionSummary-directory", "Not needed");
    // The steps follow the answers on screen: one root, no web server, no domain.
    WaitGone(process.Id, "StepStatus-lab-pki-web");
    WaitGone(process.Id, "StepStatus-lab-ad-ds-dns");
    WaitFor(() => FindById(process.Id, "StepStatus-lab-root-ca"), "the root CA step");
    WaitForText(() => RequireMain(process.Id), "AssuranceSummary", "Checklist for Single-tier: 1 asked · 1 in the design");
    if (!Selected(ById(RequireMain(process.Id), "Question-ca-key-size-pqc")).Contains("ML-DSA-87", StringComparison.Ordinal))
        throw new Exception("Single-tier should stay post-quantum, with ML-DSA-87.");
    Snap(RequireMain(process.Id), "08g-preset-single-tier");

    // Hardened builds the enterprise lab back with the Online Responder and Tier 0, and meets its own checklist.
    Click(ById(RequireMain(process.Id), "Architecture-hardened"));
    WaitForText(() => RequireMain(process.Id), "Inventory-LAB-ISSCA01", "LAB-ISSCA01");
    WaitForText(() => RequireMain(process.Id), "Inventory-LAB-OCSP01", "LAB-OCSP01");
    WaitFor(() => FindById(process.Id, "StepStatus-lab-online-responder"), "the OCSP step");
    WaitFor(() => FindById(process.Id, "StepStatus-lab-ad-baseline"), "the Tier 0 step");
    WaitForText(() => RequireMain(process.Id), "AssuranceSummary", "Checklist for Hardened: 11 asked");
    if (ById(RequireMain(process.Id), "AssuranceSummary").Current.Name.Contains("gap", StringComparison.Ordinal))
        throw new Exception("Hardened should meet its own checklist.");
    Click(ById(RequireMain(process.Id), "AssuranceToggle"));
    WaitFor(() => FindById(process.Id, "Assurance-ca-audit"), "the open checklist");
    if (!ById(RequireMain(process.Id), "Assurance-tier0-admin").Current.HelpText.StartsWith("In the design", StringComparison.Ordinal))
        throw new Exception("Hardened should choose the Tier 0 baseline.");
    if (!ById(RequireMain(process.Id), "Assurance-ca-audit").Current.HelpText.StartsWith("In the design", StringComparison.Ordinal))
        throw new Exception("CA auditing is a capability Hardened turns on.");
    if (!ById(RequireMain(process.Id), "Assurance-hardware-keys").Current.HelpText.StartsWith("Not in this lab", StringComparison.Ordinal))
        throw new Exception("The lab should say plainly that it has no HSM.");

    // Turning a recommendation off is the person's choice: the designer says so, and the checklist offers it back.
    Toggle(ById(RequireMain(process.Id), "Capability-ca-audit"));
    WaitForText(() => RequireMain(process.Id), "CapabilityState-ca-audit", "Turned off by you");
    WaitFor(() => ById(RequireMain(process.Id), "Assurance-ca-audit").Current.HelpText.StartsWith("Gap", StringComparison.Ordinal) ? RequireMain(process.Id) : null, "the auditing gap");
    Click(WaitFor(() => FindById(process.Id, "AssuranceFix-ca-audit"), "the auditing fix"));
    WaitForText(() => RequireMain(process.Id), "CapabilityState-ca-audit", "Recommended by Hardened 2-tier");

    // A key changed by hand shows against the architecture and in the checklist, and its button puts it back.
    ChooseOn(process.Id, "Question-ca-key-size-pqc", "ML-DSA-65");
    WaitForText(() => RequireMain(process.Id), "PresetChanged", "ML-DSA-65");
    Click(WaitFor(() => FindById(process.Id, "AssuranceFix-key-strength"), "the key strength fix"));
    WaitFor(() => Selected(ById(RequireMain(process.Id), "Question-ca-key-size-pqc")).Contains("ML-DSA-87", StringComparison.Ordinal) ? RequireMain(process.Id) : null, "ML-DSA-87 on screen");
    WaitGone(process.Id, "PresetChanged");
    Snap(RequireMain(process.Id), "08h-preset-hardened");

    // A classical Hardened lab can add an ML-DSA hierarchy: its steps are their own group in the step rail, closed
    // until it is opened, with what it waits on under its name.
    Click(ById(RequireMain(process.Id), "Crypto-rsa"));
    Click(WaitFor(() => FindById(process.Id, "Parallel-hierarchies"), "parallel hierarchies"));
    Click(ById(RequireMain(process.Id), "Crypto-pqc"));
    WaitForName(process.Id, "Group-hierarchy-2", "ML-DSA hierarchy, 0 of 4 done, collapsed");
    // The extra root waits on what the first root waits on, not on the first hierarchy: it is locked exactly when that one is.
    var firstRootLocked = ReadText(ById(RequireMain(process.Id), "StepStatus-lab-root-ca")).Contains("Locked", StringComparison.Ordinal);
    WaitForText(() => RequireMain(process.Id), "GroupNote-hierarchy-2", firstRootLocked ? "Waits on" : "LAB-ROOTCA02 \u00B7 LAB-ISSCA02 \u00B7 ML-DSA-87");
    if (FindById(process.Id, "StepScroller") is not null || FindById(process.Id, "LaneLabel") is not null || FindById(process.Id, "Phase-build") is not null)
        throw new Exception("The old step bar, its lanes and its phase band should be gone.");
    WaitForText(() => RequireMain(process.Id), "StepBreadcrumb", "Foundation");
    WaitForText(() => RequireMain(process.Id), "StepBreadcrumb", "Configure the lab");
    Click(ById(RequireMain(process.Id), "Group-hierarchy-2"));
    WaitForName(process.Id, "Group-hierarchy-2", "expanded");
    WaitForText(() => RequireMain(process.Id), "StepStatus-lab-root-ca-2", firstRootLocked ? "Locked" : "Pending");
    WaitFor(() => FindById(process.Id, "Step-lab-enterprise-ca-2"), "the extra issuing CA's step");
    WaitFor(() => FindById(process.Id, "Step-lab-pqc-test"), "the ML-DSA chain test");
    WaitForText(() => RequireMain(process.Id), "InventoryHierarchy2", "ML-DSA-87");
    WaitForText(() => RequireMain(process.Id), "Inventory-LAB-ISSCA02", "LAB-ISSCA02");
    {
        var rail = ById(RequireMain(process.Id), "StepRail").Current.BoundingRectangle;
        var root2 = ById(RequireMain(process.Id), "Step-lab-root-ca-2").Current.BoundingRectangle;
        var root1 = ById(RequireMain(process.Id), "Step-lab-root-ca").Current.BoundingRectangle;
        if (!(root2.Top > root1.Bottom - 2) || root2.Left < rail.Left - 1 || root2.Right > rail.Right + 1)
            throw new Exception("The second root should be in the rail, under the first hierarchy's steps.");
    }
    Snap(RequireMain(process.Id), "08i-second-hierarchy");

    // A third family is a third group. On a laptop the rail keeps every group, the inventory starts hidden, and the
    // page keeps most of the width.
    Click(ById(RequireMain(process.Id), "Crypto-ecc"));
    WaitForName(process.Id, "Group-hierarchy-3", "ECDSA hierarchy, 0 of 4 done");
    {
        // On a laptop, or on this screen when 1366x768 does not fit its scale. The inventory was opened by choice
        // above, so it stays open until it is hidden the same way.
        var sized = CanSize(process.Id, 1366, 768);
        if (sized)
            SizeWindow(process.Id, 1366, 768);
        Click(ById(RequireMain(process.Id), "SidePaneToggle"));
        WaitGone(process.Id, "InventoryScroller");
        var scale = WindowScale(RequireMain(process.Id));
        var rail = ById(RequireMain(process.Id), "StepRail").Current.BoundingRectangle;
        var side = ById(RequireMain(process.Id), "SidePaneToggle").Current.BoundingRectangle;
        var page = (side.Left - rail.Right) / scale;
        if (page < 700)
            throw new Exception("On a laptop the page should keep at least 700 units beside the rail and the inventory; it has " + page.ToString("0") + ".");
        Snap(RequireMain(process.Id), "08j-three-hierarchies-laptop");
        if (sized)
            Maximize(process.Id);
        Click(ById(RequireMain(process.Id), "SidePaneToggle"));
        WaitFor(() => FindById(process.Id, "InventoryScroller"), "the inventory, open again");
    }
    Snap(RequireMain(process.Id), "08k-three-hierarchies");
    Click(ById(RequireMain(process.Id), "Crypto-ecc"));
    WaitGone(process.Id, "Group-hierarchy-3");
    Click(ById(RequireMain(process.Id), "Parallel-hierarchies"));
    WaitGone(process.Id, "Group-hierarchy-2");
    WaitGone(process.Id, "Step-lab-root-ca-2");
    Click(ById(RequireMain(process.Id), "Crypto-pqc"));
    WaitFor(() => Selected(ById(RequireMain(process.Id), "Question-ca-key-size-pqc")).Contains("ML-DSA-87", StringComparison.Ordinal) ? RequireMain(process.Id) : null, "ML-DSA-87 again");
    Click(ById(RequireMain(process.Id), "LabDesignToggle"));

    // This lab stays Hardened: the root CA guide below adds the audit lines.
    Click(ById(RequireMain(process.Id), "SectionDone-ca"));
    Click(WaitFor(() => FindById(process.Id, "SectionDone-os"), "the operating system section"));
    Click(WaitFor(() => FindById(process.Id, "SectionDone-directory"), "the directory section"));
    Click(WaitFor(() => FindById(process.Id, "SectionDone-machines"), "the machines section"));
    Click(WaitFor(() => FindById(process.Id, "SectionDone-network"), "the network section"));
    Click(WaitFor(() => FindById(process.Id, "RecordContinueButton"), "record the design"));
    WaitForText(() => RequireMain(process.Id), "JourneyStatus-lab-vms", "Active");
    WaitForText(() => RequireMain(process.Id), "Concept-lab-vms", "no network adapter");
    WaitForText(() => RequireMain(process.Id), "AssuranceSide", "Checklist: Hardened");
    SetText(ById(RequireMain(process.Id), "HostServerTemplate"), @"D:\Hyper-V\Templates\WS2025-Desktop.vhdx");
    Click(ById(RequireMain(process.Id), "HostSave"));
    WaitForText(() => RequireMain(process.Id), "HostSwitch", "Internal switch P0-LabNet");
    Click(ById(RequireMain(process.Id), "ConfirmInventory"));
    WaitForText(() => RequireMain(process.Id), "ConfirmState", "Confirmed");

    // Before the first VM, the host gets the ML-DSA update into the template, and each server checks it.
    var rootBuild = Task.Run(() => Click(ById(RequireMain(process.Id), "BuildFor-root-ca")));
    var rootBuildWindow = WaitFor(() => FindPreview(process.Id), "the offline root's build guide");
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-1-3", "KB5087539");
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-1-5", @".\Update-LabTemplate.ps1 -Lab -TemplateVhdx 'D:\Hyper-V\Templates\WS2025-Desktop.vhdx'");
    Snap(rootBuildWindow, "08b-mldsa-template");
    Click(ById(rootBuildWindow, "GuideNext"));
    Click(ById(rootBuildWindow, "GuideNext"));
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-3-2", "certutil -csptest");
    Click(ById(rootBuildWindow, "CancelImportButton"));
    if (!rootBuild.Wait(TimeSpan.FromSeconds(15)))
        throw new Exception("The offline root's build guide did not close.");

    // The offline root's readiness travels on the transfer disk: in from the host, out to the host's clipboard.
    Click(ById(RequireMain(process.Id), "RecordContinueButton"));
    WaitForText(() => RequireMain(process.Id), "JourneyStatus-lab-server-readiness", "Active");
    var rootCollect = Task.Run(() => Click(ById(RequireMain(process.Id), "ImportFor-root-ca")));
    var rootCollectWindow = WaitFor(() => FindPreview(process.Id), "the offline root's collect guide");
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-1-1", "-NewFileSystemLabel P0TRANSFER");
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-1-2", @"C:\Temp\P0.PKI\for-LAB-ROOTCA01");
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-1-3", "Add-VMHardDiskDrive -VMName LAB-ROOTCA01 -ControllerType SCSI");
    Snap(rootCollectWindow, "08c-readiness-disk-in");
    Click(ById(rootCollectWindow, "GuideNext"));
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-2-2", "Get-Volume -FileSystemLabel P0TRANSFER");
    Click(ById(rootCollectWindow, "GuideNext"));
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-3-2", "Set-Disk -IsOffline $true");
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-3-3", "Remove-VMHardDiskDrive");
    Snap(rootCollectWindow, "08d-readiness-disk-out");
    Click(ById(rootCollectWindow, "CancelImportButton"));
    if (!rootCollect.Wait(TimeSpan.FromSeconds(15)))
        throw new Exception("The offline root's collect guide did not close.");

    // The root CA guide: the scripts go on the disk, the root opens it, checks ML-DSA, installs, and gives it back.
    var transferSample = Task.Run(() => Click(ById(RequireMain(process.Id), "ImportSample-lab-server-readiness")));
    Click(ById(WaitFor(() => FindPreview(process.Id), "the readiness sample"), "ConfirmImportButton"));
    if (!transferSample.Wait(TimeSpan.FromSeconds(15)))
        throw new Exception("The readiness sample import did not finish.");
    // The sample is the domain controller's, so nothing has verified the offline root yet, and the side pane says so.
    WaitForText(() => RequireMain(process.Id), "AssuranceSide-offline-root", "Offline root CA · not yet");
    // The forest steps come next in the foundation; the offline root opens its hierarchy's group and does not wait on them.
    Click(WaitFor(() => FindById(process.Id, "RecordContinueButton"), "record readiness"));
    WaitForText(() => RequireMain(process.Id), "StepBreadcrumb", "Foundation");
    Click(ById(RequireMain(process.Id), "Step-lab-root-ca"));
    WaitForText(() => RequireMain(process.Id), "JourneyStatus-lab-root-ca", "Active");
    // Hardened shows the sheet. A lab without the capability shows the button that opens it.
    if (FindById(process.Id, "CeremonySheet") is null)
        Click(WaitFor(() => FindById(process.Id, "CeremonyAdd"), "the button that adds a ceremony record"));
    _ = WaitFor(() => FindById(process.Id, "CeremonySheet"), "the ceremony record on the root step");
    var rootInstall = Task.Run(() => Click(WaitFor(() => FindById(process.Id, "CaInstallFor-lab-root-ca"), "the root CA's Install")));
    var rootCaWindow = WaitFor(() => FindPreview(process.Id), "the root CA guide");
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-1-2", "lines of New-LabRootCa.ps1");
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-1-5", "Add-VMHardDiskDrive -VMName LAB-ROOTCA01");
    Snap(rootCaWindow, "08e-root-ca-disk");
    Click(ById(rootCaWindow, "GuideNext"));
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-2-2", "Get-Volume -FileSystemLabel P0TRANSFER");
    Click(ById(rootCaWindow, "GuideNext"));
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-3-2", @"Add-WindowsPackage -Online -PackagePath 'C:\Temp\P0.PKI\Updates' -NoRestart");
    Click(ById(rootCaWindow, "GuideNext"));
    // The witnessed ceremony opens a transcript before the install, and closes it with its hash after the check.
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-4-1", "Start-Transcript");
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-4-2", "-KeyAlgorithm ML-DSA-87");
    Click(ById(rootCaWindow, "GuideNext"));
    // CA auditing goes on before the check.
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-5-1", @"certutil -setreg CA\AuditFilter 127");
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-5-2", @"certutil -getreg CA\AuditFilter");
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-5-4", "Stop-Transcript");
    WaitForText(() => FindPreview(process.Id)!, "GuideCommand-5-6", "Remove-VMHardDiskDrive");
    Snap(rootCaWindow, "08f-root-ca-disk-back");
    Click(ById(rootCaWindow, "CancelImportButton"));
    if (!rootInstall.Wait(TimeSpan.FromSeconds(15)))
        throw new Exception("The root CA guide did not close.");

    // Open a lab lists both labs this check made, newest first, with an overview of the selected one.
    CloseLab(process.Id);
    WaitForText(() => RequireMain(process.Id), "OpenLabsButton", "Open a saved lab (2)");
    Click(ById(RequireMain(process.Id), "OpenLabsButton"));
    _ = WaitFor(() => FindMain(process.Id) is { } main && main.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "ProjectList")) is not null ? main : null, "the open-project page");
    WaitForText(() => RequireMain(process.Id), "OverviewName", "UI check");
    WaitForText(() => RequireMain(process.Id), "OverviewFact-Savedwith", "PKI Foundry for AD CS 0.");
    SetText(ById(RequireMain(process.Id), "ProjectFilter"), "check lab");
    WaitForText(() => RequireMain(process.Id), "OverviewName", "UI check lab");
    WaitForText(() => RequireMain(process.Id), "OverviewProgress", "steps recorded");
    WaitForText(() => RequireMain(process.Id), "OverviewFact-Servers", "LAB-DC01");
    SetText(ById(RequireMain(process.Id), "ProjectFilter"), "");
    WaitForText(() => RequireMain(process.Id), "OverviewName", "UI check lab");
    Snap(RequireMain(process.Id), "05-open-project");

    // Ctrl or Shift chooses several labs. Remove then names them all and deletes them together.
    var rows = ById(RequireMain(process.Id), "ProjectList").FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem));
    if (rows.Count != 2)
        throw new Exception("Expected the two labs this check made, found " + rows.Count + ".");
    foreach (AutomationElement row in rows)
        ((SelectionItemPattern)row.GetCurrentPattern(SelectionItemPattern.Pattern)).AddToSelection();
    WaitForText(() => RequireMain(process.Id), "OverviewName", "2 labs selected");
    WaitForText(() => RequireMain(process.Id), "RemoveProjectButton", "Remove 2 labs");
    if (ById(RequireMain(process.Id), "LoadProjectButton").Current.IsEnabled)
        throw new Exception("Open should wait for a single lab.");
    Snap(RequireMain(process.Id), "05a-several-selected");
    var removing = Task.Run(() => Click(ById(RequireMain(process.Id), "RemoveProjectButton")));
    var removeQuestion = WaitFor(() => FindOwned(process.Id, "ChoiceDialog"), "the remove question");
    WaitForText(() => removeQuestion, "ChoiceMessage", "UI check transfer");
    Click(ById(removeQuestion, "ChoicePrimary"));
    if (!removing.Wait(TimeSpan.FromSeconds(15)))
        throw new Exception("Remove did not finish.");
    WaitForText(() => RequireMain(process.Id), "StatusText", "Removed 2 labs.");
    if (Directory.EnumerateFiles(projects, "*.json", SearchOption.AllDirectories).Any())
        throw new Exception("Both lab folders should be gone.");
    process.CloseMainWindow();
    if (!process.WaitForExit(8000))
        process.Kill(entireProcessTree: true);
    Console.WriteLine("UI check passed.");
    return 0;
}
catch (Exception ex)
{
    Console.WriteLine("UI check failed: " + ex.Message);
    try
    {
        if (FindMain(process.Id) is { } failedWindow)
            Snap(failedWindow, "zz-failure");
    }
    catch (Exception snapEx)
    {
        Console.WriteLine("Snap failed: " + snapEx.Message);
    }

    try
    {
        Dump(process.Id);
    }
    catch (Exception dumpEx)
    {
        Console.WriteLine("Dump failed: " + dumpEx.Message);
    }

    if (!process.HasExited)
        process.Kill(entireProcessTree: true);
    return 1;
}
finally
{
    try
    {
        if (Directory.Exists(projects))
            Directory.Delete(projects, recursive: true);
    }
    catch (IOException)
    {
        // The app may still hold a file for a moment. The folder is in temp.
    }
}

/// <summary>
/// Saves a PNG of the window when FOUNDRY_UICHECK_SHOTS names a folder. For looking at layout changes; the check passes either way.
/// </summary>
static void Snap(AutomationElement window, string name)
{
    var folder = Environment.GetEnvironmentVariable("FOUNDRY_UICHECK_SHOTS");
    if (string.IsNullOrWhiteSpace(folder))
        return;
    Thread.Sleep(400);
    Shots.SetProcessDPIAware();
    var bounds = window.Current.BoundingRectangle;
    var width = (int)bounds.Width;
    var height = (int)bounds.Height;
    var screen = Shots.GetDC(IntPtr.Zero);
    var memory = Shots.CreateCompatibleDC(screen);
    var bitmap = Shots.CreateCompatibleBitmap(screen, width, height);
    var old = Shots.SelectObject(memory, bitmap);
    Shots.BitBlt(memory, 0, 0, width, height, screen, (int)bounds.X, (int)bounds.Y, 0x00CC0020);
    Shots.SelectObject(memory, old);
    var source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(
        bitmap, IntPtr.Zero, System.Windows.Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
    Shots.DeleteObject(bitmap);
    Shots.DeleteDC(memory);
    Shots.ReleaseDC(IntPtr.Zero, screen);
    Directory.CreateDirectory(folder);
    var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
    encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(source));
    using var file = File.Create(Path.Combine(folder, name + ".png"));
    encoder.Save(file);
}

static void Toggle(AutomationElement element)
{
    if (!element.TryGetCurrentPattern(TogglePattern.Pattern, out var pattern) || pattern is not TogglePattern toggle)
        throw new Exception("The element does not toggle.");
    toggle.Toggle();
}

static void ChooseOn(int processId, string automationId, string label) =>
    ChooseOption(WaitFor(() => FindById(processId, automationId), automationId), label);

/// <summary>Waits until an element's text is exactly this, such as a domain name that another name contains.</summary>
static void WaitForExact(int processId, string automationId, string text)
{
    _ = WaitFor(() => FindById(processId, automationId) is { } element && ReadText(element) == text ? element : null, automationId + " reading " + text);
}

/// <summary>Waits until an element's help text, such as a summary's machine names, contains the text.</summary>
static void WaitForHelp(int processId, string automationId, string part)
{
    _ = WaitFor(() => FindById(processId, automationId) is { } element && element.Current.HelpText.Contains(part, StringComparison.Ordinal) ? element : null,
        automationId + " help text with " + part);
}

/// <summary>
/// Sizes the window to this many WPF units. On a scaled display a unit is more than one pixel, so the resize uses the
/// window's own DPI. Checks that the lab designer is whole on screen there: its page does not scroll, and Continue is
/// inside the window. Saves a screenshot at each size.
/// </summary>
static void SizeWindow(int processId, int width, int height)
{
    var until = DateTime.UtcNow.AddSeconds(15);
    var scale = 1.0;
    var targetWidth = (double)width;
    var targetHeight = (double)height;
    while (DateTime.UtcNow < until)
    {
        var window = RequireMain(processId);
        scale = WindowScale(window);
        targetWidth = width * scale;
        targetHeight = height * scale;
        var pattern = (WindowPattern)window.GetCurrentPattern(WindowPattern.Pattern);
        if (pattern.Current.WindowVisualState != WindowVisualState.Normal)
            pattern.SetWindowVisualState(WindowVisualState.Normal);
        var transform = (TransformPattern)window.GetCurrentPattern(TransformPattern.Pattern);
        transform.Move(0, 0);
        transform.Resize(targetWidth, targetHeight);
        var bounds = window.Current.BoundingRectangle;
        if (Math.Abs(bounds.Width - targetWidth) < 2 && Math.Abs(bounds.Height - targetHeight) < 2)
            return;
        Thread.Sleep(200);
    }

    var last = RequireMain(processId).Current.BoundingRectangle;
    throw new Exception("Timed out waiting for the window at " + width + "x" + height
        + " (" + targetWidth + "x" + targetHeight + " px at " + scale + "x). It is " + last.Width + "x" + last.Height + ".");
}

/// <summary>How many screen pixels one WPF unit is on this window. 1 at 100%, 1.5 at 150%.</summary>
static double WindowScale(AutomationElement window)
{
    var dpi = Shots.GetDpiForWindow(new IntPtr(window.Current.NativeWindowHandle));
    return dpi >= 96 ? dpi / 96.0 : 1;
}

/// <summary>A size in WPF units fits when the scaled window is no larger than this monitor.</summary>
static bool CanSize(int processId, int width, int height)
{
    var scale = WindowScale(RequireMain(processId));
    return width * scale <= Shots.GetSystemMetrics(0) + 2 && height * scale <= Shots.GetSystemMetrics(1) + 2;
}

static void CheckDesignerFits(int processId, int width, int height)
{
    SizeWindow(processId, width, height);
    var go = WaitFor(() => FindById(processId, "DesignerContinue"), "Continue at " + width + "x" + height);
    Thread.Sleep(400);
    Snap(RequireMain(processId), "01a-designer-" + width + "x" + height);
    var walker = TreeWalker.ControlViewWalker;
    var node = walker.GetParent(go);
    while (node is not null && !node.TryGetCurrentPattern(ScrollPattern.Pattern, out _))
        node = walker.GetParent(node);
    if (node is null)
        throw new Exception("The lab designer is not in a scrolling page.");
    var scroll = (ScrollPattern)node.GetCurrentPattern(ScrollPattern.Pattern);
    var page = node.Current.BoundingRectangle;
    var button = go.Current.BoundingRectangle;
    if (scroll.Current.VerticallyScrollable || button.Bottom > page.Bottom)
        throw new Exception("At " + width + "x" + height + " the lab designer needs scrolling: Continue ends at " + button.Bottom + ", the page at " + page.Bottom + ".");
}

static void Maximize(int processId)
{
    ((WindowPattern)RequireMain(processId).GetCurrentPattern(WindowPattern.Pattern)).SetWindowVisualState(WindowVisualState.Maximized);
    Thread.Sleep(400);
}

/// <summary>Close lab goes home; Go straight to the designer opens the lab designer from the lab defaults.</summary>
static void CloseLab(int processId, Action? atHome = null)
{
    Click(ById(RequireMain(processId), "CloseProjectButton"));
    _ = WaitFor(() => FindById(processId, "Recent-0"), "the home screen after close, with a lab to continue");
    atHome?.Invoke();
    Click(WaitFor(() => FindById(processId, "HomeDesigner"), "Go straight to the designer"));
    _ = WaitFor(() => FindById(processId, "Architecture-standard"), "the lab designer after close");
}

/// <summary>
/// Home after the first lab: it is the lab to continue. Each ready-made lab says what it teaches and builds, and what
/// to read first. Start this lab names it, and Back returns to it. Customize first opens the designer with it.
/// </summary>
static void WalkScenarios(int processId, string projects)
{
    WaitForText(() => RequireMain(processId), "Recent-0", "UI check lab");
    WaitForHelp(processId, "Recent-0", "steps");
    _ = ById(RequireMain(processId), "RecentOpen-0");
    WaitForText(() => RequireMain(processId), "HomeAllLabs", "All labs (1)");
    Snap(RequireMain(processId), "00d-home-recent");

    Click(ById(RequireMain(processId), "Scenario-first-ca"));
    WaitForText(() => RequireMain(processId), "ScenarioTitle", "My first certificate authority");
    WaitForText(() => RequireMain(processId), "ScenarioArchitecture", "Single-tier");
    WaitForText(() => RequireMain(processId), "ScenarioBuilds", "1 machine · no Active Directory");
    WaitForHelp(processId, "ScenarioBuilds", "LAB-ROOTCA01");
    WaitForText(() => RequireMain(processId), "ScenarioLearn-0", "root CA");
    WaitForText(() => RequireMain(processId), "ScenarioBoundary", "apart from production");
    _ = ById(RequireMain(processId), "ScenarioNoWarnings");
    Snap(RequireMain(processId), "00e-scenario-first-ca");
    Click(ById(RequireMain(processId), "ScenarioStart"));
    WaitForText(() => RequireMain(processId), "ChosenPresetTitle", "My first certificate authority");
    WaitForText(() => RequireMain(processId), "ProjectNameBox", "First CA lab - ");
    Click(ById(RequireMain(processId), "NameBackButton"));
    WaitForText(() => RequireMain(processId), "ScenarioTitle", "My first certificate authority");

    Click(ById(RequireMain(processId), "HomeButton"));
    Click(WaitFor(() => FindById(processId, "Scenario-post-quantum"), "the home screen"));
    WaitForText(() => RequireMain(processId), "ScenarioTitle", "Explore post-quantum PKI");
    WaitForText(() => RequireMain(processId), "ScenarioHierarchies", "2 PKI hierarchies");
    WaitForText(() => RequireMain(processId), "ScenarioHierarchiesCas", "ECDSA primary");
    _ = WaitFor(() => FindById(processId, "AdviceGroup-Experimental"), "the experimental notes");
    WaitForText(() => RequireMain(processId), "ScenarioArchitecture", "Windows Server 2025");
    Snap(RequireMain(processId), "00f-scenario-post-quantum");
    Click(ById(RequireMain(processId), "ScenarioCustomize"));
    WaitForText(() => RequireMain(processId), "DesignerIntro", "Started from Explore post-quantum PKI");
    WaitForText(() => RequireMain(processId), "SummaryKey", "ECDSA-");
    WaitForText(() => RequireMain(processId), "SummaryHierarchies", "2 PKI hierarchies");
    Click(ById(RequireMain(processId), "Crypto-rsa"));
    WaitForText(() => RequireMain(processId), "DesignerDeviations", "Changed from the ready-made lab");
    Snap(RequireMain(processId), "00g-designer-from-scenario");
    Click(ById(RequireMain(processId), "HomeButton"));
    _ = WaitFor(() => FindById(processId, "Recent-0"), "the home screen");

    // A lab started from a ready-made lab lists its lessons on the report page, none learned yet.
    Click(ById(RequireMain(processId), "Scenario-harden-a-ca"));
    WaitForText(() => RequireMain(processId), "ScenarioTitle", "Hardened Enterprise PKI");
    WaitForText(() => RequireMain(processId), "ScenarioArchitecture", "Hardened 2-tier");
    _ = WaitFor(() => FindById(processId, "AdviceGroup-Not-built"), "the note that a lab key is not in an HSM");
    WaitForText(() => RequireMain(processId), "ScenarioLearn-1", "role separation");
    Snap(RequireMain(processId), "00h-scenario-harden");
    Click(ById(RequireMain(processId), "ScenarioStart"));
    SetText(WaitFor(() => FindById(processId, "ProjectNameBox"), "the name page"), "UI check hardened");
    Click(ById(RequireMain(processId), "CreateProjectButton"));
    WaitForText(() => RequireMain(processId), "TitleText", "UI check hardened");
    // Leaving Configure saves it, which needs an organization and a lab description.
    SetText(ById(RequireMain(processId), "OrganizationBox"), "Hardened fixture");
    SetText(ById(RequireMain(processId), "ScopeBox"), "Lessons on the report page.");
    Click(WaitFor(() => FindById(processId, "NavReport"), "the report row"));
    WaitForText(() => RequireMain(processId), "LessonsHeading", "0 OF 4 LEARNED");
    WaitForText(() => RequireMain(processId), "Lesson-1", "role separation");
    WaitForHelp(processId, "Lesson-1", "Open");
    Click(ById(RequireMain(processId), "RawMarkdownExpander"));
    WaitForText(() => RequireMain(processId), "ReportBox", "## What this lab teaches");
    WaitForText(() => RequireMain(processId), "ReportBox", "- Started from: Hardened Enterprise PKI");
    Click(ById(RequireMain(processId), "SaveHtmlButton"));
    WaitForText(() => RequireMain(processId), "StatusText", "record.html");
    Snap(RequireMain(processId), "00i-hardened-report");
    Click(ById(RequireMain(processId), "CloseProjectButton"));
    WaitForText(() => RequireMain(processId), "Recent-0", "UI check hardened");
    // The rest of this check counts the two labs it makes, so this one goes.
    foreach (var file in Directory.EnumerateFiles(projects, "*.json", SearchOption.AllDirectories)
        .Where(file => File.ReadAllText(file).Contains("UI check hardened", StringComparison.Ordinal)).ToList())
    {
        // Each lab has a folder of its own under the check's lab folder; never remove that folder itself.
        var folder = Path.GetDirectoryName(file)!;
        if (!string.Equals(Path.GetFullPath(folder).TrimEnd('\\'), Path.GetFullPath(projects).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            Directory.Delete(folder, recursive: true);
    }
}

/// <summary>
/// Sizes the window and checks a start page there: its last button is on screen at every size, and from 1366x768 up
/// the page does not scroll. Saves a screenshot at each size.
/// </summary>
static void CheckPageFits(int processId, int width, int height, string buttonId, string what, string shot)
{
    SizeWindow(processId, width, height);
    var go = WaitFor(() => FindById(processId, buttonId), buttonId + " at " + width + "x" + height);
    Thread.Sleep(400);
    Snap(RequireMain(processId), shot + "-" + width + "x" + height);
    var walker = TreeWalker.ControlViewWalker;
    var node = walker.GetParent(go);
    while (node is not null && !node.TryGetCurrentPattern(ScrollPattern.Pattern, out _))
        node = walker.GetParent(node);
    if (node is null)
        throw new Exception("The " + what + " is not in a scrolling page.");
    var scroll = (ScrollPattern)node.GetCurrentPattern(ScrollPattern.Pattern);
    var page = node.Current.BoundingRectangle;
    var button = go.Current.BoundingRectangle;
    if (button.Bottom > page.Bottom)
        throw new Exception("At " + width + "x" + height + " " + buttonId + " is below the page: it ends at " + button.Bottom + ", the page at " + page.Bottom + ".");
    if (!scroll.Current.VerticallyScrollable)
        return;
    // From 1366x768 up the page does not scroll. Below that, scrolling is fine when a taller window will be checked.
    if (height >= 768)
        throw new Exception("At " + width + "x" + height + " the " + what + " needs scrolling.");
    if (CanSize(processId, 1366, 768))
        return;
    // This display cannot open a 768-tall window. The part still hidden has to fit in the height that window would add.
    var view = scroll.Current.VerticalViewSize;
    var hidden = view > 0 && view < 100 ? page.Height * (100.0 / view - 1) : page.Height;
    var hiddenUnits = hidden / WindowScale(RequireMain(processId));
    if (hiddenUnits > 768 - height + 1)
        throw new Exception("At " + width + "x" + height + " the " + what + " needs scrolling: " + hiddenUnits.ToString("0") + " units are hidden, and a 768-tall window only adds " + (768 - height) + ".");
}

/// <summary>A fresh UI-check folder has not recorded the first-launch acknowledgment. Accept it when it is showing.</summary>
static void AcceptFirstLaunchIfShown(int processId)
{
    var until = DateTime.UtcNow.AddSeconds(8);
    while (DateTime.UtcNow < until)
    {
        if (FindById(processId, "WelcomeDesignBuild") is not null)
            return;
        if (FindOwned(processId, "FirstLaunchAccept") is { } accept)
        {
            CheckWelcome(processId);
            Click(accept);
            return;
        }

        Thread.Sleep(200);
    }
}

/// <summary>The first-start welcome: its title, five points, and the full license one click away.</summary>
static void CheckWelcome(int processId)
{
    var dialog = WaitFor(() => FindOwned(processId, "FirstLaunchDialog"), "the welcome dialog");
    WaitForText(() => dialog, "FirstLaunchTitle", "Welcome to PKI Foundry for AD CS");
    foreach (var (index, part) in new[] { (0, "test labs"), (1, "control"), (2, "as-is"), (3, "Community"), (4, "Independent") })
        WaitForText(() => dialog, "FirstLaunchPoint-" + index, part);
    if (FindOwned(processId, "FirstLaunchPoint-5") is not null)
        throw new Exception("The welcome should have five points.");
    Snap(dialog, "00-welcome");

    var opening = Task.Run(() => Click(ById(dialog, "FirstLaunchLicense")));
    var license = WaitFor(() => FindOwned(processId, "LicenseWindow"), "the license window");
    var text = ReadText(ById(license, "LicenseText"));
    if (!text.StartsWith("Microsoft Public License (Ms-PL)", StringComparison.Ordinal) || !text.Contains("licensed \"as-is.\"", StringComparison.Ordinal))
        throw new Exception("The license window should show the full Ms-PL, not: " + text[..Math.Min(120, text.Length)]);
    ((WindowPattern)license.GetCurrentPattern(WindowPattern.Pattern)).Close();
    if (!opening.Wait(TimeSpan.FromSeconds(10)))
        throw new Exception("The license window did not close.");
}

static AutomationElement? FindMain(int processId)
{
    var condition = new AndCondition(
        new PropertyCondition(AutomationElement.ProcessIdProperty, processId),
        new PropertyCondition(AutomationElement.AutomationIdProperty, "MainWindow"));
    return AutomationElement.RootElement.FindFirst(TreeScope.Children, condition);
}

static AutomationElement? FindPreview(int processId)
{
    var byId = new PropertyCondition(AutomationElement.AutomationIdProperty, "ImportPreviewWindow");
    if (TryFind(FindMain(processId), TreeScope.Descendants, byId) is { } owned)
        return owned;

    return TryFind(
        AutomationElement.RootElement,
        TreeScope.Descendants,
        new AndCondition(new PropertyCondition(AutomationElement.ProcessIdProperty, processId), byId));
}

static AutomationElement WaitFor(Func<AutomationElement?> find, string description)
{
    var until = DateTime.UtcNow.AddSeconds(20);
    while (DateTime.UtcNow < until)
    {
        var found = find();
        if (found is not null)
            return found;
        Thread.Sleep(200);
    }

    throw new Exception("Timed out waiting for " + description + ".");
}

/// <summary>A window the app owns, such as a question dialog, by its automation id.</summary>
static AutomationElement? FindOwned(int processId, string automationId)
{
    var byId = new PropertyCondition(AutomationElement.AutomationIdProperty, automationId);
    // The question is owned by the main window. While it is opening, a deep search can fail; try again on the next poll.
    if (TryFind(FindMain(processId), TreeScope.Descendants, byId) is { } inside)
        return inside;

    var top = new AndCondition(new PropertyCondition(AutomationElement.ProcessIdProperty, processId), byId);
    return TryFind(AutomationElement.RootElement, TreeScope.Children, top)
        ?? TryFind(AutomationElement.RootElement, TreeScope.Descendants, top);
}

/// <summary>FindFirst throws when a window is still opening. The caller polls, so a miss is tried again.</summary>
static AutomationElement? TryFind(AutomationElement? root, TreeScope scope, Condition condition)
{
    if (root is null)
        return null;
    try
    {
        return root.FindFirst(scope, condition);
    }
    catch (System.Runtime.InteropServices.COMException)
    {
        return null;
    }
}

static void WaitGone(int processId, string automationId)
{
    var until = DateTime.UtcNow.AddSeconds(15);
    while (DateTime.UtcNow < until)
    {
        if (FindById(processId, automationId) is null)
            return;
        Thread.Sleep(200);
    }

    throw new Exception(automationId + " is still shown.");
}

/// <summary>
/// An element by its automation id. A step that is not on screen may be in a closed group of the step rail: the rail's
/// groups are opened and the search is tried again.
/// </summary>
static AutomationElement? FindById(int processId, string automationId)
{
    var found = FindMain(processId)?.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, automationId));
    if (found is not null || !IsRailStep(automationId) || FindMain(processId) is not { } main || !OpenRailGroups(main))
        return found;
    return main.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, automationId));
}

static bool IsRailStep(string automationId) =>
    automationId.StartsWith("Step-", StringComparison.Ordinal) || automationId.StartsWith("StepStatus-", StringComparison.Ordinal);

/// <summary>Opens every closed group in the step rail. True when one was opened.</summary>
static bool OpenRailGroups(AutomationElement main)
{
    var opened = false;
    // Each click redraws the rail, so look again after every one.
    for (var tries = 0; tries < 10; tries++)
    {
        var rail = TryFind(main, TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "StepRail"));
        if (rail is null)
            return opened;
        AutomationElement? closed = null;
        foreach (AutomationElement button in rail.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)))
        {
            if (button.Current.AutomationId.StartsWith("Group-", StringComparison.Ordinal) && button.Current.Name.EndsWith("collapsed", StringComparison.Ordinal))
            {
                closed = button;
                break;
            }
        }

        if (closed is null)
            return opened;
        Click(closed);
        opened = true;
        Thread.Sleep(150);
    }

    return opened;
}

static void WaitForName(int processId, string automationId, string part)
{
    var until = DateTime.UtcNow.AddSeconds(15);
    var last = "";
    while (DateTime.UtcNow < until)
    {
        if (FindById(processId, automationId) is { } element)
        {
            last = element.Current.Name;
            if (last.Contains(part, StringComparison.Ordinal))
                return;
        }

        Thread.Sleep(200);
    }

    throw new Exception("Timed out waiting for the name of " + automationId + " to contain \"" + part + "\". Last: " + last);
}

static void ChooseOption(AutomationElement combo, string optionName)
{
    if (combo.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var expandPattern) && expandPattern is ExpandCollapsePattern expand)
        expand.Expand();
    var option = WaitFor(
        () => combo.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, optionName)),
        "option " + optionName);
    if (option.GetCurrentPattern(SelectionItemPattern.Pattern) is not SelectionItemPattern selection)
        throw new Exception("No selection pattern on option " + optionName);
    selection.Select();
    try
    {
        if (combo.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var collapsePattern) && collapsePattern is ExpandCollapsePattern collapse)
            collapse.Collapse();
    }
    catch (ElementNotAvailableException)
    {
        // A design answer re-renders the questions, so the combo box may already be gone.
    }
}

static AutomationElement RequireMain(int processId) =>
    FindMain(processId) ?? throw new Exception("Main window disappeared.");

static void WaitForText(Func<AutomationElement> window, string automationId, string part)
{
    var until = DateTime.UtcNow.AddSeconds(15);
    string last = "";
    while (DateTime.UtcNow < until)
    {
        var root = window();
        var element = root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, automationId));
        if (element is null && IsRailStep(automationId) && OpenRailGroups(root))
            element = window().FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, automationId));
        if (element is not null)
        {
            last = ReadText(element);
            if (last.Contains(part, StringComparison.Ordinal))
                return;
        }

        Thread.Sleep(200);
    }

    throw new Exception("Timed out waiting for " + automationId + " to contain \"" + part + "\". Last text: " + last);
}

static AutomationElement ById(AutomationElement root, string automationId)
{
    return root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, automationId))
        ?? throw new Exception("Missing " + automationId + ".");
}

static void Click(AutomationElement element)
{
    if (element.GetCurrentPattern(InvokePattern.Pattern) is not InvokePattern invoke)
        throw new Exception("No invoke pattern on " + element.Current.AutomationId);
    invoke.Invoke();
}

static void SetText(AutomationElement element, string text)
{
    if (element.GetCurrentPattern(ValuePattern.Pattern) is not ValuePattern value)
        throw new Exception("No value pattern on " + element.Current.AutomationId);
    value.SetValue(text);
}

static string Selected(AutomationElement combo) =>
    combo.GetCurrentPattern(SelectionPattern.Pattern) is SelectionPattern selection && selection.Current.GetSelection() is { Length: > 0 } items
        ? items[0].Current.Name
        : "";

static string ReadText(AutomationElement element)
{
    if (element.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern) && pattern is ValuePattern value)
        return value.Current.Value;
    if (element.TryGetCurrentPattern(TextPattern.Pattern, out var textPattern) && textPattern is TextPattern text)
        return text.DocumentRange.GetText(-1) ?? "";
    return element.Current.Name;
}

static void Dump(int processId)
{
    var window = FindMain(processId);
    if (window is null)
    {
        Console.WriteLine("Main window was not found.");
        return;
    }

    var elements = window.FindAll(TreeScope.Descendants, Condition.TrueCondition);
    var count = 0;
    foreach (AutomationElement element in elements)
    {
        var id = element.Current.AutomationId;
        if (string.IsNullOrEmpty(id))
            continue;
        Console.WriteLine(id + " | " + element.Current.ControlType.ProgrammaticName);
        if (++count == 80)
            break;
    }
}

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

static class Shots
{
    private delegate bool EnumWindowsProc(IntPtr window, IntPtr data);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr data);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, System.Text.StringBuilder text, int max);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);

    private struct Rect { public int Left, Top, Right, Bottom; }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SystemParametersInfo(uint action, uint param, out Rect rect, uint ini);

    public sealed record TopWindow(string Title, bool AppWindow, int Top, int Bottom);

    /// <summary>The primary screen's work area top and bottom, in pixels, as window rectangles are.</summary>
    public static int WorkTop() => SystemParametersInfo(0x30, 0, out var area, 0) ? area.Top : 0;

    public static int WorkBottom() => SystemParametersInfo(0x30, 0, out var area, 0) ? area.Bottom : int.MaxValue;

    /// <summary>The app's visible top-level windows, with whether each has a taskbar button of its own.</summary>
    public static IReadOnlyList<TopWindow> TopWindows(int processId)
    {
        var found = new List<TopWindow>();
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out var owner);
            if (owner != processId || !IsWindowVisible(window))
                return true;
            var title = new System.Text.StringBuilder(256);
            GetWindowText(window, title, title.Capacity);
            GetWindowRect(window, out var r);
            const long AppWindowStyle = 0x40000;
            found.Add(new TopWindow(title.ToString(), (GetWindowLongPtr(window, -20).ToInt64() & AppWindowStyle) != 0, r.Top, r.Bottom));
            return true;
        }, IntPtr.Zero);
        return found;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr window);
    [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
    [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr window);
    [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr item);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] public static extern bool BitBlt(IntPtr target, int x, int y, int width, int height, IntPtr source, int sourceX, int sourceY, int operation);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr item);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
}
