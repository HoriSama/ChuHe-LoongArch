@echo off
setlocal
cd /d "%~dp0"
python -B -X utf8 Fusion\Board\race.py %*
if errorlevel 1 (
  echo Board race failed. Check Fusion\Board\runs and Fusion\Board\board.local.json.
  pause
  exit /b 1
)
