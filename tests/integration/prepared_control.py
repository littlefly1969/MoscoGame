"""Loopback-only checks of preparation controls and optimistic approvals."""
import argparse
import json

from chatlink import Connector, MODEL
from run import MoscoGameIntegration, loopback_origin
from words_prepare import SUBJECTS, wait


def exercise(case):
    owner, other = case.register(), case.register()
    root = "/api/prepared/words"
    setup = dict(target=6, topic="Strumenti", audience="Famiglie", scope="private", difficulty=2)
    result = dict(game="words", cards=[
        dict(game="words", answer=name, prompt=name, forbidden=words)
        for name, words in SUBJECTS.items()
    ])

    def get(path="", user=owner, statuses=(200,)):
        return case.expect(user.request("GET", root + path), *statuses)

    def post(path, body, *statuses, user=owner):
        return case.expect(user.request("POST", root + path, body), *statuses)

    def batch():
        return next(b for b in get()["batches"] if b["id"] == batch_id)

    def claim():
        task = wait(link.poll)
        case.assertEqual(task["game"], "words")
        return task

    link = Connector(case, owner)
    case.assertIsNone(link.poll())
    post("", setup, 401, user=case.browser())
    post("", {**setup, "target": 0}, 400)
    post("", {**setup, "target": 1001}, 400)
    batch_id = post("", setup)["id"]
    prefix = "/batch/" + batch_id + "/"
    pending = claim()
    initial = {"revision": batch()["revision"]}
    post(prefix + "delete", initial, 409)
    post(prefix + "pause", initial, 403, 409, user=other)
    post(prefix + "pause", initial)
    paused = batch()
    case.assertEqual(paused["state"], "paused")
    post(prefix + "delete", {"revision": paused["revision"]}, 409)
    post(prefix + "pause", {"revision": paused["revision"]}, 409)
    post(prefix + "resume", initial, 409)
    # A provider may finish after a pause or cancellation. Neither response
    # should consume a slot in the resumed job or leak into the next batch.
    link.result(pending, result)
    post(prefix + "resume", {"revision": paused["revision"]})
    pending = claim()
    running = batch()
    case.assertEqual((running["state"], running["produced"]), ("running", 0))
    post(prefix + "cancel", {"revision": running["revision"]})
    link.result(pending, result)
    cancelled = batch()
    case.assertEqual(cancelled["state"], "cancelled")
    post(prefix + "delete", initial, 409)
    for action in ("resume", "approve-rest"):
        post(prefix + action, {"revision": cancelled["revision"]}, 409)
    post(prefix + "delete", {"revision": cancelled["revision"]}, 409, user=other)
    post(prefix + "delete", {"revision": cancelled["revision"]})
    case.assertFalse(get()["batches"])

    batch_id = post("", setup)["id"]
    prefix = "/batch/" + batch_id + "/"
    pending = claim()
    case.assertFalse(get()["cards"])
    link.result(pending, result)
    wait(lambda: batch()["state"] == "complete")
    archive = get()
    case.assertEqual(len(archive["cards"]), 6)
    case.assertTrue(all(c["batch"] == batch_id and c["state"] == "draft" for c in archive["cards"]))
    case.assertFalse(get(user=other)["cards"])
    for answer in SUBJECTS:
        case.assertNotIn(answer, json.dumps(archive))
    fresh = {"revision": batch()["revision"]}
    post(prefix + "approve-rest", fresh, 409)

    sample = archive["cards"][0]
    path = "/card/" + sample["id"]
    rev = {"revision": sample["revision"]}
    get(path, other, (403, 409))
    post(path + "/approve", rev, 403, 409, user=other)
    detail = get(path)
    case.assertIn(detail["card"]["answer"], SUBJECTS)
    fixed = dict(answer="Microscopio", forbidden=["lente", "cellula", "vetrino", "laboratorio", "oculare"])
    for invalid in (
        {**fixed, "answer": ""},
        {**fixed, "forbidden": ["lente"] * 5},
        {**fixed, "forbidden": fixed["forbidden"][:4]},
        {**fixed, "forbidden": fixed["forbidden"][:4] + [fixed["answer"]]},
    ):
        post(path + "/save", {**rev, "card": invalid}, 400)
    case.assertEqual(get(path)["revision"], sample["revision"])
    post(path + "/save", {**rev, "card": fixed})
    saved = get(path)
    case.assertEqual(saved["card"]["answer"], fixed["answer"])
    case.assertEqual(saved["card"]["forbidden"], fixed["forbidden"])
    case.assertGreater(saved["revision"], sample["revision"])
    post(path + "/approve", rev, 409)
    post(prefix + "approve-rest", {"revision": batch()["revision"]}, 409)
    post(path + "/approve", {"revision": saved["revision"]})
    post(path + "/approve", {"revision": saved["revision"]}, 409)
    case.assertEqual(batch()["approved"], 1)
    post(prefix + "approve-rest", fresh, 409)
    live = {"revision": batch()["revision"]}
    post(prefix + "approve-rest", live, 403, 409, user=other)

    def submit():
        return owner.request("POST", root + prefix + "approve-rest", live)

    replies = case.parallel(submit, submit)
    case.assertCountEqual([reply.status for reply in replies], [200, 409])
    case.assertEqual(batch()["approved"], 6)
    case.assertTrue(all(c["state"] == "approved" for c in get()["cards"]))
    case.assertFalse(get(user=other)["cards"])
    case.assertIsNone(link.poll())
    # A bad second group used to stop both large and small archives at six.
    # Start with six new subjects, approve one, then recover five and request only one.
    def word(index):
        return dict(game="words", answer=f"Soggetto {index}",
                    forbidden=["ritratto", "storia", "statua", "epoca", "museo"])

    def group(*cards):
        return dict(game="words", cards=cards)

    batch_id = post("", {**setup, "target": 24, "topic": "Personaggi storici", "difficulty": 0, "mix": [25,25,50]})["id"]
    prefix = "/batch/" + batch_id + "/"
    first = claim()
    case.assertEqual((first["words"]["count"], first["difficulty"]), (6, 1))
    link.result(first, group(*(word(i) for i in range(6))))
    pending = claim()
    case.assertEqual((batch()["produced"], pending["difficulty"]), (6, 2))
    case.assertTrue({word(i)["answer"] for i in range(6)} <= set(pending["words"]["exclude"]))
    sample = next(c for c in get()["cards"] if c["batch"] == batch_id)
    post("/card/" + sample["id"] + "/approve", {"revision": sample["revision"]})
    bad = dict(game="words", answer="Giulio Cesare", forbidden=["Roma", "Cesare", "Bruto", "marzo", "senato"])
    link.result(pending, group(word(6), word(7), bad, word(8), word(9), word(10)))
    single = claim()
    case.assertEqual((batch()["produced"], single["words"]["count"], single["difficulty"]), (11, 1, 2))
    case.assertNotIn("Giulio", json.dumps(get()))
    link.result(single, group(word(0), word(11), word(12)))
    pending = claim()
    case.assertEqual((batch()["produced"], pending["difficulty"]), (12, 3))

    def fail(job, **report):
        link.call("result", dict(id=job["id"], model=MODEL, card=None, reviewed=False,
            report=dict(model=MODEL, totalMs=50, generationMs=20, reviewMs=20, **report)))

    # Same error as a previous connector, duplicate-only reply, detailed new error.
    fail(pending, stage="validate", reason="invalid")
    link.result(claim(), group(word(11)))
    fail(claim(), stage="validate", reason="invalid", wordIssue=dict(position=3, rule="terms"))
    wait(lambda: batch()["state"] == "partial")
    paused = batch()
    case.assertEqual((paused["produced"], paused["approved"]), (12, 1))
    case.assertIn("Carta 3", paused["reason"])
    case.assertIn("cinque termini", paused["reason"])
    case.assertIsNone(link.poll())
    post(prefix + "resume", {"revision": paused["revision"]})
    link.result(claim(), group(*(word(i) for i in range(12, 18))))
    pending = claim()
    case.assertEqual(batch()["produced"], 18)
    # Quota failures pause immediately. A later resume must finish at exactly 24.
    fail(pending, stage="review", reason="quota", httpStatus=429)
    wait(lambda: batch()["state"] == "paused")
    case.assertIn("CHAT_REVIEW_QUOTA", batch()["reason"])
    post(prefix + "resume", {"revision": batch()["revision"]})
    link.result(claim(), group(*(word(i) for i in range(18, 24))))
    wait(lambda: batch()["state"] == "complete")
    saved = [c for c in get()["cards"] if c["batch"] == batch_id]
    case.assertEqual([c["ordinal"] for c in saved], list(range(1, 25)))
    case.assertEqual([c["difficulty"] for c in saved], [1]*6 + [2]*6 + [3]*12)
    case.assertEqual([c["id"] for c in saved if c["state"] == "approved"], [sample["id"]])
    case.assertFalse(get(user=other)["cards"])
    case.assertIsNone(link.poll())
    # A short mixed batch must not be sent as six easy words.
    batch_id = post("", {**setup, "target": 6, "difficulty": 0})["id"]
    for level,count in [(1,2), (2,3), (3,1)]:
        task = claim()
        case.assertEqual((task["difficulty"],task["words"]["count"]), (level,count))
        link.result(task,group(*(word(40+level*3+i) for i in range(count))))
    wait(lambda: batch()["state"]=="complete")
    case.assertEqual([c["difficulty"] for c in get()["cards"] if c["batch"]==batch_id], [1,1,2,2,2,3])
    print("OK: partial word batches, bounded retries, pause, resume, cancellation, ownership, word edits, stale and concurrent approvals.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--ca-file", required=True)
    parser.add_argument("--base-url", type=loopback_origin, default="https://localhost:8443")
    args = parser.parse_args()
    fixture = MoscoGameIntegration()
    fixture.base_url = args.base_url
    fixture.ca_file = args.ca_file
    exercise(fixture)
