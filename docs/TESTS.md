# Tests performed

## 1. Build

```powershell
dotnet build DellDjFirmwareInstaller.sln -c Release --nologo
```

Result: **Build succeeded. 0 Warning(s), 0 Error(s)** with .NET SDK 9.0.302 (`net9.0-windows`).

Publish:

```powershell
powershell -ExecutionPolicy Bypass -File scripts\publish.ps1
```

Generates `dist\DellDjFirmwareInstaller\` (framework-dependent, win-x64) and runs the self-test.

MSI installer and icon:

```powershell
powershell -ExecutionPolicy Bypass -File tools\make-icon.ps1      # regenerates assets\app.ico and app-256.png
powershell -ExecutionPolicy Bypass -File scripts\build-msi.ps1    # publishes self-contained win-x64 and builds the MSI (WiX 6)
```

Result: `dist\installer\DellDjFirmwareInstaller-1.0.0-x64.msi`, containing `DellDjFirmwareInstaller.exe` (self-contained, custom icon), official firmware, x86 driver, docs, README, and shortcuts.

## 2. Headless self-test (`--selftest`)

```powershell
dist\DellDjFirmwareInstaller\DellDjFirmwareInstaller.exe --selftest --report selftest-report.txt
```

Result obtained: **exit code 0**, `SELF-TEST RESULT: OK (no firmware/extraction failures)`.

Checks included:

| Test | Result |
|---|---|
| Environment detection (Windows 10 x64 build 26300, Secure Boot disabled, not elevated) | OK |
| Detection of device `USB\VID_041E&PID_4126\0101255148039095` | OK (Code 28, recovery mode) |
| Loading the bundled CIFF | OK, 10 entries (including header), SHA-256 `64c16abc.b44bec` |
| CIFF structural validation (header, walk, resources, PACK image) | OK |
| Live extraction of 5 blobs from `PDJ_A02.exe` | OK |
| SHA-256 comparison bundled CIFF vs. extracted CIFF | **Identical** |
| x86 driver present in `driver\ctpdusb2-x86\` | OK |
| Writing to the player | **Not performed** (by design) |

Report excerpt:

```text
Declared CIFF size...: 0x20541A (2,118,682 bytes)
Container title......: Dell DJ (c)TL
Entries..............: 10
Packed image.........: 896,760 bytes, sha256 82a3d978a03b91b3693216029f9da0ec5621f8c7e2628e72d144f41be5239396
...
Extracted blobs: 5
MATCH: the CIFF extracted from PDJ_A02.exe is identical (SHA-256) to the bundled CIFF.
...
SELF-TEST RESULT: OK (no firmware/extraction failures)
```

## 3. Other checks

```powershell
# Extraction with the standalone Python tool and comparison
python tools\extract_firmware.py firmware\official\PDJ_A02.exe "$env:TEMP\dj_extract"
Get-FileHash "$env:TEMP\dj_extract\blob_45b0d0.ciff","firmware\official\Dell_DJ_Gen2_v2.20.07.ciff" -Algorithm SHA256

# Inspect a CIFF
dist\DellDjFirmwareInstaller\DellDjFirmwareInstaller.exe --inspect firmware\official\Dell_DJ_Gen2_v2.20.07.ciff --out inspection.txt
```

The output of `--inspect` and `--detect` is saved to the file given with `--out`.

## 3b. MSI installer, icon, and deployment test

- `tools\make-icon.ps1` generated `assets\app.ico` (7 sizes: 16, 24, 32, 48, 64, 128, 256 px; 26,819 B) and `assets\app-256.png`. The `.csproj` uses `ApplicationIcon` and the window uses `Icon="Assets/app.ico"`; the published `.exe` exposes the icon (verified with `Icon.ExtractAssociatedIcon`).
- `scripts\build-msi.ps1` generated `dist\installer\DellDjFirmwareInstaller-1.0.0-x64.msi` (57.22 MB, SHA-256 `1de4f38c3089aeb7e1e3b1723308f77303018ac6f82d4d316f4cd948d8003cfa`).
- `wix msi validate` on the MSI: **no errors or warnings (exit code 0)**.
- **Release v1.0.0 published manually through the GitHub API (no CI/CD and no `gh`):** https://github.com/leosep/DellDjFirmwareInstaller/releases/tag/v1.0.0 with the MSI (60,002,304 B) and `DellDjFirmwareInstaller-1.0.0-SHA256SUMS.txt`. Public download verified: downloaded SHA-256 `1de4f38c3089aeb7e1e3b1723308f77303018ac6f82d4d316f4cd948d8003cfa`, identical to the local file.
- Administrative extraction (`msiexec /a ... TARGETDIR=... /qn`): **exit code 0**; contains `DellDjFirmwareInstaller.exe` (62,880,909 B, self-contained), `README.md`, `ROLLBACK.txt`, the 6 documents in `docs\`, the 4 files in `driver\ctpdusb2-x86\`, and the 3 files in `firmware\official\` (16 files; the MSI also copies itself during administrative extraction).
- Self-test with the `.exe` extracted from the MSI and working directory set to the installed folder: **exit code 0**, structural validation OK, and SHA-256 match for the extracted CIFF.

## 4. Tests NOT performed

- The MSI has not been installed interactively (requires UAC), only administrative extraction; the Start menu/Desktop shortcuts have not been tested.
- The device has not been opened for writing and no firmware has been sent.
- The official updater has not been run against the player.
- The driver has not been tested in a 32-bit VM or on hardware (pending on the user).
- Decryption of the `PACK` block and the full flash command sequence have not been validated.
