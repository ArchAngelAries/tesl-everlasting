param([switch]$EngineTests, [switch]$NativeGenericRules, [switch]$BoardDiagnostic, [switch]$RenderBoard, [switch]$BoardMatch, [string]$ModsList = '')
$ErrorActionPreference = 'Stop'
if ($BoardDiagnostic -and ($EngineTests -or $NativeGenericRules)) { throw 'BoardDiagnostic is a separate explicit test mode.' }
if ($RenderBoard -and !$BoardDiagnostic) { throw 'RenderBoard requires BoardDiagnostic.' }
if ($BoardMatch -and !$BoardDiagnostic) { throw 'BoardMatch requires BoardDiagnostic.' }
. (Join-Path $PSScriptRoot 'Paths.ps1'); . (Join-Path $PSScriptRoot 'BuildRecord.ps1'); $gameRoot = Get-TeslGameRoot
$exe = Join-Path $gameRoot 'The Elder Scrolls Legends.exe'
if (Get-TeslGameProcess $gameRoot) { throw 'Close this game copy (' + $gameRoot + ') before running its offline diagnostic.' }
$out = Get-TeslOutDir; Set-TeslLaunchEnvironment
$launch = Copy-TeslBuild $gameRoot (@($ModsList))   # refuses a failed or changed build, and records what was copied (ENG-52)
$logPath = Join-Path $out 'diagnostic-unity.log'
$bepLog = Join-Path $gameRoot 'BepInEx/LogOutput.log'
$offset = if (Test-Path -LiteralPath $bepLog) { (Get-Item -LiteralPath $bepLog).Length } else { 0 }
$modeFlag = if ($BoardDiagnostic) { '--tesl-offline-board-diagnostic' } elseif ($EngineTests) { '--tesl-offline-engine-tests' } else { '--tesl-offline-audit-exit' }
$arguments = @('--tesl-offline',$modeFlag,'-batchmode','-nographics','-logFile',('"' + $logPath + '"'))
# dev copies only: Unity's crash dialog (UnityPlayer's own handler) never pops up; crash.dmp and the log stack stay
if (Get-TeslInstance) { $arguments += '-silent-crashes' }
if ($RenderBoard) { $arguments = $arguments | Where-Object { $_ -ne '-nographics' } }
if ($BoardMatch) { $arguments += '--tesl-offline-board-match-diagnostic' }
if ($NativeGenericRules) {
    if (!$EngineTests) { throw 'NativeGenericRules requires EngineTests.' }
    $arguments += '--tesl-offline-native-generic-tests'
}
# Optional: a mod list file (as TESL Forge writes; an empty file = no mods) instead of the player's enabled mods.
if ($ModsList) { $arguments = @('"--tesl-mods-list=' + $ModsList + '"') + $arguments }
$process = Start-Process -FilePath $exe -ArgumentList $arguments -WorkingDirectory $gameRoot -WindowStyle Hidden -PassThru
$process.Id | Set-Content (Join-Path $out 'diagnostic.pid')
[pscustomobject](@{Pid=$process.Id;StartedUtc=[DateTime]::UtcNow.ToString('o');BepLogOffset=$offset;Log=$logPath} + $launch) | ConvertTo-Json | Set-Content (Join-Path $out 'diagnostic-run.json')
Get-Content (Join-Path $out 'diagnostic-run.json')
