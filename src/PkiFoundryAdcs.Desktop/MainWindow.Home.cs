using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

/// <summary>
/// The home screen: recent labs, the ready-made labs under Explore PKI, and the way into designing a lab.
/// The two ways in are entry points, not modes. A ready-made lab is applied through LabScenarios, which calls the
/// advisor, so it reaches the same designer, design page, checks and scripts as a design made by hand.
/// </summary>
public partial class MainWindow
{
    /// <summary>The ready-made lab the naming page came from, so Back returns to it; null for the designer.</summary>
    private string? _scenarioShown;

    /// <summary>The ready-made labs in one row on a wide window, two by two on a laptop, one per row on a narrow one.</summary>
    private int _homeColumns = 4;

    private const double HomeWide = 860;

    private const double HomeWidest = 1100;

    private void ShowHome_Click(object sender, RoutedEventArgs e) => ShowWelcome();

    /// <summary>Shows one start page and hides the others. The product header is on the choosing pages, not on naming or opening.</summary>
    private void ShowStartPage(UIElement page, bool header)
    {
        ShellBar.Visibility = Visibility.Collapsed;
        StartHeader.Visibility = header ? Visibility.Visible : Visibility.Collapsed;
        foreach (var panel in new UIElement[] { WelcomePanel, AssessPanel, HomePanel, ScenarioPanel, DiscoverPanel, LabsPanel, NamePanel, OpenPanel })
            panel.Visibility = panel == page ? Visibility.Visible : Visibility.Collapsed;
        HomeButton.Visibility = page == WelcomePanel ? Visibility.Collapsed : Visibility.Visible;
        StartError.Text = "";
    }

    private void UpdateOpenLabsButton()
    {
        var saved = _projectItems.Count(item => item.CanOpen);
        OpenLabsButton.Content = saved == 0 ? "Open a lab file" : "Open a saved lab (" + saved + ")";
    }

    private void ShowHome()
    {
        ShowStartPage(HomePanel, header: true);
        _pendingDesign = null;
        _scenarioShown = null;
        _homeColumns = HomeColumns();
        RenderHome();
        UpdateOpenLabsButton();
    }

    private int HomeColumns() => StartArea.ActualWidth switch
    {
        > 0 and < HomeWide => 1,
        > 0 and < HomeWidest => 2,
        _ => 4
    };

    /// <summary>Redraws the home or scenario page when the window crosses the width where the cards share a row.</summary>
    private void ArrangeHome()
    {
        var columns = HomeColumns();
        if (columns == _homeColumns)
            return;
        _homeColumns = columns;
        if (WelcomePanel.Visibility == Visibility.Visible)
            RenderWelcome();
        else if (HomePanel.Visibility == Visibility.Visible)
            RenderHome();
        else if (ScenarioPanel.Visibility == Visibility.Visible && _scenarioPage is { } scenario)
            RenderScenario(scenario);
    }

    private void RenderHome()
    {
        var host = HomeHost;
        host.Children.Clear();
        host.Children.Add(new TextBlock { Text = "What would you like to do?", FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0) });
        var intro = Muted("Explore PKI with a ready-made lab, or design one around what it should do. Every design stays yours to change. "
            + "Foundry writes the scripts and guides; you review them and run them in an isolated lab.", 12.5);
        intro.Margin = new Thickness(0, 1, 0, 8);
        host.Children.Add(intro);

        var now = DateTimeOffset.Now;
        var saved = _projectItems.Where(item => item.CanOpen).ToList();
        if (saved.Count > 0)
        {
            var all = new Button
            {
                Content = "All labs (" + saved.Count + ")  ›",
                Style = Chip("ChipButtonMuted"),
                Padding = new Thickness(10, 2, 10, 2),
                ToolTip = "Every lab saved on this computer, with an overview of each."
            };
            AutomationProperties.SetAutomationId(all, "HomeAllLabs");
            all.Click += (_, _) => ShowOpen();
            host.Children.Add(HomeHeading("Continue a lab", null, all));
            var rows = new StackPanel();
            var shown = saved.Take(3).ToList();
            for (var index = 0; index < shown.Count; index++)
                rows.Children.Add(RecentRow(shown[index], index, now, index == shown.Count - 1));
            host.Children.Add(new Border
            {
                Background = Brushes.White,
                BorderBrush = (Brush)FindResource("Line"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Margin = new Thickness(0, 0, 0, 12),
                Child = rows
            });
        }

        host.Children.Add(HomeHeading("Explore PKI",
            "A ready-made lab with sensible defaults. Each one says what it teaches, what it builds, and what to know first.", null));
        var tiles = new UniformGrid { Columns = _homeColumns, Margin = new Thickness(0, 0, -10, 2) };
        foreach (var scenario in LabScenarios.All)
            tiles.Children.Add(ScenarioTile(scenario));
        host.Children.Add(tiles);

        host.Children.Add(HomeHeading("Design my lab",
            "Start from what the lab should let you do, such as smart card logon or SCEP, and Foundry recommends the CA design. Or choose the architecture and key family yourself.", null));
        var useCases = new Button
        {
            Content = "Choose use cases  ›",
            Style = Chip("ChipButtonPrimary"),
            FontSize = 14,
            Padding = new Thickness(16, 6, 16, 6),
            Margin = new Thickness(0, 0, 8, 0),
            ToolTip = "Choose what the lab should let you do. Foundry recommends the hierarchy and key families."
        };
        AutomationProperties.SetAutomationId(useCases, "HomeUseCases");
        useCases.Click += (_, _) => ShowDiscover();
        var designer = new Button
        {
            Content = "Go straight to the designer",
            Style = Chip("ChipButtonMuted"),
            Padding = new Thickness(14, 6, 14, 6),
            ToolTip = "Choose the architecture, key family and capabilities yourself."
        };
        AutomationProperties.SetAutomationId(designer, "HomeDesigner");
        designer.Click += (_, _) =>
        {
            // Like Skip on the discovery screen: a design made from use cases or a ready-made lab starts over by hand.
            if (_startDesign is null || LabAdvisor.Chosen(_startDesign).Count > 0)
                _startDesign = NewDesign();
            ShowLabs();
        };
        var buttons = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
        buttons.Children.Add(useCases);
        buttons.Children.Add(designer);
        host.Children.Add(buttons);
    }

    /// <summary>A section's small capital heading, an optional line under it, and an optional action at its right.</summary>
    private DockPanel HomeHeading(string text, string? caption, Button? action)
    {
        var row = new DockPanel { Margin = new Thickness(0, 6, 0, 6) };
        if (action is not null)
        {
            action.VerticalAlignment = VerticalAlignment.Bottom;
            action.Margin = new Thickness(12, 0, 0, 0);
            DockPanel.SetDock(action, Dock.Right);
            row.Children.Add(action);
        }

        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
        stack.Children.Add(new TextBlock
        {
            Text = text.ToUpperInvariant(),
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("Muted")
        });
        if (caption is not null)
        {
            var line = Muted(caption, 12.5);
            line.Margin = new Thickness(0, 1, 0, 0);
            stack.Children.Add(line);
        }

        row.Children.Add(stack);
        return row;
    }

    /// <summary>One saved lab on one line: its name, what it is, how far it got, when it was saved, and Open.</summary>
    private Border RecentRow(ProjectListItem item, int index, DateTimeOffset now, bool last)
    {
        var overview = item.Overview;
        var name = overview?.Name ?? item.Title;
        var open = new Button
        {
            Content = "Open",
            Style = Chip(index == 0 ? "ChipButtonPrimary" : "ChipButtonMuted"),
            Padding = new Thickness(16, 3, 16, 3),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0)
        };
        AutomationProperties.SetAutomationId(open, "RecentOpen-" + index);
        AutomationProperties.SetName(open, "Open " + name);
        open.Click += (_, _) => OpenPath(item.Path);
        DockPanel.SetDock(open, Dock.Right);

        var started = overview?.Facts.FirstOrDefault(fact => fact.Label == "Started from").Value;
        var detail = string.Join(" · ", new[]
        {
            started ?? (overview is null ? null : PresetLabel(overview.Preset)),
            overview is { Steps: > 0 } ? overview.Recorded + " of " + overview.Steps + " steps" : null,
            "saved " + ProjectOverviews.When(item.UpdatedAt, now)
        }.Where(part => part is not null));
        var text = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, FontSize = 13.5 };
        text.Inlines.Add(new Run(name) { FontWeight = FontWeights.SemiBold });
        text.Inlines.Add(new Run("   " + detail) { Foreground = (Brush)FindResource("Muted"), FontSize = 12.5 });
        text.ToolTip = name + " · " + detail;
        AutomationProperties.SetAutomationId(text, "Recent-" + index);
        AutomationProperties.SetName(text, name);
        AutomationProperties.SetHelpText(text, detail);

        var row = new DockPanel();
        row.Children.Add(open);
        row.Children.Add(text);
        return new Border
        {
            Padding = new Thickness(14, 7, 10, 7),
            BorderBrush = (Brush)FindResource("Line"),
            BorderThickness = new Thickness(0, 0, 0, last ? 0 : 1),
            Child = row
        };
    }

    private Border TimeTag(string label, string tip)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new TextBlock
        {
            Text = "\uE121",
            FontFamily = IconFont,
            FontSize = 11,
            Margin = new Thickness(0, 0, 4, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = Freeze("#9A3412")
        });
        row.Children.Add(new TextBlock { Text = label, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Freeze("#9A3412"), VerticalAlignment = VerticalAlignment.Center });
        var tag = new Border
        {
            Background = Freeze("#FFF7ED"),
            BorderBrush = Freeze("#FED7AA"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(6, 1, 7, 1),
            Margin = new Thickness(0, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = row,
            ToolTip = tip
        };
        AutomationProperties.SetName(tag, label);
        return tag;
    }

    private WrapPanel ScenarioTraitRow(IReadOnlyDictionary<string, string> design)
    {
        var row = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        var tier = LabDesigner.Architecture(design) == LabPresets.SingleTier ? "1 tier" : "2 tiers";
        row.Children.Add(TraitTag("\uE81E", tier, tier == "1 tier"
            ? "One CA. The root is online and issues certificates itself."
            : "An offline root and an enterprise issuing CA."));
        var key = LabKeyStorage.Choice(design) switch
        {
            LabKeyStorage.Custom => ("Hardware", "You name a KSP. RSA, ECDSA, and ML-DSA CAs use that CNG provider."),
            LabKeyStorage.QuasiHardware => ("Quasi-hardware", "Classical keys start in software, then a later script binds them. ML-DSA stays in software."),
            _ => ("Software", "CA keys stay in the Microsoft Software Key Storage Provider.")
        };
        row.Children.Add(TraitTag("\uE192", key.Item1, key.Item2));
        if (LabRatification.IsRequired(design))
            row.Children.Add(TraitTag("\uE716", "Witnessed", "Build steps ask for an independent witness, and the root has a key ceremony."));
        else if (LabDesigner.Has(LabDesigner.KeyCeremony, design))
            row.Children.Add(TraitTag("\uE8A5", "Key ceremony", "The root key ceremony is part of this lab."));
        return row;
    }

    private Border TraitTag(string glyph, string label, string tip)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new TextBlock
        {
            Text = glyph,
            FontFamily = IconFont,
            FontSize = 11,
            Margin = new Thickness(0, 0, 4, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = TealInk
        });
        row.Children.Add(new TextBlock { Text = label, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = TealInk, VerticalAlignment = VerticalAlignment.Center });
        var tag = new Border
        {
            Background = Freeze("#F2F8F7"),
            BorderBrush = Freeze("#D5E8E6"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(6, 1, 7, 1),
            Margin = new Thickness(0, 0, 6, 0),
            Child = row,
            ToolTip = tip
        };
        AutomationProperties.SetName(tag, label);
        return tag;
    }

    /// <summary>What a design builds, in one line: machines, directory, and its key or its hierarchies.</summary>
    private static string ScenarioFacts(IReadOnlyDictionary<string, string> design)
    {
        var hierarchies = LabHierarchies.All(design);
        var keys = hierarchies.Count > 1
            ? string.Join(" + ", hierarchies.Select(item => item.FamilyTitle)) + " hierarchies"
            : DesignAnswers.LabKeyAlgorithm(design) ?? "";
        return Builds(design) + " · " + keys;
    }

    private Button ScenarioTile(LabScenario scenario)
    {
        var design = LabScenarios.Apply(_workspace.Catalog, NewDesign(), scenario.Id);
        var projected = LabScenarios.ProjectedScore(_workspace.Journeys, design);
        var title = new WrapPanel { Orientation = Orientation.Horizontal };
        title.Children.Add(new TextBlock { Text = scenario.Title, FontWeight = FontWeights.SemiBold, FontSize = 15, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        if (scenario.Duration.Length > 0)
            title.Children.Add(TimeTag(scenario.Duration, "Hands-on time for this ready-made lab, once the machines exist."));

        // Two-row stretched Grid pins the Simplicity/Security + PKI Security Posture ring footer to the exact same
        // baseline across every tile in the row regardless of title/summary line wrap.
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var top = new StackPanel();
        top.Children.Add(title);
        top.Children.Add(ScenarioTraitRow(design));
        var summary = Muted(scenario.Summary, 12.5);
        Gloss(summary, scenario.Summary);
        summary.Margin = new Thickness(0, 3, 0, 0);
        top.Children.Add(summary);
        var facts = new TextBlock
        {
            Text = ScenarioFacts(design),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = TealInk,
            Margin = new Thickness(0, 6, 0, 0)
        };
        AutomationProperties.SetAutomationId(facts, "ScenarioFacts-" + scenario.Id);
        top.Children.Add(facts);
        Grid.SetRow(top, 0);
        root.Children.Add(top);

        var footer = BuildScenarioRatingBlock(scenario, projected, compact: true);
        Grid.SetRow(footer, 1);
        root.Children.Add(footer);

        var tile = SelectionCard(root, false, "Scenario_" + scenario.Id.Replace('-', '_'), "Scenario-" + scenario.Id, scenario.Title,
            "Projected score " + projected.Score, scenario.Summary + " Opens what it teaches and what it builds.");
        tile.Padding = new Thickness(14, 10, 14, 10);
        tile.Margin = new Thickness(0, 0, 10, 10);
        tile.VerticalContentAlignment = VerticalAlignment.Stretch;
        tile.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        tile.Click += (_, _) => ShowScenario(scenario.Id);
        return tile;
    }

    private static SolidColorBrush ScoreRingBrush(int score) =>
        score >= 85 ? Freeze("#059669")
        : score >= 70 ? Freeze("#0F766E")
        : score >= 45 ? Freeze("#D97706")
        : Freeze("#DC2626");

    /// <summary>
    /// Renders the circular PKI Security Posture ring gauge (rounded stroke caps over a muted track) matching
    /// the HTML report's score ring, reusable across Explore PKI tiles, Scenario detail, Assess mode, and Lab Report.
    /// </summary>
    private Grid BuildScoreRing(int score, double size, double stroke, string? subtitle = null, string? scoreAutomationId = null)
    {
        var pct = Math.Clamp(score, 0, 100) / 100.0;
        var brush = ScoreRingBrush(score);
        var grid = new Grid { Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

        grid.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Width = size,
            Height = size,
            Stroke = Freeze("#E5E7EB"),
            StrokeThickness = stroke,
            Fill = Brushes.Transparent
        });

        if (pct >= 0.999)
        {
            grid.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Width = size,
                Height = size,
                Stroke = brush,
                StrokeThickness = stroke,
                Fill = Brushes.Transparent
            });
        }
        else if (pct > 0)
        {
            var cx = size / 2.0;
            var cy = size / 2.0;
            var r = (size - stroke) / 2.0;
            var start = new Point(cx, cy - r);
            var endAngle = (-90.0 + pct * 360.0) * Math.PI / 180.0;
            var end = new Point(cx + r * Math.Cos(endAngle), cy + r * Math.Sin(endAngle));
            var figure = new PathFigure { StartPoint = start, IsClosed = false };
            figure.Segments.Add(new ArcSegment(end, new Size(r, r), 0, pct > 0.5, SweepDirection.Clockwise, true));
            var geometry = new PathGeometry();
            geometry.Figures.Add(figure);
            grid.Children.Add(new System.Windows.Shapes.Path
            {
                Data = geometry,
                Stroke = brush,
                StrokeThickness = stroke,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            });
        }

        var center = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        var num = new TextBlock
        {
            Text = score.ToString(System.Globalization.CultureInfo.InvariantCulture),
            FontSize = Math.Max(13, Math.Round(size * 0.28)),
            FontWeight = FontWeights.Bold,
            Foreground = Freeze("#0F172A"),
            HorizontalAlignment = HorizontalAlignment.Center,
            LineHeight = Math.Max(14, Math.Round(size * 0.30)),
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight
        };
        if (!string.IsNullOrWhiteSpace(scoreAutomationId))
            AutomationProperties.SetAutomationId(num, scoreAutomationId);
        center.Children.Add(num);

        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            center.Children.Add(new TextBlock
            {
                Text = subtitle,
                FontSize = Math.Max(8.5, Math.Round(size * 0.11)),
                Foreground = (Brush)FindResource("Muted"),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 1, 0, 0)
            });
        }

        grid.Children.Add(center);
        return grid;
    }

    private Border BuildScenarioRatingBlock(LabScenario scenario, LabScorecardResult projected, bool compact)
    {
        static string ScoreDots(int score) =>
            new string('\u25CF', Math.Clamp(score, 0, 5)) + new string('\u25CB', 5 - Math.Clamp(score, 0, 5)) + " " + score + "/5";

        var mutedBrush = (Brush)FindResource("Muted");
        var scoreBg = projected.Score >= 70 ? Freeze("#E6F4F1") : projected.Score >= 45 ? Freeze("#FEF3C7") : Freeze("#F1F5F9");
        var scoreBorder = projected.Score >= 70 ? Freeze("#B2DFDB") : projected.Score >= 45 ? Freeze("#FDE68A") : Freeze("#CBD5E1");
        var scoreInk = projected.Score >= 70 ? Freeze("#0F5C5A") : projected.Score >= 45 ? Freeze("#92400E") : Freeze("#475569");

        var wrap = new StackPanel();
        var row = new DockPanel { LastChildFill = true };

        // Right side: circular PKI Security Posture ring + compact Band pill beneath it
        var ringCol = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0),
            ToolTip = "Projected score if every planned step is recorded as designed ("
                + projected.Score + "/100). It is not a certification of a built CA."
        };
        ringCol.Children.Add(BuildScoreRing(projected.Score, compact ? 52 : 76, compact ? 5.5 : 7.5, compact ? "/100" : "out of 100"));
        var bandPill = new Border
        {
            Background = scoreBg,
            BorderBrush = scoreBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(compact ? 7 : 10, 1, compact ? 7 : 10, 1),
            Margin = new Thickness(0, 4, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center
        };
        var bandText = new TextBlock
        {
            Text = "Projected score",
            FontSize = compact ? 9.5 : 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = scoreInk
        };
        AutomationProperties.SetAutomationId(bandText, "ScenarioScore-" + scenario.Id);
        AutomationProperties.SetName(bandText, "Projected score " + projected.Score + " out of 100");
        bandPill.Child = bandText;
        ringCol.Children.Add(bandPill);
        DockPanel.SetDock(ringCol, Dock.Right);
        row.Children.Add(ringCol);

        // Left side: cleanly stacked Simplicity & Security strength dot meters
        var meters = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        meters.Children.Add(new TextBlock { Text = "Simplicity", FontSize = 10, Foreground = mutedBrush });
        meters.Children.Add(new TextBlock { Text = ScoreDots(scenario.SimplicityScore), FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("Ink"), Margin = new Thickness(0, 0, 0, 5) });
        meters.Children.Add(new TextBlock { Text = "Security strength", FontSize = 10, Foreground = mutedBrush });
        meters.Children.Add(new TextBlock { Text = ScoreDots(scenario.SecurityStrengthScore), FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = TealInk });
        row.Children.Add(meters);

        wrap.Children.Add(row);

        if (!compact && !string.IsNullOrWhiteSpace(projected.DisasterResiliencyVerdict))
        {
            wrap.Children.Add(new TextBlock
            {
                Text = "Disaster Resiliency: " + projected.DisasterResiliencyVerdict,
                FontSize = 11.5,
                Foreground = mutedBrush,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 8, 0, 0)
            });
        }

        if (compact && scenario.Explanation is not null)
        {
            var explainBtn = new Button
            {
                Content = "? Explain this design",
                Style = Chip("ChipButtonMuted"),
                FontSize = 11,
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(0, 8, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left,
                ToolTip = "Read why this preset uses its topology, key families, and controls."
            };
            AutomationProperties.SetAutomationId(explainBtn, "ScenarioExplain-" + scenario.Id);
            explainBtn.Click += (_, e) =>
            {
                e.Handled = true;
                ShowScenarioExplanationDialog(scenario, projected);
            };
            wrap.Children.Add(explainBtn);
        }

        return new Border
        {
            BorderBrush = (Brush)FindResource("Line"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, compact ? 8 : 10, 0, 0),
            Margin = new Thickness(0, compact ? 10 : 12, 0, compact ? 0 : 4),
            Child = wrap
        };
    }

    private void ShowScenarioExplanationDialog(LabScenario scenario, LabScorecardResult projected)
    {
        if (scenario.Explanation is not { } exp)
            return;

        var dialog = new Window
        {
            Title = "Explain this design — " + scenario.Title,
            Owner = this,
            Width = 640,
            SizeToContent = SizeToContent.Height,
            MaxHeight = 680,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            Background = Freeze("#F8FAFC")
        };
        AutomationProperties.SetAutomationId(dialog, "ScenarioExplainDialog");

        var content = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var ring = BuildScoreRing(projected.Score, 64, 6, "/100");
        ring.Margin = new Thickness(14, 0, 0, 0);
        DockPanel.SetDock(ring, Dock.Right);
        head.Children.Add(ring);

        var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titleStack.Children.Add(new TextBlock { Text = scenario.Title, FontSize = 19, FontWeight = FontWeights.Bold });
        titleStack.Children.Add(new TextBlock
        {
            Text = $"Simplicity {scenario.SimplicityScore}/5 · Security strength {scenario.SecurityStrengthScore}/5 · Projected score {projected.Score}/100",
            FontSize = 12,
            Foreground = (Brush)FindResource("Muted"),
            Margin = new Thickness(0, 2, 0, 0)
        });
        head.Children.Add(titleStack);
        content.Children.Add(head);

        content.Children.Add(new TextBlock
        {
            Text = exp.WhyThisDesign,
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        });

        content.Children.Add(new TextBlock
        {
            Text = "KEY ARCHITECTURAL & OPERATIONAL DECISIONS",
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = TealInk,
            Margin = new Thickness(0, 0, 0, 6)
        });

        var listCard = new Border
        {
            Background = Brushes.White,
            BorderBrush = (Brush)FindResource("Line"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 10, 14, 10),
            Margin = new Thickness(0, 0, 0, 12)
        };
        var listStack = new StackPanel();
        foreach (var point in exp.KeyDecisions)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var check = new TextBlock { Text = "\u2713", Foreground = TealInk, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 8, 0) };
            DockPanel.SetDock(check, Dock.Left);
            row.Children.Add(check);
            row.Children.Add(new TextBlock { Text = point, FontSize = 12.5, TextWrapping = TextWrapping.Wrap });
            listStack.Children.Add(row);
        }
        listCard.Child = listStack;
        content.Children.Add(listCard);

        content.Children.Add(new Border
        {
            Background = Freeze("#FFFBEB"),
            BorderBrush = Freeze("#FCD34D"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 0, 0, 14),
            Child = new TextBlock
            {
                Text = "What this preset intentionally leaves out: " + exp.WhatIsLeftOut,
                FontSize = 12,
                Foreground = Freeze("#92400E"),
                TextWrapping = TextWrapping.Wrap
            }
        });

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var openScenarioBtn = new Button
        {
            Content = "Inspect full lab details  \u203A",
            Style = Chip("ChipButtonPrimary"),
            Margin = new Thickness(0, 0, 8, 0)
        };
        openScenarioBtn.Click += (_, _) =>
        {
            dialog.Close();
            ShowScenario(scenario.Id);
        };
        var closeBtn = new Button { Content = "Close", Style = Chip("ChipButtonMuted") };
        closeBtn.Click += (_, _) => dialog.Close();
        buttons.Children.Add(openScenarioBtn);
        buttons.Children.Add(closeBtn);
        content.Children.Add(buttons);

        dialog.Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = content };
        dialog.ShowDialog();
    }

    /// <summary>The scenario page on screen, so a resize can draw it again.</summary>
    private string? _scenarioPage;

    private void ShowScenario(string id)
    {
        ShowStartPage(ScenarioPanel, header: true);
        _pendingDesign = null;
        _scenarioShown = null;
        _nameIsDefault = true;
        _homeColumns = HomeColumns();
        RenderScenario(id);
    }

    /// <summary>
    /// One ready-made lab: what it teaches and builds on the left; what to read first and the two ways on at the right.
    /// Start this lab names it; Customize first opens the designer with it, where every choice can change.
    /// </summary>
    private void RenderScenario(string id)
    {
        _scenarioPage = id;
        var scenario = LabScenarios.ById(id) ?? throw new ArgumentException("Unknown scenario " + id + ".", nameof(id));
        var design = LabScenarios.Apply(_workspace.Catalog, NewDesign(), id);
        var recommendation = LabScenarios.Recommendation(scenario);
        var host = ScenarioHost;
        host.Children.Clear();
        host.RowDefinitions.Clear();
        host.ColumnDefinitions.Clear();

        var left = new StackPanel();
        var heading = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        var title = new TextBlock { Text = scenario.Title, FontSize = 26, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAutomationId(title, "ScenarioTitle");
        heading.Children.Add(title);
        if (scenario.Duration.Length > 0)
            heading.Children.Add(TimeTag(scenario.Duration, "Hands-on time for this ready-made lab, once the machines exist."));
        left.Children.Add(heading);
        left.Children.Add(ScenarioTraitRow(design));
        var summary = Muted(scenario.Summary, 14);
        Gloss(summary, scenario.Summary);
        AutomationProperties.SetAutomationId(summary, "ScenarioSummary");
        left.Children.Add(summary);
        left.Children.Add(BuildScenarioRatingBlock(scenario, LabScenarios.ProjectedScore(_workspace.Journeys, design), compact: false));

        if (scenario.Explanation is { } explanation)
        {
            left.Children.Add(ScenarioHeading("Why this design?"));
            var expCard = new Border
            {
                Background = Freeze("#F8FAFC"),
                BorderBrush = (Brush)FindResource("Line"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(0, 0, 0, 4)
            };
            var expStack = new StackPanel();
            expStack.Children.Add(new TextBlock { Text = explanation.WhyThisDesign, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
            foreach (var dec in explanation.KeyDecisions)
            {
                var row = new TextBlock { Text = "\u2022  " + dec, FontSize = 12, Foreground = (Brush)FindResource("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 3) };
                expStack.Children.Add(row);
            }
            expStack.Children.Add(new TextBlock
            {
                Text = "Left optional / next steps: " + explanation.WhatIsLeftOut,
                FontSize = 11.5,
                Foreground = Freeze("#92400E"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0)
            });
            expCard.Child = expStack;
            left.Children.Add(expCard);
        }

        left.Children.Add(ScenarioHeading("What you will learn"));
        for (var index = 0; index < scenario.Learn.Count; index++)
        {
            var line = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13.5, Margin = new Thickness(0, 0, 0, 4) };
            Gloss(line, scenario.Learn[index].Text);
            line.Inlines.InsertBefore(line.Inlines.FirstInline, new Run("✓  ") { Foreground = TealInk, FontWeight = FontWeights.SemiBold });
            AutomationProperties.SetAutomationId(line, "ScenarioLearn-" + index);
            AutomationProperties.SetName(line, scenario.Learn[index].Text);
            left.Children.Add(line);
        }

        left.Children.Add(ScenarioHeading("What Foundry builds"));
        var architecture = LabDesigner.Architecture(design);
        var os = design.TryGetValue(DesignAnswers.QuestionOsVersion, out var version) ? "Windows Server " + version : "Windows Server";
        var built = new TextBlock
        {
            Text = LabDesigner.Title(architecture) + " · " + (DesignAnswers.LabKeyAlgorithm(design) ?? "") + " · " + os,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap
        };
        AutomationProperties.SetAutomationId(built, "ScenarioArchitecture");
        left.Children.Add(built);
        var architectureSummary = Muted("", 12.5);
        Gloss(architectureSummary, LabDesigner.ArchitectureInfo(architecture).Summary);
        left.Children.Add(architectureSummary);
        if (HierarchyCallout(design, "ScenarioHierarchies") is { } hierarchies)
        {
            hierarchies.Margin = new Thickness(0, 8, 0, 0);
            left.Children.Add(hierarchies);
        }

        var names = string.Join(", ", LabInventory.Plan(design).ToBuild.Select(machine => machine.Name));
        var builds = Muted(Builds(design) + " · " + GuidedSteps(design) + " guided steps", 13);
        builds.Margin = new Thickness(0, 6, 0, 0);
        AutomationProperties.SetAutomationId(builds, "ScenarioBuilds");
        AutomationProperties.SetHelpText(builds, names);
        left.Children.Add(builds);
        var machines = Muted("Servers: " + names, 12);
        AutomationProperties.SetAutomationId(machines, "ScenarioMachines");
        left.Children.Add(machines);

        var right = new StackPanel();
        right.Children.Add(new TextBlock
        {
            Text = "BEFORE YOU START",
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("Muted"),
            Margin = new Thickness(0, 0, 0, 4)
        });
        var boundary = new TextBlock
        {
            Text = "Foundry writes the scripts and guides; you read them and run them yourself, in a lab kept apart from production. The first step asks you to confirm that.",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12.5,
            Margin = new Thickness(0, 0, 0, 8)
        };
        AutomationProperties.SetAutomationId(boundary, "ScenarioBoundary");
        right.Children.Add(boundary);
        var warnings = AdviceWarnings(recommendation);
        var first = 0;
        foreach (var group in LabAdvisor.Grouped(warnings))
        {
            right.Children.Add(AdviceGroupBlock(group, first));
            first += group.Notes.Count;
        }

        if (warnings.Count == 0)
        {
            var none = Muted("Everything this lab needs is generated, and none of it is experimental.", 12.5);
            AutomationProperties.SetAutomationId(none, "ScenarioNoWarnings");
            none.Margin = new Thickness(0, 0, 0, 4);
            right.Children.Add(none);
        }

        var start = new Button
        {
            Content = "Start this lab  ›",
            Style = Chip("ChipButtonPrimary"),
            FontSize = 14,
            Padding = new Thickness(16, 7, 16, 7),
            Margin = new Thickness(0, 10, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ToolTip = "Name the lab and open it. Every answer stays editable in the lab."
        };
        AutomationProperties.SetAutomationId(start, "ScenarioStart");
        start.Click += (_, _) =>
        {
            _startDesign = design;
            _customizeOpen = false;
            DesignerContinue();
            // Set after naming opens, so Back from naming returns here.
            _scenarioShown = id;
        };
        right.Children.Add(start);
        var customize = new Button
        {
            Content = "Customize first",
            Style = Chip("ChipButtonMuted"),
            Padding = new Thickness(12, 4, 12, 4),
            Margin = new Thickness(0, 5, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ToolTip = "Open the lab designer with this lab: change the architecture, key families and capabilities."
        };
        AutomationProperties.SetAutomationId(customize, "ScenarioCustomize");
        customize.Click += (_, _) =>
        {
            _startDesign = design;
            _customizeOpen = false;
            ShowLabs();
        };
        right.Children.Add(customize);

        var card = new Border
        {
            Background = Brushes.White,
            BorderBrush = (Brush)FindResource("Line"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16, 12, 16, 12),
            VerticalAlignment = VerticalAlignment.Top,
            Child = right
        };

        if (_homeColumns > 1)
        {
            host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(360) });
            card.Margin = new Thickness(0, 14, 0, 0);
            Grid.SetColumn(card, 2);
        }
        else
        {
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            card.Margin = new Thickness(0, 14, 0, 0);
            Grid.SetRow(card, 1);
        }

        host.Children.Add(left);
        host.Children.Add(card);
    }

    private static readonly TextDecorationCollection GlossaryUnderline = GlossaryLine();

    private static TextDecorationCollection GlossaryLine()
    {
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(0x5C, 0x8F, 0x8C)), 1) { DashStyle = DashStyles.Dot };
        pen.Freeze();
        var collection = new TextDecorationCollection { new TextDecoration(TextDecorationLocation.Underline, pen, 1, TextDecorationUnit.FontRecommended, TextDecorationUnit.FontRecommended) };
        collection.Freeze();
        return collection;
    }

    /// <summary>
    /// Fills a text block with text whose PKI terms are underlined with dots and show their meaning on hover, from
    /// <see cref="PkiGlossary"/>. The block's text, and so its accessible name, stays the same.
    /// </summary>
    private static void Gloss(TextBlock block, string text)
    {
        block.Inlines.Clear();
        foreach (var part in PkiGlossary.Mark(text))
        {
            if (part.Term is not { } term)
            {
                block.Inlines.Add(new Run(part.Text));
                continue;
            }

            var run = new Run(part.Text)
            {
                TextDecorations = GlossaryUnderline,
                Cursor = System.Windows.Input.Cursors.Help,
                ToolTip = term.Term + ": " + term.Meaning
            };
            ToolTipService.SetInitialShowDelay(run, 250);
            block.Inlines.Add(run);
        }
    }

    private TextBlock ScenarioHeading(string text) => new()
    {
        Text = text.ToUpperInvariant(),
        FontSize = 11,
        FontWeight = FontWeights.SemiBold,
        Foreground = (Brush)FindResource("Muted"),
        Margin = new Thickness(0, 16, 0, 5)
    };
}
