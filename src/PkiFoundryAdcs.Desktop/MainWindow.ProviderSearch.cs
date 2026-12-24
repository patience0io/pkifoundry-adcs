using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Turns a provider name box into a search over the CSP/KSP catalog. Typing a word of the name or the vendor, such as
    /// "nshield", "entrust", or "yubi", lists the matches with their vendor and type; picking one fills the box. A name the
    /// catalog does not have stays as typed. The line under the box says what the name is, and warns that a CSP holds RSA
    /// keys only. The box keeps its Tag, so the page reads the answer from it as before.
    /// </summary>
    private FrameworkElement ProviderSearch(TextBox box, string questionId, Func<IReadOnlyDictionary<string, string>> answers, Action<string>? picked = null)
    {
        var choices = LabKeyStorage.ProviderChoices(questionId);
        var panel = new StackPanel();
        var list = new ListBox
        {
            MaxHeight = 260,
            MinWidth = 420,
            BorderThickness = new Thickness(0),
            Background = Brushes.White,
            // Focus stays in the name box, as in any autocomplete: a designer box saves when it loses focus.
            Focusable = false
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        AutomationProperties.SetAutomationId(list, "ProviderMatches-" + questionId);
        var popup = new Popup
        {
            PlacementTarget = box,
            Placement = PlacementMode.Bottom,
            StaysOpen = false,
            AllowsTransparency = true,
            Child = new Border
            {
                Background = Brushes.White,
                BorderBrush = CommandLine,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(2),
                Child = list
            }
        };

        var note = new TextBlock
        {
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, -4, 0, 8)
        };
        AutomationProperties.SetAutomationId(note, "ProviderNote-" + questionId);
        var browse = new Button
        {
            Content = "Browse the catalog (" + choices.Count + ")",
            Style = Chip("ChipButtonMuted"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, -4, 0, 6),
            ToolTip = "Provider catalog " + CspKspCatalog.Version + ". Type part of a name or vendor in the box to narrow it."
        };
        AutomationProperties.SetAutomationId(browse, "ProviderBrowse-" + questionId);

        var choosing = false;
        void Fill(string? text)
        {
            list.Items.Clear();
            var matches = LabKeyStorage.SearchProviders(choices, text);
            foreach (var provider in matches.Take(60))
            {
                var row = new StackPanel { Margin = new Thickness(4, 3, 4, 3) };
                row.Children.Add(new TextBlock { Text = provider.Name, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
                row.Children.Add(new TextBlock
                {
                    Text = LabKeyStorage.Describe(provider),
                    FontSize = 11.5,
                    Foreground = LabKeyStorage.IsCsp(provider) && questionId == LabKeyStorage.QuestionName
                        ? new SolidColorBrush(Color.FromRgb(0x9A, 0x5B, 0x00))
                        : (Brush)FindResource("Muted"),
                    TextWrapping = TextWrapping.Wrap
                });
                var item = new ListBoxItem { Content = row, Tag = provider.Name, Focusable = false };
                AutomationProperties.SetName(item, provider.Name);
                list.Items.Add(item);
            }

            if (matches.Count == 0)
            {
                list.Items.Add(new ListBoxItem
                {
                    Content = new TextBlock
                    {
                        Text = "No catalog match. Foundry keeps the name as you typed it.",
                        Foreground = (Brush)FindResource("Muted"),
                        FontSize = 11.5,
                        Margin = new Thickness(4, 3, 4, 3)
                    },
                    IsEnabled = false,
                    Focusable = false
                });
            }
        }

        void UpdateNote()
        {
            var text = LabKeyStorage.NameNote(answers(), questionId, box.Text);
            note.Text = text ?? "Type part of the provider or vendor name, or browse the catalog. A name it does not list is kept as typed.";
            var warn = text is not null && (text.Contains("RSA keys only", StringComparison.Ordinal) || text.StartsWith("Not in", StringComparison.Ordinal));
            note.Foreground = warn ? new SolidColorBrush(Color.FromRgb(0x9A, 0x5B, 0x00)) : (Brush)FindResource("Muted");
        }

        void Choose()
        {
            if (list.SelectedItem is not ListBoxItem { Tag: string name })
                return;
            choosing = true;
            box.Text = name;
            box.CaretIndex = name.Length;
            choosing = false;
            popup.IsOpen = false;
            UpdateNote();
            picked?.Invoke(name);
        }

        box.TextChanged += (_, _) =>
        {
            UpdateNote();
            if (choosing || !box.IsKeyboardFocusWithin)
                return;
            Fill(box.Text);
            popup.IsOpen = true;
        };
        void Move(int by)
        {
            if (!popup.IsOpen)
            {
                Fill(box.Text);
                popup.IsOpen = true;
            }

            var count = list.Items.OfType<ListBoxItem>().Count(item => item.IsEnabled);
            if (count == 0)
                return;
            list.SelectedIndex = Math.Clamp(list.SelectedIndex + by, 0, count - 1);
            list.ScrollIntoView(list.SelectedItem);
        }

        box.PreviewKeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case Key.Down:
                    Move(1);
                    e.Handled = true;
                    break;
                case Key.Up when popup.IsOpen:
                    Move(-1);
                    e.Handled = true;
                    break;
                case Key.Enter when popup.IsOpen && list.SelectedItem is not null:
                    Choose();
                    e.Handled = true;
                    break;
                case Key.Escape when popup.IsOpen:
                    popup.IsOpen = false;
                    e.Handled = true;
                    break;
            }
        };
        list.PreviewMouseLeftButtonUp += (_, e) =>
        {
            var source = e.OriginalSource as DependencyObject;
            while (source is not null and not ListBoxItem)
                source = VisualTreeHelper.GetParent(source);
            if (source is ListBoxItem { IsEnabled: true } item)
            {
                list.SelectedItem = item;
                Choose();
            }
        };
        browse.Click += (_, _) =>
        {
            Fill("");
            popup.IsOpen = true;
        };

        UpdateNote();
        panel.Children.Add(note);
        if (choices.Count > 0)
            panel.Children.Add(browse);
        panel.Children.Add(popup);
        return panel;
    }
}
