using System.IO;

namespace DellDjFirmwareInstaller.Services;

/// <summary>
/// Localiza la raiz del proyecto/instalacion y las rutas de recursos incluidos.
/// Funciona tanto con "dotnet run" como con el ejecutable publicado.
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
