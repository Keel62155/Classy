@echo off
setlocal
rem Downloads the NVIDIA files that DLSS and DLSS frame generation need (about 70 MB) from NVIDIA's own
rem GitHub and puts them where the launcher looks for them (nvidia-sdk\ in this folder). Run it once.
rem They are NVIDIA's files under NVIDIA's licences, which are saved beside them; this repository does
rem not contain them. Without them the game still runs, with its own upscaling and no frame generation.
set "classy_setup=%~dp0get-nvidia-sdks.ps1"
if not exist "%classy_setup%" set "classy_setup=%~dp0scripts\get-nvidia-sdks.ps1"
powershell -NoProfile -ExecutionPolicy Bypass -File "%classy_setup%" %*
echo.
pause