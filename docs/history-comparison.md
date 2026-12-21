# Run comparison behavior

Only [recorded observations](history-recording.md) can establish a match. Eligibility does not imply [gameplay alignment](../design/DESIGN.md#scope).

## Reading comparison highlights

In run history, gold marks the left run and blue marks the right. A white outline marks a shared room. The active tab stays highlighted and underlined even when another tab brightens to show a matching visit.

## Reporting a difference

Choose **Export diagnostics** above the two runs. To flag a difference, select a floor or pin rooms first. The ZIP includes a screenshot, both histories, selected and pinned floors and available decision records. Missing records may have expired and do not prove a check failed.

## Partner selection

- **Profiles** — Run History lists the active profile’s runs. Both comparison selectors and the live map partner picker include runs from all available profiles. A profile icon marks runs from another profile. Selecting one leaves your active profile and the other profile’s history unchanged.
- **[Better Save Slots](https://steamcommunity.com/sharedfiles/filedetails/?id=3747533700)** — Comparison and **Play again** include the extra slots you enable. Numbered icons identify profiles above 3.
- **Pairing** — Opening a run selects the newest eligible partner across all profiles. Changing the left run keeps the current partner if eligible, otherwise Seedline repeats the search. If no partner qualifies, the left run appears alone. You can also choose **Single run** on the right.
- **Recency** — Seedline sorts histories by filename, so renaming a history can change its position.
- **Loading** — The selected run opens immediately. Inspecting a room or item, scrolling, or opening a selector stops automatic pairing. Selectors load remaining runs on demand.
- **Floor-1 runs:** Excluded from **Inspect / compare** and partner selection; **Play again** follows usual rules.
- **Eligibility** — Single-player Seedline runs must match seed, character, custom modifier settings and Ascension group (`A0`, `A1–6`, `A7–10`). Standard and Dread can pair. Dread is labeled. Daily and Blitz are excluded.
- **[Auto-Anthonyology](compatibility.md#integrated-mods)** — The balance adjustment setting must match. The adjusted cards can differ.
- **Game builds** — Compare played builds by version **and commit**. Any known conflict rejects the pair even with missing data. Incomplete build evidence shows a warning. Main-menu abandonment adds no build. Report differing exact Ascension.
- **Seedline versions** — Check all versions recorded across both runs, including reloads. Different versions warn without blocking comparison if an update could change same-seed outcomes or how rewards match. Different versions also warn if any predates 0.2.0, is newer than the installed release or is unrecognized.
- **Dates:** Show years on runs from a prior year ≥11 months ago (consistent format across selected dates and within each dropdown).

## Play again

Start a fresh Custom Run with the original seed, character, acts, mode, Ascension and modifiers. The profile you choose gets the save, run history and some statistics. Replays leave win streaks and Ascension progress unchanged.

- **Auto-Anthonyology** — Enable the mod to replay a run with balance adjustments. Seedline restores the recorded switch with a fresh card pool. Match other mod settings yourself.
- **Choose a profile** — Pick the current profile, another profile or an empty slot. The game switches only when you confirm and leaves that profile active for **Continue**. Canceling changes nothing.
- **Remember** — Leave the box unchecked to choose each time. Check it to start future replays from this profile in one click. Select the profile icon to change the destination. To choose each time again, uncheck **Remember** and start a replay. If either profile was deleted or replaced, Seedline asks again.
- **Reset prompts** — To forget the destination without starting a replay, open **Settings → General → Seedline → Reset prompts** on the profile you replay from. This also restores that profile’s hidden Seedline notices.
- **Unfinished runs** — A single-player save blocks only its own profile. If you select **Play again** and your usual destination has a save, choose another profile just this once or cancel. Your default stays the same. While playing a run, you can inspect history but cannot start a replay.

## Live map comparison

- **Play again** — The original run starts as **Partner** even across profiles or outside the most recent 10 runs. **Continue** on the same device restores it while the history remains available. Floor-1 replays start with **Compare** off.
- **Compare toggle** — For manual seeds or floor-1 replays, pick a matching partner from the 10 most recent runs across all profiles combined. Toggling off/on and continuing on the same device preserve your chosen partner and route settings. At victory/defeat (past floor 1) with **Compare** on, offer **Compare** beside return.
- **Node matching:** Partner visits show **green** when both runs finished the node with matching encounters, offers, decisions, and net changes to HP, max HP, gold, and potion belt (starting totals, timing, turn count, intermediate HP swings, and unchosen Lasting Candy need not match; potion use/discard counts; regular shops compare visit ordinal, purchases, prices paid, and removals, not unbought stock); otherwise **blue**.
- **Visibility:** Show partner visits below the current row by default, or the whole act with **Full route**. Hover left rooms or visible partner visits for panels (both panels when both runs left the node, including differing `?` outcomes).
- **Mismatched Act 2 layouts:** Draw remaining partner rooms in a hoverable right-edge column aligned at the boss without rejoining. Golden Compass shares only Ancient and opening fight; normal vs. Spoils shares up to five floors from Ancient until the first mismatch or missing incoming path.

## Decisions and rewards

Below the route, choose the character for **Inventory**, the cards for **Cards**, the flask for **Potions** or the chest for **Rooms & Rewards**. Each tab remembers its own scroll position.

- **Inventory** shows your final relics and deck or the entry inventory for the selected floor. Click the floor number to return to the final inventory.
- **Cards** shows one offer per row in a single column, including picks, skips and rerolls.
- **Potions** shows the potions used on each visit under **Usage** on the left. **Acquisition** on the right includes drops, grants, purchases, pickups, skips and discards.
- **Rooms & Rewards** shows rest sites and shops on the left. The right column lists **Ancients**, **Events**, **Relic rewards** and **Other rewards** in that order. Empty sections disappear, including after filtering.

Each decision row compares the two runs. On **Potions** and **Rooms & Rewards**, read the two columns independently. Notices below the list flag incomplete histories and different end floors. Later opportunities without a counterpart aren’t listed individually.

The funnel (**Differences only**) hides checkmarked rows across all three decision tabs and resets them to the top. While filtering, the funnel and the active tab’s underline are gold on the left and blue on the right. Partial matches, changed offers and results, extra opportunities and uncertain records stay visible. Swapping runs keeps the tab and filter. **Inventory** disables the filter without clearing it.

Read the floor numbers on the left. **Cards**, **Potions** and **Relic rewards** pair each floor with its own map icon, even when both icons match. On curved potion bands each floor stays beside its own action.

The map icon follows the **Rest sites**, **Shops** and **Events** headings instead of repeating on each row. Each Ancient keeps its portrait beside the floor numbers, separate from its offers. **Other rewards** and unusual shop visits show a shared source once and different sources in run order. A **?** keeps its route icon when it reveals a fight, shop or chest. A fight triggered inside an event uses the fight icon.

Hover a row to highlight its rooms. Hover a map node to highlight its rows and any other tabs with results for that visit under the current filter. A shared node highlights both runs’ visits. Hover a row’s floor number or room icon to inspect that run’s room. The preview leaves both sides of the offer visible. In **Rooms & Rewards**, an icon shared by both runs previews both visits. Hover the heart to see HP or click a map node to open its entry inventories. Switching tabs or returning to inventory keeps pinned rooms open.

Every row in **Cards** shows **Skip**. When available, **Sacrifice** (Pael’s Wing) or **Reroll** (Driftwood) appears just before it. Neither action makes the offers different. On matching offers, either action matches a **Skip** by a player who had neither relic. If both players had the relic, skipping and using it are different choices, even when the skip was on a rerolled offer.

Run-colored outlines highlight differences in picks. Gold marks a pick recorded only for the left run and cyan only for the right. A silver outline marks a shared pick, even when the results differ.

**Sacrifice** and **Reroll** use colored text without an outline. Unchosen options are dimmed. When menus differ, read the gold run on top and the blue run below. Shared options appear once. A check at the right edge means the decisions and results match.

Throughout the list, hover a card name or item icon to enlarge the icon and preview the item. Click a card or relic to open the game’s detail view. The arrows step through cards or relics in that row. Hovering shows a relic’s name and description even if the detail view hides them because the active profile hasn’t unlocked or discovered it. Click a potion to see a larger image, its rarity and any related tips.

A curved arrow points from a chosen **Reroll** to its replacement below. Thin lines in the run’s color mark the two rows that share a floor number and room icon. The other run can reach those offers on different floors. Each offer keeps its own comparison mark. If the filter hides one offer, the other keeps its floor without the lines or arrow.

When both runs have Driftwood, follow the gold and cyan arrows for each run. A white arrow links a shared reroll to a shared replacement. When the runs reroll into different rows or reach the same row from different offers, short arrows in the runs’ colors mark the replacements.

Card names are white for base cards and green for upgrades. Throughout the list, a gray trash can marks removed cards and discarded potions. Their icons and card names are muted. If only one run saw an upgraded card, the two versions stack in one column. Each opens its own version. An unclaimed or unresolved reward leaves **Skip** unselected for that run.

Upgrades and downgrades show the resulting card, including in previews. At a rest site, the card after the options shows what you made with Smith. For Dingy Dagger, the preview uses the entry deck and the changes in that room to work out the new level. If the level is unclear, it shows a single upgrade or a base card for a downgrade.

The **Shops** section shows the full recorded shelf. Card icons, names and purchase outlines follow the same rules as other decisions. Unsold items are dimmed. A trash can marks each removed card. If only one player removed a card, its outline shows who paid. Different removed cards stack in the same slot. The Courier icon in a run’s floor column marks its restocks in the order they appeared, including replacements left unsold. **Loot** marks a relic claimed after fighting the Fake Merchant.

Prices show what the player paid, or the initial price for an unsold item. A shared price appears once in white. Separate prices use gold for the left run and blue for the right. Hover a card to preview it, a price to compare the initial price with the payment, or the purchase symbol to see purchases in order with removal last.

Small gray dots separate items. A **→** connects an original item to what it became or what you received in exchange. Automatic results after an event or Ancient choice are grouped in parentheses in the run’s color. You can inspect each item separately.

Shops compare stock and purchases before Egg upgrades and Fresnel Lens enchantments. Different versions stack in the same slot for inspection. When both entry inventories are known, the floor columns show any Membership Card or The Courier active for only one player. The comparison ignores price differences explained by discounts. Buying Membership Card there counts as a purchase. When stock differs and either player made a purchase, the stock symbol sits above the purchase result. **Differences only** keeps both symbols even when the purchases match.

**Ancients** and **Events** show all recorded options for each decision, including Relic Trader exchanges and prices at Wongos. Event names form a column before the options. At Slippery Bridge, Endless Conveyor and Abyssal Baths, each decision gets its own row with the choices lined up in columns. At other events, consecutive matches or extra steps can share a row, separated by slashes.

**Rest sites** show Rest and Smith, except that Midas removes Smith. Extra buttons appear when the entry inventory or a recorded action confirms them. A second decision omits the action already taken. Dim buttons may have been disabled. Different buttons alone don’t affect the comparison. Rest matches even when the HP amounts differ. A result mark appears when the histories confirm a Rest bonus in only one run. Parentheses group each run’s confirmed bonus icons. The HP amount appears only when the history separates Rest from other healing. Regal Pillow counts only if it added HP beyond ordinary healing. Stone Humidifier’s max HP gain counts too. Healing on arrival from Eternal Feather doesn’t count.

When the history identifies the targets, event and Ancient decisions include the cards you select, such as the card you upgrade at Spirit Grafter or imbue with Electric Shrymp. With matching offers, choosing the same option but different cards counts as a partial match. For transformations, the choice is which cards you select, even when their replacements are random. If the transformation matches, the selected card appears once. At Wood Carvings this includes the Basic card you chose for Bird or Torus.

Confirmed rewards and automatic card changes follow the Ancient or event choice without repeating a relic named in the choice. Paired choices show matching relic gains and any other outcomes that differ. If only the outcome differs, the row stays visible under **Differences only** with the result symbol.

**Relic rewards** lists standalone rewards from elites, chests, Dig and other sources. Purchases stay with the shop, and Ancient picks, trades and fixed event rewards stay with their choices. If the history records only the room where you gained a relic, a **?** marks the uncertain comparison.

A shared relic appears once without an outline. Labels follow the relic in run order. A label in your run’s color names the relic or event that gave it to you, such as Pael’s Wing. **Auto** means the exact source of a direct grant wasn’t recorded. **Unclaimed** marks the side that left the relic behind. A white label applies to both runs. Taking the same draw that the other run received automatically counts as a match, so **Differences only** hides it.

**Other rewards** includes gold differences, separate card changes and the recovery of stolen cards. Outlines show who claimed an offered gold reward.

In **Potions**, a matching row shows one list with white labels if all actions, potions and replacements match in order. Separate lists use each run’s color. A gray **←** points from the discarded potions to the new ones. Taking the same potion but giving up different potions is a partial match. Hover each potion to inspect it.

For a run with complete history, hover a potion’s pickup to highlight its use or discard, or hover either to find the pickup. Both actions must be in the unfiltered list and clearly refer to the same copy. The tip shows both floors even if the other row is offscreen or hidden by **Differences only**. A shared icon highlights both runs’ known links. The tip lists identical links once and different links in each run’s color. In a replacement, hover the discarded potion to find where you got it, or the new potion to see where it went.

Shop purchases appear in purchase order. Purchases and discards appear on separate lines unless the history confirms an exchange. They’re grouped when you entered with a full belt, used no potions and bought just enough to replace the discards.

Read across for the same potion check. **No drop** means the check missed. When a potion drops, the row shows the recorded action or **Unknown** if the history can’t identify it. **Dropped** means the action appears with other belt changes.

**Early drop** follows the first action when one run reached the same potion draw on an earlier check. Follow each curved band to compare the two decisions at the symbol on the right. Hover either end to highlight both rooms. **Differences only** keeps the group together even when the decisions match. The group ends with **No drop** for a recorded miss or a blank otherwise. An extra draw gets its own **+** row.

A dash means there was no corresponding action. A **+** marks an unmatched visit with potion uses, discards or a belt capacity change, or an extra reward such as the Glowwater Potion from Drowning Beacon. A reward already shown opposite a missed check isn’t listed again. Uncertain records get a **?**. **No drop** requires an actual missed check.

**Used** lists potions in order for the whole visit. Using the same potion during the fight or afterward counts as a match. **Left** means the potion went unclaimed without a confirmed skip. **Lost** means the belt lost a potion without a confirmed discard.

Hover a symbol at the right edge for its meaning.

| Symbol | What it means |
|---|---|
| ✓ Match | Decisions and results on this row match. For automatic relic gains, only the result is compared. Independent rewards can differ. |
| × Choice | The decisions differ with no shared pick. The results can still match. |
| ≈ Partial | They share part of a decision, such as Smith on different cards or some of the same purchases. |
| Overlapping squares · Offer | The options, prices or rewards differed. Cards and room menus stack changed options. A pick from a different menu isn’t a separate disagreement. |
| Fork · Result | The results differ. When the decisions match, the tip says so first. For automatic outcomes such as a missed potion drop, it describes only the result. |
| + Extra | Only one run had the opportunity. Gold identifies the left run and blue the right. |
| ? Unknown | The record is incomplete or the match is ambiguous. An unclaimed reward alone doesn’t prove a deliberate skip. |

Card offers and rewards can pair across floors and acts. Rewards from the same sequence pair by draw. Finding the same relic at a chest in one run and an elite in the other can match. Paired gold rewards appear when the amounts or collection differ, or when collection is uncertain. An unmatched gold reward appears only if it was unclaimed or collection is uncertain. Normal fights and elites count gold rewards separately. Chest gold pairs by chest number.

For Thieving Hopper, compare each stolen card with what came back. Two unchanged returns match, as do two cards that each gained an upgrade, even for different cards. If both return upgraded but only one gained an upgrade, the row shows both cards before and after.

Optional campfires pair in visit order within each act between aligned fires. The pre-boss fire stays separate. Shops pair by visit number. A different card removal fee alone still counts as a match. If the runs removed different cards or only one removed a card, the list shows the fee paid. Free potion pickups compare what changed in the belt, ignoring slot numbers. Drinking a new potion right away still counts as a pickup and a use. If belt records are missing, a **?** can accompany a known pickup or skip because the history can’t confirm what each player kept. Taking and discarding a potion before keeping another can match leaving the first potion behind. If the same lone potion reward turns up in different fights, you can still see when one player kept it and the other skipped it.

If one run offered a potion and the other granted the same potion automatically (**Auto**), taking it counts as an **Offer** difference. Skipping it or giving up another potion to take it counts as a **Result** difference.

An unmatched visit can show its rewards and card changes, including upgrades, downgrades, removals and transformations. The list omits matching automatic rewards and forced steps. Some event targets and special rewards aren’t covered. Inspect the rooms for the sequence of changes, including combat timing when recorded. The list doesn’t change live-map agreement or how route nodes match.

## Route correspondence

- Hover the heart at the upper right of the route area to trace HP through each act. Numbers show exit HP for the first room of each act and whenever HP changes. Move away to restore the route.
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

Hover a route node for a preview. On a decision tab, the preview stays above the tabs when it fits. Taller previews start at the top of the screen and can extend over the list. Over the inventory, the background is translucent when nothing is pinned. On a decision tab or with a room pinned, all room panels are nearly opaque to keep the text readable.

Hover a relic gained or lost in the room to highlight it in that run’s displayed inventory. Skipped relics and unbought stock do not highlight anything.

Right-click to pin or unpin room details below the route. A shared node pins both rooms together unless one side is already pinned, in which case it fills the empty side. Use the pin or close button on either panel to change just that side. Pinning another room on the same side replaces it.

With one room pinned, hover or click another node to preview it beside the pin. A shared node shows the other run's room. The preview closes when you select another room, change the pins, switch tabs or views, or change the filter. With both rooms pinned, hovering only highlights matches.

Drag the panels to move them. A pin dropped over the tab icons settles just below them. Left-click still selects or clears the entry inventory. The live map keeps its usual hover behavior.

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
- At a selected floor, each run lists items in saved order. Only **Final** aligns the two inventories, marking unmatched relics with dots and unmatched cards with dashes on the opposite side.
- **Relics** stay in acquisition order. **Final** pairs identical relics first, then matches by offer address. Shop relics must come from the same stock slot to match by address. Unknown sources cannot match by address.
- **Deck:** Preserve order and stack equivalent cards at first position, keeping upgrades, enchantments, saved properties, and persistent relic counters. Count relic-held cards inside the relic only.
- **Losses:** Totals count survivors; show losses starting the entry **after** removal beside surviving stacks (including transformed originals, excluding returned stolen cards).

## Room evidence

- **HP & gold:** Show entry, signed changes, and changed exit values (preserving turn hit/heal order; starting monsters only; separate room-only healing on older histories). Larger hearts mean higher max HP. The red portion shows the fraction of HP remaining.
- **Potions:** Repeat entry/victory belts when capacity, contents, or slot order changed or combat use/grant occurred; show combat uses/grants between them without altering snapshots or rewards. Without phase records, move only net-loss-backed uses out of floor actions.
- **Time** — Use one timeline per run (milliseconds → tenths → vanilla seconds). Measure from entry to the next entry or run end. Split only at a recorded victory time and stop at final boss victory. Omit spans with missing boundaries. Show at most one decimal place.
- **Reloads** — Combine combat entry and victory counts after the turn count. Show other nonzero counts at checkpoints. Unlocated reloads count only toward the run total.
- **Choices & rewards:** Preserve native choices absent from offers; show event/campfire choices before rewards in menu order (chosen, skipped, unresolved, rerolled, alternatives); hide forced pages; without a recorded menu, reconstruct fixed initial choices only. Pair Relic Trader exchanges; treat Future of Potions as a trade; separate initial shop shelves and unused removal from Courier restocks; show successful purchases only.

Follows the game's Simplified/Traditional Chinese setting. See the [roadmap](../PLAN.md) for planned improvements. Presentation details and checks live in [Probe.cs](../tests/Seedline.ComparisonUi/Probe.cs) and [comparison fixtures](../tests/comparison-fixtures/README.md).
