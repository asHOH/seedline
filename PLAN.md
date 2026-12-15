# Seedline roadmap

Priorities cover player features, testing and compatibility. See [Run comparison](docs/history-comparison.md) and [Compatibility and saves](docs/compatibility.md) for current behavior.

## Next

- [ ] Use a native StS2 hover tip to explain a card reward's sequence and position in plain language only when one position describes the offer. Omit a group number for mixed-sequence offers.
- [ ] Explain same-room reward differences that existing histories can establish, such as an earlier reroll advancing a card sequence. Distinguish missing evidence from an unexplained difference.
- [ ] Jump to the first or next difference in routes, decisions or rewards.
- [x] Export diagnostics for the selected pair of runs and floor directly from the comparison screen.
- [ ] Export individual runs and import them as read-only histories, separate from personal history and statistics. Support comparison and replay with the imported route on the live map.

## Planned

- [ ] Expand automated same-seed checks across routes that vary the number and order of fights, shops and events. Compare corresponding reward opportunities across floors.
- [ ] Extend route highlighting to relics and potions when recorded draws identify a unique match across floors.
- [ ] Explain more reward differences by extending [history recording](docs/history-recording.md) where needed. Keep older histories readable and mark missing evidence as unknown.
- [ ] Verify [RitsuLib compatibility](docs/compatibility.md#ritsulib-and-modded-characters) on StS2 v0.115.0 in both load orders.

## Awaiting external verification

These checks require hardware or environments unavailable to the maintainer. Community verification is welcome.

- [ ] Verify native macOS gameplay on Apple Silicon.
- [ ] Verify native macOS gameplay on Intel.
- [ ] Verify that a Seedline run can resume on another device after live Steam Cloud sync.

## Exploring

- [ ] Explore counts and percentages for route overlap, reward agreement and decision agreement. Compare rewards at corresponding opportunities and decisions only when choices were equivalent. Define how to count rerolls and unequal routes or run lengths. Exclude unknowns and report unexplained differences separately.
- [ ] Try filters for rewards, decisions, shops, combat or unexplained differences if jumping between differences proves insufficient.
- [ ] Summarize combat, potion use, card choices, spending and time for one or both runs.
- [ ] Trace how resources and outcomes differ after a decision.
- [ ] Compare more than two runs of a seed.

## Deferred

- [ ] Support controller navigation in run comparison.
- [ ] Support non-standard aspect ratios in run comparison.
- [ ] Add a [vanilla-style save/load mode](design/DESIGN.md#deferred-plans).
