@echo off
setlocal EnableExtensions DisableDelayedExpansion
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Start-VIctoryTrainer.ps1" %*
exit /b %errorlevel%
