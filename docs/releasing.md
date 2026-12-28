# Releasing

Use Windows and PowerShell 7 from the repository root. For local builds see [Development](development.md).

## 1. Prepare

Always verify the package. Repeat [UI inspection](../tests/comparison-fixtures/README.md) or other feature checks only if changes or new evidence call earlier results into question.

1. Set the same new version in `src/Seedline/Seedline.json` and `src/Seedline/Seedline.csproj`. Remove shipped items from [PLAN.md](../PLAN.md) and sync affected translations.
2. Review the net diff since the previous release tag for [comparison compatibility](comparison-rules.md#partner-selection). If same-seed outcomes or reward correspondence can change, add the version and reason to [`comparisonBoundaries`](../src/Seedline/RunComparisonData.cs). UI changes and extra history details alone need no boundary. [Test warnings](../tests/Seedline.Tests/RunComparisonDataTests.cs) across the old and new versions.
3. Write [release notes](#release-notes) in `workshop/release-notes/<version>.zh-CN.txt`. Translate each change into one plain-text bullet in `docs/releases/<version>.md`, keeping order and detail. Run `./scripts/generate-workshop-notes.ps1`.
4. With only release changes pending, package and leave uncommitted for review. Packaging runs `verify.ps1`. Add `-RitsuLibDir '<package>'` for verified RitsuLib support.

```powershell
./scripts/package-release.ps1 -GameDir 'D:/Games/Slay the Spire 2'
```

Do not publish `artifacts/Seedline-<version>.zip.build.json`.

### Release notes

Lead with major new features, then cover noteworthy fixes. Group related changes and omit subsidiary behaviors, safeguards and minor polish.

Use one short sentence per feature or fix. [“复盘时可选择使用其他存档。”](../workshop/release-notes/0.2.16.zh-CN.txt) is enough. Describe fixes in terms players will recognize. Include a control or consequence only when it’s essential to understanding the change. Leave instructions and edge cases to the README.

If the Workshop skipped a release, append its Chinese notes under their original `[b]v<version>[/b]` heading. The generator includes the corresponding English section from that version’s Markdown. Keep the new GitHub notes limited to the current release.

## 2. Publish

For Workshop release uploads, install ModUploader at `.tools/sts2-mod-uploader/v0.2.0/ModUploader.exe`.

Sync any Chinese note edits to English and rerun `generate-workshop-notes.ps1`. For notes alone, restage the Workshop update. Repackage changes to code, manifests, `LICENSE` or dependencies. Never reuse a published version. Commit all release changes before tagging.

### GitHub

After committing, use the same game installation to check the package before tagging. `-CheckOnly` compares the current inputs, ZIP and checksum with the local build record without rebuilding. Notes-only changes are fine.

```powershell
$v = (Get-Content -Raw src/Seedline/Seedline.json | ConvertFrom-Json).version
./scripts/package-release.ps1 -GameDir 'D:/Games/Slay the Spire 2' -CheckOnly &&
    git tag -a "v$v" -m "Seedline $v" &&
    git push origin HEAD "v$v" &&
    gh release create "v$v" "artifacts/Seedline-$v.zip" "artifacts/Seedline-$v.zip.sha256" --verify-tag --draft --title "Seedline $v" --notes-file "docs/releases/$v.md"
```

Verify the draft assets and notes before publishing.

```powershell
gh release edit "v$v" --draft=false --latest
```

### Steam Workshop

Once Steam accepts a release or [metadata update](#store-metadata-updates), report **submitted** and stop. Add **awaiting approval** only if Steam reports review. Review typically takes about 30 minutes and indexing can lag. No wait, page check or search is required. Stale results prove neither rejection nor review. Never resubmit automatically.

#### Release upload

1. Run `./scripts/prepare-workshop.ps1 -Update` to reuse [workshop/mod_id.txt](../workshop/mod_id.txt) and preserve online text and visibility. Add `-IncludeGallery` to sync previews, deleting missing images.
2. With Steam running, use `./scripts/upload-workshop-update.ps1 -Workspace <workspace> -GameDir 'D:/Games/Slay the Spire 2'`. Repeat any staging `-Archive` argument.

`workshop.json` targets `public-beta` via `minBranch`/`maxBranch`. If an otherwise successful upload reports `Failed to set required game versions!`, set the bounds in Workshop Change Notes.

#### Workshop verification

The [upload script](../scripts/upload-workshop-update.ps1) submits once. Check `verification-<id>.log` for the outcome and `upload-<id>.log` for errors and late warnings. You can delete the workspace and its logs once the uploader has exited, the outcome is clear and you've finished any [optional checks](#optional-download-checks).

| Result | What it establishes |
|---|---|
| Submitted | ModUploader succeeded. Independent checks may be incomplete. |
| Release files and notes match | Public manifest, bilingual notes and download agree on one revision, newer if the previous revision was known. Sizes, staged notes and file hashes match, including the release ZIP contents. The uploader may still be running. Without a previous revision the match cannot establish a new submission. |
| Unconfirmed after timeout | Read-only recovery was inconclusive. Stop. Before considering a retry, check moderation, [public notes](https://steamcommunity.com/sharedfiles/filedetails/changelog/3843171761) and the download. |
| Upload failed | Inspect the uploader error before considering a retry. |

#### Optional download checks

These checks never submit. Repeat any original `-Archive <zip>` argument.

- **Files only** — Run `./scripts/verify-workshop-download.ps1 -GameDir 'D:/Games/Slay the Spire 2'` to compare download hashes with the release ZIP. Use this after metadata edits change the revision.
- **Release still latest** — Also check staging, manifest and notes. Set `$workspace` to the original workspace. Pass the previous timestamp from the verification log to `-PublishedAfter` to require a newer revision.

```powershell
$note = (Get-Content -Raw -LiteralPath "$workspace/workshop.json" | ConvertFrom-Json).changeNote
./scripts/verify-workshop-download.ps1 -GameDir 'D:/Games/Slay the Spire 2' -StagedContent "$workspace/content" -ChangeNote $note
```

### Store metadata updates

With Steam signed in, choose the command and switches for the [assets](../workshop/README.md) you edited. The [submission rules](#steam-workshop) apply.

```powershell
./scripts/update-workshop-descriptions.ps1 -GameDir 'D:/Games/Slay the Spire 2'
./scripts/update-workshop-item.ps1 -GameDir 'D:/Games/Slay the Spire 2' -Cover -Tags -Gallery
```

Neither command changes binaries, visibility or change notes. If a submission times out or loses its connection, its outcome is unconfirmed. Check Steam before considering a retry.

- **Descriptions** — The script validates both languages, then submits each title and description together, English first. If Chinese fails, English stays submitted and rerunning resubmits it. Sync online edits locally. Use QQ placeholders only privately and Bilibili links only in Chinese.
- **Item** — Cover and gallery come from `workshop/artwork/`, tags from `workshop/workshop.json`. `-Gallery` only adds missing filenames. Use `-ListGallery` alone to inspect without submitting.

#### Optional search after a title change

After approval, `python3 -B -X utf8 scripts/workshop_search.py` checks the item ID and local titles. Use `--language english` or `--language schinese` to check one language. Warnings concern search only.

When changing the Workshop search logic, run the offline tests with `python3 -B -X utf8 scripts/test-workshop-search.py`.

In PowerShell with uv, you can replace `python3` in either command with `& (uv python find --offline --no-project)`.
