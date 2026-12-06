# Run history recording

Seedline records data for [run history comparison](history-comparison.md). This document defines storage, the V1 schema and capture hooks.

## Storage and checkpoints

### Stored data

- Keep existing fields.
- Add independently versioned `seedline_comparison` to history and `seedline.comparison` to checkpoints.
- Compact only Seedline histories, without changing global serializer options.
- Reuse vanilla setup, outcomes, inventories and room history.

### Capture and resume

- Capture available results before acquisition changes, without advancing RNG.
- Restore checkpoint observations and discard later ones.
- Persist resume observations in both live state and the rewritten snapshot.
- Keep detailed tracing in logging.

## V1 JSON contract

```text
Comparison = {
  schema_version: 1, complete: boolean,
  run_id?: uuid, reloads?: uint,
  environments: Environment[], map_coords: ([int,int]|null)[][],
  winged_boots_floors?: uint[],
  floor_times?: (int|[int,int]|null)[],
  elapsed_ms?: uint, floor_times_ms?: (uint|[uint,uint]|null)[],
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

### Serialization

**Notation**

- JSON fields, not C# classes.
- `?` means omit when inapplicable; other fields are required.
- Empty arrays remain arrays.
- Null only where shown.
- Indices/counters start at zero; `uint` is a nonnegative integer, `uuid` a GUID string.

**Snapshots**

- Model IDs and Card/Relic/Potion saved properties use vanilla serialization.
- Offer card snapshots omit acquisition-floor and duplicated Seedline occurrence metadata; `entry` preserves the address.

### Run provenance

**`complete`**

- Covered recording and played-build provenance began at creation.
- Missing/partial recording cannot establish whole-run build agreement; never backfill.

**`run_id`, `reloads`**

- Required in histories; omitted in checkpoints, which already own both values.

**`environments`**

- Initial environment plus adjacent changes only; retain A→B→A.
- `reload` is the load count when activated; `from` is the next offer index at that boundary.
- `mods` excludes Seedline, sorted by ID.

**`map_coords`**

- Per-act, per-history-entry `[column,row]`; null for unavailable coordinates.
- Capture `CurrentMapCoord` when `RunState.AppendToMapPointHistory` appends, not from the longer destination-coordinate list.

**`winged_boots_floors`**

- When `WingedBoots.AfterRoomEntered` spends a charge on travel, record the destination's `RunState.TotalFloor` (one-based across acts). Rebuilding the parent event on load is not travel.
- Store each observed floor once, in ascending order. Omit the field when no use was recorded. Versions through 0.1.11 did not record these floors.

**`floor_times` and `floor_times_ms`**

- One slot per floor across acts. At floor entry, capture the checkpoint's `run_time` in seconds from `RunSaveManager.SaveRun(AbstractRoom?)`. At an ordinary combat victory checkpoint, replace that floor's entry time with `[entry,victory]`.
- The entry checkpoint precedes the route entry. A checkpoint or a history created by main-menu abandonment can therefore contain a trailing time for a floor not on the recorded route.
- Omit the field until an entry is recorded. Use null for earlier unrecorded floors. Versions through 0.1.12 did not record floor times.
- `floor_times_ms` uses the same boundaries and shape, in elapsed milliseconds. Time in the pause menu counts. The clock freezes at final victory. Version 0.1.14 excluded pauses; versions through 0.1.13 recorded only whole seconds. Do not backfill missing time.
- Each checkpoint stores the clock's `elapsed_ms`, including event-combat victory and Ancient completion. Resume from that value, or from vanilla `run_time` in seconds if it is absent. A reload rewrite preserves the checkpoint time.
- History retains `elapsed_ms` from the end-of-run snapshot, or from the last checkpoint for main-menu abandonment. If no clock sample was available, omit it.

**`potion_belts`**

- At `RunSaveManager.SaveRun(AbstractRoom?)`, record one row per floor entry, combat victory (including event combat), or Ancient completion, in save order. Entry uses the upcoming one-based floor across acts; victory and Ancient completion use the visited floor. A reload rewrite adds no row. If a save write fails and play continues, the live history still shows the belt observed at that boundary.
- From the checkpoint's player inventory, record one potion model ID or null per belt slot, in slot order. Array length is capacity. Include the array on the first row, even for an empty belt, and whenever it differs from the preceding checkpoint. A two-field row carries the preceding belt forward at that checkpoint only.
- Omit the field until the first observation. A missing row means unknown, not an unchanged or empty belt. Released versions through 0.1.12 did not record checkpoint belts.

**`inventories`**

- Observe the serialized player's deck and relics at the same save boundaries as potion belts. Preserve list order, copies, acquisition floor, enchantments and saved properties, including cards held by relics. Remove only Seedline occurrence metadata from the comparison copy. This records saved inventory, not transient HUD effects.
- Store each distinct serialized comparison value once in `states`. Each row edits the preceding observed deck and relic lists. From zero-based `start`, remove `remove_count` positions and insert the listed references in order. Leave the common prefix and suffix out of the edit.
- The first observation edits two empty lists and includes both edits, even for an empty inventory. Later omitted edits (or null for the deck when only relics changed) carry the list forward at that row only. Keep repeated floor/checkpoint pairs in save order. A missing row means unknown.
- Omit the field until first observed. A reload rewrite adds no observation. Restore the selected checkpoint's table and rows without later observations.

**`reload_locations`**

- On `RunManager.SetUpSavedSingleplayer`, count one resume per recognized floor and checkpoint. Reading a save, abandoning from the main menu and reconstructing a room do not count.
- Floors are one-based across acts. Use the upcoming floor (`FloorReached + 1`) for `entry` and the visited floor (`FloorReached`) for `victory` (including event combat) or a completed `ancient`.
- Omit the field until a location is known. The run total includes resumes without a destination or recognizable checkpoint. Released versions through 0.1.12 did not record reload locations.

### Combat HP loss

**`combat_hp_loss`**

- At `Hook.BeforeCombatStart`, start one record per observed combat room, including event subrooms. At `Hook.BeforeSideTurnStart`, append a turn for each player side (including extra turns) or add the enemy list to the current turn. An empty list means no loss on the observed side; a missing fight is unknown.
- Record the opening enemy count so the comparison can omit later spawns from native history’s ordered monster list.
- At `Creature.CurrentHpChanged`, sum actual decreases in the player's current HP by immediate cause on each side, in first-seen order. Healing does not offset loss. Exclude pets, pre-turn setup, post-combat effects and the forced kill on abandonment. Keep the observed part of an interrupted turn.
- In new fights, also append each signed change to current HP in observation order to one list per turn in `hp_changes`. Apply the same combat boundaries. An empty turn has an empty list.
- Use the responsible model ID, the monster ID and executing move ID for a direct monster move, or null for an unknown cause. Do not infer a cause from a displayed intent.
- Omit the field until a fight is observed. Released versions through 0.1.12 did not record combat HP loss by turn.

### Randomized event choices

**`event_menus`**

- At `EventModel.SetEventState`, record each ordinary event page’s options in display order, including duplicate options. Preserve single-option pages so history can distinguish forced steps. Record locked option indices without treating them as choices. Exclude finished pages, reconstructed rooms and menus covered by Ancient, Wongo or Relic Trader offers. Earlier recorders captured only randomized pages. Omit the field until a menu is recorded. Released versions through 0.1.12 did not record it.
- Set `chosen` to the option index at `EventOption.Chosen`, even if its reward is later skipped. Leave it absent until a choice is made. Store the native history title key on selection to match dynamic titles to their page.
- Option keys alone identify Endless Conveyor’s displayed dish or locked option, Colorful Philosophers’ colors, Tinker Time’s card types and riders, and Trial’s court choices.
- Use `[option key, visible model ID]` for Ranwid’s potion and relic, Stone of All Time’s potion, Thermae Nonupeipe’s relic, the Museum of Torture display relic, and Slippery Bridge’s card. Other options on those menus use their key alone. The card ID does not distinguish upgrades, enchantments or deck copies.
- Doll Room’s two reveal pages use relic IDs instead of localized doll titles. The Future of Potions uses only the displayed `[potion model ID, card type]` pairs. Reward rarity follows from the potion.

### Offers and items

**`Location`**

- Act, map-point-history and room-list indices.
- Pre-map grants use null.

**`source`, `address`**

- Source model ID, otherwise originating qualified method name.
- Reuse existing offer address; otherwise encode `["history",kind,source,n]`, with a run-wide per-kind/source observation ordinal.
- This fallback is not a gameplay RNG address.

**`items`**

- Stable displayed positions; preserve copies.
- Values match type: Card, Relic, Potion, offered gold integer, Option, or removal Card/null.
- Refresh only still-available properties before selection; freeze resolved items.

**`entry`, `original_entry`**

- Existing result/input item addresses only; omit when absent.
- Do not manufacture a pool address for fixed event relics.

**`bundles`, `alternatives`**

- Bundle members are item indices; alternative IDs retain case.
- Omit absent lists.
- Follow existing [offer grouping](../design/DESIGN.md#reward-offer-addresses), including Sea Glass and Lasting Candy.

**`parent`**

- Immediately preceding offer for rerolls; preceding offer plus item index for Courier restocks, forming a chain in each slot.
- Revealed grants link to their option.
- No second stock record when Fake Merchant's unsold relics become combat rewards.

**`Option`**

- Ancient/event `EventOption.TextKey` and offered Relic snapshot where available, preserving properties such as Sea Glass's character; no localized titles.

**`original`**

- Required for transforms and trades, paired with the resulting item.
- No vanilla-list index references.

### Actions and outcomes

**`actions`**

- Completed selections and acquisition failures.
- Shop failures include `FailureSpace`, `FailureForbidden` and rejected card additions, not `FailureGold` or `FailureOutOfStock`.
- `items` indexes offered items; reserve run-wide `order` before action effects, including purchases.
- Split mixed batch outcomes with the same order.
- An alternative has an empty item list and its exact `CardRewardAlternative.OptionId`.

**Outcomes**

- Latest action determines each mentioned item's result.
- Otherwise unresolved/closed/rerolled offers mean unresolved/skipped/rerolled items.
- Closed Fake Merchant leftovers are unclaimed.
- Failure does not itself close an offer.
- Closing and reopening a reward screen is not final skipping.

**`slot`, `initial_price`, `paid`**

- `slot` is `MerchantEntry.Id`, omitted for event options.
- `initial_price` is displayed cost on first appearance, including restocks and priced event options.
- `paid` records successful spending, including zero, before acquisition effects.
- No intermediate unsold-price history.

## Source capture

Capture never re-runs generation. Acquisition hooks complete already represented items; distinct resulting rewards receive separate records.

Each source lists capture/completion hooks, then address and recording rules.

### Combat and other `RewardsSet` rewards

Inside `RewardsSet.Offer`, after `GenerateWithoutOffering`; concrete `CardReward`/`SpecialCardReward`/`RelicReward`/`PotionReward`/`GoldReward.OnSelect`; `Reward.OnSkipped` and overrides; `CardReward.Reroll`

- `CardOffers.Find(card).Offer` / `RewardEntries`; retain originating extra-reward source.
- Refresh after `CardReward.OnRelicObtained`.
- Use acquisition results, not `SuccessfullySelected`, for Sozu.
- Gold inherits base `OnSkipped`.

### Chests

`TreasureRoomRelicSynchronizer.BeginRelicPicking`, `AwardRelics`; gold at `OneOffSynchronizer.DoTreasureRoomRewards` → `PlayerCmd.GainGold`

- Existing chest ordinal and reward entries.
- Relic take/skip; chest gold is an automatic grant, not a skippable reward.

### Shops, Courier, removal

`MerchantInventory.Setup`, `UpdateEntries`; `MerchantEntry.OnTryPurchaseUnsynchronized`; `MerchantCardRemovalEntry.DoCardRemoval`

- Existing shop/item addresses; removal uses observation ordinal.
- Refresh cards after `MerchantCardEntry.UpdateEntry`.
- Capture spending at `PlayerCmd.LoseGold`, before relic acquisition.

**Removal**

- One `removal` item, value null until a card is selected, then its pre-removal Card snapshot.
- Cancellation leaves it unresolved.

### Fake Merchant

`FakeMerchant.BeforeEventStarted`, `FoulPotionThrown`, `OnEventFinished`; shared merchant/reward completion hooks

- Observation ordinal; preserve stock-item association into combat rewards.
- One stock record; actions use bought/combat_reward for successful acquisition.
- Record Fake Merchant's Rug separately.
- No ordinary shop ordinal or relic-pool advancement.

### Ancients

`AncientEventModel.SetInitialEventState`, `UpdateRunHistory`; actual event-option callback; exclude prefinished restoration

- Observation ordinal; preserve structured option IDs and relic snapshots.
- Do not infer a unique item address from a localized title.

### Relic Trader

`RelicTrader.GenerateInitialOptions`, `Trade`

- `RewardEntries` of `NewRelics` (Courier supply); record paired `OwnedRelics`.

### Wongos

`WelcomeToWongos.GenerateInitialOptions`, `BuyFeaturedItem`, `BuyBargainBin`, `BuyMysteryBox`, `Leave`

- Existing reward entries; observation ordinal for options.
- Generate nothing merely to record locked or hidden results.
- One `shop` record of options, including locked/leave choices.
- `_LOCKED` option IDs mean unavailable, not skipped.
- Attach the featured relic only when generated.
- Each purchase, including the featured relic, produces exactly one child `grant` linked to its option; acquisition hooks must not duplicate it.
- The independently earned Wongo badge is a separate grant.

### Event/relic card grids and bundles

`CardSelectCmd.FromSimpleGridForRewards`, `FromChooseABundleScreen`, including completion

- `CardOffers` and `CardOccurrences`; preserve source and bundles, capture final modified choices.

### Direct grants, including generated potions

`CardPileCmd.Add`, `RelicCmd.Obtain`, `PotionCmd.TryToProcure`, scoped to the source call

- Existing entries, otherwise observation ordinal.
- Mark direct potion grants started during active combat with `in_combat`. Combat records list potions consumed during that fight in `potion_uses`; an empty list means none. Native floor totals can also include post-victory use.
- Alchemize, Entropic Brew and Delicate Frond are `grant` records using `effects` entries; distinguish failed acquisition.

### Permanent transformations

`CardCmd.Transform` before mutation and after completion

- Original/result card occurrences; self-contained paired snapshots.

### Final closure

Source completion or normal departure through `RunManager.ExitCurrentRoom` / `RoomExited`

- Close only offers belonging to the popped room instance/subroom, including untouched shops; returning from event combat must preserve parent-event offers.
- Temporary screen dismissal does not close them.
- Death/abandonment preserves unfinished offers as unresolved; cleanup alone is not a skip.

The [size study](../tests/comparison-save-size/README.md) includes measured recorder fixtures and a completed full run.
