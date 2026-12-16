@echo off
cd /d "%~dp0"
python launch.py cv
if errorlevel 1 pause


