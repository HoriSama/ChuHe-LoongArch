@echo off
cd /d "%~dp0"
python verify.py >logs\summary.txt 2>&1
if errorlevel 1 (type logs\summary.txt & exit /b 1)
type logs\summary.txt
