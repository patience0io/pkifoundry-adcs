using System.Windows;

namespace PkiFoundryAdcs.Desktop;

public partial class App : Application
{
    /// <summary>Opens straight to the lab designer. A saved lab is one click away from there.</summary>
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        var main = new MainWindow();
        MainWindow = main;
        main.Show();
    }
}
