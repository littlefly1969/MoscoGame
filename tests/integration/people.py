"""Private batch lifecycle with a fake connector and no access to the Internet."""
import argparse
import json
import socketserver
import threading
import time
from chatlink import Connector
from portraits import photo, POINTS, assert_endpoint, assert_opening_mask, set_active
from run import MoscoGameIntegration, loopback_origin


class PhotoService(socketserver.StreamRequestHandler):
    """First search succeeds, the next one has no compatible replacement."""
    found = False
    requests = []

    def handle(self):
        request = json.loads(self.rfile.readline(2048))
        result = dict(photos=[], wikipedia="empty", commons="empty")
        PhotoService.requests.append(request)
        if request["subject"] == "Luna Rossa" and not PhotoService.found:
            PhotoService.found = True
            result.update(photos=[dict(jpeg="/9j/2Q==", info=dict(
                source="https://commons.wikimedia.org/?curid=42", license="CC0",
                score=85, points=POINTS, warning="", wikipedia="it"))], wikipedia=None)
        self.wfile.write(json.dumps(result).encode())


def exercise_morph(case, owner, other, preview, portrait, profile):
    """Only approved photos feed the game. The opening mask is never a subject."""
    room, _ = case.teams(owner, [[owner], [other]])
    catalog = "/api/portraits?forGame=true&roomId=" + room["id"]
    def faces():
        return case.expect(owner.request("GET", catalog))["items"]

    face, = faces()
    case.assertTrue(face["available"] and face["personKey"])
    case.assertEqual(face["deck"], "Teatro")
    case.assertNotIn("Stella Verde", str(face))
    case.assertFalse({"name", "aliases", "source", "points", "license"} & face.keys())
    case.expect(other.request("GET", catalog), 403)
    case.assertFalse(case.expect(other.request("GET", "/api/portraits?forGame=true"))["items"])
    deck = "/api/decks/morph"
    initial, = case.expect(owner.request("GET", deck))["cards"]
    case.assertEqual((initial["deck"], initial["uses"], initial["origin"]), ("Teatro", 0, "people"))
    case.expect(owner.request("POST", deck + "/export", {"ids": [initial["id"]]}), 400)
    options = dict(portraitScope="all", profile=profile,
                   sources={"morph": {"mode": "deck", "decks": ["Teatro"]}})
    case.move(owner, room, "start", game="morph", seconds=4, status=400,
              sources={"morph": {"mode": "deck", "decks": ["Altro"]}})
    playing = case.start(owner, room, "morph", seconds=4, **options)
    case.assertEqual(playing["generationResult"]["source"], "archive")
    case.assertTrue(playing["card"]["frame"] == "data:image/png;base64," + preview[0])
    assert_opening_mask(case, playing["card"]["frame"])
    case.assertFalse(faces()[0]["available"])
    hidden = str(case.room_view(other, room["id"]))
    case.assertNotIn("Stella Verde", hidden)
    case.assertNotIn("Diva del teatro", hidden)
    # A corrected alias belongs to both games and does not change the canonical name.
    closed = case.submit_correct(owner, case.move(owner, playing, "buzz"), "Diva del teatro")
    case.assertEqual(closed["card"]["answer"], "Stella Verde")
    assert_endpoint(case, closed["card"]["frame"], portrait)

    # Replacing a photo updates the approved sheet without making the person new to this room.
    person, = case.expect(owner.request("GET", "/api/people/approved"))
    url = "/api/people/approved/" + person["id"] + "/photo"
    replacement = photo(27)
    update = {**replacement, "revision": person["revision"]}
    case.expect(other.request("POST", url, update), 403)
    case.expect(owner.request("POST", url, {**update, "consent": False}), 400)
    changed = case.expect(owner.request("POST", url, update))
    case.assertTrue(changed["active"])
    case.assertEqual(changed["revision"], person["revision"] + 1)
    case.expect(owner.request("POST", url, update), 409)
    case.assertFalse(faces()[0]["available"])
    case.move(owner, closed, "repeat", status=400)
    # A two-turn board requires two distinct approved subjects, not two versions of a photo.
    board, _ = case.teams(owner, [[owner], [other]])
    config = dict(rounds=1, board={"weights": {"morph": 1}, "countdown": 1}, **options)
    case.move(owner, board, "board", status=400, **config)
    set_active(case, owner, person, False)
    case.assertFalse(faces())
    case.move(owner, board, "start", game="morph", status=400, **options)
    set_active(case, owner, person, True)
    current = case.start(owner, board, "morph", seconds=4, **options)
    case.assertTrue(current["card"]["frame"] == playing["card"]["frame"])
    final = case.submit_correct(owner, case.move(owner, current, "buzz"), "Stella Verde")
    assert_endpoint(case, final["card"]["frame"], replacement)


def exercise(case, mock_photos=False):
    owner, other = case.register(), case.register()
    api = "/api/people"
    def get(path="", user=owner, status=200):
        return case.expect(user.request("GET", api+path), status)

    def post(path, body, status=200, user=owner):
        return case.expect(user.request("POST", api+path, body), status)

    link = Connector(case, owner)
    link.poll()
    options = dict(scope="private", target=1, category="Teatro", nationality="Italia", era="Anni 90",
                   model="", difficulty=3, instructions="Scegli un attore", topic="Teatro", audience="Adulti")
    post("", {**options, "scope":"global"}, 403)
    post("", {**options, "target":0}, 400)
    case.expect(owner.request("POST", "/api/queue/pause", {}))
    batch = "/" + post("", options)["id"] + "/state/"
    queued = post("", options)["id"]
    queued_batch = get()["batches"][0]
    case.assertEqual((queued_batch["id"], queued_batch["state"]), (queued, "queued"))
    case.expect(owner.request("POST", f"/api/queue/{queued}/delete", {"revision": queued_batch["revision"]}))
    post(batch+"pause", {}, 409, other)
    post(batch+"pause", {})
    case.assertEqual(get()["batches"][0]["state"], "paused")
    post(batch+"resume", {})
    case.expect(owner.request("POST", "/api/queue/resume", {}))

    def propose(name):
        for _ in range(120):
            job = link.poll()
            if job:
                break
            time.sleep(.1)
        case.assertEqual(job["game"], "people")
        case.assertEqual(job["people"]["count"], 1)
        sheet = dict(name=name, aliases=[], category="Teatro", nationality="Italia", era="Anni 90",
                     profession="Attore", difficulty=3, biography="Attore di teatro", birthYear=1961,
                     works=[], facts=["Ha diretto uno spettacolo."], clues=["Uno","Due","Tre","Quattro","Cinque"])
        link.result(job, {"people":[sheet]})
        for _ in range(100):
            link.poll()
            drafts = get()["drafts"]
            if drafts and drafts[0]["state"] != "search":
                break
            time.sleep(.1)
        row = drafts[0]
        path = "/draft/"+row["id"]
        get(path, other, 403)
        case.assertEqual(get(path)["row"]["sheet"]["clues"], sheet["clues"])
        return path, dict(sheet=sheet, revision=row["revision"])

    path, item = propose("Luna Rossa")
    if mock_photos:
        initial = get(path)["photos"]
        case.assertEqual(initial[0]["info"]["wikipedia"], "it")
        case.assertEqual(get(path)["row"]["state"], "ready")
    # Repeat the search without asking ChatGPT for another person.
    case.assertEqual(post(path, {**item,"action":"restart"})["state"], "search")
    for _ in range(100):
        case.assertFalse(link.poll())
        retried = get(path)["row"]
        if retried["state"] != "search":
            break
        time.sleep(.1)
    case.assertEqual(retried["sheet"]["name"], "Luna Rossa")
    case.assertEqual(retried["state"], "missing")
    if mock_photos:
        case.assertIn("Wikipedia", retried["note"])
        case.assertTrue(all(set(r)=={"subject","page"} for r in PhotoService.requests))
        case.assertEqual(get(path)["photos"], initial)
        case.assertFalse(get()["drafts"][0]["recoverable"])
    item["revision"] = retried["revision"]
    post(path, {**item,"action":"reject"})
    case.assertEqual(get()["batches"][0]["approved"], 0)
    path, item = propose("Stella Verde")
    case.assertFalse(case.expect(owner.request("GET","/api/portraits"))["items"])
    case.assertFalse(case.expect(owner.request("GET","/api/portraits?forGame=true"))["items"])
    portrait = photo(12)
    frames = post("/preview", dict(points=POINTS, rgb=portrait["rgb"]))["frames"]
    case.assertEqual(len(frames), 10)
    approve = {**item,"action":"approve","photo":portrait}
    post(path, {**approve,"sheet":{**item["sheet"],"clues":["Uno"]}}, 400)
    post(path, {**approve,"photo":{**portrait,"consent":False}}, 400)
    post(path, approve)
    post(path, approve, 409)
    summary = get()["batches"][0]
    case.assertEqual((summary["state"],summary["approved"],summary["rejected"]), ("complete",1,1))
    record = get("/approved")[0]
    case.assertTrue(record["hasPhoto"] and record["active"])
    case.assertEqual(record["name"], "Stella Verde")
    case.assertNotIn("Stella Verde", str(case.expect(owner.request("GET", "/api/portraits"))))
    case.assertFalse(get("/approved",other))
    data = get(path)["row"]
    data["sheet"]["clues"][0] = "Una correzione"
    data["sheet"]["aliases"] = ["Diva del teatro"]
    change = dict(origin=record["id"],revision=data["revision"],sheet=data["sheet"])
    post("/approved",change,403,other)
    post("/approved",change)
    post("/approved",change,409)
    case.assertEqual(get(path)["row"]["sheet"]["clues"][0], "Una correzione")
    case.assertFalse(get(user=other)["batches"])
    # The approved sheet is playable without another AI request. Corrections
    # are used on future rounds; names and future clues are absent from TV.
    profile=dict(topic="Teatro",difficulty=2,audience="Famiglie",adultsOnly=False,
                 explicitContent=False)
    room,_=case.teams(owner,[[owner],[other]])
    tv=case.pair_tv(owner,room)
    inventory = case.expect(owner.request("GET", "/api/decks/person"))["cards"]
    case.assertEqual(len(inventory), 1)
    case.assertEqual(inventory[0]["origin"], "people")
    case.expect(owner.request("POST", "/api/decks/person/move", {"ids": [inventory[0]["id"]], "deck": "Teatro"}))
    # Both database views must expose the exact same approved entity and sheet,
    # including a corrected clue and a deck rename made from only one game.
    def shared_entry(game):
        row, = case.expect(owner.request("GET", "/api/decks/" + game + "?reveal=true"))["cards"]
        return row
    hints, morph = shared_entry("person"), shared_entry("morph")
    case.assertEqual(hints["id"], "people:" + record["personId"])
    for key in ("id", "deck", "state", "card", "difficulty", "scope"):
        case.assertEqual(hints[key], morph[key])
    case.assertEqual((morph["deck"], morph["card"]["clues"][0]), ("Teatro", "Una correzione"))
    print("OK: PostgreSQL shared person and morph identity, edited clues and deck.")
    room=case.room_view(owner,room["id"])
    case.move(owner,room,"start",game="person",sources={"person": {"mode":"deck","decks":["Altro"]}},status=400)
    playing=case.start(owner,room,"person",sources={"person": {"mode":"deck","decks":["Teatro"]}},profile=profile)
    case.assertEqual(playing["generationResult"]["source"],"archive")
    case.assertEqual(playing["card"]["items"],["Una correzione"])
    hidden=case.room_view(tv,room["id"])
    case.assertEqual(hidden["card"]["answer"],"")
    case.assertEqual(hidden["card"]["items"],["Una correzione"])
    case.assertNotIn("Stella Verde",str(hidden))
    booked=case.move(owner,playing,"buzz")
    closed=case.submit_correct(owner,booked,"Stella Verde")
    case.assertEqual(closed["card"]["answer"],"Stella Verde")
    case.assertEqual(len(closed["card"]["items"]),5)
    foreign,_=case.teams(other,[[other],[owner]])
    case.move(other,foreign,"start",game="person",personArchive=True,profile=profile,status=400)
    # Even old clients requesting a fallback cannot cross the owner's archive boundary.
    case.move(other,foreign,"start",game="person",personArchive=True,profile={**profile,"fallback":True},status=400)
    backed=case.room_view(other,foreign["id"])
    case.assertEqual(backed["phase"],"lobby")
    case.assertIsNone(backed["card"])
    case.assertNotIn("Stella Verde",str(backed))
    exercise_morph(case, owner, other, frames, portrait, profile)
    # A large reviewed group must reach the database through the PC connector too.
    link.poll()
    large = "/" + post("", {**options, "target":4})["id"] + "/state/"
    try:
        for _ in range(120):
            job = link.poll()
            if job:
                break
            time.sleep(.1)
        case.assertEqual(job["people"]["count"], 4)
        sheets = [{**item["sheet"], "name":f"Proposta {i}", "biography":"è"*600,
                   "aliases":[str(n)+"a"*79 for n in range(8)],
                   "works":[str(n)+"x"*158 for n in range(5)],
                   "facts":[str(n)+"x"*238 for n in range(4)],
                   "clues":[str(n)+"y"*238 for n in range(5)]} for i in range(4)]
        payload = {"people":sheets}
        case.assertGreater(len(json.dumps(payload)), 16384)
        link.result(job, payload)
        for _ in range(60):
            drafts = get()["drafts"]
            if len(drafts)==4:
                break
            time.sleep(.1)
        case.assertEqual({d["name"] for d in drafts}, {s["name"] for s in sheets})
        case.assertEqual(get("/draft/"+drafts[0]["id"])["row"]["sheet"]["biography"], "è"*600)
        if mock_photos:
            for _ in range(150):
                queue=get()
                if sum(d["recoverable"] for d in queue["drafts"])==4:
                    break
                time.sleep(.1)
            case.assertEqual(queue["batches"][0]["state"],"complete")
            case.assertEqual(sum(d["withoutPhoto"] for d in queue["drafts"]),4)
            review_path = "/api/queue/" + queue["batches"][0]["wave"] + "/review"
            summary = case.expect(owner.request("GET", review_path))
            case.assertTrue(summary["ready"])
            case.assertEqual((summary["flagged"], summary["automatic"]), (4, 0))
            unchanged = case.expect(owner.request("POST", review_path,
                {"mode": "automatic", "revision": summary["revision"]}))
            case.assertEqual(unchanged["approved"], 0)
            case.assertEqual(get()["drafts"], queue["drafts"])
            recover=large.removesuffix("state/")+"recover"
            post(recover,{},409,other)
            case.assertEqual(post(recover,{})["count"],4)
            resumed=get()
            case.assertEqual(resumed["batches"][0]["state"],"running")
            case.assertEqual({d["id"] for d in resumed["drafts"]},{d["id"] for d in drafts})
            case.assertFalse(link.poll())
    finally:
        post(large+"cancel", {})
    case.assertEqual({d["id"] for d in get()["drafts"]}, {d["id"] for d in drafts})
    post(large+"delete", {}, 409, other)
    post(large+"delete", {}, 409)
    # A bad sibling cannot discard reviewed sheets. Request only missing slots.
    link.poll()
    partial_id = post("", {**options, "target":2})["id"]
    partial = "/" + partial_id + "/state/"

    def new_drafts(queue):
        return [d for d in queue["drafts"] if d["batch"] == partial_id]

    try:
        def next_person():
            for _ in range(120):
                work = link.poll()
                if work:
                    return work
                time.sleep(.1)
            raise AssertionError("Nessuna richiesta per il lotto")
        work = next_person()
        case.assertEqual(work["people"]["count"], 2)
        survivor = {**item["sheet"], "name":"Marco Rossi", "aliases":["Rossi"],
                    "clues":["Nel prossimo turno","Due","Tre","Quattro","Cinque"]}
        link.result(work, {"people":[survivor], "skipped":[{"sheet":2,"rule":"reveal","item":3}]})
        remaining = next_person()
        queue = get()
        case.assertEqual(queue["batches"][0]["state"],"running")
        case.assertIn("Scheda 2",queue["batches"][0]["reason"])
        case.assertIn("indizio 3",queue["batches"][0]["reason"])
        case.assertEqual([x["name"] for x in new_drafts(queue)], ["Marco Rossi"])
        case.assertEqual(remaining["people"]["count"],1)
        case.assertIn("Marco Rossi",remaining["people"]["exclude"])
        link.result(remaining, {"people":[{**survivor, "name":"Altra proposta", "aliases":[]}]})
        for _ in range(50):
            if len(new_drafts(get()))==2:
                break
            time.sleep(.1)
        case.assertEqual(len(new_drafts(get())),2)
    finally:
        if get()["batches"][0]["state"] != "complete":
            post(partial+"cancel", {})
        case.assertEqual(len(new_drafts(get())), 2)
    print("OK: personal connector, queue, replacements, preview, permission checks and atomic approval.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--ca-file", required=True)
    parser.add_argument("--base-url", type=loopback_origin, default="https://localhost:8443")
    parser.add_argument("--mock-photo-socket")
    args = parser.parse_args()
    fixture = MoscoGameIntegration()
    fixture.base_url = args.base_url
    fixture.ca_file = args.ca_file
    if args.mock_photo_socket:
        with socketserver.UnixStreamServer(args.mock_photo_socket, PhotoService) as service:
            threading.Thread(target=service.serve_forever, daemon=True).start()
            try:
                exercise(fixture, mock_photos=True)
            finally:
                service.shutdown()
    else:
        exercise(fixture)
