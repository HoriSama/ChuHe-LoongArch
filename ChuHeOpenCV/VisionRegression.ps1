$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$mono='C:\Program Files\Unity\Hub\Editor\2022.3.62f3\Editor\Data\MonoBleedingEdge'
python -c "import cv2; [cv2.cvtColor(cv2.imread('Samples/OpenCV/'+n+'_rgb.png'),cv2.COLOR_BGR2RGB).tofile('Logs/'+n+'.rgb') for n in ['red','last']]"
if($LASTEXITCODE){exit 1}
$files=Get-ChildItem Assets/Scripts/*.cs | Where-Object Name -notin 'Lab.cs','LoongDrive.cs'
& "$mono\bin\mono.exe" "$mono\lib\mono\4.5\csc.exe" /nologo /out:Tests/VisionRegression.exe $files.FullName Tests/VisionRegression.cs
if($LASTEXITCODE){exit 1}
& "$mono\bin\mono.exe" Tests/VisionRegression.exe @args
exit $LASTEXITCODE
