# Run comparison fixtures

Use PowerShell 7 on Windows from the repository root. See [controls](../../docs/history-comparison.md), [matching rules](../../docs/comparison-rules.md) and [decision tests](../Seedline.Tests/DecisionComparisonTests.cs).

## Automated checks

When you need in-game evidence, start with the smallest relevant [scenario](#scenario-index). Older recordings work where accepted. **Play again** stays hidden across builds.

```powershell
$game = '<game directory>'
./scripts/test-comparison-fixtures.ps1  # Validate fixture selection without launching the game.
node --test tools/Seedline.RunGeneration/fixture.test.mjs  # After changing recordings or generation rules.
./scripts/check-comparison-ui.ps1 -GameDir $game -Scenario decisions-shop -Language eng,zhs -Parallel
```

Once player-facing UI changes settle, inspect the changed and related views in full at normal size in English and Simplified Chinese (`zhs` covers both Chinese locales). Try the changed interaction and a related state such as swapping runs. Fill gaps manually.

Pass unquoted comma-separated lists to `-Scenario` and `-Language`. Each scenario runs in every listed language unless you append `:eng`, `:zhs` or `:zht` to select just one. This command builds once and runs four scenario and language pairs.

```powershell
./scripts/check-comparison-ui.ps1 -GameDir $game -Scenario observations:eng,localized:zhs,decisions-shop -Language eng,zhs -Parallel
```

`-Parallel` runs two private desktops. Consecutive fight, event and unknown ordinals, `potion-checks` and `potion-effects` share one renderer per language unless using `-Isolated`, `-KeepOpen` or `-Reuse`.

- **English only** (`eng`, default) — `standard`, `solo-switch`, `observations`, `double-boss`, `millisecond-replay`, `boots-compass`, `natural-drift`, `counter-pair`.
- **Chinese only** — `-Scenario localized -Language zhs`.

Add `-WithStandard` to run the default English check first with its own fixtures.

The launcher reports timings and keeps screenshots, logs and `result.json` under `.cache/comparison-ui-checks/`. Success requires the requested checks and language, intact captures and exit code zero. Test normal shutdown manually if the change could affect it.

Copy the command after `Rerun` to retry one failure, including any `-KeepOpen` checks. The launcher removes private builds after use and collects closed manual builds on this worktree’s next run.

Add `-Reuse shop-review` from the first run, choosing a unique task name. Unchanged inputs and intact evidence allow same-day reuse in this worktree. Omit it for fresh renders. Performance, discovery, restart, `run-years` and manual cases always run fresh. Keep screenshots out of Git.

### Screenshot cleanup

Run `./scripts/clear-comparison-screenshots.ps1` to preview older runs in this worktree. Add an empty `.keep` file inside any run directory still under review. Older reports record renderer success only, so also protect any known launcher failures.

Add `-Apply` to rescan and delete eligible PNGs. Preview again if the date changes. The command skips today’s runs, failed or incomplete results, private hosts, recorded window PIDs and runs with reuse records. It keeps logs, results, profiles and unlisted images.

## Manual inspection window

For player-facing UI changes, leave **one window open on the final build with at least three replayable pairs on distinct seeds**. Match the installed game version and commit. Use older manual recordings only for compatibility checks.

The default library has five full pairs and three shorter pairs on v0.115.0/5b7e59a8.

```powershell
$game = '<game directory>'
./scripts/check-comparison-ui.ps1 -GameDir $game -InspectionOnly -Scenario inspection -Language zhs
```

Keep `-Scenario inspection` with a custom `-FixtureDir` to check builds, replayability and the three-seed minimum. Select runs on the left and read the seed above the route.

**Room replay** needs the local archives as well as the histories. The default library supports Play again only. For each [fresh recording](generation.md), use the [plain fixture](#fixture-sets) and copy the matching `mod_data/seedline-*/data/floor/<run ID without dashes>/pack` into the same local directory. Name the pack after the history, for example `1798182358.run.pack`. Keep both files out of Git.

Use three pairs on distinct seeds. The check resolves every room, then starts a disposable replay from each side of the longest pair’s shared floor 8. It also starts a saved replay from floor 8 and replays floor 7 from its live map. It leaves a clean comparison window for review. Use `-InspectionOnly` instead of `-KeepOpen` to reopen it without the test launches.

```powershell
./scripts/check-comparison-ui.ps1 -GameDir $game -Scenario inspection -FixtureDir .cache/floor-review -Language zhs -KeepOpen
```

### Inspection coverage

Find each pair by seed. Comparisons list the earlier recording first. Floors count from the start of the run.

| Full pair | What to compare |
|---|---|
| `BOOTSCOMPASS197` A10 | Winged Boots uses on 7, 14, 15 versus 14, 15, 31. Golden Compass versus Very Hot Cocoa on 18 shifts Act 3 entry to 36 versus 34 and the final floor to 51 versus 49. |
| `SEEDLINEIRONCLADFAST3` A10 | Flash of Steel recovered versus Hopper escaping with it on 19. Check Self-Forming Clay lost at Relic Trader across entries 31–32 in the earlier run and Pael’s Wing sacrifices on 19 and 21 in the later run. |
| `DOCKS82200` A10 | Refuse versus take Spoils Map on 3 and compare Act 2 layouts. On 19 check Fight Me and gold left unclaimed versus recovered, and an unopened reward versus Havoc. Follow Driftwood rerolls from 21 to their replacements. Compare identical Attack Potion offers on 30 versus 28, no recorded pick versus Conflagration. Both pick Fight Me on the second use, on 45 versus 33. Compare Glam Bloodletting on 38 versus plain on 35, then defeat by the Queen versus victory on 49. |
| `CANDYGEM2330` A1 | Prismatic Gem versus Alchemical Coffer on 18. Separate Lasting Candy’s extra Power from the three-card offers across pools on 20. Trace potion pickups versus automatic grants to later uses. Compare relic, potion and gold sources across chests, fights and shops. Check numbered event cards on 31 in the later run and six transformations per side on 34. |
| `ORDINAL52976` A1 | Arcane Scroll directly versus through Neow’s Bones on 1. Check shared Feed and the later run’s fixed Neow’s Fury and numbered Doubt. Compare both Toy Box wax sets from 18 and Ranwid payments of Tuning Fork on 45 versus wax Red Mask on 43. Check the Attack Potion discard on 46. |

| Short pair | What to compare |
|---|---|
| `DELIVERY3922` A10 | Courier on 1 versus 9. Count restocks on 5 (one side only) and 14 (twice versus once). |
| `LEAFDRAW31` A1 | Shared Pyre and one-sided Anger on 1, unnumbered fixed transformation on 3, shared shop on 4 and an empty Potions tab in a one-act comparison. |
| `BELT981556` A1 | Same route through 4. Both take Orobic Acid on 2. Only the later run uses it on 3, granting three cards without a pick. On 4 compare buying dishes versus Observe Chef. Check draws 1, 3, 5, 6 and 7, the fixed salad and the declined first dish. |

When [replacing runs](generation.md), verify the observed outcomes even if floors change. Check [focused probes](#scenario-index) separately before replacing their inputs.

### Focused inspection

`-KeepOpen` launches a fresh profile for the last scenario after the batch passes. Use screenshots for exact probe state. `standard` without overrides opens the default library. Full-map checks restore recorded builds. Large discovery scans can reopen with just their original pair. Simulated choices can persist.

Use `-InspectionOnly -Scenario decisions-wing` to open a focused window without running checks. In Cards, compare Sacrifice on the right (23) with Skip on the left (19). Swap to check colors.

The manual window starts minimized. It uses the final scenario’s language suffix, then the last `-Language` value, defaulting to `zhs` if neither is set. Once ready, it replaces the previous inspection window across worktrees. For UI handoff, open or reuse the final library after focused checks.

## Fixture sets

`-FixtureDir` replaces [directory inputs](../../scripts/comparison-fixtures.ps1) with plain `.run` files directly inside one folder. Use [promoted fixtures](generation.md) or run `node tools/Seedline.RunGeneration/fixture.mjs expand <history.run> <existing folder>` to copy a personal history and print its run ID. Preserve required filenames, counts, seeds and floors.

- **Ignored** — `ancient-cards`, `boots-branch`, `build-warning`, `decisions-unclaimed`, `inventory-filter`, `observations`, `solo-only`, `solo-unmatched`, `wide-hp`.
- `boots-compass` and `back-layout` keep the alternate file.
- For automated `run-end-victory` and `run-end-defeat`, supply two [compatible runs](../../docs/history-comparison.md#partner-selection) with distinct accessible labels on the closed picker. The probes replay the first file in ascending filename order.
- `run-sharing` uses histories without checkpoints by default. To check a replayable export, supply two distinct [compatible runs](../../docs/history-comparison.md#partner-selection) from the running build, each with its matching [`.run.pack`](#manual-inspection-window).
- `cross-profile` replaces two Profile 1 runs. The launcher adds the earlier branch run to Profile 1, a different route set to A9 with the same filename and start time to Profile 2, and the later branch run plus both Candy Gem histories to Profile 3.
  - With `-InspectionOnly`, the newest Profile 1 run must automatically pair with a Profile 3 run.
  - For automated checks, use the branch pair’s seed. In descending filename order, both inputs must follow the colliding runs and precede Candy Gem. Profile 1 wins ties.
- `discovery-sparse` keeps four anchors and searches the override recursively for extra seeds.

## Scenarios

`cross-profile` and the v0.115.0 Replay, Live and Run end probes require two histories matching the host build. Other probes use the recorded builds in the index. `discovery-sparse` allows mixed builds. Only automated full-map layout probes [substitute the host build](../../scripts/new-comparison-run.ps1) on disposable copies. [Generate new recordings](generation.md) for missing coverage.

- `relic-order` — compare two Defect runs on `KDEW7576LBXZ`. Check Cracked Core before and after Touch of Orobas on floor 18. At entry 31 only the right run has Sword of Jade. The left gets it on 42. Check both replacements in Final.
  - These recordings used an isolated copy of the [generator](generation.md) with Defect, the Defect model and matching history validation. The stock generator and `fixture.mjs compare` require Ironclad. Each `.run.json` lists the model and selected actions.
- `decisions` — run the full journey, including pins, tab transitions, scrolling, filtering, resizing and swapping runs. With the older run on the left, trace Potions floor 14 to Usage on 14, drop check on 19 and Stable Serum choice on 21. Swap and trace back. For changes confined to one area, use a shorter check on the same pair.
  - `decisions-tabs` — check highlights on unopened tabs and deferred inventory loading when filtering and swapping runs.
  - `decisions-cards` — inspect offers, upgraded cards and cross-act route highlights on floors 35 and 27.
  - `decisions-potions` — trace pickups and uses, shifted drops and replacements before swapping.
  - `decisions-rooms` — inspect events, Ancients, shops, relics and rest sites.
- `decisions-shop` — filter matching purchases with different stock on 4 and 15. Inspect Courier restocks on 37 and 36.
- `wide-hp` — expand the upper elite on 31 and check pointer position and act alignment. Click its node twice to check missing entries and return to Final.
- `time-trend` — inspect the heatmap and time labels, move to HP, swap runs and inspect a single run. For an override, use two histories on the same seed with floor times.
- `decisions-branch` — preview Burning Pact on 11 and 19 without obscuring shared choices or highlights.
- `run-sharing` — choose, reuse and change an export folder, then recover from a missing folder. Check transfer feedback and library controls. Compare the import with a different playthrough, then with the original. Use Play again from a profile with no history files. Import the first matching route after opening the map. The probe drives the Windows file and folder dialogs on a private desktop and checks the in-game picker with a controller. It simulates drops and captures the file manager request.

### Scenario index

| Area | v0.115.0/5b7e59a8 sources | v0.114.0/a7b9a9c0 sources |
|---|---|---|
| History and selectors | `cross-profile`, `run-sharing` | `standard`, `localized`, `history-picker-modes`, `solo-only`, `solo-switch`, `solo-unmatched` |
| Timing and compatibility | — | `observations`, `millisecond-replay`, `run-years`, `long-duration`, `build-warning` |
| Room layout and trends | `time-trend` | `hp-trend`, `wide-hp`, `double-boss`, `defeat-floor`, `room-spacing`, `back-layout`, `portrait-retry` |
| Routes and inventory | `inventory-filter`, `relic-order`, `entry-inventory`, `entry-offset` | `boots-compass`, `boots-branch`, `natural-drift`, `counter-pair`, `inventory-overflow` |
| Act maps | — | `act-map-legacy` and the Layout probes `act-map`, `act-map-fur-coat`, `act-map-shared-coat`, `act-map-extra-boss`, `act-map-overlap`, `act-map-underdocks`, `act-map-modifiers` |
| Room numbering | `fight-ordinals`, `event-ordinals`, `unknown-ordinals` | `compass-ordinals` |
| Decisions | `decisions`, `decisions-branch`, `decisions-wing`, `decisions-shop`, `decisions-unclaimed` | `decisions-long`, `decisions-bridge` |
| Focused decisions | `decisions-tabs`, `decisions-cards`, `decisions-potions`, `decisions-rooms` | — |
| Rewards and cards | `reward-ordinals`, `dish-ordinals`, `permanent-ordinals`, `transform-ordinals`, `ancient-cards`, `candy-gem` | `reward-inspection` |
| Potions | `potion-checks`, `potion-effects`, `potion-discard`, `potion-cards`, `potion-grants` | — |
| Replay and prompts | `replay-entry`, `replay-profiles`, `extended-profiles` (12 slots), `blocked-replay`, `active-replay`, `reset-prompts` | `seeded-opt-out`, `vanilla-seed`, `content-notice` |
| Live routes and rewards | `live-map`, `live-landmarks`, `live-map-act2`, `live-route-colors`, `live-shop`, `live-grant` | — |
| Live partners | `live-partner-modes`, `live-partner-resume` | `live-no-match`, `live-unseeded` |
| Run end | `run-end-victory`, `run-end-defeat`, `run-end-disabled`, `run-end-floor-one` | — |
| Partner discovery | — | `discovery-small`, `discovery-early`, `discovery-late`, `discovery-none`, `discovery-sparse` (Mixed), `discovery-dense`, `discovery-interrupt`, `discovery-same-start` |
| History recovery | — | `discovery-backup`, `discovery-legacy`, `discovery-picker-fallback` |
| Performance | `timing-entry` (decision routes, floor 45) | `large-profile`, `sweep`, `timing-standard` (open, reopen, swap) |

### Inventory benchmark

[MeasureFreshFinalOnStandardPair](../Seedline.Tests/RunComparisonInventoryTests.cs) compares fresh and indexed Final alignment on the [v0.114.0 standard pair](histories/). It does not read the manual library or accept `-FixtureDir`.

```powershell
$env:STS2_GAME_DIR = '<game directory>'
dotnet run --project tests/Seedline.Tests -c Release -- -method '*MeasureFreshFinalOnStandardPair' -showLiveOutput
```
