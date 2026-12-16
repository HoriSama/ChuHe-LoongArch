@echo off
cd /d "%~dp0"
python -B -m unittest discover -s Tests -p "test_*.py" || exit /b 1
python launch.py test cv || exit /b 1
python launch.py test || exit /b 1
python safety.py || exit /b 1
pwsh -File VisionRegression.ps1 || exit /b 1
pwsh -File OriginalTests.ps1



