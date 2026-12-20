using System.IO;
using System.Text;
using System.Text.Json;
using DellDjFirmwareInstaller.Models;

namespace DellDjFirmwareInstaller.Services;

/// <summary>
/// Headless mode for self-tests, extraction, verification, and the validated flash:
///   --selftest [--report path]
///   --extract &lt;PDJ_A02.exe&gt; &lt;output_folder&gt;
///   --inspect &lt;file.ciff&gt; [--out path]
///   --detect [--out path]
///   --probe [--out path]
///   --verify-mtp [--out path]
///   --flash --confirm-erase [--out path]
/// </summary>
public static class CliRunner
{
    private static readonly string[] CliFlags =
    {
        "--selftest", "--extract", "--inspect", "--detect", "--help", "-h", "/?",
        "--probe", "--verify-mtp", "--flash"
    };

    public static bool IsCliInvocation(string[] args) =>
        args.Any(a => CliFlags.Contains(a, StringComparer.OrdinalIgnoreCase));

    public static int Run(string[] args)
    {
        string? reportPath = GetOption(args, "--report") ?? GetOption(args, "--out");
        try
        {
            if (HasFlag(args, "--help") || HasFlag(args, "-h") || HasFlag(args, "/?"))
            {
                string help = BuildHelp();
                if (!string.IsNullOrWhiteSpace(reportPath)) WriteReport(reportPath, help);
                Console.WriteLine(help);
                return 0;
            }

            if (HasFlag(args, "--extract"))
            {
                int i = IndexOfFlag(args, "--extract");
                if (i + 2 >= args.Length) throw new ArgumentException("Usage: --extract <PDJ_A02.exe> <output_folder>");
                return RunExtract(args[i + 1], args[i + 2]);
            }

            if (HasFlag(args, "--inspect"))
            {
                int i = IndexOfFlag(args, "--inspect");
                if (i + 1 >= args.Length) throw new ArgumentException("Usage: --inspect <file.ciff> [--out path]");
                string inspectPath = args[i + 1];
                try
                {
                    var result = FirmwareLoader.LoadFromCiff(inspectPath);
                    string text = ReportFormatter.InspectionToText(result.Inspection);
                    if (!string.IsNullOrWhiteSpace(reportPath)) WriteReport(reportPath, text);
                    Console.WriteLine(text);
                    return result.Inspection.IsValid ? 0 : 2;
                }
                catch (Exception ex)
                {
                    string failure = $"INSPECTION FAILED: {inspectPath}: {ex.Message}";
                    if (!string.IsNullOrWhiteSpace(reportPath)) WriteReport(reportPath, failure);
                    Console.Error.WriteLine(failure);
                    return 2;
                }
            }

            if (HasFlag(args, "--detect"))
            {
                bool firmwareValid = false;
                try { firmwareValid = FirmwareLoader.LoadBundled().Inspection.IsValid; } catch { /* reported by the environment check */ }
                var devices = DeviceDetector.DetectDellUsbDevices();
                var env = EnvironmentChecks.Collect(firmwareValid);
                string text = "== ENVIRONMENT ==\n" + ReportFormatter.EnvironmentToText(env) +
                              "\n\n== DELL/CREATIVE DEVICES ==\n" + ReportFormatter.DevicesToText(devices);
                if (!string.IsNullOrWhiteSpace(reportPath)) WriteReport(reportPath, text);
                Console.WriteLine(text);
                return 0;
            }

            if (HasFlag(args, "--probe")) return RunProbe(reportPath);
            if (HasFlag(args, "--verify-mtp")) return RunVerifyMtp(reportPath);
            if (HasFlag(args, "--flash")) return RunFlash(args, reportPath);

            // --selftest (default)
            return RunSelfTest(reportPath ?? WorkspacePaths.SelfTestReportPath);
        }
        catch (Exception ex)
        {
            string text = "EXECUTION ERROR: " + ex;
            if (!string.IsNullOrWhiteSpace(reportPath)) WriteReport(reportPath, text);
            else if (HasFlag(args, "--selftest")) WriteReport(WorkspacePaths.SelfTestReportPath, text);
            Console.Error.WriteLine(text);
            return 1;
        }
    }

    private static string BuildHelp() =>
        "Dell DJ 20 GB Gen 2 Firmware Installer - headless commands\n" +
        "  DellDjFirmwareInstaller.exe --selftest [--report path]\n" +
        "      Validates firmware, flash payload gate, WinUSB package and environment (no USB I/O).\n" +
        "  DellDjFirmwareInstaller.exe --extract <PDJ_A02.exe> <output_folder>\n" +
        "  DellDjFirmwareInstaller.exe --inspect <file.ciff> [--out path]\n" +
        "  DellDjFirmwareInstaller.exe --detect [--out path]\n" +
        "  DellDjFirmwareInstaller.exe --probe [--out path]\n" +
        "      Read-only WinUSB session: open, version query, close. Sends no firmware.\n" +
        "  DellDjFirmwareInstaller.exe --verify-mtp [--out path]\n" +
        "      Independent verification over MTP: firmware version, model, serial, storage.\n" +
        "  DellDjFirmwareInstaller.exe --flash --confirm-erase [--out path]\n" +
        "      DESTRUCTIVE: writes official firmware over WinUSB. Erases all player content.\n" +
        "      Requires --confirm-erase. After it finishes, PHYSICALLY unplug/replug the player,\n" +
        "      then run --verify-mtp. Exit codes: 0 = firmware written (upload status 00 00),\n" +
        "      2 = confirmation required / payload gate failed, 7 = flash failed.\n";

    private static int RunProbe(string? reportPath)
    {
        var lines = new List<string> { "== WINUSB RECOVERY PROBE (READ-ONLY) ==" };
        var result = RecoveryFlasher.Probe(lines.Add);
        lines.Add("RESULT: " + (result.Success ? "OK - " : "FAILED - ") + result.Message);
        string text = string.Join(Environment.NewLine, lines);
        if (!string.IsNullOrWhiteSpace(reportPath)) WriteReport(reportPath, text);
        Console.WriteLine(text);
        return result.Success ? 0 : 4;
    }

    private static int RunVerifyMtp(string? reportPath)
    {
        var lines = new List<string> { "== MTP VERIFICATION ==" };
        var result = MtpVerifier.QueryDell(lines.Add);
        lines.Add("RESULT: " + (result.Success ? "OK - " : "FAILED - ") + result.Summary);
        string text = string.Join(Environment.NewLine, lines);
        if (!string.IsNullOrWhiteSpace(reportPath)) WriteReport(reportPath, text);
        Console.WriteLine(text);
        return result.Success ? 0 : 5;
    }

    private static int RunFlash(string[] args, string? reportPath)
    {
        if (!HasFlag(args, "--confirm-erase"))
        {
            const string warning =
                "WARNING\n" +
                "This command writes the official firmware to the Dell DJ and ERASES ALL CONTENT on the player.\n" +
                "No USB I/O was performed.\n" +
                "Re-run with --confirm-erase to continue.\n";
            if (!string.IsNullOrWhiteSpace(reportPath)) WriteReport(reportPath, warning);
            Console.WriteLine(warning);
            return 2;
        }

        var lines = new List<string> { "== WINUSB FLASH ==" };
        void Log(string message)
        {
            lines.Add($"[{DateTime.Now:HH:mm:ss}] {message}");
            Console.WriteLine(message);
        }

        byte[] payload;
        try
        {
            payload = FirmwarePayload.DeriveFromCiffFile(WorkspacePaths.DefaultCiffPath);
            Log($"Payload gate OK: {payload.Length:N0} bytes (0x{payload.Length:X}), SHA-256 {FirmwarePayload.ExpectedSha256}.");
        }
        catch (Exception ex)
        {
            Log("Payload gate FAILED: " + ex.Message + ". No USB I/O was performed.");
            if (!string.IsNullOrWhiteSpace(reportPath)) WriteReport(reportPath, string.Join(Environment.NewLine, lines));
            return 2;
        }

        var result = RecoveryFlasher.Flash(payload, Log);
        Log("RESULT: " + result.Summary);
        if (result.FirmwareWritten)
        {
            Log("NEXT: PHYSICALLY unplug and replug the player (direct port, no hub), wait for Windows to enumerate it, then run --verify-mtp.");
        }
        if (!string.IsNullOrWhiteSpace(reportPath)) WriteReport(reportPath, string.Join(Environment.NewLine, lines));
        return result.FirmwareWritten ? 0 : 7;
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
        sb.AppendLine($"Version: 1.1.0");
        sb.AppendLine($"Date: {DateTimeOffset.Now:O}");
        sb.AppendLine($"Workspace root: {WorkspacePaths.Root}");
        sb.AppendLine("Note: this self-test is read-only and does not open or write the USB device.");
        sb.AppendLine();

        // Load the bundled firmware first so the environment checks reflect its real state.
        FirmwareInspection? bundledInspection = null;
        string? firmwareError = null;
        try
        {
            var bundled = FirmwareLoader.LoadBundled();
            bundledInspection = bundled.Inspection;
            if (!bundled.Inspection.IsValid)
                failures.Add("Structural validation of the bundled CIFF has failures.");
        }
        catch (Exception ex)
        {
            firmwareError = ex.Message;
            failures.Add("Could not load the bundled firmware: " + ex.Message);
        }

        // 1) Environment
        sb.AppendLine("== 1. ENVIRONMENT ==");
        var env = EnvironmentChecks.Collect(bundledInspection?.IsValid == true);
        sb.AppendLine(ReportFormatter.EnvironmentToText(env));
        sb.AppendLine();

        // 2) Devices (read-only)
        sb.AppendLine("== 2. DELL/CREATIVE DEVICES (READ-ONLY) ==");
        var devices = DeviceDetector.DetectDellUsbDevices();
        sb.AppendLine(ReportFormatter.DevicesToText(devices));
        var recovery = devices.FirstOrDefault(d => d.IsRecoveryPid);
        var mtp = devices.FirstOrDefault(d => d.IsMtpPid);
        if (recovery == null && mtp == null)
            sb.AppendLine("NOTE: no Dell/Creative device is detected right now (neither recovery PID_4126 nor MTP PID_412F).");
        if (recovery != null)
        {
            sb.AppendLine($"Recovery device detected: {recovery.DeviceId} | {recovery.StatusText} | Service: {(string.IsNullOrWhiteSpace(recovery.Service) ? "(none)" : recovery.Service)}");
            if (env.WinUsbBound)
                sb.AppendLine("WinUSB recovery interface is available.");
            else
                sb.AppendLine("NOTE: WinUSB recovery driver is not bound; install driver\\winusb-x64\\install-winusb.ps1 (elevated) with the player in recovery mode.");
        }
        if (mtp != null)
            sb.AppendLine($"MTP device detected: {mtp.DeviceId} | {mtp.StatusText} | {mtp.DisplayName} (flashed / normal mode)");
        sb.AppendLine();

        // 3) Bundled firmware
        sb.AppendLine("== 3. BUNDLED FIRMWARE ==");
        if (bundledInspection != null)
        {
            sb.AppendLine(ReportFormatter.InspectionToText(bundledInspection));
        }
        else
        {
            sb.AppendLine("ERROR: " + (firmwareError ?? "The bundled firmware could not be loaded."));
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

        // 5) Flash payload gate
        sb.AppendLine("== 5. FLASH PAYLOAD GATE (CIFF minus final 2 zero bytes) ==");
        var payloadCheck = FirmwarePayload.TryCheckBundled();
        sb.AppendLine($"Expected: {FirmwarePayload.ExpectedLength:N0} bytes (0x{FirmwarePayload.ExpectedLength:X}), SHA-256 {FirmwarePayload.ExpectedSha256}");
        sb.AppendLine($"Result:   {(payloadCheck.Ok ? "OK" : "FAILED")} - {payloadCheck.Detail}");
        if (!payloadCheck.Ok) failures.Add("Flash payload gate failed: " + payloadCheck.Detail);
        sb.AppendLine();

        // 6) WinUSB driver package
        sb.AppendLine("== 6. WINUSB RECOVERY DRIVER PACKAGE (driver\\winusb-x64) ==");
        foreach (string path in new[]
                 {
                     WorkspacePaths.DefaultWinUsbInf, WorkspacePaths.DefaultWinUsbCatalog,
                     WorkspacePaths.DefaultWinUsbRootCert, WorkspacePaths.DefaultWinUsbSignerCert,
                     WorkspacePaths.DefaultWinUsbInstallScript, WorkspacePaths.DefaultWinUsbRemoveScript
                 })
        {
            bool exists = File.Exists(path);
            sb.AppendLine($"  {Path.GetFileName(path),-32} {(exists ? "present" : "MISSING")}");
            if (!exists) failures.Add("WinUSB driver package file is missing: " + path);
        }
        if (File.Exists(WorkspacePaths.DefaultWinUsbInf))
            sb.AppendLine($"  INF SHA-256: {FirmwarePayload.Sha256(File.ReadAllBytes(WorkspacePaths.DefaultWinUsbInf))}");
        sb.AppendLine($"  Interface GUID: {{{WinUsbRecoveryDevice.InterfaceGuid}}} | bound now: {env.WinUsbBound}");
        sb.AppendLine("  Legacy x86 driver ctpdusb2.sys remains bundled for 32-bit Windows / the official updater; Windows x64 cannot load it.");
        sb.AppendLine();

        // 7) Reference hardware validation
        sb.AppendLine("== 7. FLASH SEQUENCE VERIFIED ON HARDWARE ==");
        sb.AppendLine("  Date: 2026-12-19. Live WinUSB flash of this unit succeeded: 9 chunks sent, upload status 00 00,");
        sb.AppendLine("  post-flash response 00 02, final close timed out (expected), physical replug booted MTP mode.");
        sb.AppendLine("  Post-flash identity: USB\\VID_041E&PID_412F, class WPD, service WUDFWpdMtp;");
        sb.AppendLine("  MTP firmware query: 2.20.07_0.00.11 (see docs/TESTS.md).");
        sb.AppendLine("  This self-test did not touch the device.");
        sb.AppendLine();

        // 8) Result
        sb.AppendLine("== 8. RESULT ==");
        var firmwareChecks = env.Checks;
        foreach (var c in firmwareChecks)
            sb.AppendLine("  " + c.DisplayLine);
        sb.AppendLine();

        if (failures.Count == 0)
        {
            sb.AppendLine("SELF-TEST RESULT: OK (no firmware/extraction/payload/package failures)");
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

    private static bool HasFlag(string[] args, string flag) =>
        args.Any(a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));

    private static int IndexOfFlag(string[] args, string flag) =>
        Array.FindIndex(args, a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));

    private static string? GetOption(string[] args, string name)
    {
        int i = IndexOfFlag(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
