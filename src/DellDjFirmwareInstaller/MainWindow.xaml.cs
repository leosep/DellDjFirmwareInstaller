using System.IO;
using System.Windows;
using System.Windows.Controls;
using DellDjFirmwareInstaller.Models;
using DellDjFirmwareInstaller.Services;
using Microsoft.Win32;

namespace DellDjFirmwareInstaller;

public partial class MainWindow : Window
{
    private List<DeviceInfo> _devices = new();
    private FirmwareLoadResult? _firmware;
    private EnvironmentReport? _environment;
    private bool _busy;

    public MainWindow()
    {
        InitializeComponent();
        FitToWorkArea();
    }

    private void FitToWorkArea()
    {
        var area = SystemParameters.WorkArea;
        if (area.Width <= 0 || area.Height <= 0) return;

        const double margin = 24;
        MinWidth = Math.Min(MinWidth, Math.Max(320, area.Width));
        MinHeight = Math.Min(MinHeight, Math.Max(240, area.Height));
        MaxWidth = Math.Max(MinWidth, area.Width);
        MaxHeight = Math.Max(MinHeight, area.Height);
        Width = Math.Min(Width, Math.Max(MinWidth, area.Width - margin));
        Height = Math.Min(Height, Math.Max(MinHeight, area.Height - margin));
        Left = area.Left + Math.Max(0, (area.Width - Width) / 2);
        Top = area.Top + Math.Max(0, (area.Height - Height) / 2);
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        Log("Application started.");
        Log($"Project root: {WorkspacePaths.Root}");
        UpdateElevationBadge();

        LoadBundledFirmware();
        RefreshDevices();
        RunChecks();
    }

    private void UpdateElevationBadge()
    {
        ElevationBadge.Text = EnvironmentChecks.IsElevated() ? "Running as administrator" : "Not elevated";
        ElevationBadge.Foreground = (System.Windows.Media.Brush)FindResource(EnvironmentChecks.IsElevated() ? "OkBrush" : "WarnBrush");
    }

    private void Log(string message)
    {
        LogBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}\r\n");
        LogBox.ScrollToEnd();
    }

    private void LogFromBackground(string message) => Dispatcher.Invoke(() => Log(message));

    // ---------- Firmware ----------

    private void LoadBundledFirmware()
    {
        try
        {
            Log("Loading bundled official firmware...");
            SetFirmware(FirmwareLoader.LoadBundled());
        }
        catch (Exception ex)
        {
            _firmware = null;
            FirmwareSummaryText.Text = "Could not load bundled firmware: " + ex.Message;
            FirmwareEntryList.ItemsSource = null;
            Log("Firmware ERROR: " + ex.Message);
        }
    }

    private async void BtnBrowseUpdater_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var dlg = new OpenFileDialog
        {
            Title = "Select the official updater (PDJ_A02.exe or R107735.EXE)",
            Filter = "Official executable (*.exe)|*.exe|All files (*.*)|*.*",
            InitialDirectory = Directory.Exists(WorkspacePaths.OfficialDir) ? WorkspacePaths.OfficialDir : WorkspacePaths.Root
        };
        if (dlg.ShowDialog(this) != true) return;

        SetBusy(true);
        try
        {
            Log($"Extracting blobs from {dlg.FileName} ...");
            var path = dlg.FileName;
            var result = await Task.Run(() => FirmwareLoader.LoadFromUpdater(path));
            SetFirmware(result);
        }
        catch (Exception ex)
        {
            Log("Firmware extraction ERROR: " + ex.Message);
            MessageBox.Show(this,
                "Could not extract CIFF firmware from the selected executable.\n\n" + ex.Message +
                "\n\nHint: use firmware\\official\\PDJ_A02.exe (the already extracted updater), not the R107735.EXE wrapper.",
                "Firmware not found", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            SetBusy(false);
            RunChecks();
        }
    }

    private void BtnLoadBundled_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        LoadBundledFirmware();
        RunChecks();
    }

    private void SetFirmware(FirmwareLoadResult result)
    {
        _firmware = result;
        var ins = result.Inspection;
        var lines = new List<string>
        {
            $"Origin: {result.Origin}",
            $"File: {result.SourcePath}",
            $"SHA-256: {ins.FileSha256}",
            $"Size: {ins.FileLength:N0} B  |  Declared CIFF: 0x{ins.DeclaredCiffSize:X}  |  Entries: {ins.EntryCount}",
            $"Title: {ins.ContainerTitle}",
            $"Packed image: {ins.PackedImageLength:N0} B  (sha256 {(ins.PackedImageSha256.Length >= 16 ? ins.PackedImageSha256[..16] : ins.PackedImageSha256)}...)",
            $"Structural validation: {(ins.IsValid ? "OK" : "FAILED")}"
        };
        if (!string.IsNullOrEmpty(ins.TrailerInfo))
            lines.Add("Trailer: " + ins.TrailerInfo);
        foreach (var c in ins.Validation.Where(v => !v.Ok))
            lines.Add($"FAIL {c.Name}: {c.Detail}");

        FirmwareSummaryText.Text = string.Join("\n", lines);
        FirmwareEntryList.ItemsSource = ins.Entries.Select(en => en.DisplayLine).ToList();

        Log($"Firmware loaded: {Path.GetFileName(result.SourcePath)} | {ins.EntryCount} entries | {(ins.IsValid ? "validation OK" : "validation FAILED")}");
        foreach (var b in ins.Entries.Take(14))
            Log("  " + b.DisplayLine);
        if (ins.Entries.Count > 14)
            Log($"  ... and {ins.Entries.Count - 14} more entries.");
    }

    // ---------- Device ----------

    private void RefreshDevices()
    {
        _devices = DeviceDetector.DetectDellUsbDevices().ToList();
        DeviceList.ItemsSource = _devices.Select(d => d.SummaryLine).ToList();

        var recovery = _devices.FirstOrDefault(d => d.IsRecoveryPid);
        var mtp = _devices.FirstOrDefault(d => d.IsMtpPid);
        if (_devices.Count == 0)
        {
            DeviceStatusText.Text = "No Dell/Creative (VID_041E) devices detected. Connect the player (recovery PID_4126 or MTP PID_412F).";
            DeviceDetailText.Text = "No devices.";
            Log("Detection: no Dell/Creative devices present.");
        }
        else
        {
            DeviceStatusText.Text = recovery != null
                ? $"Detected in recovery mode: {recovery.DisplayName} | {recovery.VidPid} | {recovery.StatusText}"
                : mtp != null
                    ? $"Detected in MTP mode: {mtp.DisplayName} | {mtp.VidPid} | {mtp.StatusText}"
                    : $"{_devices.Count} Dell/Creative device(s) detected, none in recovery PID_4126 or known MTP PID_412F.";
            var selected = recovery ?? mtp ?? _devices[0];
            DeviceList.SelectedIndex = _devices.IndexOf(selected);
            Log("Detection: " + string.Join(" || ", _devices.Select(d => $"{d.VidPid} [{d.StatusText}] {d.DisplayName} (service: {(string.IsNullOrWhiteSpace(d.Service) ? "none" : d.Service)})")));
        }
    }

    private void BtnRefresh_Click(object sender, RoutedEventArgs e)
    {
        RefreshDevices();
        RunChecks();
    }

    private void DeviceList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DeviceList.SelectedIndex >= 0 && DeviceList.SelectedIndex < _devices.Count)
            DeviceDetailText.Text = _devices[DeviceList.SelectedIndex].DetailLine;
    }

    private async void BtnProbe_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        SetBusy(true);
        Log("Probing WinUSB recovery interface (read-only; sends no firmware)...");
        try
        {
            var probe = await Task.Run(() => RecoveryFlasher.Probe(LogFromBackground));
            Log("Probe: " + probe.Message);
            MessageBox.Show(this, probe.Message, probe.Success ? "Recovery interface answered" : "Probe failed",
                MessageBoxButton.OK, probe.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            Log("Probe ERROR: " + ex.Message);
            MessageBox.Show(this, ex.Message, "Probe failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }

    // ---------- Environment / driver ----------

    private void RunChecks()
    {
        _environment = EnvironmentChecks.Collect(_firmware?.Inspection.IsValid == true);
        ChecksList.ItemsSource = _environment.Checks.Select(c => c.DisplayLine).ToList();
        UpdateElevationBadge();
        if (!_busy)
        {
            BtnFlash.IsEnabled = _environment.PayloadValid;
            BtnProbe.IsEnabled = _environment.WinUsbBound || _environment.RecoveryDevicePresent;
            BtnRemoveWinUsb.IsEnabled = _environment.WinUsbPackagePresent;
            BtnInstallWinUsb.IsEnabled = _environment.WinUsbPackagePresent;
        }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        BtnFlash.IsEnabled = !busy && _environment?.PayloadValid == true;
        BtnProbe.IsEnabled = !busy && (_environment?.WinUsbBound == true || _environment?.RecoveryDevicePresent == true);
        BtnVerifyMtp.IsEnabled = !busy;
        BtnInstallWinUsb.IsEnabled = !busy && _environment?.WinUsbPackagePresent == true;
        BtnRemoveWinUsb.IsEnabled = !busy && _environment?.WinUsbPackagePresent == true;
        BtnRefresh.IsEnabled = !busy;
        BtnLoadBundled.IsEnabled = !busy;
        BtnBrowseUpdater.IsEnabled = !busy;
        BtnVerify.IsEnabled = !busy;
        BtnElevate.IsEnabled = !busy;
        BtnOpenUpdater.IsEnabled = !busy;
        BtnOpenDocs.IsEnabled = !busy;
    }

    private void BtnElevate_Click(object sender, RoutedEventArgs e)
    {
        if (EnvironmentChecks.IsElevated())
        {
            Log("The application is already running as administrator.");
            return;
        }

        Log("Requesting elevation (UAC)...");
        if (DriverInstaller.TryRestartElevated())
        {
            Application.Current.Shutdown();
        }
        else
        {
            Log("Elevation cancelled or unavailable.");
            MessageBox.Show(this, "Could not restart as administrator (UAC cancelled).", "Elevation",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void BtnInstallWinUsb_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (!DriverInstaller.WinUsbPackageExists)
        {
            MessageBox.Show(this, "WinUSB driver package files are missing from driver\\winusb-x64.", "Driver package not found",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var confirm = MessageBox.Show(this,
            "This will request UAC and run driver\\winusb-x64\\install-winusb.ps1 elevated.\n\n" +
            "It trusts the bundled disposable test certificate (LocalMachine Root / TrustedPublisher) and adds " +
            "delldj_recovery_winusb.inf with pnputil. The INF binds the inbox winusb.sys to the recovery interface " +
            "VID_041E&PID_4126. It does NOT write firmware.\n\nContinue?",
            "Install WinUSB recovery driver (x64)", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        SetBusy(true);
        Log("Launching install-winusb.ps1 elevated...");
        try
        {
            var (exitCode, logPath) = await Task.Run(() => DriverInstaller.RunWinUsbScriptElevated(true));
            if (exitCode == -1)
                Log("WinUSB driver install cancelled (UAC declined).");
            else
                Log($"WinUSB driver install exit code {exitCode}. Transcript: {logPath}");
            MessageBox.Show(this,
                exitCode == 0
                    ? "WinUSB recovery driver installed.\n\nTranscript: " + logPath
                    : exitCode == -1
                        ? "UAC was cancelled. Nothing was installed."
                        : $"install-winusb.ps1 exited with code {exitCode}. Review the transcript:\n{logPath}",
                "WinUSB driver install", MessageBoxButton.OK,
                exitCode == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            Log("WinUSB driver install ERROR: " + ex.Message);
            MessageBox.Show(this, ex.Message, "Could not install WinUSB driver", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            SetBusy(false);
            RefreshDevices();
            RunChecks();
        }
    }

    private async void BtnRemoveWinUsb_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (!DriverInstaller.WinUsbPackageExists)
        {
            MessageBox.Show(this, "WinUSB driver package files are missing from driver\\winusb-x64.", "Driver package not found",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var confirm = MessageBox.Show(this,
            "This will request UAC and run driver\\winusb-x64\\remove-winusb.ps1 elevated.\n\n" +
            "It removes the WinUSB recovery driver package and the bundled test certificates. It does NOT touch the firmware.\n\nContinue?",
            "Remove WinUSB recovery driver", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        SetBusy(true);
        Log("Launching remove-winusb.ps1 elevated...");
        try
        {
            var (exitCode, logPath) = await Task.Run(() => DriverInstaller.RunWinUsbScriptElevated(false));
            if (exitCode == -1)
                Log("WinUSB driver removal cancelled (UAC declined).");
            else
                Log($"WinUSB driver removal exit code {exitCode}. Transcript: {logPath}");
            MessageBox.Show(this,
                exitCode == 0
                    ? "WinUSB recovery driver removed.\n\nTranscript: " + logPath
                    : exitCode == -1
                        ? "UAC was cancelled. Nothing was changed."
                        : $"remove-winusb.ps1 exited with code {exitCode}. Review the transcript:\n{logPath}",
                "WinUSB driver removal", MessageBoxButton.OK,
                exitCode == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            Log("WinUSB driver removal ERROR: " + ex.Message);
            MessageBox.Show(this, ex.Message, "Could not remove WinUSB driver", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            SetBusy(false);
            RefreshDevices();
            RunChecks();
        }
    }

    // ---------- Flash / verify ----------

    private async void BtnFlash_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        RunChecks();
        if (_environment?.PayloadValid != true)
        {
            MessageBox.Show(this,
                "The flash payload gate failed: the bundled CIFF does not derive the expected payload (length 0x20543E and SHA-256). No USB I/O was performed.",
                "Payload gate failed", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        var confirm = MessageBox.Show(this,
            "WARNING - DESTRUCTIVE OPERATION\n\n" +
            "This writes the official firmware v2.20.07 to the Dell DJ over WinUSB (recovery mode PID_4126).\n" +
            "It ERASES ALL CONTENT on the player and CANNOT be undone.\n\n" +
            "Requirements:\n" +
            "  - Player connected in recovery mode with the WinUSB driver bound.\n" +
            "  - Do not unplug the player and do not cancel during the write.\n" +
            "  - A PHYSICAL unplug/replug is required afterwards before MTP verification.\n\n" +
            "Do you want to flash the player now?",
            "Flash official firmware (erases player)", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;

        SetBusy(true);
        FlashProgress.Value = 0;
        InstallStatusText.Text = "Flashing... do not unplug the player.";
        Log("== WINUSB FLASH ==");
        try
        {
            byte[] payload = await Task.Run(() => FirmwarePayload.DeriveFromCiffFile(WorkspacePaths.DefaultCiffPath));
            Log($"Payload gate OK: {payload.Length:N0} bytes (0x{payload.Length:X}), SHA-256 {FirmwarePayload.ExpectedSha256}.");
            var result = await Task.Run(() => RecoveryFlasher.Flash(
                payload,
                LogFromBackground,
                fraction => Dispatcher.BeginInvoke(new Action(() => FlashProgress.Value = fraction))));

            Log("RESULT: " + result.Summary);
            if (result.FirmwareWritten)
            {
                FlashProgress.Value = 1;
                InstallStatusText.Text = "Firmware upload completed (status 00 00). Physically unplug/replug the player, then Verify via MTP.";
                Log("NEXT: physically unplug and replug the player (direct port, no hub), wait for Windows to enumerate PID_412F, then click 'Verify device via MTP'.");
                MessageBox.Show(this,
                    "Firmware upload completed.\n\n" +
                    "PHYSICALLY unplug the USB cable and plug it back in (direct port, no hub).\n" +
                    "Wait for Windows to detect the player in MTP mode (PID_412F), then click 'Verify device via MTP'.\n\n" +
                    "Do NOT reflash. " + result.PostFlashNote,
                    "Flash finished - replug required", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                InstallStatusText.Text = "Flash did not complete. Review the log and do not reflash blindly.";
                MessageBox.Show(this, result.Summary + "\n\nReview the log before any retry.",
                    "Flash failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        catch (Exception ex)
        {
            Log("Flash ERROR: " + ex.Message);
            InstallStatusText.Text = "Flash error. Review the log.";
            MessageBox.Show(this, ex.Message, "Flash error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            SetBusy(false);
            RefreshDevices();
            RunChecks();
        }
    }

    private async void BtnVerifyMtp_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        SetBusy(true);
        Log("== MTP VERIFICATION ==");
        try
        {
            var result = await Task.Run(() => MtpVerifier.QueryDell(LogFromBackground));
            Log("RESULT: " + (result.Success ? "OK - " : "FAILED - ") + result.Summary);
            InstallStatusText.Text = result.Success
                ? $"MTP verified: firmware {result.FirmwareVersion}."
                : "MTP verification failed. See the log.";
            MessageBox.Show(this, result.Summary, result.Success ? "MTP verification OK" : "MTP verification failed",
                MessageBoxButton.OK, result.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            Log("MTP verification ERROR: " + ex.Message);
            MessageBox.Show(this, ex.Message, "MTP verification failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void BtnVerify_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        RefreshDevices();
        RunChecks();
        var env = _environment!;
        var recovery = _devices.FirstOrDefault(d => d.IsRecoveryPid);
        var mtp = _devices.FirstOrDefault(d => d.IsMtpPid);
        var blockers = env.Checks.Where(c => !c.Ok && !c.WarningOnly).Select(c => "- " + c.Name + ": " + c.Detail).ToList();

        string summary = $"Recovery device: {(recovery != null ? recovery.DeviceId + " (" + recovery.StatusText + ")" : "not detected")}\n" +
                         $"MTP device: {(mtp != null ? mtp.DeviceId + " (" + mtp.DisplayName + ")" : "not detected")}\n" +
                         $"Flash payload gate: {(env.PayloadValid ? "OK" : "FAILED")}\n" +
                         $"WinUSB package: {(env.WinUsbPackagePresent ? "present" : "missing")} | bound: {(env.WinUsbBound ? "yes" : "no")}\n" +
                         $"Firmware CIFF: {(_firmware?.Inspection.IsValid == true ? "valid (" + _firmware.Inspection.EntryCount + " entries)" : "invalid / not loaded")}\n" +
                         $"Administrator: {(env.IsElevated ? "yes" : "no")} | Windows x64: {(env.Is64BitOs ? "yes" : "no")}\n\n" +
                         (blockers.Count == 0
                             ? "No technical blockers."
                             : "Current blockers:\n" + string.Join("\n", blockers));
        InstallStatusText.Text = blockers.Count == 0 ? "Readiness complete." : $"Readiness has {blockers.Count} blocker(s). See the log and documentation.";
        Log("Readiness check:");
        foreach (var line in summary.Split('\n')) Log("  " + line);
        MessageBox.Show(this, summary, "Readiness verification", MessageBoxButton.OK,
            blockers.Count == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private void BtnOpenUpdater_Click(object sender, RoutedEventArgs e)
    {
        if (!File.Exists(WorkspacePaths.DefaultUpdaterExe))
        {
            MessageBox.Show(this, "firmware\\official\\PDJ_A02.exe was not found.", "Updater not found",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        string warning = Environment.Is64BitOperatingSystem
            ? "\n\nWARNING: this app is running on Windows x64. The official updater is 32-bit and its recovery driver is x86; without 32-bit Windows (or a 32-bit VM) it will not be able to communicate with the player. On x64 use the WinUSB flash flow instead.\n"
            : "\n\nConnect the player in recovery mode and follow the official updater instructions.\n";

        var confirm = MessageBox.Show(this,
            "The official Dell updater PDJ_A02.exe (v2.20.07 A02) will be launched elevated (UAC).\n" +
            warning + "\nContinue?", "Open official updater", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;

        try
        {
            DriverInstaller.OpenOfficialUpdaterElevated();
            Log("Official updater launched elevated.");
        }
        catch (Exception ex)
        {
            Log("ERROR opening the official updater: " + ex.Message);
            MessageBox.Show(this, ex.Message, "Could not open the updater", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnOpenDocs_Click(object sender, RoutedEventArgs e)
    {
        string docs = WorkspacePaths.DocsDir;
        if (Directory.Exists(docs)) DriverInstaller.OpenPath(docs);
        else Log("The docs folder does not exist: " + docs);
    }
}
