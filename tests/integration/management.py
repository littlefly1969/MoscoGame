"""Owner deletion, data retention and self-account deletion."""
import argparse
from portraits import approve_people
from run import MoscoGameIntegration, fixture_quiz, loopback_origin


def check(case):
    expect = case.expect
    owner, participant = case.register(), case.register()
    case.import_cards(owner, fixture_quiz())
    room = case.create_room(owner)
    path = "/api/rooms/" + room["id"]
    case.enter(participant, room)
    guest = case.browser()
    expect(guest.request("POST", "/api/guest", {"code": room["code"], "name": "Ospite"}))
    tv = case.pair_tv(owner, room)
    # Pairing/entry need not change revision, so refresh.
    room = case.room_view(owner, room["id"])
    remove = path + "?revision=" + str(room["revision"])
    expect(participant.request("DELETE", remove), 403)
    expect(guest.request("DELETE", remove), 403)
    expect(tv.request("DELETE", remove), 403)
    expect(owner.request("DELETE", remove, mosco=False), 403)
    expect(owner.request("DELETE", path + "?revision=-1"), 409)
    # Approved people are account data, independent of the lifetime of a room.
    approve_people(case, owner, ("Volto Privato", 10, 1))
    expect(owner.request("POST", "/api/chat/revoke", {}))
    approved = expect(owner.request("GET", "/api/people/approved"))
    case.assertTrue(approved[0]["active"] and approved[0]["hasPhoto"])
    expect(owner.request("POST", "/api/account/delete", {"password": owner.credentials["password"]}), 409)
    expect(owner.request("DELETE", remove), 204, json_body=False)
    expect(owner.request("GET", path), 403)
    expect(participant.request("GET", path), 403)
    expect(guest.request("GET", "/api/me"), 401)
    expect(tv.request("GET", "/api/me"), 401)
    case.assertNotIn(room["id"], [x["id"] for x in expect(owner.request("GET", "/api/rooms"))])
    case.assertNotIn(room["id"], [x["id"] for x in expect(participant.request("GET", "/api/rooms"))])
    case.assertEqual(expect(owner.request("GET", "/api/people/approved")), approved)
    case.assertEqual(len(expect(owner.request("GET", "/api/portraits"))["items"]), 1)

    active, _ = case.teams(owner, [[owner], [participant]])
    active = case.start(owner, active, "quiz")
    active_path = "/api/rooms/" + active["id"]
    expect(owner.request("DELETE", active_path + "?revision=" + str(active["revision"])), 409)
    active = case.move(owner, active, "suspend")
    expect(owner.request("DELETE", active_path + "?revision=" + str(active["revision"])), 204, json_body=False)
    expect(owner.request("POST", "/api/account/delete", {"password": "incorrect-password"}), 401)
    expect(owner.request("POST", "/api/account/delete", {"password": owner.credentials["password"]}), 204, json_body=False)
    expect(owner.request("GET", "/api/me"), 401)
    expect(owner.request("POST", "/api/login", owner.credentials), 401)
    expect(participant.request("GET", "/api/me"))


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--base-url", default="https://localhost:8443")
    parser.add_argument("--ca-file")
    args = parser.parse_args()
    case = MoscoGameIntegration()
    case.base_url = loopback_origin(args.base_url)
    case.ca_file = args.ca_file
    check(case)
    print("Owner-only deletion, revision, CSRF, live game, approved person and account tests passed.")
