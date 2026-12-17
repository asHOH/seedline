# Crystal Sphere card rewards

On a fresh vanilla v0.115.0 board, **E2, G2, E10 and G10** give the highest chance of recovering a card reward with a big divination. Each has a 19.82% chance of any card reward, including 6.63% Rare. At the center (F6), the chances are 8.84% and 2.98%.

## Vanilla maps

Each map shows Common, Uncommon and Rare side by side. Columns run left to right and rows top to bottom. A block is identified by its top-left cell.

| Probability | English | 简体中文 | Data |
|---|---|---|---|
| A reward covers the cell | [Map](crystal-sphere-cells-en.png) | [地图](crystal-sphere-cells-zh.png) | [Cells](crystal-sphere-cells.csv) |
| Rarity given that a reward covers the cell | [Map](crystal-sphere-rarity-en.png) | [地图](crystal-sphere-rarity-zh.png) | [Cells](crystal-sphere-cells.csv) |
| A reward occupies the exact 2×2 block | [Map](crystal-sphere-positions-en.png) | [地图](crystal-sphere-positions-zh.png) | [Positions](crystal-sphere-placements.csv) |
| Rarity given that a reward occupies the block | [Map](crystal-sphere-rarity-by-position-en.png) | [地图](crystal-sphere-rarity-by-position-zh.png) | [Positions](crystal-sphere-placements.csv) |

The [method and examples](method.txt) explain the weighted enumeration. An independent simulation of three million boards matched all 291 cell coverage probabilities within 0.037 percentage points.

## Effect of uniform discovery order

An opening 3×3 divination fully uncovers a 2×2 card reward exactly when the reward covers the center cell. At most one can do so. Under the [Seedline policy](../../design/DESIGN.md#crystal-sphere-minigame), this card receives the first rarity even if the same divination reveals other banners.

For each cell, add the three vanilla coverage probabilities and divide by three to get the new Rare chance. The largest absolute change is at F3 and F9, from 4.2537% to 4.4939% (about 0.24 percentage points). This comparison excludes moves made after earlier clues.

## Reproduce

Run from the repository root with .NET 10, Python 3.12 and Node.js. The last two commands use uv and Pillow on Windows with Calibri, Georgia, Segoe UI and Microsoft YaHei fonts. No game installation is needed.

```powershell
Set-Location research/crystal-sphere/calculation
dotnet run --project Board.csproj -c Release
python3.12 values.py
node check.cjs
uv run --python 3.12 --with pillow python plot.py
uv run --python 3.12 --with pillow python verify.py
```

The enumerator writes [positions.csv](calculation/positions.csv). To redraw the maps from those values and rebuild the standalone `crystal-sphere-maps.zip`, run only the last two commands from `calculation/`.
