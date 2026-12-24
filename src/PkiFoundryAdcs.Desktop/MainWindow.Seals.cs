using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

/// <summary>
/// The witnessed ceremony (ADR 031): the ceremony banner on every step, the sealed read-only view, Break seal, and the
/// Ceremony charter and Close the ceremony pages.
/// </summary>
public partial class MainWindow
{
    private static readonly SolidColorBrush SealInk = Freeze("#0F5C5A");
    private static readonly SolidColorBrush SealFill = Freeze("#ECF7F5");
    private static readonly SolidColorBrush SealLine = Freeze("#5FA8A3");
    private static readonly SolidColorBrush BrokenInk = Freeze("#92400E");
    private static readonly SolidColorBrush BrokenFill = Freeze("#FFF4D6");
    private static readonly SolidColorBrush BrokenLine = Freeze("#E0B252");
    private static readonly SolidColorBrush FailInk = Freeze("#991B1B");
    private static readonly SolidColorBrush FailFill = Freeze("#FEF2F2");

    private const string SealGlyph = "\uEA18";
    private const string BrokenGlyph = "\uE7BA";

    private bool CeremonyOn => LabSeals.IsOn(_project);

    /// <summary>True when this step is recorded by witnessing and sealing it.</summary>
    private bool CeremonyCovers(string moduleId) => LabSeals.Covers(_project, moduleId);

    private bool KeyStepsOnly => _project is not null && LabSeals.KeyStepsOnly(DesignAnswers.Latest(_project.Answers));

    /// <summary>True when a recorded step is shown sealed: read-only until its seal is broken.</summary>
    private bool SealedView(PlannedModule planned) =>
        _project is not null
        && CeremonyOn
        && planned.Availability == ModuleAvailability.Recorded
        && (LabSeals.IsSealed(_project, planned.Module.Id) || (LabSeals.Concluded(_project) && CeremonyCovers(planned.Module.Id)));

    /// <summary>
    /// Reopens what changed answers touch. In a ceremony a change that would reopen a sealed step is undone and
    /// explained; null is returned then.
    /// </summary>
    private IReadOnlyList<string>? ApplyAnswerChanges(IReadOnlyList<Answer> before, DateTimeOffset now)
    {
        var (reopened, blocked) = LabSeals.ReopenForChangedAnswers(_workspace.Journeys, _project!, before, now);
        if (blocked.Count == 0)
            return reopened;
        var titles = JourneyPlanner.WaitingTitles(_workspace.Journeys, AnswersOnScreen(), blocked);
        MessageBox.Show(
            this,
            "That change would reopen " + titles + ", sealed in this witnessed ceremony. Nothing was changed."
                + Environment.NewLine + Environment.NewLine
                + "To change it, open the sealed step and choose Break seal. The operator and a witness agree, and the reason stays in the seal log and the report.",
            "Sealed by the ceremony",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
        return null;
    }

    /// <summary>The strip at the top of every step of a witnessed ceremony: open since, how much is sealed, and the chain.</summary>
    private Border CeremonyBanner()
    {
        var project = _project!;
        var plan = JourneyPlanner.Plan(_workspace.Journeys, project)
            .Where(item => item.Module.Work is "record" or "script" && !LabSeals.Exempt(project, item.Module.Id))
            .ToList();
        var sealedCount = plan.Count(item => LabSeals.IsSealed(project, item.Module.Id));
        var broken = plan.Count(item => LabSeals.OpenBreak(project, item.Module.Id) is not null);
        var verification = LabSeals.Verify(project);
        var charterSeal = project.Seals.FirstOrDefault(item => item.ModuleId == LabSeals.Charter && item.Kind == LabSeals.KindSeal);
        var mode = LabCeremony.ModeInfo(LabCeremony.DesignMode(DesignAnswers.Latest(project.Answers))).Title;
        if (!mode.EndsWith("ceremony", StringComparison.OrdinalIgnoreCase))
            mode += " ceremony";

        string text;
        if (!verification.Ok)
            text = "Seal log does not verify. " + verification.Summary;
        else if (LabSeals.Concluded(project))
            text = (KeyStepsOnly ? "Ceremony concluded \u00B7 its key steps are read-only \u00B7" : "Ceremony concluded \u00B7 the lab is sealed read-only \u00B7") + " final hash " + LabSeals.Short(verification.HeadSha256);
        else if (!LabSeals.IsSealed(project, LabSeals.Charter))
            text = mode + " \u00B7 not opened yet: seal the Ceremony charter first";
        else
        {
            text = mode
                + (charterSeal is not null ? " \u00B7 open since " + charterSeal.At.ToLocalTime().ToString("MMM d HH:mm", CultureInfo.CurrentCulture) : "")
                + " \u00B7 " + sealedCount + " of " + plan.Count + (KeyStepsOnly ? " key steps sealed" : " sealed")
                + (broken > 0 ? " \u00B7 " + broken + (broken == 1 ? " seal broken" : " seals broken") : "")
                + (project.Seals.Any(item => item.Keys.Count > 0) ? " \u00B7 signed seal log verifies" : " \u00B7 seal log verifies");
        }

        if (project.AllowSoloRatificationDrill)
            text = "Solo dry run, not witnessed \u00B7 " + text;
        var ink = !verification.Ok ? FailInk : broken > 0 ? BrokenInk : SealInk;
        var row = new DockPanel();
        var icon = new TextBlock
        {
            Text = !verification.Ok || broken > 0 ? BrokenGlyph : SealGlyph,
            FontFamily = IconFont,
            FontSize = 14,
            Foreground = ink,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        var label = new TextBlock
        {
            Text = text,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = ink,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetAutomationId(label, "CeremonyBannerText");
        row.Children.Add(label);
        var banner = new Border
        {
            Background = !verification.Ok ? FailFill : broken > 0 ? BrokenFill : SealFill,
            BorderBrush = !verification.Ok ? FailInk : broken > 0 ? BrokenLine : SealLine,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(0, 0, 0, 10),
            Child = row,
            ToolTip = (KeyStepsOnly ? "The charter, the steps that create, use or copy a CA key, and the closeout are sealed when they are witnessed. Other steps are recorded as usual. A" : "Every step of a witnessed ceremony is sealed when it is witnessed. A") + " sealed step is read-only until the participants agree to break its seal. Each seal is hash-chained to the one before it."
        };
        AutomationProperties.SetAutomationId(banner, "CeremonyBanner");
        return banner;
    }

    /// <summary>The banner over a sealed step: who sealed it, when, its hash, and Break seal.</summary>
    private Border SealedStepBanner(string moduleId, string title)
    {
        var project = _project!;
        var seal = LabSeals.Current(project, moduleId);
        var concluded = LabSeals.Concluded(project);
        var heading = seal is null
            ? "Ceremony concluded \u2014 read-only"
            : "Sealed #" + seal.Number + " \u2014 read-only";
        var detail = seal is null
            ? "The ceremony is concluded, so every step is sealed read-only. To change anything, break the seal on Close the ceremony."
            : (seal.SoloDrill ? "Solo dry run by " + seal.OperatorName + ", not witnessed"
                    : "Witnessed by " + seal.WitnessName + " (" + LabCeremony.RoleLabel(seal.WitnessRole) + ") for operator " + seal.OperatorName)
                + ", " + seal.At.ToUniversalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC"
                + ". Content SHA-256 " + LabSeals.Short(seal.ContentSha256) + ". "
                + (seal.Present.Count > 0 ? "Present: " + string.Join(", ", seal.Present) + ". " : "")
                + (seal.Signatures.Count > 0 ? "Signed with the keys of " + string.Join(" and ", seal.Signatures.Select(item => item.Name)) + ". " : "")
                + "You can still read it, open its scripts and guides. To change it, break its seal: "
                + (LabSeals.BreakAgreementsNeeded(project) == 1 ? "you agree" : LabSeals.BreakAgreementsNeeded(project) + " participants agree") + ", and the reason stays in the seal log."
                + (concluded && moduleId != LabSeals.Closeout ? " The ceremony is concluded, so breaking this seal reopens Close the ceremony too." : "");

        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = heading, FontWeight = FontWeights.SemiBold, FontSize = 13.5, Foreground = SealInk });
        var detailBlock = new TextBlock { Text = detail, Foreground = SealInk, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 2, 0, 0) };
        AutomationProperties.SetAutomationId(detailBlock, "SealedStepDetail");
        text.Children.Add(detailBlock);

        var row = new DockPanel();
        var stamp = new Grid { Width = 34, Height = 34, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Top };
        stamp.Children.Add(new System.Windows.Shapes.Ellipse { Stroke = SealInk, StrokeThickness = 2, Fill = Brushes.White });
        stamp.Children.Add(new TextBlock { Text = SealGlyph, FontFamily = IconFont, FontSize = 16, Foreground = SealInk, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        DockPanel.SetDock(stamp, Dock.Left);
        row.Children.Add(stamp);

        if (seal is not null || moduleId == LabSeals.Closeout)
        {
            var breakButton = new Button
            {
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Children =
                    {
                        new TextBlock { Text = BrokenGlyph, FontFamily = IconFont, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) },
                        new TextBlock { Text = "Break seal", VerticalAlignment = VerticalAlignment.Center }
                    }
                },
                Style = Chip("ChipButtonMuted"),
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(12, 0, 0, 0),
                ToolTip = "Reopen this step by agreement. Asks for a reason and the participants who agree, and lists every sealed step it reopens."
            };
            AutomationProperties.SetAutomationId(breakButton, "BreakSeal");
            breakButton.Click += (_, _) => BreakSeal(moduleId, title);
            DockPanel.SetDock(breakButton, Dock.Right);
            row.Children.Add(breakButton);
        }

        row.Children.Add(text);
        var banner = new Border
        {
            Background = SealFill,
            BorderBrush = SealLine,
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 0, 0, 12),
            Child = row
        };
        AutomationProperties.SetAutomationId(banner, "SealedStepBanner");
        return banner;
    }

    /// <summary>The amber note on a step whose seal was broken and that is not sealed again.</summary>
    private Border? SealBrokenBanner(string moduleId)
    {
        if (_project is null || LabSeals.OpenBreak(_project, moduleId) is not { } entry)
            return null;
        var own = entry.ModuleId == moduleId;
        var text = "Seal #" + entry.Number + " broken" + (own ? "" : " on " + StepTitle(entry.ModuleId)) + " by agreement of "
            + string.Join(", ", entry.AgreedBy) + ", " + entry.At.ToUniversalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC: "
            + entry.Reason + " Witness and seal this step again; the break stays in the seal log.";
        var row = new DockPanel();
        var icon = new TextBlock { Text = BrokenGlyph, FontFamily = IconFont, FontSize = 14, Foreground = BrokenInk, Margin = new Thickness(0, 1, 8, 0), VerticalAlignment = VerticalAlignment.Top };
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        var words = new TextBlock { Text = text, Foreground = BrokenInk, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        AutomationProperties.SetAutomationId(words, "SealBrokenText");
        row.Children.Add(words);
        var banner = new Border
        {
            Background = BrokenFill,
            BorderBrush = BrokenLine,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 0, 0, 10),
            Child = row
        };
        AutomationProperties.SetAutomationId(banner, "SealBrokenBanner");
        return banner;
    }

    /// <summary>The frame around a sealed step's content, unlike the grey of a waiting step.</summary>
    private static Border SealedFrame(UIElement content)
    {
        var frame = new Border
        {
            Background = Freeze("#F7FBFA"),
            BorderBrush = SealLine,
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 14, 14, 6),
            Margin = new Thickness(0, 0, 0, 12),
            Opacity = 0.85,
            Child = content
        };
        AutomationProperties.SetAutomationId(frame, "SealedStepContent");
        return frame;
    }

    private string StepTitle(string moduleId) =>
        _workspace.Journeys.Modules.FirstOrDefault(module => module.Id == moduleId) is { } module
            ? LabStepGroups.StepTitle(module, AnswersOnScreen()) : moduleId;

    /// <summary>The Ceremony charter page: the roster, what the ceremony is for, and each participant's agreement.</summary>
    private void AddCharter(PlannedModule planned)
    {
        if (_project is null)
            return;
        var project = _project;
        if (SoloDryRunCard(project) is { } solo)
            JourneyHost.Children.Add(solo);
        JourneyHost.Children.Add(ParticipantsRosterCard());

        var charter = project.Charter;
        var stack = new StackPanel();
        var header = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        header.Children.Add(new TextBlock { Text = "Charter", FontWeight = FontWeights.SemiBold, FontSize = 14, VerticalAlignment = VerticalAlignment.Center });
        var missing = LabSeals.CharterMissing(project);
        header.Children.Add(missing.Count == 0
            ? Pill("Ready to witness and seal \u2713", StepBadge, TealInk)
            : Pill("Every participant agrees", BrokenFill, BrokenInk));
        stack.Children.Add(header);
        stack.Children.Add(new TextBlock
        {
            Text = "Say what this ceremony is for, where and when it runs. Each participant reads it and ticks that they agree. Sealing the charter opens the ceremony; after that the roster and the charter are read-only.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)FindResource("Muted"),
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 8)
        });

        var purpose = new TextBox { Text = charter?.Purpose ?? "", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 54, MaxLength = 600 };
        AutomationProperties.SetAutomationId(purpose, "CharterPurpose");
        stack.Children.Add(LabeledControl("Purpose and scope, such as \"Generate the lab root CA key and sign the issuing CA under witness\"", purpose));
        var row = new UniformGrid { Columns = 2, Margin = new Thickness(0, 6, 0, 6) };
        var location = new TextBox { Text = charter?.Location ?? "", MaxLength = 200, Margin = new Thickness(0, 2, 8, 0) };
        AutomationProperties.SetAutomationId(location, "CharterLocation");
        var start = new TextBox { Text = charter?.PlannedStart ?? DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), MaxLength = 60, Margin = new Thickness(0, 2, 0, 0) };
        AutomationProperties.SetAutomationId(start, "CharterStart");
        row.Children.Add(LabeledControl("Place", location));
        row.Children.Add(LabeledControl("Planned start", start));
        stack.Children.Add(row);

        var requireKeys = new CheckBox
        {
            IsChecked = charter?.RequireSigningKeys == true,
            Content = new TextBlock
            {
                Text = "Each participant signs every seal and break with their own password-protected key. Windows asks for the key's password each time it signs, so a seal shows who was at the keyboard, not only whose name was typed. The keys last " + LabSigning.ValidityDays + " days. Save the charter, then each person creates their key below.",
                TextWrapping = TextWrapping.Wrap
            },
            Margin = new Thickness(0, 2, 0, 8)
        };
        AutomationProperties.SetAutomationId(requireKeys, "CharterRequireKeys");
        stack.Children.Add(requireKeys);

        // The quorum: how many must be in the room, and which roles. Everyone signs the charter itself.
        var count = project.Participants.Count;
        var quorumBox = new ComboBox
        {
            ItemsSource = Enumerable.Range(2, Math.Max(1, count - 1)).ToList(),
            SelectedItem = Math.Clamp(charter?.Quorum ?? LabQuorum.DefaultQuorum(count), 2, Math.Max(2, count)),
            Width = 70,
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetAutomationId(quorumBox, "CharterQuorum");
        var auditorBox = new CheckBox
        {
            IsChecked = charter?.Quorum is null ? LabQuorum.Preset(charter?.Preset)?.AuditorAtKeySteps == true : charter.AuditorAtKeySteps,
            Content = new TextBlock { Text = "An Auditor must be present for key generation, key signing (the root, issuing and CRL signing steps and the key backup) and the close.", TextWrapping = TextWrapping.Wrap },
            Margin = new Thickness(0, 4, 0, 2)
        };
        AutomationProperties.SetAutomationId(auditorBox, "CharterAuditorAtKeySteps");
        if (!project.AllowSoloRatificationDrill && count > 0)
        {
            stack.Children.Add(new TextBlock { Text = "Quorum", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 2) });
            stack.Children.Add(new TextBlock
            {
                Text = "How many people must be in the room to seal a step, break a seal or close the ceremony. They always include an Operator and a Witness, Auditor or Security officer; anyone else can step out. "
                    + "Everyone present signs" + (charter?.RequireSigningKeys == true ? "" : " or confirms") + " each seal, so the seal log shows who was there. Everyone agrees to the charter itself.",
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)FindResource("Muted"),
                FontSize = 12,
                Margin = new Thickness(0, 0, 0, 4)
            });
            var quorumRow = new WrapPanel();
            quorumRow.Children.Add(quorumBox);
            quorumRow.Children.Add(new TextBlock { Text = "of the " + count + " people on the roster must be present.", VerticalAlignment = VerticalAlignment.Center });
            stack.Children.Add(quorumRow);
            stack.Children.Add(auditorBox);
            if (LabQuorum.CustodiansOnRoster(project) > 0)
            {
                stack.Children.Add(new TextBlock
                {
                    Text = "This is a quorum key ceremony: a step whose key ceremony sheet is M-of-N also needs M Custodians present, to hold the key shares.",
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 12,
                    Foreground = (Brush)FindResource("Muted"),
                    Margin = new Thickness(0, 2, 0, 0)
                });
            }

            if (charter?.Quorum is null && project.Seals.Count == 0 && charter is not null)
            {
                stack.Children.Add(new TextBlock
                {
                    Text = "This charter has no quorum yet. Saving it sets the one above.",
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 12,
                    Foreground = BrokenInk,
                    Margin = new Thickness(0, 2, 0, 0)
                });
            }
        }

        var agreements = new List<CheckBox>();
        if (project.Participants.Count == 0)
        {
            stack.Children.Add(new TextBlock { Text = "Name the participants above first.", Foreground = (Brush)FindResource("Muted"), Margin = new Thickness(0, 4, 0, 6) });
        }
        else
        {
            stack.Children.Add(new TextBlock { Text = "Agreement", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 2) });
            foreach (var person in project.Participants)
            {
                var box = new CheckBox
                {
                    Content = person.Name + " (" + LabCeremony.RoleLabel(person.Role) + ") has read the charter and agrees to take part.",
                    IsChecked = charter?.AgreedBy.Contains(person.Name, StringComparer.OrdinalIgnoreCase) == true,
                    Tag = person.Name,
                    Margin = new Thickness(0, 2, 0, 2)
                };
                AutomationProperties.SetAutomationId(box, "CharterAgree-" + person.Name);
                agreements.Add(box);
                stack.Children.Add(box);
            }
        }

        var error = new TextBlock { Style = (Style)FindResource("ErrorText"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) };
        AutomationProperties.SetAutomationId(error, "CharterError");
        if (charter?.RequireSigningKeys == true && project.Participants.Count > 0)
            stack.Children.Add(SigningKeysPanel(project, error));
        stack.Children.Add(error);
        var save = new Button { Content = "Save charter", Style = Chip("ChipButtonAccent"), HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetAutomationId(save, "CharterSave");
        save.Click += (_, _) =>
        {
            var quorum = project.AllowSoloRatificationDrill || count == 0 ? (int?)null : quorumBox.SelectedItem as int?;
            var auditor = auditorBox.IsChecked == true;
            // The preset stays named while its quorum and auditor rule are kept.
            var preset = LabQuorum.Preset(charter?.Preset) is { } chosen && chosen.Quorum == quorum && chosen.AuditorAtKeySteps == auditor ? chosen.Id : null;
            var errors = LabSeals.SaveCharter(project, purpose.Text, location.Text, start.Text,
                agreements.Where(box => box.IsChecked == true).Select(box => (string)box.Tag), DateTimeOffset.Now, requireKeys.IsChecked == true,
                quorum, auditor, preset);
            if (errors.Count > 0)
            {
                error.Text = string.Join(Environment.NewLine, errors);
                return;
            }

            SaveProject();
            ShowSaved("Charter saved", LabSeals.CharterMissing(project).Count == 0
                ? "Every participant agreed. Witness and seal the charter to open the ceremony."
                : "Saved. " + string.Join(" ", LabSeals.CharterMissing(project)));
            ShowStep(_stepIndex);
        };
        stack.Children.Add(save);
        JourneyHost.Children.Add(GuideCard(stack, "CharterCard"));
    }

    /// <summary>
    /// On an unsealed charter: rehearse alone, or what a dry run means once it is chosen. The offer goes away when a
    /// team is named.
    /// </summary>
    private Border? SoloDryRunCard(LabProject project)
    {
        var isSolo = project.AllowSoloRatificationDrill;
        if (LabSeals.IsSealed(project, LabSeals.Charter) || (!isSolo && project.Participants.Count > 1))
            return null;
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = isSolo ? "Solo dry run" : "Rehearsing alone?", FontWeight = FontWeights.SemiBold, FontSize = 14, Margin = new Thickness(0, 0, 0, 2) });
        var says = Muted(isSolo
            ? "You take every role. Every seal, record and printed form says this was a solo dry run, not witnessed. To run it with a team, name them below."
            : "Do a solo dry run first, then repeat it with your team. You take every role, and every record and printed form says nothing was witnessed.", 12.5);
        AutomationProperties.SetAutomationId(says, "SoloDryRunText");
        stack.Children.Add(says);
        if (!isSolo)
        {
            var row = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            var name = new TextBox { Text = project.Participants.FirstOrDefault()?.Name ?? "", Width = 220, MaxLength = 120, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetAutomationId(name, "SoloName");
            AutomationProperties.SetName(name, "Your name");
            var begin = new Button { Content = "Start a solo dry run", Style = Chip("ChipButtonAccent") };
            AutomationProperties.SetAutomationId(begin, "SoloStart");
            var error = new TextBlock { Style = (Style)FindResource("ErrorText"), TextWrapping = TextWrapping.Wrap };
            AutomationProperties.SetAutomationId(error, "SoloError");
            begin.Click += (_, _) =>
            {
                var errors = LabRootCeremony.StartSolo(project, name.Text, DateTimeOffset.Now);
                if (errors.Count > 0)
                {
                    error.Text = string.Join(Environment.NewLine, errors);
                    return;
                }

                _editingParticipants = false;
                SaveProject();
                ShowSaved("Solo dry run", "You take every role. Write the charter, agree to it, then seal it.");
                ShowStep(_stepIndex);
            };
            row.Children.Add(new TextBlock { Text = "Your name", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            row.Children.Add(name);
            row.Children.Add(begin);
            stack.Children.Add(row);
            stack.Children.Add(error);
        }

        return GuideCard(stack, "SoloDryRunCard");
    }

    /// <summary>One row per participant: their key, and Create key. Each person creates their own key at this keyboard.</summary>
    private StackPanel SigningKeysPanel(LabProject project, TextBlock error)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 6, 0, 4) };
        panel.Children.Add(new TextBlock { Text = "Signing keys", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 2) });
        panel.Children.Add(new TextBlock
        {
            Text = "Each person creates their own key, at this keyboard. Windows asks them to set a password for it, then for that password once more to sign the key's certificate. Only they type it. "
                + "The key is ECDSA P-384, cannot be copied out of this Windows account, signs only ceremony seals (Document Signing), and expires after " + LabSigning.ValidityDays + " days, so create the keys on the day of the ceremony. "
                + "It shows in Certificates - Current User\\Personal as \"" + LabSigning.SubjectName("name") + "\". The lab file keeps only its public certificate, and Foundry offers to delete the keys when the ceremony is concluded.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)FindResource("Muted"),
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 6)
        });
        var locked = LabSeals.IsSealed(project, LabSeals.Charter);
        foreach (var person in project.Participants)
        {
            var thumbprint = LabSigning.Thumbprint(person.SigningCertificate);
            var here = thumbprint is not null && ParticipantKeys.IsHere(person.SigningCertificate);
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var mark = new TextBlock
            {
                Text = thumbprint is null ? "\uE8D7" : "\uE73E",
                FontFamily = IconFont,
                Foreground = thumbprint is null ? (Brush)FindResource("Muted") : SealInk,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(mark, Dock.Left);
            row.Children.Add(mark);
            var create = new Button
            {
                Content = thumbprint is null ? "Create key" : "Replace key",
                Style = Chip(thumbprint is null ? "ChipButtonAccent" : "ChipButtonMuted"),
                IsEnabled = !locked,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Windows asks " + person.Name + " to set the key's password."
            };
            AutomationProperties.SetAutomationId(create, "CreateKey-" + person.Name);
            var name = person.Name;
            create.Click += (_, _) => CreateSigningKey(project, name, error);
            DockPanel.SetDock(create, Dock.Right);
            row.Children.Add(create);
            var text = new TextBlock
            {
                Text = person.Name + "  \u00B7  " + (thumbprint is null
                    ? "no key yet"
                    : "key " + LabSeals.Short(thumbprint) + (here ? " \u00B7 in this Windows account" : " \u00B7 not on this computer") + KeyLife(person.SigningCertificate)),
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = thumbprint is not null && (!here || !LabSigning.ValidAt(person.SigningCertificate, DateTimeOffset.Now) || LabSigning.CertificateProblem(person.SigningCertificate) is not null)
                    ? BrokenInk
                    : (Brush)FindResource("Ink")
            };
            AutomationProperties.SetAutomationId(text, "KeyStatus-" + person.Name);
            row.Children.Add(text);
            panel.Children.Add(row);
        }

        return panel;
    }

    /// <summary>" · expires 27 Dec 14:05", or why the key needs replacing.</summary>
    private static string KeyLife(string? certificate)
    {
        if (LabSigning.CertificateProblem(certificate) is not null)
            return " \u00B7 does not meet the key profile: replace it";
        if (LabSigning.Expires(certificate) is not { } expires)
            return "";
        return expires < DateTimeOffset.Now
            ? " \u00B7 expired: replace it"
            : " \u00B7 expires " + expires.ToLocalTime().ToString("d MMM HH:mm", System.Globalization.CultureInfo.CurrentCulture);
    }

    private void CreateSigningKey(LabProject project, string name, TextBlock error)
    {
        error.Text = "";
        var old = project.Participants.FirstOrDefault(person => person.Name == name)?.SigningCertificate;
        string certificate;
        try
        {
            certificate = ParticipantKeys.Create(name, new System.Windows.Interop.WindowInteropHelper(this).Handle);
        }
        catch (System.Security.Cryptography.CryptographicException ex)
        {
            error.Text = ParticipantKeys.Cancelled(ex) ? "Cancelled: no key was created for " + name + "." : "Windows did not create " + name + "'s key: " + ex.Message;
            return;
        }

        var errors = LabSigning.Enroll(project, name, certificate, DateTimeOffset.Now);
        if (errors.Count > 0)
        {
            ParticipantKeys.Remove(certificate);
            error.Text = string.Join(Environment.NewLine, errors);
            return;
        }

        if (old is not null && old != certificate)
            ParticipantKeys.Remove(old);
        SaveProject();
        ShowSaved("Key created for " + name, "Its public certificate is in the charter. Windows asks for its password every time it signs. It expires in " + LabSigning.ValidityDays + " days.");
        ShowStep(_stepIndex);
    }

    /// <summary>
    /// The ceremony keys still in this Windows account once the ceremony is concluded: this lab's participants' keys,
    /// and Foundry ceremony keys no lab needs any more (expired).
    /// </summary>
    private (List<CeremonyPerson> Participants, IReadOnlyList<string> Leftovers) KeysToClean(LabProject project)
    {
        var mine = project.Participants.Select(person => LabSigning.Thumbprint(person.SigningCertificate)).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var here = project.Participants.Where(person => ParticipantKeys.IsHere(person.SigningCertificate)).ToList();
        var leftovers = ParticipantKeys.Leftovers().Where(cert => LabSigning.Thumbprint(cert) is { } thumb && !mine.Contains(thumb)).ToList();
        return (here, leftovers);
    }

    /// <summary>Asks, then deletes the ceremony keys and their certificates. True when any were removed.</summary>
    private bool CleanUpKeys(LabProject project, bool justConcluded)
    {
        var (here, leftovers) = KeysToClean(project);
        var count = here.Count + leftovers.Count;
        if (count == 0)
            return false;
        var what = (here.Count > 0 ? here.Count + " ceremony key" + (here.Count == 1 ? "" : "s") + " (" + string.Join(", ", here.Select(person => person.Name)) + ")" : "")
            + (here.Count > 0 && leftovers.Count > 0 ? " and " : "")
            + (leftovers.Count > 0 ? leftovers.Count + " expired Foundry ceremony key" + (leftovers.Count == 1 ? "" : "s") : "");
        var answer = MessageBox.Show(this,
            (justConcluded ? "The ceremony is concluded. " : "")
                + "Delete " + what + " and their certificates from this Windows account (Certificates - Current User\\Personal)?"
                + Environment.NewLine + Environment.NewLine
                + "This cannot be undone, and the keys can never sign again. The seal log still verifies from the public certificates in the lab file."
                + (justConcluded ? " You can also do this later on Close the ceremony." : ""),
            "Remove ceremony keys", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes);
        if (answer != MessageBoxResult.Yes)
            return false;
        var removed = here.Count(person => ParticipantKeys.Remove(person.SigningCertificate)) + leftovers.Count(ParticipantKeys.Remove);
        ShowSaved("Removed " + removed + " ceremony key" + (removed == 1 ? "" : "s"), "The lab file keeps the public certificates, so the seal log still verifies.");
        return removed > 0;
    }

    /// <summary>After the ceremony: the keys still on this computer, and Remove. The signatures still verify without them.</summary>
    private Border? RemoveKeysCard(LabProject project)
    {
        if (!LabSeals.Concluded(project))
            return null;
        var (here, leftovers) = KeysToClean(project);
        if (here.Count + leftovers.Count == 0)
            return null;
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = "Clean up the ceremony keys", FontWeight = FontWeights.SemiBold, FontSize = 14 });
        stack.Children.Add(new TextBlock
        {
            Text = (here.Count > 0
                    ? here.Count + " participant key" + (here.Count == 1 ? " is" : "s are") + " still in this Windows account: " + string.Join(", ", here.Select(person => person.Name)) + ". "
                    : "")
                + (leftovers.Count > 0 ? leftovers.Count + " other Foundry ceremony key" + (leftovers.Count == 1 ? " has" : "s have") + " expired. " : "")
                + "The ceremony is concluded, so none is needed. The signatures still verify from the public certificates in the lab file.",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Foreground = (Brush)FindResource("Muted"),
            Margin = new Thickness(0, 2, 0, 8)
        });
        var remove = new Button { Content = "Remove the ceremony keys from this computer", Style = Chip("ChipButtonAccent"), HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetAutomationId(remove, "RemoveCeremonyKeys");
        remove.Click += (_, _) =>
        {
            if (CleanUpKeys(project, justConcluded: false))
                ShowStep(_stepIndex);
        };
        stack.Children.Add(remove);
        return GuideCard(stack, "RemoveKeysCard");
    }

    /// <summary>The Close the ceremony page: Foundry's checks, the put-away list, the end, exceptions and attestations.</summary>
    private void AddCloseout(PlannedModule planned)
    {
        if (_project is null)
            return;
        var project = _project;
        var closeout = project.Closeout;
        if (RemoveKeysCard(project) is { } keysCard)
            JourneyHost.Children.Add(keysCard);

        var checksStack = new StackPanel();
        checksStack.Children.Add(new TextBlock { Text = "What Foundry checks", FontWeight = FontWeights.SemiBold, FontSize = 14, Margin = new Thickness(0, 0, 0, 6) });
        foreach (var check in LabSeals.CloseoutChecks(_workspace.Journeys, project))
        {
            var line = new DockPanel { Margin = new Thickness(0, 2, 0, 4) };
            var mark = new TextBlock
            {
                Text = check.Ok ? "\uE73E" : BrokenGlyph,
                FontFamily = IconFont,
                Foreground = check.Ok ? SealInk : BrokenInk,
                Margin = new Thickness(0, 2, 8, 0),
                VerticalAlignment = VerticalAlignment.Top
            };
            DockPanel.SetDock(mark, Dock.Left);
            line.Children.Add(mark);
            var words = new StackPanel();
            words.Children.Add(new TextBlock { Text = check.Text, FontWeight = FontWeights.SemiBold, Foreground = check.Ok ? (Brush)FindResource("Ink") : BrokenInk });
            words.Children.Add(new TextBlock { Text = check.Detail, TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = (Brush)FindResource("Muted") });
            line.Children.Add(words);
            AutomationProperties.SetAutomationId(line, "CloseoutCheck-" + check.Id);
            checksStack.Children.Add(line);
        }

        JourneyHost.Children.Add(GuideCard(checksStack, "CloseoutChecks"));

        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = "Put away before anyone leaves", FontWeight = FontWeights.SemiBold, FontSize = 14, Margin = new Thickness(0, 0, 0, 2) });
        stack.Children.Add(new TextBlock
        {
            Text = "Foundry cannot see any of this. The operator confirms each item with the witness watching.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)FindResource("Muted"),
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 6)
        });
        var items = new List<CheckBox>();
        foreach (var (id, text) in LabSeals.OperatorChecks(project))
        {
            var box = new CheckBox
            {
                Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
                IsChecked = closeout?.CompletedChecks.Contains(id) == true,
                Tag = id,
                Margin = new Thickness(0, 2, 0, 2)
            };
            AutomationProperties.SetAutomationId(box, "CloseoutItem-" + id);
            items.Add(box);
            stack.Children.Add(box);
        }

        var ended = new TextBox { Text = closeout?.Ended ?? DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), MaxLength = 60, Margin = new Thickness(0, 2, 0, 0) };
        AutomationProperties.SetAutomationId(ended, "CloseoutEnded");
        var endedRow = LabeledControl("Ended", ended);
        endedRow.Margin = new Thickness(0, 8, 0, 6);
        stack.Children.Add(endedRow);
        var exceptions = new TextBox { Text = closeout?.Exceptions ?? "", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 48, MaxLength = 1200 };
        AutomationProperties.SetAutomationId(exceptions, "CloseoutExceptions");
        stack.Children.Add(LabeledControl("Exceptions: why a step is not sealed, a seal break, or anything that did not go to plan", exceptions));

        var attest = new List<CheckBox>();
        stack.Children.Add(new TextBlock { Text = "Attestation", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 2) });
        if (LabQuorum.IsSet(project) && !project.AllowSoloRatificationDrill)
        {
            stack.Children.Add(new TextBlock
            {
                Text = "Everyone present at the close attests: at least " + LabQuorum.Needed(project) + ", including an Operator and a Witness, Auditor or Security officer"
                    + (project.Charter!.AuditorAtKeySteps ? ", and an Auditor" : "") + ". The report names anyone not here.",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
                Foreground = (Brush)FindResource("Muted"),
                Margin = new Thickness(0, 0, 0, 4)
            });
        }
        foreach (var person in project.Participants)
        {
            var box = new CheckBox
            {
                Content = new TextBlock { Text = person.Name + " (" + LabCeremony.RoleLabel(person.Role) + ") attests the ceremony ran as the seal log records, and nothing secret left the room unsealed.", TextWrapping = TextWrapping.Wrap },
                IsChecked = closeout?.AttestedBy.Contains(person.Name, StringComparer.OrdinalIgnoreCase) == true,
                Tag = person.Name,
                Margin = new Thickness(0, 2, 0, 2)
            };
            AutomationProperties.SetAutomationId(box, "CloseoutAttest-" + person.Name);
            attest.Add(box);
            stack.Children.Add(box);
        }

        var error = new TextBlock { Style = (Style)FindResource("ErrorText"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) };
        AutomationProperties.SetAutomationId(error, "CloseoutError");
        stack.Children.Add(error);
        var actions = new WrapPanel();
        var save = new Button { Content = "Save closeout", Style = Chip("ChipButtonAccent"), Margin = new Thickness(0, 0, 8, 0) };
        AutomationProperties.SetAutomationId(save, "CloseoutSave");
        save.Click += (_, _) =>
        {
            var errors = LabSeals.SaveCloseout(project,
                items.Where(box => box.IsChecked == true).Select(box => (string)box.Tag),
                ended.Text,
                exceptions.Text,
                attest.Where(box => box.IsChecked == true).Select(box => (string)box.Tag),
                DateTimeOffset.Now);
            if (errors.Count > 0)
            {
                error.Text = string.Join(Environment.NewLine, errors);
                return;
            }

            SaveProject();
            var missing = LabSeals.CloseoutMissing(_workspace.Journeys, project);
            ShowSaved("Closeout saved", missing.Count == 0 ? "Ready. Witness and seal it to conclude the ceremony." : string.Join(" ", missing));
            ShowStep(_stepIndex);
        };
        actions.Children.Add(save);
        var print = new Button { Content = "Print closeout form", Style = Chip("ChipButtonMuted"), ToolTip = "A printable closeout with the seal log, its final hash, and a signature line for each participant." };
        AutomationProperties.SetAutomationId(print, "PrintCloseout");
        print.Click += (_, _) => OpenCloseoutForm();
        actions.Children.Add(print);
        stack.Children.Add(actions);
        JourneyHost.Children.Add(GuideCard(stack, "CloseoutCard"));
    }

    /// <summary>Writes the printable closeout into the lab folder and opens it.</summary>
    private void OpenCloseoutForm()
    {
        if (_project is null || string.IsNullOrEmpty(_projectPath))
            return;
        var folder = ProjectArtifacts.Folder(_project, _projectPath, LabSeals.Closeout);
        if (folder is null)
            return;
        var path = Path.Combine(folder, "ceremony-closeout.html");
        Directory.CreateDirectory(folder);
        var html = CeremonyFormsHtml.Closeout(_project, _workspace.Journeys, JourneyPlanner.Plan(_workspace.Journeys, _project), DateTimeOffset.Now);
        File.WriteAllText(path, html, new System.Text.UTF8Encoding(false));
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception)
        {
            ShowSaved("Closeout form saved", path);
        }
    }

    /// <summary>On Configure the lab in a ceremony: the banner on top, and the sealed view or the witness card.</summary>
    private void DecorateDesignForCeremony()
    {
        if (_project is null || !CeremonyOn)
            return;
        var planned = JourneyPlanner.Plan(_workspace.Journeys, _project).FirstOrDefault(item => item.Module.Id == "design-choices");
        if (planned is null)
            return;
        QuestionsHost.Children.Insert(0, CeremonyBanner());
        if (SealedView(planned))
        {
            ApplyLockedReadOnly(QuestionsHost);
            QuestionsHost.Children.Insert(1, SealedStepBanner("design-choices", "Configure the lab"));
            SectionActionBar.Visibility = Visibility.Collapsed;
            return;
        }

        if (SealBrokenBanner("design-choices") is { } broken)
            QuestionsHost.Children.Insert(1, broken);
        if (CeremonyCovers("design-choices") && planned.Availability == ModuleAvailability.Active)
            QuestionsHost.Children.Add(SealCallout("design-choices", "Configure the lab"));
    }
}
