# Run history recording

Record observations for [run comparison](comparison-rules.md) in independently versioned `seedline_comparison` (histories) and `seedline.comparison` (checkpoints) without modifying vanilla fields. Compact only Seedline histories, not global serialization.

Personal `.run` files store `seedline_comparison` as the object below or as `br1:<UTF-8 byte count>:<base64url of Brotli-compressed JSON>` (8 MiB expanded limit). Shared runs, comparison reports and promoted fixtures keep the object. A damaged optional record leaves the native history readable.

## V1 JSON contract

```text
Comparison = {
  schema_version: 1, complete: boolean,
  run_id?: uuid, reloads?: uint,
  floor_entries?: [floor: uint, checkpoint_id: uuid][],
  floor_victories?: [floor: uint, checkpoint_id: uuid][], history_revision?: uuid,
  replay_source?: {run_id: uuid, floor: uint, victory?: true, reloads: uint, seconds: uint,
                   wongo: int, kills: int, history?: HistoryId, history_revision?: uuid},
  replay_prefix?: {run_id: uuid, start_time: int, import?: string, history_revision?: uuid,
                   floor_entries?: [floor: uint, checkpoint_id: uuid][],
                   floor_victories?: [floor: uint, checkpoint_id: uuid][]}[],
  trace_path?: [attempt: uuid, through_sequence: uint, expected_records?: uint][],
  environments: Environment[], map_coords: ([int,int]|null)[][],
  winged_boots_floors?: uint[],
  floor_times?: FloorTime[], floor_times_ms?: FloorTime[], elapsed_ms?: int,
  potion_belts?: ([floor: uint, checkpoint: Checkpoint]|[floor: uint, checkpoint: Checkpoint, slots: (string|null)[]])[],
  potion_drops?: [at: [uint,uint,uint], ordinal: uint|null, dropped: boolean][],
  sequence_steps?: [floor: uint, address: string, before: uint, after: uint, action: string, detail: string][],
  potion_cards?: { [sequence_step_index: string]: {id: string, definition?: string, chosen?: true}[] },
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
FloorTime = int | [entry: int, victory: int] | null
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
  original?: Card|Relic, original_entry?: string,
  in_combat?: true, lasting_candy?: true
}
Option = {option_id:string, relic?:Relic}
Action = {
  order:uint, items:uint[],
  result:"success"|"skipped"|"failed"|"bought"|"combat_reward",
  alternative?:string, paid?:uint
}
```

Omit absent `?` fields. Preserve empty arrays unless specified otherwise. Use `null` only where shown, zero-based indices (`uint` ≥ 0), vanilla IDs and saved properties. Offer cards omit `floor_added_to_deck`. Offer snapshots omit occurrence metadata even on relic-held cards. `entry` holds the address.

When a generated card ID has multiple definitions, offer and inventory snapshots can store the observed `definition` as a string without changing the playable card.

## Recording invariants

### Choosing persistent evidence

Record a decision if it affects a later room or another offer in the same event and visible history cannot show what advanced or stayed fixed. Reuse existing offer entries, actions or rows. Keep candidate pools, raw rolls, previews, combat-only counters and derived explanations in diagnostics. Missing evidence is unknown. Never reconstruct it from the seed or an assumed position.

Append `sequence_steps` in execution order on a known one-based floor. Record the canonical counter address and zero-based positions even when unchanged. These observations never drive gameplay. Omit empty `sequence_steps`, `event_rejections` and `potion_drops`.

| Counter | Action | Detail |
|---|---|---|
| Potion effect by type | `use`, `discard-or-trade`, `skip`, `blocked` | `advanced` or `exempt` (one Cauldron exemption spent) |
| Cauldron exemption granted or consumed | `grant` or `expire` | Potion type. Expiry can retire several exemptions at once. |
| Endless Conveyor dish selection | `accept` or `reject` | Candidate dish ID. Fixed dishes do not roll. |

`potion_cards` keys each batch by the decimal zero-based index of its `use` row in `sequence_steps`. Preserve generation order across draws, including duplicates, declined cards and any definitions. Mark only the picker's returned card `chosen: true`. Skips, automatic grants and unrecorded selections leave all cards unmarked.

`event_rejections` records failed ordinary-event attempts by act and act-local selection ordinal. A failed condition takes no candidate. After a pass, `candidate` identifies the event rejected at `next_position - 1` or is `null` if none remained.

`potion_drops` records combat checks in order, including event subrooms. Rolled checks consume a zero-based run-wide ordinal even on a miss. Forced drops store `null` and `true`. Offer items identify the potion. Collection does not affect the check.

### Provenance and checkpoints

Each snapshot appends its attempt's cutoff to a copy of the inherited `trace_path`, one cutoff per attempt ID. Include gameplay decisions whose numeric `sequence` is at or below that attempt's cutoff. Reload-count rewrites preserve the path. Legacy data without cutoffs omits it.

`expected_records` counts distinct sequence numbers for that attempt through the cutoff, including lifecycle events. Older cutoffs and snapshots after recorder failure omit the count. Trace retention is independent of `complete`.

- **Coverage.** `complete` requires recording and played-build provenance from creation. Only histories add `run_id` and `reloads` here. Record the initial environment and each change (`A→B→A`) with load count `reload`, next offer index `from` and `mods` sorted by ID excluding Seedline.
- **Route & Boots.** Record `CurrentMapCoord` (`[col,row]` or `null`) at `AppendToMapPointHistory`. List Winged Boots destinations once in ascending floor order, only for travel that spends a charge.
- **Checkpoints.** At `SaveRun`, `entry` uses the upcoming one-based floor. `victory` (including event combat) and `ancient` use the visited floor. Resuming discards later observations without adding rows or time.
- **[Local floor archive](implementation.md#local-floor-archive).** Carry separate entry and combat victory IDs in increasing floor order, allowing gaps. A new save of the same kind on the same floor replaces that reference. History includes only visited floors, so abandoning from the menu can omit the saved destination. Each new history with either kind gets a fresh `history_revision`, even when a different ending replaces the same run. Rereading preserves it.
- **[Floor replay](implementation.md#floor-replay).** Keep the route, clocks and observations through the chosen checkpoint, except retry clues. Start a fresh trace and archive with only that checkpoint. In checkpoints and history, `replay_source` records the immediate parent's run ID, selected floor and starting counts for reloads, run seconds, earned Wongo points and Test Subject kills. A victory start also sets `victory` to true. Only replays started from a completed history include its locator and revision.
- **Earlier rooms.** Checkpoints alone retain `replay_prefix`, grouping earlier entry and victory IDs by the run that recorded them. Each fork retains existing local groups and adds the source's own IDs strictly before the selected floor. For an [import](implementation.md#shared-runs), start with only the IDs in that file and record its local filename in `import` alongside its `history_revision`. Older replays can recover earlier rooms from an exact source history revision.
- **Floor times.** Store each floor's entry time, leaving unobserved floors `null`. Only non-event combat replaces a recorded entry with `[entry, victory]`. `floor_times` uses vanilla `run_time` seconds. `floor_times_ms` uses `elapsed_ms`, which includes pauses and freezes at final victory.
- **Run time.** Save and resume `elapsed_ms` at each checkpoint, falling back to vanilla seconds. History uses the final snapshot or the last checkpoint on menu abandonment.
- **Legacy timing.** `floor_times_ds` (`FloorTime[]`) and `run_time_ds` (integer) use tenths of a second. In 0.1.14, millisecond times excluded pauses.
- **Belts & inventories.** Keep repeated checkpoints in save order. Omitted or `null` arrays and edits inherit the previous row. Store every belt slot (ID or `null`) on row 0 and on change. Live belts survive write failure. Deduplicate deck and relic snapshots in `states`, stripping only Seedline occurrence metadata. Each `Edit` replaces the slice between the common prefix and suffix, starting from empty on row 0.
- **Reloads.** Count `SetUpSavedSingleplayer` resumes, including those with no known checkpoint. Starting a floor replay keeps the checkpoint's total and locations without adding a reload. Continuing that replay counts normally.

### Combat and event pages

- **Combat.** At `BeforeCombatStart`, count initial enemies only. Player-side start opens a turn. Enemy-side start adds its loss list. At `CurrentHpChanged`, retain ordered signed `hp_changes` and sum player losses per side by immediate cause (model ID, `[monster ID, executing move ID]` or `null`, never displayed intent). Empty means no losses observed. Keep interrupted turns. Exclude pets, pre-turn setup, post-combat effects and abandonment kills.
- **[Event menus](../src/Seedline/ComparisonMenus.cs).** Record ordinary `SetEventState` pages in display order, including duplicates, forced options and locked indices. Exclude finished or reconstructed pages and Ancient, Wongo and Trader offers. Store the option key alone or paired with a visible model ID (card identity only). Doll Room relics use bare relic IDs. The Future of Potions uses `[potion ID, card type]`. At `EventOption.Chosen`, record the index and native history key even for a skip.

### Offers, actions, and source capture

- **Observation:** Capture generated results before acquisition changes; never regenerate or advance RNG. `at` indexes `[act, map_history, room]` (`null` before map). Reuse offer addresses; fallback `["history", kind, source, n]` counts observations per kind/source run-wide. Preserve [offer grouping](../design/DESIGN.md#reward-offer-addresses), positions, and copies (`bundles` index `items`).
- **Items:** Refresh available items only; freeze resolved items. Store `EventOption.TextKey` and relic snapshots (not localized titles). Pair transforms/trades with pre-mutation snapshots, never vanilla-list indices. Link rerolls to previous offer, Courier restocks to previous offer/item in that slot, and revealed grants to their option.
- **Actions:** Reserve run-wide `order` before effects; split mixed outcomes under the same order. Alternatives use exact `CardRewardAlternative.OptionId` with empty `items`. Last action wins per item; otherwise `state` determines status (closed Fake Merchant leftovers are unclaimed). Failures/dismissal do not close offers; departure closes only the popped room/subroom, preserving parent offers after event combat and unfinished offers at death/abandonment.
- **Relic card pickers.** Record the full menu and the cards acquired. Record an explicit Skip for Hefty Tablet and Lead Paperweight, and a successful empty selection for Sea Glass when confirmed with no cards. Cancellation records neither. Hefty Tablet's Injury remains a separate grant. Older histories may lack the menu or the empty selection.
- **Potion rewards.** Record each native refusal on that reward, including after a full-belt failure. A later pickup or a blocked reward isn’t a refusal.
- **Pael’s Tooth.** Record the upgraded card as a grant from Tooth with its original entry. In older histories, attribute a generic `CardPileCmd.Add` grant to Tooth only when its entry matches a card stored at Pael.
- **Dingy Rug.** Keep the replacement entry with its embedded original entry for [draw and group matching](comparison-rules.md#room-and-reward-numbers).
- **Capture hooks.** Complete represented items once and record distinct resulting rewards separately. Scope direct grants to the source call. Record relic pickups, including Ancient choices, when the relic enters the inventory, before its effect runs. Purchases and trades still use their own completion. Mark in-combat potion grants `in_combat` and Lasting Candy's extra Power `lasting_candy`. Older rewards may identify it only by generation address. List consumed potions in `combat_hp_loss.potion_uses`.

See [save-size measurements](../research/comparison-save-size/README.md) for storage impact.
