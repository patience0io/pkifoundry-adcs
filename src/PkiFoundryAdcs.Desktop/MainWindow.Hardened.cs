using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

public partial class MainWindow
{
    private HardenedDesign? _startingKeys;
    private HardenedDesign? _draftKeys;

    private HardenedDesign? KeysFor(IReadOnlyDictionary<string, string> answers, bool starting)
    {
        if (LabDesigner.Architecture(answers) != LabPresets.Hardened) return null;
        var design = starting ? _startingKeys : _draftKeys ?? _project?.Hardened?.Design;
        if (!starting && design == null && (_project == null ||
            LabDesigner.Architecture(DesignAnswers.Latest(_project.Answers)) == LabPresets.Hardened))
            return null; // Explicit adoption for legacy labs.
        var existing = !starting && _project?.Hardened != null ? LabHierarchies.All(_project) : null;
        return HardenedDesigner.StartTerms(design ?? HardenedDesigner.Default, answers,
            DateOnly.FromDateTime(DateTime.UtcNow), existing);
    }

    private static void Explain(Control control, string reason)
    {
        control.IsEnabled = false;
        control.ToolTip = reason;
        ToolTipService.SetShowOnDisabled(control, true);
        AutomationProperties.SetHelpText(control, reason);
    }

    private static TextBox KeyField(Panel panel, string title, string? value)
    {
        var box = new TextBox { Text = value ?? "", MinWidth = 160, Margin = new Thickness(0, 2, 0, 6) };
        AutomationProperties.SetName(box, title);
        panel.Children.Add(new Label { Content = title, Target = box });
        panel.Children.Add(box);
        return box;
    }

    private ComboBox Pick<T>(Panel panel, string title, T selected, Func<T, string?>? disabled = null)
        where T : struct, Enum
    {
        var box = new ComboBox { MinWidth = 160 };
        AutomationProperties.SetName(box, title);
        panel.Children.Add(new Label { Content = title, Target = box });
        panel.Children.Add(box);
        foreach (var option in Enum.GetValues<T>())
        {
            var label = option.ToString();
            var item = new ComboBoxItem { Content = label, Tag = option };
            AutomationProperties.SetAutomationId(item, typeof(T).Name + "-" + option);
            if (disabled?.Invoke(option) is { } reason)
            {
                Explain(item, reason);
                panel.Children.Add(Muted(label + " · " + reason, 12));
            }
            box.Items.Add(item);
            if (selected.Equals(option)) box.SelectedItem = item;
        }
        return box;
    }

    private static T Picked<T>(ComboBox box) => (T)((ComboBoxItem)box.SelectedItem).Tag;

    private static CapabilityResult ReadDevice(LabProject preview, CaIdentity ca) =>
        KeyReadiness.Evaluate(preview, HardenedLab.ModuleFor(preview, ca.Target)!, DateTimeOffset.UtcNow,
            HardenedDesigner.DiscoveryAge, ca.Provider?.Setup?.Host);

    private void BuildHardened(Panel panel, IReadOnlyDictionary<string, string> answers, DesignerChange change)
    {
        var starting = IsStarting(panel);
        var source = starting ? null : _project;
        void Update(HardenedDesign next, string focus, string? family = null, string? algorithm = null)
        {
            if (starting) _startingKeys = next;
            else _draftKeys = next;
            change(focus, before => family == null || algorithm == null ? new(before) :
                LabDesigner.ApplyAnswer(_workspace.Catalog, before, DesignAnswers.KeySizeQuestion(family), algorithm));
        }
        var design = KeysFor(answers, starting);
        panel.Children.Add(SectionHeading("Security profile", "", null, false));
        if (source != null && source.Seals.Any(s => (s.ModuleId is "design-choices" or "lab-ksp" or "lab-network-ports" or "lab-vms" or LabVmware.Module or LabSeals.Closeout
            || LabCa.IsCaStep(s.ModuleId)) && LabSeals.IsSealed(source, s.ModuleId)))
        {
            panel.Children.Add(Muted("Review and break affected seals before changing the Hardened design.", 12));
            return;
        }
        if (design == null)
        {
            var old = string.Join(" · ", HardenedLab.Preview(source!).Select(c => c.Host + " " + c.Provider?.Name));
            panel.Children.Add(Muted("Legacy choices retained. Review the inherited providers before adopting Hardened. " + old, 12));
            var adopt = new Button { Content = "Review inherited providers under Hardened", Name = "AdoptHardened" };
            adopt.Click += (_, _) => Update(new(new(), []), "Profile_Hardened");
            panel.Children.Add(adopt);
            return;
        }
        var preview = HardenedDesigner.Preview(source, answers, design);
        var profiles = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, -10, 2) };
        panel.Children.Add(profiles);
        foreach (var profile in Enum.GetValues<HardenedProfile>())
        {
            var card = SecurityCard(profile, profile == design.Policy.Profile);
            card.Click += (_, _) =>
            {
                var next = HardenedDesigner.ChangeProfile(preview, profile, DateOnly.FromDateTime(DateTime.UtcNow));
                if (next != design) Update(next, card.Name);
            };
            profiles.Children.Add(WithHelp(card, ProfileHelp(profile)));
        }
        BuildCaCards(panel, preview, design, Update);
    }

    private void KeyDialog(string title, Func<StackPanel, Func<string?>> build, string action)
    {
        var body = new StackPanel { Margin = new Thickness(20) };
        var dialog = new Window
        {
            Title = title, Owner = this, Width = 620, Height = Math.Min(720, SystemParameters.WorkArea.Height),
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
        };
        var save = build(body);
        var error = Muted("", 13);
        body.Children.Add(error);
        var apply = new Button { Content = action, Margin = new Thickness(0, 10, 0, 0) };
        AutomationProperties.SetAutomationId(apply, "ApplyKeys");
        apply.Click += (_, _) =>
        {
            if (save() is { } reason) error.Text = reason;
            else dialog.DialogResult = true;
        };
        body.Children.Add(apply);
        dialog.ShowDialog();
    }

}
