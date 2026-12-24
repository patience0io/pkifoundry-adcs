using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

/// <summary>
/// The code summary: a small "What it does" chip, with a spyglass over code, beside every built-in or generated script
/// Foundry hands out. It opens a popup in the welcome window's style that says, in plain English, what the script
/// does, step by step, what is worth knowing, and which guard rails its own text shows. Foundry never runs it.
/// </summary>
internal static class CodeSummaryWindow
{
    private static readonly Brush Teal = Frozen("#0F5C5A");
    private static readonly Brush Tint = Frozen("#E6F1F0");
    private static readonly Brush TintLine = Frozen("#99C5C3");
    private static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private const string CodeGlyph = "\uE943";
    private const string SpyglassGlyph = "\uE721";

    private static ScriptSummaryCatalog? _catalog;
    private static bool _loaded;
    private static Dictionary<string, string>? _scripts;

    /// <summary>The summaries shipped beside the app. Null if the file is missing or does not read; then no chip shows.</summary>
    public static ScriptSummaryCatalog? Catalog
    {
        get
        {
            if (_loaded)
                return _catalog;
            _loaded = true;
            try
            {
                var path = Path.Combine(AppContext.BaseDirectory, "content", "catalogs", ScriptSummaries.FileName);
                var catalog = ScriptSummaries.Parse(File.ReadAllText(path));
                _catalog = ScriptSummaries.Validate(catalog).Count == 0 ? catalog : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
            {
                _catalog = null;
            }

            return _catalog;
        }
    }

    /// <summary>A chip for a built-in script by file name, or null when it has no summary.</summary>
    /// <remarks>Label names the chip when one place offers several scripts, such as a folder's second script.</remarks>
    public static Button? ForFile(string? fileName, string automationSuffix, string? label = null)
    {
        if (Catalog is not { } catalog || ScriptSummaries.ForFile(catalog, fileName) is not { } summary)
            return null;
        return Chip(summary, offlineFile: false, automationSuffix, label);
    }

    /// <summary>
    /// A chip for a command card: the built-in script it saves or runs, or the generated command it is. In offline
    /// transfer every card is a generated numbered file, so it always gets one. Null for a plain one-line command.
    /// </summary>
    /// <remarks>With no automation suffix, the summary's id names the chip, such as CodeSummary-Block-New-LabRootCa.</remarks>
    public static Button? ForCommand(string? label, string? display, string? copy, string? automationSuffix, bool offlineFile = false)
    {
        if (Catalog is not { } catalog)
            return null;
        var summary = ScriptSummaries.ForCommand(catalog, label, display, copy);
        if (summary is null && offlineFile)
            summary = ScriptSummaries.ForId(catalog, ScriptSummaries.OfflineStepFileId);
        if (summary is null)
            return null;
        // A card that only saves a built-in script describes what the script will do later, not what the card does now.
        var savedTo = summary.File is not null && ScriptSummaries.SavedScriptPath(copy) is { } path
            && path.EndsWith(summary.File, StringComparison.OrdinalIgnoreCase)
            ? path
            : null;
        return Chip(summary, offlineFile, automationSuffix ?? "Block-" + summary.Id, savedTo: savedTo);
    }

    private static Button Chip(ScriptSummary summary, bool offlineFile, string automationSuffix, string? label = null, string? savedTo = null)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(Icon(13, 8.5, 0));
        content.Children.Add(new TextBlock { Text = label ?? "What it does", Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        var button = new Button
        {
            Content = content,
            Style = (Style)Application.Current.FindResource("ChipButtonAccent"),
            VerticalAlignment = VerticalAlignment.Top,
            ToolTip = savedTo is not null
                ? "Code summary: this card only saves " + summary.File + ". The summary says what it will do when you run it later."
                : "Code summary: what " + (summary.File ?? "this generated script") + " does, in plain English, before you copy or run it."
        };
        AutomationProperties.SetAutomationId(button, "CodeSummary-" + automationSuffix);
        AutomationProperties.SetName(button, "What it does: " + summary.Title);
        button.Click += (_, _) =>
        {
            if (Window.GetWindow(button) is { } owner)
                Show(owner, summary, offlineFile, savedTo);
        };
        return button;
    }

    /// <summary>The spyglass over code: a code glyph with a small magnifier on a white disc at its lower right.</summary>
    private static FrameworkElement Icon(double size, double lensSize, double lensRing)
    {
        var grid = new Grid { Width = size + lensSize * 0.45, Height = size + lensSize * 0.3, VerticalAlignment = VerticalAlignment.Center };
        grid.Children.Add(new TextBlock
        {
            Text = CodeGlyph,
            FontFamily = IconFont,
            FontSize = size,
            Foreground = Teal,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top
        });
        var lens = new TextBlock
        {
            Text = SpyglassGlyph,
            FontFamily = IconFont,
            FontSize = lensSize,
            FontWeight = FontWeights.Bold,
            Foreground = Teal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        grid.Children.Add(new Border
        {
            Width = lensSize + 3 + lensRing,
            Height = lensSize + 3 + lensRing,
            CornerRadius = new CornerRadius((lensSize + 3 + lensRing) / 2),
            Background = Brushes.White,
            BorderBrush = lensRing > 0 ? TintLine : null,
            BorderThickness = new Thickness(lensRing > 0 ? 1 : 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Child = lens
        });
        return grid;
    }

    public static void Show(Window owner, ScriptSummary summary, bool offlineFile, string? savedTo = null)
    {
        var dialog = new SummaryDialog(owner, "CodeSummary", "Code summary", summary.Title, summary.Summary,
            Icon(24, 14, 1), Metadata(summary));
        var stack = dialog.Body;
        if (savedTo is not null)
        {
            var saveOnly = (FrameworkElement)Note(
                "\uE74E",
                "This card only saves the script",
                "It writes " + summary.File + " to " + savedTo + ". Nothing runs and nothing changes yet. The summary below is what the script does when you run it, in a later card.");
            AutomationProperties.SetAutomationId(saveOnly, "CodeSummarySaveOnly");
            stack.Children.Insert(1, saveOnly);
            dialog.Lead.Margin = new Thickness(0, 14, 0, 0);
        }

        stack.Children.Add(new TextBlock
        {
            Text = savedTo is not null ? "When you run it later, it:" : summary.File is null ? "What the lines do:" : "What it does, in order:",
            Foreground = Muted,
            Margin = new Thickness(0, 18, 0, 2)
        });
        foreach (var point in summary.Points)
            dialog.AddPoint(point.Kind, point.Title, point.Text);

        if (!string.IsNullOrWhiteSpace(summary.WorthKnowing))
            dialog.AddTip(summary.WorthKnowing);

        if (offlineFile && summary.Id != ScriptSummaries.OfflineStepFileId)
            stack.Children.Add(Note(
                "\uE8A5",
                "This card is a numbered file",
                "Run the numbered file on the named machine. It checks and stages any required support files, then performs the guided action. Inspect the exported file for prompts and the exact commands."));

        if (summary.File is not null && ScriptText(summary.File) is { } text)
        {
            var rails = ScriptSummaries.GuardRails(text);
            if (rails.Count > 0)
                stack.Children.Add(GuardRails(rails));
        }

        dialog.Show(summary.File is null
                ? "A summary, not a substitute for reading the lines. Read them on the card before you paste them."
                : "A summary, not a substitute for reading the script. Read it in full (Inspect full plaintext, or Show script) before you run it.");
    }

    private static Brush Muted => (Brush)Application.Current.FindResource("Muted");

    private static UIElement Metadata(ScriptSummary summary)
    {
        var meta = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        meta.Children.Add(new Border
        {
            Background = Frozen("#F1F5F9"),
            BorderBrush = Frozen("#E2E8F0"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(7, 2, 7, 2),
            Margin = new Thickness(0, 0, 8, 4),
            Child = new TextBlock
            {
                Text = summary.File ?? "Generated by Foundry for your design",
                FontFamily = summary.File is null ? new FontFamily("Segoe UI") : new FontFamily("Consolas"),
                FontSize = 12,
                Foreground = Frozen("#334155")
            }
        });
        meta.Children.Add(new TextBlock
        {
            Text = "Runs on: " + summary.RunsOn,
            Foreground = Muted,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 4)
        });
        return meta;
    }

    private static UIElement Note(string glyph, string heading, string text)
    {
        var row = new DockPanel();
        var icon = new TextBlock { Text = glyph, FontFamily = IconFont, FontSize = 15, Foreground = Teal, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 10, 0) };
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = heading, FontWeight = FontWeights.SemiBold, Foreground = Teal });
        body.Children.Add(new TextBlock { Text = text, Foreground = Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        row.Children.Add(body);
        return new Border
        {
            Background = Tint,
            BorderBrush = TintLine,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 9, 14, 10),
            Margin = new Thickness(0, 12, 0, 0),
            Child = row
        };
    }

    private static UIElement GuardRails(IReadOnlyList<ScriptGuardRail> rails)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 20, 0, 0) };
        panel.Children.Add(new TextBlock { Text = "Guard rails, read from the script itself:", Foreground = Muted, Margin = new Thickness(0, 0, 0, 6) });
        var chips = new WrapPanel();
        AutomationProperties.SetAutomationId(chips, "CodeSummaryGuardRails");
        foreach (var rail in rails)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(new TextBlock { Text = "\uE73E", FontFamily = IconFont, FontSize = 11, Foreground = Teal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            content.Children.Add(new TextBlock { Text = rail.Title, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Teal, VerticalAlignment = VerticalAlignment.Center });
            var chip = new Border
            {
                Background = Tint,
                BorderBrush = TintLine,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(9, 3, 11, 3),
                Margin = new Thickness(0, 0, 6, 6),
                Child = content,
                ToolTip = rail.Text
            };
            AutomationProperties.SetName(chip, rail.Title + ": " + rail.Text);
            chips.Children.Add(chip);
        }

        panel.Children.Add(chips);
        return panel;
    }

    /// <summary>A built-in script's text, from the build and discovery folders shipped beside the app.</summary>
    private static string? ScriptText(string fileName)
    {
        if (_scripts is null)
        {
            _scripts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var folder in new[] { "build", "discovery" })
            {
                var root = Path.Combine(AppContext.BaseDirectory, folder);
                if (!Directory.Exists(root))
                    continue;
                foreach (var path in Directory.EnumerateFiles(root, "*.ps1", SearchOption.AllDirectories))
                    _scripts.TryAdd(Path.GetFileName(path), path);
            }
        }

        try
        {
            return _scripts.TryGetValue(fileName, out var found) ? File.ReadAllText(found) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static SolidColorBrush Frozen(string hex)
    {
        var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        brush.Freeze();
        return brush;
    }
}
