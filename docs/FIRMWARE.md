# Official firmware: extraction and CIFF format

## 1. Packages

| File | Version / flavor | Use |
|---|---|---|
| `firmware\official\R107735.EXE` | v2.20.07 A02, "Firmware:Dell PlaysForSure" | Primary official package for the Dell DJ Gen 2 20 GB. Contains `PDJ_A02.exe`. |
| `firmware\official\PDJ_A02.exe` | v2.20.07 (extracted updater, 32-bit MFC, 2005) | Executable that performs the flashing. Contains the 5 obfuscated blobs. |
| `R95822.EXE` | v2.10.03 A00 (PlaysForSure) | Earlier reference (not included in the repository); not used. |
| `R107733.EXE` | v2.20.07 A02 (Pocket DJ, `PPDJ_A02.exe`) | Reference (not included in the repository); do not use on Gen 2. |

When completed, Gen 2 firmware switches the player to MTP/PlaysForSure (`PID_412F` on the reference unit; `PID_4130` is also mapped as MTP, `ctmtp.inf`) and **erases the player's content**.

## 2. Obfuscated blobs in `PDJ_A02.exe`

Each blob lives in a PE section as:

```text
uint32 LE  compressed_length
N bytes    zlib stream encrypted with XOR
```

The key is derived from the material `34d1278343bg3446854e92684127989`:

```text
key[i] = ((material[i] - 1) & 0xFF) | 0x80
```

Encryption is `data[i] ^ key[i % 37]`. The first byte of every zlib stream is `0x78`, so the first encrypted byte is `0x78 ^ key[0] = 0xCA`: this makes it possible to locate the blobs by walking the PE sections. After decrypting, the data is decompressed with zlib.

Blobs extracted from `PDJ_A02.exe` (2,056,192 B):

| File | VA | Compressed | Decompressed | Type | SHA-256 (prefix) |
|---|---|---:|---:|---|---|
| `blob_45b0d0.bin` -> `Dell_DJ_Gen2_v2.20.07.ciff` | `0x0045B0D0` | 1,471,744 | 2,118,720 | CIFF | `64c16abcadbc...` |
| `blob_5c7ea0.bin` | `0x005C7EA0` | 1,668 | 3,892 | HTML (updater notice) | `296bf3443286...` |
| `blob_5c8530.bin` | `0x005C8530` | 18,312 | 57,344 | PE (`Jboxcrl.crl`) | `787875f9857a...` |
| `blob_5cccc0.bin` | `0x005CCCC0` | 408 | 700 | Text/INF (`ctmtp.inf`, MTP `PID_4130`) | `f918b4a897ca...` |
| `blob_5cce60.bin` | `0x005CCE60` | 110,704 | 245,408 | PE (`UnicoWS.dll`) | `22f23cc65698...` |

File names follow the original blob VA (matching the earlier extraction). Both the app and `tools\extract_firmware.py` reproduce exactly these 5 blobs.

## 3. CIFF container (`Dell_DJ_Gen2_v2.20.07.ciff`)

- Total size: `0x205440` = 2,118,720 B.
- SHA-256: `64c16abcadbcbabc97147f44b222231e442023569a461b5a88a67f31f2b44bec`.
- Header: `CIFF` + `uint32 BE` = `0x20541A` (container size; `8 + 0x20541A = 0x205422`).
- Top-level chunks have a 4-byte ASCII tag and a `uint32 BE` size, except the final `NULL` chunk, whose size is `uint32 LE`.

| Offset | Tag | Name / resource | Size | Type | Notes |
|---:|---|---|---:|---|---|
| `0x000000` | `CIFF` | container | 2,118,720 | Container | `sha256 64c16abcadbc...` |
| `0x000008` | `CINF` | `Dell DJ (c)TL` | 96 | Info | UTF-16BE name terminated by 0x0000 |
| `0x000070` | `DATA` | `FBOOT` | 21,540 | Boot data | `sha256 69ea0b39c6c4...` |
| `0x00549C` | `DATA` | `FRESC` | 238,424 | Recovery image | `sha256 ce079ecd1e82...` |
| `0x03F7FC` | `PACK` | Packed firmware | 896,760 | Encrypted/compressed image | magic `A9544C20`, BE length `0x000DAEF8`, `sha256 82a3d978a03b...` |
| `0x11A6FC` | `DATA` | `Hjukebox2.jrs` | 26,404 | Resource | `sha256 63a82879e749...` |
| `0x120E28` | `DATA` | `Hunicjkl.nft` | 902,136 | Resource | `sha256 868fa0b6fba5...` |
| `0x1FD228` | `DATA` | `Hsplash.jbm` | 2,124 | Resource | `sha256 97a9c369ad49...` |
| `0x1FDA7C` | `DATA` | `Hdevicon.ico` | 25,246 | Resource | `sha256 ddd342b071f8...` |
| `0x203D22` | `DATA` | `Hdevlogo.png` | 5,880 | Resource | `sha256 569375c25e99...`; includes the PNG `IEND` at `0x20541A` |
| `0x205422` | `NULL` | end | 0x14 | Trailer | LE size 20: 16-byte hash + 2 zero bytes (2 trailing bytes after the chunk) |

`DATA` chunk names appear at the start of the payload as a UTF-16BE string terminated by `0x0000`. `CINF` contains `Dell DJ ©TL` (the `©` symbol is `U+00A9`; on consoles without UTF-8 it may display as `?` or a replacement character).

### `PACK` / `FirmwareImage` block

- At `0x03F7FC`: `uint32 BE 0xA9544C20` (magic), `uint32 BE 0x000DAEF8` (896,760 B), followed by 896,760 bytes of data.
- Entropy is about 7.9998 bits/byte; it does not start with a recognizable zlib/gzip header; a simple XOR with the blob key does not produce text/CIFF.
- This is the packed/encrypted firmware block. **Its decryption algorithm has not been identified yet**; the app validates it by length, bounds, and SHA-256, not by content.
- The WinUSB flash does not need to decrypt `PACK`: it sends the official CIFF payload as a whole (CIFF minus the final two zero bytes, length `0x20543E`, SHA-256 `2e7c715d9456e60d934fea0ef52e1e57dff9d6bf50dc96deb231ac93678de61d`).
- The CRC32 of the packed data is `0xBC2B7C06`; the CRC32 of the data after the packed header does not match the magic.

## 4. Validation performed by the app

- `CIFF` header and that `8 + declared size <= file size`.
- Full walk of chunks up to `0x205422` with no unknown bytes.
- Presence of `CINF`, `FBOOT`, `FRESC`, and the `PACK` image.
- Bounds of every chunk within the file.
- SHA-256 of the file, of every chunk, and of the packed image.
- Information about the `NULL` trailer.

The self-test (`--selftest`) also compares the bundled CIFF with the one extracted on the fly from `PDJ_A02.exe`: they must be identical.

## 5. How to reproduce the extraction

```powershell
# With the app
& .\dist\DellDjFirmwareInstaller\DellDjFirmwareInstaller.exe --extract firmware\official\PDJ_A02.exe firmware\extracted

# Or with Python (standard library only)
python tools\extract_firmware.py firmware\official\PDJ_A02.exe firmware\extracted
```

The resulting CIFF can be inspected with `--inspect <file.ciff>`.
