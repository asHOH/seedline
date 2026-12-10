# Run comparison behavior

[Comparison recording](history-recording.md) began in 0.1.10. Show each run's available observations, but never use missing data to establish a match. Eligibility does not imply [gameplay alignment](../design/DESIGN.md#scope).

## Partner selection

Open the selected run without waiting for the whole history list. Search newest first and show the first eligible partner, or stay in single-run inspection if none matches. Once the player inspects a floor, scrolls or opens a selector, keep their view in place. The selectors load the remaining runs on demand. Switching to **Single run** retains the left run.

A run ending on floor 1 has no **Inspect / compare** action and cannot be selected in either history selector or as a live map partner. **Play again** remains available under its usual rules.

Show years when a selected run started in a previous year and its local date is at least 11 months before today. Both selected dates use the same format. Each dropdown applies the rule to its own rows, including the map's partner picker.

Require two single-player Seedline runs with matching seed, character, custom modifier settings and Ascension group (A0, A1–6, A7–10). Standard and Dread can pair; exclude Daily and Blitz. Compare played game builds by version **and commit**. A known conflict within or between runs rules out the pair even if other evidence is missing. Main-menu abandonment adds no played build. Incomplete evidence warrants a warning instead of a shared version; different Seedline versions warrant a separate warning, not rejection. Report exact Ascension separately when it differs. Run selectors label Dread runs and leave Standard unmarked.

## Live map prototype

In run history, **Play again** starts a fresh run with the selected history's seed, character, acts, mode, Ascension and modifiers. The replay follows vanilla Custom Run progression rules. A replay starts with the selected history as its **Partner**, even if it is older than the ten most recent runs. Replaying a floor-1 history starts with **Compare** off and no partner. Finish an existing single-player run before playing again.

If you enter a seed yourself or replay a floor-1 history, turn on **Compare** below the map legend to choose a matching partner from your ten most recent runs. Turning it off removes the overlay. Turning it back on restores the selected partner and route setting, including after continuing on the same device.

If **Compare** is on when you win or lose and neither run ended on floor 1, **Compare** beside the return button opens the finished run alongside your selected partner. **Back** returns to the victory or defeat screen.

Discs behind the room icons mark the partner's visits. A green disc means both runs finished the same node with matching recorded encounters, offers, decisions and net changes to HP, max HP, gold and the potion belt. Starting totals, timing, combat length and intermediate damage or healing do not need to match. Using or discarding a potion still counts. An extra unchosen Lasting Candy card alone does not break a match. At a regular shop, compare the visit number, purchases, prices paid and removal targets, not unbought stock. Other discs stay blue, including when the records are incomplete. Connecting lines stay blue. A dashed Winged Boots jump leaves horizontally and curves into its destination vertically. Vanilla's path and travel controls stay active.

By default, show only partner visits below the current row. **Full route** includes the rest of the recorded route in this act. Hover a room the current run has left or a visible partner visit to see that run's panel. At a node both runs already left, show their panels together, including different resolutions of the same `?`.

On different Act 2 layouts, draw the remaining partner rooms in a hoverable column along the parchment's right edge. With Golden Compass on one side, share only the Ancient and opening fight. With normal versus Spoils, use up to five floors including the Ancient, stopping at the first missing position, different map marker or missing incoming path, regardless of the player's route. Never rejoin after the split. Align the bosses at the same height and space the final five Compass floors evenly over the last three ordinary floor positions before the boss.

## Route correspondence

Hover an act title to see its map. Gold marks rooms and paths taken only by the left run, blue marks the right run’s, and green marks those taken by both. Room icons keep their original colors and sit on borderless discs in their route color when visited. Different layouts appear side by side. When only one run takes Golden Compass, its map uses 30% of the ordinary width. The map’s quest marker identifies the Spoils chest and Fur Coat fights, including unvisited rooms when their positions are known. If the layout cannot be reconstructed, show only recorded visits. Visits without recorded coordinates appear in a separate column.

Merge matching positions and types, as well as Ancient, pre-boss campfire and boss anchors. Different outcomes of one `?` share a position, not a room. When only one run uses Spoils Map, keep non-anchors separate. Golden Compass adds two Act 2 positions **before** the shared campfire, without shifting the other run's route. Give A10's second Act 3 boss its own column. Stop each route at its recorded end.

Trace acquisitions and losses in both directions. Hovering a room also highlights cards upgraded there. Show recorded Winged Boots uses on the incoming edge, merging two uses only when both endpoints are shared. At a shared node consider both histories. Suppress ambiguous matches and those already shared there.

| Cross-run highlight | Match by |
|---|---|
| Card reward | Offer address regardless of choice. A card recovered from Thieving Hopper retains its acquisition floor but does not match the original offer again. |
| Shop | Visit number across all acts, including `?` shops. |
| Event | Event identity. |
| Nonempty chest | Chest ordinal. |
| Rest site | Smith on the same card identity, Lift at the same ordinal, or Dig for the same relic. |
| Act 2 or 3 Ancient relic | The other run's chosen relic in that act, even if different. |

## Inventories

An aligned position selects both **entry** inventories before room effects. Show both floor numbers if different. A trailing abandonment checkpoint can supply inventories and a belt, never a map visit. If no rooms were visited, show it above the inventory. Missing checkpoints stay unknown. If one timeline is unreadable, omit its checkpoint inventories but retain its vanilla final inventory.

- Preserve relic acquisition order. Align as many identical relics as possible, then match remaining choices by offer address. Shop matches require the same stock position. Unknown provenance cannot establish an address match.
- Keep deck order and stack equivalent cards at their first position, even when offer matches conflict. Preserve upgrades, enchantments, saved properties and persistent relic counters. Count relic-held cards only inside the relic.
- Totals count survivors. Show losses starting at the entry **after** removal. Count lost copies beside surviving stacks, including transformed originals but not returned stolen cards. Hiding final HP, gold, potions and category counts removes no saved data.

## Room evidence

Show the floor number in red where a run ended in defeat, both in the room header and beside the run outcome.

**HP and gold.** Start Neow after the initial heal. In combat or when values change, show entry, signed changes and exit. Right-align entry and exit totals for current HP, max HP and gold. Center the signed changes beneath their respective columns. At exit, show only the HP values that differ from entry, with a slash only when both changed. Equal damage and healing remain visible in the changes row. Omit unchanged exit gold when only HP changes. Outside combat show unchanged totals once. Omit zero HP changes. Preserve hit and heal order, including healing-only turns. For older histories, keep room-only healing separate from turn losses. Use starting monsters, not later spawns.

**Potions.** Repeat entry and victory belts if capacity, contents or slot order changed, or a combat use or grant occurred. Between them show combat uses and successful combat grants, without changing the snapshots or removing potions from rewards. Without phase records, move only uses supported by net loss of that potion out of floor actions. Exclude post-combat Architect uses at final victory.

**Time and reloads.** Choose one timeline per run, preferring recorded milliseconds, then tenths, then vanilla seconds. Measure entry to next entry, or run end on the last visited floor. Split combat time at victory; the remainder includes rewards and map choice. No remainder follows final victory. Display at most tenths. If the selected timeline lacks a boundary, omit the interval. Per-floor fallback to coarser timestamps is out of scope. Combine combat entry and victory reloads after the turn count. Elsewhere show nonzero counts at their checkpoint. Unlocated reloads count only toward the run total.

**Choices and rewards.** Preserve native choices absent from offers. Show event and campfire choices before rewards. Keep menu order and distinguish chosen, skipped and unresolved. Hide forced pages. Slippery Bridge and Endless Conveyor show successive offers without Hold On or Leave. Colossal Flower shows only chosen steps. Without a recorded menu, reconstruct only known fixed initial choices. Never infer conditional options.

Keep rerolls and alternative rewards distinct from skips. Show Relic Trader's outgoing and offered relics as pairs in menu order. The Future of Potions payment is a trade, not a discard. Reconstruct initial shop shelves and unused removal separately from Courier restocks. Show successful purchases, not failed attempts.

For presentation, see the [rendered checks](../tests/Seedline.ComparisonUi/Probe.cs) and [visual examples](../tests/comparison-fixtures/README.md).
