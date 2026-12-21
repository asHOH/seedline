# Seedline roadmap

Current behavior is documented in [Run comparison](docs/history-comparison.md) and [Compatibility and saves](docs/compatibility.md).

## Next

- [ ] Release [decision and reward comparison](docs/history-comparison.md#decisions-and-rewards) with route highlights and **Differences only**.
- [ ] At release, link the [Chinese README](README.zh-CN.md) back to English and to [卡牌排序](design/CARD_ORDER.zh-CN.md).
- [ ] Compare more [event targets, trades and delayed effects](docs/comparison-rules.md#ancients-and-events) with known sources.
- [ ] Explain same-room reward differences from existing histories, including earlier rerolls. Distinguish missing evidence from unexplained differences.
- [ ] Export runs and import read-only copies outside personal history and statistics. Support comparison, replay and live route display.

## Planned

- [ ] Start a separate replay from any compatible floor-entry checkpoint. Restore gameplay and random state and compare against the original run.
- [ ] Automate same-seed checks for corresponding reward opportunities across floors. Vary the number and order of fights, shops and events.
- [ ] Highlight unique cross-floor relic and potion matches from recorded draws.
- [ ] Extend [history recording](docs/history-recording.md) to explain more reward differences. Keep older histories readable and mark missing evidence as unknown.

## Awaiting external verification

Community verification is welcome.

- [ ] Verify native macOS gameplay on Apple Silicon and Intel.
- [ ] Resume a run on another device after live Steam Cloud sync.

## Exploring

- [ ] Support [Random Foreseer](https://steamcommunity.com/sharedfiles/filedetails/?id=3747531952) predictions without affecting gameplay or advancing random state. Respect settings and Fair Mode.
- [ ] Measure route overlap, reward agreement at corresponding opportunities and decision agreement given equivalent options. Exclude unknowns and report unexplained differences separately.
- [ ] Filter crowded comparisons by rewards, decisions, shops, combat or unexplained differences.
- [ ] Add room and decision notes with optional export.
- [ ] Summarize combat, potions, card choices, spending and time for either or both runs. Highlight contributing rooms.
- [ ] Compare HP, gold and potions from a decision to a chosen floor.

## Deferred

- [ ] Compare more than two runs of a seed.
- [ ] Support controller navigation in run comparison.
- [ ] Support non-standard aspect ratios in run comparison.
- [ ] Add a separate mode that minimizes deviations from vanilla save/load behavior, accepting reduced same-seed consistency where needed.
