using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

/// <summary>
/// Contextual Lab Prerequisites &amp; Readiness Assessment UI:
/// - Compact 1-line strip in Design a lab for optional early review.
/// - Condensed, collapsible modal triggered when clicking Create lab on labs with significant prerequisites
///   (basic single-tier labs proceed immediately with zero friction).
/// </summary>
public partial class MainWindow
{
    private readonly Dictionary<string, AssessAnswer> _designerReadinessResponses = new(StringComparer.OrdinalIgnoreCase);

    private Dictionary<string, AssessAnswer> ActiveReadinessResponses() =>
        _project is not null ? _project.ReadinessResponses : _designerReadinessResponses;

    private static (string BgHex, string BorderHex, string InkHex, string Label) ReadinessColors(ReadinessLevel level) => level switch
    {
        ReadinessLevel.Ready => ("#DCFCE7", "#86EFAC", "#166534", "Ready \u2713"),
        ReadinessLevel.NeedsAttention => ("#FEF2F2", "#FECACA", "#991B1B", "Needs Attention"),
        _ => ("#F0F9FF", "#BAE6FD", "#075985", "To review")
    };

    /// <summary>
    /// Ultra-compact 1-line resource &amp; prerequisites strip on Design a lab so users can revisit
    /// prerequisites anytime without cluttering the page.
    /// </summary>
    private Border BuildReadinessStrip(
        IReadOnlyDictionary<string, string> answers,
        Action onUpdated,
        bool compact = false,
        string automationPrefix = "Readiness")
    {
        var summary = LabReadiness.Evaluate(answers, LabInventory.Plan(answers, _project?.MachineNames, _project?.MachineAddresses,
                KeysFor(answers, _project == null || ReferenceEquals(answers, _startDesign) || ReferenceEquals(answers, _pendingDesign))), responses: ActiveReadinessResponses());
        var (bgHex, borderHex, inkHex, badgeLabel) = ReadinessColors(summary.Status);
        var res = summary.Resources;

        var actionBtn = new Button
        {
            Content = "Prerequisites...",
            Style = Chip("ChipButtonMuted"),
            FontSize = 11.5,
            Padding = new Thickness(9, 2, 9, 2),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0),
            ToolTip = "Review aggregate VM resources, recommended host capacity, and contextual prerequisites for this lab."
        };
        AutomationProperties.SetAutomationId(actionBtn, automationPrefix + "CheckButton");
        actionBtn.Click += (_, _) => ShowLabReadinessDialog(answers, onUpdated);

        var statusPill = new Border
        {
            Background = Freeze(bgHex),
            BorderBrush = Freeze(borderHex),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(7, 1, 7, 1),
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = badgeLabel,
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Freeze(inkHex)
            }
        };
        AutomationProperties.SetAutomationId(statusPill, automationPrefix + "Status");
        AutomationProperties.SetName(statusPill, badgeLabel);

        var leftWrap = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        leftWrap.Children.Add(statusPill);
        leftWrap.Children.Add(new TextBlock
        {
            Text = $"{res.VmSummary} · Rec. host: {res.RecommendedHostSummary}",
            FontSize = 11.5,
            Foreground = (Brush)FindResource("Muted"),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        });

        var row = new DockPanel();
        DockPanel.SetDock(actionBtn, Dock.Right);
        row.Children.Add(actionBtn);
        row.Children.Add(leftWrap);

        return new Border
        {
            Background = Freeze("#F8FAFC"),
            BorderBrush = (Brush)FindResource("Line"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(0, compact ? 4 : 6, 0, compact ? 2 : 4),
            Child = row
        };
    }

    /// <summary>
    /// Condensed, collapsible Lab Prerequisites &amp; Readiness Assessment modal.
    /// Auto-collapses details/guidance unless a check is a Blocker, unmet, or expanded by the user.
    /// </summary>
    private void ShowLabReadinessDialog(
        IReadOnlyDictionary<string, string> answers,
        Action? onUpdated = null,
        Action? onProceed = null,
        string? proceedLabel = null,
        Action? onCustomize = null)
    {
        var responses = ActiveReadinessResponses();
        var expandedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var showTpmMachines = false;
        var dialog = new Window
        {
            Title = "Lab Prerequisites & Readiness",
            Owner = this,
            Width = 680,
            SizeToContent = SizeToContent.Height,
            MaxHeight = 620,
            MinWidth = 560,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Freeze("#F8FAFC")
        };
        AutomationProperties.SetAutomationId(dialog, "LabReadinessDialog");

        var rootGrid = new Grid();
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var headerHost = new Border
        {
            Background = Brushes.White,
            BorderBrush = (Brush)FindResource("Line"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(18, 12, 18, 12)
        };
        Grid.SetRow(headerHost, 0);
        rootGrid.Children.Add(headerHost);

        var bodyStack = new StackPanel { Margin = new Thickness(18, 12, 18, 12) };
        var scroller = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = 440,
            Content = bodyStack
        };
        Grid.SetRow(scroller, 1);
        rootGrid.Children.Add(scroller);

        var footerHost = new Border
        {
            Background = Brushes.White,
            BorderBrush = (Brush)FindResource("Line"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(18, 10, 18, 10)
        };
        Grid.SetRow(footerHost, 2);
        rootGrid.Children.Add(footerHost);

        void Render()
        {
            var summary = LabReadiness.Evaluate(answers, LabInventory.Plan(answers, _project?.MachineNames, _project?.MachineAddresses,
                KeysFor(answers, _project == null || ReferenceEquals(answers, _startDesign) || ReferenceEquals(answers, _pendingDesign))), host: _project?.HyperVHost, responses: responses);
            var (bgHex, borderHex, inkHex, badgeLabel) = ReadinessColors(summary.Status);
            var res = summary.Resources;

            // Compact Header
            var headDock = new DockPanel();
            var pill = new Border
            {
                Background = Freeze(bgHex),
                BorderBrush = Freeze(borderHex),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(10, 3, 10, 3),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 0, 0),
                Child = new TextBlock
                {
                    Text = badgeLabel,
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Freeze(inkHex)
                }
            };
            DockPanel.SetDock(pill, Dock.Right);
            headDock.Children.Add(pill);

            var titleStack = new StackPanel();
            titleStack.Children.Add(new TextBlock
            {
                Text = "Lab Prerequisites & Readiness",
                FontSize = 16.5,
                FontWeight = FontWeights.SemiBold
            });
            titleStack.Children.Add(new TextBlock
            {
                Text = summary.Headline,
                FontSize = 12,
                Foreground = summary.Status == ReadinessLevel.NeedsAttention ? Freeze("#991B1B") : (Brush)FindResource("Muted"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 1, 0, 0)
            });
            headDock.Children.Add(titleStack);
            headerHost.Child = headDock;

            // Body
            bodyStack.Children.Clear();

            // 1. Compact 2-column resource strip (Aggregate VM Allocation | Recommended Host Capacity)
            var capGrid = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, -8, 10) };
            capGrid.Children.Add(CompactResourceTile(
                "AGGREGATE VM ALLOCATION",
                res.VmSummary,
                res.AggregateSummary,
                "#FFFFFF", "#E2E8F0", "#475569"));
            capGrid.Children.Add(CompactResourceTile(
                "RECOMMENDED HOST CAPACITY",
                res.RecommendedHostSummary,
                LabEnvironment.HostingInfo(LabEnvironment.Hosting(answers)).Title
                    + (res.OfflineMachines > 0 ? " · Offline CAs stay off between ceremonies" : ""),
                "#F0FDFA", "#99F6E4", "#0F5C5A"));
            bodyStack.Children.Add(capGrid);

            if (summary.VirtualTpm is { } setup)
            {
                var label = new StackPanel { Orientation = Orientation.Horizontal };
                label.Children.Add(CaIcon(DeviceIcon, 15));
                label.Children.Add(new TextBlock { Text = setup.Title, Foreground = TealInk,
                    FontSize = 12.5, FontWeight = FontWeights.SemiBold });
                var names = string.Join(" · ", setup.Machines);
                var targets = Muted(names, 11.5);
                targets.TextWrapping = TextWrapping.Wrap;
                targets.Margin = new Thickness(23, 4, 0, 0);
                var details = new Expander { Header = label, Content = targets, IsExpanded = showTpmMachines };
                details.Expanded += (_, _) => showTpmMachines = true;
                details.Collapsed += (_, _) => showTpmMachines = false;
                AutomationProperties.SetAutomationId(details, "ReadinessVirtualTpm");
                AutomationProperties.SetName(details, setup.Title);
                AutomationProperties.SetHelpText(details, setup.Guidance + " " + names);
                var guidance = Muted(setup.Guidance, 12);
                guidance.TextWrapping = TextWrapping.Wrap;
                guidance.Margin = new Thickness(23, 2, 0, 0);
                bodyStack.Children.Add(new Border
                {
                    Background = SelectedFill, CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 0, 0, 10),
                    Child = new StackPanel { Children = { details, guidance } }
                });
            }

            if (summary.Checks.Count == 0 && summary.VirtualTpm == null)
            {
                bodyStack.Children.Add(new Border
                {
                    Background = Freeze("#F0FDFA"),
                    BorderBrush = Freeze("#99F6E4"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 8, 10, 8),
                    Child = new TextBlock
                    {
                        Text = "No complex hardware, ceremony, or host prerequisites for this lab. Ready to create.",
                        FontSize = 12,
                        Foreground = Freeze("#115E59"),
                        TextWrapping = TextWrapping.Wrap
                    }
                });
            }
            else
            {
                foreach (var check in summary.Checks)
                {
                    var isBlocker = check.Severity == PrerequisiteSeverity.Blocker;
                    var isUnmet = check.IsUnmet;
                    var isExpanded = isBlocker || isUnmet || expandedIds.Contains(check.Id);
                    var cardBg = isBlocker ? "#FEF2F2" : isUnmet ? "#FFFBEB" : "#FFFFFF";
                    var cardBorder = isBlocker ? "#FECACA" : isUnmet ? "#FDE68A" : "#E2E8F0";

                    var card = new Border
                    {
                        Background = Freeze(cardBg),
                        BorderBrush = Freeze(cardBorder),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(8),
                        Padding = new Thickness(10, 7, 10, 7),
                        Margin = new Thickness(0, 0, 0, 5)
                    };

                    var cardStack = new StackPanel();
                    var topRow = new DockPanel();

                    var rightControls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    if (check.SupportsResponse)
                    {
                        rightControls.Children.Add(BuildReadinessTriState(check.Id, check.Response, check.YesMeansUnmet, chosen =>
                        {
                            responses[check.Id] = chosen;
                            if (_project is not null)
                                SaveProject();
                            onUpdated?.Invoke();
                            Render();
                        }));
                    }

                    var expandBtn = new Button
                    {
                        Content = isExpanded ? "\u25BE" : "\u25B8",
                        Style = Chip("ChipButtonMuted"),
                        FontSize = 11,
                        Padding = new Thickness(6, 1, 6, 1),
                        Margin = new Thickness(6, 0, 0, 0),
                        ToolTip = isExpanded ? "Hide details" : "Show details & guidance"
                    };
                    expandBtn.Click += (_, _) =>
                    {
                        if (!expandedIds.Add(check.Id))
                            expandedIds.Remove(check.Id);
                        Render();
                    };
                    rightControls.Children.Add(expandBtn);
                    DockPanel.SetDock(rightControls, Dock.Right);
                    topRow.Children.Add(rightControls);

                    var headWrap = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    var (sevBg, sevInk, sevLbl) = isBlocker
                        ? ("#FEE2E2", "#991B1B", "Blocker")
                        : isUnmet
                            ? ("#FEF3C7", "#92400E", "Attention")
                            : check.IsSatisfied
                                ? ("#DCFCE7", "#166534", "OK")
                                : ("#F1F5F9", "#475569", check.Category);
                    headWrap.Children.Add(new Border
                    {
                        Background = Freeze(sevBg),
                        CornerRadius = new CornerRadius(8),
                        Padding = new Thickness(6, 1, 6, 1),
                        Margin = new Thickness(0, 0, 6, 0),
                        VerticalAlignment = VerticalAlignment.Center,
                        Child = new TextBlock { Text = sevLbl, FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = Freeze(sevInk) }
                    });
                    headWrap.Children.Add(new TextBlock
                    {
                        Text = check.Title,
                        FontSize = 12,
                        FontWeight = FontWeights.SemiBold,
                        TextWrapping = TextWrapping.Wrap,
                        VerticalAlignment = VerticalAlignment.Center
                    });
                    topRow.Children.Add(headWrap);
                    cardStack.Children.Add(topRow);

                    if (isExpanded)
                    {
                        cardStack.Children.Add(new TextBlock
                        {
                            Text = check.Detail,
                            FontSize = 11.5,
                            Foreground = (Brush)FindResource("Muted"),
                            TextWrapping = TextWrapping.Wrap,
                            Margin = new Thickness(0, 5, 0, 0)
                        });
                        if (!string.IsNullOrWhiteSpace(check.ActionableGuidance))
                        {
                            cardStack.Children.Add(new Border
                            {
                                Background = Freeze(isBlocker ? "#FEE2E2" : "#F8FAFC"),
                                BorderBrush = Freeze(isBlocker ? "#FCA5A5" : "#CBD5E1"),
                                BorderThickness = new Thickness(1),
                                CornerRadius = new CornerRadius(6),
                                Padding = new Thickness(8, 4, 8, 4),
                                Margin = new Thickness(0, 5, 0, 0),
                                Child = new TextBlock
                                {
                                    Text = "Guidance: " + check.ActionableGuidance,
                                    FontSize = 11.5,
                                    Foreground = Freeze(isBlocker ? "#991B1B" : "#334155"),
                                    TextWrapping = TextWrapping.Wrap
                                }
                            });
                        }
                    }

                    card.Child = cardStack;
                    bodyStack.Children.Add(card);
                }
            }

            // Footer
            var footDock = new DockPanel();
            var rightBtns = new StackPanel { Orientation = Orientation.Horizontal };
            var closeBtn = new Button
            {
                Content = onProceed is not null ? "Back" : "Close",
                Style = Chip("ChipButtonMuted"),
                Padding = new Thickness(14, 5, 14, 5),
                Margin = new Thickness(0, 0, onProceed is not null ? 8 : 0, 0)
            };
            closeBtn.Click += (_, _) => dialog.Close();
            rightBtns.Children.Add(closeBtn);

            if (onCustomize is not null && summary.Status != ReadinessLevel.Ready)
            {
                var customizeBtn = new Button
                {
                    Content = "Customize lab",
                    Style = Chip("ChipButtonAccent"),
                    Padding = new Thickness(12, 5, 12, 5),
                    Margin = new Thickness(0, 0, onProceed is not null ? 8 : 0, 0),
                    ToolTip = "Jump straight to Design a lab to adjust hierarchies, hosting, or key protection."
                };
                AutomationProperties.SetAutomationId(customizeBtn, "ReadinessCustomizeButton");
                customizeBtn.Click += (_, _) =>
                {
                    dialog.Close();
                    onCustomize();
                };
                rightBtns.Children.Add(customizeBtn);
            }

            if (onProceed is not null)
            {
                var label = proceedLabel ?? (summary.Status == ReadinessLevel.NeedsAttention ? "Create lab with warnings  \u203A" : "Create lab  \u203A");
                var proceedBtn = new Button
                {
                    Content = label,
                    Style = Chip("ChipButtonPrimary"),
                    Padding = new Thickness(16, 5, 16, 5)
                };
                AutomationProperties.SetAutomationId(proceedBtn, "ReadinessProceedButton");
                proceedBtn.Click += (_, _) =>
                {
                    dialog.Close();
                    onProceed();
                };
                rightBtns.Children.Add(proceedBtn);
            }

            DockPanel.SetDock(rightBtns, Dock.Right);
            footDock.Children.Add(rightBtns);
            var totals = new List<string>();
            if (summary.VerifiedYesCount > 0) totals.Add($"{summary.VerifiedYesCount} ready");
            if (summary.UnmetNoCount > 0) totals.Add($"{summary.UnmetNoCount} for review");
            if (summary.UnsureCount > 0) totals.Add($"{summary.UnsureCount} unsure");
            var counts = new TextBlock
            {
                Text = string.Join(" · ", totals),
                FontSize = 11.5,
                Foreground = (Brush)FindResource("Muted"),
                VerticalAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetAutomationId(counts, "ReadinessCounts");
            footDock.Children.Add(counts);
            footerHost.Child = footDock;
        }

        Render();
        dialog.Content = rootGrid;
        dialog.ShowDialog();
    }

    private Border CompactResourceTile(string eyebrow, string headline, string subline, string bgHex, string borderHex, string accentHex)
    {
        return new Border
        {
            Background = Freeze(bgHex),
            BorderBrush = Freeze(borderHex),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 7, 10, 7),
            Margin = new Thickness(0, 0, 8, 0),
            Child = new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = eyebrow, FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = Freeze(accentHex) },
                    new TextBlock { Text = headline, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 1, 0, 1), TextWrapping = TextWrapping.Wrap },
                    new TextBlock { Text = subline, FontSize = 11, Foreground = (Brush)FindResource("Muted"), TextWrapping = TextWrapping.Wrap }
                }
            }
        };
    }

    private StackPanel BuildReadinessTriState(string checkId, AssessAnswer current, bool yesMeansUnmet, Action<AssessAnswer> onChanged)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        void AddChoice(AssessAnswer val, string label, string activeBg, string activeBorder, string activeInk)
        {
            var active = current == val;
            var btn = new Button
            {
                Content = label,
                FontSize = 10.5,
                FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                Padding = new Thickness(7, 1.5, 7, 1.5),
                Margin = new Thickness(2, 0, 0, 0),
                Background = active ? Freeze(activeBg) : Brushes.White,
                BorderBrush = active ? Freeze(activeBorder) : (Brush)FindResource("Line"),
                BorderThickness = new Thickness(1),
                Foreground = active ? Freeze(activeInk) : (Brush)FindResource("Muted"),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            AutomationProperties.SetAutomationId(btn, $"Readiness-{checkId}-{label}");
            btn.Click += (_, _) => onChanged(val);
            panel.Children.Add(btn);
        }

        if (yesMeansUnmet)
        {
            AddChoice(AssessAnswer.Yes, "Yes", "#FEE2E2", "#DC2626", "#991B1B");
            AddChoice(AssessAnswer.No, "No", "#DCFCE7", "#16A34A", "#166534");
            AddChoice(AssessAnswer.Unsure, "Unsure", "#FEF3C7", "#D97706", "#92400E");
        }
        else
        {
            AddChoice(AssessAnswer.Yes, "Yes", "#DCFCE7", "#16A34A", "#166534");
            AddChoice(AssessAnswer.No, "No", "#FEE2E2", "#DC2626", "#991B1B");
            AddChoice(AssessAnswer.Unsure, "Unsure", "#FEF3C7", "#D97706", "#92400E");
        }
        return panel;
    }
}
