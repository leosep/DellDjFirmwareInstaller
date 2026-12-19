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
        ? "MODO RECUPERACION"
        : IsMtpPid
            ? "Modo normal / MTP"
            : "Dell USB (otro modo)";

    public string StatusText
    {
        get
        {
            if (!Present) return "No presente";
            if (ProblemCode == 0) return "Correcto";
            if (ProblemCode == 28) return "Sin controlador instalado (Codigo 28)";
            return $"Problema de controlador (Codigo {ProblemCode})";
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
        $"ID: {DeviceId}\nDescripcion: {Description}\nControlador: {(string.IsNullOrWhiteSpace(DriverKey) ? "(ninguno)" : DriverKey)}\nServicio: {(string.IsNullOrWhiteSpace(Service) ? "(ninguno)" : Service)}\nFabricante: {(string.IsNullOrWhiteSpace(Mfg) ? "(desconocido)" : Mfg)}";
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
