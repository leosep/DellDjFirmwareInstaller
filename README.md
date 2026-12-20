# Dell DJ 20 GB Gen 2 - Instalador de firmware oficial

Proyecto para recuperar y actualizar un **Dell DJ 20 GB Gen 2** que aparece en modo recuperación USB como
`USB\VID_041E&PID_4126` (en este equipo: `USB\VID_041E&PID_4126\0101255148039095`, Código 28, sin controlador).

Incluye:

- Aplicación **.NET 9 WPF** (`DellDjFirmwareInstaller`) que detecta el dispositivo, extrae y valida el firmware oficial, comprueba el entorno, incluye la capa de transporte del protocolo de recuperación y guía la instalación.
- **Firmware oficial ya extraído y verificado** en `firmware\official\`.
- **Driver de recuperación x86 oficial** en `driver\ctpdusb2-x86\`.
- Documentación técnica en `docs\` (protocolo, formato CIFF, driver, pruebas y rollback).
- Herramienta de extracción en Python (`tools\extract_firmware.py`) y autoprueba sin interfaz (`--selftest`).

> **Estado importante (léase antes de conectar el reproductor):** el reproductor **no se ha flasheado**. El firmware está validado estructuralmente y la capa de transporte está portada, pero **la secuencia completa de comandos de flasheo no se ha validado contra hardware** y el driver oficial `ctpdusb2.sys` es **x86**, por lo que **Windows x64 no puede cargarlo**. La aplicación no dispara el flasheo automáticamente: valida, prepara y abre el actualizador oficial de Dell. El camino seguro actual es un **Windows de 32 bits (o una VM de 32 bits con passthrough USB)**. Detalles en `docs\ESTADO.md` y `docs\DRIVER_Y_EJECUCION.md`.

## Descarga directa (release v1.0.0)

- **Instalador MSI x64:** https://github.com/leosep/DellDjFirmwareInstaller/releases/download/v1.0.0/DellDjFirmwareInstaller-1.0.0-x64.msi (57,22 MB) — SHA-256 `7d79a60ae7ec9926854db2153c4b4398eda26d6fdda3a830139aba7ae9a298ff`.
- **Sumas de verificación:** https://github.com/leosep/DellDjFirmwareInstaller/releases/download/v1.0.0/DellDjFirmwareInstaller-1.0.0-SHA256SUMS.txt
- **Release:** https://github.com/leosep/DellDjFirmwareInstaller/releases/tag/v1.0.0

## Inicio rápido

```powershell
# 1. Compilar
dotnet build DellDjFirmwareInstaller.sln -c Release

# 2. Publicar en dist\ y ejecutar la autoprueba
powershell -ExecutionPolicy Bypass -File scripts\publicar.ps1

# 3. Abrir la interfaz
dist\DellDjFirmwareInstaller\DellDjFirmwareInstaller.exe
#    o simplemente: Iniciar-Instalador.cmd
```

## Instalador para Windows (MSI) e icono

- **Icono de la app:** `assets\app-256.png` (vista previa) y `assets\app.ico` (multicolor, 16–256 px, PNG dentro de ICO). El mismo icono se usa en la ventana WPF, en el `.exe` y en los accesos directos/Agregar o quitar programas del MSI. Se regenera con `powershell -ExecutionPolicy Bypass -File tools\make-icon.ps1`.
- **Instalador MSI x64:** `dist\installer\DellDjFirmwareInstaller-1.0.0-x64.msi` (WiX Toolset 6, ~57 MB, app autocontenida en un solo `.exe`). Instala en `C:\Program Files\DellDjFirmwareInstaller\` la app junto con `firmware\official\`, `driver\ctpdusb2-x86\`, `docs\` y `README.md`, y crea accesos directos en Escritorio y en el menú Inicio ("Dell DJ Gen 2 Firmware Installer" → app, Documentación). Es un paquete por máquina (UAC) con `MajorUpgrade` y desinstalación desde Agregar o quitar programas.

```powershell
# Requiere: dotnet tool install --global wix  (WiX 6)
powershell -ExecutionPolicy Bypass -File scripts\publicar.ps1   # publica en dist\ y ejecuta autoprueba
powershell -ExecutionPolicy Bypass -File scripts\build-msi.ps1 # publica autocontenido + genera el MSI
```

El MSI no instala el driver de recuperación automáticamente: `ctpdusb2.sys` es x86 y solo debe instalarse desde la app dentro de un Windows de 32 bits (ver `docs\DRIVER_Y_EJECUCION.md`).

Autoprueba / utilidades sin interfaz:

```powershell
$exe = "dist\DellDjFirmwareInstaller\DellDjFirmwareInstaller.exe"
& $exe --selftest --report selftest-report.txt
& $exe --inspect "firmware\official\Dell_DJ_Gen2_v2.20.07.ciff" --out inspeccion.txt
& $exe --detect --out dispositivos.txt
& $exe --extract "firmware\official\PDJ_A02.exe" "firmware\extracted"
```

La autoprueba actual termina con `RESULTADO AUTOPRUEBA: OK (sin fallos de firmware/extraccion)` y deja el informe en `selftest-report.txt`.

## Qué hace la aplicación

1. **Dispositivo:** enumera por registro + `cfgmgr32` los USB de `VID_041E` presentes, marca el modo recuperación (`4126`, `4111`, `4127`) y muestra estado/problema del driver (Código 28 = sin controlador). No abre el dispositivo para detectarlo.
2. **Firmware:** carga el CIFF incluido o extrae los blobs de `PDJ_A02.exe` (XOR + zlib) y valida la estructura CIFF: cabecera, tamaños, chunks `CINF`/`DATA`/`PACK`, recursos y SHA-256.
3. **Entorno:** SO/arquitectura, elevación, Secure Boot, presencia del driver x86 y bloqueos conocidos.
4. **Controlador y actualizador oficial:** botón para reiniciar elevado, instalar `ctpdusb2.inf` con `pnputil` (solo Windows de 32 bits) y abrir `PDJ_A02.exe` con UAC.
5. **Sonda de protocolo (solo lectura):** abre la interfaz de recuperación, envía `UWIN` y lee los IOCTL de tamaño/modo. Falla de forma limpia si no hay driver enlazado. No escribe firmware.
6. **No hace flasheo automático:** no hay secuencia verificada; se explica en la propia interfaz.

## Estructura del proyecto

```text
C:\Dev\Dell DJ 20gb Gen 2\
├─ DellDjFirmwareInstaller.sln
├─ Iniciar-Instalador.cmd
├─ README.md
├─ src\DellDjFirmwareInstaller\        App WPF .NET 9 (net9.0-windows)
│  ├─ Models\                          DeviceInfo, FirmwareModels
│  └─ Services\                        DeviceDetector, UpdaterBlobExtractor, CiffParser,
│                                      FirmwareLoader, RecoveryTransport, EnvironmentChecks,
│                                      DriverInstaller, CliRunner, ReportFormatter
├─ firmware\official\
│  ├─ R107735.EXE                      Paquete oficial Dell v2.20.07 A02 (PlaysForSure)
│  ├─ PDJ_A02.exe                      Actualizador oficial extraido (contiene los blobs)
│  └─ Dell_DJ_Gen2_v2.20.07.ciff       CIFF extraido y validado (2.118.720 B)
├─ driver\ctpdusb2-x86\                INF/SYS/CAT/UNS oficiales de recuperacion (x86)
├─ tools\extract_firmware.py           Extractor independiente (solo stdlib)
├─ scripts\publicar.ps1                Publicacion + autoprueba
├─ assets\                             app.ico, app-256.png (icono)
├─ installer\                          Product.wxs (WiX 6, MSI x64)
├─ scripts\                            publicar.ps1, build-msi.ps1
├─ dist\                               (generado, no versionado: publish, MSI)
├─ docs\
│  ├─ ESTADO.md                        Estado, hallazgos y bloqueos
│  ├─ PROTOCOLO_RECUPERACION.md        IOCTL, transporte y framing
│  ├─ FIRMWARE.md                      Algoritmo de extraccion y estructura CIFF
│  ├─ DRIVER_Y_EJECUCION.md            x86 vs x64, VM de 32 bits, plan recomendado
│  ├─ PRUEBAS.md                       Autopruebas y resultados
│  └─ ROLLBACK.md                      Precauciones y recuperacion
└─ driver-src\                         (material de trabajo previo, no se modifica)
```

## Resumen de hallazgos

- **Dispositivo actual:** `Dell DJ`, `USB\VID_041E&PID_4126\0101255148039095`, `REV_0100`, **Código 28** (sin driver). Sigue en modo recuperación.
- **Firmware primario:** `R107735.EXE` v2.20.07 A02, "Firmware:Dell PlaysForSure" para Gen 2. Al terminar, el reproductor pasa a modo normal/MTP (`PID_4130`, `ctmtp.inf`) y **borra el contenido**. Referencias analizadas (no incluidas en el repo): `R95822.EXE` v2.10.03 A00 (PlaysForSure) y `R107733.EXE` v2.20.07 A02 (Pocket DJ).
- **Actualizador oficial:** `PDJ_A02.exe` (32 bits, MFC, 2005). Contiene 5 blobs ofuscados; el primero es el CIFF del firmware.
- **Driver de recuperación:** `ctpdusb2.sys` (x86, 16.752 B, v1.02.03.00, 2004-09-29, servicio `Jukebox`), cubre `PID_4111/4126/4127`. El driver x64 `ctpdusbx.sys` es de modo normal y su INF **no** cubre `PID_4126`.
- **Entorno actual:** Windows 10 Pro x64 (build 26300), Secure Boot **desactivado**, proceso sin elevar, .NET SDK 9.0.302.
- **Bloqueo principal:** no existe driver x64 firmado que exponga la interfaz de recuperación. Opciones y plan en `docs\DRIVER_Y_EJECUCION.md`.

## Aviso

No desconecte el reproductor durante una escritura de firmware. No ejecute el actualizador en Windows x64 esperando que funcione: el driver x86 no cargará y el dispositivo seguirá en Código 28. Lea `docs\ROLLBACK.md` antes de cualquier intento real.
