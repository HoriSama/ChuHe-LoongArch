@echo off
cd /d "%~dp0"
python launch.py test || exit /b 1
python safety.py || exit /b 1
pwsh -File OriginalTests.ps1
