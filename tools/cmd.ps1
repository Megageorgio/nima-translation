# Testing helper: sends commands to the NimaTranslation dev command file and prints the new dev-log lines.
# Usage: tools\cmd.ps1 "click Settings" "shot D:\x.png"   (needs [Debug] CommandFile = true)
param([Parameter(ValueFromRemainingArguments = $true)][string[]]$Commands,
      [string]$GameDir = "C:\Fun\Steam\steamapps\common\Am I Nima", [int]$Wait = 2)
$bep = Join-Path $GameDir "BepInEx"
$cmd = Join-Path $bep "NimaTranslation-cmd.txt"
$log = Join-Path $bep "NimaTranslation-dev.log"
$before = if (Test-Path $log) { (Get-Content $log -Encoding UTF8).Count } else { 0 }
$tmp = "$cmd.tmp"
$lines = @($Commands | ForEach-Object { $_ -split ';' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
[IO.File]::WriteAllLines($tmp, [string[]]$lines, (New-Object Text.UTF8Encoding $false))
Move-Item $tmp $cmd -Force
$t = 0
while ((Test-Path $cmd) -and $t -lt 100) { Start-Sleep -Milliseconds 200; $t++ }
Start-Sleep -Seconds $Wait
if (Test-Path $log) { Get-Content $log -Encoding UTF8 | Select-Object -Skip $before }
