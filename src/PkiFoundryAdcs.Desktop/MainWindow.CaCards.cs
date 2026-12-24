using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

public partial class MainWindow
{
    private const string KeyIcon = "\uE8D7";
    private const string DateIcon = "\uE787";
    private const string DeviceIcon = "\uE950";

    private TextBlock CaIcon(string glyph, double size = 17) => new()
    {
        Text = glyph, FontSize = size, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
        VerticalAlignment = VerticalAlignment.Center, Foreground = TealInk, Margin = new Thickness(0, 0, 8, 0)
    };

    private static string ProfileTitle(HardenedProfile profile) => profile switch
    {
        HardenedProfile.Fips => "Hardened + FIPS 140-3",
        HardenedProfile.HighAssurance => "High Assurance",
        _ => "Hardened"
    };

    private Button SecurityCard(HardenedProfile profile, bool selected)
    {
        var title = ProfileTitle(profile);
        var (glyph, subtitle) = profile switch
        {
            HardenedProfile.Fips => ("\uEB95", "Module coverage · Approved mode"),
            HardenedProfile.HighAssurance => ("\uE72E", "Dedicated HSM · Level 3+ · restore required"),
            _ => ("\uEA18", "TPM, vTPM or HSM")
        };
        var header = new DockPanel();
        var check = SelectionMark(selected, withHelp: true);
        DockPanel.SetDock(check, Dock.Right);
        header.Children.Add(check);
        header.Children.Add(CaIcon(glyph));
        header.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
        var body = new StackPanel();
        body.Children.Add(header);
        var hint = Muted(subtitle, 12);
        hint.Margin = new Thickness(0, 5, 0, 0);
        body.Children.Add(hint);
        return SelectionCard(body, selected, "Profile_" + profile, "Profile-" + profile, title,
            (selected ? "Selected · " : "") + subtitle, subtitle);
    }

    private static string StorageLabel(KeyDevice device) => device switch
    {
        KeyDevice.VirtualTpm => "Virtual TPM", KeyDevice.PhysicalTpm => "Physical TPM",
        KeyDevice.PhysicalHsm => "Physical HSM", KeyDevice.CloudHsm => "Cloud HSM",
        KeyDevice.Software => "Software", KeyDevice.Simulator => "Simulator",
        KeyDevice.BoundLater => "Bound later", _ => "Choose device"
    };

    private void BuildLabCaCards(Panel panel, IReadOnlyDictionary<string, string> answers, DesignerChange change)
    {
        var source = IsStarting(panel) ? null : _project;
        var preview = HardenedDesigner.Preview(source, answers, null);
        // Reuse the popup's edit buffer. Only ordinary design answers are committed to this lab.
        BuildCaCards(panel, preview, new(new(), []), (edited, focus, family, size) =>
            change(focus, before =>
            {
                var next = LabCaChoices.Apply(before, edited.Overrides);
                return family == null || size == null ? next :
                    LabDesigner.ApplyAnswer(_workspace.Catalog, next, DesignAnswers.KeySizeQuestion(family), size);
            }));
    }

    private void BuildCaCards(Panel panel, LabProject preview, HardenedDesign design,
        Action<HardenedDesign, string, string?, string?> update)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        panel.Children.Add(SectionHeading("CA keys and validity", "", null, false));
        var paths = HardenedLab.Preview(preview).GroupBy(c => c.Target.Family).ToList();
        var cards = new Grid { Margin = new Thickness(0, 0, -10, 0) };
        foreach (var path in paths)
            cards.Children.Add(HierarchyCard(preview, design, path.ToArray(), today, update));

        // Match the three family cards on wide screens. Expanded details only size their own row.
        void ArrangeCards()
        {
            var columns = Math.Min(paths.Count, cards.ActualWidth >= 1140 ? 3 : cards.ActualWidth >= 820 ? 2 : 1);
            if (columns == cards.ColumnDefinitions.Count) return;
            cards.ColumnDefinitions.Clear();
            cards.RowDefinitions.Clear();
            for (var i = 0; i < columns; i++) cards.ColumnDefinitions.Add(new ColumnDefinition());
            for (var i = 0; i < cards.Children.Count; i++)
            {
                if (i % columns == 0) cards.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetColumn(cards.Children[i], i % columns);
                Grid.SetRow(cards.Children[i], i / columns);
            }
        }
        ArrangeCards();
        cards.SizeChanged += (_, _) => ArrangeCards();
        panel.Children.Add(cards);
    }

    private Border HierarchyCard(LabProject preview, HardenedDesign design, CaIdentity[] group, DateOnly today,
        Action<HardenedDesign, string, string?, string?> update)
    {
        var family = group[0].Target.Family;
        var term = CaTerm.For(preview, group[0].Target);
        var algorithms = string.Join(" → ", group.OrderBy(c => c.Target.Tier).Select(c => c.Algorithm).Distinct());
        var hardened = CaPreflight.Applies(preview);
        var answers = DesignAnswers.Latest(preview.Answers);
        var plan = LabInventory.Plan(preview);
        var shared = !hardened && (LabHsm.IsOn(answers) || LabKeyStorage.IsQuasiHardware(answers));
        CapabilityResult Discovery(CaIdentity ca)
        {
            if (hardened) return ReadDevice(preview, ca);
            var machine = LabCa.Machine(plan, HardenedLab.ModuleFor(preview, ca.Target)!)!;
            var read = ObservationStore.ExactReadinessFor(preview, machine);
            var tpm = read?.Tpm;
            return new CapabilityResult(null, LabKeyStorage.TpmSupport(ca.Algorithm, tpm), null, null, [])
                { Tpm = tpm, ObservedAt = read?.ObservedAt };
        }
        var facts = group.ToDictionary(c => c.Target, Discovery);
        var now = DateTimeOffset.UtcNow;
        var states = group.ToDictionary(c => c.Target.Tier, c => CaState.Read(preview, c, now));
        var hyperV = LabEnvironment.Hosting(DesignAnswers.Latest(preview.Answers)) == LabEnvironment.HostingHyperV;
        var body = new StackPanel();
        void EditTerm(string focus) => EditCaTerm(design, group, term, facts, states, today, hardened,
            (next, size) => update(next, focus, family, size));

        var devices = new List<(string Label, string? Needed)>();
        string? pendingProvider = null;
        var size = MediaCard(KeyIcon, algorithms, "Algorithm-" + family);
        size.Name = "Size_" + family;
        size.ToolTip = "Change the key size and certificate lifetimes for this hierarchy";
        size.Click += (_, _) => EditTerm(size.Name);
        size.HorizontalAlignment = HorizontalAlignment.Left;
        size.Margin = new Thickness(0, 5, 0, 0);
        body.Children.Add(size);
        var notes = new List<string>();
        foreach (var ca in group.OrderBy(c => c.Target.Tier))
        {
            var target = ca.Target;
            var local = design.Overrides.SingleOrDefault(o => o.Target == target) ?? new(target);
            var id = family + target.Tier;
            var module = HardenedLab.ModuleFor(preview, target)!;
            var config = HardenedLab.Configuration(preview, module);
            var state = states[target.Tier];
            DateOnly? installed = state.Install == null ? null : state.Start;
            var machine = LabCa.Machine(plan, module)!;
            string? TargetProblem(KeyDevice device) => LabCaChoices.DeviceProblem(preview, machine, device);
            var discovery = facts[target];
            var issues = hardened ? HardenedDesigner.Conflicts(design, target, ca.Provider, ca.Algorithm, hyperV, today, discovery, term, installed, state.Observed ? state.Expiry : null)
                : Array.Empty<string>();
            var reason = config != null ? HardenedDesigner.DeviceReason(config.Requirements, target, ca.Provider?.Device ?? KeyDevice.Unknown, discovery)
                : ca.Provider == null ? "Choose a provider." : null;
            reason ??= TargetProblem(ca.Provider?.Device ?? KeyDevice.Unknown);
            if (!hardened) reason ??= LabCa.TpmProblem(preview, plan, module);
            if (state.Problem is { } warning && !notes.Contains(warning)) notes.Add(warning);
            var name = target.Tier == CaTier.Root ? "Root CA" : "Issuing CA";
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var years = term.Years(target.Tier);
            var expiry = MediaCard(DateIcon, years == 1 ? "1 year" : $"{years} years", "Term-" + id);
            expiry.Name = "Term_" + id;
            expiry.MinWidth = 84;
            expiry.ToolTip = config == null || state.Observed ? state.Summary : term.Describe(config, installed ?? today);
            AutomationProperties.SetName(expiry, name + " · " + years + " years");
            expiry.Click += (_, _) => EditTerm(expiry.Name);
            DockPanel.SetDock(expiry, Dock.Right);
            row.Children.Add(expiry);

            var labelText = ca.Provider is { Device: KeyDevice.Unknown } providerChoice
                ? providerChoice.Name == LabKeyStorage.TpmName ? "TPM" : "Hardware"
                : StorageLabel(ca.Provider?.Device ?? KeyDevice.Unknown);
            if (ca.Provider?.Device is KeyDevice.VirtualTpm or KeyDevice.PhysicalTpm
                && (machine.Source == MachineSource.Existing || !LabEnvironment.IsVirtualized(LabEnvironment.Hosting(answers)))
                && ObservationStore.ExactReadinessFor(preview, machine) is not { Synthetic: false, KeyReadiness.Capabilities.Platform: LabPlatform.HyperV or LabPlatform.Vmware or LabPlatform.Physical })
                notes.Add(ca.Host + " · Confirm the TPM type with machine readiness.");
            var needsHsm = config?.Requirements.Custody == CustodyRequirement.DedicatedHsm || family == "pqc" && hardened;
            var needed = reason == null ? null : needsHsm ? "HSM" : "device";
            var action = needed == null ? null : "Choose " + needed;
            devices.Add((action ?? (ca.Provider?.Device switch
            {
                KeyDevice.VirtualTpm => "vTPM",
                KeyDevice.PhysicalTpm => "TPM",
                _ => labelText
            }), needed));
            var storage = MediaCard(ca.Provider?.Device == KeyDevice.Software ? TemplateGlyph : DeviceIcon,
                action ?? labelText, "Edit_" + id);
            storage.Name = "Edit_" + id;
            storage.MinWidth = 122;
            storage.ToolTip = reason ?? (hardened ? $"{ca.Provider?.Name}\n{HardenedDesigner.Guidance(ca.Provider!)}" : ca.Provider?.Name);
            AutomationProperties.SetName(storage, name + " · " + AutomationProperties.GetName(storage));
            if (reason != null) storage.Foreground = PendingInk;
            if (shared) Explain(storage, "This lab uses a shared simulator or key binding workflow. Change that workflow to edit devices separately.");
            else storage.Click += (_, _) => EditDevice(design, local, ca, discovery, hyperV, hardened, term.IssuingYears != null, TargetProblem,
                next => update(next, storage.Name, null, null));
            DockPanel.SetDock(storage, Dock.Right);
            row.Children.Add(storage);
            var title = new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            title.Inlines.Add(new System.Windows.Documents.Run("   " + ca.Host)
                { Foreground = (Brush)FindResource("Muted"), FontWeight = FontWeights.Normal, FontSize = 11.5 });
            if (reason == null && ca.Provider is { } hsm && (hsm.Device is KeyDevice.PhysicalHsm or KeyDevice.CloudHsm || hsm.Api == "csp"))
            {
                var label = new StackPanel();
                label.Children.Add(title);
                var provider = Muted(hsm.Api.ToUpperInvariant() + " · " + (CspKspCatalog.Find(hsm.Name)?.Vendor ?? hsm.Name), 11.5);
                provider.TextTrimming = TextTrimming.CharacterEllipsis;
                provider.TextWrapping = TextWrapping.NoWrap;
                provider.ToolTip = hsm.Name;
                label.Children.Add(provider);
                row.Children.Add(label);
            }
            else row.Children.Add(title);
            body.Children.Add(row);
            if (needsHsm && ca.Provider == null) pendingProvider = reason;
            else if (reason != null || issues.Count > 0)
            {
                var detail = reason ?? issues[0];
                if (!notes.Contains(detail)) notes.Add(detail);
            }
        }
        // A pending HSM is visible in the collapsed header. Expand for other warnings.
        var expandForReview = notes.Count > 0;
        if (pendingProvider != null) notes.Add(pendingProvider);
        if (notes.Count > 0)
        {
            var alert = Muted(string.Join(" · ", notes), 12);
            alert.Foreground = PendingInk;
            body.Children.Add(alert);
        }
        var heading = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 22, 0) };
        var expander = new Expander { Header = heading, Content = body, IsExpanded = expandForReview || _openCaCards.Contains(family),
            HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var mixed = devices.Distinct().Count() > 1;
        var duration = $"Root {term.RootYears} yr" + (term.IssuingYears is { } yearsIssued ? $" · Issuer {yearsIssued} yr" : "");
        var keyIcon = CaIcon(KeyIcon);
        heading.Children.Add(keyIcon);
        var keyTitle = new TextBlock { Text = algorithms, FontWeight = FontWeights.SemiBold, FontSize = 14, Foreground = TealInk };
        heading.Children.Add(keyTitle);
        Border DeviceBadge(int index, string text) => devices[index].Needed != null
            ? Pill(text, (Brush)FindResource("Banner"), (Brush)FindResource("BannerInk"))
            : Pill(text, StepBadge, TealInk);
        var summary = devices[0].Label + " · " + duration;
        if (mixed)
        {
            string Role(int index, string name, int? years) =>
                $"{name} {(devices[index].Needed is { } item ? "needs " + item : devices[index].Label)} · {years} yr";
            var root = Role(0, "Root", term.RootYears);
            var issuer = Role(1, "Issuer", term.IssuingYears);
            summary = root + "   " + issuer;
            heading.Children.Add(DeviceBadge(0, root));
            heading.Children.Add(DeviceBadge(1, issuer));
        }
        else
        {
            var badge = DeviceBadge(0, devices[0].Label);
            heading.Children.Add(badge);
            var dates = Muted(duration, 12);
            dates.Margin = new Thickness(6, 0, 0, 0);
            dates.VerticalAlignment = VerticalAlignment.Center;
            heading.Children.Add(dates);
            // Share the family name when the root and issuer use different ML-DSA parameter sets.
            // Keep the full chain in the editor, the explanation and the accessible name.
            if (family == "pqc" && algorithms.Contains(" → ML-DSA-"))
            {
                var compact = algorithms.Replace(" → ML-DSA-", "→");
                keyTitle.ToolTip = algorithms;
                expander.SizeChanged += (_, e) =>
                {
                    var narrow = e.NewSize.Width < 460;
                    keyTitle.Text = narrow ? compact : algorithms;
                    dates.Text = narrow ? $"Root {term.RootYears}y · Issuer {term.IssuingYears}y" : duration;
                    // Leave room for the help button at the three-column breakpoint.
                    var gap = e.NewSize.Width < 360 ? 4 : 8;
                    keyIcon.Margin = new Thickness(0, 0, gap, 0);
                    badge.Margin = new Thickness(gap, 0, 0, 0);
                    badge.Padding = new Thickness(gap, 2, gap, 2);
                };
            }
        }
        if (notes.Count > 0)
        {
            expander.ToolTip = string.Join(" · ", notes);
            AutomationProperties.SetHelpText(expander, (string)expander.ToolTip);
        }
        AutomationProperties.SetName(expander, $"{algorithms} · {summary}");
        AutomationProperties.SetAutomationId(expander, "CaCard-" + family);
        expander.Expanded += (_, _) => _openCaCards.Add(family);
        expander.Collapsed += (_, _) => _openCaCards.Remove(family);
        var card = WithHelp(expander, CaHelp(algorithms, term, group, devices, hardened));
        return new Border { Child = card, VerticalAlignment = VerticalAlignment.Top, Background = Brushes.White, BorderBrush = (Brush)FindResource("Line"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 8, 10, 8),
            Margin = new Thickness(0, 0, 10, 6) };
    }

    private void CaPopup(string title, string subtitle, string icon, Func<StackPanel, Func<string?>> build, string action = "Apply", bool showCancel = true)
    {
        var layout = new DockPanel { Margin = new Thickness(22, 20, 22, 16) };
        var dialog = new Window
        {
            Title = title, Owner = this, Width = Math.Min(630, SystemParameters.WorkArea.Width),
            MaxHeight = Math.Min(780, SystemParameters.WorkArea.Height - 16), SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Brushes.White, Content = layout, ShowInTaskbar = false
        };
        AutomationProperties.SetAutomationId(dialog, "CaPopup");
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        header.Children.Add(CaIcon(icon, 24));
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 19 });
        text.Children.Add(Muted(subtitle, 12.5));
        header.Children.Add(text);
        DockPanel.SetDock(header, Dock.Top);
        layout.Children.Add(header);
        var footer = new DockPanel { Margin = new Thickness(0, 16, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        var cancel = new Button { Content = "Cancel", IsCancel = true, Style = Chip("ChipButtonMuted"), Margin = new Thickness(0, 0, 8, 0) };
        var save = new Button { Content = action, Style = Chip("ChipButtonPrimary"), Padding = new Thickness(20, 7, 20, 7) };
        AutomationProperties.SetAutomationId(save, "ApplyKeys");
        AutomationProperties.SetAutomationId(cancel, "CancelKeys");
        if (showCancel) buttons.Children.Add(cancel);
        else save.IsCancel = true;
        buttons.Children.Add(save);
        DockPanel.SetDock(buttons, Dock.Right);
        footer.Children.Add(buttons);
        var error = Muted("", 12);
        error.Foreground = (Brush)FindResource("ErrorInk");
        error.Margin = new Thickness(0, 0, 10, 0);
        footer.Children.Add(error);
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);
        var body = new StackPanel();
        layout.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var apply = build(body);
        save.Click += (_, _) =>
        {
            if (apply() is { } problem) error.Text = problem;
            else dialog.DialogResult = true;
        };
        dialog.ShowDialog();
    }
}
