# Development

Local build, validation, and tooling. See [Implementation](implementation.md), [Releasing](releasing.md), and [Workshop scheduler](../workers/workshop-scheduler/README.md).

## Folder responsibilities

- `research/` is for studies that inform gameplay design.
- Keep reusable checks, fixtures and route notes in `tests/`. Put build and automation scripts in `scripts/`.
- Use `.cache/` for downloads, isolated game copies, temporary profiles and other files you can recreate.
- Use `artifacts/` for local packages, previews and results worth keeping. Copy evidence here before clearing a temporary run.

## Offline diagnostics

The [report analyzer](../tools/Seedline.Diagnostics) reads ZIPs locally without extracting them. It needs the .NET SDK from [global.json](../global.json), no game installation. Run from the repository root.

```powershell
dotnet run --project tools/Seedline.Diagnostics -- comparison.zip
dotnet run --project tools/Seedline.Diagnostics -- full.zip --list
dotnet run --project tools/Seedline.Diagnostics -- full.zip --left 1797340859 --right 1797339016 --floor 15
```

A comparison ZIP uses the displayed order, preferring each pin over its selected floor. Use `--floor 15` to override both sides or `--floors 15 17` to compare different floors. Without a selection the analyzer scans matching same-floor rooms with recorded draws, potion checks or explicit bypasses. For a full ZIP, choose two single-player Seedline histories by start time or run ID from `--list`.

Read each finding separately. A matching draw on another floor establishes correspondence, not the reason for a timing change. Earlier unmatched encounters are route evidence, not proof of a drop check. The analyzer uses recorded checks and unique reward addresses, not RNG simulation. Expected differences require evidence of consumed checks, forcing, effective odds or exclusion. Different results with comparable evidence are unexplained, not proof of a bug. Incomplete histories, incompatible rules, ambiguous draws and missing evidence limit conclusions.

Standard and Dread may be paired. The analyzer requires complete histories with matching Ascension groups, custom modifier settings and verified game and Seedline versions for causal findings. The comparison screen can still display histories with version warnings.

Trace counts include lifecycle records. The analyzer keeps only records on the [saved path](history-recording.md#provenance-and-checkpoints) for explanations, or legacy records with zero recorded reloads and distinct run IDs. It reports records beyond a known cutoff and unverified attempts separately. It compares retained records against each attempt's saved count and warns about missing or duplicate evidence. Legacy coverage is unknown. Missing records never establish a miss. See [decision evidence](implementation.md#auditing-random-decisions).

## Build, validate, and deploy

Requires a .NET SDK matching [global.json](../global.json) and PowerShell 7. From the repo root:

```powershell
./scripts/verify.ps1 -GameDir 'D:/Games/Slay the Spire 2'
```

- Runs integration checks against an isolated game copy and writes `artifacts/Seedline/`. Each game check reports elapsed time and saves `game.log`, `stdout.log` and `stderr.log` beside its `result.json`.
- Flags: `-Dotnet '<dotnet.exe>'`, `-RitsuLibDir '<package>'` (see [RitsuLib status](compatibility.md#ritsulib-and-modded-characters)), `-Deploy` (close game first).
- Standalone deploy after `verify.ps1`: `./scripts/deploy.ps1 -GameDir 'D:/Games/Slay the Spire 2'`.
- Experimental macOS check (Windows host): `./scripts/check-macos.ps1 -GameDir '<Win game dir>' -MacApp '<SlayTheSpire2.app>'` (builds both Mac arches, runs Intel assembly on Windows; native Mac runtime still untested).
- Markdown links and anchors: `node scripts/check-markdown-links.mjs` (add `--external` to check HTTP/HTTPS targets).

To update the [event workbook](StS2_Events.xlsx), run `scripts/build-events.mjs` with a Node runtime that provides `@oai/artifact-tool`, then copy the generated workbook from `artifacts/event-workbook/` into `docs/`.
