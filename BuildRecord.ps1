# ENG-52: what was built, and which DLLs a run really used. All game copies share build/, and a later build replaces it.
#  - Build.ps1 removes the build record first and writes it only after everything compiled. No record = no launch.
#  - The hidden launch scripts copy the DLLs with Copy-TeslBuild: it checks them against the record, hashes the COPIES in
#    the game folder and the data files, and writes diagnostic-launch.json. The run record gets the same LaunchId.
#  - Save-DiagnosticEvidence.ps1 saves those records, not what is in build/ by then.
# Builds and launch copies take turns (a lock file in build/; it is free again if a script dies).

$TeslDlls = @('TESL.Offline.Access.dll', 'TESL.Offline.Engine.dll')
$TeslBuildDir = Join-Path $PSScriptRoot 'build'
$TeslBuildRecord = Join-Path $TeslBuildDir 'build-record.json'

function Enter-TeslBuildLock {
    New-Item -ItemType Directory -Path $TeslBuildDir -Force | Out-Null
    $until = [DateTime]::UtcNow.AddSeconds(180)
    while ($true) {
        try { return [IO.File]::Open((Join-Path $TeslBuildDir 'build.lock'), 'OpenOrCreate', 'ReadWrite', 'None') }
        catch [IO.IOException] {
            if ([DateTime]::UtcNow -gt $until) { throw 'Another build or launch copy has held build/build.lock for 3 minutes.' }
            Start-Sleep -Milliseconds 250
        }
    }
}

# "<SHA-256>  <path relative to the checkout>", sorted by path
function Get-TeslFileHashes([string[]]$Paths) {
    $root = $PSScriptRoot.TrimEnd('\') + '\'
    @($Paths | Sort-Object -Unique | ForEach-Object {
        $name = if ($_.StartsWith($root, [StringComparison]::OrdinalIgnoreCase)) { $_.Substring($root.Length) } else { $_ }
        (Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash + '  ' + $name.Replace('\', '/')
    })
}

# One hash for a whole list
function Get-TeslDigest([string[]]$Lines) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try { [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes(($Lines -join "`n")))).Replace('-', '') }
    finally { $sha.Dispose() }
}

function Get-TeslSourceHashes {
    Get-TeslFileHashes @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' -File | Where-Object { $_.Name -notlike '*Harness*' } | ForEach-Object { $_.FullName })
}

# Read by the game at run time: data/ (with the rules file), the test seeds and sample mods in fixtures/, and any $More files
function Get-TeslDataHashes([string[]]$More = @()) {
    $files = @()
    foreach ($folder in @('data', 'fixtures')) {
        $path = Join-Path $PSScriptRoot $folder
        if (Test-Path -LiteralPath $path) { $files += @(Get-ChildItem -LiteralPath $path -Recurse -File | ForEach-Object { $_.FullName }) }
    }
    foreach ($file in $More) {
        if ($file -and (Test-Path -LiteralPath $file -PathType Leaf)) { $files += (Resolve-Path -LiteralPath $file).Path }
    }
    Get-TeslFileHashes $files
}

function Save-TeslJson($Object, [string]$Path) { [IO.File]::WriteAllText($Path, ($Object | ConvertTo-Json -Depth 6)) }

# The commit and changed files, only when this folder is itself the repository (an export has none; a parent's would be wrong)
function Get-TeslGitState {
    $state = [ordered]@{ Commit = ''; Status = @() }
    if (!(Test-Path -LiteralPath (Join-Path $PSScriptRoot '.git'))) {
        $note = Join-Path $PSScriptRoot 'EXPORT-COMMIT.txt'   # written by whoever made the export; the source hashes are the proof
        if (Test-Path -LiteralPath $note) { $state.Commit = 'export of ' + (Get-Content -LiteralPath $note -Raw).Trim() }
        return $state
    }
    $state.Commit = [string](& git -C $PSScriptRoot rev-parse HEAD)
    $state.Status = @(& git -C $PSScriptRoot status --short -- . ':!checkpoints' | ForEach-Object { [string]$_ })
    return $state
}

# Call with the lock held, after a full compile. $SourcesBefore: Get-TeslSourceHashes from before it.
function Write-TeslBuildRecord([string[]]$SourcesBefore, [bool]$BootstrapOnly) {
    $sources = @(Get-TeslSourceHashes)
    if ((Get-TeslDigest $sources) -ne (Get-TeslDigest $SourcesBefore)) { throw 'Source files changed while they were compiled: build again.' }
    $data = @(Get-TeslDataHashes); $git = Get-TeslGitState
    Save-TeslJson ([ordered]@{
        BuiltUtc = [DateTime]::UtcNow.ToString('o'); Commit = $git.Commit; GitStatus = @($git.Status); BootstrapOnly = $BootstrapOnly
        Dlls = @(Get-TeslFileHashes @($TeslDlls | ForEach-Object { Join-Path $TeslBuildDir $_ }))
        SourcesDigest = (Get-TeslDigest $sources); DataDigest = (Get-TeslDigest $data); Sources = $sources; Data = $data
    }) $TeslBuildRecord
}

# Copies the recorded build into a game copy that is not running. Returns the fields for diagnostic-run.json.
# $More: other files this run reads (a mod list, a script).
function Copy-TeslBuild([string]$GameRoot, [string[]]$More = @()) {
    $out = Get-TeslOutDir
    # The last run's records go first, so a refused launch can't be saved as if it were a new run.
    foreach ($name in @('diagnostic-run.json', 'diagnostic-launch.json', 'diagnostic.pid')) {
        $old = Join-Path $out $name
        if (Test-Path -LiteralPath $old) { Remove-Item -LiteralPath $old -Force -Confirm:$false }
    }
    $lock = Enter-TeslBuildLock
    try {
        if (!(Test-Path -LiteralPath $TeslBuildRecord)) { throw 'Launch refused: build/ has no record of a finished build (the last build failed, or it is older than ENG-52). Run Build.ps1.' }
        $build = Get-Content -LiteralPath $TeslBuildRecord -Raw | ConvertFrom-Json
        $launched = @()
        foreach ($dll in $TeslDlls) {
            $from = Join-Path $TeslBuildDir $dll
            $recorded = @($build.Dlls | Where-Object { $_ -like ('*/' + $dll) })
            if ($recorded.Count -ne 1) { throw ('Launch refused: the build record does not list ' + $dll + '.') }
            $expected = $recorded[0].Substring(0, 64)
            if ((Get-FileHash -LiteralPath $from -Algorithm SHA256).Hash -ne $expected) { throw ('Launch refused: ' + $dll + ' in build/ is not the one the build record lists.') }
            $folder = Join-Path $GameRoot $(if ($dll -like '*Access*') { 'BepInEx/patchers/TESLOffline' } else { 'BepInEx/plugins/TESLOffline' })
            New-Item -ItemType Directory -Path $folder -Force | Out-Null
            $to = (Join-Path $folder $dll).Replace('/', '\')
            Copy-Item -LiteralPath $from -Destination $to
            $hash = (Get-FileHash -LiteralPath $to -Algorithm SHA256).Hash
            if ($hash -ne $expected) { throw ('Launch refused: the copy of ' + $dll + ' in the game folder differs from the build.') }
            $launched += [ordered]@{ Hash = $hash; Path = $to }
        }
        # ENG-152: the main game also gets data/ beside the plugin; instances read the checkout through TESL_EVERLASTING_DEV.
        if (!(Get-TeslInstance)) { Copy-TeslPluginData $GameRoot }
    } finally { $lock.Dispose() }
    $data = @(Get-TeslDataHashes $More); $id = [Guid]::NewGuid().ToString('N')
    Save-TeslJson ([ordered]@{
        LaunchId = $id; CopiedUtc = [DateTime]::UtcNow.ToString('o'); LaunchedDlls = $launched
        DataDigest = (Get-TeslDigest $data); Data = $data; Build = $build
    }) (Join-Path $out 'diagnostic-launch.json')
    return @{ LaunchId = $id; Commit = $build.Commit; BuiltUtc = $build.BuiltUtc; EngineDll = $launched[1].Hash; AccessDll = $launched[0].Hash; DataDigest = (Get-TeslDigest $data) }
}
