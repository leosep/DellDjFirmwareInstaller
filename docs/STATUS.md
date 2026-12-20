# Project status

Work date: 2026-12-19. Application version: **1.1.0**.

## 1. Player status (reference unit)

| Item | Value |
|---|---|
| Name | Dell DJ (Gen 2, 20 GB) |
| Recovery device ID | `USB\VID_041E&PID_4126\0101255148039095` (`REV_0100`) |
| State before flash | Recovery mode (`PID_4126`), no driver bound (Code 28) |
| Flash performed | **Yes** - live WinUSB flash on 2026-12-19 (official v2.20.07 firmware) |
| State after flash | **MTP / PlaysForSure**, `USB\VID_041E&PID_412F`, class WPD, service `WUDFWpdMtp` |
| Firmware reported over MTP | **`2.20.07_0.00.11`** |
| Player content | **Erased** by the firmware update (expected) |

## 2. What is done and verified

- [x] Official firmware preserved: `firmware\official\R107735.EXE` (v2.20.07 A02), `PDJ_A02.exe`, and the extracted CIFF `Dell_DJ_Gen2_v2.20.07.ciff` (2,118,720 B, SHA-256 `64c16abc...b44bec`).
- [x] Blob extraction (XOR + zlib) and CIFF structural validation implemented in C# and Python.
- [x] Complete recovery protocol documented and implemented on x64 through **WinUSB**.
- [x] x64 WinUSB recovery driver package in `driver\winusb-x64\`: `delldj_recovery_winusb.inf` binds the Microsoft-signed inbox `winusb.sys` to `USB\VID_041E&PID_4126`, exposing interface GUID `{8F2C7C1E-4B6A-4F0D-9C2E-6A1B5D3F7E90}`. The catalog is signed with a bundled disposable test root/signer certificate; the install script trusts them in `LocalMachine\Root` and `LocalMachine\TrustedPublisher`. No `testsigning` is required.
- [x] Flash payload hard gate: the bytes sent over WinUSB are the official CIFF **minus its final two zero bytes**: length `0x20543E` (2,118,718 B), SHA-256 `2e7c715d9456e60d934fea0ef52e1e57dff9d6bf50dc96deb231ac93678de61d`. Both the full CIFF and the payload are pinned by length and SHA-256 before any USB I/O.
- [x] **Flash sequence validated on live hardware (2026-12-19):** 9 chunks sent (8 x `0x40000` + remainder), upload status `00 00`, post-flash command returned `00 02`, final close timed out as expected, and after a **physical unplug/replug** the player booted MTP mode and reported firmware `2.20.07_0.00.11`.
- [x] Independent post-flash verification over **MTP** (`MediaDevices`, `MtpVerifier`): firmware version, model, manufacturer, serial and storage.
- [x] .NET 9 WPF application v1.1.0: WinUSB driver install/remove, read-only WinUSB probe, confirmed destructive flash with progress, and MTP verification. Headless CLI equivalents (`--probe`, `--verify-mtp`, `--flash --confirm-erase`).
- [x] App icon, Windows x64 MSI installer scripts and documentation updated for v1.1.0.

## 3. Important caveats

1. **Flashing erases all player content** and cannot be undone. The UI requires explicit confirmation and the CLI requires `--confirm-erase`.
2. **Do not cancel or abort** during the flash; there is no cancellation by design. On timeout, pending bulk operations are left pending rather than cancelled/aborted.
3. **After flashing, physically unplug/replug the player** (direct port, no hub). Do not reflash because the post-flash status is non-zero (`00 02` is expected on the reference unit) or the final close times out.
4. **Only the validated payload is accepted.** Any other firmware/CIFF fails the hard gate before USB I/O.
5. **No automatic flashing on startup.** The flash is only triggered by the explicit button confirmation or `--flash --confirm-erase`.
6. The legacy x86 driver `ctpdusb2.sys` remains bundled for the official `PDJ_A02.exe` on 32-bit Windows / 32-bit VM as an alternative path. Windows x64 cannot load it.
7. The packed `PACK` block has not been decrypted; the flash writes the official CIFF payload as a whole, so decrypting it is not required.
8. **Entering recovery mode:** `PID_4126` requires **Rescue mode** (`Play` + `reset`) -> **Reload Firmware** -> **Yes**, then connect USB (turn the player on if needed). The Rescue menu alone, or connecting USB before `Reload Firmware`, enumerates as MTP (`PID_412F`) and the app correctly refuses to flash.
9. **Disk replacement / CF mods:** validated only on the original 20 GB HDD. A CF adapter + Seagate ST1 5 GB Microdrive (tested 2026-12-20) left the player in MTP with a 20 MiB `Storage Media` (`20,971,520 B`); `Format All` reported success (`4749 MB` free) but MTP stayed at 20 MiB after a power cycle, and `Reload Firmware` never produced `PID_4126`. Restoring the original HDD returned ~19.98 GB. The firmware lives in flash; the disk only stores system resources and the media partition.

## 4. Key files

- `firmware\official\Dell_DJ_Gen2_v2.20.07.ciff` - validated official firmware.
- `firmware\official\PDJ_A02.exe` - official 32-bit updater (fallback on 32-bit Windows).
- `driver\winusb-x64\` - x64 WinUSB recovery driver package and install/remove scripts.
- `driver\ctpdusb2-x86\` - legacy x86 recovery driver for the official updater.
- `docs\RECOVERY_PROTOCOL.md` - protocol details including the validated WinUSB sequence.
- `docs\FIRMWARE.md` - extraction and CIFF format.
- `docs\DRIVER_AND_EXECUTION.md` - x64 WinUSB flow and 32-bit VM alternative.
- `docs\TESTS.md` - tests and hardware validation results.
- `docs\ROLLBACK.md` - precautions, recovery and rollback.
