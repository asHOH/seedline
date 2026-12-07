# Run history comparison

**Run History → Inspect / compare** searches for partners only when opened on a completed local Seedline run. It selects the most recent eligible partner, otherwise opens solo. **Single run** atop the right selector keeps the left run; selecting a partner restores comparison. [Recording](history-recording.md) began in 0.1.10. Missing data cannot establish agreement.

## Eligibility

Require Seedline participation, matching seed, character, custom modifiers/settings and Ascension group (A0, A1–6, A7–10). Exclude multiplayer, Daily and Blitz. Standard/Dread and Seedline versions may differ. Comparison does not extend [gameplay alignment](../design/DESIGN.md#scope).

Reject conflicting played builds (version and commit), even within one run. Menu abandonment adds no played environment. Incomplete provenance replaces the shared version with an unverified-build warning. List conflicting Seedline versions separately after mode.

## Selectors and layout

Replace Share with **Inspect / compare** on the right screen edge, level with Back. Keep both illustrations flanking the label on a green banner with the vanilla confirm shape and hover outline. Share seed, character, verified game version (without commit) and modifiers. Show known equal modes and Ascensions once, others separately.

[Selectors](../src/Seedline/RunComparisonScreen.cs) and dropdowns show date, duration, outlined Ascension in flame, result (victory green, otherwise red with floor), and NoSL or SL with count. Disable the opposite run; allow swapping. After the first full date omit repeated year or same-date month/day. Align date fields, time colons, badges, clocks and reloads. Only the current row has a radio dot. Use gold/blue hover accents and right/down triangles; no tooltips or Boots counts.

Only inventories scroll. Keep native Back left of routes, fixed gold/blue swap arrows, no footer hint. Solo: center one route per act and inventory with headings/counts at left. Hide swap/divider. Use eleven relic and three widely spaced card columns; left-align partial rows.

## Routes and tracing

Center aligned act columns. Merge matching positions/types and Ancient, pre-boss campfire and boss anchors. Draw identical routes once. Branch different positions; keep divergent outcomes of one `?` close on a straight route. Stop at recorded ends without floor labels. One Spoils Map separates non-anchors. Golden Compass adds two Act 2 slots before campfire. Keep the other lane empty there; curve both into campfire over the final interval. A10’s second boss occupies a separate Act 3 column.

Mark recorded Boots uses midway along incoming edges; share one borderless icon only between shared endpoints used by both. Hover traces acquisitions and losses both ways; node hover also highlights cards upgraded there. Branches retain run color; shared highlights are neutral. Check both histories, omitting ambiguous or already-shared matches.

- Match card reward offers by address regardless of choice, shops by run-wide visit (including `?`), events by identity and nonempty chests by ordinal.
- Match Smith by card identity, Lift by ordinal and Dig by relic. A Hopper recovery retains the original acquisition floor without matching the original offer again.
- An Act 2/3 Ancient relic highlights the other run’s choice in that act.

## Floor and inventory selection

Click or confirm a node for both **entry inventories**, before room effects. The rounded selection eases over 0.36 seconds, enclosing hovered icons and spanning splits (gold above blue). Above Relics show Final or selected floor numbers, both if different. Click heading or selection to restore Final.

Preserve relic acquisition order. Align as many identical relics as possible before matching remaining choices by offer address. Match cards by offer address without breaking equivalent stacks. Shop addresses must match stock position; unknown provenance never establishes a match. Mark unmatched relics with dots, cards with left-aligned dashes. Use three card columns per run and a wider player gap around a continuous divider with neutral headings and colored counts.

Keep deck order, stacking equivalents at first occurrence. Distinguish upgrades, enchantments and saved properties; show persistent relic counters, including Boots charges. Relic-held cards count only inside the relic. Totals count survivors. From the entry after a loss, show lost relics at 20% opacity, fully removed cards dark gray, and gray removed-copy counts beside surviving stacks. Include transformed originals, exclude returned stolen cards. Unknown entries stay unknown. An unreadable timeline hides that run’s checkpoint inventories, never its vanilla final inventory. Omit final HP, gold, potions and category counts **from display only**.

## Room details

Show one [panel](../src/Seedline/RunComparisonRoom.cs) per run at the hovered node. Drag panels together within the viewport, preserving scroll and clicks. Show encounter/event names, turns and common-scale starting-monster portraits. [Annotated examples](../tests/comparison-prototype/README.md).

**Totals and belts.** Show HP/max HP beside gold, starting Neow after healing. In combat or on change, center signed changes under affected numbers between entry and exit. Omit zero HP changes. If only one column changes, omit the other exit. Outside combat show unchanged totals once. Losses red, healing green, gold yellow with colored signs. Align unlabeled native belt slots beside gold. Repeat belts only for changed capacity/contents/order or combat use/grant. Show a trailing abandonment checkpoint’s belt and inventories without a visit; if none visited, show above inventory.

Between entry/victory belts show smaller icons for combat uses (−) and successful combat grants (+). Without phase records, include only uses supported by net loss of that potion; keep others in floor actions. Exclude subsequent Architect uses at final victory. Preserve belt snapshots and potion rewards.

**Time and reloads.** Prefer milliseconds, then tenths, then vanilla seconds. Time floors entry-to-entry, last to run end. Put combat time on entry, remaining reward/map time on victory; none after final victory. Omit intervals missing boundaries. Use the floor’s finest shared precision, at most tenths. Combine combat entry/victory reloads after turn count; elsewhere show nonzero counts at their checkpoint. Unlocated reloads count only toward the total.

**HP history.** Between the hearts, expand turns with changes, including healing alone. Preserve hit/heal order, neutral turn numbers, red losses and green gains. Show legacy room-only healing separately from known turn losses. Hide empty disclosures.

**Choices and rewards.** Show event and campfire choices before rewards, keeping native choices absent from offers. Hide forced pages. In display order mark chosen ✓, skipped ×, unresolved •. Separate groups except Slippery Bridge and Endless Conveyor (sequence offers, omit Hold On/Leave); Colossal Flower shows only chosen steps without dividers. Older histories use recorded menus or known fixed choices, never inferred conditional options.

Show Trader pairs outgoing → offered in menu order; mark actual exchange with discarded frame and green replacement. Show full native campfire art. Render up to four card faces per row. Cross rerolled rows once; outline acquired rewards green. Skips have a gray corner cross: cards centered at 90% without outline, relics/potions outlined red. Mark alternatives including Pael’s Wing. Group remaining relics then potions in equal frames. Mark removed relics with a minus; removed cards and discarded potions use dark frames with inset trash markers. The Future of Potions payment is a trade, not a discard. Rebuild initial shop shelves with the unused removal token, successful purchases and separate Courier restocks; omit failed attempts.
