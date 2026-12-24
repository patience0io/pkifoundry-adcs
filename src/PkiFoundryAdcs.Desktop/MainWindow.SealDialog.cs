using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

/// <summary>
/// The Witness and seal and Break seal dialogs (ADR 031). Both run in two stages: first who witnessed the step or
/// agrees to the break, then each person signs the exact seal log entry, with their key's password in a signing
/// ceremony or by ticking that they agree. Nothing is saved until everyone has signed; closing the dialog undoes it.
/// </summary>
public partial class MainWindow
{
    /// <summary>The bottom-of-page card that opens Witness and seal, after everything the step asks the operator to do.</summary>
    private Border SealCallout(string moduleId, string title)
    {
        var project = _project!;
        var signing = LabSigning.Requested(project);
        var (heading, button) = moduleId switch
        {
            LabSeals.Charter => ("When every participant has agreed", "Witness and seal the charter\u2026"),
            LabSeals.Closeout => ("When everything is put away", "Conclude the ceremony\u2026"),
            _ => ("When this step is done", "Witness and seal\u2026")
        };
        var body = moduleId switch
        {
            LabSeals.Charter => "Sealing the charter opens the ceremony and fixes the roster" + (signing ? " and each participant's key" : "") + ".",
            LabSeals.Closeout => "Sealing the closeout concludes the ceremony. " + (KeyStepsOnly ? "Its key steps turn read-only." : "Every step turns read-only."),
            _ => "Do everything above with the witness watching. Then the witness confirms it,"
        };
        body += signing
            ? " Each person signs the seal with their ceremony key; Windows asks each for their key password."
            : " Each person confirms in turn, and the step is sealed read-only.";

        var row = new DockPanel();
        var stamp = SealStamp(SealInk, 38);
        stamp.Margin = new Thickness(0, 0, 12, 0);
        DockPanel.SetDock(stamp, Dock.Left);
        row.Children.Add(stamp);
        var open = new Button
        {
            Content = IconLabel(SealGlyph, button),
            Style = Chip("ChipButtonPrimary"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
            ToolTip = "Opens Witness and seal: who witnessed it, then each person signs. Nothing is sealed until everyone has."
        };
        AutomationProperties.SetAutomationId(open, "WitnessAndSeal");
        open.Click += (_, _) => WitnessAndSeal(moduleId, title);
        DockPanel.SetDock(open, Dock.Right);
        row.Children.Add(open);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = heading, FontWeight = FontWeights.SemiBold, FontSize = 14, Foreground = SealInk });
        words.Children.Add(new TextBlock { Text = body, TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = SealInk, Margin = new Thickness(0, 2, 0, 0) });
        row.Children.Add(words);
        var card = new Border
        {
            Background = SealFill,
            BorderBrush = SealLine,
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 12, 14, 12),
            Margin = new Thickness(0, 6, 0, 12),
            Child = row
        };
        AutomationProperties.SetAutomationId(card, "SealCallout");
        return card;
    }

    /// <summary>Opens Witness and seal for the step on screen.</summary>
    private void WitnessAndSealCurrent()
    {
        if (_steps.Count == 0 || _steps[_stepIndex].ModuleId is not { } moduleId)
            return;
        WitnessAndSeal(moduleId, _steps[_stepIndex].RailTitle ?? _steps[_stepIndex].Title);
    }

    /// <summary>True when the step on screen is sealed through Witness and seal rather than recorded directly.</summary>
    private bool SealsThroughDialog(PlannedModule planned) =>
        CeremonyCovers(planned.Module.Id) && planned.Module.Work is "record" or "script";

    private void WitnessAndSeal(string moduleId, string title)
    {
        if (_project is null || !SaveCurrentStep())
            return;
        var project = _project;
        var signing = LabSigning.Requested(project);
        var concluding = moduleId == LabSeals.Closeout;

        var window = DialogWindow((concluding ? "Conclude the ceremony" : "Witness and seal") + " \u2014 " + title, "SealStepWindow", 640);
        var root = new StackPanel { Margin = new Thickness(22, 20, 22, 20) };
        root.Children.Add(DialogHeader(SealStamp(SealInk, 44),
            concluding ? "Conclude the ceremony" : moduleId == LabSeals.Charter ? "Seal the charter and open the ceremony" : "Witness and seal",
            title));
        var stages = StageStrip(["Witness", signing ? "Sign with keys" : "Each person confirms", "Sealed"]);
        root.Children.Add(stages.Strip);
        var host = new ContentControl();
        root.Children.Add(host);
        window.Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = root };

        var ready = LabSeals.ReadyToWitness(_workspace.Journeys, project, moduleId);
        if (ready.Count > 0)
        {
            stages.Show(-1);
            var notReady = new StackPanel();
            notReady.Children.Add(new TextBlock { Text = "Not ready to seal yet", FontWeight = FontWeights.SemiBold, FontSize = 14, Foreground = BrokenInk, Margin = new Thickness(0, 0, 0, 6) });
            foreach (var reason in ready)
                notReady.Children.Add(new TextBlock { Text = "\u2022 " + reason, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 2, 0, 2) });
            AutomationProperties.SetAutomationId(notReady, "SealNotReady");
            var close = new Button { Content = "Back to the step", Style = Chip("ChipButtonPrimary"), IsCancel = true, IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            AutomationProperties.SetAutomationId(close, "SealCancel");
            notReady.Children.Add(close);
            host.Content = notReady;
            window.ShowDialog();
            return;
        }

        // Stage 1: who is here, and who operated and witnessed it. Under the charter's quorum the roles come from the roster.
        var (suggestedOp, suggestedWit, _) = LabRatification.SuggestedSigners(project);
        var quorumOn = LabQuorum.IsSet(project) && !project.AllowSoloRatificationDrill;
        var (operators, witnesses) = SignerChoices(project, quorumOn);
        var witness = new StackPanel();
        witness.Children.Add(new TextBlock
        {
            Text = concluding
                ? "The operator and a witness confirm the closeout. Then everyone present signs it, and the whole lab turns read-only."
                : moduleId == LabSeals.Charter
                    ? "Sealing the charter opens the ceremony. Everyone on the roster signs it."
                    : "Sealing records this step and turns it read-only. Changing it later means breaking the seal by agreement, and the seal and any break stay in the record.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)FindResource("Muted"),
            Margin = new Thickness(0, 0, 0, 10)
        });
        var who = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 0, 2) };
        var op = SignerBox(operators, suggestedOp, quorumOn, "SealOperator");
        var wit = SignerBox(witnesses, suggestedWit, quorumOn, "SealWitness");
        who.Children.Add(LabeledControl(quorumOn ? "Operator (an Operator on the charter)" : "Operator", op));
        who.Children.Add(LabeledControl(quorumOn ? "Witness (a Witness, Auditor or Security officer)" : "Witness (a different person)", wit));
        witness.Children.Add(who);
        var roleText = RoleLine(project, wit, "SealWitnessRole");
        witness.Children.Add(roleText);
        Func<List<string>> present = () => [];
        if (quorumOn && moduleId != LabSeals.Charter)
        {
            var ticked = concluding && project.Closeout is { AttestedBy.Count: > 0 } closeout
                ? closeout.AttestedBy
                : project.Participants.Select(person => person.Name).ToList();
            var presence = PresenceList(project, op, wit, ticked, "SealPresent-",
                "Who is in the room? Everyone ticked signs" + (signing ? "" : " or confirms") + " this seal. Untick anyone who has stepped out.");
            witness.Children.Add(presence.Panel);
            present = presence.Read;
        }

        // An open issue does not stop the seal. The witness sees it before they confirm.
        if (LabNotes.OpenIssues(project, moduleId) is { Count: > 0 } issues)
        {
            var open = new StackPanel();
            open.Children.Add(new TextBlock { Text = issues.Count == 1 ? "This step has an open issue" : "This step has " + issues.Count + " open issues", FontWeight = FontWeights.SemiBold, Foreground = Freeze("#92400E") });
            foreach (var issue in issues)
                open.Children.Add(new TextBlock { Text = "\u2022 " + issue.Text, TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Margin = new Thickness(6, 2, 0, 0) });
            open.Children.Add(new TextBlock { Text = "You can seal the step now. The ceremony cannot close until each issue is resolved or accepted.", TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 6, 0, 0) });
            var card = new Border { Background = Freeze("#FFFBEB"), BorderBrush = Freeze("#FCD34D"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 4, 0, 8), Child = open };
            AutomationProperties.SetAutomationId(card, "SealIssues");
            witness.Children.Add(card);
        }

        var note = new TextBox { MaxLength = 300, Margin = new Thickness(0, 2, 0, 6) };
        AutomationProperties.SetAutomationId(note, "SealWitnessNote");
        witness.Children.Add(LabeledControl("What the witness checked (optional), such as a script hash or a result", note));
        var attest = new CheckBox
        {
            Content = new TextBlock
            {
                Text = project.AllowSoloRatificationDrill
                    ? "I watched \"" + title + "\" and confirm it is complete (solo lab drill: no separation of duties)."
                    : "The witness watched \"" + title + "\" and confirms it is complete.",
                TextWrapping = TextWrapping.Wrap
            },
            Margin = new Thickness(0, 4, 0, 6)
        };
        AutomationProperties.SetAutomationId(attest, "SealAttest");
        witness.Children.Add(attest);
        var witnessError = DialogError("SealError");
        witness.Children.Add(witnessError);
        var cancel = new Button { Content = "Cancel", Style = Chip("ChipButtonMuted"), IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
        AutomationProperties.SetAutomationId(cancel, "SealCancel");
        var next = new Button { Content = "Continue \u203A", Style = Chip("ChipButtonPrimary"), IsDefault = true };
        AutomationProperties.SetAutomationId(next, "SealContinue");
        witness.Children.Add(ButtonRow(cancel, next));

        SealCheckpoint? checkpoint = null;
        var sealedOk = false;
        next.Click += (_, _) =>
        {
            var (seal, saved, errors) = LabSeals.PrepareSeal(
                _workspace.Journeys, project, moduleId, op.Text, wit.Text, WitnessRoleOf(project, wit.Text),
                attest.IsChecked == true, note.Text, null, DateTimeOffset.Now, present());
            if (seal is null)
            {
                witnessError.Text = string.Join(Environment.NewLine, errors);
                return;
            }

            checkpoint = saved;
            stages.Show(1);
            host.Content = SignStage(window, project, seal, title, signing,
                confirmText: concluding ? "Conclude the ceremony" : "Seal",
                confirmId: "SealConfirm",
                back: () =>
                {
                    LabSeals.Restore(project, checkpoint);
                    checkpoint = null;
                    stages.Show(0);
                    host.Content = witness;
                },
                confirm: () =>
                {
                    sealedOk = true;
                    window.DialogResult = true;
                });
        };

        stages.Show(0);
        host.Content = witness;
        window.Closed += (_, _) =>
        {
            if (!sealedOk && checkpoint is not null)
                LabSeals.Restore(project, checkpoint);
        };
        if (window.ShowDialog() != true || !sealedOk)
            return;

        // A lab that builds its forest keeps the directory as a target file, written when the design is recorded.
        if (moduleId == "design-choices" && !string.IsNullOrEmpty(_projectPath)
            && JourneyPlanner.ForestMode(project) is null or JourneyPlanner.ForestNew)
            DirectoryTarget.Write(project, _projectPath, DateTimeOffset.Now);
        JourneyError.Text = "";
        AfterRecorded(moduleId);
        SaveProject();
        var current = LabSeals.Current(project, moduleId);
        ShowSaved(
            concluding ? "Ceremony concluded" : "Sealed \"" + title + "\"" + (current is null ? "" : " as #" + current.Number),
            concluding ? (KeyStepsOnly ? "Its key steps are sealed read-only." : "Every step is sealed read-only.") + (project.AllowSoloRatificationDrill ? " Repeat it with your team when it goes well." : " Print the closeout form for the participants to sign.") : (project.AllowSoloRatificationDrill ? "Sealed in a solo dry run." : "Witnessed and sealed.") + " The step is read-only until its seal is broken.");
        RefitKeepingCurrent();
        ShowStep(_stepIndex);
        // Nothing signs after the ceremony ends, so the keys go now, while everyone is still in the room.
        if (concluding && CleanUpKeys(project, justConcluded: true))
            ShowStep(_stepIndex);
    }

    /// <summary>
    /// Stage 2: the entry everyone signs, and one row per signer. With keys each row signs with the person's key and
    /// Windows asks for its password; without, each person ticks that they agree.
    /// </summary>
    private StackPanel SignStage(Window window, LabProject project, StepSeal entry, string title, bool signing, string confirmText, string confirmId, Action back, Action confirm)
    {
        var stage = new StackPanel();
        var breaking = entry.Kind == LabSeals.KindBreak;

        // The entry being signed: its number, what it covers, and the hashes that chain it.
        var preview = new StackPanel();
        preview.Children.Add(new TextBlock
        {
            Text = (breaking ? "Break of seal on " : "Seal #" + entry.Number + " \u00B7 ") + title,
            FontWeight = FontWeights.SemiBold,
            FontSize = 14,
            Foreground = breaking ? BrokenInk : SealInk
        });
        preview.Children.Add(HashLine("Entry", "#" + entry.Number + "  " + Spaced(entry.Sha256)));
        preview.Children.Add(HashLine("Content", Spaced(entry.ContentSha256)));
        preview.Children.Add(HashLine("Follows", entry.Number == 1 ? "the start of the seal log" : "#" + (entry.Number - 1) + "  " + LabSeals.Short(entry.PreviousSha256)));
        if (breaking)
            preview.Children.Add(new TextBlock { Text = "Reason: " + entry.Reason, TextWrapping = TextWrapping.Wrap, Foreground = BrokenInk, Margin = new Thickness(0, 4, 0, 0) });
        var previewCard = new Border
        {
            Background = breaking ? BrokenFill : SealFill,
            BorderBrush = breaking ? BrokenLine : SealLine,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 0, 0, 12),
            Child = preview
        };
        AutomationProperties.SetAutomationId(previewCard, "SealPreview");
        stage.Children.Add(previewCard);

        stage.Children.Add(new TextBlock
        {
            Text = signing
                ? "Each person signs this entry with their ceremony key. Hand over the keyboard: Windows asks each person for their own key password for every signature, and only they type it."
                : "Each person reads the entry above and confirms. " + (breaking ? "The break is written when everyone agrees." : "The step is sealed when everyone has."),
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)FindResource("Muted"),
            Margin = new Thickness(0, 0, 0, 8)
        });

        var error = DialogError("SignError");
        var confirmButton = new Button { Content = IconLabel(breaking ? BrokenGlyph : SealGlyph, confirmText), Style = Chip("ChipButtonPrimary"), IsEnabled = false };
        AutomationProperties.SetAutomationId(confirmButton, confirmId);
        var signers = LabSigning.Signers(project, entry);
        var ticks = new List<CheckBox>();
        var signButtons = new List<Button>();

        void Refresh() => confirmButton.IsEnabled = signing
            ? LabSigning.Missing(project, entry).Count == 0
            : ticks.All(box => box.IsChecked == true);

        var rows = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        foreach (var name in signers)
        {
            var person = project.Participants.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
            var line = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var mark = new TextBlock { Text = "\uE72E", FontFamily = IconFont, FontSize = 15, Foreground = (Brush)FindResource("Muted"), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(mark, Dock.Left);
            line.Children.Add(mark);
            var status = new TextBlock { Text = signing ? "Not signed yet" : "", FontSize = 12, Foreground = (Brush)FindResource("Muted"), TextWrapping = TextWrapping.Wrap };
            AutomationProperties.SetAutomationId(status, "SignStatus-" + name);
            var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            label.Children.Add(new TextBlock { Text = name + "  \u00B7  " + SignerRole(entry, name, person), FontWeight = FontWeights.SemiBold });
            label.Children.Add(status);

            if (signing)
            {
                var sign = new Button { Content = IconLabel("\uE8D7", "Sign"), Style = Chip("ChipButtonAccent"), VerticalAlignment = VerticalAlignment.Center, ToolTip = "Windows asks " + name + " for their key password." };
                AutomationProperties.SetAutomationId(sign, "Sign-" + name);
                signButtons.Add(sign);
                sign.Click += async (_, _) =>
                {
                    error.Text = "";
                    if (person is null)
                    {
                        error.Text = name + " is not a participant.";
                        return;
                    }

                    // Each signature runs in a copy of the app that exits afterwards, so Windows asks for the password every time.
                    var hwnd = new WindowInteropHelper(window).Handle;
                    var enabled = signButtons.Where(button => button.IsEnabled).ToList();
                    enabled.ForEach(button => button.IsEnabled = false);
                    confirmButton.IsEnabled = false;
                    status.Text = "Waiting for " + name + "'s key password\u2026";
                    var (signature, why) = await ParticipantKeys.SignInHelperAsync(person, LabSigning.Statement(entry), hwnd);
                    enabled.ForEach(button => button.IsEnabled = true);
                    var refused = signature is null ? why : LabSigning.Accept(project, entry, signature);
                    if (refused is not null)
                    {
                        status.Text = "Not signed yet";
                        error.Text = refused;
                        Refresh();
                        return;
                    }

                    mark.Text = "\uE73E";
                    mark.Foreground = SealInk;
                    status.Text = "Signed " + signature!.At.ToLocalTime().ToString("HH:mm:ss", CultureInfo.CurrentCulture) + " with key " + LabSeals.Short(signature.Thumbprint);
                    status.Foreground = SealInk;
                    sign.IsEnabled = false;
                    sign.Content = "Signed";
                    Refresh();
                };
                DockPanel.SetDock(sign, Dock.Right);
                line.Children.Add(sign);
            }
            else
            {
                var agree = new CheckBox { Content = "Agrees", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
                AutomationProperties.SetAutomationId(agree, "Agree-" + name);
                agree.Checked += (_, _) =>
                {
                    mark.Text = "\uE73E";
                    mark.Foreground = SealInk;
                    Refresh();
                };
                agree.Unchecked += (_, _) =>
                {
                    mark.Text = "\uE72E";
                    mark.Foreground = (Brush)FindResource("Muted");
                    Refresh();
                };
                ticks.Add(agree);
                DockPanel.SetDock(agree, Dock.Right);
                line.Children.Add(agree);
            }

            line.Children.Add(label);
            rows.Children.Add(line);
        }

        AutomationProperties.SetAutomationId(rows, "SignRows");
        stage.Children.Add(rows);
        stage.Children.Add(error);

        var backButton = new Button { Content = "\u2039 Back", Style = Chip("ChipButtonMuted"), Margin = new Thickness(0, 0, 8, 0) };
        AutomationProperties.SetAutomationId(backButton, "SignBack");
        backButton.Click += (_, _) => back();
        var cancel = new Button { Content = "Cancel", Style = Chip("ChipButtonMuted"), IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
        AutomationProperties.SetAutomationId(cancel, "SignCancel");
        confirmButton.Click += (_, _) =>
        {
            Refresh();
            if (confirmButton.IsEnabled)
                confirm();
        };
        stage.Children.Add(ButtonRow(backButton, cancel, confirmButton));
        Refresh();
        return stage;
    }

    /// <summary>Asks for the break: the reason and who agrees, then each of them signs or confirms. Breaks the seal when they all have.</summary>
    private void BreakSeal(string moduleId, string title)
    {
        if (_project is null)
            return;
        var project = _project;
        var signing = LabSigning.KeysFor(project, new StepSeal { Kind = LabSeals.KindBreak, ModuleId = moduleId }).Count > 0;
        var reopens = LabSeals.BreakReopens(_workspace.Journeys, project, moduleId);
        var names = project.Participants.Select(person => person.Name).ToList();
        var (suggestedOp, suggestedWit, _) = LabRatification.SuggestedSigners(project);
        var needed = LabSeals.BreakAgreementsNeeded(project);
        var quorumOn = LabQuorum.IsSet(project) && !project.AllowSoloRatificationDrill;
        var (operators, witnesses) = SignerChoices(project, quorumOn);

        var window = DialogWindow("Break seal \u2014 " + title, "BreakSealWindow", 620);
        var root = new StackPanel { Margin = new Thickness(22, 20, 22, 20) };
        root.Children.Add(DialogHeader(BrokenStamp(44), "Break the seal", title));
        var stages = StageStrip(["Reason and agreement", signing ? "Sign with keys" : "Each person confirms", "Reopened"]);
        root.Children.Add(stages.Strip);
        var host = new ContentControl();
        root.Children.Add(host);
        window.Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = root };

        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = "Breaking a seal is part of the record. The break, its reason and who agreed are added to the seal log and the report, and are never removed. "
                + "The steps below reopen and must be witnessed and sealed again.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)FindResource("Muted"),
            Margin = new Thickness(0, 0, 0, 10)
        });

        var list = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        list.Children.Add(new TextBlock { Text = "This reopens:", FontWeight = FontWeights.SemiBold });
        foreach (var id in reopens)
        {
            list.Children.Add(new TextBlock
            {
                Text = "\u2022 " + StepTitle(id) + (LabSeals.Current(project, id) is { } seal ? "  (seal #" + seal.Number + ")" : ""),
                Margin = new Thickness(8, 2, 0, 0)
            });
        }

        AutomationProperties.SetAutomationId(list, "BreakSealReopens");
        stack.Children.Add(list);

        var reason = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 60, MaxLength = LabSeals.MaxBreakReason };
        AutomationProperties.SetAutomationId(reason, "BreakSealReason");
        stack.Children.Add(LabeledControl("Why the seal is broken (required, at least " + LabSeals.MinBreakReason + " characters)", reason));

        var signers = new UniformGrid { Columns = 2, Margin = new Thickness(0, 8, 0, 6) };
        var op = SignerBox(operators, suggestedOp, quorumOn, "BreakSealOperator");
        var wit = SignerBox(witnesses, suggestedWit, quorumOn, "BreakSealWitness");
        signers.Children.Add(LabeledControl(quorumOn ? "Operator (an Operator on the charter)" : "Operator", op));
        signers.Children.Add(LabeledControl(quorumOn ? "Witness (a Witness, Auditor or Security officer)" : "Witness (a different person)", wit));
        stack.Children.Add(signers);
        stack.Children.Add(RoleLine(project, wit, "BreakSealWitnessRole"));

        var others = new List<CheckBox>();
        Func<List<string>>? agreeing = null;
        if (quorumOn)
        {
            var presence = PresenceList(project, op, wit, [], "BreakSealAgree-",
                "Who agrees to break it? The operator and the witness do; tick everyone else here who agrees. Each of them signs" + (signing ? "" : " or confirms") + " the break.");
            stack.Children.Add(presence.Panel);
            agreeing = presence.Read;
        }
        else if (needed > 2)
        {
            stack.Children.Add(new TextBlock { Text = "This is a quorum ceremony: " + needed + " participants agree. Who else agrees?", Margin = new Thickness(0, 4, 0, 2), TextWrapping = TextWrapping.Wrap });
            foreach (var name in names)
            {
                var box = new CheckBox { Content = name + " agrees", Margin = new Thickness(8, 2, 0, 0), Tag = name };
                others.Add(box);
                stack.Children.Add(box);
            }
        }

        var error = DialogError("BreakSealError");
        stack.Children.Add(error);
        var cancel = new Button { Content = "Keep it sealed", Style = Chip("ChipButtonMuted"), Margin = new Thickness(0, 0, 8, 0), IsCancel = true };
        AutomationProperties.SetAutomationId(cancel, "BreakSealCancel");
        var next = new Button { Content = "Continue \u203A", Style = Chip("ChipButtonPrimary"), IsDefault = true };
        AutomationProperties.SetAutomationId(next, "BreakSealContinue");
        stack.Children.Add(ButtonRow(cancel, next));

        StepSeal? prepared = null;
        next.Click += (_, _) =>
        {
            var (entry, errors) = LabSeals.PrepareBreak(
                _workspace.Journeys, project, moduleId, reason.Text, op.Text, wit.Text,
                agreeing?.Invoke() ?? others.Where(box => box.IsChecked == true).Select(box => (string)box.Tag).ToList(), DateTimeOffset.Now);
            if (entry is null)
            {
                error.Text = string.Join(Environment.NewLine, errors);
                return;
            }

            prepared = entry;
            stages.Show(1);
            host.Content = SignStage(window, project, entry, title, signing,
                confirmText: "Break seal",
                confirmId: "BreakSealConfirm",
                back: () =>
                {
                    prepared = null;
                    stages.Show(0);
                    host.Content = stack;
                },
                confirm: () =>
                {
                    var committed = LabSeals.CommitBreak(project, entry, DateTimeOffset.Now);
                    if (committed.Count > 0)
                    {
                        MessageBox.Show(window, string.Join(Environment.NewLine, committed), "Break seal", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }

                    window.DialogResult = true;
                });
        };

        stages.Show(0);
        host.Content = stack;
        if (window.ShowDialog() != true || prepared is null)
            return;

        SaveProject();
        ShowSaved("Seal broken", "Reopened " + JourneyPlanner.WaitingTitles(_workspace.Journeys, AnswersOnScreen(), reopens) + ". The break is in the seal log.");
        RefitKeepingCurrent();
        ShowStep(_stepIndex);
    }

    /// <summary>
    /// Who can operate and who can witness. Under the charter's quorum: the roster's Operators, and its Witnesses,
    /// Auditors and Security officers. Otherwise anyone on the roster.
    /// </summary>
    private static (List<string> Operators, List<string> Witnesses) SignerChoices(LabProject project, bool quorumOn)
    {
        var names = project.Participants.Select(person => person.Name).ToList();
        if (!quorumOn)
            return (names, names);
        return (
            project.Participants.Where(person => person.Role == LabCeremony.RoleOperator).Select(person => person.Name).ToList(),
            project.Participants.Where(person => LabQuorum.IsIndependent(person.Role)).Select(person => person.Name).ToList());
    }

    /// <summary>A name picker: a fixed list under the charter's quorum, otherwise a list that also takes a typed name.</summary>
    private static ComboBox SignerBox(List<string> names, string suggested, bool quorumOn, string id)
    {
        var box = new ComboBox { IsEditable = !quorumOn, ItemsSource = names, Margin = new Thickness(0, 2, 8, 0) };
        if (quorumOn)
            box.SelectedItem = names.FirstOrDefault(name => string.Equals(name, suggested, StringComparison.OrdinalIgnoreCase)) ?? names.FirstOrDefault();
        else
            box.Text = suggested;
        AutomationProperties.SetAutomationId(box, id);
        return box;
    }

    /// <summary>The witness's role, as the roster gives it.</summary>
    private static string WitnessRoleOf(LabProject project, string? name) =>
        LabQuorum.Person(project, name)?.Role is { } role && LabRatification.WitnessRoles.Any(item => item.Id == role) ? role : LabCeremony.RoleWitness;

    /// <summary>"Bob witnesses as a Witness on the charter", kept up to date as the witness changes.</summary>
    private TextBlock RoleLine(LabProject project, ComboBox witness, string id)
    {
        var line = new TextBlock { FontSize = 12, Foreground = (Brush)FindResource("Muted"), Margin = new Thickness(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetAutomationId(line, id);
        void Update()
        {
            var name = witness.SelectedItem as string ?? witness.Text;
            line.Text = LabQuorum.Person(project, name) is { } person
                ? person.Name + " witnesses as " + (person.Role == LabCeremony.RoleAuditor ? "an " : "a ") + LabCeremony.RoleLabel(person.Role) + ", the role the charter gives them."
                : "";
        }

        witness.SelectionChanged += (_, _) => Dispatcher.BeginInvoke(Update);
        witness.LostFocus += (_, _) => Update();
        Update();
        return line;
    }

    /// <summary>
    /// One tick per participant, with their role, and a count against the charter's quorum. The operator and the
    /// witness are always ticked. Read returns everyone ticked.
    /// </summary>
    private (StackPanel Panel, Func<List<string>> Read) PresenceList(LabProject project, ComboBox op, ComboBox wit, IEnumerable<string> ticked, string idPrefix, string heading)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        panel.Children.Add(new TextBlock { Text = heading, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) });
        var on = ticked.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var boxes = new List<CheckBox>();
        var grid = new UniformGrid { Columns = 2, Margin = new Thickness(6, 0, 0, 2) };
        var count = new TextBlock { FontSize = 12, Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetAutomationId(count, idPrefix + "Count");
        var needed = LabQuorum.Needed(project);
        string Chosen(ComboBox box) => box.SelectedItem as string ?? box.Text;
        var refreshing = false;
        void Refresh()
        {
            if (refreshing)
                return;
            refreshing = true;
            foreach (var box in boxes)
            {
                var fixedName = string.Equals((string)box.Tag, Chosen(op), StringComparison.OrdinalIgnoreCase)
                    || string.Equals((string)box.Tag, Chosen(wit), StringComparison.OrdinalIgnoreCase);
                if (fixedName)
                    box.IsChecked = true;
                box.IsEnabled = !fixedName;
            }

            var here = boxes.Count(box => box.IsChecked == true);
            count.Text = here + " of " + boxes.Count + " ticked \u00B7 the charter needs " + needed + (here >= needed ? " \u2713" : "");
            count.Foreground = here >= needed ? SealInk : BrokenInk;
            refreshing = false;
        }

        foreach (var person in project.Participants)
        {
            var box = new CheckBox
            {
                Content = person.Name + " (" + LabCeremony.RoleLabel(person.Role) + ")",
                Tag = person.Name,
                IsChecked = on.Contains(person.Name),
                Margin = new Thickness(0, 2, 8, 2)
            };
            AutomationProperties.SetAutomationId(box, idPrefix + person.Name);
            // Checked and Unchecked, not Click: a keyboard or screen reader toggle updates the count too.
            box.Checked += (_, _) => Refresh();
            box.Unchecked += (_, _) => Refresh();
            boxes.Add(box);
            grid.Children.Add(box);
        }

        panel.Children.Add(grid);
        panel.Children.Add(count);
        op.SelectionChanged += (_, _) => Dispatcher.BeginInvoke(Refresh);
        wit.SelectionChanged += (_, _) => Dispatcher.BeginInvoke(Refresh);
        Refresh();
        return (panel, () => boxes.Where(box => box.IsChecked == true).Select(box => (string)box.Tag).ToList());
    }

    private string SignerRole(StepSeal entry, string name, CeremonyPerson? person)
    {
        if (entry.Kind == LabSeals.KindSeal && entry.ModuleId is not (LabSeals.Charter or LabSeals.Closeout))
        {
            var isOp = string.Equals(name, entry.OperatorName, StringComparison.OrdinalIgnoreCase);
            var isWit = string.Equals(name, entry.WitnessName, StringComparison.OrdinalIgnoreCase);
            if (isOp && isWit)
                return "operator and witness (solo lab drill)";
            if (isOp)
                return "operator";
            if (isWit)
                return LabCeremony.RoleLabel(entry.WitnessRole).ToLowerInvariant();
        }

        return person is null ? "participant" : LabCeremony.RoleLabel(person.Role).ToLowerInvariant();
    }

    private Window DialogWindow(string title, string automationId, double width)
    {
        var window = new Window
        {
            Title = title,
            Owner = this,
            Width = width,
            MaxHeight = SystemParameters.WorkArea.Height - 40,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Background = Brushes.White
        };
        AutomationProperties.SetAutomationId(window, automationId);
        return window;
    }

    private static DockPanel DialogHeader(FrameworkElement stamp, string heading, string title)
    {
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        stamp.Margin = new Thickness(0, 0, 14, 0);
        DockPanel.SetDock(stamp, Dock.Left);
        head.Children.Add(stamp);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = heading, FontSize = 19, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        words.Children.Add(new TextBlock { Text = title, FontSize = 13, Foreground = Freeze("#475569"), TextWrapping = TextWrapping.Wrap });
        head.Children.Add(words);
        return head;
    }

    /// <summary>The round stamp of a seal: a ring with the seal glyph.</summary>
    private static Grid SealStamp(Brush ink, double size)
    {
        var stamp = new Grid { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Top };
        stamp.Children.Add(new System.Windows.Shapes.Ellipse { Stroke = ink, StrokeThickness = 2.5, Fill = Brushes.White });
        stamp.Children.Add(new System.Windows.Shapes.Ellipse { Stroke = ink, StrokeThickness = 1, Margin = new Thickness(4), StrokeDashArray = [2, 2] });
        stamp.Children.Add(new TextBlock { Text = SealGlyph, FontFamily = IconFont, FontSize = size * 0.42, Foreground = ink, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        return stamp;
    }

    private static Grid BrokenStamp(double size)
    {
        var stamp = new Grid { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Top };
        stamp.Children.Add(new System.Windows.Shapes.Ellipse { Stroke = BrokenInk, StrokeThickness = 2.5, Fill = BrokenFill, StrokeDashArray = [5, 2] });
        stamp.Children.Add(new TextBlock { Text = BrokenGlyph, FontFamily = IconFont, FontSize = size * 0.42, Foreground = BrokenInk, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        return stamp;
    }

    /// <summary>The three stages across the top of a dialog. Show(i) highlights stage i; -1 dims them all.</summary>
    private (UIElement Strip, Action<int> Show) StageStrip(IReadOnlyList<string> names)
    {
        var strip = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
        var pills = new List<(Border Pill, TextBlock Text)>();
        for (var i = 0; i < names.Count; i++)
        {
            if (i > 0)
                strip.Children.Add(new TextBlock { Text = "\u203A", Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("Muted") });
            var text = new TextBlock { Text = (i + 1) + "  " + names[i], FontSize = 12 };
            var pill = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 3, 10, 3), Child = text };
            pills.Add((pill, text));
            strip.Children.Add(pill);
        }

        void Show(int current)
        {
            for (var i = 0; i < pills.Count; i++)
            {
                var (pill, text) = pills[i];
                var done = current >= 0 && i < current;
                var now = i == current;
                pill.Background = now ? SealInk : done ? SealFill : Freeze("#F1F5F9");
                text.Foreground = now ? Brushes.White : done ? SealInk : (Brush)FindResource("Muted");
                text.FontWeight = now ? FontWeights.SemiBold : FontWeights.Normal;
                text.Text = (done ? "\u2713" : (i + 1).ToString(CultureInfo.InvariantCulture)) + "  " + names[i];
            }
        }

        return (strip, Show);
    }

    private static UIElement HashLine(string label, string value)
    {
        var line = new DockPanel { Margin = new Thickness(0, 3, 0, 0) };
        var name = new TextBlock { Text = label, Width = 64, FontSize = 11.5, Foreground = Freeze("#475569") };
        DockPanel.SetDock(name, Dock.Left);
        line.Children.Add(name);
        line.Children.Add(new TextBlock { Text = value, FontFamily = new FontFamily("Consolas"), FontSize = 11.5, TextWrapping = TextWrapping.Wrap });
        return line;
    }

    /// <summary>A hash in groups of eight, so people can read it aloud and compare it.</summary>
    private static string Spaced(string sha256) =>
        string.Join(" ", Enumerable.Range(0, (sha256.Length + 7) / 8).Select(i => sha256.Substring(i * 8, Math.Min(8, sha256.Length - i * 8))));

    private TextBlock DialogError(string automationId)
    {
        var error = new TextBlock { Style = (Style)FindResource("ErrorText"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) };
        AutomationProperties.SetAutomationId(error, automationId);
        return error;
    }

    private static StackPanel ButtonRow(params Button[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        foreach (var button in buttons)
            row.Children.Add(button);
        return row;
    }

    private static StackPanel IconLabel(string glyph, string text) => new()
    {
        Orientation = Orientation.Horizontal,
        Children =
        {
            new TextBlock { Text = glyph, FontFamily = IconFont, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) },
            new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center }
        }
    };
}
