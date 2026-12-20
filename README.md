# Dell DJ 20 GB Gen 2 - Official Firmware Installer

Project to recover and update a **Dell DJ 20 GB Gen 2** that shows up in USB recovery mode as
`USB\VID_041E&PID_4126` (on this machine: `USB\VID_041E&PID_4126\0101255148039095`, Code 28, no driver).

It includes:

- **.NET 9 WPF application** (`DellDjFirmwareInstaller`) that detects the device, extracts and validates the official firmware, checks the environment, includes the recovery protocol transport layer, and guides the installation.
- **Official firmware already extracted and verified** in `firmware\official\`.
- **Official x86 recovery driver** in `driver\ctpdusb2-x86\`.
- Technical documentation in `docs\` (protocol, CIFF format, driver, tests, and rollback).
- Python extraction tool (`tools\extract_firmware.py`) and headless self-test (`--selftest`).

> **Important status (read before connecting the player):** the player **has not been flashed**. The firmware is structurally validated and the transport layer has been ported, but **the full flash command sequence has not been validated against hardware** and the official driver `ctpdusb2.sys` is **x86**, so **Windows x64 cannot load it**. The application does not trigger flashing automatically: it validates, prepares, and opens the official Dell updater. The current safe path is **32-bit Windows (or a 32-bit VM with USB passthrough)**. Details in `docs\STATUS.md` and `docs\DRIVER_AND_EXECUTION.md`.

## Direct download (release v1.0.0)

- **x64 MSI installer:** https://github.com/leosep/DellDjFirmwareInstaller/releases/download/v1.0.0/DellDjFirmwareInstaller-1.0.0-x64.msi (about 57 MB) - SHA-256 published in the release checksums file.
- **Checksums:** https://github.com/leosep/DellDjFirmwareInstaller/releases/download/v1.0.0/DellDjFirmwareInstaller-1.0.0-SHA256SUMS.txt
- **Release:** https://github.com/leosep/DellDjFirmwareInstaller/releases/tag/v1.0.0

## Quick start

```powershell
# 1. Build
dotnet build DellDjFirmwareInstaller.sln -c Release

# 2. Publish to dist\ and run the self-test
powershell -ExecutionPolicy Bypass -File scripts\publish.ps1

# 3. Open the UI
dist\DellDjFirmwareInstaller\DellDjFirmwareInstaller.exe
#    or simply: Start-Installer.cmd
```

## Windows installer (MSI) and icon

- **App icon:** `assets\app-256.png` (preview) and `assets\app.ico` (multi-size, 16-256 px, PNG inside ICO). The same icon is used in the WPF window, in the `.exe`, and in the MSI shortcuts / Apps & features entry. Regenerate it with `powershell -ExecutionPolicy Bypass -File tools\make-icon.ps1`.
- **x64 MSI installer:** `dist\installer\DellDjFirmwareInstaller-1.0.0-x64.msi` (WiX Toolset 6, about 57 MB, self-contained app in a single `.exe`). It installs into `C:\Program Files\DellDjFirmwareInstaller\` the app together with `firmware\official\`, `driver\ctpdusb2-x86\`, `docs\`, and `README.md`, and creates shortcuts on the Desktop and in the Start menu ("Dell DJ Gen 2 Firmware Installer" -> app, Documentation). It is a per-machine package (UAC) with `MajorUpgrade` and uninstall through Apps & features.

```powershell
# Requires: dotnet tool install --global wix  (WiX 6)
powershell -ExecutionPolicy Bypass -File scripts\publish.ps1    # publishes to dist\ and runs the self-test
powershell -ExecutionPolicy Bypass -File scripts\build-msi.ps1  # publishes self-contained + builds the MSI
```

The MSI does not install the recovery driver automatically: `ctpdusb2.sys` is x86 and should only be installed from the app inside 32-bit Windows (see `docs\DRIVER_AND_EXECUTION.md`).

Self-test / headless utilities:

```powershell
$exe = "dist\DellDjFirmwareInstaller\DellDjFirmwareInstaller.exe"
& $exe --selftest --report selftest-report.txt
& $exe --inspect "firmware\official\Dell_DJ_Gen2_v2.20.07.ciff" --out inspection.txt
& $exe --detect --out devices.txt
& $exe --extract "firmware\official\PDJ_A02.exe" "firmware\extracted"
```

The current self-test ends with `SELF-TEST RESULT: OK (no firmware/extraction failures)` and leaves the report in `selftest-report.txt`.

## What the application does

1. **Device:** enumerates present `VID_041E` USB devices through the registry + `cfgmgr32`, flags recovery mode (`4126`, `4111`, `4127`), and shows driver status/problem (Code 28 = no driver). It does not open the device to detect it.
2. **Firmware:** loads the bundled CIFF or extracts the blobs from `PDJ_A02.exe` (XOR + zlib) and validates the CIFF structure: header, sizes, `CINF`/`DATA`/`PACK` chunks, resources, and SHA-256.
3. **Environment:** OS/architecture, elevation, Secure Boot, presence of the x86 driver, and known blockers.
4. **Driver and official updater:** buttons to restart elevated, install `ctpdusb2.inf` with `pnputil` (32-bit Windows only), and open `PDJ_A02.exe` with UAC.
5. **Protocol probe (read-only):** opens the recovery interface, sends `UWIN`, and reads the size/mode IOCTLs. It fails cleanly when no driver is bound. It does not write firmware.
6. **No automatic flashing:** there is no verified sequence; this is explained in the UI itself.

## Project structure

```text
C:\Dev\Dell DJ 20gb Gen 2\
├─ DellDjFirmwareInstaller.sln
├─ Start-Installer.cmd
├─ README.md
├─ src\DellDjFirmwareInstaller\        .NET 9 WPF app (net9.0-windows)
│  ├─ Models\                          DeviceInfo, FirmwareModels
│  └─ Services\                        DeviceDetector, UpdaterBlobExtractor, CiffParser,
│                                      FirmwareLoader, RecoveryTransport, EnvironmentChecks,
│                                      DriverInstaller, CliRunner, ReportFormatter
├─ firmware\official\
│  ├─ R107735.EXE                      Official Dell package v2.20.07 A02 (PlaysForSure)
│  ├─ PDJ_A02.exe                      Extracted official updater (contains the blobs)
│  └─ Dell_DJ_Gen2_v2.20.07.ciff       Extracted and validated CIFF (2,118,720 B)
├─ driver\ctpdusb2-x86\                Official recovery INF/SYS/CAT/UNS (x86)
├─ tools\extract_firmware.py           Standalone extractor (stdlib only)
├─ tools\make-icon.ps1                 Regenerates the app icon
├─ scripts\publish.ps1                 Publish + self-test
├─ scripts\build-msi.ps1               Self-contained publish + MSI build
├─ assets\                             app.ico, app-256.png (icon)
├─ installer\                          Product.wxs (WiX 6, x64 MSI)
├─ dist\                               (generated, not versioned: publish, MSI)
├─ docs\
│  ├─ STATUS.md                        Status, findings, and blockers
│  ├─ RECOVERY_PROTOCOL.md             IOCTL, transport, and framing
│  ├─ FIRMWARE.md                      Extraction algorithm and CIFF structure
│  ├─ DRIVER_AND_EXECUTION.md          x86 vs x64, 32-bit VM, recommended plan
│  ├─ TESTS.md                         Self-tests and results
│  └─ ROLLBACK.md                      Precautions and recovery
└─ driver-src\                         (previous working material, not modified)
```

## Findings summary

- **Current device:** `Dell DJ`, `USB\VID_041E&PID_4126\0101255148039095`, `REV_0100`, **Code 28** (no driver). It is still in recovery mode.
- **Primary firmware:** `R107735.EXE` v2.20.07 A02, "Firmware:Dell PlaysForSure" for Gen 2. When finished, the player switches to normal/MTP mode (`PID_4130`, `ctmtp.inf`) and **erases its content**. References analyzed (not included in the repo): `R95822.EXE` v2.10.03 A00 (PlaysForSure) and `R107733.EXE` v2.20.07 A02 (Pocket DJ).
- **Official updater:** `PDJ_A02.exe` (32-bit, MFC, 2005). It contains 5 obfuscated blobs; the first one is the firmware CIFF.
- **Recovery driver:** `ctpdusb2.sys` (x86, 16,752 B, v1.02.03.00, 2004-09-29, service `Jukebox`), covers `PID_4111/4126/4127`. The x64 driver `ctpdusbx.sys` is for normal mode and its INF does **not** cover `PID_4126`.
- **Current environment:** Windows 10 Pro x64 (build 26300), Secure Boot **disabled**, non-elevated process, .NET SDK 9.0.302.
- **Main blocker:** there is no signed x64 driver that exposes the recovery interface. Options and plan in `docs\DRIVER_AND_EXECUTION.md`.

## Warning

Do not disconnect the player during a firmware write. Do not run the updater on Windows x64 expecting it to work: the x86 driver will not load and the device will stay in Code 28. Read `docs\ROLLBACK.md` before any real attempt.
