@echo off
setlocal
rem Downloads the AMD files that FSR 3 frame generation needs (about 30 MB) from AMD's own GitHub
rem (the FidelityFX SDK) and puts them where the launcher looks for them (amd-sdk\ in this folder).
rem Run it once. They are AMD's files under AMD's licence, which is saved beside them; this repository
rem does not contain them. FSR 3 is the frame generation for cards without DLSS frame generation.
set "classy_setup=%~dp0get-amd-fsr.ps1"
if not exist "%classy_setup%" set "classy_setup=%~dp0scripts\get-amd-fsr.ps1"
powershell -NoProfile -ExecutionPolicy Bypass -File "%classy_setup%" %*
echo.
pause
