# Run history comparison

Planned comparison of completed local runs. Prepare comparison records for 0.1.10 before designing the layout.

## Eligibility

Require:

- Matching seed, character, game version and custom modifiers, including their settings.
- The same Ascension group (A0, A1–6 or A7–10).
- Seedline participation in both runs.

Both runs must use the matching game version throughout, including after resuming.

Standard and Dread may differ, as may Seedline versions. Exclude multiplayer, Daily and Blitz until Seedline participates.

## Display content

- Show shared seed, character, game version, custom modifiers and act headings once.
- Show each run's date, result (victory, death or abandonment), floor reached and duration separately, including death cause where applicable.
- Show exact Ascension, mode and Seedline version once when known and equal, otherwise separately.
- Show each run's route, deck and relics separately, with its total card and relic counts.
- Preserve differences in upgrades, enchantments and other gameplay-relevant saved card properties.
- Omit final HP, gold and potions, and card/relic category counts. These omissions affect display only. Preserve saved data and room details.

## Diagnostics

Diagnostics are best-effort, with missing data distinct from agreement.

Eligibility does not expand the [gameplay alignment scope](DESIGN.md#scope). Difficulty and Seedline-rule differences can explain different outcomes.

## Planned 0.1.10 records

Add versioned comparison metadata to existing checkpoints and histories. Reuse vanilla setup, outcomes, inventories and room history, existing run IDs, reload counts and Seedline addresses.

Record version/mod provenance, completeness and all-act coordinates when history entries are created. Keep self-contained snapshots with source/location, addresses, displayed properties, selections and outcomes, including bundles, rerolls, restocks and shop prices. Capture payment before acquisition effects.

Observe available results without advancing RNG. Restore checkpoint records, discarding later observations. Persist resume provenance to both live state and the snapshot rewritten by the reload counter. Missing provenance cannot establish whole-run version agreement.

Keep tracing in logging. Validate serialization, gameplay preservation and lifecycle behavior, then re-measure output. See the [size study](../tests/comparison-save-size/README.md).
