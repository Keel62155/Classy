@echo off
setlocal EnableExtensions DisableDelayedExpansion
set "LARP_DIR=%~1"
if not defined LARP_DIR set /p "LARP_DIR=Enter your LarpCity folder (contains bin\larp.exe): "
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Install-Trainer.ps1" -LarpDir "%LARP_DIR%"
set "result=%errorlevel%"
if not "%TRAINER_INSTALL_NO_PAUSE%"=="1" pause
exit /b %result%
