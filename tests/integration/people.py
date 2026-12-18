"""Private batch lifecycle with a fake connector and no access to the Internet."""
import argparse
import json
import socketserver
import threading
import time
from chatlink import Connector
from portraits import photo, POINTS, assert_endpoint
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
    """Only approved photos feed the game. A neutral opening is not a subject."""
    room, _ = case.teams(owner, [[owner], [other]])
    catalog = "/api/portraits?forGame=true&roomId=" + room["id"]
    def faces():
        return case.expect(owner.request("GET", catalog))["items"]

    face, = faces()
    case.assertTrue(face["approvedPerson"] and face["available"] and face["personKey"])
    case.assertEqual(face["deck"], "Teatro")
    case.assertNotIn("Stella Verde", str(face))
    case.assertFalse({"aliases", "source", "points", "license"} & face.keys())
    case.expect(other.request("GET", catalog), 403)
    case.assertFalse(case.expect(other.request("GET", "/api/portraits?forGame=true"))["items"])
    deck = "/api/decks/morph"
    initial, = case.expect(owner.request("GET", deck))["cards"]
    case.assertEqual((initial["deck"], initial["uses"]), ("Teatro", 0))
    options = dict(portraits=True, portraitScope="all", profile=profile,
                   sources={"morph": {"mode": "deck", "decks": ["Teatro"]}})
    # A missing explicit mask and a different deck cannot trigger a substitute.
    stale = case.move(owner, room, "start", game="morph", seconds=4, maskId="deleted", status=403, **options)
    case.assertIn("maschera", stale["error"])
    case.move(owner, room, "start", game="morph", seconds=4, status=400,
              portraits=True, sources={"morph": {"mode": "deck", "decks": ["Altro"]}})
    playing = case.start(owner, room, "morph", seconds=4, **options)
    case.assertEqual(playing["generationResult"]["source"], "archive")
    case.assertEqual(playing["card"]["frame"], "data:image/png;base64," + preview[0])
    case.assertFalse(faces()[0]["available"])
    case.assertNotIn("Stella Verde", str(case.room_view(other, room["id"])))
    time.sleep(3.2)
    assert_endpoint(case, case.room_view(other, room["id"])["card"]["frame"], portrait)

    # A board with two turns needs two distinct faces, even with no mask.
    board, _ = case.teams(owner, [[owner], [other]])
    config = dict(rounds=1, board={"weights": {"morph": 1}, "countdown": 1}, **options)
    case.move(owner, board, "board", status=400, **config)
    extra = case.expect(owner.request("POST", "/api/portraits", photo("Secondo volto", 123)))
    case.expect(owner.request("POST", deck + "/move", {"deck": "Teatro", "ids": ["portrait:" + extra["id"]]}))
    case.move(owner, board, "board", **config)

    def wait(phase):
        for _ in range(150):
            view = case.room_view(owner, board["id"])
            if view["phase"] == phase:
                return view
            case.assertNotEqual(view["phase"], "boardBlocked")
            time.sleep(.1)
        case.fail("Morphing did not reach " + phase)

    ready = case.move(owner, wait("boardReady"), "confirmReady")
    case.move(other, ready, "confirmReady")
    case.assertEqual(wait("playing")["generationResult"]["source"], "archive")
    cards = case.expect(owner.request("GET", deck))["cards"]
    case.assertEqual(next(c for c in cards if c["id"] == initial["id"])["uses"], 2)
    # An explicit Morphing deck overrides the person deck. Deactivation is immediate.
    case.expect(owner.request("POST", deck + "/move", {"deck": "Volti scelti", "ids": [initial["id"]]}))
    case.expect(owner.request("POST", "/api/portraits/" + face["id"] + "/status", {"active": False}))
    withdrawn = next(f for f in faces() if f["approvedPerson"])
    case.assertEqual((withdrawn["deck"], withdrawn["active"]), ("Volti scelti", False))
    case.expect(owner.request("POST", "/api/portraits/" + face["id"] + "/status", {"active": True}))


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
    batch = "/" + post("", options)["id"] + "/state/"
    post("", options, 409)
    post(batch+"pause", {}, 409, other)
    post(batch+"pause", {})
    case.assertEqual(get()["batches"][0]["state"], "paused")
    post(batch+"resume", {})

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
    portrait = photo("Nome ignorato", 12)
    frames = post("/preview", dict(maskId="", points=POINTS, rgb=portrait["rgb"]))["frames"]
    case.assertEqual(len(frames), 10)
    approve = {**item,"action":"approve","photo":portrait}
    post(path, {**approve,"sheet":{**item["sheet"],"clues":["Uno"]}}, 400)
    post(path, {**approve,"photo":{**portrait,"consent":False}}, 400)
    post(path, approve)
    post(path, approve, 409)
    summary = get()["batches"][0]
    case.assertEqual((summary["state"],summary["approved"],summary["rejected"]), ("complete",1,1))
    case.assertEqual(case.expect(owner.request("GET","/api/portraits"))["items"][0]["name"],"Stella Verde")
    case.assertEqual(case.expect(owner.request("GET","/api/portraits?forGame=true"))["items"][0]["deck"],"Volti")
    record = get("/approved")[0]
    case.assertFalse(get("/approved",other))
    data = get(path)["row"]
    data["sheet"]["clues"][0] = "Una correzione"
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
    submitted=case.move(owner,booked,"submit",value="Stella Verde")
    proposed=case.move(other,submitted,"propose",value="correct")
    closed=case.move(owner,proposed,"accept")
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
            case.assertEqual(queue["batches"][0]["state"],"running")
            case.assertEqual(sum(d["withoutPhoto"] for d in queue["drafts"]),4)
            post(large+"pause", {})
            recover=large.removesuffix("state/")+"recover"
            post(recover,{},409,other)
            case.assertEqual(post(recover,{})["count"],4)
            resumed=get()
            case.assertEqual(resumed["batches"][0]["state"],"running")
            case.assertEqual({d["id"] for d in resumed["drafts"]},{d["id"] for d in drafts})
            case.assertFalse(link.poll())
    finally:
        post(large+"cancel", {})
    # A bad sibling cannot discard reviewed sheets or trigger another paid request.
    link.poll()
    partial = "/" + post("", {**options, "target":2})["id"] + "/state/"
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
        for _ in range(50):
            queue = get()
            if queue["batches"][0]["state"]=="paused":
                break
            time.sleep(.1)
        case.assertEqual(queue["batches"][0]["state"],"paused")
        case.assertIn("Scheda 2",queue["batches"][0]["reason"])
        case.assertIn("indizio 3",queue["batches"][0]["reason"])
        case.assertEqual([x["name"] for x in queue["drafts"]], ["Marco Rossi"])
        case.assertFalse(link.poll())
        post(partial+"resume", {})
        remaining = next_person()
        case.assertEqual(remaining["people"]["count"],1)
        case.assertIn("Marco Rossi",remaining["people"]["exclude"])
        link.result(remaining, {"people":[{**survivor, "name":"Altra proposta", "aliases":[]}]})
        for _ in range(50):
            if len(get()["drafts"])==2:
                break
            time.sleep(.1)
        case.assertEqual(len(get()["drafts"]),2)
    finally:
        post(partial+"cancel", {})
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
