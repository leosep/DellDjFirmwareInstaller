using System.Diagnostics;
using System.IO;

namespace DellDjFirmwareInstaller.Services;

/// <summary>
/// Actions that require UAC: installing the x86 driver, opening the official updater,
/// or restarting this app elevated. Nothing runs automatically.
/// </summary>
public static class DriverInstaller
{
    public static bool CanInstallLegacyDriver =>
        !Environment.Is64BitOperatingSystem &&
        File.Exists(WorkspacePaths.DefaultLegacyInf) &&
        File.Exists(WorkspacePaths.DefaultLegacySys);

    public static bool LegacyInfExists => File.Exists(WorkspacePaths.DefaultLegacyInf);

    public static bool UpdaterExists => File.Exists(WorkspacePaths.DefaultUpdaterExe);

    public static void InstallLegacyDriverElevated()
    {
        if (!CanInstallLegacyDriver)
            throw new InvalidOperationException("The x86 recovery driver can only be installed on 32-bit Windows.");

        var psi = new ProcessStartInfo
        {
            FileName = "pnputil.exe",
            Arguments = $"/add-driver \"{WorkspacePaths.DefaultLegacyInf}\" /install",
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = Path.GetDirectoryName(WorkspacePaths.DefaultLegacyInf)!
        };
        Process.Start(psi);
    }

    public static void OpenOfficialUpdaterElevated()
    {
        if (!File.Exists(WorkspacePaths.DefaultUpdaterExe))
            throw new FileNotFoundException("The extracted official updater was not found.", WorkspacePaths.DefaultUpdaterExe);

        var psi = new ProcessStartInfo
        {
            FileName = WorkspacePaths.DefaultUpdaterExe,
            WorkingDirectory = WorkspacePaths.OfficialDir,
            UseShellExecute = true,
            Verb = "runas"
        };
        Process.Start(psi);
    }

    public static bool TryRestartElevated()
    {
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return false;

        var psi = new ProcessStartInfo
        {
            FileName = exe,
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = WorkspacePaths.Root
        };
        try
        {
            Process.Start(psi);
            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false; // the user cancelled UAC
        }
    }

    public static void OpenPath(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return;
        Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
    }
}
