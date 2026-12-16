@echo off
cd /d "%~dp0"
python launch.py series
exit /b %errorlevel%
