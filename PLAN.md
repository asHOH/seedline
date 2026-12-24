# Seedline roadmap

Current behavior is documented in [Run comparison](docs/history-comparison.md) and [Compatibility and saves](docs/compatibility.md).

## Next

- [ ] Compare more [event targets, trades and delayed effects](docs/comparison-rules.md#ancients-and-events) with known sources.
- [ ] Export runs and import read-only copies outside personal history and statistics. Support comparison, replay and live route display.

## Planned

- [ ] Start a separate replay from any compatible floor-entry checkpoint. Restore gameplay and random state and compare against the original run.
- [ ] Explain reward differences using recorded evidence. Extend [history recording](docs/history-recording.md) where needed. Distinguish missing evidence from unexplained differences.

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
