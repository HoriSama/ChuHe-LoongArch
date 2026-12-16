@echo off
setlocal
cd /d "%~dp0"
python Fusion/Vision/check.py build
if errorlevel 1 goto failed
call BuildUnity.cmd
if not errorlevel 1 exit /b 0
:failed
pause
exit /b 1
