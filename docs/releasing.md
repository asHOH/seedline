# Releasing

Package and publish Seedline to GitHub and Steam Workshop. See [Development](development.md) for local builds.

## 1. Prepare

Follow the preparation steps below, including package verification. Repeat a completed feature-specific check, such as [comparison UI inspection](../tests/comparison-fixtures/README.md), only if later changes could affect its result or new evidence calls it into question.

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

#### Workshop verification (Windows, PowerShell 7)

`upload-workshop-update.ps1` submits once. It records the public revision before submission and starts three independent checks when ModUploader starts committing. If the initial revision or commit signal is unavailable, it waits for the uploader result first.

- **Verified.** The public manifest, latest bilingual change note and Steam download have the same timestamp, newer than the initial revision when known. The public and installed sizes match, the notes match the staged text and the downloaded hashes match both the staged files and release ZIP. The script can return before ModUploader exits.
- **Uploader succeeded without independent verification.** Steam reported success first. The script stops unfinished checks. Use the optional download check above to confirm the files.
- **Uploader timed out.** Checks continue for up to 25 more seconds (override with `-RecoverySeconds`). The script keeps matching results and retries failed or outdated checks after 1.5 seconds. If publication remains unconfirmed, check the [public change notes](https://steamcommunity.com/sharedfiles/filedetails/changelog/3843171761), download and moderation status before considering another submission. If Steam is holding the update, report "submitted, awaiting moderator approval".
- **Upload failed.** For other uploader errors, inspect the failure before retrying. The script never resubmits.

Keep the workspace intact. Compare `verification-<id>.log` (check timings, retries and outcome) with `upload-<id>.log` (uploader progress and exit). Check the latter for late warnings even after early verification.

`verify-workshop-download.ps1` never submits. Step 3 checks files only. To recheck the staged update, including the public manifest and notes, set `$workspace` to the original workspace path and run the following. Use the original `-Archive` if specified. To require a newer revision, pass `-PublishedAfter` with the previous timestamp from the verification log.

```powershell
$note = (Get-Content -Raw -LiteralPath "$workspace/workshop.json" | ConvertFrom-Json).changeNote
./scripts/verify-workshop-download.ps1 -GameDir 'D:/Games/Slay the Spire 2' -StagedContent "$workspace/content" -ChangeNote $note
```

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

#### Search after a title change

The description updater runs one search check only when Steam confirms a localized title changed. It compares the title before and after submission. A confirmed English rename still triggers the check if the Chinese update fails. Description-only edits, repeated uploads, artwork changes and release uploads skip it.

The check uses Python 3 (via `uv python find` or `python3`) and Steam Workshop search relevance. It looks for the ID in `workshop/mod_id.txt`. Expect first place for `不歪种神器` in Simplified Chinese and `seedline` in both languages, and page one for `复盘` in Simplified Chinese. Results still showing an old title do not count. Missing, stale or unavailable results retry for five minutes plus request time. Unconfirmed changes, unavailable searches and missed targets produce warnings. The check never resubmits or rolls back an update.

When changing the Workshop search logic, run the offline tests with `python3 -B scripts/test-workshop-search.py`.
