using MediaDevices;

namespace DellDjFirmwareInstaller.Services;

public sealed class MtpQueryResult
{
    public bool Found { get; init; }
    public bool Success { get; init; }
    public string PnpDeviceId { get; init; } = "";
    public string FriendlyName { get; init; } = "";
    public string Model { get; init; } = "";
    public string Manufacturer { get; init; } = "";
    public string SerialNumber { get; init; } = "";
    public string FirmwareVersion { get; init; } = "";
    public string StorageDescription { get; init; } = "";
    public ulong StorageCapacity { get; init; }
    public ulong StorageFree { get; init; }
    public string Summary { get; init; } = "";
}

/// <summary>
/// Independent post-flash verification over MTP (Windows Portable Devices via the
/// MediaDevices package). After the WinUSB flash the player re-enumerates as
/// USB\VID_041E&amp;PID_412F with service WUDFWpdMtp; MTP reports firmware
/// 2.20.07_0.00.11 on the reference unit.
/// </summary>
public static class MtpVerifier
{
    public const string ExpectedFirmwarePrefix = "2.20.07";
    public const string ReferenceFirmware = "2.20.07_0.00.11";

    public static MtpQueryResult QueryDell(Action<string>? logAction = null)
    {
        void Log(string m) => logAction?.Invoke(m);
        var tried = new List<string>();
        try
        {
            var devices = (MediaDeviceManager.Instance.GetDevices() ?? Array.Empty<MediaDevice>()).ToList();
            Log($"MTP devices: {devices.Count}");
            MediaDevice? target = null;

            foreach (var d in devices)
            {
                string id = Safe(() => d.DeviceId);
                string pnp = Safe(() => d.PnPDeviceID);
                string name = Safe(() => d.FriendlyName);
                string desc = Safe(() => d.Description);
                string blob = $"{id} {pnp} {name} {desc}";
                tried.Add($"{name} ({pnp})");
                Log($"  MTP device: {name} | PnP={pnp} | Desc={desc}");

                bool isDell = pnp.IndexOf("VID_041E&PID_412F", StringComparison.OrdinalIgnoreCase) >= 0 ||
                              pnp.IndexOf("VID_041E", StringComparison.OrdinalIgnoreCase) >= 0 ||
                              blob.IndexOf("Dell DJ", StringComparison.OrdinalIgnoreCase) >= 0 ||
                              blob.IndexOf("My Jukebox", StringComparison.OrdinalIgnoreCase) >= 0;
                if (isDell && target == null) target = d;
            }

            if (target == null)
            {
                string msg = "No Dell DJ MTP device (VID_041E / PID_412F) is present. If the player is still in recovery mode, the flash has not booted yet: physically unplug the USB cable and plug it back in, wait for Windows to enumerate the player, then verify again.";
                if (tried.Count > 0) msg += " MTP devices seen: " + string.Join("; ", tried) + ".";
                Log(msg);
                return new MtpQueryResult { Found = false, Success = false, Summary = msg };
            }

            target.Connect();
            try
            {
                string fw = Safe(() => target.FirmwareVersion);
                string model = Safe(() => target.Model);
                string mfg = Safe(() => target.Manufacturer);
                string serial = Safe(() => target.SerialNumber);
                string friendly = Safe(() => target.FriendlyName);
                string pnpId = Safe(() => target.PnPDeviceID);

                string storageDesc = "";
                ulong capacity = 0, free = 0;
                try
                {
                    foreach (var drive in target.GetDrives())
                    {
                        capacity = (ulong)Math.Max(0, drive.TotalSize);
                        free = (ulong)Math.Max(0, drive.TotalFreeSpace);
                        storageDesc = string.IsNullOrWhiteSpace(drive.VolumeLabel)
                            ? (drive.Name ?? drive.DriveFormat ?? "Storage Media")
                            : drive.VolumeLabel;
                        break;
                    }
                }
                catch (Exception ex)
                {
                    Log("Storage query warning: " + ex.Message);
                }

                Log($"MTP connected: FirmwareVersion={fw} | Model={model} | Serial={serial} | Mfg={mfg}");
                if (capacity > 0)
                    Log($"MTP storage: {storageDesc} capacity={capacity:N0} B free={free:N0} B");

                bool success = fw.StartsWith(ExpectedFirmwarePrefix, StringComparison.OrdinalIgnoreCase);
                string summary = success
                    ? $"VERIFIED: Dell DJ in MTP mode reports firmware {fw} (expected {ReferenceFirmware}). Model: {model}; serial: {serial}." +
                      (capacity > 0 ? $" Storage: {storageDesc} ({capacity:N0} bytes)." : "")
                    : $"The Dell DJ is connected over MTP, but it reports firmware '{fw}' instead of {ReferenceFirmware}. Do not reflash blindly; check the device state.";

                return new MtpQueryResult
                {
                    Found = true,
                    Success = success,
                    PnpDeviceId = pnpId,
                    FriendlyName = friendly,
                    Model = model,
                    Manufacturer = mfg,
                    SerialNumber = serial,
                    FirmwareVersion = fw,
                    StorageDescription = storageDesc,
                    StorageCapacity = capacity,
                    StorageFree = free,
                    Summary = summary
                };
            }
            finally
            {
                try { target.Disconnect(); } catch { /* best effort */ }
                try { target.Dispose(); } catch { /* best effort */ }
            }
        }
        catch (Exception ex)
        {
            string msg = "MTP verification failed: " + ex.Message + ". Make sure the player is physically replugged and visible in Windows Explorer / Devices and Printers, then try again.";
            Log(msg);
            return new MtpQueryResult { Found = false, Success = false, Summary = msg };
        }
    }

    private static string Safe(Func<string?> getter)
    {
        try { return getter() ?? ""; }
        catch { return ""; }
    }
}
