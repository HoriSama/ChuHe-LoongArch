@echo off
cd /d "%~dp0"
call BuildMonitor.cmd || exit /b 1
"C:\Program Files\Unity\Hub\Editor\2022.3.62f3\Editor\Unity.exe" -batchmode -quit -projectPath "%CD%" -executeMethod LabBuild.Build -logFile "%CD%\Logs\fusion-build.txt"

