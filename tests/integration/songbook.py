"""Approved songs, progressive clues and silent verification with a simulated Echo."""
import argparse
import json
import time
import uuid

from chatlink import Connector
from run import MoscoGameIntegration, loopback_origin


def wait(read):
    for _ in range(160):
        value = read()
        if value:
            return value
        time.sleep(.1)
    raise AssertionError("Song archive timeout")


def exercise(case):
    owner, other, device = case.register(), case.register(), case.browser()
    expect = case.expect
    room, _ = case.teams(owner, [[owner], [other]])
    tv = case.pair_tv(owner, room)
    remote = expect(owner.request("POST", "/api/echo", {"name": "Sala"}))
    echo = "/api/echo/" + remote["id"]
    key = expect(device.request("POST", "/api/echo/activate", {},
        headers={"Authorization": "Bearer " + remote["token"]}))["token"]
    headers = {"Authorization": "Bearer " + key, "X-Mosco-Player": str(uuid.uuid4())}

    def poll():
        return expect(device.request("POST", "/api/player/poll", {}, headers=headers))

    def ack(command, state):
        body = {k: command[k] for k in ("activity", "window", "trackId", "positionMs")}
        expect(device.request("POST", "/api/player/ack", dict(body, state=state), headers=headers))

    root = "/api/prepared/song"
    link = Connector(case, owner)
    case.assertIsNone(link.poll())
    case.assertEqual(poll()["command"], "idle")

    def archive(user=owner):
        return expect(user.request("GET", root))

    def post(path, body):
        return expect(owner.request("POST", root + path, body))

    batch = post("", dict(target=2, topic="Pop", audience="Famiglie", scope="private",
                          difficulty=2, genre="Pop", decade=1990))["id"]
    songs = []
    for index, (title, artist) in enumerate([("Girasoli notturni", "Rita Nuvola"),
                                             ("Polvere di rame", "Il Trio di Nebbia")]):
        job = wait(link.poll)
        case.assertEqual(job["game"], "songbook")
        case.assertNotIn(remote["id"], json.dumps(job))
        song = dict(title=title, artist=artist, genre="Pop", year=1993 + index, difficulty=job["difficulty"],
                    clues=[("Un successo estivo", "Un successo invernale")[index],
                           "Una melodia al pianoforte", "Pubblicata negli anni novanta",
                           "Un viaggio al tramonto", "Il video fu girato a Torino"],
                    facts=["Incisa in una piccola sala di registrazione."])
        link.result(job, song)
        songs.append(song)
    wait(lambda: len(archive()["cards"]) == 2)
    case.assertFalse(archive(other)["cards"])
    case.assertEqual(poll()["command"], "idle")
    case.move(owner, room, "start", game="person", songClues=True, status=400)
    first = min(archive()["cards"], key=lambda c: c["ordinal"])
    first_path = "/card/" + first["id"]
    post(first_path + "/approve", dict(revision=first["revision"]))
    opts = dict(profile={"difficulty": 0}, songArchive=True, playerId=remote["id"], echoSong=True)
    case.room_view(tv, room["id"])
    case.move(owner, room, "start", game="music", status=400, **opts)
    case.assertEqual(poll()["command"], "idle")

    def confidential(view):
        text = json.dumps(view, ensure_ascii=False)
        for song in songs:
            for field in [song["title"], song["artist"], *song["facts"]]:
                case.assertNotIn(field, text)
        case.assertNotIn("songFacts", view["card"] or {})

    def answer(view, song):
        case.assertNotIn("songFacts", view["card"])
        closed = case.submit_correct(owner, view, song["title"])
        case.assertEqual(closed["card"]["songFacts"], song["facts"])
        case.assertEqual(closed["card"]["explanation"], song["artist"])
        return closed

    # No Amazon metadata check is needed. A connector that cannot confirm
    # the requested title refuses to start the clock and sends a failed ACK.
    case.assertNotIn(first["amazonStatus"], ("manual", "matched"))
    pending = case.move(owner, room, "start", game="music", musicConsent=True, **opts)
    case.assertEqual(pending["phase"], "musicStart")
    confidential(pending)
    command = poll()
    case.assertEqual(command["command"], "play")
    case.assertEqual(command["song"]["title"], songs[0]["title"])
    # A second room cannot acquire the same Echo while the first awaits confirmation.
    alternate, _ = case.teams(owner, [[owner], [other]])
    second_tv = case.pair_tv(owner, alternate)
    case.room_view(second_tv, alternate["id"])
    case.move(owner, alternate, "start", game="music", status=409, musicConsent=True, **opts)
    case.assertEqual(poll()["activity"], command["activity"])
    ack(command, "failed")
    held = case.room_view(owner, room["id"])
    case.assertEqual(held["phase"], "suspended")
    case.assertEqual(held["remainingMs"], pending["remainingMs"])
    case.assertEqual(held["moves"], [])
    case.assertNotIn("buzz", held["actions"])
    case.assertIn("restore", held["actions"])
    confidential(case.room_view(tv, room["id"]))
    stop = poll()
    case.assertEqual(stop["command"], "stop")
    ack(stop, "stopped")
    vote = case.move(other, held, "cancel")
    cancelled = case.move(owner, vote, "yes")
    case.assertEqual(cancelled["roundOutcome"], "cancelled")
    case.assertEqual(cancelled["moves"], [])
    confidential(cancelled)
    case.assertEqual(poll()["command"], "idle")

    # Clues are archive-only. A conflicting AI request must never silently pass.
    foreign, _ = case.teams(other, [[other], [owner]])
    case.move(other, foreign, "start", game="person", songClues=True, status=400)
    practice, _ = case.teams(owner, [[owner], [other]])
    case.move(owner, practice, "start", game="person", songClues=True, generate=True, status=400)
    live = case.start(owner, practice, "person", songClues=True)
    case.assertTrue(live["songClues"])
    case.assertEqual(live["card"]["items"], songs[0]["clues"][:1])
    confidential(live)
    closed = answer(case.move(owner, live, "buzz"), songs[0])
    case.move(owner, closed, "start", game="person", songClues=True, status=400)
    case.assertEqual(poll()["command"], "idle")

    # An optional manual catalog confirmation must never initiate playback.
    revision = next(b["revision"] for b in archive()["batches"] if b["id"] == batch)
    post("/batch/" + batch + "/approve-rest", dict(revision=revision))
    revision = next(c["revision"] for c in archive()["cards"] if c["id"] == first["id"])
    post(first_path + "/confirm", dict(revision=revision))
    case.assertEqual(poll()["command"], "idle")
    room, _ = case.teams(owner, [[owner], [other]])
    tv = case.pair_tv(owner, room)
    case.room_view(tv, room["id"])
    expect(owner.request("POST", "/api/decks/music/move",
                         {"ids": ["song:" + first["id"]], "deck": "Ascolto"}))
    audio = {"mode": "deck", "decks": ["Ascolto"]}
    clues = {"mode": "deck", "decks": ["Canzoni"]}
    config = dict(rounds=1, musicConsent=True, generate=True,
                  board=dict(weights={"music": 1, "songClues": 1}, interval=2, countdown=1), **opts)
    # One song cannot cover both slots, even though a second title exists outside the selection.
    case.move(owner, room, "board", sources={"music": audio, "songClues": audio}, status=400, **config)
    case.move(owner, room, "board", sources={"music": audio, "songClues": clues}, **config)

    def phase(target):
        view = case.room_view(tv, room["id"])
        command = poll()
        if view["phase"] == target:
            return view, command

    played = set()
    used_titles = set()
    for _ in range(2):
        view, idle = wait(lambda: phase("boardReady"))
        case.assertIsNone(view["card"])
        case.assertEqual(idle["command"], "idle")
        played.add(view["game"])
        music = view["game"] == "music"
        case.assertTrue(view["songArchive"] if music else view["songClues"])
        partial = case.move(owner, view, "confirmReady")
        case.move(other, partial, "confirmReady")
        view, command = wait(lambda: phase("musicStart" if music else "playing"))
        confidential(view)
        if music:
            case.assertEqual(command["command"], "play")
            song = next(s for s in songs if s["title"] == command["song"]["title"])
            case.assertEqual(command["song"]["artist"], song["artist"])
            ack(command, "playing")
            view = case.room_view(tv, room["id"])
        else:
            case.assertEqual(command["command"], "idle")
            song = next(s for s in songs if s["clues"][0] == view["card"]["items"][0])
        case.assertEqual(song, songs[0] if music else songs[1])
        used_titles.add(song["title"])
        booked = case.move(owner, view, "buzz")
        if music:
            pending = poll()
            case.assertEqual(pending["command"], "pause")
            time.sleep(2.2)
            waiting = case.room_view(tv, room["id"])
            case.assertEqual(waiting["phase"], "musicPause")
            case.assertEqual(waiting["remainingMs"], booked["remainingMs"])
            ack(pending, "paused")
            booked = case.room_view(owner, room["id"])
            case.assertEqual(booked["phase"], "answering")
        answer(booked, song)
        if music:
            ack(poll(), "stopped")
        case.assertIsNone(link.poll())
    case.assertEqual(played, {"songClues", "music"})
    case.assertEqual(used_titles, {s["title"] for s in songs})
    # The first captain is a separate guest. Skip while the player is still
    # waiting for a track and exercise the last-song recovery on the board.
    room, _ = case.teams(owner, [[other], [owner]])
    tv = case.pair_tv(owner, room)
    case.room_view(tv, room["id"])
    poll()
    case.move(owner, room, "board", sources={"music": audio}, scoreTarget=20,
              board=dict(weights={"music": 1}, countdown=1), musicConsent=True, **opts)
    view, _ = wait(lambda: phase("boardReady"))
    case.move(other, case.move(owner, view, "confirmReady"), "confirmReady")
    pending, command = wait(lambda: phase("musicStart"))
    case.assertEqual(command["command"], "play")
    case.assertNotIn("skipSong", pending["actions"])
    skipped = case.move(other, pending, "skipSong")
    case.assertEqual(skipped["board"]["history"], [])
    case.assertEqual(poll()["command"], "idle")
    view, _ = wait(lambda: phase("boardReady"))
    case.assertEqual(view["currentTeamId"], pending["currentTeamId"])
    case.move(other, case.move(owner, view, "confirmReady"), "confirmReady")
    blocked, _ = wait(lambda: phase("boardBlocked"))
    case.assertNotIn("continueManual", case.room_view(other, room["id"])["actions"])
    manual = case.move(owner, blocked, "continueManual")
    case.assertIn("start", manual["actions"])
    case.assertNotIn("repeat", manual["actions"])
    case.assertEqual(manual["scoreTarget"], 20)
    live = case.start(owner, manual, "songClues", songClues=True, sources={"songClues": clues})
    case.assertEqual(live["currentTeamId"], pending["currentTeamId"])
    case.assertEqual(live["turn"], 1)
    expect(owner.request("POST", echo + "/revoke", {}))
    print("Song archive, private clues, silent confirmation, board and Echo passed.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--base-url", type=loopback_origin, default="https://localhost:8443")
    parser.add_argument("--ca-file")
    args = parser.parse_args()
    fixture = MoscoGameIntegration()
    fixture.base_url = args.base_url
    fixture.ca_file = args.ca_file
    exercise(fixture)
