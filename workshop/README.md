# Workshop assets

See [Releasing](../docs/releasing.md#steam-workshop) for uploads. Simplified Chinese is authoritative for descriptions and support text.

- `artwork/` — `image.png` thumbnail (< 1 MiB), `gallery/` previews (< 1 MiB each), `source/` originals
- [Descriptions](descriptions/) and [titles](titles.json) — publish with the [store metadata updater](../docs/releasing.md#store-metadata-updates).
- [Support](support/) — paste the appropriate language into a [Workshop discussion](https://steamcommunity.com/sharedfiles/filedetails/discussions/3843171761/) or reply. Edit existing posts manually. Neither the release uploader nor the description updater publishes these files.
- `release-notes/` — bilingual change notes
- `mod_id.txt` — published item ID for `-Update`

## Rebuilding the artwork

Use the private `seedline-thumbnail-editor` repository at `9d6a016fe969` for the cover, gallery stills and animations. It includes the source art and a matching copy of the cover settings.

### Cover

Install **Noto Serif SC** and **荆南波波黑**, then open `thumbnail-workshop.html` in Edge or Chrome. Choose **Project → Open project** and load [the settings from this Seedline checkout](artwork/source/seedline-thumbnail.json). The editor defaults and browser autosave can show a different design.

Select each size from the menu beside **Export PNG**, then click **Export PNG** for that size.

- **512 × 512 · Workshop** — save `seedline-512.png` as [`artwork/image.png`](artwork/image.png)
- **2048 × 2048 · Master** — save `seedline-2048.png` as [`artwork/source/seedline-thumbnail-original.png`](artwork/source/seedline-thumbnail-original.png)

### Gallery stills

Run `uv run --python 3.14.2 gallery/build.py` in the artwork repository. Verify the printed hashes against its README, then copy both PNGs from `output/workshop-stills/` into [`artwork/gallery/`](artwork/gallery/).

### Gallery animations

With FFmpeg and ffprobe 8.1.1 on PATH, run both commands from the artwork repository root.

```sh
uv run --python 3.14.2 gallery/animations/render.py build
uv run --python 3.14.2 gallery/animations/render.py check
```

The check verifies the original GIFs and silent MP4 masters. Keep the masters in `output/workshop-animations/review/`. The original `upload/` GIFs run for 16.6 seconds. For [the gallery](artwork/gallery/), make the short cuts at 30 fps, then extend only the final frame delay so each loop lasts exactly 5.00 seconds.

- **Shuffle** — 640 × 360. Use master frames 248–317 and 400–455 inclusive, with a 160-color palette. Set the final frame delay to 0.83 seconds.
- **Route** — 704 × 396. Sample the original route scene by linearly interpolating these output-to-source frame pairs, then hold the elite room through frame 137. `0→17, 15→32, 19→36, 43→71, 46→77, 64→103, 66→108, 82→133, 88→141`. Set the final frame delay to 0.43 seconds.

Both descriptions embed the complete 640 × 360, 30 fps animations from Steam Cloud (`seedline-workshop/3843171761/`). Keep those files available and leave a blank line before each `[img]` tag.
