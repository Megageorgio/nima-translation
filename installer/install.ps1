# NimaTranslation: установщик и удалитель переводов «Am I Nima» (запускается через install.cmd / uninstall.cmd)
# NimaTranslation: installer/uninstaller for the "Am I Nima" translations (run via install.cmd / uninstall.cmd)
param([ValidateSet("install", "uninstall")][string]$Mode = "install", [string]$GameDir = "", [switch]$NoPause)
$ErrorActionPreference = "Stop"
try { [Console]::OutputEncoding = [Text.Encoding]::UTF8 } catch {}
$AppId = "3224600"
$src = $PSScriptRoot
$MarkerName = "NimaTranslation-installer.json"
$script:Ru = ([Globalization.CultureInfo]::CurrentUICulture.TwoLetterISOLanguageName -eq "ru")

# T 'по-русски' 'in english'
function T($ru, $en) { if ($script:Ru) { $ru } else { $en } }
function Say($m, $c = "Gray") { Write-Host $m -ForegroundColor $c }
function Test-Game($d) { return [bool]($d -and (Test-Path -LiteralPath (Join-Path $d "Am I Nima.exe"))) }

# Steam: реестр -> libraryfolders.vdf -> appmanifest_3224600.acf -> common\<installdir>
function Find-Game {
    $roots = @()
    $keys = @(@("HKCU:\Software\Valve\Steam", "SteamPath"), @("HKLM:\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"), @("HKLM:\SOFTWARE\Valve\Steam", "InstallPath"))
    foreach ($k in $keys) {
        try { $v = (Get-ItemProperty -Path $k[0] -ErrorAction Stop).($k[1]); if ($v) { $roots += ($v -replace "/", "\") } } catch {}
    }
    $libs = @()
    foreach ($r in ($roots | Select-Object -Unique)) {
        $libs += $r
        $vdf = Join-Path $r "steamapps\libraryfolders.vdf"
        if (Test-Path -LiteralPath $vdf) {
            foreach ($m in [regex]::Matches((Get-Content -LiteralPath $vdf -Raw -Encoding UTF8), '"path"\s+"([^"]+)"')) { $libs += $m.Groups[1].Value.Replace('\\', '\') }
        }
    }
    foreach ($l in ($libs | Select-Object -Unique)) {
        $acf = Join-Path $l "steamapps\appmanifest_$AppId.acf"
        if (-not (Test-Path -LiteralPath $acf)) { continue }
        $mm = [regex]::Match((Get-Content -LiteralPath $acf -Raw -Encoding UTF8), '"installdir"\s+"([^"]+)"')
        if ($mm.Success) {
            $d = Join-Path $l ("steamapps\common\" + $mm.Groups[1].Value)
            if (Test-Game $d) { return $d }
        }
    }
    return $null
}

function Ask-Game {
    Say (T "Не удалось автоматически найти папку игры." "The game folder was not found automatically.") Yellow
    try {
        Add-Type -AssemblyName System.Windows.Forms
        $dlg = New-Object System.Windows.Forms.FolderBrowserDialog
        $dlg.Description = (T "Выберите папку игры «Am I Nima» (там, где лежит Am I Nima.exe)" "Pick the game folder (the one with Am I Nima.exe)")
        if ($dlg.ShowDialog() -eq "OK" -and (Test-Game $dlg.SelectedPath)) { return $dlg.SelectedPath }
    } catch {}
    while ($true) {
        $p = (Read-Host (T "Введите путь к папке игры (пустая строка - отмена)" "Game folder path (empty line - cancel)")).Trim('" ')
        if (-not $p) { return $null }
        if (Test-Game $p) { return $p }
        Say (T "В этой папке нет Am I Nima.exe, попробуйте ещё раз." "No Am I Nima.exe in that folder, try again.") Red
    }
}

function Resolve-Game {
    if ($GameDir) {
        $g = $GameDir.Trim('" ')
        if (Test-Game $g) { return (Resolve-Path -LiteralPath $g).Path }
        throw (T "В указанной папке нет Am I Nima.exe: $g" "No Am I Nima.exe in the given folder: $g")
    }
    $d = Find-Game
    if ($d) { Say (T "Игра найдена: $d" "Game found: $d") Green; return $d }
    if ($NoPause) { throw (T "Папка игры не найдена. Укажите её параметром -GameDir." "Game folder not found. Pass it with -GameDir.") }
    $d = Ask-Game
    if (-not $d) { throw (T "Папка игры не выбрана. Действие отменено." "No game folder chosen. Cancelled.") }
    return $d
}

function Assert-Closed {
    while (Get-Process -Name "Am I Nima" -ErrorAction SilentlyContinue) {
        if ($NoPause) { throw (T "Игра запущена. Закройте её и повторите." "The game is running. Close it and run again.") }
        Say (T "Игра «Am I Nima» сейчас запущена. Закройте её и нажмите Enter (или введите Q и Enter для отмены)." "The game is running. Close it and press Enter (or Q + Enter to cancel).") Yellow
        if ((Read-Host) -match "^[qQйЙ]") { throw (T "Действие отменено." "Cancelled.") }
    }
}

function Read-Marker($game) {
    $p = Join-Path $game $MarkerName
    if (Test-Path -LiteralPath $p) { try { return (Get-Content -LiteralPath $p -Raw -Encoding UTF8 | ConvertFrom-Json) } catch {} }
    return $null
}

function Install-Mod($game) {
    $pluginSrc = Join-Path $src "BepInEx\plugins\NimaTranslation"
    if (-not (Test-Path -LiteralPath (Join-Path $pluginSrc "NimaTranslation.dll"))) {
        throw (T "Рядом с установщиком нет папки BepInEx\plugins\NimaTranslation. Распакуйте архив целиком и запустите install.cmd из распакованной папки." "BepInEx\plugins\NimaTranslation is missing next to the installer. Extract the whole archive and run install.cmd from there.")
    }
    $packs = @(Get-ChildItem -LiteralPath (Join-Path $pluginSrc "languages") -Directory -ErrorAction SilentlyContinue | Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName "strings.json") })
    if ($packs.Count -eq 0) {
        throw (T "В архиве нет ни одного языкового пакета (languages\<код>\strings.json)." "The archive has no language pack (languages\<code>\strings.json).")
    }
    if ((Resolve-Path -LiteralPath $src).Path.TrimEnd('\') -ieq (Resolve-Path -LiteralPath $game).Path.TrimEnd('\')) {
        Say (T "Архив уже распакован прямо в папку игры, отдельная установка не нужна." "The archive is already extracted into the game folder - nothing to install.") Green
        return
    }
    $prev = Read-Marker $game
    $own = [bool]($prev -and $prev.installedBepInEx)
    $bepDir = Join-Path $game "BepInEx"
    if (Test-Path -LiteralPath (Join-Path $bepDir "core\BepInEx.dll")) {
        Say (T "BepInEx уже установлен: ваши файлы и настройки не трогаю, добавляю только плагин." "BepInEx is already installed: your files and settings are kept, only the plugin is added.") Cyan
    } else {
        Say (T "BepInEx не найден, устанавливаю..." "BepInEx not found, installing...") Cyan
        foreach ($n in "winhttp.dll", "doorstop_config.ini", ".doorstop_version", "changelog.txt") {
            $f = Join-Path $src $n
            if (Test-Path -LiteralPath $f) { Copy-Item -LiteralPath $f -Destination $game -Force }
        }
        New-Item -ItemType Directory -Force $bepDir | Out-Null
        Copy-Item -LiteralPath (Join-Path $src "BepInEx\core") -Destination $bepDir -Recurse -Force
        $own = $true
    }
    $plugins = Join-Path $bepDir "plugins"
    New-Item -ItemType Directory -Force $plugins | Out-Null
    $dst = Join-Path $plugins "NimaTranslation"
    if (Test-Path -LiteralPath $dst) { Remove-Item -LiteralPath $dst -Recurse -Force }
    Say (T ("Копирую плагин и языки ({0})..." -f (($packs | ForEach-Object Name) -join ", ")) ("Copying the plugin and languages ({0})..." -f (($packs | ForEach-Object Name) -join ", "))) Cyan
    Copy-Item -LiteralPath $pluginSrc -Destination $plugins -Recurse -Force
    foreach ($n in "NimaTranslation.dll", "README.md") {
        if (-not (Test-Path -LiteralPath (Join-Path $dst $n))) { throw (T "Не удалось скопировать файл: $n" "Cannot copy file: $n") }
    }
    foreach ($p in $packs) {
        foreach ($n in "language.json", "strings.json") {
            if (-not (Test-Path -LiteralPath (Join-Path $dst ("languages\$($p.Name)\$n")))) { throw (T "Не удалось скопировать файл: languages\$($p.Name)\$n" "Cannot copy file: languages\$($p.Name)\$n") }
        }
    }
    [pscustomobject]@{ installedBepInEx = $own; date = (Get-Date).ToString("s") } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $game $MarkerName) -Encoding UTF8
    Say ""
    Say (T "Готово! Запускайте игру (первый запуск с BepInEx идёт чуть дольше)." "Done! Start the game (the first BepInEx start takes a bit longer).") Green
    Say (T "Язык переключается так: Настройки > Экран > выпадающий список «Язык» (он есть и на титульном экране, и в паузе)." "Pick the language in Settings > Display > the language drop-down (on the title screen and in the pause menu).") Green
    Say (T "Ненужные языки можно удалить: BepInEx\plugins\NimaTranslation\languages\<код>." "Languages you do not need can be deleted from BepInEx\plugins\NimaTranslation\languages\<code>.") Gray
}

function Uninstall-Mod($game) {
    $marker = Read-Marker $game
    $bepDir = Join-Path $game "BepInEx"
    $dst = Join-Path $bepDir "plugins\NimaTranslation"
    if (Test-Path -LiteralPath $dst) { Remove-Item -LiteralPath $dst -Recurse -Force; Say (T "Плагин NimaTranslation удалён." "Plugin NimaTranslation removed.") Cyan }
    else { Say (T "Плагин NimaTranslation не найден (уже удалён?)." "Plugin NimaTranslation not found (already removed?).") Yellow }
    foreach ($n in "config\aminima.nimatranslation.cfg", "NimaTranslation-overflow.log", "NimaTranslation-untranslated.log", "NimaTranslation-dev.log", "NimaTranslation-cmd.txt") {
        $f = Join-Path $bepDir $n
        if (Test-Path -LiteralPath $f) { Remove-Item -LiteralPath $f -Force }
    }
    if ($marker -and $marker.installedBepInEx) {
        $plugins = Join-Path $bepDir "plugins"
        $others = @(Get-ChildItem -LiteralPath $plugins -Force -ErrorAction SilentlyContinue)
        if ($others.Count -gt 0) {
            Say (T "BepInEx ставил этот установщик, но в BepInEx\plugins есть другие моды - BepInEx оставлен." "This installer added BepInEx, but BepInEx\plugins has other mods - BepInEx is kept.") Yellow
        } else {
            foreach ($n in "winhttp.dll", "doorstop_config.ini", ".doorstop_version", "changelog.txt") {
                $f = Join-Path $game $n
                if (Test-Path -LiteralPath $f) { Remove-Item -LiteralPath $f -Force }
            }
            if (Test-Path -LiteralPath $bepDir) { Remove-Item -LiteralPath $bepDir -Recurse -Force }
            Say (T "BepInEx удалён (его ставил этот установщик)." "BepInEx removed (this installer added it).") Cyan
        }
    } else {
        Say (T "BepInEx не трогаю: его ставил не этот установщик (или он был до установки)." "BepInEx is kept: this installer did not add it.") Gray
    }
    $m = Join-Path $game $MarkerName
    if (Test-Path -LiteralPath $m) { Remove-Item -LiteralPath $m -Force }
    Say ""
    Say (T "Готово. Переводы удалены, игра будет на английском." "Done. The translations are removed, the game is back in English.") Green
}

try {
    Say (T "Переводы «Am I Nima» (NimaTranslation)" "Am I Nima translations (NimaTranslation)") White
    Say ""
    $game = Resolve-Game
    Assert-Closed
    if ($Mode -eq "install") { Install-Mod $game } else { Uninstall-Mod $game }
    exit 0
} catch {
    Say ""
    Say ((T "Ошибка: " "Error: ") + $_.Exception.Message) Red
    Say (T "Если не получается - установите вручную по инструкции в README_RU.txt." "If it does not work, install manually as described in README.txt.") Yellow
    exit 1
}
