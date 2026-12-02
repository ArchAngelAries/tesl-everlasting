param([Parameter(Mandatory=$true)][ValidatePattern('^[a-z0-9-]+$')][string]$Label)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Paths.ps1'); $out = Get-TeslOutDir
$record = Get-Content -LiteralPath (Join-Path $out 'diagnostic-run.json') -Raw | ConvertFrom-Json
$started = if ($record.StartedUtc -is [DateTime]) { $record.StartedUtc.ToUniversalTime() } else { [DateTimeOffset]::Parse([string]$record.StartedUtc).UtcDateTime }
$stamp = $started.ToString('yyyyMMdd-HHmmss')
$output = Join-Path $PSScriptRoot ('checkpoints/runs/' + $stamp + '-' + $Label + $(if (Get-TeslInstance) { '-i' + (Get-TeslInstance) } else { '' }))
if (Test-Path -LiteralPath $output) { throw 'An evidence directory already exists for this run and label.' }
New-Item -ItemType Directory -Path $output | Out-Null
$root = Get-TeslGameRoot
$stream = [IO.File]::Open((Join-Path $root 'BepInEx/LogOutput.log'),[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::ReadWrite)
try {
    if ($stream.Length -lt [long]$record.BepLogOffset) { throw 'The runtime log was truncated after launch.' }
    $stream.Position = [long]$record.BepLogOffset
    $reader = [IO.StreamReader]::new($stream)
    try { [IO.File]::WriteAllText((Join-Path $output 'scoped-bep.log'),$reader.ReadToEnd()) }
    finally { $reader.Dispose() }
} finally { $stream.Dispose() }
Copy-Item -LiteralPath (Join-Path $out 'diagnostic-run.json') -Destination $output
# ENG-52: the records made at build and at launch say what ran. build/ and the sources may have changed since then.
$launchPath = Join-Path $out 'diagnostic-launch.json'
$launch = if (Test-Path -LiteralPath $launchPath) { Get-Content -LiteralPath $launchPath -Raw | ConvertFrom-Json } else { $null }
if ($launch -and $record.LaunchId -and $launch.LaunchId -eq $record.LaunchId) {
    Copy-Item -LiteralPath $launchPath -Destination $output
    $launch.LaunchedDlls | ForEach-Object {
        [pscustomobject]@{ Hash = $_.Hash; Path = $_.Path; HashInGameFolderAtSave = $(if (Test-Path -LiteralPath $_.Path) { (Get-FileHash -LiteralPath $_.Path -Algorithm SHA256).Hash } else { 'missing' }) }
    } | Export-Csv -NoTypeInformation -LiteralPath (Join-Path $output 'build-hashes.csv')
    . (Join-Path $PSScriptRoot 'BuildRecord.ps1')
    $now = @(Get-TeslSourceHashes)
    $changed = @(Compare-Object -ReferenceObject @($launch.Build.Sources) -DifferenceObject $now | ForEach-Object { $(if ($_.SideIndicator -eq '<=') { 'built    ' } else { 'at save  ' }) + $_.InputObject })
    [IO.File]::WriteAllLines((Join-Path $output 'sources-changed-since-build.txt'), [string[]]$(if ($changed.Count) { $changed } else { @('none') }))
} else {
    [IO.File]::WriteAllText((Join-Path $output 'NO-LAUNCH-RECORD.txt'), 'This run has no matching launch record, so it does not prove which DLLs ran.')
}
Get-ChildItem -LiteralPath (Join-Path $out 'exports') -File | Where-Object {
    ($_.Name -like 'offline-practice*' -or $_.Name -eq 'offline-original-decks.tsv' -or $_.Name -like 'rule-import-*.tsv' -or $_.Name -eq 'original-default-recipe-match.tsv') -and $_.LastWriteTimeUtc -ge $started
} | Copy-Item -Destination $output
foreach ($name in @('engine-test-results.tsv','engine-command-test-results.tsv','board-diagnostic.tsv','board-diagnostic.png','board-match-diagnostic.tsv','board-match-state.tsv','board-match-animation.tsv','board-match-complete.png','localization-audit.tsv','audio-local-assets.tsv','audio-local-mappings.tsv','audio-music-before-board.tsv','audio-music-loading.tsv','audio-music-membership-repairs.tsv','audio-music-prepared.tsv','audio-music-lifecycle.tsv','audio-music-intro-routing.tsv','audio-music-after-board.tsv')) {
    $path = Join-Path $out ('exports/' + $name)
    if ((Test-Path -LiteralPath $path) -and (Get-Item -LiteralPath $path).LastWriteTimeUtc -ge $started) {
        Copy-Item -LiteralPath $path -Destination $output
    }
}
# A copy of the sources as they are NOW (sources-changed-since-build.txt compares them with the ones that were built)
$sourceCopy = Join-Path $output 'sources-at-save-time'
New-Item -ItemType Directory -Path $sourceCopy | Out-Null
Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' -File | Copy-Item -Destination $sourceCopy
Write-Output $output



