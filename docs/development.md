# Development

## Build, validate and deploy

For full verification, use Windows with Slay the Spire 2 installed, PowerShell 7 and a .NET SDK matching [global.json](../global.json). Run commands from the repository root.

```powershell
$game = 'D:/Games/Slay the Spire 2'
./scripts/verify.ps1 -GameDir $game
```

Add `-Fast` for just the Release build and foundation tests. It leaves the package unchanged and cannot be combined with `-Deploy` or `-RitsuLibDir`.

Full verification also checks formatting, runs script tests, exercises an isolated game copy and packages to `artifacts/Seedline/`. Each game check reports elapsed time and saves `game.log`, `stdout.log` and `stderr.log` beside its `result.json`.

Full verification includes the [floor replay prototype](implementation.md#floor-replay-prototype). It records a combat and a normal Continue, then restarts the isolated game to test launch failures, compare draws and finish an independent run. The first process's logs and result use the `record-` prefix. To run just this check after a Release build, use `./scripts/check-game.ps1 -GameDir $game -FloorReplay`.

- Set `-Dotnet '<dotnet.exe>'` to choose the SDK executable. Add `-RitsuLibDir '<package>'` to check [RitsuLib](implementation.md#ritsulib) in both load orders.
- Close the game before deploying. Add `-Deploy` to full verification or run `./scripts/deploy.ps1 -GameDir $game` afterward.
- On Windows, `./scripts/check-macos.ps1 -GameDir $game -MacApp '<SlayTheSpire2.app>'` builds both Mac architectures and runs the Intel assembly on Windows. Native macOS is untested.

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

## Repository files

Keep reusable checks, fixtures and route notes in `tests/`, automation in `scripts/` and studies in `research/`. Use `.cache/` for disposable game copies, downloads and profiles. Copy evidence worth keeping to `artifacts/` before cleanup.

Before removing cached game copies, stop the checks and close the inspection windows that use them, including in other worktrees. Remove `.cache/game-runtime/`, the `.cache/<suite>-host/` directories (including `.cache/comparison-ui-host/`), any custom host copies and leftover `.cache/comparison-ui-checks/<id>/host/` directories. Hard-linked files occupy space until the last link is gone.

Check Markdown links and anchors with `node scripts/check-markdown-links.mjs`. Add `--external` for HTTP and HTTPS links.

To update the [event workbook](StS2_Events.xlsx), prepare the [decompiled reference](../AGENTS.md#implementation) for the [generator’s target build](../scripts/build-events.mjs). Its `reference.json` must point to the matching game DLL. Run `node scripts/build-events.mjs` with a runtime providing `@oai/artifact-tool` and copy the workbook from `artifacts/event-workbook/` into `docs/`.
