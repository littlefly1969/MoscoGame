"""Reusable, read-only screens on the isolated local integration server."""
import argparse

from client import loopback_origin
from run import MoscoGameIntegration


def exercise(case):
    owner, stranger = case.register(), case.register()
    first, second = case.create_room(owner), case.create_room(owner)
    foreign = case.create_room(stranger)
    tv = case.browser()
    expect = case.expect

    def inventory(client=owner):
        return expect(client.request("GET", "/api/screens"))

    pairing = expect(tv.request("POST", "/api/tv/pair", {}))
    register = {"code": pairing["code"], "name": "Salotto"}
    poll = {"secret": pairing["secret"]}
    expect(tv.request("POST", "/api/tv/check", poll), 202)
    expect(owner.request("POST", "/api/screens", {**register, "roomId": foreign["id"]}), 403)
    saved = expect(owner.request("POST", "/api/screens", register))
    path = "/api/screens/" + saved["id"]
    case.assertTrue(inventory()[0]["pending"])
    # The temporary and permanent modes may not redeem each other's pairing code.
    expect(owner.request("POST", f"/api/rooms/{first['id']}/pair", {"code": pairing["code"]}), 400)
    expect(stranger.request("POST", "/api/screens", register), 400)
    case.assertEqual(inventory(stranger), [])
    linked = tv.request("POST", "/api/tv/check", poll)
    identity = expect(linked)
    case.assertTrue(identity["persistent"])
    case.assertEqual((identity["role"], identity["roomId"]), ("tv", ""))
    for attribute in ("secure", "httponly", "samesite=strict", "max-age=31536000"):
        case.assertIn(attribute, linked.headers["Set-Cookie"].lower())
    expect(case.browser().request("POST", "/api/tv/check", poll), 410)
    case.assertEqual(expect(tv.request("GET", "/api/me")), identity)
    case.assertTrue(inventory()[0]["online"])
    case.assertNotIn("digest", inventory()[0])
    expect(tv.request("GET", "/api/screens"), 403)
    expect(tv.request("GET", f"/api/rooms/{first['id']}"), 403)

    a, b = {"roomId": first["id"]}, {"roomId": second["id"]}
    expect(owner.request("POST", path + "/assign", {"roomId": foreign["id"]}), 403)
    expect(stranger.request("POST", path + "/assign", {"roomId": foreign["id"]}), 409)
    expect(owner.request("POST", path + "/assign", a))
    expect(owner.request("POST", path + "/assign", b), 409)
    expect(stranger.request("POST", path + "/release", a), 409)
    expect(stranger.request("POST", path + "/revoke", {}), 403)
    case.assertEqual(case.room_view(tv, first["id"])["actions"], [])
    expect(tv.request("GET", f"/api/rooms/{second['id']}"), 403)
    expect(case.move_request(tv, first["id"], case.payload(first, "finish")), 403)
    expect(owner.request("POST", path + "/release", a))
    expect(tv.request("GET", f"/api/rooms/{first['id']}"), 403)
    case.assertEqual(expect(tv.request("GET", "/api/me"))["roomId"], "")
    expect(owner.request("POST", path + "/assign", b))
    expect(owner.request("POST", path + "/release", a), 409)
    case.move(owner, second, "finish")
    case.assertEqual(case.room_view(tv, second["id"])["phase"], "finished")
    expect(owner.request("POST", path + "/assign", a))
    expect(tv.request("GET", f"/api/rooms/{second['id']}"), 403)
    case.assertEqual(expect(tv.request("GET", "/api/me"))["roomId"], first["id"])
    expect(owner.request("POST", path + "/revoke", {}))
    expect(tv.request("GET", "/api/me"), 401)
    expect(tv.request("GET", f"/api/rooms/{first['id']}"), 401)
    case.assertEqual(inventory(), [])

    # A room may also save and assign a new screen in one operation.
    pairing = expect(tv.request("POST", "/api/tv/pair", {}))
    expect(owner.request("POST", "/api/screens", {**a, "name": "Salotto", "code": pairing["code"]}))
    connected = expect(tv.request("POST", "/api/tv/check", {"secret": pairing["secret"]}))
    case.assertEqual(connected["roomId"], first["id"])
    expect(tv.request("POST", "/api/logout", {}))
    case.assertEqual(inventory(), [])
    print("OK: saved TV, temporary code isolation, per-owner permissions, room reassignment and revocation.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--base-url", type=loopback_origin, default="https://localhost:8443")
    parser.add_argument("--ca-file")
    args = parser.parse_args()
    fixture = MoscoGameIntegration()
    fixture.base_url = args.base_url
    fixture.ca_file = args.ca_file
    exercise(fixture)
