# Shared by the development scripts: where the game is installed (the engine checkout can live anywhere outside the
# game folder). Order: the TESL_GAME_ROOT variable, else local-game-root.txt beside
# this file (one line, not in git), else the folder two levels up (the old <game>\.analysis\offline-engine layout).
function Get-TeslGameRoot {
    $candidates = @()
    if ($env:TESL_GAME_ROOT) { $candidates += $env:TESL_GAME_ROOT }
    elseif (Get-TeslInstance) {
        # an instance never falls back to the main game: its own copy or nothing
        $copy = Join-Path (Split-Path $PSScriptRoot -Parent) ('test-installs/dev-instance-' + (Get-TeslInstance))
        if (Test-Path -LiteralPath (Join-Path $copy 'The Elder Scrolls Legends.exe')) { return (Resolve-Path -LiteralPath $copy).Path }
        throw "Instance $(Get-TeslInstance): no game copy at $copy (set TESL_GAME_ROOT)."
    }
    $file = Join-Path $PSScriptRoot 'local-game-root.txt'
    if (Test-Path -LiteralPath $file) { $candidates += (Get-Content -LiteralPath $file -Raw).Trim() }
    $candidates += (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent)
    foreach ($c in $candidates) {
        if ($c -and (Test-Path -LiteralPath (Join-Path $c 'The Elder Scrolls Legends.exe'))) { return (Resolve-Path -LiteralPath $c).Path }
    }
    throw "Game folder not found. Put its path in $file or set TESL_GAME_ROOT."
}

# Tells the engine where this development checkout is (it reads %APPDATA%\TESL Everlasting\dev-root.txt), so a game
# started from the game folder uses this checkout's data and exports, as it did when the checkout lived inside the game.
function Set-TeslDevPointer {
    if (Get-TeslInstance) { return }   # instances get TESL_EVERLASTING_DEV instead; the player's pointer stays on the main checkout
    $dir = Join-Path $env:APPDATA 'TESL Everlasting'
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    [IO.File]::WriteAllText((Join-Path $dir 'dev-root.txt'), $PSScriptRoot)
}

# ENG-152: a main-game deploy puts this checkout's data/ beside the plugin (BepInEx/plugins/TESLOffline/data), as a player's
# install has it, so a game started from Steam finds its data without the dev-root pointer (that pointer can be missing, or
# written only where the game never reads it). The folder is mirrored: files gone from data/ are removed there too.
function Copy-TeslPluginData([string]$gameRoot) {
    $from = Join-Path $PSScriptRoot 'data'
    $to = Join-Path $gameRoot 'BepInEx/plugins/TESLOffline/data'
    if (!(Test-Path -LiteralPath (Join-Path $from 'original-rules'))) { throw "Copy-TeslPluginData: $from has no original-rules." }
    New-Item -ItemType Directory -Path $to -Force | Out-Null
    & robocopy.exe $from $to /MIR /NJH /NJS /NFL /NDL /NP /R:1 /W:1 | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Copy-TeslPluginData: robocopy failed ($LASTEXITCODE) copying $from to $to." }
    $global:LASTEXITCODE = 0
}

# ---- Parallel game instances (TESL_INSTANCE) ----------------------------------------------------------------------
# Unset: the main game, outputs in this checkout, match port 4001 (as before). TESL_INSTANCE=<name>: another full copy of
# the game (TESL_GAME_ROOT, default <TESL-Dev>\test-installs\dev-instance-<name>) with its own outputs in
# instances\<name>\ (run record, pid, Unity log, exports), its own match port, and the dev-root pointer left alone.
# Several instances (and the main game) can then run audits, diagnostics and gauntlets at the same time.
function Get-TeslInstance { if ($env:TESL_INSTANCE) { return $env:TESL_INSTANCE.Trim() } return '' }

function Get-TeslOutDir {
    $name = Get-TeslInstance
    if (!$name) { return $PSScriptRoot }
    if ($name -notmatch '^[A-Za-z0-9-]+$') { throw "TESL_INSTANCE must be letters, digits or '-': $name" }
    $dir = Join-Path $PSScriptRoot ('instances/' + $name)
    New-Item -ItemType Directory -Force -Path (Join-Path $dir 'exports') | Out-Null
    return $dir
}

# The native match listener: TESL_MATCH_PORT, else 4001 for the main game and 4001 + 10 * n for instance n.
function Get-TeslMatchPort {
    if ($env:TESL_MATCH_PORT) { return [int]$env:TESL_MATCH_PORT }
    $name = Get-TeslInstance; $n = 0
    if (!$name) { return 4001 }
    if ([int]::TryParse($name, [ref]$n)) { return 4001 + 10 * $n }
    throw "Instance $name is not a number: set TESL_MATCH_PORT for it."
}

# Environment a script-started game inherits: an instance reads this checkout's data, writes its own exports and listens
# on its own match port. Nothing changes for the main game.
function Set-TeslLaunchEnvironment {
    if (!(Get-TeslInstance)) { return }
    $env:TESL_EVERLASTING_DEV = $PSScriptRoot
    $env:TESL_EVERLASTING_EXPORTS = Join-Path (Get-TeslOutDir) 'exports'
    $env:TESL_MATCH_PORT = [string](Get-TeslMatchPort)
}

# Running processes of THIS game copy (matched by executable path, so other copies may run meanwhile).
function Get-TeslGameProcess([string]$gameRoot) {
    $exe = [IO.Path]::GetFullPath((Join-Path $gameRoot 'The Elder Scrolls Legends.exe'))
    @(Get-CimInstance Win32_Process -Filter "Name='The Elder Scrolls Legends.exe'" | Where-Object {
        $_.ExecutablePath -and [IO.Path]::GetFullPath($_.ExecutablePath) -ieq $exe })
}
