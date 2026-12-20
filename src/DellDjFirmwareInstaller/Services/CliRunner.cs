using System.IO;
using System.Text;
using System.Text.Json;
using DellDjFirmwareInstaller.Models;

namespace DellDjFirmwareInstaller.Services;

/// <summary>
/// Headless mode for self-tests and extraction:
///   --selftest [--report path]
///   --extract &lt;PDJ_A02.exe&gt; &lt;output_folder&gt;
///   --inspect &lt;file.ciff&gt; [--out path]
///   --detect [--out path]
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
                const string help = "Usage:\n  DellDjFirmwareInstaller.exe --selftest [--report path]\n  DellDjFirmwareInstaller.exe --extract <PDJ_A02.exe> <output_folder>\n  DellDjFirmwareInstaller.exe --inspect <file.ciff> [--out path]\n  DellDjFirmwareInstaller.exe --detect [--out path]\n";
                WriteReport(reportPath ?? WorkspacePaths.SelfTestReportPath, help);
                Console.WriteLine(help);
                return 0;
            }

            if (args.Contains("--extract"))
            {
                int i = Array.IndexOf(args, "--extract");
                if (i + 2 >= args.Length) throw new ArgumentException("Usage: --extract <PDJ_A02.exe> <output_folder>");
                return RunExtract(args[i + 1], args[i + 2]);
            }

            if (args.Contains("--inspect"))
            {
                int i = Array.IndexOf(args, "--inspect");
                if (i + 1 >= args.Length) throw new ArgumentException("Usage: --inspect <file.ciff> [--out path]");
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
                string text = "== ENVIRONMENT ==\n" + ReportFormatter.EnvironmentToText(env) +
                              "\n\n== DELL/CREATIVE DEVICES ==\n" + ReportFormatter.DevicesToText(devices);
                if (!string.IsNullOrWhiteSpace(reportPath)) WriteReport(reportPath, text);
                Console.WriteLine(text);
                return 0;
            }

            // --selftest (default)
            return RunSelfTest(reportPath ?? WorkspacePaths.SelfTestReportPath);
        }
        catch (Exception ex)
        {
            string text = "EXECUTION ERROR: " + ex;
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
        Console.WriteLine($"Extracted {blobs.Count} blobs from {exePath} into {outputDir}");
        foreach (var b in blobs)
            Console.WriteLine($"  {b.SuggestedFileName,-22} {b.Kind,-7} comp={b.CompressedLength,8} out={b.OutputLength,9} va=0x{b.VirtualAddress:X8} sha256={b.Sha256[..16]}");

        return blobs.Any(b => b.Kind == "CIFF") ? 0 : 3;
    }

    private static int RunSelfTest(string reportPath)
    {
        var sb = new StringBuilder();
        var failures = new List<string>();
        sb.AppendLine("=== DELL DJ GEN 2 FIRMWARE INSTALLER SELF-TEST ===");
        sb.AppendLine($"Date: {DateTimeOffset.Now:O}");
        sb.AppendLine($"Workspace root: {WorkspacePaths.Root}");
        sb.AppendLine();

        // 1) Environment
        sb.AppendLine("== 1. ENVIRONMENT ==");
        var env = EnvironmentChecks.Collect(false);
        sb.AppendLine(ReportFormatter.EnvironmentToText(env));
        sb.AppendLine();

        // 2) Devices (read-only)
        sb.AppendLine("== 2. DELL/CREATIVE DEVICES (READ-ONLY) ==");
        var devices = DeviceDetector.DetectDellUsbDevices();
        sb.AppendLine(ReportFormatter.DevicesToText(devices));
        var recovery = devices.FirstOrDefault(d => d.IsRecoveryPid);
        if (recovery == null)
        {
            sb.AppendLine("WARNING: no device in a recovery PID (4126/4111/4127) is detected right now.");
        }
        else
        {
            sb.AppendLine($"Recovery device detected: {recovery.DeviceId} | {recovery.StatusText}");
            if (recovery.ProblemCode != 0)
                sb.AppendLine($"WARNING: the device has problem {recovery.ProblemCode}; no driver is bound.");
        }
        sb.AppendLine();

        // 3) Bundled firmware
        sb.AppendLine("== 3. BUNDLED FIRMWARE ==");
        FirmwareInspection? bundledInspection = null;
        try
        {
            var bundled = FirmwareLoader.LoadBundled();
            bundledInspection = bundled.Inspection;
            sb.AppendLine(ReportFormatter.InspectionToText(bundled.Inspection));
            if (!bundled.Inspection.IsValid)
                failures.Add("Structural validation of the bundled CIFF has failures.");
        }
        catch (Exception ex)
        {
            failures.Add("Could not load the bundled firmware: " + ex.Message);
            sb.AppendLine("ERROR: " + ex.Message);
        }
        sb.AppendLine();

        // 4) Extraction from the official updater
        sb.AppendLine("== 4. EXTRACTION FROM PDJ_A02.exe ==");
        if (File.Exists(WorkspacePaths.DefaultUpdaterExe))
        {
            try
            {
                var blobs = UpdaterBlobExtractor.ExtractFromPe(WorkspacePaths.DefaultUpdaterExe);
                sb.AppendLine($"Extracted blobs: {blobs.Count}");
                foreach (var b in blobs)
                {
                    sb.AppendLine($"  {b.SuggestedFileName,-22} {b.Kind,-7} comp={b.CompressedLength,8} out={b.OutputLength,9} va=0x{b.VirtualAddress:X8} sha256={b.Sha256}");
                    sb.AppendLine($"    preview: {b.Preview}");
                }

                var ciff = blobs.FirstOrDefault(b => b.Kind == "CIFF");
                if (ciff == null)
                {
                    failures.Add("No CIFF blob was found inside PDJ_A02.exe.");
                }
                else
                {
                    var extractedInspection = CiffParser.Inspect(ciff.Output, WorkspacePaths.DefaultUpdaterExe + " (CIFF blob)");
                    if (!extractedInspection.IsValid)
                        failures.Add("The CIFF extracted from the updater fails validation.");
                    if (bundledInspection != null && bundledInspection.FileSha256 != extractedInspection.FileSha256)
                        failures.Add("The bundled CIFF does not match the one extracted from PDJ_A02.exe.");
                    else if (bundledInspection != null)
                        sb.AppendLine("MATCH: the CIFF extracted from PDJ_A02.exe is identical (SHA-256) to the bundled CIFF.");
                }
            }
            catch (Exception ex)
            {
                failures.Add("Extraction from PDJ_A02.exe failed: " + ex.Message);
                sb.AppendLine("ERROR: " + ex.Message);
            }
        }
        else
        {
            sb.AppendLine("WARNING: firmware\\official\\PDJ_A02.exe is missing; skipping the extraction comparison.");
        }
        sb.AppendLine();

        // 5) Driver files
        sb.AppendLine("== 5. X86 RECOVERY DRIVER ==");
        sb.AppendLine($"INF: {WorkspacePaths.DefaultLegacyInf} -> {(File.Exists(WorkspacePaths.DefaultLegacyInf) ? "present" : "MISSING")}");
        sb.AppendLine($"SYS: {WorkspacePaths.DefaultLegacySys} -> {(File.Exists(WorkspacePaths.DefaultLegacySys) ? "present" : "MISSING")}");
        sb.AppendLine("Note: ctpdusb2.sys is x86; Windows x64 cannot load it. On x64 use a 32-bit Windows VM or a signed x64 driver.");
        sb.AppendLine();

        // 6) Result
        sb.AppendLine("== 6. RESULT ==");
        var firmwareChecks = bundledInspection != null
            ? EnvironmentChecks.Collect(bundledInspection.IsValid).Checks
            : EnvironmentChecks.Collect(false).Checks;
        foreach (var c in firmwareChecks)
            sb.AppendLine("  " + c.DisplayLine);
        sb.AppendLine();
        sb.AppendLine("Known blockers (expected, not build failures):");
        sb.AppendLine("  - Windows x64 cannot load ctpdusb2.sys (x86); the device remains without a driver (Code 28).");
        sb.AppendLine("  - The full flash command sequence has not been run against hardware; no automatic flashing is performed.");
        sb.AppendLine("  - The official updater PDJ_A02.exe + x86 driver work on 32-bit Windows (VM with USB passthrough).");
        sb.AppendLine();

        if (failures.Count == 0)
        {
            sb.AppendLine("SELF-TEST RESULT: OK (no firmware/extraction failures)");
        }
        else
        {
            sb.AppendLine("SELF-TEST RESULT: FAILED");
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
            // console output remains the fallback channel
        }
    }

    private static string? GetOption(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
