using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

/// <summary>Starting from what the person has: steps that are in place, and addresses their own network gives (ADR 035).</summary>
public partial class MainWindow
{
    /// <summary>Offers "in place" on a foundation step, or says what the imported files make of it once it is stated.</summary>
    private void AddInPlace(PlannedModule planned)
    {
        if (_project is null || !LabInPlace.Can(planned.Module.Id) || planned.Availability == ModuleAvailability.Recorded)
            return;
        var moduleId = planned.Module.Id;
        var inPlace = planned.Availability == ModuleAvailability.InPlace;
        var row = new DockPanel();
        var button = new Button
        {
            Content = inPlace ? "Do this step instead" : "It is in place already",
            Style = Chip(inPlace ? "ChipButtonMuted" : "ChipButtonAccent"),
            Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = inPlace
                ? "Take the statement back. The step opens again, and steps that need it wait for it."
                : "Later steps open. Foundry shows this step as in place, not as recorded, and it earns no evidence."
        };
        AutomationProperties.SetAutomationId(button, inPlace ? "InPlaceClear" : "InPlaceState");
        DockPanel.SetDock(button, Dock.Right);
        row.Children.Add(button);
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = inPlace ? LabInPlace.Label : "Already have this?", FontWeight = FontWeights.SemiBold });
        text.Children.Add(new TextBlock
        {
            Text = LabInPlace.Meaning(moduleId),
            Foreground = (Brush)FindResource("Muted"),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0)
        });
        if (inPlace)
        {
            var found = LabInPlace.Evidence(_project, moduleId);
            var evidence = new TextBlock
            {
                Text = found.Text,
                Foreground = found.Agrees switch { true => TealInk, false => DeclinedInk, _ => (Brush)FindResource("Muted") },
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 0)
            };
            AutomationProperties.SetAutomationId(evidence, "InPlaceEvidence");
            text.Children.Add(evidence);
        }

        row.Children.Add(text);
        button.Click += (_, _) =>
        {
            if (inPlace)
                LabInPlace.Clear(_project, moduleId, DateTimeOffset.Now);
            else if (LabInPlace.State(_workspace.Journeys, _project, moduleId, DateTimeOffset.Now) is { Count: > 0 } problems)
            {
                JourneyError.Text = string.Join(Environment.NewLine, problems);
                return;
            }

            AfterRecorded(moduleId);
            SaveProject();
            StatusText.Text = inPlace ? planned.Module.Title + " is open again." : planned.Module.Title + " is in place. Nothing was recorded.";
            ShowStep(_stepIndex);
        };
        JourneyHost.Children.Add(GuideCard(row, "InPlaceCard"));
    }

    /// <summary>Asks for the addresses this step's commands need, when neither a readiness file nor the person gave them.</summary>
    private void AddNeededAddresses(string moduleId, LabInventoryPlan plan)
    {
        if (_project is null || LabAddressing.Missing(moduleId, _project, plan) is not { Count: > 0 } missing)
            return;
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = "This step needs " + (missing.Count == 1 ? "an address" : missing.Count + " addresses"), FontSize = 15, FontWeight = FontWeights.SemiBold });
        stack.Children.Add(new TextBlock
        {
            Text = LabAddressing.MissingNote(missing) + " Its commands appear after that.",
            Foreground = (Brush)FindResource("Muted"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 10)
        });
        var boxes = new Dictionary<string, TextBox>(StringComparer.Ordinal);
        foreach (var machine in missing)
        {
            var line = new DockPanel { Margin = new Thickness(0, 0, 0, 6), MaxWidth = 460, HorizontalAlignment = HorizontalAlignment.Left };
            var box = new TextBox { Width = 160, MaxLength = 15 };
            AutomationProperties.SetAutomationId(box, "NeededAddress-" + machine.Key);
            AutomationProperties.SetName(box, "IPv4 address of " + machine.Name);
            DockPanel.SetDock(box, Dock.Right);
            line.Children.Add(box);
            line.Children.Add(new TextBlock { Text = machine.Name + "  ·  " + machine.Title, Width = 290, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            boxes[machine.Key] = box;
            stack.Children.Add(line);
        }

        var error = new TextBlock { Style = (Style)FindResource("ErrorText"), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        AutomationProperties.SetAutomationId(error, "NeededAddressError");
        stack.Children.Add(error);
        var save = new Button { Content = "Save addresses", Style = Chip("ChipButtonPrimary"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
        AutomationProperties.SetAutomationId(save, "NeededAddressSave");
        save.Click += (_, _) =>
        {
            var typed = boxes.Where(pair => pair.Value.Text.Trim().Length > 0).ToDictionary(pair => pair.Key, pair => pair.Value.Text, StringComparer.Ordinal);
            var problems = typed.Count == 0 ? ["Type at least one address."] : LabAddressing.Apply(_project, typed);
            if (problems.Count > 0)
            {
                error.Text = string.Join(Environment.NewLine, problems);
                error.Visibility = Visibility.Visible;
                return;
            }

            SaveProject();
            StatusText.Text = typed.Count == 1 ? "Address saved." : typed.Count + " addresses saved.";
            ShowStep(_stepIndex);
        };
        stack.Children.Add(save);
        JourneyHost.Children.Add(GuideCard(stack, "NeededAddresses"));
    }

    /// <summary>Who gives the servers their addresses: Foundry's plan, or the person's own network.</summary>
    private void AddAddressCards(Panel settings, IReadOnlyDictionary<string, string> answers, DesignerChange change)
    {
        var own = LabAddressing.IsOwn(answers);
        // Servers that run already have addresses, wherever they are.
        var suggestOwn = LabHave.Machines(answers) == LabHave.Running || !LabEnvironment.IsVirtualized(LabEnvironment.Hosting(answers));
        settings.Children.Add(SectionHeading("Addresses", "Who gives the servers theirs", null, false));
        var cards = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(0, 0, -10, 0) };
        AutomationProperties.SetAutomationId(cards, "AddressCards");
        foreach (var network in new[] { false, true })
        {
            var card = EnvironmentChoiceCard(
                network ? "My network handles it" : "Foundry plans them",
                network == suggestOwn ? "Suggested" : null,
                network
                    ? "DHCP or addresses you set yourself. Foundry assigns none, and asks for one only where a step needs it."
                    : "Each online server gets a fixed address on one lab subnet, with the commands to set it.",
                network == own,
                network ? "Addresses_own" : "Addresses_planned",
                network ? "Addresses-own" : "Addresses-planned",
                network ? "The domain controller, DNS server and PKI web server still need fixed addresses or DHCP reservations." : "Right for VMs on their own switch, where nothing else gives addresses.");
            if (network != own)
                card.Click += (_, _) => change(card.Name, before =>
                {
                    var next = new Dictionary<string, string>(before)
                    {
                        [LabFirewall.QuestionMode] = network ? LabFirewall.Own : LabSetup.Existing(before) ? LabFirewall.Manual : LabFirewall.Auto
                    };
                    if (!network && LabSetup.Existing(before) && string.IsNullOrEmpty(next.GetValueOrDefault(DesignAnswers.QuestionNetwork)))
                        next[DesignAnswers.QuestionNetwork] = LabNetwork.DefaultCidr;
                    return next;
                });
            cards.Children.Add(card);
        }

        settings.Children.Add(cards);
    }

    /// <summary>The account the join prompts start with, when the person wants one. Never a password.</summary>
    private FrameworkElement JoinAccountRow()
    {
        var typed = DesignAnswers.Value(_project!, LabJoin.QuestionAccount) ?? "";
        var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        row.Children.Add(new TextBlock { Text = "Account that joins them (optional)", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        var box = new TextBox
        {
            Text = typed,
            Width = 220,
            MaxLength = 120,
            ToolTip = "Windows asks for this account when you run the join. " + (LabJoin.Account(_project!) is { } account && typed.Length == 0 ? "It starts with " + account + "." : "Leave it empty to type it there.")
        };
        AutomationProperties.SetAutomationId(box, "JoinAccount");
        AutomationProperties.SetName(box, "Account that joins the servers, such as CORP\\joiner");
        row.Children.Add(box);
        var save = new Button { Content = "Save", Style = Chip("ChipButtonMuted"), Margin = new Thickness(6, 0, 0, 0) };
        AutomationProperties.SetAutomationId(save, "JoinAccountSave");
        save.Click += (_, _) =>
        {
            var value = box.Text.Trim();
            if (value.Length > 0 && LabJoin.CheckAccount(value) is { } problem)
            {
                JourneyError.Text = problem;
                return;
            }

            _project!.Answers.RemoveAll(answer => answer.QuestionId == LabJoin.QuestionAccount);
            if (value.Length > 0)
                _project.Answers.Add(new Answer { QuestionId = LabJoin.QuestionAccount, Value = value, AnsweredAt = DateTimeOffset.Now });
            SaveProject();
            StatusText.Text = value.Length > 0 ? "The join prompts start with " + value + "." : "Windows asks for the account.";
            ShowStep(_stepIndex);
        };
        row.Children.Add(save);
        return row;
    }
}
