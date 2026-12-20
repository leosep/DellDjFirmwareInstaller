# Precautions and rollback

## Reference player state (2026-12-19)

The reference Dell DJ 20 GB Gen 2 was flashed on 2026-12-19 from recovery mode (`USB\VID_041E&PID_4126`, no driver / Code 28) over WinUSB. After a physical unplug/replug it booted **MTP mode** (`USB\VID_041E&PID_412F`, class WPD, service `WUDFWpdMtp`) and reports firmware **`2.20.07_0.00.11`**. The firmware update **erases all content** on the player.

## Before flashing any player

1. **Back up** your music if the player is still accessible. Firmware v2.20.07 **erases the content**.
2. **Charged battery** and stable USB power; use a direct USB port, not an underpowered hub.
3. Close Explorer, Windows Media Player, Musicmatch, and any other app that could open the player.
4. Put the player in recovery mode (`PID_4126`) with **Rescue mode -> Reload Firmware -> Yes**, then connect USB (see `README.md`; the Rescue menu alone or USB connected early enumerates as MTP `PID_412F`). Install the x64 WinUSB recovery driver with the player in recovery mode (`Install WinUSB driver (x64)` or `install-winusb.ps1` elevated). The app's payload gate must show **OK** (`0x20543E`, SHA-256 `2e7c715d...78de61d`).
5. Do **not** disconnect the cable, do not unplug the player, do not let the PC sleep, and do not cancel during the write. There is no cancellation.
6. Do not use the official `PDJ_A02.exe` updater on Windows x64 expecting it to work - its x86 recovery driver cannot load.

## After the upload finishes

- **Physically unplug and replug the USB cable** (direct port, no hub) and wait for Windows to enumerate the player in MTP mode (`PID_412F`, or `PID_4130` on some units).
- Do **not** reflash because the post-flash status is `00 02` or the final close timed out; both are expected on the reference unit.
- Verify with **Verify device via MTP** (`--verify-mtp`). Success requires firmware prefix `2.20.07` (reference: `2.20.07_0.00.11`).

## If the process fails or is interrupted

- **Do not panic and do not repeat blindly.** Recovery mode (`PID_4126`) is the player's safety net: if the write does not finish, the player will normally stay in or return to recovery mode.
- Unplug and replug the player, run **Refresh detection** / `--detect`, and check the device mode and driver state. If it is back in recovery mode with WinUSB bound, you may probe read-only (`--probe`) before deciding whether to retry the flash.
- If the player appears with a PID other than `4126`, `412F` or `4130`, **stop** and record: hardware ID, PID, revision, Device Manager problem code, and the log in `%LOCALAPPDATA%\DellDjFirmwareInstaller\logs\`. Do not try third-party utilities blindly.
- A partial upload may leave the player in recovery/DFU mode; in that case the validated flash can be retried from recovery mode once the device state is understood.
- Fallback path: a **32-bit Windows VM** with the official x86 driver `ctpdusb2-x86` and `R107735.EXE` / `PDJ_A02.exe` (see `DRIVER_AND_EXECUTION.md`).

## Rollback of driver and app

- **WinUSB driver:** click **Remove WinUSB driver** in the app (runs `driver\winusb-x64\remove-winusb.ps1` elevated) or run the script elevated. It removes `delldj_recovery_winusb.inf` and the bundled test certificates. It does not touch the player's firmware.
- **MSI:** uninstall "Dell DJ Gen 2 Firmware Installer" from Apps & features.
- **Firmware:** there is no downgrade provided by this project; only the validated official v2.20.07 payload is accepted. Do not flash a different image.
- **Disk mods:** the validated configuration is the original 20 GB 1.8" HDD. A CF adapter + Seagate ST1 5 GB Microdrive was tested on 2026-12-20 and is not supported: the player stayed in MTP with a 20 MiB storage and never produced `PID_4126`, so it could not be flashed. The firmware lives in flash; the disk only stores system resources and the media partition, so restoring the original HDD needs no reflash.
- **Not touched:** `driver\ctpdusb2-x86\` and `firmware\official\` remain the preserved official recovery materials.

## If the player ends up in an unusual state

The recovery firmware cannot be rebuilt from the current files if the bootloader were damaged; that is why the app enforces the hard payload gate and explicit confirmation. Always keep `firmware\official\R107735.EXE`, `PDJ_A02.exe`, `Dell_DJ_Gen2_v2.20.07.ciff`, `driver\ctpdusb2-x86\` and `driver\winusb-x64\`.
