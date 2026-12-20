using System.Text;
using DellDjFirmwareInstaller.Models;

namespace DellDjFirmwareInstaller.Services;

public static class ReportFormatter
{
    public static string InspectionToText(FirmwareInspection inspection)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Source...............: {inspection.SourcePath}");
        sb.AppendLine($"File SHA-256.........: {inspection.FileSha256}");
        sb.AppendLine($"File size............: {inspection.FileLength:N0} bytes");
        sb.AppendLine($"Declared CIFF size...: 0x{inspection.DeclaredCiffSize:X} ({inspection.DeclaredCiffSize:N0} bytes)");
        sb.AppendLine($"Container title......: {inspection.ContainerTitle}");
        sb.AppendLine($"Entries..............: {inspection.EntryCount}");
        sb.AppendLine($"Packed image.........: {inspection.PackedImageLength:N0} bytes, sha256 {inspection.PackedImageSha256}");
        if (!string.IsNullOrEmpty(inspection.TrailerInfo))
            sb.AppendLine($"Trailer..............: {inspection.TrailerInfo}");
        sb.AppendLine();
        foreach (var entry in inspection.Entries)
            sb.AppendLine("  " + entry.DisplayLine + (string.IsNullOrEmpty(entry.Detail) ? "" : $"  [{entry.Detail}]"));
        sb.AppendLine();
        foreach (var check in inspection.Validation)
            sb.AppendLine("  " + check.DisplayLine);
        sb.AppendLine($"STRUCTURAL VALIDATION: {(inspection.IsValid ? "OK" : "FAILED")}");
        return sb.ToString();
    }

    public static string DevicesToText(IReadOnlyList<DeviceInfo> devices)
    {
        if (devices.Count == 0)
            return "No Creative/Dell USB devices (VID_041E) were detected as present.";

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
        sb.AppendLine($"OS: {env.OsDescription}");
        sb.AppendLine($"64-bit OS: {env.Is64BitOs} | 64-bit process: {env.Is64BitProcess} | Elevated: {env.IsElevated}");
        sb.AppendLine($"Secure Boot: {env.SecureBootDetail}");
        sb.AppendLine($"Bundled x86 driver: {env.DriverFileDetail}");
        sb.AppendLine();
        foreach (var c in env.Checks)
            sb.AppendLine("  " + c.DisplayLine);
        return sb.ToString();
    }
}
