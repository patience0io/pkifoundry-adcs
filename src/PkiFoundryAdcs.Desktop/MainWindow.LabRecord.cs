using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using PkiFoundryAdcs.Domain;
using Microsoft.Win32;

namespace PkiFoundryAdcs.Desktop;

public partial class MainWindow
{
    /// <summary>A step whose ceremony sheet the operator opened, when the lab did not turn ceremonies on.</summary>
    private string? _ceremonyOpen;

    /// <summary>A step whose optional witness ratification card the operator opened when ratification is not required.</summary>
    private string? _ratificationOpen;

    /// <summary>True while the operator is expanding/editing the reusable Ceremony &amp; Build Participants roster.</summary>
    private bool _editingParticipants;

    /// <summary>The ceremony preset picked while editing the roster; saving the roster applies it to the charter.</summary>
    private string? _rosterPreset;

    private void AddStepRatification(PlannedModule planned)
    {
        if (_project is null || planned.Module.Work is not ("record" or "script")
            || planned.Availability == ModuleAvailability.Waiting
            || !LabRatification.AppliesToStep(planned.Module.Id))
            return;

        var required = LabRatification.IsRequired(_project) || CeremonyCovers(planned.Module.Id);
        var current = LabRatification.Current(_project, planned.Module.Id);
        // In a ceremony the roster belongs to the charter, the sealed banner says who witnessed the step, and the
        // witness is named in the Witness and seal dialog that the card at the bottom of the step opens.
        // A key-steps ceremony asks nothing of the other steps.
        if (CeremonyOn)
            return;
        var showParticipants = (required || _project.Participants.Count > 0 || _editingParticipants);
        if (showParticipants && planned.Availability != ModuleAvailability.Recorded)
            JourneyHost.Children.Add(ParticipantsRosterCard());

        var latest = JourneyPlanner.LatestProgress(_project, planned.Module.Id);
        if (planned.Availability == ModuleAvailability.Recorded)
        {
            var recorded = latest?.Ratification ?? LabRatification.Current(_project, planned.Module.Id);
            if (recorded is null)
                return;
            var banner = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xE6, 0xF1, 0xF0)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x99, 0xC5, 0xC3)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 0, 0, 8),
                Child = new TextBlock
                {
                    Text = "\u2713 " + LabRatification.Describe(recorded),
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 12,
                    Foreground = TealInk
                }
            };
            AutomationProperties.SetAutomationId(banner, "StepRatificationSaved");
            JourneyHost.Children.Add(banner);
            return;
        }

        if (!required && current is null && _ratificationOpen != planned.Module.Id)
        {
            var add = new Button
            {
                Content = "Add witness ratification (optional)",
                Style = Chip("ChipButtonMuted"),
                Margin = new Thickness(0, 0, 0, 8),
                HorizontalAlignment = HorizontalAlignment.Left,
                ToolTip = "Optional. Record an independent witness who observed and ratified this build step. Foundry records what you type and does not verify identities."
            };
            AutomationProperties.SetAutomationId(add, "RatificationAdd");
            add.Click += (_, _) =>
            {
                _ratificationOpen = planned.Module.Id;
                ShowStep(_stepIndex);
            };
            JourneyHost.Children.Add(add);
            return;
        }

        JourneyHost.Children.Add(StepRatificationCard(planned.Module.Id, planned.Module.Title, required, current));
    }

    /// <summary>
    /// Step 0 reusable participant roster for witnessed step ratification and key ceremonies.
    /// Collapses automatically once at least one participant is saved so every step stays compact.
    /// </summary>
    private Border ParticipantsRosterCard()
    {
        var saved = _project?.Participants ?? [];
        var hasRoster = saved.Count > 0;
        var soloEnabled = _project?.AllowSoloRatificationDrill == true;

        if (hasRoster && !_editingParticipants)
        {
            var summaryHeader = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            summaryHeader.Children.Add(new TextBlock
            {
                Text = "\u2713 0. Ceremony & build participants",
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = TealInk,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            });
            var namesSummary = string.Join(" · ", saved.Select(p => p.Name + " (" + LabCeremony.RoleLabel(p.Role) + ")"));
            summaryHeader.Children.Add(new TextBlock
            {
                Text = namesSummary + (soloEnabled ? " · Solo lab drill enabled" : ""),
                FontSize = 12,
                Foreground = (Brush)FindResource("Muted"),
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            });
            var body = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            body.Children.Add(new TextBlock
            {
                Text = "These participants pre-fill every step's Witnessed step ratification dropdowns and Key Ceremony sheets.",
                Foreground = (Brush)FindResource("Muted"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 6)
            });
            var editBtn = new Button
            {
                Content = "Edit participants",
                Style = Chip("ChipButtonAccent"),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            AutomationProperties.SetAutomationId(editBtn, "ParticipantsEdit");
            editBtn.Click += (_, _) =>
            {
                _editingParticipants = true;
                ShowStep(_stepIndex);
            };
            body.Children.Add(editBtn);
            var collapsed = new Expander { Header = summaryHeader, Content = body, IsExpanded = false };
            AutomationProperties.SetAutomationId(collapsed, "ParticipantsCollapse");
            return GuideCard(collapsed, "ParticipantsCard");
        }

        var stack = new StackPanel();
        var header = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 4) };
        header.Children.Add(new TextBlock
        {
            Text = "Ceremony and build participants",
            FontWeight = FontWeights.SemiBold,
            FontSize = 14,
            VerticalAlignment = VerticalAlignment.Center
        });
        header.Children.Add(Pill("Set once, reused everywhere", StepBadge, TealInk));
        stack.Children.Add(header);
        stack.Children.Add(new TextBlock
        {
            Text = "Add the Operator, Independent Witness, Auditor, or Custodians once here. Every build step's ratification card and Key Ceremony sheet will pre-select them automatically. Never enter passwords or secrets.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)FindResource("Muted"),
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 8)
        });

        var rowsHost = new StackPanel();
        var readers = new List<Func<CeremonyPerson>>();
        void AddParticipantRow(CeremonyPerson? person)
        {
            var rowPanel = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC)),
                BorderBrush = (Brush)FindResource("Line"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(0, 0, 0, 6)
            };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.6, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var nameBox = new TextBox { Text = person?.Name ?? "", MaxLength = 100, Margin = new Thickness(0, 2, 8, 0) };
            var roleBox = new ComboBox
            {
                ItemsSource = LabCeremony.Roles.Select(r => new KeyValuePair<string, string>(r, LabCeremony.RoleLabel(r))).ToList(),
                DisplayMemberPath = "Value",
                SelectedValuePath = "Key",
                SelectedValue = person?.Role is { Length: > 0 } r && LabCeremony.Roles.Contains(r) ? r : LabCeremony.RoleWitness,
                Margin = new Thickness(0, 2, 8, 0)
            };
            var affBox = new TextBox { Text = person?.Affiliation ?? "", MaxLength = 100, Margin = new Thickness(0, 2, 8, 0) };
            var nameWrap = LabeledControl("Name", nameBox);
            var roleWrap = LabeledControl(CeremonyOn ? "Role in the ceremony" : "Default role", roleBox);
            var affWrap = LabeledControl("Team / affiliation (optional)", affBox);
            Grid.SetColumn(nameWrap, 0);
            Grid.SetColumn(roleWrap, 1);
            Grid.SetColumn(affWrap, 2);
            grid.Children.Add(nameWrap);
            grid.Children.Add(roleWrap);
            grid.Children.Add(affWrap);

            Func<CeremonyPerson> reader = () => new CeremonyPerson
            {
                Name = nameBox.Text,
                Role = roleBox.SelectedValue as string ?? LabCeremony.RoleWitness,
                Affiliation = affBox.Text
            };
            AutomationProperties.SetAutomationId(nameBox, "ParticipantName-" + rowsHost.Children.Count);
            AutomationProperties.SetAutomationId(roleBox, "ParticipantRole-" + rowsHost.Children.Count);
            var remove = new Button
            {
                Content = "Remove",
                Style = Chip("ChipButtonMuted"),
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0)
            };
            remove.Click += (_, _) =>
            {
                readers.Remove(reader);
                rowsHost.Children.Remove(rowPanel);
            };
            Grid.SetColumn(remove, 3);
            grid.Children.Add(remove);
            rowPanel.Child = grid;
            readers.Add(reader);
            rowsHost.Children.Add(rowPanel);
        }

        // A witnessed ceremony starts from a preset roster: the roles to fill, and the charter's quorum.
        if (CeremonyOn && !LabSeals.IsSealed(_project!, LabSeals.Charter))
        {
            var presets = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            presets.Children.Add(new TextBlock { Text = "Start from a preset:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 4), FontSize = 12 });
            var presetNote = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = TealInk, Margin = new Thickness(0, 0, 0, 6) };
            AutomationProperties.SetAutomationId(presetNote, "ParticipantsPresetNote");
            foreach (var preset in LabQuorum.Presets)
            {
                var chip = new Button { Content = preset.Label, Style = Chip("ChipButtonMuted"), ToolTip = preset.Summary };
                AutomationProperties.SetAutomationId(chip, "ParticipantsPreset-" + preset.Id);
                chip.Click += (_, _) =>
                {
                    // Names already typed stay, in order; each row takes the preset's role.
                    var typed = readers.Select(read => read()).ToList();
                    readers.Clear();
                    rowsHost.Children.Clear();
                    for (var index = 0; index < Math.Max(preset.Roles.Count, typed.Count); index++)
                    {
                        var person = index < typed.Count ? typed[index] : new CeremonyPerson { Name = "", Role = preset.Roles[index] };
                        if (index < preset.Roles.Count)
                            person.Role = preset.Roles[index];
                        AddParticipantRow(person);
                    }

                    _rosterPreset = preset.Id;
                    presetNote.Text = preset.Label + ": " + preset.Summary + " Type each person's name, then save: the charter's quorum is set to " + preset.Quorum + ".";
                };
                presets.Children.Add(chip);
            }

            stack.Children.Add(presets);
            stack.Children.Add(presetNote);
        }

        if (saved.Count > 0)
        {
            foreach (var p in saved)
                AddParticipantRow(p);
        }
        else
        {
            AddParticipantRow(new CeremonyPerson { Name = "", Role = LabCeremony.RoleOperator });
            AddParticipantRow(new CeremonyPerson { Name = "", Role = LabCeremony.RoleWitness });
        }

        stack.Children.Add(rowsHost);

        var soloBox = new CheckBox
        {
            IsChecked = soloEnabled,
            Content = new TextBlock
            {
                Text = "Solo lab drill (lab learning only): allow one person to practice both Operator and Witness roles. Every solo ratification is clearly labeled [Solo lab drill — no separation of duties] in reports.",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12
            },
            Margin = new Thickness(0, 4, 0, 8)
        };
        AutomationProperties.SetAutomationId(soloBox, "ParticipantsSoloDrill");
        stack.Children.Add(soloBox);

        var errText = new TextBlock { Style = (Style)FindResource("ErrorText"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
        stack.Children.Add(errText);

        var actions = new WrapPanel();
        var addBtn = new Button { Content = "+ Add participant", Style = Chip("ChipButtonMuted") };
        AutomationProperties.SetAutomationId(addBtn, "ParticipantsAddRow");
        addBtn.Click += (_, _) => AddParticipantRow(null);
        var saveBtn = new Button { Content = "Save participants", Style = Chip("ChipButtonPrimary") };
        AutomationProperties.SetAutomationId(saveBtn, "ParticipantsSave");
        saveBtn.Click += (_, _) =>
        {
            if (_project is null)
                return;
            var errors = LabRatification.SaveParticipants(_project, readers.Select(r => r()), soloBox.IsChecked == true, DateTimeOffset.Now);
            if (errors.Count > 0)
            {
                errText.Text = string.Join(Environment.NewLine, errors);
                return;
            }

            errText.Text = "";
            _editingParticipants = false;
            if (CeremonyOn && _rosterPreset is { } presetId)
                LabQuorum.ApplyPreset(_project, presetId, DateTimeOffset.Now);
            _rosterPreset = null;
            SaveProject();
            ShowSaved("Saved participants", "Ratification cards and ceremony sheets now pre-fill from this roster.");
            ShowStep(_stepIndex);
        };
        actions.Children.Add(addBtn);
        actions.Children.Add(saveBtn);
        if (hasRoster)
        {
            var cancelBtn = new Button { Content = "Cancel", Style = Chip("ChipButtonMuted") };
            cancelBtn.Click += (_, _) =>
            {
                _editingParticipants = false;
                _rosterPreset = null;
                ShowStep(_stepIndex);
            };
            actions.Children.Add(cancelBtn);
        }
        stack.Children.Add(actions);
        return GuideCard(stack, "ParticipantsCard");
    }

    private Border StepRatificationCard(string moduleId, string stepTitle, bool required, StepRatification? current)
    {
        // A witnessed ceremony seals through the Witness and seal dialog instead (MainWindow.SealDialog.cs).
        var stack = new StackPanel();
        var header = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 4) };
        header.Children.Add(new TextBlock
        {
            Text = "Witnessed step ratification",
            FontWeight = FontWeights.SemiBold,
            FontSize = 14,
            VerticalAlignment = VerticalAlignment.Center
        });
        if (current is not null)
            header.Children.Add(Pill("Ratified \u2713", StepBadge, TealInk));
        else if (required)
            header.Children.Add(Pill("Witness required", new SolidColorBrush(Color.FromRgb(0xFF, 0xF4, 0xD6)), new SolidColorBrush(Color.FromRgb(0x92, 0x40, 0x0E))));
        else
            header.Children.Add(Pill("Optional", StepBadge, (Brush)FindResource("Muted")));
        stack.Children.Add(header);

        if (current is not null)
        {
            stack.Children.Add(new TextBlock
            {
                Text = LabRatification.Describe(current) + ". Ready to record this step.",
                TextWrapping = TextWrapping.Wrap,
                Foreground = TealInk,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 2, 0, 6)
            });
            var revoke = new Button
            {
                Content = "Revoke / re-ratify",
                Style = Chip("ChipButtonMuted"),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            AutomationProperties.SetAutomationId(revoke, "RatificationRevoke");
            revoke.Click += (_, _) =>
            {
                if (_project is null)
                    return;
                LabRatification.Revoke(_project, moduleId, DateTimeOffset.Now);
                SaveProject();
                ShowStep(_stepIndex);
            };
            stack.Children.Add(revoke);
            return GuideCard(stack, "StepRatificationCard");
        }

        var reason = LabRatification.RequirementReason(_project)
            ?? "Optional witness sign-off for \"" + stepTitle + "\". Operator and witness must be different people. Foundry records what you type and never stores secrets.";
        stack.Children.Add(new TextBlock
        {
            Text = reason,
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)FindResource("Muted"),
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 8)
        });

        var (suggestedOp, suggestedWit, suggestedRole) = _project is not null
            ? LabRatification.SuggestedSigners(_project)
            : ("", "", LabCeremony.RoleWitness);
        var rosterNames = (_project?.Participants ?? [])
            .Select(p => p.Name.Trim())
            .Where(n => n.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var errText = new TextBlock { Style = (Style)FindResource("ErrorText"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
        AutomationProperties.SetAutomationId(errText, "RatificationError");

        var row = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, 0, 6) };
        Func<string> readOp;
        Func<string> readWit;
        if (rosterNames.Count > 0)
        {
            var opCombo = new ComboBox { IsEditable = true, ItemsSource = rosterNames, Text = suggestedOp, Margin = new Thickness(0, 2, 8, 0) };
            AutomationProperties.SetAutomationId(opCombo, "RatificationOperator");
            var witCombo = new ComboBox { IsEditable = true, ItemsSource = rosterNames, Text = suggestedWit, Margin = new Thickness(0, 2, 8, 0) };
            AutomationProperties.SetAutomationId(witCombo, "RatificationWitness");
            opCombo.SelectionChanged += (_, _) => errText.Text = "";
            witCombo.SelectionChanged += (_, _) => errText.Text = "";
            opCombo.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => errText.Text = ""));
            witCombo.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => errText.Text = ""));
            row.Children.Add(LabeledControl("Operator", opCombo));
            row.Children.Add(LabeledControl("Independent witness", witCombo));
            readOp = () => opCombo.Text;
            readWit = () => witCombo.Text;
        }
        else
        {
            var opBox = new TextBox { Text = suggestedOp, MaxLength = 100, Margin = new Thickness(0, 2, 8, 0) };
            AutomationProperties.SetAutomationId(opBox, "RatificationOperator");
            var witBox = new TextBox { Text = suggestedWit, MaxLength = 100, Margin = new Thickness(0, 2, 8, 0) };
            AutomationProperties.SetAutomationId(witBox, "RatificationWitness");
            opBox.TextChanged += (_, _) => errText.Text = "";
            witBox.TextChanged += (_, _) => errText.Text = "";
            row.Children.Add(LabeledControl("Operator name", opBox));
            row.Children.Add(LabeledControl("Independent witness name", witBox));
            readOp = () => opBox.Text;
            readWit = () => witBox.Text;
        }

        var roleBox = new ComboBox
        {
            ItemsSource = LabRatification.WitnessRoles.Select(r => new KeyValuePair<string, string>(r.Id, r.Label)).ToList(),
            DisplayMemberPath = "Value",
            SelectedValuePath = "Key",
            SelectedValue = suggestedRole,
            Margin = new Thickness(0, 2, 0, 0)
        };
        roleBox.SelectionChanged += (_, _) => errText.Text = "";
        AutomationProperties.SetAutomationId(roleBox, "RatificationRole");
        row.Children.Add(LabeledControl("Witness role", roleBox));
        stack.Children.Add(row);

        var noteBox = new TextBox { MaxLength = 300, Margin = new Thickness(0, 2, 0, 6) };
        AutomationProperties.SetAutomationId(noteBox, "RatificationNote");
        stack.Children.Add(LabeledControl("Verification note (optional, e.g., script hash or check result observed)", noteBox));

        var attestBox = new CheckBox
        {
            Content = new TextBlock
            {
                Text = _project?.AllowSoloRatificationDrill == true
                    ? "I observed \"" + stepTitle + "\" and ratify that it is complete and ready to record (solo lab drill mode)."
                    : "The independent witness observed \"" + stepTitle + "\" and ratifies that it is complete and ready to record.",
                TextWrapping = TextWrapping.Wrap
            },
            Margin = new Thickness(0, 2, 0, 6)
        };
        attestBox.Checked += (_, _) => errText.Text = "";
        AutomationProperties.SetAutomationId(attestBox, "RatificationAttest");
        stack.Children.Add(attestBox);

        stack.Children.Add(errText);

        var ratifyActions = new WrapPanel();
        var ratifyBtn = new Button
        {
            Content = "Ratify step",
            Style = Chip("ChipButtonPrimary"),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        AutomationProperties.SetAutomationId(ratifyBtn, "RatificationSave");
        ratifyBtn.Click += (_, _) =>
        {
            if (_project is null)
                return;
            var errors = LabRatification.Ratify(
                _project,
                moduleId,
                readOp(),
                readWit(),
                roleBox.SelectedValue as string,
                attestBox.IsChecked == true,
                noteBox.Text,
                DateTimeOffset.Now);
            if (errors.Count > 0)
            {
                errText.Text = string.Join(Environment.NewLine, errors);
                return;
            }

            errText.Text = "";
            JourneyError.Text = "";
            SaveProject();
            ShowSaved("Step ratified", "Witnessed ratification saved. You can now record this step and continue.");
            ShowStep(_stepIndex);
        };
        ratifyActions.Children.Add(ratifyBtn);
        if (!(_project?.Participants.Count > 0) || !_editingParticipants)
        {
            var manageBtn = new Button
            {
                Content = "Manage participants",
                Style = Chip("ChipButtonMuted")
            };
            manageBtn.Click += (_, _) =>
            {
                _editingParticipants = true;
                ShowStep(_stepIndex);
            };
            ratifyActions.Children.Add(manageBtn);
        }

        stack.Children.Add(ratifyActions);

        return GuideCard(stack, "StepRatificationCard");
    }

    private void AddCeremony(PlannedModule planned)
    {
        if (_project is null)
            return;
        var kind = LabCeremony.KindFor(planned.Module.Id);
        if (kind is null)
            return;

        var isLocked = planned.Availability is ModuleAvailability.Waiting or ModuleAvailability.InPlace;
        var existing = LabCeremony.For(_project, planned.Module.Id);
        var open = LabDesigner.Has(LabDesigner.KeyCeremony, _project) || existing is not null || _ceremonyOpen == planned.Module.Id || isLocked;
        if (!open)
        {
            var add = new Button
            {
                Content = "Add a ceremony record",
                Style = Chip("ChipButtonMuted"),
                Margin = new Thickness(0, 0, 0, 8),
                HorizontalAlignment = HorizontalAlignment.Left,
                ToolTip = "Optional. Record participants, protection mode, sealed envelopes, custody transfers, and recovery exercises. Foundry does not watch the ceremony."
            };
            AutomationProperties.SetAutomationId(add, "CeremonyAdd");
            add.Click += (_, _) =>
            {
                _ceremonyOpen = planned.Module.Id;
                ShowStep(_stepIndex);
            };
            JourneyHost.Children.Add(add);
            return;
        }

        JourneyHost.Children.Add(CeremonyCard(planned.Module.Id, kind, existing, readOnly: isLocked));
    }

    private Border CeremonyCard(string moduleId, string kind, Ceremony? existing, bool readOnly = false)
    {
        var design = _project is null ? new Dictionary<string, string>() : DesignAnswers.Latest(_project.Answers);
        var initialMode = existing?.ProtectionMode is { Length: > 0 } savedMode
            ? savedMode
            : _project is not null ? LabCeremony.DesignMode(_project) : LabCeremony.ModeWitnessed;
        var initialMechanism = existing?.Mechanism is { Length: > 0 } savedMech
            ? savedMech
            : LabCeremony.ModeInfo(initialMode).DefaultMechanism;

        var stack = new StackPanel();
        var title = new TextBlock
        {
            Text = LabCeremony.Title(kind),
            FontWeight = FontWeights.SemiBold,
            FontSize = 14
        };
        AutomationProperties.SetAutomationId(title, "CeremonySheet");
        stack.Children.Add(title);
        stack.Children.Add(new TextBlock
        {
            Text = "What you record here is operator-attested. Foundry does not fetch the transcript from the CA, and a completed sheet does not mean the commands were watched.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)FindResource("Muted"),
            Margin = new Thickness(0, 4, 0, 4)
        });
        stack.Children.Add(new TextBlock
        {
            Text = LabCeremony.NoSecretsNotice,
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.FromRgb(0x7C, 0x4A, 0x03)),
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 8)
        });

        // <CA> key protection visual cards (consistent with Foundation -> Software vs. Hardware Key Protection)
        var caHierarchyNum = LabCa.Hierarchy(moduleId);
        var caHierarchy = LabHierarchies.ByNumber(design, caHierarchyNum > 0 ? caHierarchyNum : 1);
        var allHierarchies = LabHierarchies.All(design);
        var caRoleLabel = kind switch
        {
            LabCeremony.RootKey => "Root CA",
            LabCeremony.IssuingSign => "Issuing CA",
            LabCeremony.CrlSign => "Offline Root CA",
            _ => "CA"
        };
        var caHeadingSuffix = allHierarchies.Count > 1 && caHierarchy is not null
            ? $" ({caHierarchy.FamilyTitle})"
            : "";
        var assigned = (LabCaChoices.HasProviders(design) || _project != null && CaPreflight.Applies(_project)) && caHierarchy != null
            ? HardenedLab.ProviderFor(design, _project?.Hardened?.Design, new(caHierarchy.Family, kind == LabCeremony.IssuingSign ? CaTier.Issuing : CaTier.Root),
                caHierarchy.KeyAlgorithm) : null;
        var labKsp = assigned != null ? LabCaChoices.Mode(assigned) : LabKeyStorage.CanonicalMode(LabKeyStorage.Choice(design));
        var isMlDsaCa = caHierarchy is { IsMlDsa: true };
        var effectiveCaKsp = isMlDsaCa && labKsp == LabKeyStorage.QuasiHardware
            ? LabKeyStorage.Software
            : labKsp;

        var kspHeaderRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 4) };
        kspHeaderRow.Children.Add(new TextBlock
        {
            Text = $"{caRoleLabel} key protection{caHeadingSuffix}",
            Foreground = Brushes.Gray,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        });
        if (isMlDsaCa && labKsp == LabKeyStorage.QuasiHardware)
        {
            kspHeaderRow.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xF4, 0xD6)),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(8, 1.5, 8, 1.5),
                Child = new TextBlock
                {
                    Text = "ML-DSA stays on Software KSP (Windows TPM/PIV support RSA & ECDSA only)",
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x92, 0x40, 0x0E))
                }
            });
        }
        else if ((assigned?.Name ?? (labKsp == LabKeyStorage.Custom ? LabKeyStorage.Name(design) : null)) is { Length: > 0 } customProvider)
        {
            kspHeaderRow.Children.Add(new Border
            {
                Background = StepBadge,
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(8, 1.5, 8, 1.5),
                Child = new TextBlock
                {
                    Text = (assigned?.Api.ToUpperInvariant() ?? "HSM KSP") + " · " + customProvider,
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = TealInk
                }
            });
        }
        stack.Children.Add(kspHeaderRow);
        stack.Children.Add(BuildAuthorKeyCommentaryCard(defaultExpanded: false, automationId: "CeremonyAuthorKeyCommentary"));
        var (kspCardsHost, _) = BuildKeyProtectionModeCards(effectiveCaKsp, selectedKsp =>
        {
            if (_project is null || readOnly)
                return;
            var now = DateTimeOffset.Now;
            _project.Answers.Add(new Answer
            {
                QuestionId = LabKeyStorage.Question,
                Value = selectedKsp,
                Provenance = "human",
                AnsweredAt = now
            });
            _project.UpdatedAt = now;
            SaveProject();
            ShowStep(_stepIndex);
        }, compact: true, readOnly: readOnly || assigned != null);
        stack.Children.Add(kspCardsHost);

        // Protection mode visual selector cards (with Simplicity vs Security strength, participants & hardware badges)
        var modeBox = new ComboBox { Visibility = Visibility.Collapsed, DisplayMemberPath = "Title", SelectedValuePath = "Id", ItemsSource = LabCeremony.Modes };
        modeBox.SelectedValue = initialMode;
        AutomationProperties.SetAutomationId(modeBox, "CeremonyMode");
        stack.Children.Add(modeBox);

        stack.Children.Add(new TextBlock { Text = "Ceremony protection style", Foreground = Brushes.Gray, FontSize = 12, Margin = new Thickness(0, 0, 0, 4) });
        var (modeCardsHost, syncModeCards) = BuildCeremonyModeCards(initialMode, selectedId =>
        {
            modeBox.SelectedValue = selectedId;
        }, readOnly: readOnly);
        stack.Children.Add(modeCardsHost);
        modeBox.SelectionChanged += (_, _) => syncModeCards(modeBox.SelectedValue as string ?? LabCeremony.ModeWitnessed);

        var mechanismBox = new ComboBox { Margin = new Thickness(0, 2, 0, 6), DisplayMemberPath = "Title", SelectedValuePath = "Id", ItemsSource = LabCeremony.Mechanisms };
        mechanismBox.SelectedValue = initialMechanism;
        AutomationProperties.SetAutomationId(mechanismBox, "CeremonyMechanism");
        stack.Children.Add(LabeledControl("Enforcement mechanism", mechanismBox));

        var quorumRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        var quorumMBox = new TextBox
        {
            Text = (existing?.QuorumRequired ?? 2).ToString(CultureInfo.InvariantCulture),
            Width = 56,
            Margin = new Thickness(0, 2, 12, 0)
        };
        AutomationProperties.SetAutomationId(quorumMBox, "CeremonyQuorumM");
        var quorumMPanel = LabeledControl("Threshold M", quorumMBox);
        var quorumNBox = new TextBox
        {
            Text = (existing?.QuorumTotal ?? (initialMode == LabCeremony.ModeQuorum ? 3 : 2)).ToString(CultureInfo.InvariantCulture),
            Width = 56,
            Margin = new Thickness(0, 2, 12, 0)
        };
        AutomationProperties.SetAutomationId(quorumNBox, "CeremonyQuorumN");
        var quorumNPanel = LabeledControl("Total shares / components N", quorumNBox);
        quorumRow.Children.Add(quorumMPanel);
        quorumRow.Children.Add(quorumNPanel);
        stack.Children.Add(quorumRow);

        var realityPanel = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        AutomationProperties.SetAutomationId(realityPanel, "CeremonyModeReality");
        stack.Children.Add(realityPanel);

        // Collapsible educational guide distinguishing the 5 key protection concepts
        var guideStack = new StackPanel { Margin = new Thickness(0, 6, 0, 4) };
        foreach (var item in LabCeremony.ConceptComparisons)
        {
            var row = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC)),
                BorderBrush = (Brush)FindResource("Line"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(0, 0, 0, 5)
            };
            var inner = new StackPanel();
            inner.Children.Add(new TextBlock { Text = item.Concept, FontWeight = FontWeights.SemiBold, FontSize = 12.5 });
            inner.Children.Add(new TextBlock { Text = item.WhatItMeans, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 2, 0, 0) });
            inner.Children.Add(new TextBlock
            {
                Text = "Windows / software AD CS: " + item.SoftwareAdcsReality,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 11.5,
                Foreground = (Brush)FindResource("Muted"),
                Margin = new Thickness(0, 2, 0, 0)
            });
            row.Child = inner;
            guideStack.Children.Add(row);
        }

        var guideExpander = new Expander
        {
            Header = "Compare dual control, split knowledge, concatenation, secret sharing, and HSM quorum",
            IsExpanded = false,
            Margin = new Thickness(0, 0, 0, 8),
            Content = guideStack
        };
        AutomationProperties.SetAutomationId(guideExpander, "CeremonyModeGuide");
        stack.Children.Add(guideExpander);

        // Quick 4-role participant fields (preserving existing AutomationIds) plus optional multi-custodian/attestation rows.
        // Pre-populates from the project's Step 0 participants roster when no ceremony sheet has been saved yet.
        var remainingPeople = existing is not null
            ? existing.People.ToList()
            : (_project?.Participants ?? []).Select(p => new CeremonyPerson
            {
                Name = p.Name,
                Role = p.Role,
                Affiliation = p.Affiliation
            }).ToList();
        string TakeSimple(string role)
        {
            var match = remainingPeople.FirstOrDefault(person =>
                string.Equals(person.Role, role, StringComparison.OrdinalIgnoreCase)
                && string.IsNullOrWhiteSpace(person.Affiliation)
                && string.IsNullOrWhiteSpace(person.Attestation));
            if (match is null)
                return "";
            remainingPeople.Remove(match);
            return match.Name;
        }

        var people = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 0, 6) };
        var operatorBox = PersonBox("Operator", TakeSimple("operator"));
        var witnessBox = PersonBox("Witness", TakeSimple("witness"));
        var auditorBox = PersonBox("Auditor", TakeSimple("auditor"));
        var custodianBox = PersonBox("Custodian", TakeSimple("custodian"));
        people.Children.Add(operatorBox);
        people.Children.Add(witnessBox);
        people.Children.Add(auditorBox);
        people.Children.Add(custodianBox);
        stack.Children.Add(people);

        var extraPeopleHost = new StackPanel();
        var extraPeopleRows = new List<Func<CeremonyPerson>>();
        void AddExtraPersonRow(CeremonyPerson? person)
        {
            var rowPanel = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC)),
                BorderBrush = (Brush)FindResource("Line"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(0, 0, 0, 6)
            };
            var grid = new StackPanel();
            var top = new UniformGrid { Columns = 2 };
            var nameBox = new TextBox { Text = person?.Name ?? "", Margin = new Thickness(0, 2, 8, 4) };
            var roleBox = new ComboBox { ItemsSource = LabCeremony.Roles, SelectedItem = person?.Role is { Length: > 0 } r && LabCeremony.Roles.Contains(r) ? r : "custodian", Margin = new Thickness(0, 2, 0, 4) };
            top.Children.Add(LabeledControl("Name", nameBox));
            top.Children.Add(LabeledControl("Role", roleBox));
            var bottom = new UniformGrid { Columns = 2 };
            var affBox = new TextBox { Text = person?.Affiliation ?? "", Margin = new Thickness(0, 2, 8, 4) };
            var attBox = new TextBox { Text = person?.Attestation ?? "", Margin = new Thickness(0, 2, 0, 4) };
            bottom.Children.Add(LabeledControl("Affiliation / Team", affBox));
            bottom.Children.Add(LabeledControl("Attestation / Initials & Time", attBox));
            grid.Children.Add(top);
            grid.Children.Add(bottom);

            Func<CeremonyPerson> reader = () => new CeremonyPerson
            {
                Name = nameBox.Text,
                Role = roleBox.SelectedItem as string ?? "custodian",
                Affiliation = affBox.Text,
                Attestation = attBox.Text
            };
            var remove = new Button
            {
                Content = "Remove participant",
                Style = Chip("ChipButtonMuted"),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 2, 0, 0)
            };
            remove.Click += (_, _) =>
            {
                extraPeopleRows.Remove(reader);
                extraPeopleHost.Children.Remove(rowPanel);
            };
            grid.Children.Add(remove);
            rowPanel.Child = grid;
            extraPeopleRows.Add(reader);
            extraPeopleHost.Children.Add(rowPanel);
        }

        foreach (var extra in remainingPeople)
            AddExtraPersonRow(extra);

        var extraPeopleWrap = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        extraPeopleWrap.Children.Add(extraPeopleHost);
        var addPersonButton = new Button
        {
            Content = "Add custodian / participant with attestation",
            Style = Chip("ChipButtonMuted"),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        AutomationProperties.SetAutomationId(addPersonButton, "CeremonyAddPerson");
        addPersonButton.Click += (_, _) => AddExtraPersonRow(null);
        extraPeopleWrap.Children.Add(addPersonButton);
        var extraPeopleExpander = new Expander
        {
            Header = "Additional custodians, participants, and witness attestations",
            IsExpanded = remainingPeople.Count > 0 || initialMode is LabCeremony.ModeSplitKnowledge or LabCeremony.ModeQuorum,
            Margin = new Thickness(0, 0, 0, 8),
            Content = extraPeopleWrap
        };
        AutomationProperties.SetAutomationId(extraPeopleExpander, "CeremonyExtraPeopleExpander");
        stack.Children.Add(extraPeopleExpander);

        var times = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 0, 8) };
        var started = PersonBox("Started", existing?.Started ?? "");
        var ended = PersonBox("Ended", existing?.Ended ?? "");
        times.Children.Add(started);
        times.Children.Add(ended);
        stack.Children.Add(times);

        // Mode-aware checklist container
        var checklistHost = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
        var checks = new List<(string Id, string Text, CheckBox Box)>();
        var checkStates = new Dictionary<string, bool>(StringComparer.Ordinal);
        if (existing is not null)
        {
            foreach (var check in existing.Checks)
                checkStates[check.Id] = check.Done;
        }

        void RebuildChecklist()
        {
            foreach (var item in checks)
                checkStates[item.Id] = item.Box.IsChecked == true;
            checks.Clear();
            checklistHost.Children.Clear();
            var mode = modeBox.SelectedValue as string ?? LabCeremony.ModeWitnessed;
            var mech = mechanismBox.SelectedValue as string ?? LabCeremony.ModeInfo(mode).DefaultMechanism;
            foreach (var item in LabCeremony.Checklist(kind, mode, mech))
            {
                var box = new CheckBox
                {
                    Content = new TextBlock { Text = item.Text, TextWrapping = TextWrapping.Wrap },
                    IsChecked = checkStates.TryGetValue(item.Id, out var done) && done,
                    Margin = new Thickness(0, 0, 0, 4)
                };
                checks.Add((item.Id, item.Text, box));
                checklistHost.Children.Add(box);
            }
        }

        stack.Children.Add(checklistHost);

        // Sealed Envelopes & Distinct Storage Locations
        var envelopesHost = new StackPanel();
        var envelopeRows = new List<Func<CeremonyEnvelope>>();
        void AddEnvelopeRow(CeremonyEnvelope? env)
        {
            var rowPanel = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC)),
                BorderBrush = (Brush)FindResource("Line"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(0, 0, 0, 6)
            };
            var grid = new StackPanel();
            var r1 = new UniformGrid { Columns = 2 };
            var envIdBox = new TextBox { Text = env?.EnvelopeId ?? ("ENV-" + kind.ToUpperInvariant() + "-" + (envelopeRows.Count + 1).ToString("D2", CultureInfo.InvariantCulture)), Margin = new Thickness(0, 2, 8, 4) };
            var compBox = new TextBox { Text = env?.ComponentLabel ?? ("Component " + (envelopeRows.Count + 1)), Margin = new Thickness(0, 2, 0, 4) };
            r1.Children.Add(LabeledControl("Envelope ID", envIdBox));
            r1.Children.Add(LabeledControl("Component / Share label", compBox));

            var r2 = new UniformGrid { Columns = 2 };
            var custBox = new TextBox { Text = env?.Custodian ?? "", Margin = new Thickness(0, 2, 8, 4) };
            var sealBox = new TextBox { Text = env?.SealId ?? "", Margin = new Thickness(0, 2, 0, 4) };
            r2.Children.Add(LabeledControl("Custodian", custBox));
            r2.Children.Add(LabeledControl("Tamper-evident seal ID", sealBox));

            var r3 = new UniformGrid { Columns = 2 };
            var locBox = new TextBox { Text = env?.StorageLocation ?? "", Margin = new Thickness(0, 2, 8, 4) };
            var mediaBox = new TextBox { Text = env?.MediaType ?? "Tamper-evident sealed envelope", Margin = new Thickness(0, 2, 0, 4) };
            r3.Children.Add(LabeledControl("Distinct storage location", locBox));
            r3.Children.Add(LabeledControl("Media / carrier type", mediaBox));

            var r4 = new UniformGrid { Columns = 2 };
            var sealedAtBox = new TextBox { Text = env?.SealedAt ?? "", Margin = new Thickness(0, 2, 8, 4) };
            var sealWitnessBox = new TextBox { Text = env?.Witness ?? "", Margin = new Thickness(0, 2, 0, 4) };
            r4.Children.Add(LabeledControl("Date / time sealed", sealedAtBox));
            r4.Children.Add(LabeledControl("Sealing witness", sealWitnessBox));

            grid.Children.Add(r1);
            grid.Children.Add(r2);
            grid.Children.Add(r3);
            grid.Children.Add(r4);

            Func<CeremonyEnvelope> reader = () => new CeremonyEnvelope
            {
                EnvelopeId = envIdBox.Text,
                ComponentLabel = compBox.Text,
                Custodian = custBox.Text,
                SealId = sealBox.Text,
                StorageLocation = locBox.Text,
                MediaType = mediaBox.Text,
                SealedAt = sealedAtBox.Text,
                Witness = sealWitnessBox.Text
            };
            var remove = new Button
            {
                Content = "Remove envelope",
                Style = Chip("ChipButtonMuted"),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 2, 0, 0)
            };
            remove.Click += (_, _) =>
            {
                envelopeRows.Remove(reader);
                envelopesHost.Children.Remove(rowPanel);
            };
            grid.Children.Add(remove);
            rowPanel.Child = grid;
            envelopeRows.Add(reader);
            envelopesHost.Children.Add(rowPanel);
        }

        foreach (var env in existing?.Envelopes ?? [])
            AddEnvelopeRow(env);

        var envelopesWrap = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        envelopesWrap.Children.Add(new TextBlock
        {
            Text = "Document envelope IDs, tamper-evident seals, custodians, and distinct secure storage locations. Never enter the secret component or share itself.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)FindResource("Muted"),
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 6)
        });
        envelopesWrap.Children.Add(envelopesHost);
        var envActions = new StackPanel { Orientation = Orientation.Horizontal };
        var addEnvButton = new Button
        {
            Content = "Add sealed envelope",
            Style = Chip("ChipButtonMuted"),
            Margin = new Thickness(0, 0, 8, 0)
        };
        AutomationProperties.SetAutomationId(addEnvButton, "CeremonyAddEnvelope");
        addEnvButton.Click += (_, _) => AddEnvelopeRow(null);
        var prefillEnvButton = new Button
        {
            Content = "Prefill envelopes for N custodians",
            Style = Chip("ChipButtonMuted")
        };
        AutomationProperties.SetAutomationId(prefillEnvButton, "CeremonyPrefillEnvelopes");
        prefillEnvButton.Click += (_, _) =>
        {
            var mode = modeBox.SelectedValue as string ?? LabCeremony.ModeWitnessed;
            var n = int.TryParse(quorumNBox.Text, out var parsedN) && parsedN is >= 2 and <= 15
                ? parsedN
                : mode == LabCeremony.ModeQuorum ? 3 : 2;
            var m = int.TryParse(quorumMBox.Text, out var parsedM) && parsedM is >= 2 and <= 15 ? parsedM : 2;
            for (var i = envelopeRows.Count + 1; i <= n; i++)
            {
                var label = mode == LabCeremony.ModeQuorum
                    ? "Share " + i + " of " + n + " (" + m + "-of-" + n + " quorum)"
                    : "Component " + i + " of " + n;
                AddEnvelopeRow(new CeremonyEnvelope
                {
                    EnvelopeId = "ENV-" + kind.ToUpperInvariant() + "-" + i.ToString("D2", CultureInfo.InvariantCulture),
                    ComponentLabel = label,
                    Custodian = "",
                    MediaType = (mechanismBox.SelectedValue as string) == LabCeremony.MechanismHsmQuorum
                        ? "Sealed HSM operator card / PED key"
                        : "Tamper-evident sealed envelope"
                });
            }
        };
        envActions.Children.Add(addEnvButton);
        envActions.Children.Add(prefillEnvButton);
        envelopesWrap.Children.Add(envActions);
        var envelopesExpander = new Expander
        {
            Header = "Sealed envelopes, tamper-evident seals, and distinct storage locations",
            IsExpanded = (existing?.Envelopes.Count ?? 0) > 0 || initialMode is LabCeremony.ModeSplitKnowledge or LabCeremony.ModeQuorum,
            Margin = new Thickness(0, 4, 0, 8),
            Content = envelopesWrap
        };
        AutomationProperties.SetAutomationId(envelopesExpander, "CeremonyEnvelopesExpander");
        stack.Children.Add(envelopesExpander);

        // Chain-of-custody transfers
        var transfersHost = new StackPanel();
        var transferRows = new List<Func<CustodyTransfer>>();
        void AddTransferRow(CustodyTransfer? transfer)
        {
            var rowPanel = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC)),
                BorderBrush = (Brush)FindResource("Line"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(0, 0, 0, 6)
            };
            var grid = new StackPanel();
            var r1 = new UniformGrid { Columns = 2 };
            var atBox = new TextBox { Text = transfer?.At ?? (LabJournal.Stamp(DateTimeOffset.Now) + " UTC"), Margin = new Thickness(0, 2, 8, 4) };
            var itemBox = new TextBox { Text = transfer?.ItemId ?? "", Margin = new Thickness(0, 2, 0, 4) };
            r1.Children.Add(LabeledControl("Date / time", atBox));
            r1.Children.Add(LabeledControl("Envelope / media ID", itemBox));

            var r2 = new UniformGrid { Columns = 2 };
            var fromBox = new TextBox { Text = transfer?.FromPerson ?? "", Margin = new Thickness(0, 2, 8, 4) };
            var toBox = new TextBox { Text = transfer?.ToPerson ?? "", Margin = new Thickness(0, 2, 0, 4) };
            r2.Children.Add(LabeledControl("Released by", fromBox));
            r2.Children.Add(LabeledControl("Received by", toBox));

            var r3 = new UniformGrid { Columns = 2 };
            var tWitnessBox = new TextBox { Text = transfer?.Witness ?? "", Margin = new Thickness(0, 2, 8, 4) };
            var sealCheckBox = new TextBox { Text = transfer?.SealChecked ?? "", Margin = new Thickness(0, 2, 0, 4) };
            r3.Children.Add(LabeledControl("Witness", tWitnessBox));
            r3.Children.Add(LabeledControl("Seal verification / replacement ID", sealCheckBox));

            var r4 = new UniformGrid { Columns = 2 };
            var tLocBox = new TextBox { Text = transfer?.Location ?? "", Margin = new Thickness(0, 2, 8, 4) };
            var purposeBox = new TextBox { Text = transfer?.Purpose ?? "", Margin = new Thickness(0, 2, 0, 4) };
            r4.Children.Add(LabeledControl("Location", tLocBox));
            r4.Children.Add(LabeledControl("Purpose (deposit, audit, recovery drill)", purposeBox));

            grid.Children.Add(r1);
            grid.Children.Add(r2);
            grid.Children.Add(r3);
            grid.Children.Add(r4);

            Func<CustodyTransfer> reader = () => new CustodyTransfer
            {
                At = atBox.Text,
                ItemId = itemBox.Text,
                FromPerson = fromBox.Text,
                ToPerson = toBox.Text,
                Witness = tWitnessBox.Text,
                SealChecked = sealCheckBox.Text,
                Location = tLocBox.Text,
                Purpose = purposeBox.Text
            };
            var remove = new Button
            {
                Content = "Remove transfer",
                Style = Chip("ChipButtonMuted"),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 2, 0, 0)
            };
            remove.Click += (_, _) =>
            {
                transferRows.Remove(reader);
                transfersHost.Children.Remove(rowPanel);
            };
            grid.Children.Add(remove);
            rowPanel.Child = grid;
            transferRows.Add(reader);
            transfersHost.Children.Add(rowPanel);
        }

        foreach (var transfer in existing?.CustodyTransfers ?? [])
            AddTransferRow(transfer);

        var transfersWrap = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        transfersWrap.Children.Add(transfersHost);
        var addTransferButton = new Button
        {
            Content = "Add custody transfer",
            Style = Chip("ChipButtonMuted"),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        AutomationProperties.SetAutomationId(addTransferButton, "CeremonyAddTransfer");
        addTransferButton.Click += (_, _) => AddTransferRow(null);
        transfersWrap.Children.Add(addTransferButton);
        var transfersExpander = new Expander
        {
            Header = "Chain-of-custody transfers",
            IsExpanded = (existing?.CustodyTransfers.Count ?? 0) > 0,
            Margin = new Thickness(0, 0, 0, 8),
            Content = transfersWrap
        };
        AutomationProperties.SetAutomationId(transfersExpander, "CeremonyTransfersExpander");
        stack.Children.Add(transfersExpander);

        // Physical security & custody controls (optional, lightweight, adapts to home labs through enterprise vaults)
        var physWrap = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        physWrap.Children.Add(new TextBlock
        {
            Text = "Document physical storage, facility access controls, and custodian keyholder restrictions for offline CA operations. Optional for home or virtual labs; never record safe combinations or PINs.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)FindResource("Muted"),
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 6)
        });

        var storageBox = new ComboBox
        {
            Margin = new Thickness(0, 2, 0, 6),
            DisplayMemberPath = "Title",
            SelectedValuePath = "Id",
            ItemsSource = LabCeremony.StorageArrangements
        };
        var initialStorage = existing?.PhysicalSecurity?.StorageArrangement is { Length: > 0 } savedStorage
            ? savedStorage
            : LabCeremony.DefaultStorageForMode(initialMode);
        storageBox.SelectedValue = initialStorage;
        AutomationProperties.SetAutomationId(storageBox, "CeremonyStorageArrangement");
        physWrap.Children.Add(LabeledControl("Storage arrangement", storageBox));

        var storageRealityBox = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9)),
            BorderBrush = Teal,
            BorderThickness = new Thickness(3, 0, 0, 0),
            Padding = new Thickness(8, 5, 8, 5),
            Margin = new Thickness(0, 0, 0, 8)
        };
        var storageRealityText = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 11.5 };
        storageRealityBox.Child = storageRealityText;
        void UpdateStorageNote()
        {
            var sInfo = LabCeremony.StorageArrangementInfoOf(storageBox.SelectedValue as string);
            storageRealityText.Text = sInfo.Summary + " " + sInfo.ProceduralVsEnforcedNote;
        }
        UpdateStorageNote();
        physWrap.Children.Add(storageRealityBox);

        physWrap.Children.Add(new TextBlock { Text = "Facility & room controls (optional)", Foreground = Brushes.Gray, FontSize = 12, Margin = new Thickness(0, 0, 0, 4) });
        var facilityGrid = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 0, 6) };
        var existingControls = new HashSet<string>(existing?.PhysicalSecurity?.FacilityControls ?? [], StringComparer.OrdinalIgnoreCase);
        var facilityCheckBoxes = new List<(string Id, CheckBox Box)>();
        foreach (var opt in LabCeremony.FacilityControlOptions)
        {
            var cb = new CheckBox
            {
                Content = new TextBlock { Text = opt.Label, TextWrapping = TextWrapping.Wrap, FontSize = 12 },
                IsChecked = existingControls.Contains(opt.Id),
                ToolTip = opt.Hint,
                Margin = new Thickness(0, 2, 10, 4)
            };
            AutomationProperties.SetAutomationId(cb, "CeremonyFacility-" + opt.Id);
            facilityCheckBoxes.Add((opt.Id, cb));
            facilityGrid.Children.Add(cb);
        }
        physWrap.Children.Add(facilityGrid);

        var physGrid = new UniformGrid { Columns = 2 };
        var physLocBox = new TextBox { Text = existing?.PhysicalSecurity?.PrimaryLocation ?? "", Margin = new Thickness(0, 2, 8, 6), ToolTip = "Example: Home lab safe, or HQ Vault Room B Safe 2" };
        var physAccessBox = new TextBox { Text = existing?.PhysicalSecurity?.AccessRestrictions ?? "", Margin = new Thickness(0, 2, 0, 6), ToolTip = "Who holds physical keys/access (never type combinations or PINs)" };
        AutomationProperties.SetAutomationId(physLocBox, "CeremonyPhysicalLocation");
        AutomationProperties.SetAutomationId(physAccessBox, "CeremonyPhysicalAccess");
        physGrid.Children.Add(LabeledControl("Primary storage location / safe", physLocBox));
        physGrid.Children.Add(LabeledControl("Access restrictions & keyholders", physAccessBox));
        physWrap.Children.Add(physGrid);

        var physNotesBox = new TextBox
        {
            Text = existing?.PhysicalSecurity?.Notes ?? "",
            AcceptsReturn = true,
            MinHeight = 40,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 4)
        };
        AutomationProperties.SetAutomationId(physNotesBox, "CeremonyPhysicalNotes");
        physWrap.Children.Add(LabeledControl("Physical custody notes / lab equivalence", physNotesBox));

        var physExpander = new Expander
        {
            Header = "Physical security & custody controls",
            IsExpanded = existing?.PhysicalSecurity is not null || initialMode is LabCeremony.ModeDualControl or LabCeremony.ModeSplitKnowledge or LabCeremony.ModeQuorum,
            Margin = new Thickness(0, 0, 0, 8),
            Content = physWrap
        };
        AutomationProperties.SetAutomationId(physExpander, "CeremonyPhysicalExpander");
        stack.Children.Add(physExpander);

        // Recovery procedure & recovery exercise record
        var recoveryWrap = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        var procHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
        var templateBtn = new Button
        {
            Content = "Insert mode template",
            Style = Chip("ChipButtonMuted"),
            FontSize = 11.5,
            Padding = new Thickness(8, 2, 8, 2)
        };
        AutomationProperties.SetAutomationId(templateBtn, "CeremonyRecoveryTemplate");
        DockPanel.SetDock(templateBtn, Dock.Right);
        procHeader.Children.Add(templateBtn);
        procHeader.Children.Add(new TextBlock { Text = "Eventual recovery procedure", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        recoveryWrap.Children.Add(procHeader);

        var recoveryProcBox = new TextBox
        {
            Text = existing?.Recovery?.Procedure ?? "",
            AcceptsReturn = true,
            MinHeight = 64,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 6)
        };
        recoveryWrap.Children.Add(recoveryProcBox);
        templateBtn.Click += (_, _) =>
        {
            var mode = modeBox.SelectedValue as string ?? LabCeremony.ModeWitnessed;
            var mech = mechanismBox.SelectedValue as string ?? LabCeremony.ModeInfo(mode).DefaultMechanism;
            var m = int.TryParse(quorumMBox.Text, out var parsedM) ? parsedM : (int?)null;
            var n = int.TryParse(quorumNBox.Text, out var parsedN) ? parsedN : (int?)null;
            recoveryProcBox.Text = LabCeremony.DefaultRecoveryTemplate(mode, mech, m, n);
        };

        var exGrid1 = new UniformGrid { Columns = 2 };
        var exStatusBox = new ComboBox
        {
            ItemsSource = LabCeremony.ExerciseStatuses.Select(item => new KeyValuePair<string, string>(item.Id, item.Label)).ToList(),
            DisplayMemberPath = "Value",
            SelectedValuePath = "Key",
            SelectedValue = existing?.Recovery?.ExerciseStatus ?? LabCeremony.ExerciseNotRun,
            Margin = new Thickness(0, 2, 8, 4)
        };
        AutomationProperties.SetAutomationId(exStatusBox, "CeremonyExerciseStatus");
        var exDateBox = new TextBox { Text = existing?.Recovery?.ExerciseDate ?? "", Margin = new Thickness(0, 2, 0, 4) };
        exGrid1.Children.Add(LabeledControl("Recovery exercise status", exStatusBox));
        exGrid1.Children.Add(LabeledControl("Exercise date / time", exDateBox));
        recoveryWrap.Children.Add(exGrid1);

        var exGrid2 = new UniformGrid { Columns = 2 };
        var exParticipantsBox = new TextBox { Text = existing?.Recovery?.ExerciseParticipants ?? "", Margin = new Thickness(0, 2, 8, 4) };
        var exSealsBox = new TextBox { Text = existing?.Recovery?.SealsReplaced ?? "", Margin = new Thickness(0, 2, 0, 4) };
        exGrid2.Children.Add(LabeledControl("Exercise participants", exParticipantsBox));
        exGrid2.Children.Add(LabeledControl("Seals verified / replacement seal IDs", exSealsBox));
        recoveryWrap.Children.Add(exGrid2);

        var exOutcomeBox = new TextBox
        {
            Text = existing?.Recovery?.Outcome ?? "",
            AcceptsReturn = true,
            MinHeight = 42,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 4)
        };
        recoveryWrap.Children.Add(LabeledControl("Recovery exercise outcome & notes", exOutcomeBox));

        var recoveryExpander = new Expander
        {
            Header = "Recovery procedure and recovery exercise",
            IsExpanded = existing?.Recovery is not null || kind == LabCeremony.KeyBackup || initialMode is LabCeremony.ModeSplitKnowledge or LabCeremony.ModeQuorum,
            Margin = new Thickness(0, 0, 0, 8),
            Content = recoveryWrap
        };
        AutomationProperties.SetAutomationId(recoveryExpander, "CeremonyRecoveryExpander");
        stack.Children.Add(recoveryExpander);

        stack.Children.Add(new TextBlock { Text = "Exceptions", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 2) });
        var exceptions = new TextBox { Text = existing?.Exceptions ?? "", AcceptsReturn = true, MinHeight = 48, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        stack.Children.Add(exceptions);
        stack.Children.Add(new TextBlock { Text = "Transcript hash from the CA", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 2) });
        var hash = new TextBox { Text = existing?.TranscriptHash ?? "", FontFamily = new FontFamily("Consolas"), Margin = new Thickness(0, 0, 0, 8) };
        AutomationProperties.SetAutomationId(hash, "CeremonyHash");
        stack.Children.Add(hash);

        Ceremony Sheet(string? evidencePath)
        {
            var mode = modeBox.SelectedValue as string ?? LabCeremony.ModeWitnessed;
            var mech = mechanismBox.SelectedValue as string ?? LabCeremony.ModeInfo(mode).DefaultMechanism;
            var allPeople = new List<CeremonyPerson>
            {
                new() { Name = Read(operatorBox), Role = "operator" },
                new() { Name = Read(witnessBox), Role = "witness" },
                new() { Name = Read(auditorBox), Role = "auditor" },
                new() { Name = Read(custodianBox), Role = "custodian" }
            };
            allPeople.AddRange(extraPeopleRows.Select(reader => reader()));
            int? m = mode == LabCeremony.ModeQuorum && int.TryParse(quorumMBox.Text, out var parsedM) ? parsedM : null;
            int? n = mode is LabCeremony.ModeQuorum or LabCeremony.ModeSplitKnowledge && int.TryParse(quorumNBox.Text, out var parsedN) ? parsedN : null;
            return new Ceremony
            {
                Id = moduleId + "-" + kind,
                Kind = kind,
                ModuleId = moduleId,
                ProtectionMode = mode,
                Mechanism = mech,
                QuorumRequired = m,
                QuorumTotal = n,
                People = allPeople,
                Started = Read(started),
                Ended = Read(ended),
                Checks = checks.Select(item => new CeremonyCheck { Id = item.Id, Text = item.Text, Done = item.Box.IsChecked == true }).ToList(),
                Exceptions = exceptions.Text,
                TranscriptHash = hash.Text,
                EvidencePath = evidencePath ?? existing?.EvidencePath,
                EvidenceSha256 = existing?.EvidenceSha256,
                Envelopes = envelopeRows.Select(reader => reader()).ToList(),
                CustodyTransfers = transferRows.Select(reader => reader()).ToList(),
                Recovery = new CeremonyRecovery
                {
                    Procedure = recoveryProcBox.Text,
                    ExerciseStatus = exStatusBox.SelectedValue as string ?? LabCeremony.ExerciseNotRun,
                    ExerciseDate = exDateBox.Text,
                    ExerciseParticipants = exParticipantsBox.Text,
                    SealsReplaced = exSealsBox.Text,
                    Outcome = exOutcomeBox.Text
                },
                PhysicalSecurity = new CeremonyPhysicalSecurity
                {
                    StorageArrangement = storageBox.SelectedValue as string,
                    FacilityControls = facilityCheckBoxes.Where(item => item.Box.IsChecked == true).Select(item => item.Id).ToList(),
                    PrimaryLocation = physLocBox.Text,
                    AccessRestrictions = physAccessBox.Text,
                    Notes = physNotesBox.Text
                },
                RecordedAt = DateTimeOffset.Now
            };
        }

        void RefreshModeView(bool modeChanged)
        {
            var mode = modeBox.SelectedValue as string ?? LabCeremony.ModeWitnessed;
            var info = LabCeremony.ModeInfo(mode);
            if (modeChanged)
            {
                mechanismBox.SelectedValue = info.DefaultMechanism;
                if (mode == LabCeremony.ModeQuorum && (!int.TryParse(quorumNBox.Text, out var curN) || curN < 3))
                {
                    quorumMBox.Text = "2";
                    quorumNBox.Text = "3";
                }

                if (info.UsesEnvelopes)
                {
                    envelopesExpander.IsExpanded = true;
                    extraPeopleExpander.IsExpanded = true;
                    recoveryExpander.IsExpanded = true;
                }
            }

            quorumRow.Visibility = mode is LabCeremony.ModeQuorum or LabCeremony.ModeSplitKnowledge
                ? Visibility.Visible
                : Visibility.Collapsed;
            quorumMPanel.Visibility = mode == LabCeremony.ModeQuorum ? Visibility.Visible : Visibility.Collapsed;

            var mech = mechanismBox.SelectedValue as string ?? info.DefaultMechanism;
            var mechInfo = LabCeremony.MechanismInfo(mech);
            realityPanel.Children.Clear();
            realityPanel.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x34, 0x7A, 0x78)),
                BorderThickness = new Thickness(3, 0, 0, 0),
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(0, 0, 0, 4),
                Child = new TextBlock
                {
                    Text = info.TechnicalReality + " " + mechInfo.WindowsAdcsReality,
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 12,
                    Foreground = (Brush)FindResource("Ink")
                }
            });

            foreach (var advisory in LabCeremony.Advisories(Sheet(null), design, _project))
            {
                realityPanel.Children.Add(new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xF4, 0xD6)),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(0xC9, 0x8A, 0x1B)),
                    BorderThickness = new Thickness(3, 0, 0, 0),
                    Padding = new Thickness(8, 6, 8, 6),
                    Margin = new Thickness(0, 0, 0, 4),
                    Child = new TextBlock
                    {
                        Text = advisory,
                        TextWrapping = TextWrapping.Wrap,
                        FontSize = 12
                    }
                });
            }

            RebuildChecklist();
        }

        modeBox.SelectionChanged += (_, _) => RefreshModeView(modeChanged: true);
        mechanismBox.SelectionChanged += (_, _) => RefreshModeView(modeChanged: false);
        storageBox.SelectionChanged += (_, _) => { UpdateStorageNote(); RefreshModeView(modeChanged: false); };
        foreach (var (_, cb) in facilityCheckBoxes)
        {
            cb.Checked += (_, _) => RefreshModeView(modeChanged: false);
            cb.Unchecked += (_, _) => RefreshModeView(modeChanged: false);
        }
        quorumMBox.TextChanged += (_, _) => RefreshModeView(modeChanged: false);
        quorumNBox.TextChanged += (_, _) => RefreshModeView(modeChanged: false);
        RefreshModeView(modeChanged: false);

        var actions = new WrapPanel { Orientation = Orientation.Horizontal };
        var save = new Button
        {
            Content = "Save ceremony record",
            Style = Chip("ChipButtonAccent"),
            Margin = new Thickness(0, 0, 8, 4)
        };
        AutomationProperties.SetAutomationId(save, "CeremonySave");
        save.Click += (_, _) =>
        {
            if (_project is null)
                return;
            var errors = LabCeremony.Store(_project, Sheet(null), DateTimeOffset.Now);
            if (errors.Count > 0)
            {
                JourneyError.Text = string.Join(Environment.NewLine, errors);
                return;
            }

            JourneyError.Text = "";
            SaveProject();
            ShowSaved("Ceremony record saved", "Saved with the lab. Foundry did not watch the ceremony.");
            ShowStep(_stepIndex);
        };
        actions.Children.Add(save);

        var evidence = new Button
        {
            Content = existing?.EvidenceSha256 is { Length: > 0 } ? "Replace evidence file" : "Add evidence file",
            Style = Chip("ChipButtonMuted"),
            Margin = new Thickness(0, 0, 8, 4)
        };
        AutomationProperties.SetAutomationId(evidence, "CeremonyEvidence");
        evidence.Click += (_, _) =>
        {
            if (_project is null || string.IsNullOrEmpty(_projectPath))
                return;
            var dialog = new OpenFileDialog { Title = "Evidence for the ceremony record", Filter = "All files (*.*)|*.*" };
            if (dialog.ShowDialog(this) != true)
                return;
            var sheet = Sheet(null);
            var stored = LabCeremony.Store(_project, sheet, DateTimeOffset.Now);
            if (stored.Count > 0)
            {
                JourneyError.Text = string.Join(Environment.NewLine, stored);
                return;
            }

            var kept = LabCeremony.For(_project, moduleId);
            if (kept is null)
                return;
            var errors = LabCeremony.KeepEvidence(_project, _projectPath, kept, dialog.FileName, DateTimeOffset.Now);
            if (errors.Count > 0)
            {
                JourneyError.Text = string.Join(Environment.NewLine, errors);
                return;
            }

            JourneyError.Text = "";
            SaveProject();
            ShowSaved("Evidence kept", "The file is hashed with the lab. Foundry did not decide what it proves.");
            ShowStep(_stepIndex);
        };
        actions.Children.Add(evidence);

        var forms = new Button
        {
            Content = "Save printable custody forms",
            Style = Chip("ChipButtonMuted"),
            Margin = new Thickness(0, 0, 8, 4),
            ToolTip = "Writes an offline printable HTML packet with witness attestation, cut-out sealed-envelope labels, chain-of-custody log, and recovery exercise sheet."
        };
        AutomationProperties.SetAutomationId(forms, "CeremonyForms");
        forms.Click += (_, _) =>
        {
            if (_project is null || string.IsNullOrEmpty(_projectPath))
                return;
            var sheet = Sheet(null);
            var stored = LabCeremony.Store(_project, sheet, DateTimeOffset.Now);
            if (stored.Count > 0)
            {
                JourneyError.Text = string.Join(Environment.NewLine, stored);
                return;
            }

            var kept = LabCeremony.For(_project, moduleId);
            if (kept is null)
                return;
            var plan = JourneyPlanner.Plan(_workspace.Journeys, _project);
            var path = LabCeremony.SavePrintableForms(_project, _projectPath, kept, plan, DateTimeOffset.Now);
            if (path is null)
                return;
            JourneyError.Text = "";
            SaveProject();
            StatusText.Text = "Printable ceremony custody forms written to " + path;
            ShowSaved("Printable forms saved", "Saved offline HTML custody packet and envelope labels beside this step.");
            ShowStep(_stepIndex);
        };
        actions.Children.Add(forms);
        stack.Children.Add(actions);

        if (existing?.EvidenceSha256 is { Length: > 0 } keptHash)
        {
            stack.Children.Add(new TextBlock
            {
                Text = "Evidence SHA-256 " + keptHash,
                Foreground = (Brush)FindResource("Muted"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 0)
            });
        }

        var card = new Border
        {
            Background = Brushes.White,
            BorderBrush = (Brush)FindResource("Line"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 10, 12, 12),
            Margin = new Thickness(0, 0, 0, 10),
            Child = stack
        };
        AutomationProperties.SetAutomationId(card, "CeremonySheet");
        AutomationProperties.SetName(card, LabCeremony.Title(kind));
        return card;

        static string Read(StackPanel labeled) => labeled.Children.OfType<TextBox>().FirstOrDefault()?.Text ?? "";
    }

    /// <summary>
    /// Visual selectable cards for the 5 CA ceremony protection styles, showing Simplicity vs. Security strength scores,
    /// required participant count, and hardware / external-tool requirements. Used on both Design a lab and Ceremony sheets.
    /// </summary>
    private (FrameworkElement Host, Action<string> SyncSelection) BuildCeremonyModeCards(
        string initialMode,
        Action<string> onSelected,
        bool compact = false,
        bool readOnly = false)
    {
        var grid = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        var cards = new List<(string ModeId, Border Card, TextBlock CheckBadge)>();
        var selectedBg = new SolidColorBrush(Color.FromRgb(0xEB, 0xF5, 0xF4));
        var idleBg = Brushes.White;
        var idleBorder = (Brush)FindResource("Line");
        var hwWarnBg = new SolidColorBrush(Color.FromRgb(0xFF, 0xF4, 0xD6));
        var hwWarnInk = new SolidColorBrush(Color.FromRgb(0x92, 0x40, 0x0E));
        var mutedBrush = (Brush)FindResource("Muted");

        static string ScoreDots(int score) =>
            new string('\u25CF', Math.Clamp(score, 0, 5)) + new string('\u25CB', 5 - Math.Clamp(score, 0, 5)) + " " + score + "/5";

        void ApplyVisual(string activeId)
        {
            foreach (var (id, card, badge) in cards)
            {
                var active = string.Equals(id, activeId, StringComparison.OrdinalIgnoreCase);
                card.Background = active ? selectedBg : idleBg;
                card.BorderBrush = active ? Teal : idleBorder;
                card.BorderThickness = new Thickness(active ? 2 : 1);
                badge.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        foreach (var mode in LabCeremony.Modes)
        {
            var modeId = mode.Id;
            var card = new Border
            {
                Width = compact ? 255 : 270,
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 0, 8, 8),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = mode.TechnicalReality
            };
            AutomationProperties.SetAutomationId(card, "CeremonyModeCard-" + modeId);
            AutomationProperties.SetName(card, mode.Title);

            var inner = new StackPanel();
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            var checkBadge = new TextBlock
            {
                Text = "\u2713 Selected",
                Foreground = TealInk,
                FontWeight = FontWeights.SemiBold,
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(checkBadge, Dock.Right);
            top.Children.Add(checkBadge);
            top.Children.Add(new TextBlock
            {
                Text = mode.ShortTitle,
                FontWeight = FontWeights.SemiBold,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            });
            inner.Children.Add(top);

            inner.Children.Add(new TextBlock
            {
                Text = mode.Summary,
                FontSize = 11.5,
                Foreground = mutedBrush,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 6)
            });

            // Simplicity vs. Security strength meters
            var scores = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 0, 6) };
            var simpPanel = new StackPanel { Margin = new Thickness(0, 0, 6, 0) };
            simpPanel.Children.Add(new TextBlock { Text = "Simplicity", FontSize = 10.5, Foreground = mutedBrush });
            simpPanel.Children.Add(new TextBlock
            {
                Text = ScoreDots(mode.SimplicityScore),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(0x33, 0x41, 0x55))
            });
            var secPanel = new StackPanel();
            secPanel.Children.Add(new TextBlock { Text = "Security strength", FontSize = 10.5, Foreground = mutedBrush });
            secPanel.Children.Add(new TextBlock
            {
                Text = ScoreDots(mode.SecurityStrengthScore),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = TealInk
            });
            scores.Children.Add(simpPanel);
            scores.Children.Add(secPanel);
            inner.Children.Add(scores);

            // Participants & Hardware requirement pills
            var pills = new WrapPanel();
            pills.Children.Add(new Border
            {
                Background = StepBadge,
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(0, 0, 4, 4),
                Child = new TextBlock { Text = "People: " + mode.ParticipantsRequired, FontSize = 10.5, Foreground = TealInk }
            });
            var needsHardware = mode.UsesEnvelopes || mode.UsesQuorum || mode.Id == LabCeremony.ModeDualControl;
            pills.Children.Add(new Border
            {
                Background = needsHardware ? hwWarnBg : new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9)),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(0, 0, 4, 4),
                Child = new TextBlock
                {
                    Text = "Hardware: " + mode.HardwareRequirement,
                    FontSize = 10.5,
                    Foreground = needsHardware ? hwWarnInk : mutedBrush,
                    TextWrapping = TextWrapping.Wrap
                }
            });
            inner.Children.Add(pills);

            card.Child = inner;
            if (readOnly)
            {
                card.Cursor = System.Windows.Input.Cursors.Arrow;
            }
            else
            {
                card.MouseLeftButtonUp += (_, _) =>
                {
                    ApplyVisual(modeId);
                    onSelected(modeId);
                };
            }
            cards.Add((modeId, card, checkBadge));
            grid.Children.Add(card);
        }

        ApplyVisual(initialMode);
        return (grid, ApplyVisual);
    }

    /// <summary>
    /// Collapsible author note: on-host use, off-host theft, an online CA, and an offline root.
    /// </summary>
    private Border BuildAuthorKeyCommentaryCard(bool defaultExpanded = false, string automationId = "AuthorKeyCommentary")
    {
        var expanded = defaultExpanded;
        var mutedBrush = (Brush)FindResource("Muted");
        var inkBrush = (Brush)FindResource("Ink");
        var lineBrush = (Brush)FindResource("Line");

        var chevron = new TextBlock
        {
            Text = expanded ? "\u25BE" : "\u25B8",
            FontSize = 11,
            Foreground = TealInk,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };
        var actionLabel = new TextBlock
        {
            Text = expanded ? "Hide" : "Read commentary",
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = TealInk,
            VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(actionLabel, Dock.Right);

        // RailButton draws no padding of its own.
        var headerDock = new DockPanel { Margin = new Thickness(12, 7, 12, 7) };
        headerDock.Children.Add(actionLabel);

        var titleWrap = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        titleWrap.Children.Add(chevron);
        titleWrap.Children.Add(new Border
        {
            Background = StepBadge,
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(7, 1.5, 7, 1.5),
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = "NOTE", FontSize = 10, FontWeight = FontWeights.Bold, Foreground = TealInk }
        });
        titleWrap.Children.Add(new TextBlock
        {
            Text = LabKeyStorage.AuthorCommentaryTitle,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = inkBrush,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        });
        headerDock.Children.Add(titleWrap);

        var headerBtn = new Button
        {
            Style = (Style)FindResource("RailButton"),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Cursor = System.Windows.Input.Cursors.Hand,
            Content = headerDock
        };
        AutomationProperties.SetAutomationId(headerBtn, automationId);

        var bodyStack = new StackPanel
        {
            Margin = new Thickness(12, 0, 12, 12),
            Visibility = expanded ? Visibility.Visible : Visibility.Collapsed
        };
        bodyStack.Children.Add(new Border
        {
            Height = 1,
            Background = lineBrush,
            Margin = new Thickness(0, 0, 0, 10)
        });
        Border NoteCell(string glyph, string title, string body)
        {
            var heading = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            heading.Children.Add(new TextBlock
            {
                Text = glyph,
                FontFamily = IconFont,
                FontSize = 14,
                Foreground = TealInk,
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            heading.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = inkBrush,
                VerticalAlignment = VerticalAlignment.Center
            });
            var stack = new StackPanel();
            stack.Children.Add(heading);
            stack.Children.Add(new TextBlock
            {
                Text = body,
                FontSize = 12,
                Foreground = mutedBrush,
                TextWrapping = TextWrapping.Wrap
            });
            return new Border
            {
                BorderBrush = lineBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 0, 8, 8),
                Background = Brushes.White,
                Child = stack
            };
        }

        var notes = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, -8, 0) };
        notes.Children.Add(NoteCell("\uE7F4", LabKeyStorage.OnHostTitle, LabKeyStorage.OnHostBody));
        notes.Children.Add(NoteCell("\uE192", LabKeyStorage.OffHostTitle, LabKeyStorage.OffHostBody));
        notes.Children.Add(NoteCell("\uE774", LabKeyStorage.OnlineTitle, LabKeyStorage.OnlineBody));
        notes.Children.Add(NoteCell("\uE72E", LabKeyStorage.OfflineTitle, LabKeyStorage.OfflineBody));
        bodyStack.Children.Add(notes);

        headerBtn.Click += (_, _) =>
        {
            expanded = !expanded;
            bodyStack.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
            chevron.Text = expanded ? "\u25BE" : "\u25B8";
            actionLabel.Text = expanded ? "Hide" : "Read commentary";
        };

        var outer = new StackPanel();
        outer.Children.Add(headerBtn);
        outer.Children.Add(bodyStack);

        return new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0xFA, 0xFB, 0xFC)),
            BorderBrush = lineBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Margin = new Thickness(0, 0, 0, 10),
            Child = outer
        };
    }

    /// <summary>
    /// Visual selectable cards for the 3 CA private key protection models (software, software-then-hardware /
    /// Hardware-Protected in Memory, and hardware FIPS 140-3 HSM), showing Simplicity vs. Exfiltration Resistance
    /// dot meters, hardware needs, PQC (ML-DSA) notes, and Online CA posture impact.
    /// </summary>
    private (FrameworkElement Host, Action<string> SyncSelection) BuildKeyProtectionModeCards(
        string initialMode,
        Action<string> onSelected,
        bool compact = false,
        bool readOnly = false)
    {
        var canonicalInitial = string.IsNullOrWhiteSpace(initialMode) ? "" : LabKeyStorage.CanonicalMode(initialMode);
        var grid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, -8, 8) };
        var cards = new List<(string ModeId, Border Card, TextBlock CheckBadge)>();
        var selectedBg = new SolidColorBrush(Color.FromRgb(0xEB, 0xF5, 0xF4));
        var idleBg = Brushes.White;
        var idleBorder = (Brush)FindResource("Line");
        var hwWarnBg = new SolidColorBrush(Color.FromRgb(0xFF, 0xF4, 0xD6));
        var hwWarnInk = new SolidColorBrush(Color.FromRgb(0x92, 0x40, 0x0E));
        var riskBg = new SolidColorBrush(Color.FromRgb(0xFE, 0xE2, 0xE2));
        var riskInk = new SolidColorBrush(Color.FromRgb(0x99, 0x1B, 0x1B));
        var okBg = new SolidColorBrush(Color.FromRgb(0xDC, 0xFC, 0xE7));
        var okInk = new SolidColorBrush(Color.FromRgb(0x16, 0x65, 0x34));
        var mutedBrush = (Brush)FindResource("Muted");

        static string ScoreDots(int score) =>
            new string('\u25CF', Math.Clamp(score, 0, 5)) + new string('\u25CB', 5 - Math.Clamp(score, 0, 5)) + " " + score + "/5";

        void ApplyVisual(string activeRaw)
        {
            var activeId = string.IsNullOrWhiteSpace(activeRaw) ? "" : LabKeyStorage.CanonicalMode(activeRaw);
            if (activeId == LabKeyStorage.Native)
                activeId = LabKeyStorage.Custom;
            foreach (var (id, card, badge) in cards)
            {
                var active = !string.IsNullOrEmpty(activeId) && string.Equals(id, activeId, StringComparison.OrdinalIgnoreCase);
                card.Background = active ? selectedBg : idleBg;
                card.BorderBrush = active ? Teal : idleBorder;
                card.BorderThickness = new Thickness(active ? 2 : 1);
                badge.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        foreach (var mode in LabKeyStorage.Modes)
        {
            var modeId = mode.Id;
            var card = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 9, 10, 9),
                Margin = new Thickness(0, 0, 8, 0),
                Cursor = readOnly ? System.Windows.Input.Cursors.Arrow : System.Windows.Input.Cursors.Hand,
                ToolTip = mode.TechnicalReality
            };
            AutomationProperties.SetAutomationId(card, "KspModeCard-" + modeId);
            AutomationProperties.SetName(card, mode.Title);

            var layout = new Grid();
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var topStack = new StackPanel();
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            var checkBadge = new TextBlock
            {
                Text = "\u2713 Selected",
                Foreground = TealInk,
                FontWeight = FontWeights.SemiBold,
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(checkBadge, Dock.Right);
            top.Children.Add(checkBadge);
            top.Children.Add(new TextBlock
            {
                Text = mode.ShortTitle,
                FontWeight = FontWeights.SemiBold,
                FontSize = compact ? 12.5 : 13,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            });
            topStack.Children.Add(top);

            topStack.Children.Add(new TextBlock
            {
                Text = mode.Summary,
                FontSize = compact ? 11 : 11.5,
                Foreground = mutedBrush,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8)
            });
            Grid.SetRow(topStack, 0);
            layout.Children.Add(topStack);

            var footer = new StackPanel();
            var scores = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 0, 6) };
            var simpPanel = new StackPanel { Margin = new Thickness(0, 0, 6, 0) };
            simpPanel.Children.Add(new TextBlock { Text = "Simplicity", FontSize = 10, Foreground = mutedBrush });
            simpPanel.Children.Add(new TextBlock
            {
                Text = ScoreDots(mode.SimplicityScore),
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(0x33, 0x41, 0x55))
            });
            var secPanel = new StackPanel();
            secPanel.Children.Add(new TextBlock { Text = "Exfiltration defense", FontSize = 10, Foreground = mutedBrush });
            secPanel.Children.Add(new TextBlock
            {
                Text = ScoreDots(mode.ExfiltrationResistanceScore),
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = TealInk
            });
            scores.Children.Add(simpPanel);
            scores.Children.Add(secPanel);
            footer.Children.Add(scores);

            var pills = new WrapPanel();
            var needsHardware = mode.Id != LabKeyStorage.Software;
            pills.Children.Add(new Border
            {
                Background = needsHardware ? hwWarnBg : new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9)),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(0, 0, 4, 4),
                Child = new TextBlock
                {
                    Text = "Hardware: " + mode.HardwareRequirement,
                    FontSize = 10,
                    Foreground = needsHardware ? hwWarnInk : mutedBrush,
                    TextWrapping = TextWrapping.Wrap
                }
            });
            pills.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9)),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(0, 0, 4, 4),
                Child = new TextBlock
                {
                    Text = "PQC: " + mode.PqcSupport,
                    FontSize = 10,
                    Foreground = mutedBrush,
                    TextWrapping = TextWrapping.Wrap
                }
            });
            var (scorePillBg, scorePillInk) = mode.Id switch
            {
                LabKeyStorage.Software => (riskBg, riskInk),
                LabKeyStorage.QuasiHardware => (StepBadge, TealInk),
                _ => (okBg, okInk)
            };
            pills.Children.Add(new Border
            {
                Background = scorePillBg,
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(0, 0, 4, 2),
                Child = new TextBlock
                {
                    Text = mode.OnlineCaRiskNote,
                    FontSize = 10,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = scorePillInk,
                    TextWrapping = TextWrapping.Wrap
                }
            });
            footer.Children.Add(pills);
            Grid.SetRow(footer, 1);
            layout.Children.Add(footer);

            card.Child = layout;
            if (!readOnly)
            {
                card.MouseLeftButtonUp += (_, _) =>
                {
                    ApplyVisual(modeId);
                    onSelected(modeId);
                };
            }
            cards.Add((modeId, card, checkBadge));
            grid.Children.Add(card);
        }

        ApplyVisual(canonicalInitial);
        return (grid, ApplyVisual);
    }

    private static StackPanel LabeledControl(string label, UIElement control)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = label, Foreground = Brushes.Gray, FontSize = 12 });
        panel.Children.Add(control);
        return panel;
    }

    private static StackPanel PersonBox(string label, string value)
    {
        var box = new TextBox { Text = value, Margin = new Thickness(0, 2, 8, 6) };
        AutomationProperties.SetAutomationId(box, "Ceremony" + label);
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = label, Foreground = Brushes.Gray, FontSize = 12 });
        panel.Children.Add(box);
        return panel;
    }

    /// <summary>Shown until the lab has a working chain: how far each part is. A score would only say it is not finished.</summary>
    private Border ReportProgress(LabScorecardResult scorecard)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = "This lab so far", FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        foreach (var part in scorecard.Parts)
        {
            var line = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };
            line.Inlines.Add(new System.Windows.Documents.Run(part.Title) { FontWeight = FontWeights.SemiBold });
            line.Inlines.Add(new System.Windows.Documents.Run(part.Reached ? " · reached" : " · " + (part.Recorded + part.InPlace) + " of " + part.Steps.Count + " steps") { Foreground = part.Reached ? TealInk : (Brush)FindResource("Muted") });
            stack.Children.Add(line);
        }

        stack.Children.Add(Muted(LabScorecard.NotComparedYet));
        return GuideCard(stack, "ReportProgress");
    }

    private void RenderReportDashboard(IReadOnlyList<PlannedModule> plan)
    {
        ReportDashboardHost.Children.Clear();
        if (_project is null)
            return;

        var generatedAt = DateTimeOffset.UtcNow;
        var scorecard = LabScorecard.Evaluate(_project, plan, generatedAt);
        var runbook = LabRunbook.Build(_project, plan, _workspace.ContentRoot, generatedAt);
        var muted = (Brush)FindResource("Muted");
        var lineBrush = (Brush)FindResource("Line");

        // 1. PKI Security Posture & 6-pillar visual scorecard card
        var scoreColor = scorecard.Score >= 85
            ? Color.FromRgb(0x05, 0x96, 0x69)
            : scorecard.Score >= 70
                ? Color.FromRgb(0x0F, 0x5C, 0x5A)
                : scorecard.Score >= 45
                    ? Color.FromRgb(0xD9, 0x77, 0x06)
                    : Color.FromRgb(0xDC, 0x26, 0x26);
        var scoreBrush = new SolidColorBrush(scoreColor);

        var heroGrid = new Grid();
        heroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(195) });
        heroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var badgeCard = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC)),
            BorderBrush = lineBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 14, 14, 14),
            Margin = new Thickness(0, 0, 16, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        var badgeStack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        badgeStack.Children.Add(new TextBlock
        {
            Text = "PKI SECURITY POSTURE",
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = muted,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 8)
        });
        badgeStack.Children.Add(BuildScoreRing(scorecard.Score, 102, 9.5, "out of 100", "ReportSecurityPosture"));
        badgeStack.Children.Add(new Border
        {
            Background = StepBadge,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xB2, 0xDF, 0xDB)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(11, 2, 11, 2),
            Margin = new Thickness(0, 8, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = new TextBlock { Text = scorecard.Band, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = TealInk }
        });
        badgeCard.Child = badgeStack;
        Grid.SetColumn(badgeCard, 0);
        heroGrid.Children.Add(badgeCard);

        var rightStack = new StackPanel();
        rightStack.Children.Add(new TextBlock
        {
            Text = scorecard.Summary,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6)
        });
        if (scorecard.PenaltyPoints > 0 && !string.IsNullOrWhiteSpace(scorecard.PenaltyReason))
        {
            rightStack.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xFE, 0xF2, 0xF2)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xFE, 0xCA, 0xCA)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 0, 0, 8),
                Child = new TextBlock
                {
                    Text = $"Online CA Software Key Exfiltration Deduction (-{scorecard.PenaltyPoints} pts · base {scorecard.BaseScore} \u2192 {scorecard.Score}): {scorecard.PenaltyReason}",
                    FontSize = 11.5,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x99, 0x1B, 0x1B)),
                    TextWrapping = TextWrapping.Wrap
                }
            });
        }
        if (!string.IsNullOrWhiteSpace(scorecard.DisasterResiliencyVerdict))
        {
            rightStack.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xF0, 0xFD, 0xFA)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x99, 0xF6, 0xE4)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 0, 0, 8),
                Child = new TextBlock
                {
                    Text = "Disaster Resiliency: " + scorecard.DisasterResiliencyVerdict,
                    FontSize = 12,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x11, 0x5E, 0x59)),
                    TextWrapping = TextWrapping.Wrap
                }
            });
        }
        if (!string.IsNullOrWhiteSpace(scorecard.ValidityAdvisory))
        {
            rightStack.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xFB, 0xEB)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xFC, 0xD3, 0x4D)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 0, 0, 8),
                Child = new TextBlock
                {
                    Text = scorecard.ValidityAdvisory,
                    FontSize = 11.5,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x92, 0x40, 0x0E)),
                    TextWrapping = TextWrapping.Wrap
                }
            });
        }

        var pillarsGrid = new UniformGrid { Columns = 2 };
        foreach (var pillar in scorecard.Pillars)
        {
            var barColor = pillar.Percent >= 80
                ? Color.FromRgb(0x05, 0x96, 0x69)
                : pillar.Percent >= 45
                    ? Color.FromRgb(0xD9, 0x77, 0x06)
                    : Color.FromRgb(0xDC, 0x26, 0x26);
            var pStack = new StackPanel { Margin = new Thickness(0, 0, 14, 8) };
            var pHead = new DockPanel();
            var pts = new TextBlock { Text = pillar.Earned + "/" + pillar.Max + " (" + pillar.Percent + "%)", FontSize = 11.5, Foreground = muted };
            DockPanel.SetDock(pts, Dock.Right);
            pHead.Children.Add(pts);
            pHead.Children.Add(new TextBlock { Text = pillar.Name, FontSize = 12, FontWeight = FontWeights.SemiBold });
            pStack.Children.Add(pHead);
            var track = new Border
            {
                Height = 7,
                Background = new SolidColorBrush(Color.FromRgb(0xE5, 0xE7, 0xEB)),
                CornerRadius = new CornerRadius(4),
                Margin = new Thickness(0, 4, 0, 0)
            };
            var bar = new ProgressBar
            {
                Minimum = 0,
                Maximum = 100,
                Value = pillar.Percent,
                Height = 7,
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                Foreground = new SolidColorBrush(barColor)
            };
            track.Child = bar;
            pStack.Children.Add(track);
            pillarsGrid.Children.Add(pStack);
        }

        rightStack.Children.Add(pillarsGrid);
        Grid.SetColumn(rightStack, 1);
        heroGrid.Children.Add(rightStack);
        if (scorecard.Hardened != null)
            ReportDashboardHost.Children.Add(PolicyPanel(scorecard.Hardened, _project));
        var effective = new StackPanel();
        foreach (var ca in CaState.All(_project, generatedAt))
            effective.Children.Add(Muted(ca.Summary, 13));
        ReportDashboardHost.Children.Add(new Expander { Header = "Effective CA configuration", Content = effective });
        ReportDashboardHost.Children.Add(scorecard.Comparable ? GuideCard(heroGrid, "ReportScorecardHero") : ReportProgress(scorecard));

        // 2. What is left in this lab, then what a production PKI would add, folded
        var recStack = new StackPanel();
        void Suggestions(string title, string id, IReadOnlyList<ScoreItem> items, bool open)
        {
            if (items.Count == 0)
                return;
            var list = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
            var expander = new Expander { Header = new TextBlock { Text = title + " · " + items.Count, FontSize = 14.5, FontWeight = FontWeights.SemiBold }, Content = list, IsExpanded = open, Margin = new Thickness(0, 0, 0, 6) };
            AutomationProperties.SetAutomationId(expander, id);
            AutomationProperties.SetName(expander, title + ", " + items.Count);
            recStack.Children.Add(expander);
            foreach (var rec in items)
            {
                var row = new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC)),
                    BorderBrush = lineBrush,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 7, 10, 7),
                    Margin = new Thickness(0, 0, 0, 6)
                };
                var rowStack = new StackPanel();
                var top = new DockPanel();
                var pill = new Border
                {
                    Background = Brushes.White,
                    BorderBrush = lineBrush,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(7, 1, 7, 1)
                };
                pill.Child = new TextBlock
                {
                    Text = "+" + (rec.Max - rec.Earned) + " points · " + rec.Category,
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = muted
                };
                DockPanel.SetDock(pill, Dock.Right);
                top.Children.Add(pill);
                top.Children.Add(new TextBlock { Text = rec.Title, FontWeight = FontWeights.SemiBold, FontSize = 12.5 });
                rowStack.Children.Add(top);
                rowStack.Children.Add(new TextBlock
                {
                    Text = rec.NextTime,
                    FontSize = 12,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x33, 0x41, 0x55)),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 3, 0, 0)
                });
                row.Child = rowStack;
                list.Children.Add(row);
            }
        }

        Suggestions("Still to do in this lab", "ReportStillToDo", scorecard.StillToDo, true);
        if (scorecard.Comparable)
            Suggestions(LabScorecard.ProductionHeading, "ReportForProduction", scorecard.ForProduction, LabGoals.Of(DesignAnswers.Latest(_project.Answers)) == LabGoals.Production);
        if (recStack.Children.Count == 0)
            recStack.Children.Add(Muted("Every step is recorded, and every scored control is met."));

        ReportDashboardHost.Children.Add(GuideCard(recStack, "ReportRecommendationsCard"));

        // 3. Export bundle contents summary
        var bundleStack = new StackPanel();
        bundleStack.Children.Add(new TextBlock
        {
            Text = "Included in Export report (.zip)",
            FontSize = 14.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 6)
        });
        var bundleLines = new[]
        {
            ("report.html", "Interactive offline HTML report with PKI Security Posture gauge, Scorecard breakdown, Sequential As-Built Guide, Inventory, Template Matrix, Scripts Manifest and reviewed evidence references."),
            ("report.md & RUNBOOK.md", "Complete Markdown lab report plus standalone step-by-step As-Built Guide in exact execution sequence (" + runbook.Steps.Count + " steps)."),
            ("scripts/ (" + runbook.Scripts.Count + " scripts + SHA256SUMS.txt)", "Every PowerShell script required by this design in numbered sequence (even if not manually downloaded in individual steps)" + (runbook.TargetJson is not null ? ", plus lab-directory.target.json." : ".")),
            ("Reviewed references", "Lab files, imported observations, raw logs and ceremony forms stay local. Notes stay local unless you include them when you export.")
        };
        foreach (var (itemName, itemDesc) in bundleLines)
        {
            var line = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4), FontSize = 12.5 };
            line.Inlines.Add(new System.Windows.Documents.Run("✓ " + itemName + ": ") { FontWeight = FontWeights.SemiBold, Foreground = TealInk });
            line.Inlines.Add(new System.Windows.Documents.Run(itemDesc) { Foreground = muted });
            bundleStack.Children.Add(line);
        }

        ReportDashboardHost.Children.Add(GuideCard(bundleStack, "ReportBundlePreview"));

        // 4. Sequential As-Built Guide overview (collapsible list)
        var guideStack = new StackPanel();
        var recordedCount = runbook.Steps.Count(s => s.Availability == ModuleAvailability.Recorded);
        guideStack.Children.Add(new TextBlock
        {
            Text = "Sequential as-built guide (" + recordedCount + " of " + runbook.Steps.Count + " steps recorded)",
            FontSize = 14.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 6)
        });
        string? lastGroup = null;
        foreach (var step in runbook.Steps)
        {
            if (!string.Equals(lastGroup, step.GroupTitle, StringComparison.Ordinal))
            {
                lastGroup = step.GroupTitle;
                guideStack.Children.Add(new TextBlock
                {
                    Text = step.GroupTitle.ToUpperInvariant(),
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = muted,
                    Margin = new Thickness(0, 6, 0, 3)
                });
            }

            var isDone = step.Availability == ModuleAvailability.Recorded;
            var row = new DockPanel { Margin = new Thickness(0, 1, 0, 3) };
            var rightBadge = new TextBlock
            {
                Text = isDone ? "✓ Recorded" : step.Availability == ModuleAvailability.InPlace ? LabInPlace.Label : step.Availability.ToString(),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = isDone ? TealInk : muted,
                Margin = new Thickness(8, 0, 0, 0)
            };
            DockPanel.SetDock(rightBadge, Dock.Right);
            row.Children.Add(rightBadge);
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12.5 };
            text.Inlines.Add(new System.Windows.Documents.Run(step.Number + ". " + step.Title) { FontWeight = FontWeights.SemiBold });
            if (step.Targets.Count > 0)
                text.Inlines.Add(new System.Windows.Documents.Run("  ·  " + string.Join(", ", step.Targets)) { Foreground = muted, FontSize = 11.5 });
            if (!string.IsNullOrWhiteSpace(step.ScriptBundlePath))
                text.Inlines.Add(new System.Windows.Documents.Run("  (" + Path.GetFileName(step.ScriptBundlePath) + ")") { Foreground = muted, FontSize = 11.5 });
            row.Children.Add(text);
            guideStack.Children.Add(row);
        }

        ReportDashboardHost.Children.Add(GuideCard(guideStack, "ReportRunbookOverview"));
        AddProductionOffer();
    }

    private void SaveHtml_Click(object sender, RoutedEventArgs e)
    {
        if (_project is null || string.IsNullOrEmpty(_projectPath))
            return;
        var directory = Path.GetDirectoryName(_projectPath);
        if (string.IsNullOrEmpty(directory))
            return;
        var html = BuildRecordHtml();
        if (html is null)
            return;
        var recordPath = Path.Combine(directory, "record.html");
        var reportPath = Path.Combine(directory, "report.html");
        File.WriteAllText(recordPath, html, new UTF8Encoding(false));
        File.WriteAllText(reportPath, html, new UTF8Encoding(false));
        StatusText.Text = "HTML report written to " + recordPath;
    }

    private void ExportRecord_Click(object sender, RoutedEventArgs e)
    {
        if (_project is null || string.IsNullOrEmpty(_projectPath))
            return;
        var dialog = new SaveFileDialog
        {
            Filter = "Report bundle (*.zip)|*.zip",
            FileName = _project.Name + " - report.zip",
            Title = "Export lab report and generated scripts"
        };
        if (dialog.ShowDialog(this) != true)
            return;
        var plan = JourneyPlanner.Plan(_workspace.Journeys, _project);
        var templatePath = Path.Combine(AppContext.BaseDirectory, "Report", "LabRecord.html");
        if (!File.Exists(templatePath))
        {
            StatusText.Text = "The lab record template is missing from this build.";
            return;
        }
        var template = File.ReadAllText(templatePath);
        var runbook = LabRunbook.Build(_project, plan, _workspace.ContentRoot);
        if (AskExportNotes() is not { } includeNotes)
            return;
        IReadOnlyList<string> leftOut;
        try
        {
            leftOut = LabRecordPackage.Export(_projectPath, dialog.FileName, template, _workspace.Journeys, _workspace.Citations, _workspace.ContentRoot, runbook, includeNotes);
        }
        catch (InvalidOperationException error)
        {
            StatusText.Text = error.Message;
            return;
        }
        var scriptCount = runbook.Scripts.Count;
        StatusText.Text = leftOut.Count == 0
            ? "Exported report bundle (" + scriptCount + " scripts, HTML, Markdown, Runbook) to " + dialog.FileName
            : "Exported report bundle (" + scriptCount + " scripts) to " + dialog.FileName + ". Local files omitted: " + leftOut.Count;
        ShowSaved("Exported lab report", scriptCount + " scripts + HTML report + sequential Runbook bundled into " + Path.GetFileName(dialog.FileName) + ".");
    }

    private string? BuildRecordHtml(DateTimeOffset? timestamp = null, IReadOnlyList<PlannedModule>? existingPlan = null)
    {
        if (_project is null)
            return null;
        var templatePath = Path.Combine(AppContext.BaseDirectory, "Report", "LabRecord.html");
        if (!File.Exists(templatePath))
        {
            StatusText.Text = "The lab record template is missing from this build.";
            return null;
        }

        if (existingPlan is null)
            RefreshReport();
        var plan = existingPlan ?? JourneyPlanner.Plan(_workspace.Journeys, _project);
        return LabRecordHtml.Write(File.ReadAllText(templatePath), _project, _workspace.Citations, timestamp ?? DateTimeOffset.Now, plan, _workspace.ContentRoot, ReportHasNotes);
    }
}
