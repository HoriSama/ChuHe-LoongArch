param([switch]$ChecksOnly)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    $fx = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
    $sdk = Get-ChildItem "$env:ProgramFiles\dotnet\sdk\*\Roslyn\bincore\csc.dll" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $sdk) {throw "Install a .NET SDK (6+)."}
    $refs = @('mscorlib','System','System.Core','System.Drawing','System.Windows.Forms','System.Web.Extensions') |
        ForEach-Object {"/r:$fx\$_.dll"}
    $shared = @(Get-ChildItem Assets/Scripts/*.cs | Where-Object {$_.Name -ne "Lab.cs"} | ForEach-Object {$_.FullName})
    $flags = @('/nologo','/optimize+','/nostdlib+','/langversion:9','/platform:x64','/utf8output')
    New-Item -ItemType Directory -Path Build -Force | Out-Null
    & dotnet $sdk.FullName @flags @refs @shared Tests/Checks.cs /out:Build/Checks.exe
    if ($LASTEXITCODE) {throw "Test build failed."}
    & .\Build\Checks.exe
    if ($LASTEXITCODE) {throw "Checks failed."}
    if (-not $ChecksOnly) {
        $textures = Get-ChildItem Assets/Resources/*.png | ForEach-Object {"/resource:$($_.FullName),$($_.Name)"}
        $preview = @((Get-ChildItem PreviewSource/*.cs).FullName)
        New-Item -ItemType Directory -Path Windows -Force | Out-Null
        & dotnet $sdk.FullName @flags @refs @shared @textures @preview /target:winexe /out:Windows/ChuHePreview.exe
        if ($LASTEXITCODE) {throw "Preview build failed."}
        if (-not (Test-Path Windows/settings.json)) {Copy-Item Tools/settings.json Windows/settings.json}
        Write-Host 'Windows/ChuHePreview.exe built.'
    }
} finally {Pop-Location}
