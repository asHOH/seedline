# Run comparison fixtures

For matching rules, see [Run comparison behavior](../../docs/history-comparison.md). The [Ancient relic hover](boots-compass/screenshots/ancient-relic-hover.png) shows the other run's choice in the same act.

Room details show entry HP and gold, [signed HP and max-HP changes](boots-compass/screenshots/max-hp-change.png) and only the HP totals that changed. [Floor 15, Swarm of Slimes](screenshots/offset-hp.png) shows 6 damage and 6 healing without repeating exit HP. Event and campfire choices precede rewards. Between recorded entry and victory belts, show potion uses. Acquired potions stay in the item rewards row, followed by card offers. Shops show their recorded shelves. Card, relic and potion rewards have a [green outline when taken](boots-compass/screenshots/prism-potion.png). Skipped cards stay centered at 90% size with a gray cross and no outline. Skipped relics and potions retain a [red outline and gray cross](boots-compass/screenshots/nexus-potion.png). [The Future of Potions](boots-compass/screenshots/future-potions.png) shows the traded potion separately from the skipped card reward. Other offers retain their choice marks. Courier replacements share a separate row. Explanations of reward differences remain deferred. Comparison and single-run inspection follow the game's Simplified or Traditional Chinese setting. Use `-Scenario localized -Language zhs` with the natural-drift histories for the rendered language check. Controller navigation and other aspect ratios still need work.

## Real records

Use `-Scenario replay-entry` to start a fresh run from [Play again](screenshots/history-entry.png) and check its partner on the map. Use `-Language zhs` for [复盘](screenshots/history-entry-zhs.png). The `live-no-match` and `live-unseeded` scenarios count history reads across two map openings in a 100-history profile.

Use `-Scenario live-map-act2` for the [right-hand Act 2 route](millisecond-replay/screenshots/live-compass-column.png). The probe checks both directions of the Compass comparison, room hover in the column, and the first mismatching node on a Spoils map.

Use `-Scenario live-route-colors -Language zhs` to inspect [previous-route contrast on all four scrolls](screenshots/live-route-colors.png). The probe renders Overgrowth, substitutes Underdocks in memory, then visits Hive and Glory. Add `-KeepOpen` to leave the Glory map open.

Run `scripts/check-comparison-ui.ps1 -GameDir <game directory> -Scenario live-map` to exercise the map prototype. The probe opens a seeded Ironclad run, scripts its visited prefix from the floor-7 connected branch, and overlays the partner's recorded [Winged Boots route](boots-branch/live-route-split.png). It checks mouse hover at the split and [rejoin](boots-branch/live-shared.png), hidden future rows, look-ahead and reopening the map. Add `-KeepOpen` to inspect the fork interactively. Use `-Scenario live-landmarks -Language zhs -KeepOpen` for the in-run version line and the Ancient and boss discs. The window opens on the boss with look-ahead enabled.

Two Ironclad A10 wins on `NATURALDRIFT201` used native relic offers. Both took Winged Boots at Neow and diverged on floor 4. At [Orobas on floor 18](natural-drift/orobas.png), the left run took Driftwood and the right took Electric Shrymp. Hover floor 19 to see [the original and rerolled card offers](natural-drift/rerolled-reward.png) on the left and [SL 1 at the combat entry](natural-drift/checkpoint-reload.png) on the right. The right run exited and continued from its saved checkpoint. The left never reloaded. Both won on floor 49. [Run hashes, choices, Boots uses and all nine rerolls](natural-drift/evidence.json).

Open these two runs with `-Scenario natural-drift -FixtureDir tests/comparison-fixtures/natural-drift/histories -KeepOpen`. For a recorded relic loss, the entry-inventory pair shows [Bowler Hat on floor 48](entry-inventory/entry-lost-relic.png), one floor after its trade.

SpireAdvisor 1.2.0 played both Ironclad A7 runs on `SEEDLINEIRONCLADFAST3`, using Seedline 0.1.10 and game v0.114.0/a7b9a9c0. Run A followed its recommendations. Run B substituted four reachable, same-room-type route choices. Both won at floor 48 without reloads.

| Run | Cards | Relics | Offers |
|---|---:|---:|---:|
| A | 41 | 22 | 82 |
| B | 45 | 23 | 95 |

The histories are unchanged game output. [Evidence](evidence.json) records hashes and checks. [Route interventions](route-interventions.jsonl) record the four substitutions.

## A9 versus A10

Same setup and seed. A9 used four same-room-type route substitutions and died at Test Subject, floor 48. A10 followed SpireAdvisor and won through Aeonglass, floor 49. Both had zero reloads. [Evidence](a9-a10/evidence.json) includes the earlier A9 attempt, which died in Act 2.

Reproduce with `-FixtureDir tests/comparison-fixtures/a9-a10/histories -Scenario double-boss`.

Use the same fixture with `-Scenario room-spacing -KeepOpen` for [floor 25 on the A10 route](a9-a10/screenshots/room-spacing.png). The `−16 +22` changes center under current HP; the entry and exit totals align on their right edge.

[Overview](a9-a10/screenshots/overview.png) · [First boss](a9-a10/screenshots/first-boss-hover.png) · [Second boss](a9-a10/screenshots/second-boss-hover.png) · [Frozen routes while scrolling](a9-a10/screenshots/frozen-scrolled.png)

## Winged Boots and Golden Compass

SpireAdvisor 1.2.0 won two new Ironclad runs on `BOOTSCOMPASS197`, the first seed in the `BOOTSCOMPASS0` sequence matching both Ancient offers. Both runs followed its recommendation to take Winged Boots from Neow. At the Act 2 Ancient, both selected Tezcatara's offered Golden Compass instead of the recommended option. SpireAdvisor made the remaining decisions. Neither run reloaded.

| Ascension | Boots destination floors | Golden Compass floor | Final boss | Victory floor |
|---|---|---|---|---:|
| A9 | 7, 14, 15 | 18 | Queen | 50 |
| A10 | 7, 14, 15 | 18 | Aeonglass | 51 |

A third run repeated A10 with the same Act 1 route and took Very Hot Cocoa in Act 2. It won on floor 49 without a reload. The two A10s show the ordinary 16-floor Act 2 beside Golden Compass's 18-floor route. [Very Hot Cocoa run evidence](boots-compass/alternate/evidence.json) · [A10 routes](boots-compass/screenshots/alternate-a10.png) · [Act 2 Ancient choices](boots-compass/screenshots/alternate-ancient.png) · [Consecutive Doll Room choices](boots-compass/screenshots/doll-room.png) · [Slippery Bridge card offers](boots-compass/screenshots/slippery-bridge.png) · [Used and rewarded potions](boots-compass/screenshots/entomancer-potions.png) · [Used potion and removed card](boots-compass/screenshots/hopper-removals.png) · [Unused shop removal](boots-compass/screenshots/unused-shop-removal.png) · [Purchased shop removal](boots-compass/screenshots/purchased-shop-removal.png)

Reproduce with `-FixtureDir tests/comparison-fixtures/boots-compass/histories -Scenario boots-compass -KeepOpen`. Manual inspection opens on the two A10s, with the A9 also available in the selectors. [Run evidence](boots-compass/evidence.json) · [Comparison](boots-compass/screenshots/overview.png) · [Boots destination](boots-compass/screenshots/boots-combat.png) · [Tezcatara](boots-compass/screenshots/golden-compass.png) · [A10 extra boss](boots-compass/screenshots/extra-boss.png)

## Millisecond replay

Two new Ironclad A10 runs on `BOOTSCOMPASS197` took Winged Boots at Neow. The Golden Compass run followed the advisor otherwise and won at floor 51. The Very Hot Cocoa run took alternate same-room-type paths after floors 18, 34 and 40 and won at floor 49. Both defeated Aeonglass without reloading. Their histories store milliseconds; the comparison displays tenths. [Choices, times and fixture hashes](millisecond-replay/evidence.json) · [New comparison](millisecond-replay/screenshots/overview.png) · [Act 2 relics](millisecond-replay/screenshots/act-two-ancient.png) · [Relic Trader exchanges](millisecond-replay/screenshots/relic-trader.png) · [Final boss potion belts](millisecond-replay/screenshots/final-boss-potions.png)

Open the pair with `-Scenario millisecond-replay -FixtureDir tests/comparison-fixtures/millisecond-replay/histories -KeepOpen`.

## Experimental checkpoint view

Run the UI check with `-Scenario observations -KeepOpen` to compare a [real enhanced A7 capture](observations/1796546499.run) against the original Run B. Both used `SEEDLINEIRONCLADFAST3`. The enhanced capture came from pre-release validation of recorder commit `448acd5`; its environment still reports 0.1.12. Its SHA-256 is `c02f85fc74dcfacea003d2b1326942d1fb560c4f56551a7f85ecdb7d2767b14e`.

Hover floor 8 of the enhanced run to see [entry and victory belts](observations/checkpoint-belts.png) and split timing. Select the disclosure beside the HP change for [turns 1 and 3 plus the room's 6 HP of healing](observations/turn-losses.png). This recording grouped damage by source. New recordings retain the order of hits and healing, including turns with healing alone. Floor 9 shows the [entry reload](observations/reload-checkpoint.png). The older run has no checkpoint observations. Synthetic cases cover randomized menu choices, Winged Boots destinations and abandonment before the first visit, without altering the fixtures.

## Reproduce screenshots

Run `scripts/check-comparison-ui.ps1 -GameDir <game directory>` from this checkout. It builds the comparison UI test project, loads copies of the fixtures, exercises hover/inspection/selection/Back, verifies histories remain unchanged, and saves screenshots with its results. Capture runs only on a private Windows desktop. If Windows cannot start the renderer there, the check fails without opening a window on your desktop. Pointer events go to the game viewport. It does not alter installed mods or player saves.

Use `-Scenario seeded-opt-out -Language zhs` to check the seeded Start confirmation, its native Cancel and Select actions, and the inactive HUD. Add `-KeepOpen` to inspect the resulting run.

## Manual inspection window

Use `-Scenario run-end-victory -Language zhs -KeepOpen` (or `run-end-defeat`) to inspect the comparison opened from the run result. **Back** restores the result screen and its HUD.

Use `-Scenario run-end-floor-one -Language zhs -KeepOpen` to inspect the map after **Play again** on a floor-1 history. **Compare** starts off, with no partner selected.

Use `-Scenario act-map -FixtureDir tests/comparison-fixtures/millisecond-replay/histories -Language zhs -KeepOpen` for the act-title previews. Hover Glory to see the routes split on one map, or Hive to compare the ordinary and Golden Compass maps side by side.

Use `-Scenario act-map-fur-coat` with the same fixtures to see the eight marked Glory fights. Only the Compass run has Fur Coat, so its markers change from blue to gold when you swap the runs. Use `-Scenario act-map-shared-coat` to see the usual red markers when both runs obtained the coat.

Use `-Scenario act-map-extra-boss -FixtureDir tests/comparison-fixtures/boots-compass/histories -Language zhs -KeepOpen` for the A9/A10 pair. Hover Glory to see the shared route through the first boss and the A10-only path to the second.

The [four act previews](natural-drift/act-map-overlap.png) show shared rooms and paths in green. Use `-Scenario act-map-overlap -FixtureDir tests/comparison-fixtures/natural-drift/histories -Language zhs -KeepOpen` for the recorded pair. Use `-Scenario act-map-underdocks` with the same fixtures for the fourth capture. It substitutes Underdocks and its Waterfall Giant boss in the disposable histories, keeping the Act 1 routes on their original seeded topology.

Use `-Scenario live-grant -Language zhs -KeepOpen` for the green floor-2 Shrinker Beetle fight. Both fixture copies receive Liquid Bronze from Alchemize instead of a combat reward.

Use `-Scenario live-shop -Language zhs -KeepOpen` to inspect the blue floor-5 shop below the rest site. Hover it to see the live run's second shop beside the partner's first.

Use `-Scenario run-years -Language zhs -KeepOpen` for two recent selections and a two-year-old dropdown entry. Open either selector to see year prefixes, then select the older run to show years on both closed selectors.

Use `-Scenario live-partner-resume -Language zhs -KeepOpen` to check partner persistence across a game restart and leave a continued run open on its partner's route.

Use `-Scenario live-partner-modes -Language zhs -KeepOpen` to inspect the two-line **Compare** panel below the map legend. The picker starts closed with the A10 Dread victory selected. The Standard A9 replay is also available.

The **manual inspection window** starts minimized without taking focus. Restore it from the taskbar to inspect the prepared fixture. Run `scripts/check-comparison-ui.ps1 -GameDir <game directory> -KeepOpen` to open it after the rendered checks pass. Use `-InspectionOnly` instead to open the fixture without running or reporting those checks. Once the new window is ready, the launcher closes older manual inspection windows, including those from other worktrees. It does not close your regular game.

To check the Windows launch behavior, run `scripts/test-comparison-window.ps1 -GameDir <game directory>`. Leave the new window minimized during the check. It must reach fixture readiness without a foreground activation.

Use `-Scenario blocked-replay -Language zhs -KeepOpen` to open Run History with a saved run in the disposable profile. Hover **Play again** or move focus down from **Inspect / compare** to see why replay is blocked.

The window defaults to Simplified Chinese even when the automated check runs in English. Pass `-Language eng` to explicitly use English for both. The window uses a separate disposable profile with Fast mode, the game's full content and Ascension unlocks, and tutorials disabled. The selected fixture opens with both selectors closed. The profile includes compatible pairs on at least two different seeds: the A9/A10 Test Subject pair on `SEEDLINEIRONCLADFAST3` and the Golden Compass pair on `BOOTSCOMPASS197`. To switch seeds, choose one run in the left selector and its matching partner in the right. The launcher keeps other recorded histories on the fixture's seed available too.

The selectors identify runs by local time, Ascension and result. In China time on December 6, 2026, the Test Subject pair is the **06:07 A9 defeat** and **06:03 A10 victory**. The Golden Compass pair is the **19:23 A9 and A10 victories**.

For the checkpoint inventory comparison, use `-Scenario entry-inventory -FixtureDir tests/comparison-fixtures/entry-inventory/histories -KeepOpen`. Switch from a shared node to [floor 7](entry-inventory/entry-floor-seven.png). The selection should ease to the split over 0.36 seconds and enclose the enlarged icons on hover. Both inventories show their entry decks and relic counters.

Use `-Scenario counter-pair -FixtureDir tests/comparison-fixtures/counter-pair/histories -KeepOpen` for two new SpireAdvisor A10 Ironclad wins on `BOOTSCOMPASS197`. Both took Winged Boots from Neow. The test harness substituted Shuriken, Nunchaku and Lasting Candy into the first three generic relic reward draws. The left run followed the Advisor and acquired them on floors 7, 10 and 11. The right run [took a connected fight instead of jumping to the elite on floor 7](counter-pair/route-interventions.jsonl) and acquired them on floors 10, 11 and 13. Both histories are unchanged game output. Select the Act 1 boss to compare [the recorded relic counters](counter-pair/entry-counters.png) or floor 23 to see [one removed Strike on the left and two on the right](counter-pair/entry-card-removals.png).

Check [single-run inspection](screenshots/single-run.png) with `-Scenario solo-switch -FixtureDir tests/comparison-fixtures/counter-pair/histories`. Use `-Scenario solo-only` or `-Scenario solo-unmatched` to check direct single-run inspection with one history or two incompatible histories.

For opt-in timing comparisons, run `-Scenario discovery-small` with two histories or `discovery-early` with 1,000. Both measure the first frame with Back and the longest frame through partner selection. `discovery-late` and `discovery-none` check a full 1,000-history scan. `discovery-interrupt` checks Back during discovery, changing the selected history, and preserving a floor selection while a picker finds a late match.

For a playable 1,000-history profile, run `-Scenario discovery-sparse -Language zhs -KeepOpen`. Optionally point `-FixtureDir` at an existing history library. The launcher copies one history per distinct seed and fills remaining slots with distinct-seed copies of recorded fixtures. Only `BOOTSCOMPASS197` and `SEEDLINEIRONCLADFAST3` repeat. It times the first route, settled inventory, and worst drawn frame on open and cached reopen, then opens a fresh copy of the same library without expanding either selector.

Run `-Scenario large-profile` with the default fixtures to check that browsing loads only the selected history, discovery stops at the first compatible partner, and reopening does not reread files. It also checks whether a selected row that arrives late is revealed or left offscreen after the player scrolls.

For the map swipe benchmark, use `-FixtureDir tests/comparison-fixtures/boots-compass/histories -Scenario sweep`. It sends 51 pointer moves across shared Act 1 nodes, one per rendered frame, and checks that the last node opens both panels. On the same host, synchronous pointer handling went from 37.75 to 0.82 ms at the median and from 102.04 to 1.67 ms at p95. These timings exclude the final settled panel build.

[History entry](screenshots/history-entry.png) · [Overview](screenshots/overview.png) · [Selector menu](screenshots/selector-menu.png) · [Swap hover](screenshots/swap-hover.png) · [Native Back hover](screenshots/back-hover.png) · [Room hover](screenshots/map-hover.png) · [The Obscura](screenshots/obscura-room-hover.png) · [Elite rewards](screenshots/elite-room-hover.png) · [Neow](screenshots/neow-room-hover.png) · [Event choice and rewards](screenshots/event-room-hover.png) · [Shop shelves](screenshots/shop-hover.png) · [Four-card reroll and Pael's Wing (synthetic)](screenshots/synthetic-reroll.png) · [Shared room](screenshots/shared-room-hover.png) · [Shared fight with different offers](screenshots/shared-card-rewards.png) · [Shared boss with the same offer](screenshots/shared-same-reward.png) · [Different resolutions](screenshots/different-resolution-hover.png) · [Card hover](screenshots/card-hover.png) · [Relic hover](screenshots/relic-hover.png)
