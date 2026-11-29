# Builds ScriptHook VI (github.com/modpapi/scripthook-vi) on this PC and puts it next to the game.
#
# ScriptHook VI is someone else's project and its code has no licence, so Xvoid does not ship it: this script
# fetches it from its author's repository and builds it here, for your own use with your own copy of the game.
# What this script changes on your copy of the source (the menu key and colours) is listed below and logged.
#
# Needs: git, CMake, and Visual Studio 2022 or newer (or its Build Tools) with "Desktop development with C++".
# Windows PowerShell 5.1 and PowerShell 7 both run it.

[CmdletBinding()]
param(
    # The folder that holds game_scarlett_master.exe.
    [Parameter(Mandatory = $true)][string]$GameFolder,
    # The commit of modpapi/scripthook-vi this was written against. Newer ones may work; this is the one known to.
    [string]$Commit = '57b1946d1a72ef055766ac76f2145151ee53feb6',
    # ViceCity: neon pink and cyan on dark purple. Stock: the author's colours.
    [ValidateSet('ViceCity', 'Stock')][string]$Theme = 'ViceCity',
    # The key that opens the trainer. The author's own is F4.
    [ValidateSet('F8', 'F4')][string]$Key = 'F8',
    [string]$Work = (Join-Path $env:LOCALAPPDATA 'Xvoid Launcher\scripthook-vi'),
    # Without this the window waits for Enter at the end, so the last lines can be read.
    [switch]$NoPause
)

$ErrorActionPreference = 'Stop'
$Repo = 'https://github.com/modpapi/scripthook-vi'
$Build = '1794606036'   # the native table's id for game_scarlett_master.exe 1.0.2.1

function Step([string]$text) { Write-Host ''; Write-Host ('== ' + $text) -ForegroundColor Magenta }
function Note([string]$text) { Write-Host ('   ' + $text) -ForegroundColor Cyan }
function Warn([string]$text) { Write-Host ('   ! ' + $text) -ForegroundColor Yellow }

# Runs a program and stops when it fails (PowerShell does not, by itself, for programs).
function Run([string]$exe, [string[]]$arguments) {
    # git and the build tools print progress on stderr; Windows PowerShell 5.1 would take that for a failure.
    $before = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { & $exe @arguments } finally { $ErrorActionPreference = $before }
    if ($LASTEXITCODE -ne 0) { throw ("$exe " + ($arguments -join ' ') + " failed with exit code $LASTEXITCODE") }
}

# Replaces one exact piece of text in a file; says so when the author's file no longer has it.
function Patch([string]$file, [string]$old, [string]$new, [string]$what) {
    $text = [System.IO.File]::ReadAllText($file)
    if (-not $text.Contains($old)) { Warn ("not changed: $what (the source differs from the one this was written against)"); return }
    [System.IO.File]::WriteAllText($file, $text.Replace($old, $new), (New-Object System.Text.UTF8Encoding($false)))
    Note ("changed: $what")
}

try {
    Step 'Checking this PC'

    $exe = Join-Path $GameFolder 'game_scarlett_master.exe'
    if (-not (Test-Path -LiteralPath $exe)) { throw "game_scarlett_master.exe is not in $GameFolder. Choose the game folder in the launcher first." }
    $manifest = Join-Path $GameFolder 'MicrosoftGame.Config'
    if ((Test-Path -LiteralPath $manifest) -and -not ((Get-Content -LiteralPath $manifest -Raw) -match '1\.0\.2\.1')) {
        Warn 'This does not look like game version 1.0.2.1, the one ScriptHook VI is made for. It may not hook; shvi\shvi.log will say.'
    }

    if (-not (Get-Command git -ErrorAction SilentlyContinue)) { throw 'git was not found. Install it (winget install Git.Git), then run this again.' }

    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    $vs = $null
    if (Test-Path -LiteralPath $vswhere) {
        $vs = (& $vswhere -latest -products '*' -requires 'Microsoft.VisualStudio.Component.VC.Tools.x86.x64' -property installationPath | Select-Object -First 1)
    }
    if (-not $vs) {
        throw 'Visual Studio with the C++ tools was not found. Install "Visual Studio Build Tools" (winget install Microsoft.VisualStudio.2022.BuildTools) and tick "Desktop development with C++", then run this again.'
    }
    Note "Visual Studio: $vs"

    # The generator is named outright: left to itself CMake takes whatever its own build defaults to (a MinGW CMake
    # on the PATH picks Ninja, which cannot take the x64 platform and has no compiler here).
    $vsVersion = (& $vswhere -latest -products '*' -requires 'Microsoft.VisualStudio.Component.VC.Tools.x86.x64' -property installationVersion | Select-Object -First 1)
    $generator = switch ([int]($vsVersion.Split('.')[0])) {
        18 { 'Visual Studio 18 2026' }
        17 { 'Visual Studio 17 2022' }
        16 { 'Visual Studio 16 2019' }
        default { throw "Visual Studio $vsVersion is not one this knows. Visual Studio 2022 or newer is needed." }
    }
    Note "Generator: $generator"

    # A CMake that knows that generator: Visual Studio's own, Kitware's, then any on the PATH (MinGW builds included).
    $candidates = @(
        (Join-Path $vs 'Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe'),
        (Join-Path $env:ProgramFiles 'CMake\bin\cmake.exe')
    )
    foreach ($found in @(Get-Command cmake -All -ErrorAction SilentlyContinue)) { $candidates += $found.Source }
    $cmake = $null
    foreach ($candidate in $candidates) {
        if (-not $candidate -or -not (Test-Path -LiteralPath $candidate)) { continue }
        $help = (& $candidate --help) -join "`n"
        if ($help.Contains($generator)) { $cmake = $candidate; break }
    }
    if (-not $cmake) { throw "No CMake that can make a '$generator' project was found. Install Kitware's (winget install Kitware.CMake), then run this again." }
    Note "CMake: $cmake"

    Step "Fetching ScriptHook VI at $($Commit.Substring(0, 7))"
    New-Item -ItemType Directory -Force -Path $Work | Out-Null
    if (-not (Test-Path -LiteralPath (Join-Path $Work '.git'))) {
        Run 'git' @('-C', $Work, 'init', '-q')
        Run 'git' @('-C', $Work, 'remote', 'add', 'origin', $Repo)
    }
    Run 'git' @('-C', $Work, 'fetch', '--depth', '1', 'origin', $Commit)
    # Back to the author's files first, so the changes below are applied to the same text every time.
    Run 'git' @('-C', $Work, 'checkout', '-q', '--force', 'FETCH_HEAD')

    Step "Menu: $Key to open, $Theme colours"
    $ui = Join-Path $Work 'sdk\include\shvi\ui.hpp'
    if ($Key -eq 'F8') {
        Patch $ui 'std::vector<std::uint32_t> open{vk::F4};' 'std::vector<std::uint32_t> open{0x77};  // F8 (Xvoid)' 'menu key F4 -> F8'
    }
    if ($Theme -eq 'ViceCity') {
        Patch $ui 'Color accent{236, 72, 153, 255};' 'Color accent{255, 46, 151, 255};' 'accent: hot pink'
        Patch $ui 'Color header{14, 14, 20, 240}, sub{0, 0, 0, 225}, background{8, 8, 12, 200}, highlight{236, 72, 153, 235};' `
                  'Color header{44, 8, 74, 245}, sub{20, 4, 44, 235}, background{14, 6, 30, 215}, highlight{255, 46, 151, 235};' 'header, background and highlight: deep purple and pink'
        Patch $ui 'sectionText{236, 72, 153, 255}' 'sectionText{0, 229, 255, 255}' 'section headings: cyan'
        Patch $ui 'Color switchOn{52, 211, 153, 255}' 'Color switchOn{0, 229, 255, 255}' 'switches that are on: cyan'
    }

    # The Fun rows (explosive and fire bullets and punches) are Xvoid's own code, xvoid_fun.inc beside this script. It is added to the
    # trainer's source as one #include and one menu group; the author's files are otherwise left as they are.
    $funDone = $false
    Step 'Fun rows: explosive and fire bullets and punches'
    $trainerDir = Join-Path $Work 'samples\trainer'
    $hpp = Join-Path $trainerDir 'trainer.hpp'
    $funSource = Join-Path $PSScriptRoot 'xvoid_fun.inc'
    if (Test-Path -LiteralPath $funSource) {
        Copy-Item -LiteralPath $funSource -Destination (Join-Path $trainerDir 'xvoid_fun.inc') -Force
        $hpp = Join-Path $trainerDir 'trainer.hpp'
        $groupAt = '{C::Weapons, "Ammo", {"weapon.infclip",'
        $groupNew = '{C::Weapons, "Fun", {"fun.explobullets", "fun.firebullets", "fun.explopunch", "fun.firepunch", "fun.blasttype", "fun.firetype", "fun.blastsize", "fun.range"}},' + "`n            " + $groupAt
        Patch $hpp $groupAt $groupNew 'Weapons page: a Fun group at the top'
        $hookAt = '[](Ctx& c, Feature& f) { A::SET_PED_DROPS_WEAPONS_WHEN_DEAD(c.ped, 0, !f.on); });'
        Patch $hpp $hookAt ($hookAt + "`n" + '#include "xvoid_fun.inc"') 'Weapons page: the Fun features'
        $funDone = (Get-Content -LiteralPath $hpp -Raw).Contains('#include "xvoid_fun.inc"')
    } else {
        Warn 'xvoid_fun.inc is not next to this script, so the Fun rows were left out'
    }

    # The driving switch: Xvoid's xvoid_drive.hpp passes "the player is in a vehicle" (which the trainer works out every frame anyway) on to the
    # engine, so the mouse and keyboard can have other keys in a car (Settings, Keys). It is included in place of <cstdlib>, which it includes
    # itself, and called once where the trainer's own context is refreshed.
    $driveDone = $false
    Step 'Driving keys: telling the engine when you are in a vehicle'
    $driveSource = Join-Path $PSScriptRoot 'xvoid_drive.hpp'
    if (Test-Path -LiteralPath $driveSource) {
        Copy-Item -LiteralPath $driveSource -Destination (Join-Path $trainerDir 'xvoid_drive.hpp') -Force
        $includeAt = '#include <cstdlib>'
        Patch $hpp $includeAt '#include "xvoid_drive.hpp"' 'the trainer includes xvoid_drive.hpp (which includes <cstdlib>)'
        $tickAt = 'if (!Valid(ctx_.ped)) return;'
        Patch $hpp $tickAt ('xvoid_drive::Publish(ctx_.inVehicle);' + "`n        " + $tickAt) 'every frame: the engine is told whether the player is in a vehicle'
        $driveText = Get-Content -LiteralPath $hpp -Raw
        $driveDone = $driveText.Contains('#include "xvoid_drive.hpp"') -and $driveText.Contains('xvoid_drive::Publish(ctx_.inVehicle);')
    } else {
        Warn 'xvoid_drive.hpp is not next to this script, so the engine will not be told when you are in a vehicle'
    }

    # The LEONIDA-X menu: Xvoid's own xvoid_leonida.inc, a curated menu (player, character, vehicle, weapons, world, hotkeys) built from
    # the trainer's own rows plus new ones. It touches the trainer in a dozen single-line places (a category, one include inside the class,
    # one call in Register and one in BuildMenu, and four lines in the plugin for keys, the frame loop, menu rebuilds and the title). It is
    # all or nothing: if any of those lines is not in the author's file any more, none of it is added and the plain trainer is built.
    $leonidaDone = $false
    Step 'LEONIDA-X menu: player, character, vehicle, weapons, world, hotkeys'
    $leonidaSource = Join-Path $PSScriptRoot 'xvoid_leonida.inc'
    $mainCpp = Join-Path $trainerDir 'trainer_main.cpp'
    if (Test-Path -LiteralPath $leonidaSource) {
        $enumAt = 'enum class Category { Player, Weapons, Vehicle, Spawn, Teleport, Time, Weather, World, Misc, Count };'
        $namesAt = 'static const char* n[] = {"PLAYER", "WEAPONS", "VEHICLE", "SPAWN", "TELEPORT", "TIME", "WEATHER", "WORLD", "MISC"};'
        $titlesAt = 'static const char* const kTitles[] = {"Player", "Weapons", "Vehicle", "Spawn", "Teleport", "Time", "Weather", "World", "Misc"};'
        $hintsAt = '"Camera, screen effects, radio, logging"};'
        $buildAt = '        Page& set = menu.AddPage("SETTINGS");'
        $memberAt = '    Ref lastSpawned_{};'
        $stdAt = '#include <cstring>'
        $registerAt = '[](Ctx& c, Feature& f) { A::SET_PED_DROPS_WEAPONS_WHEN_DEAD(c.ped, 0, !f.on); });'
        $keyAt = 'void OnKey(std::uint32_t vk, int isDown, void* user) {'
        $loopAt = '        t.Tick();'
        $rebuildAt = 'if (!built || usable != lastUsable || lastExperimental != t.settings.allowExperimental) {'
        $titleAt = 'std::make_unique<ui::Menu>("VI TRAINER")'
        $hppText = [System.IO.File]::ReadAllText($hpp)
        $mainText = [System.IO.File]::ReadAllText($mainCpp)
        $missing = @(@($enumAt, $namesAt, $titlesAt, $hintsAt, $buildAt, $memberAt, $stdAt, $registerAt) | Where-Object { -not $hppText.Contains($_) })
        $missing += @(@($keyAt, $loopAt, $rebuildAt, $titleAt) | Where-Object { -not $mainText.Contains($_) })
        if ($missing.Count -gt 0) {
            Warn ('the LEONIDA-X menu was left out: the source differs from the one this was written against (' + $missing.Count + ' line(s) not found)')
        } else {
            $leonidaDest = Join-Path $trainerDir 'xvoid_leonida.inc'
            Copy-Item -LiteralPath $leonidaSource -Destination $leonidaDest -Force
            if ($Key -eq 'F4') { Patch $leonidaDest 'kXvoidMenuVk = 0x77;' 'kXvoidMenuVk = 0x73;' 'LEONIDA-X: the menu key is F4 (never wanted moves to F8)' }
            Patch $hpp $enumAt $enumAt.Replace('Misc, Count', 'Misc, Leonida, Count') 'a LEONIDA-X category'
            Patch $hpp $namesAt $namesAt.Replace('"MISC"}', '"MISC", "LX FEATURES"}') 'its page name'
            Patch $hpp $titlesAt $titlesAt.Replace('"Misc"}', '"Misc", "LX features"}') 'its menu entry'
            Patch $hpp $hintsAt ('"Camera, screen effects, radio, logging",' + "`n" + '                                             "Every LEONIDA-X row in one list"};') 'its hint'
            Patch $hpp $buildAt ('        BuildLeonidaPage(menu);' + "`n" + $buildAt) 'the LEONIDA-X menu is built first'
            Patch $hpp $memberAt ($memberAt + "`n" + '#include "xvoid_leonida.inc"') 'the LEONIDA-X code is part of the trainer class'
            Patch $hpp $stdAt ('#include <atomic>' + "`n" + $stdAt + "`n" + '#include <mutex>') 'standard headers it needs'
            Patch $hpp $registerAt ($registerAt + "`n" + '        RegisterLeonida();') 'its rows are registered'
            Patch $mainCpp $keyAt ($keyAt + "`n" + '    trainer::Trainer::XvoidKey(vk, isDown);') 'plugin: keys go to the hotkeys'
            Patch $mainCpp $loopAt ($loopAt + "`n" + '        t.XvoidHotkeys(menu->IsOpen());') 'plugin: hotkeys run every frame'
            Patch $mainCpp $rebuildAt 'if (!built || usable != lastUsable || lastExperimental != t.settings.allowExperimental || t.XvoidTakeDirty()) {' 'plugin: the menu is rebuilt when a list changed'
            Patch $mainCpp $titleAt 'std::make_unique<ui::Menu>("LEONIDA-X")' 'plugin: the menu is called LEONIDA-X'
            $leonidaDone = (Get-Content -LiteralPath $hpp -Raw).Contains('#include "xvoid_leonida.inc"') -and (Get-Content -LiteralPath $hpp -Raw).Contains('RegisterLeonida();') -and (Get-Content -LiteralPath $mainCpp -Raw).Contains('t.XvoidHotkeys(menu->IsOpen());')
        }
    } else {
        Warn 'xvoid_leonida.inc is not next to this script, so the LEONIDA-X menu was left out'
    }

    Step 'Building (a few minutes the first time)'
    $buildDir = Join-Path $Work 'build'
    $dist = Join-Path $Work 'dist'
    # A folder left by a run with another generator cannot be reused by CMake.
    $cache = Join-Path $buildDir 'CMakeCache.txt'
    if (Test-Path -LiteralPath $cache) {
        $previous = Select-String -LiteralPath $cache -Pattern '^CMAKE_GENERATOR:INTERNAL=(.*)$' | Select-Object -First 1
        if ((-not $previous) -or ($previous.Matches[0].Groups[1].Value -ne $generator)) {
            Note 'removing the build folder an earlier run left with another generator'
            Remove-Item -LiteralPath $buildDir -Recurse -Force
        }
    }
    Run $cmake @('-S', $Work, '-B', $buildDir, '-G', $generator, '-A', 'x64')
    Run $cmake @('--build', $buildDir, '--config', 'Release')
    if (Test-Path -LiteralPath $dist) { Remove-Item -LiteralPath $dist -Recurse -Force }
    Run $cmake @('--install', $buildDir, '--config', 'Release', '--prefix', $dist)

    Step "Installing next to the game ($GameFolder\shvi)"
    $built = Join-Path $dist 'game\shvi'
    if (-not (Test-Path -LiteralPath (Join-Path $built 'shvi_core.dll'))) { throw 'The build finished without shvi_core.dll. Scroll up for the first error.' }
    $target = Join-Path $GameFolder 'shvi'
    New-Item -ItemType Directory -Force -Path $target | Out-Null
    Copy-Item -Path (Join-Path $built '*') -Destination $target -Recurse -Force

    # The trainer offers a feature only when the table binds every native it calls: the full table gives the full set.
    $full = Join-Path $Work "nativedb\db\$Build\native_table_full.json"
    if (Test-Path -LiteralPath $full) {
        New-Item -ItemType Directory -Force -Path (Join-Path $target 'natives') | Out-Null
        Copy-Item -LiteralPath $full -Destination (Join-Path $target "natives\$Build.json") -Force
        Note 'full native table installed'
    } else {
        Warn 'the full native table was not found, so only the basic features will show'
    }

    Set-Content -LiteralPath (Join-Path $target 'xvoid-install.txt') -Value @(
        "ScriptHook VI $Commit",
        "key $Key, theme $Theme",
        "fun $(if ($funDone) { 'yes' } else { 'no' })",
        "drive $(if ($driveDone) { 'yes' } else { 'no' })",
        "leonida $(if ($leonidaDone) { 'yes' } else { 'no' })",
        "built by the Xvoid launcher on $(Get-Date -Format s)"
    )

    Step 'Done'
    Note "In the launcher, turn on Mods > ScriptHook VI, then start the game. Press $Key in the game to open the menu."
    if ($leonidaDone) { Note "LEONIDA-X: the menu is first in the list. Hotkeys: F5 vehicle, F6 weapons, F7 clear wanted, $(if ($Key -eq 'F8') { 'F4' } else { 'F8' }) never wanted, F9 god mode, F10 companion, F11 prop, F12 inspector." }
    Note 'It is for story mode, offline. Keep your saves backed up: it is pre-alpha software and can crash the game.'
    if (-not $NoPause) { Write-Host ''; [void](Read-Host 'Press Enter to close this window') }
    exit 0
}
catch {
    Write-Host ''
    Write-Host ('FAILED: ' + $_.Exception.Message) -ForegroundColor Red
    if (-not $NoPause) { Write-Host ''; [void](Read-Host 'Press Enter to close this window') }
    exit 1
}
