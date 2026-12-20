# Installs the x64 WinUSB recovery driver package for the Dell DJ 20 GB Gen 2.
#
# What it does (must run elevated, UAC):
#   1. Trusts the bundled disposable test root certificate (Root + TrustedPublisher)
#      and the bundled code-signing certificate (TrustedPublisher).
#   2. Adds delldj_recovery_winusb.inf with pnputil /add-driver /install. The INF
#      binds the Microsoft-signed inbox winusb.sys to USB\VID_041E&PID_4126.
#   3. Prints the resulting device state.
#
# It does NOT touch the player's hub port and does NOT flash firmware.
# Rollback: remove-winusb.ps1
param(
    [string]$LogPath = ""
)

$ErrorActionPreference = 'Stop'
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
if ([string]::IsNullOrWhiteSpace($LogPath)) {
    $LogPath = Join-Path $env:LOCALAPPDATA 'DellDjFirmwareInstaller\logs\winusb-install.log'
}
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $LogPath) | Out-Null
Start-Transcript -Path $LogPath -Force | Out-Null

$script:exitCode = 1
try {
    $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'This script must run elevated (Run as administrator).'
    }

    $inf     = Join-Path $dir 'delldj_recovery_winusb.inf'
    $cat     = Join-Path $dir 'delldj_recovery_winusb.cat'
    $rootCer = Join-Path $dir 'delldj_recovery_testroot.cer'
    $leafCer = Join-Path $dir 'delldj_recovery_signer.cer'
    foreach ($f in @($inf, $cat, $rootCer, $leafCer)) {
        if (-not (Test-Path $f)) { throw "Missing WinUSB driver package file: $f" }
    }

    Write-Host "== WinUSB recovery driver install =="
    Write-Host "Package folder: $dir"
    Write-Host ("INF SHA-256: " + (Get-FileHash $inf -Algorithm SHA256).Hash.ToLowerInvariant())

    $mtp = @(Get-PnpDevice -PresentOnly -ErrorAction SilentlyContinue | Where-Object { $_.InstanceId -like 'USB\VID_041E&PID_412F\*' })
    if ($mtp.Count -gt 0) {
        Write-Host 'NOTE: the player is currently in MTP mode (PID_412F). The WinUSB recovery driver is only used in recovery mode (PID_4126).'
    }
    $recovery = @(Get-PnpDevice -ErrorAction SilentlyContinue | Where-Object { $_.InstanceId -like 'USB\VID_041E&PID_4126\*' })
    if ($recovery.Count -eq 0) {
        Write-Host 'NOTE: no recovery-mode device (USB\VID_041E&PID_4126) is present right now. The package will be staged and bound when it appears.'
    }

    Write-Host "`n== Trust bundled test root and signer certificates =="
    function Ensure-TrustedCert([string]$CerPath, [string]$Store) {
        $cert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($CerPath)
        $existing = Get-ChildItem $Store | Where-Object { $_.Thumbprint -eq $cert.Thumbprint } | Select-Object -First 1
        if ($existing) {
            Write-Host "Already present: $($cert.Subject) [$($cert.Thumbprint)] in $Store"
        } else {
            Import-Certificate -FilePath $CerPath -CertStoreLocation $Store | Out-Null
            Write-Host "Imported: $($cert.Subject) [$($cert.Thumbprint)] into $Store"
        }
    }
    Ensure-TrustedCert $rootCer 'Cert:\LocalMachine\Root'
    Ensure-TrustedCert $rootCer 'Cert:\LocalMachine\TrustedPublisher'
    Ensure-TrustedCert $leafCer 'Cert:\LocalMachine\TrustedPublisher'

    $signtool = $null
    foreach ($candidate in @(
            'C:\Program Files (x86)\Windows Kits\10\bin\x64\signtool.exe',
            'C:\Program Files (x86)\Windows Kits\8.1\bin\x64\signtool.exe')) {
        if (Test-Path $candidate) { $signtool = $candidate; break }
    }
    if ($signtool) {
        Write-Host "`n== Verify catalog signature =="
        & $signtool verify /pa /v $cat
        if ($LASTEXITCODE -ne 0) { throw "Catalog signature verification failed ($LASTEXITCODE)." }
    } else {
        Write-Host "`n== signtool.exe not found; pnputil will validate the catalog signature =="
    }

    Write-Host "`n== Add and install WinUSB driver package =="
    & pnputil.exe /add-driver $inf /install
    $pnputilExit = $LASTEXITCODE
    Write-Host "pnputil exit code: $pnputilExit"
    if ($pnputilExit -ne 0) { throw "pnputil /add-driver failed with exit code $pnputilExit." }

    Write-Host "`n== Device state after install =="
    Start-Sleep -Seconds 3
    Get-PnpDevice -ErrorAction SilentlyContinue | Where-Object { $_.InstanceId -like 'USB\VID_041E&PID_4126\*' } |
        Select-Object Status, Class, FriendlyName, InstanceId, Problem | Format-List
    $script:exitCode = 0
    Write-Host "SUCCESS: WinUSB recovery driver installed."
}
catch {
    Write-Host "ERROR: $($_.Exception.Message)"
    $script:exitCode = 1
}
finally {
    Stop-Transcript | Out-Null
}
exit $script:exitCode
