@echo off
setlocal
cd /d "%~dp0"
python -B -X utf8 Tests/nav_unit.py || goto failed
python -B -X utf8 Fusion/Vision/check.py faults || goto failed
python -B -X utf8 Tests/loong_pose.py || goto failed
exit /b 0
:failed
pause
exit /b 1
