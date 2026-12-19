using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

/// <summary>
/// The welcome shown on first start: what Foundry is for and what the person takes on, as five short points.
/// Continue accepts the license, which is one click away in full. Closing the window or choosing Quit leaves the app.
/// </summary>
internal static class FirstLaunchWindow
{
    private static readonly Brush Teal = Frozen("#0F5C5A");
    private static readonly Brush Tint = Frozen("#E6F1F0");
    private static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    // Wrench, code, document, people, info: one per point, in the order of FirstLaunchAcknowledgment.Responsibilities.
    private static readonly string[] Glyphs = ["\uE90F", "\uE943", "\uE8A5", "\uE716", "\uE946"];

    public static bool Ask(Window owner)
    {
        var dialog = new Window
        {
            Title = "Welcome to PKI Foundry for AD CS",
            Width = 560,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Background = Brushes.White,
            Owner = owner
        };
        AutomationProperties.SetAutomationId(dialog, "FirstLaunchDialog");

        var stack = new StackPanel { Margin = new Thickness(32, 28, 32, 24) };
        stack.Children.Add(Header());
        stack.Children.Add(new TextBlock
        {
            Text = "A few things to know before you start:",
            Foreground = Muted,
            Margin = new Thickness(0, 22, 0, 4)
        });

        var points = FirstLaunchAcknowledgment.Responsibilities;
        for (var index = 0; index < points.Count; index++)
            stack.Children.Add(Point(Glyphs[index % Glyphs.Length], points[index], index));

        stack.Children.Add(new Border
        {
            BorderBrush = (Brush)Application.Current.FindResource("Line"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Margin = new Thickness(0, 22, 0, 16)
        });
        stack.Children.Add(Footer(dialog));

        dialog.Content = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        // A high-DPI laptop has less height than the dialog wants; the points scroll instead of running off the screen.
        dialog.MaxHeight = SystemParameters.WorkArea.Height;
        UiScale.Apply(dialog);
        return dialog.ShowDialog() == true;
    }

    private static Brush Muted => (Brush)Application.Current.FindResource("Muted");

    private static UIElement Header()
    {
        var header = new DockPanel();
        var mark = new Image
        {
            Source = (ImageSource)Application.Current.FindResource("ProductMark"),
            Width = 44,
            Height = 44,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 14, 0)
        };
        DockPanel.SetDock(mark, Dock.Left);
        header.Children.Add(mark);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = new TextBlock
        {
            Text = "Welcome to PKI Foundry for AD CS",
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)Application.Current.FindResource("Ink"),
            TextWrapping = TextWrapping.Wrap
        };
        AutomationProperties.SetAutomationId(title, "FirstLaunchTitle");
        titles.Children.Add(title);
        titles.Children.Add(new TextBlock
        {
            Text = "Understand first. Build second.",
            Foreground = Teal,
            FontStyle = FontStyles.Italic,
            Margin = new Thickness(0, 2, 0, 0)
        });
        header.Children.Add(titles);
        return header;
    }

    private static UIElement Point(string glyph, FirstLaunchPoint point, int index)
    {
        var row = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
        var icon = new Border
        {
            Width = 34,
            Height = 34,
            CornerRadius = new CornerRadius(17),
            Background = Tint,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 1, 14, 0),
            Child = new TextBlock
            {
                Text = glyph,
                FontFamily = IconFont,
                FontSize = 16,
                Foreground = Teal,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);

        var body = new StackPanel();
        var title = new TextBlock { Text = point.Title, FontWeight = FontWeights.SemiBold, FontSize = 14, TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetAutomationId(title, "FirstLaunchPoint-" + index);
        AutomationProperties.SetHelpText(title, point.Text);
        body.Children.Add(title);
        body.Children.Add(new TextBlock
        {
            Text = point.Text,
            Foreground = Muted,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0)
        });
        row.Children.Add(body);
        return row;
    }

    private static UIElement Footer(Window dialog)
    {
        var footer = new DockPanel { LastChildFill = true };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var quit = new Button
        {
            Content = "Quit",
            Style = (Style)Application.Current.FindResource("ChipButtonMuted"),
            Padding = new Thickness(16, 7, 16, 7),
            IsCancel = true
        };
        AutomationProperties.SetAutomationId(quit, "FirstLaunchQuit");
        quit.Click += (_, _) => dialog.DialogResult = false;
        var accept = new Button
        {
            Content = "Continue",
            Style = (Style)Application.Current.FindResource("ChipButtonPrimary"),
            Padding = new Thickness(20, 7, 20, 7),
            Margin = new Thickness(8, 0, 0, 0),
            IsDefault = true
        };
        AutomationProperties.SetAutomationId(accept, "FirstLaunchAccept");
        AutomationProperties.SetHelpText(accept, "Accepts the Microsoft Public License and opens PKI Foundry for AD CS.");
        accept.Click += (_, _) => dialog.DialogResult = true;
        buttons.Children.Add(quit);
        buttons.Children.Add(accept);
        DockPanel.SetDock(buttons, Dock.Right);
        footer.Children.Add(buttons);

        var terms = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Muted, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        terms.Inlines.Add(new Run("By continuing, you accept the "));
        var link = new Hyperlink(new Run("license")) { Foreground = Teal };
        AutomationProperties.SetAutomationId(link, "FirstLaunchLicense");
        link.Click += (_, _) => LicenseWindow.Show(dialog);
        terms.Inlines.Add(link);
        terms.Inlines.Add(new Run(". This is saved on this computer only."));
        footer.Children.Add(terms);
        return footer;
    }

    private static SolidColorBrush Frozen(string hex)
    {
        var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        brush.Freeze();
        return brush;
    }
}

/// <summary>The full Ms-PL text, read from the LICENSE file shipped beside the app.</summary>
internal static class LicenseWindow
{
    /// <summary>
    /// Opens on the next dispatcher turn. A hyperlink's automation Invoke runs synchronously, so a modal window opened
    /// inside it would hold a screen reader or UI Automation client until the window closes.
    /// </summary>
    public static void Show(Window owner) => owner.Dispatcher.BeginInvoke(() => ShowNow(owner));

    private static void ShowNow(Window owner)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "LICENSE");
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            text = "The license file was not found beside the app (" + path + "). PKI Foundry for AD CS is licensed under the Microsoft Public License (Ms-PL), "
                + "published with the source code on GitHub.";
        }

        var box = new TextBox
        {
            Text = text,
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(20, 16, 20, 16),
            FontSize = 13
        };
        AutomationProperties.SetAutomationId(box, "LicenseText");
        var window = new Window
        {
            Title = "License: Microsoft Public License (Ms-PL)",
            Width = 640,
            Height = Math.Min(600, SystemParameters.WorkArea.Height),
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Background = Brushes.White,
            Owner = owner,
            Content = box
        };
        AutomationProperties.SetAutomationId(window, "LicenseWindow");
        UiScale.Apply(window);
        window.ShowDialog();
    }
}
