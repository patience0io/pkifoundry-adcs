using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

/// <summary>The four-page guide (ADR 036): Goal, What you have, Design and Review, with the plan beside them.</summary>
public partial class MainWindow
{
    private SetupPage? _setupPage;
    private SetupPage _returnPage = SetupPage.Goal;

    /// <summary>The Design row that is open, such as "keys". One at a time, so the page stays short.</summary>
    private string? _openRow;

    /// <summary>The last design here with an existing domain, for a goal that brings the domain back.</summary>
    private IReadOnlyDictionary<string, string>? _knownDomain;

    /// <summary>Checks the open page's typed fields again, once Next has shown what was wrong with them.</summary>
    private Action? _recheckPage;

    /// <summary>The plan panel sits beside the page from this width. Below it, the panel follows the page.</summary>
    private const double PlanBeside = 980;

    /// <summary>What the planner makes of a design that is not a lab yet. Every count on the guide comes from here.</summary>
    private sealed record PlannedLab(LabProject Project, LabInventoryPlan Machines, IReadOnlyList<LabPart> Parts)
    {
        public int Steps => Parts.Sum(part => part.Steps.Count);

        /// <summary>The time for these steps, without the ones the person's answers say are in place.</summary>
        public TimeRange Time(IEnumerable<LabPart> parts)
        {
            var skipped = LabHave.Steps(DesignAnswers.Latest(Project.Answers));
            return LabTimes.Sum(Project, parts.SelectMany(part => part.Steps).Where(step => !skipped.Contains(step.Module.Id)), Machines);
        }
    }

    private PlannedLab PlanFor(IReadOnlyDictionary<string, string> answers)
    {
        var preview = ProjectStore.Create("Preview", DateTimeOffset.Now);
        foreach (var (id, value) in answers)
            preview.Answers.Add(new Answer { QuestionId = id, Value = value, Provenance = "human", AnsweredAt = DateTimeOffset.Now });
        return new(preview, LabInventory.Plan(answers, design: KeysFor(answers, true)), LabStops.Parts(_workspace.Journeys, preview));
    }

    private static string StepCount(int count) => count == 1 ? "1 step" : count + " steps";

    /// <summary>The open Design row's own panel. Its choices belong to the lab being designed, not to a saved one.</summary>
    private Panel? _rowHost;

    /// <summary>True for a panel that holds a new lab's choices: the advanced designer, or an open row in the guide.</summary>
    private bool IsStarting(Panel panel) => panel == DesignerHost || panel == _rowHost;

    private void MoveSetup(SetupPage? page, string? row = null)
    {
        _setupPage = page;
        if (row is not null || page != SetupPage.Design)
            _openRow = row;
        _designerFocus = null;
        RenderStartDesigner();
        StartScroller.ScrollToTop();
    }

    private Button SetupAction(string id, string label, Action click, bool primary = false)
    {
        var button = new Button { Content = label, Style = Chip(primary ? "ChipButtonPrimary" : "ChipButtonMuted"),
            Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(14, 6, 14, 6) };
        AutomationProperties.SetAutomationId(button, id);
        button.Click += (_, _) => click();
        return button;
    }

    private void SetupHeader(Dictionary<string, string> answers, DesignerChange change)
    {
        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var toggle = SetupAction("SetupToggle", _setupPage == null ? "Guided setup" : "Advanced designer", () =>
        {
            if (_setupPage is { } current)
            {
                _returnPage = current;
                MoveSetup(null);
            }
            else MoveSetup(_returnPage);
        });
        DesignerModeHost.Children.Clear();
        if (_setupPage is not { } step)
        {
            // Beside the other way in, so the whole designer fits a small screen without scrolling.
            toggle.Padding = new Thickness(10, 3, 10, 3);
            toggle.ToolTip = "Asks for these choices one page at a time.";
            DesignerModeHost.Children.Add(toggle);
            return;
        }

        DockPanel.SetDock(toggle, Dock.Right);
        bar.Children.Add(toggle);
        DesignerHost.Children.Add(bar);

        var problems = LabSetup.Problems(answers, KeysFor(answers, true));
        var rail = new WrapPanel();
        foreach (var page in LabSetup.Pages)
        {
            var blocked = problems.Count(problem => problem.Page == page);
            var chip = SetupAction("Setup-" + page, ((int)page + 1) + "  " + LabSetup.Title(page) + (blocked > 0 ? "  !" : ""), () => MoveSetup(page), page == step);
            chip.Padding = new Thickness(12, 5, 12, 5);
            chip.Margin = new Thickness(0, 0, 6, 4);
            AutomationProperties.SetName(chip, LabSetup.Title(page));
            AutomationProperties.SetHelpText(chip, page == step ? "Open" : blocked > 0 ? blocked + " to fix" : "");
            chip.ToolTip = blocked > 0 ? "Something here must change before you can create the lab." : "Open this page. You can visit them in any order.";
            rail.Children.Add(chip);
        }

        bar.Children.Add(rail);
        switch (step)
        {
            case SetupPage.Goal:
                GoalPage(answers, change);
                break;
            case SetupPage.Have:
                HavePage(answers, change);
                break;
            case SetupPage.Design:
                DesignPage(answers, change, problems);
                break;
        }
    }

    private void GoalPage(Dictionary<string, string> answers, DesignerChange change)
    {
        var chosen = LabGoals.Of(answers);
        DesignerHost.Children.Add(SectionHeading("What do you want to come away with?", "", null, first: true));
        var cards = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, -10, 0) };
        AutomationProperties.SetAutomationId(cards, "GoalCards");
        foreach (var goal in LabGoals.All)
        {
            var card = EnvironmentChoiceCard(goal.Title, null, goal.For + "\n\nSmallest build: " + LowerFirst(goal.Smallest) + ".\nYou keep: " + LowerFirst(goal.Keeps) + ".",
                goal.Id == chosen, "Goal_" + goal.Id, "Goal-" + goal.Id, goal.For);
            if (goal.Id != chosen)
                card.Click += (_, _) => change(card.Name, before =>
                {
                    if (goal.Id == LabGoals.Ceremony || LabGoals.Of(before) == LabGoals.Ceremony)
                        _startingKeys = null;
                    return LabGoals.Choose(_workspace.Catalog, NewDesign(), WithDomain(before), goal.Id);
                });
            cards.Children.Add(card);
        }

        DesignerHost.Children.Add(cards);
        if (chosen == LabGoals.Ceremony)
        {
            DesignerHost.Children.Add(SectionHeading("Alone, or with your team?", "You choose when you open the charter.", null, first: false));
            DesignerHost.Children.Add(Muted("A solo dry run goes through every step by yourself. Its record and forms say it was not witnessed. "
                + "With a team, each person takes a role, agrees to the charter and signs each step. The steps are the same.", 13));
            return;
        }

        var starts = LabGoals.StartsFor(chosen);
        DesignerHost.Children.Add(SectionHeading("Start from a ready-made lab", chosen == LabGoals.Production
            ? "Or keep this design and match it to yours on the next pages." : "Smallest first. You can change everything on the next pages.", null, first: false));
        var ready = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, -10, 0) };
        var from = LabScenarios.Of(answers)?.Id;
        foreach (var scenario in starts)
        {
            var preview = PlanFor(LabGoals.Start(_workspace.Catalog, NewDesign(), LabHave.WithDomain(answers, _knownDomain), scenario.Id, chosen));
            var card = EnvironmentChoiceCard(scenario.Title, null,
                (preview.Machines.ToBuild.Count == 1 ? "1 machine" : preview.Machines.ToBuild.Count + " machines") + " · " + StepCount(preview.Steps) + " · about " + preview.Time(preview.Parts).Text,
                scenario.Id == from, "Start_" + scenario.Id.Replace('-', '_'), "Start-" + scenario.Id, scenario.Summary);
            if (scenario.Id != from)
                card.Click += (_, _) => change(card.Name, before =>
                {
                    _startingKeys = null;
                    return LabGoals.Start(_workspace.Catalog, NewDesign(), WithDomain(before), scenario.Id, chosen);
                });
            card.Margin = new Thickness(card.Margin.Left, card.Margin.Top, card.Margin.Right, 8);
            ready.Children.Add(card);
        }

        DesignerHost.Children.Add(ready);
        if (chosen == LabGoals.Production)
            DesignerHost.Children.Add(Muted("Never connect this lab to production. Use its own names and domain, and don't reuse its keys.", 12.5));
    }

    private Dictionary<string, string> WithDomain(IReadOnlyDictionary<string, string> before)
    {
        if (LabSetup.Existing(before))
            _knownDomain = before;
        return LabHave.WithDomain(before, LabSetup.HasDomain(before) ? null : _knownDomain);
    }

    private static string LowerFirst(string text) => char.ToLowerInvariant(text[0]) + text[1..];

    private void HavePage(Dictionary<string, string> answers, DesignerChange change)
    {
        var catalog = _workspace.Catalog;
        var host = DesignerHost;
        var machines = LabHave.Machines(answers);
        host.Children.Add(SectionHeading("Machines", "", null, first: true));
        var cards = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, -10, 0) };
        AutomationProperties.SetAutomationId(cards, "HaveCards");
        foreach (var (id, title, summary) in new[]
        {
            (LabHave.Build, "Foundry helps me build them", "Scripts and a guide for each VM."),
            (LabHave.Provide, "I'll provide them", "You install Windows. Foundry gives you a build sheet."),
            (LabHave.Running, "They're already running", "Foundry skips building them.")
        })
        {
            var card = EnvironmentChoiceCard(title, null, summary, id == machines, "Have_" + id, "Have-" + id, summary);
            if (id != machines)
                card.Click += (_, _) => change(card.Name, before => LabHave.ChooseMachines(catalog, before, id));
            cards.Children.Add(card);
        }

        host.Children.Add(cards);
        if (LabHave.AsksWhere(answers))
        {
            host.Children.Add(SectionHeading("Where they run", machines == LabHave.Running ? "This decides how files and USB devices reach a server." : "", null, first: false));
            HostingCards(host, answers, change, LabHave.Hosts(machines), running: machines == LabHave.Running);
        }

        if (machines == LabHave.Build)
            AddDiskCards(host, catalog, answers, change);
        if (LabHave.CanBeJoined(answers))
        {
            var joined = new CheckBox
            {
                Content = "They are members of the domain already",
                IsChecked = answers.GetValueOrDefault(LabHave.QuestionJoined) == "yes",
                Name = "HaveJoined",
                Margin = new Thickness(2, 8, 0, 0),
                ToolTip = "The domain join step starts as in place too."
            };
            AutomationProperties.SetAutomationId(joined, "HaveJoined");
            void Set(string value) => change(joined.Name, before => new(before) { [LabHave.QuestionJoined] = value });
            joined.Checked += (_, _) => Set("yes");
            joined.Unchecked += (_, _) => Set("no");
            host.Children.Add(joined);
        }

        if (LabInventory.Plan(answers).ToBuild.All(machine => machine.Offline))
        {
            host.Children.Add(SectionHeading("Network", "", null, first: false));
            host.Children.Add(Muted("The machine stays off the network, so there is nothing to choose.", 13));
        }
        else
            AddAddressCards(host, answers, change);
        var posture = LabEnvironment.ConnectivityInfo(LabEnvironment.Connectivity(answers));
        var internet = new StackPanel();
        ConnectivityCards(internet, answers, change);
        var access = new Expander { Header = "Internet access  ·  " + posture.Title, Content = internet, IsExpanded = _environmentOpen,
            Margin = new Thickness(0, 8, 0, 0), HorizontalContentAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetAutomationId(access, "HaveInternet");
        access.Expanded += (_, e) => { if (e.OriginalSource == access) _environmentOpen = true; };
        access.Collapsed += (_, e) => { if (e.OriginalSource == access) _environmentOpen = false; };
        host.Children.Add(access);

        host.Children.Add(SectionHeading("Domain", "", null, first: false));
        if (LabSetup.HasDomain(answers))
            DirectoryChoices(host, answers, change);
        else
            host.Children.Add(Muted("This design has no Active Directory. Choose another goal or hierarchy to add one.", 13));
    }

    private void DirectoryChoices(Panel host, Dictionary<string, string> answers, DesignerChange change)
    {
        var choices = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, -10, 10) };
        var existing = LabSetup.Existing(answers);
        foreach (var useExisting in new[] { false, true })
        {
            var id = useExisting ? "Existing" : "New";
            var summary = useExisting ? "Join your lab domain and use its DNS." :
                "A new forest, with DNS on its domain controller.";
            var button = EnvironmentChoiceCard(useExisting ? "It's already running" : "Foundry helps me build it", null, summary,
                existing == useExisting, "Directory_" + id, "Directory-" + id, summary);
            if (existing != useExisting)
                button.Click += (_, _) => change(button.Name, before => LabSetup.Directory(_workspace.Catalog, before, useExisting));
            choices.Children.Add(button);
        }
        host.Children.Add(choices);
        var fields = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, -10, 0) };
        host.Children.Add(fields);
        void Field(string id, string title)
        {
            var group = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
            fields.Children.Add(group);
            var field = KeyField(group, title, answers.GetValueOrDefault(id));
            AutomationProperties.SetAutomationId(field, "SetupField-" + id);
            field.TextChanged += (_, _) =>
            {
                answers[id] = field.Text.Trim();
                if (_setupPage == null && DesignerActions.Children.Count > 0)
                    RenderDesignerSummary(answers, change);
                else
                    _recheckPage?.Invoke();
            };
        }
        Field(DirectoryTarget.QuestionDomain, "Domain FQDN");
        Field(DirectoryTarget.QuestionNetbios, "NetBIOS name");
        if (existing)
        {
            var own = LabAddressing.IsOwn(answers);
            if (!own)
                Field(DesignAnswers.QuestionNetwork, "Isolated subnet for the servers (CIDR)");
            Field(LabSetup.ExistingDns, own ? "Directory DNS server (IPv4, if the servers do not use it yet)" : "Directory DNS server (IPv4, any subnet)");
            if (!own)
                Field(LabSetup.QuestionGateway, "Default gateway (IPv4, if DNS is on another subnet)");
            host.Children.Add(Muted("Use an isolated, single-domain test forest. Confirm DNS resolution, domain join rights, enterprise CA permissions and HTTP publication. " + LabSetup.ManualNetworkNote, 13));
        }
    }

    /// <summary>One row per decision, already filled in from the goal: the choice, the reason, and Change.</summary>
    private void DesignPage(Dictionary<string, string> answers, DesignerChange change, IReadOnlyList<SetupProblem> problems)
    {
        DesignerHost.Children.Add(SectionHeading("Design", "Filled in from your goal. Change what you need.", null, first: true));
        var on = LabDesigner.Status(_workspace.Catalog, answers).Where(status => status.On && LabStops.OfCapability(status.Capability.Id) is not null).ToList();
        var hierarchies = LabHierarchies.All(answers);
        Row(LabSetup.Hierarchy, "Hierarchy", LabDesigner.Title(LabDesigner.Architecture(answers)), LabDesigner.ArchitectureInfo(LabDesigner.Architecture(answers)).Summary);
        Row(LabSetup.Keys, "Keys", string.Join(" + ", hierarchies.Select(item => item.ChainLabel)), hierarchies.Count > 1
            ? "One hierarchy for each key family, side by side."
            : LabDesigner.CryptoFamilies.FirstOrDefault(family => family.Id == LabDesigner.Crypto(answers))?.Summary ?? "Choose a key family.");
        Row(LabSetup.Protection, "Key protection", StorageSummary(answers), LabDesigner.Architecture(answers) == LabPresets.Hardened
            ? "Every CA key stays in the hardware you name." : LabKeyStorage.ModeInfo(LabKeyStorage.Choice(answers)).Summary);
        Row(LabSetup.Extras, "Extras", on.Count == 0 ? "Only what the chain needs" : on.Count + " on: " + string.Join(", ", on.Select(status => status.Capability.Title)),
            "Each one adds to a later stopping point. You can add them to the lab later too.");

        void Row(string section, string title, string choice, string reason)
        {
            var open = _openRow == section;
            var body = new StackPanel();
            var line = new DockPanel();
            var toggle = SetupAction("SetupChange-" + section, open ? "Done" : "Change", () =>
            {
                _openRow = open ? null : section;
                _designerFocus = "SetupChange_" + section;
                RenderStartDesigner();
            }, open);
            toggle.Name = "SetupChange_" + section;
            toggle.VerticalAlignment = VerticalAlignment.Top;
            AutomationProperties.SetName(toggle, (open ? "Done with " : "Change ") + title);
            DockPanel.SetDock(toggle, Dock.Right);
            line.Children.Add(toggle);
            var name = new TextBlock { Text = title, Width = 118, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("Muted"), Margin = new Thickness(0, 1, 0, 0) };
            DockPanel.SetDock(name, Dock.Left);
            line.Children.Add(name);
            var text = new StackPanel();
            var picked = new TextBlock { Text = choice, FontWeight = FontWeights.SemiBold, FontSize = 14, TextWrapping = TextWrapping.Wrap };
            AutomationProperties.SetAutomationId(picked, "SetupRow-" + section);
            text.Children.Add(picked);
            text.Children.Add(Muted(reason, 12.5));
            foreach (var problem in problems.Where(problem => problem.Section == section))
                text.Children.Add(new TextBlock { Text = problem.Text, TextWrapping = TextWrapping.Wrap, Style = (Style)FindResource("ErrorText") });
            line.Children.Add(text);
            body.Children.Add(line);
            if (open)
            {
                var choices = new StackPanel { Margin = new Thickness(0, 12, 0, 2) };
                _rowHost = choices;
                if (section == LabSetup.Extras)
                {
                    choices.Children.Add(CapabilityPanel(answers, change));
                    if (LabDesigner.Has(LabDesigner.PkiAlerts, answers))
                        choices.Children.Add(BuildAlertDeliveryStrip(answers, change));
                }
                else
                {
                    BuildChoices(choices, answers, change, section);
                    if (section == LabSetup.Protection && LabHierarchies.AnyMlDsa(answers))
                        choices.Children.Add(Muted(LabDesigner.Architecture(answers) == LabPresets.Hardened
                            ? "Choose an ML-DSA capable HSM KSP for each CA. The offline root needs local hardware. Confirm vendor support, service access and recovery before use."
                            : "Software is available for experiments. Hardware needs an ML-DSA capable Windows KSP. Confirm support on the target server.", 13));
                }

                body.Children.Add(choices);
            }

            DesignerHost.Children.Add(new Border { Child = body, Padding = new Thickness(14, 11, 12, 11), BorderThickness = new Thickness(1),
                BorderBrush = open ? Teal : (Brush)FindResource("Line"), CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, 0, 8), Background = Brushes.White });
        }
    }

    /// <summary>How the CA keys are held, in a few words.</summary>
    private string StorageSummary(IReadOnlyDictionary<string, string> answers)
    {
        if (KeysFor(answers, true) is { } keys)
            return ProfileTitle(keys.Policy.Profile);
        if (!LabCaChoices.HasProviders(answers))
            return LabKeyStorage.ModeInfo(LabKeyStorage.Choice(answers)).ShortTitle;
        var storage = LabInventory.Plan(answers).Machines.Where(machine => machine.KeyProvider != null).Select(machine => StorageLabel(machine.KeyProvider!.Device)).Distinct().ToArray();
        return storage.Length == 1 ? storage[0] : "Mixed CA storage";
    }

    private void ReviewPage(Panel host, IReadOnlyDictionary<string, string> answers, DesignerChange change, PlannedLab planned)
    {
        host.Children.Add(SectionHeading("Stopping points", "Each one is useful alone. Stop at any of them, and continue later.", null, first: true));
        foreach (var part in planned.Parts)
            host.Children.Add(StopRow(part.Stop, part.Title, part.Gives, StepCount(part.Steps.Count) + " · about " + planned.Time([part]).Text,
                LabStops.CanLeaveOut(_workspace.Catalog, answers, part.Stop) is { Count: > 0 } optional && part.Stop >= LabStop.Operations
                    ? ("Leave out", "Turns off " + string.Join(", ", optional.Select(status => status.Capability.Title)) + ". You can add them later.", () => change("StopRow_" + part.Stop, before => LabStops.LeaveOut(_workspace.Catalog, before, part.Stop)))
                    : null));
        foreach (var stop in Enum.GetValues<LabStop>().Where(stop => planned.Parts.All(part => part.Stop != stop) && LabStops.CanAdd(_workspace.Catalog, answers, stop).Count > 0))
            host.Children.Add(StopRow(stop, LabStops.Title(stop), "Not in this lab. You can add it now or later.", "",
                ("Add", "Choose what to add under Extras.", () =>
                {
                    foreach (var status in LabStops.CanAdd(_workspace.Catalog, answers, stop))
                        _openCapabilityGroups.Add(status.Capability.Group);
                    MoveSetup(SetupPage.Design, LabSetup.Extras);
                })));

        host.Children.Add(SectionHeading("What you will keep", "", null, first: false));
        var keeps = Muted(LabGoals.ById(LabGoals.Of(answers)).Keeps + ".", 13);
        AutomationProperties.SetAutomationId(keeps, "ReviewKeeps");
        host.Children.Add(keeps);
        if (LabGoals.Of(answers) == LabGoals.Production)
            host.Children.Add(Muted("Rehearse recovery and check service permissions, CA names, validity and publication URLs against your intended design. Never connect this lab to production.", 13));
        if (LabSetup.Existing(answers))
        {
            host.Children.Add(Muted(LabSetup.ManualNetworkNote, 13));
            host.Children.Add(Muted("Existing lab AD · " + answers.GetValueOrDefault(DirectoryTarget.QuestionDomain) + (planned.Machines.DnsServer is { } dns ? " · DNS " + dns : ""), 13));
        }

        host.Children.Add(SectionHeading("Machines", LabHave.Machines(answers) == LabHave.Running ? "Already running, with these names." : "", null, first: false));
        var inventory = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, -8, 10) };
        foreach (var machine in planned.Machines.Machines)
        {
            var row = new DockPanel();
            var detail = machine.Source == MachineSource.Existing ? "Existing AD" :
                machine.Offline ? "Offline" : machine.KnownAddress ?? machine.Os;
            var tag = Pill(detail, StepBadge, TealInk);
            DockPanel.SetDock(tag, Dock.Right);
            row.Children.Add(tag);
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = machine.Name, FontWeight = FontWeights.SemiBold });
            text.Children.Add(Muted(machine.Title + (machine.KeyProvider == null ? "" : " · " + machine.KeyProvider.Name), 12));
            row.Children.Add(text);
            inventory.Children.Add(new Border { Child = row, Padding = new Thickness(10, 6, 10, 6),
                BorderBrush = (Brush)FindResource("Line"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 8, 5) });
        }
        host.Children.Add(inventory);
        host.Children.Add(BuildReadinessStrip(answers, RenderStartDesigner, compact: true, automationPrefix: "DesignerReadiness"));
    }

    private Border StopRow(LabStop stop, string title, string gives, string size, (string Label, string Tip, Action Click)? action)
    {
        var row = new DockPanel();
        var number = new Border
        {
            Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = StepBadge, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock { Text = ((int)stop).ToString(System.Globalization.CultureInfo.InvariantCulture), Foreground = TealInk, FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
        row.Children.Add(number);
        if (action is { } button)
        {
            var act = SetupAction("StopAction-" + stop, button.Label, button.Click);
            act.Name = "StopRow_" + stop;
            act.ToolTip = button.Tip;
            act.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(act, button.Label + " " + title);
            DockPanel.SetDock(act, Dock.Right);
            row.Children.Add(act);
        }

        var text = new StackPanel();
        var heading = new TextBlock { TextWrapping = TextWrapping.Wrap };
        heading.Inlines.Add(new System.Windows.Documents.Run(title) { FontWeight = FontWeights.SemiBold, FontSize = 14 });
        if (size.Length > 0)
            heading.Inlines.Add(new System.Windows.Documents.Run("   " + size) { Foreground = TealInk, FontSize = 12.5 });
        AutomationProperties.SetAutomationId(heading, "StopRow-" + stop);
        text.Children.Add(heading);
        text.Children.Add(Muted(gives, 12.5));
        row.Children.Add(text);
        return new Border { Child = row, Padding = new Thickness(12, 9, 10, 9), BorderBrush = (Brush)FindResource("Line"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 0, 6), Background = Brushes.White };
    }

    /// <summary>The plan beside the page. It redraws with every choice, from the same planner as the lab's step list.</summary>
    private void RenderPlanPanel(IReadOnlyDictionary<string, string> answers, PlannedLab planned)
    {
        PlanHost.Children.Clear();
        PlanHost.Children.Add(new TextBlock { Text = "YOUR PLAN", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("Muted") });
        var running = LabHave.Machines(answers) == LabHave.Running;
        var count = planned.Machines.ToBuild.Count;
        Line("PlanMachines", count + (count == 1 ? " machine" : " machines") + (running ? " you have running" : " to build"),
            string.Join(", ", planned.Machines.ToBuild.Select(machine => machine.Name)));
        var inPlace = planned.Parts.SelectMany(part => part.Steps).Count(step => LabHave.Steps(answers).Contains(step.Module.Id));
        Line("PlanSteps", StepCount(planned.Steps) + (inPlace > 0 ? ", " + inPlace + " in place already" : ""), "About " + planned.Time(planned.Parts).Text + ". " + LabTimes.Note);
        if (planned.Parts.Count > 0 && planned.Parts[0] is var first)
            Line("PlanFirstStop", "First stopping point: " + first.Title, StepCount(first.Steps.Count) + ", about " + planned.Time([first]).Text + ". " + first.Gives);
        Line("PlanKeeps", "What you keep", LabGoals.ById(LabGoals.Of(answers)).Keeps + ".");
        var architecture = LabDesigner.Architecture(answers);
        if (_projectItems.Where(item => item.Overview is { Finished: true, Worked: not null } done && done.Preset == architecture)
            .MaxBy(item => item.UpdatedAt)?.Overview is { } finished)
            Line("PlanMeasured", "Last time", "Your last finished " + LabDesigner.Title(architecture) + " lab took " + LabRootCeremony.Duration(finished.Worked!.Value) + " over " + StepCount(finished.Steps) + ", without breaks over an hour.");

        void Line(string id, string title, string detail)
        {
            var heading = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 11, 0, 1) };
            AutomationProperties.SetAutomationId(heading, id);
            AutomationProperties.SetHelpText(heading, detail);
            PlanHost.Children.Add(heading);
            PlanHost.Children.Add(Muted(detail, 12));
        }
    }

    /// <summary>Beside the page when there is room, else after it. The notes take its place while they are open.</summary>
    private void FitPlan()
    {
        var notes = NotesDock.Visibility == Visibility.Visible;
        var shown = _setupPage is not null && !notes;
        // In a narrower window the notes lie over the page. The empty column keeps the choices out from under them.
        var covered = _setupPage is not null && notes && Grid.GetColumnSpan(NotesDock) > 1;
        var beside = StartPanel.ActualWidth is 0 or >= PlanBeside;
        PlanCard.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        PlanColumn.Width = new GridLength((shown || covered) && beside ? covered ? 300 : 286 : 0);
        Grid.SetColumn(PlanCard, beside ? 1 : 0);
        Grid.SetRow(PlanCard, beside ? 0 : 1);
        PlanCard.Margin = beside ? new Thickness(16, 0, 0, 0) : new Thickness(0, 12, 0, 0);
    }

    private void SetupFooter(SetupPage page, IReadOnlyDictionary<string, string> answers, DesignerChange change,
        IReadOnlyList<SetupProblem> problems, WrapPanel facts, PlannedLab planned)
    {
        _recheckPage = null;
        var index = (int)page;
        var host = DesignerSummaryHost;
        var review = page == SetupPage.Review;
        var actions = new DockPanel();
        var nav = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(nav, Dock.Right);
        actions.Children.Add(nav);
        nav.Children.Add(SetupAction("SetupBack", "‹  Back", () =>
        {
            if (index > 0) MoveSetup(LabSetup.Pages[index - 1]);
            else if (LabScenarios.Of(answers) is { } scenario) ShowScenario(scenario.Id);
            else ShowHome();
        }));
        var errors = new StackPanel();
        host.Children.Add(errors);
        void ShowErrors(IEnumerable<SetupProblem> shown)
        {
            errors.Children.Clear();
            foreach (var problem in shown)
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
                if (review)
                {
                    var fix = SetupAction("SetupFix-" + problem.Section, "Fix it  ›", () => MoveSetup(problem.Page, problem.Page == SetupPage.Design ? problem.Section : null));
                    AutomationProperties.SetName(fix, "Fix it under " + LabSetup.Title(problem.Page));
                    DockPanel.SetDock(fix, Dock.Right);
                    row.Children.Add(fix);
                }

                var warning = new TextBlock { Text = problem.Text, TextWrapping = TextWrapping.Wrap, Style = (Style)FindResource("ErrorText"), VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetAutomationId(warning, "SetupProblem");
                row.Children.Add(warning);
                errors.Children.Add(row);
            }
        }

        if (review)
        {
            ShowErrors(problems);
            ReviewPage(host, answers, change, planned);
        }

        var next = SetupAction(review ? "DesignerContinue" : "SetupNext", review ? "Name the lab  ›" : "Next  ›", () =>
        {
            if (review)
            {
                DesignerContinue();
                return;
            }

            // Typed fields don't redraw the page, so the answers are read again here.
            List<SetupProblem> Here() => LabSetup.Problems(answers, KeysFor(answers, true)).Where(problem => problem.Page == page).ToList();
            var here = Here();
            if (here.Count == 0)
            {
                MoveSetup(LabSetup.Pages[index + 1]);
                return;
            }

            ShowErrors(here);
            _recheckPage = () => ShowErrors(Here());
            errors.BringIntoView();
        }, true);
        next.IsEnabled = !review || problems.Count == 0;
        nav.Children.Add(next);
        var info = new StackPanel();
        var summary = Muted(LabDesigner.Title(LabDesigner.Architecture(answers)) + " · " +
            string.Join(" + ", LabHierarchies.All(answers).Select(h => h.ChainLabel)) + " · about " + planned.Time(planned.Parts).Text, 13);
        summary.ToolTip = LabTimes.Note;
        AutomationProperties.SetAutomationId(summary, "SummaryKey");
        info.Children.Add(summary);
        info.Children.Add(facts);
        actions.Children.Add(info);
        DesignerActions.Children.Add(actions);
    }
}
