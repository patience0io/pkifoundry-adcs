using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace PkiFoundryAdcs.Desktop;

public enum Choice
{
    Cancel,
    Primary,
    Secondary
}

/// <summary>
/// A small question in the app's own style, in place of a Windows message box: a title, a message, a muted detail, and
/// up to three buttons. The primary button is the default; Escape or closing the window is Cancel.
/// </summary>
internal sealed class ChoiceDialog : Window
{
    public Choice Choice { get; private set; } = Choice.Cancel;

    private ChoiceDialog(string title, string message, string? detail, string primary, string? secondary, string cancel, bool primaryIsRisky)
    {
        Title = title;
        Width = 480;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = Brushes.White;
        AutomationProperties.SetAutomationId(this, "ChoiceDialog");

        var stack = new StackPanel { Margin = new Thickness(24, 20, 24, 18) };
        stack.Children.Add(new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
        var text = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetAutomationId(text, "ChoiceMessage");
        stack.Children.Add(text);
        if (detail is not null)
        {
            stack.Children.Add(new TextBlock
            {
                Text = detail,
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)Application.Current.FindResource("Muted"),
                FontSize = 12.5,
                Margin = new Thickness(0, 8, 0, 0)
            });
        }

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        Button Make(string content, string style, string id, Choice choice)
        {
            var button = new Button { Content = content, Style = (Style)Application.Current.FindResource(style), Padding = new Thickness(16, 7, 16, 7), Margin = new Thickness(8, 0, 0, 0) };
            AutomationProperties.SetAutomationId(button, id);
            button.Click += (_, _) =>
            {
                Choice = choice;
                DialogResult = choice != Choice.Cancel;
            };
            buttons.Children.Add(button);
            return button;
        }

        Make(cancel, "ChipButtonMuted", "ChoiceCancel", Choice.Cancel).IsCancel = true;
        if (secondary is not null)
            Make(secondary, "ChipButtonMuted", "ChoiceSecondary", Choice.Secondary);
        var main = Make(primary, primaryIsRisky ? "ChipButtonAccent" : "ChipButtonPrimary", "ChoicePrimary", Choice.Primary);
        main.IsDefault = !primaryIsRisky;
        stack.Children.Add(buttons);
        Content = stack;
        UiScale.Apply(this);
    }

    /// <summary>Asks, and returns which button was chosen. Cancel when the window is closed.</summary>
    public static Choice Ask(Window owner, string title, string message, string? detail, string primary, string? secondary, string cancel, bool primaryIsRisky = false)
    {
        var dialog = new ChoiceDialog(title, message, detail, primary, secondary, cancel, primaryIsRisky) { Owner = owner };
        dialog.ShowDialog();
        return dialog.Choice;
    }
}
