# Run comparison behavior

[Comparison recording](history-recording.md) began in 0.1.10. Show each run's available observations, but never use missing data to establish a match. Eligibility does not imply [gameplay alignment](../design/DESIGN.md#scope).

## Partner selection

- **Incremental loading:** Open the selected run without waiting for the full history list. Search newest first for the first eligible partner, or stay in single-run inspection if none matches. Once the player inspects a floor, scrolls, or opens a selector, keep their view in place. Selectors load remaining runs on demand; switching to **Single run** keeps the left run.
- **Floor-1 exclusion:** Runs ending on floor 1 have no **Inspect / compare** action and cannot be selected in history selectors or as live map partners. **Play again** follows its usual rules.
- **Eligibility:** Require two single-player Seedline runs with matching seed, character, custom modifier settings, and Ascension group (`A0`, `A1–6`, `A7–10`). Standard and Dread can pair (selectors label Dread and leave Standard unmarked); exclude Daily and Blitz.
- **Build and version checks:** Compare played game builds by version **and commit**. Any known conflict within or between runs rejects the pair even when other evidence is missing. Main-menu abandonment adds no played build. Incomplete evidence shows a warning instead of a shared version; differing Seedline versions show a separate warning, not rejection. Report exact Ascension separately when it differs.
- **Date formatting:** Show years when a selected run started in a prior year at least 11 months before today. Both selected dates share the same format; each dropdown applies the rule to its own rows, including the map's partner picker.

## Live map comparison

- **Play again:** From Run History, starts a fresh run with the selected history's seed, character, acts, mode, Ascension, and modifiers, following vanilla Custom Run progression rules. Requires no active single-player run. Starts with the selected history as **Partner**, even if older than the ten most recent runs; floor-1 replays start with **Compare** off and no partner.
- **Compare toggle:** For manual seeds or floor-1 replays, turn on **Compare** below the map legend to choose a matching partner from the ten most recent runs. Turning it off removes the overlay; turning it back on restores the partner and route setting, including after continuing on the same device.
- **Run-end comparison:** If **Compare** is on at victory or defeat and neither run ended on floor 1, **Compare** beside the return button opens the comparison view; **Back** returns to the result screen.
- **Route markers and matching:**
  - Discs behind room icons mark partner visits. **Green** means both runs finished the same node with matching encounters, offers, decisions, and net changes to HP, max HP, gold, and potion belt. Starting totals, timing, combat length, intermediate damage/healing, and an extra unchosen Lasting Candy card need not match; using or discarding a potion counts. Regular shops compare visit number, purchases, prices paid, and removal targets, not unbought stock. Other or incomplete nodes stay **blue**; connecting lines stay blue.
  - Winged Boots jumps render as dashed curves; vanilla path and travel controls stay active.
  - By default show only partner visits below the current row; **Full route** includes the rest of the act. Hovering a room the current run has left or a visible partner visit shows its panel (both panels together when both runs left the node, including different `?` resolutions).
- **Different Act 2 layouts:** Draw remaining partner rooms in a hoverable right-edge column, aligned at the boss without rejoining after the split. With Golden Compass on one side, share only the Ancient and opening fight. With normal versus Spoils, share up to five floors including the Ancient, stopping at the first missing position, different map marker, or missing incoming path regardless of the player's route.

## Route correspondence

- **Act map previews:** Hover an act title to preview its map. Gold marks left-only rooms/paths, blue marks right-only, and green marks shared ones. Different layouts appear side by side (Golden Compass uses a narrower map beside an ordinary layout). Quest markers identify Spoils chest and Fur Coat fights, including known unvisited rooms. If a layout cannot be reconstructed, show recorded visits only; visits without coordinates appear in a separate column.
- **Node alignment:** Merge matching positions and types, plus Ancient, pre-boss campfire, and boss anchors. Different `?` outcomes share a position, not a room. Keep non-anchors separate when only one run uses Spoils Map. Golden Compass adds two Act 2 positions **before** the shared campfire without shifting the other route. Give A10's second Act 3 boss its own column. Stop each route at its recorded end.
- **Highlighting:** Trace acquisitions and losses in both directions; hovering a room also highlights cards upgraded there. Show Winged Boots uses on the incoming edge, merging only when both endpoints are shared. Consider both histories at a shared node; suppress ambiguous matches and matches already shared there.

| Cross-run highlight | Match by |
|---|---|
| Card reward | Offer address regardless of choice. Cards recovered from Thieving Hopper retain their acquisition floor without rematching the original offer. |
| Shop | Visit number across all acts, including `?` shops. |
| Event | Event identity. |
| Nonempty chest | Chest ordinal. |
| Rest site | Smith on the same card identity, Lift at the same ordinal, or Dig for the same relic. |
| Act 2 or 3 Ancient relic | The other run's chosen relic in that act, even if different. |

## Inventories

- Selecting an aligned position shows both **entry** inventories before room effects (showing both floor numbers if different). A trailing abandonment checkpoint can supply inventories and a belt, never a map visit; show it above the inventory if no rooms were visited. Missing checkpoints stay unknown; if one timeline is unreadable, fall back to its vanilla final inventory.
- **Relics:** Preserve acquisition order, align identical relics first, then match remaining choices by offer address. Shop matches require the same stock position; unknown provenance cannot match.
- **Deck:** Keep deck order and stack equivalent cards at their first position, even when offer matches conflict. Preserve upgrades, enchantments, saved properties, and persistent relic counters. Count relic-held cards inside the relic only.
- **Losses and totals:** Totals count survivors. Show losses starting at the entry **after** removal beside surviving stacks, including transformed originals but not returned stolen cards. Hiding final HP, gold, potions, or category counts removes no saved data.

## Room evidence

Show the defeat floor number in red in both the room header and run outcome.

- **HP and gold:** Start Neow after the initial heal. In combat or when values change, show entry, signed changes, and changed exit totals (omit unchanged exit values and zero HP changes; keep equal damage and healing visible in the changes row; show unchanged totals once outside combat). Preserve hit/heal order, including healing-only turns; on older histories keep room-only healing separate from turn losses. Show starting monsters only.
- **Potions:** Repeat entry and victory belts when capacity, contents, or slot order changed, or a combat use/grant occurred. Show combat uses and successful combat grants between them without altering snapshots or reward rows. Without phase records, move only uses supported by net loss out of floor actions. Exclude post-combat Architect uses at final victory.
- **Time and reloads:** Pick one timeline per run (recorded ms → tenths → vanilla seconds; no per-floor fallback). Measure entry to next entry, or run end on the last visited floor; split combat at victory (remainder covers rewards and map choice; none after final victory), displaying at most tenths. Omit intervals missing a boundary. Combine combat entry and victory reloads after the turn count; elsewhere show nonzero counts at their checkpoint; unlocated reloads count toward the run total only.
- **Choices and rewards:**
  - Show event and campfire choices before rewards, preserving native choices absent from offers. Keep menu order and distinguish chosen, skipped, unresolved, rerolled, and alternative rewards. Hide forced pages; Slippery Bridge and Endless Conveyor omit Hold On / Leave, and Colossal Flower shows chosen steps only. Without a recorded menu, reconstruct only fixed initial choices, never conditional options.
  - Pair Relic Trader's outgoing and offered relics in menu order. Treat Future of Potions payment as a trade, not a discard. Show initial shop shelves and unused removal separately from Courier restocks, and show successful purchases only.
- **Selection styling:** Acquired potions stay in the item rewards row before card offers; Courier replacements share a separate row. Taken cards, relics, and potions use a green outline; skipped cards sit centered at 90% size with a gray cross and no outline; skipped relics and potions use a red outline and gray cross.

## Localization and known gaps

Comparison and single-run inspection follow the game's Simplified or Traditional Chinese setting. Reward-difference explanations, controller navigation, and non-standard aspect ratios remain deferred.

For rendered checks and manual inspection, see [Probe.cs](../tests/Seedline.ComparisonUi/Probe.cs) and [comparison fixtures](../tests/comparison-fixtures/README.md).
