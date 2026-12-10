# Run comparison fixtures

Automated UI checks, manual inspection launcher, and recorded run fixtures for [Run comparison behavior](../../docs/history-comparison.md).

## Manual inspection window

Run [check-comparison-ui.ps1](../../scripts/check-comparison-ui.ps1) from the repository root:

```powershell
./scripts/check-comparison-ui.ps1 -GameDir '<game directory>' -Scenario <name> -Language zhs -KeepOpen
```

- **Checks vs. inspection:** Default runs automated checks on a private Windows desktop (fails rather than stealing focus if the private desktop cannot start) without altering installed mods or player saves. Add `-KeepOpen` to open a minimized manual inspection window after checks pass, or `-InspectionOnly` to skip checks and open the fixture directly.
- **Window lifecycle:** The manual inspection window starts minimized without taking focus; restore it from the taskbar. Once ready, the launcher closes older manual inspection windows (including across worktrees) without closing your regular game. Verify non-foreground startup with `./scripts/test-comparison-window.ps1 -GameDir '<game directory>'` (leave the window minimized).
- **Disposable profile defaults:** Uses Simplified Chinese (`zhs`) for the inspection window by default (`-Language eng` for English in both), Fast mode, full content and Ascension unlocks, tutorials disabled, and both selectors closed. The profile always includes compatible pairs on at least two seeds (`SEEDLINEIRONCLADFAST3` A9/A10 and `BOOTSCOMPASS197` Golden Compass), plus any extra histories in `-FixtureDir`.

## Fixture sets

Recorded histories are unchanged game output (v0.114.0/a7b9a9c0); per-run hashes and intervention logs live beside each fixture.

| Directory | Seed / setup | What it exercises | Metadata |
|---|---|---|---|
| `histories/` | `SEEDLINEIRONCLADFAST3`, Ironclad A7 win pair | Default comparison pair; 4 route substitutions, 0 reloads | [evidence.json](evidence.json), [interventions](route-interventions.jsonl) |
| `a9-a10/histories/` | `SEEDLINEIRONCLADFAST3`, Ironclad A9 defeat vs. A10 win | Cross-Ascension pairing, defeat floor, A10 second Act 3 boss, room spacing | [evidence.json](a9-a10/evidence.json), [interventions](a9-a10/route-interventions.jsonl) |
| `boots-compass/histories/` | `BOOTSCOMPASS197`, Ironclad A9/A10 + Very Hot Cocoa A10 | Winged Boots jumps, Golden Compass 18-floor vs. ordinary 16-floor Act 2, shops/potions/events | [evidence.json](boots-compass/evidence.json), [alternate](boots-compass/alternate/evidence.json) |
| `boots-branch/` | Single Boots branch history | Live map split/rejoin and Winged Boots curve rendering | — |
| `millisecond-replay/histories/` | `BOOTSCOMPASS197`, Ironclad A10 win pair (ms timestamps) | Millisecond-recorded timing displayed as tenths, Relic Trader, act-map splits | [evidence.json](millisecond-replay/evidence.json) |
| `natural-drift/histories/` | `NATURALDRIFT201`, Ironclad A10 win pair | Native relic offers, rerolled card rewards, checkpoint reload (`SL 1`), localization | [evidence.json](natural-drift/evidence.json) |
| `entry-inventory/histories/` | Checkpoint entry pair | Entry-inventory transitions and post-trade relic loss (floor 48 Bowler Hat) | — |
| `counter-pair/histories/` | `BOOTSCOMPASS197`, Ironclad A10 win pair | Persistent relic counters (Shuriken/Nunchaku/Lasting Candy) and card removals | [interventions](counter-pair/route-interventions.jsonl) |
| `observations/` | `SEEDLINEIRONCLADFAST3`, enhanced A7 capture | Entry/victory potion belts, split timing, turn-by-turn HP losses, checkpoint reloads vs. legacy run | — |

## Key scenarios

Pass `-Scenario <name>` (and `-FixtureDir` where noted) to `check-comparison-ui.ps1`. See [check-comparison-ui.ps1](../../scripts/check-comparison-ui.ps1) and [Probe.cs](../Seedline.ComparisonUi/Probe.cs) for the complete scenario list and assertions.

| Category | Scenarios | Fixture / notes |
|---|---|---|
| **Comparison & solo** | `standard`, `localized`, `natural-drift`, `double-boss`, `room-spacing`, `boots-compass`, `millisecond-replay`, `observations`, `entry-inventory`, `counter-pair`, `solo-switch`, `solo-only`, `solo-unmatched`, `run-years`, `build-warning`, `back-layout` | Match `-FixtureDir` to the fixture table (`localized` uses `natural-drift/histories` with `-Language zhs`; `solo-switch` uses `counter-pair/histories`). |
| **Act map previews** | `act-map`, `act-map-fur-coat`, `act-map-shared-coat`, `act-map-extra-boss`, `act-map-overlap`, `act-map-underdocks`, `act-map-modifiers` | `act-map*` Compass/Fur Coat scenarios use `millisecond-replay/histories`; `act-map-extra-boss` uses `boots-compass/histories`; `act-map-overlap`/`underdocks` use `natural-drift/histories`. |
| **Live map & replay** | `replay-entry`, `live-map`, `live-landmarks`, `live-map-act2`, `live-route-colors`, `live-grant`, `live-shop`, `live-partner-resume`, `live-partner-modes`, `blocked-replay`, `run-end-victory`, `run-end-defeat`, `run-end-floor-one`, `live-no-match`, `live-unseeded` | Exercise Play again, live route discs, Act 2 Compass/Spoils columns, partner persistence, Dread/Standard picker, and run-end handoff. |
| **Discovery & perf** | `discovery-small`, `discovery-early`, `discovery-late`, `discovery-none`, `discovery-interrupt`, `discovery-sparse`, `large-profile`, `sweep` | Timing and read-count checks for 100–1,000 history profiles (`discovery-sparse` builds a playable 1,000-history library; `sweep` uses `boots-compass/histories`). |
| **Other UI** | `seeded-opt-out` | Seeded right-click Start confirmation and inactive HUD. |
