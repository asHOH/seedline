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

## Repository files

Keep reusable checks, fixtures and route notes in `tests/`, automation in `scripts/` and studies in `research/`. Use `.cache/` for disposable game copies, downloads and profiles. Copy evidence worth keeping to `artifacts/` before cleanup.

Before removing cached game copies, stop the checks and close the inspection windows that use them, including in other worktrees. Remove `.cache/game-runtime/`, the `.cache/<suite>-host/` directories (including `.cache/comparison-ui-host/`), any custom host copies and leftover `.cache/comparison-ui-checks/<id>/host/` directories. Hard-linked files occupy space until the last link is gone.

Check Markdown links and anchors with `node scripts/check-markdown-links.mjs`. Add `--external` for HTTP and HTTPS links.

To update the [event workbook](StS2_Events.xlsx), prepare the [decompiled reference](../AGENTS.md#implementation) for the [generator’s target build](../scripts/build-events.mjs). Its `reference.json` must point to the matching game DLL. Run `node scripts/build-events.mjs` with a runtime providing `@oai/artifact-tool` and copy the workbook from `artifacts/event-workbook/` into `docs/`.
