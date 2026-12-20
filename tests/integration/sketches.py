"""Private vector archive and two real game paths, with a simulated ChatGPT connector."""
import argparse
import json
import time
from pathlib import Path
from chatlink import Connector, MODEL
from run import MoscoGameIntegration, loopback_origin


def exercise(case, checkpoint=None):
    owner, other = case.register(), case.register()
    root = "/api/sketches"
    def get(path="", user=owner, status=200):
        return case.expect(user.request("GET", root+path), status)

    def post(path, body, status=200, user=owner):
        return case.expect(user.request("POST", root+path, body), status)

    def wait(read, interval=.1):
        for _ in range(round(12 / interval)):
            value = read()
            if value:
                return value
            time.sleep(interval)
        raise AssertionError("Timeout waiting for sketch state")

    link = Connector(case, owner)
    link.poll()
    options = dict(target=2, topic="Natura", audience="Famiglie", model=MODEL, difficulty=2, style="A mano",
                   instructions="Usa pochi colori", color=True, scope="private", blindReview=False)
    post("", {**options, "target":1001}, 400)
    post("", {**options, "scope":"global"}, 403)
    post("", {**options, "difficulty":4}, 400)
    batch = "/batch/"+post("", {**options, "difficulty":0})["id"]+"/"
    post(batch+"pause", {}, 409, other)
    post(batch+"pause", {})
    post(batch+"resume", {})
    ink = [[0,7,130,245,200,45,450,50,550,241],[0,6,550,241,130,245],
           [1,6,318,235,65,41,0],[2,5,392,248,354,375]]
    def propose(answer, lines=ink, code=200):
        # The worker runs every two seconds. Leave room for results within the
        # connector’s 300 requests per minute, even on a fast loopback network.
        job = wait(link.poll, interval=.25)
        case.assertEqual(job["game"],"sketch")
        case.assertEqual(job["sketch"]["model"],MODEL)
        link.result(job, dict(game="sketch",answer=answer,variants=[],ink=lines,review="Indizi graduali."),code)
        return job

    for _ in range(3):
        propose("Fuori",ink+[[1,8,900,20,225,222]],400)
    wait(lambda:get()["batches"][0]["state"]=="partial")
    failure=get("?blind=true")["batches"][0]["reason"]
    case.assertIn("tratto 5",failure)
    case.assertIn("CHAT_VALIDATE_INVALID",failure)
    case.assertNotIn("Fuori",failure)
    case.assertFalse(get()["cards"])
    post(batch+"resume",{})
    case.assertFalse(get("?blind=true")["batches"][0]["reason"])
    case.assertEqual(propose("Luna")["difficulty"],1)
    wait(lambda:len(get()["cards"])==1)
    post(batch+"pause",{})
    first=get()["cards"][0]
    post("/card/"+first["id"],dict(action="redraw",revision=first["revision"]))
    time.sleep(2.3)
    case.assertIsNone(link.poll())
    post(batch+"resume",{})
    case.assertEqual(propose("Luna")["difficulty"],1)
    second=propose("Sole")
    case.assertEqual(second["difficulty"],2)
    case.assertIn("Luna",second["sketch"]["exclude"])
    wait(lambda:get()["batches"][0]["state"]=="complete")
    case.assertEqual(len(get()["cards"]),2)
    case.assertEqual(sorted(c["difficulty"] for c in get()["cards"]),[1,2])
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
    filters=get("/filters")[0]
    case.assertEqual(filters["count"],2)
    case.assertFalse(get("/filters",other))
    case.move(owner,room,"start",status=400,game="sketch",sketchFilter={"category":"Sport"})
    chosen = "sketch:" + first["id"]
    case.expect(owner.request("POST", "/api/decks/sketch/move", {"ids": [chosen], "deck": "Cielo"}))
    sources = {"sketch": {"mode": "deck", "decks": ["Cielo"]}}
    case.move(owner,room,"board",status=400,sources=sources,**args)
    view = case.start(owner,room,"sketch",seconds=30,sources=sources)
    # The organiser's archive provides a test oracle for the random draw without
    # exposing a hidden answer through the public match projection.
    def uses():
        rows = case.expect(owner.request("GET", "/api/decks/sketch?reveal=true"))["cards"]
        return {row["answer"]: row["uses"] for row in rows}

    def drawn(before):
        after = uses()
        changed = [name for name, count in after.items() if count == before[name] + 1]
        case.assertEqual(len(changed), 1)
        return changed[0]

    case.assertEqual(uses(), {"Luna": 1, "Sole": 0})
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
        before = uses()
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
        answer = drawn(before)
        closed = case.submit_correct(owner, view, "Astro " + answer)
        case.assertEqual(closed["card"]["answer"], answer)
        used.add(answer)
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

    # This batch has one sample, a saved correction, a withdrawn card and a fresh
    # draft. Two more cards are still pending, so a bulk decision must wait.
    link.poll()
    created=post("",{**options,"target":6,"topic":"Bosco"})
    batch_id=created["id"]
    review="/api/queue/"+created["wave"]+"/review"
    prefix="/batch/"+batch_id+"/"
    approve=prefix+"approve-rest"

    def summary():
        return next(b for b in get()["batches"] if b["id"]==batch_id)

    def revision():
        return {"revision":summary()["revision"]}

    def drawings():
        return {c["answer"]:c for c in get()["cards"] if c["batch"]==batch_id}

    def edit_card(answer,action):
        card=drawings()[answer]
        body=dict(action=action,revision=card["revision"])
        if action in ("save","approve"):
            body.update(answer=answer,category="Bosco",audience="Famiglie",difficulty=2,variants=[])
        post("/card/"+card["id"],body)

    for answer in ("Quercia","Castagna","Pigna","Sentiero"):
        propose(answer)
    wait(lambda:summary()["produced"]==4)
    post(prefix+"pause",{})
    case.assertEqual(summary()["eligible"],4)
    post(approve,revision(),409)  # No sample has been approved in this batch.
    edit_card("Quercia","approve")
    stale=revision()
    edit_card("Castagna","save")
    edit_card("Pigna","approve")
    edit_card("Pigna","withdraw")
    case.assertEqual(summary()["eligible"],1)
    edit_card("Pigna","redraw")
    blind=get("?blind=true")
    for card in blind["cards"]:
        case.assertFalse({"answer","category","audience","note","review","variants"}.intersection(card))
    for answer,card in drawings().items():
        case.assertNotIn(answer,json.dumps(blind))
        case.assertEqual(get("/card/"+card["id"])["answer"],answer)
    case.assertEqual(summary()["approved"],1)
    current=revision()
    post(approve,stale,409)
    post(approve,current,409,other)
    post(approve,current,401,case.browser())
    post(approve,current,403,tv)
    case.expect(owner.request("POST",root+approve,current,mosco=False),403)
    case.assertEqual(get("/filters")[0]["count"],1)

    # Even a manual sample cannot authorize new drawings while paused.
    post(approve,current,409)
    case.assertEqual({name:c["state"] for name,c in drawings().items()},{
        "Quercia":"approved","Castagna":"draft","Pigna":"redraw","Sentiero":"draft",
    })
    edit_card("Pigna","stop")
    post(prefix+"resume",{})
    case.assertIn("Quercia",propose("Quercia")["sketch"]["exclude"])
    propose("Cascata")
    wait(lambda:summary()["produced"]==5)
    case.assertEqual(drawings()["Cascata"]["state"],"draft")
    case.assertEqual(summary()["approved"],1)
    post(approve,revision(),409)
    propose("Radura")
    wait(lambda:summary()["state"]=="complete")
    case.assertEqual(len(drawings()),6)
    case.assertEqual(drawings()["Radura"]["state"],"draft")
    case.assertFalse(summary()["autoApprove"])
    case.assertEqual(summary()["eligible"],3)
    preview=case.expect(owner.request("GET",review))
    case.assertEqual((preview["automatic"],preview["selective"],preview["flagged"]),(3,3,2))
    case.assertEqual({c["answer"] for c in preview["batches"][0]["flags"]},{"Castagna","Pigna"})
    case.expect(tv.request("GET",review),403)

    # A double click or another open tab must not approve or count anything twice.
    def confirm():
        return owner.request("POST",review,dict(mode="automatic",revision=preview["revision"]))

    replies=case.parallel(confirm,confirm)
    case.assertCountEqual([r.status for r in replies],[200,409])
    result=case.expect(next(r for r in replies if r.status==200))
    case.assertEqual(result["approved"],3)
    case.assertFalse(result["autoApprove"])
    case.assertNotIn("Sentiero",json.dumps(result))
    case.assertEqual(drawings()["Quercia"]["revision"],drawings()["Sentiero"]["revision"])
    case.assertEqual(summary()["approved"],4)
    for card in drawings().values():
        case.assertNotIn("automatic",card)
        case.assertNotIn("automatic",get("/card/"+card["id"]))
    forest=next(f for f in get("/filters") if f["category"]=="Bosco")
    case.assertEqual(forest["count"],4)
    case.assertFalse(get("/filters",other))
    room,_=case.teams(owner,[[owner],[other]])
    before = uses()
    selected=case.start(owner,room,"sketch",sketchFilter={"category":"Bosco"})
    case.assertNotIn(selected["card"].get("answer"),drawings())
    selected=case.move(owner,selected,"buzz")
    selected = case.submit_correct(owner, selected, drawn(before))
    case.assertIn(selected["card"]["answer"],{"Quercia","Sentiero","Cascata","Radura"})

    # An explicit review never changes future batches or protected drafts.
    case.assertFalse(summary()["autoApprove"])
    case.assertEqual(drawings()["Pigna"]["state"],"draft")
    case.assertEqual(drawings()["Radura"]["state"],"approved")
    case.assertEqual(drawings()["Castagna"]["state"],"draft")
    post(approve,revision(),409)
    post(prefix+"delete",revision(),409)
    # Polling claims a pending job. Refresh the connector before queuing it.
    if checkpoint:
        case.assertIsNone(link.poll())
    fresh=post("",{**options,"target":2})["id"]
    case.assertFalse(next(b for b in get()["batches"] if b["id"]==fresh)["autoApprove"])
    if checkpoint:
        # The approved sample survives a restart. No rolling approval exists.
        propose("Nuvola")
        wait(lambda:get()["batches"][0]["produced"]==1)
        batch_id=fresh
        post("/batch/"+fresh+"/pause",{})
        edit_card("Nuvola","approve")
        post("/batch/"+fresh+"/approve-rest",revision(),409)
        case.assertFalse(summary()["autoApprove"])
        case.assertFalse(summary()["beforeRestart"])
        # A global pause and a pending batch in another archive must survive
        # the same restart, without losing the individual pause on the sketch.
        case.expect(owner.request("POST","/api/queue/pause",{}))
        queued=case.expect(owner.request("POST","/api/prepared/quiz",
            dict(target=1,topic="Geografia",audience="Famiglie",scope="private")))
        checkpoint.write_text(json.dumps({"login":owner.credentials,"id":fresh,"queued":queued}))
    else:
        post("/batch/"+fresh+"/cancel",{})
    print("OK: sketch generation, individual and bulk approval, privacy, filters, TV, board, redraw and deletion.")



def check_restart(case, checkpoint):
    state=json.loads(checkpoint.read_text())
    owner=case.browser()
    case.expect(owner.request("POST","/api/login",state["login"]))
    batch_id=state["id"]
    archive=case.expect(owner.request("GET","/api/sketches?blind=true"))
    batch=next(b for b in archive["batches"] if b["id"]==batch_id)
    case.assertEqual(batch["approved"],1)
    case.assertFalse(batch["autoApprove"])
    case.assertTrue(batch["beforeRestart"])
    queue=case.expect(owner.request("GET","/api/queue"))
    case.assertTrue(queue["paused"])
    wave=state["queued"]["wave"]
    case.assertEqual([(b["id"],b["state"]) for b in queue["batches"] if b["wave"]==wave],
        [(batch_id,"paused"),(state["queued"]["id"],"queued")])
    path="/api/queue/"+wave+"/review"
    case.assertFalse(case.expect(owner.request("GET",path))["ready"])
    case.expect(owner.request("POST","/api/queue/cancel",{}))
    summary=case.expect(owner.request("GET",path))
    case.assertTrue(summary["ready"])
    case.assertEqual((summary["requested"],summary["generated"],summary["approved"]),(3,1,1))
    checkpoint.unlink()
    print("OK: sketch approvals, queue order and pauses survive a restart.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--ca-file", required=True)
    parser.add_argument("--base-url", type=loopback_origin, default="https://localhost:8443")
    mode=parser.add_mutually_exclusive_group()
    mode.add_argument("--prepare-restart",type=Path)
    mode.add_argument("--verify-restart",type=Path)
    args = parser.parse_args()
    fixture = MoscoGameIntegration()
    fixture.base_url = args.base_url
    fixture.ca_file = args.ca_file
    if args.verify_restart:
        check_restart(fixture,args.verify_restart)
    else:
        exercise(fixture,args.prepare_restart)
