"""Loopback-only test of the per-owner connector. No real OpenAI requests."""
import argparse
import concurrent.futures
import time
from run import MoscoGameIntegration, loopback_origin


def run(case):
    expect = case.expect
    owner, other = case.register(), case.register()
    worker = case.browser()
    payload = {"game": "quiz", "provider": "chatgpt", "topic": "Calcolo", "difficulty": 1}

    def generate():
        return owner.request("POST", "/api/generate", payload)

    def call(path, body, auth, code=200):
        return expect(worker.request("POST", "/api/chat/" + path, body, headers=auth), code)

    def link(user):
        token = expect(user.request("POST", "/api/chat/link", {}))["token"]
        return {"Authorization": "Bearer " + token}

    expect(worker.request("POST", "/api/chat/link", {}), 401)
    expect(generate(), 403)
    auth, foreign = link(owner), link(other)
    expect(generate(), 503)
    expect(owner.request("POST", "/api/chat/poll", {}), 401)
    case.assertEqual(expect(worker.request("GET", "/api/chat/owner", headers=auth))["name"], owner.identity["name"])
    case.assertIsNone(call("poll", {}, auth)["job"])
    case.assertEqual(expect(owner.request("GET", "/api/chat")), {"linked": True, "online": True})
    case.assertEqual(expect(other.request("GET", "/api/chat")), {"linked": True, "online": False})
    case.assertEqual(worker.request("GET", "/api/cards", headers=auth).status, 401)

    def claim():
        for _ in range(80):
            job = call("poll", {}, auth)["job"]
            if job:
                case.assertEqual({"id": job["id"], "game": "quiz", "topic": "Calcolo", "difficulty": 1}, job)
                return job["id"]
            time.sleep(.025)
        raise AssertionError("Missing card request")

    with concurrent.futures.ThreadPoolExecutor(max_workers=1) as pool:
        future = pool.submit(generate)
        request_id = claim()
        case.assertIsNone(call("poll", {}, foreign)["job"])
        case.assertIsNone(call("poll", {}, auth)["job"])
        case.assertIsNone(call("poll", {"id": request_id}, auth)["job"])
        call("poll", {"id": "stale"}, auth, 409)
        expect(generate(), 409)
        result = {"id": request_id, "card": {"game": "quiz", "prompt": "Quanto fa due più tre?", "answer": "cinque",
                                              "explanation": "Due più tre fa cinque."}}
        call("result", result, foreign, 409)
        call("result", result, auth)
        case.assertEqual(expect(future.result())["answer"], "cinque")
        call("result", result, auth, 409)

        future = pool.submit(generate)
        call("result", {"id": claim(), "card": {"game": "draw", "answer": "Casa"}}, auth, 400)
        expect(future.result(), 503)

        future = pool.submit(generate)
        claim()
        expect(owner.request("POST", "/api/chat/revoke", {}))
        expect(future.result(), 503)
        call("poll", {}, auth, 401)
        case.assertEqual(expect(owner.request("GET", "/api/chat")), {"linked": False, "online": False})
        old = link(other)
        call("poll", {}, foreign, 401)
        call("poll", {}, old)

    print("OK: personal connector isolation, cancellation, card validation, rotation and revocation.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--ca-file", required=True)
    parser.add_argument("--base-url", type=loopback_origin, default="https://localhost:8443")
    args = parser.parse_args()
    fixture = MoscoGameIntegration()
    fixture.base_url = args.base_url
    fixture.ca_file = args.ca_file
    run(fixture)
