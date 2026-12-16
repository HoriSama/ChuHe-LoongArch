@echo off
cd /d "%~dp0"
python launch.py chassis-test
exit /b %errorlevel%
