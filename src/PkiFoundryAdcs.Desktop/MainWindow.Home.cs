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
        DesignNotesButton.Visibility = page == LabsPanel ? Visibility.Visible : Visibility.Collapsed;
        if (page == LabsPanel)
            RefreshNotes();
        else
            ShowNotes(false);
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
        _setupPage = null;
        _returnPage = SetupPage.Goal;
        _knownDomain = null;
        ShowStartPage(HomePanel, header: true);
        _pendingDesign = null;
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
        host.Children.Add(new TextBlock { Text = "What would you like to explore?", FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0) });
        var intro = Muted("Choose a starting point. Preview the requirements, then tailor the design with guided setup or the advanced designer.", 12.5);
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

        void Track(string title, string caption, params string[] ids)
        {
            host.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 7, 0, 0) });
            var hint = Muted(caption, 12.5);
            hint.Margin = new Thickness(0, 1, 0, 6);
            host.Children.Add(hint);
            var tiles = new UniformGrid { Columns = _homeColumns == 1 ? 1 : ids.Length, Margin = new Thickness(0, 0, -10, 2) };
            foreach (var id in ids) tiles.Children.Add(ExperimentTile(id));
            host.Children.Add(tiles);
        }
        Track("Explore post-quantum PKI", "Start with one workgroup server or rehearse enterprise issuance with a separate offline root.",
            LabScenarios.FirstCa, LabScenarios.IntegratedPqc, LabScenarios.HardenedPqc);
        Track("Explore enterprise PKI", "Rehearse a root key ceremony alone or with your team, start with enrollment, or practice the full operational workflow.",
            LabScenarios.RootCeremony, LabScenarios.Directory, LabScenarios.Enterprise, LabScenarios.Hardened);

        host.Children.Add(HomeHeading("Have a different goal?", null, null));
        var useCases = new Button
        {
            Content = "Combine use cases  ›",
            Style = Chip("ChipButtonPrimary"),
            FontSize = 14,
            Padding = new Thickness(16, 6, 16, 6),
            Margin = new Thickness(0, 0, 8, 0),
            ToolTip = "Choose what the lab should let you do. Foundry recommends the hierarchy and key families."
        };
        AutomationProperties.SetAutomationId(useCases, "HomeUseCases");
        useCases.Click += (_, _) =>
        {
            _useCases.Clear();
            _startDesign = null;
            _startingKeys = null;
            ShowDiscover();
        };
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
            {
                _startingKeys = null;
                _startDesign = NewDesign();
            }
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
        var tier = LabDesigner.Architecture(design) is LabPresets.SingleTier or LabPresets.Ceremony ? "1 tier" : "2 tiers";
        row.Children.Add(TraitTag("\uE81E", LabRootCeremony.IsOn(design) ? "Root only" : tier, LabRootCeremony.IsOn(design)
            ? "One offline root. It signs a sample request, and there is no issuing CA."
            : tier == "1 tier"
            ? "One CA. The root is online and issues certificates itself."
            : "An offline root and an enterprise issuing CA."));
        var key = LabDesigner.Architecture(design) == LabPresets.Hardened && LabHierarchies.AnyMlDsa(design)
            ? ("HSM KSP required", "Choose an ML-DSA capable hardware provider for each CA.") : LabKeyStorage.Choice(design) switch
        {
            LabKeyStorage.Custom => ("Hardware planned", "Verify the provider and algorithm on each CA before installation."),
            LabKeyStorage.QuasiHardware => ("Software, then hardware", "Classical keys start in software, then a later script binds them. ML-DSA stays in software."),
            _ => ("Software default", "CA keys use the Microsoft Software Key Storage Provider unless you select a different provider.")
        };
        row.Children.Add(TraitTag("\uE192", key.Item1, key.Item2));
        if (LabRatification.IsRequired(design))
            row.Children.Add(TraitTag("\uE716", "Witnessed", "Build steps ask for an independent witness, and the root has a key ceremony."));
        else if (LabDesigner.Has(LabDesigner.KeyCeremony, design))
            row.Children.Add(TraitTag("\uE8A5", "Key ceremony", LabSeals.IsOn(design)
                ? "The steps that create, use or copy a CA key are witnessed and sealed. Other steps are not."
                : "The root key ceremony is part of this lab."));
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

    /// <summary>Show stable design traits here. The preview and designer estimate resources from the actual inventory.</summary>
    private Button ExperimentTile(string id)
    {
        var title = LabScenarios.All.Single(item => item.Id == id).Title;
        var (goal, glyph, kind) = id switch
        {
            LabScenarios.FirstCa => ("Issue and inspect a signed certificate on one workgroup server.", "\uE8D7", "Single-tier"),
            LabScenarios.RootCeremony => ("From charter to closeout: root key, signing, CRL, backup and restore.", "\uE8A5", "One machine"),
            LabScenarios.IntegratedPqc => ("Build an offline root and enterprise issuer for a code signing pilot.", "\uE8AB", "Two-tier"),
            LabScenarios.HardenedPqc => ("Rehearse a witnessed ceremony with a compatible HSM KSP on each CA.", "\uE72E", "Two-tier · HSM"),
            LabScenarios.Directory => ("Issue and check a domain controller certificate using one RSA hierarchy.", "\uE968", "Core services"),
            LabScenarios.Enterprise => ("Practice enrollment, revocation and backup with parallel classical chains.", "\uE81E", "Full lab"),
            LabScenarios.Hardened => ("Plan hardware keys, isolate administration and rehearse a witnessed ceremony.", "\uE72E", "Witnessed"),
            _ => throw new ArgumentOutOfRangeException(nameof(id))
        };
        var facts = id switch
        {
            LabScenarios.FirstCa => "Online root · No AD",
            LabScenarios.RootCeremony => "Offline root · Solo or team",
            LabScenarios.IntegratedPqc => "Offline root · New or existing AD",
            LabScenarios.HardenedPqc => "Hardware keys · Witnessed ceremony",
            LabScenarios.Directory => "RSA · New or existing AD",
            LabScenarios.Enterprise => "RSA + ECDSA · Operations",
            _ => "RSA + ECDSA · Hardware keys"
        };
        var body = new DockPanel();
        var tags = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(tags, Dock.Top);
        var category = TraitTag(glyph, kind, goal);
        category.HorizontalAlignment = HorizontalAlignment.Left;
        tags.Children.Add(category);
        body.Children.Add(tags);
        var label = new TextBlock { Text = facts, TextWrapping = TextWrapping.Wrap, FontSize = 12,
            FontWeight = FontWeights.SemiBold, Foreground = TealInk, Margin = new Thickness(0, 6, 0, 0) };
        AutomationProperties.SetAutomationId(label, "ScenarioFacts-" + id);
        DockPanel.SetDock(label, Dock.Bottom);
        body.Children.Add(label);
        var description = new StackPanel();
        description.Children.Add(new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap, FontSize = 15,
            FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 3) });
        description.Children.Add(Muted(goal, 12.5));
        body.Children.Add(description);
        var tile = SelectionCard(body, false, "Scenario_" + id.Replace('-', '_'), "Scenario-" + id, title,
            facts + " · " + goal, goal);
        tile.Margin = new Thickness(0, 0, 10, 8);
        tile.VerticalContentAlignment = VerticalAlignment.Stretch;
        tile.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        tile.Click += (_, _) => { ShowScenario(id); };
        return tile;
    }

    private static SolidColorBrush ScoreRingBrush(int score) =>
        score >= 85 ? Freeze("#059669")
        : score >= 70 ? Freeze("#0F766E")
        : score >= 45 ? Freeze("#D97706")
        : Freeze("#DC2626");

    /// <summary>
    /// Renders the circular PKI Security Posture ring gauge (rounded stroke caps over a muted track) matching
    /// the HTML report's score ring, shared by Assess mode and the Lab Report.
    /// </summary>
    private Grid BuildScoreRing(int score, double size, double stroke, string? subtitle = null, string? scoreAutomationId = null, bool scored = true)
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
            Text = scored ? score.ToString(System.Globalization.CultureInfo.InvariantCulture) : "–",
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

    /// <summary>The scenario page on screen, so a resize can draw it again.</summary>
    private string? _scenarioPage;

    private void ShowScenario(string id)
    {
        ShowStartPage(ScenarioPanel, header: true);
        _pendingDesign = null;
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
        var planned = PlanFor(design);
        heading.Children.Add(TimeTag(planned.Time(planned.Parts).Text, "The time its " + planned.Steps + " steps take, as an estimate. " + LabTimes.Note));
        left.Children.Add(heading);
        left.Children.Add(ScenarioTraitRow(design));
        var summary = Muted(scenario.Summary, 14);
        Gloss(summary, scenario.Summary);
        AutomationProperties.SetAutomationId(summary, "ScenarioSummary");
        left.Children.Add(summary);
        left.Children.Add(Muted(LabTimes.Note + " You can stop at " + (planned.Parts.Count == 1 ? "one point" : planned.Parts.Count + " points") + ": " + string.Join(", ", planned.Parts.Select(part => part.Title)) + ".", 12));

        if (scenario.Explanation is { } explanation)
        {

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
                Text = "Next steps · " + explanation.WhatIsLeftOut,
                FontSize = 11.5,
                Foreground = Freeze("#92400E"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0)
            });
            expCard.Child = expStack;
            left.Children.Add(new Expander { Header = "Why this design?  ·  Decisions and optional exercises", Content = expCard, Margin = new Thickness(0, 10, 0, 2) });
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
        var builds = Muted(Builds(design) + " · " + planned.Steps + " guided steps", 13);
        builds.Margin = new Thickness(0, 6, 0, 0);
        AutomationProperties.SetAutomationId(builds, "ScenarioBuilds");
        AutomationProperties.SetHelpText(builds, names);
        left.Children.Add(builds);
        var machines = Muted("Servers: " + names, 12);
        AutomationProperties.SetAutomationId(machines, "ScenarioMachines");
        left.Children.Add(machines);

        if (id is LabScenarios.FirstCa or LabScenarios.PostQuantum)
        {
            var signing = LabScenarios.Apply(_workspace.Catalog, NewDesign(), LabScenarios.IntegratedPqc);
            left.Children.Add(ScenarioHeading("Need an offline root and an online issuer?"));
            left.Children.Add(Muted("Foundry currently generates an enterprise issuer with Active Directory. A two-CA workgroup build is not available. The smaller AD design uses one ML-DSA chain and a classical signing key on the test certificate.", 12.5));
            var edit = new Button { Content = "Review signing lab  ›  " + Builds(signing), Style = Chip("ChipButtonAccent"),
                HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
            AutomationProperties.SetAutomationId(edit, "ScenarioSigning");
            edit.Click += (_, _) =>
            {
                _setupPage = SetupPage.Goal;
                _startDesign = signing;
                _startingKeys = null;
                _customizeOpen = false;
                ShowLabs();
            };
            left.Children.Add(edit);
        }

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
        if (id == LabScenarios.FirstCa)
        {
            right.Children.Add(ScenarioHeading("Your first result"));
            right.Children.Add(Muted("Open pqc-test.cer in Inspect a certificate. For hardware, confirm the vendor’s Windows KSP, device access and fees first. Cloud access requires a connected lab. A simulator only demonstrates software behavior.", 12.5));
        }
        var warnings = AdviceWarnings(recommendation);
        if (warnings.Count > 0) right.Children.Add(new Border { Height = 8 });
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
            Content = "Guided setup  ›",
            Style = Chip("ChipButtonPrimary"),
            FontSize = 14,
            Padding = new Thickness(16, 7, 16, 7),
            Margin = new Thickness(0, 10, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ToolTip = "Review the recommended choices one page at a time."
        };
        AutomationProperties.SetAutomationId(start, "ScenarioStart");
        start.Click += (_, _) =>
        {
            _startingKeys = null;
            _startDesign = design;
            _customizeOpen = false;
            _setupPage = SetupPage.Goal;
            ShowLabs();
        };
        right.Children.Add(start);
        if (id == LabScenarios.FirstCa)
        {
            var hardware = new Button { Content = "Choose an HSM and review  ›", Style = Chip("ChipButtonAccent"),
                Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(10, 6, 10, 6) };
            AutomationProperties.SetAutomationId(hardware, "ScenarioHardware");
            hardware.Click += (_, _) => ChooseExperimentHsm(design);
            right.Children.Add(hardware);
        }
        var customize = new Button
        {
            Content = "Advanced designer",
            Style = Chip("ChipButtonMuted"),
            Padding = new Thickness(12, 4, 12, 4),
            Margin = new Thickness(0, 5, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ToolTip = "Open the lab designer with this lab: change the architecture, key families and capabilities."
        };
        AutomationProperties.SetAutomationId(customize, "ScenarioCustomize");
        customize.Click += (_, _) =>
        {
            _setupPage = null;
            _startingKeys = null;
            _startDesign = design;
            _customizeOpen = false;
            ShowLabs();
        };
        right.Children.Add(customize);
        var back = new Button { Content = "‹  All experiments", Style = Chip("ChipButtonMuted"),
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
        AutomationProperties.SetAutomationId(back, "ScenarioBrowse");
        back.Click += (_, _) => ShowHome();
        right.Children.Add(back);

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
