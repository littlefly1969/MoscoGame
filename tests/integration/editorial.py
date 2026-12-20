"""One real queue and PostgreSQL, local mock connector, no external AI or credentials."""
import argparse
from collections import Counter

from chatlink import Connector, MODEL, QUIZ
from run import MoscoGameIntegration, loopback_origin
from words_prepare import wait


def exercise(case):
    owner, stranger = case.register(), case.register()
    link = Connector(case, owner)
    root = "/api/prepared/quiz"

    def poll():
        return link.call("poll?editorial=true", dict(protocol=2, model=MODEL)).get("job")

    def snapshot():
        return case.expect(owner.request("GET", root + "?reveal=true"))

    def post(path, body, code=200):
        return case.expect(owner.request("POST", path, body), code)

    # A legacy/imported question still participates, another owner's private one must never appear.
    post("/api/decks/quiz/import", dict(deck="Importate", cards=[QUIZ]))
    case.expect(stranger.request("POST", "/api/decks/quiz/import", dict(deck="Privato",
        cards=[dict(QUIZ, prompt="Qual è il test privato?", answer="Segretissimo")])))
    case.assertIsNone(poll())
    options = dict(audience="Famiglie", scope="private", model=MODEL, difficulty=0, topic="Numeri")
    post(root, dict(options, mix=[30, 30, 30]), 400)
    post(root, dict(options, country="Germania"), 400)
    batch = post(root, options)["id"]
    next_batch = post(root, dict(options, target=1, difficulty=2))["id"]
    sequence = 0
    plans = []
    seen = set()
    first_card = True

    for _ in range(25):
        job = wait(poll)
        step = job["editorial"]
        case.assertEqual(step["country"], "Italia")
        case.assertEqual(job["game"], "quiz")
        case.assertNotIn(QUIZ["prompt"], job["instructions"])
        if step["planCount"]:
            contents = " ".join(step["memory"])
            case.assertIn(QUIZ["prompt"], contents)
            case.assertNotIn("Segretissimo", contents)
            case.assertEqual(step["topics"], [])
            plans.append((job["difficulty"], step["planCount"]))
            if len(plans) == 4:
                case.assertGreaterEqual(len(step["memory"]), 101)
                case.assertIn("Numero 100", contents)
                # Reversing an existing fact is not a new question.
                topics = ["101 | precedente | Numero 100", "Numero 900 | successivo | 901"]
            else:
                topics = []
                for i in range(step["planCount"]):
                    n = 100 + sequence
                    sequence += 1
                    topics.append(f"Numero {n} | successivo | {n+1}")
            link.result(job, dict(topics=topics))
            continue
        case.assertFalse(step["memory"])
        case.assertEqual(step["count"], len(step["topics"]))
        case.assertTrue(1 <= step["count"] <= 8)
        case.assertTrue(seen.isdisjoint(step["topics"]))
        seen.update(step["topics"])
        cards = []
        for summary in step["topics"]:
            answer = summary.split("|")[-1].strip()
            n = int(answer) - 1
            cards.append(dict(game="quiz", prompt=f"Quale numero segue il {n}?", answer=answer,
                              explanation="Si aggiunge uno."))
        if first_card:
            first_card = False
            # Keep valid siblings. Reserve another topic instead of repeating this one.
            cards[-1]["answer"] = "Estranea"
        if len(plans) == 4:
            case.assertEqual([c["answer"] for c in cards], ["901"])
        link.result(job, cards[0] if step["count"] == 1 else dict(cards=cards))
        if len(plans) == 4:
            break

    case.assertEqual(plans, [(1, 48), (2, 54), (3, 18), (2, 2)])
    wait(lambda: all(b["state"] == "complete" for b in snapshot()["batches"]))
    cards = snapshot()["cards"]
    case.assertEqual(Counter(c["difficulty"] for c in cards if c["batch"] == batch), {1:40, 2:45, 3:15})
    case.assertEqual([c["answer"] for c in cards if c["batch"] == next_batch], ["901"])
    case.assertTrue(all(c["state"] == "draft" for c in cards))
    case.assertNotIn("Estranea", [c["answer"] for c in cards])
    case.assertEqual(len(cards), 101)
    print("OK: 100-card Italian mixed run, 20% reserve, per-owner memory and inverse fact rejection.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--ca-file", required=True)
    parser.add_argument("--base-url", type=loopback_origin, default="https://localhost:8443")
    args = parser.parse_args()
    fixture = MoscoGameIntegration()
    fixture.base_url = args.base_url
    fixture.ca_file = args.ca_file
    exercise(fixture)
