#!/usr/bin/env python3
"""Extrae los blobs ofuscados (XOR + zlib) del actualizador oficial Dell DJ Gen 2.

Uso:
    python tools/extract_firmware.py firmware/official/PDJ_A02.exe firmware/extracted

Formato del blob (seccion PE, alineado a 4 bytes):
    uint32 LE  longitud_comprimida
    N bytes    zlib cifrado byte a byte con la clave derivada de
               "34d1278343bg3446854e92684127989":
                   key[i] = ((char - 1) & 0xFF) | 0x80
El primer byte descifrado de todo flujo zlib es 0x78, por lo que el primer
byte cifrado es 0x78 ^ key[0] = 0xCA. Solo se necesitan bibliotecas estandar.
"""
from __future__ import annotations

import struct
import sys
import zlib
from pathlib import Path

KEY_MATERIAL = b"34d1278343bg3446854e92684127989"
KEY = bytes((((c - 1) & 0xFF) | 0x80) & 0xFF for c in KEY_MATERIAL)
MARKER = 0x78 ^ KEY[0]


def xor_decode(data: bytes) -> bytes:
    klen = len(KEY)
    return bytes(b ^ KEY[i % klen] for i, b in enumerate(data))


def parse_sections(data: bytes):
    if data[:2] != b"MZ":
        raise ValueError("No es un archivo PE (falta MZ).")
    pe = struct.unpack_from("<I", data, 0x3C)[0]
    if data[pe:pe + 4] != b"PE\0\0":
        raise ValueError("Cabecera PE no encontrada.")
    machine, nsec = struct.unpack_from("<HH", data, pe + 4)
    opt_size = struct.unpack_from("<H", data, pe + 20)[0]
    image_base = struct.unpack_from("<I", data, pe + 24 + 28)[0]
    sec_off = pe + 24 + opt_size
    sections = []
    for i in range(nsec):
        off = sec_off + i * 40
        vsize, vaddr, raw_size, raw_ptr = struct.unpack_from("<IIII", data, off + 8)
        sections.append((vaddr, raw_ptr, raw_size))
    return image_base, sections


def extract(exe_path: Path, out_dir: Path):
    data = exe_path.read_bytes()
    image_base, sections = parse_sections(data)
    out_dir.mkdir(parents=True, exist_ok=True)
    found = []

    for vaddr, raw_ptr, raw_size in sections:
        start = raw_ptr
        end = min(len(data), raw_ptr + raw_size)
        i = start + 4
        while i + 4 <= end:
            if data[i] != MARKER:
                i += 1
                continue
            clen = struct.unpack_from("<I", data, i - 4)[0]
            if clen < 8 or i + clen > end:
                i += 1
                continue
            try:
                plain = zlib.decompress(xor_decode(data[i:i + clen]))
            except zlib.error:
                i += 1
                continue
            rva = vaddr + (i - start) - 4  # VA del campo de longitud, como blob_45b0d0
            va = image_base + rva
            if plain[:4] == b"CIFF":
                ext, kind = "ciff", "CIFF"
            elif plain[:2] == b"MZ":
                ext, kind = "exe", "PE"
            elif plain[:4] == b"MSCF":
                ext, kind = "cab", "CAB"
            else:
                low = plain[:512].lower()
                if b"<html" in low or b"<!doctype html" in low:
                    ext, kind = "html", "HTML"
                else:
                    ext, kind = "bin", "Binary"
            name = f"blob_{va:06x}.{ext}"
            (out_dir / name).write_bytes(plain)
            found.append((name, kind, i - 4, clen, len(plain), va))
            print(f"{name:24s} {kind:7s} comp={clen:8d} out={len(plain):9d} va=0x{va:08x}")
            i += clen
        continue

    if not found:
        raise SystemExit("No se encontraron blobs.")
    return found


def main():
    if len(sys.argv) != 3:
        print(__doc__)
        return 2
    extract(Path(sys.argv[1]), Path(sys.argv[2]))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
