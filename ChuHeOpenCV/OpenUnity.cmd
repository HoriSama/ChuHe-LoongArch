@echo off
setlocal
set "EDITOR=%ProgramFiles%\Unity\Hub\Editor\2022.3.62f3\Editor\Unity.exe"
if not exist "%EDITOR%" (echo Open this folder with Unity Hub 2022.3 & pause & exit /b 1)
start "" "%EDITOR%" -projectPath "%~dp0." -openfile "%~dp0Assets\Scenes\ChuHe.unity"
