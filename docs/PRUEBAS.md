# Pruebas realizadas

## 1. Compilación

```powershell
dotnet build DellDjFirmwareInstaller.sln -c Release --nologo
```

Resultado: **Build succeeded. 0 Warning(s), 0 Error(s)** con .NET SDK 9.0.302 (`net9.0-windows`).

Publicación:

```powershell
powershell -ExecutionPolicy Bypass -File scripts\publicar.ps1
```

Genera `dist\DellDjFirmwareInstaller\` (framework-dependent, win-x64) y ejecuta la autoprueba.

Instalador MSI e icono:

```powershell
powershell -ExecutionPolicy Bypass -File tools\make-icon.ps1      # regenera assets\app.ico y app-256.png
powershell -ExecutionPolicy Bypass -File scripts\build-msi.ps1    # publica win-x64 autocontenido y compila el MSI (WiX 6)
```

Resultado: `dist\installer\DellDjFirmwareInstaller-1.0.0-x64.msi`, con `DellDjFirmwareInstaller.exe` (autocontenido, icono propio), firmware oficial, driver x86, docs, README y accesos directos.

## 2. Autoprueba sin interfaz (`--selftest`)

```powershell
dist\DellDjFirmwareInstaller\DellDjFirmwareInstaller.exe --selftest --report selftest-report.txt
```

Resultado obtenido: **código de salida 0**, `RESULTADO AUTOPRUEBA: OK (sin fallos de firmware/extraccion)`.

Comprobaciones incluidas:

| Prueba | Resultado |
|---|---|
| Detección del entorno (Windows 10 x64 build 26300, Secure Boot desactivado, sin elevar) | OK |
| Detección del dispositivo `USB\VID_041E&PID_4126\0101255148039095` | OK (Código 28, modo recuperación) |
| Carga del CIFF incluido | OK, 10 entradas (incluida cabecera), SHA-256 `64c16abc…b44bec` |
| Validación estructural CIFF (cabecera, recorrido, recursos, imagen PACK) | OK |
| Extracción en caliente de 5 blobs desde `PDJ_A02.exe` | OK |
| Comparación SHA-256 CIFF incluido vs. CIFF extraído | **Idénticos** |
| Driver x86 presente en `driver\ctpdusb2-x86\` | OK |
| Escritura en el reproductor | **No realizada** (por diseño) |

Extracto del informe:

```text
Tamano CIFF declarado: 0x20541A (2,118,682 bytes)
Titulo contenedor...: Dell DJ ©TL
Entradas............: 10
Imagen empaquetada..: 896,760 bytes, sha256 82a3d978a03b91b3693216029f9da0ec5621f8c7e2628e72d144f41be5239396
...
Blobs extraidos: 5
COINCIDENCIA: el CIFF extraido de PDJ_A02.exe es identico (SHA-256) al CIFF incluido.
...
RESULTADO AUTOPRUEBA: OK (sin fallos de firmware/extraccion)
```

## 3. Otras comprobaciones

```powershell
# Extracción con la herramienta Python independiente y comparación
python tools\extract_firmware.py firmware\official\PDJ_A02.exe "$env:TEMP\dj_extract"
Get-FileHash "$env:TEMP\dj_extract\blob_45b0d0.ciff","firmware\official\Dell_DJ_Gen2_v2.20.07.ciff" -Algorithm SHA256

# Inspección de un CIFF
dist\DellDjFirmwareInstaller\DellDjFirmwareInstaller.exe --inspect firmware\official\Dell_DJ_Gen2_v2.20.07.ciff --out inspeccion.txt
```

La salida de `--inspect` y `--detect` se guarda en el archivo indicado con `--out`.

## 3b. Instalador MSI, icono y prueba de despliegue

- `tools\make-icon.ps1` genero `assets\app.ico` (7 tamanos: 16, 24, 32, 48, 64, 128, 256 px; 26.819 B) y `assets\app-256.png`. El `.csproj` usa `ApplicationIcon` y la ventana `Icon="Assets/app.ico"`; el `.exe` publicado expone el icono (comprobado con `Icon.ExtractAssociatedIcon`).
- `scripts\build-msi.ps1` genero `dist\installer\DellDjFirmwareInstaller-1.0.0-x64.msi` (57,22 MB, SHA-256 `7d79a60ae7ec9926854db2153c4b4398eda26d6fdda3a830139aba7ae9a298ff`).
- `wix msi validate` sobre el MSI: **sin errores ni avisos (codigo 0)**.
- **Release v1.0.0 publicada manualmente por API de GitHub (sin CI/CD ni `gh`):** https://github.com/leosep/DellDjFirmwareInstaller/releases/tag/v1.0.0 con el MSI (59.998.208 B) y `DellDjFirmwareInstaller-1.0.0-SHA256SUMS.txt`. Descarga publica verificada con `curl -L`: SHA-256 descargado `7d79a60ae7ec9926854db2153c4b4398eda26d6fdda3a830139aba7ae9a298ff`, identico al local.
- Extraccion administrativa (`msiexec /a ... TARGETDIR=... /qn`): **codigo 0**; contiene `DellDjFirmwareInstaller.exe` (62.880.909 B, autocontenido), `README.md`, `ROLLBACK.txt`, los 6 documentos de `docs\`, los 4 archivos de `driver\ctpdusb2-x86\` y los 3 de `firmware\official\` (16 archivos; el MSI tambien se copia a si mismo en la extraccion administrativa).
- Autoprueba con el `.exe` extraido del MSI y directorio de trabajo en la carpeta instalada: **codigo 0**, validacion estructural OK y coincidencia SHA-256 del CIFF extraido.

## 4. Pruebas que NO se han hecho

- No se ha instalado el MSI de forma interactiva (requiere UAC), solo extraccion administrativa; no se han probado los accesos directos en menu Inicio/Escritorio.
- No se ha abierto el dispositivo para escritura ni se ha enviado firmware.
- No se ha ejecutado el actualizador oficial contra el reproductor.
- No se ha probado el driver en una VM de 32 bits ni en hardware (pendiente del usuario).
- No se ha validado el descifrado del bloque `PACK` ni la secuencia completa de comandos de flasheo.
