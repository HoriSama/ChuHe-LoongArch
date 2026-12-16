@echo off
cd /d "%~dp0"
"C:\Program Files\Unity\Hub\Editor\2022.3.62f3\Editor\Unity.exe" -batchmode -quit -projectPath "%CD%\UnityCar" -executeMethod Make.Build -logFile "%CD%\logs\unity.txt"
