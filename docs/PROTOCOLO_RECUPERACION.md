# Protocolo de recuperación (modo `PID_4126`)

Reconstruido a partir de `ctpdusb2.sys` (driver x86 de recuperación, v1.02.03.00) y del actualizador oficial `PDJ_A02.exe` (v2.20.07). Es la base implementada en `src\DellDjFirmwareInstaller\Services\RecoveryTransport.cs`.

## 1. Interfaz y apertura

- Interfaz de dispositivo principal: `{34C231E1-8123-4dc3-8772-4583A58CA39A}`.
- Interfaz alternativa: `{D91A9B63-413C-4e4b-8F27-DDF60B1F8A1C}`.
- Rutas de respaldo: `\\.\CtJbFW`, `\\.\Jukebox`.
- Apertura oficial (aprox. `0x414b60` en `PDJ_A02.exe`):

```c
h = CreateFileA(path, GENERIC_READ|GENERIC_WRITE, 0, NULL, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, NULL);
DWORD uwin = 0x4E495755; // "UWIN" en memoria (bytes 55 57 49 4E)
DeviceIoControl(h, 0x222030, &uwin, 4, NULL, 0, &n, NULL);   // arma el camino asincrono
bufSize   = IoctlIn(h, 0x222004);
writeChunk= IoctlIn(h, 0x222000);
mode      = IoctlIn(h, 0x222028);   // 2 = "USBC", 0 = otro
```

El actualizador usa el mismo handle para lectura y escritura (`ctx+0` y `ctx+4`). El IOCTL `0x222030` devuelve `STATUS_PENDING` (0x103); su resultado se ignora.

## 2. IOCTL del driver de recuperación x86

Despacho en `ctpdusb2.sys` hacia `0x111b6` (offsets relativos al DeviceExtension).

| IOCTL | Dirección | Significado observado |
|---|---|---|
| `0x222000` | out 4 B | Tamaño de bloque de escritura (`[devExt+0xa4]`). El actualizador lo guarda en `ctx+0x4018`. |
| `0x222004` | out 4 B | Tamaño de buffer (`[devExt+0xa4]`). El actualizador lo guarda en `ctx+0x4014`. |
| `0x222008` | — | Inicio de E/S asíncrona. **No implementado** en el driver x86 de recuperación. |
| `0x22200C` | — | Fin de E/S asíncrona. **No implementado** en el driver x86 de recuperación. |
| `0x222010` | sin buffer | Estado del dispositivo: devuelve éxito salvo estado `[devExt+0x1c]` en `{5,6}` → `0xC000000E` (dispositivo ausente). |
| `0x222014` | out 4 B | Timeout (`[devExt+0xf0]`). |
| `0x222018` | in 4 B (>0) | Fija timeout (`[devExt+0xf0]`). |
| `0x22201C` | out 1 B | Byte de depuración (`[devExt+0xd0]`). |
| `0x222020` | in 1 B | Fija byte de depuración. |
| `0x222024` | out 4 B | 700 (`0x2BC`) o 5100 (`0x13EC`) según `[devExt+0x154]`. |
| `0x222028` | out 4 B | `2` si `[devExt+0xac] == 0x43425355` ("USBC"), si no `0`. |
| `0x22202C` | out 12 B | Devuelve `{1,2,3}`. |
| `0x222030` | in 4 B (`UWIN`) | Activa el camino asíncrono pendiente; devuelve `0x103` (`STATUS_PENDING`). |

Nota: `0x222008` y `0x22200C` solo se invocan si `(mode & 1) != 0`. Con `mode = 2` (USBC) no se usan. En el driver x86 de recuperación esos IOCTL no están implementados.

## 3. Contexto del actualizador (`ctx`)

| Offset | Uso |
|---|---|
| `+0x0000` | Handle de escritura (el mismo handle abierto). |
| `+0x0004` | Handle de lectura. |
| `+0x0008` | Anillo TX, `0x2000` bytes. |
| `+0x2008` | Bytes usados en TX. |
| `+0x200C` | Anillo RX, `0x2000` bytes. |
| `+0x400C` | Cursor RX. |
| `+0x4010` | Bytes válidos RX. |
| `+0x4014` | BufferSize (IOCTL `0x222004`). |
| `+0x4018` | WriteChunk (IOCTL `0x222000`). |
| `+0x401C` | Modo (IOCTL `0x222028`). |
| `+0x4020` | Timeout. |
| `+0x4024` | Mutex de serialización de transacciones. |

## 4. Items de envío (`0x4121e0`)

Un item mide 12 bytes en x86: `{ uint len; void* ptr; uint type; }`.

1. Antes de cada item posterior al primero, si la longitud del item anterior era impar, se **reserva 1 byte de relleno** (`0x412040`) para alinear a 2. El original no inicializa ese byte; la implementación C# escribe `0x00`.
2. `type == 0`: se añaden los datos al anillo TX de `0x2000`; al llenarse, se vuelca con `WriteFile` (`0x4120a0`).
3. `type == 1`: se vacía el anillo TX y se escriben los datos directamente (`0x412150`).
4. Otro tipo: error.
5. Al terminar se vacía el anillo TX (`0x412010`).

Escritura directa (`0x412150` → `0x414c70`):

- Si `(mode & 1) != 0`: `DeviceIoControl(0x222008)` antes y `DeviceIoControl(0x22200C)` después.
- Se escribe con `WriteFile` en bloques de `WriteChunk` bytes (el último, el resto).
- El buffer TX no se reutiliza entre transacciones.

Los wrappers de `PDJ_A02.exe` (`0x412ea0`, `0x412ff0`, `0x4130d0`, `0x413260`, `0x4133d0`, `0x4134f0`, `0x4135c0`, `0x413810`, …) construyen listas de items y llaman a `0x4121e0` / `0x4123b0` bajo el mutex (`0x411fb0`/`0x411ff0`).

## 5. Items de recepción (`0x4123b0`)

La lectura se hace con `ReadFile(handle, rxRing, 0x2000)` (`0x414cc0`) y se consume desde el anillo RX.

| Tipo | Handler | Comportamiento |
|---|---|---|
| 0 | `0x412470` | Leer exactamente `len` bytes en el buffer del item. |
| 1 | `0x412600` | La longitud esperada es un **uint32 big-endian** tomado del **buffer del item anterior**; comprobar que el buffer actual tiene capacidad suficiente y leer esa cantidad. |
| 2 | `0x4124b0` | Secuencia de bloques `[uint16 BE len][payload]`; `len` se redondea al par superior (`(len+1)&~1`) y se leen también los bytes de relleno; termina cuando `len == 0` (consumiendo 2 bytes). |
| 3 | `0x412560` | Repite grupos tipo 2 hasta que un grupo consume exactamente 2 bytes (terminador inmediato). |

- Tras un item cuyo número de bytes consumidos sea impar, se descarta 1 byte de relleno (`0x4122b0`).
- El tamaño de buffer y los límites se comprueban; si no caben, el original devuelve código 3.
- Nótese que los tipos de recepción NO coinciden con los de envío (envío solo 0/1; recepción 0/1/2/3).

## 6. Funciones de ayuda relevantes

| Dirección | Función |
|---|---|
| `0x414720` | `isKnownLength(uint16)`: cierto para `0`, `0xE00`, `0xF00`, `0x1000`. |
| `0x414e60` | `x & 1` (paridad usada para relleno). |
| `0x414e70` | `bswap16`. |
| `0x414e90` | `bswap32`. |
| `0x414cc0` | `ReadFile` sobre handle de lectura. |
| `0x414c70` | `WriteFile` sobre handle de escritura. |
| `0x414dd0` | IOCTL `0x22200C` (fin async). |
| `0x414e00` | IOCTL `0x222008` (inicio async). |
| `0x414b60` | Apertura completa del contexto (CreateFile + `UWIN` + IOCTL de tamaño/modo). |

## 7. Lo que falta por verificar

- La **secuencia de alto nivel** de comandos de flasheo: qué items se envían en cada fase, qué respuestas se esperan, cómo se usan `FBOOT`, `FRESC`, la imagen `PACK` y `Jboxcrl.crl`, y la lógica de reintentos.
- No se ha ejecutado ninguna escritura contra el reproductor. El motor de la app solo implementa la sonda (`UWIN` + IOCTL de lectura); no envía firmware.

Cualquier avance en la secuencia debe probarse primero con el actualizador oficial en una VM de 32 bits y una captura USB (USBPcap/Wireshark) para validar el orden exacto antes de habilitar escritura en la app.
