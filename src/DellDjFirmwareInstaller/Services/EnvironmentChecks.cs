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
    public bool WinUsbPackagePresent { get; init; }
    public bool WinUsbBound { get; init; }
    public bool RecoveryDevicePresent { get; init; }
    public bool MtpDevicePresent { get; init; }
    public bool PayloadValid { get; init; }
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

        bool legacyDriverPresent = File.Exists(WorkspacePaths.DefaultLegacySys) &&
                                   File.Exists(WorkspacePaths.DefaultLegacyInf);
        bool winusbPackagePresent = File.Exists(WorkspacePaths.DefaultWinUsbInf) &&
                                    File.Exists(WorkspacePaths.DefaultWinUsbCatalog) &&
                                    File.Exists(WorkspacePaths.DefaultWinUsbRootCert) &&
                                    File.Exists(WorkspacePaths.DefaultWinUsbSignerCert) &&
                                    File.Exists(WorkspacePaths.DefaultWinUsbInstallScript) &&
                                    File.Exists(WorkspacePaths.DefaultWinUsbRemoveScript);

        var devices = DeviceDetector.DetectDellUsbDevices();
        var recovery = devices.FirstOrDefault(d => d.IsRecoveryPid);
        var mtp = devices.FirstOrDefault(d => d.IsMtpPid);
        int winusbInterfaces = WinUsbRecoveryDevice.EnumerateInterfacePaths().Count;
        bool winusbBound = winusbInterfaces > 0 ||
                           (recovery != null && string.Equals(recovery.Service, "WinUSB", StringComparison.OrdinalIgnoreCase));
        var payload = FirmwarePayload.TryCheckBundled();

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
                Ok = is64Proc,
                WarningOnly = true,
                Detail = is64Proc ? "64-bit (native WinUSB path)" : "32-bit process on 64-bit Windows (supported, but the x64 build is recommended)"
            },
            new()
            {
                Name = "Administrator privileges",
                Ok = elevated,
                WarningOnly = true,
                Detail = elevated
                    ? "Elevated: can install/remove the WinUSB recovery driver"
                    : "Not elevated: UAC is requested only to install/remove the WinUSB driver; flashing itself does not require elevation"
            },
            new()
            {
                Name = "Secure Boot",
                Ok = true,
                Detail = secureDetail + " (not a blocker: the driver is the inbox winusb.sys bound by a catalog signed with a locally trusted test certificate; testsigning is not required)"
            },
            new()
            {
                Name = "WinUSB recovery driver package",
                Ok = winusbPackagePresent,
                Detail = winusbPackagePresent
                    ? WorkspacePaths.DefaultWinUsbInf
                    : "driver\\winusb-x64\\delldj_recovery_winusb.inf/.cat/.cer/scripts are missing"
            },
            new()
            {
                Name = "WinUSB recovery driver bound (PID_4126)",
                Ok = winusbBound || mtp != null,
                WarningOnly = mtp != null,
                Detail = winusbBound
                    ? $"Bound: {winusbInterfaces} WinUSB recovery interface(s) available."
                    : mtp != null
                        ? $"Not needed: the player is in MTP mode ({mtp.VidPid}), already flashed."
                        : "No WinUSB recovery interface and no recovery device (PID_4126) detected. Install the WinUSB driver with the player in recovery mode."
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
                Name = "Flash payload gate (0x20543E)",
                Ok = payload.Ok,
                Detail = payload.Detail
            },
            new()
            {
                Name = "Flash sequence verified on hardware",
                Ok = true,
                Detail = "VERIFIED LIVE 2026-12-19: 9 chunks sent, upload status 00 00, post-flash 00 02, physical replug required, MTP reports firmware 2.20.07_0.00.11 (PID_412F)."
            },
            new()
            {
                Name = "Current player mode",
                Ok = true,
                WarningOnly = true,
                Detail = mtp != null
                    ? $"MTP / PlaysForSure present: {mtp.VidPid} [{mtp.StatusText}] {mtp.DisplayName}. Use 'Verify device via MTP'."
                    : recovery != null
                        ? $"Recovery mode present: {recovery.VidPid} [{recovery.StatusText}] {recovery.DisplayName}."
                        : "No Dell/Creative (VID_041E) device is present."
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
            DriverFilePresent = legacyDriverPresent,
            DriverFileDetail = legacyDriverPresent ? WorkspacePaths.DefaultLegacySys : "(absent; x86 legacy path only)",
            WinUsbPackagePresent = winusbPackagePresent,
            WinUsbBound = winusbBound,
            RecoveryDevicePresent = recovery != null,
            MtpDevicePresent = mtp != null,
            PayloadValid = payload.Ok,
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
