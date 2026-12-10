# Run history recording

[Comparison](history-comparison.md) adds independently versioned `seedline_comparison` (history) and `seedline.comparison` (checkpoints). Reuse vanilla setup, outcomes, inventories and rooms without changing existing fields. Compact only Seedline histories, not global serialization. Log detailed traces.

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

Omit unobserved or inapplicable `?` fields; others are required. Preserve empty arrays; null only where shown. Indices/counters start at zero, `uint` ≥ 0, `uuid` a GUID string. Use vanilla IDs and saved properties. Offer cards omit acquisition floor and duplicated occurrence metadata; `entry` retains the address.

### Provenance and checkpoints

- **Coverage.** `complete` requires recording and played-build provenance from creation; never backfill. Include `run_id` and `reloads` only in histories (checkpoints own both). Record initial environment and adjacent changes, retaining A→B→A. At activation, `reload` = load count, `from` = next offer index. Sort mods by ID, excluding Seedline.
- **Route.** At `AppendToMapPointHistory`, record `CurrentMapCoord` as `[column,row]` or null per act/history entry, not per destination. Record Boots destination floors once, ascending, only for charges spent traveling.
- **Checkpoints.** At `SaveRun(AbstractRoom?)`, entry uses the upcoming one-based run floor; victory (including event combat) and Ancient completion use the visited floor. Abandoned histories may end with an unvisited entry. Resume discards later observations. Persist the resume in live state and rewritten snapshot without adding rows or time.
- **Time.** Per floor, store entry time or [entry,victory] for ordinary combat. `floor_times` uses checkpoint `run_time` seconds; `floor_times_ms` uses elapsed milliseconds including pauses, frozen at final victory. Leave unobserved earlier floors null. Save `elapsed_ms` at every checkpoint and resume from it, otherwise from vanilla seconds. History takes the final snapshot, or last checkpoint on menu abandonment; omit unsampled time.
- **Belts and inventories.** Keep repeated boundaries in save order; missing rows mean unknown. Live belts survive write failure. Store ordered slot IDs/nulls (length = capacity) on the first row, even empty, then only on change. Omitted arrays inherit only at that row.
- **Inventory edits.** Preserve serialized deck/relic order, copies, acquisition floors, enchantments, held cards and progress, not transient effects. Strip only Seedline occurrence metadata. Deduplicate values in `states`. Replace the preceding list's changed middle with ordered state indices, excluding common prefix/suffix. First row explicitly edits both empty lists. Later omitted edits or null deck edits inherit only at that row.
- **Reloads.** Count `SetUpSavedSingleplayer` resumes, not reads, menu abandonment or reconstruction. Count known locations separately; unlocated resumes still count toward the total.
- **Older histories.** Boots floors began in 0.1.12; times, belts, reload locations, turn loss and event menus in 0.1.13. Times through 0.1.13 have second precision; 0.1.14 milliseconds exclude pauses. Missing observations stay unknown.

### Combat and event pages

Start each observed combat, including event subrooms, at `BeforeCombatStart`. Record initial enemy count (exclude later spawns from portraits). Each player-side start opens a turn, including extras; enemy-side start adds its loss list. At `CurrentHpChanged`, sum actual player decreases per side by immediate cause in first-seen order, without subtracting healing. Use model ID, [monster ID, executing move ID], or null, never displayed intent. Also record signed changes in order per turn. Empty lists mean observed without loss/change; missing fights are unknown. Keep interrupted turns; exclude pets, setup before turns, post-combat effects and abandonment kills.

Record ordinary `SetEventState` pages in display order, including duplicates, forced options and locked indices. Exclude finished/reconstructed pages and menus represented by Ancient, Wongo or Trader offers. Older recorders covered randomized pages only. At `EventOption.Chosen`, store index and native history title key even when the reward is skipped; otherwise leave choice absent.

Use option keys alone for Conveyor, Philosophers, Tinker Time and Trial. Record `[option key,visible model ID]` for displayed items at Ranwid, Stone of All Time, Thermae Nonupeipe, Museum of Torture and Slippery Bridge; otherwise just the key. Card IDs ignore upgrades, enchantments and copies. Doll Room reveals use relic IDs. Future of Potions records displayed `[potion ID,card type]` only; potion determines rarity.

## Offers and actions

Observe generated results before acquisition changes. Never regenerate or advance RNG. `at` indexes act, map history and room (null before map). Use source model ID or qualified method. Reuse offer addresses; fallback `["history",kind,source,n]` counts observations per kind/source run-wide, not RNG draws. Use only existing item/input addresses, even for fixed relics. Preserve [offer grouping](../design/DESIGN.md#reward-offer-addresses), positions and copies; bundles index `items`.

Snapshot each item by type (gold amount, removal Card/null). Refresh available items only; freeze resolved items. Store option `EventOption.TextKey` and available relic snapshot (including Sea Glass character), not localized titles. Pair transforms/trades with original snapshots, not vanilla-list indices. Rerolls link to the previous offer; Courier restocks chain by previous offer/item in that slot. Revealed grants link to their option.

Reserve run-wide action order before effects. Record completed selections and acquisition failures against offered indices; split mixed outcomes under the same order. Alternatives use exact case-sensitive `CardRewardAlternative.OptionId` and no items. Last action wins per mentioned item; otherwise unresolved/closed/rerolled implies unresolved/skipped/rerolled (closed Fake Merchant leftovers are unclaimed). Failure or screen dismissal does not close offers. On completion/departure close only the popped room/subroom, including untouched shops; preserve parent offers after event combat and unfinished offers at death/abandonment.

## Source capture

Acquisition hooks complete represented items once. Record distinct resulting rewards separately.

- [RewardsSet](../src/Seedline/ComparisonRewards.cs): capture after generation, preserve extra-reward source and card/entry addresses, refresh relic-modified cards. Use actual acquisition for Sozu and base skip for gold.
- [Chests](../src/Seedline/ComparisonChests.cs): chest ordinal and reward entries. Relics can be skipped; gold is automatic.
- [Merchants](../src/Seedline/ComparisonShops.cs): retain shop/item addresses, `MerchantEntry.Id` slot (omit for event options), refresh updated cards. Record first displayed cost including restocks/priced event options; successful payment including zero before acquisition, not interim prices. Count space/forbidden failures and rejected cards, not insufficient gold or exhausted stock. Removal uses an observation ordinal and one null item until selection captures the pre-removal card; cancellation stays unresolved. Fake Merchant uses an observation ordinal, not shop ordinal or pool advancement. Keep one stock record through bought/combat rewards; record the Rug separately.
- [Ancients, Trader and Wongos](../src/Seedline/ComparisonEvents.cs): record one Ancient offer per menu, with option IDs and relic snapshots; record the completed choice before the Ancient checkpoint and ignore prefinished restoration. Pair Trader's owned relics with Courier-supply replacements. One Wongo shop offer includes Leave and unavailable `_LOCKED` options (not skips). Never generate hidden results; attach featured relic only if generated. Each purchase yields one linked grant; the badge is separate.
- [Grids, bundles and transformations](../src/Seedline/ComparisonChoices.cs): preserve source, final modified choices, bundles and card offer/occurrence addresses. Pair the pre-transform card with the card that entered the deck, including acquisition upgrades.
- [Direct grants](../src/Seedline/ComparisonAcquisitions.cs): scope acquisitions to the source call. Alchemize, Entropic Brew and Delicate Frond use `effects` entries; distinguish failures. Mark potion grants started in combat `in_combat`. Combat `potion_uses` lists consumed potions (empty = none); native floor totals include post-victory uses when present.

[Recorder size measurements](../tests/comparison-save-size/README.md) cover fixtures and a full run.
