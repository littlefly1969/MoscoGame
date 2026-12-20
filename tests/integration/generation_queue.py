"""One persistent owner FIFO, exercising all batch types via a loopback connector."""
import argparse

from chatlink import Connector, MODEL, QUIZ
from run import MoscoGameIntegration, loopback_origin
from words_prepare import wait


def exercise(case):
    owner, other = case.register(), case.register()
    link = Connector(case, owner)
    case.assertIsNone(link.poll())
    root = "/api/queue"

    def snapshot(user=owner):
        return case.expect(user.request("GET", root))

    def control(action):
        return case.expect(owner.request("POST", root + "/" + action, {}))

    def job(key):
        return next(b for b in snapshot()["batches"] if b["id"] == key)

    def update(key, action, code=200, user=owner, **fields):
        body = {"revision": job(key)["revision"], **fields}
        return case.expect(user.request("POST", f"{root}/{key}/{action}", body), code)

    def claim(game):
        request = wait(link.poll)
        case.assertEqual(request["game"], game)
        return request

    def fail(request, stage, reason, **fields):
        link.call("result", dict(id=request["id"], model=MODEL, card=None, reviewed=False,
            report=dict(model=MODEL, totalMs=50, generationMs=20, reviewMs=20,
                        stage=stage, reason=reason, **fields)))

    def create(path, **extra):
        options = dict(topic="Calcolo", scope="private", audience="Famiglie", difficulty=2,
                       instructions="", model=MODEL)
        return case.expect(owner.request("POST", "/api/" + path, {**options, **extra}))["id"]

    control("pause")
    first = create("prepared/quiz", target=2)
    second = create("prepared/quiz")
    sketch = create("sketches", target=1, style="A mano", color=True)
    people = create("people", target=1000, category="Arte", nationality="Italia", era="Attuale")
    song = create("prepared/song", target=1000)
    wave = job(first)["wave"]
    initial = snapshot()
    case.assertTrue(initial["paused"])
    case.assertEqual([b["kind"] for b in initial["batches"]], ["quiz", "quiz", "sketch", "people", "song"])
    case.assertTrue(all(b["editable"] and b["state"] == "queued" and b["wave"] == wave
                        and not b["ready"] for b in initial["batches"]))
    case.assertFalse(snapshot(other)["batches"])
    update(first, "pause", 409, other)
    case.assertIsNone(link.poll())
    case.assertEqual(job(second)["target"], 100)
    stale = job(second)["revision"]
    edit = {**job(second)["options"], "target": 1, "topic": "Secondo"}
    update(second, "edit", 400, options={**edit, "target": 1001})
    update(second, "edit", 403, options={**edit, "scope": "global"})
    update(second, "edit", options=edit)
    update(second, "delete", 409, revision=stale)
    duplicate = update(second, "duplicate")["id"]
    case.assertEqual(job(duplicate)["options"], job(second)["options"])
    update(duplicate, "delete")
    update(first, "up", 409)
    update(sketch, "up")
    case.assertEqual([b["id"] for b in snapshot()["batches"]], [first, sketch, second, people, song])
    update(people, "pause")
    update(song, "delete")

    control("resume")
    request = claim("quiz")
    update(first, "edit", 409, options=edit)
    update(first, "delete", 409)
    control("pause")
    case.assertFalse(job(first)["editable"])
    link.result(request, QUIZ)
    control("resume")
    request = claim("quiz")
    case.assertEqual(job(first)["produced"], 0)
    link.result(request, QUIZ)
    pending = claim("quiz")
    case.assertEqual(job(first)["produced"], 1)
    update(first, "cancel")
    link.result(pending, dict(game="quiz", prompt="Quanto fa uno più uno?", answer="Due",
                              explanation="Due unità in tutto."))
    # Invalid content stops only this batch. The next archive advances on its own.
    for _ in range(3):
        fail(claim("sketch"), "validate", "rejected")
    request = claim("quiz")
    case.assertEqual(request["topic"], "Secondo")
    case.assertEqual((job(first)["state"], job(first)["produced"]), ("cancelled", 1))
    case.assertEqual((job(sketch)["state"], job(sketch)["attempts"]), ("partial", 3))
    # A transport error or quota failure holds all future work, with a persistent
    # retry date. A manual resume never resumes an independently paused job.
    for reason, status in (("network", 503), ("quota", 429)):
        fail(request, "generate", reason, httpStatus=status)
        wait(lambda: snapshot()["paused"])
        held = snapshot()
        case.assertTrue(held["retryAt"])
        case.assertIn("CHAT_GENERATE_" + reason.upper(), held["reason"])
        case.assertEqual(job(people)["state"], "paused")
        case.assertIsNone(link.poll())
        control("resume")
        request = claim("quiz")
        case.assertEqual(request["topic"], "Secondo")
    link.result(request, dict(game="quiz", prompt="Quanto fa tre più tre?", answer="Sei",
                              explanation="Due gruppi di tre."))
    wait(lambda: job(second)["state"] == "complete")
    case.assertFalse(job(first)["ready"])
    case.assertEqual(job(people)["state"], "paused")
    update(people, "cancel")
    case.assertTrue(all(b["ready"] for b in snapshot()["batches"]))
    archive = case.expect(owner.request("GET", "/api/prepared/quiz"))
    case.assertCountEqual([c["batch"] for c in archive["cards"]], [first, second])
    case.assertTrue(all(c["state"] == "draft" for c in archive["cards"]))

    # Concurrent identical creates produce distinct jobs in a new queue wave.
    control("pause")
    a, b = case.parallel(lambda: create("prepared/quiz"), lambda: create("prepared/quiz"))
    case.assertNotEqual(a, b)
    case.assertEqual(job(a)["wave"], job(b)["wave"])
    case.assertNotEqual(job(a)["wave"], wave)
    control("cancel")
    case.assertTrue(all(job(key)["state"] == "cancelled" for key in (a, b, sketch)))
    update(sketch, "resume", 409)
    case.assertEqual(job(second)["state"], "complete")
    case.assertIsNone(link.poll())
    print("OK: mixed per-owner queue, edits, FIFO, late responses, isolated failures, holds and wave completion.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--ca-file", required=True)
    parser.add_argument("--base-url", type=loopback_origin, default="https://localhost:8443")
    args = parser.parse_args()
    fixture = MoscoGameIntegration()
    fixture.base_url = args.base_url
    fixture.ca_file = args.ca_file
    exercise(fixture)
