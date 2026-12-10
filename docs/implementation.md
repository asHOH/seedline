# Implementation

State and integration contracts for developers. See [Development](development.md) for local build and validation, and [Releasing](releasing.md) for publishing.

## State and checkpoints

### State ownership

| Owner | State |
|---|---|
| `RunCheckpoints` | Snapshots counters, supplies, selection clocks, event state and removed-card history. |
| `CombatStateScope` | Transient combat state rebuilt from checkpoints. |
| `CardOccurrences` | Binds logical card records to physical objects. |
| `CardOffers` | Tracks offers and key assignment. |
| `CardHistory` | Stores frozen removals. |

Append saved card metadata after ordinary property IDs and before bit widths finalize so solo checksums and replays preserve it without shifting ordinary IDs. Exclude this local metadata from the multiplayer hash.

### Checkpoint contract

Store vanilla, Seedline and required RitsuLib state in one checkpoint at the [modded save path](compatibility.md#saves), following the [saved-state guarantees](../design/DESIGN.md#saved-state).

#### Capture and restore

- Capture freezes all payloads.
- Restore independent state copies, preserving parent-event reconstruction.
- Reload-count rewrites preserve the loaded snapshot.

#### Loading and recovery

- Load all payloads from the same primary or backup.
- Recover from a complete backup only when the primary is missing, empty or has malformed JSON syntax.
- Detecting or repairing a saved supply marker whose eligible identities cannot occur in its supply is out of scope (no reachable path).

#### Failure handling

- Reject missing/incompatible required state, invalid run data or incompatible game version/setup, preserving files.
- Required capture/write/restore failures abort, preserving prior checkpoints.
- Emit `Saved` only after successful writing.

#### Save files and cloud operations

Delegate discovery, deletion, completed-run cleanup and cloud operations to game facilities. Ordinary cloud writes exclude `.backup`. Single-file `CloudSaveStore.OverwriteCloudWithLocal` bypasses backup/repair filtering. Cloud save handling is covered by simulated tests; live Steam Cloud sync remains unverified.

### Run history

Mark newly recorded Seedline histories with the optional `seedline` JSON boolean, using captured checkpoint state to identify activation.

See [Run history recording](history-recording.md) for the schema and capture hooks, and [Run comparison behavior](history-comparison.md) for how to interpret the records.

### Diagnostics

Retain recent reward, shuffle, selection, and enemy-intent decisions in a rolling buffer (up to 8 MiB). **Settings → Seedline diagnostics → Export diagnostics** bundles them with the game's logs and saves.

## Mod integration

Allow altered relic and card pool sizes.

Bypass multiplayer, Blitz, Daily, unsupported [custom-run modifiers](../design/DESIGN.md#custom-run-modifiers) and seeded runs explicitly started without Seedline. The last case uses a vanilla run save with `seedline_inactive: true`; an absent Seedline checkpoint alone does not opt out a supported run.

- Preserve save-only modifier payloads until their owning mod consumes them before run setup.
- Seedline envelopes require strict loading.
- Reject unsupported modifiers added mid-run at capture.

### RitsuLib

Support current-schema run/player `RunSavedData` slots. Exclude model-attached data, slot migrations, custom pile behavior and compatibility with other mods.

RitsuLib does not change Seedline's RNG behavior or state format.

#### Activation and validation

- Warn once per session on untested RitsuLib versions while keeping checkpoint validation enabled.
- Activation and checkpoint validation remain required.
- Envelope presence must match activation, including empty envelopes.
- Validate live slot values before setup because retained JSON can conceal failed imports.

#### Payload integration

- Write captured bytes before RitsuLib's injection context.
- Reattach the selected payload after its primary reread.

### Modded characters

- Retain alignment for rewards (including card offers from their pools), shops, chests, vanilla rooms/events, and vanilla enemy setup, HP and AI.
- Fallbacks for sparse modded card pools are out of scope when a supplementary reward lacks a card of the required rarity or an extra Rare has no eligible card to replace.
- Leave card shuffling, insertion, selection, copy routing, changes to existing permanent cards, random costs, combat card generation, orb generation and player-side random targeting to game/mod behavior.
