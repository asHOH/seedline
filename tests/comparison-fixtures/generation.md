# Generating SpireAdvisor fixtures

Reuse [existing coverage](README.md#fixture-sets) first. For standard solo Ironclad, run from the repo root with PowerShell 7, the repo SDK, Node 22.16+ and a matching SpireAdvisor installation (tested with 1.9.0 on v0.115.0). Use `-DataDir` if the local model and service are outside `$env:LOCALAPPDATA/SpireAdvisor`.

```powershell
$tool = 'tools/Seedline.RunGeneration'
$paths = @{ GameDir = '<game directory>'; AdvisorDir = '<unpacked mod>/SpireAdvisor' }

# Search FLASK580 through FLASK594. Substitute -Neow LEAFY_POULTICE to filter starting offers.
& "$tool/run.ps1" @paths -Ascension 1 -Seed FLASK -Start 580 -Count 15 -FirstPotion OROBIC_ACID

# Change one early branch, leaving subsequent decisions to Advisor.
& "$tool/run.ps1" @paths -FromHistory tests/inspection-histories/1797362837.run -Pick '2/map/0,1'

# Route to a potion use and abandon on entry to the next floor.
$base = 'tests/comparison-fixtures/potion-grants/histories/1797443201.run'
& "$tool/run.ps1" @paths -FromHistory $base -Pick '1/event/KALEIDOSCOPE.title','2/map/3,1','3/map/2,2','3/potion/OROBIC_ACID' -StopFloor 4
```

- **Search** — `-FirstPotion` previews the first ordinary drop and generic draw before other effects. Play a match with `-Seed <match>` at the same Ascension (default 10). Record criteria with `-Selection`. Fresh seeds without `-Pick` or `-Expect` are for exploration only and cannot be promoted.
- **Partner** — `-FromHistory` reuses seed, Ascension and recorded acts. Both generation and promotion require a route split or a difference on a shared completed floor. Use `-Purpose control` for matching gameplay or `-Purpose target` for a standalone check.
- **Intervention** — `-Pick` selects an offered action once. `-Expect` only checks the history. Prefix each with the run-wide floor starting at 1. Use destination `map/col,row` (zero-based within the act), `event/<title.key>` including Ancients, or `potion/<id>` without `POTION.` (first legal target). Only `-Expect` accepts `room/<model_id>`.

Compare suggested and selected actions in `result.json`. For the [potion check](README.md#scenarios), use `-Scenario potion-grants -Language zhs -FixtureDir <dir>` with only `$base` and the new history, sorting the new filename second.

```powershell
$run = '<printed recording workspace>'
node "$tool/fixture.mjs" promote $run '<fixture directory>'
node "$tool/fixture.mjs" clean $run   # Add --delete after preserving unique diagnostics.
```

Commit only the `.run` and its `.run.json` evidence. To audit existing histories, use `node "$tool/fixture.mjs" compare <left.run> <right.run>`. Matching recorded gameplay cannot prove identical combat inputs.
