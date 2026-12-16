@echo off
setlocal
cd /d "%~dp0"
set "CHUHE_NAV=v36"
set "CHUHE_DISPLACEMENT_DEMO="
set "CHUHE_RECOVERY_TEST="
set "CHUHE_POSE_TEST="
set "CHUHE_KING="
python -B -X utf8 Tests/nav_unit.py || goto failed
python -B -X utf8 launch.py loongcv audit cv-fault-plan || goto failed
python -B -X utf8 Tests/loong_planner.py %* || goto failed
exit /b 0
:failed
pause
exit /b 1
