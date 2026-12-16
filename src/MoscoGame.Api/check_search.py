"""Offline checks for the photo helper, also run in the final Docker image."""
import base64
import importlib.util
import json
from pathlib import Path
import unittest
from unittest.mock import patch

spec = importlib.util.spec_from_file_location('photo_search', Path(__file__).with_name('search.py'))
search = importlib.util.module_from_spec(spec)
spec.loader.exec_module(search)


class PhotoTests(unittest.TestCase):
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
