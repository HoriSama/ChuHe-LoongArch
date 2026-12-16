@echo off
setlocal
cd /d "%~dp0"
python -B Tests/king_checks.py || goto failed
set "CHUHE_KING=cycle"
python -B -X utf8 Tests/nav_series.py manual v36 120+12 || goto failed
exit /b 0
:failed
pause
exit /b 1
