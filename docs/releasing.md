# Releasing

Package, publish, and maintain Seedline releases on GitHub and Steam Workshop. See [Development](development.md) for local build and validation commands.

## 1. Prepare the release

1. Set matching versions in `src/Seedline/Seedline.json` and `src/Seedline/Seedline.csproj`.
2. Synchronize relevant existing translations.
3. Write the Chinese Workshop notes in `workshop/release-notes/<version>.zh-CN.txt`, translate them into `docs/releases/<version>.md` with one plain-text bullet per change, and run `./scripts/generate-workshop-notes.ps1` to generate `workshop/release-notes/<version>.en.txt`.
4. Run the packager from the intended source revision with only the release changes pending (it runs `verify.ps1`). Leave the changes uncommitted for review.

```powershell
./scripts/package-release.ps1 -GameDir 'D:/Games/Slay the Spire 2'
```

When releasing with verified RitsuLib support, add `-RitsuLibDir '<complete RitsuLib package>'` to validate both load orders. Standalone releases do not require RitsuLib validation.

## 2. Finalize notes and publish

Reflect any edits to the Chinese Workshop notes in `docs/releases/<version>.md`, then regenerate `workshop/release-notes/<version>.en.txt`. For notes-only edits, restage the Workshop upload without rebuilding the ZIP. Repackage if code, the manifest, `LICENSE`, or dependencies changed.

Commit the release changes, including the generated notes. Use the verified `artifacts/Seedline-<version>.zip` and its `.sha256` checksum for GitHub, and stage the same ZIP for Workshop. Do not reuse a published version for different binaries.

### GitHub release

With GitHub CLI authenticated for repository write access, tag the tested commit and create a draft:

```powershell
$version = (Get-Content -Raw src/Seedline/Seedline.json | ConvertFrom-Json).version
git tag -a "v$version" -m "Seedline $version"
git push origin HEAD
git push origin "v$version"
gh release create "v$version" "artifacts/Seedline-$version.zip" "artifacts/Seedline-$version.zip.sha256" --verify-tag --draft --title "Seedline $version" --notes-file "docs/releases/$version.md"
```

Check the uploaded assets and notes, then publish with `gh release edit "v$version" --draft=false --latest`.

### Steam Workshop

Page text and artwork sources live in [workshop/](../workshop/README.md); upload workspaces stay in ignored `artifacts/`.

1. Stage the upload from the repo root: `./scripts/prepare-workshop.ps1` (add `-Update` for existing items using `workshop/mod_id.txt`; add `-IncludeGallery` to synchronize previews and delete missing images).
2. With Steam running, upload using `.tools/sts2-mod-uploader/v0.2.0/ModUploader.exe upload -w <workspace>`.
3. Save any newly generated `mod_id.txt` in `workshop/`. `-Update` preserves online text and visibility while resending thumbnail and dependencies.

Operational notes:

- **Moderator review:** Steam may hold submitted updates for moderator approval while subscribers receive the last approved version. Report "submitted, awaiting moderator approval" when review is pending, and check submission status before retrying after an upload error.
- **Branch bounds:** Each release targets `public-beta` via `minBranch` and `maxBranch` in `workshop.json`. If the uploader logs `Failed to set required game versions!`, it still submits the update; set both bounds manually in Workshop Change Notes.
- **Languages:** Uploader v0.2.0 writes English page text only; change notes are bilingual.

### Updating Workshop page text

To update localized titles and descriptions without changing binaries, visibility, or release notes, edit `workshop/titles.json`, `workshop/descriptions/english.bbcode`, and `workshop/descriptions/schinese.bbcode`, then run with Steam signed in:

```powershell
./scripts/update-workshop-descriptions.ps1 -GameDir 'D:/Games/Slay the Spire 2'
```

This uploads both languages unconditionally without diffing unchanged text. Keep local text synchronized with online edits. QQ placeholders are acceptable privately. Keep the Bilibili video link in the Chinese description only, as the video relies on Chinese narration and memes.
