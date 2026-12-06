@echo off
setlocal
cd /d "%~dp0"
dotnet run --project "%~dp0src\GamingHub\GamingHub.csproj"
if errorlevel 1 (
  echo.
  echo Gaming Hub konnte nicht gestartet werden. Pruefe, ob das .NET 10 SDK installiert ist.
  pause
)
endlocal
