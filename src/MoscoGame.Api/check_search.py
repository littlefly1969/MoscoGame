"""Offline checks for the photo helper, also run in the final Docker image."""
import base64
import importlib.util
import json
from pathlib import Path
import unittest
from unittest.mock import patch
from urllib.parse import parse_qs, urlsplit

spec = importlib.util.spec_from_file_location('photo_search', Path(__file__).with_name('search.py'))
search = importlib.util.module_from_spec(spec)
spec.loader.exec_module(search)


class PhotoTests(unittest.TestCase):
    @staticmethod
    def article(lead, *others, disambiguation=False):
        article = dict(ns=0, title="Mario Rossi", pageimage=lead,
                       images=[dict(ns=6, title="File:" + file) for file in others])
        if disambiguation:
            article["pageprops"] = {"disambiguation": ""}
        return json.dumps({"query": {"pages": [article]}}).encode()

    @staticmethod
    def photo(index, file, license_name="CC BY-SA 4.0", author="Fotografo", width=1200, url=None):
        info = dict(mime="image/jpeg", width=width, height=800,
                    thumburl=url or f"https://upload.wikimedia.org/wikipedia/commons/thumb/{index}.jpg",
                    extmetadata={"Artist": {"value": author}, "LicenseShortName": {"value": license_name}})
        return dict(ns=6, pageid=index, title="File:" + file, imageinfo=[info])

    def test_wikipedia_and_commons(self):
        it = self.article("Portrait_1.jpg", "Rossi 2020.jpg", "Altra Rossi.jpg",
                          "Mario Rossi firma.png", "Mario Rossi.svg", "XX|File:Mario Rossi.jpg")
        en = self.article("Portrait_2.jpg", "Rossi 2020.jpg", "Mario Rossi 2024.jpg")
        files = [self.photo(i, file) for i, file in enumerate(
            ["Portrait 1.jpg", "Portrait 2.jpg", "Mario Rossi 2024.jpg", "Rossi 2020.jpg"], 1)]
        metadata = json.dumps({"query": {"pages": files[::-1]}}).encode()
        common = json.dumps({"query": {"pages": [files[0], self.photo(5, "Commons.jpg")]}}).encode()

        def analyze(data, detector, source, credit):
            return {"info": {"score": 85, "source": source, "license": credit}, "jpeg": data.decode()}

        with patch.object(search.time, "sleep"), patch.object(search, "analyze", side_effect=analyze), \
             patch.object(search, "read", side_effect=[it, en, metadata, b"1", b"2", b"3", b"4", common, b"5"]) as read:
            result = search.find_photos("Mario Rossi", 0, None)
            calls = read.call_args_list
            self.assertEqual([x.args[1] for x in calls[:3]],
                             ["it.wikipedia.org", "en.wikipedia.org", "commons.wikimedia.org"])
            titles = parse_qs(urlsplit(calls[2].args[0]).query)["titles"][0].split("|")
            self.assertEqual(titles, [row["title"] for row in files])
            self.assertEqual([x["info"].get("wikipedia") for x in result["photos"]],
                             ["it", None, "en", "en", "it"])
            self.assertTrue(result["photos"][0]["info"]["source"].endswith("curid=1"))
            self.assertIn("Fotografo", result["photos"][0]["info"]["license"])
            self.assertEqual(read.call_count, 9)  # Only one download for the shared lead.
            self.assertIsNone(result["wikipedia"])
            self.assertIsNone(result["commons"])

    def test_wikipedia_trust_and_disambiguation(self):
        names = [f"Mario Rossi {i}.jpg" for i in range(6)]
        rows = [self.photo(1, names[0], license_name="Non-free"),
                self.photo(2, names[1], author=""), self.photo(3, names[2], width=50),
                self.photo(4, names[3], url="https://upload.wikimedia.org/wikipedia/en/local.jpg"),
                self.photo(5, names[4], url="https://upload.wikimedia.org.evil.test/wikipedia/commons/a.jpg"),
                self.photo(6, names[5]), self.photo(7, "Not requested.jpg")]
        responses = [self.article("Guess.jpg", disambiguation=True), self.article(*names),
                     json.dumps({"query": {"pages": rows}}).encode()]
        with patch.object(search, "read", side_effect=responses) as read:
            hits = list(search.wikipedia_candidates('Mario Rossi|File:X insource:"test" #Extra', 0))
            self.assertEqual(len(hits), 1)
            self.assertEqual(hits[0][-1], "en")
            self.assertTrue(hits[0][1].endswith("curid=6"))
            query = parse_qs(urlsplit(read.call_args_list[0].args[0]).query)
            self.assertNotIn("gsrsearch", query)
            self.assertNotIn(":", query["titles"][0])
            self.assertNotIn("|File:", query["titles"][0])
            self.assertNotIn("Guess", read.call_args.args[0])

    def test_wikipedia_retry_and_partial_outage(self):
        files = [f"Mario Rossi {i}.jpg" for i in range(8)]
        en = self.article(*files)
        with patch.object(search, "read", side_effect=[TimeoutError(), en, b"{}"]) as read:
            self.assertEqual(list(search.wikipedia_candidates("Mario Rossi", 1)), [])
            titles = parse_qs(urlsplit(read.call_args.args[0]).query)["titles"][0].split("|")
            self.assertEqual(titles, ["File:" + f for f in files[6:]])
        with patch.object(search.time, "sleep"), patch.object(search, "read",
                side_effect=[TimeoutError(), b'{"error":{"code":"maxlag"}}',
                             json.dumps({"query": {"pages": [self.photo(1, "Alt.jpg")]}}).encode(), b"data"]), \
             patch.object(search, "analyze", return_value={"info": {"score": 88}}):
            result = search.find_photos("Mario Rossi", 0, None)
            self.assertEqual(len(result["photos"]), 1)
            self.assertEqual(result["wikipedia"], "lag")
            self.assertIsNone(result["commons"])

    def test_diversity_and_budget(self):
        article = [{"info": {"score": i, "wikipedia": "it"}, "jpeg": str(i)} for i in range(10, 16)]
        catalogue = [{"info": {"score": i}, "jpeg": str(i)} for i in range(15, 23)]
        top = search.shortlist(article, catalogue)
        self.assertEqual(len(top), 5)
        self.assertEqual(len({p["jpeg"] for p in top}), 5)
        self.assertIn(article[0], top)
        self.assertIn(catalogue[-1], top)
        with patch.object(search.client, "open") as network:
            with self.assertRaises(search.SearchError):
                list(search.wikipedia_candidates("Mario Rossi", 0, deadline=0))
            network.assert_not_called()

    def test_metadata(self):
        def row(index, license_name):
            info = dict(mime="image/jpeg", thumburl="https://upload.wikimedia.org/picture.jpg",
                        extmetadata={"Artist":{"value":"<b>Autore</b>"}, "LicenseShortName":{"value":license_name}})
            return dict(index=index, pageid=index, imageinfo=[info])

        result = {"query":{"pages":[row(7,"CC BY-SA 4.0"),row(4,"Unknown"),row(1,"CC BY-NC 3.0")]}}
        with patch.object(search, "read", return_value=json.dumps(result).encode()) as read:
            found = list(search.candidates("Nome Persona", 2))
            self.assertEqual(len(found),1)
            self.assertIn("gsroffset=20",read.call_args.args[0])
            self.assertTrue(found[0][1].endswith("curid=7"))
            self.assertIn("Autore",found[0][2])
            self.assertNotIn("<",found[0][2])

    def test_only_uploads(self):
        for bad in ["http://upload.wikimedia.org/a","https://upload.wikimedia.org.other.test/b",
                    "https://example.org/c"]:
            with self.assertRaises(ValueError):
                search.read(bad,"upload.wikimedia.org",10)

    def test_busy_category(self):
        busy = b'{"error":{"code":"cirrussearch-too-busy-error","info":"private"}}'
        row = dict(pageid=2, imageinfo=[dict(mime="image/jpeg", url="https://upload.wikimedia.org/file.jpg",
                                            extmetadata={"LicenseShortName":{"value":"CC0"}})])
        result = json.dumps({"query":{"pages":[row]}}).encode()
        with patch.object(search.time, "sleep"), patch.object(search,"read",side_effect=[busy,result]) as read:
            self.assertEqual(len(list(search.candidates("Nome Persona",0))),1)
            url = read.call_args.args[0]
            self.assertIn("generator=categorymembers",url)
            self.assertIn("gcmtitle=Category%3ANome+Persona",url)
            self.assertNotIn("gsrsearch",url)

    def test_only_wikimedia(self):
        with patch.object(search,"read",side_effect=[b"{}",b"{}",b"{}"]) as read:
            self.assertEqual(search.find_photos("Nome",0,None),dict(photos=[],commons="empty",wikipedia="empty"))
            self.assertEqual([x.args[1] for x in read.call_args_list],
                             ["it.wikipedia.org","en.wikipedia.org","commons.wikimedia.org"])
        with patch.object(search,"read",side_effect=[b"{}",b"{}",b'{"error":{"code":"ratelimited","info":"private"}}']):
            result = search.find_photos("Nome",0,None)
            self.assertEqual(result,dict(photos=[],commons="limit",wikipedia="empty"))

    def test_duplicate_portrait_across_sources(self):
        article = dict(jpeg="a", _hash=1, info=dict(score=95, wikipedia="it"))
        copy = dict(jpeg="b", _hash=3, info=dict(score=90))
        other = dict(jpeg="c", _hash=255, info=dict(score=85))
        top = search.shortlist([article], [copy, other])
        self.assertEqual([p["jpeg"] for p in top], ["a", "c"])
        self.assertTrue(all("_hash" not in p for p in top))

    def test_alignment(self):
        try:
            import cv2
            import numpy as np
        except ImportError:
            self.skipTest("Run inside the Docker image")
        search.cv2, search.np = cv2, np
        detector = unittest.mock.Mock()
        face = np.array([100,50,260,350,170,155,310,160,240,240,200,300,280,300,.98],dtype=np.float32)
        data = cv2.imencode(".jpg",np.full((480,480,3),130,np.uint8))[1].tobytes()
        detector.detect.return_value = (1,[face,face])
        self.assertIsNone(search.analyze(data,detector,"source","license"))
        detector.detect.return_value = (1,[face])
        photo = search.analyze(data,detector,"source","license")
        self.assertEqual(len(photo["info"]["points"]),5)
        image = np.frombuffer(base64.b64decode(photo["jpeg"]),np.uint8)
        self.assertEqual(cv2.imdecode(image,cv2.IMREAD_COLOR).shape,(480,480,3))
        self.assertIsInstance(json.dumps(photo),str)


if __name__ == "__main__":
    unittest.main()
