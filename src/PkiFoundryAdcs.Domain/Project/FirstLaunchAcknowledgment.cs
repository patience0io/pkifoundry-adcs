namespace PkiFoundryAdcs.Domain;

/// <summary>One thing the welcome dialog says before the person starts: a short title and one plain sentence.</summary>
public sealed record FirstLaunchPoint(string Title, string Text);

/// <summary>
/// The first start of the app welcomes the person and says what they take on: lab-first scripts they review and run
/// themselves, the Ms-PL as-is terms, best-effort support, and independence from Microsoft. Continuing accepts the
/// license. The record is a local file. It is not sent anywhere. A later change to <see cref="Version"/> asks again.
/// </summary>
public static class FirstLaunchAcknowledgment
{
    public const string FileName = "first-launch.txt";

    /// <summary>Bump this when the responsibilities change enough that a previous acknowledgment should not count.</summary>
    public const string Version = "3";

    public const string IndependenceNotice =
        "PKI Foundry for AD CS is an independent open-source project by Patience0. It is not affiliated with, sponsored by, or endorsed by Microsoft.";

    public static readonly IReadOnlyList<FirstLaunchPoint> Responsibilities =
    [
        new("Built for test labs",
            "The scripts are written for an isolated lab. Try changes there before anything reaches production."),
        new("You stay in control",
            "Foundry never runs scripts or connects to your CAs or domain. You review each script and decide whether to run it."),
        new("Free, open source, and as-is",
            "Licensed under the Microsoft Public License, with no warranty. You use it at your own risk."),
        new("Community supported",
            "Questions and bug reports are welcome on GitHub. Help is best-effort, not guaranteed."),
        new("Independent", "Made by Patience0. Not affiliated with or endorsed by Microsoft.")
    ];

    /// <summary>
    /// Beside the labs when <see cref="ProjectStore.DirectoryVariable"/> relocates them, so a UI check does not record
    /// acceptance in the person's own app data. Otherwise the Patience0 app-data folder.
    /// </summary>
    public static string StateDirectory()
    {
        var overridden = Environment.GetEnvironmentVariable(ProjectStore.DirectoryVariable);
        if (!string.IsNullOrWhiteSpace(overridden) && Path.IsPathFullyQualified(overridden))
            return overridden;
        return ProjectStore.AppDataDirectory();
    }

    public static bool IsRecorded(string directory)
    {
        try
        {
            var text = File.ReadAllText(Path.Combine(directory, FileName)).Trim();
            return text == Version;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            return false;
        }
    }

    public static void Record(string directory)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, FileName), Version + Environment.NewLine);
    }
}
