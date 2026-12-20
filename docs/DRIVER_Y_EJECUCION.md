# Driver y ejecución del actualizador oficial

## 1. El problema x86 / x64

| Componente | Arquitectura | Uso | ¿Cubre `PID_4126`? |
|---|---|---|---|
| `ctpdusb2.sys` (v1.02.03.00, 2004) | **x86 (32 bits)** | Recuperación (`ctpdusb2.inf`, servicio `Jukebox`) | **Sí**: `PID_4111`, `4126`, `4127` |
| `ctpdusbx.sys` (27.264 B, "Jukebox 3 Drivers") | x64 | Modo normal | **No**: su INF lista `4100/4101/4108/4109/410B/4110/411B/411D/411E/4136` |
| `ctpdusb.sys` | x86 | Modo normal | No |
| `ctmtp.inf` (blob `blob_5cccc0.bin`) | — | MTP `PID_4130` tras el firmware | No aplica en recuperación |

Windows x64 **no puede cargar** `ctpdusb2.sys`. Por eso el actualizador oficial `PDJ_A02.exe` (32 bits) y su driver no pueden hablar con el reproductor en este Windows x64 aunque el proceso de 32 bits sí se ejecute.

## 2. Camino recomendado ahora: VM Windows de 32 bits con passthrough USB

No requiere desarrollar nada: usa el actualizador oficial de Dell tal cual.

### Preparación

1. Instale VirtualBox (con **Extension Pack**) o VMware Workstation. Cree una VM de **32 bits**; la combinación más compatible con software de 2004-2005 es **Windows XP SP3 x86** o **Windows 7 SP1 x86** (Windows 10 x86 también es posible, pero puede ser más restrictivo con drivers antiguos).
2. En la VM, configure el controlador USB como **USB 2.0 (EHCI)**. Evite USB 3.x para este dispositivo.
3. Añada un filtro USB para el dispositivo o conéctelo desde el menú `Dispositivos → USB` de VirtualBox cuando la VM tenga el foco. El host lo libera y la VM lo ve.
4. Copie a la VM (carpeta compartida, ISO o red):
   - `driver\ctpdusb2-x86\` (`ctpdusb2.inf`, `.sys`, `.cat`, `.uns`)
   - `firmware\official\R107735.EXE` (paquete oficial) — y, como respaldo, `firmware\official\PDJ_A02.exe` (actualizador ya extraído).
5. Tome una **instantánea (snapshot)** de la VM antes de instalar nada.
6. Cargue la batería del reproductor o manténgalo alimentado por USB. No lo desconecte durante el proceso.

### Instalación del driver en la VM

Con el reproductor conectado a la VM y visible como `Dell DJ` con signo amarillo (Código 28):

- **Opción A (recomendada):** copie la app publicada o el proyecto y ejecute la app dentro de la VM x86, pulse `Instalar driver x86 (solo Windows 32 bits)`; lanza `pnputil /add-driver ctpdusb2.inf /install` con UAC.
- **Opción B (manual):** clic derecho en el dispositivo → Actualizar controlador → Buscar en el equipo → señale `driver\ctpdusb2-x86\`.
- **Opción C (consola elevada):**
  ```bat
  pnputil /add-driver ctpdusb2.inf /install
  ```
  (en la carpeta que contiene `ctpdusb2.inf`).

Compruebe que el dispositivo queda sin signo amarillo y que el servicio `Jukebox` (`ctpdusb2`) está enlazado. El driver no crea un disco: expone la interfaz `{34C231E1-8123-4dc3-8772-4583A58CA39A}` que usa el actualizador.

### Ejecución del actualizador

1. Cierre Explorador de Windows, Windows Media Player, Musicmatch y cualquier software que pudiera abrir el reproductor.
2. Ejecute **como administrador** `R107735.EXE` (paquete oficial). Si el envoltorio fallara en la VM, ejecute `PDJ_A02.exe` como administrador; el actualizador crea/usa su carpeta de trabajo (`CtJbFW` / `cttemp`).
3. Siga las instrucciones en pantalla. El proceso puede reiniciar el reproductor y volver a enumerarlo varias veces; es normal. **No desconecte ni cancele.**
4. Al terminar, el reproductor debe pasar a modo normal/MTP: `VID_041E&PID_4130`. En Windows 7+ suele funcionar con el driver MTP integrado; si el actualizador instala `ctmtp.inf`, acepte.
5. Apague la VM o libere el USB para devolver el dispositivo al host. Verifique en el host con `--detect` o la app.
6. **El firmware borra el contenido del reproductor.** Haga copia de seguridad antes si aún puede acceder a los datos.

### Si el actualizador no ve el dispositivo

- Confirme en el Administrador de dispositivos de la VM que el driver `ctpdusb2` está cargado y que el PID es `4126`.
- Pruebe el otro controlador USB de la VM (EHCI / UHCI) y otro puerto físico.
- Pruebe Windows 7 x86 si usó Windows 10 x86, o viceversa.
- Revise `C:\CtJbFW\cttemp` y los logs que genere el actualizador.
- Como último recurso, use USBPcap/Wireshark dentro de la VM para capturar el tráfico del actualizador; esa captura es también la mejor forma de completar la secuencia de flasheo para la app.

## 3. Qué haría falta para flashear desde esta app en Windows x64

1. **Transporte:** un driver x64 firmado que exponga la misma interfaz y los IOCTL `0x222000–0x222030`, o un backend WinUSB/libusbK que reimplemente la E/S sobre los endpoints bulk. La app ya tiene la lógica de ring buffers/items en `RecoveryTransport.cs`, pero `RecoveryContext.Open` usa `CreateFile` + `DeviceIoControl` propios del driver de recuperación.
2. **Firma:** Windows x64 exige firma válida para drivers kernel. Opciones realistas:
   - un driver x64 propio firmado por Microsoft (attestation/WHQL), o
   - un driver genérico ya firmado (WinUSB/libusbK) enlazado mediante un INF firmado, adaptando el transporte a WinUSB.
   La firma con certificado autofirmado + `testsigning` solo es viable en laboratorio con Secure Boot desactivado (en este equipo Secure Boot está desactivado, pero sigue siendo una vía frágil y no se recomienda para uso normal).
3. **Secuencia de flasheo:** reconstruir y validar los comandos de alto nivel de `PDJ_A02.exe` (items enviados/recibidos, uso de `FBOOT`, `FRESC`, `PACK`, `Jboxcrl.crl`, reintentos). Debe contrastarse con una captura USB del actualizador oficial funcionando en la VM.
4. **Prueba en hardware** con posibilidad de recuperación (el modo recuperación `PID_4126` es la red de seguridad).

## 4. Comandos útiles de la app (host x64, sin tocar el dispositivo)

- `--selftest`: valida firmware y detecta el dispositivo en modo lectura.
- `--detect`: lista dispositivos `VID_041E`.
- Botón `Probar protocolo (solo lectura)`: intenta abrir la interfaz de recuperación; en x64 sin driver fallará limpiamente (es lo esperado).

## 5. Alternativas descartadas

- **Instalar `ctpdusb2.inf` en Windows x64:** no cargará; el sistema lo rechaza por arquitectura. La app bloquea esta acción en x64.
- **Forzar `ctpdusbx.sys` para `PID_4126`:** su INF no lo cubre y su lógica es de modo normal (`USBC`/`CBSU`, no recuperación). No hacerlo.
- **Ejecutar solo `PDJ_A02.exe` en x64 sin VM:** el proceso arranca, pero sin driver de recuperación no puede comunicarse; no debe usarse para un flasheo real.
