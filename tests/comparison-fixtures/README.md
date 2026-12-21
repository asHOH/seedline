# Run comparison fixtures

Run from the repository root in PowerShell 7. The [UI checks](../Seedline.ComparisonUi/) exercise [run comparison](../../docs/history-comparison.md) on a private Windows desktop with disposable profiles. See [comparison rules](../../docs/comparison-rules.md) for expected matches and [decision tests](../Seedline.Tests/DecisionComparisonTests.cs) for edge cases.

```powershell
# Validate recordings and build requirements without launching the game.
./scripts/test-comparison-fixtures.ps1

$game = '<game directory>'
# Choose one example.
./scripts/check-comparison-ui.ps1 -GameDir $game
./scripts/check-comparison-ui.ps1 -GameDir $game -Scenario decisions-shop -Language eng,zhs -Parallel -KeepOpen
./scripts/check-comparison-ui.ps1 -GameDir $game -Scenario live-map -Language zhs -WithStandard -KeepOpen
```

While editing, run the smallest [scenario](#scenarios) that exercises the change. Once the affected code settles, check the other views that share it. For example, iterate on shop shelves with `decisions-shop`, then check real purchases in `decisions` and room previews in `reward-inspection`. `-WithStandard` runs the default English check first.

Check text or layout in English and Simplified Chinese (`zhs` covers both Chinese locales). Use `-Scenario localized -Language zhs` for general Chinese layout checks. Inspect the full view at normal size in screenshots or the [manual window](#manual-inspection-window). Try the changed interaction and a related state for shared behavior, such as run colors after swapping sides.

Reuse this task’s screenshots when the view and its inputs are unchanged, including code, localized text, assets, game build, fixture and interaction. Rerun changed assertions even when the screenshots still apply.

Pass comma-separated names to `-Scenario` or `-Language` to build once for a batch. Each scenario runs in every selected language with its own profile. After the whole batch passes, `-KeepOpen` opens the last scenario in the last selected language.

Use `-Parallel` to run independent checks two at a time. The two automated renderer slots are shared across worktrees. Omit the switch to run the batch in order. `-WithStandard` always finishes first and the two launches of `live-partner-resume` stay together.

Automated checks print the directory under `.cache/comparison-ui-checks/` containing logs, `result.json` and any screenshots. Keep screenshots out of Git.

The disposable renderer writes its result after the scenario returns, then exits directly to avoid a crash during Godot shutdown. The launcher requires both a passing result and exit code zero. Automated checks cover closing the comparison in the game, but not quitting the game itself. Use the manual window to check normal game shutdown.

## Manual inspection window

Leave one window open for the final version. Use `-KeepOpen` on the last required check to open the selected scenario after it passes. If checks already passed, keep the matching window or use `-InspectionOnly` to open one without repeating them.

The window starts minimized and defaults to Simplified Chinese. Use `-Language eng` for English. Once ready, it replaces the previous inspection window across worktrees and leaves your regular game alone.

```powershell
$game = '<game directory>'
# Choose one window.
./scripts/check-comparison-ui.ps1 -GameDir $game -InspectionOnly
./scripts/check-comparison-ui.ps1 -GameDir $game -InspectionOnly -Scenario solo-only
./scripts/check-comparison-ui.ps1 -GameDir $game -InspectionOnly -FixtureDir tests/comparison-fixtures/live-boots/histories
```

- **Default** opens the [two A10 wins](../inspection-histories/routes/) that split on 15, 14 and 13 floors across the three acts, with [Candy/Gem](candy-gem/histories/) available in the selectors.
- **Focused** uses only the scenario’s prepared histories. `solo-only` has one run. `cross-profile` sets up three profiles and `discovery-sparse` keeps all 1,000 histories.
- **Custom** reads the `.run` files directly in the supplied directory. Use `-InspectionOnly -FixtureDir` without `-Scenario` to skip build validation. If several pairs match, the launcher prefers the pair whose shorter run reached the highest floor.

To verify startup without taking focus, run `./scripts/test-comparison-window.ps1 -GameDir $game`. To check that a failed parallel batch leaves the window alone, run `./scripts/test-comparison-batch.ps1 -GameDir $game`.

## Fixture sets

The [fixture selector](../../scripts/comparison-fixtures.ps1) maps scenarios to files and build requirements. `-FixtureDir` replaces directory inputs. It leaves named files such as the `wide-hp` pair in place.

**Exact builds.** Replay, reset, run end, cross-profile, live partner comparisons and the default window require the recorded game version and commit. Use a matching installation or [generate new recordings](generation.md). Automated checks in this group expect two histories and may depend on specific filenames or floors.

**Older builds.** History checks can display older recordings such as the [standard A7 pair](histories/). Cross-build replay stays hidden. Full act-map checks substitute the host build on disposable copies for layout only. Manual inspection keeps the recorded build.

## Scenarios

For the HP chart, hover the heart at the upper right of the route area in `hp-trend`. In `reward-inspection`, hover the original and rerolled cards on floor 19.

In `decisions`, click the cards below the route. Hover the card offer on floors 35 and 27 to highlight fights in different acts. Switch to the flask or chest and try **Differences only**. Choose the character to restore the inventory and check that the funnel is disabled. Use `decisions-branch` for the [Act 1 split](../inspection-histories/branch/) and `decisions-long` for Natural Drift. Check empty tabs in `transform-ordinals`, different end floors in `potion-grants` and incomplete history in `build-warning`.

With the older run on the left in `decisions`, follow floor 14 across Potions. Usage pairs with 14, the drop check with 19 and the Stable Serum choice with 21. Swap runs and check the links in reverse. In `decisions-branch`, preview both versions of Burning Pact on floors 11 and 19. Check that the shared choices and route highlights stay visible.

In `decisions-long`, check the two Slippery Bridge rows and the grouped Colossal Flower choices. In `decisions-bridge`, one run removes Strike instead of Defend. Turn on **Differences only** to hide the wider matching prompt and check that Hold On stays aligned. In `dish-ordinals`, check that the six Endless Conveyor decisions keep both choices aligned after the runs diverge.

In `decisions-wing`, the left run’s card menus simulate Pael’s Wing after Act 1. Compare its sacrifice on floor 23 with the other run’s skip on floor 19. Swap runs to check the colors and alignment.

In `decisions-shop`, the disposable histories simulate a changed unsold relic on floors 4 and 15 with the same purchases. Turn on **Differences only** to check both verdicts. On floors 37 and 36, one player enters with The Courier and buys two replacements. Check the four restocks, the two different removed cards and the prices, then swap runs.

In `wide-hp`, expand the upper Act 2 elite’s HP history on floor 31. The room should stay under the pointer and the three act starts should line up.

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
