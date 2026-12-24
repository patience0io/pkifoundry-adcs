using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

/// <summary>
/// Prepare for production (ADR 037): the intended design beside what the lab rehearsed, and the pack that is written
/// from it. Nothing here runs or reaches a production system.
/// </summary>
public partial class MainWindow
{
    private const string ProductionStep = "production";

    /// <summary>The lab whose report page asked for a production plan, before there is one.</summary>
    private string? _productionFor;

    /// <summary>Where the last pack went, and the lab it belongs to.</summary>
    private (string Lab, string Folder)? _packFolder;

    private readonly HashSet<string> _planGroups = new(StringComparer.Ordinal);

    private bool ShowsProduction() => _project is not null
        && (_project.Production is not null || _productionFor == _project.Id || LabGoals.Of(AnswersOnScreen()) == LabGoals.Production);

    /// <summary>On the report page of a lab with another goal: the way to a production plan.</summary>
    private void AddProductionOffer()
    {
        if (_project is null || ShowsProduction())
            return;
        var row = new DockPanel();
        var open = ProductionButton("ProductionOffer", "Compare with your design", () =>
        {
            _productionFor = _project.Id;
            RefitKeepingCurrent();
            GoToStep(_steps.FindIndex(step => step.Id == ProductionStep));
        });
        DockPanel.SetDock(open, Dock.Right);
        row.Children.Add(open);
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = "Planning a production PKI?", FontWeight = FontWeights.SemiBold, FontSize = 14 });
        text.Children.Add(Muted("Write down the design you intend to build. Foundry shows what this lab rehearsed, what it did differently and what is still open.", 12.5));
        row.Children.Add(text);
        ReportDashboardHost.Children.Add(GuideCard(row, "ProductionOfferCard"));
    }

    private Button ProductionButton(string id, string label, Action click, bool primary = false, string? tip = null)
    {
        var button = new Button
        {
            Content = label, Style = Chip(primary ? "ChipButtonPrimary" : "ChipButtonMuted"), Margin = new Thickness(0, 0, 8, 6),
            VerticalAlignment = VerticalAlignment.Center, ToolTip = tip
        };
        AutomationProperties.SetAutomationId(button, id);
        button.Click += (_, _) => click();
        return button;
    }

    private void RenderProduction()
    {
        var host = ProductionPanel;
        host.Children.Clear();
        if (_project is not { } project)
            return;
        host.Children.Add(new TextBlock { Text = "Prepare for production", FontSize = 18, FontWeight = FontWeights.SemiBold });
        host.Children.Add(Muted("Write down the design you intend to build and compare it with what this lab rehearsed.", 13));
        var notice = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12.5 };
        notice.Inlines.Add(new System.Windows.Documents.Run("Confidential. ") { FontWeight = FontWeights.SemiBold });
        notice.Inlines.Add(new System.Windows.Documents.Run(ProductionPlans.Confidential + " " + ProductionPlans.NotApproval));
        AutomationProperties.SetAutomationId(notice, "ProductionNotice");
        host.Children.Add(new Border { Child = notice, Background = Freeze("#FFF4D6"), BorderBrush = Freeze("#C98A1B"), BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 10, 0, 12) });
        if (project.Production is not { } plan)
        {
            StartPlan(host, project);
            return;
        }

        var updates = new Dictionary<string, Action<PlanResult>>(StringComparer.Ordinal);
        var summary = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetAutomationId(summary, "ProductionSummary");
        var open = Muted("", 12.5);
        AutomationProperties.SetAutomationId(open, "ProductionOpen");
        var head = new StackPanel();
        head.Children.Add(summary);
        head.Children.Add(open);
        var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, -6) };
        actions.Children.Add(ProductionButton("ProductionWrite", "Write the pack", () => WritePack(project), primary: true,
            "Writes the pack, a ceremony kit and CAPolicy.inf drafts into a new folder under this lab."));
        if (_packFolder is { } last && last.Lab == project.Id)
            actions.Children.Add(ProductionButton("ProductionReveal", "Show the last pack", () =>
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + last.Folder + "\"") { UseShellExecute = true })));
        actions.Children.Add(ProductionButton("ProductionRestart", "Start over", () =>
        {
            if (MessageBox.Show(this, "Remove the intended design and its reasons from this lab? Packs you already wrote stay in the lab folder.", "Start over",
                    MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK)
                return;
            project.Production = null;
            _productionFor = project.Id;
            SaveProject();
            RenderProduction();
        }));
        head.Children.Add(actions);
        host.Children.Add(GuideCard(head, "ProductionHead"));

        var results = ProductionPlans.Compare(_workspace.Journeys, project, plan);
        foreach (var group in results.GroupBy(item => item.Question.Group))
        {
            var rows = new StackPanel { Margin = new Thickness(4, 6, 0, 4) };
            rows.Children.Add(DecisionHeads());
            foreach (var item in group)
                rows.Children.Add(DecisionRow(item, updates));
            var title = new TextBlock { FontSize = 14 };
            var expander = new Expander { Header = title, Content = rows, IsExpanded = _planGroups.Contains(group.Key), HorizontalContentAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 4) };
            AutomationProperties.SetAutomationId(expander, "PlanGroup-" + group.Key.Replace(' ', '-'));
            expander.Expanded += (_, e) => { if (e.OriginalSource == expander) _planGroups.Add(group.Key); };
            expander.Collapsed += (_, e) => { if (e.OriginalSource == expander) _planGroups.Remove(group.Key); };
            _planTitles[group.Key] = (title, expander);
            host.Children.Add(new Border { Child = expander, Background = Brushes.White, BorderBrush = (Brush)FindResource("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 8, 12, 6), Margin = new Thickness(0, 0, 0, 8) });
        }

        void Show()
        {
            var now = ProductionPlans.Compare(_workspace.Journeys, project, plan);
            foreach (var item in now)
                updates.GetValueOrDefault(item.Question.Id)?.Invoke(item);
            foreach (var group in now.GroupBy(item => item.Question.Group))
            {
                if (!_planTitles.TryGetValue(group.Key, out var shown))
                    continue;
                var text = CountStates(group.ToList());
                shown.Title.Inlines.Clear();
                shown.Title.Inlines.Add(new System.Windows.Documents.Run(group.Key) { FontWeight = FontWeights.SemiBold });
                shown.Title.Inlines.Add(new System.Windows.Documents.Run("   " + text) { Foreground = (Brush)FindResource("Muted"), FontSize = 12.5 });
                AutomationProperties.SetName(shown.Expander, group.Key + ", " + text);
            }

            summary.Text = CountStates(now);
            var items = ProductionPack.OpenItems(_workspace.Journeys, project, plan);
            open.Text = items.Count == 0 ? "Nothing is open here. Your own review still decides."
                : items.Count + (items.Count == 1 ? " open item: " : " open items: ") + string.Join(", ", items.GroupBy(item => item.Kind).Select(kind => kind.Count() + " " + LowerFirst(kind.Key))) + ".";
            var conflicts = ProductionPlans.Conflicts(plan);
            if (conflicts.Count > 0)
                open.Text += "\n" + string.Join("\n", conflicts);
        }

        _planChanged = Show;
        Show();
    }

    private readonly Dictionary<string, (TextBlock Title, Expander Expander)> _planTitles = new(StringComparer.Ordinal);
    private Action? _planChanged;

    /// <summary>A question with no decision has nothing to rehearse, so it is counted on its own.</summary>
    private static string CountStates(IReadOnlyCollection<PlanResult> results)
    {
        var undecided = results.Count(item => !item.Decided);
        var counts = results.Where(item => item.Decided).GroupBy(item => item.State).OrderByDescending(group => group.Key)
            .Select(group => group.Count() + " " + LowerFirst(ProductionPack.State(group.Key)));
        return string.Join(" · ", undecided > 0 ? counts.Append(undecided + " not decided") : counts);
    }

    private void StartPlan(Panel host, LabProject project)
    {
        var telemetry = _assessment.ComputeTelemetry();
        var assessed = _assessment.DataCollectionImported || telemetry.ConfirmedYesCount + telemetry.ConfirmedNoCount > 0;
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = "Start the intended design from", FontWeight = FontWeights.SemiBold, FontSize = 15, Margin = new Thickness(0, 0, 0, 4) });
        stack.Children.Add(Muted("Copy the lab and change what will be different. CA names and addresses stay open, because production needs its own. Or start from a PKI you already run, and check every copied value.", 12.5));
        var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, -6) };
        actions.Children.Add(ProductionButton("ProductionFromLab", "This lab", () => Begin(ProductionPlans.CopyLab(_workspace.Journeys, project, DateTimeOffset.Now)), primary: true));
        if (assessed)
            actions.Children.Add(ProductionButton("ProductionFromAssess", "The PKI you assessed", () => Begin(ProductionPlans.CopyAssessment(_assessment, DateTimeOffset.Now))));
        actions.Children.Add(ProductionButton("ProductionImport", "Assessment files...", () =>
        {
            if (ImportAssessmentJsonFiles())
                Begin(ProductionPlans.CopyAssessment(_assessment, DateTimeOffset.Now));
        }, tip: "Import the JSON files from the read-only assessment script."));
        stack.Children.Add(actions);
        host.Children.Add(GuideCard(stack, "ProductionStart"));

        void Begin(ProductionPlan plan)
        {
            project.Production = plan;
            _planGroups.Clear();
            _planGroups.Add(ProductionPlans.GroupDesign);
            SaveProject();
            RenderProduction();
        }
    }

    private static void PlanColumns(Grid row)
    {
        foreach (var share in new[] { 1.1, 2, 2.4, 1.8 })
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(share, GridUnitType.Star) });
    }

    private Grid DecisionHeads()
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        PlanColumns(row);
        foreach (var (text, column) in new[] { ("Intended", 1), ("Reason", 2), ("In the lab", 3) })
        {
            var head = Muted(text, 12);
            head.Margin = new Thickness(column == 3 ? 12 : 1, 0, 0, 0);
            Grid.SetColumn(head, column);
            row.Children.Add(head);
        }

        return row;
    }

    /// <summary>One decision: what is intended, why, and what the lab did.</summary>
    private Grid DecisionRow(PlanResult item, Dictionary<string, Action<PlanResult>> updates)
    {
        var question = item.Question;
        var row = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        PlanColumns(row);
        void Cell(UIElement element, int column)
        {
            Grid.SetColumn(element, column);
            row.Children.Add(element);
        }

        Cell(new TextBlock { Text = question.Title, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 8, 0), ToolTip = question.Hint.Length > 0 ? question.Hint : null }, 0);
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Style = (Style)FindResource("ErrorText"), Visibility = Visibility.Collapsed };
        AutomationProperties.SetAutomationId(error, "PlanError-" + question.Id);
        var value = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
        var reason = new TextBox { Text = item.Reason ?? "", TextWrapping = TextWrapping.Wrap, MaxLength = ProductionPlans.MaxReason, ToolTip = "Why this is the right choice", VerticalAlignment = VerticalAlignment.Top };
        AutomationProperties.SetAutomationId(reason, "PlanReason-" + question.Id);
        AutomationProperties.SetName(reason, "Reason for " + question.Group + " " + question.Title);
        Func<string?> read;
        if (question.Kind == DecisionKind.Choice)
        {
            var pick = new ComboBox { VerticalAlignment = VerticalAlignment.Top };
            pick.Items.Add(new ComboBoxItem { Content = "Not decided" });
            foreach (var (option, label) in question.Options)
                pick.Items.Add(new ComboBoxItem { Content = label, Tag = option });
            pick.SelectedIndex = 1 + question.Options.ToList().FindIndex(option => option.Value == item.Value);
            AutomationProperties.SetAutomationId(pick, "Plan-" + question.Id);
            AutomationProperties.SetName(pick, question.Group + " " + question.Title);
            read = () => (pick.SelectedItem as ComboBoxItem)?.Tag as string;
            pick.SelectionChanged += (_, _) =>
            {
                Keep();
                SaveProject();
                // These decide which other questions there are.
                if (question.Id is ProductionPlans.Shape or ProductionPlans.Chains or ProductionPlans.Witness)
                    Dispatcher.BeginInvoke(RenderProduction);
            };
            value.Children.Add(pick);
        }
        else
        {
            var box = new TextBox { Text = item.Value ?? "", VerticalAlignment = VerticalAlignment.Top };
            AutomationProperties.SetAutomationId(box, "Plan-" + question.Id);
            AutomationProperties.SetName(box, question.Group + " " + question.Title);
            read = () => box.Text;
            box.TextChanged += (_, _) => Keep();
            box.LostFocus += (_, _) => SaveProject();
            value.Children.Add(box);
        }

        reason.TextChanged += (_, _) => Keep();
        reason.LostFocus += (_, _) => SaveProject();
        value.Children.Add(error);
        Cell(value, 1);
        Cell(reason, 2);
        var state = new StackPanel { Margin = new Thickness(12, 4, 0, 0) };
        var mark = new TextBlock { FontWeight = FontWeights.SemiBold, FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetAutomationId(mark, "PlanState-" + question.Id);
        var detail = Muted("", 11.5);
        state.Children.Add(mark);
        state.Children.Add(detail);
        Cell(state, 3);
        updates[question.Id] = shown =>
        {
            mark.Text = ProductionPack.State(shown.State);
            mark.Foreground = shown.State switch { Rehearsal.AsIntended => TealInk, Rehearsal.Differently => Freeze("#92400E"), _ => (Brush)FindResource("Muted") };
            detail.Text = shown.Detail;
            AutomationProperties.SetHelpText(mark, shown.Detail);
        };
        return row;

        void Keep()
        {
            if (_project?.Production is not { } plan)
                return;
            var problem = ProductionPlans.Set(plan, question.Id, read(), reason.Text);
            if (problem is not null)
            {
                // What can't be kept leaves the decision open, never half of what was typed.
                if (ProductionPlans.Set(plan, question.Id, null, reason.Text) is not null && ProductionPlans.Set(plan, question.Id, read(), null) is not null)
                    ProductionPlans.Set(plan, question.Id, null, null);
            }

            error.Text = problem is null ? "" : "Not kept. " + problem;
            error.Visibility = problem is null ? Visibility.Collapsed : Visibility.Visible;
            RefreshDirty();
            _planChanged?.Invoke();
        }
    }

    private void WritePack(LabProject project)
    {
        if (string.IsNullOrEmpty(_projectPath))
            return;
        try
        {
            SaveProject();
            _packFolder = (project.Id, ProductionPack.Write(_projectPath, _workspace.Journeys, project, DateTimeOffset.Now));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusText.Text = "The pack was not written: " + ex.Message;
            return;
        }

        ShowSaved("Pack written", "It is confidential, and it is not an approval to deploy. Open " + ProductionPack.PackFile + " first.");
        StatusText.Text = "Production preparation pack written to " + _packFolder.Value.Folder;
        RenderProduction();
    }
}
