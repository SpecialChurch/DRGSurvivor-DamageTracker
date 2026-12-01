@echo off
REM Launcher for package.ps1. Double click this file instead of the .ps1.
REM Authors: Turtle-12 and SlyVitality
cd /d "%~dp0"
echo Running package.ps1 ...
echo.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0package.ps1" -NoPause
echo.
echo Finished. Exit code: %errorlevel%
echo Output is also saved in build-log.txt if the script got far enough to write it.
pause
