"""Owner-only deck management and strict sources, tested over the public HTTPS API."""
import argparse
import base64
import json
import struct
import time
import zlib

from chatlink import Connector, PROFILE, QUIZ
from run import FIXTURE_DRAW, FIXTURE_WORDS, MoscoGameIntegration, fixture_quiz, loopback_origin


GAMES = {"quiz", "words", "draw", "sketch", "morph", "lips", "discover", "music",
         "guillotine", "mime", "person", "order"}


def mode(*names):
    return {"mode": "deck", "decks": list(names)}


def solid_frame(red):
    # Keep the import below the HTTP limit regardless of the opening mask's detail.
    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))

    header = struct.pack(">IIBBBBB", 480, 480, 8, 2, 0, 0, 0)
    row = b"\0" + bytes((red, 80, 120)) * 480
    png = (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", header)
           + chunk(b"IDAT", zlib.compress(row * 480)) + chunk(b"IEND", b""))
    return "data:image/png;base64," + base64.b64encode(png).decode("ascii")


def quiz_result(case, owner, view, answer):
    booked = case.move(owner, view, "buzz")
    return case.submit_correct(owner, booked, answer)


def archive(case):
    owner, other = case.register(), case.register()
    room, _ = case.teams(owner, [[owner], [other]])
    tv = case.pair_tv(owner, room)
    room = case.room_view(owner, room["id"])
    path = "/api/decks"

    def get(user=owner, suffix=""):
        return case.expect(user.request("GET", path + suffix))

    def cards(reveal=False, user=owner):
        return get(user, "/quiz" + ("?reveal=true" if reveal else ""))["cards"]

    def post(action, data, status=200, user=owner):
        return case.expect(user.request("POST", path + "/quiz/" + action, data), status)

    def metadata(entry):
        return {"id": entry["id"], "revision": entry["revision"]}

    for suffix in ("", "/quiz?reveal=true"):
        case.expect(case.browser().request("GET", path + suffix), 401)
        case.expect(tv.request("GET", path + suffix), 403)

    overview = get()["games"]
    case.assertEqual({row["game"] for row in overview}, GAMES)
    case.assertTrue(all(not row["approved"] and not row["draft"] and not row["pending"] for row in overview))
    case.assertEqual(cards(), [])
    case.assertEqual(case.expect(owner.request("GET", "/api/cards")), [])
    for game in sorted(GAMES - {"music"}):
        case.move(owner, room, "start", status=400, game=game)
    case.assertEqual(case.room_view(owner, room["id"])["phase"], "lobby")
    case.move(owner, room, "board", rounds=1, board={"weights": {"quiz": 1}}, status=400)

    # Four valid, distinct PNGs are not a playable card: only approved people have a photo.
    frames = [solid_frame(red) for red in (20, 80, 140, 200)]
    imported = {"game": "morph", "answer": "Volto", "frames": frames}
    batch = {"cards": [imported], "deck": "Prova"}
    case.assertEqual(len(set(frames)), 4)
    case.assertLess(len(json.dumps(batch)), 1024 * 1024)
    case.expect(owner.request("POST", "/api/cards", imported), 400)
    case.expect(owner.request("POST", path + "/morph/import", batch), 400)
    case.assertFalse(get(owner, "/morph")["cards"])

    # A rejected batch must not partially commit its valid first card.
    post("import", {"deck": "Prove", "cards": [fixture_quiz(8), FIXTURE_DRAW]}, 400)
    post("import", {"deck": "Prove", "cards": [fixture_quiz(8), fixture_quiz(8)]}, 400)
    case.assertEqual(cards(), [])
    quiz = fixture_quiz(11)
    post("import", {"deck": "Calcolo", "cards": [quiz, fixture_quiz(12)]})
    case.assertEqual(len(cards()), 2)
    case.assertTrue(all("answer" not in row and "card" not in row for row in cards()))
    case.assertNotIn(quiz["prompt"], json.dumps(get()))
    case.assertEqual(cards(True, other), [])
    first = next(c for c in cards(True) if c["answer"] == quiz["answer"])
    case.assertEqual(first["card"]["prompt"], quiz["prompt"])
    case.assertEqual(first["difficulty"], 0)
    case.assertEqual(first["origin"], "import")
    case.assertEqual(first["deck"], "Calcolo")
    selected_ids = {"ids": [first["id"]]}
    case.assertEqual(post("export", selected_ids)["cards"], [first])
    case.assertEqual(post("export", selected_ids, user=other)["cards"], [])
    labels = get(owner, "/quiz?reveal=true&labelsOnly=true")["cards"]
    case.assertTrue(all("answer" in row and "card" not in row for row in labels))
    case.assertEqual(next(c for c in labels if c["id"] == first["id"])["prompt"], quiz["prompt"])
    change = {"deck": "Serata", "ids": [first["id"]]}
    case.expect(other.request("POST", path + "/quiz/move", change), 403, 409)
    case.assertEqual({c["deck"] for c in cards()}, {"Calcolo"})
    post("move", change)
    case.assertEqual({c["deck"] for c in cards()}, {"Calcolo", "Serata"})
    first = next(c for c in cards() if c["deck"] == "Serata")
    post("withdraw", metadata(first))
    post("withdraw", metadata(first), 409)
    source = {"quiz": mode("Serata")}
    card_id = first["id"].removeprefix("import:")
    case.move(owner, room, "start", game="quiz", cardId=card_id, status=403)
    case.move(owner, room, "start", game="quiz", sources=source, status=400)
    first = next(c for c in cards() if c["deck"] == "Serata")
    case.assertEqual(first["state"], "withdrawn")
    quiz = fixture_quiz(13)
    post("edit", {**metadata(first), "card": quiz, "difficulty": 3})
    first = next(c for c in cards(True) if c["deck"] == "Serata")
    case.assertEqual(first["card"]["prompt"], quiz["prompt"])
    case.assertEqual(first["difficulty"], 3)
    # Accept the preferred interval but never widen the selected deck.
    source["quiz"]["difficulty"] = 4
    post("approve", metadata(first))
    case.move(owner, room, "start", game="quiz", cardId=card_id, sources={"quiz": mode("Calcolo")}, status=403)
    for invalid in [{"mode": "unknown"}, {"mode": "ai", "decks": ["Calcolo"]},
                    mode(" "), {"mode": "ai", "topic": "T" * 151}, {"mode": "ai", "difficulty": 7}, {"mode": "deck", "difficulty": -2}]:
        case.move(owner, room, "start", game="quiz", sources={"quiz": invalid}, status=400)
    # A full first page is insufficient. Capacity must include the next
    # page, and the same 39 cards must not satisfy a 40-turn schedule.
    post("import", {"deck":"Esteso", "cards":[fixture_quiz(i) for i in range(101,140)]})
    another, _ = case.teams(owner, [[owner], [other]])
    large = dict(rounds=20, sources={"quiz":mode("Esteso")}, board={"weights":{"quiz":1}})
    case.move(owner, another, "board", status=400, **large)
    post("import", {"deck":"Esteso", "cards":[fixture_quiz(140)]})
    case.move(owner, another, "board", **large)
    # Filtering must affect board capacity as well as manual draws.
    case.move(owner, room, "board", rounds=1, sources=source, board={"weights": {"quiz": 1}}, status=400)
    playing = case.start(owner, room, "quiz", sources=source)
    case.assertEqual(playing["card"]["prompt"], quiz["prompt"])
    case.assertEqual(playing["generationResult"]["source"], "archive")
    for viewer in (other, tv):
        hidden = case.room_view(viewer, room["id"])
        case.assertNotIn("Serata", json.dumps(hidden))
        case.assertNotIn("generationResult", hidden)
    closed = quiz_result(case, owner, playing, quiz["answer"])
    # The unselected deck still has a playable card, but it requires a new explicit source.
    case.move(owner, closed, "start", game="quiz", sources=source, status=400)
    selected = case.start(owner, closed, "quiz", sources={"quiz": mode("Serata", "Calcolo")})
    case.assertEqual(selected["card"]["prompt"], fixture_quiz(12)["prompt"])
    case.assertNotIn(quiz["prompt"], json.dumps(cards()))
    case.assertGreater(next(c["uses"] for c in cards() if c["deck"] == "Serata"), 0)
    print("OK: empty game archives, isolation, atomic import, move, revision, review, named decks and exhaustion.")


def board(case):
    owner, other = case.register(), case.register()
    room, _ = case.teams(owner, [[owner], [other]])
    # Enough stock for a silent replacement, were that still possible.
    case.import_cards(owner, fixture_quiz(1), fixture_quiz(2))
    case.expect(owner.request("POST", "/api/cards?deck=Gara", FIXTURE_WORDS[0]))
    case.expect(owner.request("POST", "/api/cards?deck=Escluso", FIXTURE_WORDS[1]))
    options = dict(rounds=1, board={"weights": {"quiz": 1, "words": 1}, "interval": 2, "countdown": 1})
    for game in ("words", "sketch", "morph"):
        case.move(owner, room, "start", game=game, sources={game: {"mode": "ai"}}, status=400)

    def wait_for(target, link=None):
        deadline = time.monotonic() + 15
        while time.monotonic() < deadline:
            if link:
                job = link.poll()
                if job:
                    case.assertEqual(job["game"], "quiz")
                    case.assertIn("Calcolo", job["topic"])
                    case.assertIn("aritmetica", job["topic"])
                    case.assertEqual(job["difficulty"], 3)
                    case.assertIn("Due operazioni", job["instructions"])
                    link.result(job, QUIZ)
            status = case.room_view(owner, room["id"])
            if status["phase"] == target:
                return status
            time.sleep(.15)
        case.fail(f"Expected {target}, got {status['phase']}")

    # An offline AI round must not consume a local quiz or advance the turn.
    case.move(owner, room, "board", rounds=1, board={"weights": {"quiz": 1}, "countdown": 1},
              profile={**PROFILE, "fallback": True}, sources={"quiz": {"mode": "ai"}})
    blocked = wait_for("boardBlocked")
    case.assertIsNone(blocked["card"])
    case.assertEqual(blocked["turn"], 0)
    case.assertFalse(blocked["board"]["history"])
    url = "/api/rooms/" + room["id"] + "/guidance"
    guide = dict(game="quiz", instructions="Due operazioni", topic="aritmetica", difficulty=3)
    case.expect(other.request("GET", url), 403)
    case.expect(other.request("POST", url, guide), 403)
    case.expect(owner.request("POST", url, {**guide, "instructions": "X" * 601}), 400)
    for code, expected in [(-1, 6), (0, 0), (4, 4), (5, 5), (6, 6)]:
        updated = case.expect(owner.request("POST", url, {**guide, "difficulty": code}))
        case.assertEqual(updated["sources"]["quiz"]["difficulty"], expected)
    changed = case.expect(owner.request("POST", url, {**guide, "instructions": "Una operazione"}))
    case.assertEqual(changed["sources"]["quiz"]["instructions"], "Una operazione")
    case.assertEqual(case.expect(owner.request("GET", url))["sources"]["quiz"]["topic"], guide["topic"])
    case.assertNotIn("Una operazione", json.dumps(case.room_view(other, room["id"])))
    link = Connector(case, owner)
    case.assertIsNone(link.poll())
    status = case.room_view(owner, room["id"])
    case.move(owner, status, "retryBoard")

    # Updating guidance while generation is in flight must invalidate the old job.
    def next_job():
        deadline = time.monotonic() + 10
        while time.monotonic() < deadline:
            if job := link.poll():
                return job
            time.sleep(.1)
        case.fail("No quiz request received after the board guidance changed.")

    old = next_job()
    case.assertIn("Una operazione", old["instructions"])
    case.expect(owner.request("POST", url, guide))
    link.result(old, QUIZ)
    # A new job must be generated with the changed instructions before the board can advance.
    new = next_job()
    case.assertNotEqual(old["id"], new["id"])
    case.assertIn(guide["instructions"], new["instructions"])
    link.result(new, QUIZ)
    ready = wait_for("boardReady", link)
    case.move(owner, ready, "finish")

    # Same board, different sources. The owner selects AI only for quizzes.
    room, _ = case.teams(owner, [[owner], [other]])
    sources = {"quiz": {"mode": "ai", "instructions": guide["instructions"], "difficulty": 3,
                        "topic": guide["topic"]}, "words": mode("Gara")}
    case.move(owner, room, "board", profile=PROFILE, sources=sources, **options)
    played = set()
    for _ in range(2):
        ready = wait_for("boardReady", link)
        confirmed = case.move(owner, ready, "confirmReady")
        case.move(other, confirmed, "confirmReady")
        current = wait_for("teamReady" if ready["game"] == "words" else "playing", link)
        game = current["game"]
        played.add(game)
        if game == "quiz":
            case.assertEqual(current["generationResult"]["source"], "chatgpt")
            case.assertEqual(current["card"]["prompt"], QUIZ["prompt"])
            quiz_result(case, owner, current, QUIZ["answer"])
        else:
            case.assertEqual(game, "words")
            actor = owner if current["controllerId"] == owner.identity["id"] else other
            current = case.move(actor, current, "beginTeam", window=current["window"])
            host_view = case.room_view(owner, current["id"])
            case.assertEqual(host_view["generationResult"]["source"], "archive")
            # The host can inspect the card as opposing captain. A borrowed
            # organizer phone always uses the private performer view instead.
            case.assertEqual(host_view["card"]["answer"], "" if actor is owner else FIXTURE_WORDS[0]["answer"])
            case.assertEqual(case.room_view(other, current["id"])["card"]["answer"], FIXTURE_WORDS[0]["answer"])
            result = case.move(actor, current, "pass")
            case.assertEqual(result["roundOutcome"], "deckExhausted")
    case.assertEqual(played, {"quiz", "words"})
    case.assertEqual(case.room_view(owner, room["id"])["phase"], "finished")
    print("OK: strict AI sources, board blocking, private guidance, retry and mixed deck/AI play.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--ca-file", required=True)
    parser.add_argument("--base-url", type=loopback_origin, default="https://localhost:8443")
    args = parser.parse_args()
    fixture = MoscoGameIntegration()
    fixture.base_url = args.base_url
    fixture.ca_file = args.ca_file
    archive(fixture)
    board(fixture)
