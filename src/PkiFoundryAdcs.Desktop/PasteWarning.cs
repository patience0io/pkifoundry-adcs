using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace PkiFoundryAdcs.Desktop;

/// <summary>
/// A small amber note with a "!" badge, shown once wherever Foundry offers commands to copy: paste them into a
/// plain-text editor and read them before they reach a shell.
/// </summary>
internal static class PasteWarning
{
    public const string Text =
        "Paste into Notepad first, not straight into PowerShell. Read the commands there, then copy them into the shell. A paste into a shell runs as it lands, before you can check it.";

    public static Border Create(Thickness margin)
    {
        var ink = (Brush)Application.Current.FindResource("BannerInk");
        var badge = new Border
        {
            Width = 18,
            Height = 18,
            CornerRadius = new CornerRadius(9),
            Background = Frozen(Color.FromRgb(0xB2, 0x6B, 0x00)),
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 0, 8, 0),
            Child = new TextBlock
            {
                Text = "!",
                Foreground = Brushes.White,
                FontWeight = FontWeights.Bold,
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        var text = new TextBlock { Text = Text, Foreground = ink, TextWrapping = TextWrapping.Wrap, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAutomationId(text, "PasteWarning");
        var row = new DockPanel();
        DockPanel.SetDock(badge, Dock.Left);
        row.Children.Add(badge);
        row.Children.Add(text);
        return new Border
        {
            Background = (Brush)Application.Current.FindResource("Banner"),
            BorderBrush = Frozen(Color.FromRgb(0xE8, 0xD9, 0xA8)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 7, 12, 7),
            Margin = margin,
            Child = row
        };
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
