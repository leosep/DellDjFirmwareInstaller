using System.IO;
using DellDjFirmwareInstaller.Models;

namespace DellDjFirmwareInstaller.Services;

public static class FirmwareLoader
{
    public static FirmwareLoadResult LoadFromCiff(string ciffPath)
    {
        if (!File.Exists(ciffPath))
            throw new FileNotFoundException("CIFF container not found.", ciffPath);

        byte[] bytes = File.ReadAllBytes(ciffPath);
        var inspection = CiffParser.Inspect(bytes, ciffPath);
        return new FirmwareLoadResult
        {
            Origin = "CIFF container",
            SourcePath = ciffPath,
            Inspection = inspection
        };
    }

    public static FirmwareLoadResult LoadFromUpdater(string exePath)
    {
        var blobs = UpdaterBlobExtractor.ExtractFromPe(exePath);
        var ciffBlob = blobs.FirstOrDefault(b => b.Kind == "CIFF")
                       ?? throw new InvalidDataException(
                           "No CIFF blob was found inside the executable. Use the extracted updater PDJ_A02.exe.");

        var inspection = CiffParser.Inspect(ciffBlob.Output, exePath);
        return new FirmwareLoadResult
        {
            Origin = "Official updater (CIFF blob extracted)",
            SourcePath = exePath,
            Inspection = inspection,
            ExtractedBlobs = blobs
        };
    }

    /// <summary>
    /// Loads the bundled firmware. Order: pre-extracted CIFF, PDJ_A02.exe updater,
    /// and finally the original R107735.EXE package (in case it contains the blobs).
    /// </summary>
    public static FirmwareLoadResult LoadBundled()
    {
        if (File.Exists(WorkspacePaths.DefaultCiffPath))
            return LoadFromCiff(WorkspacePaths.DefaultCiffPath);

        if (File.Exists(WorkspacePaths.DefaultUpdaterExe))
            return LoadFromUpdater(WorkspacePaths.DefaultUpdaterExe);

        if (File.Exists(WorkspacePaths.DefaultOriginalPackage))
            return LoadFromUpdater(WorkspacePaths.DefaultOriginalPackage);

        throw new FileNotFoundException(
            "No bundled firmware in firmware\\official. Copy Dell_DJ_Gen2_v2.20.07.ciff or PDJ_A02.exe.");
    }
}
