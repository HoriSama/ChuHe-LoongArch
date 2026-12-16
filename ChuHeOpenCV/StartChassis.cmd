@echo off
cd /d "%~dp0"
python launch.py chassis
exit /b %errorlevel%
