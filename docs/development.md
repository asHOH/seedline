# Development

Local build, validation, and tooling. See [Implementation](implementation.md), [Releasing](releasing.md), and [Workshop scheduler](../workers/workshop-scheduler/README.md).

## Build, validate, and deploy

Requires a .NET SDK matching [global.json](../global.json) and PowerShell 7. From the repo root:

```powershell
./scripts/verify.ps1 -GameDir 'D:/Games/Slay the Spire 2'
```

- Runs integration checks against an isolated game copy and writes `artifacts/Seedline/`.
- Flags: `-Dotnet '<dotnet.exe>'`, `-RitsuLibDir '<package>'` (see [RitsuLib status](compatibility.md#ritsulib-and-modded-characters)), `-Deploy` (close game first).
- Standalone deploy after `verify.ps1`: `./scripts/deploy.ps1 -GameDir 'D:/Games/Slay the Spire 2'`.
- Experimental macOS check (Windows host): `./scripts/check-macos.ps1 -GameDir '<Win game dir>' -MacApp '<SlayTheSpire2.app>'` (builds both Mac arches, runs Intel assembly on Windows; native Mac runtime still untested).

## Event workbook

Regenerate [docs/StS2_Events.xlsx](StS2_Events.xlsx) from `sts2-decompiled/` (ILSpyCmd 9.1.0.7988, .NET 8) using a Node runtime with `@oai/artifact-tool`:

```powershell
& '<Node with @oai/artifact-tool>' ./scripts/build-events.mjs
```

Verify output in `research/event-workbook/` before replacing `docs/StS2_Events.xlsx`; keep game sources and previews local.
