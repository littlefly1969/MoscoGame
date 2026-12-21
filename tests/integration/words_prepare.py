"""Approved local word decks, manual play and board capacity. No external connector."""
import argparse
import json
import time

from chatlink import Connector, PROFILE
from run import MoscoGameIntegration, loopback_origin


SUBJECTS = {
    "Sestante": ["navigazione", "angolo", "sole", "orizzonte", "marinaio"],
    "Sismografo": ["terremoto", "scossa", "traccia", "carta", "misura"],
    "Goniometro": ["angolo", "gradi", "scuola", "geometria", "cerchio"],
    "Tornio": ["legno", "rotazione", "officina", "ferro", "vasaio"],
    "Anemometro": ["vento", "velocità", "meteo", "misura", "aria"],
    "Astrolabio": ["stelle", "cielo", "antico", "disco", "navigazione"],
}


def wait(read):
    for _ in range(150):
        result = read()
        if result:
            return result
        time.sleep(.1)
    raise AssertionError("Word preparation timeout")


def exercise(case):
    owner, speaker, opponent = (case.register() for _ in range(3))
    expect = case.expect
    root = "/api/prepared/words"
    link = Connector(case, owner)
    case.assertIsNone(link.poll())

    def archive(user=owner):
        return expect(user.request("GET", root))

    def submit(path, body):
        return expect(owner.request("POST", root + path, body))

    batch = submit("", dict(target=6, topic="Oggetti", audience="Famiglie", scope="private", difficulty=2, deck="Strumenti"))["id"]
    job = wait(link.poll)
    case.assertEqual(job["game"], "words")
    cards = [dict(game="words", prompt=name, answer=name, forbidden=forbidden)
             for name, forbidden in SUBJECTS.items()]
    link.result(job, dict(game="words", cards=cards))
    wait(lambda: len(archive()["cards"]) == 6)
    pending = archive()["cards"]
    case.assertTrue(all(c["batch"] == batch and c["state"] == "draft" for c in pending))
    case.assertFalse(archive(opponent)["cards"])

    # Drafts are not playable. Neither a manual nor a dynamic start may use them.
    room, _ = case.teams(owner, [[owner, speaker], [opponent]])
    case.move(owner, room, "start", game="words", status=400)
    case.move(owner, room, "start", game="words", status=400, generate=True, provider="chatgpt", profile=PROFILE)
    case.assertIsNone(link.poll())
    case.assertEqual(case.room_view(owner, room["id"])["phase"], "lobby")

    first = pending[0]
    submit("/card/" + first["id"] + "/approve", {"revision": first["revision"]})
    # Four scheduled rounds require four distinct words, even with a legacy AI flag.
    board, (_, opponents) = case.teams(owner, [[owner, speaker], [opponent]], fixed=True)
    board = case.move(owner, board, "addPlayer", teamId=opponents, value="Compagno senza telefono")
    options = dict(rounds=2, generate=True, profile=PROFILE,
                   sources={"words": dict(mode="deck", decks=["Strumenti"])},
                   startCountdown=1, trials={"words": dict(seconds=60, responseSeconds=10, points=1, passes=3)},
                   board=dict(weights={"words": 1}, interval=2, countdown=1, wordPasses=3, confirmation="executor"))
    case.move(owner, board, "board", status=400, **options)
    revision = next(b["revision"] for b in archive()["batches"] if b["id"] == batch)
    submit("/batch/" + batch + "/approve-rest", {"revision": revision})
    case.assertTrue(all(c["state"] == "approved" for c in archive()["cards"]))

    # A different owner cannot consume private words, even with their author
    # present in the same game.
    foreign, _ = case.teams(opponent, [[opponent], [owner]])
    case.move(opponent, foreign, "start", game="words", status=400)
    case.assertIsNone(case.room_view(opponent, foreign["id"])["card"])

    # Manual imports still take precedence for the opening word only.
    manual = expect(owner.request("POST", "/api/cards", dict(
        game="words", prompt="Pantografo", answer="Pantografo",
        forbidden=["treno", "elettricità", "filo", "corrente", "tetto"])))
    room, _ = case.teams(owner, [[owner, speaker], [opponent]], fixed=True)
    view = case.start(owner, room, "words", cardId=manual["id"], passes=10)
    view = case.begin_team(speaker, view, owner)
    case.assertEqual(view["generationResult"]["source"], "manual")
    case.assertEqual(case.room_view(speaker, room["id"])["card"]["answer"], manual["answer"])
    view = case.move(speaker, view, "propose", value="correct")
    view = case.move(opponent, view, "accept")
    seen = set()
    for _ in range(6):
        answer = view["card"]["answer"]
        case.assertIn(answer, SUBJECTS)
        case.assertNotIn(answer, seen)
        seen.add(answer)
        case.assertEqual(view["card"]["forbidden"], SUBJECTS[answer])
        hidden = case.room_view(owner, room["id"])
        case.assertEqual(hidden["generationResult"]["source"], "archive")
        case.assertFalse(hidden["generationResult"]["requestedAI"])
        for word in SUBJECTS:
            case.assertNotIn(word, json.dumps(hidden))
        view = case.move(speaker, view, "pass")
    case.assertEqual(view["roundOutcome"], "deckExhausted")
    case.assertEqual(seen, set(SUBJECTS))
    case.assertEqual(case.room_view(owner, room["id"])["generationResult"]["source"], "archive")
    case.assertIsNone(link.poll())

    # Six selected cards for four slots allow two extra draws. The manual import is outside this deck.
    # No AI prefetch is allowed while teams are deciding or on the next turn.
    case.move(owner, board, "board", **options)

    def phase(expected):
        current = case.room_view(owner, board["id"])
        case.assertIsNone(link.poll())
        return current if current["phase"] == expected else None

    ready = wait(lambda: phase("boardReady"))
    case.assertNotIn("beginTeam", ready["actions"])
    case.assertNotIn("confirmReady", ready["actions"])
    case.assertIsNone(case.room_view(opponent, board["id"])["card"])
    case.move(owner, ready, "beginTeam", status=403, window=ready["window"])
    countdown = case.move(speaker, ready, "beginTeam", window=ready["window"])
    case.assertEqual(countdown["phase"], "countdown")
    case.assertIsNone(countdown["card"])
    playing = wait(lambda: phase("playing"))
    case.assertEqual(playing["generationResult"]["source"], "archive")
    case.assertFalse(playing["generationResult"]["requestedAI"])
    case.assertIn(case.room_view(speaker, board["id"])["card"]["answer"], SUBJECTS)
    for _ in range(2):
        playing = case.move(speaker, playing, "pass")
        case.assertEqual(playing["phase"], "playing")
    closed = case.move(speaker, playing, "pass")
    case.assertEqual(closed["roundOutcome"], "deckExhausted")
    wait(lambda: phase("boardReady"))
    print("OK: offline words, approval, privacy, strict deck selection and board capacity.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--ca-file", required=True)
    parser.add_argument("--base-url", type=loopback_origin, default="https://localhost:8443")
    args = parser.parse_args()
    fixture = MoscoGameIntegration()
    fixture.base_url = args.base_url
    fixture.ca_file = args.ca_file
    exercise(fixture)
