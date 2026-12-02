param([int]$Seconds = 150, [string]$Seed = '', [string]$Menu = '', [string]$ModsList = '', [string[]]$Extra = @())
$ErrorActionPreference = 'Stop'
# Hidden native first-run verification: original boot/menus against local services,
# batch mode with graphics, no window, no user input.
. (Join-Path $PSScriptRoot 'Paths.ps1'); . (Join-Path $PSScriptRoot 'BuildRecord.ps1'); $gameRoot = Get-TeslGameRoot
$exe = Join-Path $gameRoot 'The Elder Scrolls Legends.exe'
if (Get-TeslGameProcess $gameRoot) { throw 'Close this game copy (' + $gameRoot + ') before running its offline diagnostic.' }
$out = Get-TeslOutDir; Set-TeslLaunchEnvironment
$launch = Copy-TeslBuild $gameRoot (@($ModsList) + @($Extra | ForEach-Object { $_ -split '[ ,]' } | Where-Object { $_ -like '--tesl-offline-diagnostic-script=*' } | ForEach-Object { $_.Substring(33) }))   # refuses a failed or changed build, and records what was copied (ENG-52)
$logPath = Join-Path $out 'diagnostic-unity.log'
$bepLog = Join-Path $gameRoot 'BepInEx/LogOutput.log'
$offset = if (Test-Path -LiteralPath $bepLog) { (Get-Item -LiteralPath $bepLog).Length } else { 0 }
$arguments = @('--tesl-offline-native','--tesl-offline-native-diagnostic','-batchmode','-screen-width','1280','-screen-height','720','-logFile',('"' + $logPath + '"'))
# dev copies only: Unity's crash dialog (UnityPlayer's own handler) never pops up; crash.dmp and the log stack stay
if (Get-TeslInstance) { $arguments += '-silent-crashes' }
if ($Menu) { $arguments = @('--tesl-offline-native-menu=' + $Menu) + $arguments }
if ($Seed) { $arguments = @('--tesl-offline-native-seed=' + $Seed) + $arguments }
# Optional extra switches, e.g. --tesl-offline-story-jump=<eventId> --tesl-offline-diagnostic-autowin (story reward checks)
$Extra = @($Extra | ForEach-Object { $_ -split ',' } | Where-Object { $_ })
if ($Extra.Count -gt 0) { $arguments = $Extra + $arguments }
# Optional: a mod list file (as TESL Forge writes) instead of the player's enabled mods; the player's list is not changed.
if ($ModsList) { $arguments = @('"--tesl-mods-list=' + $ModsList + '"') + $arguments }
$process = Start-Process -FilePath $exe -ArgumentList $arguments -WorkingDirectory $gameRoot -WindowStyle Hidden -PassThru
$process.Id | Set-Content (Join-Path $out 'diagnostic.pid')
[pscustomobject](@{Pid=$process.Id;StartedUtc=[DateTime]::UtcNow.ToString('o');BepLogOffset=$offset;Log=$logPath;Mode='native-diagnostic'} + $launch) | ConvertTo-Json | Set-Content (Join-Path $out 'diagnostic-run.json')
Get-Content (Join-Path $out 'diagnostic-run.json')
