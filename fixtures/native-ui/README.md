# ENG-20 native UI fixture

`active-mods.json` loads `../mods/sample-skyrim` (Skyrim Brawl, Novice) and `ui-test` (four more modes: Expert with tile
art, Adept, a "chosen" difficulty, Novice; two player titles, one starting) and `ui-test-set` (one card in a set with
its own set icon, FRG-9, and one card voice line levelled by Forge from -38 to -16 LUFS, FRG-14; the sample mod's set has
none, so it shows the default badge) and `ui-menus` (FRG-8: ui/menus.json written by TESL Forge: an entry in Play > Solo
Play, a screen with a mode tile, a locked tile and a tile opening a second screen; `-Menu modscreen`). It is not under `fixtures/mods`, so the
engine audit never loads it. Hidden native runs (from the engine checkout, on a dev copy with `TESL_INSTANCE` set):

```
.\Run-NativeDiagnostic.ps1 -Seed native-after-pack-player-state -Menu modmenu -ModsList <checkout>\fixtures\native-ui\active-mods.json
.\Run-NativeDiagnostic.ps1 -Seed native-after-pack-player-state -Menu modmenu-pages -ModsList <checkout>\fixtures\native-ui\active-mods.json
.\Run-NativeDiagnostic.ps1 -Seed native-after-pack-player-state -Menu kitprofile -ModsList <checkout>\fixtures\native-ui\active-mods.json
.\Run-NativeDiagnostic.ps1 -Seed native-after-pack-player-state -Menu kitchoice -ModsList <checkout>\fixtures\native-ui\active-mods.json
.\Run-NativeDiagnostic.ps1 -Seed native-after-pack-player-state -Menu modscreen -ModsList <checkout>\fixtures\native-ui\active-mods.json
.\Run-NativeDiagnostic.ps1 -Seed native-after-pack-player-state -Menu kitsettings -ModsList <checkout>\fixtures\native-ui\active-mods.json
.\Run-NativeDiagnostic.ps1 -Seed native-after-pack-player-state -Menu setfilter -ModsList <checkout>\fixtures\native-ui\active-mods.json
```
Each ends on its own after about five minutes; then `Stop-Diagnostic.ps1`. Results: `OFFLINE UI` / `OFFLINE KIT` lines in
the run's `diagnostic-unity.log`, frames `native-ui-*.png` / `native-kit-*.png` and `mode-check.tsv` in its exports.
