"""Check the eight maps and bundle the standalone results for sharing."""

from zipfile import ZIP_DEFLATED, ZipFile

from PIL import Image

from plot import H, W
from values import dest

archive = dest / "crystal-sphere-maps.zip"
views = ("cells", "rarity", "positions", "rarity-by-position")
with ZipFile(archive, "w", compression=ZIP_DEFLATED) as bundle:
    for lang, folder in (("en", "English"), ("zh", "zh-CN")):
        for i, view in enumerate(views, start=1):
            path = dest / f"crystal-sphere-{view}-{lang}.png"
            with Image.open(path) as image:
                assert image.size == (W, H), path
                image.verify()
            bundle.write(path, f"{folder}/{i}-{path.name}")
    for name in ("crystal-sphere-cells.csv", "crystal-sphere-placements.csv"):
        bundle.write(dest / name, f"data/{name}")
    bundle.write(dest / "method.txt", "method.txt")

with ZipFile(archive) as bundle:
    assert bundle.testzip() is None and len(bundle.namelist()) == 11
    print(f"Verified {archive.name} with {len(bundle.namelist())} files.")
