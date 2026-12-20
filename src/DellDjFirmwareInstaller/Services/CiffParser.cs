using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using DellDjFirmwareInstaller.Models;

namespace DellDjFirmwareInstaller.Services;

/// <summary>
/// Parser and structural validator for the Dell DJ Gen 2 CIFF firmware container.
/// Format observed in official firmware v2.20.07 (R107735 / PDJ_A02):
///   "CIFF" [uint32 BE size] { CINF | DATA | PACK } "IEND..." "NULL" [hash]
/// DATA chunks start with a NUL-terminated UTF-16BE name.
/// The PACK block has magic 0xA9544C20, a BE length and a high-entropy image.
/// </summary>
public static class CiffParser
{
    public const uint PackedImageMagic = 0xA9544C20;

    public static FirmwareInspection Inspect(byte[] data, string sourcePath)
    {
        var checks = new List<CheckItem>();
        var entries = new List<CiffEntry>();

        bool validHeader = data.Length >= 8 &&
                           data[0] == 'C' && data[1] == 'I' && data[2] == 'F' && data[3] == 'F';
        if (!validHeader)
            throw new InvalidDataException("The file does not start with the CIFF header.");

        uint declaredSize = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(4, 4));
        checks.Add(new CheckItem
        {
            Name = "CIFF header",
            Ok = 8L + declaredSize <= data.Length,
            Detail = $"Declared size 0x{declaredSize:X} ({declaredSize:N0} B); file {data.Length:N0} B"
        });

        int containerEnd = (int)Math.Min(data.Length, 8L + declaredSize);
        int pos = 8;
        int invalidAt = -1;
        string title = "";
        string packedSha = "";
        int packedLength = 0;

        while (pos + 8 <= containerEnd)
        {
            uint word = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(pos, 4));
            string tag = ReadAsciiTag(word);

            if (word == PackedImageMagic)
            {
                uint size = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(pos + 4, 4));
                int payloadStart = pos + 8;
                if (size > int.MaxValue || payloadStart + (long)size > data.Length)
                {
                    invalidAt = pos;
                    break;
                }

                byte[] payload = data.AsSpan(payloadStart, (int)size).ToArray();
                packedLength = (int)size;
                packedSha = Sha256(payload);
                entries.Add(new CiffEntry
                {
                    Tag = "PACK",
                    Name = "FirmwareImage",
                    Offset = pos,
                    Size = (int)size,
                    Kind = "PackedImage",
                    Sha256 = packedSha,
                    Detail = "magic A9544C20; high-entropy packed/encrypted image"
                });

                pos = payloadStart + (int)size;
                continue;
            }

            if (tag.Length == 0)
            {
                invalidAt = pos;
                break;
            }

            uint chunkSize = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(pos + 4, 4));
            int chunkStart = pos + 8;
            if (chunkSize > int.MaxValue || chunkStart + (long)chunkSize > data.Length)
            {
                invalidAt = pos;
                break;
            }

            int sizeInt = (int)chunkSize;
            string name = "";
            string kind = tag;
            string detail = "";
            string sha = Sha256(data.AsSpan(chunkStart, sizeInt));

            if (tag is "CINF" or "DATA")
            {
                name = ReadUtf16BeZString(data, chunkStart, chunkStart + sizeInt);
                if (tag == "CINF")
                {
                    title = name;
                    kind = "ContainerInfo";
                }
                else
                {
                    (kind, detail) = ClassifyData(name, data, chunkStart, chunkStart + sizeInt);
                }
            }
            else if (tag == "NULL")
            {
                name = "(end)";
            }

            entries.Add(new CiffEntry
            {
                Tag = tag,
                Name = string.IsNullOrEmpty(name) ? "(unnamed)" : name,
                Offset = pos,
                Size = sizeInt,
                Kind = kind,
                Sha256 = sha,
                Detail = detail
            });

            pos = chunkStart + sizeInt;
            if (tag == "NULL") break;
        }

        // The container ends at containerEnd; after it may come the NULL chunk + hash.
        string trailerInfo = "";
        int tail = containerEnd;
        if (tail + 8 <= data.Length)
        {
            uint tailWord = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(tail, 4));
            string tailTag = ReadAsciiTag(tailWord);
            if (tailTag == "NULL")
            {
                // The NULL chunk uses a little-endian size (0x14 = 20 bytes: 16-byte hash + padding).
                uint tailSize = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(tail + 4, 4));
                int payloadEnd = tail + 8 + (int)Math.Min(tailSize, int.MaxValue);
                int rest = data.Length - payloadEnd;
                trailerInfo = $"NULL chunk at 0x{tail:X} (LE size {tailSize} B, hash/padding) + {Math.Max(0, rest)} trailing bytes";
            }
        }

        checks.Add(new CheckItem
        {
            Name = "Chunk walk",
            Ok = invalidAt < 0 && pos == containerEnd,
            Detail = invalidAt >= 0
                ? $"Unrecognized chunk at 0x{invalidAt:X}"
                : $"Walked {entries.Count} chunks up to 0x{pos:X}"
        });

        bool hasCinF = entries.Any(e => e.Tag == "CINF");
        bool hasBoot = entries.Any(e => e.Tag == "DATA" && e.Name == "FBOOT");
        bool hasFresc = entries.Any(e => e.Tag == "DATA" && e.Name == "FRESC");
        checks.Add(new CheckItem
        {
            Name = "Dell DJ resources",
            Ok = hasCinF && hasBoot && hasFresc,
            Detail = $"CINF={(hasCinF ? "yes" : "no")}, FBOOT={(hasBoot ? "yes" : "no")}, FRESC={(hasFresc ? "yes" : "no")}"
        });

        checks.Add(new CheckItem
        {
            Name = "Packed firmware image",
            Ok = packedLength > 0,
            Detail = packedLength > 0
                ? $"{packedLength:N0} B, sha256 {(packedSha.Length >= 16 ? packedSha[..16] : packedSha)}..."
                : "PACK block not found"
        });

        string fileSha = Sha256(data);
        entries.Insert(0, new CiffEntry
        {
            Tag = "CIFF",
            Name = string.IsNullOrEmpty(title) ? "CIFF container" : title,
            Offset = 0,
            Size = data.Length,
            Kind = "Container",
            Sha256 = fileSha,
            Detail = $"Declared size 0x{declaredSize:X}"
        });

        return new FirmwareInspection
        {
            SourcePath = sourcePath,
            FileSha256 = fileSha,
            FileLength = data.Length,
            DeclaredCiffSize = declaredSize,
            ContainerTitle = title,
            EntryCount = entries.Count,
            Entries = entries,
            Validation = checks,
            PackedImageSha256 = packedSha,
            PackedImageLength = packedLength,
            TrailerInfo = trailerInfo
        };
    }

    private static (string Kind, string Detail) ClassifyData(string name, byte[] data, int start, int end)
    {
        if (name == "FBOOT")
            return ("BootData", "boot data");
        if (name == "FRESC")
        {
            int codeCount = CountAscii(data, start, end, "CODE");
            return ("RecoveryImage", $"recovery image; CODE markers x{codeCount}");
        }
        if (name.StartsWith('H'))
        {
            bool hasDot = name.Contains('.');
            return (hasDot ? "Resource" : "Resource", "player resource");
        }
        return ("Data", "");
    }

    private static int CountAscii(byte[] data, int start, int end, string needle)
    {
        int count = 0;
        byte[] pattern = Encoding.ASCII.GetBytes(needle);
        end = Math.Min(end, data.Length);
        for (int i = start; i + pattern.Length <= end; i++)
        {
            bool match = true;
            for (int j = 0; j < pattern.Length; j++)
            {
                if (data[i + j] != pattern[j]) { match = false; break; }
            }
            if (match) count++;
        }
        return count;
    }

    private static string ReadAsciiTag(uint word)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, word);
        foreach (byte b in bytes)
        {
            if (b < 0x20 || b > 0x7E) return "";
        }
        return Encoding.ASCII.GetString(bytes);
    }

    private static string ReadUtf16BeZString(byte[] data, int start, int end)
    {
        var sb = new StringBuilder();
        int p = start;
        while (p + 1 < end && p + 1 < data.Length && sb.Length < 96)
        {
            char c = (char)((data[p] << 8) | data[p + 1]);
            if (c == '\0') break;
            sb.Append(char.IsControl(c) ? '?' : c);
            p += 2;
        }
        return sb.ToString();
    }

    private static string Sha256(ReadOnlySpan<byte> data) =>
        Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
}
