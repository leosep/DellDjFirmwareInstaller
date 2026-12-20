@echo off
setlocal
set "ROOT=%~dp0"
set "EXE=%ROOT%dist\DellDjFirmwareInstaller\DellDjFirmwareInstaller.exe"
if exist "%EXE%" (
  start "" "%EXE%" %*
  exit /b 0
)
echo Published build not found in dist\. Building and running with dotnet...
dotnet run --project "%ROOT%src\DellDjFirmwareInstaller\DellDjFirmwareInstaller.csproj" -c Release -- %*
exit /b %ERRORLEVEL%
