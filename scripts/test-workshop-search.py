"""Offline checks for search ranking and the shared Steam browse parser."""

import json
import unittest
from http.client import IncompleteRead
from io import BytesIO, StringIO
from pathlib import Path
from tempfile import TemporaryDirectory
from unittest.mock import patch
from urllib.parse import parse_qs, urlsplit

import workshop_search as workshop
from workshop_browse import listings


def page(items, term, sort="textsearch", encoded=True):
    query = {
        "queryKey": ["workshop_browse", {"appid": 2868840, "browse_sort": sort, "search_text": term}, 1],
        "state": {"data": {"current_page": 1, "results": items, "total_count": len(items)}},
    }
    queries = {"queries": [query]}
    state = {"renderContext": {"queryData": json.dumps(queries) if encoded else queries}}
    return f'<script id="valve-ssr-data">{json.dumps(state)}</script>'


class SearchTests(unittest.TestCase):
    titles = {"english": "Seedline", "schinese": "不歪种神器（Seedline）——同种复盘"}

    def test_standalone_search_uses_local_item_and_selected_titles(self):
        def hit(language, term, item_id):
            self.assertEqual(item_id, "42")
            return 1, self.titles[language]

        with TemporaryDirectory() as folder:
            root = Path(folder)
            source = root / "workshop"
            source.mkdir()
            (source / "mod_id.txt").write_text("42\n")
            (source / "titles.json").write_text(json.dumps(self.titles, ensure_ascii=False), encoding="utf-8")
            for args, expected in (([], ["schinese", "english", "schinese", "schinese"]),
                                   (["--language", "english"], ["english"]),
                                   (["--language", "schinese"], ["schinese"] * 3)):
                with (self.subTest(args=args),
                      patch.object(workshop, "__file__", str(root / "scripts/workshop_search.py")),
                      patch.object(workshop, "search", side_effect=hit) as search,
                      patch.object(workshop.time, "sleep"),
                      patch("sys.stdout", new_callable=StringIO) as output):
                    workshop.main(args)
                    self.assertEqual([call.args[0] for call in search.call_args_list], expected)
                    self.assertNotIn("WARNING", output.getvalue())

    def run_check(self, fetch):
        def response(url, timeout):
            query = parse_qs(urlsplit(url).query)
            self.assertEqual(query["appid"], ["2868840"])
            self.assertEqual(query["browsesort"], ["textsearch"])
            self.assertEqual(query["p"], ["1"])
            language, term = query["l"][0], query["searchtext"][0]
            return BytesIO(page(fetch(language, term), term).encode())

        with (patch.object(workshop, "urlopen", side_effect=response),
              patch.object(workshop.time, "sleep"),
              patch("sys.stdout", new_callable=StringIO) as output):
            workshop.check("42", self.titles)
            return output.getvalue()

    def test_rank_by_id_and_page_one(self):
        def fetch(lang, term):
            decoy = {"publishedfileid": "41", "title": self.titles[lang]}
            actual = {"publishedfileid": "42", "title": self.titles[lang]}
            return [decoy] * {"seedline": 0, "不歪种神器": 1, "复盘": 29}[term] + [actual]

        report = self.run_check(fetch)
        self.assertIn("english / seedline: #1", report)
        self.assertIn("schinese / seedline: #1", report)
        self.assertIn("WARNING: schinese / 不歪种神器: #2", report)
        self.assertIn("schinese / 复盘: #30", report)
        self.assertEqual(report.count("WARNING"), 1)

    def test_only_pending_queries_are_retried(self):
        calls = []

        def fetch(lang, term):
            calls.append(term)
            if term == "复盘":
                if calls.count(term) == 1:
                    raise TimeoutError("busy")
                if calls.count(term) == 2:
                    raise IncompleteRead(b'partial')
                if calls.count(term) == 3:
                    return [{"publishedfileid": "42", "title": "Old title"}]
            return [{"publishedfileid": 42, "title": self.titles[lang]}]

        report = self.run_check(fetch)
        self.assertNotIn("WARNING", report)
        self.assertEqual(calls.count("复盘"), 4)
        self.assertEqual(len(calls), 7)

    def test_missing_stale_and_unavailable_are_distinct(self):
        def fetch(lang, term):
            if term == "复盘":
                return []
            if lang == "english":
                raise TimeoutError("busy")
            return [{"publishedfileid": "42", "title": "Old title"}]

        report = self.run_check(fetch)
        self.assertIn("WARNING: schinese / 复盘: not on page 1", report)
        self.assertIn("WARNING: english / seedline: search unavailable", report)
        self.assertIn("WARNING: schinese / 不歪种神器: index still shows", report)
        self.assertEqual(report.count("WARNING"), 4)

    def test_rank_history_accepts_browse_but_search_requires_relevance(self):
        items = [{"publishedfileid": "42", "subscriptions": 7}]
        html = page(items, "", sort="mostrecent", encoded=False)
        self.assertEqual(listings(html, 1)["results"], items)
        with self.assertRaises(ValueError):
            listings(page(items, "seedline", sort="trend"), 1, search="seedline")
        with self.assertRaises(ValueError):
            listings(page(items, "seedline"), 1, search="复盘")


if __name__ == "__main__":
    unittest.main()
