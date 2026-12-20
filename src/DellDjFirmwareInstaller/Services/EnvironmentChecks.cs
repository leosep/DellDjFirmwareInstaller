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
                Name = "Operating system",
                Ok = true,
                Detail = $"{RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})"
            },
            new()
            {
                Name = "Process",
                Ok = true,
                WarningOnly = is64Proc,
                Detail = is64Proc ? "64-bit (WOW64 not applicable)" : "32-bit"
            },
            new()
            {
                Name = "Administrator privileges",
                Ok = elevated,
                Detail = elevated
                    ? "Elevated: can install drivers"
                    : "Not elevated: UAC will be requested when installing the driver or opening the updater"
            },
            new()
            {
                Name = "Secure Boot",
                Ok = true,
                Detail = secureDetail
            },
            new()
            {
                Name = "Bundled x86 recovery driver",
                Ok = driverPresent,
                Detail = driverPresent
                    ? WorkspacePaths.DefaultLegacyInf
                    : "driver\\ctpdusb2-x86\\ctpdusb2.sys/.inf not found"
            },
            new()
            {
                Name = "Driver compatibility with this Windows",
                Ok = !is64Os && driverPresent,
                Detail = is64Os
                    ? "Windows x64 CANNOT load ctpdusb2.sys (x86 binary). Use a 32-bit Windows VM with the official updater or a signed x64 driver."
                    : driverPresent
                        ? "32-bit Windows: the official recovery driver is compatible."
                        : "Recovery driver files are missing."
            },
            new()
            {
                Name = "Official firmware validated",
                Ok = firmwareValid,
                Detail = firmwareValid
                    ? "CIFF container loaded and structurally verified."
                    : "Load the official firmware (bundled ciff or PDJ_A02.exe updater)."
            },
            new()
            {
                Name = "Flash sequence verified on hardware",
                Ok = false,
                Detail = "PENDING: the player has not been flashed yet and the full command sequence has not been validated against the device. The official updater remains the reference."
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
            DriverFileDetail = driverPresent ? WorkspacePaths.DefaultLegacySys : "(absent)",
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
                return (value != 0, value != 0 ? "Enabled" : "Disabled");
        }
        catch
        {
            // no permission or no key: report as unknown
        }

        return (null, "Unknown (could not read Secure Boot state)");
    }
}
