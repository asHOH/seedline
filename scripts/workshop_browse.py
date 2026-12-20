"""Read the Workshop browse response embedded in a Steam Community page."""

import json
import re

STATE = re.compile(r'<script\b[^>]*\bid="valve-ssr-data"[^>]*>(.*?)</script>', re.S)


def listings(html, number, *, search=None):
    state = STATE.search(html)
    if not state:
        raise ValueError(f"No Workshop state on page {number}")
    queries = json.loads(state[1])["renderContext"]["queryData"]
    if isinstance(queries, str):
        queries = json.loads(queries)
    for query in queries["queries"]:
        data = query["state"].get("data")
        if not isinstance(data, dict) or data.get("current_page") != number:
            continue
        if search is not None:
            # Other lists (including trending items) must never count as relevance results.
            key = query["queryKey"]
            if key[0] != "workshop_browse":
                continue
            params = key[1]
            if (params.get("appid") != 2868840 or params.get("browse_sort") != "textsearch"
                    or params.get("search_text") != search):
                continue
        if isinstance(data.get("results"), list):
            return data
    raise ValueError(f"No matching Workshop listings on page {number}")
