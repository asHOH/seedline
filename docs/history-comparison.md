# Run history comparison

Comparison of completed local runs is planned for 0.2.0. Recording began in 0.1.10. A native, read-only [interface prototype](../tests/comparison-prototype/README.md) is available for layout review.

## Eligibility

Require:

- Matching seed, character, game build (version + commit) and custom modifiers, including their settings.
- The same Ascension group (A0, A1–6 or A7–10).
- Seedline participation in both runs.

Both runs must use that build throughout. Played `environments` are authoritative. Main-menu abandonment on another build adds no played environment.

Standard and Dread may differ, as may Seedline versions. Exclude multiplayer, Daily and Blitz until Seedline participates.

## Display content

- Fold shared seed, character, game version (without commit) and custom modifiers into the header. Show act headings once. Prefer vanilla icons for character, Ascension, floor and duration.
- Show the same date, result, duration and available run details in each selector and its dropdown. Color Victory green and other run results red in the selector and dropdown. Show an outlined ascension number inside the flame, including on every dropdown row. Omit floor reached on victories. Write NoSL for zero reloads and SL followed by the count otherwise. Disable and gray out the run selected on the opposite side; keep swap available. Use gold hover outlines on the left and blue on the right. Match dropdown styling and icon size to the selector. Do not show a selector tooltip or a Winged Boots count.
- Put the Ascension number inside the flame without a tooltip. Show exact Ascension and mode once when known and equal, otherwise separately. Hide Seedline versions.
- Center act titles and routes together, keeping columns aligned across acts. Center shared nodes vertically; branch for different positions. Put different outcomes of one `?` closer together on a straight route. Merge matching positions/types, plus Ancient, pre-boss campfire and boss anchors. Keep runs closer than acts. Stop at recorded ends. Identical act routes use one row. Omit floor numbers; show both histories on shared-node hover.
- Golden Compass adds two Act 2 slots immediately before the shared campfire, empty for the other run. Keep that route in its lane across both empty columns. Curve both routes into the campfire over the final column interval, with smooth horizontal tangents at the nodes. When only one run uses Spoils Map, keep non-anchor nodes separate. A10's second Act 3 boss has its own column.
- On inventory hover, outline acquisition nodes in the acquiring run's color (gold for left, blue for right). Use a neutral outline when both acquired the item at the same node. On node hover, highlight where the other run received the same card reward offer by address, regardless of its choice. Check both runs at a shared node and omit addresses already shared there. Show one room box per run at the hovered node. Use a 30% transparent run-tinted background and a thick, muted border. Make the room icon slightly larger than the floor icon. Show encounter and event names, with the turn count on the same text baseline and a static portrait per starting monster. Use the same light gray for encounter, event and Ancient names. Keep starting monsters at a common scale within each room. Use 85% opacity for room images.
- Keep HP/max HP and gold in parallel columns. For combats or stat changes, show entry values, smaller signed changes centered under the numbers without icons, then exit values. When only one column changes, omit the unchanged exit value. Use red for HP losses, green for healing and yellow for gold. Begin Neow after the initial heal. Otherwise show the unchanged totals once. Center current-HP changes, the slash and max-HP changes under the corresponding parts of both totals. Use the same red minus for used potions and removed relics. Show removed cards, including shop removals, as card faces with a dark gray border and a small trash can overlapping the bottom-right corner. Keep each marker with its item when the row wraps. Mark discarded potions like removed cards, with the same frame and corner marker. Between recorded entry and victory belts, show combat uses with a minus and successful in-combat potion grants with a plus. Without phase records, fold only uses supported by a net loss of that potion across the belts. Keep other uses in floor actions. Keep checkpoint contents unchanged and acquired potions in the rewards row.
- Show event and campfire choices before their rewards. Show the chosen campfire action with its full native artwork at its original aspect ratio. Show saved card offers, including rerolls, with up to four card faces per row. Give acquired card, relic and potion rewards a green outline. Mark skipped rewards with a muted gray cross at the bottom right. Center skipped cards at 90% size within their original slots without an outline. Give skipped relics and potions a red outline. Show a potion paid to The Future of Potions as traded rather than discarded. Outline other chosen offers and mark alternatives, including Pael's Wing. Group remaining relic and potion rewards in one row, relics first, using equal frames. Retain native choices absent from the offer records. Rebuild initial shop shelves, show an unused removal service with the round gold token from the merchant, mark successful purchases, omit failed attempts and show Courier restocks in a separate row.
- Freeze routes and everything above; scroll only inventories. Put neutral Relics/Deck headings on one continuous central divider, with colored counts below on either side. Keep items borderless at rest; use rounded highlights during interaction. Use three card columns per run, fixed-size gold/blue swap arrows and the native Back button to the left of the act routes, with its icon and hover behavior. Replace Run History's disabled Share button with a larger green Compare runs button, retaining its artwork and position but removing the arrow. Omit the footer hint.
- Hovering an Act 2 or 3 Ancient relic highlights the other run’s chosen relic from the same act. Preserve each run's relic acquisition order. Align as many identical relics as possible, then pair remaining choices by reward-offer address. Align cards by reward-offer address, keeping identical cards stacked even when correspondences conflict. Shop matches by address require the same stock position. Unknown provenance cannot establish an address match. Mark unmatched relic slots with round dots and card slots with left-aligned long dashes. Keep the player gap wider than card-column gaps, with a thin divider.
- On each run's route, show the borderless Winged Boots icon midway along the incoming edge of each recorded destination floor. Use a single borderless Boots icon when both runs used it on an edge whose starting and ending nodes are shared. Do not infer uses missing from the record.
- Show each visited floor's time from entry to the next entry, or to the recorded run duration on the last floor. Omit timings with missing boundaries.
- Place combat duration on the entry checkpoint row and the remaining time on the victory row. The latter includes rewards and choosing the next map node. Display millisecond timings to tenths of a second. Preserve recorded tenths in older histories and whole seconds when finer timing is unknown.
- Center the HP history disclosure between the two hearts. Show one row for each turn with recorded HP changes, including healing-only turns. Keep turn numbers neutral, losses red and gains green, in observation order. Older histories show the known loss per turn. If healing is known only at room level, show the room healing amount without assigning it to a turn. Hide the disclosure when there is no history to show. Keep it transparent on hover.
- Hide event pages with no alternative. Keep event options in their displayed order. Align option titles beside a check for chosen, a muted gray cross for skipped or a bullet for unresolved. Separate consecutive choice groups with a faint line, except on Slippery Bridge and Endless Conveyor. Show their offers in sequence without Hold On or Leave rows. For older histories, use recorded menus or known fixed choices; do not infer conditional options.
- Show each run's total reload count and the recorded counts by floor and checkpoint. Leave unlocated reloads in the total.
- Align native potion slots to the right of gold on the corresponding HP/gold total row, above or below the signed changes. Omit the Entry, Victory and Ancient checkpoint labels. Preserve capacity, empty slots and potion order. Leave unrecorded checkpoint belts unknown.
- If main-menu abandonment leaves an entry checkpoint beyond the recorded route, show its belt as the last checkpoint without marking the destination visited. If no room was visited, show it above that run's inventory.
- Preserve differences in upgrades, enchantments and other gameplay-relevant saved card properties.
- Omit final HP, gold and potions, and card/relic category counts. These omissions affect display only. Preserve saved data and room details.

## Diagnostics

Diagnostics are best-effort, with missing data distinct from agreement.

Eligibility does not expand the [gameplay alignment scope](../design/DESIGN.md#scope). Difficulty and Seedline-rule differences can explain different outcomes.

## Recording contract

See [Run history recording](history-recording.md) for the storage contract, V1 JSON schema and source capture hooks.
