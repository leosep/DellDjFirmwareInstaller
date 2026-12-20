using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace DellDjFirmwareInstaller.Services;

/// <summary>
/// Actions that require UAC: installing/removing the x64 WinUSB recovery driver,
/// the legacy x86 driver (32-bit Windows only), opening the official updater, or
/// restarting this app elevated. Nothing runs automatically.
/// </summary>
public static class DriverInstaller
{
    public static bool WinUsbPackageExists =>
        File.Exists(WorkspacePaths.DefaultWinUsbInf) &&
        File.Exists(WorkspacePaths.DefaultWinUsbCatalog) &&
        File.Exists(WorkspacePaths.DefaultWinUsbRootCert) &&
        File.Exists(WorkspacePaths.DefaultWinUsbSignerCert) &&
        File.Exists(WorkspacePaths.DefaultWinUsbInstallScript) &&
        File.Exists(WorkspacePaths.DefaultWinUsbRemoveScript);

    public static bool CanInstallLegacyDriver =>
        !Environment.Is64BitOperatingSystem &&
        File.Exists(WorkspacePaths.DefaultLegacyInf) &&
        File.Exists(WorkspacePaths.DefaultLegacySys);

    public static bool LegacyInfExists => File.Exists(WorkspacePaths.DefaultLegacyInf);

    public static bool UpdaterExists => File.Exists(WorkspacePaths.DefaultUpdaterExe);

    /// <summary>
    /// Runs install-winusb.ps1 or remove-winusb.ps1 elevated and waits for it.
    /// Returns the script exit code and the transcript path. -1 means UAC was
    /// cancelled or the process could not be started.
    /// </summary>
    public static (int ExitCode, string LogPath) RunWinUsbScriptElevated(bool install)
    {
        string script = install ? WorkspacePaths.DefaultWinUsbInstallScript : WorkspacePaths.DefaultWinUsbRemoveScript;
        if (!File.Exists(script))
            throw new FileNotFoundException("WinUSB helper script not found.", script);

        Directory.CreateDirectory(WorkspacePaths.LogsDir);
        string logPath = Path.Combine(WorkspacePaths.LogsDir,
            $"winusb-{(install ? "install" : "remove")}-{DateTime.Now:yyyyMMdd-HHmmss}.log");

        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{script}\" -LogPath \"{logPath}\"",
            WorkingDirectory = WorkspacePaths.WinUsbDriverDir,
            UseShellExecute = true,
            Verb = "runas"
        };

        try
        {
            using var process = Process.Start(psi);
            if (process == null) return (-1, logPath);
            process.WaitForExit();
            return (process.ExitCode, logPath);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return (-1, logPath); // UAC cancelled
        }
    }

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
        catch (Win32Exception)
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
