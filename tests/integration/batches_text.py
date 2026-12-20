"""Loopback-only checks for user-created text decks, without external AI calls."""
import argparse
import concurrent.futures
import json

from chatlink import Connector, MODEL
from run import MoscoGameIntegration, loopback_origin
from words_prepare import wait


SAMPLES = {
    "quiz": dict(prompt="Quanto fa due più due?", answer="Quattro", explanation="Due coppie.", variants=["4"]),
    "draw": dict(answer="Cappello", explanation="Disegna tesa e cupola."),
    "lips": dict(answer="Buona mattina"),
    "discover": dict(prompt="In cucina", answer="Aspetta che bolla"),
    "mime": dict(answer="Fare la pizza"),
    "guillotine": dict(answer="Bianco", items=["Neve", "Vino", "Bandiera", "Capelli", "Foglio"],
                       explanation="Un colore condiviso."),
    "person": dict(answer="Marie Curie", items=["Nacqui a Varsavia", "Studiai a Parigi",
                   "Studiai la radioattività", "Contribuii a isolare il radio", "Ricevetti due Nobel"],
                   explanation="Nobel 1903 e 1911."),
    "order": dict(prompt="Ordina per distanza crescente dal Sole.", items=["Mercurio", "Venere", "Terra", "Marte"],
                  answer="Mercurio → Venere → Terra → Marte", explanation="I primi quattro pianeti."),
}


def exercise(case):
    owner, other = case.register(), case.register()
    link = Connector(case, owner)
    case.assertIsNone(link.poll())
    opts = dict(target=1, topic="Serata", audience="Famiglie", scope="private", difficulty=2, model=MODEL,
                deck="  In compagnia  ", category="Cultura", subcategory="Scienza", age="12+", language="Italiano",
                instructions="Usa un lessico semplice.")

    def get(path="", user=owner, *statuses):
        return case.expect(user.request("GET", root + path), *statuses)

    def post(path, body, *statuses):
        return case.expect(owner.request("POST", root + path, body), *statuses)

    root = "/api/prepared/morph"
    post("", opts, 400)
    root = "/api/prepared/quiz"
    post("", {**opts, "deck": "Prova\nmazzo"}, 400)
    post("", {**opts, "model": "not/valid"}, 400)
    post("", {**opts, "genre": "Pop"}, 400)
    post("", {**opts, "instructions": "a" * 1200}, 400)

    for kind, body in SAMPLES.items():
        root = "/api/prepared/" + kind
        if kind == "person":
            # A second text-only generator would create unlinked subjects.
            post("", opts, 400)
            case.assertFalse(get()["batches"])
            case.expect(owner.request("POST", "/api/decks/person/import",
                                      dict(deck="Solo indizi", cards=[dict(game=kind, **body)])))
            text, = case.expect(owner.request("GET", "/api/decks/person"))["cards"]
            case.assertEqual(text["origin"], "import")
            case.assertFalse(case.expect(owner.request("GET", "/api/decks/morph"))["cards"])
            continue
        post("", opts)
        job = wait(link.poll)
        case.assertEqual(job["game"], kind)
        case.assertEqual(job["model"], MODEL)
        for word in ("Cultura", "Scienza", "12+", "Italiano", "lessico semplice"):
            case.assertIn(word, job["instructions"])
        link.result(job, dict(game=kind, **body))
        wait(lambda: get()["batches"][0]["state"] == "complete")
        summary = get()
        case.assertNotIn(body["answer"], json.dumps(summary, ensure_ascii=False))
        case.assertFalse(get("", other)["cards"])
        card, = summary["cards"]
        case.assertEqual((card["state"], card["deck"]), ("draft", "In compagnia"))
        path = "/card/" + card["id"]
        get(path, other, 403, 409)
        detail = get(path)
        case.assertEqual(detail["card"]["game"], kind)
        case.assertEqual(detail["card"]["answer"], body["answer"])
        edit = dict(revision=detail["revision"], card=detail["card"])
        post(path + "/save", {**edit, "card": dict(game="words", answer="Mela")}, 400)
        post(path + "/approve", edit)
        post(path + "/approve", edit, 409)
        approved, = get()["cards"]
        case.assertEqual(approved["state"], "approved")
        if kind != "quiz":
            continue
        lot = get()["batches"][0]
        post("/batch/" + lot["id"] + "/delete", dict(revision=lot["revision"]), 409)
        # A duplicate proposal must not destroy or withdraw an approved card.
        with concurrent.futures.ThreadPoolExecutor(max_workers=1) as pool:
            for replacement, status in [(body, 409), (dict(prompt="Quanto fa otto meno quattro?",
                                                          answer="Quattro", explanation="8 meno 4 fa 4."), 200)]:
                pending = pool.submit(post, path + "/regenerate", dict(revision=approved["revision"]), status)
                job = link.claim(pending, "quiz")
                case.assertIn(body["prompt"], job["instructions"])
                link.result(job, dict(game="quiz", **replacement))
                pending.result()
                case.assertEqual(get(path)["card"]["prompt"], replacement["prompt"])
        draft, = get()["cards"]
        case.assertEqual((draft["state"], draft["protected"]), ("draft", True))
        post(path + "/delete", dict(revision=draft["revision"]))
        case.assertFalse(get()["cards"])
    # Reproduce a stopped quiz batch with three good drafts. Two invalid
    # responses, then progress, must reset the consecutive-failure counter.
    root = "/api/prepared/quiz"
    batch_id = post("", {**opts, "target": 200, "difficulty": 0, "mix": [1,0,99]})["id"]
    prefix = "/batch/" + batch_id + "/"

    def failure(reason):
        job = wait(link.poll)
        link.call("result", dict(id=job["id"], model=MODEL, card=None, reviewed=False,
            report=dict(model=MODEL, totalMs=50, generationMs=20, reviewMs=20,
                        stage="validate", reason=reason)))
        return job["difficulty"]

    def good(number):
        job = wait(link.poll)
        link.result(job, dict(game="quiz", prompt=f"Quale numero segue il {number}?", answer=str(number+1),
                              explanation="Si aggiunge uno.", variants=["Caffè", "CAFFE"]))
        return job["difficulty"]

    case.assertEqual([good(10),good(20)],[1,1])
    case.assertEqual([failure("rejected"), failure("format"), good(30)], [3, 3, 3])
    case.assertEqual([failure("json"), failure("invalid")], [3, 3])
    link.result(wait(link.poll), dict(game="quiz", prompt="Test?", answer="Segreta"), 400)
    wait(lambda: get()["batches"][0]["state"] == "partial")
    summary = get()
    batch = summary["batches"][0]
    case.assertEqual((batch["produced"], len(summary["cards"])), (3, 3))
    case.assertIn("spiegazione", batch["reason"])
    case.assertNotIn("Segreta", json.dumps(summary))
    case.assertEqual(get("/card/" + summary["cards"][0]["id"])["card"]["variants"], ["Caffè"])
    case.assertIsNone(link.poll())
    post(prefix + "cancel", dict(revision=batch["revision"]))
    current = get()["batches"][0]
    post(prefix + "delete", dict(revision=batch["revision"]), 409)
    post(prefix + "delete", dict(revision=current["revision"]))
    case.assertFalse(get()["cards"])
    case.assertFalse(any(b["id"] == batch_id for b in get()["batches"]))
    print("OK: seven text generators, clue-only imports, partial progress, bounded retries, protected and stopped batches.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--ca-file", required=True)
    parser.add_argument("--base-url", type=loopback_origin, default="https://localhost:8443")
    args = parser.parse_args()
    fixture = MoscoGameIntegration()
    fixture.base_url = args.base_url
    fixture.ca_file = args.ca_file
    exercise(fixture)
