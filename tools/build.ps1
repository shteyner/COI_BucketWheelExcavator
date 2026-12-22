param(
    [string]$GameRoot = "C:\Program Files (x86)\Steam\steamapps\common\Captain of Industry",
    [switch]$Install,
    [switch]$Pack
)

$ErrorActionPreference = "Stop"
$project = Split-Path -Parent $PSScriptRoot
$name = "BucketWheelExcavator"
$managed = Join-Path $GameRoot "Captain of Industry_Data\Managed"
$vswhere = "C:\Program Files (x86)\Microsoft Visual Studio\Installer\vswhere.exe"
$msbuild = & $vswhere -latest -products '*' -requires Microsoft.Component.MSBuild -find 'MSBuild/**/Bin/MSBuild.exe'
if (-not $msbuild) { throw "Visual Studio Build Tools were not found" }
$csc = Join-Path (Split-Path -Parent $msbuild) "Roslyn\csc.exe"

$outDir = Join-Path $project "bin"
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$references = @("Mafi.dll", "Mafi.Core.dll", "Mafi.Base.dll", "Mafi.Unity.dll", "UnityEngine.CoreModule.dll", "UnityEngine.UIElementsModule.dll",
    "netstandard.dll", "System.dll", "System.Core.dll") | ForEach-Object { "-reference:$(Join-Path $managed $_)" }
$sources = Get-ChildItem -Path $project -Filter "*.cs" | ForEach-Object { $_.FullName }
& $csc (@("-nologo", "-target:library", "-langversion:latest", "-optimize+", "-out:$(Join-Path $outDir "$name.dll")") +
    $references + "-reference:$(Join-Path $project 'Libs\0Harmony.dll')" + $sources)
if ($LASTEXITCODE -ne 0) { throw "Compilation failed with exit code $LASTEXITCODE" }

$dist = Join-Path $project "dist\$name"
if (Test-Path $dist) { Remove-Item -Recurse -Force $dist }
New-Item -ItemType Directory -Force -Path $dist | Out-Null
Copy-Item (Join-Path $outDir "$name.dll"), (Join-Path $project "Libs\0Harmony.dll"),
    (Join-Path $project "Libs\0Harmony.LICENSE.txt"), (Join-Path $project "manifest.json"), (Join-Path $project "thumbnail.png") $dist
if (Test-Path (Join-Path $project "LICENSE")) { Copy-Item (Join-Path $project "LICENSE") (Join-Path $dist "LICENSE.txt") }
$bundles = Join-Path $project "AssetBundles"
if (-not (Get-ChildItem $bundles -Filter "*.manifest" -ErrorAction SilentlyContinue)) { throw "No asset bundles: run  py -3 model/make.py game" }
Copy-Item (Join-Path $project "Translations") $dist -Recurse
$bundleDist = Join-Path $dist "AssetBundles"
New-Item -ItemType Directory -Force -Path $bundleDist | Out-Null
$bundleFiles = Get-ChildItem $bundles -File | Where-Object { $_.Extension -ne ".manifest" } | Sort-Object Name
$bundleFiles | ForEach-Object { Copy-Item $_.FullName $bundleDist }
# the game reads the bundles in this order and warns without the file
Set-Content -Path (Join-Path $bundleDist "mafi_bundles.manifest") -Value ($bundleFiles | ForEach-Object { $_.Name }) -Encoding ascii
Write-Host "Built: $dist"

if ($Pack) {
    $version = (Get-Content (Join-Path $project "manifest.json") -Raw | ConvertFrom-Json).version
    $archive = Join-Path $project "${name}_$version.zip"
    Compress-Archive -Path $dist -DestinationPath $archive -Force
    Write-Host "Packed: $archive"
}

if ($Install) {
    if (Get-Process | Where-Object { $_.ProcessName -like "Captain*" }) { throw "Close the game first" }
    $installed = Join-Path $env:APPDATA "Captain of Industry\Mods\$name"
    New-Item -ItemType Directory -Force -Path $installed | Out-Null
    $old = Join-Path $installed "AssetBundles"         # a renamed bundle must not stay beside the new one
    if (Test-Path $old) { Remove-Item -Recurse -Force $old }
    Copy-Item (Join-Path $dist "*") $installed -Recurse -Force
    Write-Host "Installed: $installed"
}
