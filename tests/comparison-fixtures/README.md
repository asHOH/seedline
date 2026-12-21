# Run comparison fixtures

Use PowerShell 7 on Windows from the repository root. See [controls](../../docs/history-comparison.md), [matching rules](../../docs/comparison-rules.md) and [decision tests](../Seedline.Tests/DecisionComparisonTests.cs).

## Automated checks

Choose the smallest relevant [scenario](#scenario-index), then check related views once the change settles. Older recordings are valid for routine checks wherever the probe accepts them. **Play again** stays hidden across game builds.

```powershell
$game = '<game directory>'
./scripts/test-comparison-fixtures.ps1  # Validate fixture selection without launching the game.
./scripts/check-comparison-ui.ps1 -GameDir $game -Scenario decisions-shop -Language eng,zhs -Parallel
```

Inspect full views at normal size. Try the changed interaction and a related state such as swapping runs. Check text and layout in English and Simplified Chinese (`zhs` covers both Chinese locales). Use another probe or the manual window for missing language coverage.

Pass unquoted comma-separated lists to `-Scenario` and `-Language`. Each combination runs separately on a private desktop. `-Parallel` runs up to two at once. Split batches by [probe language](../Seedline.ComparisonUi/Probe.cs).

- **English only** (`eng`, default) — `standard`, `solo-only`, `solo-switch`, `solo-unmatched`, `observations`, `double-boss`, `millisecond-replay`, `boots-compass`, `natural-drift`, `counter-pair`.
- **Chinese only** — `-Scenario localized -Language zhs`.

Only `standard` rejects incompatible languages before launch. Add `-WithStandard` to run the default English check first with its own fixtures.

The launcher prints the directory under `.cache/comparison-ui-checks/` with screenshots, logs and `result.json`. Success requires a passing result and exit code zero. Test normal shutdown manually.

Reuse this task’s screenshots only for unchanged code, text, assets, build, fixtures and interactions. Rerun changed assertions. Keep screenshots out of Git.

## Manual inspection window

Leave **one window open on the final build with at least three replayable pairs on distinct seeds**. Match the installed game version and commit. Use older manual recordings only for compatibility checks.

The default library has two pairs. This opens eight unmodified pairs on v0.115.0/5b7e59a8.

```powershell
$game = '<game directory>'
$library = (New-Item -ItemType Directory -Path ".cache/inspection-$([guid]::NewGuid())").FullName
Copy-Item tests/inspection-histories/routes/*.run -Destination $library
foreach ($set in 'candy-gem','conveyor','leaf-draw','live-boots','ordinals','potion-cards','potion-grants') {
    Copy-Item "tests/comparison-fixtures/$set/histories/*.run" -Destination $library
}
./scripts/check-comparison-ui.ps1 -GameDir $game -InspectionOnly -Scenario inspection -FixtureDir $library -Language zhs
```

Keep `-Scenario inspection`. With a custom directory, `-InspectionOnly` alone skips build and replay validation. [Startup](../Seedline.ComparisonUi/ManualInspection.cs) requires only two paired seeds. **Verify three** by selecting runs on the left, reading the seed above the route and checking the partner on the right.

- `BOOTSCOMPASS197` (A10, ends on 51 and 49) — compare Act 3 entry on 36 and 34.
- `SEEDLINEIRONCLADFAST3` (A10, both 49) — Both runs recover Flash of Steel from Thieving Hopper on 19. In the older run, compare entries 31 and 32 for Self-Forming Clay lost at Relic Trader.
- `LEAFDRAW31` (A1, both 4) — transformations and an empty Potions tab.

For permanent Hopper loss and Driftwood rerolls, use automated `counter-pair` and `decisions-long` respectively. Neither case is in this library.

### Focused inspection

`-KeepOpen` launches a fresh profile for the last scenario after the batch passes. Use screenshots for exact probe state. `standard` without overrides opens the two-pair library. Full-map checks restore recorded builds. Large discovery scans can reopen with just their original pair. Simulated choices can persist.

Use `-InspectionOnly -Scenario decisions-wing` to open a focused window without running checks. In Cards, Pael’s Wing sacrifice starts on the right (23), opposite Skip (19). Swap to check colors.

The manual window starts minimized in the last specified language (`zhs` if omitted, even after an English probe). Once ready, it replaces the previous inspection window across worktrees. Open or reuse the final library after focused checks.

## Fixture sets

`-FixtureDir` replaces [directory inputs](../../scripts/comparison-fixtures.ps1) with `.run` files directly inside one folder. Preserve required filenames, counts, seeds and floors.

- **Ignored** — `ancient-cards`, `boots-branch`, `build-warning`, `observations`, `solo-only`, `solo-unmatched`, `wide-hp`.
- `boots-compass` and `back-layout` keep the alternate file. `cross-profile` adds fixed histories.
- `discovery-sparse` keeps four anchors and searches the override recursively for extra seeds.

## Scenarios

`cross-profile` and the v0.115.0 Replay, Live and Run end probes require two histories matching the host build. Other probes use the recorded builds in the index. `discovery-sparse` allows mixed builds. Only automated full-map layout probes [substitute the host build](../../scripts/new-comparison-run.ps1) on disposable copies. [Generate new recordings](generation.md) for missing coverage.

- `decisions` — hover the card offer on 35 and 27 to highlight different acts. With the older run on the left, trace Potions floor 14 to Usage on 14, drop check on 19 and Stable Serum choice on 21. Swap and trace back.
- `decisions-shop` — filter matching purchases with different stock on 4 and 15. Inspect Courier restocks on 37 and 36.
- `wide-hp` — expand the upper elite on 31 and check pointer position and act alignment.
- `decisions-branch` — preview Burning Pact on 11 and 19 without obscuring shared choices or highlights.

### Scenario index

| Area | v0.115.0/5b7e59a8 sources | v0.114.0/a7b9a9c0 sources |
|---|---|---|
| History and selectors | `cross-profile` | `standard`, `localized`, `history-picker-modes`, `solo-only`, `solo-switch`, `solo-unmatched` |
| Timing and compatibility | — | `observations`, `millisecond-replay`, `run-years`, `long-duration`, `build-warning` |
| Room layout and HP | — | `hp-trend`, `wide-hp`, `double-boss`, `defeat-floor`, `room-spacing`, `back-layout`, `portrait-retry` |
| Routes and inventory | `entry-offset` | `boots-compass`, `boots-branch`, `natural-drift`, `entry-inventory`, `counter-pair`, `inventory-overflow` |
| Act maps | — | `act-map-legacy` and the Layout probes `act-map`, `act-map-fur-coat`, `act-map-shared-coat`, `act-map-extra-boss`, `act-map-overlap`, `act-map-underdocks`, `act-map-modifiers` |
| Room numbering | `fight-ordinals`, `event-ordinals`, `unknown-ordinals` | `compass-ordinals` |
| Decisions | `decisions`, `decisions-branch`, `decisions-wing`, `decisions-shop` | `decisions-long`, `decisions-bridge` |
| Rewards and cards | `reward-ordinals`, `dish-ordinals`, `permanent-ordinals`, `transform-ordinals`, `ancient-cards`, `candy-gem` | `reward-inspection` |
| Potions | `potion-checks`, `potion-effects`, `potion-discard`, `potion-cards`, `potion-grants` | — |
| Replay and prompts | `replay-entry`, `replay-profiles`, `extended-profiles` (12 slots), `blocked-replay`, `active-replay`, `reset-prompts` | `seeded-opt-out`, `vanilla-seed`, `content-notice` |
| Live routes and rewards | `live-map`, `live-landmarks`, `live-map-act2`, `live-route-colors`, `live-shop`, `live-grant` | — |
| Live partners | `live-partner-modes`, `live-partner-resume` | `live-no-match`, `live-unseeded` |
| Run end | `run-end-victory`, `run-end-defeat`, `run-end-disabled`, `run-end-floor-one` | — |
| Partner discovery | — | `discovery-small`, `discovery-early`, `discovery-late`, `discovery-none`, `discovery-sparse` (Mixed), `discovery-dense`, `discovery-interrupt`, `discovery-same-start` |
| History recovery | — | `discovery-backup`, `discovery-legacy`, `discovery-picker-fallback` |
| Performance | — | `large-profile`, `sweep`, `timing-standard` (open, reopen, swap), `timing-entry` (floor 45) |

### Inventory benchmark

[MeasureFreshFinalOnStandardPair](../Seedline.Tests/RunComparisonInventoryTests.cs) compares fresh and indexed Final alignment on the [v0.114.0 standard pair](histories/). It does not read the manual library or accept `-FixtureDir`.

```powershell
$env:STS2_GAME_DIR = '<game directory>'
dotnet run --project tests/Seedline.Tests -c Release -- -method '*MeasureFreshFinalOnStandardPair' -showLiveOutput
```
