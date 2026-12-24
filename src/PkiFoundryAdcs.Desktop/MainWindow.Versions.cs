using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

public partial class MainWindow
{
    private void Versions_Click(object sender, RoutedEventArgs e)
    {
        CaPopup("Installed versions", "PKI Foundry for AD CS  ·  Windows x64", "\uE8B7", body =>
        {
            var current = ProjectOverviews.AppVersion;
            var heading = new TextBlock { Text = current + "   ·   Running", FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = TealInk };
            AutomationProperties.SetAutomationId(heading, "VersionRunning");
            body.Children.Add(heading);
            body.Children.Add(Muted(AppContext.BaseDirectory, 12));
            var message = Muted("No other installed version is available.", 13);
            var installed = false;
            try
            {
                var root = Directory.GetParent(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory))?.FullName;
                var paths = new[]
                {
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)
                };
                if (root != null && paths.Any(baseDir => Path.Combine(baseDir, "Patience0", "PkiFoundryAdcs").Equals(root, StringComparison.OrdinalIgnoreCase))
                    && File.Exists(Path.Combine(root, "versions.ini")))
                {
                    installed = true;
                    foreach (var line in File.ReadLines(Path.Combine(root, "versions.ini")))
                    {
                        var fields = line.Split('=', 2);
                        if (fields.Length != 2 || fields[0] is not ("Current" or "Previous") || fields[1] == current ||
                            !Version.TryParse(fields[1], out var other) || other.Build < 0 || other.Revision >= 0 || other.ToString(3) != fields[1]) continue;
                        var directory = Path.Combine(root, fields[1]);
                        message.Text = "";
                        var button = new Button
                        {
                            Content = "Launch " + other + (fields[0] == "Current" ? "   ·   Start menu default" : "   ·   Previous"),
                            IsEnabled = _project == null, Style = Chip("ChipButtonAccent"),
                            Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Left
                        };
                        AutomationProperties.SetAutomationId(button, "Launch-" + other);
                        button.Click += (_, _) =>
                        {
                            try
                            {
                                LaunchInstalled(directory, other);
                                Window.GetWindow(button)?.Close();
                                Close();
                            }
                            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                                or System.Security.Cryptography.CryptographicException or System.ComponentModel.Win32Exception)
                            {
                                message.Text = "Could not launch that version. " + ex.Message;
                            }
                        };
                        body.Children.Add(button);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                message.Text = ex.Message;
            }
            message.Margin = new Thickness(0, 8, 0, 0);
            body.Children.Add(message);
            if (installed) body.Children.Add(Muted("Close your lab before switching versions. A previous version cannot open labs saved by a newer release. Switching closes this window and leaves the Start menu default unchanged.", 13));
            body.Children.Add(ScenarioHeading("Saved labs"));
            body.Children.Add(Muted(ProjectStore.DefaultDirectory(), 12));
            body.Children.Add(Muted(installed
                ? "Run Setup again and clear “Keep the previous version” to remove it. Uninstalling Foundry keeps your lab files."
                : "This copy runs directly from its folder. Use Setup for managed upgrades and version switching.", 12));
            return () => null;
        }, "Close", false);
    }

    private static void LaunchInstalled(string directory, Version version)
    {
        // Never execute a path supplied by the version record. Only verified siblings are eligible.
        foreach (var name in new[] { "PkiFoundryAdcs.exe", "PkiFoundryAdcs.dll", "PkiFoundryAdcs.Domain.dll" })
        {
            var file = Path.Combine(directory, name);
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0 ||
                (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0 || SignatureCheck.Verify(file, "Patience0 LLC") != SignatureState.Verified)
                throw new InvalidDataException("Windows could not verify the requested version.");
            if (FileVersionInfo.GetVersionInfo(file).ProductVersion?.Split('+')[0] != version.ToString())
                throw new InvalidDataException("The publisher or file version does not match.");
        }
        Process.Start(new ProcessStartInfo(Path.Combine(directory, "PkiFoundryAdcs.exe"))
            { WorkingDirectory = directory, UseShellExecute = false });
    }
}
