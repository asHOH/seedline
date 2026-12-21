"""Check first-page search rankings after Steam approves a Workshop title change."""

import argparse
import json
import time
from http.client import HTTPException
from pathlib import Path
from urllib.parse import urlencode
from urllib.request import urlopen

from workshop_browse import listings

# Exact names should lead their results. The general term only needs page-one visibility.
SEARCHES = (
    ("schinese", "不歪种神器", 1),
    ("english", "seedline", 1),
    ("schinese", "seedline", 1),
    ("schinese", "复盘", None),
)
LANGUAGES = ("english", "schinese")


def search(language, term, item_id):
    params = urlencode(dict(appid=2868840, l=language, browsesort="textsearch", searchtext=term, p=1))
    with urlopen("https://steamcommunity.com/workshop/browse/?" + params, timeout=10) as response:
        data = listings(response.read().decode(), 1, search=term)
    for rank, item in enumerate(data["results"], 1):
        if str(item["publishedfileid"]) == item_id:
            return rank, item["title"]
    return None


def check(item_id, titles):
    pending = dict.fromkeys(key for key in SEARCHES if key[0] in titles)
    for delay in (0, 15, 45, 90, 150):
        if not pending:
            break
        if delay:
            print(f"Waiting {delay}s for {len(pending)} pending Workshop searches.", flush=True)
            time.sleep(delay)
        for key in list(pending):
            language, term, target = key
            try:
                hit = search(language, term, item_id)
            except (HTTPException, OSError, ValueError, KeyError, IndexError, TypeError) as error:
                pending[key] = f"search unavailable ({error})"
                continue
            if hit is None:
                pending[key] = "not on page 1"
                continue
            rank, title = hit
            if title != titles[language]:
                pending[key] = f"index still shows {title!r} at #{rank}"
                continue
            del pending[key]
            warning = "WARNING: " if target and rank > target else ""
            goal = "#1" if target else "page 1"
            print(f"{warning}{language} / {term}: #{rank} (expected {goal})", flush=True)
    for (language, term, _), reason in pending.items():
        print(f"WARNING: {language} / {term}: {reason}.")


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--language", choices=LANGUAGES, help="Check only this language (default: both).")
    args = parser.parse_args(argv)
    source = Path(__file__).resolve().parents[1] / "workshop"
    item_id = (source / "mod_id.txt").read_text().strip()
    titles = json.loads((source / "titles.json").read_text(encoding="utf-8"))
    languages = (args.language,) if args.language else LANGUAGES
    if not item_id.isdecimal() or int(item_id) == 0:
        parser.error("Expected a Workshop item ID in workshop/mod_id.txt.")
    for language in languages:
        if not isinstance(titles.get(language), str) or not titles[language].strip():
            parser.error(f"Expected a {language} title in workshop/titles.json.")
    check(item_id, {language: titles[language] for language in languages})


if __name__ == "__main__":
    main()
