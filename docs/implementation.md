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

Run saves use `props.seedline_occurrence` so vanilla ignores it. Also read legacy `SeedlineOccurrence` strings. For solo checksums and replays, append the property ID after ordinary IDs and before bit widths finalize. Exclude it from the multiplayer hash.

### Checkpoint contract

Store vanilla, Seedline, and required RitsuLib state in one checkpoint at the [modded save path](compatibility.md#saves), following [saved-state guarantees](../design/DESIGN.md#saved-state):

- **Capture & restore:** Capture freezes all payloads; restore creates independent copies preserving parent-event reconstruction; reload-count rewrites preserve the loaded snapshot.
- **Loading & recovery:** Load all payloads from the same primary or backup; recover from a complete backup only when primary is missing, empty, or malformed JSON.
- **Failure handling:** Reject missing/incompatible state, invalid run data, or incompatible version/setup while preserving files. Capture/write/restore failures abort without overwriting prior checkpoints. Emit `Saved` only after a successful write.
- **Save & cloud ops:** Delegate discovery, deletion, cleanup, and cloud ops to game facilities. Ordinary cloud writes exclude `.backup`; `CloudSaveStore.OverwriteCloudWithLocal` bypasses backup/repair filtering. Cloud handling is covered by simulated tests; live Steam Cloud sync is unverified.

### Local floor archive

Give each travel entry and nonterminal combat victory a fresh [checkpoint ID](history-recording.md#provenance-and-checkpoints). The game sets `WinTime` before saving the final boss victory. Keep that save for Continue and comparison only. After the local save commits and before `Saved`, publish the updated list to the matching live attempt and queue the original bytes. Reloads and Ancient saves carry both lists without archiving again. Continue does not depend on these files.

One background writer stores compressed entries in account-local `ModStorage`, outside Steam Cloud and diagnostic exports. On successful history save, [pack](../src/Seedline/FloorArchive.cs) the referenced entries that are readable and delete only those loose copies after publication. Later branches keep the first pack and any additional loose entries. Match by run and checkpoint ID, checking the pack first. Interruption can leave gaps or duplicates.

### Shared runs

[Export](../src/Seedline/RunBundle.cs) one personal Seedline history with only its referenced, readable checkpoints. Omit earlier-room groups and parent history locators from both history and saves. Both local and shared packs order checkpoints by floor, entry before victory, so adjacent saves compress together.

A `.seedline` file contains `SLN1`, the compressed and expanded history lengths in bytes, the Brotli-compressed UTF-8 history (up to 8 MiB expanded), an optional [floor pack](#local-floor-archive) and a CRC32 of all preceding bytes. Lengths and checksum are little-endian 32-bit values. Browsing expands only the history.

Store original bytes in account-local `ModStorage` under `imports/`. Saved replays reference filenames derived from start time and the first 128 bits of SHA-256. Recheck identity on read. Only [Run History](../src/Seedline/RunSharing.cs) and [Seedline’s readers](../src/Seedline/HistoryLibrary.cs) access imports. Never register them with the game’s save manager.

Restore only when reimporting the validated original. Require a readable copy under 16 bytes or with a failed CRC32. Never reconstruct imports or migrate checkpoint saves.

Require the current game history schema on export, import and reopen. Check the schema before deserialization and validate single-player histories. After schema 12, revisit migration for shared files and stored imports.

Within `SLN1`, each pack has a length-prefixed JSON header (up to 64 KiB), a nonempty payload and a CRC32 over both, including the length. The header keeps a positive integer `Version` and the owning `Run` GUID. Check both checksums and the owner before accepting a newer pack. Its index and payload can change, so hide room checkpoints.

Newer [comparison schemas](history-recording.md#provenance-and-checkpoints) permit only native history browsing. Keep the positive integer `schema_version` and, for packed runs, nonempty `run_id` and `history_revision` GUIDs. With a supported pack, keep `floor_entries` and `floor_victories` as `[floor, checkpoint GUID]` rows. Floors must be positive and strictly increasing within each list. IDs must be nonempty and unique across both lists. On import and checkpoint access, decode supported packs and match their IDs exactly to the readable references, even for newer comparisons.

### Floor replay

The [launcher](../src/Seedline/HistoryReplay.cs) starts a separate seeded Custom Run. From a [live map](../src/Seedline/LiveFloorReplay.cs), wait for pending writes and match the active attempt, visit and primary bytes against the last committed entry, victory or Ancient checkpoint. Invalidate the previous checkpoint before a new save attempt, even on the same floor. Resolve the chosen checkpoint before leaving play and recheck the destination after cleanup. For a saved replay resolve the source before switching to an unoccupied profile and pin the source profile. Restore the origin on failure before the first save commits. After commit keep the destination active for Continue. Use [isolated checks](development.md#build-validate-and-deploy).

[Disposable replay](../src/Seedline/DisposableReplay.cs) stays on the active profile. For Play again, start a new run with saving off. For room replay, block the initial checkpoint write before vanilla initializes saving. Keep discoveries on a deep copy of progress and disable progress writes, recording and run credit. Skip the history-dependent summary and restore the original profile on cleanup.

[Progress credit](../src/Seedline/FloorReplayCredit.cs) uses only new visits and increases in time, Wongo points and Test Subject kills. Keep the original act positions for score but omit unplayed acts from discovery. The saved route and gameplay remain intact. The vanilla summary can still describe the whole route while the credited score covers only the replay.

For completed runs, [resolve](../src/Seedline/FloorReplay.cs) the exact history revision and checkpoint before setup. Resolve imports only from their own file, including [earlier rooms](history-recording.md#provenance-and-checkpoints) in a saved replay. Require matching kind, settings, destination, game build, compatible Seedline version, available models and complete random streams. Never replace an occupied Continue or substitute a different checkpoint.

After combat, restore the finished fight and exclude that visit from progress and score. When starting a replay, skip the parent event's room-entry effects because the checkpoint already includes them. Continue retains the game's behavior, even when resuming a saved replay.

Use a fresh run ID and start time. Before room generation, the normal saved-run setup rewrite commits Continue and queues the fork's starting checkpoint for archiving. If setup or room loading fails, refresh the menu without deleting a committed save, even if `Saved` threw. See [source metadata](history-recording.md#provenance-and-checkpoints).

### Retry observations

The optional `seedline.retry_observations` field stores [retained observations](../design/SL.md#retained-observations) for one entry checkpoint. Crystal Sphere stores a four-bit mask of compatible original-board orientations and the first two banner IDs, ranked by original column then row. A reload-count rewrite retains this field. A fresh capture omits it.

Before vanilla reveals cells, write changed observations through the game's save store without raising `Saved`. Update only the frozen primary for the active attempt and destination, never a live run or a replay capture. If a write fails or the store is busy, retry accumulated clues on the next click and once more before run cleanup if still pending. Skip busy, missing or replaced saves even at cleanup. Reload can only recover observations from the selected file's last successful write.

### Run history and diagnostics

Mark Seedline histories with `seedline: true` based on captured checkpoint state. See [recording](history-recording.md), [comparison rules](comparison-rules.md) and [offline analysis](../tools/Seedline.Diagnostics/README.md).

Flush `logs/seedline/decisions.jsonl` after each record. Before a record would push the file past 128 KiB, seal the existing block under `user://seedline-trace`. Keep single records intact up to 8 MiB. The first rotation also imports legacy `decisions.previous.jsonl`.

Replace a plain segment atomically with its gzip copy only if smaller. Ignore incomplete temporary files. Keep the newest whole segments within both limits (8 MiB stored, 48 MiB expanded). The game's feedback uploader reads only plain files under `logs/`.

**Full diagnostics** include logs and saves. The ZIP prepends expanded segments in order to the live `logs/seedline/decisions.jsonl` and keeps any unconverted legacy file separate. Read warnings go to the game log.

**Comparison diagnostics** include the displayed histories with game account anonymization (`left.run`, `right.run`), the viewport (`screenshot.png`) and two data files.

- `decisions.jsonl` contains sanitized retained records matching either run ID, including `run-start` with a payload-only ID. Never match by seed or assume complete coverage.
- `comparison.json` reports `malformed_lines` and `unreadable_files`. Each side includes run ID, start time, record counts, floors with records and selected and pinned floors (one-based or null). A floor count of zero means no records found. Null means the floor or run ID is absent.

### Auditing random decisions

Every active run has a fresh `context.attempt.Id` at start and on each resume. `Reload` starts at zero. `Floor` and `Checkpoint` identify the resumed boundary (null for a new run or an unknown location), independently of the current floor. Use the selected history’s [trace cutoffs](history-recording.md) to distinguish retained gameplay from later retries. A reload number alone can repeat when restoring a backup. Keep records outside the saved path for investigation. Missing attribution is unknown.

Follow an advancing check through both outcomes. For a forced or blocked check, distinguish a skipped roll from a consumed miss. Use the recorded values without repeating RNG draws or eligibility hooks.

For new counter-based decisions, use `address` for the canonical sequence key and numeric `before` and `after` for the zero-based positions. Name the source or triggering action, outcome and reason when the kind alone is ambiguous. Include the roll, effective threshold and eligible choices where relevant. A branch that makes no check uses null roll and no consumed ordinal. A preview may advance a copy, so mark it explicitly and record the live commit separately. Never treat a missing record as a rejection. Legacy fields retain their own meanings (for example, `unknown-room.before` holds odds).

Trace numbers are decimal strings. Compare them numerically with history values.

Pair a log with a [compact history observation](history-recording.md#choosing-persistent-evidence) only when it meets the persistence criteria. Exercise a success, a rejected or bypassed path and checkpoint replay where applicable. Verify unchanged RNG positions against the pre-existing gameplay contract.

| Trace record | Evidence |
|---|---|
| `potion-drop` | Encounter when known, room type, ordinal, roll, base chance, bonus, result and next base chance. Forced drops have null ordinal, positions and roll. |
| `potion-drop-bypassed` | Encounter and reason. A bypass is not a miss and has no ordinal. Replacement rewards can still grant potions. |
| `unknown-room` | Allowed rooms, odds before and after, act-local ordinal, roll and outcome. Forced events have no roll. |
| `event-choice` | Ordinary attempts share an act-local ordinal. A failed condition sets `passed` to false. A rejected `candidate` advances `nextPosition` but leaves `selected` null. Check `source` for fallback or Lantern Key. |
| `rat-summon-check` | Roll and chance, both null when blocked. |
| `card-reward` | Rarity state before and after, including progress toward a Rare. |
| `card-slot` | Requested and effective rarity. Use this slot’s eligible cards after earlier picks, not the full `card-reward` pool. |
| `potion-grant-result`, `potion-grant-commit` | Follow each `potion-generation` preview in trace order. The live commit can precede the `acquired` result. Failed grants can repeat the same preview. |
| `potion-effect`, `cauldron-exemption` | Action (use, discard or trade, skip, block), counter and exemptions before and after. Exemption records show grants and expiry. |
| `dish-selection` | Endless Conveyor roll, candidate and `accepted` flag, including rejected draws. |
| `shop-card` | Requested, original, hook-modified and final rarity after eligibility fallback. Only rolled Courier restocks have counter positions. |
| `individual-card-rarity`, `rug-color` | Rarity roll and fallback. Event RNG has no Seedline counter. Lasting Candy with Rug has a separate color roll. |
| `relic-rarity`, `potion-generation` | Distinguish the rarity roll from the identity draw. |
| `orb-type` | `preview` distinguishes a proposed orb from a successful channel. |

## Mod integration

See [mod integration checks](development.md#mod-integration-checks) for isolated tests in both load orders.

- Allow altered relic/card pool sizes.
- Bypass multiplayer, Blitz, Daily, unsupported [custom-run modifiers](../design/DESIGN.md#custom-run-modifiers) and opted-out runs. On disk load, treat valid unmarked saves in scope as opted out (`seedline_inactive: true`).
- Preserve save-only modifier payloads until their owning mod consumes them before run setup. Require strict loading on Seedline envelopes, and reject unsupported modifiers added mid-run at capture.

### RitsuLib

[RitsuBridge](../src/Seedline/RitsuBridge.cs) was verified with RitsuLib 0.6.23 and 0.6.24 in both load orders on StS2 v0.115.0. Support current-schema run/player `RunSavedData` slots only (no model-attached data, slot migrations, custom piles, or third-party mod compatibility). RitsuLib does not alter Seedline's RNG or state format.

- Warn once per session on other RitsuLib versions while keeping activation and checkpoint validation enabled.
- Envelope presence must match activation (including empty envelopes); validate live slot values before setup since retained JSON can hide failed imports.
- Write captured bytes before RitsuLib's injection context, and reattach the selected payload after its primary reread.

### Auto-Anthonyology

[AutoAnthonyBridge](../src/Seedline/Compatibility/AutoAnthonyBridge.cs) targets 0.3.190. [RunModifiers](../src/Seedline/Compatibility/RunModifiers.cs) distinguishes a live modifier instance from the settings used by history. Keep the normal save eligibility rules unchanged.

- Admit balance adjustments on new single-player runs and restores with a Seedline checkpoint. Earlier inactive runs remain inactive. For floor replay, check live modifiers after admission and before the first write so the saved pool survives.
- Keep Auto-Anthonyology's adjustment planning and reward replacement rolls intact. Transfer the original occurrence and offer to successful replacements. For Pandora's Box, defer the mod's targets to the same batch as vanilla, excluding temporary Deprecated Cards with no legal replacement.
- Ignore the pool snapshot and compare only the presence of balance adjustments. Preserve both payloads in the original save and history. Play again restores the switch without copying changes from the previous deck or modifying the user's settings.
- Use the mod's native history reader for the final deck. Its snapshot omits skipped and removed cards, so capture individual definitions in comparison records and bind them only while reconstructing that card.

### Rewind

[RewindBridge](../src/Seedline/Compatibility/RewindBridge.cs) installs only when Seedline is active and Rewind 0.26.21 has loaded. Keep version-specific reflection and patch registration here. No extra DLL, save fields or packet changes are required.

- Rewind copies its combat replay for turn selection, branching and defeat recovery. Keep the latest complete packet and a frozen JSON copy of its entry in memory. Read a fresh entry only during Rewind playback after matching the exact packet and, when available, the live run ID. Run both hooks after RitsuLib’s replay payload handling.
- Rewind writes a room directly over the primary save before reconstructing the run. Check the bound run ID or opt-out marker during room and redo deserialization, before that write. Recheck the loading flag and replay behavior before supporting another Rewind build.
- Suspend Rewind before setting up a disposable replay and restore it on cleanup or launch failure. Its room-load flag blocks checkpoint writes and restores, but its run-start handlers can still reset the checkpoint directory and counters. If isolation is unavailable, reject the disposable destination before leaving the live run.
- On F9, Rewind’s indented JSON differs from Seedline’s compact snapshot, so cleanup skips [pending Crystal Sphere clues](#retry-observations). Rewind resumes from the checkpoint it deserialized before cleanup.
- Rewind takes its room snapshot before the primary travel save. F9 restores the earlier [entry IDs](#local-floor-archive) in that snapshot. The restored destination itself has no ID. Never borrow one from the discarded branch.
- Leave Fair Mode and undo accounting to Rewind. Follow the existing [reload rule](history-recording.md) when the game resumes a checkpoint.

### Modded characters

- Align rewards (including modded card pools), shops, chests, vanilla rooms/events, and vanilla enemy setup, HP, and AI.
- Sparse-pool fallbacks (missing required rarity or no eligible card for an extra Rare) are out of scope.
- Leave card shuffling, insertion, selection, copy routing, permanent-card edits, random costs, combat card/orb generation, and player-side random targeting to game/mod behavior.
