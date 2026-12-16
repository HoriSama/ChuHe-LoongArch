@echo off
setlocal
cd /d "%~dp0"
start "" pythonw.exe -B Tests\king_launch.py
