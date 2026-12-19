using System.IO;
using System.Text;
using System.Text.Json;
using DellDjFirmwareInstaller.Models;

namespace DellDjFirmwareInstaller.Services;

/// <summary>
/// Modo sin interfaz para autopruebas y extraccion:
///   --selftest [--report ruta]
///   --extract &lt;PDJ_A02.exe&gt; &lt;carpeta_salida&gt;
///   --inspect &lt;archivo.ciff&gt; [--out ruta]
///   --detect [--out ruta]
/// </summary>
public static class CliRunner
{
    public static bool IsCliInvocation(string[] args) =>
        args.Any(a => a is "--selftest" or "--extract" or "--inspect" or "--detect" or "--help" or "-h" or "/?");

    public static int Run(string[] args)
    {
        string? reportPath = GetOption(args, "--report") ?? GetOption(args, "--out");
        try
        {
            if (args.Contains("--help") || args.Contains("-h") || args.Contains("/?"))
            {
                const string help = "Uso:\n  DellDjFirmwareInstaller.exe --selftest [--report ruta]\n  DellDjFirmwareInstaller.exe --extract <PDJ_A02.exe> <carpeta_salida>\n  DellDjFirmwareInstaller.exe --inspect <archivo.ciff> [--out ruta]\n  DellDjFirmwareInstaller.exe --detect [--out ruta]\n";
                WriteReport(reportPath ?? WorkspacePaths.SelfTestReportPath, help);
                Console.WriteLine(help);
                return 0;
            }

            if (args.Contains("--extract"))
            {
                int i = Array.IndexOf(args, "--extract");
                if (i + 2 >= args.Length) throw new ArgumentException("Uso: --extract <PDJ_A02.exe> <carpeta_salida>");
                return RunExtract(args[i + 1], args[i + 2]);
            }

            if (args.Contains("--inspect"))
            {
                int i = Array.IndexOf(args, "--inspect");
                if (i + 1 >= args.Length) throw new ArgumentException("Uso: --inspect <archivo.ciff> [--out ruta]");
                var result = FirmwareLoader.LoadFromCiff(args[i + 1]);
                string text = ReportFormatter.InspectionToText(result.Inspection);
                if (!string.IsNullOrWhiteSpace(reportPath)) WriteReport(reportPath, text);
                Console.WriteLine(text);
                return result.Inspection.IsValid ? 0 : 2;
            }

            if (args.Contains("--detect"))
            {
                var devices = DeviceDetector.DetectDellUsbDevices();
                var env = EnvironmentChecks.Collect(false);
                string text = "== ENTORNO ==\n" + ReportFormatter.EnvironmentToText(env) +
                              "\n\n== DISPOSITIVOS DELL/CREATIVE ==\n" + ReportFormatter.DevicesToText(devices);
                if (!string.IsNullOrWhiteSpace(reportPath)) WriteReport(reportPath, text);
                Console.WriteLine(text);
                return 0;
            }

            // --selftest (por defecto)
            return RunSelfTest(reportPath ?? WorkspacePaths.SelfTestReportPath);
        }
        catch (Exception ex)
        {
            string text = "ERROR DE EJECUCION: " + ex;
            WriteReport(reportPath ?? WorkspacePaths.SelfTestReportPath, text);
            Console.Error.WriteLine(text);
            return 1;
        }
    }

    private static int RunExtract(string exePath, string outputDir)
    {
        var blobs = UpdaterBlobExtractor.ExtractFromPe(exePath);
        Directory.CreateDirectory(outputDir);
        var index = new List<object>();

        foreach (var blob in blobs)
        {
            string fileName = blob.SuggestedFileName;
            string outPath = Path.Combine(outputDir, fileName);
            File.WriteAllBytes(outPath, blob.Output);
            index.Add(new
            {
                blob.Index,
                blob.FileOffset,
                VirtualAddress = $"0x{blob.VirtualAddress:X8}",
                blob.CompressedLength,
                blob.OutputLength,
                blob.Kind,
                blob.Sha256,
                File = fileName,
                blob.Preview
            });
        }

        string json = JsonSerializer.Serialize(index, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(Path.Combine(outputDir, "index.json"), json, new UTF8Encoding(false));
        Console.WriteLine($"Extraidos {blobs.Count} blobs de {exePath} en {outputDir}");
        foreach (var b in blobs)
            Console.WriteLine($"  {b.SuggestedFileName,-22} {b.Kind,-7} comp={b.CompressedLength,8} out={b.OutputLength,9} wa=0x{b.VirtualAddress:X8} sha256={b.Sha256[..16]}");

        return blobs.Any(b => b.Kind == "CIFF") ? 0 : 3;
    }

    private static int RunSelfTest(string reportPath)
    {
        var sb = new StringBuilder();
        var failures = new List<string>();
        sb.AppendLine("=== AUTOPRUEBA DELL DJ GEN 2 FIRMWARE INSTALLER ===");
        sb.AppendLine($"Fecha: {DateTimeOffset.Now:O}");
        sb.AppendLine($"Raiz del espacio de trabajo: {WorkspacePaths.Root}");
        sb.AppendLine();

        // 1) Entorno
        sb.AppendLine("== 1. ENTORNO ==");
        var env = EnvironmentChecks.Collect(false);
        sb.AppendLine(ReportFormatter.EnvironmentToText(env));
        sb.AppendLine();

        // 2) Dispositivos (solo lectura)
        sb.AppendLine("== 2. DISPOSITIVOS DELL/CREATIVE (SOLO LECTURA) ==");
        var devices = DeviceDetector.DetectDellUsbDevices();
        sb.AppendLine(ReportFormatter.DevicesToText(devices));
        var recovery = devices.FirstOrDefault(d => d.IsRecoveryPid);
        if (recovery == null)
        {
            sb.AppendLine("AVISO: no se detecta ahora mismo un dispositivo en PID de recuperacion (4126/4111/4127).");
        }
        else
        {
            sb.AppendLine($"Dispositivo de recuperacion detectado: {recovery.DeviceId} | {recovery.StatusText}");
            if (recovery.ProblemCode != 0)
                sb.AppendLine($"AVISO: el dispositivo tiene problema {recovery.ProblemCode}; no hay controlador enlazado.");
        }
        sb.AppendLine();

        // 3) Firmware incluido
        sb.AppendLine("== 3. FIRMWARE INCLUIDO ==");
        FirmwareInspection? bundledInspection = null;
        try
        {
            var bundled = FirmwareLoader.LoadBundled();
            bundledInspection = bundled.Inspection;
            sb.AppendLine(ReportFormatter.InspectionToText(bundled.Inspection));
            if (!bundled.Inspection.IsValid)
                failures.Add("La validacion estructural del CIFF incluido tiene fallos.");
        }
        catch (Exception ex)
        {
            failures.Add("No se pudo cargar el firmware incluido: " + ex.Message);
            sb.AppendLine("ERROR: " + ex.Message);
        }
        sb.AppendLine();

        // 4) Extraccion desde el actualizador oficial
        sb.AppendLine("== 4. EXTRACCION DESDE PDJ_A02.exe ==");
        if (File.Exists(WorkspacePaths.DefaultUpdaterExe))
        {
            try
            {
                var blobs = UpdaterBlobExtractor.ExtractFromPe(WorkspacePaths.DefaultUpdaterExe);
                sb.AppendLine($"Blobs extraidos: {blobs.Count}");
                foreach (var b in blobs)
                {
                    sb.AppendLine($"  {b.SuggestedFileName,-22} {b.Kind,-7} comp={b.CompressedLength,8} out={b.OutputLength,9} va=0x{b.VirtualAddress:X8} sha256={b.Sha256}");
                    sb.AppendLine($"    preview: {b.Preview}");
                }

                var ciff = blobs.FirstOrDefault(b => b.Kind == "CIFF");
                if (ciff == null)
                {
                    failures.Add("No se encontro blob CIFF dentro de PDJ_A02.exe.");
                }
                else
                {
                    var extractedInspection = CiffParser.Inspect(ciff.Output, WorkspacePaths.DefaultUpdaterExe + " (blob CIFF)");
                    if (!extractedInspection.IsValid)
                        failures.Add("El CIFF extraido del actualizador no pasa la validacion.");
                    if (bundledInspection != null && bundledInspection.FileSha256 != extractedInspection.FileSha256)
                        failures.Add("El CIFF incluido no coincide con el extraido de PDJ_A02.exe.");
                    else if (bundledInspection != null)
                        sb.AppendLine("COINCIDENCIA: el CIFF extraido de PDJ_A02.exe es identico (SHA-256) al CIFF incluido.");
                }
            }
            catch (Exception ex)
            {
                failures.Add("Fallo la extraccion desde PDJ_A02.exe: " + ex.Message);
                sb.AppendLine("ERROR: " + ex.Message);
            }
        }
        else
        {
            sb.AppendLine("AVISO: no esta firmware\\official\\PDJ_A02.exe; se omite la comparacion de extraccion.");
        }
        sb.AppendLine();

        // 5) Archivos de driver
        sb.AppendLine("== 5. DRIVER DE RECUPERACION X86 ==");
        sb.AppendLine($"INF: {WorkspacePaths.DefaultLegacyInf} -> {(File.Exists(WorkspacePaths.DefaultLegacyInf) ? "presente" : "AUSENTE")}");
        sb.AppendLine($"SYS: {WorkspacePaths.DefaultLegacySys} -> {(File.Exists(WorkspacePaths.DefaultLegacySys) ? "presente" : "AUSENTE")}");
        sb.AppendLine("Nota: ctpdusb2.sys es x86; Windows x64 no puede cargarlo. En x64 usar VM Windows de 32 bits o driver x64 firmado.");
        sb.AppendLine();

        // 6) Resultado
        sb.AppendLine("== 6. RESULTADO ==");
        var firmwareChecks = bundledInspection != null
            ? EnvironmentChecks.Collect(bundledInspection.IsValid).Checks
            : EnvironmentChecks.Collect(false).Checks;
        foreach (var c in firmwareChecks)
            sb.AppendLine("  " + c.DisplayLine);
        sb.AppendLine();
        sb.AppendLine("Bloqueos conocidos (esperados, no fallos de compilacion):");
        sb.AppendLine("  - Windows x64 no carga ctpdusb2.sys (x86); el dispositivo sigue sin driver (Codigo 28).");
        sb.AppendLine("  - La secuencia completa de comandos de flasheo no se ha ejecutado contra hardware; no se flashea automaticamente.");
        sb.AppendLine("  - El actualizador oficial PDJ_A02.exe + driver x86 funcionan en un Windows de 32 bits (VM con passthrough USB).");
        sb.AppendLine();

        if (failures.Count == 0)
        {
            sb.AppendLine("RESULTADO AUTOPRUEBA: OK (sin fallos de firmware/extraccion)");
        }
        else
        {
            sb.AppendLine("RESULTADO AUTOPRUEBA: FALLOS");
            foreach (var f in failures) sb.AppendLine("  - " + f);
        }

        string report = sb.ToString();
        WriteReport(reportPath, report);
        Console.WriteLine(report);
        return failures.Count == 0 ? 0 : 2;
    }

    private static void WriteReport(string path, string text)
    {
        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, text, new UTF8Encoding(false));
        }
        catch
        {
            // la salida por consola sigue siendo el canal alternativo
        }
    }

    private static string? GetOption(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
