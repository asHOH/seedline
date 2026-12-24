# Development

## Build, validate and deploy

For full verification, use Windows with Slay the Spire 2 installed, PowerShell 7 and a .NET SDK matching [global.json](../global.json). Run commands from the repository root.

```powershell
$game = 'D:/Games/Slay the Spire 2'
./scripts/verify.ps1 -GameDir $game
```

Add `-Fast` for just the Release build and foundation tests. It leaves the package unchanged and cannot be combined with `-Deploy` or `-RitsuLibDir`.

Full verification also checks formatting, runs script tests, exercises an isolated game copy and packages to `artifacts/Seedline/`. Each game check reports elapsed time and saves `game.log`, `stdout.log` and `stderr.log` beside its `result.json`.

- Set `-Dotnet '<dotnet.exe>'` to choose the SDK executable. Add `-RitsuLibDir '<package>'` to check [RitsuLib](implementation.md#ritsulib) in both load orders.
- Close the game before deploying. Add `-Deploy` to full verification or run `./scripts/deploy.ps1 -GameDir $game` afterward.
- On Windows, `./scripts/check-macos.ps1 -GameDir $game -MacApp '<SlayTheSpire2.app>'` builds both Mac architectures and runs the Intel assembly on Windows. Native macOS is untested.

## Documentation map

Keep the full rule or procedure in one place. Give other readers the summary they need and link to the details where possible.

| Topic | Readers | What belongs where |
|---|---|---|
| Getting started | Players | The [README](../README.md) covers setup, supported modes, everyday controls and bug reports. [Compatibility and saves](compatibility.md) covers other mods and save safety. |
| Workshop | Prospective and current players | [Titles](../workshop/titles.json) and [descriptions](../workshop/descriptions/) present features, limits and announced plans. [Support](../workshop/support/) explains what to send with a bug report, including when export fails. |
| Releases | Players | [Release notes](releases/) and [Workshop notes](../workshop/release-notes/) summarize player-visible changes by version. Keep ongoing instructions in the player guides. |
| Planning | Contributors and players | The [roadmap](../PLAN.md) tracks priorities, proposals and outstanding verification. See the player guides for current behavior. |
| Gameplay | Designers and developers | [Gameplay design](../design/DESIGN.md) defines rules and rationale. [Save/load](../design/SL.md) specifies reload exceptions. [Card order](../design/CARD_ORDER.md) defines how to rank cards. |
| Evidence | Designers and reviewers | [Mechanics clarifications](../.agents/MECHANICS_CLARIFICATIONS.md) document verified edge cases. The [event workbook](StS2_Events.xlsx) lists vanilla events and their conditions. [Research](../research/README.md) collects studies, methods and results. |
| UI | Designers and developers | Read [UI design](ui-design.md) first for shared principles. Keep feature-specific rules in the feature’s documentation. Explain controls in its player guide. |
| Run comparison | Players | [Run comparison and replay](history-comparison.md) explains which runs qualify, how to use the controls and what the results mean. |
| Run comparison | Developers and reviewers | [Comparison rules](comparison-rules.md) apply the player guide’s eligibility requirements and define matching, display and evidence rules. [History recording](history-recording.md) defines what to capture and how to save it. |
| Comparison UI checks | Testers | The [fixture guide](../tests/comparison-fixtures/README.md) covers scenarios and input overrides for automated and manual checks. For comparison UI changes, [inspect the result and leave one manual window open](../tests/comparison-fixtures/README.md#manual-inspection-window). Use [fixture generation](../tests/comparison-fixtures/generation.md) to create recordings. |
| Saves and integrations | Developers | [Implementation](implementation.md) defines checkpoint, diagnostic and mod integration contracts. See [mod integration checks](#mod-integration-checks) for test procedures. |
| Building and testing | Contributors | This guide covers [local builds, verification and deployment](#build-validate-and-deploy) as well as [repository files and cache cleanup](#repository-files). |
| Investigating reports | Maintainers | [Offline diagnostics](../tools/Seedline.Diagnostics/README.md) explains how to analyze reports and interpret findings without installing the game. |
| Publishing | Maintainers | [Releasing](releasing.md) covers preparation, translation and publication. [Workshop assets](../workshop/README.md) covers store materials and artwork. The [scheduler guide](../workers/workshop-scheduler/README.md) explains how to collect subscriber and ranking data. |
| Agent workflow | Coding agents | [Agent rules](../AGENTS.md) set workflow and editing constraints. |

## Mod integration checks

Build `tests/Seedline.Checks` in Release first. Set the variables below to the local package directories containing the mod manifests. Run the relevant check twice, adding `-AutoAnthonyFirst` or `-RewindFirst` on the second run.

```powershell
./scripts/check-game.ps1 -GameDir $game -AutoAnthonyDir $anthony
./scripts/check-game.ps1 -GameDir $game -RewindDir $rewind -DependencyDirs $modConfig
```

[Rewind checks](../tests/Seedline.Checks/RewindChecks.cs) invoke handlers in the engine without simulating keyboard input or writing lifetime counters. To include RitsuLib, add `-RitsuLibDir '<package>'` and optionally `-RitsuFirst`.

## Repository files

Keep reusable checks, fixtures and route notes in `tests/`, automation in `scripts/` and studies in `research/`. Use `.cache/` for disposable game copies, downloads and profiles. Copy evidence worth keeping to `artifacts/` before cleanup.

Before removing cached game copies, stop the checks and close the inspection windows that use them, including in other worktrees. Remove `.cache/game-runtime/`, the `.cache/<suite>-host/` directories (including `.cache/comparison-ui-host/`), any custom host copies and leftover `.cache/comparison-ui-checks/<id>/host/` directories. Hard-linked files occupy space until the last link is gone.

Check Markdown links and anchors with `node scripts/check-markdown-links.mjs`. Add `--external` for HTTP and HTTPS links.

To update the [event workbook](StS2_Events.xlsx), prepare the [decompiled reference](../AGENTS.md#implementation) for the [generator’s target build](../scripts/build-events.mjs). Its `reference.json` must point to the matching game DLL. Run `node scripts/build-events.mjs` with a runtime providing `@oai/artifact-tool` and copy the workbook from `artifacts/event-workbook/` into `docs/`.
