"""Direct batches with a simulated PC. No provider credentials or real requests."""
import argparse
import time
from collections import Counter

from chatlink import Connector, MODEL
from run import MoscoGameIntegration, loopback_origin
from words_prepare import wait, SUBJECTS
from batches_text import SAMPLES


def exercise(case):
    owner = case.register()
    link = Connector(case, owner)
    opts = dict(topic="", audience="Famiglie italiane", scope="private", difficulty=0,
                mix=[40, 45, 15], model=MODEL, country="Italia")

    def poll():
        time.sleep(.2)
        return link.call("poll?editorial=true&individual=true", dict(protocol=2, model=MODEL)).get("job")

    def get(path):
        return case.expect(owner.request("GET", path))

    def submit(kind, **options):
        return case.expect(owner.request("POST", "/api/prepared/"+kind, {**opts, **options}))["id"]

    def batch():
        return next(b for b in get("/api/queue")["batches"] if b["id"] == current)

    def send(job, cards, ratings, corrected=0, reasons=None):
        reasons = reasons or {}
        link.call("result", dict(id=job["id"], model=MODEL, reviewed=True, card=dict(cards=cards, ratings=ratings),
            report=dict(stage="done", reason="ok", model=MODEL, generationMs=20, reviewMs=10, totalMs=35,
                        responseModel="test-model-v1", effort="high", counts=dict(
                            proposed=len(cards)+sum(reasons.values()), corrected=corrected, reasons=reasons))))

    case.assertIsNone(poll())
    current = submit("guillotine", target=100)
    seen = set()
    for i in range(9):
        job = wait(poll)
        step = job["editorial"]
        case.assertTrue(step["direct"])
        case.assertEqual((step["planCount"], step["topics"]), (0, []))
        case.assertTrue(seen.issubset(set(step["memory"])))
        case.assertEqual(step["count"], min(12, 100-len(seen)))
        levels = [level for level, count in enumerate(step["targets"], 1) for _ in range(count)]
        case.assertEqual(len(levels), step["count"])
        if i == 0:
            case.assertEqual(set(levels), {1, 2, 3})
            case.assertEqual(step["targets"], [3, 3, 6])
        if i == 3:
            levels.pop(2)  # 47 saved. Preserve the other eleven, including a correction.
        if i == 4:
            stats = batch()["stats"]
            case.assertEqual((stats["saved"], stats["corrected"], stats["reasons"]), (47, 1, {"rating": 1}))
        cards = [dict(game="guillotine", **{**SAMPLES["guillotine"], "answer": f"Soluzione{len(seen)+j}"})
                 for j in range(len(levels))]
        seen.update(c["answer"] for c in cards)
        send(job, cards, levels[::-1], 1 if i == 3 else 0, {"rating": 1} if i == 3 else {})
    wait(lambda: batch()["state"] == "complete")
    stats = batch()["stats"]
    case.assertEqual((stats["groups"], stats["proposed"], stats["saved"], stats["corrected"]), (9, 101, 100, 1))
    case.assertEqual((stats["responseModel"], stats["effort"]), ("test-model-v1", "high"))
    case.assertIn("valutazione", stats["lastRejection"])
    archive = get("/api/prepared/guillotine?reveal=true")
    case.assertEqual(Counter(c["difficulty"] for c in archive["cards"]), {1:40, 2:45, 3:15})

    current = submit("words", target=6)
    job = wait(poll)
    case.assertEqual(job["words"]["count"], 6)
    cards = [dict(game="words", answer=name, forbidden=terms) for name, terms in SUBJECTS.items()]
    send(job, cards, [3, 1, 1, 2, 2, 2])
    wait(lambda: batch()["state"] == "complete")
    case.assertEqual([c["difficulty"] for c in sorted(get("/api/prepared/words?reveal=true")["cards"],
                                                     key=lambda c: c["ordinal"])], [3, 1, 1, 2, 2, 2])
    current = submit("quiz", target=2, difficulty=3)
    job = wait(poll)
    case.assertIsNone(job["editorial"].get("targets"))
    good = dict(game="quiz", **SAMPLES["quiz"])
    bad = dict(good, prompt="Diversa?", answer="Due")
    send(job, [bad, good], [1, 3])
    job = wait(poll)
    case.assertEqual(job["editorial"]["count"], 1)
    send(job, [bad], [3])
    wait(lambda: batch()["state"] == "complete")
    case.assertEqual([c["difficulty"] for c in get("/api/prepared/quiz?reveal=true")["cards"]], [3, 3])
    # Specialised formats retain the independent reviewer level, even when
    # returned in reverse order. No image, music or provider access is needed.
    current = submit("song", target=2, mix=[50, 0, 50], decade=1990)
    for level, title in [(3,"Vetri azzurri"), (1,"Spirale verde")]:
        job = wait(poll)
        case.assertEqual(job["game"], "songbook")
        case.assertEqual(job["difficulty"], level)
        case.assertTrue(job["editorial"]["direct"])
        link.result(job, dict(title=title, artist="Lidia Fontana", genre="Pop", year=1995, difficulty=level,
            clues=["Un successo estivo", "Una melodia al pianoforte", "Pubblicata negli anni novanta",
                   "Un viaggio al tramonto", "Il video fu girato a Torino"],
            facts=["Incisa in una piccola sala di registrazione."]))
    wait(lambda: batch()["state"] == "complete")
    case.assertEqual(sorted(c["difficulty"] for c in get("/api/prepared/song")["cards"]), [1,3])

    current = case.expect(owner.request("POST", "/api/sketches", dict(opts, target=2, mix=[50,0,50],
        topic="Natura", style="A mano", instructions="Usa pochi colori", color=True, blindReview=True)))["id"]
    # A good easy sketch can fill the easy slot. Further easy drawings
    # cannot be promoted. Even after three misses the hard slot is open.
    missed = set()
    for level, answer in [(1,"Casa"), (1,"Pero"), (2,"Melo"), (1,"Rosa"), (3,"Quercia")]:
        job = wait(poll)
        case.assertEqual(job["game"], "sketch")
        case.assertTrue(job["editorial"]["direct"])
        case.assertEqual((job["difficulty"], job["editorial"]["targets"]), (3,[0,0,1]))
        case.assertEqual(job["editorial"]["attempt"], len(missed))
        case.assertTrue(missed.issubset(job["editorial"]["memory"]))
        if answer not in ("Casa", "Quercia"):
            missed.add(answer)
        ink = [[0,7,130,245,200,45,450,50,550,241],[0,6,550,241,130,245],
               [1,6,318,235,65,41,0],[2,5,392,248,354,375]]
        link.result(job, dict(rating=level, card=dict(game="sketch", answer=answer,
            variants=[], ink=ink, review="Indizi graduali.")))
    wait(lambda: batch()["state"] == "complete")
    stats = batch()["stats"]
    case.assertEqual((stats["saved"], stats["reasons"]), (2, {"full": 3}))
    case.assertEqual({c["answer"]: c["difficulty"] for c in get("/api/sketches")["cards"]},
                     {"Casa": 1, "Quercia": 3})

    # A fixed-level mismatch is rejected by the PC. Only a count reaches
    # the API. The retry budget is finite and an explicit resume still works.
    current = case.expect(owner.request("POST", "/api/sketches", dict(opts, target=1, difficulty=3,
        topic="Natura", style="A mano", instructions="", color=True, blindReview=True)))["id"]
    for attempt in range(5):
        job = wait(poll)
        case.assertEqual(job["editorial"]["attempt"], attempt)
        case.assertIsNone(job["editorial"].get("targets"))
        link.call("result", dict(id=job["id"], model=MODEL, card=None, reviewed=False,
            report=dict(model=MODEL, stage="validate", reason="rejected", totalMs=5,
                        counts=dict(proposed=1, corrected=0, reasons=dict(level=1)))))
    wait(lambda: batch()["state"] == "partial")
    case.assertEqual((batch()["produced"], batch()["stats"]["reasons"]), (0, {"level": 5}))
    case.assertIn("livello", batch()["reason"])
    case.expect(owner.request("POST", "/api/sketches/batch/"+current+"/resume", {}))
    job = wait(poll)
    case.assertEqual(job["difficulty"], 3)
    link.result(job, dict(game="sketch", answer="Girasole", variants=[], ink=ink, review="Indizi graduali."))
    wait(lambda: batch()["state"] == "complete")
    case.assertEqual(batch()["stats"]["saved"], 1)

    current = case.expect(owner.request("POST", "/api/people", dict(opts, target=3, mix=[34,33,33],
        topic="Teatro", category="Teatro", nationality="Italia", era="Anni 90", instructions="Scegli un attore")))["id"]
    job = wait(poll)
    case.assertEqual(job["editorial"]["targets"], [1,1,1])
    link.result(job, dict(people=[dict(name=name, aliases=[], category="Teatro", nationality="Italia",
        era="Anni 90", profession="Attore", difficulty=level, biography="Attore di teatro", birthYear=1961,
        works=[], facts=["Ha diretto uno spettacolo."], clues=["Uno","Due","Tre","Quattro","Cinque"])
        for level,name in [(5,"Marco Verdi"),(3,"Fausto Rosa"),(1,"Mario Blu")]]))
    wait(lambda: (batch().get("stats") or {}).get("saved")==3)
    print("OK: 100 direct cards in nine groups, memory, individual decisions, mixed words and strict quiz.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--ca-file", required=True)
    parser.add_argument("--base-url", type=loopback_origin, default="https://localhost:8443")
    args = parser.parse_args()
    fixture = MoscoGameIntegration()
    fixture.ca_file, fixture.base_url = args.ca_file, args.base_url
    exercise(fixture)
