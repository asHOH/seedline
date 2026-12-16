# Seedline roadmap

Priorities cover player features, testing and compatibility. See [Run comparison](docs/history-comparison.md) and [Compatibility and saves](docs/compatibility.md) for current behavior.

## Next

- [ ] Complete reward ordinal display in room details, following the [card reward tips](docs/history-comparison.md#card-reward-tips). Show the sequence and position only when existing histories establish them.
  - Use the shop number for the initial potion row and shop-exclusive relic. Show independent relic and potion draws by source and rarity, including Courier restocks.
  - Show the drop check on the combat potion itself, with a crossed flask in its place for a miss. Leave guaranteed drops unnumbered.
  - Nonempty chest numbers for both gold and relics. Count random gold rewards separately for normal fights and elites.
  - Show the draw number for random card transformations and name the pool in both transformation and direct addition tips. Both draw from the same sequence per pool.
- [ ] Review which same-room reward differences still need explanation once ordinals are visible. Explain causes supported by existing histories, such as an earlier reroll advancing a card sequence. Distinguish missing evidence from an unexplained difference.
- [ ] Jump to the first or next difference in routes, decisions or rewards.
- [ ] Export individual runs and import them as read-only histories, separate from personal history and statistics. Support comparison and replay with the imported route on the live map.

## Planned

- [ ] Expand automated same-seed checks across routes that vary the number and order of fights, shops and events. Compare corresponding reward opportunities across floors.
- [ ] Extend route highlighting to relics and potions when recorded draws identify a unique match across floors.
- [ ] Explain more reward differences by extending [history recording](docs/history-recording.md) where needed. Keep older histories readable and mark missing evidence as unknown.

## Awaiting external verification

These checks require hardware or environments unavailable to the maintainer. Community verification is welcome.

- [ ] Verify native macOS gameplay on Apple Silicon and Intel.
- [ ] Verify that a Seedline run can resume on another device after live Steam Cloud sync.

## Exploring

- [ ] Explore counts and percentages for route overlap, reward agreement and decision agreement. Compare rewards at corresponding opportunities and decisions only when choices were equivalent. Define how to count rerolls and unequal routes or run lengths. Exclude unknowns and report unexplained differences separately.
- [ ] Try filters for rewards, decisions, shops, combat or unexplained differences if jumping between differences proves insufficient.
- [ ] Attach notes to rooms or decisions and optionally include them in exported runs.
- [ ] Summarize combat, potion use, card choices, spending and time for one or both runs. Highlight the rooms behind each total.
- [ ] Select a decision and compare how HP, gold and potions change in both runs up to a chosen floor.

## Deferred

- [ ] Compare more than two runs of a seed.
- [ ] Support controller navigation in run comparison.
- [ ] Support non-standard aspect ratios in run comparison.
- [ ] Add a [vanilla-style save/load mode](design/DESIGN.md#deferred-plans).
