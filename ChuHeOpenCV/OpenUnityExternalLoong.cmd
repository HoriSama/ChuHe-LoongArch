@echo off
setlocal
set "CHUHE_LOONG_EXTERNAL=1"
set "EDITOR=%ProgramFiles%\Unity\Hub\Editor\2022.3.62f3\Editor\Unity.exe"
if not exist "%EDITOR%" (echo Open this folder with Unity Hub 2022.3 & pause & exit /b 1)
echo External LoongArch mode enabled. Unity UDP listener will bind to 0.0.0.0.
start "ChuHe Unity External Loong" "%EDITOR%" -projectPath "%~dp0." -openfile "%~dp0Assets\Scenes\ChuHe.unity"
