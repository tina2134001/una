@echo off
setlocal
cd /d "%~dp0"
if exist "smooth-cat.exe" (
    echo smooth-cat.exe already exists. Move it elsewhere before rebuilding.
    pause
    exit /b 1
)
where cargo >nul 2>&1
if errorlevel 1 (
    echo Rust and the Visual Studio C++ Build Tools are required.
    echo Install Rust from https://rustup.rs/ and C++ Build Tools with Windows SDK.
    pause
    exit /b 1
)
cargo build --release --locked -p smooth-shell --target x86_64-pc-windows-msvc
if errorlevel 1 (
    echo Build failed. No executable will be copied.
    pause
    exit /b 1
)
copy /-Y "target\x86_64-pc-windows-msvc\release\smooth.exe" "smooth-cat.exe"
if errorlevel 1 (
    echo Copy failed.
    pause
    exit /b 1
)
echo Build complete: smooth-cat.exe
echo No program has been launched or installed.
pause
