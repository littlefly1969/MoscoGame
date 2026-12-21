"""Score races persist across turns and never interrupt a multi-card activity."""
import argparse
import time
from run import FIXTURE_WORDS, MoscoGameIntegration, fixture_quiz, loopback_origin


def exercise(case):
    owner, player, opponent = [case.register() for _ in range(3)]
    quiz = [fixture_quiz(i) for i in range(1, 4)]
    answers = {card["prompt"]: card["answer"] for card in quiz}
    case.import_cards(owner, *quiz)
    case.expect(owner.request("POST", "/api/decks/words/import", {"deck": "Gara", "cards": FIXTURE_WORDS}))

    room, teams = case.teams(owner, [[player], [opponent]])
    case.move(owner, room, "start", game="quiz", scoreTarget=-1, status=400)
    first = case.start(owner, room, "quiz", scoreTarget=5)
    for i in range(2):
        game = first if i == 0 else case.move(owner, closed, "repeat")
        case.assertEqual(game["scoreTarget"], 5)
        booking = case.move(player, game, "buzz")
        closed = case.submit_correct(player, booking, answers[game["card"]["prompt"]])
        case.assertEqual(closed["phase"], "roundEnd" if i == 0 else "finished")
    case.assertEqual(closed["winners"], [teams[0]])

    # No fixed number of rounds to reserve. Keep the second card playable
    # after the first reaches the threshold, then finish when the deck ends.
    room, teams = case.teams(owner, [[player], [opponent]])
    room = case.move(owner, room, "turnMode", value="team")
    case.move(owner, room, "board", scoreTarget=1, sources={"words": dict(mode="deck", decks=["Gara"])},
              board=dict(weights={"words": 1}, interval=2, countdown=1))

    def wait(phase):
        until = time.monotonic() + 14
        while time.monotonic() < until:
            current = case.room_view(player, room["id"])
            if current["phase"] == phase:
                return current
            time.sleep(.15)
        case.fail(f"Expected {phase}, got {current['phase']}")

    ready = wait("boardReady")
    first = case.move(player, ready, "confirmReady")
    case.move(opponent, first, "confirmReady")
    playing = case.move(player, wait("teamReady"), "beginTeam")
    seen = set()
    for points in (1, 2):
        case.assertEqual(playing["phase"], "playing")
        case.assertEqual(playing["scoreTarget"], 1)
        case.assertFalse(playing["winners"])
        seen.add(playing["card"]["answer"])
        claim = case.move(player, playing, "propose", value="correct")
        case.move(opponent, claim, "accept")
        playing = case.room_view(player, room["id"])
        case.assertEqual(playing["teams"][0]["score"], points)
    case.assertEqual(len(seen), 2)
    case.assertEqual(playing["phase"], "finished")
    case.assertEqual(playing["winners"], [teams[0]])
    print("OK: score races in manual and automatic play, repeats, word decks and end-of-trial scoring.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--ca-file", required=True)
    parser.add_argument("--base-url", type=loopback_origin, default="https://localhost:8443")
    args = parser.parse_args()
    fixture = MoscoGameIntegration()
    fixture.base_url = args.base_url
    fixture.ca_file = args.ca_file
    exercise(fixture)
