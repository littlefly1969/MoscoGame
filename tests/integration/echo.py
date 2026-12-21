"""Manual remote, synthetic device. Never signs in to Amazon."""
import argparse
import concurrent.futures
import time
import uuid
from run import MoscoGameIntegration, loopback_origin
from chatlink import Connector, PROFILE


def free_choice(case, board):
    owner, opponent, device = case.register(), case.register(), case.browser()
    expect = case.expect
    room, _ = case.teams(owner, [[owner], [opponent]])
    tv = case.pair_tv(owner, room)
    remote = expect(owner.request("POST","/api/echo",{"name":"Studio"}))
    key = expect(device.request("POST","/api/echo/activate",{},
        headers={"Authorization":"Bearer "+remote["token"]}))["token"]
    headers = {"Authorization":"Bearer "+key,"X-Mosco-Player":str(uuid.uuid4())}
    def audio(action="poll", data=None):
        return expect(device.request("POST","/api/player/"+action,data or {},headers=headers))
    url = "/api/echo/"+remote["id"]
    connector = Connector(case,owner)
    case.assertIsNone(connector.poll())
    profile = {**PROFILE,"topic":"Pop anni Novanta","difficulty":3 if board else 0}
    options = dict(playerId=remote["id"],generate=True,profile=profile,echoSong=True)
    case.room_view(tv,room["id"])
    case.assertEqual(audio()["command"],"idle")
    case.move(owner,room,"start",status=400,game="music",**options)
    headers["X-Mosco-Output"]="-"
    audio()
    case.move(owner,room,"start",status=409,game="music",musicConsent=True,**options)
    case.assertIsNone(connector.poll())
    headers["X-Mosco-Output"]="Studio%20%C2%B7%20gruppo"
    audio()
    view=expect(owner.request("GET","/api/echo"))[0]
    case.assertTrue(view["audioOnline"])
    case.assertEqual(view["output"],"Studio · gruppo")
    case.assertFalse(view["roomId"])
    case.assertNotIn("tracks",view)
    options["musicConsent"]=True
    title={"title":"Notte segreta","artist":"I Velieri"}
    if board:
        case.move(owner,room,"board",board={"weights":{"music":1},"countdown":1},rounds=1,**options)
        job=connector.claim(concurrent.futures.Future(),"echoSong")
        connector.result(job,title)
    else:
        with concurrent.futures.ThreadPoolExecutor(max_workers=1) as pool:
            future=pool.submit(case.move,owner,room,"start",game="music",startCountdown=1,**options)
            job=connector.claim(future,"echoSong")
            connector.result(job,title)
            started=future.result()
            case.assertEqual(started["generationResult"]["source"],"chatgpt")
            case.assertNotIn(title["title"],str(started))
            case.assertEqual(started["phase"],"manualReady")
            case.assertEqual(audio()["command"],"idle")
            ready=case.move(owner,started,"confirmReady")
            case.assertEqual(ready["phase"],"manualCountdown")
            case.assertEqual(audio()["command"],"idle")
    case.assertEqual(job["topic"],profile["topic"])
    case.assertIn(job["difficulty"], (3,) if board else (1, 2, 3))
    case.assertEqual(job["audience"],profile["audience"])
    case.assertFalse(job["choices"])
    case.assertNotIn(remote["id"],str(job))
    for _ in range(60):
        view=case.room_view(tv,room["id"])
        case.assertNotIn(title["title"],str(view))
        case.assertNotIn(title["artist"],str(view))
        if view["phase"]=="boardReady":
            case.assertEqual(audio()["command"],"idle")
            partial=case.move(owner,view,"confirmReady")
            case.assertEqual(partial["phase"],"boardReady")
            case.move(opponent,partial,"confirmReady")
        work=audio()
        if work["command"]=="play":
            break
        time.sleep(.15)
    case.assertEqual(work["command"],"play")
    case.assertTrue(work["acceptPlaybackTitle"])
    case.assertEqual(work["song"],{**title,"durationMs":45000})
    case.assertTrue(expect(owner.request("GET","/api/echo"))[0]["playing"])
    expect(owner.request("POST",url+"/command",{"action":"pause"}),403)
    if not board:
        # A long provider startup stays alive without releasing Echo or starting the clock.
        for _ in range(9):
            time.sleep(1)
            case.assertEqual(audio()["command"],"play")
            case.assertEqual(case.room_view(tv,room["id"])["phase"],"musicStart")
    ack={field:work[field] for field in ("trackId","window","activity","positionMs")}
    if not board:
        # A failed search can leave Echo silent even for the stop request.
        audio("ack",{**ack,"state":"failed"})
        suspended=case.room_view(owner,room["id"])
        case.assertEqual(suspended["phase"],"suspended")
        case.assertNotIn("skipSong",case.room_view(opponent,room["id"])["actions"])
        skipped=case.move(owner,suspended,"skipSong")
        case.assertEqual(skipped["roundOutcome"],"songSkipped")
        case.assertEqual(skipped["turn"],0)
        case.assertIsNone(skipped["card"])
        case.assertEqual(audio()["command"],"idle")
        case.assertIn("repeat",skipped["actions"])
        case.room_view(tv,room["id"])
        with concurrent.futures.ThreadPoolExecutor(max_workers=1) as pool:
            future=pool.submit(case.move,owner,skipped,"repeat")
            job=connector.claim(future,"echoSong")
            connector.result(job,{"title":"Nuova canzone (Remastered2008)","artist":"I Velieri"})
            ready=future.result()
        case.assertEqual(ready["phase"],"manualReady")
        case.assertEqual(ready["currentTeamId"],suspended["currentTeamId"])
        case.move(owner,ready,"confirmReady")
        for _ in range(30):
            work=audio()
            if work["command"]=="play":
                break
            time.sleep(.15)
        case.assertEqual(work["command"],"play")
        case.assertNotEqual(work["activity"],ack["activity"])
        expect(device.request("POST","/api/player/ack",{**ack,"state":"playing","playbackTitle":"Alexa"},headers=headers),409)
        ack={field:work[field] for field in ack}
    actual={"playbackTitle":"Oltre il cielo","playbackArtist":"Le nuvole"} if board else {}
    audio("ack",{**ack,"state":"playing",**actual})
    display=case.room_view(tv,room["id"])
    case.assertEqual(display["phase"],"playing")
    case.assertNotIn("skipSong",case.room_view(owner,room["id"])["actions"])
    if not board:
        case.move(owner,display,"buzz")
        pause=audio()
        audio("ack",{**{field:pause[field] for field in ack},"state":"paused"})
        closed=case.move(owner,case.room_view(owner,room["id"]),"submit",value="Nuova canzone")
        case.assertEqual(closed["roundOutcome"],"correct")
        case.assertEqual(closed["card"]["answer"],"Nuova canzone (Remastered2008)")
    if board:
        # A re-delivered command must never replace a title after start.
        expect(device.request("POST","/api/player/ack",{**ack,"state":"playing",**actual},headers=headers),409)
        case.assertTrue(case.room_view(owner,room["id"])["musicSubstituted"])
        for view in (display,case.room_view(opponent,room["id"]),case.room_view(owner,room["id"])):
            for value in [*title.values(),*actual.values()]:
                case.assertNotIn(value,str(view))
        case.assertNotIn("musicSubstituted",display)
        case.move(owner,display,"buzz")
        pause=audio()
        case.assertEqual(pause["command"],"pause")
        case.assertEqual(pause["song"]["title"],actual["playbackTitle"])
        case.assertEqual(pause["trackId"],work["trackId"])
        checkpoint={field:pause[field] for field in ack}
        expect(device.request("POST","/api/player/ack",
            {**checkpoint,"state":"paused",**actual},headers=headers),409)
        audio("ack",{**checkpoint,"state":"paused"})
        closed=case.move(owner,case.room_view(owner,room["id"]),"submit",value=actual["playbackTitle"])
        case.assertEqual(closed["roundOutcome"],"correct")
        public=case.room_view(tv,room["id"])
        case.assertTrue(public["musicSubstituted"])
        case.assertEqual(public["card"]["answer"],actual["playbackTitle"])
        case.assertEqual(public["card"]["explanation"],actual["playbackArtist"])
        stop=audio()
        case.assertEqual(stop["command"],"stop")
        audio("ack",{**{field:stop[field] for field in ack},"state":"stopped"})
    expect(owner.request("POST",url+"/revoke",{}))
    print("OK: ChatGPT to empty Echo, verified playback, private song, board =",board)


def run(case):
    owner, stranger, device = case.register(), case.register(), case.browser()
    expect = case.expect
    room = case.create_room(owner)
    foreign = case.create_room(stranger)
    created = expect(owner.request("POST", "/api/echo", {"name":"Salotto"}))
    key = created["token"]
    url = "/api/echo/" + created["id"]
    case.assertEqual(expect(stranger.request("GET", "/api/echo")), [])

    def post(path, code=200, data=None, token=None):
        return expect(device.request("POST", "/api/echo/"+path, data or {},
                      headers={"Authorization":"Bearer "+(token or key)}),code)

    case.assertEqual(post("identify")["owner"],owner.identity["name"])
    post("listen",401)
    ticket = key
    key = post("activate")["token"]
    post("activate",401,token=ticket)
    post("listen",401,token=ticket)
    expect(stranger.request("POST",url+"/command",{"action":"play"}),403)
    expect(stranger.request("POST",url+"/revoke",{}),403)
    expect(owner.request("POST",url+"/assign",{"roomId":foreign["id"]}),403)
    expect(owner.request("POST",url+"/assign",{"roomId":room["id"]}))
    expect(owner.request("POST",url+"/command",{"action":"speak"}),400)
    expect(owner.request("POST",url+"/command",{"action":"voice"}),400)
    expect(stranger.request("POST",url+"/voice",{"code":""}),403)
    expect(owner.request("POST","/api/alexa/skill",{},mosco=False),400,404)
    expect(owner.request("POST","/api/rooms/"+room["id"]+"/voice",
                         {"action":"start","teamId":"other","window":"expired"}),403)
    expect(owner.request("POST",url+"/command",{"action":"next"}),409)

    def send():
        return expect(owner.request("POST",url+"/command",{"action":"pause"}))

    def observe():
        for _ in range(60):
            view = expect(owner.request("GET","/api/echo"))[0]
            case.assertNotIn("token",view)
            if view["online"]:
                return view
            time.sleep(.025)
        raise AssertionError("Echo not connected")

    with concurrent.futures.ThreadPoolExecutor(2) as pool:
        listen = pool.submit(post,"listen")
        case.assertEqual(observe()["roomId"],room["id"])
        command = pool.submit(send)
        job = listen.result()["job"]
        case.assertEqual(job["action"],"pause")
        receipt = {"requestId":job["requestId"],"accepted":True}
        post("ack",409,{**receipt,"requestId":"wrong"})
        post("ack",200,receipt)
        case.assertTrue(command.result()["accepted"])
        post("ack",409,receipt)
        expect(stranger.request("POST",url+"/command",{"action":"outputs"}),403)
        expect(owner.request("POST",url+"/command",{"action":"track"}),400)

        def exchange(request,reply,status=200,delay=0):
            listener=pool.submit(post,"listen")
            observe()
            result=pool.submit(owner.request,"POST",url+"/command",request,timeout=34)
            work=listener.result()["job"]
            case.assertEqual(work["action"],request["action"])
            if delay:
                time.sleep(delay)
            post("ack",200,{"requestId":work["requestId"],**reply})
            return work,expect(result.result(),status)
        item={"key":uuid.uuid4().hex,"group":True,"name":"Cinema","current":False}
        _,listing=exchange({"action":"outputs"},{"accepted":True,"code":"outputs","outputs":[{**item,"serial":"private"}]})
        case.assertEqual(listing["outputs"],[item])
        select={"action":"select","outputKey":item["key"]}
        expect(owner.request("POST",url+"/command",select),400)
        chosen,_=exchange({**select,"confirm":True},{"accepted":True,"code":"selected"})
        case.assertEqual(chosen["outputKey"],item["key"])
        expect(owner.request("POST",url+"/assign",{"roomId":""}))
        listen = pool.submit(post,"listen",401)
        case.assertEqual(observe()["roomId"],"")
        expect(owner.request("POST",url+"/revoke",{}))
        listen.result()
    post("listen",401)
    print("OK: Echo owner isolation, single use, command acknowledgment, reassignment, revocation.")


if __name__ == "__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("--ca-file",required=True)
    parser.add_argument("--base-url",type=loopback_origin,default="https://localhost:8443")
    args=parser.parse_args()
    fixture=MoscoGameIntegration()
    fixture.base_url=args.base_url
    fixture.ca_file=args.ca_file
    run(fixture)
    free_choice(fixture,False)
    free_choice(fixture,True)
