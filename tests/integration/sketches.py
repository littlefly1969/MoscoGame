"""Private vector archive and two real game paths, with a simulated ChatGPT connector."""
import argparse
import json
import time
from chatlink import Connector, MODEL
from run import MoscoGameIntegration, loopback_origin


def exercise(case):
    owner, other = case.register(), case.register()
    root = "/api/sketches"
    def get(path="", user=owner, status=200):
        return case.expect(user.request("GET", root+path), status)

    def post(path, body, status=200, user=owner):
        return case.expect(user.request("POST", root+path, body), status)

    def wait(read):
        for _ in range(120):
            value = read()
            if value:
                return value
            time.sleep(.1)
        raise AssertionError("Timeout waiting for sketch state")

    link = Connector(case, owner)
    link.poll()
    options = dict(target=2, topic="Natura", audience="Famiglie", model=MODEL, difficulty=2, style="A mano",
                   instructions="Usa pochi colori", color=True, scope="private", blindReview=False)
    post("", {**options, "target":201}, 400)
    post("", {**options, "scope":"global"}, 403)
    batch = "/batch/"+post("", options)["id"]+"/"
    post("", options, 409)
    post(batch+"pause", {}, 409, other)
    post(batch+"pause", {})
    post(batch+"resume", {})
    ink = [[0,7,130,245,200,45,450,50,550,241],[0,6,550,241,130,245],
           [1,6,318,235,65,41,0],[2,5,392,248,354,375]]
    def propose(answer, lines=ink, code=200):
        job = wait(link.poll)
        case.assertEqual(job["game"],"sketch")
        case.assertEqual(job["sketch"]["model"],MODEL)
        link.result(job, dict(game="sketch",answer=answer,variants=[],ink=lines,review="Indizi graduali."),code)
        return job

    propose("Fuori",ink+[[1,8,900,20,225,222]],400)
    wait(lambda:get()["batches"][0]["state"]=="paused")
    case.assertFalse(get()["cards"])
    post(batch+"resume",{})
    propose("Luna")
    wait(lambda:len(get()["cards"])==1)
    post(batch+"pause",{})
    first=get()["cards"][0]
    post("/card/"+first["id"],dict(action="redraw",revision=first["revision"]))
    time.sleep(2.3)
    case.assertIsNone(link.poll())
    post(batch+"resume",{})
    propose("Luna")
    case.assertIn("Luna",propose("Sole")["sketch"]["exclude"])
    wait(lambda:get()["batches"][0]["state"]=="complete")
    case.assertEqual(len(get()["cards"]),2)
    case.assertEqual(get(user=other)["cards"],[])
    room, _ = case.teams(owner,[[owner],[other]])
    tv = case.pair_tv(owner,room)
    room = case.room_view(owner,room["id"])
    case.move(owner,room,"start",game="sketch",status=400)
    case.move(owner,room,"start",game="sketch",generate=True,status=400)
    args = dict(board=dict(weights={"sketch":1},interval=2,countdown=1,sketchSeconds=20),rounds=1,generate=True)
    for i,c in enumerate(get()["cards"]):
        path = "/card/"+c["id"]
        get(path,other,403)
        detail = get(path)
        case.assertEqual(len(detail["sketch"]["lines"]),4)
        edit = dict(revision=c["revision"],action="approve",answer=c["answer"],category="Natura",
                    difficulty=2,audience="Famiglie",variants=["Astro "+c["answer"]])
        post(path,edit,409,other)
        post(path,{**edit,"variants":[c["answer"]]},400)
        post(path,edit)
        post(path,edit,409)
        if i==0:
            case.move(owner,room,"board",status=400,**args)
    case.assertEqual(get("/filters")[0]["count"],2)
    case.assertFalse(get("/filters",other))
    case.move(owner,room,"start",status=400,game="sketch",sketchFilter={"category":"Sport"})
    view = case.start(owner,room,"sketch",seconds=30)
    observed = case.room_view(tv,room["id"])
    case.assertNotIn("Luna",json.dumps(observed))
    case.assertNotIn("Sole",json.dumps(observed))
    case.assertLess(len(observed["card"]["sketch"]["lines"]),4)
    case.assertEqual(view["generationResult"]["source"],"archive")
    case.assertNotIn("stroke",view["actions"])
    room,_ = case.teams(owner,[[owner],[other]])
    case.move(owner,room,"board",**args)
    def phase(name):
        current = case.room_view(owner,room["id"])
        return current if current["phase"]==name else None
    used = set()
    for _ in range(2):
        view = wait(lambda:phase("boardReady"))
        case.assertIsNone(view["card"])
        view = case.move(owner,view,"confirmReady")
        case.move(other,view,"confirmReady")
        view = wait(lambda:phase("playing"))
        case.assertEqual(view["card"]["sketch"]["durationMs"],18000)
        case.assertFalse(view["generationResult"]["requestedAI"])
        view = case.move(owner,view,"buzz")
        time.sleep(.15)
        case.assertEqual(view["card"]["sketch"],case.room_view(other,room["id"])["card"]["sketch"])
        verdict = case.move(owner,view,"submit",value="Astro Sole")
        proposed = case.move(other,verdict,"propose",value="correct")
        closed = case.move(owner,proposed,"accept")
        used.add(closed["card"]["answer"])
        case.assertEqual(verdict["answerMatches"],closed["card"]["answer"]=="Sole")
        case.assertEqual(len(closed["card"]["sketch"]["lines"]),4)
    case.assertEqual(used,{"Luna","Sole"})
    c=get()["cards"][0]
    path="/card/"+c["id"]
    link.poll()
    post(path,dict(action="redraw",revision=c["revision"]))
    case.assertEqual(get("/filters")[0]["count"],1)
    propose(c["answer"])
    wait(lambda:get()["cards"][0]["state"]=="draft")
    post(path,dict(action="delete",revision=get(path)["revision"]))
    get(path,owner,403)
    print("OK: sketch generation, validation, approval, privacy, TV, board, clocks, redraw and deletion.")



if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--ca-file", required=True)
    parser.add_argument("--base-url", type=loopback_origin, default="https://localhost:8443")
    args = parser.parse_args()
    fixture = MoscoGameIntegration()
    fixture.base_url = args.base_url
    fixture.ca_file = args.ca_file
    exercise(fixture)
