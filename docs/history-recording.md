# Run history recording

[Comparison](history-comparison.md) adds independently versioned `seedline_comparison` (histories) and `seedline.comparison` (checkpoints). Reuse vanilla setup, outcomes, inventories, and rooms without changing existing fields. Compact only Seedline histories, not global serialization. Log detailed traces.

## V1 JSON contract

```text
Comparison = {
  schema_version: 1, complete: boolean,
  run_id?: uuid, reloads?: uint,
  environments: Environment[], map_coords: ([int,int]|null)[][],
  winged_boots_floors?: uint[],
  floor_times?: (int|[int,int]|null)[],
  floor_times_ms?: (int|[int,int]|null)[],
  elapsed_ms?: int,
  potion_belts?: ([floor: uint, checkpoint: Checkpoint]|[floor: uint, checkpoint: Checkpoint, slots: (string|null)[]])[],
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

## Field rules

Omit unobserved or inapplicable `?` fields; all others are required. Preserve empty arrays; use `null` only where shown. Indices and counters start at zero (`uint` ≥ 0, `uuid` = GUID string). Use vanilla IDs and saved properties. Offer cards omit acquisition floor and duplicated occurrence metadata; `entry` retains the address.

### Provenance and checkpoints

- **Coverage:** `complete` requires recording and played-build provenance from run creation; never backfill. Include `run_id` and `reloads` only in histories (checkpoints already own both). Record the initial environment and adjacent changes (retaining `A→B→A`). At activation, `reload` = load count and `from` = next offer index. Sort `mods` by ID, excluding Seedline.
- **Route:** At `AppendToMapPointHistory`, record `CurrentMapCoord` as `[column,row]` or `null` per act/history entry (not per destination). Record Winged Boots destination floors once, ascending, only for charges spent traveling.
- **Checkpoints:** At `SaveRun(AbstractRoom?)`, `entry` uses the upcoming one-based run floor; `victory` (including event combat) and `ancient` use the visited floor. Abandoned histories may end with an unvisited entry. Resuming discards later observations and persists in live state and the rewritten snapshot without adding rows or time.
- **Time:** Per floor, store entry time or `[entry, victory]` for ordinary combat. `floor_times` uses checkpoint `run_time` seconds; `floor_times_ms` uses elapsed milliseconds including pauses, frozen at final victory. Leave unobserved earlier floors `null`. Save `elapsed_ms` at every checkpoint and resume from it (falling back to vanilla seconds). History takes the final snapshot, or last checkpoint on menu abandonment; omit unsampled time.
- **Potion belts:** Keep repeated boundaries in save order (missing rows = unknown); live belts survive write failure. Store ordered slot IDs/`null` (length = capacity) on the first row (even if empty), then only on change; omitted arrays inherit from the preceding row.
- **Inventories:** Preserve serialized deck/relic order, copies, acquisition floors, enchantments, held cards, and progress (not transient effects), stripping only Seedline occurrence metadata. Deduplicate values in `states` and encode each row as middle-slice edits (`Edit`) excluding common prefix/suffix. First row explicitly edits both empty lists; later omitted or `null` edits inherit from the preceding row.
- **Reloads:** Count `SetUpSavedSingleplayer` resumes only (not reads, menu abandonment, or reconstruction). Count known locations separately; unlocated resumes still count toward the total.
- **Version history:** Base comparison began in 0.1.10; Boots floors in 0.1.12; times, belts, reload locations, turn loss, and event menus in 0.1.13; pause-excluded ms in 0.1.14 (pauses included later). Missing observations stay unknown.

### Combat and event pages

- **Combat:** Start each observed combat (including event subrooms) at `BeforeCombatStart` and record `initial_count` (excluding later spawns). Each player-side start opens a turn (including extra turns); enemy-side start adds its loss list. At `CurrentHpChanged`, sum actual player decreases per side by immediate cause in first-seen order without subtracting healing, using model ID, `[monster ID, executing move ID]`, or `null` (never displayed intent); also record signed `hp_changes` in order per turn. Empty lists mean observed without loss/change; missing fights are unknown. Keep interrupted turns; exclude pets, pre-turn setup, post-combat effects, and abandonment kills.
- **Event menus:** Record ordinary `SetEventState` pages in display order, including duplicates, forced options, and `locked` indices. Exclude finished/reconstructed pages and menus represented by Ancient, Wongo, or Trader offers. At `EventOption.Chosen`, store index and native history title key even when the reward is skipped.
- **Displayed option values:** Use option keys alone for Conveyor, Philosophers, Tinker Time, and Trial. Record `[option key, visible model ID]` for displayed items at Ranwid, Stone of All Time, Thermae Nonupeipe, Museum of Torture, and Slippery Bridge (card IDs ignore upgrades, enchantments, and copies). Doll Room reveals use relic IDs. Future of Potions records `[potion ID, card type]` only.

## Offers and actions

- **Addressing and snapshots:** Observe generated results before acquisition changes; never regenerate or advance RNG. `at` indexes `[act, map_history, room]` (`null` before map). Use source model ID or qualified method. Reuse offer addresses; fallback `["history", kind, source, n]` counts observations per kind/source run-wide. Preserve [offer grouping](../design/DESIGN.md#reward-offer-addresses), positions, and copies; `bundles` index `items`.
- **Item lifecycle:** Snapshot each item by type (`gold` = amount, `removal` = card or `null`). Refresh available items only and freeze resolved items. Store `EventOption.TextKey` and available relic snapshots (including Sea Glass character), not localized titles. Pair transforms/trades with original snapshots, never vanilla-list indices. Link rerolls to the previous offer, Courier restocks to the previous offer/item in that slot, and revealed grants to their option.
- **Action lifecycle:** Reserve run-wide `order` before effects. Record completed selections and acquisition failures against offered indices (splitting mixed outcomes under the same order). Alternatives use exact `CardRewardAlternative.OptionId` with empty `items`. Last action wins per item; otherwise `unresolved`/`closed`/`rerolled` determines status (closed Fake Merchant leftovers are unclaimed). Failures and screen dismissal do not close offers; departure closes only the popped room/subroom (including untouched shops), preserving parent offers after event combat and unfinished offers at death/abandonment.

## Source capture invariants

Acquisition hooks complete represented items once; record distinct resulting rewards separately.

| Source | Key invariants |
|---|---|
| Rewards ([ComparisonRewards.cs](../src/Seedline/ComparisonRewards.cs)) | Capture after generation; preserve extra-reward sources and addresses; refresh relic-modified cards; use actual acquisition for Sozu and base skip for gold. |
| Chests ([ComparisonChests.cs](../src/Seedline/ComparisonChests.cs)) | Record chest ordinal and reward entries (relics skippable; gold automatic). |
| Shops & Fake Merchant ([ComparisonShops.cs](../src/Seedline/ComparisonShops.cs)) | Retain `MerchantEntry.Id` slots (omit for event options), first displayed price, and actual paid price (including 0). Count space/forbidden failures and rejected cards, not insufficient gold or exhausted stock. Removal starts as one `null` item until selection captures the pre-removal card (cancellation stays unresolved). Fake Merchant uses an observation ordinal, keeps one stock record across bought/combat rewards, and records the Rug separately. |
| Ancients, Trader & Wongos ([ComparisonEvents.cs](../src/Seedline/ComparisonEvents.cs)) | Record one Ancient offer per menu before the Ancient checkpoint (ignore prefinished restoration). Pair Trader's owned relics with Courier-supply replacements. One Wongo offer includes Leave and `_LOCKED` options (not skips); never generate hidden results; link each purchase to its grant (badge separate). |
| Grids & transforms ([ComparisonChoices.cs](../src/Seedline/ComparisonChoices.cs)) | Preserve final modified choices, bundles, and addresses; snapshot transform inputs before mutation. |
| Direct grants & potions ([ComparisonAcquisitions.cs](../src/Seedline/ComparisonAcquisitions.cs)) | Scope acquisitions to the source call. Alchemize, Entropic Brew, and Delicate Frond use `effects` entries and distinguish failures. Mark in-combat potion grants `in_combat`; list consumed potions in `combat_hp_loss.potion_uses` (empty = none). |

[Recorder size measurements](../research/comparison-save-size/README.md) cover fixtures and a full run.
