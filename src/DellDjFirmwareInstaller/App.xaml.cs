using System.Windows;
using DellDjFirmwareInstaller.Services;

namespace DellDjFirmwareInstaller;

public partial class App : Application
{
    private void Application_Startup(object sender, StartupEventArgs e)
    {
        var cliArgs = e.Args ?? Array.Empty<string>();
        if (CliRunner.IsCliInvocation(cliArgs))
        {
            int exitCode = CliRunner.Run(cliArgs);
            Shutdown(exitCode);
            return;
        }

        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }
}
