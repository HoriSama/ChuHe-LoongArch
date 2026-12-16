@echo off
setlocal
pushd "%~dp0"
if exist "%ProgramFiles%\Webots\msys64\ucrt64\bin\g++.exe" goto webots
where cl.exe >nul 2>nul
if errorlevel 1 (
  if exist "%ProgramFiles%\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat" (
    call "%ProgramFiles%\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat"
  ) else (
    echo Run build_cpp.cmd from an x64 Native Tools Command Prompt for Visual Studio.
    exit /b 1
  )
)
cl /nologo /EHsc /std:c++17 /O2 /MT receiver.cpp ws2_32.lib
goto end
:webots
set "PATH=%ProgramFiles%\Webots\msys64\ucrt64\bin;%ProgramFiles%\Webots\msys64\ucrt64\bin\cpp;%PATH%"
g++ -std=c++17 -O2 -static -s receiver.cpp -o receiver.exe -lws2_32
:end
popd
