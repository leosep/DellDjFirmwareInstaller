using System.Text;
using DellDjFirmwareInstaller.Models;

namespace DellDjFirmwareInstaller.Services;

public static class ReportFormatter
{
    public static string InspectionToText(FirmwareInspection inspection)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Origen..............: {inspection.SourcePath}");
        sb.AppendLine($"SHA-256 archivo.....: {inspection.FileSha256}");
        sb.AppendLine($"Tamano archivo......: {inspection.FileLength:N0} bytes");
        sb.AppendLine($"Tamano CIFF declarado: 0x{inspection.DeclaredCiffSize:X} ({inspection.DeclaredCiffSize:N0} bytes)");
        sb.AppendLine($"Titulo contenedor...: {inspection.ContainerTitle}");
        sb.AppendLine($"Entradas............: {inspection.EntryCount}");
        sb.AppendLine($"Imagen empaquetada..: {inspection.PackedImageLength:N0} bytes, sha256 {inspection.PackedImageSha256}");
        if (!string.IsNullOrEmpty(inspection.TrailerInfo))
            sb.AppendLine($"Cola................: {inspection.TrailerInfo}");
        sb.AppendLine();
        foreach (var entry in inspection.Entries)
            sb.AppendLine("  " + entry.DisplayLine + (string.IsNullOrEmpty(entry.Detail) ? "" : $"  [{entry.Detail}]"));
        sb.AppendLine();
        foreach (var check in inspection.Validation)
            sb.AppendLine("  " + check.DisplayLine);
        sb.AppendLine($"VALIDACION ESTRUCTURAL: {(inspection.IsValid ? "OK" : "CON FALLOS")}");
        return sb.ToString();
    }

    public static string DevicesToText(IReadOnlyList<DeviceInfo> devices)
    {
        if (devices.Count == 0)
            return "No se detectaron dispositivos USB Creative/Dell (VID_041E) presentes.";

        var sb = new StringBuilder();
        foreach (var d in devices)
        {
            sb.AppendLine(d.SummaryLine);
            sb.AppendLine("    " + d.DetailLine.Replace("\n", "\n    "));
            sb.AppendLine();
        }
        return sb.ToString().TrimEnd();
    }

    public static string EnvironmentToText(EnvironmentReport env)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"SO: {env.OsDescription}");
        sb.AppendLine($"SO 64 bits: {env.Is64BitOs} | Proceso 64 bits: {env.Is64BitProcess} | Elevado: {env.IsElevated}");
        sb.AppendLine($"Secure Boot: {env.SecureBootDetail}");
        sb.AppendLine($"Driver x86 incluido: {env.DriverFileDetail}");
        sb.AppendLine();
        foreach (var c in env.Checks)
            sb.AppendLine("  " + c.DisplayLine);
        return sb.ToString();
    }
}
