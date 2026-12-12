# Development

Local build, validation, and tooling. See [Implementation](implementation.md), [Releasing](releasing.md), and [Workshop scheduler](../workers/workshop-scheduler/README.md).

## Folder responsibilities

- `research/` is for studies that inform gameplay design.
- Keep reusable checks, fixtures and route notes in `tests/`. Put build and automation scripts in `scripts/`.
- Use `.cache/` for downloads, isolated game copies, temporary profiles and other files you can recreate.
- Use `artifacts/` for local packages, previews and results worth keeping. Copy evidence here before clearing a temporary run.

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
