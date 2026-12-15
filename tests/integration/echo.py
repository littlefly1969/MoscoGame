"""Manual remote, synthetic device. Never signs in to Amazon."""
import argparse
import concurrent.futures
import time
import uuid
from run import MoscoGameIntegration, loopback_origin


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
    expect(case.move_request(owner,game["id"],params))
    expect(owner.request("POST",url+"/command",{"action":"next"}),403)
    expect(owner.request("POST",url+"/songs",songs),409)
    expect(owner.request("POST",url+"/assign",{"roomId":""}),403)
    def confirm(command,state):
        msg=audio("poll",{})
        case.assertEqual(msg["command"],command)
        case.assertEqual(msg["song"]["title"],"Cielo blu")
        ack={field:msg[field] for field in ("trackId","window","activity","positionMs")}
        audio("ack",{**ack,"state":state})
    confirm("play","playing")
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
