# Recovery protocol (mode `PID_4126`)

Reconstructed from `ctpdusb2.sys` (x86 recovery driver, v1.02.03.00) and the official updater `PDJ_A02.exe` (v2.20.07). This is the basis implemented in `src\DellDjFirmwareInstaller\Services\RecoveryTransport.cs`.

## 1. Interface and open

- Primary device interface: `{34C231E1-8123-4dc3-8772-4583A58CA39A}`.
- Alternate interface: `{D91A9B63-413C-4e4b-8F27-DDF60B1F8A1C}`.
- Fallback paths: `\\.\CtJbFW`, `\\.\Jukebox`.
- Official open (around `0x414b60` in `PDJ_A02.exe`):

```c
h = CreateFileA(path, GENERIC_READ|GENERIC_WRITE, 0, NULL, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, NULL);
DWORD uwin = 0x4E495755; // "UWIN" in memory (bytes 55 57 49 4E)
DeviceIoControl(h, 0x222030, &uwin, 4, NULL, 0, &n, NULL);   // arms the asynchronous path
bufSize   = IoctlIn(h, 0x222004);
writeChunk= IoctlIn(h, 0x222000);
mode      = IoctlIn(h, 0x222028);   // 2 = "USBC", 0 = other
```

The updater uses the same handle for reading and writing (`ctx+0` and `ctx+4`). IOCTL `0x222030` returns `STATUS_PENDING` (0x103); its result is ignored.

## 2. IOCTLs of the x86 recovery driver

Dispatch in `ctpdusb2.sys` goes to `0x111b6` (offsets relative to the DeviceExtension).

| IOCTL | Direction | Observed meaning |
|---|---|---|
| `0x222000` | out 4 B | Write block size (`[devExt+0xa4]`). The updater stores it at `ctx+0x4018`. |
| `0x222004` | out 4 B | Buffer size (`[devExt+0xa4]`). The updater stores it at `ctx+0x4014`. |
| `0x222008` | - | Asynchronous I/O start. **Not implemented** in the x86 recovery driver. |
| `0x22200C` | - | Asynchronous I/O end. **Not implemented** in the x86 recovery driver. |
| `0x222010` | no buffer | Device state: returns success unless state `[devExt+0x1c]` is in `{5,6}` -> `0xC000000E` (device absent). |
| `0x222014` | out 4 B | Timeout (`[devExt+0xf0]`). |
| `0x222018` | in 4 B (>0) | Sets timeout (`[devExt+0xf0]`). |
| `0x22201C` | out 1 B | Debug byte (`[devExt+0xd0]`). |
| `0x222020` | in 1 B | Sets debug byte. |
| `0x222024` | out 4 B | 700 (`0x2BC`) or 5100 (`0x13EC`) depending on `[devExt+0x154]`. |
| `0x222028` | out 4 B | `2` if `[devExt+0xac] == 0x43425355` ("USBC"), otherwise `0`. |
| `0x22202C` | out 12 B | Returns `{1,2,3}`. |
| `0x222030` | in 4 B (`UWIN`) | Arms the pending asynchronous path; returns `0x103` (`STATUS_PENDING`). |

Note: `0x222008` and `0x22200C` are only invoked if `(mode & 1) != 0`. With `mode = 2` (USBC) they are not used. In the x86 recovery driver those IOCTLs are not implemented.

## 3. Updater context (`ctx`)

| Offset | Use |
|---|---|
| `+0x0000` | Write handle (the same opened handle). |
| `+0x0004` | Read handle. |
| `+0x0008` | TX ring, `0x2000` bytes. |
| `+0x2008` | Bytes used in TX. |
| `+0x200C` | RX ring, `0x2000` bytes. |
| `+0x400C` | RX cursor. |
| `+0x4010` | Valid bytes in RX. |
| `+0x4014` | BufferSize (IOCTL `0x222004`). |
| `+0x4018` | WriteChunk (IOCTL `0x222000`). |
| `+0x401C` | Mode (IOCTL `0x222028`). |
| `+0x4020` | Timeout. |
| `+0x4024` | Transaction serialization mutex. |

## 4. Send items (`0x4121e0`)

An item is 12 bytes on x86: `{ uint len; void* ptr; uint type; }`.

1. Before each item after the first, if the previous item's length was odd, **1 padding byte is reserved** (`0x412040`) to align to 2. The original does not initialize that byte; the C# implementation writes `0x00`.
2. `type == 0`: data is appended to the TX ring of `0x2000`; when full, it is flushed with `WriteFile` (`0x4120a0`).
3. `type == 1`: the TX ring is flushed and the data is written directly (`0x412150`).
4. Any other type: error.
5. At the end the TX ring is flushed (`0x412010`).

Direct write (`0x412150` -> `0x414c70`):

- If `(mode & 1) != 0`: `DeviceIoControl(0x222008)` before and `DeviceIoControl(0x22200C)` after.
- Writing is done with `WriteFile` in blocks of `WriteChunk` bytes (the last one is the remainder).
- The TX buffer is not reused between transactions.

The wrappers in `PDJ_A02.exe` (`0x412ea0`, `0x412ff0`, `0x4130d0`, `0x413260`, `0x4133d0`, `0x4134f0`, `0x4135c0`, `0x413810`, ...) build item lists and call `0x4121e0` / `0x4123b0` under the mutex (`0x411fb0`/`0x411ff0`).

## 5. Receive items (`0x4123b0`)

Reading is done with `ReadFile(handle, rxRing, 0x2000)` (`0x414cc0`) and consumed from the RX ring.

| Type | Handler | Behavior |
|---|---|---|
| 0 | `0x412470` | Read exactly `len` bytes into the item buffer. |
| 1 | `0x412600` | The expected length is a **big-endian uint32** taken from the **previous item's buffer**; check that the current buffer has enough capacity and read that many bytes. |
| 2 | `0x4124b0` | Sequence of blocks `[uint16 BE len][payload]`; `len` is rounded up to even (`(len+1)&~1`) and the padding bytes are read too; it ends when `len == 0` (consuming 2 bytes). |
| 3 | `0x412560` | Repeats type 2 groups until one group consumes exactly 2 bytes (immediate terminator). |

- After an item whose number of consumed bytes is odd, 1 padding byte is discarded (`0x4122b0`).
- Buffer size and limits are checked; if they do not fit, the original returns code 3.
- Note that receive types do NOT match the send types (send only 0/1; receive 0/1/2/3).

## 6. Relevant helper functions

| Address | Function |
|---|---|
| `0x414720` | `isKnownLength(uint16)`: true for `0`, `0xE00`, `0xF00`, `0x1000`. |
| `0x414e60` | `x & 1` (parity used for padding). |
| `0x414e70` | `bswap16`. |
| `0x414e90` | `bswap32`. |
| `0x414cc0` | `ReadFile` on the read handle. |
| `0x414c70` | `WriteFile` on the write handle. |
| `0x414dd0` | IOCTL `0x22200C` (async end). |
| `0x414e00` | IOCTL `0x222008` (async start). |
| `0x414b60` | Full context open (CreateFile + `UWIN` + size/mode IOCTLs). |

## 7. WinUSB transport on Windows x64

The x86 driver `ctpdusb2.sys` cannot load on Windows x64. The repository includes `driver\winusb-x64\delldj_recovery_winusb.inf`, which binds the Microsoft-signed inbox `winusb.sys` to `USB\VID_041E&PID_4126` and exposes interface GUID `{8F2C7C1E-4B6A-4F0D-9C2E-6A1B5D3F7E90}` with the same endpoints used by the recovery protocol:

- Bulk OUT `0x01`, bulk IN `0x82`.
- Vendor control requests on `0x20`: `0xfd` opens a recovery session, `0xfe` closes it.
- All transfers use `FILE_FLAG_OVERLAPPED`. Pending bulk reads/writes are never cancelled, aborted or reset during the flash flow; on timeout they are left pending and the device object is poisoned. Control transfers may cancel on timeout except the final post-flash close.

All bulk OUT frames use a 31-byte header starting with `"USBC"` (`55 53 42 43`), a big-endian uint32 payload length at offset 8, zero padding, followed by the raw payload bytes. Bulk IN responses are raw bytes. The WinUSB implementation is in `WinUsbRecoveryDevice.cs` and `RecoveryFlasher.cs`.

## 8. Validated flash sequence (live hardware, 2026-12-19)

The following sequence was run against the reference Dell DJ 20 GB Gen 2 in recovery mode (`USB\VID_041E&PID_4126`) and booted the new firmware after a physical replug:

| Step | Request | Observed response |
|---|---|---|
| 1 | Control `0x20/0xfd` (open session) | Success |
| 2 | Version query `00 08 00 01 01 00 00 02 01 14 00 00` | Status `00 00` |
| 3 | Init upload `00 0b 00 01 00 01` + BE32(total length `0x20543E`) | No read |
| 4 | 9 chunks: `8 x 0x40000` + remainder `0x543E`, no reads between chunks | No read until step 5 |
| 5 | One 2-byte bulk IN upload status | `00 00` |
| 6 | Control `0x20/0xfe` (close), close handle, reopen WinUSB, control `0x20/0xfd` | Success |
| 7 | Post-flash `00 07 00 01 00 04 00 12 00 00 00 00` | 2-byte status `00 02` (non-zero on the reference unit) |
| 8 | Final close control `0x20/0xfe` | Timed out with error `1460`; expected |

After step 8 the player stopped answering over WinUSB. A **physical unplug/replug** was required. The player then enumerated as `USB\VID_041E&PID_412F` (MTP/PlaysForSure, class WPD, service `WUDFWpdMtp`) and MTP reported firmware **`2.20.07_0.00.11`**.

Because a non-zero post-flash status (`00 02`) and a final-close timeout were observed on a successful flash, the app treats upload status `00 00` as "firmware committed pending physical replug": it never reports those post-flash outcomes as "reflash". Independent verification is done over MTP.

## 9. Payload derivation and hard gate

The bytes actually sent are the official CIFF file **minus its final two zero bytes**:

- Full CIFF: `0x205440` (2,118,720 B), SHA-256 `64c16abcadbcbabc97147f44b222231e442023569a461b5a88a67f31f2b44bec`.
- Flash payload: `0x20543E` (2,118,718 B), SHA-256 `2e7c715d9456e60d934fea0ef52e1e57dff9d6bf50dc96deb231ac93678de61d`.

Both lengths and hashes are verified before any USB I/O (`FirmwarePayload.cs`). A payload that fails the gate is rejected without opening the device.
