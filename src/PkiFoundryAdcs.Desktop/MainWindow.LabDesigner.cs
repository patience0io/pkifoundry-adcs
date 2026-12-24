using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

/// <summary>
/// The lab designer. The start screen is two selections, the architecture and the key family, as cards; a short summary
/// bar under them shows the capabilities the design includes, folds the rest behind Customize lab, and continues. The
/// design page shows the same choices, with the capabilities open, in its Lab design card. Every change goes through
/// LabDesigner, so the two places cannot disagree about what a choice does.
/// </summary>
public partial class MainWindow
{
    /// <summary>The design on the start screen. It stays while the person names the lab or goes back to change it.</summary>
    private Dictionary<string, string>? _startDesign;

    /// <summary>The Lab design card on the design page shows the designer until the person folds it.</summary>
    private bool _designerOpen;

    /// <summary>The start screen shows the capabilities only when the person asks to customize the lab.</summary>
    private bool _customizeOpen;
    private bool _environmentOpen;
    private readonly HashSet<string> _openCaCards = [];
    private readonly HashSet<string> _openCapabilityGroups = new();

    /// <summary>The control the last designer change came from, so the redrawn designer puts keyboard focus back on it.</summary>
    private string? _designerFocus;

    private static readonly SolidColorBrush SelectedFill = Freeze("#F2F8F7");
    private static readonly SolidColorBrush DeclinedFill = Freeze("#FFF4D6");
    private static readonly SolidColorBrush DeclinedInk = Freeze("#7A5A00");

    /// <summary>Applies one designer change to the answers it reads now, and names the control to focus after the redraw.</summary>
    private delegate void DesignerChange(string focus, Func<IReadOnlyDictionary<string, string>, Dictionary<string, string>> how);

    private DesignerChange Changer(Func<IReadOnlyDictionary<string, string>> current, Action<Dictionary<string, string>> apply) =>
        (focus, how) =>
        {
            _designerFocus = focus;
            // Deferred: a change redraws the designer, including the control whose event is still being raised.
            Dispatcher.BeginInvoke(() => apply(how(current())));
        };

    /// <summary>A new lab's starting design: the lab defaults with Standard 2-tier and ML-DSA.</summary>
    private Dictionary<string, string> NewDesign()
    {
        var now = DateTimeOffset.Now;
        var draft = ProjectStore.Create("Design", now);
        DesignDefaults.Apply(draft, _workspace.Catalog, now);
        var answers = DesignAnswers.Latest(draft.Answers).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        return LabDesigner.ChooseArchitecture(_workspace.Catalog, answers, LabPresets.Standard);
    }

    private void RenderStartDesigner()
    {
        _startDesign ??= NewDesign();
        LabCaChoices.StartTerms(_startDesign, DateOnly.FromDateTime(DateTime.UtcNow));
        var change = Changer(() => _startDesign!, applied =>
        {
            _startDesign = applied;
            RenderStartDesigner();
        });
        DesignerHost.Children.Clear();
        RenderDesignerIntro(_startDesign);
        SetupHeader(_startDesign, change);
        if (_setupPage is null)
            BuildChoices(DesignerHost, _startDesign, change);
        RenderDesignerSummary(_startDesign, change);
        if (_designerFocus == "CustomizeLab")
        {
            _designerFocus = null;
            if (FindNamed(DesignerActions, "CustomizeLab") is UIElement customize) customize.Focus();
            if (_customizeOpen) Dispatcher.BeginInvoke(() =>
            {
                if (_customizeOpen && DesignerSummaryHost.IsVisible)
                    DesignerSummaryHost.BringIntoView(new Rect(0, 0, 1, 100));
            });
        }
        else RestoreDesignerFocus(LabsPanel);
    }

    /// <summary>Guided and advanced setup share the same controls and answer transformations.</summary>
    /// <param name="section">The guide's Design row to draw, or null for all of them.</param>
    private void BuildChoices(Panel host, IReadOnlyDictionary<string, string> answers, DesignerChange change, string? section = null)
    {
        var catalog = _workspace.Catalog;
        var architecture = LabDesigner.Architecture(answers);
        var custom = architecture == LabPresets.Custom;

        var starting = IsStarting(host);
        if (section is null or LabSetup.Hierarchy) ArchitectureChoices();
        if (section is null or LabSetup.Keys) CryptoChoices();
        if (section is null or LabSetup.Protection) ProtectionChoices();
        if (section is null) InfrastructureChoices();

        void ArchitectureChoices()
        {
            // Custom is the way to a hierarchy no card draws, such as a one-tier enterprise root, so it stays: as a quiet
            // option beside the heading rather than a card of its own.
            var customButton = new Button
            {
                Content = custom ? "✓ Custom hierarchy" : "Custom hierarchy",
                Style = Chip(custom ? "ChipButtonPrimary" : "ChipButtonMuted"),
                Padding = new Thickness(10, 3, 10, 3),
                VerticalAlignment = VerticalAlignment.Center,
                Name = "Architecture_custom",
                ToolTip = LabDesigner.ArchitectureInfo(LabPresets.Custom).Summary
            };
            AutomationProperties.SetAutomationId(customButton, "Architecture-custom");
            AutomationProperties.SetName(customButton, LabDesigner.Title(LabPresets.Custom));
            AutomationProperties.SetHelpText(customButton, custom ? "Selected" : "");
            if (!custom)
                customButton.Click += (_, _) => change(customButton.Name, before => LabDesigner.ChooseArchitecture(catalog, before, LabPresets.Custom));
            host.Children.Add(SectionHeading("Architecture", "", customButton, first: true));

            var offered = LabDesigner.Architectures.Where(item => item.Available && item.Id != LabPresets.Custom).ToList();
            var cards = new UniformGrid { Columns = offered.Count, Margin = new Thickness(0, 0, -12, 0) };
            AutomationProperties.SetAutomationId(cards, "ArchitectureCards");
            foreach (var item in offered)
            {
                var builds = Builds(LabDesigner.ChooseArchitecture(catalog, answers, item.Id));
                var card = ArchitectureCard(item, item.Id == architecture, builds);
                if (item.Id != architecture)
                    card.Click += (_, _) => change(card.Name, before => LabDesigner.ChooseArchitecture(catalog, before, item.Id));
                cards.Children.Add(WithHelp(card, ArchitectureHelp(item, builds)));
            }

            host.Children.Add(cards);
            if (custom)
            {
                var note = Muted(LabDesigner.ArchitectureInfo(LabPresets.Custom).Summary, 12);
                note.Margin = new Thickness(2, 8, 0, 0);
                AutomationProperties.SetAutomationId(note, "ArchitectureTeaches");
                host.Children.Add(note);
            }
        }

        void CryptoChoices()
        {
            var crypto = LabDesigner.Crypto(answers);
            var parallelOn = LabHierarchies.ControlOn(answers);
            var blocked = LabHierarchies.ParallelBlocked(answers);
            var keys = KeysFor(answers, starting);
            var compatibility = LabCompatibility.For(answers, keys?.Scope);
            var needsRsa = compatibility.RsaRequired;
            const string rsaReason = "Hardened requires an RSA path for these workloads. Keep RSA and add other key families as parallel hierarchies.";
            if (needsRsa && parallelOn && crypto != "rsa" && LabHierarchies.Extras(answers).Contains("rsa"))
                blocked = rsaReason;
            var extras = LabHierarchies.Extras(answers);
            var parallelButton = new Button
            {
                Content = parallelOn ? "✓ Parallel hierarchies" : "Parallel hierarchies",
                Style = Chip(parallelOn ? "ChipButtonPrimary" : "ChipButtonMuted"),
                Padding = new Thickness(10, 3, 10, 3),
                VerticalAlignment = VerticalAlignment.Center,
                IsEnabled = blocked is null,
                Name = "Parallel_hierarchies",
                ToolTip = blocked ?? "Each other key family you select is its own offline root and enterprise issuing CA, in this forest."
            };
            AutomationProperties.SetAutomationId(parallelButton, "Parallel-hierarchies");
            AutomationProperties.SetName(parallelButton, "Parallel hierarchies");
            AutomationProperties.SetHelpText(parallelButton, parallelOn ? "On" : "Off");
            if (blocked is null)
                parallelButton.Click += (_, _) => change(parallelButton.Name, before => LabDesigner.SetParallel(catalog, before, !LabHierarchies.ControlOn(before)));
            var cryptoActions = new StackPanel { Orientation = Orientation.Horizontal };
            if (architecture is not (LabPresets.SingleTier or LabPresets.Ceremony)) cryptoActions.Children.Add(parallelButton);
            if (!custom) CompatibilityButton(cryptoActions, answers, compatibility, keys, change, starting);
            host.Children.Add(SectionHeading("Cryptography", parallelOn ? "Choose additional hierarchies." : "", cryptoActions, first: false));
            var families = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, -12, 0) };
            foreach (var family in LabDesigner.CryptoFamilies)
            {
                var primary = family.Id == crypto;
                var extra = extras.Contains(family.Id);
                var key = KeyFor(answers, family.Id);
                var card = CryptoCard(family, primary || extra, key, parallelOn ? (primary ? "Primary" : extra ? "Also" : null) : null);
                if (parallelOn && !primary)
                {
                    card.Cursor = System.Windows.Input.Cursors.Hand;
                    card.Click += (_, _) => change(card.Name, before => LabDesigner.ToggleParallel(catalog, before, family.Id));
                }
                else if (!primary)
                    card.Click += (_, _) => change(card.Name, before => LabDesigner.ChooseCrypto(catalog, before, family.Id));
                if (needsRsa && !primary && (parallelOn ? extra && family.Id == "rsa" : family.Id != "rsa"))
                    Explain(card, rsaReason);
                families.Children.Add(WithHelp(card, CryptoHelp(family, key, architecture)));
            }

            host.Children.Add(families);
            if (compatibility.Conflict) host.Children.Add(Muted(rsaReason, 12));
            if (architecture is not (LabPresets.SingleTier or LabPresets.Ceremony) && blocked is { } why)
            {
                var reason = Muted(why, 12);
                reason.Margin = new Thickness(2, 6, 0, 0);
                AutomationProperties.SetAutomationId(reason, "Parallel-reason");
                host.Children.Add(reason);
            }
            else if (parallelOn && extras.Count == 0)
            {
                var waiting = Muted("Select another key family. Each one is an offline root and an enterprise issuing CA.", 12);
                waiting.Margin = new Thickness(2, 6, 0, 0);
                AutomationProperties.SetAutomationId(waiting, "Parallel-reason");
                host.Children.Add(waiting);
            }

            if (CryptoNote(crypto) is { } cryptoNote)
                host.Children.Add(cryptoNote);
            if (LabAdvisor.ClassicalChainNote(answers) is { } classical)
            {
                var note = Muted(classical, 11.5);
                note.Margin = new Thickness(2, 4, 0, 0);
                note.TextWrapping = TextWrapping.Wrap;
                AutomationProperties.SetAutomationId(note, "ClassicalChainNote");
                host.Children.Add(note);
            }
        }

        void ProtectionChoices()
        {
            if (architecture == LabPresets.Hardened)
                BuildHardened(host, answers, change);
            else if (LabCaChoices.Applies(answers))
                BuildLabCaCards(host, answers, change);
            else
            {
                // Key protection: 1) Software / software-then-hardware / hardware cards first,
                // 2) unified single-line Modern KSP / Legacy CSP + editable Provider dropdown + collapsible details strip below.
                var kspCanonical = LabKeyStorage.CanonicalMode(LabKeyStorage.Choice(answers));
                if (kspCanonical == LabKeyStorage.Native)
                    kspCanonical = LabKeyStorage.Custom;
                host.Children.Add(SectionHeading("Key protection", "How CA private keys are protected, and which Windows crypto API and provider hold them.", null, first: false));

                var kspCards = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, -10, 0) };
                AutomationProperties.SetAutomationId(kspCards, "KeyProtectionCards");
                var kspOptions = new (string Id, string Title, string? Badge, string Summary, string Tip)[]
                {
                    (LabKeyStorage.Software, "Software",
                        "Default",
                        "Software KSP. Online issuing CAs take a -10 point deduction.",
                        LabKeyStorage.ModeInfo(LabKeyStorage.Software).TechnicalReality),
                    (LabKeyStorage.QuasiHardware, "Software, then hardware",
                        "Ceremony",
                        "Classical bind after a software archive. ML-DSA stays in software.",
                        LabKeyStorage.ModeInfo(LabKeyStorage.QuasiHardware).TechnicalReality),
                    (LabKeyStorage.Custom, "Hardware",
                        "Minted",
                        "Generated in an HSM, vTPM, smart card, or YubiKey. Binding a software key is software-then-hardware.",
                        LabKeyStorage.ModeInfo(LabKeyStorage.Custom).TechnicalReality)
                };
                foreach (var item in kspOptions)
                {
                    var selected = item.Id == kspCanonical;
                    var card = EnvironmentChoiceCard(
                        item.Title,
                        item.Badge,
                        item.Summary,
                        selected,
                        "KeyProtection_" + item.Id.Replace('-', '_'),
                        "KeyProtection-" + item.Id,
                        item.Tip);
                    if (!selected)
                        card.Click += (_, _) => change(card.Name, before =>
                        {
                            var next = LabDesigner.ApplyAnswer(catalog, before, LabKeyStorage.Question, item.Id);
                            if (item.Id == LabKeyStorage.Custom && !LabHsm.IsOn(next)
                                && (!next.TryGetValue(LabKeyStorage.QuestionName, out var existing) || string.IsNullOrWhiteSpace(existing)))
                            {
                                next = LabDesigner.ApplyAnswer(catalog, next, LabKeyStorage.QuestionName, LabKeyStorage.TpmName);
                            }
                            return next;
                        });
                    kspCards.Children.Add(WithHelp(card, ProtectionHelp(LabKeyStorage.ModeInfo(item.Id))));
                }
                host.Children.Add(kspCards);

                // Unified single-line bar: [Modern KSP | Legacy CSP] (?)   [Provider dropdown / custom input]   [tags] [? Details ▸]
                host.Children.Add(BuildUnifiedApiAndProviderBar(catalog, answers, kspCanonical, change));
            }

            // The guide has room to explain. The one-page designer keeps to the choices; its card help covers the same ground.
            if (section == LabSetup.Protection)
                host.Children.Add(BuildAuthorKeyCommentaryCard(defaultExpanded: false, automationId: "ProtectionKeyNote"));
        }

        void InfrastructureChoices()
        {
            // Hosting environment: shapes preparation and build guidance without changing PKI architecture decisions.
            var hosting = LabEnvironment.Hosting(answers);
            var connectivity = LabEnvironment.Connectivity(answers);
            // An address or name that is still needed is on this card, so it opens.
            var directoryOpen = ReferenceEquals(answers, _startDesign) && LabSetup.Problems(answers, KeysFor(answers, true)).Any(problem => problem.Page == SetupPage.Have);
            var settings = new StackPanel();
            var heading = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 26, 0) };
            heading.Children.Add(CaIcon("\uE968"));
            heading.Children.Add(new TextBlock { Text = "Environment", FontSize = 15, FontWeight = FontWeights.SemiBold });
            heading.Children.Add(Pill(LabEnvironment.HostingInfo(hosting).ShortTitle, StepBadge, TealInk));
            heading.Children.Add(Pill(LabEnvironment.ConnectivityInfo(connectivity).ShortTitle, StepBadge, TealInk));
            var environment = new Expander { Header = heading, Content = settings, IsExpanded = _environmentOpen || directoryOpen,
                Padding = new Thickness(8, 5, 8, 5), HorizontalContentAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetAutomationId(environment, "LabEnvironment");
            AutomationProperties.SetName(environment, "Environment · " + LabEnvironment.HostingInfo(hosting).Title + " · " + LabEnvironment.ConnectivityInfo(connectivity).Title);
            environment.Expanded += (_, e) => { if (e.OriginalSource == environment) _environmentOpen = true; };
            environment.Collapsed += (_, e) => { if (e.OriginalSource == environment) _environmentOpen = false; };
            var environmentCard = WithHelp(environment, EnvironmentHelp(LabEnvironment.HostingInfo(hosting), LabEnvironment.ConnectivityInfo(connectivity)));
            host.Children.Add(new Border { Child = environmentCard, BorderThickness = new Thickness(1), BorderBrush = (Brush)FindResource("Line"),
                CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(8, 6, 8, 6) });
            settings.Children.Add(SectionHeading("Hosting environment", "Where the lab runs", null, false));
            HostingCards(settings, answers, change, LabEnvironment.HostingOptions);
            AddDiskCards(settings, catalog, answers, change);
            AddAddressCards(settings, answers, change);
            // Only before the lab exists. Afterwards its own pages hold the domain.
            if (_startDesign is { } start && ReferenceEquals(answers, start) && LabSetup.HasDomain(answers))
            {
                settings.Children.Add(SectionHeading("Domain", "The one the servers join", null, false));
                DirectoryChoices(settings, start, change);
            }

            // Connectivity & security posture: shapes media acquisition, patching, and isolation guidance.
            settings.Children.Add(SectionHeading("Connectivity", "Offline roots stay air-gapped.", null, false));
            ConnectivityCards(settings, answers, change);
        }
    }

    private void HostingCards(Panel settings, IReadOnlyDictionary<string, string> answers, DesignerChange change, IReadOnlyList<HostingOption> options, bool running = false)
    {
        var catalog = _workspace.Catalog;
        var hosting = LabEnvironment.Hosting(answers);
        var hostingCards = new UniformGrid { Columns = options.Count, Margin = new Thickness(0, 0, -10, 0) };
        AutomationProperties.SetAutomationId(hostingCards, "HostingCards");
        foreach (var item in options)
        {
            var selected = item.Id == hosting;
            var card = EnvironmentChoiceCard(
                running && item.Id == LabEnvironment.HostingManual ? "Somewhere else" : item.Title,
                item.Id == LabEnvironment.HostingHyperV && !running ? "Default" : null,
                !running ? item.Summary : item.Id switch
                {
                    LabEnvironment.HostingHyperV => "Files move on a virtual disk. A VM can't use a USB device directly.",
                    LabEnvironment.HostingVmware => "Files move on a USB drive. A VM can use a USB device.",
                    _ => "Physical servers, or another hypervisor. Files move on a USB drive."
                },
                selected,
                "Hosting_" + item.Id.Replace('-', '_'),
                "Hosting-" + item.Id,
                item.PrepFocus);
            if (!selected)
                card.Click += (_, _) => change(card.Name, before => LabEnvironment.ChooseHosting(catalog, before, item.Id));
            hostingCards.Children.Add(WithHelp(card, HostingHelp(item)));
        }

        settings.Children.Add(hostingCards);
    }

    private void ConnectivityCards(Panel settings, IReadOnlyDictionary<string, string> answers, DesignerChange change)
    {
        var catalog = _workspace.Catalog;
        var connectivity = LabEnvironment.Connectivity(answers);
        var connectivityCards = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, -10, 0) };
        AutomationProperties.SetAutomationId(connectivityCards, "ConnectivityCards");
        foreach (var item in LabEnvironment.ConnectivityOptions)
        {
            var selected = item.Id == connectivity;
            var card = EnvironmentChoiceCard(
                item.Title,
                item.Id == LabEnvironment.ConnectivityIsolatedPrep ? "Recommended" : null,
                item.Summary,
                selected,
                "Connectivity_" + item.Id.Replace('-', '_'),
                "Connectivity-" + item.Id,
                item.PrepGuidance + " " + item.OperationalBoundary);
            if (!selected)
                card.Click += (_, _) => change(card.Name, before => LabEnvironment.ChooseConnectivity(catalog, before, item.Id));
            connectivityCards.Children.Add(WithHelp(card, ConnectivityHelp(item)));
        }

        settings.Children.Add(connectivityCards);
        var boundaryNote = Muted(LabEnvironment.ConnectivityInfo(connectivity).OperationalBoundary, 11.5);
        boundaryNote.Margin = new Thickness(2, 4, 0, 0);
        boundaryNote.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetAutomationId(boundaryNote, "ConnectivityBoundaryNote");
        settings.Children.Add(boundaryNote);
    }

    /// <summary>Own or shared disks for the VMs made from a template, each with the space it needs. Hidden when nothing uses a template.</summary>
    private void AddDiskCards(StackPanel settings, Catalog catalog, IReadOnlyDictionary<string, string> answers, DesignerChange change)
    {
        var host = _project?.HyperVHost;
        var design = KeysFor(answers, true);
        if (!LabDisks.Matters(answers, LabInventory.Plan(answers, design: design), host))
            return;

        var mode = LabDisks.Mode(answers);
        var vmware = LabEnvironment.Hosting(answers) == LabEnvironment.HostingVmware;
        settings.Children.Add(SectionHeading("VM disks", "How VMs made from a template use it", null, false));
        var cards = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, -10, 0) };
        AutomationProperties.SetAutomationId(cards, "DiskCards");
        foreach (var id in new[] { LabDisks.Independent, LabDisks.SpaceSaving })
        {
            var own = id == LabDisks.Independent;
            var trial = new Dictionary<string, string>(answers) { [LabDisks.Question] = id };
            var gb = LabReadiness.EstimateResources(trial, LabInventory.Plan(trial, design: design), host).AggregateStorageGb;
            var summary = (own
                    ? "Each VM gets its own copy, so the template can change, move or go."
                    : "VMs store only their changes. Changing, moving or deleting the template breaks them.")
                + " About " + gb + " GB for this lab.";
            var card = EnvironmentChoiceCard(own ? "Independent disks" : "Space-saving disks", own ? "Recommended" : null, summary, id == mode,
                "Disks_" + id.Replace('-', '_'), "Disks-" + id,
                own ? "Uses more space, and each VM takes longer to create." : "Uses less space, and each VM is ready sooner.");
            if (id != mode)
                card.Click += (_, _) => change(card.Name, before => LabDesigner.ApplyAnswer(catalog, before, LabDisks.Question, id));
            cards.Children.Add(WithHelp(card, DiskHelp(own, vmware, gb)));
        }

        settings.Children.Add(cards);
        if (mode != LabDisks.SpaceSaving)
            return;
        // Some machines cannot share, or should not. Say which, so the total and the commands are no surprise.
        var plan = LabInventory.Plan(answers, design: design);
        var kept = plan.ToBuild
            .Where(machine => !machine.SharedDisk && !LabDisks.FromIso(answers, plan, host, machine))
            .GroupBy(machine => LabDisks.OwnReason(answers, machine))
            .Select(group => group.Key + " (" + string.Join(", ", group.Select(machine => machine.Name)) + ")").ToList();
        if (kept.Count == 0)
            return;
        var note = Muted("Still on their own disks: " + string.Join("; ", kept) + ".", 11.5);
        note.Margin = new Thickness(2, 4, 0, 0);
        note.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetAutomationId(note, "DiskOwnNote");
        settings.Children.Add(note);
    }

    private Button EnvironmentChoiceCard(string title, string? badge, string summary, bool selected, string name, string automationId, string tip)
    {
        var top = new DockPanel();
        var mark = SelectionMark(selected, withHelp: true);
        DockPanel.SetDock(mark, Dock.Right);
        top.Children.Add(mark);
        var heading = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        heading.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 13.5, TextWrapping = TextWrapping.Wrap });
        if (badge is not null)
            heading.Children.Add(Pill(badge, StepBadge, TealInk));
        top.Children.Add(heading);

        var body = new StackPanel();
        body.Children.Add(top);
        body.Children.Add(new TextBlock
        {
            Text = summary,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11.5,
            Foreground = (Brush)FindResource("Muted"),
            Margin = new Thickness(0, 3, 0, 0)
        });
        return SelectionCard(body, selected, name, automationId, title, (selected ? "Selected · " : "") + summary, tip);
    }

    /// <summary>
    /// Unified single-line API + Provider strip directly under the software / software-then-hardware / hardware cards:
    /// [Modern KSP | Legacy CSP] (?)   [Editable Provider ComboBox]   [status tags] [? Details ▸]
    /// </summary>
    private Border BuildUnifiedApiAndProviderBar(
        Catalog catalog,
        IReadOnlyDictionary<string, string> answers,
        string kspCanonical,
        DesignerChange change)
    {
        var api = LabKeyStorage.Api(answers);
        var hasRsa = LabKeyStorage.HasRsa(answers);
        var isCsp = api == LabKeyStorage.CspApi && hasRsa;
        var isHsmSim = kspCanonical == LabKeyStorage.Custom && LabHsm.IsOn(answers);
        var isTpm = !isCsp && !isHsmSim && (kspCanonical == LabKeyStorage.Custom && LabKeyStorage.IsPlatformCrypto(answers));
        var mlDsaNote = kspCanonical == LabKeyStorage.Custom
            ? LabKeyStorage.MlDsaInSoftwareNote(answers)
            : (LabKeyStorage.IsQuasiHardware(answers) && LabHierarchies.All(answers).Any(item => item.IsMlDsa) && LabHierarchies.First(answers) is { IsMlDsa: false }
                ? "The ML-DSA hierarchy stays on Microsoft Software Key Storage Provider (TPM/PIV hardware KSPs support RSA and ECDSA only). Classical hierarchies use software-then-hardware key protection."
                : null);

        // 1. Left cluster: segmented [Modern KSP | Legacy CSP] + (?) tooltip
        var apiGroup = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var kspBtn = new Button
        {
            Name = "CryptoApi_ksp",
            Content = "Modern KSP",
            Style = Chip(api == LabKeyStorage.KspApi ? "ChipButtonPrimary" : "ChipButtonMuted"),
            FontSize = 11.5,
            Height = 28,
            MinHeight = 28,
            Padding = new Thickness(10, 0, 10, 0),
            Margin = new Thickness(0, 0, 4, 0),
            VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = "Modern Windows Crypto API (CNG / CAPI2). Required for ECDSA and post-quantum ML-DSA, and recommended for RSA too."
        };
        AutomationProperties.SetAutomationId(kspBtn, "CryptoApi-ksp");
        if (api != LabKeyStorage.KspApi)
            kspBtn.Click += (_, _) => change(kspBtn.Name, before => LabDesigner.ApplyAnswer(catalog, before, LabKeyStorage.QuestionApi, LabKeyStorage.KspApi));

        var cspBtn = new Button
        {
            Name = "CryptoApi_csp",
            Content = "Legacy CSP",
            Style = Chip(api == LabKeyStorage.CspApi ? "ChipButtonPrimary" : "ChipButtonMuted"),
            FontSize = 11.5,
            Height = 28,
            MinHeight = 28,
            Padding = new Thickness(10, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            IsEnabled = hasRsa,
            ToolTip = hasRsa
                ? "Legacy Windows Crypto API (CryptoAPI v1, RSA only). Pick it only for older RSA-only hardware with no CNG provider, for legacy apps, or to practice moving a CA from CSP to CNG. ECDSA and ML-DSA always stay on Modern KSP."
                : "Disabled: this lab has no RSA CA. ECDSA and ML-DSA require Modern KSP (CNG)."
        };
        AutomationProperties.SetAutomationId(cspBtn, "CryptoApi-csp");
        if (hasRsa && api != LabKeyStorage.CspApi)
            cspBtn.Click += (_, _) => change(cspBtn.Name, before =>
            {
                var next = LabDesigner.ApplyAnswer(catalog, before, LabKeyStorage.QuestionApi, LabKeyStorage.CspApi);
                return next.ContainsKey(LabKeyStorage.QuestionCspName)
                    ? next
                    : LabDesigner.ApplyAnswer(catalog, next, LabKeyStorage.QuestionCspName, LabKeyStorage.DefaultRsaCsp);
            });

        var helpPill = new Border
        {
            Width = 18,
            Height = 18,
            CornerRadius = new CornerRadius(9),
            Background = Brushes.White,
            BorderBrush = (Brush)FindResource("Line"),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(6, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Modern KSP (CNG / CAPI2) is required for ECDSA and ML-DSA and recommended for RSA.\nLegacy CSP (CryptoAPI v1, RSA only) is only for older RSA-only hardware with no CNG provider, or to practice a migration.",
            Child = new TextBlock
            {
                Text = "?",
                FontSize = 10.5,
                FontWeight = FontWeights.Bold,
                Foreground = (Brush)FindResource("Muted"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        apiGroup.Children.Add(kspBtn);
        apiGroup.Children.Add(cspBtn);
        apiGroup.Children.Add(helpPill);

        // 2. Provider dropdown (editable ComboBox surfacing the full 130-entry CspKspCatalog,
        //    including RSA-only CSPs with clear compatibility labeling when ECDSA/ML-DSA is active)
        string currentProvider;
        string? targetQuestionId;
        var providerItems = new List<(string Name, string Display, bool IsRsaOnlyCsp)>();
        bool editable;
        string providerAutoId;

        var hierarchies = LabHierarchies.All(answers);
        var hasEcdsaOrMlDsa = hierarchies.Any(h => !string.Equals(h.Family, "rsa", StringComparison.OrdinalIgnoreCase));
        var catalogEntries = CspKspCatalog.Providers
            .OrderByDescending(p => p.IsCurrent)
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var catalogKsps = catalogEntries.Where(p => string.Equals(p.Type, "KSP", StringComparison.OrdinalIgnoreCase)).ToList();
        var catalogCsps = catalogEntries.Where(p => string.Equals(p.Type, "CSP", StringComparison.OrdinalIgnoreCase)).ToList();

        void AddProviderItem(string name, string? suffix = null, bool isRsaOnlyCsp = false)
        {
            if (providerItems.Any(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)))
                return;
            var display = string.IsNullOrEmpty(suffix) ? name : $"{name}  [{suffix}]";
            providerItems.Add((name, display, isRsaOnlyCsp));
        }

        if (isCsp)
        {
            targetQuestionId = LabKeyStorage.QuestionCspName;
            foreach (var name in LabKeyStorage.RsaCspChoices())
                AddProviderItem(name, "CSP · RSA only", isRsaOnlyCsp: true);
            foreach (var p in catalogCsps)
                AddProviderItem(p.Name, $"{p.Vendor} · CSP · RSA only" + (p.IsCurrent ? "" : " · Legacy"), isRsaOnlyCsp: true);
            currentProvider = answers.TryGetValue(LabKeyStorage.QuestionCspName, out var c) && !string.IsNullOrWhiteSpace(c)
                ? c : LabKeyStorage.DefaultRsaCsp;
            editable = true;
            providerAutoId = "DesignerCspCatalog";
        }
        else if (kspCanonical == LabKeyStorage.Software)
        {
            targetQuestionId = null;
            AddProviderItem(LabKeyStorage.SoftwareName);
            currentProvider = LabKeyStorage.SoftwareName;
            editable = false;
            providerAutoId = "DesignerProviderDropdown";
        }
        else if (kspCanonical == LabKeyStorage.QuasiHardware)
        {
            targetQuestionId = null;
            AddProviderItem(LabKeyStorage.TpmName, "vTPM · Default");
            AddProviderItem(LabKeyStorage.SmartCardName, "Smart Card / PIV");
            currentProvider = LabKeyStorage.TpmName;
            editable = false;
            providerAutoId = "DesignerProviderDropdown";
        }
        else if (isHsmSim)
        {
            targetQuestionId = null;
            AddProviderItem(LabHsm.ProviderName, "HSM Simulator");
            currentProvider = LabHsm.ProviderName;
            editable = false;
            providerAutoId = "HsmSimulatorProviderNote";
        }
        else
        {
            targetQuestionId = LabKeyStorage.QuestionName;
            AddProviderItem(LabKeyStorage.TpmName, "vTPM · Default");
            AddProviderItem(LabKeyStorage.SmartCardName, "Smart Card / PIV");
            foreach (var p in catalogKsps)
                AddProviderItem(p.Name, $"{p.Vendor} · KSP" + (p.IsCurrent ? "" : " · Legacy"), isRsaOnlyCsp: false);
            foreach (var p in catalogCsps)
                AddProviderItem(p.Name, $"{p.Vendor} · CSP · RSA only" + (hasEcdsaOrMlDsa ? ", so not for ECDSA or ML-DSA" : ""), isRsaOnlyCsp: true);
            foreach (var name in LabKeyStorage.RsaCspChoices())
                AddProviderItem(name, "Microsoft · CSP · RSA only" + (hasEcdsaOrMlDsa ? ", so not for ECDSA or ML-DSA" : ""), isRsaOnlyCsp: true);
            currentProvider = LabKeyStorage.Name(answers) ?? LabKeyStorage.TpmName;
            editable = true;
            providerAutoId = "DesignerHardwareProviderNote";
        }

        // Check if the currently selected provider is an RSA-only CSP while ECDSA or ML-DSA is in the design.
        var selectedCatalogEntry = CspKspCatalog.Find(currentProvider);
        var selectedIsCsp = isCsp
            || (selectedCatalogEntry is not null && string.Equals(selectedCatalogEntry.Type, "CSP", StringComparison.OrdinalIgnoreCase))
            || LabKeyStorage.RsaCspChoices().Any(c => string.Equals(c, currentProvider, StringComparison.OrdinalIgnoreCase));
        var rsaOnlyConflict = selectedIsCsp && hasEcdsaOrMlDsa;

        var picker = new ComboBox
        {
            MinWidth = 280,
            MaxWidth = 420,
            Height = 28,
            IsEditable = editable,
            IsTextSearchEnabled = true,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
            ToolTip = editable
                ? $"All {CspKspCatalog.Providers.Count} catalog KSPs and RSA-only CSPs are listed. Pick one, or type a name from certutil -csplist."
                : "Pre-selected from your Key protection mode above."
        };
        AutomationProperties.SetAutomationId(picker, providerAutoId);
        foreach (var item in providerItems)
            picker.Items.Add(item.Display);
        var matchIdx = providerItems.FindIndex(item => string.Equals(item.Name, currentProvider, StringComparison.OrdinalIgnoreCase));
        if (matchIdx < 0)
        {
            providerItems.Insert(0, (currentProvider, currentProvider, selectedIsCsp));
            picker.Items.Insert(0, currentProvider);
            matchIdx = 0;
        }
        picker.SelectedIndex = matchIdx;
        picker.Text = currentProvider;

        if (targetQuestionId is not null)
        {
            var qId = targetQuestionId;
            string ExtractProviderName(string raw)
            {
                var trimmed = raw.Trim();
                var byDisplay = providerItems.FirstOrDefault(item => string.Equals(item.Display, trimmed, StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrEmpty(byDisplay.Name))
                    return byDisplay.Name;
                var bracket = trimmed.IndexOf("  [", StringComparison.Ordinal);
                return bracket > 0 ? trimmed[..bracket].Trim() : trimmed;
            }
            void CommitProvider(string raw)
            {
                var name = ExtractProviderName(raw);
                if (name.Length == 0 || string.Equals(name, currentProvider, StringComparison.Ordinal))
                    return;
                change(providerAutoId, before => LabDesigner.ApplyAnswer(catalog, before, qId, name));
            }
            picker.SelectionChanged += (_, _) =>
            {
                if (picker.SelectedIndex >= 0 && picker.SelectedIndex < providerItems.Count)
                    CommitProvider(providerItems[picker.SelectedIndex].Name);
            };
            if (editable)
            {
                picker.LostFocus += (_, _) => CommitProvider(picker.Text);
                picker.KeyDown += (_, e) =>
                {
                    if (e.Key == System.Windows.Input.Key.Enter)
                        CommitProvider(picker.Text);
                };
            }
        }

        // 3. Collapsible details + compact tags (auto-expands if there is an RSA-only CSP conflict)
        var detailParagraphs = new List<string>();
        if (rsaOnlyConflict)
        {
            var nonRsa = string.Join(" / ", hierarchies.Where(h => !string.Equals(h.Family, "rsa", StringComparison.OrdinalIgnoreCase)).Select(h => h.FamilyTitle));
            detailParagraphs.Add(
                $"Incompatible with {nonRsa}: '{currentProvider}' is a Legacy CryptoAPI CSP (RSA only) and cannot hold {nonRsa} CA keys. "
                + $"Choose a Modern CNG KSP from the dropdown instead, or uncheck {nonRsa} under Cryptography above.");
        }
        if (isHsmSim)
            detailParagraphs.Add("Provider set by the Enterprise HSM simulator. LAB-HSM01 holds the online CAs' keys; an offline root gets its own simulator. Scored as software because the simulator has no physical protection.");
        else if (isTpm)
            detailParagraphs.Add(LabKeyStorage.PlatformCryptoDisclaimer + " You can pick any of the " + CspKspCatalog.Providers.Count + " catalog providers right in the dropdown above, or enable the Utimaco HSM simulator in Foundation → Configure the lab.");
        else if (isCsp)
            detailParagraphs.Add("Legacy RSA CSP applies to RSA CAs only. Any ECDSA or ML-DSA hierarchy stays on Modern KSP (CNG).");
        else if (kspCanonical == LabKeyStorage.QuasiHardware)
            detailParagraphs.Add("Software-then-hardware generates classical CA keys in software for an offline ceremony backup, then binds them into vTPM / Smart Card hardware via certutil -repairstore.");
        else if (kspCanonical == LabKeyStorage.Custom)
            detailParagraphs.Add("Hardware mints CA keys directly inside '" + currentProvider + "'. All " + CspKspCatalog.Providers.Count + " catalog providers (KSPs and RSA-only CSPs) are available in the dropdown above.");
        else
            detailParagraphs.Add("Software keeps CA keys in Microsoft Software Key Storage Provider (online Issuing CAs take a -10 point posture deduction).");
        if (mlDsaNote is not null)
            detailParagraphs.Add(mlDsaNote);

        var expanded = rsaOnlyConflict;
        var detailPanel = new StackPanel { Visibility = expanded ? Visibility.Visible : Visibility.Collapsed, Margin = new Thickness(0, 6, 0, 0) };
        for (var idx = 0; idx < detailParagraphs.Count; idx++)
        {
            var isConflictLine = rsaOnlyConflict && idx == 0;
            detailPanel.Children.Add(new TextBlock
            {
                Text = detailParagraphs[idx],
                FontSize = 11.5,
                FontWeight = isConflictLine ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = isConflictLine ? Freeze("#991B1B") : (Brush)FindResource("Muted"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 2)
            });
        }
        if (isHsmSim)
        {
            var hsmOff = new Button
            {
                Content = "Turn off HSM simulator & name another provider",
                Style = Chip("ChipButtonMuted"),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 4, 0, 0)
            };
            AutomationProperties.SetAutomationId(hsmOff, "HsmSimulatorOff");
            hsmOff.Click += (_, _) => change("HsmSimulatorOff", before => LabDesigner.SetCapability(catalog, before, LabDesigner.HsmSimulator, false));
            detailPanel.Children.Add(hsmOff);
        }

        var toggleBtn = new Button
        {
            Content = expanded ? "? Hide  \u25BE" : "? Details  \u25B8",
            Style = Chip("ChipButtonMuted"),
            FontSize = 11,
            Padding = new Thickness(8, 3, 8, 3),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = string.Join("\n\n", detailParagraphs)
        };
        toggleBtn.Click += (_, _) =>
        {
            expanded = !expanded;
            detailPanel.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
            toggleBtn.Content = expanded ? "? Hide  \u25BE" : "? Details  \u25B8";
        };

        var rightCluster = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (rsaOnlyConflict)
            rightCluster.Children.Add(Pill("RSA only · remove ECC/PQC or pick KSP", Freeze("#FEE2E2"), Freeze("#991B1B")));
        else if (isTpm)
            rightCluster.Children.Add(Pill("Non-recoverable key", Freeze("#FEF3C7"), Freeze("#92400E")));
        if (mlDsaNote is not null)
            rightCluster.Children.Add(Pill("ML-DSA in software", Freeze("#F1F5F9"), (Brush)FindResource("Muted")));
        toggleBtn.Margin = new Thickness(6, 0, 0, 0);
        rightCluster.Children.Add(toggleBtn);

        var topRow = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(apiGroup, Dock.Left);
        DockPanel.SetDock(rightCluster, Dock.Right);
        topRow.Children.Add(apiGroup);
        topRow.Children.Add(rightCluster);
        topRow.Children.Add(picker);

        var outerStack = new StackPanel();
        outerStack.Children.Add(topRow);
        outerStack.Children.Add(detailPanel);

        return new Border
        {
            Background = Freeze("#F8FAFC"),
            BorderBrush = (Brush)FindResource("Line"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 6, 10, 6),
            Margin = new Thickness(0, 8, 0, 2),
            Child = outerStack
        };
    }

    /// <summary>What a design builds, in a few words: the machines and the directory.</summary>
    private static string Builds(IReadOnlyDictionary<string, string> answers)
    {
        var machines = LabInventory.Plan(answers).ToBuild.Count;
        var directory = answers.TryGetValue(JourneyPlanner.QuestionForest, out var forest) ? forest : JourneyPlanner.ForestNew;
        var domains = directory switch
        {
            JourneyPlanner.ForestNone => "no Active Directory",
            JourneyPlanner.ForestExisting => "your existing AD",
            _ => answers.TryGetValue(DirectoryTarget.QuestionLayout, out var layout) && layout == DirectoryTarget.LayoutChild
                ? "a forest root and a child domain"
                : "one AD domain"
        };
        return machines + (machines == 1 ? " machine" : " machines") + " · " + domains;
    }

    /// <summary>The size a family's CA key gets in this design: the answer, or the family's default.</summary>
    private string KeyFor(IReadOnlyDictionary<string, string> answers, string family)
    {
        var question = DesignAnswers.KeySizeQuestion(family);
        if (answers.TryGetValue(question, out var size) && size.Length > 0)
            return size;
        return _workspace.Catalog.Questions.FirstOrDefault(item => item.Id == question) is { } found && CatalogInterpreter.Default(found) is { } fallback
            ? fallback
            : DesignAnswers.LabKeyAlgorithm(family) ?? family;
    }

    /// <summary>What each family needs of the CAs, in one line.</summary>
    private static (string Tag, string Needs) CryptoFacts(string family) => family switch
    {
        "pqc" => ("Post-quantum", "Windows Server 2025 with " + LabTransfer.MlDsaUpdate),
        "ecc" => ("Elliptic curve", "Windows Server 2022 or 2025"),
        _ => ("Classic", "Windows Server 2022 or 2025 · widest support")
    };

    private FrameworkElement SectionHeading(string title, string hint, FrameworkElement? right, bool first)
    {
        var row = new DockPanel { Margin = new Thickness(0, first ? 0 : 9, 0, 5), LastChildFill = true };
        if (right is not null)
        {
            DockPanel.SetDock(right, Dock.Right);
            row.Children.Add(right);
        }

        var block = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        block.Inlines.Add(new Run(title) { FontWeight = FontWeights.SemiBold, FontSize = 15.5 });
        block.Inlines.Add(new Run("   " + hint) { Foreground = (Brush)FindResource("Muted"), FontSize = 12.5 });
        row.Children.Add(block);
        return row;
    }

    /// <summary>A round mark in a card's corner: filled with a check when the card is the choice.</summary>
    private Border SelectionMark(bool selected, bool withHelp = false) => new()
    {
        Margin = new Thickness(withHelp ? 28 : 0, 0, 0, 0),
        Width = 20,
        Height = 20,
        CornerRadius = new CornerRadius(10),
        VerticalAlignment = VerticalAlignment.Top,
        Background = selected ? Teal : Brushes.White,
        BorderBrush = selected ? Teal : (Brush)FindResource("Line"),
        BorderThickness = new Thickness(1.5),
        Child = selected
            ? new TextBlock { Text = "✓", Foreground = Brushes.White, FontSize = 12, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            : null
    };

    /// <summary>A selection card: a selected one has a teal edge, a tinted fill and a checked mark.</summary>
    private Button SelectionCard(FrameworkElement body, bool selected, string name, string automationId, string title, string help, string tip)
    {
        var card = new Button
        {
            Content = body,
            Style = (Style)FindResource("DesignerCard"),
            // The selected edge is a pixel wider; the padding gives it back so the content does not move.
            Padding = selected ? new Thickness(12, 8, 12, 8) : new Thickness(13, 9, 13, 9),
            Margin = new Thickness(0, 0, 10, 0),
            BorderBrush = selected ? Teal : (Brush)FindResource("Line"),
            BorderThickness = new Thickness(selected ? 2 : 1),
            Background = selected ? SelectedFill : Brushes.White,
            Cursor = selected ? System.Windows.Input.Cursors.Arrow : System.Windows.Input.Cursors.Hand,
            Name = name,
            ToolTip = tip
        };
        AutomationProperties.SetAutomationId(card, automationId);
        AutomationProperties.SetName(card, title);
        AutomationProperties.SetHelpText(card, help);
        return card;
    }

    private Button ArchitectureCard(LabArchitecture item, bool selected, string builds)
    {
        var top = new DockPanel();
        var mark = SelectionMark(selected, withHelp: true);
        DockPanel.SetDock(mark, Dock.Right);
        top.Children.Add(mark);
        var title = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(new TextBlock { Text = item.Title, FontWeight = FontWeights.SemiBold, FontSize = 15 });
        if (item.Id == LabPresets.Standard) title.Children.Add(Pill("Recommended", StepBadge, TealInk));
        top.Children.Add(title);
        var body = new StackPanel();
        body.Children.Add(top);
        var detail = item.Id switch
        {
            LabPresets.SingleTier => "Online root · No Active Directory",
            LabPresets.Ceremony => "Offline root only · Rehearsal",
            LabPresets.Standard => "Offline root · Enterprise issuer",
            _ => "Offline root · Hardware keys"
        };
        var description = Muted(detail, 12.5);
        description.Margin = new Thickness(0, 4, 0, 0);
        body.Children.Add(description);
        return SelectionCard(body, selected, "Architecture_" + item.Id.Replace('-', '_'), "Architecture-" + item.Id, item.Title,
            (selected ? "Selected · " : "") + builds, item.Summary + " " + item.Teaches);
    }

    private Button CryptoCard(LabCryptoFamily family, bool selected, string key, string? role = null)
    {
        var (tag, needs) = CryptoFacts(family.Id);
        var top = new DockPanel();
        var mark = SelectionMark(selected, withHelp: true);
        DockPanel.SetDock(mark, Dock.Right);
        top.Children.Add(mark);
        var title = new WrapPanel();
        title.Children.Add(new TextBlock { Text = family.Title, FontWeight = FontWeights.SemiBold, FontSize = 16, VerticalAlignment = VerticalAlignment.Center });
        title.Children.Add(Pill(tag, family.Id == "pqc" ? StepBadge : PendingFill, family.Id == "pqc" ? TealInk : PendingInk));
        if (role is not null)
            title.Children.Add(Pill(role, StepBadge, TealInk));
        top.Children.Add(title);

        var line = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Margin = new Thickness(0, 6, 0, 0) };
        line.Inlines.Add(new Run(key) { FontWeight = FontWeights.SemiBold, Foreground = selected ? TealInk : (Brush)FindResource("Muted") });
        line.Inlines.Add(new Run(" · " + needs) { Foreground = (Brush)FindResource("Muted") });

        var body = new StackPanel();
        body.Children.Add(top);
        body.Children.Add(line);
        var place = role == "Primary" || (selected && role is null) ? "Selected · " : role == "Also" ? "Also · " : "";
        return SelectionCard(body, selected, "Crypto_" + family.Id, "Crypto-" + family.Id, family.Title,
            place + key + " · " + needs, family.Summary);
    }

    /// <summary>The one line the key family needs said: ML-DSA is here to learn on, not a production recommendation.</summary>
    private TextBlock? CryptoNote(string? crypto)
    {
        if (crypto is not null and not "pqc")
            return null;
        var note = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(2, 6, 0, 0) };
        AutomationProperties.SetAutomationId(note, "CryptoNote");
        if (crypto is null)
        {
            note.Text = "Choose a key family. The lab scripts install ML-DSA, ECDSA or RSA keys.";
            note.Foreground = (Brush)FindResource("BannerInk");
            return note;
        }

        note.Text = "ML-DSA is a recommended starting point for learning, not a production recommendation.";
        note.FontStyle = FontStyles.Italic;
        note.Foreground = (Brush)FindResource("Muted");
        return note;
    }

    /// <summary>The optional capabilities in their groups, each saying why it is on or off.</summary>
    private FrameworkElement CapabilityPanel(IReadOnlyDictionary<string, string> answers, DesignerChange change)
    {
        var catalog = _workspace.Catalog;
        var architecture = LabDesigner.Architecture(answers);
        var panel = new StackPanel();
        AutomationProperties.SetAutomationId(panel, "Capabilities");
        Button? reset = null;
        var useCases = LabAdvisor.Chosen(answers).Count > 0;
        if ((architecture != LabPresets.Custom || useCases) && LabDesigner.Choices(answers).Count > 0)
        {
            reset = new Button
            {
                Content = useCases ? "Use the recommendations" : "Use " + LabDesigner.Title(architecture) + "'s recommendations",
                Style = Chip("ChipButtonMuted"),
                Padding = new Thickness(10, 3, 10, 3),
                Name = "UseRecommendations",
                ToolTip = "Clears the capabilities you turned on or off by hand."
            };
            AutomationProperties.SetAutomationId(reset, "UseRecommendations");
            reset.Click += (_, _) => change(reset.Name, before => LabDesigner.UseRecommendations(catalog, before));
        }

        panel.Children.Add(SectionHeading("Capabilities and exercises", "Optional parts of the lab. Each adds machines, script lines or guide steps.", reset, first: true));
        foreach (var group in LabDesigner.Status(catalog, answers)
            .Where(s => s.Capability.Id != LabDesigner.HsmSimulator || s.On || !LabHierarchies.AnyMlDsa(answers) || LabHierarchies.All(answers).Any(h => !h.IsMlDsa))
            .GroupBy(s => s.Capability.Group))
        {
            var rows = new StackPanel { Margin = new Thickness(12, 4, 0, 8) };
            foreach (var status in group)
                rows.Children.Add(CapabilityRow(status, on => change("Capability_" + status.Capability.Id.Replace('-', '_'),
                    before => LabDesigner.SetCapability(catalog, before, status.Capability.Id, on))));
            var active = group.Count(s => s.On);
            var section = new Expander
            {
                Header = new TextBlock { Text = $"{group.Key}    ·    {active} of {group.Count()} enabled",
                    FontWeight = FontWeights.SemiBold, FontSize = 13, Margin = new Thickness(4, 6, 0, 6) },
                Content = rows,
                IsExpanded = _openCapabilityGroups.Contains(group.Key)
            };
            AutomationProperties.SetAutomationId(section, "CapabilityGroup-" + group.Key);
            section.Expanded += (_, _) => _openCapabilityGroups.Add(group.Key);
            section.Collapsed += (_, _) => _openCapabilityGroups.Remove(group.Key);
            panel.Children.Add(new Border { Child = section, BorderBrush = (Brush)FindResource("Line"),
                BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(4) });
        }
        return panel;
    }

    private Border CapabilityRow(CapabilityStatus status, Action<bool> set)
    {
        var id = status.Capability.Id;
        var locked = status.State is CapabilityState.Unavailable or CapabilityState.Required;
        var box = new CheckBox
        {
            Content = new TextBlock { Text = status.Capability.Title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap },
            IsChecked = status.On,
            IsEnabled = !locked,
            Name = "Capability_" + id.Replace('-', '_'),
            ToolTip = status.Capability.Adds
        };
        AutomationProperties.SetAutomationId(box, "Capability-" + id);
        AutomationProperties.SetName(box, status.Capability.Title);
        AutomationProperties.SetHelpText(box, status.Label);
        // Checked and Unchecked, not Click: keyboard, mouse and UI Automation all raise them.
        box.Checked += (_, _) => set(true);
        box.Unchecked += (_, _) => set(false);

        var stack = new StackPanel();
        stack.Children.Add(box);
        if (status.State != CapabilityState.Off)
        {
            var state = new TextBlock
            {
                Text = status.Label,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 11.5,
                Margin = new Thickness(21, 2, 0, 0),
                FontWeight = status.State == CapabilityState.Selected ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = status.State switch
                {
                    CapabilityState.Declined => DeclinedInk,
                    CapabilityState.Unavailable => PendingInk,
                    _ => TealInk
                }
            };
            AutomationProperties.SetAutomationId(state, "CapabilityState-" + id);
            stack.Children.Add(state);
        }

        stack.Children.Add(new TextBlock
        {
            Text = status.Capability.Adds,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11.5,
            Foreground = (Brush)FindResource("Muted"),
            Margin = new Thickness(21, 2, 0, 0)
        });

        return new Border
        {
            Background = status.State switch
            {
                CapabilityState.Unavailable => CommandFill,
                CapabilityState.Declined => DeclinedFill,
                _ when status.On => SelectedFill,
                _ => Brushes.White
            },
            BorderBrush = status.On ? LineDone : (Brush)FindResource("Line"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 7, 10, 7),
            Margin = new Thickness(0, 0, 0, 6),
            Child = stack
        };
    }

    private static Border Pill(string text, Brush fill, Brush ink)
    {
        var label = new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = ink };
        var pill = new Border
        {
            Background = fill,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8, 2, 8, 2),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = label
        };
        AutomationProperties.SetName(pill, text);
        AutomationProperties.SetName(label, text);
        return pill;
    }

    /// <summary>
    /// The hierarchies a design builds, when there is more than one. One hierarchy stays the key line alone.
    /// </summary>
    private Border? HierarchyCallout(IReadOnlyDictionary<string, string> answers, string automationId)
    {
        var all = LabHierarchies.All(answers);
        if (all.Count < 2)
            return null;

        var body = new StackPanel();
        var heading = new TextBlock
        {
            Text = all.Count + " PKI hierarchies",
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = TealInk
        };
        // A Border has no automation peer, so the count and the CA names live on text the screen reader can find.
        AutomationProperties.SetAutomationId(heading, automationId);
        body.Children.Add(heading);
        var pills = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
        foreach (var hierarchy in all)
        {
            var primary = hierarchy.IsPrimary;
            var pill = Pill(primary ? hierarchy.FamilyTitle + " · primary" : hierarchy.FamilyTitle,
                primary ? Teal : Brushes.White, primary ? Brushes.White : TealInk);
            pill.Margin = new Thickness(0, 4, 8, 0);
            if (!primary)
            {
                pill.BorderBrush = LineDone;
                pill.BorderThickness = new Thickness(1);
            }

            pills.Children.Add(pill);
        }

        body.Children.Add(pills);
        var where = string.Join(". ", all.Select(item =>
            item.FamilyTitle + (item.IsPrimary ? " primary" : "") + " on " + item.RootHost + " and " + item.IssuingHost)) + ".";
        var caption = Muted(where, 12);
        caption.Margin = new Thickness(0, 4, 0, 0);
        AutomationProperties.SetAutomationId(caption, automationId + "Cas");
        body.Children.Add(caption);

        return new Border
        {
            Background = SelectedFill,
            BorderBrush = LineDone,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 8, 0, 2),
            Child = body
        };
    }

    /// <summary>
    /// The bar under the choices: the lab in one line, what it builds, the capabilities it includes as tags, Customize
    /// lab to change them, and Continue. Machine names and the steps themselves are on the next screens.
    /// </summary>
    private void RenderDesignerSummary(IReadOnlyDictionary<string, string> answers, DesignerChange change)
    {
        var host = DesignerSummaryHost;
        host.Children.Clear();
        DesignerActions.Children.Clear();
        var catalog = _workspace.Catalog;
        var architecture = LabDesigner.Architecture(answers);

        var headline = new WrapPanel();
        var title = new TextBlock { Text = LabDesigner.Title(architecture), FontSize = 18, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Bottom };
        AutomationProperties.SetAutomationId(title, "SummaryArchitecture");
        headline.Children.Add(title);
        var key = DesignAnswers.LabKeyAlgorithm(answers);
        var os = answers.TryGetValue(DesignAnswers.QuestionOsVersion, out var version) ? "Windows Server " + version : "Windows Server";
        var keyLine = new TextBlock
        {
            Text = (key ?? "No key family yet") + " · " + os,
            FontSize = 14,
            Margin = new Thickness(12, 0, 0, 2),
            VerticalAlignment = VerticalAlignment.Bottom,
            Foreground = TealInk
        };
        AutomationProperties.SetAutomationId(keyLine, "SummaryKey");
        headline.Children.Add(keyLine);

        var paths = LabHierarchies.All(answers);
        if (paths.Count > 1)
        {
            var count = Muted($"  ·  {paths.Count} PKI hierarchies", 13);
            AutomationProperties.SetAutomationId(count, "SummaryHierarchies");
            count.VerticalAlignment = VerticalAlignment.Center;
            count.ToolTip = string.Join(" · ", paths.Select(p => p.FamilyTitle + (p.IsPrimary ? " primary" : "") + " on " + p.RootHost + " and " + p.IssuingHost));
            AutomationProperties.SetHelpText(count, (string)count.ToolTip);
            headline.Children.Add(count);
        }
        var planned = PlanFor(answers);
        var names = string.Join(", ", planned.Machines.ToBuild.Select(machine => machine.Name));
        var facts = new WrapPanel { Margin = new Thickness(0, 3, 0, 0) };
        var machines = Muted(Builds(answers), 13);
        machines.ToolTip = names;
        AutomationProperties.SetAutomationId(machines, "SummaryMachines");
        AutomationProperties.SetHelpText(machines, names);
        facts.Children.Add(machines);
        var stepLine = Muted(" · " + StorageSummary(answers) + " · " + planned.Steps + " guided steps", 12.5);
        AutomationProperties.SetAutomationId(stepLine, "SummarySteps");
        facts.Children.Add(stepLine);

        var problems = LabSetup.Problems(answers, KeysFor(answers, true));
        FitPlan();
        if (_setupPage is { } page)
        {
            RenderPlanPanel(answers, planned);
            SetupFooter(page, answers, change, problems, facts, planned);
            return;
        }
        var go = new Button
        {
            Content = "Continue  ›",
            Style = Chip("ChipButtonPrimary"),
            FontSize = 15,
            Padding = new Thickness(28, 9, 28, 9),
            VerticalAlignment = VerticalAlignment.Center,
            IsEnabled = problems.Count == 0,
            ToolTip = "Name the lab, then review the machines, names, Windows version and network. Nothing runs until you run it."
        };
        AutomationProperties.SetAutomationId(go, "DesignerContinue");
        go.Click += (_, _) => DesignerContinue();

        var top = new DockPanel();
        DockPanel.SetDock(go, Dock.Right);
        top.Children.Add(go);
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(headline);
        left.Children.Add(facts);
        top.Children.Add(left);
        DesignerActions.Children.Add(top);

        foreach (var problem in problems)
        {
            var text = new TextBlock { Text = problem.Text, TextWrapping = TextWrapping.Wrap, Style = (Style)FindResource("ErrorText"), Margin = new Thickness(0, 6, 0, 0) };
            AutomationProperties.SetAutomationId(text, "SummaryProblem");
            host.Children.Add(text);
        }


        var customize = new Button
        {
            Content = _customizeOpen ? "Hide options  ▴" : "Customize lab  ▾",
            Style = Chip(_customizeOpen ? "ChipButtonPrimary" : "ChipButtonMuted"),
            Padding = new Thickness(12, 4, 12, 4),
            VerticalAlignment = VerticalAlignment.Center,
            Name = "CustomizeLab",
            ToolTip = "Turn optional capabilities and exercises on or off."
        };
        AutomationProperties.SetAutomationId(customize, "CustomizeLab");
        customize.Click += (_, _) =>
        {
            _customizeOpen = !_customizeOpen;
            _designerFocus = customize.Name;
            RenderStartDesigner();
        };

        DockPanel.SetDock(customize, Dock.Right);
        customize.Margin = new Thickness(8, 0, 8, 0);
        top.Children.Insert(1, customize);

        if (_customizeOpen)
        {
            var includes = new WrapPanel();
            foreach (var status in LabDesigner.Status(catalog, answers).Where(s => s.On || s.State == CapabilityState.Declined))
                includes.Children.Add(CapabilityTag(status));
            host.Children.Add(includes);
            host.Children.Add(BuildReadinessStrip(answers, RenderStartDesigner, compact: true, automationPrefix: "DesignerReadiness"));
            var panel = CapabilityPanel(answers, change);
            panel.Margin = new Thickness(0, 14, 0, 0);
            host.Children.Add(panel);

            if (LabDesigner.Has(LabDesigner.PkiAlerts, answers))
                host.Children.Add(BuildAlertDeliveryStrip(answers, change));
        }
    }

    /// <summary>Compact alert-delivery selector shown under Customize lab whenever PKI alerts are enabled.</summary>
    private Border BuildAlertDeliveryStrip(
        IReadOnlyDictionary<string, string> answers,
        DesignerChange change)
    {
        var current = LabPkiAlerts.Option(answers);
        var wrap = new WrapPanel { Margin = new Thickness(0, 6, 0, 4) };
        foreach (var opt in LabPkiAlerts.AllOptions)
        {
            var selected = opt.Id == current.Id;
            var btn = new Button
            {
                Content = opt.Title,
                Style = Chip(selected ? "ChipButtonPrimary" : "ChipButtonMuted"),
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(0, 0, 6, 4),
                ToolTip = opt.Summary + "\nNetwork: " + opt.NetworkPrerequisite + "\nAuth: " + opt.AuthPrerequisite
            };
            AutomationProperties.SetAutomationId(btn, "AlertDelivery-" + opt.Id);
            btn.Click += (_, _) =>
            {
                change("AlertDelivery-" + opt.Id, currentAnswers => new Dictionary<string, string>(currentAnswers, StringComparer.Ordinal)
                {
                    [LabPkiAlerts.QuestionDelivery] = opt.Id
                });
            };
            wrap.Children.Add(btn);
        }

        var detail = new TextBlock
        {
            Text = $"{current.Badge} · {current.SecurityTradeoff} ({current.NetworkPrerequisite})",
            FontSize = 11.5,
            Foreground = current.NeedsCaDirectEgress ? Freeze("#991B1B") : (Brush)FindResource("Muted"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0)
        };

        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = "PKI alert delivery architecture",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold
        });
        stack.Children.Add(wrap);
        stack.Children.Add(detail);

        return new Border
        {
            Background = Freeze("#F8FAFC"),
            BorderBrush = (Brush)FindResource("Line"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 10, 0, 0),
            Child = stack
        };
    }

    /// <summary>A capability in the summary: teal when on, amber and struck through when the person turned a recommendation off.</summary>
    private Border CapabilityTag(CapabilityStatus status)
    {
        var declined = status.State == CapabilityState.Declined;
        var text = new TextBlock
        {
            Text = status.Capability.Title,
            FontSize = 12,
            Foreground = declined ? DeclinedInk : TealInk,
            TextDecorations = declined ? TextDecorations.Strikethrough : null
        };
        AutomationProperties.SetAutomationId(text, "Tag-" + status.Capability.Id);
        AutomationProperties.SetHelpText(text, status.Label);
        return new Border
        {
            Background = declined ? DeclinedFill : StepBadge,
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(9, 2, 9, 3),
            Margin = new Thickness(0, 2, 6, 2),
            ToolTip = status.Label,
            Child = text
        };
    }

    private void DesignerContinue()
    {
        if (_startDesign is null)
            return;
        var architecture = LabDesigner.Architecture(_startDesign);
        var scenario = LabScenarios.Of(_startDesign);
        // A ready-made lab names the lab; otherwise the architecture does.
        var title = scenario?.ShortTitle ?? LabDesigner.Title(architecture);
        _pendingDesign = new Dictionary<string, string>(_startDesign, StringComparer.Ordinal);
        ChosenPresetTitle.Text = scenario?.Title ?? title + " lab";
        var machines = LabInventory.Plan(_startDesign, design: KeysFor(_startDesign, true)).ToBuild.Select(machine => machine.Name);
        var forUseCases = LabAdvisor.Chosen(_startDesign) is { Count: > 0 } chosen ? "For " + LabAdvisor.Titles(chosen) + ". " : "";
        ChosenPresetSummary.Text = forUseCases + LabDesigner.Describe(_workspace.Catalog, _startDesign) + ". " + LabDesigner.ArchitectureInfo(architecture).Teaches
            + " Machines: " + string.Join(", ", machines) + ".";
        if (_nameIsDefault)
            ApplySuggestedLabName(title);
        ShowName();
    }

    /// <summary>Puts keyboard focus back on the control the change came from, after the designer is drawn again.</summary>
    private void RestoreDesignerFocus(DependencyObject host)
    {
        if (_designerFocus is not { } name)
            return;
        _designerFocus = null;
        if (FindNamed(host, name) is UIElement element)
            element.Focus();
    }

    private static FrameworkElement? FindNamed(DependencyObject node, string name)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
        {
            if (child is FrameworkElement element && element.Name == name)
                return element;
            if (FindNamed(child, name) is { } found)
                return found;
        }

        return null;
    }

    /// <summary>
    /// The Lab design card above CA design: the design in one line, and the designer itself when opened. A change here
    /// goes on screen like any other answer; finishing a section saves it.
    /// </summary>
    private void RenderDesignCard(IReadOnlyDictionary<string, string> answers)
    {
        var card = new StackPanel();
        var border = new Border
        {
            Background = Brushes.White,
            BorderBrush = (Brush)FindResource("Line"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 10, 14, 12),
            Child = card
        };
        AutomationProperties.SetAutomationId(border, "LabDesignCard");
        QuestionsHost.Children.Add(border);

        var toggle = new Button
        {
            Content = _designerOpen ? "Done" : "Change lab design",
            Style = Chip(_designerOpen ? "ChipButtonPrimary" : "ChipButtonMuted"),
            VerticalAlignment = VerticalAlignment.Top,
            Name = "LabDesignToggle"
        };
        DockPanel.SetDock(toggle, Dock.Right);
        AutomationProperties.SetAutomationId(toggle, "LabDesignToggle");
        toggle.Click += (_, _) =>
        {
            _designerOpen = !_designerOpen;
            _designerFocus = toggle.Name;
            RenderQuestions();
            RestoreDesignerFocus(QuestionsHost);
        };
        var heading = new StackPanel();
        heading.Children.Add(new TextBlock { Text = "Lab design", FontWeight = FontWeights.SemiBold, FontSize = 15 });
        var summary = new TextBlock { Text = LabDesigner.Describe(_workspace.Catalog, answers), TextWrapping = TextWrapping.Wrap, Foreground = TealInk };
        AutomationProperties.SetAutomationId(summary, "LabDesignSummary");
        heading.Children.Add(summary);
        if (LabAdvisor.Chosen(answers) is { Count: > 0 } chosen)
        {
            var useCases = Muted("Recommended for " + LabAdvisor.Titles(chosen) + ".", 12.5);
            useCases.TextWrapping = TextWrapping.Wrap;
            AutomationProperties.SetAutomationId(useCases, "LabDesignUseCases");
            heading.Children.Add(useCases);
            if (LabAdvisor.Deviations(answers) is { Count: > 0 } deviations)
            {
                var differs = new TextBlock
                {
                    Text = "Changed from the recommendation: " + string.Join(" ", deviations.Select(item => item.Text)),
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 12.5,
                    Foreground = DeclinedInk
                };
                AutomationProperties.SetAutomationId(differs, "LabDesignDeviations");
                heading.Children.Add(differs);
            }
        }
        var top = new DockPanel();
        top.Children.Add(toggle);
        top.Children.Add(heading);
        card.Children.Add(top);

        if (_designerOpen)
        {
            var change = Changer(AnswersOnScreen, applied =>
            {
                RenderQuestions(applied);
                // The hierarchy, the revocation, the layout and Tier 0 change the steps, as a change by hand does.
                RefitKeepingCurrent();
                WriteDesignIntro();
                QueueDirtyCheck();
                RestoreDesignerFocus(QuestionsHost);
                StatusText.Text = "The lab design is on screen. Finish a section to save it.";
            });
            var choices = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
            BuildChoices(choices, answers, change);
            var capabilities = CapabilityPanel(answers, change);
            capabilities.Margin = new Thickness(0, 20, 0, 0);
            choices.Children.Add(capabilities);
            card.Children.Add(choices);
        }

        var changed = LabPresets.Changed(_workspace.Catalog, answers);
        if (changed.Count > 0)
        {
            var preset = answers[LabPresets.Question];
            var sets = LabPresets.Sets(_workspace.Catalog, preset);
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 4), FontSize = 12 };
            text.Inlines.Add(new System.Windows.Documents.Run("Changed from " + LabDesigner.Title(preset) + ": ") { FontWeight = FontWeights.SemiBold });
            text.Inlines.Add(new System.Windows.Documents.Run(string.Join("; ", changed.Select(item =>
                ShortPrompt(item) + " is " + OptionLabel(item, answers[item.Id]) + ", not " + OptionLabel(item, sets[item.Id])))));
            AutomationProperties.SetAutomationId(text, "PresetChanged");
            card.Children.Add(text);
        }

        _assuranceHost = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        card.Children.Add(_assuranceHost);
    }
}
