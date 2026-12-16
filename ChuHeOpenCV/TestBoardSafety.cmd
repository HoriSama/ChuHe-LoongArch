@echo off
cd /d "%~dp0"
python -B Tests/board_safety.py
exit /b %errorlevel%
