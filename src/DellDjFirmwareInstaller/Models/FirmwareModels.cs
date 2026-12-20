using DellDjFirmwareInstaller.Models;

namespace DellDjFirmwareInstaller.Models;

public sealed class ExtractedBlob
{
    public int Index { get; init; }
    public int FileOffset { get; init; }
    public uint VirtualAddress { get; init; }
    public int CompressedLength { get; init; }
    public int OutputLength => Output.Length;
    public required byte[] Output { get; init; }
    public string Kind { get; init; } = "Binary";
    public string Sha256 { get; init; } = "";
    public string SuggestedFileName { get; init; } = "";
    public string Preview { get; init; } = "";
}

public sealed class CiffEntry
{
    public string Tag { get; init; } = "";
    public string Name { get; init; } = "";
    public int Offset { get; init; }
    public int Size { get; init; }
    public string Kind { get; init; } = "";
    public string Sha256 { get; init; } = "";
    public string Detail { get; init; } = "";

    public string DisplayLine
    {
        get
        {
            string sha = Sha256.Length >= 12 ? Sha256[..12] : Sha256;
            return $"0x{Offset:X6}  {Tag,-5}  {Name,-24}  {Size,9:N0} B  {Kind,-13}  sha256:{sha}";
        }
    }
}

public sealed class FirmwareInspection
{
    public string SourcePath { get; init; } = "";
    public string FileSha256 { get; init; } = "";
    public long FileLength { get; init; }
    public uint DeclaredCiffSize { get; init; }
    public string ContainerTitle { get; init; } = "";
    public int EntryCount { get; init; }
    public IReadOnlyList<CiffEntry> Entries { get; init; } = Array.Empty<CiffEntry>();
    public IReadOnlyList<CheckItem> Validation { get; init; } = Array.Empty<CheckItem>();
    public bool IsValid => Validation.Count > 0 && Validation.All(v => v.Ok);
    public string PackedImageSha256 { get; init; } = "";
    public int PackedImageLength { get; init; }
    public string TrailerInfo { get; init; } = "";
}

public sealed class FirmwareLoadResult
{
    public required string Origin { get; init; }
    public required string SourcePath { get; init; }
    public required FirmwareInspection Inspection { get; init; }
    public IReadOnlyList<ExtractedBlob>? ExtractedBlobs { get; init; }
}

public sealed class TransportProbeResult
{
    public bool Success { get; init; }
    public string Path { get; init; } = "";
    public string Message { get; init; } = "";
    public int WriteChunkSize { get; init; }
    public int BufferSize { get; init; }
    public int Mode { get; init; }
    public int Timeout { get; init; }
    public int TransferLimit { get; init; }
}
