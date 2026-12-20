# Precauciones y rollback

## Estado de partida

El reproductor está en **modo recuperación** (`USB\VID_041E&PID_4126`), sin driver (Código 28) y **no se ha flasheado** desde esta app. El firmware oficial y la documentación están preservados en el proyecto.

## Antes de flashear (en la VM de 32 bits)

1. **Instantánea de la VM** antes de instalar el driver o ejecutar el actualizador.
2. **Batería cargada** y/o alimentación USB estable; no use un hub con poca alimentación.
3. **Copia de seguridad** de la música si el reproductor aún es accesible. El firmware v2.20.07 **borra el contenido**.
4. Cierre Explorador, WMP, Musicmatch y cualquier app que pueda abrir el dispositivo.
5. No ejecute el actualizador en Windows x64: no hay driver de recuperación y no podrá comunicarse.
6. No interrumpa el proceso, no desconecte el cable, no apague la VM y no cancele el actualizador durante la escritura.

## Si el proceso falla o se interrumpe

- **No entre en pánico ni repita a ciegas.** El modo recuperación (`PID_4126`) es precisamente la red de seguridad del reproductor: si la escritura no termina, lo normal es que siga/regrese a recuperación.
- Desconecte y reconecte el USB dentro de la VM, compruebe que vuelve a aparecer como `Dell DJ` con `PID_4126` y vuelva a ejecutar el **mismo actualizador oficial** en el Windows de 32 bits.
- Si la VM se colgó, restáurela desde la instantánea, reconecte el USB y reintente.
- Si el dispositivo aparece con otro PID distinto de `4126`/`4130`, **deténgase** y anote: ID de hardware, PID, revisión, código de problema del Administrador de dispositivos y captura USB si es posible. No pruebe utilidades de terceros a ciegas.

## Después de un flasheo correcto

- Debe aparecer como `VID_041E&PID_4130` (MTP/PlaysForSure) en la VM.
- Libere el USB de la VM para que el host lo vea. En Windows 10 x64 suele funcionar con el driver MTP integrado; si no, el `ctmtp.inf` se puede extraer del actualizador (blob `blob_5cccc0.bin`) o instalar el software Dell correspondiente.
- Verifique la versión de firmware desde el software de Dell o el propio reproductor.

## Si el reproductor queda en un estado raro

- El firmware de recuperación no se puede reconstruir con los archivos actuales si el bootloader resultara dañado; por eso **no se debe flashear con secuencias no verificadas**.
- Para avanzar con la app en x64 haría falta un driver x64 firmado y una secuencia validada con captura USB (ver `DRIVER_Y_EJECUCION.md`). Mientras tanto, el único camino conocido y seguro es el actualizador oficial en Windows de 32 bits.
- Guarde siempre `firmware\official\R107735.EXE`, `PDJ_A02.exe`, `Dell_DJ_Gen2_v2.20.07.ciff` y `driver\ctpdusb2-x86\`; son los materiales de recuperación.

## Rollback de esta app

La app no escribe firmware ni modifica drivers en Windows x64. Si desea deshacer cambios:

- **VM:** restaure la instantánea previa.
- **Driver en Windows 32 bits:** Administrador de dispositivos → desinstalar `Dell DJ` marcando "eliminar software del controlador", o `pnputil /delete-driver ctpdusb2.inf /uninstall`.
- **Archivos del proyecto:** están todos bajo `C:\Dev\Dell DJ 20gb Gen 2\`; no se tocó nada fuera salvo las descargas/extracciones temporales de la sesión de análisis.
