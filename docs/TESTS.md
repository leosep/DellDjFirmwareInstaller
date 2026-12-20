# Tests performed

Work date: 2026-12-19. Application version: 1.1.0.

## 1. Build and publish

```powershell
dotnet build DellDjFirmwareInstaller.sln -c Release --nologo
powershell -ExecutionPolicy Bypass -File scripts\publish.ps1
```

Result: **Build succeeded. 0 Warning(s), 0 Error(s)** with .NET SDK 9.0.302 (`net9.0-windows`). `publish.ps1` publishes `dist\DellDjFirmwareInstaller\` (framework-dependent, win-x64, includes `MediaDevices.dll`) and runs the self-test.

MSI scripts `installer\Product.wxs` and `scripts\build-msi.ps1` were updated for v1.1.0 (stages `driver\winusb-x64\` in addition to the legacy x86 driver, output `dist\installer\DellDjFirmwareInstaller-1.1.0-x64.msi`). The v1.0.0 MSI described in earlier releases was built and validated with `wix msi validate` and an administrative extraction. The v1.1.0 MSI was **not rebuilt in this environment** because the global WiX tool is not installed here; run `dotnet tool install --global wix` then `scripts\build-msi.ps1`.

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

## 4. Headless verification commands after the flash

```powershell
dist\DellDjFirmwareInstaller\DellDjFirmwareInstaller.exe --verify-mtp --out mtp.txt
dist\DellDjFirmwareInstaller\DellDjFirmwareInstaller.exe --probe --out probe.txt
dist\DellDjFirmwareInstaller\DellDjFirmwareInstaller.exe --flash --out flash-deny.txt
```

| Command | Exit code | Result |
|---|---:|---|
| `--verify-mtp` | **0** | `VERIFIED: Dell DJ in MTP mode reports firmware 2.20.07_0.00.11`, model `Dell DJ`, storage 19,982,475,264 B. |
| `--probe` | 4 | Expected in the current MTP state: `WinUSB recovery interfaces found: 0`. Sends no firmware. |
| `--flash` (without `--confirm-erase`) | **2** | Prints the warning, performs **no USB I/O**, and requires `--confirm-erase`. |

`--flash --confirm-erase` was **not** run in this session: the reference player is already flashed and in MTP mode. The flash sequence itself was validated on hardware in section 3.

## 5. UI changes in v1.1.0

The WPF UI was updated to expose:

- **Probe WinUSB (read-only)**, replacing the x86 `RecoveryTransport` probe.
- **Install WinUSB driver (x64)** and **Remove WinUSB driver** (elevated scripts via UAC).
- **Flash official firmware (ERASES PLAYER)** with a destructive confirmation dialog, progress bar, and no cancellation.
- **Verify device via MTP** and updated readiness checks.

The UI was compiled (0 errors, 0 warnings). Interactive button/UAC flows were not clicked through in this automated session; the underlying functions were validated through the headless commands above and the hardware flash.

## 6. Tests NOT performed in this session

- The v1.1.0 MSI build/install (`wix` not installed in this environment) and Start menu/Desktop shortcuts.
- `--flash --confirm-erase` again from the CLI (the player is already flashed; the sequence was validated in section 3).
- Reinstalling/removing the WinUSB driver from the UI in this session (the package and binding were used during the hardware validation on 2026-12-19).
- The 32-bit Windows VM path with the official updater and `ctpdusb2.inf`.
- Decryption of the `PACK` block (not required for the validated flash flow).
