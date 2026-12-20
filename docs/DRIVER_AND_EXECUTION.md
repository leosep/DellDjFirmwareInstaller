# Driver and execution (Windows x64 and 32-bit fallback)

## 1. The x86 / x64 problem

| Component | Architecture | Use | Covers `PID_4126`? |
|---|---|---|---|
| `ctpdusb2.sys` (v1.02.03.00, 2004) | **x86 (32-bit)** | Recovery (`ctpdusb2.inf`, service `Jukebox`) | **Yes**: `PID_4111`, `4126`, `4127`, but **cannot load on Windows x64** |
| `delldj_recovery_winusb.inf` + inbox `winusb.sys` | **x64 / x86** | Recovery over WinUSB (this app, this repository) | **Yes**: binds `USB\VID_041E&PID_4126` |
| `ctpdusbx.sys` (27,264 B, "Jukebox 3 Drivers") | x64 | Normal mode | **No**: its INF does not list `PID_4126` |
| `ctpdusb.sys` | x86 | Normal mode | No |
| `ctmtp.inf` (blob `blob_5cccc0.bin`) | - | MTP after the firmware (`PID_412F` / `PID_4130`) | Not applicable in recovery |

On this Windows x64 machine the recovery driver installed by the official package (`ctpdusb2.sys`) cannot load, leaving the player with Code 28. The x64 solution in this repository is the **WinUSB recovery driver package** in `driver\winusb-x64\`.

## 2. x64 path (validated on hardware 2026-12-19)

### Driver package

`driver\winusb-x64\` contains:

- `delldj_recovery_winusb.inf` - binds the Microsoft-signed inbox `winusb.sys` to `USB\VID_041E&PID_4126` and exposes interface GUID `{8F2C7C1E-4B6A-4F0D-9C2E-6A1B5D3F7E90}`.
- `delldj_recovery_winusb.cat` / `.cdf` - catalog signed with the bundled disposable test certificate.
- `delldj_recovery_testroot.cer` / `delldj_recovery_signer.cer` - test root and signer certificates.
- `install-winusb.ps1` - elevated: imports the certificates into `LocalMachine\Root` and `LocalMachine\TrustedPublisher`, then `pnputil /add-driver delldj_recovery_winusb.inf /install`. It does not write firmware.
- `remove-winusb.ps1` - elevated rollback: removes the driver package and certificates.

### Entering recovery mode (Rescue mode)

`USB\VID_041E&PID_4126` is not exposed by the Rescue menu itself, and it is not exposed while the USB cable is connected (the player boots normal firmware and enumerates as MTP `PID_412F`). To reach `PID_4126`:

1. Unplug USB and turn the player off (hold **Power** ~2 s).
2. Enter **Rescue mode**: hold **Play** while pressing **reset** (paperclip) at the same time, and keep holding **Play** until the player turns on.
3. Select **Reload Firmware** -> **Yes**. This clears the firmware and leaves the player waiting for the updater.
4. Connect the USB cable (direct port, no hub); turn the player on if it does not turn on by itself.
5. Windows should now enumerate `USB\VID_041E&PID_4126` (Code 28 before the WinUSB driver is installed).

`Reload Firmware` clears the firmware: use it only when you are about to flash. To only reformat the disk, use **Format All** -> **Yes** and **Reboot** instead.

### Flashing steps

1. Put the player in **recovery mode** (`USB\VID_041E&PID_4126`, Code 28) as described above.
2. In the app click **Install WinUSB driver (x64)** (UAC) - or run `install-winusb.ps1` elevated. The device should bind `winusb.sys` and expose the interface GUID.
3. Optionally click **Probe WinUSB (read-only)** or run `--probe`. This opens a session, sends the version query, and closes the session. It sends no firmware.
4. Click **Flash official firmware (ERASES PLAYER)** and confirm (CLI: `--flash --confirm-erase`). Requirements:
   - Player in recovery mode with WinUSB bound and direct USB port (no hub).
   - Charged battery / stable USB power.
   - **All player content will be erased.** Back up first if still accessible.
   - Do not unplug, sleep the machine, or cancel during the write. There is no cancellation.
5. When the upload finishes (upload status `00 00`), **physically unplug and replug the USB cable** (direct port, no hub). The post-flash command normally returns `00 02` and the final close may time out; both are expected - **do not reflash**. After the replug the player enumerates in MTP mode (`USB\VID_041E&PID_412F`, WPD, service `WUDFWpdMtp`).
6. Click **Verify device via MTP** or run `--verify-mtp`. A successful flash reports firmware **`2.20.07_0.00.11`**, model, serial and storage.

### Flash sequence summary

All frames are bulk OUT: a 31-byte header (`"USBC"` + big-endian payload length + padding) followed by the raw payload. Bulk IN responses are raw bytes. Session open/close use vendor control requests `0x20/0xfd` and `0x20/0xfe`.

1. Open session (`0x20/0xfd`).
2. Version query `00 08 00 01 01 00 00 02 01 14 00 00` -> status `00 00`.
3. Init upload `00 0b 00 01 00 01` + BE32(total length).
4. 9 chunks (`8 x 0x40000` + remainder; payload length `0x20543E`), no reads between chunks.
5. One 2-byte upload status read -> `00 00`.
6. Close session, reopen WinUSB, open session again.
7. Post-flash `00 07 00 01 00 04 00 12 00 00 00 00` -> 2-byte status (observed `00 02` on the reference unit).
8. Final close (`0x20/0xfe`); observed timeout error 1460 is expected. The firmware is committed and boots after a physical replug.

Safety rules in the code: handles use `FILE_FLAG_OVERLAPPED`; pending bulk reads/writes are never cancelled, aborted or reset during the flow (on timeout they are left pending and the device object is poisoned); control transfers may cancel on timeout except the final post-flash close. Any non-zero post-flash status or timeout is reported as "physically unplug/replug and verify via MTP", never as "reflash".

## 3. 32-bit fallback: official updater in a 32-bit VM

The official updater remains available as a fallback if you prefer not to use the WinUSB flow.

1. Install VirtualBox (with the **Extension Pack**) or VMware Workstation. Create a **32-bit** VM (Windows XP SP3 x86 or Windows 7 SP1 x86 are the most compatible with 2004-2005 software).
2. Set the VM USB controller to **USB 2.0 (EHCI)**; avoid USB 3.x for this device.
3. Attach the player to the VM via a USB filter or the VM's USB menu.
4. Copy into the VM: `driver\ctpdusb2-x86\` (`ctpdusb2.inf`, `.sys`, `.cat`, `.uns`) and `firmware\official\R107735.EXE` (or `PDJ_A02.exe`).
5. Take a **snapshot** before installing anything.
6. With the player on Code 28 in the VM:
   - **Option A:** copy the app into the VM and install the x86 driver manually or via elevated `pnputil /add-driver ctpdusb2.inf /install`.
   - **Option B:** right-click the device > Update driver > Browse my computer > point to `driver\ctpdusb2-x86\`.
7. Verify the `Jukebox` service (`ctpdusb2`) is bound and the device has no warning icon.
8. Close Explorer, Windows Media Player and other software that may open the player. Run `R107735.EXE` (or `PDJ_A02.exe`) **as administrator** and follow the on-screen instructions. Do not disconnect or cancel.
9. When finished the player should switch to MTP mode (`VID_041E&PID_412F` / `PID_4130`), usually with the Windows built-in MTP driver.
10. Release the USB device from the VM to the host and verify with `--verify-mtp` or the app. **The firmware erases the player's content.**

## 4. Useful app commands

```powershell
$exe = "dist\DellDjFirmwareInstaller\DellDjFirmwareInstaller.exe"
& $exe --selftest --report selftest-report.txt   # read-only validation, no USB I/O
& $exe --detect --out devices.txt
& $exe --probe --out probe.txt                   # read-only WinUSB session
& $exe --verify-mtp --out mtp.txt                # MTP firmware/model/serial/storage
& $exe --flash --confirm-erase --out flash.txt   # DESTRUCTIVE: writes official firmware
```

The GUI exposes the same operations via buttons with explicit confirmation dialogs.

## 5. Rejected alternatives

- **Installing `ctpdusb2.inf` on Windows x64:** Windows x64 cannot load the x86 kernel driver.
- **Forcing `ctpdusbx.sys` for `PID_4126`:** its INF does not cover it and it is a normal-mode driver.
- **Running `PDJ_A02.exe` alone on x64 without a VM:** it starts but cannot communicate with the player without the x86 driver.
- **Using `testsigning` / a custom kernel driver:** not needed; the WinUSB package uses the inbox Microsoft `winusb.sys` with a signed catalog.
- **CF adapter + Seagate ST1 5 GB Microdrive disk mod (tested 2026-12-20):** the player stayed in MTP (`PID_412F`) exposing only 20 MiB (`20,971,520 B`) even after `Rescue mode -> Format All` reported success (`4749 MB` free), and `Reload Firmware` never produced `PID_4126`, so the WinUSB flash could not start. The firmware lives in flash and the disk only holds system resources and media; the original 20 GB HDD works. See `TESTS.md` section 8.
