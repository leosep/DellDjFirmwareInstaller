# Estado del proyecto

Fecha de trabajo: 2026-12-19.

## 1. Estado del reproductor

| Dato | Valor |
|---|---|
| Nombre | Dell DJ (Gen 2, 20 GB) |
| ID de dispositivo | `USB\VID_041E&PID_4126\0101255148039095` |
| Revisión USB | `REV_0100` |
| Estado | Presente, **Código 28** (`CM_PROB_FAILED_INSTALL`), sin controlador enlazado |
| Modo | Recuperación (`PID_4126`) |
| Flasheado | **No.** El dispositivo no se ha tocado en esta sesión. |

## 2. Qué queda hecho y verificado

- [x] Firmware oficial descargado y preservado: `firmware\official\R107735.EXE` (v2.20.07 A02). Se analizaron como referencias `R95822.EXE` y `R107733.EXE` (no se incluyen en el repositorio).
- [x] Actualizador oficial extraído: `firmware\official\PDJ_A02.exe` (2.056.192 B).
- [x] Algoritmo de blobs reconstruido y reimplementado en C# y Python; produce los 5 blobs de `PDJ_A02.exe`.
- [x] Blob CIFF extraído, guardado como `Dell_DJ_Gen2_v2.20.07.ciff` (2.118.720 B, SHA-256 `64c16abcadbcbabc97147f44b222231e442023569a461b5a88a67f31f2b44bec`) y validado estructuralmente.
- [x] Driver de recuperación x86 oficial localizado y copiado a `driver\ctpdusb2-x86\`.
- [x] Protocolo de bajo nivel analizado y portado a C#: apertura, IOCTL, anillos TX/RX, items de envío/recepción, relleno de alineación.
- [x] Aplicación WPF .NET 9 compilada (0 errores, 0 avisos), publicada en `dist\`.
- [x] Autoprueba sin interfaz ejecutada: firmware/extracción OK; dispositivo detectado en Código 28.
- [x] Documentación técnica y de rollback.

## 3. Bloqueos y pendientes (honestos)

1. **Driver en Windows x64.** `ctpdusb2.sys` es x86 y Windows x64 no carga drivers kernel x86. El paquete x64 disponible (`ctpdusbx.sys`, Creative "Jukebox 3 Drivers", 2006) es de modo normal y su INF no incluye `PID_4126`.
2. **Secuencia de flasheo de alto nivel sin validar.** Están identificadas las primitivas de transporte y los wrappers de `PDJ_A02.exe`, pero no se ha reconstruido y probado en hardware la secuencia exacta de comandos/items que escribe `FBOOT`/`FRESC`/imagen empaquetada ni sus respuestas/retries. Por eso la app **no** flashea automáticamente.
3. **Imagen empaquetada `PACK` (896.760 B) sin descifrar.** Es el bloque de alta entropía (7.9998) en `0x3F7FC`; no es zlib/gzip directo. El actualizador oficial conoce su tratamiento. El CIFF se valida estructuralmente y por longitudes/hashes, no criptográficamente.
4. **Elevación y prueba real.** La sesión actual no está elevada; no se ha podido instalar driver ni ejecutar el actualizador oficial contra el dispositivo.

Estos bloqueos son coherentes con el estado actual: **el reproductor sigue en recuperación, intacto.**

## 4. Camino recomendado ahora

1. **VM Windows de 32 bits con passthrough USB** (VirtualBox/VMware): instalar el driver oficial desde `driver\ctpdusb2-x86\`, conectar el reproductor a la VM y ejecutar `firmware\official\PDJ_A02.exe` como administrador. Es el camino que usa exactamente el software oficial y no requiere desarrollar nada. Pasos en `DRIVER_Y_EJECUCION.md`.
2. **A medio plazo:** driver x64 firmado (WinUSB/libusbK + INF acorde a las directrices de Microsoft) que exponga la misma interfaz, y completar/validar la secuencia de flasheo. La capa `RecoveryTransport` ya sirve de base para el transporte.
3. **No recomendado:** desactivar Secure Boot y usar test signing con un driver propio x64. Solo como laboratorio, con riesgo de bloqueo y sin garantía de arranque del reproductor.

## 5. Archivos clave

- `firmware\official\Dell_DJ_Gen2_v2.20.07.ciff` — firmware validado.
- `firmware\official\PDJ_A02.exe` — actualizador oficial (usar en Windows 32 bits).
- `docs\PROTOCOLO_RECUPERACION.md` — detalles del protocolo.
- `docs\FIRMWARE.md` — extracción y CIFF.
- `docs\DRIVER_Y_EJECUCION.md` — plan de ejecución en VM / driver.
- `docs\ROLLBACK.md` — qué hacer si algo falla.
