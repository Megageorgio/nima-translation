# Builds everything into dist/:
#   NimaTranslation-<ver>.zip        — BepInEx + plugin + all languages + install.cmd (unpack into the game folder or run install.cmd)
#   NimaTranslation-Setup-<ver>.exe  — Windows installer (Inno Setup), finds the game via Steam
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File scripts\build.ps1 [-Version 1.2.3] [-NoSetup] [-SkipBuild]
# Downloads (pinned by SHA256) into .cache/: BepInEx 5 and Inno Setup (portable). Works the same locally and in GitHub Actions.
param([string]$Version, [switch]$NoSetup, [switch]$SkipBuild)
$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$root = Split-Path $PSScriptRoot -Parent
$cache = Join-Path $root ".cache"
$dist = Join-Path $root "dist"
New-Item -ItemType Directory -Force $cache, $dist | Out-Null

$BepInExUrl = "https://github.com/BepInEx/BepInEx/releases/download/v5.4.23.6/BepInEx_win_x64_5.4.23.6.zip"
$BepInExSha = "6c57a714a892efb4e9e1fef63d608a3391f30ec984031c465404e4ee381a0755"
$InnoUrl = "https://github.com/jrsoftware/issrc/releases/download/is-6_7_4/innosetup-6.7.4.exe"
$InnoSha = "a549929319f9120716677c685535ca4671e4b937b5fdc87e2585f32d8eb30e8c"

function Get-Pinned($url, $sha) {
    $f = Join-Path $cache ([IO.Path]::GetFileName($url))
    if (-not (Test-Path $f) -or (Get-FileHash $f -Algorithm SHA256).Hash -ne $sha) {
        Write-Host "Downloading $url"
        Invoke-WebRequest -Uri $url -OutFile $f -UseBasicParsing
        $h = (Get-FileHash $f -Algorithm SHA256).Hash
        if ($h -ne $sha) { Remove-Item $f -Force; throw "SHA256 mismatch for $url`n  expected $sha`n  got      $h" }
    }
    return $f
}

function Write-Text($from, $to) {
    # .cmd: UTF-8 without BOM (cmd breaks on BOM); .ps1/.txt: with BOM (Windows PowerShell 5.1 / Notepad); CRLF everywhere
    $text = [IO.File]::ReadAllText($from, [Text.Encoding]::UTF8)
    $text = ($text -replace "`r`n", "`n") -replace "`n", "`r`n"
    $bom = -not $to.EndsWith(".cmd")
    [IO.File]::WriteAllText($to, $text, (New-Object Text.UTF8Encoding $bom))
}

# ---- version: -Version > tag v1.2.3 (GitHub Actions) > VERSION file (+ "-ci.N" in Actions)
if (-not $Version) {
    if ($env:GITHUB_REF_TYPE -eq "tag" -and $env:GITHUB_REF_NAME -match '^v?(\d+\.\d+\.\d+.*)$') { $Version = $Matches[1] }
    else {
        $vf = Join-Path $root "VERSION"
        $Version = if (Test-Path $vf) { (Get-Content $vf -TotalCount 1).Trim() } else { "0.0.0" }
        if ($env:GITHUB_RUN_NUMBER) { $Version += "-ci.$($env:GITHUB_RUN_NUMBER)" }
    }
}
if ($Version -notmatch '^(\d+)\.(\d+)\.(\d+)') { throw "Bad version '$Version' (expected 1.2.3)" }
$numVersion = "$($Matches[1]).$($Matches[2]).$($Matches[3])"
Write-Host "Version $Version"

# ---- BepInEx 5
$bep = Join-Path $cache "bepinex"
if (-not (Test-Path (Join-Path $bep "BepInEx\core\BepInEx.dll"))) {
    $zip = Get-Pinned $BepInExUrl $BepInExSha
    if (Test-Path $bep) { Remove-Item $bep -Recurse -Force }
    New-Item -ItemType Directory -Force $bep | Out-Null
    Expand-Archive -LiteralPath $zip -DestinationPath $bep
}

# ---- plugin DLL
$out = Join-Path $cache "build"
if (-not $SkipBuild) {
    $proj = Join-Path $root "src\NimaTranslation\NimaTranslation.csproj"
    $buildArgs = @("build", $proj, "-c", "Release", "-o", $out, "/p:Version=$numVersion", "/p:InformationalVersion=$Version", "-nologo")
    & dotnet @buildArgs
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed ($LASTEXITCODE)" }
}
$dll = Join-Path $out "NimaTranslation.dll"
if (-not (Test-Path $dll)) { throw "Plugin DLL not found: $dll" }

# ---- stage = exact layout of the game folder (+ installer scripts at the root)
$stage = Join-Path $cache "stage"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force $stage | Out-Null
Copy-Item (Join-Path $bep "*") $stage -Recurse -Force
$plug = Join-Path $stage "BepInEx\plugins\NimaTranslation"
New-Item -ItemType Directory -Force $plug | Out-Null
Copy-Item $dll $plug
Write-Text (Join-Path $root "docs\TECHNICAL.md") (Join-Path $plug "README.md")

# languages: language.json + strings.json (+ images) from languages/, fonts from the shared fonts/ (with their licences)
$fontFiles = @{}
Get-ChildItem (Join-Path $root "fonts") -Recurse -File | ForEach-Object { $fontFiles[$_.Name] = $_ }
$langs = @()
foreach ($l in Get-ChildItem (Join-Path $root "languages") -Directory) {
    foreach ($n in "language.json", "strings.json") {
        if (-not (Test-Path (Join-Path $l.FullName $n))) { throw "Language $($l.Name): $n missing" }
    }
    $meta = Get-Content (Join-Path $l.FullName "language.json") -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($meta.code -ne $l.Name) { throw "Language $($l.Name): code in language.json is '$($meta.code)'" }
    $dst = Join-Path $plug "languages\$($l.Name)"
    Copy-Item $l.FullName $dst -Recurse
    # diary.json is the source text for scripts/diary, the game does not need it
    Remove-Item (Join-Path $dst "images\diary.json") -ErrorAction SilentlyContinue
    if ($meta.fonts) {
        $fdst = Join-Path $dst "fonts"
        New-Item -ItemType Directory -Force $fdst | Out-Null
        foreach ($p in $meta.fonts.PSObject.Properties) {
            $name = [IO.Path]::GetFileName($p.Value)
            $src = $fontFiles[$name]
            if (-not $src) { throw "Language $($l.Name): font $name not found in fonts/" }
            Copy-Item $src.FullName $fdst -Force
            Get-ChildItem $src.DirectoryName -File | Where-Object { $_.Name -match '^(OFL|LICENSE)' } | Copy-Item -Destination $fdst -Force
        }
    }
    $mb = "{0:N2}" -f ((Get-ChildItem $dst -Recurse -File | Measure-Object Length -Sum).Sum / 1MB)
    Write-Host ("  {0,-6} {1,-20} {2} MB" -f $l.Name, $meta.name, $mb)
    $langs += [pscustomobject]@{ Code = $l.Name; Name = $meta.name }
}
if (-not $langs) { throw "No languages in languages/" }

foreach ($n in "install.cmd", "uninstall.cmd", "install.ps1", "README.txt", "README_RU.txt") {
    Write-Text (Join-Path $root "installer\$n") (Join-Path $stage $n)
}

# ---- zip
$zipOut = Join-Path $dist "NimaTranslation-$Version.zip"
if (Test-Path $zipOut) { Remove-Item $zipOut -Force }
Push-Location $stage
try { tar -a -cf $zipOut . } finally { Pop-Location }
if ($LASTEXITCODE -ne 0) { throw "tar failed" }
Write-Host "Created $zipOut ($("{0:N1}" -f ((Get-Item $zipOut).Length / 1MB)) MB)"

# ---- installer
if (-not $NoSetup) {
    $inno = Join-Path $cache "innosetup"
    $iscc = Join-Path $inno "ISCC.exe"
    if (-not (Test-Path $iscc)) {
        $exe = Get-Pinned $InnoUrl $InnoSha
        $p = Start-Process $exe -ArgumentList "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/CURRENTUSER", "/PORTABLE=1", "/DIR=`"$inno`"" -Wait -PassThru
        if ($p.ExitCode -ne 0 -or -not (Test-Path $iscc)) { throw "Inno Setup install failed ($($p.ExitCode))" }
    }
    # one component per language (all selected by default)
    $inc = Join-Path $cache "langs.iss"
    $lines = @()
    foreach ($l in $langs) {
        $id = "lang_" + ($l.Code -replace '[^A-Za-z0-9]', '_')
        $lines += "Name: `"$id`"; Description: `"$($l.Name) ($($l.Code))`"; Types: full custom"
    }
    $lines += "", "[Files]"
    foreach ($l in $langs) {
        $id = "lang_" + ($l.Code -replace '[^A-Za-z0-9]', '_')
        $lines += "Source: `"{#Stage}\BepInEx\plugins\NimaTranslation\languages\$($l.Code)\*`"; DestDir: `"{#PluginDir}\languages\$($l.Code)`"; Components: $id; Flags: ignoreversion recursesubdirs createallsubdirs"
    }
    [IO.File]::WriteAllLines($inc, $lines, (New-Object Text.UTF8Encoding $true))
    & $iscc /Q "/DAppVersion=$Version" "/DNumVersion=$numVersion.0" "/DStage=$stage" "/DLangs=$inc" "/DOutDir=$dist" (Join-Path $root "installer\setup.iss")
    if ($LASTEXITCODE -ne 0) { throw "ISCC failed ($LASTEXITCODE)" }
    Write-Host "Created $(Join-Path $dist "NimaTranslation-Setup-$Version.exe")"
}
