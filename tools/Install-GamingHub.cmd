@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Install-GamingHub.ps1"
if errorlevel 1 (
  echo.
  echo Installation fehlgeschlagen. Siehe Meldung oben.
  pause
  exit /b 1
)
echo.
pause
