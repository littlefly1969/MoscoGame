#!/usr/bin/env python3
"""Exercise anonymous players against a disposable local HTTPS deployment."""
import argparse
from functools import partial

from client import SignalR, loopback_origin
from run import MoscoGameIntegration, fixture_quiz, team_by_id


def check_guests(case):
    owner = case.register()
    case.import_cards(owner, fixture_quiz())
    room = case.create_room(owner)
    foreign = case.create_room(owner)
    code = room["code"]
    first, second = case.browser(), case.browser()

    def join(client, name, target=code):
        return client.request("POST", "/api/guest", {"code": target, "name": name})

    case.expect(join(case.browser(), "???"), 400)
    case.expect(join(case.browser(), "Ospite", "INVALID!"), 404)
    case.expect(join(case.browser(), owner.identity["name"].swapcase()), 409)
    case.expect(join(owner, "Ospite"), 409)
    case.expect(first.request("POST", "/api/guest", {"code": code, "name": "Luna"}, mosco=False), 403)

    identity = case.expect(join(first, "Luna"))
    case.assertEqual(identity["role"], "guest")
    case.assertFalse(identity["canInvite"])
    case.assertEqual(identity["roomId"], room["id"])
    case.assertEqual(case.expect(join(first, "Luna")), identity)
    case.expect(join(first, "Luna", foreign["code"]), 409)
    case.assertEqual(case.expect(first.request("GET", "/api/me")), identity)
    case.expect(join(case.browser(), "lUnA"), 409)
    successor = case.expect(join(second, "Sole"))

    for route in ("rooms", "cards", "chat", "controllers", "screens", "rooms/" + foreign["id"]):
        case.expect(first.request("GET", "/api/" + route), 403)
    for route, data in (
        ("rooms", {"name": "Privata"}),
        ("enter", {"code": foreign["code"]}),
        ("generate", {"game": "quiz", "topic": "Storia", "difficulty": 1}),
        ("invites", {}),
    ):
        case.expect(first.request("POST", "/api/" + route, data), 403)
    case.move(first, room, "team", status=403, value="Negata")
    case.move(first, foreign, "join", status=403, teamId="estranea")

    room = case.move(owner, room, "team", value="Rosso")
    room = case.move(owner, room, "team", value="Blu")
    red, blue = (team["id"] for team in room["teams"])
    room = case.move(first, room, "join", teamId=red)
    case.assertFalse(room["isOwner"])
    case.assertFalse(room["code"])
    room = case.move(second, room, "join", teamId=red)
    case.assertEqual(team_by_id(room, red)["officialId"], identity["id"])

    hub = SignalR(second, case.expect)
    try:
        case.assertIn("error", hub.watch(foreign["id"]))
        case.assertNotIn("error", hub.watch(room["id"]))
        case.expect(first.request("POST", "/api/logout", {}))
        case.expect(first.request("GET", "/api/me"), 401)
        change = hub.receive(lambda message: message.get("target", "").lower() == "changed")
        room = case.room_view(second, room["id"])
        case.assertEqual(change["arguments"], [room["revision"]])
        case.assertEqual([member["id"] for member in room["members"]], [successor["id"]])
        case.assertEqual(team_by_id(room, red)["officialId"], successor["id"])
    finally:
        hub.close()

    # Simultaneous retries from different browsers must never share an identity.
    contenders = [case.browser() for _ in range(5)]
    responses = case.parallel(*(partial(join, player, "Luna") for player in contenders))
    case.assertCountEqual([response.status for response in responses], [200, 409, 409, 409, 409])
    for player, response in zip(contenders, responses):
        if response.status == 200:
            teammate = player
            case.assertNotEqual(case.expect(response)["id"], identity["id"])
        else:
            case.expect(player.request("GET", "/api/me"), 401)

    room = case.move(teammate, room, "join", teamId=red)
    room = case.move(owner, room, "join", teamId=blue)
    room = case.start(owner, room, "quiz")
    case.expect(join(first, "Ospite"), 404)
    case.assertEqual(case.expect(join(second, "Sole")), successor)
    case.move(teammate, room, "buzz", status=403)
    code_data = case.expect(second.request("POST", "/api/seat/code", {}))
    old, second = second, case.browser()
    case.assertEqual(case.expect(second.request("POST", "/api/seat/recover", code_data)), successor)
    case.expect(old.request("GET", "/api/me"), 401)
    case.expect(case.browser().request("POST", "/api/seat/recover", code_data), 403)
    room = case.move(second, room, "buzz")
    case.assertEqual(room["answerTeamId"], red)
    case.move(teammate, room, "submit", status=403, value="Risposta")
    room = case.submit_correct(second, room, fixture_quiz()["answer"])
    case.assertEqual(room["phase"], "roundEnd")
    case.assertEqual(team_by_id(room, red)["score"], 3)


def main():
    parser = argparse.ArgumentParser(description="MoscoGame local guest and isolation tests")
    parser.add_argument("--base-url", default="https://localhost:8443")
    parser.add_argument("--ca-file", help="Trust this local CA or self-signed PEM certificate")
    args = parser.parse_args()
    case = MoscoGameIntegration()
    try:
        case.base_url = loopback_origin(args.base_url)
    except ValueError as error:
        parser.error(str(error))
    case.ca_file = args.ca_file
    check_guests(case)
    print("Guest admission, isolation, SignalR, logout, nickname race and official answers passed.")


if __name__ == "__main__":
    main()
