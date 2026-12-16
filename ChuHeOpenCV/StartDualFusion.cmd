@echo off
cd /d "%~dp0"
python launch.py cv dual
if errorlevel 1 pause
