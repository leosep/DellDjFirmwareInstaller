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
        Log("Aplicacion iniciada.");
        Log($"Raiz del proyecto: {WorkspacePaths.Root}");
        ElevationBadge.Text = EnvironmentChecks.IsElevated() ? "Ejecutando como administrador" : "Sin privilegios de administrador";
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
            Log("Cargando firmware oficial incluido...");
            SetFirmware(FirmwareLoader.LoadBundled());
        }
        catch (Exception ex)
        {
            _firmware = null;
            FirmwareSummaryText.Text = "No se pudo cargar el firmware incluido: " + ex.Message;
            FirmwareEntryList.ItemsSource = null;
            Log("ERROR firmware: " + ex.Message);
        }
    }

    private async void BtnBrowseUpdater_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Seleccione el actualizador oficial (PDJ_A02.exe o R107735.EXE)",
            Filter = "Ejecutable oficial (*.exe)|*.exe|Todos los archivos (*.*)|*.*",
            InitialDirectory = Directory.Exists(WorkspacePaths.OfficialDir) ? WorkspacePaths.OfficialDir : WorkspacePaths.Root
        };
        if (dlg.ShowDialog(this) != true) return;

        BtnBrowseUpdater.IsEnabled = false;
        try
        {
            Log($"Extrayendo blobs de {dlg.FileName} ...");
            var path = dlg.FileName;
            var result = await Task.Run(() => FirmwareLoader.LoadFromUpdater(path));
            SetFirmware(result);
        }
        catch (Exception ex)
        {
            Log("ERROR al extraer firmware: " + ex.Message);
            MessageBox.Show(this,
                "No se pudo obtener el firmware CIFF del ejecutable seleccionado.\n\n" + ex.Message +
                "\n\nSugerencia: use firmware\\official\\PDJ_A02.exe (actualizador ya extraido), no el envoltorio R107735.EXE.",
                "Firmware no encontrado", MessageBoxButton.OK, MessageBoxImage.Warning);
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
            $"Origen: {result.Origin}",
            $"Archivo: {result.SourcePath}",
            $"SHA-256: {ins.FileSha256}",
            $"Tamano: {ins.FileLength:N0} B  |  CIFF declarado: 0x{ins.DeclaredCiffSize:X}  |  Entradas: {ins.EntryCount}",
            $"Titulo: {ins.ContainerTitle}",
            $"Imagen empaquetada: {ins.PackedImageLength:N0} B  (sha256 {(ins.PackedImageSha256.Length >= 16 ? ins.PackedImageSha256[..16] : ins.PackedImageSha256)}...)",
            $"Validacion estructural: {(ins.IsValid ? "OK" : "CON FALLOS")}"
        };
        if (!string.IsNullOrEmpty(ins.TrailerInfo))
            lines.Add("Cola: " + ins.TrailerInfo);
        foreach (var c in ins.Validation.Where(v => !v.Ok))
            lines.Add($"FALLO {c.Name}: {c.Detail}");

        FirmwareSummaryText.Text = string.Join("\n", lines);
        FirmwareEntryList.ItemsSource = ins.Entries.Select(en => en.DisplayLine).ToList();

        Log($"Firmware cargado: {Path.GetFileName(result.SourcePath)} | {ins.EntryCount} entradas | {(ins.IsValid ? "validacion OK" : "validacion CON FALLOS")}");
        foreach (var b in ins.Entries.Take(14))
            Log("  " + b.DisplayLine);
        if (ins.Entries.Count > 14)
            Log($"  ... y {ins.Entries.Count - 14} entradas mas.");
    }

    // ---------- Dispositivo ----------

    private void RefreshDevices()
    {
        _devices = DeviceDetector.DetectDellUsbDevices().ToList();
        DeviceList.ItemsSource = _devices.Select(d => d.SummaryLine).ToList();

        var recovery = _devices.FirstOrDefault(d => d.IsRecoveryPid);
        if (_devices.Count == 0)
        {
            DeviceStatusText.Text = "No se detectan dispositivos Dell/Creative (VID_041E) presentes. Conecte el reproductor en modo recuperacion.";
            DeviceDetailText.Text = "Sin dispositivos.";
            Log("Deteccion: sin dispositivos Dell/Creative presentes.");
        }
        else
        {
            DeviceStatusText.Text = recovery != null
                ? $"Detectado en modo recuperacion: {recovery.DisplayName} | {recovery.VidPid} | {recovery.StatusText}"
                : $"{_devices.Count} dispositivo(s) Dell/Creative detectado(s), ninguno en PID de recuperacion.";
            int idx = recovery != null ? _devices.IndexOf(recovery) : 0;
            DeviceList.SelectedIndex = idx;
            Log("Deteccion: " + string.Join(" || ", _devices.Select(d => $"{d.VidPid} [{d.StatusText}] {d.DisplayName}")));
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
            MessageBox.Show(this, "No hay ningun dispositivo en modo recuperacion (PID 4126/4111/4127).", "Sonda de protocolo",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        BtnProbe.IsEnabled = false;
        Log($"Sondeando interfaces de recuperacion para {recovery.DeviceId} ...");
        try
        {
            var probe = await Task.Run(RecoveryTransport.ProbeDevice);
            Log("Sonda: " + probe.Message);
            MessageBox.Show(this, probe.Message, probe.Success ? "Protocolo accesible" : "Protocolo no accesible",
                MessageBoxButton.OK, probe.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        finally
        {
            BtnProbe.IsEnabled = true;
        }
    }

    // ---------- Entorno / acciones ----------

    private void RunChecks()
    {
        _environment = EnvironmentChecks.Collect(_firmware?.Inspection.IsValid == true);
        ChecksList.ItemsSource = _environment.Checks.Select(c => c.DisplayLine).ToList();
    }

    private void BtnElevate_Click(object sender, RoutedEventArgs e)
    {
        if (EnvironmentChecks.IsElevated())
        {
            Log("La aplicacion ya se esta ejecutando como administrador.");
            return;
        }

        Log("Solicitando elevacion (UAC)...");
        if (DriverInstaller.TryRestartElevated())
        {
            Application.Current.Shutdown();
        }
        else
        {
            Log("Elevacion cancelada o no disponible.");
            MessageBox.Show(this, "No se pudo reiniciar como administrador (UAC cancelado).", "Elevacion",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void BtnInstallDriver_Click(object sender, RoutedEventArgs e)
    {
        if (Environment.Is64BitOperatingSystem)
        {
            string msg = "Windows de 64 bits no puede cargar ctpdusb2.sys porque es un driver x86.\n\n" +
                         "Opciones:\n" +
                         "  - Usar un Windows de 32 bits (o una VM de 32 bits con passthrough USB) con el actualizador oficial.\n" +
                         "  - Usar un driver x64 firmado que exponga la misma interfaz.\n\n" +
                         "No se instalara nada en este sistema.";
            Log("Instalacion de driver omitida: sistema x64, ctpdusb2.sys es x86.");
            MessageBox.Show(this, msg, "Driver x86 incompatible con Windows x64", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!File.Exists(WorkspacePaths.DefaultLegacyInf) || !File.Exists(WorkspacePaths.DefaultLegacySys))
        {
            MessageBox.Show(this, "Faltan archivos del driver en driver\\ctpdusb2-x86.", "Driver no encontrado",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var confirm = MessageBox.Show(this,
            "Se ejecutara pnputil con elevacion (UAC) para instalar ctpdusb2.inf y enlazarlo a USB\\VID_041e&PID_4126.\n\n" +
            "¿Continuar?", "Instalar driver de recuperacion x86", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        try
        {
            DriverInstaller.InstallLegacyDriverElevated();
            Log("pnputil lanzado con elevacion. Acepte UAC y revise el resultado; luego pulse 'Actualizar deteccion'.");
        }
        catch (Exception ex)
        {
            Log("ERROR al lanzar pnputil: " + ex.Message);
            MessageBox.Show(this, ex.Message, "No se pudo instalar el driver", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnVerify_Click(object sender, RoutedEventArgs e)
    {
        RunChecks();
        var env = _environment!;
        var recovery = _devices.FirstOrDefault(d => d.IsRecoveryPid);
        var blockers = env.Checks.Where(c => !c.Ok && !c.WarningOnly).Select(c => "- " + c.Name + ": " + c.Detail).ToList();

        string summary = $"Dispositivo de recuperacion: {(recovery != null ? recovery.DeviceId + " (" + recovery.StatusText + ")" : "no detectado")}\n" +
                         $"Firmware: {(_firmware?.Inspection.IsValid == true ? "CIFF valido (" + _firmware.Inspection.EntryCount + " entradas)" : "no valido / no cargado")}\n" +
                         $"Administrador: {(env.IsElevated ? "si" : "no")} | Windows x64: {(env.Is64BitOs ? "si" : "no")}\n\n" +
                         (blockers.Count == 0
                             ? "Sin bloqueos tecnicos."
                             : "Bloqueos actuales:\n" + string.Join("\n", blockers));
        InstallStatusText.Text = blockers.Count == 0 ? "Preparacion completa." : $"Preparacion con {blockers.Count} bloqueo(s). Vea el registro y la documentacion.";
        Log("Verificacion de preparacion:");
        foreach (var line in summary.Split('\n')) Log("  " + line);
        MessageBox.Show(this, summary, "Verificacion de preparacion", MessageBoxButton.OK,
            blockers.Count == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private void BtnOpenUpdater_Click(object sender, RoutedEventArgs e)
    {
        if (!File.Exists(WorkspacePaths.DefaultUpdaterExe))
        {
            MessageBox.Show(this, "No se encontro firmware\\official\\PDJ_A02.exe.", "Actualizador no encontrado",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        string warning = Environment.Is64BitOperatingSystem
            ? "\n\nATENCION: esta app corre en Windows x64. El actualizador oficial es de 32 bits y su driver de recuperacion es x86; sin un Windows de 32 bits (o VM de 32 bits) no podra comunicarse con el reproductor.\n"
            : "\n\nConecte el reproductor en modo recuperacion y siga las instrucciones del actualizador oficial.\n";

        var confirm = MessageBox.Show(this,
            "Se lanzara el actualizador oficial de Dell PDJ_A02.exe (v2.20.07 A02) con elevacion (UAC).\n" +
            warning + "\n¿Continuar?", "Abrir actualizador oficial", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;

        try
        {
            DriverInstaller.OpenOfficialUpdaterElevated();
            Log("Actualizador oficial lanzado con elevacion.");
        }
        catch (Exception ex)
        {
            Log("ERROR al abrir el actualizador oficial: " + ex.Message);
            MessageBox.Show(this, ex.Message, "No se pudo abrir el actualizador", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnOpenDocs_Click(object sender, RoutedEventArgs e)
    {
        string docs = WorkspacePaths.DocsDir;
        if (Directory.Exists(docs)) DriverInstaller.OpenPath(docs);
        else Log("La carpeta docs no existe: " + docs);
    }
}
