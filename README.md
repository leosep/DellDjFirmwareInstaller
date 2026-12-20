# Dell DJ 20 GB Gen 2 - Official Firmware Installer (v1.1.0)

Windows x64 recovery flasher and verifier for the **Dell DJ 20 GB Gen 2** (`USB\VID_041E&PID_4126` recovery mode).

It includes:

- **.NET 9 WPF application** (`DellDjFirmwareInstaller`): detects the player, validates the official firmware and flash payload, installs/removes the x64 WinUSB recovery driver, probes the recovery interface (read-only), flashes the official firmware **on explicit confirmation**, and verifies the result over MTP.
- **Official firmware** in `firmware\official\` (`R107735.EXE`, `PDJ_A02.exe`, validated `Dell_DJ_Gen2_v2.20.07.ciff`).
- **x64 WinUSB recovery driver package** in `driver\winusb-x64\` (INF binds the inbox Microsoft `winusb.sys` to `PID_4126`; catalog signed by a bundled disposable test certificate).
- **Legacy official x86 driver** in `driver\ctpdusb2-x86\` (only usable on 32-bit Windows / 32-bit VM with the official updater).
- Technical documentation in `docs\` (protocol, CIFF format, driver/flash flow, tests, rollback) and a headless CLI (`--selftest`, `--probe`, `--verify-mtp`, `--flash --confirm-erase`, etc.).

> **Status:** the WinUSB flash sequence is **validated on live hardware (2026-12-19)**. The reference player was flashed from recovery mode (`PID_4126`) to MTP mode (`PID_412F`) and reports firmware `2.20.07_0.00.11`. **Flashing erases all content on the player and cannot be undone.** Nothing is sent without explicit confirmation. Details in `docs\STATUS.md` and `docs\TESTS.md`.

## Direct download

- **x64 MSI installer:** `dist\installer\DellDjFirmwareInstaller-1.1.0-x64.msi` (built with `scripts\build-msi.ps1`; releases are published on GitHub).
- **Release page:** https://github.com/leosep/DellDjFirmwareInstaller/releases

## Quick start

```powershell
# 1. Build
dotnet build DellDjFirmwareInstaller.sln -c Release

# 2. Publish to dist\ and run the self-test (read-only)
powershell -ExecutionPolicy Bypass -File scripts\publish.ps1

# 3. Open the UI
dist\DellDjFirmwareInstaller\DellDjFirmwareInstaller.exe
#    or simply: Start-Installer.cmd
```

### Flashing the player from the UI (Windows x64)

#### 1. Put the player in recovery mode (`PID_4126`) with Rescue mode

`USB\VID_041E&PID_4126` does **not** appear just by opening the Rescue menu, and it does **not** appear while the USB cable is connected: with the cable connected the player boots its normal firmware in MTP mode (`PID_412F`), and the app correctly refuses to flash. Use this sequence (Dell DJ User's Guide, Rescue mode):

1. Unplug the USB cable and turn the player off (hold **Power** for ~2 s).
2. Enter **Rescue mode**: hold **Play** while pressing the **reset** button (paperclip) at the same time, and keep holding **Play** until the player turns on.
3. Select **Reload Firmware** -> **Yes** (confirm). This clears the firmware and leaves the player waiting for the updater.
4. **Now** connect the USB cable (direct port, no hub). If the player does not turn on by itself, turn it on (hold **Power** for ~2 s).
5. Windows should enumerate `USB\VID_041E&PID_4126` (Code 28 until the WinUSB driver is installed). Confirm with **Refresh detection** or `--detect`.

> **Warning:** `Reload Firmware` clears the firmware. Only choose it when you are ready to flash. If you only need to reformat the disk, use **Format All** -> **Yes** and then **Reboot**; do not choose `Reload Firmware`. Rescue mode also offers **Clean Up** (no data loss) and **Reboot**.

#### 2. Install the driver and flash

1. With the player in recovery mode (`PID_4126`, no driver / Code 28), click **Install WinUSB driver (x64)** and accept UAC. This trusts the bundled test certificate and adds `delldj_recovery_winusb.inf` with `pnputil`. It does not write firmware.
2. Optionally click **Probe WinUSB (read-only)** to confirm the recovery interface answers.
3. Click **Flash official firmware (ERASES PLAYER)** and confirm. **Do not unplug or cancel during the write.**
4. When it finishes, **physically unplug and replug the USB cable** (direct port, no hub). Windows should enumerate the player in MTP mode (`PID_412F`).
5. Click **Verify device via MTP**. A successful flash reports firmware `2.20.07_0.00.11`.
6. To undo the WinUSB driver setup, click **Remove WinUSB driver**.

### Disk replacement and CF/Microdrive mods

- The player's firmware is stored in its **flash** (`FBOOT`, `FRESC` and the main firmware). The internal disk only stores the player's system resources and the media partition. If the player already reports firmware `2.20.07_0.00.11` over MTP, replacing the disk does **not** require reflashing.
- The validated configuration is the **original 20 GB 1.8" HDD**.
- **CF adapter + Seagate ST1 5 GB Microdrive (tested 2026-12-20): not supported.** With this mod the player booted MTP (`PID_412F`) but exposed only 20 MiB (`20,971,520 B`) as `Storage Media`; `Rescue mode -> Format All` reported success and `4749 MB` free, yet MTP still reported 20 MiB after a power cycle; `Rescue mode -> Reload Firmware` never produced `PID_4126` (Windows kept seeing `PID_412F`), so the WinUSB flash could not start. Restoring the original HDD returned the player to ~19.98 GB and `Verify device via MTP` passed.
- If you try a disk mod, do it at your own risk. The app only supports the validated recovery path; it will correctly refuse to flash while the player enumerates as MTP.

## Headless CLI

```powershell
$exe = "dist\DellDjFirmwareInstaller\DellDjFirmwareInstaller.exe"
& $exe --selftest --report selftest-report.txt      # read-only validation (no USB I/O)
& $exe --detect --out devices.txt                    # list VID_041E devices
& $exe --inspect "firmware\official\Dell_DJ_Gen2_v2.20.07.ciff" --out inspection.txt
& $exe --extract "firmware\official\PDJ_A02.exe" "firmware\extracted"
& $exe --probe --out probe.txt                       # read-only WinUSB session
& $exe --verify-mtp --out mtp.txt                    # MTP firmware verification

# DESTRUCTIVE - erases all player content. Requires --confirm-erase:
& $exe --flash --confirm-erase --out flash.txt
```

Exit codes for `--flash`: `0` = firmware written (upload status `00 00`), `2` = confirmation missing or payload gate failed (no USB I/O), `7` = flash failed. `--probe` returns `4` on failure; `--verify-mtp` returns `5` on failure.

## Flash payload gate

The bytes sent to the player are the official CIFF minus its final two zero bytes:

- Full CIFF: `0x205440` (2,118,720 B), SHA-256 `64c16abcadbcbabc97147f44b222231e442023569a461b5a88a67f31f2b44bec`.
- Flash payload: `0x20543E` (2,118,718 B), SHA-256 `2e7c715d9456e60d934fea0ef52e1e57dff9d6bf50dc96deb231ac93678de61d`.

Both are checked before any USB I/O.

## Windows installer (MSI) and icon

- **App icon:** `assets\app.ico` / `assets\app-256.png` (regenerate with `tools\make-icon.ps1`).
- **x64 MSI:** `scripts\build-msi.ps1` publishes the self-contained app and builds `dist\installer\DellDjFirmwareInstaller-1.1.0-x64.msi` with WiX 6. It installs the app with `firmware\official\`, `driver\winusb-x64\`, `driver\ctpdusb2-x86\`, `docs\`, and `README.md`, and creates Start menu/Desktop shortcuts. It is per-machine (UAC) with `MajorUpgrade`.
- The MSI does **not** install any driver automatically; use the app buttons or the scripts in `driver\winusb-x64\`.

```powershell
# Requires: dotnet tool install --global wix  (WiX 6)
powershell -ExecutionPolicy Bypass -File scripts\publish.ps1
powershell -ExecutionPolicy Bypass -File scripts\build-msi.ps1
```

## What the application does

1. **Device:** enumerates present `VID_041E` USB devices and flags recovery (`4126`, `4111`, `4127`) and MTP (`412F`, `4130`).
2. **Firmware:** loads the bundled CIFF or extracts blobs from `PDJ_A02.exe` and validates CIFF structure, sizes and SHA-256.
3. **Environment:** OS/architecture, elevation, Secure Boot, WinUSB driver package/binding, recovery/MTP mode, and the flash payload gate.
4. **WinUSB driver (x64):** elevated install/remove scripts; binds inbox `winusb.sys` to `PID_4126` with interface GUID `{8F2C7C1E-4B6A-4F0D-9C2E-6A1B5D3F7E90}`.
5. **Probe (read-only):** opens a WinUSB recovery session, sends the version query, closes the session. No firmware is sent.
6. **Flash (explicit confirmation only):** sends init + 9 chunks over bulk OUT, reads upload status, then runs the post-flash close/reopen sequence. Followed by physical replug and MTP verification.

## Project structure

```text
C:\Dev\Dell DJ 20gb Gen 2\
├─ DellDjFirmwareInstaller.sln
├─ Start-Installer.cmd
├─ README.md
├─ src\DellDjFirmwareInstaller\        .NET 9 WPF app (net9.0-windows, v1.1.0)
│  ├─ Models\                          DeviceInfo, FirmwareModels
│  └─ Services\                        DeviceDetector, UpdaterBlobExtractor, CiffParser,
│                                      FirmwareLoader, FirmwarePayload, WinUsbRecoveryDevice,
│                                      RecoveryFlasher, RecoveryTransport, MtpVerifier,
│                                      EnvironmentChecks, DriverInstaller, CliRunner, ...
├─ firmware\official\                  R107735.EXE, PDJ_A02.exe, Dell_DJ_Gen2_v2.20.07.ciff
├─ driver\winusb-x64\                  x64 WinUSB recovery driver package + scripts
├─ driver\ctpdusb2-x86\                Official legacy x86 recovery driver
├─ tools\                              extract_firmware.py, make-icon.ps1
├─ scripts\                            publish.ps1, build-msi.ps1
├─ assets\                             app.ico, app-256.png
├─ installer\                          Product.wxs (WiX 6, x64 MSI)
├─ dist\                               generated, not versioned
├─ docs\                               STATUS, RECOVERY_PROTOCOL, FIRMWARE,
│                                      DRIVER_AND_EXECUTION, TESTS, ROLLBACK
└─ driver-src\                         previous analysis material (not part of product)
```

## Warning

Do not disconnect the player during a firmware write. Do not reflash blindly after a completed upload: physically unplug/replug and verify over MTP. Do not try to load the x86 `ctpdusb2.sys` on Windows x64. Read `docs\ROLLBACK.md` before reflashing.
