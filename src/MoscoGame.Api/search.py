"""One name in, up to five normalized JPEG candidates out. No browser or OpenAI session."""
import base64
import html
import json
import re
import sys
import time
from urllib.error import HTTPError
from urllib.parse import urlencode, urlsplit
from urllib.request import build_opener, HTTPRedirectHandler, ProxyHandler, Request


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, *args):
        return None


client = build_opener(ProxyHandler({}), NoRedirect())
agent = "MoscoGame/1.0 (https://github.com/littlefly1969/MoscoGame; portrait review)"


def read(url, host, limit):
    parts = urlsplit(url)
    if parts.scheme != "https" or parts.netloc != host:
        raise ValueError("Unexpected image host")
    req = Request(url, headers={"User-Agent": agent})
    with client.open(req, timeout=7) as response:
        data = response.read(limit + 1)
        if len(data) > limit:
            raise ValueError("Image too large")
        return data


class SearchError(Exception):
    """Report only stable local codes, never upstream messages."""


def lookup(url, host):
    try:
        result = json.loads(read(url, host, 1024 * 1024))
        if not isinstance(result, dict):
            raise SearchError("format")
        return result
    except HTTPError as exc:
        if exc.code == 429:
            raise SearchError("limit") from exc
        if exc.code in (401, 403):
            raise SearchError("denied") from exc
        raise SearchError("http") from exc
    except TimeoutError as exc:
        raise SearchError("timeout") from exc
    except OSError as exc:
        raise SearchError("network") from exc
    except ValueError as exc:
        raise SearchError("format") from exc


def commons_query(params):
    url = "https://commons.wikimedia.org/w/api.php?" + urlencode(params)
    result = lookup(url, "commons.wikimedia.org")
    if "error" in result:
        code = result["error"].get("code") if isinstance(result["error"], dict) else None
        raise SearchError({"cirrussearch-too-busy-error": "busy", "maxlag": "lag",
                           "ratelimited": "limit"}.get(code, "api"))
    return result


def candidates(name, page):
    clean = " ".join(re.findall(r"[\w’-]+", name))
    if not clean:
        return
    query = dict(action="query", format="json", formatversion=2, generator="search",
                 gsrnamespace=6, gsrsearch=f'"{clean}" filetype:bitmap', gsrlimit=10,
                 gsroffset=page * 10, prop="imageinfo", iiprop="url|mime|extmetadata",
                 iiextmetadatafilter="Artist|LicenseShortName|LicenseUrl", iiurlwidth=960, maxlag=5)
    try:
        result = commons_query(query)
    except SearchError as exc:
        if str(exc) != "busy" or page != 0:
            raise
        # The exact category does not need the overloaded full-text search index.
        category = {k: v for k, v in query.items() if not k.startswith("gsr")}
        category.update(generator="categorymembers", gcmtitle="Category:" + clean,
                        gcmtype="file", gcmlimit=10)
        time.sleep(1)
        result = commons_query(category)
        if not result.get("query", {}).get("pages"):
            raise
    for item in sorted(result.get("query", {}).get("pages", []), key=lambda x: x.get("index", 99)):
        info = (item.get("imageinfo") or [{}])[0]
        if info.get("mime") not in ("image/jpeg", "image/png", "image/webp"):
            continue
        meta = info.get("extmetadata", {})

        def field(key):
            return " ".join(html.unescape(re.sub("<[^>]+>", "", meta.get(key, {}).get("value", ""))).split())

        license_name, author = field("LicenseShortName"), field("Artist")
        if not re.fullmatch(r"CC BY(?:-SA)? [1-4]\.0|Public domain|CC0(?: 1\.0)?", license_name, re.I):
            continue
        if not author and license_name.upper().startswith("CC BY"):
            continue
        source = "https://commons.wikimedia.org/wiki/Special:PermanentLink/" + str(item.get("lastrevid", ""))
        if not item.get("lastrevid"):
            source = "https://commons.wikimedia.org/?curid=" + str(int(item["pageid"]))
        license_text = " · ".join(filter(None, (license_name, author, field("LicenseUrl"), "Ritaglio adattato; stessa licenza")))
        if len(license_text) <= 300:
            yield info.get("thumburl") or info["url"], source, license_text


def flickr_candidates(name, page):
    clean = " ".join(re.findall(r"[\w’-]+", name))
    if not clean:
        return
    query = dict(q=f'"{clean}"', source="flickr", license="by,by-sa,cc0",
                 mature="false", page=page + 1, page_size=10)
    data = lookup("https://api.openverse.org/v1/images/?" + urlencode(query), "api.openverse.org")
    if not isinstance(data.get("results"), list):
        raise SearchError("format")
    for item in data["results"][:10]:
        if not isinstance(item, dict) or item.get("source") != "flickr" or item.get("mature") or item.get("sensitive"):
            continue
        kind, version = item.get("license"), item.get("license_version")
        if kind not in ("by", "by-sa", "cc0") or version not in ("1.0", "2.0", "2.5", "3.0", "4.0"):
            continue
        if kind == "cc0" and version != "1.0":
            continue
        creator = item.get("creator")
        author = " ".join(creator.split()) if isinstance(creator, str) else ""
        if (not author and kind != "cc0") or any(c in author for c in "<>"):
            continue
        # Construct both URLs from matching IDs. Never fetch arbitrary indexed URLs.
        page_match = re.fullmatch(r"https?://(?:www\.)?flickr\.com/photos/([A-Za-z0-9_@.-]+)/([0-9]+)/?",
                                  str(item.get("foreign_landing_url")))
        image = re.fullmatch(r"https?://(?:live|farm[0-9]+)\.staticflickr\.com/([0-9]+)/([0-9]+)_([A-Za-z0-9]+)(?:_[a-z0-9]+)?\.jpg",
                             str(item.get("url")), re.I)
        if not page_match or not image or page_match[2] != image[2] or page_match[1] in (".", ".."):
            continue
        source = f"https://www.flickr.com/photos/{page_match[1]}/{page_match[2]}/"
        url = f"https://live.staticflickr.com/{image[1]}/{image[2]}_{image[3]}_b.jpg"
        license_url = ("https://creativecommons.org/publicdomain/zero/1.0/" if kind == "cc0"
                       else f"https://creativecommons.org/licenses/{kind}/{version}/")
        label = "CC0" if kind == "cc0" else "CC " + kind.upper()
        credit = " · ".join(filter(None, (f"{label} {version}", author, license_url,
                                           "Flickr via Openverse", "Ritaglio adattato, stessa licenza")))
        if len(credit) <= 300 and len(source) <= 300:
            yield url, source, credit


def analyze(data, detector, source, license_text):
    if not data.startswith((b"\xff\xd8\xff", b"\x89PNG", b"RIFF")):
        return
    img = cv2.imdecode(np.frombuffer(data, np.uint8), cv2.IMREAD_COLOR)
    if img is None or min(img.shape[:2]) < 160:
        return
    h, w = img.shape[:2]
    scale = min(1., 960 / max(w, h))
    if scale < 1:
        img = cv2.resize(img, None, fx=scale, fy=scale, interpolation=cv2.INTER_AREA)
    h, w = img.shape[:2]
    detector.setInputSize((w, h))
    _, faces = detector.detect(img)
    if faces is None or len(faces) != 1:
        return
    face = faces[0]
    x, y, width, height = face[:4]
    eyes = sorted((face[4:6], face[6:8]), key=lambda p: p[0])
    nose, mouth = face[8:10], (face[10:12] + face[12:14]) / 2
    distance = float(np.linalg.norm(eyes[1] - eyes[0]))
    if distance < 30 or width < 72 or height < 90:
        return
    angle = float(np.degrees(np.arctan2(*(eyes[1] - eyes[0])[::-1])))
    middle = (eyes[0] + eyes[1]) / 2
    yaw = abs(float(nose[0] - middle[0])) / distance
    if yaw > .55 or abs(angle) > 30:
        return
    # Put the eyes at a common height. Keep the chin inside the common 480 px crop.
    factor = min(166 / distance, 222 / max(1, y + height - middle[1]), 330 / width)
    matrix = cv2.getRotationMatrix2D(tuple(map(float, middle)), angle, float(factor))
    matrix[:, 2] += [240, 177] - middle
    crop = cv2.warpAffine(img, matrix, (480, 480), borderMode=cv2.BORDER_REPLICATE)
    chin = [x + width / 2, y + height * .98]
    points = [np.rint(matrix @ [*point, 1]).clip(0, 479).astype(int).tolist()
              for point in [*eyes, nose, mouth, chin]]
    if not (points[1][0] - points[0][0] >= 30 and max(p[1] for p in points[:2]) <
            points[2][1] < points[3][1] < points[4][1]):
        return
    gray = cv2.cvtColor(crop[110:365, 110:370], cv2.COLOR_BGR2GRAY)
    sharp = cv2.Laplacian(gray, cv2.CV_32F).var()
    light = abs(float(gray.mean()) - 130)
    score = round(float(np.clip(100 - 80*yaw - light*.27 - abs(angle)*.45 -
                                max(0, 90-distance)*.35 - max(0, 60-sharp)*.45, 0, 100)))
    warning = "Controlla posa, luce e nitidezza." if score < 65 or face[-1] < .85 else ""
    ok, jpeg = cv2.imencode(".jpg", crop, [cv2.IMWRITE_JPEG_QUALITY, 94])
    if ok:
        return dict(info=dict(source=source, license=license_text, points=points, score=score,
                              warning=warning), jpeg=base64.b64encode(jpeg).decode("ascii"))


def collect(items, host, detector, deadline):
    photos = []
    error = "empty"
    try:
        for url, source, license_text in items:
            if time.monotonic() >= deadline:
                error = "timeout"
                break
            time.sleep(.5)
            try:
                data = read(url, host, 5_000_000)
                photo = analyze(data, detector, source, license_text)
            except HTTPError as exc:
                if exc.code == 429:
                    error = "limit"
                    break
                error = "download"
                continue
            except (ValueError, OSError, cv2.error):
                error = "download"
                continue
            if photo:
                photos.append(photo)
    except SearchError as exc:
        error = str(exc)
    except (ValueError, TypeError, KeyError, AttributeError, IndexError):
        error = "format"
    return sorted(photos, key=lambda x: -x["info"]["score"])[:5], None if photos else error


def find_photos(name, page, detector):
    start = time.monotonic()
    # Reserve time for the second catalogue within the worker's 70-second limit.
    photos, commons = collect(candidates(name, page), "upload.wikimedia.org", detector, start + 30)
    openverse = None
    if not photos:
        photos, openverse = collect(flickr_candidates(name, page), "live.staticflickr.com", detector, start + 55)
    return dict(photos=photos, commons=commons, openverse=openverse)


def run(request):
    cv2.setNumThreads(1)
    detector = cv2.FaceDetectorYN.create("/opt/faces/yunet.onnx", "", (320, 320), .72, .3)
    return find_photos(request["name"], request["page"], detector)


if __name__ == "__main__":
    import cv2
    import numpy as np
    if "--check" in sys.argv:
        cv2.setNumThreads(1)
        cv2.FaceDetectorYN.create("/opt/faces/yunet.onnx", "", (320, 320)).detect(np.zeros((320, 320, 3), np.uint8))
    else:
        print(json.dumps(run(json.load(sys.stdin))))
