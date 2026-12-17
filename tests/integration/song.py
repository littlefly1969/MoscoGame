"""Loopback-only music round using a simulated audio player, no audio files."""
import argparse
import concurrent.futures
import json
import time
import uuid

from chatlink import Connector, PROFILE
from client import loopback_origin
from run import MoscoGameIntegration, team_by_id


TRACKS = [
    {"title": "Girasoli notturni", "artist": "Rita Nuvola", "durationMs": 180000},
    {"title": "Polvere di rame", "artist": "Il Trio di Nebbia", "durationMs": 150000},
]


def exercise(case):
    expect = case.expect
    owner, opponent = case.register(), case.register()
    room, (red, blue) = case.teams(owner, [[owner], [opponent]])
    other, _ = case.teams(owner, [[owner], [opponent]])
    device = case.browser()

    def register(user, name):
        return expect(user.request("POST", "/api/players", {"name": name}))

    def inventory():
        players = expect(owner.request("GET", "/api/players"))
        case.assertEqual(len(players), 1)
        case.assertNotIn("token", players[0])
        case.assertNotIn("digest", players[0])
        return players[0]

    def private(data):
        text = json.dumps(data, ensure_ascii=False).casefold()
        for track in TRACKS:
            for field in ("title", "artist"):
                case.assertNotIn(track[field].casefold(), text)

    player = register(owner, "Salotto")
    player_id = player["id"]
    revoke = f"/api/players/{player_id}/revoke"
    case.assertTrue(player["token"])
    case.assertEqual(inventory()["id"], player_id)
    case.assertEqual(inventory()["tracks"], 0)
    case.assertEqual(expect(opponent.request("GET", "/api/players")), [])
    expect(opponent.request("POST", revoke, {}), 403)
    foreign = register(opponent, "Cucina")
    auth = {"Authorization": "Bearer " + player["token"], "X-Mosco-Player": str(uuid.uuid4())}
    foreign_auth = {"Authorization": "Bearer " + foreign["token"], "X-Mosco-Player": str(uuid.uuid4())}

    def call(path, body, *statuses, headers=auth):
        return expect(device.request("POST", "/api/player/" + path, body, headers=headers), *statuses)

    def poll(command):
        data = call("poll", {})
        case.assertEqual(data["command"], command)
        if command in ("play", "pause", "resume", "stop"):
            for field in ("activity", "window", "trackId"):
                case.assertTrue(data[field])
            case.assertGreaterEqual(data["positionMs"], 0)
        return data

    def ack(command, state, *statuses, headers=auth, **changes):
        body = {key: command[key] for key in ("window", "activity", "trackId", "positionMs")}
        call("ack", {**body, "state": state, **changes}, *statuses, headers=headers)

    def refused(target, **fields):
        payload = case.payload(target, "start", game="music", seconds=30, **fields)
        expect(case.move_request(owner, target["id"], payload), 400, 403, 409, 503)
        view = case.room_view(owner, target["id"])
        case.assertEqual((view["phase"], view["revision"]), ("lobby", target["revision"]))

    def view(phase, target=room):
        result = case.room_view(owner, target["id"])
        case.assertEqual(result["phase"], phase)
        return result

    # An owner cookie cannot replace a player token, or vice versa.
    expect(owner.request("POST", "/api/player/poll", {}), 401)
    expect(device.request("GET", "/api/players", headers=auth), 401)
    expect(device.request("GET", "/api/rooms/" + room["id"], headers=auth), 401)
    expect(device.request("POST", "/api/player/catalog", {"tracks": TRACKS}, headers=auth, mosco=False), 403)
    call("poll", {}, 401, headers={**auth, "Authorization": "Bearer invalid"})
    first = TRACKS[0]
    for invalid in (
        [], [dict(first, title="X" * 101)], [dict(first, artist="Y" * 101)],
        [dict(first, durationMs=29999)], [dict(first, durationMs=3600001)],
        [dict(first, durationMs=30000.5)],
        [dict(first, title=f"Brano {n}") for n in range(101)],
    ):
        call("catalog", {"tracks": invalid}, 400)
    case.assertEqual(inventory()["tracks"], 0)
    ids = call("catalog", {"tracks": TRACKS})["ids"]
    case.assertEqual(len(ids), len(TRACKS))
    case.assertEqual(len(set(ids)), len(ids))
    tracks = dict(zip(ids, TRACKS))
    poll("idle")
    duplicate = {**auth, "X-Mosco-Player": str(uuid.uuid4())}
    call("poll", {}, 403, 409, headers=duplicate)
    info = inventory()
    private(info)
    case.assertTrue(info["online"])
    case.assertEqual(info["tracks"], len(TRACKS))
    case.assertFalse(info["roomId"])

    # No music until a display is actually present and a valid player is selected.
    refused(room, playerId=player_id)
    tv = case.pair_tv(owner, room)
    case.room_view(tv, room["id"])
    expect(tv.request("GET", "/api/players"), 403)
    refused(room)
    refused(room, playerId="missing")
    call("catalog", {"tracks": TRACKS}, headers=foreign_auth)
    call("poll", {}, headers=foreign_auth)
    refused(room, playerId=foreign["id"])
    other_tv = case.pair_tv(owner, other)
    case.room_view(other_tv, other["id"])

    poll("idle")
    case.room_view(tv, room["id"])
    start = case.payload(room, "start", game="music", playerId=player_id, seconds=30)
    pending = expect(case.move_request(owner, room["id"], start))
    case.assertEqual(pending["phase"], "musicStart")
    private(pending)
    case.assertNotIn("buzz", pending["actions"])
    play = poll("play")
    track = tracks[play["trackId"]]
    call("catalog", {"tracks": TRACKS}, 409)
    case.assertEqual(inventory()["roomId"], room["id"])
    # Retrying the same move and polling twice cannot pick another song or restart the clock.
    retry = expect(case.move_request(owner, room["id"], start))
    case.assertEqual(retry["revision"], pending["revision"])
    case.assertEqual(poll("play"), play)
    case.assertEqual(view("musicStart")["remainingMs"], 30000)
    refused(other, playerId=player_id)
    case.assertEqual(call("poll", {}, headers=foreign_auth)["command"], "idle")
    ack(play, "playing", 403, 409, headers=duplicate)
    ack(play, "playing", 403, 409, headers=foreign_auth)
    ack(play, "playing", 409, window="stale")
    ack(play, "playing", 409, activity="stale")
    ack(play, "playing", 409, trackId=next(key for key in ids if key != play["trackId"]))
    case.assertEqual(view("musicStart")["revision"], pending["revision"])
    ack(play, "playing")
    playing = view("playing")
    ack(play, "playing", 200, 409)
    case.assertEqual(view("playing")["revision"], playing["revision"])
    for actor in (owner, opponent, tv):
        private(case.room_view(actor, room["id"]))
    time.sleep(.15)
    case.assertLess(view("playing")["remainingMs"], 30000)

    def pause(actor, active, offset):
        booked = case.move(actor, active, "buzz")
        case.assertEqual(booked["phase"], "musicPause")
        case.assertNotIn("submit", booked["actions"])
        command = poll("pause")
        case.assertEqual(command["trackId"], play["trackId"])
        case.assertEqual(command["activity"], play["activity"])
        ack(play, "playing", 409)
        time.sleep(.1)
        case.assertEqual(view("musicPause")["remainingMs"], booked["remainingMs"])
        ack(command, "paused", positionMs=offset)
        answering = view("answering")
        case.assertEqual(answering["remainingMs"], booked["remainingMs"])
        case.assertGreater(answering["responseRemainingMs"], 0)
        private(case.room_view(tv, room["id"]))
        return answering, command

    offset = play["positionMs"] + 200
    answering, pause1 = pause(opponent, playing, offset)
    case.assertEqual(answering["answerTeamId"], blue)
    case.move(owner, answering, "submit", status=403, value="Sbagliato")
    wrong = case.move(opponent, answering, "submit", value="Titolo inventato")
    case.assertFalse(wrong["answerMatches"])
    proposal = case.move(owner, wrong, "propose", value="wrong")
    ready = case.move(opponent, proposal, "accept")
    case.assertEqual(team_by_id(ready, blue)["score"], -1)
    first_vote = case.move(owner, ready, "resume")
    case.assertEqual(first_vote["phase"], "ready")
    private(case.room_view(tv, room["id"]))
    resuming = case.move(opponent, first_vote, "resume")
    case.assertEqual(resuming["phase"], "musicResume")
    case.assertNotIn("buzz", resuming["actions"])
    resume = poll("resume")
    case.assertEqual(resume["positionMs"], offset)
    case.assertEqual(resume["trackId"], play["trackId"])
    ack(pause1, "paused", 409, positionMs=offset)
    ack(resume, "playing")
    resumed = view("playing")
    case.assertLessEqual(resumed["remainingMs"], answering["remainingMs"])
    retry, _ = pause(owner, resumed, offset + 100)
    correct = case.move(owner, retry, "submit", value=track["title"])
    case.assertTrue(correct["answerMatches"])
    proposal = case.move(opponent, correct, "propose", value="correct")
    closed = case.move(owner, proposal, "accept")
    case.assertEqual(closed["phase"], "roundEnd")
    case.assertEqual(team_by_id(closed, red)["score"], 3)
    case.assertIn(track["title"], case.room_view(tv, room["id"])["card"]["answer"])

    # A pending stop keeps the lease: a second room may only play after stop ACK.
    stop = poll("stop")
    case.room_view(other_tv, other["id"])
    refused(other, playerId=player_id)
    case.assertEqual(inventory()["roomId"], room["id"])
    ack(stop, "stopped")
    poll("idle")
    case.assertFalse(inventory()["roomId"])
    case.room_view(other_tv, other["id"])
    # Only the organizer can choose to share metadata. A model selects from authorized tracks.
    connector = Connector(case, owner)
    case.assertIsNone(connector.poll())
    options = dict(game="music", seconds=30, playerId=player_id, generate=True, provider="chatgpt", profile=PROFILE)
    case.move(owner, other, "start", status=400, **options)
    case.move(owner, other, "start", status=409, musicConsent=True, echoSong=True, **options)
    case.assertIsNone(connector.poll())
    with concurrent.futures.ThreadPoolExecutor(max_workers=1) as pool:
        future = pool.submit(case.move, owner, other, "start", musicConsent=True, **options)
        job = connector.claim(future, "music")
        choices = job["choices"]
        case.assertEqual(len(choices), len(TRACKS))
        case.assertTrue(all(c["id"] not in ids for c in choices))
        case.assertEqual({(choice["title"], choice["artist"]) for choice in choices},
                         {(track["title"], track["artist"]) for track in TRACKS})
        case.assertNotIn(player["token"], json.dumps(job))
        selected = next(choice for choice in choices if choice["title"] == TRACKS[1]["title"])
        connector.result(job, {"choiceId": selected["id"]})
        second = future.result()
    case.assertEqual(second["generationResult"]["source"], "chatgpt")
    private(second)
    private(case.room_view(other_tv, other["id"]))
    case.assertNotIn("generationResult", case.room_view(opponent, other["id"]))
    case.assertEqual(second["phase"], "musicStart")
    new_play = poll("play")
    case.assertEqual(new_play["trackId"], ids[1])
    case.assertNotEqual(new_play["activity"], play["activity"])
    ack(stop, "stopped", 409)
    case.assertEqual(inventory()["roomId"], other["id"])
    ack(new_play, "failed")
    failed = view("suspended", other)
    case.assertEqual(failed["moves"], [])
    private(failed)
    private(case.room_view(other_tv, other["id"]))
    failed_stop = poll("stop")
    case.assertEqual(inventory()["roomId"], other["id"])
    expect(case.move_request(owner, other["id"], case.payload(failed, "restore")), 400, 403, 409, 503)
    ack(failed_stop, "stopped")
    poll("idle")
    case.assertFalse(inventory()["roomId"])
    # Recover the *same* track after an output fault, then lose the pause ACK.
    case.room_view(other_tv, other["id"])
    retry_start = case.move(owner, failed, "restore")
    case.assertEqual(retry_start["phase"], "musicStart")
    replay = poll("play")
    case.assertEqual(replay["trackId"], new_play["trackId"])
    ack(new_play, "playing", 409)
    ack(replay, "playing")
    booked = case.move(owner, view("playing", other), "buzz")
    lost = poll("pause")
    case.assertEqual(booked["phase"], "musicPause")
    time.sleep(2.6)
    held = view("suspended", other)
    case.assertEqual(held["moves"], [])
    ack(lost, "paused", 409)
    # Reconnect a page with the original playlist after a technical stop.
    call("catalog", {"tracks": TRACKS[:1]}, 409)
    case.assertEqual(call("catalog", {"tracks": TRACKS})["ids"], ids)
    ack(poll("stop"), "stopped")
    case.room_view(other_tv, other["id"])
    restored = case.move(owner, held, "restore")
    case.assertEqual(restored["phase"], "musicPause")
    ack(poll("pause"), "paused")
    after = view("answering", other)
    case.assertEqual(after["remainingMs"], booked["remainingMs"])
    case.assertGreater(after["responseRemainingMs"], 0)
    expect(owner.request("POST", revoke, {}))
    call("poll", {}, 401)
    case.assertEqual(expect(owner.request("GET", "/api/players")), [])

    expect(opponent.request("POST", f"/api/players/{foreign['id']}/revoke", {}))
    call("poll", {}, 401, headers=foreign_auth)
    case.assertEqual(expect(opponent.request("GET", "/api/players")), [])
    print("Music: TV and player checks, isolation, private title, timed ACKs, scoring, leases and failure passed.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--base-url", type=loopback_origin, default="https://localhost:8443")
    parser.add_argument("--ca-file")
    args = parser.parse_args()
    fixture = MoscoGameIntegration()
    fixture.base_url = args.base_url
    fixture.ca_file = args.ca_file
    exercise(fixture)
