# Run comparison rules

Use these rules to implement or review [run comparison](history-comparison.md). Compare [recorded observations](history-recording.md). Never replay the seed to fill a gap. A pair can qualify for display without meeting the [gameplay alignment assumptions](../design/DESIGN.md#scope).

## Partner selection

Apply the [run requirements](history-comparison.md#partner-selection) across all available profiles and imports. Compare modifier settings independent of listing order. For Auto-Anthonyology compare the balance switch, ignoring generated pool snapshots. Label Dread and report unequal exact Ascensions even within one group.

- **Game builds.** Compare version and commit across every played environment, including resumes. A known conflict within or between runs blocks pairing even with incomplete evidence. Warn if evidence is incomplete. Abandoning from the main menu adds no played build.
- **Seedline versions.** Collect distinct versions across both histories. If they differ, warn without blocking when they cross a [comparison boundary](releasing.md#1-prepare) or any is unrecognized, older than 0.2.0 or newer than the installed release.
- **Recency.** Order by filename, so renaming a personal history can change the newest partner. The live map takes the ten newest personal histories across profiles combined before testing eligibility. Include all imports without counting them toward the ten. A replay can keep its original partner outside that window. Include years for dates in a previous year at least 11 months ago, consistently across the selected pair and within each dropdown.
- **Shared copies.** For automatic matching in history, use the newest copy of the selected run only if no distinct match exists. This applies when either side is imported. For identical start times, match the run ID and history revision or, for histories without a revision, the whole recorded history. Checkpoint availability can differ between copies of the same revision.
- **Floor replay.** Default to the immediate parent on the live map and in history inspection. Resolve a personal parent relative to the fork’s owner or an imported parent by its exact local copy. Match both the run ID and history revision. No archive is needed. If the parent is unavailable or ineligible, wait for a manual choice. An imported fork has no local parent. Preserve the player’s live settings across Continue.

## Routes and room highlights

Align visits by act and route column through each recorded end. Merge matching map and room types at the same coordinates. Different outcomes at one question mark share a position but remain separate rooms. Merge matching Ancient, pre-boss campfire and boss positions even when coordinates differ.

Golden Compass overrides Spoils Map. Its two extra Act 2 positions precede the final campfire. When only one layout uses Spoils Map, share only the anchors above. Give A10’s second Act 3 boss its own column. If an act map can’t be reconstructed, show recorded visits with unlocated visits in a separate column.

A **hover highlight** can cross columns and acts. Suppress ambiguous or already shared links. Merge Winged Boots markers only when both ends of the route segment match.

| Highlight | Evidence |
|---|---|
| Card reward | Unique [whole offer](#cards) in both runs, including rest-site offers and identifiable grants. |
| Shop, ordinary event, chest | Run-wide regular shop number, event identity or nonempty chest number, respectively. |
| Rest site | Smith on the same card identity, Lift number or Dig relic. Require enough evidence to attribute the upgrade or relic. |
| Act 2 or 3 Ancient | The other run’s chosen relic in that act, even when different. |

A Smith highlight can point to a different visit from the one used to [compare campfire decisions](#rest-sites).

## Agreement prototype

Compute [the summary](history-comparison.md#route-and-inventory) once per history pair, before hiding matches or grouping rows. Count only positive evidence for each measure independently. An interrupted card choice can still establish the offer.

- **Node mix.** Within each act, use [aligned columns](#routes-and-room-highlights) where both runs visited a recorded map symbol, even without coordinates. Use the question mark itself, never its resolution. Omit matching landmarks (Ancients, opening fights, chests, pre-boss campfires and bosses) even at different coordinates. Keep a chest opposite another symbol. For each symbol, count the smaller number of visits across the two runs.
- **In order.** For acts with at least two distinct shared symbols after those exclusions, count the longest common subsequence of symbols out of that act’s node mix matches. Sum the counts across eligible acts before calculating the percentage.
- **Route.** Calculate credit separately in each act. Let `M` be the node mix matches and `T` the number outside the longest common subsequence. Give `M` credits when all matches keep their order, including acts with fewer than two shared symbol types. Otherwise give `M − (T + (D − T) / (M − 1)) / 2` credits. Divide total unrounded credit by the total number of comparable visits. An act with no matches still contributes its comparable visits. No comparable visits means no score.
  - To find distance `D`, discard surplus copies of each symbol on each side, leaving `M` visits per run. Pair the first remaining shop with the first shop, the second with the second, and likewise for each symbol. Use half the sum of absolute position differences in the shortened sequences. Choose the discards that minimize this distance independently of the longest common subsequence.
  - Swapping two different adjacent symbols costs half a visit. When the comparable visits are one shop and four fights, moving the shop from first place past one, two, three or four fights gives 90%, 87.5%, 85% or 82.5%, respectively.
- **Rewards.** Pair whole card pickers by unique offer address and compare their menus with the [card rules](#cards). Count unique relic, potion and permanent card draws and addressed combat or chest gold once each. Count each Toy Box relic and Relic Trader replacement even when the decision rows group them. Exclude shop stock, individual cards inside pickers, failed grants and room-only matches. Reroll replacements pair by their own address.
  - **Coverage.** Divide pairs by pairs plus confirmed one-sided opportunities. Use the same counting units as Rewards, then repeat for card offers alone. Keep cross-floor pairs. Count a one-sided opportunity only through the other run’s last visit, with a unique address absent from the other history. A duplicate or a grant in place of a picker can’t establish absence. Require complete histories for both coverage measures, including recorded menus for Hefty Tablet and Lead Paperweight pickups.
  - **Base card overlap.** Within each paired card offer, match each card or bundle once under the card rules, ignoring upgrades, enchantments and non-card actions. Divide matches by the larger option count. Average these fractions across paired offers without rounding. This does not change exact agreement or decision eligibility.
- **Decisions.** Use resolved picks from equivalent card menus and non-forced event and Ancient prompts. Require matching selection rules. Omit the whole prompt if any option asks the player to choose from their deck. The selected target can be known without the list of alternatives. Compare actions independently of later results. Reconstructed campfire buttons, shop receipts, pickups and potion management are outside this prototype.
  - **Take or skip** requires two single-pick menus with Skip as the only alternative, including implicit Skip at Hefty Tablet and Lead Paperweight. Apply the [Unopened rule](#cards). A card or bundle counts as taking. **Same pick** compares the selections within that group only when both took. Keep multi-picks and menus with other actions in the overall rate alone.
  - **Events/Ancients** uses the event and Ancient decisions in the overall rate. Count each eligible decision once in the overall rate regardless of how many breakdowns include it.

Split reward differences by opportunity, not by item. Flag a difference as **unexplained** only for different item identities at the same unique draw within that pair, with complete records and one identical recorded environment per run. Within card menus, check only shared card triples and individual identity draws, excluding event-specific slots and Dingy Rug replacements. Leave the rest **unchecked**. A shifted offer in the same room is not a matched draw.

Count each unchecked reward once before grouping rows. For card offers and permanent card draws, count different card identities or copy counts first. Otherwise compare again ignoring only upgrades, then ignoring only enchantments. Use the matching category only if exactly one comparison succeeds. Preserve bundle boundaries and the [card menu rules](#cards). Count changed states of the same relic and different base gold amounts separately. **Other** covers everything left, including ambiguous matches between duplicate cards. Show only nonzero subtotals.

## Decisions and evidence

One decision resolves one independent opportunity, including required targets. Taking gold, taking a relic and picking a card on one screen are separate. A bundle or multi-pick from one menu is one decision. Rest followed by a Dream Catcher offer is two. Dig produces one decision and one result. Backing out, reopening a menu and failed attempts add no decisions.

1. **Pair opportunities before comparing picks.** Require a unique counterpart in each run. Swapping sides must reverse the same pairs. Similar items, nearby floors or identical choices alone establish nothing.
2. **Compare the offers.** Preserve counts, bundles, meaningful item state, alternatives, locks, prices and known selection constraints. Ignore interchangeable copies and presentation order. Keep unequal offers as differences. Indicate matching, partly matching or different choices within the offer mark, never as a second disagreement. Shops have separate receipts.
3. **Compare actions and chosen targets.** Partial agreement needs a shared part, such as the same operation on different targets. Two unrelated single picks disagree. Preserve order where it changes options or results.
4. **Compare results independently.** Keep a changed result visible after a matching action. Random targets, automatic grants and blanket effects have no choice to grade. Sharing a floor alone cannot attribute an effect to a choice.

Use the final resolution of each offer. A closed, untaken offer is unclaimed. An interrupted choice is unresolved. Neither proves a skip. Keep observed actions when options or causes are unknown. Ambiguity or incomplete coverage cannot establish an extra opportunity.

Compare choices within a changed offer for resolved card pickers, event and Ancient prompts with known required targets, and two confirmed manual pickups of gold or relics. Leave the mark empty for forced actions, automatic grants or insufficient evidence.

Show each comparison once, ordered within its section by the earlier floor. Keep pairs across acts and different run lengths. Suppress unpaired opportunities beyond the other run’s end. Report incomplete recording once across the decision tabs. Distinguish an empty tab from a filter hiding every row.

Include matching decisions, relic gains, card grants tied to a choice, uses and discards. Omit empty activity, forced steps without a meaningful difference and other matching automatic results. Individual combat plays, minigame clicks and detailed potion effects fall outside this view.

### Cards

Pair permanent pickers by unique [offer address](../design/DESIGN.md#reward-offer-addresses), including event, relic and boss offers. Ignore observation counters and Hopper returns. A shared extra card cannot pair two menus. A grant can establish a draw but only two actual pickers establish comparable choices.

Compare saved card states and counts, excluding acquisition metadata. Match exact copies before stacking different versions. Compare selections as bundles, multisets of cards or the final alternative. Across changed offers, corresponding picks can differ in upgrades or enchantments. Picking different versions available in both menus gives partial agreement, as do overlapping selections.

Grade **Unopened** as Skip while showing the two actions separately. This applies to a closed, non-rerolled reward with Skip available and no recorded action. For other unclaimed rewards on equivalent menus, taking a card or bundle on the opposite side gives a different result. Otherwise the decision is unknown.

Ignore Sacrifice and Reroll when testing menu equality. Either matches Skip only if the skipper held neither relevant relic. Driftwood still counts on its replacement even without a Reroll button.

Reroll resolves the original. Two rerolls agree even if their replacements differ. Pair the replacement by its own address, possibly with an ordinary later offer. Keep one-to-one replacements directly below the original. For branches or converging links, identify each run’s replacement separately. Filtering one endpoint removes the connector, never the other verdict.

### Rest sites

Within each act, reserve the pre-boss fire for its counterpart. Pair optional fires in shared or aligned route columns, even on different paths. In each gap between paired fires, pair the remaining visits in order. Leave surplus visits unmatched. Compare successive actions within a visit in order.

| Visits on the left | Visits on the right | Pairs |
|---|---|---|
| 9, 12 | 6, 9, 11, 13 | 9 ↔ 9 and 12 ↔ 11. Floors 6 and 13 are extra. |
| Optional 8, pre-boss 16 | Pre-boss 16 | Only 16 ↔ 16. |

Rest and Smith are standard buttons except that Midas removes Smith. Use the entry inventory and recorded actions for extra buttons. Omit an already used action on the next step. Reconstructed buttons don’t establish availability or change the verdict.

Compare Smith and Cook by action and selected card. Retain the action with an unknown target if several cards qualify. Compare untargeted actions by action alone. Rest matches across different HP gains. Compare bonuses separately. Count Regal Pillow only for healing beyond ordinary Rest, Stone Humidifier for max HP and never Eternal Feather on arrival. Show the amount only when separable from other healing.

### Ancients and events

Pair the same Ancient in the same act, including Neow. Pair ordinary event prompts by event and preceding branch, then by step within that branch. Different Ancients give context only. Compare option identity even when two options grant the same relic. Preserve duplicate and locked options. Don’t infer affordability from purchases.

If a run ends during a relic’s pickup effect, show the acquisition and only the effects recorded. For older histories, a sole native pickup can resolve a lone unfinished fixed grant or a unique matching Ancient option in that final event.

Keep independent follow-up menus separate. Compare each repeated prompt before filtering. Only adjacent simple matches or extras with a common verdict can share a row. Keep each step of Slippery Bridge, Endless Conveyor and Abyssal Baths separate, including extra steps after one run leaves.

For decision agreement at Slippery Bridge, require the same known card state on each prompt, even after Hold On. Use a confirmed removal only for the Overcome that removed it. Otherwise use the entry deck if every copy of the offered card has the same state. An ID alone doesn’t establish equivalence.

For Endless Conveyor, match Jelly Liver targets, Fried Eel and Seapunk Salad grants, and Spicy Snappy upgrades in order, separately by operation. Require one result per corresponding purchase before assigning repeated effects. Observe the Chef upgrades once if possible.

Compare both sides of exchanges, including Relic Trader, The Future of Potions and Wongos. A shared side can give partial agreement. A blind purchase can agree despite different results. Separate Fake Merchant purchases from combat loot and combat rewards from the event fork.

Attach confirmed targets and outcomes to their prompt without repeating the selected relic. Compare the original selected cards separately from their transformation mappings. When a replacement pairs by draw elsewhere, keep the target with the action. Leave ambiguous changes separate.

At Wongos, a single recorded downgrade is a result of Leave. For a Mystery Ticket purchase, show the later room and its recorded Ticket offers. Never identify them by counting combats or including other relics from the same fight. Compare the draws and claims only in Relic rewards.

Keep Trial curses with the verdict, spent Lantern Keys with Repy’s choice and Fragrant Mushroom’s random upgrades with the pickup. For Tablet of Truth, assign recorded upgrades in order, one per Decipher and all remaining upgrades to the fifth.

Show automatic card grants with the choice, including cards from a relic the choice awarded before the grant. Compare shared draws independently. Keep a matching card visible with its source and show a changed draw once under Other rewards.

When relic draw records are missing, attach a full payout only with complete history, one room and one resolved prompt. Compare these relics only when both prompts show them. Never infer individual draws.

- **Ranwid** requires no recorded offers and a confirmed payment. Show two relics for a relic or one for a potion or 100 gold.
- **Large Capsule** requires the selected Capsule and two other relic pickups, with only the Ancient offer and both Capsule card grants recorded.

### Shops

Pair regular shops by run-wide visit number, including question marks. Compare recorded shelves by slot and service, including Courier restocks. Keep actual faces for inspection but compare stock and purchases before Egg upgrades and Fresnel Lens enchantments.

- Compare entry discounts only when both inventories are known. Ignore a price difference only when the active discounts can produce both prices from one integer base price after truncation. Buying Membership Card affects subsequent prices, not initial stock.
- Compare successful purchases by item, count, payment and required target, ignoring harmless reordering. Shared purchases or different removal targets give partial agreement. A cost difference alone changes the result. Ignore the removal fee for agreement and show it for differing removals.
- Flag changed stock once per visit. Group the purchase verdict with it before filtering, even when purchases match. An incomplete receipt cannot establish agreement.

### Relics, gold and card changes

Pair [shared draws](../design/DESIGN.md#generation-sharing) by original sequence and unique entry, including across sources. Fixed rewards stay with their source. Compare the draw once, independently of which rooms align.

- **Relics.** A chest and an elite can deliver the same draw. Compare item state and collection separately. A claim can match an automatic grant. Keep Dig’s result in relics, purchases with shops and trades with events. A room-only acquisition without draw evidence remains unknown.
- **Toy Box.** In decision rows, pair the whole reward with Toy Box from the same Ancient. For equal offers, compare the pickup sequence as one choice. A different order is a disagreement even if both runs took every relic.
- **Gold.** Count random rewards run-wide, separately for normal fights and elites. Pair chest gold by nonempty chest number. Compare base amount and collection separately from net gold. Show differences and uncertain claims. Omit collected, unpaired gold. Chest gold is automatic.
- **Cards.** Pair random transformations and direct additions by draw when identifiable. Preserve the selected original and any unpaired mapping. Show the resulting level after upgrades and downgrades. If Dingy Dagger’s level cannot be recovered from entry and room changes, preview one upgrade or the base card for a downgrade.
- **Dowsing Rod.** Pair Dowsing’s recorded transformation into Abundance across rooms. Compare the resulting card state as an automatic outcome on the completion floors.
- **Pael’s Tooth.** Compare the selected cards at Pael. Pair the upgraded returns by combat number after Pael, including event fights. A return is an automatic result. Keep the original draw and inventory pairing.
- **Thieving Hopper.** Compare the change from theft to recovery using the subsequent deck, since on-add upgrades can follow the reward record. Two unchanged returns agree, as do two equal upgrades. If only one changed, show both before and after states even when both end upgraded. Distinguish escape, unclaimed returns and ambiguous copies. Escape creates neither a recovery offer nor a combat gold draw. Report the missing drop with the escape, even if no card was stolen.

### Potions

Separate the **check** for a drop, the **draw** that identifies it and the **decision** to keep it.

- Use the recorded refusal for each reward. For older runs, native refusals must account for every closed, untaken copy of that potion and all unsold copies on the final shop shelves, including restocks.
- Pair rolled checks by run-wide number, including misses. Forced drops consume a draw without a check. A missing check never establishes a miss. Pair the actual draw across sources. A later match doesn’t erase a hit versus miss.
- Keep compound belt changes together. A check may show just the drop when the action appears elsewhere. Link shifted drops only through the last confirmed draw pair. Compare choices along each band, keep the group together when filtering and give an extra draw its own row. Never repeat a pickup opposite a miss.
- If an identical draw was offered on one side and granted on the other, taking it without an exchange changes the offer. Skipping it or replacing a carried potion changes the result. Leaving it behind without a confirmed action is unknown.
- Compare uses by type, count and order across the whole visit, ignoring combat timing. Pair ordinary fights by act, type, visit number and encounter. Keep trades with their event, including payments at Ranwid and Stone of All Time.

**Retention.** Compare the victory belt with the next entry, or entry to next entry outside combat when changes can be isolated. Pair each reward phase once by fight or event and equivalent offers. Count copies and capacity, ignoring slot placement and unchanged carried potions. Exclude direct grants and purchases from free pickups.

When whole phases cannot pair, compare a lone shared reward by draw. Split a group only when every offer was taken or explicitly declined and the accepted copies explain the belt. Allow one confirmed discard if a full belt forced it for the only pickup. Show that discard with the pickup when possible, otherwise separately. A potion used in combat before the victory checkpoint does not affect this check.

For identical potions offered together, assign pickups before skips in draw order. Keep separate visits distinct. Leave the recorded actions and draw addresses unchanged.

A fatal fight has no post-victory capacity comparison. Keep its potion uses and show the other run’s capacity change as an extra if within the shared floor range. A missing checkpoint alone does not establish defeat.

Taking A, discarding it and keeping B can match passing A and keeping B in the same phase. Carrying A into another fight, using it, paying for it or changing a later opportunity breaks that equivalence. Account for uses before matching copies. Drinking and replacing the same type still records a pickup.

A replacement requires a confirmed discard of a carried copy. At shops group exchanges only if the entry belt was full, no potion was used and purchases exactly refill the discarded slots and explain the next belt. Never guess individual pairings. Missing belts or incomplete receipts can leave retention unknown despite a confirmed purchase.

**Copy links.** Require complete history and a unique continuous copy between two listed endpoints before filtering. A grant and use in one fight or a recorded use in a losing fight can qualify. For identical replacements require evidence of order, such as no copy left at victory or a single forced exchange on a full belt. Trace the outgoing and incoming copies independently.

## Inventory and room evidence

[Entry inventories](history-comparison.md#route-and-inventory) keep cards in saved order. A trailing abandonment checkpoint can supply items and a belt without a visit. Missing checkpoints stay unknown. Fall back to the native final inventory for an unreadable timeline.

Fill each inventory without gaps. In Final and at room entry, keep lost relics in their original pickup positions and place replacements at their own pickup times. Start with the character’s relics, then follow pickup floor and recorded order within each floor. Preserve saved order for unresolved ties.

In a two-run Final, group stacks of the same card at their first position in the comparison order. Show the original first, then upgraded, then enchanted, then upgraded and enchanted. Preserve comparison order within each category.

Show comparison marks in paired Final inventories and when filtering two recorded entries. Use **+** or **×** on a surviving item only if the other run holds no copy of its ID. Use the run’s **×** for different picks from the same Ancient in the same act, a corresponding event choice or a paired card picker. Compare choices independently of pickup order. One surviving copy from such a choice marks the stack. Use **+** otherwise. A shared chest number, shop slot or automatic draw alone does not establish a choice.

Compare held copies by card ID when both runs kept that card. Set aside matching upgrade levels and enchantments first. Flag the run with more copies once, compare remaining upgrade levels highest first, and mark excess enchantments by type and amount. Compare losses only for card IDs present in both runs, counting lost copies even if none survived. A lost card absent from the other run gets **+** instead.

Apply **Differences only** after computing marks and totals. Keep both sides of a unique relic and each card variant whose held count differs. Compare variants by card ID, upgrade level, enchantment and strength. When loss totals differ for a card, keep the stacks showing those losses and their counterparts. Include direct choice partners of these items without following further links.

To trace an entry card back to its pick, require a unique card and a unique recorded gain with that ID on its acquisition floor within the same run. Preserve item order and limit inspector navigation to visible items. If either entry is missing, leave the known inventory intact.

Where marks are enabled, hovering either pick highlights its counterpart even if only one has **×**. For a card stack, follow each paired copy in that stack. Keep same-ID and later Ancient highlights, but don’t follow their links to additional choices.

Stack equivalent cards at first occurrence, preserving upgrades, enchantments and saved properties. Count relic-held cards only inside their relic. Keep persistent relic counters. Show losses beside survivors from the entry after removal, including transformed originals but excluding returned stolen cards.

- **Choices.** Preserve native choices absent from offers. Put event and rest-site choices in menu order before rewards. Hide forced pages. Reconstruct only fixed initial choices when a menu is missing. Keep initial stock and unused removal separate from Courier restocks.
- **HP and gold.** Show entry, signed changes and changed exit values. Preserve hit and heal order by turn. Count starting enemies only. Keep room-only healing separate on older histories.
- **Belts.** Preserve slot order. Show both entry and victory for changes in slots, contents or capacity, or recorded combat uses or grants. Without phase evidence, move only uses supported by net losses out of floor actions.
- **Time and reloads.** Choose one timeline per run, preferring milliseconds, then tenths, then native seconds. Measure entry to next entry or run end. Split only at recorded victory and stop at final boss victory. Omit missing intervals and show at most one decimal place. Combine combat entry and victory reloads after the turn count. Show other known reloads at their checkpoints.

### Room and reward numbers

Display recorded positions starting at 1. A filtered draw can skip positions. Never substitute the order of display or acquisition.

In non-shop reward tips, match card groups by unique whole offer address, saved cards and bundles. Match relics, potions and separately drawn cards by unique draw address and saved value, regardless of pickup. For floor matching only, ignore card upgrades and enchantments. Flag those differences beside the paired floors.

Show both floors, even when equal, with gold first. On the live map, allow earlier acts and visible visits in this act only. For a unique offer or draw with no visible match, show a dash in the other run’s color if its recording is complete. Otherwise omit the row.

- **Rooms.** Golden Compass and Lantern Key force events without room-type rolls. Golden Compass still consumes an ordinary event. Ancients and War Historian Repy do not. Endless Conveyor’s fixed Seapunk Salad takes no random position.
- **Relics and potions.** Use the original pool and rarity even after borrowing. Separate generic rewards, shops and Courier restocks. Alchemize, Entropic Brew and Delicate Frond share another potion pool. The initial shop potions share one tip. Ordinary shop relics can shift independently of shop number, including after Wongos.
- **Potion evidence.** Omit the check number if the drop can’t be distinguished from an extra reward. Show the [effect position](../design/DESIGN.md#potion-effect-opportunities) when identifiable, including skips and blocks. Show generated cards only in complete groups of three, in draw order even after a skip. Older histories may record just the effect.
- **Card groups.** Follow [offer groups](../design/DESIGN.md#offer-groups). Use the original position embedded in a Rug replacement for group checks, retaining the replacement address for draw matching. Identify displaced cards on partial replacements. Separate Lasting Candy and A0–6 extra Rares even after replacement.
- **Other cards.** Number supplementary cards within their offer. For [Scroll Boxes](../design/DESIGN.md#scroll-boxes), show bundle and card numbers outside the Common group. A triple-Claw substitution gives both bundles one group number. Each initial shop row shares a tip in shelf order. Restocks have individual positions. Fixed transformations have none.

## Live map agreement

Compare **completed visits**, independently of decision pairs and hover highlights. Green requires matching encounters, menus, offers, decisions and net changes in HP, max HP, gold and potion belt. Missing evidence leaves a visit blue.

- Compare potion uses and discards, including the uses recorded in each fight. Moving a use from combat to after victory can preserve the [Usage match](#potions) but leave the visit blue.
- Ignore starting totals, elapsed time, turn counts, intermediate HP swings and an unchosen Lasting Candy extra.
- Regular shops compare visit number, purchases, payments and removals, excluding unbought stock.

When Act 2 layouts differ, show remaining partner visits in a separate column aligned at the boss, without rejoining. Golden Compass shares only the Ancient and opening fight. Normal versus Spoils shares up to five floors from the Ancient, stopping at the first mismatch or missing incoming path.
