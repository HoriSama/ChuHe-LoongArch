@echo off
setlocal
cd /d "%~dp0.."
set "ZIG_GLOBAL_CACHE_DIR=%CD%\build\cache"
set "ZIG_LOCAL_CACHE_DIR=%CD%\build\local"
tools\zig-x86_64-windows-0.15.2\zig.exe cc -std=c++17 -fno-exceptions -fno-rtti -O2 -target loongarch64-linux-musl -static ChuHeOpenCV/Fusion/servo.cpp -o ChuHeOpenCV/Fusion/servo

