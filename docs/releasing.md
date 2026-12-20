# Releasing

Package and publish Seedline to GitHub and Steam Workshop. See [Development](development.md) for local builds.

## 1. Prepare

Always verify the package. Repeat a feature check such as [comparison UI inspection](../tests/comparison-fixtures/README.md) only if later changes or new evidence call the result into question.

1. Set the same new version in `src/Seedline/Seedline.json` and `src/Seedline/Seedline.csproj`. Remove shipped items from [PLAN.md](../PLAN.md) and sync affected translations.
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

The Workshop step is complete once Steam accepts the update. Slay the Spire 2 Workshop review typically takes about 30 minutes for releases and [store metadata](#store-metadata-updates). No waiting, manual page check or search is required. Search indexing can lag approval.

Report **submitted** when Steam accepts the update. Add **awaiting approval** only if Steam explicitly reports a review. An old public page, download or search result alone establishes neither rejection nor review. Never resubmit automatically.

#### Release upload

Sources live in [workshop/](../workshop/README.md). Upload workspaces stay in ignored `artifacts/`.

1. Stage an update with `./scripts/prepare-workshop.ps1 -Update`. This reuses `workshop/mod_id.txt` and preserves the online text and visibility. Add `-IncludeGallery` to sync previews and delete missing images.
2. With Steam running, run `./scripts/upload-workshop-update.ps1 -Workspace <workspace> -GameDir 'D:/Games/Slay the Spire 2'`. If staged with `-Archive`, pass the same argument here.

For initial publication, stage without `-Update`, run `.tools/sts2-mod-uploader/v0.2.0/ModUploader.exe upload -w <workspace>` and save the new `mod_id.txt` in `workshop/`. Uploader v0.2.0 writes English page text only. Change notes are bilingual.

`workshop.json` targets `public-beta` via `minBranch`/`maxBranch`. If an otherwise successful upload reports `Failed to set required game versions!`, set the bounds in Workshop Change Notes.

#### Workshop verification (Windows, PowerShell 7)

`upload-workshop-update.ps1` submits once. It records the previous public revision and starts three parallel checks when ModUploader starts committing. If either signal is missing, it waits for the uploader result first.

- **Submitted.** When ModUploader reports success, the script stops any unfinished checks and returns success.
- **Release files and notes match.** The public manifest, latest bilingual change note and Steam download share a timestamp newer than the previous revision when known. Public and installed sizes agree, the notes match the staged text and the downloaded hashes match the staged files and release ZIP. The script can return success before ModUploader exits. This verifies only the files and notes. Without a previous revision, it cannot establish that this submission produced the match.
- **Uploader timed out.** Read-only checks continue for up to 25 more seconds (override with `-RecoverySeconds`). The script retains matching results and retries failed or outdated checks after 1.5 seconds. If they still disagree or remain incomplete, the script exits with an **unconfirmed** submission. Stop there. Only if considering a retry, check moderation status, [public change notes](https://steamcommunity.com/sharedfiles/filedetails/changelog/3843171761) and the download first.
- **Upload failed.** Inspect the uploader error before considering a retry.

Keep the workspace intact. `verification-<id>.log` records check timings, retries and the outcome. `upload-<id>.log` captures uploader progress, the exit code and any late warnings.

#### Optional download checks

`verify-workshop-download.ps1` never submits. Use the original `-Archive <zip>` if specified.

- **Files only.** Run `./scripts/verify-workshop-download.ps1 -GameDir 'D:/Games/Slay the Spire 2'` to compare the Steam download's SHA-256 hashes with `artifacts/Seedline-<version>.zip`. Use this after later metadata edits, which can change the public revision timestamp without changing the files.
- **Same release revision.** When the release is still the latest update, also check the staged files, public manifest and latest notes. Set `$workspace` to the original workspace. To require a newer revision, pass `-PublishedAfter` with the previous timestamp from the verification log.

```powershell
$note = (Get-Content -Raw -LiteralPath "$workspace/workshop.json" | ConvertFrom-Json).changeNote
./scripts/verify-workshop-download.ps1 -GameDir 'D:/Games/Slay the Spire 2' -StagedContent "$workspace/content" -ChangeNote $note
```

### Store metadata updates

The same [Workshop review delay](#steam-workshop) applies. With Steam signed in, run the command for the fields you edited.

```powershell
./scripts/update-workshop-descriptions.ps1 -GameDir 'D:/Games/Slay the Spire 2'
./scripts/update-workshop-item.ps1 -GameDir 'D:/Games/Slay the Spire 2' -Cover -Tags -Gallery
```

Neither command changes binaries, visibility or change notes. If a submission times out or loses its connection, its outcome is unconfirmed. Check Steam before considering a retry.

- `update-workshop-descriptions.ps1` validates `workshop/titles.json` and both `workshop/descriptions/{english,schinese}.bbcode` files before submitting English and Simplified Chinese separately, in that order. It reports each accepted language immediately. A Chinese failure leaves the English submission intact. Keep local text synced with online edits. QQ placeholders are fine privately. Keep the Bilibili link in Chinese only.
- `update-workshop-item.ps1` updates only the requested cover or gallery images from `workshop/artwork/` and tags from `workshop/workshop.json`. `-Gallery` adds missing filenames only. Use `-ListGallery` alone to inspect current previews without submitting.

#### Optional search after a title change

After approval, run `python3 -B -X utf8 scripts/workshop_search.py` to check both languages. Add `--language english` or `--language schinese` to check only one, for example after a partial submission. The updater never runs this check.

The script looks for the item ID from `workshop/mod_id.txt` and the corresponding local title from `workshop/titles.json` on Steam's first page of search results. Expect first place for `不歪种神器` in Simplified Chinese and `seedline` in both languages, and page one for `复盘` in Simplified Chinese. Missing, stale or unavailable results retry for five minutes plus request time. Warnings describe search results only.

When changing the Workshop search logic, run the offline tests with `python3 -B -X utf8 scripts/test-workshop-search.py`.

In PowerShell with uv, you can replace `python3` in either command with `& (uv python find --offline --no-project)`.
