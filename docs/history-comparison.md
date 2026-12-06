# Run history comparison

Comparison of completed local runs is planned for 0.2.0. Recording began in 0.1.10. The layout remains to be designed.

## Eligibility

Require:

- Matching seed, character, game build (version + commit) and custom modifiers, including their settings.
- The same Ascension group (A0, A1–6 or A7–10).
- Seedline participation in both runs.

Both runs must use that build throughout. Played `environments` are authoritative. Main-menu abandonment on another build adds no played environment.

Standard and Dread may differ, as may Seedline versions. Exclude multiplayer, Daily and Blitz until Seedline participates.

## Display content

- Show shared seed, character, game version, custom modifiers and act headings once.
- Show each run's date, result (victory, death or abandonment), floor reached and duration separately, including death cause where applicable.
- For the displayed run duration, use the history's `elapsed_ms` when present. Otherwise use vanilla `run_time` in seconds.
- Show exact Ascension, mode and Seedline version once when known and equal, otherwise separately.
- Show each run's route, deck and relics separately, with its total card and relic counts.
- On each run's route, show the Winged Boots icon beside the room icon on each recorded destination floor. Its tooltip reads “Winged Boots used to reach this floor.” Do not infer uses missing from the record.
- Show each visited floor's time from entry to the next entry, or to the recorded run duration on the last floor. Omit timings with missing boundaries.
- Use millisecond times when all boundaries shown for a floor have them. Otherwise use whole seconds for the entire floor so the combat splits sum to the total. The last-floor endpoint is `elapsed_ms` for millisecond timings and `run_time` for whole-second timings.
- On ordinary combat floors with a recorded victory, show “Through victory” and “After victory” separately. “After victory” includes rewards and choosing the next map node.
- For each recorded combat turn, show player HP lost on each side and the amount from each cause. Label unattributed loss “Unknown cause”. Distinguish a side with no loss from a side that never started; leave unrecorded fights unknown.
- For recorded randomized event menus, show the choices offered and mark the chosen one, if known.
- Show each run's total reload count and the recorded counts by floor and checkpoint. Leave unlocated reloads in the total.
- Show the potion belt at each recorded checkpoint, preserving capacity, empty slots and potion order. Leave unrecorded checkpoint belts unknown.
- At each recorded inventory checkpoint, show the ordered permanent deck and relics and their counts, including saved progress and relic counters. Keep copies with different saved properties separately inspectable. Count cards held by a relic only in that relic, not in the deck.
- Leave unrecorded checkpoints unknown. If the inventory timeline is unreadable, omit all checkpoint inventories for that run and keep the final inventory from vanilla history.
- If main-menu abandonment leaves an entry checkpoint beyond the recorded route, show its recorded inventories as the last checkpoint without marking the destination visited.
- Preserve differences in upgrades, enchantments and other gameplay-relevant saved card properties.
- Omit final HP, gold and potions, and card/relic category counts. These omissions affect display only. Preserve saved data and room details.

## Diagnostics

Diagnostics are best-effort, with missing data distinct from agreement.

Eligibility does not expand the [gameplay alignment scope](../design/DESIGN.md#scope). Difficulty and Seedline-rule differences can explain different outcomes.

## Recording contract

See [Run history recording](history-recording.md) for the storage contract, V1 JSON schema and source capture hooks.
