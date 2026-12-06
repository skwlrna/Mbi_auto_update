@echo off
setlocal
cd /d "%~dp0"
if exist "%~dp0.update_pending" if exist "%~dp0release\FishingAutomation.exe" (
  start "" "%~dp0release\FishingAutomation.exe"
  exit /b 0
)
if not exist "%~dp0release\MabiAuto.exe" (
  echo [MABI AUTO] release\MabiAuto.exe not found.
  exit /b 1
)
start "" "%~dp0release\MabiAuto.exe"
exit /b 0
