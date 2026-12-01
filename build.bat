@echo off
setlocal EnableExtensions EnableDelayedExpansion

:: ============================================================================
::  WinDiag Pro - Native Windows 11 Hardware Diagnostics (WinUI 3 / .NET 8)
::  Build Script (x64 Release)
::
::  Usage:
::    build.bat             -> Restore & Build Release x64
::    build.bat --clean     -> Clean bin/obj, Restore & Build Release x64
::    build.bat --run       -> Build Release x64 and launch WinDiagPro.exe
::    build.bat --publish   -> Publish portable folder to dist\WinDiagPro-win-x64
:: ============================================================================

title WinDiag Pro - Build Script
set "ROOT=%~dp0"
set "PROJ=%ROOT%WinDiagPro\WinDiagPro.csproj"
set "OUT_EXE=%ROOT%WinDiagPro\bin\x64\Release\net8.0-windows10.0.26100.0\WinDiagPro.exe"
set "DIST_DIR=%ROOT%dist\WinDiagPro-win-x64"

set "DO_CLEAN=0"
set "DO_RUN=0"
set "DO_PUBLISH=0"

for %%A in (%*) do (
    if /I "%%~A"=="--clean"   set "DO_CLEAN=1"
    if /I "%%~A"=="-c"        set "DO_CLEAN=1"
    if /I "%%~A"=="--run"     set "DO_RUN=1"
    if /I "%%~A"=="-r"        set "DO_RUN=1"
    if /I "%%~A"=="--publish" set "DO_PUBLISH=1"
    if /I "%%~A"=="-p"        set "DO_PUBLISH=1"
)

echo.
echo ====================================================================
echo   WinDiag Pro - WinUI 3 Native Build (x64 Release)
echo ====================================================================
echo.

:: Detect .NET 8+ SDK (prefer user-local SDK if installed, else PATH)
set "DOTNET_EXE="
if exist "%USERPROFILE%\.dotnet\dotnet.exe" (
    for /f "tokens=*" %%V in ('"%USERPROFILE%\.dotnet\dotnet.exe" --list-sdks 2^>nul') do (
        set "DOTNET_EXE=%USERPROFILE%\.dotnet\dotnet.exe"
    )
)
if not defined DOTNET_EXE (
    where dotnet >nul 2>&1
    if !errorlevel! equ 0 (
        for /f "tokens=*" %%V in ('dotnet --list-sdks 2^>nul') do (
            set "DOTNET_EXE=dotnet"
        )
    )
)

if not defined DOTNET_EXE (
    echo [ERROR] .NET 8 SDK tidak ditemukan di sistem ini.
    echo         Silakan install .NET 8 SDK dari: https://dotnet.microsoft.com/download/dotnet/8.0
    echo.
    exit /b 1
)

echo [INFO] Menggunakan .NET CLI : %DOTNET_EXE%
for /f "tokens=*" %%S in ('"%DOTNET_EXE%" --version 2^>nul') do echo [INFO] Versi .NET SDK       : %%S
echo.

if "%DO_CLEAN%"=="1" (
    echo [1/4] Membersihkan folder bin ^& obj...
    if exist "%ROOT%WinDiagPro\bin" rmdir /s /q "%ROOT%WinDiagPro\bin"
    if exist "%ROOT%WinDiagPro\obj" rmdir /s /q "%ROOT%WinDiagPro\obj"
)

if "%DO_PUBLISH%"=="1" (
    echo [2/4] Restore paket NuGet ^(Self-Contained win-x64^)...
    "%DOTNET_EXE%" restore "%PROJ%" -r win-x64 -p:SelfContained=true
    if errorlevel 1 (
        echo.
        echo [ERROR] Restore paket NuGet gagal! Periksa koneksi internet atau nuget.config.
        exit /b 1
    )

    echo.
    echo [3/4] Mem-publish rilis portabel Self-Contained ^(tanpa perlu install .NET 8^) ke: %DIST_DIR%
    if exist "%DIST_DIR%" rmdir /s /q "%DIST_DIR%"
    "%DOTNET_EXE%" publish "%PROJ%" -c Release -p:Platform=x64 -r win-x64 --self-contained true -o "%DIST_DIR%" --no-restore
    if errorlevel 1 (
        echo.
        echo [ERROR] Publish gagal!
        exit /b 1
    )
    set "OUT_EXE=%DIST_DIR%\WinDiagPro.exe"
) else (
    echo [2/4] Restore paket NuGet...
    "%DOTNET_EXE%" restore "%PROJ%" -r win-x64
    if errorlevel 1 (
        echo.
        echo [ERROR] Restore paket NuGet gagal! Periksa koneksi internet atau nuget.config.
        exit /b 1
    )

    echo.
    echo [3/4] Mengompilasi WinDiagPro ^(Release ^| x64^)...
    "%DOTNET_EXE%" build "%PROJ%" -c Release -p:Platform=x64 --no-restore
    if errorlevel 1 (
        echo.
        echo [ERROR] Kompilasi gagal!
        exit /b 1
    )
)

echo.
echo [4/4] Verifikasi hasil build...
if not exist "%OUT_EXE%" (
    echo [ERROR] File output tidak ditemukan: %OUT_EXE%
    exit /b 1
)

echo.
echo ====================================================================
echo   BUILD SUKSES (Release x64)
echo   Output : %OUT_EXE%
echo ====================================================================
echo.

if "%DO_RUN%"=="1" (
    echo [INFO] Menjalankan WinDiag Pro...
    start "" "%OUT_EXE%"
)

:: Pause only when launched via Explorer double-click (no arguments + cmd /c ""path\build.bat"")
if "%~1"=="" (
    set "CMDLINE_CHK=!cmdcmdline!"
    echo !CMDLINE_CHK! | find /I "/c """"" >nul 2>&1
    if !errorlevel! equ 0 pause
)

endlocal
exit /b 0
