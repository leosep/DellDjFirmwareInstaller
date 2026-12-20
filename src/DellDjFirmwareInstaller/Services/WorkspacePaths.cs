using System.IO;

namespace DellDjFirmwareInstaller.Services;

/// <summary>
/// Locates the project/install root and the bundled resource paths.
/// Works both with "dotnet run" and with the published executable.
/// </summary>
public static class WorkspacePaths
{
    private static readonly Lazy<string> RootLazy = new(FindRoot);

    public static string Root => RootLazy.Value;
    public static string FirmwareDir => Path.Combine(Root, "firmware");
    public static string OfficialDir => Path.Combine(FirmwareDir, "official");
    public static string DriverDir => Path.Combine(Root, "driver");
    public static string DocsDir => Path.Combine(Root, "docs");
    public static string DefaultCiffPath => Path.Combine(OfficialDir, "Dell_DJ_Gen2_v2.20.07.ciff");
    public static string DefaultUpdaterExe => Path.Combine(OfficialDir, "PDJ_A02.exe");
    public static string DefaultOriginalPackage => Path.Combine(OfficialDir, "R107735.EXE");
    public static string DefaultLegacyInf => Path.Combine(DriverDir, "ctpdusb2-x86", "ctpdusb2.inf");
    public static string DefaultLegacySys => Path.Combine(DriverDir, "ctpdusb2-x86", "ctpdusb2.sys");

    // x64 WinUSB recovery driver package.
    public static string WinUsbDriverDir => Path.Combine(DriverDir, "winusb-x64");
    public static string DefaultWinUsbInf => Path.Combine(WinUsbDriverDir, "delldj_recovery_winusb.inf");
    public static string DefaultWinUsbCatalog => Path.Combine(WinUsbDriverDir, "delldj_recovery_winusb.cat");
    public static string DefaultWinUsbRootCert => Path.Combine(WinUsbDriverDir, "delldj_recovery_testroot.cer");
    public static string DefaultWinUsbSignerCert => Path.Combine(WinUsbDriverDir, "delldj_recovery_signer.cer");
    public static string DefaultWinUsbInstallScript => Path.Combine(WinUsbDriverDir, "install-winusb.ps1");
    public static string DefaultWinUsbRemoveScript => Path.Combine(WinUsbDriverDir, "remove-winusb.ps1");

    public static string LogsDir
    {
        get
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(local)) local = Path.GetTempPath();
            return Path.Combine(local, "DellDjFirmwareInstaller", "logs");
        }
    }

    public static string SelfTestReportPath => Path.Combine(Root, "selftest-report.txt");

    private static string FindRoot()
    {
        var candidates = new List<string>();
        void AddWithAncestors(string? start)
        {
            if (string.IsNullOrWhiteSpace(start)) return;
            var dir = new DirectoryInfo(start);
            for (int i = 0; i < 12 && dir != null; i++, dir = dir.Parent)
                candidates.Add(dir.FullName);
        }

        AddWithAncestors(Environment.CurrentDirectory);
        AddWithAncestors(AppContext.BaseDirectory);

        foreach (var dir in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (Directory.Exists(Path.Combine(dir, "firmware", "official")) &&
                (Directory.Exists(Path.Combine(dir, "src")) || Directory.Exists(Path.Combine(dir, "driver"))))
                return dir;
            if (File.Exists(Path.Combine(dir, "DellDjFirmwareInstaller.sln")))
                return dir;
        }

        return Environment.CurrentDirectory;
    }
}
