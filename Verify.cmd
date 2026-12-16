@echo off
setlocal
cd /d "%~dp0"
python -c "import sys;assert sys.version_info>=(3,11)" || goto failed
set "Q=C:\Program Files\qemu"
for %%F in ("%Q%\qemu-system-loongarch64.exe" "%Q%\share\edk2-loongarch64-code.fd" "vm\base" "vm\linux" "vm\vision.qcow2" "ChuHeOpenCV\Fusion\servo" "ChuHeOpenCV\Build\ChuHe.exe" "ChuHeOpenCV\Windows\ChassisMonitor.exe" "ChuHeOpenCV\Fusion\Vision\mission.hpp" "ChuHeOpenCV\Fusion\Vision\frame.hpp" "ChuHeOpenCV\Assets\Scripts\LoongRGB.cs" "ChuHeOpenCV\Tests\performance.py" "ChuHeOpenCV\Tests\stress.py" "ChuHeOpenCV\Tests\stress.html" "ChuHeOpenCV\Tests\stress_case.html" "ChuHeOpenCV\Tests\StressGeometry.cs" "ChuHeOpenCV\TestStress.cmd" "ChuHeOpenCV\Tests\stress_worker.py" "ChuHeOpenCV\Tests\stress_ui.py") do if not exist %%F (
 echo Missing %%F
 goto failed
)
"%Q%\qemu-system-loongarch64.exe" -machine help | findstr /L "virt-11.2" || goto failed
"%Q%\qemu-system-loongarch64.exe" -cpu help | findstr /I "la464" || goto failed
echo VERIFY_OK
exit /b 0
:failed
echo See INSTALL.md
pause
exit /b 1
