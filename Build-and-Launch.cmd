@echo off
setlocal
cd /d "%~dp0"
title Arkadia GPU Monitor - build and launch
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo ERROR: The 64-bit .NET Framework compiler was not found.
    echo This package requires Windows x64 with .NET Framework 4.5 or later.
    if /i not "%~1"=="--build-only" pause
    exit /b 1
)
echo ============================================================
echo  ARKADIA GPU MONITOR v1.0.1 - Local build
echo  No downloads. No driver changes. No administrator required.
echo ============================================================
echo.
"%CSC%" /nologo /langversion:5 /codepage:65001 /target:winexe /platform:x64 /optimize+ /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /win32icon:assets\arkadia.ico /resource:assets\arkadia-128.png,Arkadia.Crest.png /out:Arkadia.GpuMonitor.build.exe Program.cs Telemetry.cs
if errorlevel 1 goto fail
echo Running offline self-test...
if exist self-test.txt del /q self-test.txt
start "" /wait "%CD%\Arkadia.GpuMonitor.build.exe" --self-test
if errorlevel 1 goto testfail
if not exist self-test.txt goto testfail
type self-test.txt
findstr /b /c:"PASS:" self-test.txt >nul
if errorlevel 1 goto testfail
move /y "Arkadia.GpuMonitor.build.exe" "Arkadia.GpuMonitor.exe" >nul
if errorlevel 1 goto fail
echo.
echo Build and self-test complete.
if /i "%~1"=="--build-only" exit /b 0
echo Launching Arkadia GPU Monitor.
start "" "%CD%\Arkadia.GpuMonitor.exe"
exit /b 0
:testfail
echo ERROR: Self-test did not pass.
if exist self-test.txt type self-test.txt
goto fail
:fail
echo.
echo Build not completed. Please copy this output or self-test.txt for troubleshooting.
if /i not "%~1"=="--build-only" pause
exit /b 1
