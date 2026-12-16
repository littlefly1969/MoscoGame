"""Loopback-only tests of the per-owner connector. No real OpenAI requests."""
import argparse
import concurrent.futures
import json
import time

from run import MoscoGameIntegration, loopback_origin


MODEL = "test-model"
PROFILE = {
    "topic": "Calcolo", "difficulty": 1, "audience": "Famiglie con ragazzi di dodici anni",
    "adultsOnly": False, "explicitContent": False, "fallback": False,
}
GUIDANCE = "Usa solo numeri interi.\nProponi un esercizio su due operazioni."
QUIZ = {"game": "quiz", "prompt": "Quanto fa due più tre?", "answer": "cinque",
        "explanation": "Due più tre fa cinque."}


class Connector:
    """Emulate the authenticated protocol, without sharing the organizer's cookies."""

    def __init__(self, case, owner):
        self.case = case
        self.browser = case.browser()
        token = case.expect(owner.request("POST", "/api/chat/link", {}))["token"]
        self.headers = {"Authorization": "Bearer " + token}

    def call(self, path, body, code=200):
        return self.case.expect(self.browser.request("POST", "/api/chat/" + path,
                                                    body, headers=self.headers), code)

    def poll(self, code=200, **extra):
        return self.call("poll", {"protocol": 2, "model": MODEL, **extra}, code).get("job")

    def claim(self, future, game):
        for _ in range(120):
            job = self.poll()
            if job:
                self.case.assertEqual(job["game"], game)
                self.case.assertTrue(job["id"])
                return job
            if future.done():
                response = future.result()  # Propagate failures without exposing a response body.
                raise AssertionError(f"Generation ended before claim: {game}, HTTP {response.status}")
            time.sleep(.025)
        raise AssertionError("Missing card request")

    def result(self, job, card, code=200, reviewed=True):
        return self.call("result", {"id": job["id"], "card": card, "model": MODEL, "reviewed": reviewed}, code)


def run(case):
    expect = case.expect
    owner, other = case.register(), case.register()
    worker = case.browser()
    payload = {"game": "quiz", "provider": "chatgpt", "topic": "Calcolo", "difficulty": 1}

    def generate(**extra):
        return owner.request("POST", "/api/generate", {**payload, **extra})

    def settings(user):
        return expect(user.request("GET", "/api/chat/settings"))

    def check_job(job, profile):
        for key in ("topic", "difficulty", "audience", "adultsOnly", "explicitContent"):
            case.assertEqual(job[key], profile[key])
        case.assertEqual(job["instructions"], GUIDANCE)
        case.assertEqual(job.get("choices") or [], [])

    expect(worker.request("POST", "/api/chat/link", {}), 401)
    expect(worker.request("GET", "/api/chat/settings"), 401)
    expect(worker.request("POST", "/api/chat/test", {}), 401)
    expect(owner.request("POST", "/api/chat/test", {}), 403)
    expect(generate(provider="api"), 400)
    expect(generate(), 403)
    # A server ticket only starts one owner's browser flow. It cannot poll jobs,
    # fetch cards, act as a login, or switch another user's resource.
    from urllib.parse import urlparse, parse_qs

    def issue(actor, code=200):
        return expect(actor.request("POST", "/api/chat/server/link", {}), code)

    def start(ticket, code=200):
        return expect(worker.request("POST", "/api/chat/server/start", {"port": 34567},
                                     headers={"Authorization": "Bearer " + ticket}), code)

    expect(worker.request("GET", "/chatgpt-pair.py"), 401)
    issue(worker, 401)
    first = issue(owner)["token"]
    second = issue(other)["token"]
    case.assertNotEqual(first, second)
    state = expect(owner.request("GET", "/api/chat"))
    case.assertTrue(state["serverAvailable"] and state["pending"] and state["server"])
    case.assertFalse(state["online"])
    case.assertNotIn(first, json.dumps(state))
    expect(owner.request("POST", "/api/chat/link", {}), 409)
    expect(worker.request("GET", "/api/chat/owner", headers={"Authorization": "Bearer " + first}), 401)
    replacement_token = issue(owner)["token"]
    start(first, 401)
    auth = start(replacement_token)
    case.assertEqual(auth["name"], owner.identity["name"])
    url = urlparse(auth["url"])
    params = parse_qs(url.query)
    case.assertEqual(url.hostname, "auth.openai.com")
    case.assertEqual(params["redirect_uri"], ["http://127.0.0.1:34567/auth/callback"])
    case.assertEqual(params["code_challenge_method"], ["S256"])
    case.assertNotIn("code_verifier", params)
    start(replacement_token, 401)
    # A bad callback must be rejected before provider access and expose only a fixed label.
    failed = worker.request("POST", "/api/chat/server/finish",
                            {"state": "wrong-state", "code": "private-code", "clientId": "client"},
                            headers={"Authorization": "Bearer " + replacement_token})
    case.assertEqual(expect(failed, 503), {"error": "CHAT_CALLBACK_FAILED"})
    start(replacement_token, 401)
    expect(owner.request("POST", "/api/chat/revoke", {}))
    start(replacement_token, 401)
    case.assertEqual(start(second)["name"], other.identity["name"])
    expect(other.request("POST", "/api/chat/revoke", {}))
    print("OK: private worker, single-use tickets, owner binding, no cross-over to local mode.")

    connector, foreign = Connector(case, owner), Connector(case, other)
    expect(generate(), 503)
    expect(owner.request("POST", "/api/chat/poll", {}), 401)
    case.assertEqual(expect(worker.request("GET", "/api/chat/owner", headers=connector.headers))["name"],
                     owner.identity["name"])
    case.assertIsNone(connector.poll())
    status = expect(owner.request("GET", "/api/chat"))
    case.assertTrue(status["linked"] and status["online"] and status["compatible"])
    case.assertEqual(status["model"], MODEL)
    case.assertNotIn(connector.headers["Authorization"][7:], json.dumps(status))
    other_status = expect(other.request("GET", "/api/chat"))
    case.assertTrue(other_status["linked"])
    case.assertFalse(other_status["online"])
    expect(worker.request("GET", "/api/cards", headers=connector.headers), 401)
    expect(worker.request("GET", "/api/chat/settings", headers=connector.headers), 401)

    # Per-organizer settings and explicit content opt-in, independent from room overrides.
    original = settings(owner)
    for game in ("quiz", "draw", "lips", "discover", "morph", "words", "music", "guillotine", "zoom", "mime", "person", "order"):
        case.assertTrue(original["defaults"][game].strip())
    config = {"instructions": {**original["instructions"], "quiz": GUIDANCE}, "profile": PROFILE}
    for invalid in ({"difficulty": 4}, {"explicitContent": True}, {"topic": "x" * 301}, {"audience": "y" * 101}):
        expect(owner.request("POST", "/api/chat/settings", {**config, "profile": {**PROFILE, **invalid}}), 400)
    expect(owner.request("POST", "/api/chat/settings", config))
    case.assertEqual(settings(owner)["instructions"]["quiz"], GUIDANCE)
    case.assertEqual(settings(owner)["profile"], PROFILE)
    case.assertNotEqual(settings(other)["instructions"]["quiz"], GUIDANCE)

    # Synthetic test shares the real connector without persisting or returning its card.
    with concurrent.futures.ThreadPoolExecutor(max_workers=1) as pool:
        tester = case.register()
        probe_link = Connector(case, tester)
        case.assertIsNone(probe_link.poll())
        report = {"model": MODEL, "stage": "done", "reason": "ok",
                  "generationMs": 37, "reviewMs": 14, "totalMs": 60}
        future = pool.submit(tester.request, "POST", "/api/chat/test", {})
        probe = probe_link.claim(future, "quiz")
        case.assertEqual(probe["topic"], "Calcolo elementare")
        case.assertNotIn(GUIDANCE, probe["instructions"])
        case.assertIsNone(foreign.poll())
        probe_link.call("result", {"id": probe["id"], "card": QUIZ, "model": MODEL,
                                  "reviewed": True, "report": report})
        result = expect(future.result())
        case.assertEqual(result["source"], "chatgpt")
        case.assertEqual(result["report"]["generationMs"], 37)
        case.assertNotIn("cinque", json.dumps(result))
        case.assertEqual(expect(tester.request("GET", "/api/cards")), [])
        failed = {**report, "stage": "review", "reason": "http",
                  "httpStatus": 400, "providerCode": "unsupported_model"}
        for code in ("unsupported_model", "private-untrusted-text"):
            future = pool.submit(tester.request, "POST", "/api/chat/test", {})
            probe = probe_link.claim(future, "quiz")
            probe_link.call("result", {"id": probe["id"], "card": None, "model": MODEL,
                                      "report": {**failed, "providerCode": code}})
            result = expect(future.result(), 503)
            case.assertNotIn("private-untrusted-text", json.dumps(result))
            if code == "unsupported_model":
                case.assertEqual(result["report"]["httpStatus"], 400)
                case.assertIn("CHAT_REVIEW_HTTP", result["error"])
            else:
                case.assertNotIn("report", result)
        future = pool.submit(generate, profile=PROFILE)
        job = connector.claim(future, "quiz")
        check_job(job, PROFILE)
        case.assertIsNone(foreign.poll())
        case.assertIsNone(connector.poll())
        case.assertIsNone(connector.poll(id=job["id"]))
        connector.poll(409, id="stale")
        expect(generate(profile=PROFILE), 409)
        foreign.result(job, QUIZ, 409)
        connector.result(job, QUIZ)
        preview = expect(future.result())
        case.assertEqual(preview["answer"], QUIZ["answer"])
        case.assertEqual(preview["generationResult"]["source"], "chatgpt")
        case.assertEqual(preview["generationResult"]["model"], MODEL)
        connector.result(job, QUIZ, 409)

        # A wrong game or a skipped review may never be used as a valid card.
        for card, reviewed in (({"game": "draw", "answer": "Casa", "explanation": "Un edificio."}, True),
                               (QUIZ, False)):
            future = pool.submit(generate, profile=PROFILE)
            connector.result(connector.claim(future, "quiz"), card, 400, reviewed=reviewed)
            expect(future.result(), 503)

        # A failed review can trigger the approved catalog, never the draft.
        future = pool.submit(generate, profile={**PROFILE, "fallback": True})
        failed_job = connector.claim(future, "quiz")
        connector.call("result", {"id": failed_job["id"], "card": None, "model": MODEL, "report": failed})
        recovered = expect(future.result())
        case.assertEqual(recovered["generationResult"]["source"], "fallback")
        case.assertTrue(recovered["answer"])
        case.assertEqual(recovered["generationResult"]["report"]["stage"], "review")
        case.assertIn("unsupported_model", recovered["generationResult"]["message"])
        connector.result(failed_job, QUIZ, 409)

        # The connector supplies a recipe only. The server produces and validates the images.
        future = pool.submit(generate, game="morph", profile=PROFILE)
        connector.result(connector.claim(future, "morph"), {
            "game": "morph", "answer": "Fiore", "variants": ["Margherita"],
            "shapes": [[1, 4, 160, 181, 9, 98, 0], [0, 4, 184, 182, 55, 18, -30],
                       [0, 3, 160, 64, 44, 55, 0], [0, 3, 125, 94, 55, 45, 0],
                       [0, 3, 195, 94, 55, 45, 0], [0, 3, 160, 126, 44, 55, 0],
                       [0, 1, 160, 95, 40, 40, 0]],
        })
        morph = expect(future.result())
        case.assertEqual(morph["game"], "morph")
        case.assertGreaterEqual(len(set(morph["frames"])), 3)
        case.assertTrue(all(frame.startswith("data:image/png;base64,") for frame in morph["frames"]))

        party_cards = {
            "guillotine": {"game": "guillotine", "answer": "Bianco",
                            "items": ["Neve", "Vino", "Bandiera", "Capelli", "Foglio"],
                            "explanation": "Neve bianca, vino bianco, bandiera bianca, capelli bianchi, foglio bianco."},
            "mime": {"game": "mime", "answer": "Fare la pizza", "explanation": "Mimare senza parole."},
            "person": {"game": "person", "answer": "Marie Curie", "variants": ["Curie"],
                       "items": ["Nacqui a Varsavia", "Studiai a Parigi", "Studiai la radioattività",
                                 "Contribuii a isolare il radio", "Ricevetti due Nobel"],
                       "explanation": "Nobel 1903 e 1911."},
            "order": {"game": "order", "prompt": "Ordina per numero di lati crescente.",
                      "items": ["Triangolo", "Quadrilatero", "Pentagono", "Esagono"],
                      "answer": "Triangolo → Quadrilatero → Pentagono → Esagono", "explanation": "3, 4, 5, 6."},
            "zoom": {"game": "zoom", "answer": "Fiore", "variants": ["Margherita"],
                     "shapes": [[1, 4, 160, 181, 9, 98, 0], [0, 4, 184, 182, 55, 18, -30],
                                [0, 3, 160, 64, 44, 55, 0], [0, 3, 125, 94, 55, 45, 0],
                                [0, 3, 195, 94, 55, 45, 0], [0, 3, 160, 126, 44, 55, 0],
                                [0, 1, 160, 95, 40, 40, 0]]}
        }
        # Separate account to exercise all new card types within the production
        # limit of 12 preview requests/minute. Never relax the real rate limiter.
        party_owner = case.register()
        party_connector = Connector(case, party_owner)
        case.assertIsNone(party_connector.poll())
        def generate_party(**extra):
            return party_owner.request("POST", "/api/generate", {**payload, **extra})
        for game, card in party_cards.items():
            future = pool.submit(generate_party, game=game, profile=PROFILE)
            party_connector.result(party_connector.claim(future, game), card)
            preview = expect(future.result())
            case.assertEqual(preview["game"], game)
            case.assertEqual(preview["answer"], card["answer"])
            case.assertEqual(preview["generationResult"]["source"], "chatgpt")
            if game == "zoom":
                case.assertGreaterEqual(len(set(preview["frames"])), 3)
            future = pool.submit(generate_party, game=game, profile={**PROFILE, "fallback": True})
            party_connector.result(party_connector.claim(future, game), None, reviewed=False)
            backup = expect(future.result())
            case.assertEqual(backup["game"], game)
            case.assertEqual(backup["generationResult"]["source"], "fallback")
        expect(party_owner.request("POST", "/api/chat/revoke", {}))
        # Ten valid calls plus two invalid requests exhaust the fixed window.
        expect(generate_party(game="invalid"), 400)
        expect(generate_party(game="invalid"), 400)
        expect(generate_party(game="invalid"), 429)

        room, _ = case.teams(owner, [[owner], [other]])
        tv = case.pair_tv(owner, room)
        expect(tv.request("GET", "/api/chat/settings"), 403)
        case.assertEqual(room["generationProfile"], PROFILE)
        overrides = {**PROFILE, "topic": "Cifre romane", "difficulty": 3, "audience": "Generazione X",
                     "adultsOnly": True, "explicitContent": True}
        start = case.payload(room, "start", generate=True, provider="chatgpt", game="quiz", profile=overrides)
        expect(case.move_request(other, room["id"], start), 403)
        case.assertIsNone(connector.poll())
        future = pool.submit(case.move_request, owner, room["id"], start)
        job = connector.claim(future, "quiz")
        check_job(job, overrides)
        connector.result(job, QUIZ)
        playing = expect(future.result())
        case.assertEqual(playing["phase"], "playing")
        case.assertEqual(playing["card"]["prompt"], QUIZ["prompt"])
        case.assertEqual(playing["generationResult"]["source"], "chatgpt")
        case.assertEqual(case.room_view(owner, room["id"])["generationProfile"], overrides)
        case.assertEqual(settings(owner)["profile"], PROFILE)
        duplicate = expect(case.move_request(owner, room["id"], start))
        case.assertEqual(duplicate["revision"], playing["revision"])
        case.assertIsNone(connector.poll())
        for viewer in (other, tv):
            view = case.room_view(viewer, room["id"])
            case.assertNotIn("generationResult", view)
            case.assertNotIn("generationProfile", view)
            serialized = json.dumps(view, ensure_ascii=False)
            for secret in (MODEL, overrides["topic"], overrides["audience"], "Usa solo numeri interi",
                           connector.headers["Authorization"][7:]):
                case.assertNotIn(secret, serialized)

        booked = case.move(owner, playing, "buzz")
        verdict = case.move(owner, booked, "submit", value=QUIZ["answer"])
        proposed = case.move(other, verdict, "propose", value="correct")
        closed = case.move(owner, proposed, "accept")
        case.assertEqual(closed["phase"], "roundEnd")

        # A reviewed batch survives HTTP requests and never leaks the next word.
        speaker = case.register()
        words, _ = case.teams(owner, [[owner, speaker], [other]])
        future = pool.submit(case.start, owner, words, "words", memberId=speaker.identity["id"],
                             generate=True, provider="chatgpt", profile=PROFILE)
        connector.result(connector.claim(future, "words"), {"game": "words", "cards": [
            {"game": "words", "prompt": "Mela", "answer": "Mela",
             "forbidden": ["frutto", "rossa", "albero", "succo", "buccia"]},
            {"game": "words", "prompt": "Bicicletta", "answer": "Bicicletta",
             "forbidden": ["ruote", "pedali", "casco", "strada", "sellino"]}]})
        first = future.result()
        case.assertNotIn("Bicicletta", json.dumps(first))
        case.assertEqual(case.room_view(speaker, words["id"])["card"]["answer"], "Mela")
        second = case.move(speaker, first, "pass")
        case.assertEqual(second["card"]["answer"], "Bicicletta")
        exhausted = case.move(speaker, second, "pass")
        case.assertEqual(exhausted["roundOutcome"], "deckExhausted")
        case.assertIsNone(connector.poll())

        future = pool.submit(generate, profile=PROFILE)
        connector.claim(future, "quiz")
        expect(owner.request("POST", "/api/chat/revoke", {}))
        expect(future.result(), 503)
        connector.poll(401)
        status = expect(owner.request("GET", "/api/chat"))
        case.assertFalse(status["linked"])
        case.assertFalse(status["online"])
        replacement = Connector(case, other)
        foreign.poll(401)
        case.assertIsNone(replacement.poll())

    # A disconnected owner can explicitly fall back. The previous adult profile must not persist.
    safe = {**PROFILE, "fallback": True}
    fallback = expect(generate(profile=safe))
    case.assertEqual(fallback["game"], "quiz")
    case.assertEqual(fallback["generationResult"]["source"], "fallback")
    case.assertTrue(fallback["answer"])
    restarted = case.start(owner, closed, "quiz", generate=True, provider="chatgpt", profile=safe)
    case.assertEqual(restarted["generationResult"]["source"], "fallback")
    case.assertEqual(restarted["generationProfile"], safe)
    case.assertNotEqual(restarted["card"]["prompt"], QUIZ["prompt"])
    case.assertNotIn("generationResult", case.room_view(other, room["id"]))
    case.assertIsNone(replacement.poll())
    reset = {**config, "instructions": {**config["instructions"], "quiz": ""}}
    expect(owner.request("POST", "/api/chat/settings", reset))
    case.assertEqual(settings(owner)["instructions"]["quiz"], original["defaults"]["quiz"])
    print("OK: personal connector, review, privacy, settings, room overrides, morph, fallback and revocation.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--ca-file", required=True)
    parser.add_argument("--base-url", type=loopback_origin, default="https://localhost:8443")
    args = parser.parse_args()
    fixture = MoscoGameIntegration()
    fixture.base_url = args.base_url
    fixture.ca_file = args.ca_file
    run(fixture)
