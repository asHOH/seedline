# Development

## Build, validate and deploy

For full verification, use Windows with Slay the Spire 2 installed, PowerShell 7 and a .NET SDK matching [global.json](../global.json). Run commands from the repository root.

```powershell
$game = 'D:/Games/Slay the Spire 2'
./scripts/verify.ps1 -GameDir $game
```

This builds Release, checks formatting, runs tests and exercises an isolated game copy. The package goes to `artifacts/Seedline/`. Each game check reports elapsed time and saves `game.log`, `stdout.log` and `stderr.log` beside its `result.json`.

- Set `-Dotnet '<dotnet.exe>'` to choose the SDK executable. Add `-RitsuLibDir '<package>'` to check [RitsuLib](implementation.md#ritsulib) in both load orders.
- Close the game before deploying. Add `-Deploy` to verification or run `./scripts/deploy.ps1 -GameDir $game` afterward.
- On Windows, `./scripts/check-macos.ps1 -GameDir $game -MacApp '<SlayTheSpire2.app>'` builds both Mac architectures and runs the Intel assembly on Windows. Native macOS is untested.

## Working on a feature

| Task | Start here |
|---|---|
| Change gameplay | [Gameplay rules and rationale](../design/DESIGN.md), [mechanics clarifications](../.agents/MECHANICS_CLARIFICATIONS.md) and [research](../research/README.md) |
| Change the UI | Read [UI design](ui-design.md) first. For comparison changes, [inspect the rendered result](../tests/comparison-fixtures/README.md) and leave one manual window open. |
| Change run comparison | [Player guide](history-comparison.md), [matching rules](comparison-rules.md) and [history recording](history-recording.md) |
| Investigate a report | [Offline diagnostics](../tools/Seedline.Diagnostics/README.md) requires no game installation. |
| Change saves or integrations | [State and integration contracts](implementation.md) and [mod checks](#mod-integration-checks) |
| Publish or maintain the Workshop | [Releasing](releasing.md), [Workshop assets](../workshop/README.md) and [scheduler](../workers/workshop-scheduler/README.md) |

## Mod integration checks

Build `tests/Seedline.Checks` in Release first. Set the variables below to the local package directories containing the mod manifests. Run the relevant check twice, adding `-AutoAnthonyFirst` or `-RewindFirst` on the second run.

```powershell
./scripts/check-game.ps1 -GameDir $game -AutoAnthonyDir $anthony
./scripts/check-game.ps1 -GameDir $game -RewindDir $rewind -DependencyDirs $modConfig
```

[Rewind checks](../tests/Seedline.Checks/RewindChecks.cs) invoke handlers in the engine without simulating keyboard input or writing lifetime counters. To include RitsuLib, add `-RitsuLibDir '<package>'` and optionally `-RitsuFirst`.

### Random Foreseer API pilot

Set `ForeseerDir` to embed the optional [combat](../src/Seedline.Foreseer/CombatProvider.cs) and [potion](../src/Seedline.Foreseer/Potions.cs) providers in Seedline.dll. They require RF API `0.1`, load after both mods initialize, use private sequences per prediction attempt and leave visibility to RF.

| Decision | Seedline coverage |
| --- | --- |
| `PickTarget` | [15 enemy targeting paths](../tests/Seedline.Checks/Foreseer/ForeseerTargets.cs). Unknown combat IDs in a choice between enemies return `Unsupported`. |
| `PickOrb` | [Chaos, The Magician and Trash to Treasure](../tests/Seedline.Checks/Foreseer/ForeseerOrbs.cs) share one sequence. Only successful random channels advance it via `OnRandomOrbChanneled`. |
| `RestockPotion` | [Courier potion and base price](../tests/Seedline.Checks/Foreseer/ForeseerRestocks.cs), including duplicates. RF applies discounts. A missing rolled rarity returns `Unsupported`. |
| `PickUniformPotion` | [Six events](../tests/Seedline.Checks/Foreseer/ForeseerEvents.cs) share [generic potion identities](../design/DESIGN.md#generation) with standard rewards. Five share a separate rarity sequence. Potion Courier's Ransack draws Uncommon without a rarity roll. |
| `PickRandomPotion`, `OnRandomPotionProcured` | [Alchemize and Entropic Brew](../tests/Seedline.Checks/Foreseer/ForeseerPotionGrants.cs) share a sequence that advances on acquisition. Brew previews extra slots on a fork. |
| `ProcureRandomPotions` | [Alchemical Coffer and Phial Holster](../tests/Seedline.Checks/Foreseer/ForeseerPotionGrants.cs) draw from the ordinary reward sequence. Only successful grants advance it and exclude duplicates within the batch. |
| `RollPotionReward` | [Punch Off](../tests/Seedline.Checks/Foreseer/ForeseerPotionRewards.cs) draws its extra potion after any ordinary combat potion. Forced drops skip the roll. |
| `PickPotionReward` | [Cauldron, Lost Coffer, Tiny Mailbox, Whispering Hollow and War Historian Repy](../tests/Seedline.Checks/Foreseer/ForeseerPotionRewards.cs) draw once per offer from the standard rarity sequence. Repeats are allowed. |

RF handles bypassed runs, allied targets, enemy targeting and orb generation for modded characters and decisions outside this table. It does not simulate Countdown. Unadapted choices such as Beat Down's attack selection can affect later predictions.

When Random Foreseer's clairvoyance reveals the [Crystal Sphere](../tests/Seedline.Checks/Foreseer/ForeseerCrystalSphere.cs) board through the fog, Seedline [locks the layout and card rarities](../design/SL.md#crystal-sphere).

#### Build and check

In a separate checkout of [RF `759c0f8`](https://github.com/hotwords123/StS2.RandomForeseer/tree/759c0f8d049d2e2f549d9efedad9b17750daafd9), [configure `local.props`](https://github.com/hotwords123/StS2.RandomForeseer/blob/759c0f8d049d2e2f549d9efedad9b17750daafd9/README.en.md#build-from-source) and run `dotnet build .\RandomForeseer.csproj -c Release -o .\artifacts\build`.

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

- **Startup** checks that the adapter stays unloaded without RF or `ApiVersion`. Repeat `-ForeseerLegacyDir` with `5eee062`.
- **Baseline** disables both providers. The default run compares predictions with gameplay and checks state isolation, reloads and backend retries. Search `game.log` for `RF targeting per forecast` for paired timings and allocations.
- **UI** checks Simplified Chinese hover tips and damage indicators. Screenshots appear beside `result.json`.
- **[Workshop](https://github.com/hotwords123/StS2.RandomForeseer/blob/759c0f8d049d2e2f549d9efedad9b17750daafd9/docs/workshop-variant-distribution.md#workshop-package-structure)** checks use `-ForeseerWorkshopDir` in both load orders. Supply a bundle with the matching dispatcher and staged DLL and PCK in `lib/0.20.1/`. Keep `ForeseerDir` set to `$rf` for compilation.

For a standalone test package, run `dotnet build src/Seedline -c Release --artifacts-path .cache/foreseer-build "-p:GameManagedDir=$game/data_sts2_windows_x86_64" "-p:ForeseerDir=$rf"`. Use only `Seedline.dll` and `Seedline.json` from `.cache/foreseer-build/bin/Seedline/release`.

## Repository files

Keep reusable checks, fixtures and route notes in `tests/`, automation in `scripts/` and studies in `research/`. Use `.cache/` for disposable game copies, downloads and profiles. Copy evidence worth keeping to `artifacts/` before cleanup.

Check Markdown links and anchors with `node scripts/check-markdown-links.mjs`. Add `--external` for HTTP and HTTPS links.

To update the [event workbook](StS2_Events.xlsx), prepare the [decompiled reference](../AGENTS.md#implementation) for the [generator’s target build](../scripts/build-events.mjs). Its `reference.json` must point to the matching game DLL. Run `node scripts/build-events.mjs` with a runtime providing `@oai/artifact-tool` and copy the workbook from `artifacts/event-workbook/` into `docs/`.
