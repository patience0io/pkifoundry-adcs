using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;

namespace PkiFoundryAdcs.Desktop;

/// <summary>
/// How large the page is drawn. One layout scale covers the window, including type set in code.
/// A smaller scale fits more on a laptop. Windows DPI is separate and still follows the screen.
/// </summary>
internal static class UiScale
{
    public const string Variable = "FOUNDRY_UI_SCALE";

    public static readonly double[] Choices = [0.8, 0.9, 1, 1.1, 1.25];

    public static double Current { get; private set; } = 1;

    /// <summary>The saved choice, or 1. <see cref="Variable"/> wins, so a check stays at 100%.</summary>
    public static double Load()
    {
        var overridden = Environment.GetEnvironmentVariable(Variable);
        if (!string.IsNullOrWhiteSpace(overridden))
        {
            Current = Parse(overridden) ?? 1;
            return Current;
        }

        Current = ReadFile() ?? 1;
        return Current;
    }

    /// <summary>Remembers the choice beside the projects folder. An override is left unsaved.</summary>
    public static void Save()
    {
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable)))
            return;

        try
        {
            var path = FilePath();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, Current.ToString("0.##", CultureInfo.InvariantCulture));
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    public static bool TrySet(string text)
    {
        if (Parse(text) is not { } scale || Math.Abs(scale - Current) < 0.001)
            return false;
        Current = scale;
        return true;
    }

    public static void Apply(Window window)
    {
        if (window.Content is FrameworkElement content)
            content.LayoutTransform = new ScaleTransform(Current, Current);
    }

    private static double? Parse(string text)
    {
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
            return null;
        foreach (var choice in Choices)
        {
            if (Math.Abs(choice - parsed) < 0.001)
                return choice;
        }

        return null;
    }

    private static double? ReadFile()
    {
        try
        {
            var path = FilePath();
            if (!File.Exists(path))
                return null;
            return Parse(File.ReadAllText(path).Trim());
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The PKI Foundry for AD CS folder under LocalAppData, next to projects. Not the projects override.</summary>
    private static string FilePath()
    {
        return Path.Combine(PkiFoundryAdcs.Domain.ProjectStore.AppDataDirectory(), "ui-scale.txt");
    }
}
