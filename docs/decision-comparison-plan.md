# Decision and reward comparison plan

In [run comparison](history-comparison.md), answer **what did we choose differently, and what did the game give us differently?** Keep the route in view so players can trace differences back to rooms.

## Three decision pages

Put three fixed tabs below the route. Start on **Cards**. Each row compares both runs. On two-column pages, the lists share a scrollbar but line up independently.

| Page | Layout |
|---|---|
| **Cards** | One list of card offers, as wide as a column on the other tabs. Align Reroll or Sacrifice just before Skip, outside the card grid. Keep matching cards on one line even if only one run had the extra option. |
| **Potions** | **Usage** on the left for potions used by visit. **Acquisition** on the right for checks, offers, grants, pickups, skips, discards, replacements and capacity changes. |
| **Rooms & Rewards** | **Rest sites** above **Shops** on the left. **Ancients**, **Events**, **Relics** and **Other rewards** in that order on the right. |

Place each comparison once, after pairing by the [category rules](#category-rules). Within each section order by the earlier recorded floor, keeping one-to-one reroll replacements directly below their original offers. An offer or draw can pair across acts. Never split a section between columns to balance their heights.

- Start each **Events** choice with the event name, including exchanges and special merchant options.
- Show a replacement as one decision in **Acquisition**, with the new potions first and a gray **←** before the discarded potions. Keep each potion inspectable. A potion purchase stays on the shop receipt and a trade stays with its event.
- Leave targets and attached results with their actions. Show confirmed Ancient and event outcomes under their choice without repeating the selected item. Keep a matching choice with a changed outcome visible as a result. Sharing a floor alone cannot identify the action that caused a change.
- Put standalone relic claims and grants in **Relics**. Dig stays at the rest site and its relic result goes in **Relics**. Keep gold differences, separate card changes and stolen card recovery in **Other rewards**. Omit headings without visible rows.
- Show incomplete histories and different run ends once in a shared notice visible on every page, even with no rows. Distinguish a page with nothing to compare from one where the filter hid every row.

## Pages and route

1. **Switch views.** Center five icons in one row below the route. The character opens **Inventory**. The cards, flask and chest open **Cards**, **Potions** and **Rooms & Rewards** directly. Keep the funnel last. Underline the active tab. Keep notices below the list. Remember each tab’s scroll position independently. Swapping runs keeps the active tab and reverses the sides. Choosing a different pair resets the page positions. Solo inspection has no tab row. Hovering the heart still previews HP above the current view.
2. **Locate a difference.** Hover a row to highlight just its recorded visits, even on different floors or in different acts. Use the run’s color for a single visit and white for a node shared by both visits. Leave missing visits unlit. Hover a node to highlight its rows on the active page and mark other tabs where that visit has rows under the current filter. Include both visits of a shared node. Never switch tabs or scroll on hover. Clear transient highlights and previews on leaving, scrolling away or changing pages.
3. **Inspect a room.** Keep map hover and right-click pinning available in both views. Hovering a floor number opens just that visit, even on a shared node. Preserve pins when switching pages or views and keep the tabs accessible above pinned rooms. Selecting a node from decisions opens its entry inventories, even for the previously selected floor. Only a repeat click in inventory view returns to the final inventory.
4. **Read across.** Show a floor number on each side and a room icon for cards, rewards and potions. Put the rest site, shop or event icon after its section title. Show each Ancient’s map icon beside the floor on every Ancient choice. Preserve question-mark variants for resolved nodes. Use the fight icon for combat within an event and the event icon for the event’s own picker. Color an extra opportunity’s plus to match its run. Keep floor-wide potion totals at the visit level. Wrap long names and receipts.
5. **Read card menus.** Always show Skip. Use the [choice outlines](history-comparison.md#decisions-and-rewards) for picked cards and selected skips. Use the run’s color for non-card choices, including Skip, and white for shared choice text. Keep card names white or green for upgrades. Dim unchosen options. Check the right edge for a fully matching choice on equivalent menus. For unequal offers, stack only changed options, gold above blue, with shared options centered between them. Match by saved state and count, preserving upgrades, bundles and special alternatives. Keep extra and unresolved offers distinct from skips.
6. **Scan the other sections.** Use gold and blue for each run’s actions and outcomes, including potion verbs. Align a short action before each run’s potion icons. Use a gray trash can for confirmed card removals and potion discards in place of the minus sign or discard verb. Mute the item icon and card name, keeping the price in its usual color. Mute the dash for an absent action and **No drop** for a missed check. Align [comparison symbols](history-comparison.md#decisions-and-rewards) at the right edge of every row, including stacked card menus. Explain each symbol on hover without losing the map highlight.
7. **Filter all pages.** Show matching decisions by default. **Differences only** hides just the checkmarked rows. Changing the filter resets all three pages to the top without moving sections between columns. Keep the setting when swapping runs. Keep differing results visible even when the action matches. While filtering, split the funnel and active decision underline evenly between the two run colors. Disable the filter in inventory without clearing the setting.

## What counts as one decision

One decision resolves an independent opportunity, including any targets needed to carry out the action.

- Collecting gold, taking a relic and picking a card on one reward screen are three decisions. Two independent card offers are two decisions. A bundle or a multi-pick from one menu is one selection.
- Smith → Bash is one decision. Rest followed by a Dream Catcher card pick is two. Dig and its random relic are one decision and one result.
- Backing out, failing to acquire something and reopening a menu add no decisions. Use the final resolution of each offer. Reroll resolves the original and opens a new offer.
- Each purchase includes any required target. Summarize the shop by its receipt and competing potion pickups by what the player kept. Neither summary adds a decision.

## How to compare

Pair opportunities **before** looking at choices. Require a unique counterpart on both sides. Swapping runs must reverse the same pairs. Matching picks, item names or nearby floors alone cannot establish a pair.

Compare three things independently.

| Question | Rule |
|---|---|
| What was offered? | Compare options, quantities, meaningful item state, bundle boundaries, alternatives, known pick limits, locks and prices. Ignore presentation order and interchangeable copies. |
| What did the player choose? | Compare action and targets. Call a match partial only when a specific part agrees, such as Smith on different cards or an overlapping purchase list. Picking two different single cards is a disagreement. |
| What happened? | Compare the resulting items, changes and costs. Preserve order when it affects options or results. Automatic effects have no player choice to grade. |

Show different selections from unequal menus alongside the changed offer. Only call them a disagreement on equal terms when the options were equivalent. Unknown options do not erase an observed action.

**Unpaired** means an opportunity has no counterpart. **Unknown** means evidence is missing or ambiguous. **Unclaimed** means a closed offer was left untaken. An interrupted choice is unresolved. Label a skip or block only with supporting evidence. A known difference can have an unknown cause.

## Category rules

### Choices and targets

| Unit | Pair by | Show in the list | Agreement |
|---|---|---|---|
| Permanent card offer, including event, relic and boss pickers | Unique [whole offer address](../design/DESIGN.md#reward-offer-addresses) across the run. Include extra cards in their parent menu. | All pairs, including shared picks and skips. Show unpaired offers only through the earlier run end. | Ignore Sacrifice and Reroll when comparing offers. On equivalent menus, match the selected cards with counts, bundles or final alternative. Sacrifice and Reroll each match Skip only when the skipping player held neither relic. Choosing different versions of one card or overlapping sets of cards is a partial match. |
| Reroll on a card offer | Compare the action on the old group. Pair the replacement by its own address, even against an ordinary later offer. | Connect visible pairs with a curved arrow and center the rerolling run’s floor and room icon across the pair. Where the links branch or converge, mark each replacement with its run’s arrow instead. Keep separate comparison marks and hover targets. | Two rerolls agree even if the replacements differ. Skipping a replacement is still a skip with Driftwood. |
| Rest-site action and required target | [Campfires within the act](#campfires). | Paired actions and targets, plus any different results. | Rest equals Rest. Smith on different cards is partial. Smith vs Rest differs. |
| Ancient choice, including Neow | Same act and Ancient. Different Ancients provide context only. | Choices, including matching picks, and changed options, costs or results. | Same option and chosen targets. Different targets for the same option are a partial match. Random and blanket card changes are results. Two different options can grant the same relic. |
| Event fork and required targets | Same event and corresponding prompt on the same branch. Pair repeated prompts by step within the branch. | Choices and changed visible terms. Collapse forced pages. Give each decision at a looping event its own row, including extra steps after one side leaves. | Same option and targets. A shared operation with different targets is partial. Entering combat is separate from its rewards. |
| Exchange or special merchant choice | Same event. Compare Relic Trader deals, The Future of Potions trades or Wongos options. | Deals and changed payments, returns or branches. Separate Fake Merchant purchases from fighting and claiming stock. | Compare both sides of the deal. One shared side is partial. A blind purchase can agree and yield different rewards. |
| Shop purchase or removal, grouped by visit | Run-wide regular shop number, including shops behind question marks. Compare stock by slot and service. Follow Courier restocks from the same parent purchase and slot. | Successful purchases, removals and prices paid. Flag changed stock once per visit. Show [entry discounts](history-comparison.md#decisions-and-rewards) once by relic. | Same items, counts and targets despite harmless reordering, Egg upgrades, Fresnel Lens or discounts. Shared purchases or different removal targets give a partial receipt. Ignore the removal fee when comparing stock and receipts. Show it when removals differ. |
| Upgrade, removal, enchantment, copy, sacrifice or transformation | Attach chosen targets to the parent action. Pair independent follow-up menus separately. | Changed targets or results. | Compare targets before the change. Compare original → result mappings separately. Random targets are results. |

### Campfires

Pair visits within each act, preserving route order.

1. Reserve the pre-boss campfire for its counterpart. Keep it separate from optional fires even if only one run reached it.
2. Pair shared campfires and fires in the same [aligned route column](history-comparison.md#route-correspondence) on different paths.
3. Between those pairs, match remaining optional fires in visit order, even on different floors. Leave surplus visits unpaired. Never carry them into the next act.
4. Within a visit, compare successive actions in order. Keep additional actions at that fire. A target or Dig result highlighted elsewhere on the route does not change these pairs.

| Left | Right | Expected comparison |
|---|---|---|
| Floor 6, Rest +12 HP | Floor 8, Rest +24 HP | Pair the only optional fires. Rest matches unless a healing relic helped only one player. |
| Floor 6, Smith Bash | Floor 8, Smith Strike | Partial. Both chose Smith. |
| Optional fires on 9 and 12 | Optional fires on 6, 9, 11 and 13 | Pair 9 ↔ 9 and 12 ↔ 11. Floors 6 and 13 are unpaired. |
| Optional fire on 8, pre-boss fire on 16 | Pre-boss fire on 16 only | Only 16 ↔ 16 pairs. |

Compare Smith and Cook by action and selected card. If the floor records several possible targets, retain the action and leave the target unknown. Compare Lift, Dig, Hatch and other untargeted actions by action alone. Compare [Rest bonuses](history-comparison.md#decisions-and-rewards) and other effects as results.

### Claims and results

Include matching claims, relic gains, uses and discards. Omit forced steps, other matching automatic results and empty activity. For [shared sequences](../design/DESIGN.md#generation-sharing), pair results by unique entry within the same sequence, across rooms and acts. A chest and an elite can supply the same relic draw. Compare its collection once, without also comparing the two chest contents or the two elite rewards. The rooms themselves still pair by the route rules. Keep independent decisions, such as a shop purchase or transformation target, with their own source.

| Unit | Pair by | Show in the list | Agreement |
|---|---|---|---|
| Relic draw | Original pool, rarity and entry number, including chest rewards and direct grants. Fixed rewards stay with their source. | Show each recorded gain once with its known source, including shared grants and room-only pickups. | Compare relic state and collection separately. An automatic grant can match a claimed reward without grading a choice. |
| Gold | Run-wide random reward number within normal fights or elites. Chest gold by chest number, fixed amounts by source. | Different amounts, different collection or unknown claims. | Compare base amount separately from collection and net gold. Chest gold is automatic. |
| Quest card | Same specific source. | Claims and changed cards. | Compare the card and claim separately. |
| Thieving Hopper | Pair the theft with its recovery in each run, outside ordinary pickers. | Different changes to the stolen cards, unclaimed returns or losses. | Compare what changed from theft to recovery. Returning two different cards unchanged agrees, as does upgrading both. If only one gains an upgrade, show both before and after states even when both finish upgraded. Escape creates no return offer. |
| Potion drop and offer | Pair rolled checks by check number and forced drops by source. Compare the potions themselves by draw across sources. | Hit vs miss or different potion at the same draw. | A miss has no pickup choice. A matching draw later does not cancel a drop difference. |
| Free potion pickups and replacements | One corresponding reward phase with known boundaries and equivalent offers. | What each player kept or gave up. | Compare changes from each starting belt. See [potion retention](#potion-retention). |
| Potion use or trade | Corresponding visit for uses, same event prompt for trades. | Recorded expenditure. Keep uses separate from pickups. | Compare types, counts and recorded use order across the visit, ignoring combat timing. Count event payments once, including Ranwid and Stone of All Time. |
| Grants, random effects, delayed rewards and quest completion | Shared draws including permanent transformations and direct additions by entry, otherwise by identifiable source and effect. | Changed items, amounts or effects. | Compare results only. A later independent picker follows its own rule. |

### Potion retention

Compare the victory belt with the next entry belt. Outside combat, use entry to next entry only when the relevant changes can be isolated. Pair each interval once by fight or event. When the same draw is the only potion reward in two different phases, compare whether each run kept it and which carried potions it replaced. Exclude unrelated belt changes and unconfirmed losses.

- Take A → discard A → keep B equals skip A → keep B in the same phase if A had no intervening use, trade, cost or distinct effect on later opportunities. Ignore unrelated potions carried through unchanged.
- Carrying A into another fight remains visible even if both players eventually keep B.
- At a shop, link discards to purchases as a group when the belt started full, no potion was used and the purchases exactly refill the discarded slots. Compare contents without guessing individual pairings. If a missing belt or incomplete receipt prevents confirmation, show **Unknown**. Keep purchases and prices on the shop receipt.
- Account for uses before matching carried copies. Drinking a Blood Potion and replacing it with another still counts as a pickup. Keep direct grants such as Entropic Brew refills separate from reward pickups.
- Count copies and capacity changes. Ignore slot placement in this list. The room view keeps the slot order for cases such as [The Future of Potions](../design/DESIGN.md#the-future-of-potions-card-type-assignment).
- In a complete run, link a pickup to its use or manual discard when both are listed and the records identify a single copy throughout. This includes a potion granted and used in one fight and a recorded use in a losing final fight. A same-type replacement needs evidence of order, such as no remaining copy at victory before the reward or a single forced exchange on a full belt. Keep the two sides of a replacement independent. Hover highlights both visible endpoints and names both floors even when the filter hides one. Leave map highlights on the hovered comparison.
- Label skips, blocked pickups and discards only when the record identifies them. A failed pickup alone cannot establish why it failed. Keep event payments out of ordinary discards.

## Implementation and checks

The [prototype](history-comparison.md#decisions-and-rewards) covers the checked items below. Remaining work includes covering more event targets, trades and delayed effects.

- [x] Reuse the existing comparison rows. Assign potion rows to columns by what was compared, before translating action labels. Verify a replacement stays together in both run orders. Leave pairing, recording and live-map agreement unchanged.
- [x] In the [three-act split](../tests/inspection-histories/routes/), verify all 85 rows appear exactly once. Expect 14 matches among 26 card offers, 4 among 23 potion rows and 17 among 36 room and reward rows. **Differences only** hides just the matches. Check that rows stay in their original tabs, columns and order when filtering and clearing the filter. With the older run on the left, floor 14 pairs with 14 for potion use, 19 for the drop check and 21 for keeping or skipping Stable Serum. The Blood Potion pickup on floors 27 and 38 partially matches because only the second run discarded an Attack Potion. The extra Duplication Potion on floor 35 gets its own row outside the last band.
- [x] Check English and Simplified Chinese with one and two rooms pinned before opening decisions. Visit all tabs, preview HP, return from entry inventory, swap from Potions and switch to solo. Check scroll restoration on overflowing pages, tab highlights after filtering, empty pages and notices for incomplete or unequal runs.
- [x] Build pairs from [existing histories](history-recording.md). Reuse [reward correspondence](../src/Seedline/RewardCorrespondence.cs) for links. Compare menu contents separately because the existing ordered card check omits alternatives. Require two actual pickers to compare selections. A grant alone only establishes the item.
- [x] Test both run orders, the campfire cases above, missing or ambiguous records, unfinished offers, unequal route lengths and potion replacements. Never infer menus from chosen actions or affordability from purchases.
- [x] Check the [branch pair](../tests/inspection-histories/branch/) with the older run on the left. Act 1 has the unequal optional visits above. Both rest on floor 9. Compare Rest vs Smith on 12 ↔ 11 and Smith vs Rest at the pre-boss fire on 16 ↔ 16.
- [x] In the same runs, excluding Hopper returns, 23 vs 21 card menus yield 21 pairs. Two have different upgrades. Of 19 equivalent menus, six have different selections. Floors 5 ↔ 7 differ on Headbutt vs Evil Eye. Floors 13 ↔ 15 agree on Impervious despite reordered cards.
- [x] Check [Natural Drift](../tests/comparison-fixtures/natural-drift/histories/) for a reroll on floor 19 and a shared skip on floors 19 ↔ 23. Check [Endless Conveyor](../tests/comparison-fixtures/conveyor/histories/) for one differing fork followed by five additional dishes on one side.
- [x] Verify tab switching, independent scrolling, row highlights, pins, inventory selection, HP preview and swapping with the [comparison fixtures](../tests/comparison-fixtures/README.md). Check the branch pair in English and Simplified Chinese and scroll through Natural Drift.
- [x] Check compact labels, room icons and wrapped details in both languages. Compare the room shown on a card row against the recorded offer, including an event with a fight. Leave route matching and live-map agreement unchanged.
- [x] Check Book of Five Rings on 7 ↔ 10 and Anchor on 10 ↔ 12. Leaving one unclaimed should produce just one row. Test grants across sources and a potion drawn on different drop checks.
- [x] Check the unchanged Flash of Steel returns on floor 19, different stolen cards and equal and unequal upgrades. Read the deck after recovery because the offer and acquisition record can precede an upgrade. Leave indistinguishable copies with conflicting states unknown.
- [x] Check all 23 card rows in both run orders, including 13 agreements, the reordered Impervious pick, skips and changed upgrades. Verify potion room icons, scrolling and route highlights in English and Simplified Chinese.
- [x] In the [three-act split](../tests/inspection-histories/routes/), hover the shared offer on floors 35 ↔ 27 to highlight fights in Acts 3 and 2.
- [x] On floors 19 ↔ 11, show Second Wind, Thunderclap and Skip once between the two versions of Burning Pact. Preview each version from its name or deck icon without losing the room highlights. Keep one-sided rerolls with their run in Natural Drift.

Keep individual combat plays, minigame clicks and detailed potion effects out of this overview. Leave agreement percentages, category filters and new recording fields to the [roadmap](../PLAN.md).
