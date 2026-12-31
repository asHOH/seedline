# Development

## Build, validate and deploy

For full verification, use Windows with Slay the Spire 2 installed, PowerShell 7 and a .NET SDK matching [global.json](../global.json). Run commands from the repository root.

```powershell
$game = 'D:/Games/Slay the Spire 2'
./scripts/verify.ps1 -GameDir $game
```

Add `-Fast` for just the Release build and foundation tests. It leaves the package unchanged and cannot be combined with `-Deploy` or `-RitsuLibDir`.

Full verification also checks formatting, runs script tests, exercises an isolated game copy and packages to `artifacts/Seedline/`. Each game check reports elapsed time and saves `game.log`, `stdout.log` and `stderr.log` beside its `result.json`.

Full verification includes a [floor replay](implementation.md#floor-replay) check. It records a combat and a normal Continue, then restarts the isolated game to test launch failures, compare draws and finish an independent run. The first process's logs and result use the `record-` prefix. To run just this check after a Release build, use `./scripts/check-game.ps1 -GameDir $game -FloorReplay`.

To test Act 4 Heart, add `-DependencyDirs '<Act 4 Heart package directory>'` to the `-FloorReplay` command. Confirm `record-result.json` includes “an Act 1 replay preserves The Ending without an Ancient” so a missing mod can’t pass unnoticed.

- Set `-Dotnet '<dotnet.exe>'` to choose the SDK executable. Add `-RitsuLibDir '<package>'` to check [RitsuLib](implementation.md#ritsulib) in both load orders.
- Close the game before deploying. Add `-Deploy` to full verification or run `./scripts/deploy.ps1 -GameDir $game` afterward.
- On Windows, `./scripts/check-macos.ps1 -GameDir $game -MacApp '<SlayTheSpire2.app>'` builds both Mac architectures and runs the Intel assembly on Windows. Native macOS is untested.

### Experimental Android check

Run `./scripts/package-release.ps1 -GameDir $game` in place of `verify.ps1` above. It runs full verification and creates `artifacts/Seedline-<version>.zip` without publishing. [Import the ZIP](../README.md#install) into an isolated Sts2MobileLauncher profile with only Seedline enabled. The launcher can list a mod even if its initializer failed.

1. Start a standard solo Ironclad run at Ascension 0. Keep the ten-card starting deck and avoid draw modifiers. Look for **Replay from room…** on the map, then end turns in the first combat without playing cards. The draw pile should be empty before turn three.
2. In the app’s `files/logs/seedline/decisions.jsonl`, find the new `run-start`. Match its session and run IDs to two `shuffle` records in the same combat, first `opening=true` and then `opening=false`. Compare the first five cards of each order with the hands on turns one and three respectively. If the log rotated, use the merged trace in **Full diagnostics**.
3. Save and quit during that combat. Restart the app and choose Continue. In a new trace session, check that `checkpoint-restore` matches the run and boundary of the last `checkpoint-written` before quitting, with the reload count increased by one. The next opening `shuffle` for that run should repeat the original order.
4. Finish the fight, compare the offer with `card-reward` and take a card. Enter another room and record the saved run ID, checkpoint, progress and history.
5. From the map, replay an earlier visit with **Do not save**. Make a different choice and travel to another room before force-stopping the app. Before continuing, verify that the original save, progress and history are unchanged. Continue should return to the original checkpoint.
6. Replay a room again, this time saving to an empty profile. The occupied slot should be unavailable. Resume the new replay and check that a different choice persists there without changing the original save.
7. Finish the saved replay past floor 1. Once **Compendium** is unlocked, export the run from Run History and import the file. Check that the checkpoint counts match.
8. Using touch, choose **Play again** on the import and save to a free profile. Toggle **Full route** on the map and leave **Compare** on. After victory or defeat past floor 1, open the comparison from the results and pin a room. [Export diagnostics](../README.md#saves--issues) and open the ZIP outside the app.

## Documentation map

Keep each rule or procedure in one place. Summarize for other readers and link where possible.

| Topic | Readers | What belongs where |
|---|---|---|
| Getting started | Players | [README](../README.md) — setup, supported modes, controls and bug reports. [Compatibility and saves](compatibility.md) — other mods and save safety. |
| Workshop | Prospective and current players | [Titles](../workshop/titles.json) and [descriptions](../workshop/descriptions/) — features, limits and announced plans. [Support](../workshop/support/) — what to send, including when export fails. |
| Releases | Players | [Release notes](releases/) and [Workshop notes](../workshop/release-notes/) — player-visible changes by version. |
| Planning | Contributors and players | [Roadmap](../PLAN.md) — priorities, proposals and outstanding verification. |
| Gameplay | Designers and developers | [Rules and rationale](../design/DESIGN.md) · [Reload exceptions](../design/SL.md) · [Card processing order](../design/CARD_ORDER.md) |
| Evidence | Designers and reviewers | [Mechanics clarifications](../.agents/MECHANICS_CLARIFICATIONS.md) · [Vanilla events and conditions](StS2_Events.xlsx) · [Research methods and results](../research/README.md) |
| UI | Designers and developers | [UI design](ui-design.md) — shared principles. Feature docs cover screen-specific rules. Player guides explain controls. |
| Run comparison | Players | [Run comparison and replay](history-comparison.md) — eligibility, controls and interpreting results. |
| Run comparison | Developers and reviewers | [Comparison rules](comparison-rules.md) — matching, display and evidence. [History recording](history-recording.md) — what to capture and how to save it. |
| Comparison UI checks | Testers | [Scenarios and input overrides](../tests/comparison-fixtures/README.md) · [Manual inspection](../tests/comparison-fixtures/README.md#manual-inspection-window) · [SpireAdvisor fixture generation](../tests/comparison-fixtures/generation.md) |
| Saves and integrations | Developers | [Checkpoint, diagnostic and mod integration contracts](implementation.md) · [Mod integration checks](#mod-integration-checks) |
| Building and testing | Contributors | [Local builds, verification and deployment](#build-validate-and-deploy) · [Repository files and cache cleanup](#repository-files) |
| Investigating reports | Maintainers | [Offline diagnostics](../tools/Seedline.Diagnostics/README.md) — analyzing reports without a game installation. |
| Publishing | Maintainers | [Release preparation, translation and publication](releasing.md) · [Workshop assets](../workshop/README.md) · [Subscriber and ranking data collection](../workers/workshop-scheduler/README.md) |
| Agent workflow | Coding agents | [Workflow and editing constraints](../AGENTS.md) |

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
| `ProcureRandomPotions` | [Alchemical Coffer and Phial Holster](../tests/Seedline.Checks/Foreseer/ForeseerPotionGrants.cs) draw from the ordinary reward sequence. Only successful grants advance it and exclude duplicates within the batch. RF v0.21.3's [fallback for relic pickups](https://github.com/hotwords123/StS2.RandomForeseer/blob/v0.21.3/RandomForeseerCode/OutOfCombat/RelicPickupPrediction.cs) bypasses this provider if the simulation fails. |
| `RollPotionReward` | [Punch Off](../tests/Seedline.Checks/Foreseer/ForeseerPotionRewards.cs) draws its extra potion after any ordinary combat potion. Forced drops skip the roll. |
| `PickPotionReward` | [Cauldron, Lost Coffer, Tiny Mailbox, Whispering Hollow and War Historian Repy](../tests/Seedline.Checks/Foreseer/ForeseerPotionRewards.cs) draw once per offer from the standard rarity sequence. Repeats are allowed. |

RF handles bypassed runs, allied targets, enemy targeting and orb generation for modded characters and decisions outside this table. It does not simulate Countdown. Unadapted choices such as Beat Down's attack selection can affect later predictions.

When Random Foreseer's clairvoyance reveals the [Crystal Sphere](../tests/Seedline.Checks/Foreseer/ForeseerCrystalSphere.cs) board through the fog, Seedline [locks the layout and card rarities](../design/SL.md#crystal-sphere).

#### Build and check

Extract [RF v0.21.3](https://github.com/hotwords123/StS2.RandomForeseer/releases/tag/v0.21.3) into `$rf` and [v0.20.1](https://github.com/hotwords123/StS2.RandomForeseer/releases/tag/v0.20.1) into `$legacy`. Each directory should contain the DLL, PCK and manifest. The checks call RF's internal prediction methods, so use the specified release even if another build exposes the same [public API](https://github.com/hotwords123/StS2.RandomForeseer/tree/v0.21.3/RandomForeseerCode/Api).

Set `$game` to StS2 v0.115.0 and `$ritsu` to the complete RitsuLib 0.6.24 package. Use absolute paths outside the disposable `.cache/foreseer-host`. From the Seedline root run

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

- **Startup** checks that the adapter stays unloaded without RF or `ApiVersion`. To test providers without a version property, [build RF `5eee062`](https://github.com/hotwords123/StS2.RandomForeseer/blob/5eee062617966fdc5f30008ac373edecb4304c79/README.en.md#build-from-source), replace only the DLL in a copy of `$legacy` and pass that copy to `-ForeseerLegacyDir`.
- **Baseline** disables both providers. The default run compares predictions with gameplay and checks state isolation, reloads and backend retries. Search `game.log` for `RF targeting per forecast` for paired timings and allocations.
- **UI** checks Simplified Chinese hover tips and damage indicators. Screenshots appear beside `result.json`.
- **[Workshop](https://github.com/hotwords123/StS2.RandomForeseer/blob/v0.21.3/docs/workshop-variant-distribution.md#workshop-package-structure)** checks use `-ForeseerWorkshopDir` in both load orders. Supply the bundle root containing the dispatcher and `mod-variants.manifest`, with the release DLL and PCK in `lib/0.21.3/`. Keep `ForeseerDir` set to `$rf` for compilation.

For a standalone test package, run `dotnet build src/Seedline -c Release --artifacts-path .cache/foreseer-build "-p:GameManagedDir=$game/data_sts2_windows_x86_64" "-p:ForeseerDir=$rf"`. Use only `Seedline.dll` and `Seedline.json` from `.cache/foreseer-build/bin/Seedline/release`.

## Repository files

Keep reusable checks, fixtures and route notes in `tests/`, automation in `scripts/` and studies in `research/`. Use `.cache/` for disposable game copies, downloads and profiles. Copy evidence worth keeping to `artifacts/` before cleanup.

Before removing cached game copies, stop the checks and close the inspection windows that use them, including in other worktrees. Remove `.cache/game-runtime/`, the `.cache/<suite>-host/` directories (including `.cache/comparison-ui-host/`), any custom host copies and leftover `.cache/comparison-ui-checks/<id>/host/` directories. Hard-linked files occupy space until the last link is gone.

Check Markdown links and anchors with `node scripts/check-markdown-links.mjs`. Add `--external` for HTTP and HTTPS links.

To update the [event workbook](StS2_Events.xlsx), prepare the [decompiled reference](../AGENTS.md#implementation) for the [generator’s target build](../scripts/build-events.mjs). Its `reference.json` must point to the matching game DLL. Run `node scripts/build-events.mjs` with a runtime providing `@oai/artifact-tool` and copy the workbook from `artifacts/event-workbook/` into `docs/`.
