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

Passing `ForeseerDir` embeds the [targeting](../src/Seedline.Foreseer/Targets.cs) and [Courier potion](../src/Seedline.Foreseer/Potions.cs) providers in Seedline.dll. The adapter loads only after both mods initialize and RF exposes the combat and run provider APIs. Ordinary builds omit it. RF controls when to show predictions. Bypassed runs keep RF's own predictions.

The targeting provider handles all 15 random enemy targeting paths RF sends to providers on this revision. It snapshots [four targeting sequences](../design/DESIGN.md#random-enemy-targets) and matches candidates by combat ID. A choice between enemies with an unknown ID returns `Unsupported`. Allies and modded characters retain RF targeting. Countdown is tested on the Seedline side only. RF does not simulate its trigger. A correct target does not guarantee an earlier random decision was correct, such as which attack Beat Down selected.

For `RestockPotion`, each prediction attempt copies [Courier's rarity and identity sequences](../design/DESIGN.md#generation) and uses the gameplay draw and base price calculation without recording decisions. Existing stock can reappear. RF applies price modifiers once. A missing rolled rarity returns `Unsupported`. This also covers shops for modded characters, where Seedline still controls potion stock. Other potion predictions and card and relic restocks remain with RF.

Use [RF commit 913b6d1](https://github.com/hotwords123/StS2.RandomForeseer/tree/913b6d1d7149f2874929cc60e75eae0dd8c909f5) in a separate checkout. Set the game paths in `local.props` following [RF's build instructions](https://github.com/hotwords123/StS2.RandomForeseer/blob/913b6d1d7149f2874929cc60e75eae0dd8c909f5/README.en.md#build-from-source). From that checkout run `dotnet build .\RandomForeseer.csproj -c Release -o .\artifacts\build`. Stage the resulting DLL, the checkout's manifest and only the PCK from [v0.20.1](https://github.com/hotwords123/StS2.RandomForeseer/releases/tag/v0.20.1) together in a separate folder. The release DLL has the same version number but lacks the API. To export a new PCK with Godot, give `dotnet publish` an explicit output directory outside the installed game.

Set `$game` to StS2 v0.115.0, `$ritsu` to the complete RitsuLib 0.6.23 package, `$rf` to the staged prototype and `$legacy` to the extracted v0.20.1 release. Use absolute paths outside the disposable `.cache/foreseer-host` directory. From the Seedline root run

```powershell
$packages = @{ GameDir = $game; RitsuLibDir = $ritsu; ForeseerDir = $rf }
./scripts/check-game.ps1 @packages -ForeseerAbsent
./scripts/check-game.ps1 @packages -ForeseerLegacyDir $legacy
foreach ($first in $false, $true) {
    ./scripts/check-game.ps1 @packages -ForeseerFirst:$first -ForeseerBaseline
    ./scripts/check-game.ps1 @packages -ForeseerFirst:$first
    ./scripts/check-game.ps1 @packages -ForeseerFirst:$first -ForeseerUi
}
```

Each invocation builds the checks and starts a fresh Steam-disabled process. The first two confirm the adapter stays unloaded. The baseline removes both registered factories and logs unadapted forecasts. The provider run checks [RF's target sources](../tests/Seedline.Checks/Foreseer/ForeseerTargets.cs) against an independent calculation and compares Sword Boomerang and Juggernaut through Parrying Shield with actual play. Search `game.log` for `RF targeting per forecast` for paired timings and allocations without test instrumentation.

Shop checks reload between purchases and force a backend retry after a successful draw. The retry must reproduce the potion and price with a fresh provider. `Unsupported` must omit the offer without retrying.

The UI run drives native focus events in a Simplified Chinese game window. It reopens the same shop from a serialized save, compares visible tips, purchases a potion and checks the damage indicators against the queued attack. It saves screenshots beside `result.json` and exits.

For [Workshop loading](https://github.com/hotwords123/StS2.RandomForeseer/blob/913b6d1d7149f2874929cc60e75eae0dd8c909f5/docs/workshop-variant-distribution.md#workshop-package-structure), rerun the provider checks in both orders with `-ForeseerWorkshopDir` pointing to the bundle root. Use the dispatcher built from the same revision and put the prototype DLL and PCK in `lib/0.20.1/`. Keep `ForeseerDir` pointed at the matching standalone package for compilation.

For a standalone test package, run `dotnet build src/Seedline -c Release --artifacts-path .cache/foreseer-build "-p:GameManagedDir=$game/data_sts2_windows_x86_64" "-p:ForeseerDir=$rf"`. Use only `Seedline.dll` and `Seedline.json` from `.cache/foreseer-build/bin/Seedline/release`.
