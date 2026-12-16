@echo off
setlocal
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /utf8output /codepage:65001 /optimize+ /target:winexe /out:Windows\ChassisMonitor.exe /reference:System.Windows.Forms.dll /reference:System.Drawing.dll Windows\ChassisMonitor.cs Assets\Scripts\ChassisTrace.cs Assets\Scripts\MonitorWire.cs
exit /b %errorlevel%
