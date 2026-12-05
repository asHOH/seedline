# Run history comparison

Comparison of completed local runs is planned for 0.2.0. Version 0.1.10 records the details needed for that feature. A native, read-only [interface prototype](../tests/comparison-prototype/README.md) is available for layout review.

## Eligibility

Require:

- Matching seed, character, game build (version + commit) and custom modifiers, including their settings.
- The same Ascension group (A0, A1–6 or A7–10).
- Seedline participation in both runs.

Both runs must use that build throughout. Played `environments` are authoritative. Main-menu abandonment on another build adds no played environment.

Standard and Dread may differ, as may Seedline versions. Exclude multiplayer, Daily and Blitz until Seedline participates.

## Display content

- Show shared seed, character, game version (without commit), custom modifiers and act headings once. Prefer vanilla icons for character, Ascension, floor and duration.
- Show each run's date, result (victory, death or abandonment), floor reached and duration separately, including death cause where applicable.
- Show exact Ascension, mode and Seedline version once when known and equal, otherwise separately.
- Align route columns across acts. Share nodes when map position and resolved room type match, otherwise branch into A/B rows. Merge pre-boss campfires regardless of position. Never extend a run past its recorded end. Identical act routes use one row. Omit per-node floor numbers and retain both histories on shared-node hover.
- Show separate decks and relics with total counts, borderless except during interaction. Keep spacing compact and provide an icon-only A/B swap button.
- Preserve differences in upgrades, enchantments and other gameplay-relevant saved card properties.
- Omit final HP, gold and potions, and card/relic category counts. These omissions affect display only. Preserve saved data and room details.

## Diagnostics

Diagnostics are best-effort, with missing data distinct from agreement.

Eligibility does not expand the [gameplay alignment scope](../design/DESIGN.md#scope). Difficulty and Seedline-rule differences can explain different outcomes.

## Recording contract

See [Run history recording](history-recording.md) for the 0.1.10 storage contract, V1 JSON schema and source capture hooks.
