using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using PkiFoundryAdcs.Domain;
using Microsoft.Win32;

namespace PkiFoundryAdcs.Desktop;

/// <summary>
/// Welcome Gate ("Assess" vs. "Design &amp; Build") and the Collapsible Guided PKI Assessment workspace.
/// Each of the 5 assessment sections can be expanded inline OR opened in a dedicated Guided Assessment
/// popup that blends optional scoped read-only scripts (AD Trust &amp; CA Inventory, On/Off-Network
/// Revocation Verification, Per-CA Host Controls) with tri-state Yes / No / Unsure answers.
/// </summary>
public partial class MainWindow
{
    private static readonly string[] AssessSectionOrder = ["sec-ca", "sec-rev", "sec-dr", "sec-host", "sec-gov"];
    private PkiAssessmentProfile _assessment = new();
    private readonly HashSet<string> _assessExpandedSections = new(StringComparer.Ordinal) { "sec-ca" };
    private readonly HashSet<string> _assessCompletedSections = new(StringComparer.Ordinal);
    private readonly HashSet<string> _assessExpandedPriorities = new(StringComparer.Ordinal);
    private bool _assessShowAllPriorities;

    private void MarkAssessSectionReviewed(string sectionId)
    {
        _assessCompletedSections.Add(sectionId);
        _assessExpandedSections.Remove(sectionId);
        // Auto-expand the next unreviewed section in sequence
        var idx = Array.IndexOf(AssessSectionOrder, sectionId);
        if (idx >= 0)
        {
            for (var i = idx + 1; i < AssessSectionOrder.Length; i++)
            {
                if (!_assessCompletedSections.Contains(AssessSectionOrder[i]))
                {
                    _assessExpandedSections.Add(AssessSectionOrder[i]);
                    break;
                }
            }
        }
        RenderAssess();
    }

    private void ShowWelcome()
    {
        ShowStartPage(WelcomePanel, header: true);
        _pendingDesign = null;
        _homeColumns = HomeColumns();
        RenderWelcome();
        UpdateOpenLabsButton();
    }

    private void ShowAssess()
    {
        ShowStartPage(AssessPanel, header: true);
        RenderAssess();
        UpdateOpenLabsButton();
    }

    private void RenderWelcome()
    {
        var host = WelcomeHost;
        host.Children.Clear();

        var headerBlock = new Border
        {
            BorderBrush = (Brush)FindResource("Line"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(0, 10, 0, 14),
            Margin = new Thickness(0, 4, 0, 18)
        };
        var heroStack = new StackPanel();
        heroStack.Children.Add(new TextBlock
        {
            Text = "How would you like to work with PKI today?",
            FontSize = 22,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("Ink"),
            TextWrapping = TextWrapping.Wrap
        });
        heroStack.Children.Add(new TextBlock
        {
            Text = "Review a PKI you already run, or build an isolated AD CS lab. Foundry writes the scripts. You read them and run them.",
            FontSize = 13,
            Foreground = (Brush)FindResource("Muted"),
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 920,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 4, 0, 0)
        });
        headerBlock.Child = heroStack;
        host.Children.Add(headerBlock);

        var columns = StartArea.ActualWidth is > 0 and < 820 ? 1 : 2;
        var cards = new UniformGrid { Columns = columns, Margin = new Thickness(0, 0, -14, 16) };

        cards.Children.Add(WelcomeModeCard(
            automationId: "WelcomeAssess",
            accentHex: "#0369A1",
            pillText: "REVIEW · READ-ONLY",
            pillBgHex: "#E0F2FE",
            pillInkHex: "#075985",
            iconGlyph: "\uE9D9",
            title: "Assess an existing PKI",
            subtitle: "Answer what you know, and import read-only results for the rest. Foundry scores it and lists what to check next.",
            bullets:
            [
                "Find old, weak or retired CAs that Active Directory still trusts",
                "Check that computers can reach your CRLs and OCSP",
                "Export a report with a score and a checklist"
            ],
            ctaText: "Start an assessment  \u203A",
            primaryCta: false,
            duration: "< 30 min",
            durationTip: "Most assessments take less than half an hour.",
            onClick: ShowAssess));

        cards.Children.Add(WelcomeModeCard(
            automationId: "WelcomeDesignBuild",
            accentHex: "#0F766E",
            pillText: "DESIGN, BUILD & TEST · ISOLATED LAB",
            pillBgHex: "#CCFBF1",
            pillInkHex: "#115E59",
            iconGlyph: "\uE90F",
            title: "Explore PKI in a lab",
            subtitle: "Choose a goal and what you already have. Foundry guides you through each step, with places to stop.",
            bullets:
            [
                "Learn or test enrollment, hardware keys or ML-DSA certificates",
                "Rehearse a root key ceremony, alone or with your team",
                "Prepare for production, and take the plan with you"
            ],
            ctaText: "Explore labs  ›",
            primaryCta: true,
            duration: "At your pace",
            durationTip: "Each lab shows its infrastructure and estimated hands-on time.",
            onClick: ShowHome));

        host.Children.Add(cards);

        var now = DateTimeOffset.Now;
        var saved = _projectItems.Where(item => item.CanOpen).ToList();
        if (saved.Count > 0)
        {
            var all = new Button
            {
                Content = "All labs (" + saved.Count + ")  \u203A",
                Style = Chip("ChipButtonMuted"),
                Padding = new Thickness(10, 2, 10, 2),
                ToolTip = "Every lab saved on this computer, with an overview of each."
            };
            AutomationProperties.SetAutomationId(all, "WelcomeAllLabs");
            all.Click += (_, _) => ShowOpen();
            host.Children.Add(HomeHeading("Continue a saved lab", null, all));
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
                Margin = new Thickness(0, 0, 0, 8),
                Child = rows
            });
        }
    }

    private Border WelcomeModeCard(
        string automationId,
        string accentHex,
        string pillText,
        string pillBgHex,
        string pillInkHex,
        string iconGlyph,
        string title,
        string subtitle,
        IReadOnlyList<string> bullets,
        string ctaText,
        bool primaryCta,
        string? duration = null,
        string? durationTip = null,
        Action onClick = null!)
    {
        var accent = Freeze(accentHex);
        var inner = new DockPanel();

        var cta = new Button
        {
            Content = ctaText,
            Style = Chip(primaryCta ? "ChipButtonPrimary" : "ChipButtonAccent"),
            FontSize = 14,
            Padding = new Thickness(18, 8, 18, 8),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 14, 0, 0)
        };
        AutomationProperties.SetAutomationId(cta, automationId);
        cta.Click += (_, _) => onClick();
        DockPanel.SetDock(cta, Dock.Bottom);
        inner.Children.Add(cta);

        var body = new StackPanel();

        var topRow = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var iconBox = new Border
        {
            Width = 38,
            Height = 38,
            CornerRadius = new CornerRadius(10),
            Background = Freeze(pillBgHex),
            Margin = new Thickness(0, 0, 12, 0),
            Child = new TextBlock
            {
                Text = iconGlyph,
                FontFamily = IconFont,
                FontSize = 18,
                Foreground = accent,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        DockPanel.SetDock(iconBox, Dock.Left);
        topRow.Children.Add(iconBox);

        var badgeWrap = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var badgeRow = new WrapPanel { Orientation = Orientation.Horizontal };
        badgeRow.Children.Add(new Border
        {
            Background = Freeze(pillBgHex),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 2, 8, 2),
            Margin = new Thickness(0, 0, 6, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = new TextBlock
            {
                Text = pillText,
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Freeze(pillInkHex)
            }
        });
        if (!string.IsNullOrWhiteSpace(duration))
            badgeRow.Children.Add(TimeTag(duration, durationTip ?? duration));
        badgeWrap.Children.Add(badgeRow);
        badgeWrap.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 19,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 4, 0, 0)
        });
        topRow.Children.Add(badgeWrap);
        body.Children.Add(topRow);

        body.Children.Add(new TextBlock
        {
            Text = subtitle,
            FontSize = 13,
            Foreground = (Brush)FindResource("Muted"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        });

        foreach (var item in bullets)
        {
            var bRow = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
            var check = new TextBlock
            {
                Text = "\u2713",
                FontWeight = FontWeights.Bold,
                Foreground = accent,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Top
            };
            DockPanel.SetDock(check, Dock.Left);
            bRow.Children.Add(check);
            bRow.Children.Add(new TextBlock
            {
                Text = item,
                FontSize = 12.5,
                TextWrapping = TextWrapping.Wrap
            });
            body.Children.Add(bRow);
        }

        inner.Children.Add(body);

        var card = new Border
        {
            Background = Brushes.White,
            BorderBrush = (Brush)FindResource("Line"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Margin = new Thickness(0, 0, 14, 14),
            Child = new DockPanel()
        };
        var stripe = new Border
        {
            Height = 4,
            Background = accent,
            CornerRadius = new CornerRadius(12, 12, 0, 0)
        };
        DockPanel.SetDock(stripe, Dock.Top);
        ((DockPanel)card.Child).Children.Add(stripe);
        var pad = new Border { Padding = new Thickness(20, 18, 20, 18), Child = inner };
        ((DockPanel)card.Child).Children.Add(pad);
        return card;
    }

    private bool _compareHardened;

    private void RenderAssess()
    {
        var host = AssessHost;
        host.Children.Clear();

        var scorecard = LabScorecard.EvaluateAssessment(_assessment, _compareHardened && _project?.Hardened != null && CaPreflight.Applies(_project) ? _project : null);

        // Top Header Bar with Environment Name + Quick Import + Reset
        var topHead = new DockPanel { Margin = new Thickness(0, 8, 0, 4) };
        var topActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        var inspect = new Button { Content = "Inspect a certificate", Style = Chip("ChipButtonMuted"), Margin = new Thickness(0, 0, 6, 0) };
        AutomationProperties.SetAutomationId(inspect, "AssessInspect");
        inspect.Click += (_, _) => InspectCertificate();
        topActions.Children.Add(inspect);
        var quickImportBtn = new Button
        {
            Content = _assessment.DataCollectionImported ? "Import / merge JSON..." : "Import collector JSON...",
            Style = Chip("ChipButtonAccent"),
            Padding = new Thickness(10, 4, 10, 4),
            Margin = new Thickness(0, 0, 8, 0),
            ToolTip = "Import one or more JSON files that Get-PkiPostureAssessment.ps1 wrote."
        };
        AutomationProperties.SetAutomationId(quickImportBtn, "AssessImportJsonButton");
        quickImportBtn.Click += (_, _) => ImportAssessmentJsonFiles();
        topActions.Children.Add(quickImportBtn);

        var resetBtn = new Button
        {
            Content = "Reset",
            Style = Chip("ChipButtonMuted"),
            Padding = new Thickness(10, 4, 10, 4),
            ToolTip = "Clear all answers, discovered CAs, probes, and imported JSON to start a fresh assessment."
        };
        AutomationProperties.SetAutomationId(resetBtn, "AssessResetButton");
        resetBtn.Click += (_, _) =>
        {
            _assessment = new PkiAssessmentProfile();
            _assessCompletedSections.Clear();
            _assessExpandedPriorities.Clear();
            _assessShowAllPriorities = false;
            _assessExpandedSections.Clear();
            _assessExpandedSections.Add("sec-ca");
            StatusText.Text = "Reset PKI assessment to defaults.";
            RenderAssess();
        };
        topActions.Children.Add(resetBtn);
        DockPanel.SetDock(topActions, Dock.Right);
        topHead.Children.Add(topActions);

        topHead.Children.Add(new TextBlock
        {
            Text = "Assess an existing PKI",
            FontSize = 22,
            FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center
        });
        host.Children.Add(topHead);

        host.Children.Add(new TextBlock
        {
            Text = "Open a section to answer it, or use its guided assessment to run read-only scripts and import the results. Anything left Unsure goes on the report as something to verify.",
            FontSize = 13,
            Foreground = (Brush)FindResource("Muted"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        });

        // Two-column main area: Left = Environment bar + 5 Collapsible Sections, Right = Live 7-Pillar Scorecard
        var wide = StartArea.ActualWidth == 0 || StartArea.ActualWidth >= 960;
        var grid = new Grid();
        if (wide)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.38, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
        }

        var leftCol = new StackPanel();
        leftCol.Children.Add(BuildAssessEnvironmentStrip());
        leftCol.Children.Add(BuildAssessSection1CaInventory());
        foreach (var key in _assessment.KeyObservations)
            leftCol.Children.Add(new Expander
            {
                Header = Muted($"Key · {key.Status} · {key.Title}", 14),
                Margin = new Thickness(0, 0, 0, 8),
                IsExpanded = key.Risk,
                Content = Muted(key.Summary + "\n\n" + key.Details, 13)
            });
        leftCol.Children.Add(BuildAssessSection2Revocation());
        leftCol.Children.Add(BuildAssessSection3DisasterResiliency(scorecard));
        leftCol.Children.Add(BuildAssessSection4HostControls());
        leftCol.Children.Add(BuildAssessSection5Governance());

        var rightCol = new StackPanel();
        if (_project?.Hardened != null && CaPreflight.Applies(_project))
        {
            var compare = new Button { Content = (_compareHardened ? "Hide" : "Compare") + " separate Hardened lab · " + _project.Name };
            compare.Click += (_, _) => { _compareHardened = !_compareHardened; RenderAssess(); };
            rightCol.Children.Add(compare);
            if (scorecard.Hardened != null) rightCol.Children.Add(PolicyPanel(scorecard.Hardened));
        }
        rightCol.Children.Add(BuildAssessLiveScorecardCard(scorecard));

        if (wide)
        {
            Grid.SetColumn(leftCol, 0);
            Grid.SetColumn(rightCol, 2);
            grid.Children.Add(leftCol);
            grid.Children.Add(rightCol);
        }
        else
        {
            var stack = new StackPanel();
            stack.Children.Add(rightCol);
            stack.Children.Add(leftCol);
            grid.Children.Add(stack);
        }

        host.Children.Add(grid);
    }

    private Border BuildAssessEnvironmentStrip()
    {
        var row = new DockPanel();
        var rightTools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        var reviewedCount = _assessCompletedSections.Count;
        var progPill = MiniPill(
            $"{reviewedCount} / {AssessSectionOrder.Length} reviewed",
            reviewedCount == AssessSectionOrder.Length ? "#DCFCE7" : "#F1F5F9",
            reviewedCount == AssessSectionOrder.Length ? "#166534" : "#475569");
        progPill.VerticalAlignment = VerticalAlignment.Center;
        progPill.Margin = new Thickness(0, 0, 8, 0);
        rightTools.Children.Add(progPill);

        var expandToggle = new Button
        {
            Content = _assessExpandedSections.Count >= AssessSectionOrder.Length ? "Collapse all" : "Expand all",
            Style = Chip("ChipButtonMuted"),
            Padding = new Thickness(9, 3, 9, 3),
            VerticalAlignment = VerticalAlignment.Center
        };
        expandToggle.Click += (_, _) =>
        {
            if (_assessExpandedSections.Count >= AssessSectionOrder.Length)
                _assessExpandedSections.Clear();
            else
                foreach (var id in AssessSectionOrder)
                    _assessExpandedSections.Add(id);
            RenderAssess();
        };
        rightTools.Children.Add(expandToggle);
        DockPanel.SetDock(rightTools, Dock.Right);
        row.Children.Add(rightTools);

        var envLbl = new TextBlock
        {
            Text = "Environment:",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("Muted"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };
        DockPanel.SetDock(envLbl, Dock.Left);
        row.Children.Add(envLbl);

        var envBox = new TextBox
        {
            Text = _assessment.EnvironmentName,
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(6, 3, 6, 3)
        };
        AutomationProperties.SetAutomationId(envBox, "AssessEnvironmentName");
        envBox.LostFocus += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(envBox.Text) && envBox.Text.Trim() != _assessment.EnvironmentName)
            {
                _assessment.EnvironmentName = envBox.Text.Trim();
                RenderAssess();
            }
        };
        row.Children.Add(envBox);

        return new Border
        {
            Background = Brushes.White,
            BorderBrush = (Brush)FindResource("Line"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 10, 14, 10),
            Margin = new Thickness(0, 0, 0, 10),
            Child = row
        };
    }

    private Border BuildCollapsibleSectionCard(
        string sectionId,
        string numberBadge,
        string title,
        string subtitle,
        string statusText,
        string statusBgHex,
        string statusInkHex,
        string guidedButtonText,
        Action onOpenGuided,
        UIElement bodyContent)
    {
        var expanded = _assessExpandedSections.Contains(sectionId);
        var reviewed = _assessCompletedSections.Contains(sectionId);
        var container = new StackPanel();

        var header = new DockPanel();

        var guideBtn = new Button
        {
            Content = guidedButtonText,
            Style = Chip("ChipButtonAccent"),
            FontSize = 11.5,
            Padding = new Thickness(10, 4, 10, 4),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0)
        };
        AutomationProperties.SetAutomationId(guideBtn, "AssessGuide_" + sectionId);
        guideBtn.Click += (_, _) => onOpenGuided();
        DockPanel.SetDock(guideBtn, Dock.Right);
        header.Children.Add(guideBtn);

        if (reviewed)
        {
            var revPill = MiniPill("Reviewed \u2713", "#DCFCE7", "#166534");
            revPill.VerticalAlignment = VerticalAlignment.Center;
            revPill.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(revPill, Dock.Right);
            header.Children.Add(revPill);
        }

        var statusPill = new Border
        {
            Background = Freeze(statusBgHex),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 2, 8, 2),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
            Child = new TextBlock
            {
                Text = statusText,
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Freeze(statusInkHex)
            }
        };
        AutomationProperties.SetAutomationId(statusPill.Child, "AssessStatus_" + sectionId);
        DockPanel.SetDock(statusPill, Dock.Right);
        header.Children.Add(statusPill);

        // Clickable left header area to toggle expand/collapse
        var toggleBtn = new Button
        {
            Style = (Style)FindResource("RailButton"),
            HorizontalContentAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center
        };
        var leftDock = new DockPanel();
        var chevron = new TextBlock
        {
            Text = expanded ? "\u25BE" : "\u25B8",
            FontSize = 13,
            Foreground = (Brush)FindResource("Muted"),
            VerticalAlignment = VerticalAlignment.Center,
            Width = 16
        };
        DockPanel.SetDock(chevron, Dock.Left);
        leftDock.Children.Add(chevron);

        var numCircle = new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(11),
            Background = reviewed ? Freeze("#DCFCE7") : Freeze("#CCFBF1"),
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = reviewed ? "\u2713" : numberBadge,
                FontSize = 11.5,
                FontWeight = FontWeights.Bold,
                Foreground = reviewed ? Freeze("#166534") : TealInk,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        DockPanel.SetDock(numCircle, Dock.Left);
        leftDock.Children.Add(numCircle);

        var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titleStack.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("Ink")
        });
        titleStack.Children.Add(new TextBlock
        {
            Text = subtitle,
            FontSize = 11.5,
            Foreground = (Brush)FindResource("Muted"),
            TextWrapping = TextWrapping.Wrap
        });
        leftDock.Children.Add(titleStack);
        toggleBtn.Content = leftDock;
        AutomationProperties.SetAutomationId(toggleBtn, "AssessToggle_" + sectionId);
        AutomationProperties.SetName(toggleBtn, title + (expanded ? ", expanded" : ", collapsed"));
        toggleBtn.Click += (_, _) =>
        {
            if (!_assessExpandedSections.Remove(sectionId))
                _assessExpandedSections.Add(sectionId);
            RenderAssess();
        };
        header.Children.Add(toggleBtn);
        container.Children.Add(header);

        if (expanded)
        {
            var bodyWrap = new StackPanel();
            bodyWrap.Children.Add(bodyContent);

            var footer = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            if (reviewed)
            {
                var unmarkBtn = new Button
                {
                    Content = "Reopen (unmark reviewed)",
                    Style = Chip("ChipButtonMuted"),
                    FontSize = 11.5,
                    Padding = new Thickness(10, 3, 10, 3)
                };
                unmarkBtn.Click += (_, _) =>
                {
                    _assessCompletedSections.Remove(sectionId);
                    RenderAssess();
                };
                DockPanel.SetDock(unmarkBtn, Dock.Right);
                footer.Children.Add(unmarkBtn);
            }
            else
            {
                var markBtn = new Button
                {
                    Content = "Mark section reviewed  \u2713",
                    Style = Chip("ChipButtonPrimary"),
                    FontSize = 11.5,
                    Padding = new Thickness(12, 4, 12, 4),
                    ToolTip = "Mark this section reviewed, collapse it, and expand the next section."
                };
                AutomationProperties.SetAutomationId(markBtn, "AssessComplete_" + sectionId);
                markBtn.Click += (_, _) => MarkAssessSectionReviewed(sectionId);
                DockPanel.SetDock(markBtn, Dock.Right);
                footer.Children.Add(markBtn);
            }
            footer.Children.Add(new TextBlock
            {
                Text = reviewed ? "Reviewed. You can still change any answer above." : "Done with this section? Mark it reviewed to go to the next one.",
                FontSize = 11,
                Foreground = (Brush)FindResource("Muted"),
                VerticalAlignment = VerticalAlignment.Center
            });
            bodyWrap.Children.Add(footer);

            container.Children.Add(new Border
            {
                BorderBrush = Freeze("#EEF2F6"),
                BorderThickness = new Thickness(0, 1, 0, 0),
                Margin = new Thickness(0, 10, 0, 0),
                Padding = new Thickness(0, 10, 0, 0),
                Child = bodyWrap
            });
        }

        return new Border
        {
            Background = (!expanded && reviewed) ? Freeze("#F0FDF4") : Brushes.White,
            BorderBrush = expanded ? Freeze("#99F6E4") : reviewed ? Freeze("#BBF7D0") : (Brush)FindResource("Line"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 12, 14, 12),
            Margin = new Thickness(0, 0, 0, 10),
            Child = container
        };
    }

    private Border BuildAssessSection1CaInventory()
    {
        var body = new StackPanel();

        // High-priority findings banners when scripted evidence spots risks
        if (_assessment.UnaccountedRootSubCaCount > 0)
        {
            body.Children.Add(new Border
            {
                Background = Freeze("#FEF2F2"),
                BorderBrush = Freeze("#FECACA"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 0, 0, 8),
                Child = new TextBlock
                {
                    Text = $"The root CA issued {Words.Count(_assessment.RootIssuedSubCas.Count, "CA certificate")} that nobody revoked, but AD publishes {Words.Count(_assessment.ExpectedActiveSubCaCount, "active issuing CA")}. {_assessment.UnaccountedRootSubCaCount} unaccounted for. Open the guided assessment to see them.",
                    FontSize = 12,
                    Foreground = Freeze("#991B1B"),
                    TextWrapping = TextWrapping.Wrap
                }
            });
        }

        if (_assessment.TrustHygieneRiskCount > 0)
        {
            body.Children.Add(new Border
            {
                Background = Freeze("#FEF2F2"),
                BorderBrush = Freeze("#FECACA"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 0, 0, 8),
                Child = new TextBlock
                {
                    Text = $"AD trusts {Words.Count(_assessment.TrustHygieneRiskCount, "CA certificate")} that may be a risk: SHA-1, a weak key, expired, or retired. Open the guided assessment to sort them.",
                    FontSize = 12,
                    Foreground = Freeze("#991B1B"),
                    TextWrapping = TextWrapping.Wrap
                }
            });
        }

        if (_assessment.FlaggedTemplates.Count > 0)
        {
            body.Children.Add(new Border
            {
                Background = Freeze("#FFFBEB"),
                BorderBrush = Freeze("#FDE68A"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 0, 0, 8),
                Child = new TextBlock
                {
                    Text = $"{_assessment.FlaggedTemplates.Count} of {Words.Count(Math.Max(_assessment.PublishedTemplateTotal, _assessment.FlaggedTemplates.Count), "published template")} can issue certificates below CNSA 1.0: weak keys, SHA-1, or an old provider.",
                    FontSize = 12,
                    Foreground = Freeze("#92400E"),
                    TextWrapping = TextWrapping.Wrap
                }
            });
        }

        // Compact evidence summary strip (or tip to run Guided assessment)
        var uniqueAdCas = _assessment.GroupedAdTrustCas().Count;
        if (uniqueAdCas > 0)
        {
            var pills = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            pills.Children.Add(MiniPill(Words.Count(uniqueAdCas, "CA") + " in AD", "#E0F2FE", "#075985"));
            if (_assessment.PublishedTemplateTotal > 0)
                pills.Children.Add(MiniPill($"{_assessment.PublishedTemplateTotal} published templates ({_assessment.FlaggedTemplates.Count} flagged)", _assessment.FlaggedTemplates.Count > 0 ? "#FEF3C7" : "#DCFCE7", _assessment.FlaggedTemplates.Count > 0 ? "#92400E" : "#166534"));
            if (_assessment.RootIssuedSubCas.Count > 0)
                pills.Children.Add(MiniPill("Root CA: " + Words.Count(_assessment.RootIssuedSubCas.Count, "CA certificate") + " not revoked", _assessment.UnaccountedRootSubCaCount > 0 ? "#FEE2E2" : "#DCFCE7", _assessment.UnaccountedRootSubCaCount > 0 ? "#991B1B" : "#166534"));
            pills.Children.Add(MiniPill($"{_assessment.KeyAlgorithm} · {_assessment.RootValidityYears}y/{_assessment.IssuingValidityYears}y", "#F1F5F9", "#475569"));
            body.Children.Add(pills);
        }
        else
        {
            body.Children.Add(new Border
            {
                Background = Freeze("#F0F9FF"),
                BorderBrush = Freeze("#BAE6FD"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 0, 0, 8),
                Child = new TextBlock
                {
                    Text = "Answer below, or open the guided assessment to read AD, your templates and the root CA's records.",
                    FontSize = 11.5,
                    Foreground = Freeze("#075985"),
                    TextWrapping = TextWrapping.Wrap
                }
            });
        }

        // Pure Yes / No / Unsure posture questions (details & collection live in the Guided Popup — zero duplicate dropdowns!)
        body.Children.Add(AssessTriStateRow(
            "The root CA is offline",
            _assessment.OfflineRootIsolation,
            _assessment.IsObserved("offlineRootIsolation"),
            v =>
            {
                _assessment.OfflineRootIsolation = v;
                if (v == AssessAnswer.Yes && _assessment.Hierarchy is "ad-1" or "standalone-1") _assessment.Hierarchy = "ad-2";
                else if (v == AssessAnswer.No && _assessment.Hierarchy is "ad-2" or "ad-3") _assessment.Hierarchy = "ad-1";
                RenderAssess();
            },
            "The root key is on a standalone workgroup server with no network, in a 2-tier or 3-tier PKI."));

        body.Children.Add(AssessTriStateRow(
            "Every CA the root signed is accounted for",
            _assessment.RootSubCaLedgerReconciled,
            _assessment.IsObserved("rootSubCaLedgerReconciled"),
            v => { _assessment.RootSubCaLedgerReconciled = v; RenderAssess(); },
            "The root CA's own database lists no CA certificate you do not recognize. The RootAudit scope reads it for you."));

        body.Children.Add(AssessTriStateRow(
            "CAs and templates use RSA-3072 or ECDSA P-384 at least",
            _assessment.Cnsa10CryptoFloor,
            _assessment.IsObserved("meetsCnsa10Floor"),
            v =>
            {
                _assessment.Cnsa10CryptoFloor = v;
                if (v == AssessAnswer.Yes && _assessment.KeyAlgorithm is "RSA-2048" or "ECDSA-P256") _assessment.KeyAlgorithm = "ECDSA-P384";
                RenderAssess();
            },
            "Every active CA and published leaf template is at least RSA-3072 or ECDSA P-384. CNSA 1.0 also asks for SHA-384. RSA-2048 leaves are a compatibility limit, not a pass."));

        body.Children.Add(AssessTriStateRow(
            "An ML-DSA hierarchy is deployed or piloted",
            _assessment.ParallelMlDsa,
            _assessment.IsObserved("hasParallelMlDsa"),
            v => { _assessment.ParallelMlDsa = v; RenderAssess(); },
            "A post-quantum hierarchy runs beside the classical one. NIST IR 8547 plans to deprecate classical signatures from 2030 and disallow them after 2035."));

        body.Children.Add(AssessTriStateRow(
            "AD trusts no SHA-1, expired or retired CA",
            _assessment.CleanAdTrustStores,
            _assessment.IsObserved("cleanAdTrustStores"),
            v => { _assessment.CleanAdTrustStores = v; RenderAssess(); },
            "Covers the Certification Authorities, NTAuth, AIA and Enrollment Services containers."));

        body.Children.Add(AssessTriStateRow(
            "Online issuing CA keys are in hardware",
            _assessment.KeyProtection(false).Answer,
            _assessment.KeyObservations.Any(k => !k.Root) || _assessment.IsObserved("hardwareKeyProtection"),
            v =>
            {
                _assessment.HardwareKeyProtection = v;
                if (v == AssessAnswer.Yes && (string.IsNullOrWhiteSpace(_assessment.KspMode) || _assessment.KspMode == LabKeyStorage.Software))
                    _assessment.KspMode = LabKeyStorage.Custom;
                else if (v == AssessAnswer.No)
                    _assessment.KspMode = LabKeyStorage.Software;
                else if (v == AssessAnswer.Unsure)
                    _assessment.KspMode = "";
                RenderAssess();
            },
            "A software key can be copied off the server and used elsewhere, so it costs 10 points. Answer Yes for an HSM, smart card or vTPM. The guided assessment, step D, takes each issuing CA on its own."));

        body.Children.Add(AssessTriStateRow(
            "The offline root key's custody is confirmed",
            _assessment.KeyProtection(true).Answer,
            _assessment.KeyObservations.Any(k => k.Root) || _assessment.IsObserved("offlineRootKspMode"),
            v =>
            {
                _assessment.OfflineRootKeyProtection = v;
                if (v == AssessAnswer.Yes && string.IsNullOrWhiteSpace(_assessment.OfflineRootKeyMode))
                    _assessment.OfflineRootKeyMode = LabKeyStorage.Software;
                else if (v == AssessAnswer.Unsure)
                    _assessment.OfflineRootKeyMode = "";
                RenderAssess();
            },
            "Out of 4 points: 0 for a software key on a networked root, 1 once it is offline, 2 with a witnessed ceremony, 3 for a software key moved into hardware, 4 for one created in hardware."));

        body.Children.Add(AssessTriStateRow(
            "CA lifetimes fit the NIST 2030 and 2035 dates",
            _assessment.ValidityAligned,
            _assessment.IsObserved("validityAligned"),
            v => { _assessment.ValidityAligned = v; RenderAssess(); },
            "Each issuing CA expires before its root, and no RSA-2048 CA runs past 2030. The guided assessment shows the exact dates."));

        string statusText, statusBg, statusInk;
        if (_assessment.UnaccountedRootSubCaCount > 0)
        {
            statusText = _assessment.UnaccountedRootSubCaCount + " unaccounted for";
            statusBg = "#FEE2E2"; statusInk = "#991B1B";
        }
        else if (_assessment.TrustHygieneRiskCount > 0 || _assessment.HighRiskTemplateCount > 0)
        {
            statusText = Words.Count(_assessment.TrustHygieneRiskCount + _assessment.HighRiskTemplateCount, "risk");
            statusBg = "#FEE2E2"; statusInk = "#991B1B";
        }
        else
        {
            var sec1Answers = new[]
            {
                _assessment.OfflineRootIsolation, _assessment.RootSubCaLedgerReconciled, _assessment.Cnsa10CryptoFloor,
                _assessment.ParallelMlDsa, _assessment.CleanAdTrustStores, _assessment.KeyProtection(false).Answer,
                _assessment.KeyProtection(true).Answer, _assessment.ValidityAligned
            };
            (statusText, statusBg, statusInk) = SectionAnswerBadge(sec1Answers, uniqueAdCas > 0 ? Words.Count(uniqueAdCas, "CA") + " in AD" : null);
        }

        return BuildCollapsibleSectionCard(
            "sec-ca", "1",
            "CAs, trust and algorithms",
            "Which CAs you have, what AD trusts, and how strong their keys are.",
            statusText, statusBg, statusInk,
            "Guided assessment…",
            OpenAssessSection1Dialog,
            body);
    }

    private Border BuildAssessSection2Revocation()
    {
        var body = new StackPanel();

        if (_assessment.RevocationProbes.Count > 0)
        {
            var passCount = _assessment.RevocationProbes.Count(p => p.Reachable);
            var allOk = passCount == _assessment.RevocationProbes.Count;
            body.Children.Add(new Border
            {
                Background = allOk ? Freeze("#ECFDF5") : Freeze("#FEF2F2"),
                BorderBrush = allOk ? Freeze("#6EE7B7") : Freeze("#FECACA"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 0, 0, 8),
                Child = new TextBlock
                {
                    Text = $"{passCount} of {Words.Count(_assessment.RevocationProbes.Count, "revocation check")} passed. Open the guided assessment for details, or to check from outside your network.",
                    FontSize = 12,
                    Foreground = allOk ? Freeze("#065F46") : Freeze("#991B1B"),
                    TextWrapping = TextWrapping.Wrap
                }
            });
        }

        body.Children.Add(AssessTriStateRow(
            "CRLs and CA certificates are on a plain HTTP address",
            _assessment.HttpCdp,
            _assessment.IsObserved("hasHttpCdp"),
            v => { _assessment.HttpCdp = v; RenderAssess(); },
            "The CDP and AIA addresses have no spaces and don't need HTTPS. Any web server, object storage or CDN works."));
        body.Children.Add(AssessTriStateRow(
            "The issuing CAs have an Online Responder (OCSP)",
            _assessment.Ocsp,
            _assessment.IsObserved("hasOcsp"),
            v => { _assessment.Ocsp = v; RenderAssess(); },
            "OCSP answers for one certificate at a time, so clients don't download the whole CRL."));
        if (_assessment.ParallelMlDsa == AssessAnswer.Yes && _assessment.Ocsp == AssessAnswer.Yes)
            body.Children.Add(AssessTriStateRow(
                "ML-DSA certificates have their own Online Responder",
                _assessment.PqcOcsp,
                _assessment.IsObserved("hasPqcOcsp"),
                v => { _assessment.PqcOcsp = v; RenderAssess(); },
                "It signs with ML-DSA, apart from the RSA or ECDSA responder."));
        body.Children.Add(AssessTriStateRow(
            "CRLs overlap and publish automatically",
            _assessment.CrlAutomation,
            _assessment.IsObserved("hasCrlAutomation"),
            v => { _assessment.CrlAutomation = v; RenderAssess(); },
            "A new CRL is out well before the old one expires, and a failed upload is tried again."));
        body.Children.Add(AssessTriStateRow(
            "Revocation works from inside the network",
            _assessment.OnNetworkRevocationVerified,
            _assessment.IsObserved("onNetworkRevocationVerified"),
            v => { _assessment.OnNetworkRevocationVerified = v; RenderAssess(); },
            "certutil -verify -urlfetch on a domain computer reached every LDAP, HTTP and OCSP address with no error."));
        body.Children.Add(AssessTriStateRow(
            "Revocation works from outside the network",
            _assessment.OffNetworkRevocationVerified,
            _assessment.IsObserved("offNetworkRevocationVerified"),
            v => { _assessment.OffNetworkRevocationVerified = v; RenderAssess(); },
            "A computer off the domain and the VPN reached the HTTP and OCSP addresses, without waiting on LDAP ones."));

        var answers = new[] { _assessment.HttpCdp, _assessment.Ocsp, _assessment.CrlAutomation, _assessment.OnNetworkRevocationVerified, _assessment.OffNetworkRevocationVerified };
        var (stText, stBg, stInk) = SectionAnswerBadge(answers, _assessment.RevocationProbes.Count > 0 ? Words.Count(_assessment.RevocationProbes.Count, "check") : null);

        return BuildCollapsibleSectionCard(
            "sec-rev", "2",
            "Revocation",
            "Where CRLs, CA certificates and OCSP are, and whether clients can reach them.",
            stText, stBg, stInk,
            "Guided assessment…",
            OpenAssessSection2Dialog,
            body);
    }

    private Border BuildAssessSection3DisasterResiliency(LabScorecardResult scorecard)
    {
        var body = new StackPanel();
        body.Children.Add(AssessTriStateRow(
            "CRLs stay reachable if a site fails",
            _assessment.RedundantHttpRevocation,
            _assessment.IsObserved("hasRedundantHttpRevocation"),
            v => { _assessment.RedundantHttpRevocation = v; RenderAssess(); },
            "Certificates already issued keep working. Replicated object storage, a CDN or web servers at two sites all do this."));
        if (_assessment.Ocsp == AssessAnswer.Yes)
            body.Children.Add(AssessTriStateRow(
                "OCSP runs at more than one site",
                _assessment.RedundantOcsp,
                _assessment.IsObserved("hasRedundantOcsp"),
                v => { _assessment.RedundantOcsp = v; RenderAssess(); },
                "Two or more responders share one name through DNS or a load balancer."));
        body.Children.Add(AssessTriStateRow(
            "Issuing CAs run at more than one site",
            _assessment.RedundantIssuingCa,
            _assessment.IsObserved("hasRedundantIssuingCa"),
            v => { _assessment.RedundantIssuingCa = v; RenderAssess(); },
            "Both are under the same offline root, so new certificates are still issued if one site fails."));
        body.Children.Add(AssessTriStateRow(
            "The CA database and registry are backed up every day",
            _assessment.AutomatedDbBackup,
            _assessment.IsObserved("hasAutomatedDbBackup"),
            v => { _assessment.AutomatedDbBackup = v; RenderAssess(); },
            "It runs unattended, and stores no CA key password."));
        body.Children.Add(AssessTriStateRow(
            "You restored a CA from backup in the past year",
            _assessment.PracticedBackupDrill,
            false,
            v => { _assessment.PracticedBackupDrill = v; RenderAssess(); },
            "The database and the key, on a test server."));

        var (stText, stBg, stInk) = SectionAnswerBadge([_assessment.RedundantHttpRevocation, _assessment.RedundantIssuingCa,
            .. _assessment.Ocsp == AssessAnswer.Yes ? new[] { _assessment.RedundantOcsp } : [], _assessment.AutomatedDbBackup, _assessment.PracticedBackupDrill]);

        return BuildCollapsibleSectionCard(
            "sec-dr", "3",
            "Outages and backups",
            "What still works when a site fails, and how you would get a CA back.",
            stText, stBg, stInk,
            "Guided assessment…",
            OpenAssessSection3Dialog,
            body);
    }

    private Border BuildAssessSection4HostControls()
    {
        var body = new StackPanel();

        if (_assessment.DiscoveredCas.Count > 0)
        {
            var caStrip = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            foreach (var ca in _assessment.DiscoveredCas)
            {
                caStrip.Children.Add(MiniPill(
                    $"{ca.CaName}: {(ca.LocalInspected ? "Inspected" : "Pending")}",
                    ca.LocalInspected ? "#DCFCE7" : "#FEF3C7",
                    ca.LocalInspected ? "#166534" : "#92400E"));
            }
            body.Children.Add(caStrip);
        }

        body.Children.Add(AssessTriStateRow(
            "AD CS role separation is on",
            _assessment.RoleSeparation,
            _assessment.IsObserved("hasRoleSeparation"),
            v => { _assessment.RoleSeparation = v; RenderAssess(); },
            "RoleSeparationEnabled is 1, and nobody is in two of the CA administrator, certificate manager, auditor and backup operator groups."));
        body.Children.Add(AssessTriStateRow(
            "CA auditing is on",
            _assessment.CaAuditing,
            _assessment.IsObserved("hasCaAuditing"),
            v => { _assessment.CaAuditing = v; RenderAssess(); },
            "AuditFilter is 127, and Windows audits Certification Services events too. Both are needed."));
        body.Children.Add(AssessTriStateRow(
            "RPC uses fixed ports on CAs and domain controllers",
            _assessment.StaticRpc,
            _assessment.IsObserved("hasStaticRpc"),
            v => { _assessment.StaticRpc = v; RenderAssess(); },
            "Firewalls can then open one port in place of the whole dynamic range."));
        body.Children.Add(AssessTriStateRow(
            "Alerts for pending requests and expiring CRLs",
            _assessment.PkiAlerting,
            _assessment.IsObserved("hasPkiAlerting"),
            v => { _assessment.PkiAlerting = v; RenderAssess(); },
            "By email, SIEM or monitoring. Include CA certificates and the root CRL."));

        string stText, stBg, stInk;
        if (_assessment.DiscoveredCas.Count > 0)
        {
            var insp = _assessment.DiscoveredCas.Count(c => c.LocalInspected);
            stText = $"{insp} of {Words.Count(_assessment.DiscoveredCas.Count, "CA")} inspected";
            stBg = insp == _assessment.DiscoveredCas.Count ? "#DCFCE7" : "#FEF3C7";
            stInk = insp == _assessment.DiscoveredCas.Count ? "#166534" : "#92400E";
        }
        else
        {
            var answers = new[] { _assessment.RoleSeparation, _assessment.CaAuditing, _assessment.StaticRpc, _assessment.PkiAlerting };
            (stText, stBg, stInk) = SectionAnswerBadge(answers);
        }

        return BuildCollapsibleSectionCard(
            "sec-host", "4",
            "Settings on each CA",
            "Role separation, auditing, RPC ports, key provider and alerts, and where CAs differ from each other.",
            stText, stBg, stInk,
            "Guided assessment…",
            OpenAssessSection4Dialog,
            body);
    }

    private Border BuildAssessSection5Governance()
    {
        var body = new StackPanel();
        body.Children.Add(AssessTriStateRow(
            "Administrators use a jump server or privileged workstation",
            _assessment.JumpServer,
            false,
            v => { _assessment.JumpServer = v; RenderAssess(); },
            "PKI servers accept RDP, WinRM and remote tools only from there."));
        body.Children.Add(AssessTriStateRow(
            "Tier 0 accounts and logon limits are in place",
            _assessment.Tier0Hardening,
            false,
            v => { _assessment.Tier0Hardening = v; RenderAssess(); },
            "Tier 0 has its own accounts, and a GPO limits who signs in to domain controllers."));
        body.Children.Add(AssessTriStateRow(
            "The Windows security baseline is applied",
            _assessment.SecurityBaseline,
            false,
            v => { _assessment.SecurityBaseline = v; RenderAssess(); },
            "On domain controllers and PKI servers. It covers NTLMv2, SMB signing and LDAP signing."));
        body.Children.Add(AssessTriStateRow(
            "The host firewall blocks inbound traffic by default",
            _assessment.DenyInboundFirewall,
            false,
            v => { _assessment.DenyInboundFirewall = v; RenderAssess(); },
            "It opens only the PKI ports, and management only from the jump server."));
        body.Children.Add(AssessTriStateRow(
            "Key ceremonies are documented",
            _assessment.KeyCeremony,
            false,
            v => { _assessment.KeyCeremony = v; RenderAssess(); },
            "There are signed records, witnesses and custody logs for the root and issuing CA keys."));
        if (_assessment.KeyCeremony == AssessAnswer.Yes)
        {
            var modeBox = AssessCombo("AssessCeremonyMode",
                LabCeremony.Modes.Select(m => (m.Id, m.Title)).ToList(),
                _assessment.CeremonyMode,
                v => { _assessment.CeremonyMode = v; RenderAssess(); });
            body.Children.Add(LabeledAssess("How the ceremony protects the key", modeBox));
        }
        body.Children.Add(AssessTriStateRow(
            "A second person approves PKI changes",
            _assessment.ChangeRatification,
            false,
            v => { _assessment.ChangeRatification = v; RenderAssess(); },
            "For CA settings, templates and ceremonies."));

        var answers = new[] { _assessment.JumpServer, _assessment.Tier0Hardening, _assessment.SecurityBaseline, _assessment.DenyInboundFirewall, _assessment.KeyCeremony, _assessment.ChangeRatification };
        var (stText, stBg, stInk) = SectionAnswerBadge(answers);

        return BuildCollapsibleSectionCard(
            "sec-gov", "5",
            "Administration and ceremonies",
            "What a script can't prove, so a person has to answer.",
            stText, stBg, stInk,
            "Guided assessment…",
            OpenAssessSection5Dialog,
            body);
    }

    private static (string Text, string Bg, string Ink) SectionAnswerBadge(AssessAnswer[] answers, string? prefix = null)
    {
        var unsure = answers.Count(a => a == AssessAnswer.Unsure);
        var yes = answers.Count(a => a == AssessAnswer.Yes);
        var baseText = unsure == 0
            ? $"{yes}/{answers.Length} Yes"
            : $"{answers.Length - unsure}/{answers.Length} answered · {unsure} unsure";
        var text = string.IsNullOrWhiteSpace(prefix) ? baseText : $"{prefix} · {baseText}";
        if (unsure == 0 && yes == answers.Length) return (text, "#DCFCE7", "#166534");
        if (unsure > 0) return (text, "#FEF3C7", "#92400E");
        return (text, "#F1F5F9", "#475569");
    }

    private static Border MiniPill(string text, string bgHex, string inkHex) => new()
    {
        Background = Freeze(bgHex),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(7, 1, 7, 2),
        Margin = new Thickness(0, 0, 5, 3),
        Child = new TextBlock { Text = text, FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = Freeze(inkHex) }
    };

    private Border BuildAssessLiveScorecardCard(LabScorecardResult scorecard)
    {
        var stack = new StackPanel();
        var telemetry = scorecard.Telemetry ?? _assessment.ComputeTelemetry();
        var scoreColor = scorecard.Started ? ScoreRingBrush(scorecard.Score) : (Brush)FindResource("Ink");

        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var ringPanel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        ringPanel.Children.Add(BuildScoreRing(scorecard.Score, 92, 8.5, "out of 100", "AssessScoreNumber", scored: scorecard.Started));
        ringPanel.Children.Add(new Border
        {
            Background = StepBadge,
            BorderBrush = Freeze("#B2DFDB"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(10, 2, 10, 2),
            Margin = new Thickness(0, 6, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = new TextBlock { Text = scorecard.Band, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = TealInk }
        });
        DockPanel.SetDock(ringPanel, Dock.Left);
        top.Children.Add(ringPanel);

        var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titleStack.Children.Add(new TextBlock { Text = "PKI Security Posture", FontSize = 17, FontWeight = FontWeights.Bold, Foreground = scoreColor });
        titleStack.Children.Add(new TextBlock { Text = scorecard.Summary, FontSize = 12, Foreground = (Brush)FindResource("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        top.Children.Add(titleStack);
        stack.Children.Add(top);

        // Response & Collection Telemetry strip
        var telGrid = new UniformGrid { Columns = 4, Margin = new Thickness(0, 0, -6, 10) };
        telGrid.Children.Add(TelemetryBox("Observed", telemetry.ObservedFieldCount.ToString(CultureInfo.InvariantCulture), Teal));
        telGrid.Children.Add(TelemetryBox("Yes", telemetry.ConfirmedYesCount.ToString(CultureInfo.InvariantCulture), Freeze("#15803D")));
        telGrid.Children.Add(TelemetryBox("No", telemetry.ConfirmedNoCount.ToString(CultureInfo.InvariantCulture), Freeze("#B91C1C")));
        telGrid.Children.Add(TelemetryBox("Unsure", telemetry.UnsureCount.ToString(CultureInfo.InvariantCulture), Freeze("#B45309")));
        stack.Children.Add(telGrid);

        // AD Trust Store Hygiene & Shadow SubCA Alerts
        if (_assessment.UnaccountedRootSubCaCount > 0)
        {
            stack.Children.Add(new Border
            {
                Background = Freeze("#FEF2F2"),
                BorderBrush = Freeze("#FECACA"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 0, 0, 8),
                Child = new TextBlock
                {
                    Text = $"The root CA issued {Words.Count(_assessment.RootIssuedSubCas.Count, "CA certificate")} that nobody revoked, but AD publishes {Words.Count(_assessment.ExpectedActiveSubCaCount, "active issuing CA")}. {_assessment.UnaccountedRootSubCaCount} unaccounted for.",
                    FontSize = 11.5,
                    Foreground = Freeze("#991B1B"),
                    TextWrapping = TextWrapping.Wrap
                }
            });
        }

        if (_assessment.TrustHygieneRiskCount > 0)
        {
            stack.Children.Add(new Border
            {
                Background = Freeze("#FEF2F2"),
                BorderBrush = Freeze("#FECACA"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 0, 0, 8),
                Child = new TextBlock
                {
                    Text = _assessment.Sha1TrustCount > 0
                        ? $"AD still trusts {Words.Count(_assessment.Sha1TrustCount, "SHA-1 CA certificate")}, out of {Words.Count(_assessment.TrustHygieneRiskCount, "risk")} found. Open section 1 to review them."
                        : $"AD still trusts {Words.Count(_assessment.TrustHygieneRiskCount, "CA certificate")} that may be a risk: expired, a weak key, or retired.",
                    FontSize = 11.5,
                    Foreground = Freeze("#991B1B"),
                    TextWrapping = TextWrapping.Wrap
                }
            });
        }

        if (scorecard.PenaltyPoints > 0 && !string.IsNullOrWhiteSpace(scorecard.PenaltyReason))
        {
            stack.Children.Add(new Border
            {
                Background = Freeze("#FEF2F2"),
                BorderBrush = Freeze("#FECACA"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 0, 0, 8),
                Child = new TextBlock
                {
                    Text = $"Software key deduction (-{scorecard.PenaltyPoints} pts · base {scorecard.BaseScore} \u2192 {scorecard.Score}): {scorecard.PenaltyReason}",
                    FontSize = 11.5,
                    Foreground = Freeze("#991B1B"),
                    TextWrapping = TextWrapping.Wrap
                }
            });
        }

        // What a site outage takes down, once either question is answered
        if (scorecard.DisasterResiliencyVerdict.Length > 0) stack.Children.Add(new Border
        {
            Background = Freeze("#F0FDFA"),
            BorderBrush = Freeze("#99F6E4"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 0, 0, 8),
            Child = new TextBlock
            {
                Text = "Disaster Resiliency: " + scorecard.DisasterResiliencyVerdict,
                FontSize = 12,
                Foreground = Freeze("#115E59"),
                TextWrapping = TextWrapping.Wrap
            }
        });

        // NIST 2030/2035 CA Validity Advisory (when applicable)
        if (!string.IsNullOrWhiteSpace(scorecard.ValidityAdvisory))
        {
            stack.Children.Add(new Border
            {
                Background = Freeze("#FFFBEB"),
                BorderBrush = Freeze("#FCD34D"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 0, 0, 10),
                Child = new TextBlock
                {
                    Text = scorecard.ValidityAdvisory,
                    FontSize = 11.5,
                    Foreground = Freeze("#92400E"),
                    TextWrapping = TextWrapping.Wrap
                }
            });
        }

        // 7 Pillars progress bars
        foreach (var pillar in scorecard.Pillars)
        {
            var pRow = new DockPanel { Margin = new Thickness(0, 4, 0, 2) };
            var pts = new TextBlock
            {
                Text = pillar.Earned + "/" + pillar.Max + " (" + pillar.Percent + "%)",
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("Muted")
            };
            DockPanel.SetDock(pts, Dock.Right);
            pRow.Children.Add(pts);
            pRow.Children.Add(new TextBlock { Text = pillar.Name, FontSize = 12, FontWeight = FontWeights.SemiBold });
            stack.Children.Add(pRow);

            var barBg = new Border { Height = 7, CornerRadius = new CornerRadius(4), Background = Freeze("#E2E8F0"), Margin = new Thickness(0, 0, 0, 4) };
            var barFill = new Border
            {
                Height = 7,
                CornerRadius = new CornerRadius(4),
                Background = pillar.Percent >= 80 ? Freeze("#15803D") : pillar.Percent >= 50 ? Teal : Freeze("#D97706"),
                HorizontalAlignment = HorizontalAlignment.Left,
                Width = Math.Max(4, Math.Round(pillar.Percent * 2.8))
            };
            barBg.Child = barFill;
            stack.Children.Add(barBg);
        }

        // Unsure items summary callout
        if (telemetry.UnsureCount > 0)
        {
            stack.Children.Add(new Border
            {
                Background = Freeze("#FFFBEB"),
                BorderBrush = Freeze("#FDE68A"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 10, 0, 4),
                Child = new TextBlock
                {
                    Text = Words.Count(telemetry.UnsureCount, "answer") + " marked Unsure, with no points until verified: "
                        + string.Join(", ", telemetry.UnsureItems.Take(4).Select(i => i.Title))
                        + (telemetry.UnsureCount > 4 ? $" +{telemetry.UnsureCount - 4} more" : "")
                        + ". The exported report has the whole checklist.",
                    FontSize = 11.5,
                    Foreground = Freeze("#92400E"),
                    TextWrapping = TextWrapping.Wrap
                }
            });
        }

        // Top prioritized remediation gaps — compact expandable point cards with hover tooltips
        if (scorecard.Started && scorecard.NextTimeRecommendations.Count > 0)
        {
            var prioHead = new DockPanel { Margin = new Thickness(0, 12, 0, 6) };
            if (scorecard.NextTimeRecommendations.Count > 6)
            {
                var showMoreBtn = new Button
                {
                    Content = _assessShowAllPriorities ? "Show top 6" : $"Show all ({scorecard.NextTimeRecommendations.Count})",
                    Style = Chip("ChipButtonMuted"),
                    FontSize = 10.5,
                    Padding = new Thickness(7, 1, 7, 1),
                    VerticalAlignment = VerticalAlignment.Center
                };
                showMoreBtn.Click += (_, _) => { _assessShowAllPriorities = !_assessShowAllPriorities; RenderAssess(); };
                DockPanel.SetDock(showMoreBtn, Dock.Right);
                prioHead.Children.Add(showMoreBtn);
            }
            prioHead.Children.Add(new TextBlock
            {
                Text = "WHAT TO DO FIRST",
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("Muted"),
                VerticalAlignment = VerticalAlignment.Center
            });
            stack.Children.Add(prioHead);

            var shownGaps = _assessShowAllPriorities
                ? scorecard.NextTimeRecommendations
                : scorecard.NextTimeRecommendations.Take(6).ToList();

            foreach (var gap in shownGaps)
            {
                var gain = gap.Max - gap.Earned;
                var key = gap.Category + "|" + gap.Title;
                var isOpen = _assessExpandedPriorities.Contains(key);
                var (ptBg, ptInk) = gain >= 5
                    ? ("#FEE2E2", "#991B1B")
                    : gain >= 3
                        ? ("#FEF3C7", "#92400E")
                        : ("#E0F2FE", "#075985");

                var cardStack = new StackPanel();
                var headerBtn = new Button
                {
                    Style = (Style)FindResource("RailButton"),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch
                };
                var row = new DockPanel();

                var chev = new TextBlock
                {
                    Text = isOpen ? "\u25BE" : "\u25B8",
                    FontSize = 12,
                    Foreground = (Brush)FindResource("Muted"),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(8, 0, 0, 0)
                };
                DockPanel.SetDock(chev, Dock.Right);
                row.Children.Add(chev);

                var ptBadge = new Border
                {
                    Background = Freeze(ptBg),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(7, 2, 7, 2),
                    MinWidth = 48,
                    Margin = new Thickness(0, 0, 9, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = $"+{gain} pts",
                        FontSize = 11,
                        FontWeight = FontWeights.Bold,
                        Foreground = Freeze(ptInk),
                        HorizontalAlignment = HorizontalAlignment.Center
                    }
                };
                DockPanel.SetDock(ptBadge, Dock.Left);
                row.Children.Add(ptBadge);

                var titleWrap = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                titleWrap.Children.Add(new TextBlock
                {
                    Text = gap.Title,
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource("Ink"),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                titleWrap.Children.Add(new TextBlock
                {
                    Text = gap.Category,
                    FontSize = 10.5,
                    Foreground = (Brush)FindResource("Muted"),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                row.Children.Add(titleWrap);

                headerBtn.Content = row;
                headerBtn.Click += (_, _) =>
                {
                    if (!_assessExpandedPriorities.Remove(key))
                        _assessExpandedPriorities.Add(key);
                    RenderAssess();
                };
                cardStack.Children.Add(headerBtn);

                if (isOpen)
                {
                    var detailBox = new StackPanel { Margin = new Thickness(0, 7, 0, 0) };
                    detailBox.Children.Add(new Border
                    {
                        BorderBrush = Freeze("#E2E8F0"),
                        BorderThickness = new Thickness(0, 1, 0, 0),
                        Margin = new Thickness(0, 0, 0, 6)
                    });
                    if (!string.IsNullOrWhiteSpace(gap.CurrentState))
                    {
                        var curTxt = new TextBlock { FontSize = 11.5, Foreground = (Brush)FindResource("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };
                        curTxt.Inlines.Add(new Run("Current: ") { FontWeight = FontWeights.SemiBold });
                        curTxt.Inlines.Add(new Run(gap.CurrentState));
                        detailBox.Children.Add(curTxt);
                    }
                    if (!string.IsNullOrWhiteSpace(gap.NextTime))
                    {
                        var recTxt = new TextBlock { FontSize = 11.5, Foreground = (Brush)FindResource("Ink"), TextWrapping = TextWrapping.Wrap };
                        recTxt.Inlines.Add(new Run("Action: ") { FontWeight = FontWeights.SemiBold, Foreground = TealInk });
                        recTxt.Inlines.Add(new Run(gap.NextTime));
                        detailBox.Children.Add(recTxt);
                    }
                    cardStack.Children.Add(detailBox);
                }

                stack.Children.Add(new Border
                {
                    Background = isOpen ? Brushes.White : Freeze("#F8FAFC"),
                    BorderBrush = isOpen ? Freeze("#99F6E4") : (Brush)FindResource("Line"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(9, 7, 9, 7),
                    Margin = new Thickness(0, 0, 0, 5),
                    ToolTip = $"[{gap.Category} · +{gain} pts]\nCurrent: {gap.CurrentState}\nAction: {gap.NextTime}",
                    Child = cardStack
                });
            }
        }

        // Action buttons: Export HTML+MD report OR Build matching remediation lab
        var actions = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        var exportBtn = new Button
        {
            Content = "Export report…",
            Style = Chip("ChipButtonPrimary"),
            Margin = new Thickness(0, 0, 8, 6)
        };
        AutomationProperties.SetAutomationId(exportBtn, "AssessExportButton");
        exportBtn.Click += (_, _) => ExportAssessmentReport(scorecard);
        actions.Children.Add(exportBtn);

        var buildBtn = new Button
        {
            Content = "Try the fixes in a lab  \u203A",
            Style = Chip("ChipButtonAccent"),
            Margin = new Thickness(0, 0, 0, 6),
            ToolTip = "Start a lab design from these answers, to test improvements before you make them."
        };
        AutomationProperties.SetAutomationId(buildBtn, "AssessToBuildButton");
        buildBtn.Click += (_, _) =>
        {
            var baseDesign = NewDesign();
            foreach (var pair in _assessment.ToDesignAnswers())
                baseDesign[pair.Key] = pair.Value;
            _startingKeys = null;
            _startDesign = LabDesigner.Resolve(_workspace.Catalog, baseDesign);
            ShowLabs();
        };
        actions.Children.Add(buildBtn);
        stack.Children.Add(actions);

        return GuideCard(stack, "AssessScorecardCard");
    }

    private Border TelemetryBox(string label, string value, Brush accent) => new()
    {
        Background = Freeze("#F8FAFC"),
        BorderBrush = (Brush)FindResource("Line"),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(6, 7, 6, 7),
        Margin = new Thickness(0, 0, 6, 0),
        Child = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            Children =
            {
                new TextBlock { Text = value, FontSize = 16, FontWeight = FontWeights.Bold, Foreground = accent, HorizontalAlignment = HorizontalAlignment.Center },
                new TextBlock { Text = label, FontSize = 10, Foreground = (Brush)FindResource("Muted"), HorizontalAlignment = HorizontalAlignment.Center }
            }
        }
    };

    private Border AssessTriStateRow(string label, AssessAnswer value, bool observed, Action<AssessAnswer> onChanged, string? tooltip = null)
    {
        var row = new DockPanel { LastChildFill = true };

        var seg = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0)
        };
        seg.Children.Add(TriStateButton(label, "Yes", value == AssessAnswer.Yes, "#DCFCE7", "#166534", "#86EFAC", () => onChanged(AssessAnswer.Yes)));
        seg.Children.Add(TriStateButton(label, "No", value == AssessAnswer.No, "#FEE2E2", "#991B1B", "#FCA5A5", () => onChanged(AssessAnswer.No)));
        seg.Children.Add(TriStateButton(label, "Unsure", value == AssessAnswer.Unsure, "#FEF3C7", "#92400E", "#FCD34D", () => onChanged(AssessAnswer.Unsure)));
        DockPanel.SetDock(seg, Dock.Right);
        row.Children.Add(seg);

        var left = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(new TextBlock { Text = label, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        if (observed)
        {
            left.Children.Add(new Border
            {
                Background = Freeze("#CCFBF1"),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(6, 0, 6, 1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = "Observed", FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = Freeze("#115E59") }
            });
        }
        row.Children.Add(left);

        return new Border
        {
            BorderBrush = Freeze("#EEF2F6"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(0, 5, 0, 5),
            ToolTip = tooltip,
            Child = row
        };
    }

    private Button TriStateButton(string question, string text, bool selected, string activeBg, string activeInk, string activeBorder, Action onClick)
    {
        var btn = new Button
        {
            Content = text,
            FontSize = 11,
            FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal,
            Padding = new Thickness(8, 2, 8, 2),
            Margin = new Thickness(2, 0, 0, 0),
            Background = selected ? Freeze(activeBg) : Brushes.White,
            Foreground = selected ? Freeze(activeInk) : (Brush)FindResource("Muted"),
            BorderBrush = selected ? Freeze(activeBorder) : (Brush)FindResource("Line"),
            BorderThickness = new Thickness(1),
            Cursor = System.Windows.Input.Cursors.Hand
        };
        AutomationProperties.SetName(btn, question + ": " + text + (selected ? ", selected" : ""));
        btn.Click += (_, _) =>
        {
            if (!selected)
                onClick();
        };
        return btn;
    }

    private bool ImportAssessmentJsonFiles(Window? owner = null)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Import read-only PKI assessment JSON (AD Inventory, Revocation Verify, or CA host)",
            Filter = "JSON files (*.json)|*.json|All files (*.*)|*.*",
            Multiselect = true
        };
        if (dlg.ShowDialog(owner ?? this) != true)
            return false;

        var importedCount = 0;
        foreach (var file in dlg.FileNames)
        {
            var parsed = PkiAssessmentProfile.ImportJson(File.ReadAllText(file), _assessment);
            if (!parsed.IsSuccess || parsed.Value is null)
            {
                StatusText.Text = "Import failed for " + Path.GetFileName(file) + ": " + string.Join(" ", parsed.Errors);
                MessageBox.Show(owner ?? this, Path.GetFileName(file) + Environment.NewLine + string.Join(Environment.NewLine, parsed.Errors), "Could not import assessment JSON", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            _assessment = parsed.Value;
            importedCount++;
        }

        StatusText.Text = $"Imported {Words.Count(importedCount, "file")} from {_assessment.CollectedSourceHost}. {Words.Count(_assessment.ObservedFields.Count, "answer")} filled in.";
        RenderAssess();
        return true;
    }

    private (bool Exists, string Path, string Text) LoadCollectorScript()
    {
        var scriptPath = System.IO.Path.Combine(_workspace.ContentRoot, "discovery", "pki-assessment", "Get-PkiPostureAssessment.ps1");
        var exists = File.Exists(scriptPath);
        var text = exists ? File.ReadAllText(scriptPath) : "# Collector script not found at " + scriptPath;
        return (exists, scriptPath, text);
    }

    private void SaveCollectorScript(Window? owner = null)
    {
        var (exists, _, text) = LoadCollectorScript();
        if (!exists) return;
        var dlg = new SaveFileDialog
        {
            Title = "Save the read-only collector (C:\\Temp\\PkiFoundry works well)",
            FileName = "Get-PkiPostureAssessment.ps1",
            Filter = "PowerShell script (*.ps1)|*.ps1"
        };
        if (Directory.Exists(@"C:\Temp\PkiFoundry"))
            dlg.InitialDirectory = @"C:\Temp\PkiFoundry";
        if (dlg.ShowDialog(owner ?? this) == true)
        {
            File.WriteAllText(dlg.FileName, text);
            var catalogSource = System.IO.Path.Combine(_workspace.ContentRoot, "content", "catalogs", CspKspCatalog.FileName);
            var catalogDest = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(dlg.FileName) ?? "", CspKspCatalog.FileName);
            if (File.Exists(catalogSource))
                File.Copy(catalogSource, catalogDest, true);
            StatusText.Text = "Saved Get-PkiPostureAssessment.ps1 and the CSP/KSP catalog to " + System.IO.Path.GetDirectoryName(dlg.FileName);
        }
    }

    private void ExportAssessmentReport(LabScorecardResult scorecard)
    {
        var dlg = new SaveFileDialog
        {
            Title = "Export the assessment report",
            FileName = "pki-assessment-scorecard.html",
            Filter = "HTML report (*.html)|*.html"
        };
        if (dlg.ShowDialog(this) != true)
            return;

        var now = DateTimeOffset.UtcNow;
        var html = PkiAssessmentProfile.WriteHtmlReport(_assessment, scorecard, now);
        File.WriteAllText(dlg.FileName, html);
        var mdPath = Path.ChangeExtension(dlg.FileName, ".md");
        File.WriteAllText(mdPath, PkiAssessmentProfile.WriteMarkdownReport(_assessment, scorecard, now));
        StatusText.Text = "Exported the assessment report to " + dlg.FileName + " and " + Path.GetFileName(mdPath);
        ShowSaved("Assessment exported", "Saved HTML and Markdown scorecard reports.");
    }

    private static StackPanel LabeledAssess(string label, UIElement control, bool observed = false)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 10, 6) };
        var head = new WrapPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 6, 2) });
        if (observed)
        {
            head.Children.Add(new Border
            {
                Background = Freeze("#CCFBF1"),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(6, 0, 6, 1),
                Margin = new Thickness(0, 0, 0, 2),
                Child = new TextBlock { Text = "Observed", FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = Freeze("#115E59") }
            });
        }
        panel.Children.Add(head);
        panel.Children.Add(control);
        return panel;
    }

    private static ComboBox AssessCombo(string automationId, IReadOnlyList<(string Value, string Label)> options, string selectedValue, Action<string> onChanged)
    {
        var box = new ComboBox { Margin = new Thickness(0, 2, 0, 4) };
        AutomationProperties.SetAutomationId(box, automationId);
        foreach (var (value, label) in options)
            box.Items.Add(new ComboBoxItem { Tag = value, Content = label });
        var idx = 0;
        for (var i = 0; i < options.Count; i++)
            if (string.Equals(options[i].Value, selectedValue, StringComparison.OrdinalIgnoreCase))
                idx = i;
        box.SelectedIndex = idx;
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is ComboBoxItem item && item.Tag is string v && !string.Equals(v, selectedValue, StringComparison.OrdinalIgnoreCase))
                onChanged(v);
        };
        return box;
    }
}
