# Tests performed

Work date: 2026-12-19. Application version: 1.1.0.

## 1. Build and publish

```powershell
dotnet build DellDjFirmwareInstaller.sln -c Release --nologo
powershell -ExecutionPolicy Bypass -File scripts\publish.ps1
```

Result: **Build succeeded. 0 Warning(s), 0 Error(s)** with .NET SDK 9.0.302 (`net9.0-windows`). `publish.ps1` publishes `dist\DellDjFirmwareInstaller\` (framework-dependent, win-x64, includes `MediaDevices.dll`) and runs the self-test (exit code 0).

MSI scripts `installer\Product.wxs` and `scripts\build-msi.ps1` were updated for v1.1.0. With WiX Toolset **6.0.2** (`%USERPROFILE%\.dotnet\tools\wix.exe`), `scripts\build-msi.ps1` built `dist\installer\DellDjFirmwareInstaller-1.1.0-x64.msi` (57.38 MB, self-contained single-file app with firmware, drivers, docs and README). Checks performed on the generated MSI:

| Check | Result |
|---|---|
| `wix msi validate` on `DellDjFirmwareInstaller-1.1.0-x64.msi` | exit code **0** |
| Administrative extraction (`msiexec /a ... TARGETDIR=...`) | exit code **0**, 23 files staged (app, `firmware\official\`, `driver\winusb-x64\`, `driver\ctpdusb2-x86\`, `docs\`, `README.md`, `ROLLBACK.txt`) |
| Extracted single-file app `--selftest --report ...` from the extracted folder | exit code **0**, `SELF-TEST RESULT: OK`, workspace root resolves to the extracted folder |
| Extracted single-file app `--verify-mtp` | exit code **0**, firmware `2.20.07_0.00.11` |
| Extracted single-file app GUI smoke test | window opens, detects MTP mode, bundled CIFF validates |

## 2. Headless self-test (`--selftest`)

```powershell
dist\DellDjFirmwareInstaller\DellDjFirmwareInstaller.exe --selftest --report selftest-report.txt
```

Result: **exit code 0**, `SELF-TEST RESULT: OK (no firmware/extraction/payload/package failures)`. The self-test is read-only and does not open or write the USB device.

Checks included:

| Test | Result |
|---|---|
| Environment: Windows 10 x64 build 26300, not elevated, Secure Boot disabled | OK |
| WinUSB recovery driver package `driver\winusb-x64\` (INF, CAT, certificates, install/remove scripts) | OK, 6 files present |
| Flash payload gate (`0x20543E`, SHA-256 `2e7c715d...78de61d`) | OK |
| Device detection | MTP mode `USB\VID_041E&PID_412F\0101255148039095`, service `WUDFWpdMtp`, OK |
| Bundled CIFF validation | OK, 10 entries, SHA-256 `64c16abc...b44bec` |
| Extraction of 5 blobs from `PDJ_A02.exe` and SHA-256 comparison with bundled CIFF | OK, identical |
| Flash sequence hardware-validation record | OK (see section 3) |
| Writing to the player from the self-test | **Not performed** (by design) |

## 3. Live hardware validation of the flash sequence (2026-12-19)

The reference Dell DJ 20 GB Gen 2 was flashed from recovery mode (`USB\VID_041E&PID_4126`, Code 28) over WinUSB with the official v2.20.07 payload:

- Payload: CIFF minus final two zero bytes, 2,118,718 B (`0x20543E`), SHA-256 `2e7c715d9456e60d934fea0ef52e1e57dff9d6bf50dc96deb231ac93678de61d`.
- 9 chunks sent (`8 x 0x40000` + remainder) over bulk OUT.
- Upload status read: **`00 00`**.
- Post-flash command status: **`00 02`** (non-zero, expected on this unit).
- Final close control timed out with error `1460` (expected); the player stopped answering over WinUSB.
- After a **physical unplug/replug**, the player enumerated as `USB\VID_041E&PID_412F`, class WPD, service `WUDFWpdMtp`, name "My Jukebox".
- MTP reported firmware **`2.20.07_0.00.11`**, model `Dell DJ`, serial `0101255148039095A614243448039095`, storage `Storage Media` capacity 19,982,475,264 B.

## 4. Headless CLI QA

All headless commands were exercised against the published build (read-only; no destructive flash):

| Command | Exit code | Result |
|---|---:|---|
| `--selftest --report selftest-report.txt` | **0** | `SELF-TEST RESULT: OK` |
| `--detect --out devices.txt` | **0** | Environment and device list; `[OK] Official firmware validated: CIFF container loaded and structurally verified.` |
| `--inspect <valid CIFF> --out inspection.txt` | **0** | `STRUCTURAL VALIDATION: OK` |
| `--inspect README.md --out ...` | **2** | Clean `INSPECTION FAILED: ...` message, no stack trace |
| `--inspect <missing file>` | **2** | Clean `INSPECTION FAILED: ...` message |
| `--extract PDJ_A02.exe <folder>` | **0** | 5 blobs + `index.json`; extracted CIFF SHA-256 matches the bundled CIFF |
| `--help` / `--HELP` | **0** | Prints help; does **not** overwrite `selftest-report.txt` |
| `--probe --out probe.txt` | **4** | Expected in MTP mode: 0 WinUSB recovery interfaces; no firmware sent |
| `--verify-mtp --out mtp.txt` | **0** | `VERIFIED: Dell DJ in MTP mode reports firmware 2.20.07_0.00.11`, storage 19,982,475,264 B |
| `--flash --out flash-deny.txt` | **2** | English warning, performs **no USB I/O**, requires `--confirm-erase` |

CLI QA fixes:
- `--help` (and any error path without an explicit `--report`/`--out`) no longer overwrites the default `selftest-report.txt`.
- `--inspect` on an invalid or missing file now returns exit code **2** with a clean message instead of an unhandled exception dump (exit 1).
- CLI flags/options are matched case-insensitively (`--HELP`, `--INSPECT`, `--EXTRACT`, etc.).
- `--detect` now loads the bundled firmware to evaluate the environment check instead of always reporting it as failed.
- Removed leftover Spanish/bilingual strings from the English CLI flash warning and post-flash message.

`--flash --confirm-erase` was **not** run in this session: the reference player is already flashed and in MTP mode. The flash sequence itself was validated on hardware in section 3.

## 5. UI QA (interactive WPF automation)

The published WPF UI was launched on the 1920x1080 (125% DPI) desktop and exercised through UI Automation with dialog capture (no UAC elevation and no flashing):

- **Startup:** window title, elevation badge (`Not elevated`), device detected in MTP mode (`My Jukebox | VID_041E&PID_412F | OK`, detail shows `WUDFWpdMtp`), 10 firmware entries, environment checks, bundled firmware loaded and validated, `Probe WinUSB (read-only)` disabled without a recovery interface, `Flash` enabled when the payload gate is valid.
- **Refresh detection / Load bundled firmware:** update the log and keep the firmware and environment checks valid.
- **Verify readiness:** dialog reports payload gate OK, WinUSB package present, firmware CIFF valid (10 entries), no technical blockers; status text becomes `Readiness complete.`
- **Verify device via MTP:** while running, all action buttons are disabled (verified Flash, Refresh, Browse disabled); result dialog reports `VERIFIED: Dell DJ in MTP mode reports firmware 2.20.07_0.00.11 (expected 2.20.07_0.00.11)`, model, serial and storage; status text and log updated; buttons re-enabled afterwards.
- **Destructive/privileged confirmations:** `Flash official firmware (ERASES PLAYER)`, `Install WinUSB driver (x64)`, `Remove WinUSB driver` and `Official Dell updater (32-bit Windows)` each show the expected confirmation text; clicking **No** performs no action and logs nothing.
- **Browse updater:** Cancel closes the dialog and re-enables the button. Selecting an invalid `.exe` shows the `Firmware not found` warning with hint and keeps the previous firmware. Selecting `PDJ_A02.exe` extracts the CIFF blob, validates 10 entries, updates the summary and log, and refreshes environment checks.
- **Open documentation:** opens the `docs` folder in File Explorer.

UI QA fixes:
- **Window off the working area:** at 125% DPI the 1180x840 DIP window rendered as 1475x1050 px at `X=223, Y=-15` on a 1920x1080 desktop, putting the title bar off-screen and the bottom under the taskbar (worse on smaller laptops). Fixed in `MainWindow` with `FitToWorkArea()`: default 1180x800, MinWidth 900 / MinHeight 560, clamped and centered inside `SystemParameters.WorkArea`. Re-verified bounds `X=223, Y=15, 1475x990`, fully inside the 1920x1020 working area.
- **Concurrent actions while busy:** Probe, MTP verification and updater browsing only disabled a single button, leaving Flash/Refresh/driver actions clickable during I/O. `SetBusy` now disables all action buttons while a task runs and restores them in `finally`; verified during MTP verification.
- **Stale environment checks after Browse updater:** loading a valid CIFF via Browse did not refresh the environment checks. It now calls `RunChecks()` after the operation.

## 6. UI changes in v1.1.0

The WPF UI exposes:

- **Probe WinUSB (read-only)**, replacing the x86 `RecoveryTransport` probe.
- **Install WinUSB driver (x64)** and **Remove WinUSB driver** (elevated scripts via UAC).
- **Flash official firmware (ERASES PLAYER)** with a destructive confirmation dialog, progress bar, and no cancellation.
- **Verify device via MTP** and updated readiness checks.

## 7. Tests NOT performed in this session

- `--flash --confirm-erase` again from the CLI/UI (the player is already flashed in MTP mode; the sequence was validated in section 3). Confirmation dialogs were tested with **No**.
- Accepting UAC to reinstall/remove the WinUSB driver from the UI (would modify the local machine). The scripts parse with 0 errors, `install-winusb.ps1` fails cleanly when run non-elevated, and the package/binding were used during the hardware validation on 2026-12-19.
- `Probe WinUSB (read-only)` positive path (requires recovery mode `PID_4126` with WinUSB bound; the player is currently in MTP mode).
- The 32-bit Windows VM path with the official updater and `ctpdusb2.inf`.
- Decryption of the `PACK` block (not required for the validated flash flow).

## 8. Disk replacement / CF mod diagnostic (2026-12-20)

Diagnostic performed on the reference Dell DJ Gen 2 (serial `0101255148039095A614243448039095`, firmware `2.20.07_0.00.11`) while testing a **CF adapter + Seagate ST1 5 GB Microdrive** (CompactFlash Type II, real 5 GB) in place of the original 20 GB HDD. Read-only from the app's point of view; no firmware was written.

| Step | Result |
|---|---|
| Original 20 GB HDD, MTP `PID_412F` | `--verify-mtp` OK; `Storage Media` capacity `19,982,475,264 B` |
| CF adapter + ST1 5 GB, MTP `PID_412F` | `--verify-mtp` OK for firmware, but `Storage Media` capacity `20,971,520 B` (20 MiB), free `20,971,520 B`; Windows Explorer showed a single empty `Storage Media` |
| `Rescue mode -> Format All -> Yes` | Player reported success and `4749 MB` free |
| Power cycle + reconnect | MTP still reported `20,971,520 B` |
| `Rescue mode -> Reload Firmware -> Yes` (cable disconnected first, then connected; also tried powering on after connecting) | Windows never enumerated `PID_4126`; `--detect` kept showing `PID_412F` (MTP). Flash could not be started because there was no recovery device |
| Original 20 GB HDD restored | `--verify-mtp` OK, firmware `2.20.07_0.00.11`; storage query warned `resource is in use` (`0x800700AA`) while music was being copied, which is expected while the player is busy |

Conclusions:

- The app behaved correctly throughout: it reported MTP when the player was in MTP and refused to flash without `PID_4126`.
- The CF/Microdrive mod is not supported: the player did not mount the Microdrive's media partition over MTP (20 MiB instead of ~5 GB) and did not enter the updater mode after `Reload Firmware`, so the WinUSB flash path could not be used.
- The firmware lives in the player's flash; the disk stores system resources and the media partition. Restoring the original HDD needed no reflash.
- Recovery-mode entry (`Rescue mode -> Reload Firmware -> Yes`, then connect USB) is now documented in `README.md`, `docs/STATUS.md` and `docs/DRIVER_AND_EXECUTION.md`.
