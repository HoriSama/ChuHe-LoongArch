@echo off
cd /d "%~dp0"
setlocal
set "ZIG_GLOBAL_CACHE_DIR=%CD%\build\cache"
set "ZIG_LOCAL_CACHE_DIR=%CD%\build\local"
tools\zig-x86_64-windows-0.15.2\zig.exe cc -std=c++17 -fno-exceptions -fno-rtti -O2 -target loongarch64-linux-musl -static src/main.cpp -o build/car || exit /b 1
tools\zig-x86_64-windows-0.15.2\zig.exe cc -std=c++17 -fno-exceptions -fno-rtti -O2 -target x86_64-windows-gnu src/main.cpp -o build/car.exe || exit /b 1
build\car.exe
