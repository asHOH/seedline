# Development

Build, test and release Seedline. See [Implementation](implementation.md) for state and integration contracts.

## Build and validate

Install a .NET SDK compatible with [global.json](../global.json). In PowerShell 7, run from the repository root, replacing the example game path with your installation:

```powershell
./scripts/verify.ps1 -GameDir 'D:/Games/Slay the Spire 2'
```

Integration checks use an isolated game copy, so allow disk space for it.
Later runs reuse game files whose sizes and modification times match. Test mods and save directories are refreshed each run.

- For a portable SDK, add `-Dotnet 'path/to/dotnet.exe'`.
- To test RitsuLib integration, add `-RitsuLibDir '<complete RitsuLib package>'`. Check the [current compatibility status](compatibility.md#ritsulib) first.
- To deploy after all checks pass, close the game and add `-Deploy`.

For experimental macOS support, run `./scripts/check-macos.ps1 -GameDir '<Windows game directory>' -MacApp '<matching SlayTheSpire2.app>'` on Windows. It builds against both Mac architectures and runs the Intel Mac game assembly in a Windows host. Native startup, combat, and save/resume still need a Mac test.

`verify.ps1` writes the validated package to `artifacts/Seedline/`. Close the game, then deploy:

```powershell
./scripts/deploy.ps1 -GameDir 'D:/Games/Slay the Spire 2'
```

Follow the [activation steps](../README.md#install).

## Diagnostics

Seedline automatically retains recent reward, shuffle, selection and enemy-intent decisions (up to 8 MiB). Settings → Export diagnostics includes them with the game's logs and saves.

## Workshop subscriber history

[Hourly observations](https://github.com/asHOH/seedline/blob/stats/subscribers.csv) include current subscribers, lifetime subscriptions, Workshop views and the newest public change note's version. Blank fields mean unknown. Times are UTC except the date-only manual entry (Shanghai). To take an extra sample, [run the workflow](https://github.com/asHOH/seedline/actions/workflows/workshop-stats.yml) on `main`.

Run `./scripts/show-workshop-stats.ps1` for the latest sample's age and 1- and 7-day net subscriber changes. Each change compares the latest sample with the closest timestamp within one hour of the target.

[Rank history](https://github.com/asHOH/seedline/blob/stats/ranks.csv) records one scan per six-hour UTC window after a successful collector run. The total counts distinct Workshop listings whose Simplified Chinese title or description preview contains Han characters without kana or Hangul in that field. Rank is one plus the number with more current subscribers than Seedline.

The [Cloudflare Worker](../workers/workshop-scheduler) checks every 15 minutes and dispatches the collector if the current UTC hour has no observation. From its directory, run `npx wrangler@4 deploy` and `npx wrangler@4 secret put GITHUB_DISPATCH_TOKEN` (fine-grained token for this repository, Actions: write). Remove only GitHub’s `schedule` trigger after three consecutive UTC hours each have a `cloudflare` CSV row matched to a scheduled Worker log of `dispatched`.

## Releases

### 1. Prepare the release

Set matching versions in `src/Seedline/Seedline.json` and `src/Seedline/Seedline.csproj`. Synchronize relevant existing translations. Write the Chinese Workshop notes in `workshop/release-notes/<version>.zh-CN.txt` and translate them in `docs/releases/<version>.md` with one plain-text bullet per change. Run `./scripts/generate-workshop-notes.ps1` to generate `workshop/release-notes/<version>.en.txt`.

Run the packager from the intended source revision with only the release changes pending. It runs `verify.ps1`. Leave the changes uncommitted for review.

```powershell
./scripts/package-release.ps1 -GameDir 'D:/Games/Slay the Spire 2'
```

When releasing with verified RitsuLib support, add `-RitsuLibDir '<complete RitsuLib package>'` to validate both load orders. Standalone releases do not require RitsuLib validation.

### 2. Finalize the notes and publish

Reflect any edits to the Chinese Workshop notes in `docs/releases/<version>.md`, then regenerate the English Workshop notes. For notes-only edits, restage the Workshop upload without rebuilding the ZIP. Repackage if code, the manifest, `LICENSE`, or dependencies changed.

When publishing, commit the release changes, including the generated notes. Use the verified `artifacts/Seedline-<version>.zip` and its `.sha256` checksum for GitHub and stage the same ZIP for Workshop.

For Steam Workshop, follow the [publication workflow](../workshop/README.md). Page text and artwork sources live in `workshop/`; upload workspaces stay in ignored `artifacts/`.

With GitHub CLI authenticated for repository write access, tag the tested commit and create a draft:

```powershell
$version = (Get-Content -Raw src/Seedline/Seedline.json | ConvertFrom-Json).version
git tag -a "v$version" -m "Seedline $version"
git push origin HEAD
git push origin "v$version"
gh release create "v$version" "artifacts/Seedline-$version.zip" "artifacts/Seedline-$version.zip.sha256" --verify-tag --draft --title "Seedline $version" --notes-file "docs/releases/$version.md"
```

Check the uploaded assets and notes, then publish with `gh release edit "v$version" --draft=false --latest`. Do not reuse a published version for different binaries.
