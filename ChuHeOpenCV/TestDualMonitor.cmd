@echo off
cd /d "%~dp0"
python launch.py dual-test || exit /b 1
python launch.py cv dual-test
exit /b %errorlevel%
