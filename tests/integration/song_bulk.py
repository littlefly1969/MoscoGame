"""Only an explicit end-of-queue decision can approve a batch of songs."""
import argparse
import json

from chatlink import Connector
from run import MoscoGameIntegration, loopback_origin
from songbook import wait


TITLES = [
    "Vetri azzurri", "Spirale verde", "Ombre lontane", "Nebbia dorata", "Mare turchese",
    "Ritagli viola", "Nuvole arancioni", "Specchi neri", "Fiori rossi",
]


def exercise(case):
    owner = case.register()
    root = "/api/prepared/song"
    link = Connector(case, owner)
    case.assertIsNone(link.poll())
    titles = iter(TITLES)

    def post(path, body, status=200):
        return case.expect(owner.request("POST", root + path, body), status)

    def snapshot(batch_id):
        archive = case.expect(owner.request("GET", root))
        text = json.dumps(archive)
        for title in TITLES:
            case.assertNotIn(title, text)
        batch = next(b for b in archive["batches"] if b["id"] == batch_id)
        cards = sorted((c for c in archive["cards"] if c["batch"] == batch_id),
                       key=lambda c: c["ordinal"])
        case.assertEqual(batch["produced"], len(cards))
        case.assertEqual(batch["approved"], sum(c["state"] == "approved" for c in cards))
        for card in cards:
            case.assertEqual(card["amazonStatus"], "unavailable")
            case.assertNotIn("automatic", card)
        return batch, cards

    def deliver(job):
        link.result(job, dict(
            title=next(titles), artist="Lidia Fontana", genre="Pop", year=1995,
            difficulty=job["difficulty"],
            clues=["Un successo estivo", "Una melodia al pianoforte", "Pubblicata negli anni novanta",
                   "Un viaggio al tramonto", "Il video fu girato a Torino"],
            facts=["Incisa in una piccola sala di registrazione."],
        ))

    def prepare(target):
        result = post("", dict(target=target, topic="Pop", audience="Famiglie", scope="private",
                                 difficulty=2, genre="Pop", decade=1990))
        batch_id = result["id"]
        # Claiming the next request proves the preceding reply has committed.
        # Hold the last one until the owner has made the review decision.
        for n in range(target):
            job = wait(link.poll)
            case.assertEqual(job["game"], "songbook")
            if n == 0 and target == 6:
                case.assertEqual(job["songbook"]["decade"], 1990)
                link.result(job, dict(title="Segreta", artist="Artista", genre="Pop", year=1984, difficulty=2,
                                      clues=["Uno", "Due", "Tre", "Quattro", "Cinque"], facts=["Una curiosità"]), 400)
                job = wait(link.poll)
                batch, cards = snapshot(batch_id)
                case.assertIn("decennio", batch["reason"])
                case.assertNotIn("Segreta", batch["reason"])
                case.assertFalse(cards)
                case.assertEqual(job["songbook"]["decade"], 1990)
            if n < target - 1:
                deliver(job)
        batch, cards = snapshot(batch_id)
        case.assertEqual(batch["state"], "running")
        case.assertFalse(batch["approving"])
        case.assertEqual([c["state"] for c in cards], ["draft"] * (target - 1))
        return batch_id, cards, job, "/api/queue/" + result["wave"] + "/review"

    def approve(card):
        post("/card/" + card["id"] + "/approve", {"revision": card["revision"]})

    def decision(batch_id, action, revision, status=200):
        return post("/batch/" + batch_id + "/" + action, {"revision": revision}, status)

    def completed(batch_id):
        batch, cards = snapshot(batch_id)
        if batch["state"] == "complete":
            case.assertFalse(batch["approving"])
            return cards
        return None

    first, ready, last, path = prepare(6)
    for card in ready[:3]:
        approve(card)
    sampled, _ = snapshot(first)
    case.assertEqual(sampled["approved"], 3)
    decision(first, "approve-rest", sampled["revision"], 409)
    deliver(last)
    finished = wait(lambda: completed(first))
    case.assertEqual([c["state"] for c in finished], ["approved"] * 3 + ["draft"] * 3)
    labels = case.expect(owner.request("GET", root + "?reveal=true"))["cards"]
    case.assertEqual(labels[0]["answer"], TITLES[0] + " · Lidia Fontana")
    flagged = case.expect(owner.request("GET", path))
    case.assertEqual((flagged["automatic"], flagged["selective"], flagged["flagged"]), (3, 0, 3))
    result = case.expect(owner.request("POST", path, {"mode": "automatic", "revision": flagged["revision"]}))
    case.assertEqual(result["approved"], 3)
    case.assertEqual(snapshot(first)[0]["approved"], 6)

    # A subsequent batch is manual again. A verified track becomes eligible
    # for selective review, but withdrawals stay protected in both modes.
    second, ready, last, path = prepare(3)
    approve(ready[0])
    deliver(last)
    finished = wait(lambda: completed(second))
    case.assertEqual([c["state"] for c in finished], ["approved", "draft", "draft"])
    post("/card/" + finished[0]["id"] + "/withdraw", {"revision": finished[0]["revision"]})
    post("/card/" + finished[2]["id"] + "/confirm", {"revision": finished[2]["revision"]})
    data = case.expect(owner.request("GET", path))
    case.assertEqual((data["flagged"], data["automatic"], data["selective"]), (2, 2, 1))
    result = case.expect(owner.request("POST", path, {"mode": "selective", "revision": data["revision"]}))
    case.assertEqual(result["approved"], 1)
    archive = case.expect(owner.request("GET", root))
    final = {c["id"]: c for c in archive["cards"]}
    case.assertTrue(final[finished[0]["id"]]["protected"])
    case.assertEqual([final[c["id"]]["state"] for c in finished], ["draft", "draft", "approved"])
    case.assertEqual(final[finished[2]["id"]]["amazonStatus"], "manual")
    batch = next(b for b in archive["batches"] if b["id"] == second)
    decision(second, "approve-rest", batch["revision"])
    final = {c["id"]: c for c in case.expect(owner.request("GET", root))["cards"]}
    case.assertEqual([final[c["id"]]["state"] for c in finished], ["draft", "approved", "approved"])
    case.assertIsNone(link.poll())
    print("OK: song approvals, selective metadata checks and protected withdrawals.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--ca-file", required=True)
    parser.add_argument("--base-url", type=loopback_origin, default="https://localhost:8443")
    args = parser.parse_args()
    fixture = MoscoGameIntegration()
    fixture.base_url = args.base_url
    fixture.ca_file = args.ca_file
    exercise(fixture)
