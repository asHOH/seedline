# Run comparison behavior

[Comparison recording](history-recording.md) began in 0.1.10. Show available observations only; never use missing data to establish a match. Eligibility does not imply [gameplay alignment](../design/DESIGN.md#scope).

## Reporting a difference

Select a floor or pin the rooms you want to compare, then choose **Export diagnostics** in the comparison header. The ZIP contains a screenshot, both displayed histories in left/right order, the selected and pinned floors for each side, and available decision records for those runs. You can also export without selecting a floor. A missing trace does not mean a check failed. Older records may have expired.

## Partner selection

- **Profiles** — Run History lists the active profile’s runs. Both comparison selectors and the live map partner picker include runs from all available profiles. A profile icon marks runs from another profile. Selecting one leaves your active profile and the other profile’s history unchanged.
- **[Better Save Slots](https://steamcommunity.com/sharedfiles/filedetails/?id=3747533700)** — Comparison and **Play again** include the extra slots you enable. Numbered icons identify profiles above 3.
- **Pairing** — Opening a run selects the newest eligible partner across all profiles. Changing the left run keeps the current partner if eligible, otherwise Seedline repeats the search. If no partner qualifies, the left run appears alone. You can also choose **Single run** on the right.
- **Recency** — Seedline sorts histories by filename, so renaming a history can change its position.
- **Loading** — The selected run opens immediately. Inspecting a room or item, scrolling, or opening a selector stops automatic pairing. Selectors load remaining runs on demand.
- **Floor-1 runs:** Excluded from **Inspect / compare** and partner selection; **Play again** follows usual rules.
- **Eligibility:** Two single-player Seedline runs matching seed, character, custom modifier settings, and Ascension group (`A0`, `A1–6`, `A7–10`). Standard and Dread pair (Dread labeled); Daily and Blitz are excluded.
- **Game builds** — Compare played builds by version **and commit**. Any known conflict rejects the pair even with missing data. Incomplete build evidence shows a warning. Main-menu abandonment adds no build. Report differing exact Ascension.
- **Seedline versions** — Check all versions recorded across both runs, including reloads. Different versions warn without blocking comparison if an update could change same-seed outcomes or how rewards match. Different versions also warn if any predates 0.2.0, is newer than the installed release or is unrecognized.
- **Dates:** Show years on runs from a prior year ≥11 months ago (consistent format across selected dates and within each dropdown).

## Play again

Start a fresh Custom Run with the original seed, character, acts, mode, Ascension and modifiers. The profile you choose gets the save, run history and some statistics. Replays leave win streaks and Ascension progress unchanged.

- **Choose a profile** — Pick the current profile, another profile or an empty slot. The game switches only when you confirm and leaves that profile active for **Continue**. Canceling changes nothing.
- **Remember** — Leave the box unchecked to choose each time. Check it to start future replays from this profile in one click. Select the profile icon to change the destination. To choose each time again, uncheck **Remember** and start a replay. If either profile was deleted or replaced, Seedline asks again.
- **Reset prompts** — To forget the destination without starting a replay, open **Settings → General → Seedline → Reset prompts** on the profile you replay from. This also restores that profile’s hidden Seedline notices.
- **Unfinished runs** — A single-player save blocks only its own profile. If you select **Play again** and your usual destination has a save, choose another profile just this once or cancel. Your default stays the same. While playing a run, you can inspect history but cannot start a replay.

## Live map comparison

- **Play again** — The original run starts as **Partner** even across profiles or outside the most recent 10 runs. **Continue** on the same device restores it while the history remains available. Floor-1 replays start with **Compare** off.
- **Auto-Anthonyology 0.3.190:** Compare runs with the same balance adjustment setting, even if the adjusted cards differ. **Play again** uses the recorded balance switch and starts a fresh card pool. Enable Auto-Anthonyology to replay a run with balance adjustments. Match the other mod settings yourself.
- **Compare toggle** — For manual seeds or floor-1 replays, pick a matching partner from the 10 most recent runs across all profiles combined. Toggling off/on and continuing on the same device preserve your chosen partner and route settings. At victory/defeat (past floor 1) with **Compare** on, offer **Compare** beside return.
- **Node matching:** Partner visits show **green** when both runs finished the node with matching encounters, offers, decisions, and net changes to HP, max HP, gold, and potion belt (starting totals, timing, turn count, intermediate HP swings, and unchosen Lasting Candy need not match; potion use/discard counts; regular shops compare visit ordinal, purchases, prices paid, and removals, not unbought stock); otherwise **blue**.
- **Visibility:** Show partner visits below the current row by default, or the whole act with **Full route**. Hover left rooms or visible partner visits for panels (both panels when both runs left the node, including differing `?` outcomes).
- **Mismatched Act 2 layouts:** Draw remaining partner rooms in a hoverable right-edge column aligned at the boss without rejoining. Golden Compass shares only Ancient and opening fight; normal vs. Spoils shares up to five floors from Ancient until the first mismatch or missing incoming path.

## Route correspondence

- Hover the heart beside Act 1 to trace HP through each act. Numbers show exit HP for the first room of each act and whenever HP changes. Move away to restore the route.
  - Within a chart, room icons stay the same size across acts, and equal HP changes span the same vertical distance.
  - Each color scale is fixed from 0 to 20 HP, regardless of max HP. Above 20 HP, the line and numbers show how close each run is to its max HP in that room.
  - In single-run inspection, the chart replaces the route without moving the relics or deck. Each act shows its recorded HP range. Room icons keep their original colors. The line and numbers fade from red at zero to orange at 20 HP, then through amber and yellow-green to green at full HP.
  - In comparison, the left run goes from red-orange through yellow to pale yellow, and the right from deep blue through sky blue to turquoise. The higher HP appears above the room icons and the lower HP below. A single white number above the icons applies to both runs.
    - Shared rooms have one icon midway between the two HP lines. They keep their original colors except for question marks and chests, which appear white. Separate rooms use gold icons for the left run and blue for the right. They stack vertically at the same floor when the lines are close.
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

Hover a route node for a preview. Hover a relic gained or lost in the room to highlight it in that run’s displayed inventory. Skipped relics and unbought stock do not highlight anything.

Right-click to pin or unpin room details below the route. A shared node pins both rooms together unless one side is already pinned, in which case it fills the empty side. Use the pin or close button on either panel to change just that side. Pinning another room on the same side replaces it.

With one room pinned, hover or click another node to preview it beside the pin. A shared node shows the other run's room. The preview stays available for inspection until you choose another room or change the pins. With both rooms pinned, hovering only highlights matches.

Drag the panels to move them. Left-click still selects or clears the entry inventory. The live map keeps its usual hover behavior.

The header stays visible as you scroll. Back or Escape dismisses pinned rooms before closing comparison.

### Room positions

Hover the room icon or name to see the fight number within the act. Normal fights, including those behind `?` nodes, and elites count separately. Bosses and battles started by events do not count.

On a `?` node, the same tip shows which room-type roll in the act led to this room. Events forced by Golden Compass or Lantern Key use no roll.

Ordinary events have a separate count within each act. Golden Compass still draws an ordinary event. Ancients and Lantern Key’s War Historian Repy do not count.

Endless Conveyor lists dishes without dividers and shows Observe Chef only when chosen. Hover a dish to see its position in the random sequence. Ineligible dishes still count, so the number can jump. The fixed Seapunk Salad has no number and does not advance the sequence.

### Reward positions

Hover the three initial shop potions for one tip with their names and the shop number. The shop-exclusive relic also uses the shop number. Other shop relics can shift independently, for example when Wongos offers a Rare.

Other relics and potions show their original pool and position within their rarity. Rewards, shops and Courier restocks have separate pools. Potions created by Alchemize, Entropic Brew and Delicate Frond share another pool. A relic can come from another pool when its own pool has no eligible relic of that rarity. The number starts at 1 and can differ from the order you saw the items in. Missing positions stay unnumbered.

Hover a combat potion reward to see its drop check and separate draw number, even if you skipped it. A missed check appears as a crossed flask in the potion’s place. Misses count toward the next check. Guaranteed drops do not. The tip omits the check if the history lacks it or cannot distinguish the drop from an extra potion.

Hover a used, discarded or traded potion to see its effect number when recorded. For a potion that offers or grants cards, the tip also lists all three cards in order, even if you declined the choice. The card you chose appears in green when the selection was recorded. Older histories without those cards show only the recorded effect. Each card-generating potion type and Snecko Oil count separately across the run. Skipping a reward or having it blocked by Sozu also advances its type’s count. The reward tip shows the effect number when the history identifies the potion. Each potion Cauldron offers prevents one advance for that type until you enter the next room. Picking up a potion does not advance the count.

Hover gold gained or an unclaimed gold reward to see the base amount and reward number. Normal fights and elites count random gold rewards separately across acts. Fixed amounts have no number. Other gains and bonuses can change the floor total. If you collected a reward but gained no gold, hover the starting gold total.

A chest’s gold and relic show the same chest number. Empty chests do not count. The relic also keeps its own position in the relic pool.

### Card reward tips

Hover a group of cards to see their names in display order, separated by muted slashes. The same tip stays open across the gaps. It shows the source, the sequence with its number in gold, and a reminder that the same group can appear on different floors. Individually drawn cards have their own tips. Group and card numbers start at 1 and show the draw position, which can differ from the display order.

**Reading the sequence.** See [card offer groups](../design/DESIGN.md#offer-groups) for which sources share a count. A regular reward of three Commons still uses **No Rares**. **Common only**, **Uncommon only** and **Rare only** identify fixed-rarity groups. A reroll of **No Rares · Group 7** can show **No Rares · Group 8** or switch to **One Rare**. **(all characters)** marks a separate count for an expanded pool.

**Mixed rewards.** Move to a separately drawn card to see its position.

- Lasting Candy's extra Power has its own tip, such as **Rare Power · Card 1**.
- Dingy Rug replacements keep the original positions. When only part of a group changes, the tip names the replaced cards.
- At A0–6, a **One Rare** group can appear alongside additional Rares. Each has its own **Extra Rares** number, even after a Dingy Rug replacement.
- Supplementary cards show their number within the offer. For [Scroll Boxes](../design/DESIGN.md#scroll-boxes), cards outside the Common group show bundle and card numbers. If either bundle contains three Claws, both show the same **Scroll Boxes** group number.

**Transformations and direct additions.** Random transformations and random direct additions share one sequence per pool. Each character has a pool, as do colorless cards and curses. Hover the result or the transformation label for its pool and position. Fixed transformations have no number. A filtered draw can skip ahead, so the first card you see need not be Card 1.

**Other room cards.** Each shop row shares one tip across its cards and gaps. It lists names in shelf order and the shop number when known. Prices stay on the shelf. Courier restocks have individual tips with their recorded positions.

Across room tips, green names mark cards that entered the deck, including purchases, picks, grants and transformation results. Other names stay gold. Tips describe removals, transformations, upgrades and enchantments, and show the known context or outcome for returned cards, quest cards and grants. Missing sources are marked as unrecorded. Missing choices are never reconstructed from nearby cards.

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
