@echo off
cd /d "%~dp0"
python launch.py dual
if errorlevel 1 pause
