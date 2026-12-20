"""One real queue and PostgreSQL, local mock connector, no external AI or credentials."""
import argparse
import time
from collections import Counter

from chatlink import Connector, MODEL, QUIZ
from run import MoscoGameIntegration, loopback_origin
from words_prepare import wait


def exercise(case):
    owner, stranger = case.register(), case.register()
    link = Connector(case, owner)
    root = "/api/prepared/quiz"

    def poll():
        time.sleep(.16)  # Keep the local connector below its poll limit during retries.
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
    legacy = ("Proponi una domanda breve che si possa discutere in squadra. Alterna cultura generale e ragionamento. "
              "Preferisci fatti verificabili senza conoscere la data di oggi. Spiega perché la risposta è corretta.")
    batch = post(root, dict(options, topic="Cultura generale", instructions=legacy))["id"]
    next_batch = post(root, dict(options, target=1, difficulty=2, instructions="Usa solo numeri interi."))["id"]
    state = lambda: next(b for b in snapshot()["batches"] if b["id"] == batch)
    approved = set()
    saved = set()
    rejected = 0
    resumed = False
    recovery_topics = []
    hard_deliveries = 0
    sequence = 0
    plans = []
    seen = set()
    first_card = True

    for _ in range(55):
        job = wait(poll)
        step = job["editorial"]
        case.assertEqual(step["country"], "Italia")
        case.assertEqual(job["game"], "quiz")
        case.assertNotIn(QUIZ["prompt"], job["instructions"])
        followup = job["topic"] == "Numeri"
        if followup:
            case.assertEqual(job["instructions"], "Usa solo numeri interi.")
        else:
            case.assertNotIn("Alterna cultura generale e ragionamento", job["instructions"])
            case.assertIn("solo se richiesti", job["instructions"])
        if step["planCount"]:
            case.assertGreaterEqual(step["planCount"], 15)
            if not followup:
                case.assertIn("senza enigmi", job["topic"])
                if rejected:
                    recovery_topics.append(job["topic"])
                    case.assertEqual(step["planCount"], 15)
                    case.assertTrue(seen.issubset(set(step["memory"])))
            contents = " ".join(step["memory"])
            case.assertIn(QUIZ["prompt"], contents)
            case.assertNotIn("Segretissimo", contents)
            case.assertEqual(step["topics"], [])
            plans.append((job["difficulty"], step["planCount"]))
            if followup:
                case.assertGreaterEqual(len(step["memory"]), 98)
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
        if followup:
            # Even exhausted recovery must release the next batch.
            case.assertEqual([c["answer"] for c in cards], ["901"])
            case.assertEqual(rejected, 5)
            stalled = state()
            case.assertEqual((stalled["state"], stalled["produced"], stalled["approved"]), ("partial", 97, 31))
            case.assertIn("difficoltà diversa", stalled["reason"])
            case.assertIn("difficile", stalled["reason"])
            link.result(job, cards[0])
            wait(lambda: all(b["state"] in ("partial", "complete") for b in snapshot()["batches"]))
            post(root + "/batch/" + batch + "/resume", {"revision": stalled["revision"]})
            resumed = True
            continue
        if job["difficulty"] == 3:
            hard_deliveries += 1
            if hard_deliveries == 2:
                cards = cards[:4]  # 85 + 8 + 4 = 97, two spare topics remain.
            elif hard_deliveries > 2:
                case.assertEqual(state()["produced"], 97)
                if not saved:
                    archive = snapshot()["cards"]
                    saved = {c["id"] for c in archive}
                    for c in archive[:31]:
                        post(root + "/card/" + c["id"] + "/approve", {"revision": c["revision"]})
                        approved.add(c["id"])
                if rejected < 8:
                    if resumed:
                        case.assertEqual(step["attempt"], rejected - 5)
                    rejected += 1
                    link.call("result", dict(id=job["id"], model=MODEL, card=None, reviewed=False,
                        report=dict(model=MODEL, stage="validate", reason="rejected", totalMs=50,
                                    quizIssue=dict(rule="group", level=len(cards)))))
                    continue
                # Three failed attempts after resuming. Accept the fourth group
                # but save exactly three, even when more passed review.
                case.assertTrue(resumed)
                case.assertGreater(len(cards), 3)
                link.result(job, dict(cards=cards))
                break
        link.result(job, cards[0] if step["count"] == 1 else dict(cards=cards))

    case.assertEqual(plans[:3], [(1, 48), (2, 54), (3, 18)])
    case.assertIn((2, 15), plans)
    case.assertGreaterEqual(len(set(recovery_topics)), 3)
    case.assertEqual((len(saved), len(approved), rejected), (97, 31, 8))
    wait(lambda: all(b["state"] == "complete" for b in snapshot()["batches"]))
    cards = snapshot()["cards"]
    case.assertEqual(Counter(c["difficulty"] for c in cards if c["batch"] == batch), {1:40, 2:45, 3:15})
    case.assertEqual([c["answer"] for c in cards if c["batch"] == next_batch], ["901"])
    case.assertTrue(saved.issubset({c["id"] for c in cards if c["batch"] == batch}))
    case.assertEqual({c["id"] for c in cards if c["state"] == "approved"}, approved)
    case.assertEqual(sum(c["state"] == "draft" for c in cards), 70)
    case.assertNotIn("Estranea", [c["answer"] for c in cards])
    case.assertEqual(len(cards), 101)
    print("OK: 97 to 100, 31 approvals preserved, bounded quiz recovery, fresh plans, 40/45/15, memory and inverse fact rejection.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--ca-file", required=True)
    parser.add_argument("--base-url", type=loopback_origin, default="https://localhost:8443")
    args = parser.parse_args()
    fixture = MoscoGameIntegration()
    fixture.base_url = args.base_url
    fixture.ca_file = args.ca_file
    exercise(fixture)
