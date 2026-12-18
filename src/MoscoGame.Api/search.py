"""One name in, up to five normalized JPEG candidates out. No account session."""
import base64
import html
import json
import re
import sys
import os
import signal
import subprocess
import time
import unicodedata
from urllib.error import HTTPError
from urllib.parse import urlencode, urlsplit
from urllib.request import build_opener, HTTPRedirectHandler, ProxyHandler, Request


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, *args):
        return None


client = build_opener(ProxyHandler({}), NoRedirect())
agent = "MoscoGame/1.0 (https://github.com/littlefly1969/MoscoGame; portrait review)"


def read(url, host, limit, deadline=None):
    parts = urlsplit(url)
    if parts.scheme != "https" or parts.netloc != host:
        raise ValueError("Unexpected image host")
    req = Request(url, headers={"User-Agent": agent})
    remaining = 7 if deadline is None else min(7, deadline - time.monotonic())
    if remaining <= 0:
        raise TimeoutError()
    with client.open(req, timeout=remaining) as response:
        data = response.read(limit + 1)
        if len(data) > limit:
            raise ValueError("Image too large")
        return data


class SearchError(Exception):
    """Report only stable local codes, never upstream messages."""


def lookup(url, host, deadline=None):
    try:
        result = json.loads(read(url, host, 1024 * 1024, deadline))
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


def wiki_query(host, params, deadline):
    if host not in ("commons.wikimedia.org", "it.wikipedia.org", "en.wikipedia.org"):
        raise ValueError("Unexpected wiki host")
    url = f"https://{host}/w/api.php?" + urlencode(params)
    result = lookup(url, host, deadline)
    if "error" in result:
        code = result["error"].get("code") if isinstance(result["error"], dict) else None
        raise SearchError({"cirrussearch-too-busy-error": "busy", "maxlag": "lag",
                           "ratelimited": "limit"}.get(code, "api"))
    return result


def image_query(**params):
    return dict(action="query", format="json", formatversion=2, maxlag=5, prop="imageinfo",
                iiprop="url|mime|size|extmetadata", iiextmetadatafilter="Artist|LicenseShortName|LicenseUrl",
                iiurlwidth=960, iiurlheight=960, **params)


def candidates(name, page, deadline=None):
    clean = " ".join(re.findall(r"[\w’-]+", name))
    if not clean:
        return
    query = image_query(generator="search", gsrnamespace=6, gsrsearch=f'"{clean}" filetype:bitmap',
                        gsrlimit=10, gsroffset=page * 10)
    try:
        result = wiki_query("commons.wikimedia.org", query, deadline)
    except SearchError as exc:
        if str(exc) != "busy" or page != 0:
            raise
        # The exact category does not need the overloaded full-text search index.
        category = {k: v for k, v in query.items() if not k.startswith("gsr")}
        category.update(generator="categorymembers", gcmtitle="Category:" + clean,
                        gcmtype="file", gcmlimit=10)
        time.sleep(1)
        result = wiki_query("commons.wikimedia.org", category, deadline)
        if not result.get("query", {}).get("pages"):
            raise
    for item in sorted(result.get("query", {}).get("pages", []), key=lambda x: x.get("index", 99)):
        yield from commons_file(item)


def commons_file(item, origin=""):
    """Only Commons metadata can authorize an article illustration for reuse."""
    info = (item.get("imageinfo") or [{}])[0]
    if (item.get("missing") or info.get("mime") not in ("image/jpeg", "image/png", "image/webp")
            or min(info.get("width", 160), info.get("height", 160)) < 160):
        return
    url = info.get("thumburl") or info.get("url", "")
    parts = urlsplit(url)
    if (parts.scheme != "https" or parts.netloc != "upload.wikimedia.org"
            or origin and not parts.path.startswith("/wikipedia/commons/")):
        return
    meta = info.get("extmetadata", {})

    def field(key):
        return " ".join(html.unescape(re.sub("<[^>]+>", "", meta.get(key, {}).get("value", ""))).split())

    license_name, author = field("LicenseShortName"), field("Artist")
    if not re.fullmatch(r"CC BY(?:-SA)? [1-4]\.0|Public domain|CC0(?: 1\.0)?", license_name, re.I):
        return
    if not author and license_name.upper().startswith("CC BY"):
        return
    if not isinstance(item.get("pageid"), int) or item["pageid"] <= 0:
        return
    source = "https://commons.wikimedia.org/?curid=" + str(item["pageid"])
    license_text = " · ".join(filter(None, (license_name, author, field("LicenseUrl"),
                                             "Ritaglio adattato, stessa licenza")))
    if len(license_text) <= 300:
        yield (url, source, license_text, origin) if origin else (url, source, license_text)


def words(text):
    plain = unicodedata.normalize("NFKD", text.casefold())
    return re.findall(r"[^\W_]+", "".join(c for c in plain if not unicodedata.combining(c)))


def article_files(result, name):
    """Keep the lead, then photos named for the subject, not every face in a biography."""
    for article in result.get("query", {}).get("pages", []):
        if (article.get("ns") != 0 or article.get("missing")
                or "disambiguation" in article.get("pageprops", {})):
            continue
        aliases = [words(re.sub(r"\s*\([^()]*\)$", "", t)) for t in (name, article["title"])]
        for index, file in enumerate([article.get("pageimage")] +
                                     [i.get("title") for i in article.get("images", []) if i.get("ns") == 6]):
            if not isinstance(file, str):
                continue
            file = re.sub(r"^(?:File|Immagine):", "", file, flags=re.I).replace("_", " ").strip()
            if (not re.fullmatch(r"[^:|#<>{}\[\]\x00-\x1f]+\.(?:jpe?g|png|webp)", file, re.I)
                    or len(file.encode()) > 240):
                continue
            tokens = words(file.rsplit(".", 1)[0])
            if not tokens or set(tokens).intersection({"signature", "firma", "logo", "flag", "stemma", "map"}):
                continue
            # A surname on its own must start the filename. A different first
            # name followed by the same surname is often a relative.
            if index == 0:
                rank = 0
            elif any(alias and set(alias) <= set(tokens) for alias in aliases):
                rank = 1
            elif any(alias and len(alias[-1]) >= 4 and tokens[0] == alias[-1] for alias in aliases):
                rank = 2
            else:
                continue
            yield rank, "File:" + file


def wikipedia_candidates(name, page, deadline=None):
    # Literal article titles only. No user-provided namespaces, multi-value
    # separators, search operators, external URLs or local Wikipedia uploads.
    clean = " ".join(re.findall(r"[\w'’().,-]+", name.replace("_", " ")))
    if not words(clean):
        return
    plain = clean.replace("’", "'")
    titles = dict.fromkeys((clean, plain, plain.title(), re.sub(r"\s*\([^()]*\)$", "", plain)))
    query = dict(action="query", format="json", formatversion=2, redirects=1, maxlag=5,
                 titles="|".join(filter(None, titles)), prop="pageimages|images|pageprops",
                 piprop="name", pilicense="free", pilimit=4, imlimit=200, ppprop="disambiguation")
    files, failure = [], None
    for language in ("it", "en"):
        try:
            result = wiki_query(language + ".wikipedia.org", query, deadline)
            for index, (rank, title) in enumerate(article_files(result, clean)):
                files.append((rank, index, language, title))
        except SearchError as exc:
            failure = exc
        except (ValueError, TypeError, KeyError, AttributeError, IndexError):
            failure = SearchError("format")
    if not files and failure:
        raise failure
    # Alternate languages after both lead images. Slice before requesting
    # metadata so "more photos" never starts again from the same lead.
    ordered = {}
    for _, _, language, title in sorted(files, key=lambda x: x[:2]):
        ordered.setdefault(title, language)
    batch = list(ordered)[page * 6:(page + 1) * 6]
    if not batch:
        return
    result = wiki_query("commons.wikimedia.org", image_query(titles="|".join(batch)), deadline)
    pages = {item["title"].replace("_", " "): item for item in result.get("query", {}).get("pages", [])
             if item.get("ns") == 6}
    for title in batch:
        if title in pages:
            yield from commons_file(pages[title], ordered[title])


def flickr_candidates(name, page, deadline=None):
    clean = " ".join(re.findall(r"[\w’-]+", name))
    if not clean:
        return
    query = dict(q=f'"{clean}"', source="flickr", license="by,by-sa,cc0",
                 mature="false", page=page + 1, page_size=10)
    data = lookup("https://api.openverse.org/v1/images/?" + urlencode(query), "api.openverse.org", deadline)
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


def analyze(data, detector, source, license_text, min_side=160):
    if not data.startswith((b"\xff\xd8\xff", b"\x89PNG", b"RIFF")):
        return
    img = cv2.imdecode(np.frombuffer(data, np.uint8), cv2.IMREAD_COLOR)
    if img is None or min(img.shape[:2]) < min_side:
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
        small = cv2.resize(gray, (9, 8), interpolation=cv2.INTER_AREA)
        fingerprint = int.from_bytes(np.packbits(small[:, 1:] > small[:, :-1]).tobytes(), "big")
        return dict(_hash=fingerprint, info=dict(source=source, license=license_text, points=points, score=score,
                              warning=warning), jpeg=base64.b64encode(jpeg).decode("ascii"))


def collect(items, host, detector, deadline, cache):
    photos = []
    error = "empty"
    try:
        for url, source, license_text, *language in items:
            if source in cache or url in cache:
                cached = cache.get(source) or cache.get(url)
                if cached:
                    photos.append(cached)
                continue
            if time.monotonic() >= deadline:
                error = "timeout"
                break
            time.sleep(.5)
            try:
                data = read(url, host, 5_000_000, deadline)
                photo = analyze(data, detector, source, license_text)
            except HTTPError as exc:
                if exc.code == 429:
                    error = "limit"
                    break
                error = "download"
                continue
            except (ValueError, OSError):
                error = "download"
                continue
            except cv2.error:
                error = "download"
                continue
            cache[source] = cache[url] = photo
            if photo:
                if language:
                    photo["info"]["wikipedia"] = language[0]
                photos.append(photo)
    except SearchError as exc:
        error = str(exc)
    except (ValueError, TypeError, KeyError, AttributeError, IndexError):
        error = "format"
    return photos, None if photos else error


def shortlist(article, catalogue):
    # Keep one viable article portrait and a distinct catalogue candidate
    # even when one feed dominates the raw scores. Display best quality first.
    def quality(photo):
        return -photo["info"]["score"]

    selected = {}
    ranked = sorted(article + catalogue, key=quality)
    alternatives = [photo for photo in ranked if not photo["info"].get("wikipedia")]
    for photo in article[:1] + alternatives[:1] + ranked:
        selected.setdefault(photo.get("jpeg") or photo["info"].get("source"), photo)
        if len(selected) == 5:
            break
    return sorted(selected.values(), key=quality)


def alternative_photos(name, page, detector, budget=55):
    start = time.monotonic()
    # Each source can use the unused time of earlier ones. Leave headroom
    # for JPEG encoding and IPC within the worker's 70-second cutoff.
    cache = {}
    article, wikipedia = collect(wikipedia_candidates(name, page, start + budget * 20 / 55), "upload.wikimedia.org",
                                 detector, start + budget * 20 / 55, cache)
    catalogue, commons = collect(candidates(name, page, start + budget * 40 / 55), "upload.wikimedia.org",
                                 detector, start + budget * 40 / 55, cache)
    openverse = None
    if not article and not catalogue:
        catalogue, openverse = collect(flickr_candidates(name, page, start + budget), "live.staticflickr.com",
                                       detector, start + budget, cache)
    return dict(photos=shortlist(article, catalogue), commons=commons, openverse=openverse, wikipedia=wikipedia)


def browser_query(name, page):
    # A per-query process group also bounds the lifetime of Chromium children.
    proc = subprocess.Popen(
        ["/usr/local/bin/node", "/opt/faces/google-images.cjs"],
        stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
        start_new_session=True, env={"HOME": "/tmp", "PATH": "/usr/local/bin:/usr/bin:/bin",
                                     "PLAYWRIGHT_BROWSERS_PATH": "/opt/chromium"})
    try:
        data, _ = proc.communicate(json.dumps(dict(name=name, page=page)).encode(), timeout=20)
        if proc.returncode or len(data) > 14_000_000:
            return dict(error="browser")
        return json.loads(data)
    except subprocess.TimeoutExpired:
        try:
            os.killpg(proc.pid, signal.SIGKILL)
        except ProcessLookupError:
            pass
        proc.communicate()
        return dict(error="timeout")


def google_photos(name, page, detector, counts):
    try:
        reply = browser_query(name, page)
    except (ValueError, OSError):
        return [], "browser"
    if not isinstance(reply, dict) or not isinstance(reply.get("rows", []), list):
        return [], "format"
    photos = []
    for row in reply.get("rows", [])[:50]:
        if not isinstance(row, dict):
            continue
        try:
            source, raw = row["source"], row["image"]
            if not isinstance(source, str) or not isinstance(raw, str) or len(raw)>260000 or len(source)>300:
                continue
            url = urlsplit(source)
            if url.scheme != "https" or not url.hostname or url.username or url.password or url.port:
                continue
            data = base64.b64decode(raw, validate=True)
            counts["googleChecked"] += 1
            # Narrow portrait thumbnails can still have a large, sharp face.
            # Keep all face geometry, alignment and quality requirements.
            photo = analyze(data, detector, source, "", min_side=112)
            if not photo:
                continue
            counts["googleFaces"] += 1
            if photo["info"]["score"] < 65 or photo["info"]["warning"]:
                continue
            photo["info"]["google"] = True
            if add_distinct(photos, photo) and len(photos) == 5:
                break
        except (KeyError, ValueError, OSError, cv2.error):
            continue
    return photos, None if photos else reply.get("error") or ("filtered" if counts["googleChecked"] else "format")


def add_distinct(photos, photo):
    # Compare the same aligned face region even when previews differ in size.
    for previous in photos:
        if previous["jpeg"] == photo["jpeg"]:
            return False
        if "_hash" in previous and "_hash" in photo and (previous["_hash"] ^ photo["_hash"]).bit_count() <= 5:
            return False
    photos.append(photo)
    return True


def find_photos(name, page, detector, *, google=False, alternatives=False, blocked=None):
    counts = dict(googleChecked=0, googleFaces=0)
    photos, status = (google_photos(name, page, detector, counts) if google and not blocked
                      else ([], blocked or "disabled"))
    result = dict(google=status)
    if status == "filtered":
        result.update(counts)
    if alternatives and len(photos)<5:
        fallback = alternative_photos(name, page, detector, 36 if google else 55)
        for photo in fallback.pop("photos"):
            if add_distinct(photos, photo) and len(photos)==5:
                break
        result.update(fallback)
    for photo in photos:
        photo.pop("_hash", None)
    return dict(result, photos=photos)


def run(request):
    cv2.setNumThreads(1)
    detector = cv2.FaceDetectorYN.create("/opt/faces/yunet.onnx", "", (320, 320), .72, .3)
    return find_photos(request["subject"], request["page"], detector, google=request.get("google") is True,
                       alternatives=request.get("alternativeSources") is True, blocked=request.get("blocked"))


if __name__ == "__main__":
    import cv2
    import numpy as np
    if "--check" in sys.argv:
        cv2.setNumThreads(1)
        cv2.FaceDetectorYN.create("/opt/faces/yunet.onnx", "", (320, 320)).detect(np.zeros((320, 320, 3), np.uint8))
    else:
        print(json.dumps(run(json.load(sys.stdin))))
