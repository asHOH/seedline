# Run comparison fixtures

UI probes, manual inspection and [SpireAdvisor run generation](generation.md) for [run comparison](../../docs/history-comparison.md). Run these commands from the repository root in PowerShell 7.

## Choosing a check

```powershell
# Check the catalog, recording builds and evidence without launching the game.
./scripts/test-comparison-fixtures.ps1

# Inspect the divergent A10 pair without running automated checks.
./scripts/check-comparison-ui.ps1 -GameDir '<game directory>' -InspectionOnly

# Test live comparison and the standard history UI, then open the floor 7 split.
./scripts/check-comparison-ui.ps1 -GameDir '<game directory>' -Scenario live-map -Language zhs -WithStandard -KeepOpen
```

The [fixture selector](../../scripts/comparison-fixtures.ps1) picks the input files and build policy. Automated UI checks write logs, `result.json` and any screenshots they capture under the printed `.cache/comparison-ui-checks/` directory. Keep recordings and generation evidence in Git. Screenshots are for inspecting the current run.

| Policy | When to use it |
|---|---|
| Host | Live partner, replay, reset, cross-profile, run-end and default manual inspection require the running game's exact version and commit. On a mismatch, use a matching installation or [record matching runs](generation.md). Preserve the original build identifiers. |
| Legacy / Current | History-only checks use v0.114.0/a7b9a9c0 or v0.115.0/5b7e59a8 respectively. A newer host can display older histories. The standard check also verifies that cross-build replay stays hidden. |
| Layout | Full act-map checks validate the legacy inputs first, then substitute the host build on disposable copies to exercise layout. Manual inspection keeps the recorded build. |
| Mixed | `discovery-sparse` deliberately mixes recordings from different builds in a 1,000-history library. |

Use `-InspectionOnly -FixtureDir <path>` with the default scenario to browse custom histories without a build check. For checks that load a directory, `-FixtureDir` replaces that directory. Scenarios that combine specific files, such as `wide-hp`, use the named inputs. Automated live partner and replay probes expect a pair. Some open specific filenames or check particular floors. Update their assertions when replacing those recordings.

## Manual inspection window

```powershell
./scripts/check-comparison-ui.ps1 -GameDir '<game directory>' -Scenario <name> -Language zhs -KeepOpen
```

- **Modes:** Default runs checks on a private Windows desktop without touching installed mods or saves. `-KeepOpen` opens a minimized inspection window after checks pass. `-InspectionOnly` skips checks. Both use Vulkan for the manual window only. Automated checks and the installed game keep their usual renderer.
- **Window lifecycle:** Starts minimized without stealing focus and closes older inspection windows (across worktrees) without closing your regular game. Verify non-foreground startup with `./scripts/test-comparison-window.ps1 -GameDir '<game directory>'`.
- **Disposable profile** — Defaults to `zhs` (`-Language eng` for English), Fast mode, full unlocks, tutorials off and selectors closed.
- **Opening pair** — `-InspectionOnly` defaults to [divergent A10 wins](../inspection-histories/branch/) on SEEDLINEIRONCLADFAST3, with [CANDYGEM2330](candy-gem/histories/) also available. Both pairs use v0.115.0. Automated checks retain the [original A10 repeats](../inspection-histories/). For custom histories, `standard` and `potion-checks` prefer the compatible pair whose shorter run reached the highest floor.

## Fixture sets

Directories are relative to this guide unless linked. Unmarked recordings use v0.114.0/a7b9a9c0.

| Directory | Seed / setup | Covers |
|---|---|---|
| [inspection-histories](../inspection-histories/) | `SEEDLINEIRONCLADFAST3` (A10 wins, v0.115.0) | Matching gameplay for replay, live partner and ordinal checks |
| [inspection-histories/branch](../inspection-histories/branch/) | Same seed and build, divergent A10 wins | Default manual comparison, cross-profile routes splitting on floor 2 |
| `histories/` | `SEEDLINEIRONCLADFAST3` (A7 win pair) | Default comparison, 4 route substitutions |
| `a9-a10/histories/` | `SEEDLINEIRONCLADFAST3` (A9 defeat vs. A10 win) | Cross-Ascension, defeat floor, second Act 3 boss, room spacing |
| `boots-compass/histories/` | `BOOTSCOMPASS197` (A9/A10 + Cocoa A10) | Winged Boots, Golden Compass vs. ordinary Act 2, shops/potions |
| `boots-branch/` | Single Boots history | Legacy branch, room details and wide HP rows with the millisecond pair |
| `live-boots/histories/` | `BOOTSCOMPASS197` (A10 wins, v0.115.0/5b7e59a8) | Shared floor 5 shop, floor 7 Winged Boots jump versus a normal fight, floor 8 rejoin, Golden Compass versus Very Hot Cocoa in Act 2 |
| `millisecond-replay/histories/` | `BOOTSCOMPASS197` (A10 win pair) | Millisecond timing (shown as tenths), Relic Trader, act-map split |
| `natural-drift/histories/` | `NATURALDRIFT201` (A10 win pair) | Native relic offers, rerolls, checkpoint reload (`SL 1`), `zhs` |
| `entry-inventory/histories/` | Checkpoint entry pair | Entry-inventory transitions and post-trade relic loss |
| `candy-gem/histories/` | `CANDYGEM2330` (A1 wins, v0.115.0/5b7e59a8) | SpireAdvisor Ironclad pair. Lasting Candy is the first ordinary relic. The two runs take Prismatic Gem and Alchemical Coffer respectively from Orobas. |
| `leaf-draw/histories/` | `LEAFDRAW31` (A1, v0.115.0/5b7e59a8) | SpireAdvisor Ironclad runs stopped on floor 4 after choosing Leafy Poultice or Arcane Scroll. Both also show a fixed Wood Carvings transformation. |
| `ordinals/histories/` | `ORDINAL52976` (A1 wins, v0.115.0/5b7e59a8) | SpireAdvisor Ironclad runs choosing Arcane Scroll or Neow’s Bones, which also granted Arcane Scroll. White Beast Statue is the first ordinary relic. |
| `potion-cards/histories/` | `FLASK378` (A1, v0.115.0/5b7e59a8) | SpireAdvisor Ironclad pair. The older run has no recorded selection. The newer run picks Anger on floor 2 and Uppercut on floor 3 from Attack Potions. |
| `potion-grants/histories/` | `FLASK586` (A1, v0.115.0/5b7e59a8) | SpireAdvisor Ironclad pair. The second run uses Orobic Acid on floor 3. |
| `conveyor/histories/` | `BELT357` (A1, v0.115.0/5b7e59a8) | SpireAdvisor Ironclad pair routed to Endless Conveyor on floor 4. One buys six dishes, the other observes the chef. Both stop on floor 7. |
| `counter-pair/histories/` | `BOOTSCOMPASS197` (A10 win pair) | Relic counters (Shuriken/Nunchaku/Lasting Candy), separate tips for three boss cards and the added Power, removals |
| `observations/` | `SEEDLINEIRONCLADFAST3` (enhanced A7) | Potion belts, split timing, turn HP losses, reloads vs. legacy |

## Scenarios

For shared comparison changes, add `-WithStandard` to the focused command. It first checks the English standard pair, including room headers, inventory, selectors and legacy replay visibility. The focused check keeps its own fixtures and language. Only the focused scenario opens a window with `-KeepOpen`.

```powershell
./scripts/check-comparison-ui.ps1 -GameDir '<game directory>' -Scenario fight-ordinals -Language zhs -WithStandard
```

The `reward-inspection` probe also exports the selected pair with floor 8 selected and floors 19 and 23 pinned. It checks both histories, the floor metadata, the screenshot and the limited file set without opening a file manager.

- **HP trend** — `hp-trend -Language zhs` checks the hover-only chart, miniature room icons, unchanged HP, shared nodes, defeat, the extra boss, swapping and the solo low-HP fade. Compare `hp-trend-route-single.png` and `hp-trend-chart-single.png` to see the relics and deck stay in place. Add `-KeepOpen` and hover the heart beside Act 1 to inspect the chart. Select single-run inspection on the right to see the A9 run drop to 15 HP, recover and later reach zero.
- **Ancient cards** — `ancient-cards -Language zhs` captures Pael’s two Relax grants and the six Maul transformations from Claws. Checks matching rows of cards and transformation labels, spacing, individual tips and row breaks between sources. Exactly four cards share a row. Larger groups wrap after three.
- **Endless Conveyor** — `dish-ordinals -Language zhs` checks skipped candidates, the fixed fifth dish, a locked offer and a declined dish.
- **Events** — `event-ordinals -Language zhs` checks separate event and room positions across three acts and excludes Ancients.
- **Unknown rooms** — `unknown-ordinals -Language zhs` covers events, fights and treasure across acts. `compass-ordinals -Language zhs` checks a forced event.
- **Fights** — `fight-ordinals -Language zhs` checks ordinary fights including a `?`, the act reset, separate elites and an unnumbered boss.
- **Potion cards** — `potion-cards -Language zhs` checks that only the selected card is green on both Attack Potion uses and that older offers remain unmarked. `potion-grants -Language zhs` checks all three Orobic Acid grants in order.
- **Potion effects** — `potion-effects -Language zhs` checks Attack and Power Potion uses. `potion-discard -Language zhs` checks a discarded Attack Potion.
- **Potion drop checks** — `potion-checks -Language zhs` covers a crossed flask in the reward row and combined tips on collected and skipped potions. The direct addition pair covers a guaranteed drop, and the reward positions pair lacks drop records.
- **Transformations** — `transform-ordinals -Language zhs` checks both Leafy Poultice draws, the transformation label and a fixed result.
- **Direct additions** — `permanent-ordinals -Language zhs` checks the same Feed in both runs and the separate curse pool.
- **Reward positions** — `reward-ordinals -Language zhs` checks the shared potion row and exclusive relic by shop number, independent relic and potion draws, combat gold and chest numbers across acts.
- **Mixed card rewards** — `candy-gem -Language zhs` checks the separate group and Power counts with and without Prismatic Gem on floor 20. Also captures the Act 1 boss, a transformation and Colorful Philosophers.
- **Reward inspection:** `reward-inspection -Language zhs` moves a skipped card reward from floor 15 to the floor 16 rest site on the disposable copy. Checks the matching reward separately from the floor 8 upgrade and floor 22 removal. Check the floor 4 shop and floor 22 removal tips. On floor 19, move across the original and rerolled cards to see groups 7 and 8. Each group keeps one tip open through both gaps. Also checks previews beside a pinned room, pinning both rooms, dragging and independent inventory selection.

- **History comparison & solo:** `standard`, `localized` (`-Language zhs`), `boots-compass`, `double-boss`, `millisecond-replay`, `observations`, `wide-hp` (expand the elite’s HP history), `entry-inventory`, `counter-pair`, `solo-*`, `run-years`, `build-warning`.
- **Act maps** — `act-map-legacy` checks separate visited routes from older recordings. For full layouts, `act-map`, `act-map-fur-coat`, `act-map-shared-coat`, `act-map-extra-boss`, `act-map-overlap`, `act-map-underdocks` and `act-map-modifiers` use synthetic copies with the test host’s build identifiers. Manual inspection retains the recorded build.
- **Play again** — `replay-entry`, `replay-profiles`, `blocked-replay` and `active-replay` use the [v0.115.0 A10 pair](../inspection-histories/). The first checks a same-profile launch without remembering the choice and the audio requests. The launcher uses dummy audio, so it cannot verify audible playback. Use `replay-profiles` for the chooser, cancel, cross-profile Continue, setting and clearing the default, one-time alternatives, slot reuse and repeat starts. `blocked-replay` checks occupied profiles and revalidation at confirmation. `active-replay` covers the lock during a run without a save.
- **Reset prompts** — `reset-prompts -Language zhs` checks controller cancellation, confirmation, profile isolation and the return of the replay chooser and both notices. Add `-KeepOpen` to inspect General settings with all three prompts suppressed.
- **Live routes** — `live-map` checks the Boots split, rejoin, room tips and route toggle. Use `live-landmarks` for the Ancient and boss markers, `live-map-act2` for the separate Golden Compass column, and `live-route-colors` for visibility on each act's parchment.
- **Live rewards** — `live-shop` visits another shop first so the floor 5 shops have different stock. `live-grant` moves the floor 2 potion from the combat reward to an Alchemize grant on both disposable histories.
- **Partner settings and run end** — `live-partner-modes` models an A9 Standard defeat and an A10 Dread victory on disposable copies. `live-partner-resume` checks selection and settings across restarts. `live-no-match` and `live-unseeded` check that settings stay hidden. Use `run-end-victory`, `run-end-defeat`, `run-end-disabled` and `run-end-floor-one` for the end screen.
- **Cross-profile comparison** — `cross-profile -Language zhs` checks newest-first pairing, both selectors, swapping and live partner selection across all three profiles. Two runs share a filename and start time. Continue must restore the chosen profile’s route. Add `-KeepOpen` to inspect Profile 1 against Profile 3.
- **Partner discovery** — `discovery-early`, `discovery-late`, `discovery-none` and `discovery-sparse` measure first open and cached reopen with 1,000 histories. The late check times the first left page. Early and sparse time the right menu. `discovery-dense` checks that the right menu skips a different seed and the left menu can still select it. `discovery-backup` and `discovery-legacy` exercise native recovery and migration during automatic pairing. `discovery-picker-fallback` exercises both when opening the right menu.
- **Perf & other:** `discovery-interrupt`, `discovery-same-start`, `discovery-small`, `large-profile`, `sweep`, `seeded-opt-out`, `vanilla-seed`, `content-notice`.

### Comparison timing

- `timing-standard` measures first open, cached reopen and swap. Use `-Scenario timing-entry` for first and repeat visits to floor 45. Compare callback and complete-draw times on the same renderer.
- Run `MeasureFreshFinalOnStandardPair` in Release with `-showLiveOutput` for fresh versus indexed alignment.
