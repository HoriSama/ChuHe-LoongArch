@echo off
setlocal
cd /d "%~dp0"
set "CHUHE_NAV=v36"
python -X utf8 -B Tests/nav_unit.py || goto failed
python -X utf8 Tests/nav_series.py manual v36 43+12 155+12
if not errorlevel 1 exit /b 0
:failed
pause
exit /b 1
