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

Set `ForeseerDir` to embed the optional [combat](../src/Seedline.Foreseer/CombatProvider.cs) and [potion](../src/Seedline.Foreseer/Potions.cs) providers in Seedline.dll. They load after both mods initialize, use private sequences per prediction attempt and leave visibility to RF.

| Decision | Seedline coverage |
| --- | --- |
| `PickTarget` | [15 enemy targeting paths](../tests/Seedline.Checks/Foreseer/ForeseerTargets.cs). Unknown combat IDs in a choice between enemies return `Unsupported`. |
| `PickOrb` | [Chaos, The Magician and Trash to Treasure](../tests/Seedline.Checks/Foreseer/ForeseerOrbs.cs) share one sequence. Only successful random channels advance it via `OnRandomOrbChanneled`. |
| `RestockPotion` | [Courier potion and base price](../tests/Seedline.Checks/Foreseer/ForeseerRestocks.cs), including duplicates. RF applies discounts. A missing rolled rarity returns `Unsupported`. |
| `PickUniformPotion` | [Six events](../tests/Seedline.Checks/Foreseer/ForeseerEvents.cs) share [generic potion identities](../design/DESIGN.md#generation) with standard rewards. Five share a separate rarity sequence. Potion Courier's Ransack draws Uncommon without a rarity roll. |

RF handles bypassed runs, allied targets, combat for modded characters and decisions outside this table. It does not simulate Countdown. Unadapted choices such as Beat Down's attack selection can affect later predictions.

#### Build and check

In a separate checkout of [RF `913b6d1`](https://github.com/hotwords123/StS2.RandomForeseer/tree/913b6d1d7149f2874929cc60e75eae0dd8c909f5), [configure `local.props`](https://github.com/hotwords123/StS2.RandomForeseer/blob/913b6d1d7149f2874929cc60e75eae0dd8c909f5/README.en.md#build-from-source) and run `dotnet build .\RandomForeseer.csproj -c Release -o .\artifacts\build`.

Stage the built DLL, checkout manifest and [v0.20.1](https://github.com/hotwords123/StS2.RandomForeseer/releases/tag/v0.20.1) PCK in `$rf`. The release DLL lacks the API despite the matching version number. If exporting a fresh PCK, direct `dotnet publish -o` outside the installed game.

Set `$game` to StS2 v0.115.0, `$ritsu` to the complete RitsuLib 0.6.23 package and `$legacy` to the extracted RF release. Use absolute paths outside the disposable `.cache/foreseer-host`. From the Seedline root run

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

Each run starts a fresh Steam-disabled process.

- **Startup** checks that missing or outdated RF leaves the adapter unloaded. Repeat `-ForeseerLegacyDir` with `dc9c6f1` to test its partial API.
- **Baseline** disables both providers. The default run compares predictions with gameplay and checks state isolation, reloads and backend retries. Search `game.log` for `RF targeting per forecast` for paired timings and allocations.
- **UI** checks Simplified Chinese hover tips and damage indicators. Screenshots appear beside `result.json`.
- **[Workshop](https://github.com/hotwords123/StS2.RandomForeseer/blob/913b6d1d7149f2874929cc60e75eae0dd8c909f5/docs/workshop-variant-distribution.md#workshop-package-structure)** checks use `-ForeseerWorkshopDir` in both load orders. Supply a bundle with the matching dispatcher and staged DLL and PCK in `lib/0.20.1/`. Keep `ForeseerDir` set to `$rf` for compilation.

For a standalone test package, run `dotnet build src/Seedline -c Release --artifacts-path .cache/foreseer-build "-p:GameManagedDir=$game/data_sts2_windows_x86_64" "-p:ForeseerDir=$rf"`. Use only `Seedline.dll` and `Seedline.json` from `.cache/foreseer-build/bin/Seedline/release`.
