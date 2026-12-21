#!/usr/bin/env python3
"""Verify that simulation seats play real turns without changing the owner session."""
import argparse
import json
import time

from client import loopback_origin
from run import FIXTURE_LIPS, MoscoGameIntegration, fixture_quiz, random_id, team_by_id
from chatlink import Connector
from songbook import wait


def check_labs(case):
    expect = case.expect
    owner, stranger, guest = case.register(), case.register(), case.browser()
    case.import_cards(owner, FIXTURE_LIPS, fixture_quiz())
    real = case.create_room(owner)
    real_guest = expect(guest.request("POST", "/api/guest", {"code": real["code"], "name": "Mario"}))
    red = {"name": "Rossi", "players": ["Mario", "Luca"]}
    blue = {"name": "Blu", "players": ["Anna", "Sara"]}
    setup = {"name": "Collaudo", "teams": [red, blue], "televisions": 2}

    expect(case.browser().request("POST", "/api/labs", setup), 401)
    expect(guest.request("POST", "/api/labs", setup), 403)
    expect(owner.request("POST", "/api/labs", setup, mosco=False), 403)
    for bad in (
        {"name": " "}, {"televisions": -1}, {"televisions": 3},
        {"teams": [red]},
        {"teams": [{"name": f"Team {i}", "players": [f"Test {i}"]} for i in range(7)]},
        {"teams": [red, {**blue, "players": []}]},
        {"teams": [red, {**blue, "players": ["Anna", "Sara", "Ada", "Mia", "Leo"]}]},
        {"teams": [red, {**blue, "players": ["mARIO"]}]},
        {"teams": [red, {**blue, "name": "rossi"}]},
    ):
        expect(owner.request("POST", "/api/labs", {**setup, **bad}), 400)
    case.assertEqual([x["id"] for x in expect(owner.request("GET", "/api/rooms"))], [real["id"]])

    lab = expect(owner.request("POST", "/api/labs", setup))
    room_id = lab["id"]
    path = "/api/labs/" + room_id
    case.assertEqual(lab["name"], setup["name"])
    case.assertEqual(expect(owner.request("GET", path))["seats"], lab["seats"])
    rooms = {r["id"]: r for r in expect(owner.request("GET", "/api/rooms"))}
    case.assertTrue(rooms[room_id]["lab"])
    case.assertFalse(rooms[real["id"]].get("lab"))
    case.assertFalse(expect(stranger.request("GET", "/api/rooms")))
    room = case.room_view(owner, room_id)
    case.assertTrue(room["isOwner"])
    case.assertFalse(room["code"])
    seats = lab["seats"]
    case.assertEqual(len(seats), 6)
    case.assertEqual(len({s["id"] for s in seats}), 6)
    case.assertTrue(all(s["online"] for s in seats))
    players = {s["name"]: s for s in seats if s["role"] == "guest"}
    tvs = [s for s in seats if s["role"] == "tv"]
    case.assertEqual(len(tvs), 2)

    def endpoint(seat):
        return path + "/seats/" + seat["id"]

    def view(seat):
        result = expect(owner.request("GET", endpoint(seat)))
        case.assertFalse(result["isOwner"])
        case.assertFalse(result["code"])
        case.assertNotIn("controllers", result)
        case.assertEqual(result["id"], room_id)
        return result

    def move(seat, current, action, status=200, **fields):
        payload = case.payload(current, action, **fields)
        return expect(owner.request("POST", endpoint(seat) + "/moves", payload), status)

    for team in setup["teams"]:
        for index, name in enumerate(team["players"]):
            seat = players[name]
            case.assertEqual(seat["teamName"], team["name"])
            case.assertEqual(seat["official"], index == 0)
            phone = view(seat)
            case.assertEqual(phone["viewerId"], seat["id"])
            case.assertEqual(phone["teamId"], seat["teamId"])
            if seat["official"]:
                case.assertEqual(team_by_id(room, seat["teamId"])["officialId"], seat["id"])

    # Knowing the seat URL grants no access. A real guest cannot be impersonated
    # even by the owner of both rooms, nor can a real room act as a lab.
    mario = players["Mario"]
    url = endpoint(mario)
    for client, status in ((case.browser(), 401), (stranger, 403), (guest, 403)):
        expect(client.request("GET", path), status)
        expect(client.request("GET", url), status)
        expect(client.request("POST", url + "/moves", case.payload(room, "join", teamId=mario["teamId"])), status)
        expect(client.request("POST", url + "/connection", {"online": False}), status)
    expect(owner.request("GET", "/api/labs/" + real["id"]), 403)
    expect(owner.request("GET", f"/api/labs/{real['id']}/seats/{real_guest['id']}"), 403)
    expect(owner.request("GET", endpoint(real_guest)), 403)
    expect(owner.request("GET", endpoint(owner.identity)), 403)
    expect(owner.request("POST", url + "/connection", {"online": False}, mosco=False), 403)
    case.move(owner, room, "team", status=403, value="Negata")
    move(mario, room, "join", 403, teamId=players["Anna"]["teamId"])
    move(mario, room, "team", 403, value="Negata")
    move(tvs[0], room, "team", 403, value="Negata")
    # A real screen sees the same public view as a simulated one. It gets neither
    # access to private seats nor an invitation for external players.
    physical = case.pair_tv(owner, room, unauthorised=stranger)
    lobby = case.room_view(physical, room_id)
    case.assertTrue(lobby["lab"])
    case.assertFalse(lobby["code"])
    case.assertFalse(lobby["isOwner"])
    case.assertEqual(lobby["actions"], [])
    expect(physical.request("GET", path), 403)
    expect(physical.request("GET", url), 403)
    expect(physical.request("GET", f"/api/rooms/{real['id']}"), 403)
    case.move(physical, room, "finish", status=403)
    expect(owner.request("POST", f"/api/rooms/{room_id}/device", {"teamId": mario["teamId"]}), 403)
    case.move(owner, room, "start", status=403, game="music", seconds=45, playerId="player")
    case.move(owner, room, "board", status=403, rounds=1, board={
        "weights": {"music": 1, "quiz": 1}, "interval": 2, "countdown": 1, "confirmation": "all",
    })

    # Seats are scoped to a specific lab, even when both belong to the same user.
    other = expect(owner.request("POST", "/api/labs", {
        "name": "Seconda simulazione", "televisions": 0,
        "teams": [{"name": f"Team {i}", "players": [f"Test {i}{j}" for j in range(4)]} for i in range(6)],
    }))
    case.assertEqual(len(other["seats"]), 24)
    expect(owner.request("POST", "/api/labs", setup), 429)
    foreign = endpoint(other["seats"][0])
    expect(owner.request("GET", foreign), 403)
    expect(owner.request("POST", foreign + "/connection", {"online": False}), 403)
    expect(owner.request("POST", foreign + "/moves", case.payload(room, "official", memberId=mario["id"])), 403)
    # Register directly in a lab with zero virtual televisions. Deletion frees
    # the registration for the next lab without requiring a second code.
    saved_tv = case.browser()
    pairing = expect(saved_tv.request("POST", "/api/tv/pair", {}))
    register = {"code": pairing["code"], "name": "Salotto", "roomId": other["id"]}
    expect(stranger.request("POST", "/api/screens", register), 403)
    saved = expect(owner.request("POST", "/api/screens", register))
    expect(saved_tv.request("POST", "/api/tv/check", {"secret": pairing["secret"]}))
    case.assertTrue(case.room_view(saved_tv, other["id"])["lab"])
    screen = "/api/screens/" + saved["id"]
    target = {"roomId": room_id}
    expect(owner.request("POST", screen + "/assign", target), 409)
    expect(owner.request("DELETE", f"/api/rooms/{other['id']}?revision={other['revision']}"), 204, json_body=False)
    case.assertEqual(expect(saved_tv.request("GET", "/api/me"))["roomId"], "")
    expect(stranger.request("POST", screen + "/assign", target), 403)
    expect(owner.request("POST", screen + "/assign", target))
    case.assertFalse(case.room_view(saved_tv, room_id)["code"])
    expect(owner.request("POST", screen + "/release", target))
    expect(saved_tv.request("GET", f"/api/rooms/{room_id}"), 403)
    expect(owner.request("POST", screen + "/assign", target))

    # Closing one lab frees its slot, even under concurrent creation.
    pair = case.parallel(*(lambda: owner.request("POST", "/api/labs", setup) for _ in range(2)))
    case.assertCountEqual([r.status for r in pair], [200, 429])
    new_lab = expect(next(r for r in pair if r.status == 200))
    expect(owner.request("DELETE", f"/api/rooms/{new_lab['id']}?revision={new_lab['revision']}"), 204, json_body=False)

    # One physical cookie, four distinct participants and a read-only TV.
    room = case.move(owner, case.room_view(owner, room_id), "turnMode", value="auto")
    room = case.start(owner, room, "lips")
    actor = next(p for p in players.values() if p["id"] == room["executorId"])
    guesser = next(p for p in players.values() if p["official"] and p["teamId"] == actor["teamId"])
    judge = next(p for p in players.values() if p["official"] and p["teamId"] != actor["teamId"])
    case.move(owner, room, "beginTeam", status=403, window=room["window"])
    for seat in seats:
        waiting = view(seat)
        case.assertIsNone(waiting["card"])
        case.assertEqual("beginTeam" in waiting["actions"], seat == actor)
        if seat != actor:
            move(seat, room, "beginTeam", 403, window=room["window"])
    started = move(actor, room, "beginTeam", window=room["window"])
    case.assertEqual(started["phase"], "playing")
    room = case.room_view(owner, room_id)
    secret = view(actor)["card"]["answer"]
    case.assertTrue(secret)
    case.assertFalse(room["card"]["answer"])
    for seat in seats:
        if seat != actor:
            case.assertFalse(view(seat)["card"]["answer"])
    for screen_client in (physical, saved_tv):
        public = case.room_view(screen_client, room_id)
        case.assertTrue(public["lab"])
        case.assertFalse(public["code"])
        case.assertFalse(public["card"]["answer"])
        case.assertNotIn("controllers", public)
    move(actor, room, "submit", 403, value=secret)
    move(tvs[0], room, "submit", 403, value=secret)
    url = endpoint(guesser)
    disconnected = expect(owner.request("POST", url + "/connection", {"online": False}))
    case.assertEqual([s["id"] for s in disconnected["seats"] if not s["online"]], [guesser["id"]])
    expect(owner.request("GET", url), 423)
    move(guesser, room, "submit", 423, value=secret)
    case.assertEqual(view(actor)["card"]["answer"], secret)
    restored = expect(owner.request("POST", url + "/connection", {"online": True}))
    case.assertTrue(all(s["online"] for s in restored["seats"]))
    recovered = view(guesser)
    case.assertEqual(recovered["viewerId"], guesser["id"])
    move(guesser, recovered, "submit", 403, value=secret)
    verdict = move(actor, recovered, "answered", window=recovered["window"])
    case.assertEqual(verdict["viewerId"], actor["id"])
    case.assertEqual(verdict["phase"], "verdict")
    case.assertIsNone(verdict["answerMatches"])
    move(judge, recovered, "accept", 409, window=recovered["window"])
    for seat in seats:
        case.assertEqual(view(seat)["card"]["answer"], secret if seat in (actor, judge) else "")
    closed = move(judge, verdict, "accept", window=verdict["window"])
    case.assertEqual(team_by_id(closed, guesser["teamId"])["score"], 3)
    for tv in tvs:
        case.assertEqual(view(tv)["card"]["answer"], secret)
    case.assertEqual(case.room_view(physical, room_id)["card"]["answer"], secret)
    case.assertEqual(expect(owner.request("GET", "/api/me")), owner.identity)
    case.assertEqual(case.room_view(guest, real["id"])["viewerId"], real_guest["id"])

    # A physical buzzer must still work in its real room, even while the owner
    # operates the simulated phones in the same session.
    real = case.move(owner, case.room_view(owner, real["id"]), "team", value="Prima")
    real = case.move(owner, real, "team", value="Seconda")
    first, second = [t["id"] for t in real["teams"]]
    real = case.move(guest, real, "join", teamId=first)
    real = case.move(owner, real, "join", teamId=second)
    device = case.browser()
    controller = expect(owner.request("POST", "/api/controllers", {"name": "Pulsante di prova"}))
    auth = {"Authorization": "Bearer " + controller["token"]}
    expect(owner.request("POST", f"/api/rooms/{real['id']}/device", {
        "teamId": first, "controllerId": controller["id"],
    }))
    expect(owner.request("POST", f"/api/rooms/{room_id}/device", {
        "teamId": mario["teamId"], "controllerId": controller["id"],
    }), 403)
    case.assertFalse(case.room_view(owner, room_id)["controllers"])
    case.start(owner, case.room_view(owner, real["id"]), "quiz")
    window = expect(device.request("GET", "/api/device", headers=auth))
    case.assertTrue(window["armed"])
    pressed = expect(device.request("POST", "/api/device", {
        "window": window["window"], "requestId": random_id(),
    }, headers=auth, mosco=False))
    case.assertTrue(pressed["won"])
    case.assertEqual(case.room_view(guest, real["id"])["answerTeamId"], first)
    case.assertEqual(view(guesser)["revision"], closed["revision"])

    # Two simulated teams compete with the same cookie and booking window.
    quiz = case.start(owner, closed, "quiz")
    def press(seat):
        return owner.request("POST", endpoint(seat) + "/moves", case.payload(quiz, "buzz"))

    replies = case.parallel(lambda: press(guesser), lambda: press(judge))
    case.assertCountEqual([reply.status for reply in replies], [200, 409])
    winner = guesser if replies[0].status == 200 else judge
    booked = view(tvs[0])
    case.assertEqual(booked["answerTeamId"], winner["teamId"])
    case.assertEqual(booked["phase"], "answering")
    suspended = case.move(owner, booked, "suspend")
    expect(owner.request("DELETE", f"/api/rooms/{room_id}?revision={suspended['revision']}"), 204, json_body=False)
    expect(owner.request("GET", path), 403)
    expect(owner.request("GET", url), 403)
    expect(physical.request("GET", "/api/me"), 401)
    case.assertEqual(expect(saved_tv.request("GET", "/api/me"))["roomId"], "")
    case.assertEqual([x["id"] for x in expect(owner.request("GET", "/api/rooms"))], [real["id"]])

    # The 20 standard rooms and two simulations use independent slots.
    for _ in range(19):
        case.create_room(owner)
    expect(owner.request("POST", "/api/labs", setup))
    expect(owner.request("POST", "/api/labs", setup))
    expect(owner.request("POST", "/api/rooms", {"name":"Oltre il limite"}), 429)
    expect(owner.request("POST", "/api/labs", setup), 429)


def check_music(case):
    """Only explicit consent from the organiser can start Echo in a lab."""
    expect = case.expect
    owner, device = case.register(), case.browser()
    echo = expect(owner.request("POST", "/api/echo", {"name": "Echo simulato"}))
    token = expect(device.request("POST", "/api/echo/activate", {},
                                  headers={"Authorization": "Bearer " + echo["token"]}))["token"]
    headers = {"Authorization": "Bearer " + token, "X-Mosco-Player": random_id()}

    def audio(action, body):
        return expect(device.request("POST", "/api/player/" + action, body, headers=headers))

    def poll(expected):
        command = audio("poll", {})
        case.assertEqual(command["command"], expected)
        return command

    def ack(command, state):
        payload = {key: command[key] for key in ("activity", "window", "trackId", "positionMs")}
        audio("ack", {**payload, "state": state})

    link = Connector(case, owner)
    case.assertIsNone(link.poll())
    root = "/api/prepared/song"
    expect(owner.request("POST", root, dict(target=2, topic="Pop", audience="Famiglie", scope="private",
                                            difficulty=0, genre="Pop", decade=1990)))
    for title in ("Girasoli notturni", "Polvere di rame"):
        job = wait(link.poll)
        link.result(job, dict(title=title, artist="Rita Nuvola", genre="Pop", year=1993, difficulty=job["difficulty"],
                              clues=["Un successo estivo", "Una melodia al pianoforte", "Pubblicata negli anni novanta",
                                     "Un viaggio al tramonto", "Il video fu girato a Torino"],
                              facts=["Incisa in una piccola sala di registrazione."]))
    def cards():
        return expect(owner.request("GET", root))["cards"]
    wait(lambda: len(cards()) == 2)
    for card in cards():
        expect(owner.request("POST", root+"/card/"+card["id"]+"/approve", {"revision":card["revision"]}))
    setup = {"name": "Prova musica", "televisions": 1,
             "teams": [{"name": "Rossi", "players": ["Mario"]}, {"name": "Blu", "players": ["Anna"]}]}

    for action, options in (
        ("start", {"game": "music", "seconds": 30}),
        ("board", {"rounds": 1, "board": {"weights": {"music": 1}, "interval": 2, "countdown": 1}}),
    ):
        lab = expect(owner.request("POST", "/api/labs", setup))
        room = case.room_view(owner, lab["id"])
        seats = "/api/labs/" + lab["id"] + "/seats/"
        first, second = [seats + s["id"] for s in lab["seats"] if s["official"]]
        tv = seats + next(s["id"] for s in lab["seats"] if s["role"] == "tv")

        def move(seat, current, kind, status=200, **fields):
            payload = case.payload(current, kind, **fields)
            return expect(owner.request("POST", seat + "/moves", payload), status)

        def display(target):
            deadline = time.monotonic() + 10
            while time.monotonic() < deadline:
                view = expect(owner.request("GET", tv))
                if view["phase"] == target:
                    return view
                time.sleep(.1)
            case.fail(f"Lab music expected {target}, got {view['phase']}")

        poll("idle")
        allowed = {**options, "playerId": echo["id"], "labMusicConsent": True,
                   "musicConsent": True, "echoSong": True, "songArchive": True}
        # A simulated TV has to be opened first, just like a real screen.
        case.move(owner, room, action, status=400, **allowed)
        display("lobby")
        case.move(owner, room, action, status=403, playerId=echo["id"], musicConsent=True, **options)
        case.move(owner, room, action, status=403, **{**allowed, "labMusicConsent": False})
        for seat in (first, tv):
            move(seat, room, action, 403, **allowed)
        expect(owner.request("POST", f"/api/echo/{echo['id']}/assign", {"roomId": room["id"]}), 403)
        case.move(owner, room, action, status=400, **{**allowed, "musicConsent": False})
        poll("idle")
        case.move(owner, room, action, **allowed)
        played = set()
        for _ in range(2 if action == "board" else 1):
            if action == "board":
                ready = display("boardReady")
                partial = move(first, ready, "confirmReady")
                case.assertEqual(partial["phase"], "boardReady")
                poll("idle")
                move(second, partial, "confirmReady")
            display("musicStart")
            command = poll("play")
            track = command["song"]
            case.assertNotIn(track["title"], played)
            played.add(track["title"])
            if action == "start":
                # Restore can restart only the same authorised track, from the organiser's route.
                ack(command, "failed")
                held = display("suspended")
                ack(poll("stop"), "stopped")
                move(first, held, "restore", 403, labMusicConsent=True)
                case.move(owner, held, "restore")
                replay = poll("play")
                case.assertEqual(replay["trackId"], command["trackId"])
                command = replay
            ack(command, "playing")
            playing = display("playing")
            for view in (playing, expect(owner.request("GET", first)), expect(owner.request("GET", second))):
                for field in ("title", "artist"):
                    case.assertNotIn(track[field], json.dumps(view, ensure_ascii=False))
            move(first, playing, "buzz")
            ack(poll("pause"), "paused")
            booked = display("answering")
            closed = move(first, booked, "submit", value=track["title"])
            case.assertEqual(closed["roundOutcome"], "correct")
            case.assertEqual(closed["card"]["answer"], track["title"])
            ack(poll("stop"), "stopped")
            poll("idle")
        case.assertEqual(closed["phase"], "finished" if action == "board" else "roundEnd")

    expect(owner.request("POST", f"/api/echo/{echo['id']}/revoke", {}))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="MoscoGame local simulation tests")
    parser.add_argument("--base-url", type=loopback_origin, default="https://localhost:8443")
    parser.add_argument("--ca-file", help="Trust this local CA or self-signed PEM certificate")
    args = parser.parse_args()
    fixture = MoscoGameIntegration()
    fixture.base_url = args.base_url
    fixture.ca_file = args.ca_file
    check_labs(fixture)
    check_music(fixture)
    print("OK: simulazione, isolamento dei posti, turni, riconnessione ed eliminazione.")
    print("OK: musica in simulazione, consenso della regia, TV, Echo, ripristino e tabellone.")
