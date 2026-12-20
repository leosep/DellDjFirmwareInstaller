# Removes the x64 WinUSB recovery driver, its catalog, and the bundled disposable
# test certificates installed by install-winusb.ps1.
#
# What it does (must run elevated, UAC):
#   1. Removes recovery-mode device nodes (USB\VID_041E&PID_4126\*) so the device
#      re-enumerates. It does NOT touch the player's hub port (cycling hub ports
#      caused Code 43 in testing) and does NOT touch an MTP-mode player (PID_412F).
#   2. Deletes the published delldj_recovery_winusb.inf driver package(s).
#   3. Removes the two "Dell DJ Recovery WinUSB ... (local, disposable)" certificates
#      from LocalMachine Root, TrustedPublisher and My.
#
# This does NOT remove firmware from the player.
param(
    [string]$LogPath = ""
)

$ErrorActionPreference = 'Continue'
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
if ([string]::IsNullOrWhiteSpace($LogPath)) {
    $LogPath = Join-Path $env:LOCALAPPDATA 'DellDjFirmwareInstaller\logs\winusb-remove.log'
}
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $LogPath) | Out-Null
Start-Transcript -Path $LogPath -Force | Out-Null

$script:exitCode = 0
try {
    $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'This script must run elevated (Run as administrator).'
    }

    Write-Host "== WinUSB recovery driver removal =="

    Write-Host "`n== Remove recovery-mode device nodes (PID_4126 only) =="
    $devices = @(Get-PnpDevice -ErrorAction SilentlyContinue | Where-Object { $_.InstanceId -like 'USB\VID_041E&PID_4126\*' })
    if ($devices.Count -eq 0) {
        Write-Host 'No USB\VID_041E&PID_4126 device node is present.'
    }
    foreach ($d in $devices) {
        Write-Host "Removing device node: $($d.InstanceId)"
        & pnputil.exe /remove-device $d.InstanceId
        Write-Host "pnputil /remove-device exit code: $LASTEXITCODE"
    }

    Write-Host "`n== Delete published driver package(s) =="
    $published = @()
    $current = $null
    foreach ($line in @(& pnputil.exe /enum-drivers)) {
        if ($line -match 'Published Name\s*:\s*(\S+)') { $current = $Matches[1] }
        elseif ($line -match 'Original Name\s*:\s*(\S+)' -and $current) {
            if ($Matches[1] -ieq 'delldj_recovery_winusb.inf') { $published += $current }
            $current = $null
        }
    }
    if ($published.Count -eq 0) {
        Write-Host 'No published delldj_recovery_winusb.inf package found.'
    }
    foreach ($oem in ($published | Select-Object -Unique)) {
        Write-Host "Deleting driver package: $oem"
        & pnputil.exe /delete-driver $oem /uninstall /force
        Write-Host "pnputil /delete-driver exit code: $LASTEXITCODE"
    }

    Write-Host "`n== Remove disposable test certificates =="
    $subjects = @(
        'CN=Dell DJ Recovery WinUSB Test Root (local, disposable)',
        'CN=Dell DJ Recovery WinUSB Signer (local, disposable)'
    )
    foreach ($store in @('Cert:\LocalMachine\Root', 'Cert:\LocalMachine\TrustedPublisher', 'Cert:\LocalMachine\My')) {
        foreach ($cert in @(Get-ChildItem $store -ErrorAction SilentlyContinue)) {
            if ($subjects -contains $cert.Subject) {
                Write-Host "Removing $($cert.Subject) [$($cert.Thumbprint)] from $store"
                try { Remove-Item -Path $cert.PSPath -Force -ErrorAction Stop }
                catch { Write-Host "  WARNING: could not remove certificate: $($_.Exception.Message)" }
            }
        }
    }

    Write-Host "`n== Result =="
    Get-PnpDevice -ErrorAction SilentlyContinue | Where-Object { $_.InstanceId -like 'USB\VID_041E&PID_*' } |
        Select-Object Status, Class, FriendlyName, InstanceId, Problem | Format-List
    Write-Host 'Done. If the player is still connected in recovery mode it should now appear as Code 28 (no driver), as before the install.'
}
catch {
    Write-Host "ERROR: $($_.Exception.Message)"
    $script:exitCode = 1
}
finally {
    Stop-Transcript | Out-Null
}
exit $script:exitCode
