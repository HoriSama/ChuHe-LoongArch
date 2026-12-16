@echo off
setlocal
cd /d "%~dp0"
python -B -X utf8 ReleaseTools/publish.py --identity
if errorlevel 1 (
 git credential-manager github login --username HoriSama --browser || goto failed
)
python -B -X utf8 ReleaseTools/publish.py || goto failed
echo PRIVATE_RELEASE_OK
pause
exit /b 0
:failed
echo Publication incomplete. Check the message above.
pause
exit /b 1
