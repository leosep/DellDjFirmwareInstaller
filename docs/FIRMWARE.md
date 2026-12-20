# Firmware oficial: extracción y formato CIFF

## 1. Paquetes

| Archivo | Versión / sabor | Uso |
|---|---|---|
| `firmware\official\R107735.EXE` | v2.20.07 A02, "Firmware:Dell PlaysForSure" | Paquete oficial primario para Dell DJ Gen 2 20 GB. Contiene `PDJ_A02.exe`. |
| `firmware\official\PDJ_A02.exe` | v2.20.07 (actualizador extraído, 32 bits MFC, 2005) | Ejecutable que realiza el flasheo. Contiene los 5 blobs ofuscados. |
| `R95822.EXE` | v2.10.03 A00 (PlaysForSure) | Referencia anterior (no incluida en el repositorio); no usada. |
| `R107733.EXE` | v2.20.07 A02 (Pocket DJ, `PPDJ_A02.exe`) | Referencia (no incluida en el repositorio); no usar en Gen 2. |

Al completarse, el firmware Gen 2 pasa el reproductor a MTP/PlaysForSure (`PID_4130`, `ctmtp.inf`) y **borra el contenido** del reproductor.

## 2. Blobs ofuscados en `PDJ_A02.exe`

Cada blob está en una sección PE como:

```text
uint32 LE  longitud_comprimida
N bytes    flujo zlib cifrado con XOR
```

La clave se deriva del material `34d1278343bg3446854e92684127989`:

```text
key[i] = ((material[i] - 1) & 0xFF) | 0x80
```

El cifrado es `data[i] ^ key[i % 37]`. El primer byte de todo flujo zlib es `0x78`, por lo que el primer byte cifrado es `0x78 ^ key[0] = 0xCA`: eso permite localizar los blobs recorriendo las secciones PE. Tras descifrar se descomprime con zlib.

Blobs extraídos de `PDJ_A02.exe` (2.056.192 B):

| Archivo | VA | Comprimido | Descomprimido | Tipo | SHA-256 (inicio) |
|---|---|---:|---:|---|---|
| `blob_45b0d0.bin` → `Dell_DJ_Gen2_v2.20.07.ciff` | `0x0045B0D0` | 1.471.744 | 2.118.720 | CIFF | `64c16abcadbc…` |
| `blob_5c7ea0.bin` | `0x005C7EA0` | 1.668 | 3.892 | HTML (aviso del actualizador) | `296bf3443286…` |
| `blob_5c8530.bin` | `0x005C8530` | 18.312 | 57.344 | PE (`Jboxcrl.crl`) | `787875f9857a…` |
| `blob_5cccc0.bin` | `0x005CCCC0` | 408 | 700 | Texto/INF (`ctmtp.inf`, MTP `PID_4130`) | `f918b4a897ca…` |
| `blob_5cce60.bin` | `0x005CCE60` | 110.704 | 245.408 | PE (`UnicoWS.dll`) | `22f23cc65698…` |

Los nombres de archivo siguen la VA original del blob (coinciden con la extracción previa). La app y `tools\extract_firmware.py` reproducen exactamente estos 5 blobs.

## 3. Contenedor CIFF (`Dell_DJ_Gen2_v2.20.07.ciff`)

- Tamaño total: `0x205440` = 2.118.720 B.
- SHA-256: `64c16abcadbcbabc97147f44b222231e442023569a461b5a88a67f31f2b44bec`.
- Cabecera: `CIFF` + `uint32 BE` = `0x20541A` (tamaño del contenedor; `8 + 0x20541A = 0x205422`).
- Los chunks de nivel superior tienen tag ASCII de 4 bytes y tamaño `uint32 BE`, salvo el chunk final `NULL`, cuyo tamaño es `uint32 LE`.

| Offset | Tag | Nombre / recurso | Tamaño | Tipo | Notas |
|---:|---|---|---:|---|---|
| `0x000000` | `CIFF` | contenedor | 2.118.720 | Contenedor | `sha256 64c16abcadbc…` |
| `0x000008` | `CINF` | `Dell DJ ©TL` | 96 | Info | Nombre UTF-16BE terminado en 0x0000 |
| `0x000070` | `DATA` | `FBOOT` | 21.540 | Datos de arranque | `sha256 69ea0b39c6c4…` |
| `0x00549C` | `DATA` | `FRESC` | 238.424 | Imagen de recuperación | `sha256 ce079ecd1e82…` |
| `0x03F7FC` | `PACK` | Firmware empaquetado | 896.760 | Imagen cifrada/comprimida | magic `A9544C20`, longitud BE `0x000DAEF8`, `sha256 82a3d978a03b…` |
| `0x11A6FC` | `DATA` | `Hjukebox2.jrs` | 26.404 | Recurso | `sha256 63a82879e749…` |
| `0x120E28` | `DATA` | `Hunicjkl.nft` | 902.136 | Recurso | `sha256 868fa0b6fba5…` |
| `0x1FD228` | `DATA` | `Hsplash.jbm` | 2.124 | Recurso | `sha256 97a9c369ad49…` |
| `0x1FDA7C` | `DATA` | `Hdevicon.ico` | 25.246 | Recurso | `sha256 ddd342b071f8…` |
| `0x203D22` | `DATA` | `Hdevlogo.png` | 5.880 | Recurso | `sha256 569375c25e99…`; incluye el `IEND` PNG en `0x20541A` |
| `0x205422` | `NULL` | fin | 0x14 | Cola | Tamaño LE 20: hash de 16 B + 2 ceros (2 bytes finales tras el chunk) |

Los nombres de los chunks `DATA` van al inicio del payload como cadena UTF-16BE terminada en `0x0000`. El `CINF` contiene `Dell DJ ©TL` (el símbolo `©` es `U+00A9`; en consolas sin UTF-8 se ve como `?` o `�`).

### Bloque `PACK` / `FirmwareImage`

- En `0x03F7FC`: `uint32 BE 0xA9544C20` (magic), `uint32 BE 0x000DAEF8` (896.760 B) y a continuación 896.760 bytes de datos.
- Entropía ≈ 7.9998 bits/byte; no empieza por cabecera zlib/gzip reconocible; un XOR simple con la clave de los blobs no produce texto/CIFF.
- Es el bloque de firmware empaquetado/cifrado que el actualizador oficial procesa. **Su algoritmo de descifrado no está identificado todavía**; la app lo valida por longitud, límites y SHA-256, no por contenido.
- El CRC32 de los datos empaquetados es `0xBC2B7C06`; el CRC32 de los datos tras la cabecera empaquetada no coincide con el magic.

## 4. Validación que realiza la app

- Cabecera `CIFF` y que `8 + tamaño declarado <= tamaño del archivo`.
- Recorrido completo de chunks hasta `0x205422` sin bytes desconocidos.
- Presencia de `CINF`, `FBOOT`, `FRESC` y de la imagen `PACK`.
- Límites de cada chunk dentro del archivo.
- SHA-256 de archivo, de cada chunk y de la imagen empaquetada.
- Información de la cola `NULL`.

La autoprueba (`--selftest`) compara además el CIFF incluido con el extraído en caliente de `PDJ_A02.exe`: deben ser idénticos.

## 5. Cómo reproducir la extracción

```powershell
# Con la app
& .\dist\DellDjFirmwareInstaller\DellDjFirmwareInstaller.exe --extract firmware\official\PDJ_A02.exe firmware\extracted

# O con Python (solo biblioteca estándar)
python tools\extract_firmware.py firmware\official\PDJ_A02.exe firmware\extracted
```

El CIFF resultante se puede inspeccionar con `--inspect <archivo.ciff>`.
