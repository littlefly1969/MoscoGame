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
            result = search.alternative_photos("Mario Rossi", 0, None)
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
            self.assertIsNone(result["openverse"])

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
            result = search.alternative_photos("Mario Rossi", 0, None)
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

    def test_flickr_fallback(self):
        item = dict(source="flickr", creator="Fotografo", license="by-sa", license_version="4.0",
                    foreign_landing_url="https://www.flickr.com/photos/autore/123/",
                    url="https://farm1.staticflickr.com/12/123_abc123.jpg")
        unsafe = [dict(item,**change) for change in (
            {"license":"by-nc"}, {"license":"by-nd"}, {"creator":None}, {"mature":True},
            {"source":"other"}, {"foreign_landing_url":"https://example.org/photos/autore/123"},
            {"url":"https://live.staticflickr.com.evil.invalid/12/123_abc.jpg"},
            {"url":"https://live.staticflickr.com/12/999_abc.jpg"})]
        data = json.dumps({"results":unsafe+[item]}).encode()
        busy = b'{"error":{"code":"cirrussearch-too-busy-error","info":"private"}}'
        with patch.object(search.time,"sleep"), patch.object(search,"read",side_effect=[b"{}",b"{}",busy,b"{}",data,b"JPEG"]) as read, \
             patch.object(search,"analyze",return_value={"info":{"score":85}}) as analyze:
            result = search.alternative_photos("Nome Persona",0,None)
            self.assertEqual(result["commons"],"busy")
            self.assertEqual(len(result["photos"]),1)
            self.assertEqual(read.call_count,6)
            self.assertEqual(result["wikipedia"],"empty")
            self.assertIn("source=flickr",read.call_args_list[4].args[0])
            self.assertEqual(read.call_args.args[:2],("https://live.staticflickr.com/12/123_abc123_b.jpg","live.staticflickr.com"))
            self.assertEqual(analyze.call_args.args[2],item["foreign_landing_url"])
            self.assertIn("Fotografo",analyze.call_args.args[3])
            self.assertIn("CC BY-SA 4.0",analyze.call_args.args[3])

    def test_only_if_needed(self):
        hit = {"info":{"score":80}}
        with patch.object(search.time,"sleep"), patch.object(search,"candidates",return_value=[("url","src","cc")]), \
             patch.object(search,"read",return_value=b"data"), patch.object(search,"analyze",return_value=hit), \
             patch.object(search,"flickr_candidates") as other:
            self.assertEqual(search.alternative_photos("Nome",0,None)["photos"],[hit])
            other.assert_not_called()
        with patch.object(search,"read",side_effect=[b"{}",b"{}",b"{}",b'{"results":[]}']) as read:
            self.assertEqual(search.alternative_photos("Nome",0,None),dict(photos=[],commons="empty",openverse="empty",wikipedia="empty"))
            self.assertEqual(read.call_count,4)
        with patch.object(search,"read",side_effect=[b"{}",b"{}",b'{"error":{"code":"ratelimited","info":"private"}}',
                                                     TimeoutError("private")]):
            result = search.alternative_photos("Nome",0,None)
            self.assertEqual(result,dict(photos=[],commons="limit",openverse="timeout",wikipedia="empty"))

    def test_source_consent(self):
        # No implicit lookup, including while Google is throttled or disabled.
        with patch.object(search, "alternative_photos") as other, patch.object(search, "browser_query") as browser:
            self.assertEqual(search.find_photos("Nome", 0, None), dict(photos=[], google="disabled"))
            browser.assert_not_called()
            self.assertEqual(search.find_photos("Nome", 0, None, google=True, blocked="challenge")["google"], "challenge")
            browser.assert_not_called()
            browser.return_value = {"error":"limit"}
            self.assertEqual(search.find_photos("Nome", 0, None, google=True)["photos"], [])
            other.assert_not_called()
            other.return_value = dict(photos=[{"jpeg":"a"}])
            self.assertEqual(search.find_photos("Nome", 0, None, alternatives=True)["photos"], [{"jpeg":"a"}])
            other.assert_called_once()
            browser.assert_called_once()

    def test_google_order_and_filling(self):
        def row(index):
            return dict(image=base64.b64encode(str(index).encode()).decode(),
                        source=f"https://example.org/{index}")
        def analyze(data, detector, source, license_text, min_side):
            self.assertEqual(min_side,112)
            score = 44 if data==b"0" else 71+int(data)
            return dict(info=dict(license=license_text,source=source,score=score,warning=""),
                        jpeg=data.decode())
        with patch.object(search, "alternative_photos") as other, patch.object(search, "browser_query") as browser, \
                patch.object(search, "analyze", side_effect=analyze):
            browser.return_value = dict(rows=[row(i) for i in [0,1,1,2,3,4,5,6]])
            result=search.find_photos("Nome", 2, None, google=True, alternatives=True)
            self.assertEqual([x["jpeg"] for x in result["photos"]],list("12345"))
            self.assertTrue(all(x["info"]["google"] for x in result["photos"]))
            browser.assert_called_once_with("Nome", 2)
            other.assert_not_called()
            browser.return_value = dict(rows=[row(1), row(2)])
            self.assertEqual(len(search.find_photos("Nome", 2, None, google=True)["photos"]),2)
            other.assert_not_called()
            other.return_value=dict(photos=[dict(jpeg=str(n)) for n in [2,3,4,5,6]])
            result=search.find_photos("Nome", 2, None, google=True, alternatives=True)
            self.assertEqual([x["jpeg"] for x in result["photos"]],list("12345"))
            self.assertFalse(search.add_distinct([{"jpeg":"a","_hash":1}],{"jpeg":"b","_hash":3}))
            browser.return_value = dict(rows=[row(0)])
            self.assertEqual(search.find_photos("Nome",0,None,google=True),
                             dict(photos=[],google="filtered",googleChecked=1,googleFaces=1))
            browser.return_value = dict(rows=[],error="noSource")
            self.assertEqual(search.find_photos("Nome",0,None,google=True),
                             dict(photos=[],google="noSource"))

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
