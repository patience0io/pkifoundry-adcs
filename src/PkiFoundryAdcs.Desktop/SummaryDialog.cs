using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace PkiFoundryAdcs.Desktop;

/// <summary>Shared read-only explanations for scripts and lab designer choices.</summary>
internal sealed class SummaryDialog
{
    private static readonly Brush Teal = Frozen("#0F5C5A");
    private static readonly Brush Tint = Frozen("#E6F1F0");
    private static readonly Brush TintLine = Frozen("#99C5C3");
    private static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private const string CodeGlyph = "\uE943";
    private static readonly Dictionary<string, string> KindGlyphs = new(StringComparer.Ordinal)
    {
        ["check"] = "\uE9D5",
        ["read"] = "\uE7B3",
        ["install"] = "\uE896",
        ["configure"] = "\uE713",
        ["directory"] = "\uE716",
        ["policy"] = "\uEA18",
        ["certificate"] = "\uEB95",
        ["key"] = "\uE8D7",
        ["network"] = "\uE968",
        ["files"] = "\uE8B7",
        ["schedule"] = "\uE823",
        ["prompt"] = "\uE765",
        ["service"] = "\uE895",
        ["vm"] = "\uE7F4",
        ["mail"] = "\uE715"
    };

    private readonly Window dialog;
    private readonly string prefix;
    private int pointIndex;
    public StackPanel Body { get; } = new() { Margin = new Thickness(32, 28, 32, 24) };
    public TextBlock Lead { get; }
    private static Brush Muted => (Brush)Application.Current.FindResource("Muted");

    public SummaryDialog(Window owner, string id, string section, string title, string lead,
        FrameworkElement icon, UIElement? meta = null)
    {
        prefix = id;
        dialog = new Window
        {
            Title = section + " · " + title,
            Width = 600,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Background = Brushes.White,
            Owner = owner
        };
        AutomationProperties.SetAutomationId(dialog, prefix + "Dialog");

        Body.Children.Add(Header(section, title, icon, meta));
        Lead = new TextBlock
        {
            Text = lead,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 14,
            Foreground = (Brush)Application.Current.FindResource("Ink"),
            Margin = new Thickness(0, 20, 0, 0)
        };
        AutomationProperties.SetAutomationId(Lead, prefix + "Lead");
        Body.Children.Add(Lead);
    }

    public static TextBlock Symbol(string kind) => new()
    {
        Text = KindGlyphs.GetValueOrDefault(kind, CodeGlyph),
        FontFamily = IconFont, FontSize = 24, Foreground = Teal,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };

    private UIElement Header(string section, string heading, FrameworkElement icon, UIElement? meta)
    {
        var header = new DockPanel();
        var tile = new Border
        {
            Width = 52,
            Height = 52,
            CornerRadius = new CornerRadius(14),
            Background = Tint,
            BorderBrush = TintLine,
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 0, 16, 0),
            Child = new Border { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = icon }
        };
        DockPanel.SetDock(tile, Dock.Left);
        header.Children.Add(tile);

        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock
        {
            Text = section,
            Foreground = Teal,
            FontStyle = FontStyles.Italic,
            FontSize = 12.5
        });
        var title = new TextBlock
        {
            Text = heading,
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)Application.Current.FindResource("Ink"),
            TextWrapping = TextWrapping.Wrap
        };
        AutomationProperties.SetAutomationId(title, prefix + "Title");
        titles.Children.Add(title);

        if (meta != null) titles.Children.Add(meta);
        header.Children.Add(titles);
        return header;
    }

    public void AddPoint(string kind, string heading, string text)
    {
        var row = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        var icon = new Border
        {
            Width = 32,
            Height = 32,
            CornerRadius = new CornerRadius(16),
            Background = Tint,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 1, 14, 0),
            Child = new TextBlock
            {
                Text = KindGlyphs.GetValueOrDefault(kind, CodeGlyph),
                FontFamily = IconFont,
                FontSize = 15,
                Foreground = Teal,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);

        var body = new StackPanel();
        var title = new TextBlock { Text = heading, FontWeight = FontWeights.SemiBold, FontSize = 14, TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetAutomationId(title, prefix + "Point-" + pointIndex++);
        AutomationProperties.SetHelpText(title, text);
        body.Children.Add(title);
        body.Children.Add(new TextBlock { Text = text, Foreground = Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        row.Children.Add(body);
        Body.Children.Add(row);
    }

    public void AddTip(string text)
    {
        var ink = (Brush)Application.Current.FindResource("BannerInk");
        var row = new DockPanel();
        var bulb = new TextBlock
        {
            Text = "\uEA80",
            FontFamily = IconFont,
            FontSize = 16,
            Foreground = Frozen("#B26B00"),
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 1, 10, 0)
        };
        DockPanel.SetDock(bulb, Dock.Left);
        row.Children.Add(bulb);
        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = "Worth knowing", FontWeight = FontWeights.SemiBold, Foreground = ink });
        var note = new TextBlock { Text = text, Foreground = ink, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
        AutomationProperties.SetAutomationId(note, prefix + "WorthKnowing");
        body.Children.Add(note);
        row.Children.Add(body);
        Body.Children.Add(new Border
        {
            Background = (Brush)Application.Current.FindResource("Banner"),
            BorderBrush = Frozen("#E8D9A8"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 9, 14, 10),
            Margin = new Thickness(0, 20, 0, 0),
            Child = row
        });
    }

    public void Show(string hint)
    {
        Body.Children.Add(new Border
        {
            BorderBrush = (Brush)Application.Current.FindResource("Line"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Margin = new Thickness(0, 22, 0, 16)
        });
        Body.Children.Add(Footer(hint));

        dialog.Content = new ScrollViewer { Content = Body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        dialog.MaxHeight = SystemParameters.WorkArea.Height;
        UiScale.Apply(dialog);
        // A button's automation Invoke runs synchronously; opening on the next turn keeps a UI Automation client free.
        dialog.Dispatcher.BeginInvoke(() => dialog.ShowDialog());
    }

    private UIElement Footer(string hint)
    {
        var footer = new DockPanel { LastChildFill = true };
        var close = new Button
        {
            Content = "Got it",
            Style = (Style)Application.Current.FindResource("ChipButtonPrimary"),
            Padding = new Thickness(20, 7, 20, 7),
            IsDefault = true,
            IsCancel = true,
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetAutomationId(close, prefix + "Close");
        close.Click += (_, _) => dialog.Close();
        DockPanel.SetDock(close, Dock.Right);
        footer.Children.Add(close);
        footer.Children.Add(new TextBlock
        {
            Text = hint,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Muted,
            FontSize = 12.5,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 16, 0)
        });
        return footer;
    }

    private static SolidColorBrush Frozen(string hex)
    {
        var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        brush.Freeze();
        return brush;
    }
}
