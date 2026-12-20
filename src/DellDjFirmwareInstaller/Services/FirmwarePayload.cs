using System.IO;
using System.Security.Cryptography;

namespace DellDjFirmwareInstaller.Services;

/// <summary>
/// Hard gate for the bytes that are actually sent to the player over WinUSB.
/// The validated flash payload is the official CIFF file minus its final two
/// zero bytes (the image length is 0x20543E). Both the full CIFF and the payload
/// are pinned by length and SHA-256 before any USB I/O happens.
/// </summary>
public static class FirmwarePayload
{
    public const int CiffLength = 0x205440; // 2,118,720 bytes
    public const string CiffSha256 = "64c16abcadbcbabc97147f44b222231e442023569a461b5a88a67f31f2b44bec";
    public const int ExpectedLength = 0x20543E; // 2,118,718 bytes
    public const string ExpectedSha256 = "2e7c715d9456e60d934fea0ef52e1e57dff9d6bf50dc96deb231ac93678de61d";

    public static byte[] DeriveFromCiff(byte[] ciff)
    {
        if (ciff.Length != CiffLength)
            throw new InvalidDataException($"Unexpected CIFF length: {ciff.Length:N0} bytes (expected {CiffLength:N0}, 0x{CiffLength:X}).");

        string ciffSha = Sha256(ciff);
        if (!string.Equals(ciffSha, CiffSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Unexpected CIFF SHA-256: {ciffSha} (expected {CiffSha256}).");

        if (ciff[^1] != 0 || ciff[^2] != 0)
            throw new InvalidDataException("Unexpected CIFF trailer: the final two bytes are not both zero.");

        byte[] payload = ciff.AsSpan(0, ciff.Length - 2).ToArray();
        if (payload.Length != ExpectedLength)
            throw new InvalidDataException($"Unexpected flash payload length: {payload.Length:N0} bytes.");

        string payloadSha = Sha256(payload);
        if (!string.Equals(payloadSha, ExpectedSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Unexpected flash payload SHA-256: {payloadSha} (expected {ExpectedSha256}).");

        return payload;
    }

    public static byte[] DeriveFromCiffFile(string ciffPath)
    {
        if (!File.Exists(ciffPath))
            throw new FileNotFoundException("Official CIFF container not found.", ciffPath);
        return DeriveFromCiff(File.ReadAllBytes(ciffPath));
    }

    /// <summary>Non-throwing check used by the UI, readiness checks, and self-test.</summary>
    public static FirmwarePayloadCheck TryCheckBundled()
    {
        try
        {
            byte[] payload = DeriveFromCiffFile(WorkspacePaths.DefaultCiffPath);
            return new FirmwarePayloadCheck
            {
                Ok = true,
                Length = payload.Length,
                Sha256 = Sha256(payload),
                Detail = $"payload {payload.Length:N0} B (0x{payload.Length:X}), SHA-256 {ExpectedSha256} - derived from the official CIFF"
            };
        }
        catch (Exception ex)
        {
            return new FirmwarePayloadCheck
            {
                Ok = false,
                Detail = "Flash payload gate FAILED: " + ex.Message
            };
        }
    }

    public static string Sha256(ReadOnlySpan<byte> data) =>
        Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
}

public sealed class FirmwarePayloadCheck
{
    public bool Ok { get; init; }
    public int Length { get; init; }
    public string Sha256 { get; init; } = "";
    public string Detail { get; init; } = "";
}
