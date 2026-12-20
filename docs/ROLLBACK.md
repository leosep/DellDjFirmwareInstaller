# Precautions and rollback

## Starting state

The player is in **recovery mode** (`USB\VID_041E&PID_4126`), has no driver (Code 28), and **has not been flashed** by this app. The official firmware and documentation are preserved in the project.

## Before flashing (in the 32-bit VM)

1. **VM snapshot** before installing the driver or running the updater.
2. **Charged battery** and/or stable USB power; do not use an underpowered hub.
3. **Back up** your music if the player is still accessible. Firmware v2.20.07 **erases the content**.
4. Close Explorer, WMP, Musicmatch, and any app that could open the device.
5. Do not run the updater on Windows x64: there is no recovery driver and it cannot communicate.
6. Do not interrupt the process, do not disconnect the cable, do not shut down the VM, and do not cancel the updater during the write.

## If the process fails or is interrupted

- **Do not panic and do not repeat blindly.** Recovery mode (`PID_4126`) is precisely the player's safety net: if the write does not finish, the player will normally stay in or return to recovery mode.
- Unplug and replug the USB device inside the VM, verify that it reappears as `Dell DJ` with `PID_4126`, and run the **same official updater** again on 32-bit Windows.
- If the VM hung, restore it from the snapshot, reconnect the USB device, and try again.
- If the device appears with a PID other than `4126`/`4130`, **stop** and record: hardware ID, PID, revision, Device Manager problem code, and a USB capture if possible. Do not try third-party utilities blindly.

## After a successful flash

- It should appear as `VID_041E&PID_4130` (MTP/PlaysForSure) in the VM.
- Release the USB device from the VM so the host sees it. On Windows 10 x64 it usually works with the built-in MTP driver; if not, `ctmtp.inf` can be extracted from the updater (blob `blob_5cccc0.bin`) or you can install the matching Dell software.
- Verify the firmware version from Dell software or on the player itself.

## If the player ends up in an unusual state

- The recovery firmware cannot be rebuilt from the current files if the bootloader were damaged; that is why you **must not flash with unverified sequences**.
- To move forward with the app on x64, a signed x64 driver and a sequence validated with a USB capture would be needed (see `DRIVER_AND_EXECUTION.md`). In the meantime, the only known safe path is the official updater on 32-bit Windows.
- Always keep `firmware\official\R107735.EXE`, `PDJ_A02.exe`, `Dell_DJ_Gen2_v2.20.07.ciff`, and `driver\ctpdusb2-x86\`; they are the recovery materials.

## Rollback of this app

The app does not write firmware and does not modify drivers on Windows x64. If you want to undo changes:

- **VM:** restore the previous snapshot.
- **Driver on 32-bit Windows:** Device Manager > uninstall `Dell DJ` with "Delete the driver software for this device" checked, or `pnputil /delete-driver ctpdusb2.inf /uninstall`.
- **Project files:** all live under `C:\Dev\Dell DJ 20gb Gen 2\`; nothing outside was touched except the temporary downloads/extractions from the analysis session.
