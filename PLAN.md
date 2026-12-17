# Seedline roadmap

Priorities cover player features, testing and compatibility. See [Run comparison](docs/history-comparison.md) and [Compatibility and saves](docs/compatibility.md) for current behavior.

## Next

- [ ] Keep the [Crystal Sphere](design/DESIGN.md#crystal-sphere-minigame) board fixed across reloads. Even if the player changes the order of divinations, each cell must reveal the same content, including card rarity banners.
- [ ] Review whether Crystal Sphere can reveal its Common, Uncommon and Rare card rewards in a seed-specific order regardless of which banner the player uncovers first. Keep the board fixed even if that means players can reveal the rarities in different orders.
- [ ] Review which same-room reward differences still need explanation once ordinals are visible. Explain causes supported by existing histories, such as an earlier reroll advancing a card sequence. Distinguish missing evidence from an unexplained difference.
- [ ] Jump to the first or next difference in routes, decisions or rewards.
- [ ] Export individual runs and import them as read-only histories, separate from personal history and statistics. Support comparison and replay with the imported route on the live map.

## Planned

- [ ] Let players choose **Play again** from any floor with a compatible entry checkpoint. Start a separate run with the original gameplay and random state at floor entry. Keep the original run as the comparison partner.
- [ ] Expand automated same-seed checks across routes that vary the number and order of fights, shops and events. Compare corresponding reward opportunities across floors.
- [ ] Extend route highlighting to relics and potions when recorded draws identify a unique match across floors.
- [ ] Explain more reward differences by extending [history recording](docs/history-recording.md) where needed. Keep older histories readable and mark missing evidence as unknown.

## Awaiting external verification

These checks require hardware or environments unavailable to the maintainer. Community verification is welcome.

- [ ] Verify native macOS gameplay on Apple Silicon and Intel.
- [ ] Verify that a Seedline run can resume on another device after live Steam Cloud sync.

## Exploring

- [ ] Explore [Random Foreseer](https://steamcommunity.com/sharedfiles/filedetails/?id=3747531952) compatibility. Make supported predictions match Seedline outcomes without changing gameplay or advancing random state. Respect prediction settings and Fair Mode.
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
