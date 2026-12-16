$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$mono='C:\Program Files\Unity\Hub\Editor\2022.3.62f3\Editor\Data\MonoBleedingEdge'
$files=Get-ChildItem Assets/Scripts/*.cs | Where-Object Name -notin 'Lab.cs','LoongDrive.cs'
& "$mono\bin\mono.exe" "$mono\lib\mono\4.5\csc.exe" /nologo /out:Tests/Checks.exe $files.FullName Tests/Checks.cs
if($LASTEXITCODE){exit 1}
$env:TEMP=(Resolve-Path Logs).Path
$env:TMP=$env:TEMP
& "$mono\bin\mono.exe" Tests/Checks.exe
exit $LASTEXITCODE

