# Regenerates lib/refs/*.dll — metadata-only reference assemblies (stubs, no code) for non-Unity game dependencies.
# Unity modules come from NuGet. The plugin builds anywhere (GitHub Actions) without the game installed.
# Run after a game update that changes these APIs. Needs: dotnet tool install -g JetBrains.Refasmer.CliTool
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File scripts\update-refs.ps1 [-GameDir <path>]
param([string]$GameDir = "C:\Fun\Steam\steamapps\common\Am I Nima")
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$managed = Join-Path $GameDir "Am I Nima_Data\Managed"
if (-not (Test-Path (Join-Path $managed "Assembly-CSharp.dll"))) { throw "Game not found: $managed" }
$out = Join-Path $root "lib\refs"
$names = Get-Content (Join-Path $out "refs.txt") | Where-Object { $_ -and -not $_.StartsWith("#") }
$tmp = Join-Path $env:TEMP "nimatranslation-refs"
if (Test-Path $tmp) { Remove-Item $tmp -Recurse -Force }
New-Item -ItemType Directory -Force $tmp | Out-Null
$files = $names | ForEach-Object { Join-Path $managed "$_.dll" }
& refasmer -q -c --omit-non-api-members=true -O $tmp @files
if ($LASTEXITCODE -ne 0) { throw "refasmer failed ($LASTEXITCODE)" }
foreach ($n in $names) {
    $f = Join-Path $tmp "$n.dll"
    if (-not (Test-Path $f)) { throw "refasmer did not produce $n.dll" }
    Copy-Item $f (Join-Path $out "$n.dll") -Force
}
Remove-Item $tmp -Recurse -Force
Write-Host "Updated $($names.Count) reference assemblies in $out"
