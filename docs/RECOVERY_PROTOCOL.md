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

## 7. What remains to be verified

- The **high-level flash sequence**: which items are sent in each phase, which responses are expected, how `FBOOT`, `FRESC`, the `PACK` image, and `Jboxcrl.crl` are used, and the retry logic.
- No write has been performed against the player. The app engine only implements the probe (`UWIN` + read-only IOCTLs); it does not send firmware.

Any progress on the sequence must first be tested with the official updater in a 32-bit VM and a USB capture (USBPcap/Wireshark) to validate the exact order before enabling writes in the app.
