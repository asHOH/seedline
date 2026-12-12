# Seedline roadmap

Priorities cover player features, testing and compatibility. See [Run comparison](docs/history-comparison.md) and [Compatibility and saves](docs/compatibility.md) for current behavior.

## Next

### First bundle — Reward matching and room inspection

Use the existing [history recording format](docs/history-recording.md). Keep pinning and navigation on the run comparison screen. Leave live map behavior unchanged.

- [x] Track offer matches, individual draw matches and outcome equality separately.
  - Follow the [card offer address rules](design/DESIGN.md#reward-offer-addresses), including the first entry's original address for offers built from individual draws. A matching extra card from Lasting Candy cannot establish a match between its parent offers.
  - Exclude fallback observation counters and cards returned by Thieving Hopper before checking for a unique match in both runs. Test collisions, returned cards, rerolls, ambiguous matches and incomplete histories.
- [ ] Use the same card matches for route highlighting and offer links.
  - Include rest-site card rewards while preserving Smith, Lift and Dig highlights. Include direct card grants only when the recorded evidence identifies the corresponding opportunity.
- [ ] Pin room details independently on each side without changing the selected inventory.
  - Right-click a room or use a visible pin button to toggle its pin. Pinning another room on that side replaces it. Left-click still selects or clears the entry inventory.
  - Suppress transient room previews while either side is pinned. Preserve panel dragging and native item inspection. Escape dismisses pinned details before closing comparison.
- [ ] Jump to the other run's uniquely matching card offer while keeping the origin visible.
  - Open the target beside the origin, even on a different floor. Scroll to and highlight the exact offer, including individual rerolls. Keep an already visible target room in place. Back restores the previous inspection.

### Follow-ups

- [ ] Show a card reward's sequence and position in a plain-language tooltip only when one position describes the offer. Omit a group number for mixed-sequence offers.
- [ ] Explain same-room reward differences that existing histories can establish, such as an earlier reroll advancing a card sequence. Distinguish missing evidence from an unexplained difference.
- [ ] Jump to the first or next difference in routes, decisions or rewards.
- [ ] Export diagnostics for the selected pair of runs and floor directly from the comparison screen.
- [ ] Export individual runs and import them as read-only histories, separate from personal history and statistics. Support comparison and replay with the imported route on the live map.

## Planned

- [ ] Expand automated same-seed checks across routes that vary the number and order of fights, shops and events. Compare corresponding reward opportunities across floors.
- [ ] Extend cross-floor links to relics and potions when recorded draws identify a unique match. Use the existing shop visit order to link corresponding shops.
- [ ] Explain more reward differences by extending [history recording](docs/history-recording.md) where needed. Keep older histories readable and mark missing evidence as unknown.
- [ ] Verify [RitsuLib compatibility](docs/compatibility.md#ritsulib-and-modded-characters) on StS2 v0.115.0 in both load orders.
- [ ] Verify native macOS gameplay on Apple Silicon and Intel.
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
