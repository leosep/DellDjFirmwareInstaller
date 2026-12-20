@echo off
setlocal
set "ROOT=%~dp0"
set "EXE=%ROOT%dist\DellDjFirmwareInstaller\DellDjFirmwareInstaller.exe"
if exist "%EXE%" (
  start "" "%EXE%" %*
  exit /b 0
)
echo No se encontro la version publicada en dist\. Compilando y ejecutando con dotnet...
dotnet run --project "%ROOT%src\DellDjFirmwareInstaller\DellDjFirmwareInstaller.csproj" -c Release -- %*
exit /b %ERRORLEVEL%
