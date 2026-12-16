@echo off
setlocal
cd /d "%~dp0"
set "CHUHE_NAV=v36"
python launch.py loongcv dual seed 317
if not errorlevel 1 exit /b 0
:failed
pause
exit /b 1
