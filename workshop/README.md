# Workshop

Use `artwork/image.png` for the thumbnail, `artwork/gallery/` for gallery exports, and `artwork/source/` for originals. Upload images must be under 1 MiB.

Build the [release archive](../docs/development.md#releases), then run `./scripts/prepare-workshop.ps1` from the repo root for staging.

With Steam running, upload using `.tools/sts2-mod-uploader/v0.2.0/ModUploader.exe upload -w <workspace>`.

Steam may hold submitted updates for moderator approval while subscribers receive the last approved version. Report “submitted, awaiting moderator approval” when review is pending. After an upload error, check submission status before retrying.

Save generated `mod_id.txt` here. Subsequent preparation uses `-Update`, preserving online text/visibility but resending thumbnail/dependencies.

Each release targets only `public-beta` via `minBranch` and `maxBranch` in `workshop.json`. If the uploader logs `Failed to set required game versions!`, it still submits the update. Set both bounds on that release in Workshop Change Notes.

`-IncludeGallery` synchronizes previews, deleting missing images.

Uploader v0.2.0 writes English only. Change notes are bilingual.

For localized page updates, edit `titles.json`, `descriptions/english.bbcode` and `descriptions/schinese.bbcode` as needed, then run this standalone command in PowerShell 7 with Steam signed in:

```powershell
./scripts/update-workshop-descriptions.ps1 -GameDir 'D:/Games/Slay the Spire 2'
```

It uploads both languages' titles and descriptions to the existing item without changing binaries, visibility or release notes. It is separate from release publishing and does not compare or skip unchanged text.

Keep local text synchronized with online edits. QQ placeholders are acceptable privately.

Keep the Bilibili video link in the Chinese description only, because the video relies on Chinese narration and memes.
