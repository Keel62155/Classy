@echo off
rem Classy 2.0.0 + TrueKeys 0.2.1. Builds Classy: Classy.exe, victory.exe and VIctoryTrainer, staged in dist\Classy and zipped to
rem "dist\Classy <version>.zip". Options: see scripts\build-classy.ps1 (e.g. BUILD.cmd -Jobs 2 -TrainerTests).
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\build-classy.ps1" %*
set "CLASSY_BUILD_RESULT=%errorlevel%"
echo.
if not defined CLASSY_NO_PAUSE pause
exit /b %CLASSY_BUILD_RESULT%
