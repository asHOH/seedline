"""Record Seedline's current-subscriber rank among Chinese Workshop listings."""

import csv
import json
import re
import sys
import time
from concurrent.futures import ThreadPoolExecutor
from datetime import datetime, timezone
from pathlib import Path
from urllib.error import HTTPError, URLError
from urllib.request import urlopen

URL = ("https://steamcommunity.com/workshop/browse/?appid=2868840"
       "&browsesort=mostrecent&section=readytouseitems&l=schinese&p=")
STATE = re.compile(r'<script\b[^>]*\bid="valve-ssr-data"[^>]*>(.*?)</script>', re.S)
HAN = re.compile(r"[\u3400-\u4dbf\u4e00-\u9fff]")
KANA_OR_HANGUL = re.compile(r"[\u3040-\u30ff\uac00-\ud7af]")
HEADER = ["observed_at", "subscribers", "rank", "total"]


def chinese_listing(item):
    for key in ("title", "short_description"):
        text = item.get(key) or ""
        if HAN.search(text) and not KANA_OR_HANGUL.search(text):
            return True
    return False


def page(number):
    for attempt in range(3):
        try:
            with urlopen(URL + str(number), timeout=30) as response:
                state = STATE.search(response.read().decode())
            break
        except (URLError, TimeoutError) as error:
            if attempt == 2 or (isinstance(error, HTTPError) and error.code < 500 and error.code != 429):
                raise
            delay = error.headers.get("Retry-After", "") if isinstance(error, HTTPError) else ""
            time.sleep(int(delay) if delay.isdigit() else 3 ** (attempt + 1))
    if not state:
        raise ValueError(f"No Workshop state on page {number}")
    queries = json.loads(state[1])["renderContext"]["queryData"]
    if isinstance(queries, str):
        queries = json.loads(queries)
    for query in queries["queries"]:
        data = query["state"].get("data")
        if isinstance(data, dict) and data.get("current_page") == number and data.get("results"):
            return data
    raise ValueError(f"No listings returned for page {number}")


def record(path, now):
    start = now.replace(hour=now.hour // 6 * 6, minute=0, second=0, microsecond=0)
    if path.exists():
        with path.open(newline="") as file:
            reader = csv.DictReader(file)
            if reader.fieldnames != HEADER:
                raise ValueError("Unexpected ranks.csv header")
            if any(datetime.fromisoformat(row["observed_at"]) >= start for row in reader):
                print("Six-hour UTC window already recorded.")
                return

    counts = {}
    def collect(data):
        for item in data["results"]:
            if chinese_listing(item):
                count = item["subscriptions"]
                if type(count) is not int or count < 0:
                    raise ValueError("Invalid Workshop subscriber count")
                counts[item["publishedfileid"]] = count

    first = page(1)
    collect(first)
    with ThreadPoolExecutor(max_workers=3) as pool:
        for data in pool.map(page, range(2, first["total_pages"] + 1)):
            collect(data)
    seedline = (Path(__file__).resolve().parents[1] / "workshop/mod_id.txt").read_text().strip()
    subscribers = counts[seedline]
    rank = 1 + sum(count > subscribers for count in counts.values())
    new = not path.exists()
    with path.open("a", newline="") as file:
        writer = csv.writer(file, lineterminator="\n")
        if new:
            writer.writerow(HEADER)
        writer.writerow([now.strftime("%Y-%m-%dT%H:%M:%SZ"), subscribers, rank, len(counts)])
    print(f"{subscribers} subscribers; rank {rank} of {len(counts)} Chinese listings.")


if __name__ == "__main__":
    record(Path(sys.argv[1]), datetime.now(timezone.utc))
