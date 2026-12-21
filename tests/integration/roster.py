"""Offline players, team phones and single-organizer control on the local HTTPS API."""
import argparse
import json
import time

from run import FIXTURE_DRAW, FIXTURE_WORDS, MoscoGameIntegration, fixture_quiz, loopback_origin, random_id, team_by_id


def add_player(case, owner, room, team, name):
    previous = {player["id"] for player in room["members"]}
    updated = case.move(owner, room, "addPlayer", teamId=team, value=name)
    player, = [player for player in updated["members"] if player["id"] not in previous]
    case.assertTrue(player["offline"])
    case.assertEqual((player["name"], player["teamId"]), (name, team))
    case.assertNotEqual(team_by_id(updated, team)["officialId"], player["id"])
    return updated, player["id"]


def delegate(case, owner, room, team, action, **fields):
    """The room owner chooses the team explicitly, even when also enrolled as a player."""
    case.assertNotIn(action, room["actions"])
    case.assertIn(action, room["teamActions"][team])
    return case.move(owner, room, action, teamId=team, window=room["window"], **fields)


def check_mixed(case, owner, red, blue, teammate):
    room, (a, b) = case.teams(owner, [[red, teammate], [blue]])
    case.assertEqual((room["turnMode"], room["controlMode"]), ("team", "officials"))
    case.assertFalse(any(player["offline"] for player in room["members"]))
    visitor = case.browser()
    case.expect(visitor.request("POST", "/api/guest", {"code": room["code"], "name": "Flavio"}))
    room = case.room_view(owner, room["id"])
    for action, value in (("turnMode", "team"), ("controlMode", "organizer")):
        case.move(red, room, action, value=value, status=403)
        case.move(owner, room, action, value="invalid", status=400)
    case.move(red, room, "addPlayer", teamId=a, value="Paolo", status=403)
    room = case.move(owner, room, "turnMode", value="auto")
    case.move(red, room, "addPlayer", teamId=b, value="Paolo", status=403)
    case.move(teammate, room, "addPlayer", teamId=a, value="Paolo", status=403)
    case.move(owner, room, "addPlayer", teamId="missing", value="Paolo", status=400)
    for name in (" ", "A" * 33):
        case.move(owner, room, "addPlayer", teamId=a, value=name, status=400)
    for name in ("FlAVio", red.identity["name"]):
        case.move(owner, room, "addPlayer", teamId=a, value=name, status=409)

    room, player = add_player(case, red, room, a, "Eva")
    room = case.room_view(owner, room["id"])
    case.move(owner, room, "addPlayer", teamId=b, value="eVA", status=409)
    case.expect(case.browser().request("POST", "/api/guest", {"code": room["code"], "name": "Eva"}), 409)
    case.move(owner, room, "removePlayer", memberId=red.identity["id"], status=400)
    case.move(red, room, "removePlayer", memberId=player, status=403)
    case.move(owner, room, "official", teamId=a, memberId=player, status=400)
    room = case.move(owner, room, "removePlayer", memberId=player)
    case.assertNotIn(player, [p["id"] for p in room["members"]])
    room, offline = add_player(case, owner, room, a, "Eva")
    case.assertNotEqual(offline, player)
    case.move(blue, room, "availability", teamId=b, memberId=offline, value="absent", status=403)
    case.move(red, room, "availability", memberId=red.identity["id"], value="absent", status=400)
    room = case.move(red, room, "availability", memberId=offline, value="absent")
    case.assertTrue(next(p["absent"] for p in room["members"] if p["id"] == offline))
    case.move(owner, room, "start", game="draw", memberId=offline, status=400)
    room = case.move(red, room, "availability", memberId=offline, value="present")
    room = case.move(owner, room, "controlMode", value="organizer")
    case.assertTrue(all(not t["officialId"] for t in room["teams"]))
    room = case.move(owner, room, "controlMode", value="officials")
    case.assertEqual([t["officialId"] for t in room["teams"]], [red.identity["id"], blue.identity["id"]])
    case.move(owner, room, "start", game="draw", memberId=player, status=400)
    ready = case.start(owner, room, "draw", memberId=offline)
    case.assertEqual(ready["executorId"], offline)
    case.assertEqual(ready["controllerId"], red.identity["id"])
    for action, fields in (("turnMode", dict(value="team")), ("controlMode", dict(value="organizer")),
                           ("removePlayer", dict(memberId=offline))):
        case.move(owner, ready, action, status=403, **fields)
    for user in (owner, teammate, blue, visitor):
        case.move(user, ready, "beginTeam", status=403, memberId=offline)
    case.move(red, ready, "beginTeam", value="sheet", memberId=offline, status=400)
    playing = case.move(red, ready, "beginTeam")
    secret = playing["card"]["answer"]
    case.assertTrue(secret)
    playing, newcomer = add_player(case, blue, playing, b, "Sofia")
    case.assertNotEqual(playing["executorId"], newcomer)
    case.assertEqual(playing["controllerId"], red.identity["id"])
    for user in (owner, teammate, blue, visitor):
        case.assertNotIn(secret, json.dumps(case.room_view(user, room["id"])))
    case.move(blue, playing, "answered", teamId=a, status=403)
    transferred = case.move(owner, playing, "official", teamId=a, memberId=teammate.identity["id"])
    case.assertEqual((transferred["executorId"], transferred["controllerId"]), (offline, teammate.identity["id"]))
    case.assertNotIn(secret, json.dumps(case.room_view(red, room["id"])))
    case.assertEqual(case.room_view(teammate, room["id"])["card"]["answer"], secret)
    case.move(red, transferred, "answered", status=403)
    pending = case.move(teammate, transferred, "answered", window=transferred["window"])
    case.assertEqual(case.room_view(blue, room["id"])["card"]["answer"], secret)
    closed = case.move(blue, pending, "accept", window=pending["window"])
    case.assertEqual(team_by_id(closed, a)["score"], 3)

    # Team-only turns use the captain's phone, even when teammates have their own.
    room, (a, b) = case.teams(owner, [[red, teammate], [blue]])
    room = case.move(owner, room, "turnMode", value="team")
    case.move(owner, room, "start", game="words", memberId=teammate.identity["id"], status=400)
    ready = case.start(owner, room, "words")
    case.assertEqual((ready["turnMode"], ready["executorId"], ready["controllerId"]),
                     ("team", "", red.identity["id"]))
    case.move(teammate, ready, "beginTeam", status=403)
    playing = case.move(red, ready, "beginTeam")
    answer = playing["card"]["answer"]
    case.assertTrue(answer and playing["card"]["forbidden"])
    case.assertEqual(case.room_view(blue, room["id"])["card"]["answer"], answer)
    case.assertNotIn(answer, json.dumps(case.room_view(teammate, room["id"])))
    case.move(teammate, playing, "pass", status=403, teamId=a)
    changed = case.move(red, playing, "pass")
    case.assertNotEqual(changed["card"]["answer"], answer)


def check_organizer(case, owner, red, blue, teammate):
    room, (a, b) = case.teams(owner, [[owner, red, teammate], [blue]])
    tv = case.pair_tv(owner, room)
    room = case.room_view(owner, room["id"])
    # A previously paired buzzer must not let a team bypass single-organizer control.
    token = case.expect(owner.request("POST", f"/api/rooms/{room['id']}/device", {"teamId": a}))["token"]
    auth = {"Authorization": f"Bearer {token}"}
    room = case.room_view(owner, room["id"])
    room = case.move(owner, room, "controlMode", value="organizer")
    quiz = case.start(owner, room, "quiz")
    case.assertEqual(quiz["controlMode"], "organizer")
    case.assertEqual(quiz["teamId"], a)
    case.assertIn(a, quiz["deviceTeams"])
    case.assertFalse(quiz["activeDeviceTeams"])
    for actor in (red, blue, teammate, tv):
        state = case.room_view(actor, room["id"])
        case.assertFalse(state.get("teamActions"))
        case.assertNotIn("buzz", state["actions"])
        case.move(actor, state, "buzz", teamId=a, status=403)
    for fields in ({}, {"teamId": "missing"}):
        case.move(owner, quiz, "buzz", status=403, **fields)
    device = case.browser()
    idle = case.expect(device.request("GET", "/api/device", headers=auth))
    case.assertEqual(idle["mode"], "idle")
    case.assertFalse(idle["armed"])
    case.expect(device.request("POST", "/api/device", {"window": idle["window"],
                "requestId": random_id()}, headers=auth, mosco=False), 409)
    booked = delegate(case, owner, quiz, b, "buzz")
    case.assertEqual(booked["answerTeamId"], b)
    for actor, team in ((owner, a), (blue, b)):
        case.move(actor, booked, "submit", teamId=team, value="11", status=403)
    closed = delegate(case, owner, booked, b, "submit", value="11")
    case.assertEqual(closed["phase"], "roundEnd")
    case.assertEqual([team_by_id(closed, t)["score"] for t in (a, b)], [0, 2])

    # An online performer starts and sees the card. Only the organizer enters team decisions.
    room, (a, b) = case.teams(owner, [[red, teammate], [blue]])
    room = case.move(owner, room, "turnMode", value="auto")
    room = case.move(owner, room, "controlMode", value="organizer")
    ready = case.start(owner, room, "words", memberId=teammate.identity["id"])
    case.assertEqual(ready["executorId"], teammate.identity["id"])
    case.assertEqual(ready["controllerId"], teammate.identity["id"])
    case.move(owner, ready, "beginTeam", status=403)
    performer = case.move(teammate, ready, "beginTeam")
    case.assertTrue(performer["card"]["answer"])
    active = case.room_view(owner, room["id"])
    case.assertNotIn(performer["card"]["answer"], json.dumps(active))
    case.move(teammate, active, "pass", teamId=a, status=403)
    case.move(owner, active, "pass", teamId=b, status=403)
    after = delegate(case, owner, active, a, "pass")
    case.assertFalse(after["card"]["answer"])
    case.assertFalse(after["card"]["forbidden"])
    case.assertIsNone(after["lastCard"])
    case.assertNotEqual(case.room_view(teammate, room["id"])["card"]["answer"], performer["card"]["answer"])
    proposed = delegate(case, owner, after, a, "propose", value="correct")
    case.move(owner, proposed, "accept", teamId=a, status=403)
    case.move(blue, proposed, "accept", teamId=b, status=403)
    closed = delegate(case, owner, proposed, b, "accept")
    case.assertEqual(team_by_id(closed, a)["score"], 1)


def check_offline_board(case, owner):
    room, teams = case.teams(owner, [[], []])
    room = case.move(owner, room, "turnMode", value="auto")
    available = {team: set() for team in teams}
    for team, names in zip(teams, (("Nora", "Giulia"), ("Gino", "Fabio"))):
        for name in names:
            room, player = add_player(case, owner, room, team, name)
            available[team].add(player)
    case.assertTrue(all(not t["officialId"] for t in room["teams"]))
    case.assertNotIn("start", room["actions"])
    room = case.move(owner, room, "controlMode", value="organizer")
    case.assertIn("start", room["actions"])
    case.move(owner, room, "board", rounds=2, board={"weights": {"draw": 1}, "interval": 2, "countdown": 1})

    def wait(phase):
        deadline = time.monotonic() + 14
        while time.monotonic() < deadline:
            view = case.room_view(owner, room["id"])
            if view["phase"] == phase:
                return view
            if view["phase"] == "boardBlocked":
                case.fail(view["board"]["notice"])
            time.sleep(.1)
        case.fail(f"Expected {phase}, got {view['phase']}")

    for index in range(4):
        acting, judging = teams if index % 2 == 0 else reversed(teams)
        view = wait("boardReady")
        case.assertEqual(view["currentTeamId"], acting)
        case.assertIsNone(view["card"])
        case.assertIn(view["executorId"], available[acting])
        available[acting].remove(view["executorId"])
        case.move(owner, view, "confirmReady", status=403)
        partial = delegate(case, owner, view, acting, "confirmReady")
        case.move(owner, partial, "forceReady", status=403)
        case.assertEqual(partial["board"]["readyTeamIds"], [acting])
        case.move(owner, partial, "confirmReady", teamId=acting, status=403)
        countdown = delegate(case, owner, partial, judging, "confirmReady")
        case.assertEqual(countdown["phase"], "countdown")
        ready = wait("teamReady")
        case.assertEqual(ready["controllerId"], owner.identity["id"])
        case.assertEqual(ready["executorId"], view["executorId"])
        case.assertIsNone(ready["card"])
        key = random_id()
        playing = case.move(owner, ready, "beginTeam", value="paper", performerKey=key)
        url = f"/api/rooms/{room['id']}/performer"
        handoff = {"key": key, "window": playing["window"]}
        case.assertNotIn(key, json.dumps(playing))
        case.assertFalse(playing["card"]["answer"])
        case.expect(owner.request("POST", url, {**handoff, "key": random_id()}), 403)
        case.expect(owner.request("POST", url, {**handoff, "window": ready["window"]}), 403)
        private = case.expect(owner.request("POST", url, handoff))
        case.assertTrue(private["answer"])
        case.assertNotIn(private["answer"], json.dumps(case.room_view(owner, room["id"])))
        case.expect(owner.request("POST", url, {**handoff, "hide": True}))
        case.expect(owner.request("POST", url, handoff), 403)
        case.move(owner, playing, "answered", teamId=judging, status=403)
        claim = delegate(case, owner, playing, acting, "answered")
        case.move(owner, claim, "accept", teamId=acting, status=403)
        closed = delegate(case, owner, claim, judging, "accept")
        case.assertEqual(closed["moves"][-1]["teamId"], acting)
    case.assertEqual(closed["phase"], "finished")
    case.assertEqual([team["score"] for team in closed["teams"]], [6, 6])
    case.assertEqual(len({t["executorId"] for t in closed["board"]["history"]}), 4)


def exercise(case):
    owner, red, blue, teammate = [case.register() for _ in range(4)]
    case.import_cards(owner, fixture_quiz(), *FIXTURE_WORDS, FIXTURE_DRAW,
                      *(dict(game="draw", answer=name) for name in ("Una tazza", "Un albero", "Un castello")))
    check_mixed(case, owner, red, blue, teammate)
    check_organizer(case, owner, red, blue, teammate)
    check_offline_board(case, owner)
    print("OK: offline roster, mixed teams, single organizer, privacy, board readiness and rotation.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--base-url", type=loopback_origin, default="https://localhost:8443")
    parser.add_argument("--ca-file", required=True)
    args = parser.parse_args()
    fixture = MoscoGameIntegration()
    fixture.base_url = args.base_url
    fixture.ca_file = args.ca_file
    exercise(fixture)
