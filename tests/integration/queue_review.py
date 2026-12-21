"""One explicit review after a mixed queue. Uses only the loopback connector."""
import argparse

from chatlink import Connector
from run import MoscoGameIntegration, loopback_origin
from words_prepare import wait


def exercise(case):
    owner, other = case.register(), case.register()
    link = Connector(case, owner)
    case.assertIsNone(link.poll())
    opts = dict(topic="Generale", audience="Famiglie", scope="private", difficulty=2)

    def start(kind, target):
        return case.expect(owner.request("POST", "/api/prepared/" + kind, dict(opts, target=target)))

    quiz = start("quiz", 3)
    draw = start("draw", 1)
    case.assertEqual(quiz["wave"], draw["wave"])
    path = "/api/queue/" + quiz["wave"] + "/review"

    def summary():
        return case.expect(owner.request("GET", path))

    def apply(data, mode, status=200, **extra):
        return case.expect(owner.request("POST", path, dict(mode=mode, revision=data["revision"], **extra)), status)

    for number, detail in enumerate(("Somma di due unità.", "Dato da verificare.", "Aggiungi una unità."), 1):
        job = wait(link.poll)
        case.assertEqual(job["game"], "quiz")
        link.result(job, dict(game="quiz", prompt=f"Quale numero segue il {number}?",
                              answer=str(number + 1), explanation=detail))
    last = wait(link.poll)
    case.assertEqual(last["game"], "draw")
    running = summary()
    case.assertFalse(running["ready"])
    case.assertEqual((running["requested"], running["generated"], running["automatic"]), (4, 3, 0))
    apply(running, "automatic", 409, batch=quiz["id"])
    apply(running, "selective", 409)
    link.result(last, dict(game="draw", answer="Mongolfiera", explanation="Disegna pallone e cesto."))
    wait(lambda: summary()["ready"])

    data = summary()
    case.assertEqual((data["drafts"], data["approved"], data["generated"]), (4, 0, 4))
    case.assertEqual((data["flagged"], data["automatic"], data["selective"]), (1, 4, 3))
    warning, = data["batches"][0]["flags"]
    case.assertEqual((warning["answer"], warning["blocked"]), ("3", False))
    case.assertTrue(warning["reasons"])
    case.expect(other.request("GET", path), 403)
    body = dict(mode="automatic", revision=data["revision"])
    case.expect(other.request("POST", path, body), 403)
    case.expect(owner.request("POST", path, body, mosco=False), 403)
    apply(data, "unexpected", 400)
    apply(data, "automatic", 409, batch="unrelated")
    apply(running, "automatic", 409)
    case.assertEqual(apply(data, "manual")["approved"], 0)
    case.assertEqual(summary()["drafts"], 4)

    # A saved change invalidates the preview, and survives every bulk choice.
    root = "/api/prepared/quiz"
    cards = case.expect(owner.request("GET", root + "?reveal=true"))["cards"]
    case.assertEqual([c["answer"] for c in cards], ["2", "3", "4"])
    card_path = root + "/card/" + cards[-1]["id"]
    saved = case.expect(owner.request("GET", card_path))
    case.expect(owner.request("POST", card_path + "/save", saved))
    apply(data, "automatic", 409)
    fresh = summary()
    case.assertEqual((fresh["drafts"], fresh["flagged"], fresh["automatic"], fresh["selective"]), (4, 2, 3, 2))
    case.assertEqual(apply(fresh, "selective", batch=quiz["id"])["approved"], 1)
    remaining = summary()
    case.assertEqual([b["approved"] for b in remaining["batches"]], [1, 0])

    # The next wave must stay separate, even if it finishes before confirmation.
    later = start("draw", 1)
    case.assertNotEqual(later["wave"], quiz["wave"])
    link.result(wait(link.poll), dict(game="draw", answer="Tenda", explanation="Disegna telo e picchetti."))
    draws = "/api/prepared/draw?reveal=true"
    wait(lambda: len(case.expect(owner.request("GET", draws))["cards"]) == 2)

    def confirm():
        return owner.request("POST", path, dict(mode="automatic", revision=remaining["revision"]))

    replies = case.parallel(confirm, confirm)
    case.assertCountEqual([r.status for r in replies], [200, 409])
    case.assertEqual(case.expect(next(r for r in replies if r.status == 200))["approved"], 2)
    result = summary()
    case.assertEqual((result["approved"], result["drafts"], result["automatic"]), (3, 1, 0))
    blocked, = result["batches"][0]["flags"]
    case.assertTrue(blocked["blocked"])
    case.assertEqual(blocked["id"], cards[-1]["id"])
    case.assertEqual({c["answer"]: c["state"] for c in case.expect(owner.request("GET", draws))["cards"]},
                     {"Mongolfiera": "approved", "Tenda": "draft"})
    case.assertIsNone(link.poll())
    # The direct action is independent of the legacy end-of-queue workflow.
    # It includes earlier waves, but never changes a manually edited card.
    ready = "/api/queue/ready"
    preview = case.expect(owner.request("GET", ready))
    case.assertEqual((preview["eligible"], preview["manual"], preview["shared"]), (1, 1, 0))
    case.assertNotIn("Tenda", str(preview))
    case.assertEqual(case.expect(owner.request("GET", ready + "?kind=quiz"))["eligible"], 0)
    case.assertEqual(case.expect(other.request("GET", ready))["eligible"], 0)
    case.expect(other.request("POST", ready, preview), 409)
    case.expect(owner.request("POST", ready, preview, mosco=False), 403)
    case.expect(owner.request("GET", ready + "?kind=people"), 400)
    case.expect(owner.request("GET", ready + "?kind=morph"), 400)
    case.expect(owner.request("POST", ready, {"through": {}, "revision": ""}), 400)
    case.expect(owner.request("POST", ready, dict(preview, revision="0" * 64)), 409)

    drawing = start("draw", 3)
    link.result(wait(link.poll), dict(game="draw", answer="Faro", explanation="Disegna una torre sulla costa."))
    scoped = ready + "?kind=draw"
    pending = wait(link.poll)
    before = case.expect(owner.request("GET", scoped))
    case.assertEqual((before["eligible"], before["manual"]), (2, 0))
    case.assertEqual(set(before["through"]), {drawing["id"], later["id"]})
    # Another card arrives after the counter rendered. The third is in flight.
    link.result(pending, dict(game="draw", answer="Telescopio", explanation="Disegna una lente e un treppiede."))
    pending = wait(link.poll)
    case.assertEqual(case.expect(owner.request("GET", scoped))["eligible"], 3)
    case.assertEqual(case.expect(owner.request("POST", scoped, before))["approved"], 2)
    case.expect(owner.request("POST", scoped, before), 409)
    link.result(pending, dict(game="draw", answer="Bicicletta", explanation="Disegna due ruote e un telaio."))
    wait(lambda: len(case.expect(owner.request("GET", draws))["cards"]) == 5)
    case.assertEqual({c["answer"]: c["state"] for c in case.expect(owner.request("GET", draws))["cards"]},
                     {"Mongolfiera":"approved", "Tenda":"approved", "Faro":"approved",
                      "Telescopio":"draft", "Bicicletta":"draft"})
    current = case.expect(owner.request("GET", ready))
    case.assertEqual((current["eligible"], current["manual"]), (2, 1))
    replies = case.parallel(*(lambda: owner.request("POST", ready, current) for _ in range(2)))
    case.assertCountEqual([r.status for r in replies], [200, 409])
    done = case.expect(owner.request("GET", ready))
    case.assertEqual((done["eligible"], done["manual"]), (0, 1))
    case.assertEqual(summary()["drafts"], 1)
    print("OK: one-click approval, live appends, mixed waves, protected drafts and stale previews.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--ca-file", required=True)
    parser.add_argument("--base-url", type=loopback_origin, default="https://localhost:8443")
    args = parser.parse_args()
    fixture = MoscoGameIntegration()
    fixture.base_url = args.base_url
    fixture.ca_file = args.ca_file
    exercise(fixture)
