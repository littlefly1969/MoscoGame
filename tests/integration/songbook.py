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
    expect(owner.request("POST", echo + "/assign", {"roomId": room["id"]}))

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
    opts = dict(songArchive=True, playerId=remote["id"], echoSong=True)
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
        verdict = case.move(owner, view, "submit", value=song["title"])
        case.assertTrue(verdict["answerMatches"])
        case.assertNotIn("songFacts", verdict["card"])
        proposed = case.move(other, verdict, "propose", value="correct")
        closed = case.move(owner, proposed, "accept")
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
    expect(owner.request("POST", echo + "/assign", {"roomId": room["id"]}))
    case.room_view(tv, room["id"])
    expect(owner.request("POST", "/api/decks/music/move",
                         {"ids": ["song:" + first["id"]], "deck": "Ascolto"}))
    audio = {"mode": "deck", "decks": ["Ascolto"]}
    clues = {"mode": "deck", "decks": ["Canzoni"]}
    config = dict(rounds=1, songClues=True, musicConsent=True, generate=True,
                  board=dict(weights={"music": 1, "person": 1}, interval=2, countdown=1), **opts)
    # One song cannot cover both slots, even though a second title exists outside the selection.
    case.move(owner, room, "board", sources={"music": audio, "person": audio}, status=400, **config)
    case.move(owner, room, "board", sources={"music": audio, "person": clues}, **config)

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
            ack(poll(), "paused")
            booked = case.room_view(owner, room["id"])
        answer(booked, song)
        if music:
            ack(poll(), "stopped")
        case.assertIsNone(link.poll())
    case.assertEqual(played, {"person", "music"})
    case.assertEqual(used_titles, {s["title"] for s in songs})
    expect(owner.request("POST", echo + "/revoke", {}))
    # A local file must match both labels, including when Amazon is unavailable.
    room, _ = case.teams(owner, [[owner], [other]])
    tv = case.pair_tv(owner, room)
    player = expect(owner.request("POST", "/api/players", {"name": "Locale"}))
    headers = {"Authorization": "Bearer " + player["token"], "X-Mosco-Player": str(uuid.uuid4())}
    opts = dict(songArchive=True, playerId=player["id"], musicConsent=True, game="music")

    def catalog(artist):
        track = dict(title=songs[1]["title"], artist=artist, durationMs=180000)
        return expect(device.request("POST", "/api/player/catalog", {"tracks": [track]}, headers=headers))["ids"][0]

    catalog("Interprete diverso")
    case.room_view(tv, room["id"])
    case.move(owner, room, "start", status=400, **opts)
    case.assertEqual(poll()["command"], "idle")
    local_id = catalog(songs[1]["artist"])
    live = case.move(owner, room, "start", **opts)
    confidential(live)
    command = poll()
    case.assertEqual(command["trackId"], local_id)
    case.assertFalse(command.get("song"))
    ack(command, "playing")
    case.move(owner, case.room_view(owner, room["id"]), "buzz")
    ack(poll(), "paused")
    answer(case.room_view(owner, room["id"]), songs[1])
    ack(poll(), "stopped")
    expect(owner.request("POST", "/api/players/" + player["id"] + "/revoke", {}))
    print("Song archive, private clues, silent confirmation, board, Echo and local audio passed.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--base-url", type=loopback_origin, default="https://localhost:8443")
    parser.add_argument("--ca-file")
    args = parser.parse_args()
    fixture = MoscoGameIntegration()
    fixture.base_url = args.base_url
    fixture.ca_file = args.ca_file
    exercise(fixture)
