using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

/// <summary>Stopping points in an open lab: a mark in the step list, and a card when one is reached (ADR 036).</summary>
public partial class MainWindow
{
    /// <summary>The part just reached, and the step whose page says so.</summary>
    private sealed record ReachedStop(LabStop Stop, string StepId);

    private ReachedStop? _stopReached;

    private IReadOnlyList<LabPart> CurrentParts() => _project is null ? [] : LabStops.Parts(_workspace.Journeys, _project);

    /// <summary>Call after a step is recorded, sealed or stated as in place, before the lab is saved.</summary>
    private void AfterRecorded(string moduleId)
    {
        // The servers and joins the person said they have need no step of their own.
        if (moduleId == "design-choices" && _project is not null)
            LabHave.StateInPlace(_workspace.Journeys, _project, DateTimeOffset.Now);
        _stopReached = CurrentParts().FirstOrDefault(part => part.Steps.Any(step => step.Module.Id == moduleId)) is { Reached: true } reached
            ? new(reached.Stop, moduleId)
            : null;
    }

    /// <summary>The line under a part's last step in the step list.</summary>
    private void AddStopMark(LabPart? part)
    {
        if (part is null)
            return;
        var text = new TextBlock { FontSize = 11, Foreground = part.Reached ? Teal : PendingInk, Margin = new Thickness(8, 3, 4, 7), TextWrapping = TextWrapping.Wrap };
        text.Inlines.Add(new System.Windows.Documents.Run("\uE7C1  ") { FontFamily = IconFont, FontSize = 10 });
        text.Inlines.Add(new System.Windows.Documents.Run((part.Reached ? "Reached: " : "Stopping point: ") + part.Title) { FontWeight = part.Reached ? FontWeights.SemiBold : FontWeights.Normal });
        text.ToolTip = part.Gives + " You can stop here and continue later.";
        AutomationProperties.SetAutomationId(text, "Stop-" + part.Stop);
        AutomationProperties.SetName(text, (part.Reached ? "Reached: " : "Stopping point: ") + part.Title);
        AutomationProperties.SetHelpText(text, part.Gives);
        StepRailHost.Children.Add(text);
    }

    /// <summary>
    /// Says that a stopping point was reached: on the page after it was recorded, and on its last step whenever that is
    /// open. The person can stop, keep the record, or add to the next part.
    /// </summary>
    private void AddStopReached(WalkStep step)
    {
        var parts = CurrentParts();
        var part = _stopReached is { } reached && reached.StepId == step.Id
            ? parts.FirstOrDefault(item => item.Stop == reached.Stop && item.Reached)
            : parts.FirstOrDefault(item => item.Reached && item.Steps[^1].Module.Id == step.ModuleId);
        if (part is null || _project is null)
            return;

        var plan = LabInventory.Plan(_project);
        var next = parts.FirstOrDefault(item => !item.Reached);
        var stack = new StackPanel();
        var title = new TextBlock { Text = "You reached a stopping point: " + part.Title, FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetAutomationId(title, "StopReached");
        stack.Children.Add(title);
        stack.Children.Add(new TextBlock
        {
            Text = part.Gives + (next is null
                ? " Every step in this lab is done."
                : " Stop here, or continue with " + next.Title + ": " + StepCount(next.Steps.Count(item => item.Availability is not (ModuleAvailability.Recorded or ModuleAvailability.InPlace)))
                    + " left, about " + LabTimes.Left(_project, next.Steps, plan).Text + "."),
            Foreground = (Brush)FindResource("Muted"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 8)
        });
        var actions = new WrapPanel();
        actions.Children.Add(StopButton("StopRecord", "Open the lab record", "The report, the lab record and its exports.", () => GoToStep(_steps.FindIndex(item => item.Id == "report"))));
        actions.Children.Add(StopButton("StopAdd", "Add to this lab", "Opens the design. Adding a part leaves the finished steps it does not change as they are.", () =>
        {
            _designerOpen = true;
            GoToStep(_steps.FindIndex(item => item.Id == "design-choices"));
        }));
        stack.Children.Add(actions);
        JourneyHost.Children.Add(GuideCard(stack, "StopCard"));

        Button StopButton(string id, string label, string tip, Action click)
        {
            var button = new Button { Content = label, Style = Chip("ChipButtonMuted"), Margin = new Thickness(0, 0, 8, 0), ToolTip = tip };
            AutomationProperties.SetAutomationId(button, id);
            button.Click += (_, _) => click();
            return button;
        }
    }
}
