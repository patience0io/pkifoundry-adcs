using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

/// <summary>
/// The checklist the architecture measures the design against, and each step's idea. The checklist keeps what is
/// recommended, what the design configures, and what was verified apart.
/// </summary>
public partial class MainWindow
{
    /// <summary>Where the checklist goes, in the Lab design card, once every design section is drawn.</summary>
    private StackPanel? _assuranceHost;

    /// <summary>The checklist is folded to its summary line until the person opens it.</summary>
    private bool _checklistOpen;

    /// <summary>
    /// The answers as the design page shows them. The draft holds sections that are not built;
    /// a control on screen wins, and an unchecked box clears a saved yes.
    /// </summary>
    private Dictionary<string, string> AnswersOnScreen()
    {
        var answers = new Dictionary<string, string>(StringComparer.Ordinal);
        if (_designDraft is not null)
        {
            foreach (var pair in _designDraft)
                answers[pair.Key] = pair.Value;
        }
        else
        {
            foreach (var answer in _project?.Answers ?? [])
                answers[answer.QuestionId] = answer.Value;
        }

        var typed = ReadQuestionControlsAsShown();
        foreach (var pair in typed)
            answers[pair.Key] = pair.Value;
        // A URL or CA name that still shows its suggestion is not stored, so it keeps following.
        // Anything else in the box is kept, including a change that has not been through Save yet.
        foreach (var id in FollowedQuestions)
        {
            var onScreen = QuestionControls().Any(control => Equals(control.Tag, id));
            if (!onScreen)
                continue;
            var suggestion = FollowSuggestion(id, answers);
            var previous = _designDraft is null ? null : FollowSuggestion(id, _designDraft);
            if (!typed.TryGetValue(id, out var text)
                || suggestion is not null && string.Equals(text, suggestion, StringComparison.OrdinalIgnoreCase)
                || previous is not null && string.Equals(text, previous, StringComparison.OrdinalIgnoreCase))
                answers.Remove(id);
        }

        // An unchecked box on screen wins over a saved "yes", so a re-render keeps what the person just did.
        foreach (var box in QuestionControls().OfType<CheckBox>())
        {
            if (box.Tag is string boxId && box.IsChecked != true)
                answers.Remove(boxId);
        }

        return answers;
    }

    /// <summary>Questions whose box shows a suggestion until the person types their own.</summary>
    private static readonly string[] FollowedQuestions =
    [
        LabUrls.QuestionHttp,
        LabUrls.QuestionOcsp,
        LabCaNames.QuestionRoot,
        LabCaNames.QuestionIssuing
    ];

    private string? FollowSuggestion(string questionId, IReadOnlyDictionary<string, string> answers) =>
        UrlSuggestion(questionId, answers) ?? NameSuggestion(questionId, answers);

    private readonly HashSet<string> _foldedIdeas = [];

    /// <summary>The idea a step teaches, in a sentence or two, at the top of the step. Null when it has none.</summary>
    private Border? ConceptCard(string? moduleId)
    {
        if (moduleId is null
            || _workspace.Journeys.Modules.FirstOrDefault(module => module.Id == moduleId)?.Concept is not { Length: > 0 } concept)
            return null;

        var stack = new StackPanel();

        var text = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
        Gloss(text, concept);
        AutomationProperties.SetAutomationId(text, "Concept-" + moduleId);
        stack.Children.Add(text);
        // A lab started from a ready-made lab says which of its lessons this step teaches.
        if (_project is not null && LabScenarios.TaughtBy(_project, moduleId) is { Count: > 0 } lessons)
        {
            var heading = new TextBlock
            {
                Text = "THIS STEP TEACHES · " + LabScenarios.Of(DesignAnswers.Latest(_project.Answers))!.Title.ToUpperInvariant(),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = TealInk,
                Margin = new Thickness(0, 8, 0, 2)
            };
            stack.Children.Add(heading);
            for (var index = 0; index < lessons.Count; index++)
            {
                var line = new TextBlock { TextWrapping = TextWrapping.Wrap };
                Gloss(line, "\u2713  " + lessons[index].Text);
                AutomationProperties.SetAutomationId(line, "Teaches-" + moduleId + "-" + index);
                stack.Children.Add(line);
            }
        }
        var key = _project?.Id + "/" + moduleId;
        var idea = new Expander
        {
            Header = new TextBlock { Text = "THE IDEA", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = TealInk },
            Content = stack, IsExpanded = !_foldedIdeas.Contains(key)
        };
        AutomationProperties.SetAutomationId(idea, "Idea-" + moduleId);
        idea.Collapsed += (_, _) => _foldedIdeas.Add(key);
        idea.Expanded += (_, _) => _foldedIdeas.Remove(key);
        return new Border
        {
            Background = StepBadge,
            BorderBrush = LineDone,
            BorderThickness = new Thickness(3, 0, 0, 0),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 0, 0, 10),
            Child = idea
        };
    }

    private static string ShortPrompt(Question question) => question.Prompt.TrimEnd('?');

    private static string OptionLabel(Question question, string value)
    {
        var label = question.Options.FirstOrDefault(option => option.Value == value)?.Label ?? value;
        foreach (var cut in new[] { " — ", " (", ": " })
        {
            var at = label.IndexOf(cut, StringComparison.Ordinal);
            if (at > 0)
                label = label[..at];
        }

        return label;
    }

    /// <summary>
    /// The checklist under the preset. Each control says what the preset's bar recommends, what the answers on screen
    /// configure, and what was verified, with a button for a gap that one answer closes. Folded to one line until opened.
    /// </summary>
    private void RenderAssuranceCard(IReadOnlyDictionary<string, string> answers)
    {
        if (_project is null)
            return;
        // Custom sets no bar, so there is nothing to measure against.
        if (Assurance.Evaluate(_project, answers) is not { } checklist)
            return;
        var card = new StackPanel();
        var border = new Border
        {
            Background = CommandFill,
            BorderBrush = CommandLine,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 0, 0, 10),
            Child = card
        };
        AutomationProperties.SetAutomationId(border, "AssuranceChecklist");
        _questionTarget.Children.Add(border);

        var toggle = new Button
        {
            Content = _checklistOpen ? "Hide checklist" : "Show checklist",
            Style = Chip("ChipButtonMuted"),
            Padding = new Thickness(8, 2, 8, 2),
            VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(toggle, Dock.Right);
        AutomationProperties.SetAutomationId(toggle, "AssuranceToggle");
        toggle.Click += (_, _) =>
        {
            _checklistOpen = !_checklistOpen;
            RenderQuestions();
        };
        var heading = new TextBlock
        {
            Text = "Checklist for " + Assurance.Title(checklist.Profile) + ": " + checklist.Summary,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetAutomationId(heading, "AssuranceSummary");
        var top = new DockPanel();
        top.Children.Add(toggle);
        top.Children.Add(heading);
        card.Children.Add(top);
        if (!_checklistOpen)
            return;
        card.Children.Add(Muted("Recommended is Foundry guidance. Design is what these answers configure. Verified comes from imported read-only files; a step you only marked done says so.", 12));

        var shown = checklist.Asked.ToList();
        var fixes = new List<AssuranceFix>();
        foreach (var item in shown)
        {
            var fix = item.Fix is { } wanted && CanFix(wanted) ? wanted : null;
            if (fix is not null && item.Expected)
                fixes.Add(fix);
            card.Children.Add(AssuranceRow(item, fix));
        }

        var notApplicable = checklist.Items.Where(item => item.Expected && item.Configured == ConfiguredState.NotApplicable).ToList();
        if (notApplicable.Count > 0)
            card.Children.Add(Muted("Not applicable here: " + string.Join("; ", notApplicable.Select(item => item.Control.Title + " (" + item.ConfiguredText.TrimEnd('.') + ")")) + ".", 12));

        if (fixes.Count > 1)
        {
            var all = new Button
            {
                Content = "Use every recommendation (" + fixes.Count + ")",
                Style = Chip("ChipButtonMuted"),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 8, 0, 0),
                ToolTip = "Changes the " + fixes.Count + " answers on screen. Nothing is saved until you finish the section."
            };
            AutomationProperties.SetAutomationId(all, "AssuranceFixAll");
            all.Click += (_, _) => ApplyFixes(fixes,
                fixes.Count + " answers now meet " + Assurance.Title(checklist.Profile) + ". Finish each section to save them.");
            card.Children.Add(all);
        }

        if (Assurance.Next(checklist.Profile) is { } next)
        {
            var more = Muted(Assurance.Title(next) + " would add: " + string.Join(", ", Assurance.AddedBy(next).Select(control => control.Title)) + ".", 12);
            more.Margin = new Thickness(0, 8, 0, 0);
            AutomationProperties.SetAutomationId(more, "AssuranceNext");
            card.Children.Add(more);
        }
    }

    private UIElement AssuranceRow(AssuranceItem item, AssuranceFix? fix)
    {
        var row = new StackPanel { Margin = new Thickness(0, 10, 0, 0), Opacity = item.Expected ? 1 : 0.6 };

        var title = new DockPanel();
        if (fix is not null)
        {
            var use = new Button
            {
                Content = item.Fix!.Label,
                Style = Chip("ChipButtonMuted"),
                Padding = new Thickness(8, 2, 8, 2),
                ToolTip = "Changes this answer on screen. Nothing is saved until you finish its section."
            };
            DockPanel.SetDock(use, Dock.Right);
            AutomationProperties.SetAutomationId(use, "AssuranceFix-" + item.Control.Id);
            use.Click += (_, _) => ApplyFixes([fix],
                item.Control.Title + ": \u201c" + fix.Label + "\u201d is on screen. Finish a section to save it.");
            title.Children.Add(use);
        }

        var (glyph, glyphBrush) = item.Configured switch
        {
            ConfiguredState.Met => ("✓", (Brush)Teal),
            ConfiguredState.Gap => ("!", (Brush)FindResource("BannerInk")),
            ConfiguredState.Procedure => ("•", (Brush)FindResource("Muted")),
            _ => ("–", (Brush)FindResource("Muted"))
        };
        // Panels are not in the automation tree, so the title carries the control's id and its two states.
        var name = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAutomationId(name, "Assurance-" + item.Control.Id);
        AutomationProperties.SetHelpText(name, Assurance.Label(item.Configured) + "; " + Assurance.Label(item.Verified));
        name.Inlines.Add(new System.Windows.Documents.Run(glyph + "  ") { Foreground = glyphBrush, FontWeight = FontWeights.Bold });
        name.Inlines.Add(new System.Windows.Documents.Run(item.Control.Title) { FontWeight = FontWeights.SemiBold });
        if (!item.Expected)
            name.Inlines.Add(new System.Windows.Documents.Run("  from " + Assurance.Title(item.Control.From)) { Foreground = (Brush)FindResource("Muted"), FontSize = 12 });
        title.Children.Add(name);
        row.Children.Add(title);

        var why = Muted(item.Control.Why, 12);
        why.FontStyle = FontStyles.Italic;
        row.Children.Add(why);

        row.Children.Add(Line("Recommended", item.Recommendation, (Brush)FindResource("Muted")));
        row.Children.Add(Line("Design", Assurance.Label(item.Configured) + " · " + item.ConfiguredText,
            item.Configured switch
            {
                ConfiguredState.Met => TealInk,
                ConfiguredState.Gap => (Brush)FindResource("BannerInk"),
                _ => (Brush)FindResource("Muted")
            }));
        row.Children.Add(Line("Verified", Assurance.Label(item.Verified) + (item.VerifiedText.Length > 0 ? " · " + item.VerifiedText : ""),
            item.Verified switch
            {
                VerifiedState.Observed => TealInk,
                VerifiedState.Contradicted => (Brush)FindResource("ErrorInk"),
                _ => (Brush)FindResource("Muted")
            }));

        if (item.Control.CitationIds.Count > 0)
        {
            var cited = _workspace.Citations.Where(citation => item.Control.CitationIds.Contains(citation.Id)).ToList();
            if (cited.Count > 0)
            {
                var guide = Muted("Guide: " + string.Join("; ", cited.Select(citation =>
                    citation.Title + ", " + citation.Chapter + "#" + citation.Anchor + " (guides " + citation.GuideVersion + ")")), 12);
                guide.Margin = new Thickness(18, 1, 0, 0);
                row.Children.Add(guide);
            }
        }

        return row;
    }

    private static TextBlock Line(string label, string text, Brush ink)
    {
        var block = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(18, 1, 0, 0) };
        block.Inlines.Add(new System.Windows.Documents.Run(label + ": ") { FontWeight = FontWeights.SemiBold });
        block.Inlines.Add(new System.Windows.Documents.Run(text) { Foreground = ink });
        AutomationProperties.SetAutomationId(block, "AssuranceLine-" + label);
        return block;
    }

    private TextBlock Muted(string text, double size = 0)
    {
        var block = new TextBlock { Text = text, Foreground = (Brush)FindResource("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
        if (size > 0)
            block.FontSize = size;
        return block;
    }

    /// <summary>The control on the design page a fix would change, when that answer is shown and still offered.</summary>
    private (ComboBox Combo, ComboBoxItem Option)? FixTarget(AssuranceFix fix)
    {
        var combo = QuestionControls().OfType<ComboBox>().FirstOrDefault(control => Equals(control.Tag, fix.QuestionId));
        var option = combo?.Items.OfType<ComboBoxItem>().FirstOrDefault(item => Equals(item.Tag, fix.Value) && item.IsEnabled);
        return combo is null || option is null ? null : (combo, option);
    }

    /// <summary>
    /// A fix the page can make: an answer shown as a list on the design page and still offered, or one the lab
    /// designer owns, such as a capability.
    /// </summary>
    private bool CanFix(AssuranceFix fix) =>
        FixTarget(fix) is not null
        || _workspace.Catalog.Questions.FirstOrDefault(question => question.Id == fix.QuestionId)?.Section == LabDesigner.Section;

    /// <summary>
    /// Selects the answers on screen, and sends a capability through the lab designer so it counts as the person's
    /// choice. Then draws the page once, as a change by hand would.
    /// </summary>
    private void ApplyFixes(IReadOnlyList<AssuranceFix> fixes, string status)
    {
        var designer = new List<AssuranceFix>();
        _rendering = true;
        foreach (var fix in fixes)
        {
            if (FixTarget(fix) is { } target)
                target.Combo.SelectedItem = target.Option;
            else
                designer.Add(fix);
        }

        _rendering = false;
        var answers = new Dictionary<string, string>(AnswersOnScreen(), StringComparer.Ordinal);
        foreach (var fix in designer)
            answers = LabDesigner.ApplyAnswer(_workspace.Catalog, answers, fix.QuestionId, fix.Value);
        RenderQuestions(answers);
        // A hierarchy, a VM build or a Tier 0 option changes the steps and the inventory, as in QuestionChanged.
        RefitKeepingCurrent();
        WriteDesignIntro();
        QueueDirtyCheck();
        StatusText.Text = status;
    }

    /// <summary>The checklist in the side pane, on every step but the design: the saved answers and what was verified since.</summary>
    private void RenderAssuranceSide()
    {
        if (_project is null || Assurance.Evaluate(_project) is not { } checklist)
            return;
        var stack = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        var title = new TextBlock { Text = "Checklist: " + Assurance.Title(checklist.Profile), FontWeight = FontWeights.SemiBold, FontSize = 15 };
        AutomationProperties.SetAutomationId(title, "AssuranceSide");
        stack.Children.Add(title);
        stack.Children.Add(Muted(checklist.Summary));
        foreach (var item in checklist.Asked)
        {
            var line = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
            // A tick is for what was checked on a server. A design that meets the recommendation is a plan until then.
            var seen = item.Verified is VerifiedState.Observed or VerifiedState.Marked;
            line.Inlines.Add(new System.Windows.Documents.Run(item.Configured == ConfiguredState.Gap ? "! " : seen ? "✓ " : "• ")
            {
                Foreground = item.Configured != ConfiguredState.Gap && seen ? Teal : item.Configured == ConfiguredState.Gap ? (Brush)FindResource("BannerInk") : (Brush)FindResource("Muted"),
                FontWeight = FontWeights.Bold
            });
            line.Inlines.Add(new System.Windows.Documents.Run(item.Control.Title));
            line.Inlines.Add(new System.Windows.Documents.Run(" · " + (item.Verified == VerifiedState.NotYet && item.Configured == ConfiguredState.Met ? "planned" : LowerFirst(Assurance.Label(item.Verified))))
            {
                Foreground = item.Verified switch
                {
                    VerifiedState.Observed => TealInk,
                    VerifiedState.Contradicted => (Brush)FindResource("ErrorInk"),
                    _ => (Brush)FindResource("Muted")
                }
            });
            line.ToolTip = new TextBlock
            {
                Text = "Recommended: " + item.Recommendation + "\nDesign: " + item.ConfiguredText + (item.VerifiedText.Length > 0 ? "\nVerified: " + item.VerifiedText : ""),
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 420
            };
            AutomationProperties.SetAutomationId(line, "AssuranceSide-" + item.Control.Id);
            stack.Children.Add(line);
        }

        SidePaneHost.Children.Add(stack);
    }
}
