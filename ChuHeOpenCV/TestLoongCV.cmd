@echo off
setlocal
cd /d "%~dp0"
python Fusion/Vision/check.py test
if not errorlevel 1 exit /b 0
:failed
pause
exit /b 1
