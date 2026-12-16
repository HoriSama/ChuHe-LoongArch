@echo off
cd /d "%~dp0"
setlocal
set "ZIG_GLOBAL_CACHE_DIR=%CD%\build\cache"
set "ZIG_LOCAL_CACHE_DIR=%CD%\build\local"
set "PATH=%CD%\tools\py\cmake\data\bin;%CD%\tools\py\bin;%PATH%"
cmake -G Ninja -S . -B build\host "-DCMAKE_CXX_COMPILER=%CD%\tools\zig-x86_64-windows-0.15.2\zig.exe;cc;-target;x86_64-windows-gnu" -DCMAKE_CXX_FLAGS="-fno-exceptions -fno-rtti" || exit /b 1
cmake --build build\host || exit /b 1
ctest --test-dir build\host --output-on-failure
