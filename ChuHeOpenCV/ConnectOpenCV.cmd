@echo off
cd /d "%~dp0"
python -B Clients\autopilot.py  --snapshots
if errorlevel 1 pause
