# Releasing

Package and publish Seedline to GitHub and Steam Workshop. See [Development](development.md) for local builds.

## 1. Prepare

1. Bump matching versions in `src/Seedline/Seedline.json` and `src/Seedline/Seedline.csproj`; sync relevant translations.
2. Review the net diff against the previous release tag for [comparison compatibility](history-comparison.md#partner-selection). If the update can change same-seed outcomes or how recorded rewards correspond across runs, add the new version to `comparisonBoundaries` in [RunComparisonData.cs](../src/Seedline/RunComparisonData.cs) with a brief reason. UI changes and extra history details alone need no boundary. Check the previous and new versions in [RunComparisonDataTests.cs](../tests/Seedline.Tests/RunComparisonDataTests.cs) and verify the expected warning behavior.
3. Write [release notes](#release-notes) in `workshop/release-notes/<version>.zh-CN.txt`. Translate each change into one plain-text bullet in `docs/releases/<version>.md`, preserving the Chinese order and level of detail. Run `./scripts/generate-workshop-notes.ps1`.
4. Package with only release changes pending (runs `verify.ps1`; leave uncommitted for review; add `-RitsuLibDir '<package>'` when releasing with verified RitsuLib support):

```powershell
./scripts/package-release.ps1 -GameDir 'D:/Games/Slay the Spire 2'
```

Keep `artifacts/Seedline-<version>.zip.build.json` local. It records the pre-commit revision, input and archive hashes, and verification output.

### Release notes

Use the [0.2.16 Chinese notes](../workshop/release-notes/0.2.16.zh-CN.txt) as a style reference. Summarize what changed for players since the last release, usually in one short sentence per change.

- Lead with the main new features. Keep related changes together, such as replay and cross-profile comparison, or the HP chart improvements and the fix for shifting inventories.
- Announce a new feature in familiar game terms and stop there. “复盘时可选择使用其他存档。” is enough. Leave options, instructions and edge cases to the README.
- Summarize related visual tweaks in one line. For a bug fix, name the symptom players will recognize. Mention consequences players need to know, such as “恢复提示” clearing the saved replay choice.

## 2. Publish

Sync Chinese note edits to `docs/releases/<version>.md` and rerun `generate-workshop-notes.ps1` (notes-only edits only need Workshop restaging; code/manifest/`LICENSE`/dependency changes require repackaging; never reuse a published version). Commit all release changes, then publish `artifacts/Seedline-<version>.zip` and `.sha256`:

### GitHub

```powershell
$v = (Get-Content -Raw src/Seedline/Seedline.json | ConvertFrom-Json).version
git tag -a "v$v" -m "Seedline $v"
git push origin HEAD "v$v"
gh release create "v$v" "artifacts/Seedline-$v.zip" "artifacts/Seedline-$v.zip.sha256" --verify-tag --draft --title "Seedline $v" --notes-file "docs/releases/$v.md"
gh release edit "v$v" --draft=false --latest  # after verifying assets and notes
```

### Steam Workshop

Sources live in [workshop/](../workshop/README.md); upload workspaces stay in ignored `artifacts/`.

1. Stage: `./scripts/prepare-workshop.ps1` (`-Update` reuses `workshop/mod_id.txt` and keeps online text/visibility; `-IncludeGallery` syncs previews and deletes missing images).
2. With Steam running, upload updates with `./scripts/upload-workshop-update.ps1 -Workspace <workspace> -GameDir 'D:/Games/Slay the Spire 2'`. If staged with `-Archive`, pass the same argument here. For initial publication use `.tools/sts2-mod-uploader/v0.2.0/ModUploader.exe upload -w <workspace>` and save the new `mod_id.txt` in `workshop/`.
3. Verify published files (optional): `./scripts/verify-workshop-download.ps1 -GameDir 'D:/Games/Slay the Spire 2'` downloads the Workshop item via Steam and checks SHA-256 hashes against `artifacts/Seedline-<version>.zip` (or `-Archive <zip>`).

- **Early verification (Windows, PowerShell 7).** The script records the public revision before submission. When ModUploader starts committing, the script checks for a newer public timestamp, waiting 1.5 seconds between attempts. It fetches the latest bilingual notes while downloading the files. Verification requires matching public and installed timestamps and sizes, matching notes, and file hashes matching both the staged content and release ZIP.
- **After early verification.** ModUploader can still be running when the command returns. Keep the workspace intact and check the printed `upload-*.log` there for late errors or branch warnings. The log timestamps uploader progress and exit. The command prints timestamps for verification milestones.
- **Fallback.** Without an initial public revision or commit status, the script waits for ModUploader. If ModUploader succeeds first, the script reports that independent verification did not complete. On timeout it finishes any check in progress and rechecks stale results without resubmitting. If verification fails, check publication and moderation before retrying.
- **Review:** Steam may hold updates for moderator approval (report "submitted, awaiting moderator approval"); check status before retrying on error.
- **Branch bounds:** `workshop.json` targets `public-beta` via `minBranch`/`maxBranch`. On `Failed to set required game versions!`, the upload still succeeds — set bounds in Workshop Change Notes.
- **Languages:** Uploader v0.2.0 writes English page text only; change notes are bilingual.

### Store metadata updates

Edit `workshop/titles.json`, `workshop/descriptions/{english,schinese}.bbcode`, `workshop/workshop.json` (`tags`), or `workshop/artwork/`, then run with Steam signed in:

```powershell
./scripts/update-workshop-descriptions.ps1 -GameDir 'D:/Games/Slay the Spire 2'
./scripts/update-workshop-item.ps1 -GameDir 'D:/Games/Slay the Spire 2' -Cover -Tags -Gallery
```

- `update-workshop-descriptions.ps1` uploads both languages unconditionally without changing binaries, visibility, or notes. Keep local text synced with online edits; QQ placeholders are fine privately; keep the Bilibili link in Chinese only.
- `update-workshop-item.ps1` updates only the requested metadata (`-Cover`, `-Tags`, `-Gallery` for missing gallery images, or `-ListGallery` to inspect current previews) without changing binaries, descriptions, visibility, or notes.
