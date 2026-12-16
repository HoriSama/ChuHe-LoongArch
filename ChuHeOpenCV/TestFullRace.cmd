@echo off
cd /d "%~dp0"
python launch.py cv audit
if errorlevel 1 pause
