# Project status

Work date: 2026-12-19.

## 1. Player status

| Item | Value |
|---|---|
| Name | Dell DJ (Gen 2, 20 GB) |
| Device ID | `USB\VID_041E&PID_4126\0101255148039095` |
| USB revision | `REV_0100` |
| Status | Present, **Code 28** (`CM_PROB_FAILED_INSTALL`), no driver bound |
| Mode | Recovery (`PID_4126`) |
| Flashed | **No.** The device has not been touched in this session. |

## 2. What is done and verified

- [x] Official firmware downloaded and preserved: `firmware\official\R107735.EXE` (v2.20.07 A02). `R95822.EXE` and `R107733.EXE` were analyzed as references (not included in the repository).
- [x] Official updater extracted: `firmware\official\PDJ_A02.exe` (2,056,192 B).
- [x] Blob algorithm reconstructed and reimplemented in C# and Python; it produces the 5 blobs from `PDJ_A02.exe`.
- [x] CIFF blob extracted, saved as `Dell_DJ_Gen2_v2.20.07.ciff` (2,118,720 B, SHA-256 `64c16abcadbcbabc97147f44b222231e442023569a461b5a88a67f31f2b44bec`), and structurally validated.
- [x] Official x86 recovery driver located and copied to `driver\ctpdusb2-x86\`.
- [x] Low-level protocol analyzed and ported to C#: open, IOCTL, TX/RX rings, send/receive items, alignment padding.
- [x] .NET 9 WPF application compiled (0 errors, 0 warnings), published in `dist\`.
- [x] Headless self-test executed: firmware/extraction OK; device detected in Code 28.
- [x] Technical and rollback documentation.
- [x] App icon and Windows MSI installer built, validated, and published as a GitHub release.

## 3. Blockers and pending work (honest)

1. **Driver on Windows x64.** `ctpdusb2.sys` is x86 and Windows x64 cannot load x86 kernel drivers. The available x64 package (`ctpdusbx.sys`, Creative "Jukebox 3 Drivers", 2006) is for normal mode and its INF does not include `PID_4126`.
2. **High-level flash sequence not validated.** The transport primitives and the wrappers in `PDJ_A02.exe` are identified, but the exact command/item sequence that writes `FBOOT`/`FRESC`/the packed image, along with its responses/retries, has not been reconstructed or tested on hardware. That is why the app does **not** flash automatically.
3. **Packed `PACK` image (896,760 B) not decrypted.** It is the high-entropy block (7.9998) at `0x3F7FC`; it is not direct zlib/gzip. The official updater knows how to process it. The CIFF is validated structurally and by lengths/hashes, not cryptographically.
4. **Elevation and real test.** The current session is not elevated; the driver could not be installed and the official updater could not be run against the device.

These blockers are consistent with the current state: **the player remains in recovery mode, untouched.**

## 4. Recommended path now

1. **32-bit Windows VM with USB passthrough** (VirtualBox/VMware): install the official driver from `driver\ctpdusb2-x86\`, connect the player to the VM, and run `firmware\official\PDJ_A02.exe` as administrator. This is exactly the path that uses the official software and requires no development. Steps in `DRIVER_AND_EXECUTION.md`.
2. **Medium term:** a signed x64 driver (WinUSB/libusbK + INF following Microsoft guidelines) that exposes the same interface, and complete/validate the flash sequence. The `RecoveryTransport` layer already provides the transport foundation.
3. **Not recommended:** disabling Secure Boot and using test signing with a custom x64 driver. Lab only, with risk of bricking and no guarantee the player will boot.

## 5. Key files

- `firmware\official\Dell_DJ_Gen2_v2.20.07.ciff` - validated firmware.
- `firmware\official\PDJ_A02.exe` - official updater (use on 32-bit Windows).
- `docs\RECOVERY_PROTOCOL.md` - protocol details.
- `docs\FIRMWARE.md` - extraction and CIFF.
- `docs\DRIVER_AND_EXECUTION.md` - VM / driver execution plan.
- `docs\ROLLBACK.md` - what to do if something fails.
