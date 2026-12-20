"""Simulate the connector against the real worker, without external model calls."""
import argparse
import time
from collections import Counter

from chatlink import Connector, MODEL
from run import MoscoGameIntegration, loopback_origin
from words_prepare import wait


def exercise(case):
    owner = case.register()
    link = Connector(case, owner)
    root = "/api/prepared/guillotine"

    def poll():
        time.sleep(.25)
        return link.call("poll?editorial=true", dict(protocol=2, model=MODEL)).get("job")

    def snapshot():
        return case.expect(owner.request("GET", root + "?reveal=true"))

    def post(path, body):
        return case.expect(owner.request("POST", path, body))

    def reject(job, rule):
        link.call("result", dict(id=job["id"], model=MODEL, card=None, reviewed=False,
            report=dict(model=MODEL, stage="validate", reason="rejected", totalMs=5,
                        guillotineIssue=dict(rule=rule))))

    case.assertIsNone(poll())
    options = dict(audience="Famiglie italiane", scope="private", country="Italia", model="", topic="")
    batch = post(root, dict(options, target=100, difficulty=0, mix=[40, 45, 15]))["id"]
    seen = set()
    sequence = 0

    def group():
        nonlocal sequence
        job = wait(poll)
        step = job["editorial"]
        if step["planCount"]:
            case.assertGreaterEqual(step["planCount"], 12)
            case.assertTrue(seen.issubset(set(step["memory"])))
            topics = [f"Ambito {i} | Uso | Soluzione{i}" for i in range(sequence, sequence+step["planCount"])]
            sequence += len(topics)
            link.result(job, dict(topics=topics))
            job = wait(poll)
            step = job["editorial"]
        case.assertEqual(job["game"], "guillotine")
        case.assertTrue(seen.isdisjoint(step["topics"]))
        seen.update(step["topics"])
        cards = [dict(game="guillotine", answer=topic.split(" | ")[-1],
                      items=["Uno", "Due", "Tre", "Quattro", "Cinque"], explanation="Solo dati di prova.")
                 for topic in step["topics"]]
        return job, cards

    failures = 0
    early = False
    for attempt in range(50):
        job, cards = group()
        step = job["editorial"]
        state = snapshot()
        made = state["batches"][0]["produced"]
        if 12 <= made < 47 and not early:
            case.assertEqual({c["difficulty"] for c in state["cards"]}, {1, 2, 3})
            early = True
        if made == 47 and failures < 3:
            case.assertEqual(step["attempt"], failures)
            reject(job, "weak")
            failures += 1
            continue
        if made < 47:
            cards = cards[:47-made]
        levels = [job["difficulty"]] * len(cards)
        if attempt == 0:
            # One malformed sibling must not shift the ratings. Valid cards
            # belong in their independently assessed band.
            case.assertTrue(step["returnRatings"])
            cards[0]["items"] = []
            levels = [2, 3, 1, 2]
        if attempt == 1:
            case.assertEqual([c["difficulty"] for c in sorted(state["cards"], key=lambda c: c["ordinal"])], [3, 1, 2])
        if made == 47:
            case.assertIn("collegamenti forzati", state["batches"][0]["reason"])
        if step["count"] == 1:
            link.result(job, cards[0])
        else:
            link.result(job, dict(cards=cards, ratings=levels))
        def progress():
            item = snapshot()["batches"][0]
            return item if item["produced"] > made else None
        if wait(progress)["state"] == "complete":
            break
    state = snapshot()
    case.assertEqual((early, failures, state["batches"][0]["state"]), (True, 3, "complete"))
    case.assertEqual(Counter(c["difficulty"] for c in state["cards"]), {1:40, 2:45, 3:15})
    queue = case.expect(owner.request("GET", "/api/queue"))
    case.assertTrue(next(b for b in queue["batches"] if b["id"] == batch)["lastRejection"])

    # No progress at all must remain bounded. A manual resume replaces the
    # stalled plan, preserves exclusions and cannot change a fixed difficulty.
    seen.clear()  # The spent reserve belongs to one batch, not its successors.
    fixed = post(root, dict(options, difficulty=3, target=1))["id"]
    for _ in range(5):
        job, cards = group()
        case.assertEqual(job["difficulty"], 3)
        case.assertFalse(job["editorial"]["returnRatings"])
        reject(job, "ambiguous")
    def stalled():
        item = next(b for b in snapshot()["batches"] if b["id"] == fixed)
        return item if item["state"] == "partial" else None
    item = wait(stalled)
    case.assertIn("più soluzioni", item["reason"])
    post(root + "/batch/" + fixed + "/resume", {"revision":item["revision"]})
    job, cards = group()
    link.result(job, cards[0] if len(cards)==1 else dict(cards=cards))
    wait(lambda: len(snapshot()["cards"]) == 101)
    case.assertEqual([c["difficulty"] for c in snapshot()["cards"] if c["batch"] == fixed], [3])
    print("OK: Ghigliottina 100/100, 40/45/15, blind ratings, three empty groups at 47, bounded stop and resume.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--ca-file", required=True)
    parser.add_argument("--base-url", type=loopback_origin, default="https://localhost:8443")
    args = parser.parse_args()
    fixture = MoscoGameIntegration()
    fixture.ca_file, fixture.base_url = args.ca_file, args.base_url
    exercise(fixture)
