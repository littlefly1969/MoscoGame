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
    profile = {**PROFILE,"topic":"Pop anni Novanta","difficulty":3}
    options = dict(playerId=remote["id"],generate=True,profile=profile,echoSong=True)
    case.room_view(tv,room["id"])
    case.assertEqual(audio()["command"],"idle")
    case.move(owner,room,"start",status=400,game="music",**options)
    case.move(owner,room,"start",status=409,game="music",musicConsent=True,**options)
    case.assertIsNone(connector.poll())
    expect(owner.request("POST",url+"/assign",{"roomId":room["id"]}))
    options["musicConsent"]=True
    title={"title":"Notte segreta","artist":"I Velieri"}
    if board:
        case.move(owner,room,"board",board={"weights":{"music":1},"countdown":1},rounds=1,**options)
        job=connector.claim(concurrent.futures.Future(),"echoSong")
        connector.result(job,title)
    else:
        with concurrent.futures.ThreadPoolExecutor(max_workers=1) as pool:
            future=pool.submit(case.move,owner,room,"start",game="music",**options)
            job=connector.claim(future,"echoSong")
            connector.result(job,title)
            started=future.result()
            case.assertEqual(started["generationResult"]["source"],"chatgpt")
            case.assertNotIn(title["title"],str(started))
    case.assertEqual(job["topic"],profile["topic"])
    case.assertEqual(job["difficulty"],3)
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
    case.assertEqual(work["song"],{**title,"durationMs":30000})
    case.assertEqual(expect(owner.request("GET","/api/echo"))[0]["songs"],"")
    ack={field:work[field] for field in ("trackId","window","activity","positionMs")}
    audio("ack",{**ack,"state":"playing"})
    case.assertEqual(case.room_view(tv,room["id"])["phase"],"playing")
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
        # Only a persisted song on this owner's remote may reach the device.
        expect(owner.request("POST",url+"/songs",{"songs":"Nuvole - Banda Blu\nNotte - Alba"}))
        saved = expect(owner.request("GET","/api/echo"))[0]["tracks"]
        case.assertEqual([x["title"] for x in saved],["Nuvole","Notte"])
        play = {"action":"track","trackId":saved[1]["id"],"title":"Not in the list"}
        expect(stranger.request("POST",url+"/command",play),403)
        expect(stranger.request("POST",url+"/command",{"action":"outputs"}),403)
        expect(owner.request("POST",url+"/command",{"action":"track"}),400)
        expect(owner.request("POST",url+"/command",{**play,"trackId":"removed"}),409)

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
        # Cross the old 13-second transport deadline without a second command.
        job,verified=exchange(play,{"accepted":True,"code":"verified","remainingMs":63000},delay=14)
        case.assertEqual(job["song"]["title"],"Notte")
        case.assertEqual(job["song"]["artist"],"Alba")
        case.assertEqual(verified["session"],job["requestId"])
        _,wait=exchange({"action":"advance","trackId":saved[0]["id"],"after":verified["session"]},
                        {"accepted":True,"code":"waiting","remainingMs":42000})
        case.assertTrue(wait["waiting"])
        case.assertEqual(wait["session"],verified["session"])
        exchange(play,{"accepted":True},503)
        _,issue=exchange(play,{"accepted":False,"code":"different"},503)
        case.assertIn("altro titolo",issue["error"])
        expect(stranger.request("POST",url+"/command",{**play,"compare":True}),403)
        expect(owner.request("POST",url+"/command",{"action":"pause","compare":True}),400)
        report={"title":"Nuvole (Live)","artist":"Banda Blu e Ospite"}
        reply={"accepted":False,"code":"different","observed":{**report,"serial":"private"}}
        work,compared=exchange({**play,"compare":True},reply)
        case.assertTrue(work["compare"])
        case.assertEqual(compared,{"accepted":False,"code":"different","observed":report})
        _,legacy=exchange(play,reply,503)
        case.assertNotIn("Nuvole",str(legacy))
        _,invalid=exchange({**play,"compare":True},{**reply,"observed":{**report,"title":"bad\nlabel"}},503)
        case.assertNotIn("observed",invalid)
        case.assertEqual(expect(owner.request("GET","/api/echo"))[0]["tracks"],saved)
        _,issue=exchange(play,{"accepted":False,"code":"private value"},503)
        case.assertNotIn("private value",str(issue))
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
    game, _ = case.teams(owner, [[owner], [stranger]])
    tv = case.pair_tv(owner, game)
    case.room_view(tv, game["id"])
    second = expect(owner.request("POST","/api/echo",{"name":"Cucina"}))
    key = post("activate",token=second["token"])["token"]
    url = "/api/echo/"+second["id"]
    headers = {"Authorization":"Bearer "+key,"X-Mosco-Player":str(uuid.uuid4())}
    def audio(action,body):
        return expect(device.request("POST","/api/player/"+action,body,headers=headers))
    songs = {"songs":"Cielo blu - Banda Blu"}
    expect(stranger.request("POST",url+"/songs",songs),409)
    expect(owner.request("POST",url+"/songs",{"songs":"Manca artista"}),400)
    expect(owner.request("POST",url+"/songs",songs))
    case.assertEqual(expect(owner.request("GET","/api/echo"))[0]["songs"],songs["songs"])
    case.assertEqual(audio("poll",{})["command"],"idle")
    params = case.payload(game,"start",game="music",playerId=second["id"],seconds=30)
    expect(case.move_request(owner,game["id"],params),409)
    expect(owner.request("POST",url+"/assign",{"roomId":game["id"]}))
    params = case.payload(game,"start",game="music",playerId=second["id"],seconds=30)
    with concurrent.futures.ThreadPoolExecutor(2) as pool:
        listen = pool.submit(post,"listen")
        observe()
        manual = pool.submit(send)
        pending = listen.result()["job"]
        expect(case.move_request(owner,game["id"],params),409)
        expect(owner.request("POST",url+"/command",{"action":"next"}),409)
        case.assertEqual(audio("poll",{})["command"],"idle")
        post("ack",200,{"requestId":pending["requestId"],"accepted":True})
        case.assertTrue(manual.result()["accepted"])
    expect(case.move_request(owner,game["id"],params))
    expect(owner.request("POST",url+"/command",{"action":"next"}),403)
    expect(owner.request("POST",url+"/command",{"action":"outputs"}),403)
    expect(owner.request("POST",url+"/command",play),403)
    expect(owner.request("POST",url+"/songs",songs),409)
    expect(owner.request("POST",url+"/assign",{"roomId":""}),403)
    def confirm(command,state):
        msg=audio("poll",{})
        case.assertEqual(msg["command"],command)
        case.assertEqual(msg["song"]["title"],"Cielo blu")
        ack={field:msg[field] for field in ("trackId","window","activity","positionMs")}
        audio("ack",{**ack,"state":state})
    # During Echo startup the display and connector remain live, but the
    # listening clock must not run even after the old eight-second deadline.
    initial=audio("poll",{})
    for _ in range(6):
        time.sleep(1.5)
        pending=audio("poll",{})
        case.assertEqual(pending["command"],"play")
        case.assertEqual(pending["window"],initial["window"])
        screen=case.room_view(tv,game["id"])
        case.assertEqual(screen["phase"],"musicStart")
        case.assertEqual(screen["remainingMs"],30000)
        case.assertNotIn("Cielo blu",str(screen))
    confirm("play","playing")
    case.assertEqual(case.room_view(owner,game["id"])["phase"],"playing")
    case.assertNotIn("Cielo blu",str(case.room_view(tv,game["id"])))
    case.move(stranger,case.room_view(stranger,game["id"]),"buzz")
    confirm("pause","paused")
    case.assertEqual(case.room_view(stranger,game["id"])["phase"],"answering")
    expect(owner.request("POST",url+"/revoke",{}))
    expect(device.request("POST","/api/player/poll",{},headers=headers),401)
    print("OK: Echo automatic title selection, assigned game only, TV privacy and pause.")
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
