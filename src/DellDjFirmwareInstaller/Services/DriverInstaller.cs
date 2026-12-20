using System.Diagnostics;
using System.IO;

namespace DellDjFirmwareInstaller.Services;

/// <summary>
/// Acciones que requieren UAC: instalar el driver x86, abrir el actualizador oficial
/// o reiniciar esta app elevada. No se ejecuta nada automaticamente.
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
            throw new InvalidOperationException("El driver de recuperacion x86 solo se puede instalar en un Windows de 32 bits.");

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
            throw new FileNotFoundException("No se encontro el actualizador oficial extraido.", WorkspacePaths.DefaultUpdaterExe);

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
            return false; // el usuario cancelo UAC
        }
    }

    public static void OpenPath(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return;
        Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
    }
}
