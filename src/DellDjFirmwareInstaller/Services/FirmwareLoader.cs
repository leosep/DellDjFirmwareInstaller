using System.IO;
using DellDjFirmwareInstaller.Models;

namespace DellDjFirmwareInstaller.Services;

public static class FirmwareLoader
{
    public static FirmwareLoadResult LoadFromCiff(string ciffPath)
    {
        if (!File.Exists(ciffPath))
            throw new FileNotFoundException("No se encontro el contenedor CIFF.", ciffPath);

        byte[] bytes = File.ReadAllBytes(ciffPath);
        var inspection = CiffParser.Inspect(bytes, ciffPath);
        return new FirmwareLoadResult
        {
            Origin = "Contenedor CIFF",
            SourcePath = ciffPath,
            Inspection = inspection
        };
    }

    public static FirmwareLoadResult LoadFromUpdater(string exePath)
    {
        var blobs = UpdaterBlobExtractor.ExtractFromPe(exePath);
        var ciffBlob = blobs.FirstOrDefault(b => b.Kind == "CIFF")
                       ?? throw new InvalidDataException(
                           "No se encontro ningun blob CIFF dentro del ejecutable. Use el actualizador extraido PDJ_A02.exe.");

        var inspection = CiffParser.Inspect(ciffBlob.Output, exePath);
        return new FirmwareLoadResult
        {
            Origin = "Actualizador oficial (blob CIFF extraido)",
            SourcePath = exePath,
            Inspection = inspection,
            ExtractedBlobs = blobs
        };
    }

    /// <summary>
    /// Carga el firmware incluido. Orden: CIFF pre-extraido, actualizador PDJ_A02.exe,
    /// y por ultimo el paquete original R107735.EXE (por si contiene los blobs).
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
            "No hay firmware incluido en firmware\\official. Copie Dell_DJ_Gen2_v2.20.07.ciff o PDJ_A02.exe.");
    }
}
