"""A repeat is a new card in the same slot, with the original source and rules."""
import argparse
import time
from run import MoscoGameIntegration, fixture_quiz, loopback_origin


def exercise(case):
    owner, other = case.register(), case.register()
    path = "/api/decks/quiz/import"
    case.expect(owner.request("POST", path, {"deck": "Gara", "cards": [fixture_quiz(i) for i in range(1, 4)]}))
    case.expect(owner.request("POST", path, {"deck": "Altro", "cards": [fixture_quiz(8)]}))
    source = {"quiz": {"mode": "deck", "decks": ["Gara"]}}

    def close(view):
        question = view["card"]["prompt"]
        answers = {fixture_quiz(i)["prompt"]: fixture_quiz(i)["answer"] for i in range(1, 4)}
        case.assertIn(question, answers)
        booked = case.move(owner, view, "buzz")
        return case.submit_correct(owner, booked, answers[question])

    room, teams = case.teams(owner, [[owner], [other]])
    first = case.start(owner, room, "quiz", sources=source, seconds=38, responseSeconds=11)
    case.move(owner, first, "repeat", status=403)
    closed = close(first)
    case.assertIn("repeat", closed["actions"])
    case.move(other, closed, "repeat", status=403)
    payload = case.payload(closed, "repeat", game="music", seconds=90, sources={"quiz": {"mode": "ai"}})
    second = case.expect(case.move_request(owner, room["id"], payload))
    case.assertEqual(second["phase"], "playing")
    case.assertEqual(second["turn"], 1)
    case.assertEqual(second["currentTeamId"], teams[0])
    case.assertEqual(second["teams"][0]["score"], 3)
    case.assertEqual(second["attemptStart"], 1)
    case.assertNotEqual(second["card"]["prompt"], first["card"]["prompt"])
    case.assertLessEqual(second["remainingMs"], 38000)
    case.assertEqual(case.expect(case.move_request(owner, room["id"], payload))["revision"], second["revision"])
    closed = close(second)
    case.assertEqual(closed["teams"][0]["score"], 6)
    # A cancellation must reverse this attempt alone.
    vote = case.move(other, closed, "cancel")
    cancelled = case.move(owner, vote, "yes")
    case.assertEqual(cancelled["teams"][0]["score"], 3)
    third = case.move(owner, cancelled, "repeat")
    closed = close(third)
    case.move(owner, closed, "repeat", status=400)
    case.assertEqual(case.room_view(owner, room["id"])["revision"], closed["revision"])

    room, teams = case.teams(owner, [[owner], [other]])
    case.move(owner, room, "board", rounds=1, sources=source,
              board={"weights": {"quiz": 1}, "interval": 5, "countdown": 1})

    def wait(phase):
        until = time.monotonic() + 14
        while time.monotonic() < until:
            current = case.room_view(owner, room["id"])
            if current["phase"] == phase:
                return current
            time.sleep(.15)
        case.fail(f"Expected {phase}, got {current['phase']}")

    seen = set()
    for slot in (1, 1, 2):
        ready = wait("boardReady")
        case.assertEqual(ready["currentTeamId"], teams[slot - 1])
        case.assertFalse(ready["board"]["readyTeamIds"])
        one = case.move(owner, ready, "confirmReady")
        case.assertEqual(one["phase"], "boardReady")
        case.move(other, one, "confirmReady")
        current = wait("playing")
        case.assertEqual(current["turn"], slot)
        case.assertNotIn(current["card"]["prompt"], seen)
        seen.add(current["card"]["prompt"])
        closed = close(current)
        if len(seen) == 1:
            case.move(owner, closed, "repeat")
        elif len(seen) == 2:
            # One remaining card is required for the opposing team's turn.
            case.move(owner, closed, "repeat", status=400)
    case.assertEqual(closed["phase"], "finished")
    case.assertEqual([x["turn"] for x in closed["board"]["history"]], [1, 1, 2])
    case.assertEqual([x["attemptStart"] for x in closed["board"]["history"]], [0, 1, 2])
    case.assertEqual(closed["teams"][0]["score"], 8)
    print("OK: manual and automatic repeats, idempotency, privacy, scores, new ready gate and board capacity.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--ca-file", required=True)
    parser.add_argument("--base-url", type=loopback_origin, default="https://localhost:8443")
    args = parser.parse_args()
    fixture = MoscoGameIntegration()
    fixture.base_url = args.base_url
    fixture.ca_file = args.ca_file
    exercise(fixture)
