@echo off
setlocal
cd /d "%~dp0"
python -B -u -X utf8 Fusion\RealCamera\preview.py
if errorlevel 1 (
 echo Check Fusion\Board\board.local.json and the Unity build.
 pause
 exit /b 1
)
