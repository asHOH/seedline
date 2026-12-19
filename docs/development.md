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

### Random Foreseer API pilot

The [providers](../tests/Seedline.Checks/Foreseer/ForeseerProviders.cs) run only in an opt-in checks build. They cover Courier potion restocks, Sword Boomerang and a Parrying Shield continuation. The regular mod has no Foreseer dependency.

Use [RF commit dc9c6f1](https://github.com/hotwords123/StS2.RandomForeseer/tree/dc9c6f155df55314bab69baac61f284e3e0c815c) in a separate checkout. Set the game paths in `local.props` following [RF's build instructions](https://github.com/hotwords123/StS2.RandomForeseer/blob/dc9c6f155df55314bab69baac61f284e3e0c815c/README.en.md#build-from-source). From that checkout run `dotnet build .\RandomForeseer.csproj -c Release -o .\artifacts\build`. Stage the resulting DLL, the checkout's manifest and only the PCK from [v0.20.1](https://github.com/hotwords123/StS2.RandomForeseer/releases/tag/v0.20.1) together in a separate folder. The release DLL has the same version number but lacks the API. To export a new PCK with Godot, give `dotnet publish` an explicit output directory outside the installed game.

Set `$game` to StS2 v0.115.0, `$ritsu` to the complete RitsuLib 0.6.23 package and `$rf` to the directory containing `RandomForeseer.dll`, `RandomForeseer.json` and `RandomForeseer.pck`. Keep inputs outside the disposable `.cache/foreseer-host` directory. From the Seedline root run

```powershell
$packages = @{ GameDir = $game; RitsuLibDir = $ritsu; ForeseerDir = $rf }
foreach ($first in $false, $true) {
    ./scripts/check-game.ps1 @packages -ForeseerFirst:$first -ForeseerBaseline
    ./scripts/check-game.ps1 @packages -ForeseerFirst:$first
    ./scripts/check-game.ps1 @packages -ForeseerFirst:$first -ForeseerUi
}
```

Each invocation builds the checks and starts a fresh Steam-disabled process. The baseline checks for side effects and logs unadapted forecasts without requiring accuracy. The provider run checks actual outcomes, settings and continuation in a new shop after restoring a checkpoint between purchases. RF can reject a deferred encounter list while copying the run and fall back before the first decision. A separate fixture materializes that list to exercise the primary path and force a retry after a draw.

The UI run drives native focus events in a Simplified Chinese game window. It reopens the same shop from a serialized save, compares visible tips, purchases a potion and checks the damage indicators against the queued attack. It saves screenshots beside `result.json` and exits. The launcher does not drive the desktop mouse or test Workshop loading.

**Seedline next steps**

- After both mods initialize, load the embedded adapter DLL only if RF exposes the API. Test the package without RF, with pre-API RF and in both load orders.
- Keep RF types in the adapter. Share targeting, potion selection and pricing. Snapshot only relevant state per attempt without writing live traces.
- With multiple enemies, verify Juggernaut advances Parrying Shield’s targeting sequence within one preview. Compare latency and allocations with and without providers.
