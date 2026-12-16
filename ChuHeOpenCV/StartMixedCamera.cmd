@echo off
setlocal
cd /d "%~dp0"
set "CHUHE_IMAGING=mixed"
python -B -X utf8 launch.py loongcv dual
if not errorlevel 1 exit /b 0
pause
exit /b 1
