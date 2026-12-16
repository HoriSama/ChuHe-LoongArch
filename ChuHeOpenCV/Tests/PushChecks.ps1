$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot/..
$m='C:\Program Files\Unity\Hub\Editor\2022.3.62f3\Editor\Data\MonoBleedingEdge'
$f=Get-ChildItem Assets/Scripts/*.cs|Where-Object Name -notin 'Lab.cs','LoongDrive.cs'
& "$m/bin/mono.exe" "$m/lib/mono/4.5/csc.exe" /nologo /out:Logs/PushChecks.exe $f.FullName Tests/PushChecks.cs
if($LASTEXITCODE){exit 1}
& "$m/bin/mono.exe" Logs/PushChecks.exe
exit $LASTEXITCODE
