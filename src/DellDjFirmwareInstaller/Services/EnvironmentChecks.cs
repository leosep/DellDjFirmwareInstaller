using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using DellDjFirmwareInstaller.Models;
using Microsoft.Win32;

namespace DellDjFirmwareInstaller.Services;

public sealed class EnvironmentReport
{
    public string OsDescription { get; init; } = "";
    public bool Is64BitOs { get; init; }
    public bool Is64BitProcess { get; init; }
    public bool IsElevated { get; init; }
    public bool? SecureBootEnabled { get; init; }
    public string SecureBootDetail { get; init; } = "";
    public bool DriverFilePresent { get; init; }
    public string DriverFileDetail { get; init; } = "";
    public IReadOnlyList<CheckItem> Checks { get; init; } = Array.Empty<CheckItem>();
    public bool HasBlockingFailure => Checks.Any(c => !c.Ok && !c.WarningOnly);
}

public static class EnvironmentChecks
{
    public static EnvironmentReport Collect(bool firmwareValid)
    {
        bool is64Os = Environment.Is64BitOperatingSystem;
        bool is64Proc = Environment.Is64BitProcess;
        bool elevated = IsElevated();
        var (secureBoot, secureDetail) = ReadSecureBoot();
        bool driverPresent = File.Exists(WorkspacePaths.DefaultLegacySys) &&
                             File.Exists(WorkspacePaths.DefaultLegacyInf);

        var checks = new List<CheckItem>
        {
            new()
            {
                Name = "Sistema operativo",
                Ok = true,
                Detail = $"{RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})"
            },
            new()
            {
                Name = "Proceso",
                Ok = true,
                WarningOnly = is64Proc,
                Detail = is64Proc ? "64 bits (WOW64 no aplica)" : "32 bits"
            },
            new()
            {
                Name = "Permisos de administrador",
                Ok = elevated,
                Detail = elevated
                    ? "Elevado: puede instalar controladores"
                    : "Sin elevar: se pedira UAC al instalar el controlador o abrir el actualizador"
            },
            new()
            {
                Name = "Arranque seguro (Secure Boot)",
                Ok = true,
                Detail = secureDetail
            },
            new()
            {
                Name = "Controlador de recuperacion x86 incluido",
                Ok = driverPresent,
                Detail = driverPresent
                    ? WorkspacePaths.DefaultLegacyInf
                    : "No se encuentra driver\\ctpdusb2-x86\\ctpdusb2.sys/.inf"
            },
            new()
            {
                Name = "Compatibilidad del controlador con este Windows",
                Ok = !is64Os && driverPresent,
                Detail = is64Os
                    ? "Windows x64 NO puede cargar ctpdusb2.sys (binario x86). Use una VM Windows de 32 bits con el actualizador oficial o un driver x64 firmado."
                    : driverPresent
                        ? "Windows de 32 bits: el driver de recuperacion oficial es compatible."
                        : "Faltan los archivos del driver de recuperacion."
            },
            new()
            {
                Name = "Firmware oficial validado",
                Ok = firmwareValid,
                Detail = firmwareValid
                    ? "Contenedor CIFF cargado y verificado estructuralmente."
                    : "Cargue el firmware oficial (ciff incluido o actualizador PDJ_A02.exe)."
            },
            new()
            {
                Name = "Secuencia de flasheo verificada en hardware",
                Ok = false,
                Detail = "PENDIENTE: el reproductor aun no se ha flasheado y la secuencia completa de comandos no se ha validado contra el dispositivo. El actualizador oficial sigue siendo la referencia."
            }
        };

        return new EnvironmentReport
        {
            OsDescription = RuntimeInformation.OSDescription,
            Is64BitOs = is64Os,
            Is64BitProcess = is64Proc,
            IsElevated = elevated,
            SecureBootEnabled = secureBoot,
            SecureBootDetail = secureDetail,
            DriverFilePresent = driverPresent,
            DriverFileDetail = driverPresent ? WorkspacePaths.DefaultLegacySys : "(ausente)",
            Checks = checks
        };
    }

    public static bool IsElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private static (bool? Enabled, string Detail) ReadSecureBoot()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State");
            if (key?.GetValue("UEFISecureBootEnabled") is int value)
                return (value != 0, value != 0 ? "Activado" : "Desactivado");
        }
        catch
        {
            // sin permisos o sin clave: se informa como desconocido
        }

        return (null, "Desconocido (no se pudo leer el estado de Secure Boot)");
    }
}
