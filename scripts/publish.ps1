# Builds the framework-dependent (win-x64) published app in dist\ and runs the self-test.
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
if (-not (Test-Path (Join-Path $root "DellDjFirmwareInstaller.sln"))) { $root = (Get-Location).Path }
Set-Location $root
dotnet publish "src\DellDjFirmwareInstaller\DellDjFirmwareInstaller.csproj" -c Release -r win-x64 --self-contained false -o "dist\DellDjFirmwareInstaller" --nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host ""
Write-Host "Published to: $root\dist\DellDjFirmwareInstaller\DellDjFirmwareInstaller.exe"
Write-Host "Self-test:"
$log = Join-Path $root "selftest-report.txt"
$p = Start-Process -FilePath "$root\dist\DellDjFirmwareInstaller\DellDjFirmwareInstaller.exe" -ArgumentList "--selftest --report `"$log`"" -Wait -PassThru -WindowStyle Hidden
Write-Host "Self-test exit code: $($p.ExitCode)  (report: $log)"
if ($p.ExitCode -ne 0) { exit $p.ExitCode }
