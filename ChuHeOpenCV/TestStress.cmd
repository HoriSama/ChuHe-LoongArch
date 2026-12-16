@echo off
setlocal
cd /d "%~dp0"
if "%~1"=="" (
  start "" pythonw.exe -B -X utf8 Tests\stress_ui.py
  exit /b
)
python -B -X utf8 Tests/stress.py %*
if errorlevel 1 (
  pause
  exit /b 1
)
if "%~1"=="" pause
