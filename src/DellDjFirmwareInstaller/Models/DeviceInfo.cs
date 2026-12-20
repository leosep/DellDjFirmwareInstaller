namespace DellDjFirmwareInstaller.Models;

public sealed class DeviceInfo
{
    public string DeviceId { get; init; } = "";
    public string VidPid { get; init; } = "";
    public string InstanceId { get; init; } = "";
    public string Description { get; init; } = "";
    public string FriendlyName { get; init; } = "";
    public string DriverKey { get; init; } = "";
    public string Service { get; init; } = "";
    public string Mfg { get; init; } = "";
    public string ExpectedName { get; init; } = "";
    public uint ProblemCode { get; init; }
    public uint StatusFlags { get; init; }
    public bool Present { get; init; }
    public bool IsRecoveryPid { get; init; }
    public bool IsMtpPid { get; init; }

    public string ModeText => IsRecoveryPid
        ? "RECOVERY MODE"
        : IsMtpPid
            ? "Normal mode / MTP"
            : "Dell USB (other mode)";

    public string StatusText
    {
        get
        {
            if (!Present) return "Not present";
            if (ProblemCode == 0) return "OK";
            if (ProblemCode == 28) return "No driver installed (Code 28)";
            return $"Driver problem (Code {ProblemCode})";
        }
    }

    public string DisplayName
    {
        get
        {
            string name = !string.IsNullOrWhiteSpace(FriendlyName) ? FriendlyName : Description;
            if (string.IsNullOrWhiteSpace(name)) name = ExpectedName;
            if (string.IsNullOrWhiteSpace(name)) name = DeviceId;
            return name;
        }
    }

    public string SummaryLine =>
        $"{DisplayName}  |  {VidPid}  |  {StatusText}  |  {ModeText}";

    public string DetailLine =>
        $"ID: {DeviceId}\nDescription: {Description}\nDriver: {(string.IsNullOrWhiteSpace(DriverKey) ? "(none)" : DriverKey)}\nService: {(string.IsNullOrWhiteSpace(Service) ? "(none)" : Service)}\nManufacturer: {(string.IsNullOrWhiteSpace(Mfg) ? "(unknown)" : Mfg)}";
}

public sealed class CheckItem
{
    public string Name { get; init; } = "";
    public bool Ok { get; init; }
    public bool WarningOnly { get; init; }
    public string Detail { get; init; } = "";

    public string Symbol => Ok ? "[OK]" : WarningOnly ? "[!]" : "[X]";
    public string DisplayLine => $"{Symbol} {Name}: {Detail}";
}
