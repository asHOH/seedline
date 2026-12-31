# Generating SpireAdvisor fixtures

Reuse [existing fixtures](README.md#fixture-sets) first. For manual replacements, preserve the [inspection contrasts](README.md#inspection-coverage). For standard solo Ironclad, run from the repo root with PowerShell 7, the repo SDK, Node 26.13 and a matching SpireAdvisor installation (tested with 1.9.0 on v0.115.0). Use `-DataDir` if the local model and service are outside `$env:LOCALAPPDATA/SpireAdvisor`.

```powershell
$tool = 'tools/Seedline.RunGeneration'
$paths = @{ GameDir = '<game directory>'; AdvisorDir = '<unpacked mod>/SpireAdvisor' }

# Search FLASK580 through FLASK594. Substitute -Neow LEAFY_POULTICE to filter starting offers.
& "$tool/run.ps1" @paths -Ascension 1 -Seed FLASK -Start 580 -Count 15 -FirstPotion OROBIC_ACID

# Combine filters. Act 2 fights are a prefix of the ordinary encounter queue.
& "$tool/run.ps1" @paths -Seed NATURALDRIFT -Start 199 -Count 5 -Act2Relic DRIFTWOOD -Act2Fights TUNNELER_WEAK,BOWLBUGS_WEAK
& "$tool/run.ps1" @paths -Seed DOCKS -Start 1 -Count 500 -Act1 UNDERDOCKS -FirstEvent THE_LEGENDS_WERE_TRUE
& "$tool/run.ps1" @paths -Seed DELIVERY -Start 1 -Count 4000 -Neow LARGE_CAPSULE -FirstRelic THE_COURIER

# Change one early branch, leaving subsequent decisions to Advisor.
& "$tool/run.ps1" @paths -FromHistory tests/inspection-histories/1797362837.run -Pick '2/map/0,1'

# Use the potion and observe the chef on the buyer's route.
$base = 'tests/comparison-fixtures/potion-grants/histories/1798095882.run'
& "$tool/run.ps1" @paths -FromHistory $base -StopFloor 6 -Pick '1/event/GOLDEN_PEARL.title','2/map/4,1','3/map/5,2','3/potion/OROBIC_ACID','4/map/5,3','4/event/ENDLESS_CONVEYOR.pages.INITIAL.options.OBSERVE_CHEF.title','5/map/4,4'
```

- **Search** — Preview the first ordinary event, Act 2 Ancient offers, first generic relic reward and first ordinary potion drop and draw with the starting inventory. Eligibility can change during play. Confirm a match with `-Seed <match>` at the same Ascension (default 10). Record criteria with `-Selection`. Fresh seeds without `-Pick` or `-Expect` cannot be promoted.
- **Partner** — `-FromHistory` reuses seed, Ascension and recorded acts. Both generation and promotion require a route split or a difference on a shared completed floor. Use `-Purpose control` for matching gameplay or `-Purpose target` for a standalone check.
- **Intervention** — `-Pick` selects an offered action once. `-Expect` only checks the history. Prefix each with the run-wide floor starting at 1. Use destination `map/col,row` (zero-based within the act), `event/<title.key>` including Ancients, `rest/<id>` such as `40/rest/SMITH`, or `potion/<id>` without `POTION.` (first legal target). Only `-Expect` accepts `room/<model_id>`.
- **Unknown event floor** — `-Pick 'any/event/THE_LEGENDS_WERE_TRUE.pages.INITIAL.options.NAB_THE_MAP.title'` takes the first matching option and records its floor.
- **Attack Potion** — `30/attack-potion/SKIP` skips the card choice immediately after using an Attack Potion on 30. Add `30/potion/ATTACK_POTION` to force the use too.
- **Rewards** — Use `19/card/HAVOC`, `21/alternative/REROLL` or `21/alternative/SACRIFICE` on a card picker. `19/reward/LEAVE_HOPPER` proceeds past **all remaining rewards** while the stolen card is available. An escape doesn't qualify.

Compare suggested and selected actions in `result.json`. For the [potion check](README.md#scenarios), use `-Scenario potion-grants -Language zhs -FixtureDir <dir>` with only `$base` and the new history, sorting the new filename second.

```powershell
$run = '<printed recording workspace>'
node "$tool/fixture.mjs" promote $run '<fixture directory>'
node "$tool/fixture.mjs" clean $run   # Add --delete after preserving unique diagnostics.
```

Commit only the `.run` and its `.run.json` evidence. Use `node "$tool/fixture.mjs" compare <left.run> <right.run>` for route divergence, endings and notable floors. Matching recorded gameplay cannot prove identical combat inputs.

## Record floor checkpoints

Add `-RecordEntries` to an uninterrupted playthrough to export the original floor-entry and combat-victory saves for storage studies. The recorder checks the sequence and destinations against the finished history. Sort the workspace’s `checkpoints/*.json` files by name for play order. Keep raw saves local.

```powershell
& "$tool/run.ps1" @paths -Seed DOCKS2819 -StopFloor 3 -Expect '2/room/ENCOUNTER.CORPSE_SLUGS_WEAK' -RecordEntries
```

Expect three entries and one victory, including both `002.entry.json` and `002.victory.json`. Use only recordings from successful runs of the script.
