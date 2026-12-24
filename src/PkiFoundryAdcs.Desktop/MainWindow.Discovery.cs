using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

/// <summary>
/// The discovery screen before the lab designer. The person chooses the certificate uses the lab should show; the
/// recommendation beside them updates as they choose, with its reasons. Using it fills the same designer through
/// LabAdvisor, which calls LabDesigner; skipping it opens the designer as it is.
/// </summary>
public partial class MainWindow
{
    /// <summary>The use cases chosen on the discovery screen. They stay while the person goes to the designer and back.</summary>
    private readonly HashSet<string> _useCases = new(StringComparer.Ordinal);

    private static readonly SolidColorBrush GapFill = Freeze("#FBEAEA");
    private static readonly SolidColorBrush GapInk = Freeze("#8A2D2D");
    private static readonly SolidColorBrush GapEdge = Freeze("#C0504D");
    private static readonly SolidColorBrush NoticeFill = Freeze("#E8F0FA");
    private static readonly SolidColorBrush NoticeInk = Freeze("#1F4E85");
    private static readonly SolidColorBrush NoticeEdge = Freeze("#4A7FC1");
    private static readonly SolidColorBrush ExperimentalEdge = Freeze("#C98A1B");

    /// <summary>Three capability columns beside the recommendation. A narrower window uses two.</summary>
    private int _discoveryColumns = 3;

    /// <summary>The recommendation sits beside the choices until the window is too narrow to share the row.</summary>
    private bool _adviceBeside = true;

    private bool _arrangingDiscovery;

    private void ShowDiscover_Click(object sender, RoutedEventArgs e) => ShowDiscover();

    /// <summary>A new session starts at the Welcome screen (Assess vs. Design &amp; Build). A design in progress opens in the designer.</summary>
    private void ShowStart()
    {
        if (_startDesign is null)
            ShowWelcome();
        else
            ShowLabs();
    }

    private void ShowDiscover()
    {
        ShowStartPage(DiscoverPanel, header: true);
        _pendingDesign = null;
        // The current design's use cases are the ones to show, so Change use cases starts from them.
        if (_startDesign is not null && LabAdvisor.Chosen(_startDesign) is { Count: > 0 } chosen)
        {
            _useCases.Clear();
            _useCases.UnionWith(chosen);
        }

        RenderDiscovery();
        UpdateOpenLabsButton();
    }

    /// <summary>
    /// Wide windows keep three capability columns and the recommendation beside them. A laptop width uses two columns.
    /// A narrow window stacks the recommendation under the choices.
    /// </summary>
    private void ArrangeDiscovery()
    {
        if (_arrangingDiscovery || DiscoverPanel.Visibility != Visibility.Visible)
            return;
        var width = DiscoverLayout.ActualWidth;
        if (width < 1)
            return;

        var beside = width >= 880;
        var columns = width >= 1100 ? 3 : 2;
        var panel = beside ? (columns == 3 ? 312.0 : 276.0) : 0;
        var panelNow = AdviceColumn.Width.IsAbsolute ? AdviceColumn.Width.Value : 0;
        if (beside == _adviceBeside && columns == _discoveryColumns && Math.Abs(panelNow - panel) < 1)
        {
            FitAdviceCard();
            return;
        }

        _arrangingDiscovery = true;
        try
        {
            var columnsChanged = columns != _discoveryColumns;
            _adviceBeside = beside;
            _discoveryColumns = columns;
            AdviceColumn.Width = new GridLength(beside ? panel : 0);
            Grid.SetColumnSpan(UseCaseHost, beside ? 1 : 2);
            UseCaseHost.Margin = new Thickness(0, 0, beside ? 16 : 0, 0);
            Grid.SetRow(AdviceCard, beside ? 0 : 1);
            Grid.SetColumn(AdviceCard, beside ? 1 : 0);
            Grid.SetColumnSpan(AdviceCard, beside ? 1 : 2);
            AdviceCard.Margin = new Thickness(0, beside ? 0 : 12, 0, 0);
            AdviceCard.MaxWidth = beside ? panel : double.PositiveInfinity;
            if (columnsChanged)
                RenderDiscovery();
            else
                FitAdviceCard();
        }
        finally
        {
            _arrangingDiscovery = false;
        }
    }

    private void RenderDiscovery()
    {
        UseCaseHost.Children.Clear();
        var first = true;
        foreach (var group in LabAdvisor.Groups)
        {
            UseCaseHost.Children.Add(new TextBlock
            {
                Text = group.ToUpperInvariant(),
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("Muted"),
                Margin = new Thickness(2, first ? 0 : 2, 0, 1)
            });
            first = false;
            var tiles = new UniformGrid { Columns = _discoveryColumns, Margin = new Thickness(0, 0, -8, 0) };
            foreach (var useCase in LabAdvisor.UseCases.Where(item => item.Group == group))
                tiles.Children.Add(UseCaseTile(useCase));
            while (tiles.Children.Count % _discoveryColumns != 0)
                tiles.Children.Add(new Border());
            UseCaseHost.Children.Add(tiles);
        }

        UseCaseHost.Children.Add(CryptoSummary());
        RenderAdvice();
        RestoreDesignerFocus(DiscoverPanel);
    }

    private Button UseCaseTile(LabUseCase useCase)
    {
        var chosen = _useCases.Contains(useCase.Id);
        var top = new DockPanel();
        var mark = SelectionMark(chosen);
        mark.CornerRadius = new CornerRadius(4);
        mark.Width = mark.Height = 18;
        DockPanel.SetDock(mark, Dock.Right);
        top.Children.Add(mark);
        var title = new WrapPanel { Orientation = Orientation.Horizontal };
        title.Children.Add(new TextBlock { Text = useCase.Title, FontWeight = FontWeights.SemiBold, FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        // A notice is what to read first, so it is the badge even when the use case is also partly built.
        var badge = useCase.Notice is not null ? "Notice" : useCase.Support switch
        {
            UseCaseSupport.Partial => "Partly built",
            UseCaseSupport.Experimental => "Experimental",
            _ => null
        };
        if (badge is not null)
        {
            var pill = badge == "Notice" ? Pill(badge, NoticeFill, NoticeInk) : Pill(badge, DeclinedFill, DeclinedInk);
            pill.Margin = new Thickness(0);
            pill.Padding = new Thickness(6, 0, 6, 1);
            title.Children.Add(pill);
        }

        top.Children.Add(title);
        var body = new StackPanel();
        body.Children.Add(top);
        var summary = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Margin = new Thickness(0, 1, 0, 0), Foreground = (Brush)FindResource("Muted") };
        Gloss(summary, useCase.Summary);
        body.Children.Add(summary);

        var tip = useCase.Summary + (useCase.Notice is { } notice ? " Notice: " + notice : "") + (useCase.Gap is { } gap ? " Not built: " + gap : "");
        var tile = SelectionCard(body, chosen, "UseCase_" + useCase.Id.Replace('-', '_'), "UseCase-" + useCase.Id, useCase.Title,
            (chosen ? "Selected" : "") + (badge is null ? "" : (chosen ? " · " : "") + badge), tip);
        tile.Padding = chosen ? new Thickness(12, 3, 12, 3) : new Thickness(12, 4, 12, 4);
        tile.Margin = new Thickness(0, 0, 8, 2);
        tile.Cursor = System.Windows.Input.Cursors.Hand;
        tile.Click += (_, _) =>
        {
            _designerFocus = tile.Name;
            if (!_useCases.Remove(useCase.Id))
                _useCases.Add(useCase.Id);
            Dispatcher.BeginInvoke(RenderDiscovery);
        };
        return tile;
    }

    /// <summary>How a family stands in the recommendation. Quiet is no choice yet.</summary>
    private enum CryptoPlace
    {
        Quiet,
        Optional,
        Included,
        Required,
        Experimental
    }

    /// <summary>
    /// RSA, ECDSA and ML-DSA as one progression under the choices. It explains the recommendation. It is not a second
    /// set of switches: the next screen is where a key family is chosen.
    /// </summary>
    private FrameworkElement CryptoSummary()
    {
        var recommendation = LabAdvisor.Recommend(_useCases);
        var rsa = CryptoPlace.Quiet;
        var ecc = CryptoPlace.Quiet;
        var pqc = CryptoPlace.Quiet;
        if (recommendation is not null)
        {
            rsa = LabAdvisor.LightsRsa(_useCases)
                ? recommendation.Architecture == LabPresets.Hardened ? CryptoPlace.Required : CryptoPlace.Included
                : CryptoPlace.Optional;
            var eccBuilt = recommendation.Crypto == "ecc" || (recommendation.Parallel ?? []).Contains("ecc");
            ecc = eccBuilt ? CryptoPlace.Included : CryptoPlace.Optional;
            pqc = LabAdvisor.LightsPqc(_useCases) ? CryptoPlace.Experimental : CryptoPlace.Optional;
        }

        var row = new Grid();
        var parts = new (string Id, string Title, string Family, string Detail, CryptoPlace Place)[]
        {
            ("Algo-rsa", "Compatibility", "RSA", "Broad support for AD CS and older devices.", rsa),
            ("Algo-ecc", "Modern", "ECDSA", "Efficient classical cryptography, where supported.", ecc),
            ("Algo-mldsa", "Post-quantum", "ML-DSA", "Emerging signatures for experimental PKI.", pqc)
        };
        for (var index = 0; index < parts.Length; index++)
        {
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var part = CryptoPart(parts[index].Id, parts[index].Title, parts[index].Family, parts[index].Detail, parts[index].Place, index < parts.Length - 1);
            Grid.SetColumn(part, index);
            row.Children.Add(part);
        }

        var bar = new Border
        {
            Background = Brushes.White,
            BorderBrush = (Brush)FindResource("Line"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Child = row
        };
        var stack = new StackPanel { Margin = new Thickness(0, 5, 0, 0) };
        stack.Children.Add(new TextBlock
        {
            Text = "CRYPTOGRAPHY IN YOUR LAB",
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("Muted"),
            Margin = new Thickness(2, 0, 0, 3)
        });
        stack.Children.Add(bar);
        AutomationProperties.SetName(stack, "Cryptography in your lab");
        return stack;
    }

    private Border CryptoPart(string automationId, string title, string family, string detail, CryptoPlace place, bool divide)
    {
        var active = place is CryptoPlace.Required or CryptoPlace.Included or CryptoPlace.Experimental;
        var ink = place switch
        {
            CryptoPlace.Experimental => DeclinedInk,
            CryptoPlace.Required or CryptoPlace.Included => TealInk,
            _ => (Brush)FindResource("Muted")
        };
        var status = new TextBlock
        {
            Text = place == CryptoPlace.Quiet ? "" : place.ToString(),
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = ink,
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetAutomationId(status, automationId);
        AutomationProperties.SetHelpText(status, place == CryptoPlace.Quiet ? "Dim" : place.ToString());
        AutomationProperties.SetName(status, family + (place == CryptoPlace.Quiet ? "" : " · " + place));
        DockPanel.SetDock(status, Dock.Right);

        var heading = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        heading.Inlines.Add(new System.Windows.Documents.Run(title) { Foreground = (Brush)FindResource("Muted"), FontSize = 11 });
        heading.Inlines.Add(new System.Windows.Documents.Run("  " + family) { FontWeight = FontWeights.SemiBold, FontSize = 13, Foreground = active ? ink : (Brush)FindResource("Ink") });

        var top = new DockPanel();
        top.Children.Add(status);
        top.Children.Add(heading);
        var body = new StackPanel();
        body.Children.Add(top);
        body.Children.Add(new TextBlock
        {
            Text = detail,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11.5,
            Foreground = (Brush)FindResource("Muted"),
            Margin = new Thickness(0, 1, 0, 0)
        });
        return new Border
        {
            Padding = new Thickness(10, 4, 8, 4),
            BorderBrush = (Brush)FindResource("Line"),
            BorderThickness = new Thickness(0, 0, divide ? 1 : 0, 0),
            Child = body
        };
    }

    /// <summary>The recommendation for the chosen use cases: what it builds, the two ways on, and why.</summary>
    private void RenderAdvice()
    {
        var host = AdviceHost;
        host.Children.Clear();
        AdviceReasons.Children.Clear();
        host.Children.Add(new TextBlock
        {
            Text = "RECOMMENDED LAB",
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("Muted"),
            Margin = new Thickness(0, 0, 0, 4)
        });

        var recommendation = LabAdvisor.Recommend(_useCases);
        var preserveKeys = _startingKeys != null || _startDesign != null && LabCaChoices.HasProviders(_startDesign);
        var targetConflict = false;
        Dictionary<string, string>? design = null;
        if (recommendation is null)
        {
            var empty = Muted("Choose one or more uses. The design Foundry recommends appears here.", 13);
            empty.TextWrapping = TextWrapping.Wrap;
            AutomationProperties.SetAutomationId(empty, "AdviceEmpty");
            host.Children.Add(empty);
        }
        else
        {
            design = LabAdvisor.Apply(_workspace.Catalog, NewDesign(), recommendation.UseCases);
            if (_startDesign != null)
            {
                if (_startDesign.TryGetValue(LabSetup.Intent, out var intent)) design[LabSetup.Intent] = intent;
                design = LabHave.Carry(_workspace.Catalog, design, _startDesign);
            }
            if (_startDesign != null && LabCaChoices.HasProviders(_startDesign))
            {
                var targets = LabCaChoices.Targets(design).ToHashSet();
                var hardware = LabCaChoices.Targets(_startDesign)
                    .Select(t => new CaOverride(t, LabCaChoices.Provider(_startDesign, t)))
                    .Where(c => c.Provider != null && c.Provider.Device != KeyDevice.Software).ToList();
                if (hardware.Count > 0)
                {
                    if (LabCaChoices.Applies(design) && !LabHsm.IsOn(design) && hardware.All(c => targets.Contains(c.Target)))
                    {
                        design = LabCaChoices.Apply(design, hardware);
                        host.Children.Add(Muted("Your hardware choices carry over. Check the network and each new CA in the designer.", 12));
                    }
                    else
                    {
                        host.Children.Add(Muted("This recommendation changes the hardware targets. Return to the designer to review them or start a new experiment from Home.", 12));
                        targetConflict = true;
                    }
                }
            }
            if (_startingKeys != null && _startingKeys.Overrides.Any(o => o.Provider != null))
            {
                targetConflict = true;
                host.Children.Add(Muted("This design has customized Hardened keys. Keep the current design or start a new experiment from Home.", 12));
            }
            var title = new TextBlock { Text = LabDesigner.Title(recommendation.Architecture), FontSize = 18, FontWeight = FontWeights.SemiBold };
            AutomationProperties.SetAutomationId(title, "AdviceArchitecture");
            host.Children.Add(title);

            var hierarchies = LabHierarchies.All(design);
            var facts = Muted(Builds(design), 12.5);
            facts.Margin = new Thickness(0, 2, 0, 0);
            AutomationProperties.SetAutomationId(facts, "AdviceMachines");
            host.Children.Add(facts);
            if (hierarchies.Count > 1)
            {
                var count = new TextBlock
                {
                    Text = hierarchies.Count + " PKI hierarchies",
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = TealInk,
                    Margin = new Thickness(0, 2, 0, 0)
                };
                AutomationProperties.SetAutomationId(count, "AdviceHierarchies");
                host.Children.Add(count);
                var families = string.Join(" · ", hierarchies.Select(item => item.FamilyTitle + (item.IsPrimary ? " primary" : "")));
                var caption = Muted(families, 12);
                caption.Margin = new Thickness(0, 1, 0, 0);
                AutomationProperties.SetAutomationId(caption, "AdviceHierarchiesCas");
                host.Children.Add(caption);
            }

            var key = new TextBlock
            {
                Text = DesignAnswers.LabKeyAlgorithm(design) ?? "",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = TealInk
            };
            AutomationProperties.SetAutomationId(key, "AdviceKey");
            host.Children.Add(new Border
            {
                Background = SelectedFill,
                BorderBrush = (Brush)FindResource("Line"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(0, 6, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left,
                Child = key
            });

            var why = new TextBlock
            {
                Text = AdviceSentence(recommendation.ArchitectureWhy) + " " + AdviceSentence(recommendation.CryptoWhy),
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12.5,
                Margin = new Thickness(0, 6, 0, 0)
            };
            AutomationProperties.SetAutomationId(why, "AdviceWhy");
            host.Children.Add(why);
        }

        var use = new Button
        {
            Content = "Use this recommendation  ›",
            Style = Chip("ChipButtonPrimary"),
            FontSize = 14,
            Padding = new Thickness(16, 7, 16, 7),
            Margin = new Thickness(0, 10, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            IsEnabled = recommendation is not null && !targetConflict,
            ToolTip = "Opens the lab designer with this design. Everything stays yours to change."
        };
        AutomationProperties.SetAutomationId(use, "DiscoveryUse");
        use.Click += (_, _) =>
        {
            if (design is null || targetConflict)
                return;
            _startingKeys = null;
            _startDesign = design;
            if (_setupPage != null) _setupPage = SetupPage.Goal;
            _customizeOpen = false;
            ShowLabs();
        };
        host.Children.Add(use);

        var skip = new Button
        {
            Content = preserveKeys ? "Return to current design" : "Skip and design manually",
            Style = Chip("ChipButtonMuted"),
            Padding = new Thickness(12, 4, 12, 4),
            Margin = new Thickness(0, 5, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ToolTip = "Choose the architecture and key family yourself."
        };
        AutomationProperties.SetAutomationId(skip, "DiscoverySkip");
        skip.Click += (_, _) =>
        {
            // A design made from use cases starts over by hand; a design already made by hand stays.
            if (!preserveKeys && (_startDesign is null || LabAdvisor.Chosen(_startDesign).Count > 0))
            {
                _startingKeys = null;
                _startDesign = NewDesign();
            }
            ShowLabs();
        };
        host.Children.Add(skip);

        if (recommendation is null)
            return;

        var warnings = AdviceWarnings(recommendation);
        if (warnings.Count == 0)
            return;

        host.Children.Add(new Border { Height = 1, Background = (Brush)FindResource("Line"), Margin = new Thickness(0, 10, 0, 6) });
        var index = 0;
        foreach (var group in LabAdvisor.Grouped(warnings))
        {
            AdviceReasons.Children.Add(AdviceGroupBlock(group, index));
            index += group.Notes.Count;
        }

        AdviceScroller.ScrollToTop();
        Dispatcher.BeginInvoke(FitAdviceCard, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>
    /// What to read before using a recommendation: compatibility, what is not built, experimental limits, and why a
    /// family is required. The design screen carries the host names and the steps.
    /// </summary>
    private static List<AdviceNote> AdviceWarnings(LabRecommendation recommendation) =>
        recommendation.Notes.Where(note => note.Kind is AdviceKind.Notice or AdviceKind.NotGenerated or AdviceKind.Experimental
            || (note.Kind == AdviceKind.Requirement && (note.Text.Contains("RSA", StringComparison.Ordinal) || note.Text.Contains("ML-DSA only signs", StringComparison.Ordinal)))).ToList();

    /// <summary>A clause from the advisor, shown as its own sentence.</summary>
    private static string AdviceSentence(string clause)
    {
        if (clause.Length == 0)
            return clause;
        var sentence = char.ToUpperInvariant(clause[0]) + clause[1..];
        return sentence.EndsWith('.') ? sentence : sentence + ".";
    }

    /// <summary>
    /// Beside the choices, the card reaches their bottom and at most the window, so warnings scroll inside it. Under
    /// the choices, it is only as tall as what it says.
    /// </summary>
    private void FitAdviceCard()
    {
        if (DiscoverPanel.Visibility != Visibility.Visible || !AdviceCard.IsLoaded)
            return;
        if (!_adviceBeside)
        {
            AdviceCard.MinHeight = 0;
            AdviceCard.ClearValue(FrameworkElement.MaxHeightProperty);
            return;
        }

        var tiles = UseCaseHost.ActualHeight;
        var top = AdviceCard.TranslatePoint(new Point(0, 0), StartScroller).Y + StartScroller.VerticalOffset;
        var room = Math.Floor(StartScroller.ActualHeight - top - StartScroller.Padding.Bottom - 2);
        AdviceCard.MinHeight = tiles;
        AdviceCard.MaxHeight = Math.Max(tiles, room);
    }

    /// <summary>The label a kind of reason shows, so a preference never reads as a rule.</summary>
    private static string AdviceLabel(AdviceKind kind) => kind switch
    {
        AdviceKind.Notice => "Notice",
        AdviceKind.NotGenerated => "Not built",
        AdviceKind.Experimental => "Experimental",
        AdviceKind.Requirement => "Required",
        AdviceKind.Practice => "Practice",
        _ => "For the lab"
    };

    /// <summary>
    /// One kind of reason: a heading with the count, then each reason. A notice, what is not built, and what is
    /// experimental sit in a colored block with an edge, so they are seen before the rest.
    /// </summary>
    private FrameworkElement AdviceGroupBlock(AdviceGroup group, int first)
    {
        var label = AdviceLabel(group.Kind);
        (Brush? fill, Brush ink, Brush? edge) = group.Kind switch
        {
            AdviceKind.Notice => (NoticeFill, NoticeInk, NoticeEdge),
            AdviceKind.NotGenerated => (GapFill, GapInk, GapEdge),
            AdviceKind.Experimental => (DeclinedFill, DeclinedInk, ExperimentalEdge),
            AdviceKind.Requirement => ((Brush?)null, TealInk, (Brush?)null),
            _ => ((Brush?)null, PendingInk, (Brush?)null)
        };
        var stack = new StackPanel();
        var heading = new TextBlock
        {
            Text = label.ToUpperInvariant() + " · " + group.Notes.Count,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = ink,
            Margin = new Thickness(0, 0, 0, 3)
        };
        AutomationProperties.SetAutomationId(heading, "AdviceGroup-" + label.Replace(' ', '-'));
        stack.Children.Add(heading);
        for (var index = 0; index < group.Notes.Count; index++)
        {
            var note = group.Notes[index];
            var text = new TextBlock
            {
                Text = note.Text,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12.5,
                Foreground = fill is null ? (Brush)FindResource("Ink") : ink,
                Margin = new Thickness(0, 0, 0, index == group.Notes.Count - 1 ? 0 : 5)
            };
            AutomationProperties.SetAutomationId(text, "AdviceNote-" + (first + index));
            AutomationProperties.SetName(text, note.Text);
            AutomationProperties.SetHelpText(text, label);
            stack.Children.Add(text);
        }

        return new Border
        {
            Background = fill ?? Brushes.Transparent,
            BorderBrush = edge ?? Brushes.Transparent,
            BorderThickness = new Thickness(edge is null ? 0 : 3, 0, 0, 0),
            CornerRadius = new CornerRadius(edge is null ? 0 : 4),
            Padding = edge is null ? new Thickness(0, 2, 0, 2) : new Thickness(9, 6, 8, 7),
            Margin = new Thickness(0, 0, 0, 8),
            Child = stack
        };
    }

    /// <summary>The designer's line under its title: the use cases and what changed from them, or the way to start from them.</summary>
    private void RenderDesignerIntro(IReadOnlyDictionary<string, string> answers)
    {
        var chosen = LabAdvisor.Chosen(answers);
        if (chosen.Count == 0)
        {
            DesignerIntro.Text = "Choose a hierarchy and key family. You can edit the details later.";
            DesignerIntro.Foreground = (Brush)FindResource("Muted");
            UseCasesButton.Content = "Start from use cases";
            DesignerDeviations.Visibility = Visibility.Collapsed;
            return;
        }

        var scenario = LabScenarios.Of(answers);
        DesignerIntro.Text = (scenario is null ? "Recommended for " : "Started from " + scenario.Title + ", recommended for ")
            + LabAdvisor.Titles(chosen) + ".";
        DesignerIntro.Foreground = TealInk;
        UseCasesButton.Content = "Why, or change use cases";
        var deviations = LabAdvisor.Deviations(answers);
        DesignerDeviations.Text = deviations.Count == 0 ? "" : (scenario is null ? "Changed from the recommendation: " : "Changed from the ready-made lab: ")
            + string.Join(" ", deviations.Select(item => item.Text));
        DesignerDeviations.Visibility = deviations.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }
}
