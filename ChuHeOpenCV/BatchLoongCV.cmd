@echo off
setlocal
cd /d "%~dp0"
set "CHUHE_SEED=43"
set "CHUHE_N=12"
python launch.py loongcv series
if not errorlevel 1 exit /b 0
:failed
pause
exit /b 1
