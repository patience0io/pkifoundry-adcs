using System.IO;
using System.Windows;

namespace PkiFoundryAdcs.Desktop;

public partial class App : Application
{
    /// <summary>Opens straight to the lab designer. A saved lab is one click away from there.</summary>
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // A ceremony signature runs in a short-lived copy of the app, so Windows asks for the key's password every time.
        if (e.Args.Length > 0 && e.Args[0] == ParticipantKeys.HelperArgument)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Shutdown(ParticipantKeys.RunHelper(e.Args));
            return;
        }

        var running = new Mutex(false, "Patience0.PkiFoundryAdcs.Running");
        Exit += (_, _) => running.Dispose();
        var checking = e.Args is ["--verify-package"];
        try
        {
            var resources = ReleaseResources.Open();
            if (resources != null) Exit += (_, _) => resources.Dispose();
            if (checking)
            {
                Shutdown(resources == null ? 2 : 0);
                return;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
        {
            if (!checking) MessageBox.Show("Foundry could not verify its release files. Reinstall from the official package before exporting scripts.\n\n" +
                ex.Message, "PKI Foundry for AD CS", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(3);
            return;
        }

        // The UI check can run on a desktop nobody sees, where the graphics card draws nothing.
        if (Environment.GetEnvironmentVariable("FOUNDRY_SOFTWARE_RENDER") == "1")
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;

        ShutdownMode = ShutdownMode.OnMainWindowClose;
        var main = new MainWindow();
        MainWindow = main;
        main.Show();
    }
}
