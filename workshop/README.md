# Workshop assets

Store copy and release notes for Steam Workshop. See [Releasing](../docs/releasing.md#steam-workshop) for upload and description-update workflows.

- `artwork/` — `image.png` thumbnail (< 1 MiB), `gallery/` previews (< 1 MiB each), `source/` originals
- `descriptions/`, `support/` — BBCode store copy (Chinese authoritative)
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

The check compares both GIFs and both silent MP4 masters with the approved hashes. Copy [`01-shuffle.gif`](artwork/gallery/01-shuffle.gif) and [`03-route.gif`](artwork/gallery/03-route.gif) from `output/workshop-animations/upload/` into [`artwork/gallery/`](artwork/gallery/). Keep the MP4 masters in the artwork repository’s `output/workshop-animations/review/` folder.
