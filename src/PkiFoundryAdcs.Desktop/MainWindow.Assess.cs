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
        _scenarioShown = null;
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
            Text = "Review a PKI you already run, one section at a time, or design and build an isolated AD CS lab with guided scripts you read before you run. Foundry never runs scripts or connects to your CAs.",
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
            pillText: "EVALUATE EXISTING PKI · ZERO CHANGES",
            pillBgHex: "#E0F2FE",
            pillInkHex: "#075985",
            iconGlyph: "\uE9D9",
            title: "Assess an Existing PKI",
            subtitle: "Walk through collapsible PKI assessment sections with guided popups, AD trust-store triage (catching legacy SHA-1 & orphaned CAs), and on/off-network revocation verification.",
            bullets:
            [
                "Discover every Root, NTAuth, AIA & Issuing CA in AD — flag stale SHA-1 & expired certs",
                "Guided on-network & off-network certutil / HTTP CRL / OCSP reachability verification",
                "Optional per-CA collector files, compared across CAs to spot drift",
                "Exports an executive HTML & Markdown Scorecard + Follow-Up Verification Checklist"
            ],
            ctaText: "Start PKI Assessment  \u203A",
            primaryCta: false,
            duration: "< 30 min",
            durationTip: "A guided read of a PKI you already have. Collector JSON usually fits in half an hour.",
            onClick: ShowAssess));

        cards.Children.Add(WelcomeModeCard(
            automationId: "WelcomeDesignBuild",
            accentHex: "#0F766E",
            pillText: "PLAN, BUILD & TEST · ISOLATED LAB",
            pillBgHex: "#CCFBF1",
            pillInkHex: "#115E59",
            iconGlyph: "\uE90F",
            title: "Design & Build a PKI Lab",
            subtitle: "Explore ready-made PKI topologies or design a tailored lab from single-tier learning builds to Hardened Enterprise PKI, parallel ML-DSA, and Site A/B disaster resiliency.",
            bullets:
            [
                "Ready-made Explore PKI scenarios & use-case architecture advisor",
                "Hyper-V template prep, guided scripts, Key Ceremonies & witnessed ratification",
                "Production operations: gMSA DB backups, Robocopy CRL sync, IP-restricted SMTP alerts",
                "Exports a complete HTML/MD report, Sequential Runbook & full script zip bundle"
            ],
            ctaText: "Design & Build a Lab  \u203A",
            primaryCta: true,
            duration: "1-6 h",
            durationTip: "From a first CA to a hardened lab. The Explore PKI cards split this into shorter ranges.",
            onClick: ShowHome));

        host.Children.Add(cards);

        host.Children.Add(BuildAuthorKeyCommentaryCard(defaultExpanded: false, automationId: "WelcomeAuthorKeyCommentary"));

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

    private void RenderAssess()
    {
        var host = AssessHost;
        host.Children.Clear();

        var scorecard = LabScorecard.EvaluateAssessment(_assessment);

        // Top Header Bar with Environment Name + Quick Import + Reset
        var topHead = new DockPanel { Margin = new Thickness(0, 8, 0, 4) };
        var topActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        var quickImportBtn = new Button
        {
            Content = _assessment.DataCollectionImported ? "Import / merge JSON..." : "Import collector JSON...",
            Style = Chip("ChipButtonAccent"),
            Padding = new Thickness(10, 4, 10, 4),
            Margin = new Thickness(0, 0, 8, 0),
            ToolTip = "Import one or more JSON outputs from Get-PkiPostureAssessment.ps1 (AD Inventory, Revocation Verify, Local CA, or All)."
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
            Text = "Assess an Existing PKI",
            FontSize = 22,
            FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center
        });
        host.Children.Add(topHead);

        host.Children.Add(new TextBlock
        {
            Text = "Expand any section to answer directly, or open its Guided Assessment to run targeted read-only discovery & verification scripts. Anything left 'Unsure' stays on the report as something to verify.",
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
        leftCol.Children.Add(BuildAssessSection2Revocation());
        leftCol.Children.Add(BuildAssessSection3DisasterResiliency(scorecard));
        leftCol.Children.Add(BuildAssessSection4HostControls());
        leftCol.Children.Add(BuildAssessSection5Governance());

        var rightCol = new StackPanel();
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
                Text = reviewed ? "Section marked reviewed — click the header to collapse or edit any answer above." : "Done with this section? Mark it reviewed to collapse and advance.",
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
                    Text = $"Shadow SubCA Alert: Offline Root CA ledger has {_assessment.RootIssuedSubCas.Count} active unrevoked SubCA cert(s), but only {_assessment.ExpectedActiveSubCaCount} expected active Issuing CA(s) are published in AD ({_assessment.UnaccountedRootSubCaCount} unaccounted). Open Guided assessment to inspect.",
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
                    Text = $"AD Trust Store Alert: {_assessment.TrustHygieneRiskCount} published CA certificate(s) have SHA-1, weak-key, expired, or decommissioned-still-in-AD risk flags. Open Guided assessment to triage.",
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
                    Text = $"Template Crypto-Floor Finding: {_assessment.FlaggedTemplates.Count} of {Math.Max(_assessment.PublishedTemplateTotal, _assessment.FlaggedTemplates.Count)} published AD certificate template(s) allow weak keys, SHA-1/legacy CSPs, or keys below CNSA 1.0.",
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
            pills.Children.Add(MiniPill($"{uniqueAdCas} unique AD CA(s)", "#E0F2FE", "#075985"));
            if (_assessment.PublishedTemplateTotal > 0)
                pills.Children.Add(MiniPill($"{_assessment.PublishedTemplateTotal} published templates ({_assessment.FlaggedTemplates.Count} flagged)", _assessment.FlaggedTemplates.Count > 0 ? "#FEF3C7" : "#DCFCE7", _assessment.FlaggedTemplates.Count > 0 ? "#92400E" : "#166534"));
            if (_assessment.RootIssuedSubCas.Count > 0)
                pills.Children.Add(MiniPill($"Root ledger: {_assessment.RootIssuedSubCas.Count} unrevoked SubCA(s)", _assessment.UnaccountedRootSubCaCount > 0 ? "#FEE2E2" : "#DCFCE7", _assessment.UnaccountedRootSubCaCount > 0 ? "#991B1B" : "#166534"));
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
                    Text = "Answer Yes / No / Unsure below, or open 'Guided assessment' to scan AD trust stores, published leaf templates, and your Offline Root CA's issued-SubCA ledger to verify assumptions.",
                    FontSize = 11.5,
                    Foreground = Freeze("#075985"),
                    TextWrapping = TextWrapping.Wrap
                }
            });
        }

        // Pure Yes / No / Unsure posture questions (details & collection live in the Guided Popup — zero duplicate dropdowns!)
        body.Children.Add(AssessTriStateRow(
            "Offline Root CA isolates trust anchor keys (2-tier or 3-tier)",
            _assessment.OfflineRootIsolation,
            _assessment.IsObserved("offlineRootIsolation"),
            v =>
            {
                _assessment.OfflineRootIsolation = v;
                if (v == AssessAnswer.Yes && _assessment.Hierarchy is "ad-1" or "standalone-1") _assessment.Hierarchy = "ad-2";
                else if (v == AssessAnswer.No && _assessment.Hierarchy is "ad-2" or "ad-3") _assessment.Hierarchy = "ad-1";
                RenderAssess();
            },
            "Trust anchor signing keys live on a workgroup, offline Standalone Root CA rather than a domain-joined online Enterprise Root CA."));

        body.Children.Add(AssessTriStateRow(
            "Offline Root SubCA ledger matches expected active CAs",
            _assessment.RootSubCaLedgerReconciled,
            _assessment.IsObserved("rootSubCaLedgerReconciled"),
            v => { _assessment.RootSubCaLedgerReconciled = v; RenderAssess(); },
            "Running certutil -view -restrict Disposition=20 (-Scope RootAudit) on the Standalone Root CA confirms zero unexpected or unrevoked shadow Subordinate CA certificates."));

        body.Children.Add(AssessTriStateRow(
            "Active CAs & leaf templates meet CNSA 1.0 floor (RSA ≥ 3072 / P-384)",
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
            "Post-quantum / CNSA 2.0 ML-DSA hierarchy deployed or piloted",
            _assessment.ParallelMlDsa,
            _assessment.IsObserved("hasParallelMlDsa"),
            v => { _assessment.ParallelMlDsa = v; RenderAssess(); },
            "A Pure ML-DSA CA hierarchy (e.g., ML-DSA-87 root -> ML-DSA-65 issuing -> ML-DSA-44 leaf) is deployed or piloted alongside classical PKI ahead of NIST IR 8547 (2030/2035)."));

        body.Children.Add(AssessTriStateRow(
            "Zero legacy SHA-1, expired, or orphaned CAs trusted in AD",
            _assessment.CleanAdTrustStores,
            _assessment.IsObserved("cleanAdTrustStores"),
            v => { _assessment.CleanAdTrustStores = v; RenderAssess(); },
            "AD Trusted Root (CN=Certification Authorities), NTAuth, AIA, and Enrollment Services contain no forgotten SHA-1 roots, weak keys, expired certs, or retired CAs."));

        body.Children.Add(AssessTriStateRow(
            "Online Issuing CA private keys are hardware-protected (Quasi-Hardware or HSM)",
            _assessment.HardwareKeyProtection,
            _assessment.IsObserved("hardwareKeyProtection"),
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
            "Online Enterprise Issuing CA keys face off-host exfiltration risk (Risk 2) when stored in Pure Software KSP (-10 pt deduction). Answer Yes for FIPS 140-3 HSM or Quasi-Hardware (Smart Card / vTPM), No for Pure Software, or open Guided assessment Step D to classify each Issuing CA."));

        body.Children.Add(AssessTriStateRow(
            "Offline Root CA key custody confirmed (air-gapped ceremony, Quasi-Hardware, or HSM)",
            _assessment.OfflineRootKeyProtection,
            _assessment.IsObserved("offlineRootKspMode"),
            v =>
            {
                _assessment.OfflineRootKeyProtection = v;
                if (v == AssessAnswer.Yes && string.IsNullOrWhiteSpace(_assessment.OfflineRootKeyMode))
                    _assessment.OfflineRootKeyMode = LabKeyStorage.Software;
                else if (v == AssessAnswer.Unsure)
                    _assessment.OfflineRootKeyMode = "";
                RenderAssess();
            },
            "Software with no ceremony is 1/4 once the root is air-gapped, and 0/4 if it is not. A ceremony makes software 2/4, which is 1 point under hardware. Quasi-hardware is 3/4. A key minted in the device or an HSM is 4/4."));

        body.Children.Add(AssessTriStateRow(
            "CA lifetimes aligned with NIST 2030/2035 (Issuing < Root)",
            _assessment.ValidityAligned,
            _assessment.IsObserved("validityAligned"),
            v => { _assessment.ValidityAligned = v; RenderAssess(); },
            "Issuing CA lifetime is shorter than Root CA lifetime (e.g., 10y Root / 5y Issuing) and no RSA-2048 CA extends past 2030. Open Guided assessment to inspect/edit exact years."));

        string statusText, statusBg, statusInk;
        if (_assessment.UnaccountedRootSubCaCount > 0)
        {
            statusText = $"{_assessment.UnaccountedRootSubCaCount} shadow SubCA(s)";
            statusBg = "#FEE2E2"; statusInk = "#991B1B";
        }
        else if (_assessment.TrustHygieneRiskCount > 0 || _assessment.HighRiskTemplateCount > 0)
        {
            statusText = $"{_assessment.TrustHygieneRiskCount + _assessment.HighRiskTemplateCount} hygiene risk(s)";
            statusBg = "#FEE2E2"; statusInk = "#991B1B";
        }
        else
        {
            var sec1Answers = new[]
            {
                _assessment.OfflineRootIsolation, _assessment.RootSubCaLedgerReconciled, _assessment.Cnsa10CryptoFloor,
                _assessment.ParallelMlDsa, _assessment.CleanAdTrustStores, _assessment.HardwareKeyProtection,
                _assessment.OfflineRootKeyProtection, _assessment.ValidityAligned
            };
            (statusText, statusBg, statusInk) = SectionAnswerBadge(sec1Answers, uniqueAdCas > 0 ? $"{uniqueAdCas} AD CA(s)" : null);
        }

        return BuildCollapsibleSectionCard(
            "sec-ca", "1",
            "CA Inventory, Trust Hygiene & CNSA Crypto Floor",
            "Confirm offline Root isolation, Root SubCA ledger, AD trust-store hygiene (SHA-1/orphaned CAs), and CNSA 1.0/2.0 CA + leaf floors.",
            statusText, statusBg, statusInk,
            "Guided assessment...",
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
                    Text = $"Revocation probes imported: {passCount} of {_assessment.RevocationProbes.Count} URL/certutil check(s) reachable. Open Guided Assessment to view probe details or run off-network checks.",
                    FontSize = 12,
                    Foreground = allOk ? Freeze("#065F46") : Freeze("#991B1B"),
                    TextWrapping = TextWrapping.Wrap
                }
            });
        }

        body.Children.Add(AssessTriStateRow(
            "External HTTP CDP/AIA endpoint (plain HTTP, space-free URLs)",
            _assessment.HttpCdp,
            _assessment.IsObserved("hasHttpCdp"),
            v => { _assessment.HttpCdp = v; RenderAssess(); },
            "CRLs and CA certificates are published over plain HTTP on an external endpoint (e.g., Azure Blob Storage/CDN, AWS S3/CloudFront, reverse proxy, or dedicated web server) with space-free URLs."));
        body.Children.Add(AssessTriStateRow(
            "Online Responder (OCSP) deployed for Issuing CA",
            _assessment.Ocsp,
            _assessment.IsObserved("hasOcsp"),
            v => { _assessment.Ocsp = v; RenderAssess(); },
            "Active Online Responder (OCSP) infrastructure serving signed, low-latency revocation responses."));
        if (_assessment.ParallelMlDsa == AssessAnswer.Yes && _assessment.Ocsp == AssessAnswer.Yes)
            body.Children.Add(AssessTriStateRow(
                "Dedicated PQC ML-DSA Online Responder",
                _assessment.PqcOcsp,
                _assessment.IsObserved("hasPqcOcsp"),
                v => { _assessment.PqcOcsp = v; RenderAssess(); },
                "A separate Online Responder signing ML-DSA responses with NoHash, distinct from classical RSA/ECDSA OCSP."));
        body.Children.Add(AssessTriStateRow(
            "Resilient CRL schedule & automated publishing sync",
            _assessment.CrlAutomation,
            _assessment.IsObserved("hasCrlAutomation"),
            v => { _assessment.CrlAutomation = v; RenderAssess(); },
            "Defined Base/Delta CRL overlap cadence plus automated, retry-capable publishing (e.g., Blob/S3 upload pipeline, Event-driven Robocopy, or scheduled sync) rather than fragile direct SMB-only publishing."));
        body.Children.Add(AssessTriStateRow(
            "On-network CRL/OCSP verified (certutil -verify -urlfetch)",
            _assessment.OnNetworkRevocationVerified,
            _assessment.IsObserved("onNetworkRevocationVerified"),
            v => { _assessment.OnNetworkRevocationVerified = v; RenderAssess(); },
            "Verified from a domain-joined workstation that both LDAP and HTTP CDP/AIA (and OCSP if enabled) resolve cleanly with zero revocation errors."));
        body.Children.Add(AssessTriStateRow(
            "Off-network HTTP CRL/OCSP reachability verified",
            _assessment.OffNetworkRevocationVerified,
            _assessment.IsObserved("offNetworkRevocationVerified"),
            v => { _assessment.OffNetworkRevocationVerified = v; RenderAssess(); },
            "Verified from a non-domain / off-VPN machine that plain HTTP CDP/AIA and OCSP endpoints are reachable without stalling on unreachable LDAP URLs."));

        var answers = new[] { _assessment.HttpCdp, _assessment.Ocsp, _assessment.CrlAutomation, _assessment.OnNetworkRevocationVerified, _assessment.OffNetworkRevocationVerified };
        var (stText, stBg, stInk) = SectionAnswerBadge(answers, _assessment.RevocationProbes.Count > 0 ? $"{_assessment.RevocationProbes.Count} probe(s)" : null);

        return BuildCollapsibleSectionCard(
            "sec-rev", "2",
            "Revocation, CDP/AIA & Client Reachability",
            "HTTP CDP/AIA hosting (Azure Blob, S3, CDN, proxy, or web server), OCSP, and on-network / off-network certutil verification.",
            stText, stBg, stInk,
            "Guided verify...",
            OpenAssessSection2Dialog,
            body);
    }

    private Border BuildAssessSection3DisasterResiliency(LabScorecardResult scorecard)
    {
        var body = new StackPanel();
        body.Children.Add(AssessTriStateRow(
            "Multi-site HTTP CRL / AIA survivability",
            _assessment.RedundantHttpRevocation,
            _assessment.IsObserved("hasRedundantHttpRevocation"),
            v => { _assessment.RedundantHttpRevocation = v; RenderAssess(); },
            "HTTP CDP/AIA endpoints survive a datacenter or region outage (e.g., geo-redundant Azure Blob/S3 + CDN, GSLB/load-balanced multi-site web servers, or redundant reverse proxies) so existing certificates keep validating."));
        if (_assessment.Ocsp == AssessAnswer.Yes)
            body.Children.Add(AssessTriStateRow(
                "Multi-site OCSP responder redundancy",
                _assessment.RedundantOcsp,
                _assessment.IsObserved("hasRedundantOcsp"),
                v => { _assessment.RedundantOcsp = v; RenderAssess(); },
                "Multiple OCSP responders deployed across distinct sites or regions behind DNS/load balancing."));
        body.Children.Add(AssessTriStateRow(
            "Redundant multi-site Issuing CAs (active-active A/B)",
            _assessment.RedundantIssuingCa,
            _assessment.IsObserved("hasRedundantIssuingCa"),
            v => { _assessment.RedundantIssuingCa = v; RenderAssess(); },
            "Two or more Issuing CAs across distinct sites/regions under the shared Offline Root CA so new issuance continues if one site fails."));
        body.Children.Add(AssessTriStateRow(
            "Automated daily CA DB & registry backups",
            _assessment.AutomatedDbBackup,
            _assessment.IsObserved("hasAutomatedDbBackup"),
            v => { _assessment.AutomatedDbBackup = v; RenderAssess(); },
            "Unattended nightly CA database and registry backups (e.g., gMSA + Task Scheduler or backup agent) without storing CA private key passwords."));
        body.Children.Add(AssessTriStateRow(
            "Practiced CA backup & recovery drill (past 12 mo)",
            _assessment.PracticedBackupDrill,
            false,
            v => { _assessment.PracticedBackupDrill = v; RenderAssess(); },
            "Full CA database and key recovery tested in a non-production restore exercise within the last 12 months."));

        var drPillar = scorecard.Pillars.FirstOrDefault(p => p.Name.StartsWith("Disaster", StringComparison.Ordinal));
        var stText = drPillar is not null ? $"DR {drPillar.Earned}/{drPillar.Max} pts" : "Review DR";
        var stBg = drPillar is not null && drPillar.Percent >= 75 ? "#DCFCE7" : drPillar is not null && drPillar.Percent >= 40 ? "#FEF3C7" : "#FEE2E2";
        var stInk = drPillar is not null && drPillar.Percent >= 75 ? "#166534" : drPillar is not null && drPillar.Percent >= 40 ? "#92400E" : "#991B1B";

        return BuildCollapsibleSectionCard(
            "sec-dr", "3",
            "Disaster Resiliency & Business Continuity",
            "Datacenter/region failure survivability: HTTP revocation continuity, active-active Issuing CAs, backups, and restore drills.",
            stText, stBg, stInk,
            "Guided assessment...",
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
            "AD CS role separation enforced (RoleSeparationEnabled=1)",
            _assessment.RoleSeparation,
            _assessment.IsObserved("hasRoleSeparation"),
            v => { _assessment.RoleSeparation = v; RenderAssess(); },
            "Common Criteria role separation enabled with distinct CA Admin, Certificate Manager, Auditor, and Backup Operator groups (no overlapping membership)."));
        body.Children.Add(AssessTriStateRow(
            "CA auditing enabled (AuditFilter = 127 + local auditpol)",
            _assessment.CaAuditing,
            _assessment.IsObserved("hasCaAuditing"),
            v => { _assessment.CaAuditing = v; RenderAssess(); },
            "All 7 AD CS audit categories enabled (AuditFilter = 127) paired with OS Object Access / Certification Services auditing."));
        body.Children.Add(AssessTriStateRow(
            "Static RPC port pinning on Issuing CA / DCs",
            _assessment.StaticRpc,
            _assessment.IsObserved("hasStaticRpc"),
            v => { _assessment.StaticRpc = v; RenderAssess(); },
            "DCOM/RPC endpoints pinned to fixed ports on Issuing CAs and Domain Controllers so firewalls do not require wide dynamic port ranges."));
        body.Children.Add(AssessTriStateRow(
            "Proactive alerts for pending approvals & CRL expiry",
            _assessment.PkiAlerting,
            _assessment.IsObserved("hasPkiAlerting"),
            v => { _assessment.PkiAlerting = v; RenderAssess(); },
            "Automated email, SIEM, or monitoring alerts for pending certificate approval requests and upcoming Issuing or Root CRL/CA expirations."));

        string stText, stBg, stInk;
        if (_assessment.DiscoveredCas.Count > 0)
        {
            var insp = _assessment.DiscoveredCas.Count(c => c.LocalInspected);
            stText = $"{insp}/{_assessment.DiscoveredCas.Count} CA(s) inspected";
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
            "Per-CA Host Security Controls",
            "Verify RoleSeparationEnabled, AuditFilter=127, static RPC, KSP, and alerting on each active Issuing CA (detects cross-CA drift).",
            stText, stBg, stInk,
            "Guided per-CA...",
            OpenAssessSection4Dialog,
            body);
    }

    private Border BuildAssessSection5Governance()
    {
        var body = new StackPanel();
        body.Children.Add(AssessTriStateRow(
            "Dedicated Tier 0 PKI management jump host / PAW",
            _assessment.JumpServer,
            false,
            v => { _assessment.JumpServer = v; RenderAssess(); },
            "Admins manage Tier 0 PKI servers strictly from a hardened jump host or PAW with isolated RDP/WinRM/RSAT access."));
        body.Children.Add(AssessTriStateRow(
            "Tier 0 AD isolation & DC logon restriction GPO",
            _assessment.Tier0Hardening,
            false,
            v => { _assessment.Tier0Hardening = v; RenderAssess(); },
            "Dedicated Tier 0 admin OU/accounts paired with Domain Controller interactive/RDP logon restriction GPOs."));
        body.Children.Add(AssessTriStateRow(
            "Windows Security Baseline GPOs enforced",
            _assessment.SecurityBaseline,
            false,
            v => { _assessment.SecurityBaseline = v; RenderAssess(); },
            "Hardened Windows Security Baselines applied across Domain Controllers and PKI servers (NTLMv2, SMB signing, LDAP signing/channel binding)."));
        body.Children.Add(AssessTriStateRow(
            "Host firewall deny-inbound segmentation",
            _assessment.DenyInboundFirewall,
            false,
            v => { _assessment.DenyInboundFirewall = v; RenderAssess(); },
            "Default-deny inbound host firewall policy scoped strictly to required PKI ports and management jump host IPs."));
        body.Children.Add(AssessTriStateRow(
            "Formal Key Ceremonies & physical custody records",
            _assessment.KeyCeremony,
            false,
            v => { _assessment.KeyCeremony = v; RenderAssess(); },
            "Documented Root/Issuing CA key ceremonies with signed transcripts, witness attestations, and tamper-evident custody logs."));
        if (_assessment.KeyCeremony == AssessAnswer.Yes)
        {
            var modeBox = AssessCombo("AssessCeremonyMode",
                LabCeremony.Modes.Select(m => (m.Id, m.Title)).ToList(),
                _assessment.CeremonyMode,
                v => { _assessment.CeremonyMode = v; RenderAssess(); });
            body.Children.Add(LabeledAssess("Key Ceremony protection mode", modeBox));
        }
        body.Children.Add(AssessTriStateRow(
            "Witnessed change ratification (separation of duties)",
            _assessment.ChangeRatification,
            false,
            v => { _assessment.ChangeRatification = v; RenderAssess(); },
            "Independent second-person review and sign-off required for PKI configuration, template, and ceremony changes."));

        var answers = new[] { _assessment.JumpServer, _assessment.Tier0Hardening, _assessment.SecurityBaseline, _assessment.DenyInboundFirewall, _assessment.KeyCeremony, _assessment.ChangeRatification };
        var (stText, stBg, stInk) = SectionAnswerBadge(answers);

        return BuildCollapsibleSectionCard(
            "sec-gov", "5",
            "Tier 0 Isolation, Governance & Ceremonies",
            "Human-verified controls that scripts alone cannot prove: PAW/jump host, Tier 0 GPOs, key ceremony transcripts, and witnessed changes.",
            stText, stBg, stInk,
            "Guided review...",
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
        var scoreColor = ScoreRingBrush(scorecard.Score);

        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var ringPanel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        ringPanel.Children.Add(BuildScoreRing(scorecard.Score, 92, 8.5, "out of 100", "AssessScoreNumber"));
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
                    Text = $"Shadow SubCA Alert: Root CA ledger shows {_assessment.RootIssuedSubCas.Count} active unrevoked SubCA cert(s), vs. {_assessment.ExpectedActiveSubCaCount} expected active Issuing CA(s) in AD ({_assessment.UnaccountedRootSubCaCount} unaccounted).",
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
                        ? $"AD Trust Store Alert: {_assessment.Sha1TrustCount} legacy SHA-1 CA certificate(s) ({_assessment.TrustHygieneRiskCount} total risk item(s)) are still published in AD. Open Section 1 to review & triage."
                        : $"AD Trust Store Hygiene: {_assessment.TrustHygieneRiskCount} expired, weak-key, or decommissioned CA certificate(s) are still published in AD.",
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
                    Text = $"Exfiltration Risk Deduction (-{scorecard.PenaltyPoints} pts · base {scorecard.BaseScore} \u2192 {scorecard.Score}): {scorecard.PenaltyReason}",
                    FontSize = 11.5,
                    Foreground = Freeze("#991B1B"),
                    TextWrapping = TextWrapping.Wrap
                }
            });
        }

        // Disaster Resiliency Verdict
        stack.Children.Add(new Border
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
                    Text = $"{telemetry.UnsureCount} control(s) marked 'Unsure' (0 credit until verified): "
                        + string.Join(", ", telemetry.UnsureItems.Take(4).Select(i => i.Title))
                        + (telemetry.UnsureCount > 4 ? $" +{telemetry.UnsureCount - 4} more" : "")
                        + ". Full verification checklist is included in the exported report.",
                    FontSize = 11.5,
                    Foreground = Freeze("#92400E"),
                    TextWrapping = TextWrapping.Wrap
                }
            });
        }

        // Top prioritized remediation gaps — compact expandable point cards with hover tooltips
        if (scorecard.NextTimeRecommendations.Count > 0)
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
                Text = "TOP PRIORITIES TO STRENGTHEN THIS PKI",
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
            Content = "Export Assessment Report (HTML + MD)...",
            Style = Chip("ChipButtonPrimary"),
            Margin = new Thickness(0, 0, 8, 6)
        };
        AutomationProperties.SetAutomationId(exportBtn, "AssessExportButton");
        exportBtn.Click += (_, _) => ExportAssessmentReport(scorecard);
        actions.Children.Add(exportBtn);

        var buildBtn = new Button
        {
            Content = "Build a Remediation Lab  \u203A",
            Style = Chip("ChipButtonAccent"),
            Margin = new Thickness(0, 0, 0, 6),
            ToolTip = "Carry this assessed PKI posture into the Lab Designer to build and test improvements in an isolated lab."
        };
        AutomationProperties.SetAutomationId(buildBtn, "AssessToBuildButton");
        buildBtn.Click += (_, _) =>
        {
            var baseDesign = NewDesign();
            foreach (var pair in _assessment.ToDesignAnswers())
                baseDesign[pair.Key] = pair.Value;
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
        seg.Children.Add(TriStateButton("Yes", value == AssessAnswer.Yes, "#DCFCE7", "#166534", "#86EFAC", () => onChanged(AssessAnswer.Yes)));
        seg.Children.Add(TriStateButton("No", value == AssessAnswer.No, "#FEE2E2", "#991B1B", "#FCA5A5", () => onChanged(AssessAnswer.No)));
        seg.Children.Add(TriStateButton("Unsure", value == AssessAnswer.Unsure, "#FEF3C7", "#92400E", "#FCD34D", () => onChanged(AssessAnswer.Unsure)));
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

    private Button TriStateButton(string text, bool selected, string activeBg, string activeInk, string activeBorder, Action onClick)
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

        StatusText.Text = $"Merged {importedCount} JSON file(s) from {_assessment.CollectedSourceHost} ({_assessment.ObservedFields.Count} field(s) observed).";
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
            Title = "Save Read-Only PKI Assessment Collector (recommended: C:\\Temp\\PkiFoundry)",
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
            Title = "Export PKI Assessment Scorecard",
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
        StatusText.Text = "Exported PKI Assessment Scorecard to " + dlg.FileName + " and " + Path.GetFileName(mdPath);
        ShowSaved("Assessment exported", "Saved HTML and Markdown scorecard reports.");
    }

    private static TextBlock AssessGroupHeader(string title) => new()
    {
        Text = title,
        FontSize = 13,
        FontWeight = FontWeights.SemiBold,
        Foreground = TealInk,
        Margin = new Thickness(0, 12, 0, 4)
    };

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
