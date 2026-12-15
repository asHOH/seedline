# Run comparison behavior

[Comparison recording](history-recording.md) began in 0.1.10. Show available observations only; never use missing data to establish a match. Eligibility does not imply [gameplay alignment](../design/DESIGN.md#scope).

## Reporting a difference

Select a floor or pin the rooms you want to compare, then choose **Export diagnostics** in the comparison header. The ZIP contains a screenshot, both displayed histories in left/right order, the selected and pinned floors for each side, and available decision records for those runs. You can also export without selecting a floor. A missing trace does not mean a check failed. Older records may have expired.

## Partner selection

- **Loading:** Open the selected run immediately, search newest first for the first eligible partner (or stay in single-run inspection), and preserve the player's view once they inspect, scroll, or open a selector. Selectors load remaining runs on demand; **Single run** keeps the left run.
- **Floor-1 runs:** Excluded from **Inspect / compare** and partner selection; **Play again** follows usual rules.
- **Eligibility:** Two single-player Seedline runs matching seed, character, custom modifier settings, and Ascension group (`A0`, `A1–6`, `A7–10`). Standard and Dread pair (Dread labeled); Daily and Blitz are excluded.
- **Builds & versions:** Compare played game builds by version **and commit**; any known conflict rejects the pair even with missing data. Main-menu abandonment adds no build. Incomplete build evidence and differing Seedline versions warn rather than reject. Report differing exact Ascension.
- **Dates:** Show years on runs from a prior year ≥11 months ago (consistent format across selected dates and within each dropdown).

## Live map comparison

- **Play again:** Starts a fresh run with the history's seed, character, acts, mode, Ascension, and modifiers (vanilla Custom Run rules; requires no active run or single-player save) with that history as **Partner**, even if older than 10 runs. Floor-1 replays start with **Compare** off.
- **Compare toggle:** For manual seeds or floor-1 replays, pick a matching partner from the 10 most recent runs in personal history. The picker sorts by filename, so renaming a history can change which runs appear. Toggling off/on preserves partner and route settings across continues on the same device. At victory/defeat (past floor 1) with **Compare** on, offer **Compare** beside return.
- **Node matching:** Partner visits show **green** when both runs finished the node with matching encounters, offers, decisions, and net changes to HP, max HP, gold, and potion belt (starting totals, timing, turn count, intermediate HP swings, and unchosen Lasting Candy need not match; potion use/discard counts; regular shops compare visit ordinal, purchases, prices paid, and removals, not unbought stock); otherwise **blue**.
- **Visibility:** Show partner visits below the current row by default, or the whole act with **Full route**. Hover left rooms or visible partner visits for panels (both panels when both runs left the node, including differing `?` outcomes).
- **Mismatched Act 2 layouts:** Draw remaining partner rooms in a hoverable right-edge column aligned at the boss without rejoining. Golden Compass shares only Ancient and opening fight; normal vs. Spoils shares up to five floors from Ancient until the first mismatch or missing incoming path.

## Route correspondence

- Hover the heart beside Act 1 to trace HP through each act. Numbers show exit HP for the first room of each act and whenever HP changes. Move away to restore the route.
  - In single-run inspection, the chart expands while you hover. Each act uses the same scale, from zero to the highest HP recorded in the run. Room icons keep their original colors. The line and numbers fade from gold at 80% of max HP to green at full HP. Below 20 HP, the warning takes priority and fades from gold to red at zero.
  - In comparison, gold marks the left run and blue the right. Separate rooms stack vertically at the same floor when the lines are close. Shared rooms keep their original colors except for question marks and chests, which appear white. A white number applies to both runs.
- **Act map previews:** Hover an act title to preview left/right/shared routes (side by side when layouts differ), with quest markers for Spoils chest and Fur Coat. Fall back to recorded visits if layout reconstruction fails; show unlocated visits in a separate column.
- **Alignment:** Merge matching positions/types plus Ancient, pre-boss campfire, and boss anchors. Different `?` outcomes share a position, not a room. Keep non-anchors separate when only one run has Spoils Map; Golden Compass inserts two Act 2 positions before the campfire without shifting the other route; A10's second Act 3 boss gets its own column. Stop at each route's recorded end.
- Hover an inventory card or relic to highlight acquisition and loss floors for matching items in both runs. Hover a room to highlight items gained or lost there and cards upgraded there. Changing a card alone never highlights the room where it was acquired.
- Hover a route node to highlight corresponding rooms in the other run. Suppress ambiguous or already-shared matches. Show Winged Boots on incoming edges, merged only when both endpoints match.

| Cross-run highlight | Match by |
|---|---|
| Card reward | Unique [offer address](../design/DESIGN.md#reward-offer-addresses) in both runs, including rest-site rewards and identifiable direct grants. Ignore observation counters and Thieving Hopper returns before matching. A shared extra card alone cannot link two offers. |
| Shop | Visit ordinal across all acts (including `?` shops). |
| Event / Chest | Event identity / nonempty chest ordinal. |
| Rest site | Smith on same card identity, Lift ordinal, or Dig relic. |
| Act 2–3 Ancient | Other run's chosen relic in that act, even if different. |

## Room inspection

Hover a route node for a preview. Right-click to pin or unpin its details below the route. A shared node pins both rooms together unless one side is already pinned, in which case it fills the empty side. Use the pin or close button on either panel to change just that side. Pinning another room on the same side replaces it.

With one room pinned, hover or click another node to preview it beside the pin. A shared node shows the other run's room. The preview stays available for inspection until you choose another room or change the pins. With both rooms pinned, hovering only highlights matches.

Drag the panels to move them. Left-click still selects or clears the entry inventory. The live map keeps its usual hover behavior.

The header stays visible as you scroll. Back or Escape dismisses pinned rooms before closing comparison.

### Card reward tips

Hover a card or the gap between cards in the same group. One tip stays open across the group. It lists the card names in display order, separated by muted slashes, then the source and the sequence with its number in gold. A muted reminder explains that the same group can appear on different floors. Individually drawn cards show their own names, sources and positions. Both counts start at 1. A card's position in its sequence can differ from its place on screen.

These examples cover [card offers](../design/DESIGN.md#card-reward-offers) in standard single-player runs without custom modifiers. The numbers are examples. A sequence depends on how the game drew the cards. A normal fight that happens to offer three Commons still uses **No Rares**.

| Example tip | When it appears |
|---|---|
| No Rares · Group **8** | A regular reward with no Rare. The cards can be Common, Uncommon or both. |
| One Rare · Group **2** | A regular reward with one Rare and two Common or Uncommon cards. |
| Common only · Group **1** | A fixed Common reward from Glass Eye or Crystal Sphere. |
| Uncommon only · Group **2** | A fixed Uncommon reward from Glass Eye or Crystal Sphere. |
| Rare only · Group **3** | A non-final boss reward, White Star's extra elite reward, a delivered boss reward from The Hunt, or a fixed Rare reward from Hefty Tablet, Glass Eye or Crystal Sphere. |
| Scroll Boxes · Group **1** | The Defect gets three Claws in at least one bundle. Both bundles belong to one offer. |

Normal and elite fights, Dream Catcher, Prayer Wheel, The Hunt in normal and elite fights, Orrery, Lost Coffer and Trial's guilty verdict for the nondescript woman use the first two sequences. Each offer counts separately, including each reroll. For example, Driftwood can replace **No Rares · Group 7** with **No Rares · Group 8** or draw from **One Rare** instead. Prismatic Gem starts separate counts where it expands the card pool. The sequence includes **(all characters)** for these draws, including Lasting Candy's extra Powers.

**Mixed rewards.** Cards in the same group share a tip. Moving to a separate draw shows its own number.

| Example | What the tip shows |
|---|---|
| Dingy Rug replaces one or all three cards | Replacements keep their original group or individual position. If only part of a group changed, the shared tip names the replaced cards. |
| Lasting Candy adds a fourth card | The first three retain their group. The extra card shows Lasting Candy and its Power sequence, for example **Rare Power · Card 1**. A colorless Power uses its own count. |
| A0–6 reward with multiple Rares | The original cards keep their group. Replacements show **Extra Rares** and their individual positions, even after a Dingy Rug replacement. |
| Brain Leech's Share Knowledge or Room Full of Cheese's Gorge | The three base cards show their group. The others show their extra-card numbers within that offer. |
| Ordinary Scroll Boxes | The three cards drawn together keep their Common group. The others show bundle and card numbers. |
| Lead Paperweight, Brain Leech's Rip, Kaleidoscope, Colorful Philosophers, Sea Glass or The Future of Potions | The card's individual position, with its pool, rarity or type where applicable. |

**Other room cards.** Each shop row shares one tip across its cards and gaps. It shows the card names in shelf order and the shop number when known. Prices stay on the shelf. Across room tips, names are green for cards that entered the deck, including purchases, picks, direct grants and transformation results. Other names stay gold. Courier restocks have individual tips with their positions when recorded. Removed, transformed, upgraded and enchanted cards describe the change. Returned cards, quest cards and direct grants show the known context or outcome. If an older history lacks the source, the tip says so. Missing choices are never reconstructed from nearby cards.

## Inventories

- Aligned positions show **entry** inventories before room effects (both floor numbers if different). Trailing abandonment checkpoints supply inventories/belt without a map visit. Missing checkpoints stay unknown; unreadable timelines fall back to vanilla final inventory.
- **Relics:** Preserve acquisition order; align identical relics first, then match by offer address (shops require same stock slot; unknown provenance cannot match).
- **Deck:** Preserve order and stack equivalent cards at first position, keeping upgrades, enchantments, saved properties, and persistent relic counters. Count relic-held cards inside the relic only.
- **Losses:** Totals count survivors; show losses starting the entry **after** removal beside surviving stacks (including transformed originals, excluding returned stolen cards).

## Room evidence

- **HP & gold:** Show entry, signed changes, and changed exit values (preserving turn hit/heal order; starting monsters only; separate room-only healing on older histories). Larger hearts mean higher max HP. The red portion shows the fraction of HP remaining.
- **Potions:** Repeat entry/victory belts when capacity, contents, or slot order changed or combat use/grant occurred; show combat uses/grants between them without altering snapshots or rewards. Without phase records, move only net-loss-backed uses out of floor actions.
- **Time & reloads:** Pick one timeline per run (ms → tenths → vanilla seconds; no per-floor fallback). Measure entry to next entry or run end, splitting combat at victory (display ≤ tenths; omit missing boundaries). Combine combat entry/victory reloads after turn count; show other nonzero counts at checkpoints; unlocated reloads count toward run total only.
- **Choices & rewards:** Preserve native choices absent from offers; show event/campfire choices before rewards in menu order (chosen, skipped, unresolved, rerolled, alternatives); hide forced pages; without a recorded menu, reconstruct fixed initial choices only. Pair Relic Trader exchanges; treat Future of Potions as a trade; separate initial shop shelves and unused removal from Courier restocks; show successful purchases only.

Follows the game's Simplified/Traditional Chinese setting. See the [roadmap](../PLAN.md) for planned improvements. Presentation details and checks live in [Probe.cs](../tests/Seedline.ComparisonUi/Probe.cs) and [comparison fixtures](../tests/comparison-fixtures/README.md).
