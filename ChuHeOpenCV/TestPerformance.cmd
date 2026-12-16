@echo off
setlocal
cd /d "%~dp0"
python -B -X utf8 Tests/performance.py %*
if not errorlevel 1 exit /b 0
pause
exit /b 1
