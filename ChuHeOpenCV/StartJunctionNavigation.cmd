@echo off
setlocal
cd /d "%~dp0"
set "CHUHE_NAV=junction"
python launch.py loongcv dual seed 377
if not errorlevel 1 exit /b 0
pause
exit /b 1
