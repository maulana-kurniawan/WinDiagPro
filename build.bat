@echo off
setlocal EnableExtensions EnableDelayedExpansion

:: ============================================================================
::  WinDiag Pro - Pure-Rust Single-Executable Windows Hardware Diagnostics
::  Build Script (x64 Release — Static CRT, Zero External Dependencies)
::
::  Usage:
::    build.bat             -> Build Release x64 single EXE
::    build.bat --clean     -> Clean target\ first, then build Release x64
::    build.bat --run       -> Build Release x64 and launch WinDiagPro.exe
::    build.bat --publish   -> Build and copy standalone EXE to dist\WinDiagPro.exe
:: ============================================================================

title WinDiag Pro - Rust Release Build
set "ROOT=%~dp0"
set "DIST_DIR=%ROOT%dist"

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

:: Prefer rustup user toolchain (~/.cargo/bin) so x86_64-pc-windows-msvc (+crt-static) is used
if exist "%USERPROFILE%\.cargo\bin\cargo.exe" (
    set "PATH=%USERPROFILE%\.cargo\bin;%PATH%"
)

echo.
echo ====================================================================
echo   WinDiag Pro - Pure Rust Single-EXE Build (x64 Release)
echo ====================================================================
echo.

where cargo >nul 2>&1
if errorlevel 1 (
    echo [ERROR] Rust toolchain ^(cargo^) not found.
    echo         Install Rust from: https://rustup.rs/
    echo.
    exit /b 1
)

for /f "tokens=*" %%V in ('rustc --version 2^>nul') do echo [INFO] Rust Compiler : %%V
for /f "tokens=*" %%V in ('cargo --version 2^>nul') do echo [INFO] Cargo         : %%V
echo.

pushd "%ROOT%"

if "%DO_CLEAN%"=="1" (
    echo [1/3] Cleaning target directory...
    cargo clean
    if errorlevel 1 (
        popd
        exit /b 1
    )
)

echo [2/3] Compiling WinDiagPro ^(Release ^| Single Standalone EXE^)...
cargo build --release
if errorlevel 1 (
    echo.
    echo [ERROR] Rust Release build failed!
    popd
    exit /b 1
)

set "OUT_EXE=%ROOT%target\release\WinDiagPro.exe"
if not exist "%OUT_EXE%" (
    echo [ERROR] Expected binary not found: %OUT_EXE%
    popd
    exit /b 1
)

if "%DO_PUBLISH%"=="1" (
    if not exist "%DIST_DIR%" mkdir "%DIST_DIR%"
    copy /Y "%OUT_EXE%" "%DIST_DIR%\WinDiagPro.exe" >nul
    set "OUT_EXE=%DIST_DIR%\WinDiagPro.exe"
)

for %%F in ("%OUT_EXE%") do set "EXE_BYTES=%%~zF"
set /a "EXE_KB=!EXE_BYTES! / 1024"

echo.
echo [3/3] Build verified!
echo ====================================================================
echo   BUILD SUCCESS (Single Standalone EXE — Zero External Deps)
echo   Output : %OUT_EXE%
echo   Size   : !EXE_KB! KB (!EXE_BYTES! bytes)
echo ====================================================================
echo.

if "%DO_RUN%"=="1" (
    echo [INFO] Launching WinDiag Pro...
    start "" "%OUT_EXE%"
)

popd

:: Pause only when launched via Explorer double-click (no arguments + cmd /c ""path\build.bat"")
if "%~1"=="" (
    set "CMDLINE_CHK=!cmdcmdline!"
    echo !CMDLINE_CHK! | find /I "/c """"" >nul 2>&1
    if !errorlevel! equ 0 pause
)

endlocal
exit /b 0
