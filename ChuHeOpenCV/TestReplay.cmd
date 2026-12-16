@echo off
setlocal
cd /d "%~dp0"
python -X utf8 replays.py test
if not errorlevel 1 exit /b 0
:failed
pause
exit /b 1
