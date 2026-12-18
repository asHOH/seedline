# Implementation

State and integration contracts for developers. See [Development](development.md) for building/testing and [Releasing](releasing.md) for publishing.

## State and checkpoints

| Owner | State |
|---|---|
| `RunCheckpoints` | Snapshots counters, supplies, selection clocks, event state, and removed-card history. |
| `CombatStateScope` | Transient combat state rebuilt from checkpoints. |
| `CardOccurrences` | Binds logical card records to physical objects. |
| `CardOffers` | Tracks offers and key assignment. |
| `CardHistory` | Stores frozen removals. |

Append saved card metadata after ordinary property IDs and before bit widths finalize so solo checksums/replays preserve it without shifting IDs; exclude it from the multiplayer hash.

### Checkpoint contract

Store vanilla, Seedline, and required RitsuLib state in one checkpoint at the [modded save path](compatibility.md#saves), following [saved-state guarantees](../design/DESIGN.md#saved-state):

- **Capture & restore:** Capture freezes all payloads; restore creates independent copies preserving parent-event reconstruction; reload-count rewrites preserve the loaded snapshot.
- **Loading & recovery:** Load all payloads from the same primary or backup; recover from a complete backup only when primary is missing, empty, or malformed JSON.
- **Failure handling:** Reject missing/incompatible state, invalid run data, or incompatible version/setup while preserving files. Capture/write/restore failures abort without overwriting prior checkpoints. Emit `Saved` only after a successful write.
- **Save & cloud ops:** Delegate discovery, deletion, cleanup, and cloud ops to game facilities. Ordinary cloud writes exclude `.backup`; `CloudSaveStore.OverwriteCloudWithLocal` bypasses backup/repair filtering. Cloud handling is covered by simulated tests; live Steam Cloud sync is unverified.

### Retry observations

The optional `seedline.retry_observations` field stores [retained observations](../design/SL.md#retained-observations) for one entry checkpoint. Crystal Sphere stores a four-bit mask of compatible original-board orientations and the first two banner IDs, ranked by original column then row. A reload-count rewrite retains this field. A fresh capture omits it.

Before vanilla reveals cells, write changed observations through the game's save store without raising `Saved`. Update only the frozen primary for the active attempt and destination, never a live run or a replay capture. If a write fails or the store is busy, retry accumulated clues on the next click and once more before run cleanup if still pending. Skip busy, missing or replaced saves even at cleanup. Reload can only recover observations from the selected file's last successful write.

### Run history and diagnostics

- Mark Seedline histories with optional `seedline: true` based on captured checkpoint state. See [recording](history-recording.md) and [comparison](history-comparison.md).
- Retain up to 16 MiB of recent reward, shuffle, selection and enemy-intent decisions after rotation. **Settings → Seedline → Export diagnostics** includes the retained trace with logs and saves.

The active `logs/seedline/decisions.jsonl` stays readable and is flushed after each record. Before a new record would take it over 128 KiB, seal the previous block as one segment under `user://seedline-trace`. Keep a large record together up to the 8 MiB active-file limit. Each segment starts as plain JSONL. A temporary gzip copy replaces it atomically only if smaller. Ignore incomplete temporary files. Retain the newest whole segments up to 8 MiB stored or 48 MiB expanded, whichever comes first. The first rotation also imports the legacy `decisions.previous.jsonl`.

Full diagnostic ZIPs expand the segments in order before the live tail in `logs/seedline/decisions.jsonl`. An unconverted legacy previous file stays separate. Comparison exports read the same records, filter by run and sanitize the resulting lines. Check the game log for full-export read warnings and `comparison.json` under `unreadable_files` for comparison warnings. The game's separate feedback upload path reads only plain files under `logs/`.

The `potion-drop` decision explains whether combat offered a potion. It records the encounter when available, room type, zero-based check ordinal, roll, base chance, applied bonus, result and next base chance. Forced drops have no ordinal or roll and preserve the base chance. The separate `potion-generation` decision identifies the potion.

When combat bypasses standard rewards, `potion-drop-bypassed` records the encounter and reason. Last-act bosses, tutorial rewards, replaced rewards, empty room rewards and direct progression without rewards skip the standard check. A replacement can still grant a potion. No miss or ordinal is added to history. A missing record alone proves nothing.

The comparison ZIP has five entries. `left.run` and `right.run` are serialized from the displayed histories with game account anonymization. `comparison.json` includes run IDs, start times, one-based selected and pinned floors by side (null when absent), trace counts, floors with records and read errors. `screenshot.png` captures the comparison viewport. `decisions.jsonl` includes only retained records matching a selected run ID, including `run-start` when only the payload has the ID. No seed-based fallback is used. Coverage is never assumed complete. A floor with records may still lack individual decisions.

For selected and pinned floor record counts, zero means no trace records for that floor were found. Null means no floor was selected or pinned, or the run has no recorded ID.

### Auditing random decisions

Every active run has a fresh `context.attempt.Id` at start and on each resume. `Reload` starts at zero. `Floor` and `Checkpoint` identify the resumed boundary (null for a new run or an unknown location), independently of the current floor. Use the selected history’s [trace cutoffs](history-recording.md) to distinguish retained gameplay from later retries. A reload number alone can repeat when restoring a backup. Keep records outside the saved path for investigation. Missing attribution is unknown.

Follow an advancing check through both outcomes. For a forced or blocked check, distinguish a skipped roll from a consumed miss. Use the recorded values without repeating RNG draws or eligibility hooks.

For new counter-based decisions, use `address` for the canonical sequence key and numeric `before` and `after` for the zero-based positions. Name the source or triggering action, outcome and reason when the kind alone is ambiguous. Include the roll, effective threshold and eligible choices where relevant. A branch that makes no check uses null roll and no consumed ordinal. A preview may advance a copy, so mark it explicitly and record the live commit separately. Never treat a missing record as a rejection. Legacy fields retain their own meanings (for example, `unknown-room.before` holds odds).

Trace numbers are decimal strings. Parse them numerically when comparing with history numbers. Forced `potion-drop` records have null positions.

Pair a log with a [compact history observation](history-recording.md#choosing-persistent-evidence) only when it meets the persistence criteria. Exercise a success, a rejected or bypassed path and checkpoint replay where applicable. Verify unchanged RNG positions against the pre-existing gameplay contract.

| Decision | Evidence |
|---|---|
| Unknown map point | `unknown-room` records allowed rooms, stored odds before and after, act-local ordinal, roll and outcome. Forced events preserve odds and consume no roll. |
| Event selection | Ordinary `event-choice` attempts share one act-local ordinal. A failed condition spends an attempt without taking an ID. A rejected candidate advances the ID position. Fallback and Lantern Key identify their source. |
| Two-Tailed Rat | `rat-summon-check` records the roll and chance when eligible. Both are null when blocked. |
| Card rarity | `card-reward` already records rarity state before and after, including progress toward a Rare when none appears. |
| Triple slots | `card-slot` records requested and effective rarity and the exact eligible cards after earlier picks. The broader `card-reward` pool alone cannot establish slot eligibility. |
| Direct potion grants | Compare the preview in `potion-generation` with `potion-grant-result` and `potion-grant-commit`. Failed grants do not advance the live supply. |
| Potion effects | `potion-effect` distinguishes use, discard or trade, skipped rewards and blocked claims. The counter stays fixed when an exemption is spent. `cauldron-exemption` shows grants and expiry. |
| Endless Conveyor | Each `dish-selection` consumes a roll even if the candidate is rejected. |
| Merchant cards | `shop-card` separates requested rarity, the original result, hook modification and eligibility fallback. Only a rolled Courier restock advances a shared rarity counter. |
| Individual card rewards | `individual-card-rarity` records roll and fallback. Event RNG has no Seedline counter. `rug-color` records the subsequent color choice for Lasting Candy with Rug. |
| Relics and potions | `relic-rarity` and `potion-generation` record their rarity roll separately from the resulting identity draw. |
| Random orbs | `orb-type` previews the current position. Only a successful channel commits it. |

## Mod integration

- Allow altered relic/card pool sizes.
- Bypass multiplayer, Blitz, Daily, unsupported [custom-run modifiers](../design/DESIGN.md#custom-run-modifiers), and opted-out seeded runs (`seedline_inactive: true` on a vanilla save; an absent Seedline checkpoint alone does not opt out).
- Preserve save-only modifier payloads until their owning mod consumes them before run setup. Require strict loading on Seedline envelopes, and reject unsupported modifiers added mid-run at capture.

### RitsuLib

Support current-schema run/player `RunSavedData` slots only (no model-attached data, slot migrations, custom piles, or third-party mod compatibility). RitsuLib does not alter Seedline's RNG or state format.

- Warn once per session on untested RitsuLib versions while keeping activation and checkpoint validation enabled.
- Envelope presence must match activation (including empty envelopes); validate live slot values before setup since retained JSON can hide failed imports.
- Write captured bytes before RitsuLib's injection context, and reattach the selected payload after its primary reread.

### Auto-Anthonyology

[AutoAnthonyBridge](../src/Seedline/Compatibility/AutoAnthonyBridge.cs) targets 0.3.190. [RunModifiers](../src/Seedline/Compatibility/RunModifiers.cs) distinguishes a live modifier instance from the settings used by history. Keep the normal save eligibility rules unchanged.

- Admit balance adjustments on new single-player runs and restores with a Seedline checkpoint. Earlier inactive runs remain inactive.
- Keep Auto-Anthonyology's adjustment planning and reward replacement rolls intact. Transfer the original occurrence and offer to successful replacements. For Pandora's Box, defer the mod's targets to the same batch as vanilla, excluding temporary Deprecated Cards with no legal replacement.
- Ignore the pool snapshot and compare only the presence of balance adjustments. Preserve both payloads in the original save and history. Play again restores the switch without copying changes from the previous deck or modifying the user's settings.
- Use the mod's native history reader for the final deck. Its snapshot omits skipped and removed cards, so capture individual definitions in comparison records and bind them only while reconstructing that card.

Build `tests/Seedline.Checks` in Release, then run `./scripts/check-game.ps1 -GameDir $game -AutoAnthonyDir $anthony` with the packaged mod directory. Repeat with `-AutoAnthonyFirst`.

### Rewind

[RewindBridge](../src/Seedline/Compatibility/RewindBridge.cs) installs only when Seedline is active and Rewind 0.26.21 has loaded. Keep version-specific reflection and patch registration here. No extra DLL, save fields or packet changes are required.

- Rewind copies its combat replay for turn selection, branching and defeat recovery. Keep the latest complete packet and a frozen JSON copy of its entry in memory. Read a fresh entry only during Rewind playback after matching the exact packet and, when available, the live run ID. Run both hooks after RitsuLib’s replay payload handling.
- Rewind writes a room directly over the primary save before reconstructing the run. Check the bound run ID or opt-out marker during room and redo deserialization, before that write. Recheck the loading flag and replay behavior before supporting another Rewind build.
- On F9, Rewind’s indented JSON differs from Seedline’s compact snapshot, so cleanup skips [pending Crystal Sphere clues](#retry-observations). Rewind resumes from the checkpoint it deserialized before cleanup.
- Leave Fair Mode and undo accounting to Rewind. Follow the existing [reload rule](history-recording.md) when the game resumes a checkpoint.

Build `tests/Seedline.Checks` in Release first. Run the [isolated checks](../tests/Seedline.Checks/RewindChecks.cs) with local mod directories containing the corresponding manifests. Repeat with `-RewindFirst` and optionally `-RitsuLibDir` and `-RitsuFirst`.

```powershell
./scripts/check-game.ps1 -GameDir $game -RewindDir $rewind -DependencyDirs $modConfig
```

The checks invoke the mod's handlers in-engine. They do not simulate keyboard input or write Rewind's lifetime counters.

### Modded characters

- Align rewards (including modded card pools), shops, chests, vanilla rooms/events, and vanilla enemy setup, HP, and AI.
- Sparse-pool fallbacks (missing required rarity or no eligible card for an extra Rare) are out of scope.
- Leave card shuffling, insertion, selection, copy routing, permanent-card edits, random costs, combat card/orb generation, and player-side random targeting to game/mod behavior.
