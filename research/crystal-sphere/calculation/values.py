import csv
import math
from pathlib import Path

here = Path(__file__).resolve().parent
dest = here.parent
keys = ("common", "uncommon", "rare")
anchor = {}
with (here / "positions.csv").open() as f:
    for r in csv.DictReader(f):
        anchor[int(r["x"]), int(r["y"])] = tuple(float(r[k]) for k in keys)


def valid(x, y):
    return 0 <= x < 11 and 0 <= y < 11 and min(x, 10 - x) + min(y, 10 - y) >= 3


def cells(x, y):
    return [(x + i, y + j) for j in range(2) for i in range(2)]


def normalize(d):
    return {c: tuple(x / sum(v) for x in v) for c, v in d.items()}


def grid(seq, fn):
    return {
        p: tuple(math.fsum(anchor[q][i] for q in anchor if fn(p, q)) for i in range(3))
        for p in seq
    }


assert set(anchor) == {
    (x, y)
    for y in range(10)
    for x in range(10)
    if all(valid(a, b) for a, b in cells(x, y))
}
positions = [(x, y) for y in range(11) for x in range(11) if valid(x, y)]
coverage = grid(positions, lambda p, q: p in cells(*q))
banner = grid(positions, lambda p, q: p in cells(*q)[:2])
hit = grid(
    positions,
    lambda p, q: all(max(abs(x - p[0]), abs(y - p[1])) <= 1 for x, y in cells(*q)),
)
assert hit == coverage
conditional = normalize(coverage)
slot = normalize(anchor)
for d, n in [(anchor, 1), (coverage, 4), (banner, 2)]:
    for k in range(3):
        assert abs(math.fsum(z[k] for z in d.values()) - n) < 1e-10
    if d is not banner:
        m = 9 if d is anchor else 10
        for (x, y), v in d.items():
            for z in [(m - x, y), (x, m - y)]:
                assert all(abs(a - b) < 1e-13 for a, b in zip(v, d[z]))


def csvfile(name, rows, ds):
    with (dest / name).open("w", newline="", encoding="utf-8") as f:
        w = csv.writer(f)
        w.writerow(["column", "row"] + [f"{l}_{k}_pct" for l, d in ds for k in keys])
        for p in rows:
            w.writerow(
                [chr(65 + p[0]), 1 + p[1]]
                + [f"{v * 100:.9f}" for l, d in ds for v in d[p]]
            )


if __name__ == "__main__":
    csvfile(
        "crystal-sphere-cells.csv",
        positions,
        [
            ("covers_cell", coverage),
            ("given_card_on_cell", conditional),
            ("banner_on_cell", banner),
        ],
    )
    csvfile(
        "crystal-sphere-placements.csv",
        list(anchor),
        [("top_left", anchor), ("given_top_left", slot)],
    )
    # A fresh 3×3 divination can fully uncover at most one 2×2 card.
    # That card takes the first rarity even if other banners become visible.
    difference = max(abs(sum(v) / 3 - v[2]) for v in coverage.values())
    print(
        f"Best opening chance of any card reward: {max(map(sum, coverage.values())):.2%}"
    )
    print(
        f"Largest change in opening Rare chance: {100 * difference:.6f} percentage points"
    )
