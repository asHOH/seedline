# Development

Build, validate, and deploy Seedline locally. See [Implementation](implementation.md) for state and integration contracts, [Releasing](releasing.md) for packaging and publishing, and [Workshop scheduler](../workers/workshop-scheduler/README.md) for subscriber tracking.

## Build and validate

Install a .NET SDK compatible with [global.json](../global.json). In PowerShell 7, run from the repository root with your game directory:

```powershell
./scripts/verify.ps1 -GameDir 'D:/Games/Slay the Spire 2'
```

Integration checks run against an isolated game copy, reusing game files whose sizes and modification times match while refreshing test mods and save directories each run.

- Portable SDK: add `-Dotnet 'path/to/dotnet.exe'`.
- RitsuLib integration: add `-RitsuLibDir '<complete RitsuLib package>'` (check [compatibility status](compatibility.md#ritsulib) first).
- Deploy on success: close the game and add `-Deploy`.

For experimental macOS support, run on Windows:

```powershell
./scripts/check-macos.ps1 -GameDir '<Windows game directory>' -MacApp '<matching SlayTheSpire2.app>'
```

It builds against both Mac architectures and runs the Intel Mac game assembly in a Windows host; native startup, combat, and save/resume still need a Mac test.

## Deploy

`verify.ps1` writes the validated package to `artifacts/Seedline/`. Close the game, then deploy:

```powershell
./scripts/deploy.ps1 -GameDir 'D:/Games/Slay the Spire 2'
```

## Event workbook

[docs/StS2_Events.xlsx](StS2_Events.xlsx) records v0.114.0 event and Ancient offers. To regenerate it from the current extracted `sts2-decompiled/` reference (ILSpyCmd 9.1.0.7988, .NET 8), run [scripts/build-events.mjs](../scripts/build-events.mjs) with a Node runtime that provides `@oai/artifact-tool`:

```powershell
& '<Node executable with @oai/artifact-tool>' ./scripts/build-events.mjs
```

The script uses the existing workbook as its template, verifies the reference version and DLL hash, and checks event and Ancient coverage against the extracted source. Review its export in `research/event-workbook/` before replacing `docs/StS2_Events.xlsx`; keep game sources and previews local.
