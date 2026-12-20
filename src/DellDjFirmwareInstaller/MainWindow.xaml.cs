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

    public MainWindow()
    {
        InitializeComponent();
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        Log("Application started.");
        Log($"Project root: {WorkspacePaths.Root}");
        ElevationBadge.Text = EnvironmentChecks.IsElevated() ? "Running as administrator" : "Not elevated";
        ElevationBadge.Foreground = (System.Windows.Media.Brush)FindResource(EnvironmentChecks.IsElevated() ? "OkBrush" : "WarnBrush");

        LoadBundledFirmware();
        RefreshDevices();
        RunChecks();
    }

    private void Log(string message)
    {
        LogBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}\r\n");
        LogBox.ScrollToEnd();
    }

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
        var dlg = new OpenFileDialog
        {
            Title = "Select the official updater (PDJ_A02.exe or R107735.EXE)",
            Filter = "Official executable (*.exe)|*.exe|All files (*.*)|*.*",
            InitialDirectory = Directory.Exists(WorkspacePaths.OfficialDir) ? WorkspacePaths.OfficialDir : WorkspacePaths.Root
        };
        if (dlg.ShowDialog(this) != true) return;

        BtnBrowseUpdater.IsEnabled = false;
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
            BtnBrowseUpdater.IsEnabled = true;
        }
    }

    private void BtnLoadBundled_Click(object sender, RoutedEventArgs e)
    {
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
        if (_devices.Count == 0)
        {
            DeviceStatusText.Text = "No Dell/Creative (VID_041E) devices detected. Connect the player in recovery mode.";
            DeviceDetailText.Text = "No devices.";
            Log("Detection: no Dell/Creative devices present.");
        }
        else
        {
            DeviceStatusText.Text = recovery != null
                ? $"Detected in recovery mode: {recovery.DisplayName} | {recovery.VidPid} | {recovery.StatusText}"
                : $"{_devices.Count} Dell/Creative device(s) detected, none in recovery PID.";
            int idx = recovery != null ? _devices.IndexOf(recovery) : 0;
            DeviceList.SelectedIndex = idx;
            Log("Detection: " + string.Join(" || ", _devices.Select(d => $"{d.VidPid} [{d.StatusText}] {d.DisplayName}")));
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
        var recovery = _devices.FirstOrDefault(d => d.IsRecoveryPid);
        if (recovery == null)
        {
            MessageBox.Show(this, "There is no device in recovery mode (PID 4126/4111/4127).", "Protocol probe",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        BtnProbe.IsEnabled = false;
        Log($"Probing recovery interfaces for {recovery.DeviceId} ...");
        try
        {
            var probe = await Task.Run(RecoveryTransport.ProbeDevice);
            Log("Probe: " + probe.Message);
            MessageBox.Show(this, probe.Message, probe.Success ? "Protocol accessible" : "Protocol not accessible",
                MessageBoxButton.OK, probe.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        finally
        {
            BtnProbe.IsEnabled = true;
        }
    }

    // ---------- Environment / actions ----------

    private void RunChecks()
    {
        _environment = EnvironmentChecks.Collect(_firmware?.Inspection.IsValid == true);
        ChecksList.ItemsSource = _environment.Checks.Select(c => c.DisplayLine).ToList();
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

    private void BtnInstallDriver_Click(object sender, RoutedEventArgs e)
    {
        if (Environment.Is64BitOperatingSystem)
        {
            string msg = "64-bit Windows cannot load ctpdusb2.sys because it is an x86 driver.\n\n" +
                         "Options:\n" +
                         "  - Use 32-bit Windows (or a 32-bit VM with USB passthrough) with the official updater.\n" +
                         "  - Use a signed x64 driver that exposes the same interface.\n\n" +
                         "Nothing will be installed on this system.";
            Log("Driver install skipped: x64 system, ctpdusb2.sys is x86.");
            MessageBox.Show(this, msg, "x86 driver incompatible with Windows x64", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!File.Exists(WorkspacePaths.DefaultLegacyInf) || !File.Exists(WorkspacePaths.DefaultLegacySys))
        {
            MessageBox.Show(this, "Driver files are missing from driver\\ctpdusb2-x86.", "Driver not found",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var confirm = MessageBox.Show(this,
            "pnputil will run elevated (UAC) to install ctpdusb2.inf and bind it to USB\\VID_041e&PID_4126.\n\n" +
            "Continue?", "Install x86 recovery driver", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        try
        {
            DriverInstaller.InstallLegacyDriverElevated();
            Log("pnputil launched elevated. Accept UAC and review the result; then click 'Refresh detection'.");
        }
        catch (Exception ex)
        {
            Log("ERROR launching pnputil: " + ex.Message);
            MessageBox.Show(this, ex.Message, "Could not install the driver", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnVerify_Click(object sender, RoutedEventArgs e)
    {
        RunChecks();
        var env = _environment!;
        var recovery = _devices.FirstOrDefault(d => d.IsRecoveryPid);
        var blockers = env.Checks.Where(c => !c.Ok && !c.WarningOnly).Select(c => "- " + c.Name + ": " + c.Detail).ToList();

        string summary = $"Recovery device: {(recovery != null ? recovery.DeviceId + " (" + recovery.StatusText + ")" : "not detected")}\n" +
                         $"Firmware: {(_firmware?.Inspection.IsValid == true ? "valid CIFF (" + _firmware.Inspection.EntryCount + " entries)" : "invalid / not loaded")}\n" +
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
            ? "\n\nWARNING: this app is running on Windows x64. The official updater is 32-bit and its recovery driver is x86; without 32-bit Windows (or a 32-bit VM) it will not be able to communicate with the player.\n"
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
