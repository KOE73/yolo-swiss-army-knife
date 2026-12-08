@echo off
setlocal
set "desktop=%~dp0src\Ysak.Desktop\bin\Release\net11.0-windows\Ysak.Desktop.exe"
if not exist "%desktop%" (
  dotnet build "%~dp0src\Ysak.Desktop\Ysak.Desktop.csproj" -c Release --nologo
  if errorlevel 1 exit /b 1
)
start "" "%desktop%" %*
