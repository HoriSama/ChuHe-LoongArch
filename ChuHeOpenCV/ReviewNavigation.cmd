@echo off
setlocal
cd /d "%~dp0"
start "" "%~dp0Logs\V36\index.html"
if not errorlevel 1 exit /b 0
:failed
pause
exit /b 1
