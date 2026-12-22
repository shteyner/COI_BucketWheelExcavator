# Checks of the built mod outside the game. check_patches.cs applies the Harmony patches several times as the game does: a
# renamed or missing game method shows up here, not on game start. check_way.cs drives trucks into their line.
# Runs on Mono, like the game, when a Unity editor is installed.
param([string]$GameRoot = "C:\Program Files (x86)\Steam\steamapps\common\Captain of Industry")
$ErrorActionPreference = "Stop"
$dist = Join-Path (Split-Path -Parent $PSScriptRoot) "dist\BucketWheelExcavator"
$managed = Join-Path $GameRoot "Captain of Industry_Data\Managed"
$mono = Get-ChildItem "$env:ProgramFiles\Unity\Hub\Editor\*\Editor\Data\MonoBleedingEdge\bin\mono.exe" -ErrorAction SilentlyContinue | Select-Object -Last 1
$failed = 0
foreach ($name in "check_patches", "check_way") {
    $exe = Join-Path ([IO.Path]::GetTempPath()) "bwe_$name.exe"
    $references = @()
    if ($name -eq "check_way") { $references = "/r:$managed\Mafi.dll", "/r:$managed\Mafi.Core.dll", "/r:$managed\netstandard.dll" }
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo "/out:$exe" $references (Join-Path $PSScriptRoot "$name.cs")
    if ($LASTEXITCODE -ne 0) { throw "$name.cs does not compile" }
    if ($mono) { & $mono.FullName $exe $dist $managed } else { & $exe $dist $managed }
    if ($LASTEXITCODE -ne 0) { $failed = 1 }
}
exit $failed
