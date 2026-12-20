using System.Runtime.InteropServices;
using System.Text;
using DellDjFirmwareInstaller.Models;
using Microsoft.Win32;

namespace DellDjFirmwareInstaller.Services;

/// <summary>
/// Detects Creative/Dell USB devices (VID_041E) present on the system.
/// It does not install or open the device: it only reads the enumeration registry
/// and queries the devnode status through cfgmgr32.
/// </summary>
public static class DeviceDetector
{
    private const string UsbEnumKey = @"SYSTEM\CurrentControlSet\Enum\USB";
    private const uint CrSuccess = 0;

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Locate_DevNodeW(out uint pdnDevInst, string pDeviceID, uint ulFlags);

    [DllImport("cfgmgr32.dll")]
    private static extern uint CM_Get_DevNode_Status(out uint pulStatus, out uint pulProblemNumber, uint dnDevInst, uint ulFlags);

    private static readonly Dictionary<string, (string Expected, bool Recovery, bool Mtp)> KnownPids =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["4126"] = ("Dell DJ (Gen 2) - recovery", true, false),
            ["4111"] = ("Dell Digital Jukebox - recovery", true, false),
            ["4127"] = ("Dell Pocket DJ - recovery", true, false),
            ["412F"] = ("Dell DJ (Gen 2) - MTP / PlaysForSure", false, true),
            ["4130"] = ("Dell DJ (Gen 2) - MTP / PlaysForSure", false, true),
            ["411D"] = ("Dell DJ - normal mode", false, false),
            ["411E"] = ("Dell DJ - normal mode", false, false),
            ["4100"] = ("Dell DJ - normal mode", false, false),
            ["4101"] = ("Dell DJ - normal mode", false, false),
            ["4108"] = ("Dell DJ - normal mode", false, false),
            ["4109"] = ("Dell DJ - normal mode", false, false),
            ["410B"] = ("Dell DJ - normal mode", false, false),
            ["4110"] = ("Dell DJ - normal mode", false, false),
            ["411B"] = ("Dell DJ - normal mode", false, false),
            ["4136"] = ("Dell DJ - normal mode", false, false)
        };

    public static IReadOnlyList<DeviceInfo> DetectDellUsbDevices()
    {
        var result = new List<DeviceInfo>();

        try
        {
            using var usb = Registry.LocalMachine.OpenSubKey(UsbEnumKey);
            if (usb == null) return result;

            foreach (string vidPid in usb.GetSubKeyNames())
            {
                if (!vidPid.StartsWith("VID_041E&PID_", StringComparison.OrdinalIgnoreCase))
                    continue;

                string pid = vidPid["VID_041E&PID_".Length..].Trim();
                KnownPids.TryGetValue(pid, out var known);
                bool isKnown = KnownPids.ContainsKey(pid);

                using var deviceKey = usb.OpenSubKey(vidPid);
                if (deviceKey == null) continue;

                foreach (string instance in deviceKey.GetSubKeyNames())
                {
                    string deviceId = $@"USB\{vidPid}\{instance}";
                    uint locate = CM_Locate_DevNodeW(out uint devInst, deviceId, 0);
                    if (locate != CrSuccess)
                        continue; // not physically present

                    uint problem = 0;
                    uint status = 0;
                    CM_Get_DevNode_Status(out status, out problem, devInst, 0);

                    using var instanceKey = deviceKey.OpenSubKey(instance);
                    string rawDesc = ReadString(instanceKey, "DeviceDesc");
                    string friendly = ReadString(instanceKey, "FriendlyName");
                    string drv = ReadString(instanceKey, "Driver");
                    string service = ReadString(instanceKey, "Service");
                    string mfg = ReadString(instanceKey, "Mfg");

                    result.Add(new DeviceInfo
                    {
                        DeviceId = deviceId,
                        VidPid = vidPid.ToUpperInvariant(),
                        InstanceId = instance,
                        Description = CleanDescription(rawDesc),
                        FriendlyName = friendly,
                        DriverKey = drv,
                        Service = service,
                        Mfg = mfg,
                        ExpectedName = isKnown ? known.Expected : "Dell USB (VID_041E)",
                        ProblemCode = problem,
                        StatusFlags = status,
                        Present = true,
                        IsRecoveryPid = isKnown && known.Recovery,
                        IsMtpPid = isKnown && known.Mtp
                    });
                }
            }
        }
        catch
        {
            // best-effort enumeration; the caller displays the empty list
        }

        return result
            .OrderByDescending(d => d.IsRecoveryPid)
            .ThenBy(d => d.VidPid, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string ReadString(RegistryKey? key, string name)
    {
        if (key == null) return "";
        return key.GetValue(name) as string ?? "";
    }

    private static string CleanDescription(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        // Typical format: "@usb.inf,%usb\vid_041e&pid_4126.devicedesc%;Dell DJ"
        int idx = raw.LastIndexOf(';');
        return (idx >= 0 ? raw[(idx + 1)..] : raw).Trim();
    }
}
