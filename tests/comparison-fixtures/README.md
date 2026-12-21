# Run comparison fixtures

Run from the repository root in PowerShell 7. [UI checks](../Seedline.ComparisonUi/) use disposable profiles on a private Windows desktop. See [player controls](../../docs/history-comparison.md), [matching rules](../../docs/comparison-rules.md) and [decision tests](../Seedline.Tests/DecisionComparisonTests.cs).

```powershell
# Validate recordings and build requirements without launching the game.
./scripts/test-comparison-fixtures.ps1

$game = '<game directory>'
# Choose one example.
./scripts/check-comparison-ui.ps1 -GameDir $game
./scripts/check-comparison-ui.ps1 -GameDir $game -Scenario decisions-shop -Language eng,zhs -Parallel -KeepOpen
./scripts/check-comparison-ui.ps1 -GameDir $game -Scenario live-map -Language zhs -WithStandard -KeepOpen
```

1. Iterate on the smallest relevant [scenario](#scenarios). Once stable, check related views. For shop shelves, start with `decisions-shop`, then check purchases in `decisions` and previews in `reward-inspection`.
2. Inspect the full view at normal size in screenshots or the [manual window](#manual-inspection-window). Try the changed interaction and a related state such as swapping runs. Check text and layout in English and Simplified Chinese (`zhs` covers both Chinese locales).
3. Reuse this task’s screenshots only for unchanged code, text, assets, build, fixtures and interactions. Rerun changed assertions. Keep screenshots out of Git.

**Batches.** Pass unquoted comma-separated names to `-Scenario` and `-Language` to build once and check each combination separately. Use `-Scenario localized -Language zhs` for Chinese layout. Add `-WithStandard` to run the English-only default check first. `-Parallel` shares two renderer slots across worktrees and keeps both `live-partner-resume` launches together.

**Results.** The launcher prints the directory under `.cache/comparison-ui-checks/` containing logs, screenshots and `result.json`. Success requires a passing result and exit code zero. The renderer exits directly. Use the manual window to test normal game shutdown.

## Manual inspection window

Leave **one final window** open. After the whole batch passes, `-KeepOpen` opens the last scenario in the last specified language. If checks already passed, keep the matching window or use `-InspectionOnly` without rerunning them.

The window starts minimized in Simplified Chinese unless you specify a language (`-Language eng` for English). Once ready, it replaces the previous inspection window across worktrees without touching your regular game.

```powershell
$game = '<game directory>'
# Choose one window.
./scripts/check-comparison-ui.ps1 -GameDir $game -InspectionOnly
./scripts/check-comparison-ui.ps1 -GameDir $game -InspectionOnly -Scenario solo-only
./scripts/check-comparison-ui.ps1 -GameDir $game -InspectionOnly -FixtureDir tests/comparison-fixtures/live-boots/histories
```

- **Default** opens [two A10 wins](../inspection-histories/routes/) with [Candy/Gem](candy-gem/histories/) in the selectors.
- **Focused** uses the scenario’s histories, including three profiles for `cross-profile` or 1,000 histories for `discovery-sparse`.
- **Custom** uses `.run` files directly in the directory. `-InspectionOnly -FixtureDir` without `-Scenario` skips build validation. Among matching pairs, the launcher maximizes the shorter run’s end floor.

Test startup without taking focus with `./scripts/test-comparison-window.ps1 -GameDir $game`. Test window preservation after batch failure with `./scripts/test-comparison-batch.ps1 -GameDir $game`.

## Fixture sets

The [selector](../../scripts/comparison-fixtures.ps1) maps scenarios to recordings. `-FixtureDir` replaces directory inputs, leaving named files such as the `wide-hp` pair in place.

- **Exact build** — Replay, reset, run end, cross-profile, live partner comparisons and the default window require matching game version and commit. Use a matching installation or [regenerate](generation.md). Automated checks here expect two histories and may require specific filenames or floors.
- **Older builds** — History checks can use the [standard A7 pair](histories/) and other older recordings. Cross-build replay stays hidden. Only automated full act-map layout checks substitute the host build on disposable copies.

## Scenarios

### Manual checks

| Scenario | Interaction |
|---|---|
| `hp-trend`, `wide-hp` | Hover the heart above the route. In the wide view, expand the upper elite on floor 31 and watch the pointer position and act alignment. |
| `reward-inspection` | Hover the original and rerolled cards on floor 19. |
| `decisions` | Hover the card offer on floors 35 and 27 to highlight different acts. Try **Differences only**, then return to Inventory. |
| `decisions` → Potions | With the older run on the left, follow floor 14 to Usage on 14, drop check on 19 and Stable Serum choice on 21. Swap and trace back. |
| [`decisions-branch`](../inspection-histories/branch/) | Preview Burning Pact on floors 11 and 19 without obscuring shared choices or highlights. |
| `decisions-long`, `decisions-bridge` | Inspect Slippery Bridge and grouped Colossal Flower choices. In the Bridge variant, filter out the widest prompt and watch Hold On alignment. |
| `decisions-wing` | Swap the simulated Pael’s Wing sacrifice on 23 and skip on 19. Check colors and alignment. |
| `decisions-shop` | Filter identical purchases with different unsold stock on 4 and 15. Swap and check Courier restocks, removals and prices on 37 and 36. |
| `dish-ordinals` | Follow both Endless Conveyor choices past the split. |
| `transform-ordinals`, `potion-grants`, `build-warning` | Check empty tabs, unequal end floors and incomplete history respectively. |

### Scenario index

| What to check | Scenarios |
|---|---|
| History and selectors | `standard`, `localized`, `history-picker-modes`, `solo-only`, `solo-switch`, `solo-unmatched`, `cross-profile` |
| Timing and compatibility | `observations`, `millisecond-replay`, `run-years`, `long-duration`, `build-warning` |
| Room layout and HP | `hp-trend`, `wide-hp`, `double-boss`, `defeat-floor`, `room-spacing`, `back-layout`, `portrait-retry` |
| Routes and inventory | `boots-compass`, `boots-branch`, `natural-drift`, `entry-inventory`, `entry-offset`, `counter-pair`, `inventory-overflow` |
| Act maps | `act-map`, `act-map-legacy`, `act-map-fur-coat`, `act-map-shared-coat`, `act-map-extra-boss`, `act-map-overlap`, `act-map-underdocks`, `act-map-modifiers` |
| Room numbering | `fight-ordinals`, `event-ordinals`, `unknown-ordinals`, `compass-ordinals` |
| Decisions and rewards | `decisions`, `decisions-branch`, `decisions-long`, `decisions-bridge`, `decisions-wing`, `decisions-shop` |
| Rewards and cards | `reward-inspection`, `reward-ordinals`, `dish-ordinals`, `permanent-ordinals`, `transform-ordinals`, `ancient-cards`, `candy-gem` |
| Potions | `potion-checks`, `potion-effects`, `potion-discard`, `potion-cards`, `potion-grants` |
| Play again and prompts | `replay-entry`, `replay-profiles`, `extended-profiles` (12 slots), `blocked-replay`, `active-replay`, `reset-prompts`, `seeded-opt-out`, `vanilla-seed`, `content-notice` |
| Live routes and rewards | `live-map`, `live-landmarks`, `live-map-act2`, `live-route-colors`, `live-shop`, `live-grant` |
| Live partners | `live-partner-modes`, `live-partner-resume`, `live-no-match`, `live-unseeded` |
| Run end | `run-end-victory`, `run-end-defeat`, `run-end-disabled`, `run-end-floor-one` |
| Partner discovery | `discovery-small`, `discovery-early`, `discovery-late`, `discovery-none`, `discovery-sparse`, `discovery-dense`, `discovery-interrupt`, `discovery-same-start` |
| History recovery | `discovery-backup`, `discovery-legacy`, `discovery-picker-fallback` |
| Performance | `large-profile`, `sweep`, `timing-standard` (open, reopen, swap), `timing-entry` (floor 45) |

To compare fresh and indexed inventory alignment, run `dotnet run --project tests/Seedline.Tests -c Release -- -method '*MeasureFreshFinalOnStandardPair' -showLiveOutput`.
