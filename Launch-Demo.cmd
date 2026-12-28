@echo off
setlocal
cd /d "%~dp0"
if not exist Arkadia.GpuMonitor.exe (
    echo Run Build-and-Launch.cmd first.
    pause
    exit /b 1
)
start "" "%CD%\Arkadia.GpuMonitor.exe" --demo
