"""Private batch lifecycle with a fake connector and no access to the Internet."""
import argparse
import json
import socketserver
import threading
import time
from chatlink import Connector
from portraits import photo, POINTS
from run import MoscoGameIntegration, loopback_origin


class PhotoService(socketserver.StreamRequestHandler):
    """First search succeeds, the next one has no compatible replacement."""
    found = False
    requests = []

    def handle(self):
        request = json.loads(self.rfile.readline(2048))
        if "action" in request:
            response=dict(state="waiting",image="/9j/2Q==",frame=31,seconds=290)
            if request["action"]=="click" and request["frame"]==31:
                response=dict(state="verified")
            self.wfile.write(json.dumps(response).encode())
            return
        result = dict(photos=[], wikipedia="empty", commons="empty")
        PhotoService.requests.append(request)
        if request["google"] and not request["alternativeSources"]:
            result = dict(photos=[],google="filtered",googleChecked=23,googleFaces=2)
            if request["subject"]=="Test Verifica":
                result=dict(photos=[],google="challenge")
        if request["subject"] == "Luna Rossa" and request["alternativeSources"] is True and not PhotoService.found:
            PhotoService.found = True
            result.update(photos=[dict(jpeg="/9j/2Q==", info=dict(
                source="https://commons.wikimedia.org/?curid=42", license="CC0",
                score=85, points=POINTS, warning="", wikipedia="it"))], wikipedia=None)
        self.wfile.write(json.dumps(result).encode())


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
    batch = "/" + post("", {**options, "alternativeSources":True})["id"] + "/state/"
    case.assertTrue(get()["batches"][0]["options"]["alternativeSources"])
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
        case.assertTrue(all(r["alternativeSources"] for r in PhotoService.requests))
        case.assertEqual(get(path)["photos"], initial)
        case.assertFalse(get()["drafts"][0]["recoverable"])
    item["revision"] = retried["revision"]
    post(path, {**item,"action":"reject"})
    case.assertEqual(get()["batches"][0]["approved"], 0)
    path, item = propose("Stella Verde")
    case.assertFalse(case.expect(owner.request("GET","/api/portraits"))["items"])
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
                 explicitContent=False,fallback=False)
    room,_=case.teams(owner,[[owner],[other]])
    tv=case.pair_tv(owner,room)
    playing=case.start(owner,case.room_view(owner,room["id"]),"person",personArchive=True,profile=profile)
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
    backed=case.start(other,foreign,"person",personArchive=True,profile={**profile,"fallback":True})
    case.assertEqual(backed["generationResult"]["source"],"fallback")
    case.assertNotIn("Stella Verde",str(backed))
    # A large reviewed group must reach the database through the PC connector too.
    link.poll()
    large = "/" + post("", {**options, "target":10})["id"] + "/state/"
    case.assertFalse(get()["batches"][0]["options"]["alternativeSources"])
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
            for _ in range(120):
                queue=get()
                if queue["batches"][0]["state"]=="paused":
                    break
                time.sleep(.1)
            case.assertEqual(queue["batches"][0]["state"],"paused")
            case.assertIn("Tre ricerche",queue["batches"][0]["reason"])
            case.assertIn("23",queue["batches"][0]["reason"])
            case.assertEqual(sum(d["recoverable"] for d in queue["drafts"]),3)
            recover=large.removesuffix("state/")+"recover"
            post(recover,{"alternativeSources":True},409,other)
            case.assertEqual(post(recover,{"alternativeSources":True})["count"],3)
            resumed=get()
            case.assertTrue(resumed["batches"][0]["options"]["alternativeSources"])
            case.assertEqual({d["id"] for d in resumed["drafts"]},{d["id"] for d in drafts})
            case.assertFalse(link.poll())
    finally:
        post(large+"cancel", {})
    if mock_photos:
        paused="/"+post("",options)["id"]
        verify=paused+"/verification"
        try:
            post(verify,{"action":"open"},403)
            for _ in range(120):
                job=link.poll()
                if job:
                    break
                time.sleep(.1)
            link.result(job,{"people":[{**item["sheet"],"name":"Test Verifica","aliases":[]}]})
            for _ in range(100):
                queue=get()
                if queue["batches"][0]["state"]=="paused":
                    break
                time.sleep(.1)
            case.assertTrue(queue["batches"][0]["googleCheck"])
            case.assertEqual(queue["batches"][0]["state"],"paused")
            case.assertEqual(PhotoService.requests[-1]["batch"],paused[1:])
            post(verify,{"action":"open"},403,other)
            post(verify,{"action":"navigate"},400)
            post(verify,{"action":"click","x":480,"y":0,"frame":31},400)
            view=post(verify,{"action":"open"})
            case.assertEqual(view["state"],"waiting")
            click={"action":"click","x":20,"y":30,"frame":view["frame"]}
            post(verify,click,403,other)
            case.assertEqual(post(verify,click)["state"],"verified")
            case.assertFalse(get()["batches"][0]["googleCheck"])
            case.assertEqual(get()["batches"][0]["state"],"paused")
            post(verify,click,403)
            case.assertEqual(post(paused+"/recover",{"alternativeSources":False})["count"],1)
        finally:
            post(paused+"/state/cancel",{})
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
