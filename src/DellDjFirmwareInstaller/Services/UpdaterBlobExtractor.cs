using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using DellDjFirmwareInstaller.Models;

namespace DellDjFirmwareInstaller.Services;

/// <summary>
/// Extrae los blobs incrustados en el actualizador oficial (PDJ_A02.exe / R107735).
///
/// Cada blob esta en una seccion PE como:
///   [uint32 LE longitud_comprimida][datos zlib cifrados con XOR]
/// La clave se deriva de "34d1278343bg3446854e92684127989":
///   key[i] = ((char - 1) &amp; 0xFF) | 0x80
/// El primer byte descifrado de un flujo zlib es 0x78, por lo que el primer
/// byte cifrado es 0x78 ^ key[0] (0xCA). Eso permite localizar los blobs.
/// </summary>
public static class UpdaterBlobExtractor
{
    public const string KeyMaterial = "34d1278343bg3446854e92684127989";
    private static readonly byte[] XorKey = BuildKey(KeyMaterial);

    public static byte[] BuildKey(string material)
    {
        byte[] key = new byte[material.Length];
        for (int i = 0; i < material.Length; i++)
        {
            int c = material[i] & 0xFF;
            key[i] = (byte)((((c - 1) & 0xFF) | 0x80) & 0xFF);
        }
        return key;
    }

    public static IReadOnlyList<ExtractedBlob> ExtractFromPe(string exePath, int maxBlobSize = 16 * 1024 * 1024)
    {
        if (!File.Exists(exePath))
            throw new FileNotFoundException("No se encontro el actualizador oficial.", exePath);

        byte[] file = File.ReadAllBytes(exePath);
        using var stream = new MemoryStream(file, writable: false);
        using var pe = new PEReader(stream);
        var headers = pe.PEHeaders;
        long imageBase = (long)(headers.PEHeader?.ImageBase ?? 0x400000UL);
        byte marker = (byte)(0x78 ^ XorKey[0]);

        var found = new List<ExtractedBlob>();

        foreach (var section in headers.SectionHeaders)
        {
            int start = section.PointerToRawData;
            int size = section.SizeOfRawData;
            if (start < 0 || size <= 0 || start >= file.Length) continue;
            int end = (int)Math.Min((long)file.Length, (long)start + size);

            for (int i = start + 4; i + 4 <= end; i++)
            {
                if (file[i] != marker) continue;

                int compressedLength = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(i - 4, 4));
                if (compressedLength < 8 || compressedLength > maxBlobSize || i + compressedLength > end)
                    continue;

                if (!TryDecode(file.AsSpan(i, compressedLength), out byte[] output))
                    continue;

                int rva = section.VirtualAddress + (i - start) - 4;
                int fileOffset = i - 4;
                var blob = CreateBlob(found.Count, fileOffset, imageBase + rva, compressedLength, output);
                found.Add(blob);
                i += compressedLength - 1; // saltar el blob ya consumido
            }
        }

        // Deduplicar por (offset, longitud) por si dos secciones se solapan.
        return found
            .GroupBy(b => (b.FileOffset, b.CompressedLength))
            .Select(g => g.First())
            .OrderBy(b => b.FileOffset)
            .ToList();
    }

    public static bool TryDecode(ReadOnlySpan<byte> obfuscated, out byte[] output)
    {
        output = Array.Empty<byte>();
        try
        {
            byte[] compressed = new byte[obfuscated.Length];
            for (int i = 0; i < obfuscated.Length; i++)
                compressed[i] = (byte)(obfuscated[i] ^ XorKey[i % XorKey.Length]);

            using var input = new MemoryStream(compressed, writable: false);
            using var zlib = new ZLibStream(input, CompressionMode.Decompress);
            using var result = new MemoryStream();
            zlib.CopyTo(result);
            if (result.Length == 0) return false;
            output = result.ToArray();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static ExtractedBlob CreateBlob(int index, int fileOffset, long va, int compressedLength, byte[] output)
    {
        string kind = DetectKind(output, out string extension);
        string suggested = $"blob_{va:x6}.{extension}";
        string preview = BuildPreview(output);
        string sha = Convert.ToHexString(SHA256.HashData(output)).ToLowerInvariant();

        return new ExtractedBlob
        {
            Index = index,
            FileOffset = fileOffset,
            VirtualAddress = unchecked((uint)va),
            CompressedLength = compressedLength,
            Output = output,
            Kind = kind,
            Sha256 = sha,
            SuggestedFileName = suggested,
            Preview = preview
        };
    }

    private static string DetectKind(byte[] data, out string extension)
    {
        if (data.Length >= 4 && data[0] == 'C' && data[1] == 'I' && data[2] == 'F' && data[3] == 'F')
        {
            extension = "ciff";
            return "CIFF";
        }
        if (data.Length >= 2 && data[0] == 'M' && data[1] == 'Z')
        {
            extension = "exe";
            return "PE";
        }
        if (data.Length >= 4 && data[0] == 'M' && data[1] == 'S' && data[2] == 'C' && data[3] == 'F')
        {
            extension = "cab";
            return "CAB";
        }

        string head = Encoding.ASCII.GetString(data, 0, Math.Min(data.Length, 512)).ToLowerInvariant();
        if (head.Contains("<html") || head.Contains("<!doctype html"))
        {
            extension = "html";
            return "HTML";
        }

        extension = "bin";
        return "Binary";
    }

    private static string BuildPreview(byte[] data)
    {
        int n = Math.Min(data.Length, 48);
        bool printable = true;
        var sb = new StringBuilder();
        for (int i = 0; i < n; i++)
        {
            byte b = data[i];
            if (b is >= 32 and < 127) sb.Append((char)b);
            else if (b is 9 or 10 or 13) sb.Append(' ');
            else { printable = false; break; }
        }
        if (printable) return sb.ToString().Trim();
        return Convert.ToHexString(data.AsSpan(0, Math.Min(n, 16)));
    }
}
