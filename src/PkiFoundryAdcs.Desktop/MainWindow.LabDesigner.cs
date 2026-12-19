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
        var change = Changer(() => _startDesign!, applied =>
        {
            _startDesign = applied;
            RenderStartDesigner();
        });
        DesignerHost.Children.Clear();
        RenderDesignerIntro(_startDesign);
        BuildChoices(DesignerHost, _startDesign, change);
        RenderDesignerSummary(_startDesign, change);
        RestoreDesignerFocus(LabsPanel);
    }

    /// <summary>The two primary choices: the architecture as cards with their hierarchy drawn, then the key family.</summary>
    private void BuildChoices(Panel host, IReadOnlyDictionary<string, string> answers, DesignerChange change)
    {
        var catalog = _workspace.Catalog;
        var architecture = LabDesigner.Architecture(answers);
        var custom = architecture == LabPresets.Custom;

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
        host.Children.Add(SectionHeading("Architecture", "The CA hierarchy, and the defaults that come with it.", customButton, first: true));

        var cards = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, -12, 0) };
        AutomationProperties.SetAutomationId(cards, "ArchitectureCards");
        foreach (var item in LabDesigner.Architectures.Where(item => item.Available && item.Id != LabPresets.Custom))
        {
            var card = ArchitectureCard(item, item.Id == architecture, Builds(LabDesigner.ChooseArchitecture(catalog, answers, item.Id)));
            if (item.Id != architecture)
                card.Click += (_, _) => change(card.Name, before => LabDesigner.ChooseArchitecture(catalog, before, item.Id));
            cards.Children.Add(card);
        }

        host.Children.Add(cards);
        if (custom)
        {
            var note = Muted(LabDesigner.ArchitectureInfo(LabPresets.Custom).Summary, 12);
            note.Margin = new Thickness(2, 8, 0, 0);
            AutomationProperties.SetAutomationId(note, "ArchitectureTeaches");
            host.Children.Add(note);
        }

        var crypto = LabDesigner.Crypto(answers);
        var parallelOn = LabHierarchies.ControlOn(answers);
        var blocked = LabHierarchies.ParallelBlocked(answers);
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
        var hint = parallelOn
            ? "The checked card is the primary. Select the others to build beside it."
            : "The key family every CA in the lab uses.";
        host.Children.Add(SectionHeading("Cryptography", hint, parallelButton, first: false));
        var families = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, -12, 0) };
        foreach (var family in LabDesigner.CryptoFamilies)
        {
            var primary = family.Id == crypto;
            var extra = extras.Contains(family.Id);
            var card = CryptoCard(family, primary || extra, KeyFor(answers, family.Id), parallelOn ? (primary ? "Primary" : extra ? "Also" : null) : null);
            if (parallelOn && !primary)
            {
                card.Cursor = System.Windows.Input.Cursors.Hand;
                card.Click += (_, _) => change(card.Name, before => LabDesigner.ToggleParallel(catalog, before, family.Id));
            }
            else if (!primary)
                card.Click += (_, _) => change(card.Name, before => LabDesigner.ChooseCrypto(catalog, before, family.Id));
            families.Children.Add(card);
        }

        host.Children.Add(families);
        if (blocked is { } why)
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

        // Key protection: software, a later classical bind, or a key minted in hardware.
        var kspCanonical = LabKeyStorage.CanonicalMode(LabKeyStorage.Choice(answers));
        if (kspCanonical == LabKeyStorage.Native)
            kspCanonical = LabKeyStorage.Custom;
        host.Children.Add(SectionHeading("Key protection", "How CA private keys are protected, and whether RSA uses a legacy CSP or a KSP.", null, first: false));
        var api = LabKeyStorage.Api(answers);
        var hasRsa = LabKeyStorage.HasRsa(answers);
        var apiCards = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, -10, 8) };
        AutomationProperties.SetAutomationId(apiCards, "CryptoApiCards");
        var kspCard = EnvironmentChoiceCard(
            "KSP / CNG",
            "Default",
            "CAPI2. Required for ECDSA and ML-DSA. RSA can use it too.",
            api == LabKeyStorage.KspApi,
            "CryptoApi_ksp",
            "CryptoApi-ksp",
            "Key storage providers. ML-DSA CA keys cannot use a legacy CSP.");
        var cspCard = EnvironmentChoiceCard(
            "CSP / CAPI",
            hasRsa ? "RSA only" : null,
            hasRsa ? "Legacy CryptoAPI. Applies to RSA CAs. ECDSA and ML-DSA stay on a KSP." : "This lab has no RSA CA. ECDSA and ML-DSA require CNG.",
            api == LabKeyStorage.CspApi,
            "CryptoApi_csp",
            "CryptoApi-csp",
            "Legacy cryptographic service providers. Windows CA keys for ECDSA and ML-DSA are CNG.");
        cspCard.IsEnabled = hasRsa;
        if (api != LabKeyStorage.KspApi)
            kspCard.Click += (_, _) => change(kspCard.Name, before => LabDesigner.ApplyAnswer(catalog, before, LabKeyStorage.QuestionApi, LabKeyStorage.KspApi));
        if (hasRsa && api != LabKeyStorage.CspApi)
            cspCard.Click += (_, _) => change(cspCard.Name, before =>
            {
                var next = LabDesigner.ApplyAnswer(catalog, before, LabKeyStorage.QuestionApi, LabKeyStorage.CspApi);
                return next.ContainsKey(LabKeyStorage.QuestionCspName)
                    ? next
                    : LabDesigner.ApplyAnswer(catalog, next, LabKeyStorage.QuestionCspName, LabKeyStorage.DefaultRsaCsp);
            });
        apiCards.Children.Add(kspCard);
        apiCards.Children.Add(cspCard);
        host.Children.Add(apiCards);
        if (api == LabKeyStorage.CspApi)
            host.Children.Add(ProviderPicker(catalog, answers, change, "DesignerCspCatalog", LabKeyStorage.QuestionCspName, "RSA CSP (CAPI). ECDSA and ML-DSA stay on a KSP.", LabKeyStorage.RsaCspChoices()));
        var kspCards = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, -10, 0) };
        AutomationProperties.SetAutomationId(kspCards, "KeyProtectionCards");
        var kspOptions = new (string Id, string Title, string? Badge, string Summary, string Tip)[]
        {
            (LabKeyStorage.Software, "Pure Software",
                architecture != LabPresets.Hardened ? "Default" : null,
                "Software KSP. Online issuing CAs take a -10 point deduction.",
                LabKeyStorage.ModeInfo(LabKeyStorage.Software).TechnicalReality),
            (LabKeyStorage.QuasiHardware, "Quasi-Hardware",
                architecture == LabPresets.Hardened ? "Recommended" : "Ceremony",
                "Classical bind after a software archive. ML-DSA stays in software.",
                LabKeyStorage.ModeInfo(LabKeyStorage.QuasiHardware).TechnicalReality),
            (LabKeyStorage.Custom, "Pure Hardware",
                "Minted",
                "Generated in an HSM, vTPM, smart card, or YubiKey. Binding a software key is quasi-hardware.",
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
                card.Click += (_, _) => change(card.Name, before => LabDesigner.ApplyAnswer(catalog, before, LabKeyStorage.Question, item.Id));
            kspCards.Children.Add(card);
        }
        host.Children.Add(kspCards);

        if (kspCanonical == LabKeyStorage.Custom)
        {
            var kspNameBox = new TextBox
            {
                Text = answers.TryGetValue(LabKeyStorage.QuestionName, out var existingKspName) ? existingKspName : "",
                MinWidth = 280,
                MaxWidth = 420,
                HorizontalAlignment = HorizontalAlignment.Left,
                FontSize = 12,
                ToolTip = "Type the exact provider name shown by certutil -csplist on each CA. The confirm step checks that name before the CA is installed."
            };
            var known = CspKspCatalog.CurrentHsmKsps();
            if (known.Count > 0)
            {
                var picker = new ComboBox
                {
                    MinWidth = 280,
                    MaxWidth = 520,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(2, 6, 0, 0),
                    ToolTip = "Provider catalog " + CspKspCatalog.Version + ". The name must match certutil -csplist on each CA."
                };
                AutomationProperties.SetAutomationId(picker, "DesignerKspCatalog");
                picker.Items.Add("Catalog " + CspKspCatalog.Version + " - choose a current HSM KSP");
                foreach (var provider in known)
                    picker.Items.Add(provider.Name);
                var named = answers.TryGetValue(LabKeyStorage.QuestionName, out var chosenName) ? chosenName : "";
                var match = known.ToList().FindIndex(item => string.Equals(item.Name, named, StringComparison.OrdinalIgnoreCase));
                picker.SelectedIndex = match >= 0 ? match + 1 : 0;
                picker.SelectionChanged += (_, _) =>
                {
                    if (picker.SelectedItem is not string selected || selected.StartsWith("Catalog ", StringComparison.Ordinal))
                        return;
                    kspNameBox.Text = selected;
                    change("DesignerKspCatalog", before => LabDesigner.ApplyAnswer(catalog, before, LabKeyStorage.QuestionName, selected));
                };
                host.Children.Add(picker);
            }
            var kspNamePanel = new DockPanel { Margin = new Thickness(2, 5, 0, 0) };
            var lbl = new TextBlock
            {
                Text = "KSP name for these CAs, including ML-DSA (certutil -csplist):",
                FontSize = 11.5,
                Foreground = (Brush)FindResource("Muted"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            DockPanel.SetDock(lbl, Dock.Left);
            kspNamePanel.Children.Add(lbl);
            AutomationProperties.SetAutomationId(kspNameBox, "DesignerCustomKspName");
            kspNameBox.LostFocus += (_, _) =>
            {
                var typed = kspNameBox.Text.Trim();
                var prev = answers.TryGetValue(LabKeyStorage.QuestionName, out var old) ? old : "";
                if (!string.Equals(typed, prev, StringComparison.Ordinal))
                    change("DesignerCustomKspName", before => LabDesigner.ApplyAnswer(catalog, before, LabKeyStorage.QuestionName, typed));
            };
            kspNamePanel.Children.Add(kspNameBox);
            host.Children.Add(kspNamePanel);
        }
        else if (LabKeyStorage.IsQuasiHardware(answers) && LabHierarchies.All(answers).Any(item => item.IsMlDsa) && LabHierarchies.First(answers) is { IsMlDsa: false })
        {
            var note = Muted("The ML-DSA hierarchy stays on Microsoft Software Key Storage Provider (TPM/PIV hardware KSPs support RSA and ECDSA only). Classical hierarchies use Quasi-Hardware key protection.", 11.5);
            note.Margin = new Thickness(2, 4, 0, 0);
            note.TextWrapping = TextWrapping.Wrap;
            AutomationProperties.SetAutomationId(note, "ParallelProviderNote");
            host.Children.Add(note);
        }

        // Hosting environment: shapes preparation and build guidance without changing PKI architecture decisions.
        var hosting = LabEnvironment.Hosting(answers);
        host.Children.Add(SectionHeading("Hosting environment", "Where the lab runs. Guides preparation and provisioning without changing your PKI architecture.", null, first: false));
        var hostingCards = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, -10, 0) };
        AutomationProperties.SetAutomationId(hostingCards, "HostingCards");
        foreach (var item in LabEnvironment.HostingOptions)
        {
            var selected = item.Id == hosting;
            var card = EnvironmentChoiceCard(
                item.Title,
                item.Id == LabEnvironment.HostingHyperV ? "Default" : null,
                item.Summary,
                selected,
                "Hosting_" + item.Id.Replace('-', '_'),
                "Hosting-" + item.Id,
                item.PrepFocus);
            if (!selected)
                card.Click += (_, _) => change(card.Name, before => LabEnvironment.ChooseHosting(catalog, before, item.Id));
            hostingCards.Children.Add(card);
        }

        host.Children.Add(hostingCards);

        // Connectivity & security posture: shapes media acquisition, patching, and isolation guidance.
        var connectivity = LabEnvironment.Connectivity(answers);
        host.Children.Add(SectionHeading("Connectivity & security posture", "How media is prepared and how isolated the lab stays. Offline Root CAs stay air-gapped in every mode.", null, first: false));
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
            connectivityCards.Children.Add(card);
        }

        host.Children.Add(connectivityCards);
        var boundaryNote = Muted(LabEnvironment.ConnectivityInfo(connectivity).OperationalBoundary, 11.5);
        boundaryNote.Margin = new Thickness(2, 4, 0, 0);
        boundaryNote.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetAutomationId(boundaryNote, "ConnectivityBoundaryNote");
        host.Children.Add(boundaryNote);
    }

    private FrameworkElement ProviderPicker(Catalog catalog, IReadOnlyDictionary<string, string> answers, DesignerChange change, string automationId, string questionId, string label, IReadOnlyList<string> choices)
    {
        var panel = new StackPanel { Margin = new Thickness(2, 0, 0, 6) };
        panel.Children.Add(new TextBlock { Text = label, FontSize = 11.5, Foreground = (Brush)FindResource("Muted") });
        var picker = new ComboBox
        {
            MinWidth = 280,
            MaxWidth = 520,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 4, 0, 0),
            ToolTip = "The confirm step runs certutil -csplist for this name on each CA that uses it."
        };
        AutomationProperties.SetAutomationId(picker, automationId);
        var current = answers.TryGetValue(questionId, out var chosen) ? chosen : "";
        picker.Items.Add("Choose a provider");
        foreach (var name in choices)
            picker.Items.Add(name);
        var match = choices.ToList().FindIndex(item => string.Equals(item, current, StringComparison.OrdinalIgnoreCase));
        picker.SelectedIndex = match >= 0 ? match + 1 : 0;
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedItem is not string selected || selected == "Choose a provider")
                return;
            change(automationId, before => LabDesigner.ApplyAnswer(catalog, before, questionId, selected));
        };
        panel.Children.Add(picker);
        return panel;
    }

    private Button EnvironmentChoiceCard(string title, string? badge, string summary, bool selected, string name, string automationId, string tip)
    {
        var top = new DockPanel();
        var mark = SelectionMark(selected);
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

    /// <summary>What a design builds, in a few words: the machines and the directory.</summary>
    /// <summary>How many steps the guide plans for a design that is not a lab yet.</summary>
    private int GuidedSteps(IReadOnlyDictionary<string, string> answers)
    {
        var preview = ProjectStore.Create("Preview", DateTimeOffset.Now);
        foreach (var (id, value) in answers)
            preview.Answers.Add(new Answer { QuestionId = id, Value = value, Provenance = "human", AnsweredAt = DateTimeOffset.Now });
        return JourneyPlanner.Plan(_workspace.Journeys, preview).Count;
    }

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
    private Border SelectionMark(bool selected) => new()
    {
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
        var mark = SelectionMark(selected);
        DockPanel.SetDock(mark, Dock.Right);
        top.Children.Add(mark);
        top.Children.Add(HierarchyDiagram(item));

        var title = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 2) };
        title.Children.Add(new TextBlock { Text = item.Title, FontWeight = FontWeights.SemiBold, FontSize = 15, VerticalAlignment = VerticalAlignment.Center });
        if (item.Id == LabPresets.Standard)
            title.Children.Add(Pill("Recommended", StepBadge, TealInk));

        var body = new StackPanel();
        body.Children.Add(top);
        body.Children.Add(title);
        body.Children.Add(new TextBlock { Text = item.Summary, TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = (Brush)FindResource("Muted") });
        body.Children.Add(new TextBlock
        {
            Text = builds,
            FontSize = 11.5,
            Margin = new Thickness(0, 4, 0, 0),
            Foreground = selected ? TealInk : PendingInk,
            FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal
        });
        return SelectionCard(body, selected, "Architecture_" + item.Id.Replace('-', '_'), "Architecture-" + item.Id, item.Title,
            (selected ? "Selected · " : "") + builds, item.Teaches);
    }

    private Button CryptoCard(LabCryptoFamily family, bool selected, string key, string? role = null)
    {
        var (tag, needs) = CryptoFacts(family.Id);
        var top = new DockPanel();
        var mark = SelectionMark(selected);
        DockPanel.SetDock(mark, Dock.Right);
        top.Children.Add(mark);
        var title = new StackPanel { Orientation = Orientation.Horizontal };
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

    /// <summary>The hierarchy as small boxes on one line, from the root to the CA that issues.</summary>
    private FrameworkElement HierarchyDiagram(LabArchitecture item)
    {
        var diagram = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        for (var index = 0; index < item.Levels.Count; index++)
        {
            if (index > 0)
                diagram.Children.Add(new System.Windows.Shapes.Rectangle { Width = 12, Height = 2, Fill = LineDone, VerticalAlignment = VerticalAlignment.Center });
            foreach (var name in item.Levels[index])
            {
                diagram.Children.Add(new Border
                {
                    Background = StepBadge,
                    BorderBrush = LineDone,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(7, 2, 7, 2),
                    Child = new TextBlock { Text = name, FontSize = 11, Foreground = TealInk }
                });
            }
        }

        return diagram;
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
        // The design groups fill three columns, each group under the shortest one. The use cases get their own
        // full-width row of three, so a long group does not stretch the others.
        var groups = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, -12, 0) };
        var columns = Enumerable.Range(0, 3).Select(_ => new StackPanel { Margin = new Thickness(0, 0, 12, 0) }).ToList();
        var heights = new int[3];
        foreach (var column in columns)
            groups.Children.Add(column);
        Border Row(CapabilityStatus status) => CapabilityRow(status, on => change("Capability_" + status.Capability.Id.Replace('-', '_'),
            before => LabDesigner.SetCapability(catalog, before, status.Capability.Id, on)));
        TextBlock GroupHeading(string text, double top) => new()
        {
            Text = text.ToUpperInvariant(),
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("Muted"),
            Margin = new Thickness(2, top, 0, 4)
        };

        var statuses = LabDesigner.Status(catalog, answers);
        foreach (var group in statuses.Where(item => item.Capability.Group != LabDesigner.UseCaseGroup).GroupBy(item => item.Capability.Group))
        {
            var index = Array.IndexOf(heights, heights.Min());
            columns[index].Children.Add(GroupHeading(group.Key, heights[index] == 0 ? 0 : 8));
            foreach (var status in group)
                columns[index].Children.Add(Row(status));
            heights[index] += group.Count() + 1;
        }

        panel.Children.Add(groups);
        var useCaseRows = statuses.Where(item => item.Capability.Group == LabDesigner.UseCaseGroup).ToList();
        if (useCaseRows.Count > 0)
        {
            panel.Children.Add(GroupHeading(LabDesigner.UseCaseGroup, 8));
            var grid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, -12, 0) };
            foreach (var status in useCaseRows)
                grid.Children.Add(new ContentControl { Content = Row(status), Margin = new Thickness(0, 0, 12, 0) });
            panel.Children.Add(grid);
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

        var hierarchies = HierarchyCallout(answers, "SummaryHierarchies");
        var plan = LabInventory.Plan(answers);
        var names = string.Join(", ", plan.ToBuild.Select(machine => machine.Name));
        var facts = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0) };
        var machines = Muted(Builds(answers), 13);
        machines.ToolTip = names;
        AutomationProperties.SetAutomationId(machines, "SummaryMachines");
        AutomationProperties.SetHelpText(machines, names);
        facts.Children.Add(machines);
        var steps = GuidedSteps(answers);
        var stepLine = Muted(" · " + LabKeyStorage.ModeInfo(LabKeyStorage.Choice(answers)).ShortTitle
            + " · " + LabEnvironment.HostingInfo(LabEnvironment.Hosting(answers)).ShortTitle
            + " · " + LabEnvironment.ConnectivityInfo(LabEnvironment.Connectivity(answers)).ShortTitle
            + " · " + steps + " guided steps", 12.5);
        AutomationProperties.SetAutomationId(stepLine, "SummarySteps");
        facts.Children.Add(stepLine);

        var problems = LabDesigner.Problems(answers).ToList();
        if (LabDesigner.Crypto(answers) is null)
            problems.Add("Choose a key family.");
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
        if (hierarchies is not null)
            left.Children.Add(hierarchies);
        left.Children.Add(facts);
        top.Children.Add(left);
        host.Children.Add(top);

        foreach (var problem in problems)
        {
            var text = new TextBlock { Text = problem, TextWrapping = TextWrapping.Wrap, Style = (Style)FindResource("ErrorText"), Margin = new Thickness(0, 6, 0, 0) };
            AutomationProperties.SetAutomationId(text, "SummaryProblem");
            host.Children.Add(text);
        }

        host.Children.Add(new Border { Height = 1, Background = (Brush)FindResource("Line"), Margin = new Thickness(0, 8, 0, 6) });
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

        var includes = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        includes.Children.Add(new TextBlock
        {
            Text = "INCLUDES",
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("Muted"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0)
        });
        var statuses = LabDesigner.Status(catalog, answers);
        var shown = statuses.Where(item => item.On || item.State == CapabilityState.Declined).ToList();
        if (shown.Count == 0)
            includes.Children.Add(Muted("No optional capabilities", 12));
        foreach (var status in shown)
            includes.Children.Add(CapabilityTag(status));

        var row = new DockPanel();
        DockPanel.SetDock(customize, Dock.Right);
        row.Children.Add(customize);
        row.Children.Add(includes);
        host.Children.Add(row);

        if (_customizeOpen)
        {
            var panel = CapabilityPanel(answers, change);
            panel.Margin = new Thickness(0, 14, 0, 0);
            host.Children.Add(panel);
        }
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
        var machines = LabInventory.Plan(_startDesign).ToBuild.Select(machine => machine.Name);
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
