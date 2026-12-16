# Run history recording

[Comparison](history-comparison.md) adds independently versioned `seedline_comparison` (histories) and `seedline.comparison` (checkpoints) without modifying vanilla fields. Compact only Seedline histories, not global serialization.

## V1 JSON contract

```text
Comparison = {
  schema_version: 1, complete: boolean,
  run_id?: uuid, reloads?: uint,
  trace_path?: [attempt: uuid, through_sequence: uint, expected_records?: uint][],
  environments: Environment[], map_coords: ([int,int]|null)[][],
  winged_boots_floors?: uint[],
  floor_times?: (int|[int,int]|null)[],
  floor_times_ms?: (int|[int,int]|null)[],
  elapsed_ms?: int,
  potion_belts?: ([floor: uint, checkpoint: Checkpoint]|[floor: uint, checkpoint: Checkpoint, slots: (string|null)[]])[],
  potion_drops?: [at: [uint,uint,uint], ordinal: uint|null, dropped: boolean][],
  sequence_steps?: [floor: uint, address: string, before: uint, after: uint, action: string, detail: string][],
  event_rejections?: [act: uint, ordinal: uint, condition: string, passed: boolean, candidate: string|null, next_position: uint][],
  inventories?: {states: (Card|Relic)[], rows: InventoryRow[]},
  combat_hp_loss?: {at: [uint,uint,uint], initial_count?: uint, turns: Turn[], hp_changes?: int[][], potion_uses?: string[]}[],
  event_menus?: {at: [uint,uint,uint], options: (string|[string,string])[], chosen?: uint, history_key?: string, locked?: uint[]}[],
  reload_locations?: [floor: uint, checkpoint: Checkpoint, count: uint][],
  offers: Offer[]
}
Environment = {
  reload: uint, from: uint, game_build: string, seedline_version: string,
  mods: {id:string, version:string|null}[]
}
Checkpoint = "entry"|"victory"|"ancient"
InventoryRow = [floor, Checkpoint] | [floor, Checkpoint, deck: Edit] | [floor, Checkpoint, deck: Edit|null, relics: Edit]
Edit = [start: uint, remove_count: uint, ...inserted_state_indices: uint[]]
Turn = [player: Loss[]]|[player: Loss[], enemy: Loss[]]
Loss = [cause: string|[monster ID, move ID]|null, hp: positive integer]
Location = [uint,uint,uint]|null
Offer = {
  kind: "reward"|"shop"|"shop_removal"|"fake_merchant"|"ancient"|"grant"|"transform"|"trade",
  at: Location, source: string, address: string,
  state: "unresolved"|"closed"|"rerolled",
  items: Item[], actions: Action[],
  bundles?: uint[][], alternatives?: string[],
  parent?: {offer:uint, item?:uint}
}
Item = {
  type: "card"|"relic"|"potion"|"gold"|"option"|"removal",
  value: Card|Relic|Potion|uint|Option|null,
  entry?: string, slot?: uint, initial_price?: uint,
  original?: Card|Relic, original_entry?: string, in_combat?: true
}
Option = {option_id:string, relic?:Relic}
Action = {
  order:uint, items:uint[],
  result:"success"|"skipped"|"failed"|"bought"|"combat_reward",
  alternative?:string, paid?:uint
}
```

Omit absent `?` fields; preserve empty arrays; `null` only where shown; 0-based indices (`uint` ≥ 0); vanilla IDs and saved properties. Offer cards omit `floor_added_to_deck`. Offer snapshots omit occurrence metadata, including on cards held by relics (`entry` holds the address).

For generated cards whose IDs can refer to different definitions, a compatibility bridge can add an optional `definition` string to a comparison card snapshot. It preserves the card as seen at that offer or inventory checkpoint. It never changes the playable card or the game's own history fields.

## Recording invariants

### Choosing persistent evidence

Keep a decision in history when it affects a later opportunity across rooms or a later offer in the same event, and visible history cannot establish what advanced or stayed fixed. Prefer an existing offer entry, action or dedicated row over duplicating it. Keep candidate pools, raw rolls, previews, combat-only counters and derived explanations in diagnostics. Never regenerate missing evidence from an assumed starting position.

For `sequence_steps`, append in execution order on a known one-based floor. Omit the field if no steps were recorded. Store the canonical counter address and zero-based positions, including an unchanged position when protected. These rows describe observations only and never drive gameplay.

| Counter | Action | Detail |
|---|---|---|
| Potion effect by type | `use`, `discard-or-trade`, `skip`, `blocked` | `advanced` or `exempt` (one Cauldron exemption spent) |
| Cauldron exemption granted or consumed | `grant` or `expire` | Potion type. Expiry can retire several exemptions at once. |
| Endless Conveyor dish selection | `accept` or `reject` | Candidate dish ID. Fixed dishes do not roll. |

For ordinary events, `event_rejections` retains only unsuccessful attempts by act and act-local selection ordinal. A failed condition takes no candidate. After a passed condition, a named candidate was rejected at `next_position - 1`, while null indicates no candidate remained. Omit this array when no rejection was observed.

### Provenance and checkpoints

Each snapshot appends one cutoff to its own copy of `trace_path`. It keeps prior cutoffs inherited on resume. Each attempt ID occurs once. Compare the trace's decimal string `sequence` numerically with that attempt's cutoff. Gameplay decisions through the cutoff belong to the saved path. Later decisions from the same attempt do not. A reload-count rewrite keeps the saved path unchanged. Omit the field for legacy data with no cutoffs.

`expected_records` counts records scoped to that attempt through the same cutoff, including lifecycle events. Count distinct sequence numbers for that attempt. Other attempts can interleave in the session. Older cutoffs and snapshots taken after a recorder failure omit the count. Trace retention is independent of the history's `complete` flag.

Omit `potion_drops` when no checks are recorded. Each combat potion check appends a `potion_drops` row in check order. The location identifies the act, map point and room, including event subrooms. A rolled check stores its zero-based run-wide ordinal even on a miss. A forced drop stores `null` and `true`. The result describes the check, regardless of collection. Potion identities remain in offer items. Missing evidence is unknown, including in older saves resumed mid-run.

- **Coverage:** `complete` requires recording and played-build provenance from creation (never backfilled). Histories carry `run_id`/`reloads`; checkpoints already own both. Record initial environment and adjacent changes (`A→B→A`), with `reload` = load count, `from` = next offer index, and `mods` sorted by ID excluding Seedline.
- **Route & Boots:** Record `CurrentMapCoord` (`[col,row]` or `null`) at `AppendToMapPointHistory`. Record Winged Boots destination floors once, ascending, only when charges are spent traveling.
- **Checkpoints:** At `SaveRun(AbstractRoom?)`, `entry` uses the upcoming 1-based floor; `victory` (including event combat) and `ancient` use the visited floor. Resuming discards later observations without adding rows or time.
- **Time:** Store entry or `[entry, victory]` per floor (`floor_times` in checkpoint `run_time` seconds; `floor_times_ms` in pause-inclusive elapsed ms frozen at final victory; unobserved earlier floors `null`). Save/resume `elapsed_ms` at every checkpoint (fallback: vanilla seconds); history uses the final snapshot or last checkpoint on menu abandonment.
- **Belts & inventories:** Keep repeated boundaries in save order (missing = unknown; live belts survive write failure). Belts store ordered slot IDs/`null` (length = capacity) on row 0 and on change. Inventories deduplicate serialized deck/relic snapshots in `states` (stripping only Seedline occurrence metadata) and store middle-slice `Edit`s excluding common prefix/suffix (row 0 edits from empty); omitted/`null` arrays or edits inherit from the previous row.
- **Reloads:** Count `SetUpSavedSingleplayer` resumes only (never reads, abandonment, or reconstruction); unlocated resumes still increment total.
- **History versions:** Base 0.1.10; Boots 0.1.12; times/belts/reloads/turns/menus 0.1.13; pause-excluded ms 0.1.14 (pause-inclusive later).

### Combat and event pages

- **Combat:** Start at `BeforeCombatStart` (`initial_count` excludes later spawns). Player-side start opens a turn; enemy-side start adds its loss list. At `CurrentHpChanged`, sum actual player decreases per side by immediate cause (`model ID`, `[monster ID, executing move ID]`, or `null`, never displayed intent) plus ordered signed `hp_changes`. Empty = observed none; missing = unknown. Keep interrupted turns; exclude pets, pre-turn setup, post-combat effects, and abandonment kills.
- **Event menus:** Record ordinary `SetEventState` pages in display order (including duplicates, forced options, `locked`), excluding finished/reconstructed pages and Ancient/Wongo/Trader offers. Store option key, or `[option key, visible model ID]` when displaying rolled items/cards/potions/relics (card IDs ignore upgrades/enchantments/copies); see [ComparisonEvents.cs](../src/Seedline/ComparisonEvents.cs) for per-event rules. At `EventOption.Chosen`, store index and native history key even when skipped.

### Offers, actions, and source capture

- **Observation:** Capture generated results before acquisition changes; never regenerate or advance RNG. `at` indexes `[act, map_history, room]` (`null` before map). Reuse offer addresses; fallback `["history", kind, source, n]` counts observations per kind/source run-wide. Preserve [offer grouping](../design/DESIGN.md#reward-offer-addresses), positions, and copies (`bundles` index `items`).
- **Items:** Refresh available items only; freeze resolved items. Store `EventOption.TextKey` and relic snapshots (not localized titles). Pair transforms/trades with pre-mutation snapshots, never vanilla-list indices. Link rerolls to previous offer, Courier restocks to previous offer/item in that slot, and revealed grants to their option.
- **Actions:** Reserve run-wide `order` before effects; split mixed outcomes under the same order. Alternatives use exact `CardRewardAlternative.OptionId` with empty `items`. Last action wins per item; otherwise `state` determines status (closed Fake Merchant leftovers are unclaimed). Failures/dismissal do not close offers; departure closes only the popped room/subroom, preserving parent offers after event combat and unfinished offers at death/abandonment.
- **Relic card pickers.** Record every candidate from Hefty Tablet and Lead Paperweight as one reward per picker. Close the offer on selection or skip and attach the acquisition to the selected item. Hefty Tablet's Injury remains a separate grant. Older histories can identify individual draws without recording the full choice.
- **Dingy Rug.** Keep the replacement entry for draw matching. For display and group checks, read the original entry embedded in the replacement. Do not merge independent Power or extra-Rare draws into the base group.
- **Capture hooks:** Complete represented items once and record distinct resulting rewards separately. Scope direct grants to the source call; mark in-combat potion grants `in_combat` and list consumed potions in `combat_hp_loss.potion_uses`. Source-specific hooks live in `src/Seedline/Comparison*.cs` (`Rewards`, `Chests`, `Shops`, `Events`, `Choices`, `Acquisitions`).

See [save-size measurements](../research/comparison-save-size/README.md) for storage impact.
