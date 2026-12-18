"""Loopback-only checks of preparation controls and optimistic approvals."""
import argparse
import json

from chatlink import Connector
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
    post("", {**setup, "target": 201}, 400)
    batch_id = post("", setup)["id"]
    prefix = "/batch/" + batch_id + "/"
    pending = claim()
    initial = {"revision": batch()["revision"]}
    post(prefix + "pause", initial, 403, 409, user=other)
    post(prefix + "pause", initial)
    paused = batch()
    case.assertEqual(paused["state"], "paused")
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
    for action in ("resume", "approve-rest"):
        post(prefix + action, {"revision": cancelled["revision"]}, 409)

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
    print("OK: pause, resume, cancellation, ownership, word edits, stale and concurrent approvals.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--ca-file", required=True)
    parser.add_argument("--base-url", type=loopback_origin, default="https://localhost:8443")
    args = parser.parse_args()
    fixture = MoscoGameIntegration()
    fixture.base_url = args.base_url
    fixture.ca_file = args.ca_file
    exercise(fixture)
