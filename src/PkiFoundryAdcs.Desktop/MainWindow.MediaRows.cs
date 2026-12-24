using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

/// <summary>
/// One row per machine group on the Hyper-V and VMware host settings: a small [VM template | ISO] card choice on the
/// left, then the path and Browse. Only the groups the inventory has get a row.
/// </summary>
public partial class MainWindow
{
    private const string TemplateGlyph = "\uE7B8";
    private const string IsoGlyph = "\uE958";

    /// <summary>What a media row holds: the choice, the template path, the ISO path, and an optional snapshot.</summary>
    private sealed class MediaRowState
    {
        public required MachineGroup Group { get; init; }

        public string Media { get; set; } = LabMedia.Template;

        public required TextBox TemplateBox { get; init; }

        public required TextBox IsoBox { get; init; }

        public TextBox? SnapshotBox { get; init; }
    }

    /// <param name="templateFilter">The Browse filter for the template, such as Virtual hard disk (*.vhdx)|*.vhdx.</param>
    /// <param name="templateBlocked">Why this group cannot use a template, or null when it can.</param>
    /// <param name="snapshot">VMware only: the snapshot box's value, shown under the template path.</param>
    private MediaRowState MediaRow(
        StackPanel stack,
        string idPrefix,
        MachineGroup group,
        string media,
        string templateLabel,
        string? templateValue,
        string templateFilter,
        string templateHelp,
        string isoValue,
        string? templateBlocked = null,
        string? snapshot = null,
        Action? changed = null)
    {
        var muted = (Brush)FindResource("Muted");
        var title = new TextBlock { Text = group.Title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 0) };
        stack.Children.Add(title);
        stack.Children.Add(new TextBlock { Text = group.Hint, Foreground = muted, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 5) });

        TextBox Box(string id, string value, string name)
        {
            var box = new TextBox { Text = value, Padding = new Thickness(4, 3, 4, 3), VerticalContentAlignment = VerticalAlignment.Center };
            AutomationProperties.SetAutomationId(box, id);
            AutomationProperties.SetName(box, name);
            return box;
        }

        var templateBox = Box(idPrefix + "Template-" + group.Id, templateValue ?? "", group.Title + " " + templateLabel);
        var isoBox = Box(idPrefix + "Iso-" + group.Id, isoValue, group.Title + " ISO");
        TextBox? snapshotBox = snapshot is null ? null : Box(idPrefix + "Snapshot-" + group.Id, snapshot, group.Title + " template snapshot");
        var state = new MediaRowState
        {
            Group = group,
            Media = templateBlocked is null ? LabMedia.Normalize(media) : LabMedia.Iso,
            TemplateBox = templateBox,
            IsoBox = isoBox,
            SnapshotBox = snapshotBox
        };

        var templateCard = MediaCard(TemplateGlyph, "VM template", idPrefix + "Media-" + group.Id + "-template");
        var isoCard = MediaCard(IsoGlyph, "ISO", idPrefix + "Media-" + group.Id + "-iso");
        templateCard.ToolTip = templateBlocked ?? "Clone each VM from a sysprepped, patched template: identical VMs in minutes, and easy to rebuild. Recommended.";
        isoCard.ToolTip = "Each VM gets a new empty disk and boots the ISO. You install Windows, and its updates, in every VM yourself.";
        templateCard.IsEnabled = templateBlocked is null;

        var cards = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        cards.Children.Add(templateCard);
        cards.Children.Add(isoCard);

        var browse = new Button { Content = "Browse…", Style = Chip("ChipButtonMuted"), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAutomationId(browse, idPrefix + "Browse-" + group.Id);
        var pathHost = new Grid { VerticalAlignment = VerticalAlignment.Center };
        pathHost.Children.Add(templateBox);
        pathHost.Children.Add(isoBox);

        var row = new DockPanel();
        DockPanel.SetDock(cards, Dock.Left);
        DockPanel.SetDock(browse, Dock.Right);
        row.Children.Add(cards);
        row.Children.Add(browse);
        row.Children.Add(pathHost);
        stack.Children.Add(row);

        StackPanel? snapshotRow = null;
        if (snapshotBox is not null)
        {
            snapshotRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            snapshotRow.Children.Add(new TextBlock { Text = "Snapshot", Foreground = muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            snapshotBox.MinWidth = 220;
            snapshotRow.Children.Add(snapshotBox);
            snapshotRow.Children.Add(new TextBlock
            {
                Text = "taken after Sysprep shut the template down. The VMs are cloned from it.",
                Foreground = muted,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            });
            stack.Children.Add(snapshotRow);
        }

        var hint = new TextBlock { Foreground = muted, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) };
        stack.Children.Add(hint);

        void Sync()
        {
            var iso = state.Media == LabMedia.Iso;
            Select(templateCard, !iso);
            Select(isoCard, iso);
            templateBox.Visibility = iso ? Visibility.Collapsed : Visibility.Visible;
            isoBox.Visibility = iso ? Visibility.Visible : Visibility.Collapsed;
            if (snapshotRow is not null)
                snapshotRow.Visibility = iso ? Visibility.Collapsed : Visibility.Visible;
            var help = iso
                ? "The Windows " + (group.IsClient ? "11" : "Server") + " ISO. Each VM boots it and you install Windows."
                : templateHelp;
            if (templateBlocked is not null)
                help = templateBlocked + " " + help;
            hint.Text = help;
        }

        templateCard.Click += (_, _) =>
        {
            state.Media = LabMedia.Template;
            Sync();
            changed?.Invoke();
        };
        isoCard.Click += (_, _) =>
        {
            state.Media = LabMedia.Iso;
            Sync();
            changed?.Invoke();
        };
        browse.Click += (_, _) =>
        {
            var iso = state.Media == LabMedia.Iso;
            var dialog = new OpenFileDialog
            {
                Filter = iso ? "Disc image (*.iso)|*.iso" : templateFilter,
                Title = group.Title + (iso ? " ISO" : " " + templateLabel)
            };
            if (dialog.ShowDialog(this) == true)
                (iso ? isoBox : templateBox).Text = dialog.FileName;
        };
        Sync();
        return state;
    }

    private Button MediaCard(string glyph, string text, string automationId)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new TextBlock
        {
            Text = glyph,
            FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0)
        });
        content.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button
        {
            Content = content,
            Style = Chip("ChipButtonMuted"),
            FontSize = 11.5,
            Height = 28,
            MinHeight = 28,
            MinWidth = 96,
            Padding = new Thickness(10, 0, 10, 0),
            Margin = new Thickness(0, 0, 4, 0),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetAutomationId(button, automationId);
        AutomationProperties.SetName(button, text);
        return button;
    }

    private void Select(Button card, bool selected) =>
        card.Style = Chip(selected ? "ChipButtonPrimary" : "ChipButtonMuted");

    /// <summary>
    /// The note under the media rows: templates are preferred, and an amber warning when an ISO group must take the
    /// ML-DSA update by hand. It follows the cards as they change.
    /// </summary>
    private (UIElement Element, Action Refresh) MediaNote(IReadOnlyList<MediaRowState> rows)
    {
        var host = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        var preferred = new TextBlock
        {
            Text = "\uE946  " + LabMedia.TemplatesPreferred,
            Foreground = (Brush)FindResource("Muted"),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap
        };
        var warning = new Border
        {
            Background = (Brush)FindResource("Banner"),
            BorderBrush = Freeze("#E8D9A8"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 6, 10, 6),
            Margin = new Thickness(0, 6, 0, 0),
            Child = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 }
        };
        AutomationProperties.SetAutomationId(warning, "MediaMlDsaWarning");
        host.Children.Add(preferred);
        host.Children.Add(warning);

        void Refresh()
        {
            var isoGroups = rows.Where(row => row.Media == LabMedia.Iso).Select(row => row.Group).ToList();
            var text = _project is null ? null : LabMedia.MlDsaWarning(DesignAnswers.Latest(_project.Answers), isoGroups);
            ((TextBlock)warning.Child).Text = text ?? "";
            warning.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        }

        Refresh();
        return (host, Refresh);
    }
}
