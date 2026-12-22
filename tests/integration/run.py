#!/usr/bin/env python3
import argparse
import concurrent.futures
import json
import os
import secrets
import sys
import threading
import time
import unittest
import uuid
from pathlib import Path

from client import Client, SignalR, loopback_origin


def random_id():
    return str(uuid.uuid4())


def team_by_id(view, team_id):
    return next(team for team in view["teams"] if team["id"] == team_id)


def fixture_quiz(number=1):
    return {"game": "quiz", "prompt": f"Quanto fa {number} per undici?", "answer": str(number * 11)}


FIXTURE_LIPS = dict(game="lips", answer="Sotto il tavolo")
FIXTURE_DRAW = dict(game="draw", answer="Una clessidra")
FIXTURE_MIME = dict(game="mime", answer="Fare la pizza")
FIXTURE_WORDS = [
    dict(game="words", answer="Valigia", forbidden=["viaggio", "bagaglio", "manico", "abiti", "ruote"]),
    dict(game="words", answer="Lanterna", forbidden=["luce", "buio", "vetro", "fuoco", "torcia"]),
]


class MoscoGameIntegration(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        fixture = cls()
        cls.host = fixture.register()
        cls.alba = fixture.register()
        cls.bruno = fixture.register()
        cls.carla = fixture.register()
        cls.guest = fixture.register()
        # Only the test organisers import cards. A fresh account always starts empty.
        cls.quiz = fixture.import_cards(cls.host, fixture_quiz(), FIXTURE_DRAW, *FIXTURE_WORDS)[0]
        fixture.import_cards(cls.carla, FIXTURE_DRAW)

    def browser(self):
        return Client(self.base_url, self.ca_file)

    def expect(self, response, *statuses, json_body=True):
        statuses = statuses or (200,)
        self.assertIn(response.status, statuses, "Unexpected HTTP response status")
        if not json_body:
            return response.body
        self.assertEqual(response.headers.get_content_type(), "application/json")
        result = response.value
        if response.status >= 400:
            self.assertIsInstance(result.get("error"), str)
            self.assertTrue(result["error"])
        return result

    def register(self):
        client = self.browser()
        client.credentials = {
            "name": "test-" + secrets.token_hex(7),
            "password": secrets.token_hex(18),
        }
        response = client.request("POST", "/api/register", client.credentials)
        client.identity = self.expect(response)
        self.assertEqual(client.identity["role"], "user")
        client.registration_headers = response.headers
        return client

    def import_cards(self, owner, *cards):
        return [self.expect(owner.request("POST", "/api/cards", card)) for card in cards]

    def room_view(self, actor, room_id):
        return self.expect(actor.request("GET", f"/api/rooms/{room_id}"))

    def create_room(self, owner):
        name = "Integration " + secrets.token_hex(6)
        view = self.expect(owner.request("POST", "/api/rooms", {"name": name}))
        self.assertEqual(view["name"], name)
        self.assertEqual(view["phase"], "lobby")
        self.assertTrue(view["isOwner"])
        self.assertTrue(view["code"])
        return view

    def enter(self, actor, room):
        result = self.expect(actor.request("POST", "/api/enter", {"code": room["code"]}))
        self.assertEqual(result["id"], room["id"])
        return result

    def payload(self, room, action, **fields):
        return {
            "type": action,
            "revision": room["revision"],
            "requestId": random_id(),
            **fields,
        }

    def move_request(self, actor, room_id, payload):
        return actor.request("POST", f"/api/rooms/{room_id}/moves", payload)

    def move(self, actor, room, action, status=200, **fields):
        payload = self.payload(room, action, **fields)
        response = self.move_request(actor, room["id"], payload)
        try:
            return self.expect(response, status)
        except AssertionError as error:
            detail = ""
            if response.status >= 400 and response.headers.get_content_type() == "application/json":
                detail = response.value.get("error", "")
            raise AssertionError(f"{action} in {room['phase']}: {error} {detail}") from error

    def teams(self, owner, groups, *, fixed=False):
        initial = self.create_room(owner)
        room = self.move(owner, initial, 'turnMode', value='auto') if fixed else initial
        team_ids = []
        for index, group in enumerate(groups, start=1):
            room = self.move(owner, room, "team", value=f"Squadra {index}")
            team_id = room["teams"][-1]["id"]
            team_ids.append(team_id)
            for actor in group:
                if actor is not owner:
                    self.enter(actor, initial)
                room = self.room_view(owner, room["id"])
                room = self.move(actor, room, "join", teamId=team_id)
        return self.room_view(owner, room["id"]), team_ids

    def start(self, owner, room, game, **fields):
        options = {"seconds": 45, "responseSeconds": 12, **fields}
        result = self.move(owner, room, "start", game=game, **options)
        self.assertEqual(result["game"], game)
        if game in ("draw", "words", "lips", "mime"):
            self.assertEqual(result["phase"], "teamReady")
            self.assertEqual(result["remainingMs"], options["seconds"] * 1000)
            self.assertIsNone(result["card"])
        else:
            self.assertEqual(result["phase"], "playing")
        return result

    def begin_team(self, executor, ready, viewer=None):
        self.assertEqual(ready["phase"], "teamReady")
        self.assertIsNone(ready["card"])
        waiting = self.room_view(executor, ready["id"])
        self.assertEqual(waiting["executorId"], executor.identity["id"])
        self.assertIn("beginTeam", waiting["actions"])
        self.assertIsNone(waiting["card"])
        self.assertEqual(waiting["remainingMs"], ready["remainingMs"])
        playing = self.move(executor, waiting, "beginTeam", window=waiting["window"])
        self.assertEqual(playing["phase"], "playing")
        self.assertNotIn("beginTeam", playing["actions"])
        self.assertTrue(playing["card"]["answer"])
        return self.room_view(viewer, waiting["id"]) if viewer else playing

    def submit_correct(self, actor, room, answer):
        closed = self.move(actor, room, "submit", value=answer)
        self.assertIn(closed["phase"], ("roundEnd", "finished"))
        self.assertEqual(closed["roundOutcome"], "correct")
        self.assertIsNone(closed["proposal"])
        self.assertEqual(closed["answerTeamId"], room["answerTeamId"])
        self.assertEqual(closed["moves"][-1]["teamId"], room["answerTeamId"])
        self.assertEqual(closed["moves"][-1]["actorId"], "system")
        self.assertIsNone(closed["moves"][-1]["proposalVersion"])
        self.assertTrue({"propose", "accept", "reject", "resume"}.isdisjoint(closed["actions"]))
        return closed

    def after_feedback(self, actor, feedback, target="playing"):
        self.assertEqual(feedback["phase"], "feedback")
        self.assertIsNone(feedback["proposal"])
        self.assertIsNone(feedback["answerMatches"])
        self.assertEqual(feedback["moves"][-1]["actorId"], "system")
        self.assertEqual(feedback["moves"][-1]["teamId"], feedback["answerTeamId"])
        self.assertFalse(feedback["submission"])
        self.assertFalse(feedback["card"].get("answer"))
        self.assertTrue({"submit", "buzz", "propose", "accept", "reject", "resume"}.isdisjoint(feedback["actions"]))
        deadline = time.monotonic() + 5
        current = feedback
        while current["phase"] == "feedback" and time.monotonic() < deadline:
            time.sleep(.075)
            current = self.room_view(actor, feedback["id"])
        self.assertEqual(current["phase"], target)
        self.assertFalse(current["timedOut"])
        self.assertFalse(current["answerTeamId"])
        self.assertEqual(current["windowNumber"], feedback["windowNumber"] + 1)
        self.assertEqual(current["moves"], feedback["moves"])
        return current

    def parallel(self, *operations):
        ready = threading.Barrier(len(operations))

        def execute(operation):
            ready.wait(timeout=5)
            return operation()

        with concurrent.futures.ThreadPoolExecutor(max_workers=len(operations)) as pool:
            futures = [pool.submit(execute, operation) for operation in operations]
            return [future.result(timeout=12) for future in futures]

    def pair_tv(self, owner, room, unauthorised=None):
        tv = self.browser()
        pairing = self.expect(tv.request("POST", "/api/tv/pair", {}))
        poll = {"secret": pairing["secret"]}
        self.expect(tv.request("POST", "/api/tv/check", poll), 202)
        self.expect(tv.request("GET", "/api/me"), 401)
        approval_path = f"/api/rooms/{room['id']}/pair"
        approval = {"code": pairing["code"]}
        if unauthorised is not None:
            self.expect(unauthorised.request("POST", approval_path, approval), 403)
        self.expect(owner.request("POST", approval_path, approval), json_body=False)
        identity = self.expect(tv.request("POST", "/api/tv/check", poll))
        self.assertEqual(identity["role"], "tv")
        self.assertEqual(identity["roomId"], room["id"])
        self.expect(self.browser().request("POST", "/api/tv/check", poll), 410)
        return tv

    def test_official_board_and_lips(self):
        owner = self.register()
        self.import_cards(owner, FIXTURE_LIPS)
        room, (red, blue) = self.teams(owner, [[owner], [self.bruno, self.alba]], fixed=True)
        tv = self.pair_tv(owner, room)
        self.assertEqual(self.room_view(tv, room["id"])["code"], room["code"])
        word = "Il pane è in forno"
        card = self.expect(owner.request("POST", "/api/cards", {
            "game": "discover", "prompt": "In cucina", "answer": word
        }))
        room = self.start(owner, self.room_view(owner, room["id"]), "discover", seconds=15, cardId=card["id"])
        display = self.room_view(tv, room["id"])
        self.assertFalse(display["code"])
        self.assertFalse(display["card"]["answer"])
        self.assertEqual(display["card"]["maskedWords"], ["__","____","_","__","_____"])
        time.sleep(2.1)
        booked = self.move(self.bruno, room, "buzz")
        self.assertNotEqual(display["card"]["maskedWords"], booked["card"]["maskedWords"])
        time.sleep(.25)
        frozen = self.room_view(tv, room["id"])
        self.assertEqual(frozen["card"]["maskedWords"], booked["card"]["maskedWords"])
        self.assertEqual(frozen["remainingMs"], booked["remainingMs"])
        self.move(self.alba, booked, "submit", value=word, status=403)
        self.move(self.bruno, booked, "submit", value="  ", status=400)
        wrong = self.move(self.bruno, booked, "submit", value="Il pane e in forno")
        self.assertEqual(team_by_id(wrong, blue)["score"], -1)
        self.assertEqual(wrong["remainingMs"], booked["remainingMs"])
        self.move(owner, wrong, "propose", value="correct", status=403)
        self.move(self.bruno, wrong, "accept", status=403)
        self.move(owner, wrong, "resume", status=403)
        public = self.room_view(tv, room["id"])
        self.assertNotIn("Il pane e in forno", json.dumps(public))
        self.assertFalse(public["card"]["answer"])
        resumed = self.after_feedback(self.bruno, wrong)
        retry = self.move(owner, resumed, "buzz")
        closed = self.submit_correct(owner, retry, word.upper())
        self.assertEqual(team_by_id(closed, red)["score"], 3)
        self.assertEqual(self.room_view(tv, room["id"])["card"]["answer"], word)
        room = self.start(owner, closed, "lips")
        self.move(self.bruno, room, "beginTeam", status=403, window=room["window"])
        room = self.begin_team(self.alba, room, owner)
        secret = self.room_view(self.alba, room["id"])["card"]["answer"]
        self.assertTrue(secret)
        self.assertFalse((room["card"] or {}).get("answer"))
        self.move(self.alba, room, "submit", value=secret, status=403)
        self.move(self.bruno, room, "submit", value=secret, status=403)
        self.move(self.bruno, room, "answered", window=room["window"], status=403)
        verdict = self.move(self.alba, room, "answered", window=room["window"])
        self.assertIsNone(verdict["answerMatches"])
        self.assertEqual(verdict["phase"], "verdict")
        # The host of this room also serves as the opposing captain.
        self.assertEqual(self.room_view(owner, room["id"])["card"]["answer"], secret)
        self.assertFalse(self.room_view(self.bruno, room["id"])["card"]["answer"])
        self.assertFalse(self.room_view(tv, room["id"])["card"]["answer"])
        closed = self.move(owner, verdict, "accept", window=verdict["window"])
        self.assertEqual(closed["roundOutcome"], "correct")
        self.assertEqual(self.room_view(tv, room["id"])["card"]["answer"], secret)

    def test_authentication_cookie_and_request_validation(self):
        anonymous = self.browser()
        for method, path, body in (
            ("GET", "/api/me", None),
            ("GET", "/api/rooms", None),
            ("GET", "/api/cards", None),
            ("POST", "/api/rooms", {"name": "Unauthenticated"}),
            ("POST", "/api/generate", {"game": "quiz", "topic": "Science"}),
        ):
            with self.subTest(path=path, method=method):
                self.expect(anonymous.request(method, path, body), 401)
        self.expect(anonymous.request("GET", "/api/device"), 401)

        account = self.register()
        cookie = account.registration_headers.get_all("Set-Cookie", [])
        self.assertEqual(len(cookie), 1)
        attributes = [attribute.strip().lower() for attribute in cookie[0].split(";")[1:]]
        self.assertIn("secure", attributes)
        self.assertIn("httponly", attributes)
        self.assertTrue({"samesite=strict", "samesite=lax"}.intersection(attributes))
        current_session = account.request("GET", "/api/me")
        self.assertEqual(self.expect(current_session), account.identity)
        self.assertIn("no-store", current_session.headers.get("Cache-Control", "").lower())

        self.expect(
            anonymous.request("POST", "/api/register", {"name": "no", "password": "short"}),
            400,
        )
        self.expect(anonymous.request("POST", "/api/register", account.credentials), 409)
        self.expect(
            anonymous.request(
                "POST", "/api/login", {**account.credentials, "password": "invalid password"}
            ),
            401,
        )
        self.expect(
            account.request("POST", "/api/rooms", {"name": "Missing header"}, mosco=False),
            400, 403,
        )
        self.expect(
            account.request(
                "POST", "/api/rooms", {"name": "Foreign origin"},
                headers={"Origin": "https://unrelated.invalid"},
            ),
            400, 403,
        )
        self.expect(
            account.request(
                "POST", "/api/rooms", b'{"name":"Wrong media type"}',
                headers={"Content-Type": "text/plain"},
            ),
            415,
        )
        self.assertEqual(self.expect(account.request("GET", "/api/rooms")), [])
        self.expect(
            account.request("POST", "/api/generate", {"game": "quiz", "topic": "Science"}),
            403,
        )
        cookie_header = cookie[0].split(";", 1)[0]
        self.expect(account.request("POST", "/api/logout", {}), 200, 204, json_body=False)
        self.expect(account.request("GET", "/api/me"), 401)
        self.expect(anonymous.request("GET", "/api/me", headers={"Cookie": cookie_header}), 401)
        login = self.expect(account.request("POST", "/api/login", account.credentials))
        self.assertEqual(login["id"], account.identity["id"])

    def test_parallel_rooms_and_role_authorization(self):
        first, (first_host, first_bruno) = self.teams(self.host, [[self.host], [self.bruno]])
        second, (_, second_carla) = self.teams(self.carla, [[self.guest, self.alba], [self.carla]], fixed=True)
        first_id, second_id = first["id"], second["id"]
        first = self.room_view(self.host, first_id)
        second = self.room_view(self.carla, second_id)

        self.expect(self.host.request("GET", f"/api/rooms/{second_id}"), 403)
        self.expect(self.carla.request("GET", f"/api/rooms/{first_id}"), 403)
        self.expect(self.browser().request("GET", f"/api/rooms/{first_id}"), 401)
        self.expect(self.move_request(self.host, second_id, self.payload(second, "suspend")), 403)
        self.expect(
            self.move_request(self.browser(), first_id, self.payload(first, "suspend")), 401
        )
        self.move(self.bruno, first, "start", status=403, game="quiz")
        self.move(self.bruno, first, "team", status=403, value="Unauthorized team")
        self.move(self.bruno, first, "join", status=400, teamId=second_carla)

        owned = {room["id"] for room in self.expect(self.host.request("GET", "/api/rooms"))}
        self.assertIn(first_id, owned)
        self.assertNotIn(second_id, owned)
        self.assertFalse(self.room_view(self.bruno, first_id).get("code"))
        self.assertEqual(self.room_view(self.bruno, first_id)["teamId"], first_bruno)

        first, second = self.parallel(
            lambda: self.start(self.host, first, "quiz"),
            lambda: self.start(self.carla, second, "draw"),
        )
        self.assertEqual(first["currentTeamId"], first_host)
        self.assertNotEqual(second["currentTeamId"], second_carla)
        second = self.begin_team(self.alba, second, self.carla)
        first, second = self.parallel(
            lambda: self.move(self.bruno, first, "buzz"),
            lambda: self.move(self.carla, second, "suspend"),
        )
        self.assertEqual(first["answerTeamId"], first_bruno)
        self.assertEqual(first["phase"], "answering")
        self.assertEqual(second["phase"], "suspended")
        self.assertEqual(second["game"], "draw")
        self.assertNotIn(first_host, {team["id"] for team in second["teams"]})
        self.assertEqual(self.room_view(self.host, first_id)["answerTeamId"], first_bruno)

    def test_official_transfer_and_competing_buzzes(self):
        room, (team_a, team_b) = self.teams(self.host, [[self.host, self.alba], [self.bruno]])
        room = self.move(self.host, room, "official", teamId=team_a, memberId=self.alba.identity["id"])
        self.assertEqual(team_by_id(room, team_a)["officialId"], self.alba.identity["id"])
        room = self.start(self.host, room, "quiz")
        self.move(self.host, room, "buzz", status=403)

        presses = [self.payload(room, "buzz"), self.payload(room, "buzz")]
        actors = [self.alba, self.bruno]
        replies = self.parallel(
            lambda: self.move_request(actors[0], room["id"], presses[0]),
            lambda: self.move_request(actors[1], room["id"], presses[1]),
        )
        self.assertCountEqual([reply.status for reply in replies], [200, 409])
        winner_index = next(index for index, reply in enumerate(replies) if reply.status == 200)
        loser_index = 1 - winner_index
        booked = self.expect(replies[winner_index])
        self.expect(replies[loser_index], 409)
        expected_team = (team_a, team_b)[winner_index]
        self.assertEqual(booked["answerTeamId"], expected_team)
        self.assertEqual(booked["phase"], "answering")
        refreshed = self.room_view(actors[loser_index], room["id"])
        self.assertEqual(refreshed["answerTeamId"], expected_team)
        self.assertEqual(refreshed["revision"], booked["revision"])
        replay = self.expect(self.move_request(actors[winner_index], room["id"], presses[winner_index]))
        self.assertEqual(replay["revision"], booked["revision"])
        self.assertEqual(replay["answerTeamId"], expected_team)
        self.move(actors[loser_index], refreshed, "buzz", status=403)

    def test_quiz_automatic_score_and_rotation(self):
        card = self.expect(
            self.host.request(
                "POST", "/api/cards", {
                    "game": "quiz",
                    "prompt": "Come si chiama il codice di verifica di questa scheda?",
                    "answer": "Codice " + secrets.token_hex(12),
                    "forbidden": [],
                    "frames": [],
                },
            )
        )
        self.assertTrue(card["id"])
        self.expect(
            self.host.request("POST", "/api/cards", {"game": "quiz", "prompt": "Scheda incompleta"}),
            400,
        )
        catalog = self.expect(self.host.request("GET", "/api/cards"))
        self.assertIn(card["id"], {entry["id"] for entry in catalog})
        foreign_catalog = self.expect(self.bruno.request("GET", "/api/cards"))
        self.assertNotIn(card["id"], {entry["id"] for entry in foreign_catalog})
        self.expect(self.bruno.request("DELETE", f"/api/cards/{card['id']}"), 403)
        foreign_room, _ = self.teams(self.carla, [[self.carla], [self.bruno]])
        self.move(self.carla, foreign_room, "start", status=403, game="quiz", cardId=card["id"])
        self.assertEqual(self.room_view(self.carla, foreign_room["id"])["phase"], "lobby")

        room, (team_a, team_b) = self.teams(self.host, [[self.host], [self.bruno]])
        tv = self.pair_tv(self.host, room)
        room = self.room_view(self.host, room["id"])
        self.move(
            self.host, room, "visibility", status=400, game="quiz",
            rules=[{"content": "answer", "phase": "*", "audience": "all"}],
        )
        room = self.move(
            self.host, room, "visibility", game="quiz",
            rules=[{"content": "answer", "phase": "closed", "audience": "all"}],
        )
        room = self.start(self.host, room, "quiz", rounds=1, cardId=card["id"])
        self.assertEqual(room["card"]["prompt"], card["prompt"])
        for actor in (self.host, self.bruno, tv):
            view = self.room_view(actor, room["id"])
            self.assertNotIn(card["answer"], json.dumps(view))

        room = self.move(self.bruno, room, "buzz")
        submission = self.payload(room, "submit", value=card["answer"])
        confirmations = self.parallel(
            lambda: self.move_request(self.bruno, room["id"], submission),
            lambda: self.move_request(self.bruno, room["id"], submission),
        )
        closed, duplicate = [self.expect(response) for response in confirmations]
        self.assertEqual(closed["phase"], "roundEnd")
        self.assertEqual(closed["roundOutcome"], "correct")
        self.assertIsNone(closed["proposal"])
        self.move(self.host, closed, "propose", value="wrong", status=403)
        self.move(self.bruno, closed, "accept", status=403)
        self.assertEqual(team_by_id(closed, team_a)["score"], 0)
        self.assertEqual(team_by_id(closed, team_b)["score"], 2)
        self.assertEqual([entry["amount"] for entry in closed["moves"]], [2])
        self.assertEqual(duplicate["revision"], closed["revision"])
        self.assertEqual(duplicate["moves"], closed["moves"])
        self.assertEqual(self.room_view(tv, room["id"])["card"]["answer"], card["answer"])

        self.move(self.host, closed, "start", status=400, game="quiz", cardId=card["id"])
        room = self.start(self.host, closed, "quiz")
        self.assertEqual(room["currentTeamId"], team_b)
        room = self.move(self.bruno, room, "buzz")
        finished = self.submit_correct(self.bruno, room, self.quiz["answer"])
        self.assertEqual(finished["phase"], "finished")
        self.assertEqual(team_by_id(finished, team_b)["score"], 5)
        self.assertEqual(finished["winners"], [team_b])

    def test_expired_response_and_total_clock(self):
        room, (team_a, _) = self.teams(self.host, [[self.host], [self.bruno]])
        room = self.start(self.host, room, "quiz", seconds=3, responseSeconds=1)
        # A GET can also advance a room. Wait for the worker's notifications before reading it.
        hub = SignalR(self.bruno, self.expect)
        self.addCleanup(hub.close)
        self.assertNotIn("error", hub.watch(room["id"]))

        def wait_for_revision(revision):
            hub.receive(lambda event: event.get("type") == 1
                        and event.get("target", "").lower() == "changed"
                        and event.get("arguments") == [revision])

        booked = self.move(self.host, room, "buzz")
        wait_for_revision(booked["revision"] + 1)
        timed_out = self.room_view(self.host, room["id"])
        self.assertEqual(timed_out["phase"], "feedback")
        self.assertTrue(timed_out["timedOut"])
        self.assertEqual(timed_out["remainingMs"], booked["remainingMs"])
        self.assertEqual(timed_out["responseRemainingMs"], 0)
        self.assertEqual([entry["amount"] for entry in timed_out["moves"]], [-1])
        self.move(self.host, timed_out, "submit", status=403)
        wait_for_revision(timed_out["revision"] + 1)
        active = self.after_feedback(self.bruno, timed_out)
        self.move(self.host, booked, "submit", status=409, value=self.quiz["answer"])
        wait_for_revision(active["revision"] + 1)
        active = self.room_view(self.host, room["id"])
        self.assertEqual(active["phase"], "roundEnd")
        self.assertEqual(active["remainingMs"], 0)
        self.assertEqual(team_by_id(active, team_a)["score"], -1)
        self.assertEqual([entry["amount"] for entry in active["moves"]], [-1])

    def test_morph_board_archive_and_readiness(self):
        from portraits import approve_people, assert_endpoint, assert_opening_mask, photo
        owner = self.register()
        room, _ = self.teams(owner, [[owner, self.alba], [self.bruno]])
        tv = self.pair_tv(owner, room)
        room = self.room_view(owner, room["id"])
        self.move(owner, room, "start", game="morph", status=400)
        board = dict(weights={"morph": 1}, interval=2, countdown=1, confirmation="auto")
        args = dict(board=board, rounds=1, generate=True, profile={"difficulty": 1})
        self.move(owner, room, "board", status=400, **args)
        approve_people(self, owner, ("Pietra Verde", 84, 1), ("Luna Rossa", 171, 5))
        self.move(owner, room, "board", **args)

        def wait(phase):
            end = time.monotonic() + 22
            while time.monotonic() < end:
                view = self.room_view(owner, room["id"])
                if view["phase"] == phase:
                    return view
                if view["phase"] == "boardBlocked":
                    self.fail(view["board"]["notice"])
                time.sleep(.15)
            self.fail(f"Expected {phase}, got {view['phase']}")

        for guess, seed in (("Pietra Verde", 84), ("Luna Rossa", 171)):
            view = wait("boardReady")
            self.assertIsNone(view["card"])
            self.move(self.alba, view, "confirmReady", status=403)
            partial = self.move(owner, view, "confirmReady")
            self.assertEqual(partial["phase"], "boardReady")
            self.assertIsNone(self.room_view(tv, room["id"])["card"])
            self.move(self.bruno, partial, "confirmReady")
            view = wait("playing")
            self.assertEqual(view["generationResult"]["source"], "archive")
            self.assertFalse(view["generationResult"]["requestedAI"])
            self.assertEqual(view["frameCount"], 45)
            self.move(self.alba, view, "buzz", status=403)
            view = self.move(owner, view, "buzz")
            for actor in (self.alba, self.bruno, tv):
                observed = self.room_view(actor, room["id"])
                self.assertEqual(observed["card"]["frame"], view["card"]["frame"])
                self.assertTrue(observed["card"]["frame"].startswith("data:image/png;base64,"))
                self.assertFalse(observed["card"]["answer"])
                self.assertNotIn("submit", observed["actions"])
            assert_opening_mask(self, view["card"]["frame"])
            closed = self.submit_correct(owner, view, guess)
            assert_endpoint(self, closed["card"]["frame"], photo(seed))
            self.assertEqual(closed["card"]["answer"], guess)
        self.assertEqual(closed["phase"], "finished")

    def test_morph_person_withdrawn_before_countdown(self):
        from portraits import approve_people, set_active
        owner = self.register()
        room, _ = self.teams(owner, [[owner], [self.bruno]])
        records = approve_people(self, owner, ("Primo Volto", 13, 1), ("Secondo Volto", 14, 5))
        config = dict(rounds=1, board={"weights": {"morph": 1}, "countdown": 1}, profile={"difficulty": 1})
        self.move(owner, room, "board", **config)

        def wait(phase):
            end = time.monotonic() + 10
            while time.monotonic() < end:
                view = self.room_view(owner, room["id"])
                if view["phase"] == phase:
                    return view
                time.sleep(.15)
            self.fail(f"Expected {phase}, got {view['phase']}")

        ready = wait("boardReady")
        # The second approved person must not silently replace the prepared target.
        set_active(self, owner, records["Primo Volto"], False)
        partial = self.move(owner, ready, "confirmReady")
        self.move(self.bruno, partial, "forceReady", status=403)
        forced = self.move(owner, partial, "forceReady")
        self.assertEqual(forced["phase"], "countdown")
        self.assertEqual(len(forced["board"]["readyTeamIds"]), 1)
        blocked = wait("boardBlocked")
        self.assertIsNone(blocked["card"])
        self.assertEqual(blocked["turn"], 0)
        self.assertIn("Morphing", blocked["board"]["notice"])

    def test_morph_clocks_and_single_window_exclusion(self):
        room, (team_a, team_b) = self.teams(self.host, [[self.host], [self.bruno]])
        tv = self.pair_tv(self.host, room)
        from portraits import approve_people
        approve_people(self, self.host, ("Pietra Verde", 84, 1))
        room = self.start(self.host, self.room_view(self.host, room["id"]), "morph", skip=True)
        first_frame = room["card"]["frameIndex"]
        deadline = time.monotonic() + 4
        while room["card"]["frameIndex"] == first_frame and time.monotonic() < deadline:
            time.sleep(0.10)
            room = self.room_view(self.host, room["id"])
        self.assertEqual(room["card"]["frameIndex"], first_frame + 1)
        self.assertEqual(room["card"]["frameIndex"], (45_000 - room["remainingMs"]) // 1000)
        self.assertTrue(room["card"]["frame"].startswith("data:image/"))
        self.assertNotIn("frames", room["card"])
        self.assertFalse(room["card"].get("answer"))
        first_window = room["windowNumber"]
        booked = self.move(self.bruno, room, "buzz")
        self.assertEqual(booked["answerTeamId"], team_b)
        self.assertGreater(booked["responseRemainingMs"], 0)
        self.assertLessEqual(booked["responseRemainingMs"], 12_000)
        self.assertGreater(booked["remainingMs"], booked["responseRemainingMs"])

        time.sleep(1.15)
        television = self.room_view(tv, room["id"])
        self.assertEqual(television["phase"], "answering")
        self.assertEqual(television["remainingMs"], booked["remainingMs"])
        self.assertLess(television["responseRemainingMs"], booked["responseRemainingMs"] - 700)
        self.assertEqual(television["card"]["frameIndex"], booked["card"]["frameIndex"])
        self.assertEqual(television["card"]["frame"], booked["card"]["frame"])
        self.assertFalse(television["card"].get("answer"))

        wrong = self.move(self.bruno, television, "submit", value="Tentativo")
        self.assertEqual(team_by_id(wrong, team_b)["score"], -1)
        self.assertEqual(wrong["card"]["frame"], booked["card"]["frame"])
        room = self.after_feedback(self.bruno, wrong)
        self.assertEqual(room["windowNumber"], first_window + 1)
        self.assertEqual(room["eligibleTeamIds"], [team_a])
        self.assertEqual(room["card"]["frameIndex"], booked["card"]["frameIndex"])
        self.move(self.bruno, room, "buzz", status=403)

        room = self.move(self.host, room, "buzz")
        wrong = self.move(self.host, room, "submit", value="Tentativo")
        room = self.after_feedback(self.host, wrong)
        self.assertEqual(room["windowNumber"], first_window + 2)
        self.assertEqual(room["eligibleTeamIds"], [team_b])
        self.assertEqual(self.move(self.bruno, room, "buzz")["answerTeamId"], team_b)

    def test_pause_majority_penalty_and_suspend_reconnect(self):
        room, (team_a, _, _) = self.teams(
            self.host, [[self.host], [self.bruno], [self.carla]]
        )
        room = self.start(self.host, room, "quiz", cardId=self.quiz["id"])
        frozen = self.move(self.host, room, "pause")
        self.assertEqual(frozen["phase"], "pauseVote")
        self.assertEqual(frozen["pauseVote"]["yesTeamIds"], [team_a])
        time.sleep(0.30)
        self.assertEqual(self.room_view(self.carla, room["id"])["remainingMs"], frozen["remainingMs"])
        one_no = self.move(self.bruno, frozen, "no")
        self.assertEqual(one_no["phase"], "pauseVote")
        rejection_payload = self.payload(one_no, "no")
        rejected = self.expect(self.move_request(self.carla, room["id"], rejection_payload))
        self.assertEqual(rejected["phase"], "playing")
        self.assertEqual(rejected["windowNumber"], frozen["windowNumber"])
        self.assertLessEqual(rejected["remainingMs"], frozen["remainingMs"])
        self.assertGreaterEqual(rejected["remainingMs"], frozen["remainingMs"] - 250)
        self.assertEqual(team_by_id(rejected, team_a)["score"], -1)
        duplicate = self.expect(self.move_request(self.carla, room["id"], rejection_payload))
        self.assertEqual(duplicate["moves"], rejected["moves"])
        self.assertEqual([entry["amount"] for entry in duplicate["moves"]], [-1])

        vote = self.move(self.host, rejected, "pause")
        approved = self.move(self.bruno, vote, "yes")
        self.assertEqual(approved["phase"], "paused")
        self.assertEqual(team_by_id(approved, team_a)["score"], -1)
        one_ready = self.move(self.host, approved, "resume")
        still_paused = self.move(self.bruno, one_ready, "resume")
        self.assertEqual(still_paused["phase"], "paused")
        playing = self.move(self.carla, still_paused, "resume")
        self.assertEqual(playing["phase"], "playing")
        self.assertEqual(playing["windowNumber"], room["windowNumber"])

        booked = self.move(self.host, playing, "buzz")
        self.move(self.bruno, booked, "suspend", status=403)
        suspended = self.move(self.host, booked, "suspend")
        self.assertEqual(suspended["phase"], "suspended")
        self.move(self.host, suspended, "submit", status=403, value=self.quiz["answer"])

        reconnected = self.browser()
        self.expect(reconnected.request("POST", "/api/login", self.host.credentials))
        self.expect(self.host.request("GET", "/api/me"), 401)
        self.host.cookies.clear()
        for cookie in reconnected.cookies:
            self.host.cookies.set_cookie(cookie)
        restored_from = self.room_view(reconnected, room["id"])
        self.assertEqual(restored_from["phase"], "suspended")
        self.assertEqual(restored_from["moves"], suspended["moves"])
        self.assertEqual(restored_from["remainingMs"], suspended["remainingMs"])
        self.assertEqual(restored_from["responseRemainingMs"], suspended["responseRemainingMs"])
        restored = self.move(reconnected, restored_from, "restore")
        self.assertEqual(restored["phase"], "answering")
        self.assertEqual(restored["answerTeamId"], team_a)
        closed = self.submit_correct(reconnected, restored, self.quiz["answer"])
        self.assertEqual(closed["phase"], "roundEnd")
        self.assertEqual([entry["amount"] for entry in closed["moves"]], [-1, 3])

    def test_board_without_director(self):
        self.import_cards(self.host,
                          dict(game="order", prompt="Ordina per numero di lati crescente.",
                               items=["Triangolo", "Quadrato", "Pentagono", "Esagono"],
                               explanation="I poligoni hanno tre, quattro, cinque e sei lati."),
                          dict(game="order", prompt="Ordina per grandezza crescente.",
                               items=["Millimetro", "Centimetro", "Metro", "Chilometro"],
                               explanation="Unità di lunghezza del sistema metrico."))
        room, teams = self.teams(self.host, [[self.host], [self.bruno]])
        tv = self.pair_tv(self.host, room)
        config = dict(weights={"order": 1}, interval=2, countdown=1, confirmation="all")
        room = self.move(self.host, self.room_view(self.host, room["id"]), "board",
                         board=config, rounds=1, generate=False)
        def wait(phase):
            end = time.monotonic() + 12
            while time.monotonic() < end:
                view = self.room_view(tv, room["id"])
                if view["phase"] == phase:
                    return view
                time.sleep(.15)
            self.fail(f"Expected {phase}, got {view['phase']}")
        for i, official in enumerate((self.host, self.bruno)):
            view = wait("boardReady")
            self.assertEqual(view["currentTeamId"], teams[i])
            self.assertNotIn("schedule", view["board"])
            self.assertNotIn("payload", view)
            self.assertIsNone(view["card"])
            self.assertIsNone(view["lastCard"])
            self.assertEqual(view["board"]["readyTeamIds"], [])
            first = self.move(official, view, "confirmReady", window=view["window"])
            self.assertEqual(first["phase"], "boardReady")
            self.assertEqual(first["board"]["readyTeamIds"], [teams[i]])
            self.move(official, first, "confirmReady", status=403)
            countdown = self.move(self.bruno if i == 0 else self.host, view, "confirmReady", window=view["window"])
            self.assertEqual(countdown["phase"], "countdown")
            self.assertIsNone(countdown["card"])
            view = wait("playing")
            self.assertEqual(len(view["board"]["history"]), i + 1)
            self.assertEqual(len(view["card"]["items"]), 4)
            for actor in (self.host, self.bruno):
                view = self.move(actor, view, "submit", value="1,2,3,4", window=view["window"])
            self.assertEqual(view["phase"], "finished" if i else "roundEnd")

    def test_words_roles_and_unanimous_cancellation(self):
        room, (team_a, _, _) = self.teams(
            self.host, [[self.host, self.alba], [self.bruno, self.guest], [self.carla]], fixed=True
        )
        tv = self.pair_tv(self.host, room)
        room = self.start(
            self.host, self.room_view(self.host, room["id"]), "words",
            memberId=self.alba.identity["id"],
        )
        for actor in (self.host, self.bruno, self.guest, self.carla, tv):
            waiting = self.room_view(actor, room["id"])
            self.assertNotIn("beginTeam", waiting["actions"])
            self.assertIsNone(waiting["card"])
            self.move(actor, waiting, "beginTeam", status=403, window=waiting["window"])
        self.move(self.alba, room, "pass", status=403)
        self.move(self.bruno, room, "propose", value="wrong", status=403)
        executor = room = self.begin_team(self.alba, room)
        self.assertEqual(executor["executorId"], self.alba.identity["id"])
        initial_word = executor["card"]["answer"]
        forbidden = executor["card"]["forbidden"]
        self.assertTrue(initial_word)
        self.assertTrue(forbidden)
        for actor in (self.host, self.guest, tv):
            view = self.room_view(actor, room["id"])
            self.assertFalse((view["card"] or {}).get("answer"))
            self.assertFalse((view["card"] or {}).get("forbidden"))
        for actor in (self.bruno, self.carla):
            view = self.room_view(actor, room["id"])
            self.assertEqual(view["card"]["forbidden"], forbidden)
            self.assertEqual(view["card"]["answer"], initial_word)

        self.assertEqual(room["remainingPasses"], 3)
        self.move(self.host, room, "submit", value=initial_word, status=403)
        self.move(self.guest, room, "propose", value="wrong", status=403)
        room = self.move(self.alba, room, "propose", value="correct")
        self.move(self.guest, room, "accept", status=403)
        self.move(self.host, room, "accept", status=403)
        pending = room
        room = self.move(self.bruno, room, "accept")
        self.move(self.carla, pending, "accept", status=409)
        for actor in (self.host, self.guest, tv):
            view = self.room_view(actor, room["id"])
            self.assertEqual(view["lastCard"]["answer"], initial_word)
            self.assertFalse(view["card"]["answer"])
        self.assertEqual(room["phase"], "playing")
        self.assertEqual(team_by_id(room, team_a)["score"], 1)
        final_card = self.room_view(self.alba, room["id"])
        self.assertNotIn("beginTeam", final_card["actions"])
        self.assertTrue(final_card["card"]["answer"])
        self.assertNotEqual(final_card["card"]["answer"], initial_word)
        self.assertEqual(final_card["lastCard"]["answer"], initial_word)
        scored = room["moves"][0]

        self.move(self.host, room, "cancel", status=403, value="Richiesta di prova")
        room = self.move(self.bruno, room, "cancel", value="Richiesta di prova")
        self.assertEqual(room["phase"], "playing")
        room = self.move(self.host, room, "yes")
        self.assertEqual(room["phase"], "playing")
        self.assertEqual(team_by_id(room, team_a)["score"], 1)
        self.move(self.host, room, "yes", status=403)
        room = self.move(self.carla, room, "yes")
        self.assertEqual(room["phase"], "roundEnd")
        self.assertEqual(team_by_id(room, team_a)["score"], 0)
        self.assertEqual([entry["amount"] for entry in room["moves"]], [1, -1])
        self.assertEqual(room["moves"][-1]["reverses"], scored["id"])

    def test_mime_waits_for_executor_and_preserves_verdict(self):
        owner = self.register()
        self.import_cards(owner, FIXTURE_MIME)
        room, _ = self.teams(owner, [[owner, self.alba], [self.bruno]], fixed=True)
        ready = self.start(owner, room, "mime", memberId=self.alba.identity["id"])
        self.assertNotIn(FIXTURE_MIME["answer"], json.dumps(ready))
        self.move(owner, ready, "beginTeam", status=403, window=ready["window"])
        self.move(self.bruno, ready, "beginTeam", status=403, window=ready["window"])
        self.move(owner, ready, "submit", status=403, value=FIXTURE_MIME["answer"])
        self.move(self.alba, ready, "beginTeam", status=400, window=ready["window"], value="sheet")
        playing = self.begin_team(self.alba, ready)
        self.assertEqual(playing["card"]["answer"], FIXTURE_MIME["answer"])
        for actor in (owner, self.bruno):
            self.assertNotIn(FIXTURE_MIME["answer"], json.dumps(self.room_view(actor, room["id"])))
        self.move(owner, playing, "answered", status=403, window=playing["window"])
        self.move(owner, playing, "submit", value=FIXTURE_MIME["answer"], status=403)
        verdict = self.move(self.alba, playing, "answered", window=playing["window"])
        self.assertEqual(self.room_view(self.bruno, room["id"])["card"]["answer"], FIXTURE_MIME["answer"])
        self.assertNotIn(FIXTURE_MIME["answer"], json.dumps(self.room_view(owner, room["id"])))
        resumed = self.move(self.bruno, verdict, "reject", window=verdict["window"])
        self.assertEqual(resumed["phase"], "playing")
        self.assertNotIn(FIXTURE_MIME["answer"], json.dumps(resumed))
        next_verdict = self.move(self.alba, resumed, "answered", window=resumed["window"])
        closed = self.move(self.bruno, next_verdict, "accept", window=next_verdict["window"])
        self.assertEqual(closed["phase"], "roundEnd")
        self.assertEqual(closed["roundOutcome"], "correct")

    def test_draw_and_mime_require_teammates_in_fixed_rosters_and_new_turn_gate(self):
        owner = self.register()
        self.import_cards(owner, FIXTURE_DRAW, dict(game="draw", answer="Una fontana"),
                          FIXTURE_MIME, dict(game="mime", answer="Lavare i piatti"))
        solo, _ = self.teams(owner, [[owner], [self.bruno, self.carla]], fixed=True)
        incomplete, _ = self.teams(owner, [[owner, self.alba], [self.bruno]], fixed=True)
        for game in ("draw", "mime"):
            self.move(owner, solo, "start", game=game, status=400)
            self.move(owner, incomplete, "start", game=game, memberId=self.bruno.identity["id"], status=400)
            self.move(owner, incomplete, "board", rounds=1, board={"weights": {game: 1}}, status=400)
            self.assertEqual(self.room_view(owner, incomplete["id"])["phase"], "lobby")
        captain = self.start(owner, incomplete, "mime", memberId=owner.identity["id"])
        self.assertEqual(captain["executorId"], owner.identity["id"])
        self.assertIn("beginTeam", captain["actions"])
        self.assertIsNone(captain["card"])
        room, _ = self.teams(owner, [[owner, self.alba], [self.bruno, self.carla]], fixed=True)
        ready = self.start(owner, room, "draw", seconds=25)
        paused = self.move(owner, ready, "suspend")
        self.assertIsNone(self.room_view(self.alba, room["id"])["card"])
        self.move(self.alba, paused, "beginTeam", status=403, window=paused["window"])
        ready = self.move(owner, paused, "restore")
        self.assertEqual(ready["remainingMs"], 25000)
        first = self.begin_team(self.alba, ready)
        claim = self.move(self.alba, first, "answered", window=first["window"])
        closed = self.move(self.bruno, claim, "accept", window=claim["window"])
        self.assertNotIn("repeat", self.room_view(owner, room["id"])["actions"])
        next_ready = self.start(owner, closed, "draw", seconds=25)
        self.assertEqual(next_ready["remainingMs"], 25000)
        self.assertIsNone(next_ready["lastCard"])
        self.move(self.alba, next_ready, "beginTeam", status=403, window=next_ready["window"])
        second = self.begin_team(self.carla, next_ready)
        self.assertNotEqual(first["card"]["answer"], second["card"]["answer"])

    def test_drawing_waits_without_expiring_then_times_out(self):
        room, (team, _) = self.teams(self.host, [[self.host, self.alba], [self.bruno]], fixed=True)
        ready = self.start(self.host, room, "draw", seconds=1)
        time.sleep(1.15)
        waiting = self.room_view(self.host, room["id"])
        self.assertEqual(waiting["phase"], "teamReady")
        self.assertEqual(waiting["remainingMs"], 1000)
        self.assertIsNone(waiting["card"])
        active = self.begin_team(self.alba, ready)
        time.sleep(1.15)
        closed = self.room_view(self.host, room["id"])
        self.assertEqual(closed["phase"], "roundEnd")
        self.assertEqual(closed["roundOutcome"], "timeout")
        self.assertEqual(team_by_id(closed, team)["score"], 0)
        self.assertIsNone(closed["proposal"])
        self.move(self.alba, active, "answered", status=409, window=active["window"])
        self.move(self.alba, closed, "answered", status=403, window=closed["window"])

    def test_drawing_and_read_only_television(self):
        room, (team_a, _, _) = self.teams(
            self.host, [[self.host, self.alba], [self.bruno, self.guest], [self.carla]], fixed=True
        )
        other = self.create_room(self.carla)
        tv = self.pair_tv(self.host, room, unauthorised=self.bruno)
        self.expect(tv.request("GET", f"/api/rooms/{other['id']}"), 403)
        self.expect(tv.request("POST", "/api/enter", {"code": other["code"]}), 403)
        self.expect(tv.request("POST", "/api/rooms", {"name": "TV cannot host"}), 403)
        self.expect(tv.request("GET", "/api/cards"), 403)
        self.expect(
            tv.request("POST", f"/api/rooms/{room['id']}/device", {"teamId": team_a}), 403
        )
        ready = self.start(
            self.host, self.room_view(self.host, room["id"]), "draw",
            memberId=self.alba.identity["id"],
        )
        actors = (self.host, self.alba, self.bruno, self.guest, self.carla, tv)
        secret = FIXTURE_DRAW["answer"]
        for actor in actors:
            view = self.room_view(actor, room["id"])
            self.assertIsNone(view["card"])
            self.assertNotIn(secret, json.dumps(view))
            self.assertEqual("beginTeam" in view["actions"], actor is self.alba)
            if actor is not self.alba:
                self.move(actor, view, "beginTeam", status=403, window=view["window"])
        self.move(self.host, ready, "answered", status=403, window=ready["window"])
        self.move(self.alba, ready, "beginTeam", status=400, window=ready["window"], value="invalid")
        self.expect(self.move_request(tv, room["id"], self.payload(ready, "suspend")), 403)
        playing = self.begin_team(self.alba, ready)
        self.assertEqual(playing["card"]["answer"], secret)
        self.assertEqual(playing["drawingMemberId"], "")
        self.move(self.alba, playing, "beginTeam", status=403, window=playing["window"])

        def check_privacy(phase):
            for actor in actors:
                view = self.room_view(actor, room["id"])
                self.assertEqual(view["phase"], phase)
                if actor is self.alba or (phase == "verdict" and actor in (self.bruno, self.carla)):
                    self.assertEqual(view["card"]["answer"], secret)
                else:
                    self.assertNotIn(secret, json.dumps(view))
                    self.assertFalse((view["card"] or {}).get("answer"))
                self.assertTrue({"submit", "propose", "stroke", "undo", "clear"}.isdisjoint(view["actions"]))
                self.assertFalse(view["submission"])
                self.assertEqual(view["strokes"], [])
                if actor is tv:
                    self.assertEqual(view["actions"], [])
                    self.assertFalse(view.get("code"))
                    self.assertFalse(view["isOwner"])

        # Paper is the default. No participant can submit digital strokes.
        check_privacy("playing")
        for actor in actors:
            view = self.room_view(actor, room["id"])
            self.assertEqual("answered" in view["actions"], actor is self.alba)
            if actor is not self.alba:
                self.move(actor, view, "answered", status=403, window=view["window"])
            self.move(actor, view, "stroke", status=403, value="[[0.12,0.25],[0.8,0.95]]")
        for action in ("clear", "undo"):
            self.move(self.alba, playing, action, status=403)
        self.move(self.host, playing, "submit", status=403, value=secret)
        self.move(self.host, playing, "propose", status=403, value="correct")

        proposed = self.move(self.alba, playing, "answered", window=playing["window"])
        self.assertEqual(proposed["proposal"]["value"], "correct")
        check_privacy("verdict")
        self.move(self.bruno, proposed, "propose", status=403, value="wrong")
        for actor in (self.host, self.alba, self.guest, tv):
            for action in ("accept", "reject"):
                self.move(actor, proposed, action, status=403, window=proposed["window"])
        for official in (self.bruno, self.carla):
            actions = self.room_view(official, room["id"])["actions"]
            self.assertTrue({"accept", "reject"}.issubset(actions))
        old_consent = self.payload(proposed, "accept", window=proposed["window"])
        time.sleep(.25)
        self.assertEqual(self.room_view(tv, room["id"])["remainingMs"], proposed["remainingMs"])
        resumed = self.move(self.bruno, proposed, "reject", window=proposed["window"])
        self.assertEqual(resumed["phase"], "playing")
        self.assertIsNone(resumed["proposal"])
        self.assertEqual(resumed["moves"], [])
        check_privacy("playing")
        time.sleep(.15)
        newer = self.move(self.alba, resumed, "answered", window=resumed["window"])
        self.assertLess(newer["remainingMs"], proposed["remainingMs"])
        self.assertGreater(newer["proposal"]["version"], proposed["proposal"]["version"])
        self.expect(self.move_request(self.carla, room["id"], old_consent), 409)
        # A single opposing captain suffices even with three teams.
        approval = self.payload(newer, "accept", window=newer["window"])
        confirmations = self.parallel(
            lambda: self.move_request(self.carla, room["id"], approval),
            lambda: self.move_request(self.carla, room["id"], approval),
        )
        closed, duplicate = [self.expect(response) for response in confirmations]
        self.assertEqual(duplicate["revision"], closed["revision"])
        self.assertEqual(duplicate["moves"], closed["moves"])
        self.assertEqual(closed["phase"], "roundEnd")
        self.move(self.bruno, newer, "reject", status=409, window=newer["window"])
        self.assertEqual(closed["roundOutcome"], "correct")
        self.assertEqual(len(closed["moves"]), 1)
        self.assertEqual(team_by_id(closed, team_a)["score"], 3)
        self.assertEqual(self.room_view(tv, room["id"])["card"]["answer"], secret)

    def test_independent_session_limits_behind_one_ip(self):
        # Both sessions share localhost. Neither can call a real model in this fixture.
        one, two = self.register(), self.register()
        body = {"game": "quiz", "topic": "Test"}
        for _ in range(12):
            self.expect(one.request("POST", "/api/generate", body), 403)
        self.expect(one.request("POST", "/api/generate", body), 429)
        self.expect(two.request("POST", "/api/generate", body), 403)

    def test_party_simultaneous_order_and_device_fallback(self):
        owner = self.host
        room, (a, b, c) = self.teams(owner, [[owner], [self.bruno], [self.carla]])
        tv = self.pair_tv(owner, room)
        imported = self.expect(owner.request("POST", "/api/cards", {
            "game": "order", "prompt": "Ordina per distanza crescente dal Sole.",
            "items": ["Mercurio", "Venere", "Terra", "Marte"],
            "answer": "Mercurio → Venere → Terra → Marte",
            "explanation": "Primi quattro pianeti del Sistema solare."
        }))
        playing = self.start(owner, self.room_view(owner, room["id"]), "order", cardId=imported["id"], seconds=60)
        canonical = imported["items"]
        options = playing["card"]["items"]
        self.assertNotEqual(canonical, options)
        self.assertEqual(playing["card"]["answer"], "")
        self.assertEqual(playing["simultaneousResults"], [])
        self.assertNotIn("buzz", playing["actions"])
        self.assertIn("submit", playing["actions"])
        self.assertEqual(self.room_view(tv, room["id"])["card"]["items"], options)
        order = ",".join(str(options.index(item) + 1) for item in canonical)
        self.move(owner, playing, "submit", value=order, window="old-window", status=409)
        self.move(owner, playing, "submit", value="1,1,1,1", window=playing["window"], status=400)
        responses = self.parallel(
            lambda: self.move_request(owner, room["id"], self.payload(playing, "submit", window=playing["window"], value=order)),
            lambda: self.move_request(self.bruno, room["id"], self.payload(playing, "submit", window=playing["window"], value=order)))
        for response in responses:
            self.expect(response)
        hidden = self.room_view(tv, room["id"])
        self.assertEqual(hidden["submittedCount"], 2)
        self.assertEqual(hidden["simultaneousResults"], [])
        self.assertEqual(hidden["submission"], "")
        self.assertEqual(hidden["card"]["answer"], "")
        self.assertTrue(all(team["score"] == 0 for team in hidden["teams"]))
        self.move(owner, hidden, "submit", value=order, window=hidden["window"], status=403)
        wrong = ",".join(reversed(order.split(",")))
        closed = self.move(self.carla, hidden, "submit", value=wrong, window=hidden["window"])
        self.assertEqual(closed["phase"], "roundEnd")
        self.assertEqual(closed["card"]["answer"], imported["answer"])
        self.assertEqual([team_by_id(closed, x)["score"] for x in (a, b, c)], [3, 3, 0])
        self.assertEqual(len(closed["simultaneousResults"]), 3)

        offline, (team, _) = self.teams(owner, [[owner], [self.bruno]])
        self.import_cards(owner, dict(game="guillotine", answer="Bianco",
                                     items=["Neve", "Vino", "Bandiera", "Capelli", "Foglio"],
                                     explanation="Neve bianca, vino bianco, bandiera bianca, capelli bianchi e foglio bianco."))
        reg = self.expect(owner.request("POST", "/api/controllers", {"name": "Offline-" + secrets.token_hex(4)}))
        self.expect(owner.request("POST", f"/api/rooms/{offline['id']}/device",
                                  {"teamId": team, "controllerId": reg["id"]}))
        stage = self.start(owner, self.room_view(owner, offline["id"]), "guillotine")
        self.assertIn(team, stage["deviceTeams"])
        self.assertNotIn(team, stage["activeDeviceTeams"])
        self.assertIn("buzz", stage["actions"])
        self.assertEqual(len(stage["card"]["items"]), 5)
        self.assertEqual(stage["card"]["answer"], "")
        booked = self.move(owner, stage, "buzz")
        self.assertEqual(booked["answerTeamId"], team)
        device = self.browser()
        auth = {"Authorization": "Bearer " + reg["token"]}
        state = self.expect(device.request("GET", "/api/device", headers=auth))
        self.assertFalse(state["armed"])
        self.expect(device.request("POST", "/api/device", {"window": state["window"], "requestId": random_id()},
                                   headers=auth, mosco=False), 409)
        closed = self.submit_correct(owner, booked, "Bianco")
        self.assertEqual(team_by_id(closed, team)["score"], 3)
        self.expect(owner.request("POST", f"/api/controllers/{reg['id']}/revoke", {}))

    def test_controller_inventory_transfer_and_delayed_press(self):
        owner = self.host
        first, (a, _) = self.teams(owner, [[owner], [self.bruno]])
        second, (b, _) = self.teams(owner, [[owner], [self.bruno]])
        one = f"/api/rooms/{first['id']}/device"
        two = f"/api/rooms/{second['id']}/device"
        device = self.browser()
        name = {"name": "Rosso"}
        reg = self.expect(owner.request("POST", "/api/controllers", name))
        self.expect(owner.request("POST", "/api/controllers", name), 409)
        auth = {"Authorization": "Bearer " + reg["token"]}
        revoke = f"/api/controllers/{reg['id']}/revoke"

        def status():
            return self.expect(device.request("GET", "/api/device", headers=auth))

        def bind(url, team):
            return owner.request("POST", url, {"teamId": team, "controllerId": reg["id"]})

        def press(window):
            return device.request("POST", "/api/device", {"window": window, "requestId": random_id()},
                                  headers=auth, mosco=False)

        self.assertFalse(status()["armed"])
        self.assertNotIn("controllers", self.room_view(self.bruno, first["id"]))
        inventory = self.room_view(owner, first["id"])["controllers"]
        self.assertTrue(next(c for c in inventory if c["id"] == reg["id"])["online"])
        self.assertNotIn(reg["token"], json.dumps(inventory))
        self.expect(self.bruno.request("POST", revoke, {}), 403)
        foreign = self.create_room(self.bruno)
        foreign = self.move(self.bruno, foreign, "team", value="Terza")
        self.expect(self.bruno.request("POST", f"/api/rooms/{foreign['id']}/device",
                    {"teamId": foreign["teams"][0]["id"], "controllerId": reg["id"]}), 403)

        # A match ending in the lobby must release the controller without revoking it.
        lobby = self.create_room(owner)
        lobby = self.move(owner, lobby, "team", value="Prova")
        self.expect(bind(f"/api/rooms/{lobby['id']}/device", lobby["teams"][0]["id"]))
        closed = self.move(owner, self.room_view(owner, lobby["id"]), "finish")
        self.assertEqual(closed["deviceTeams"], [])
        self.assertEqual(status()["mode"], "idle")

        self.expect(bind(one, a))
        self.expect(bind(two, b), 409)
        first = self.start(owner, self.room_view(owner, first["id"]), "quiz")
        stale = status()["window"]
        self.assertNotIn("buzz", first["actions"])
        self.expect(bind(one + "/revoke", a))
        self.assertIn("buzz", self.room_view(owner, first["id"])["actions"])
        self.expect(press(stale), 409)
        self.expect(bind(two, b))
        second = self.start(owner, self.room_view(owner, second["id"]), "quiz")
        current = status()["window"]
        self.assertNotEqual(stale, current)
        self.expect(press(stale), 409)
        self.assertTrue(self.expect(press(current))["won"])
        self.assertEqual(self.room_view(owner, second["id"])["answerTeamId"], b)
        self.expect(owner.request("POST", revoke, {}))
        self.expect(device.request("GET", "/api/device", headers=auth), 401)
        self.assertNotIn(b, self.room_view(owner, second["id"])["deviceTeams"])

    def test_device_buzz_response_timer_and_revocation(self):
        room, (team_a, team_b) = self.teams(self.host, [[self.host], [self.bruno, self.alba]], fixed=True)
        room_id = room["id"]
        associate = f"/api/rooms/{room_id}/device"
        revoke = f"{associate}/revoke"
        device = self.browser()
        self.expect(self.bruno.request("POST", associate, {"teamId": team_a}), 403)
        self.expect(self.host.request("GET", "/api/device"), 401)

        def enroll(team_id):
            token = self.expect(self.host.request("POST", associate, {"teamId": team_id}))["token"]
            self.assertTrue(token)
            return {"Authorization": f"Bearer {token}"}

        first_token = enroll(team_a)
        idle = self.expect(device.request("GET", "/api/device", headers=first_token))
        self.assertEqual(idle["mode"], "idle")
        self.assertFalse(idle["armed"])
        self.expect(device.request("GET", f"/api/rooms/{room_id}", headers=first_token), 401)
        room = self.room_view(self.host, room_id)
        self.assertIn(team_a, room["deviceTeams"])
        room = self.start(self.host, room, "quiz", cardId=self.quiz["id"])
        self.assertNotIn("buzz", room["actions"])
        self.move(self.host, room, "buzz", status=403)
        status = self.expect(device.request("GET", "/api/device", headers=first_token))
        self.assertEqual(status["mode"], "buzz")
        self.assertTrue(status["armed"])
        self.assertEqual(status["window"], room["window"])
        self.assertEqual(set(status), {"mode", "remainingMs", "armed", "won", "window"})

        def press(headers, window, request_id=None):
            return device.request(
                "POST", "/api/device",
                {"window": window, "requestId": request_id or random_id()},
                headers=headers, mosco=False,
            )

        self.expect(press(first_token, "previous-window"), 409)
        button_id = random_id()
        pressed = self.expect(press(first_token, status["window"], button_id))
        self.assertTrue(pressed["won"])
        self.assertEqual(pressed["mode"], "response")
        booked = self.room_view(self.bruno, room_id)
        self.assertEqual(booked["answerTeamId"], team_a)
        self.assertEqual(booked["phase"], "answering")
        replay = self.expect(press(first_token, status["window"], button_id))
        self.assertEqual(replay, pressed)
        self.assertEqual(self.room_view(self.host, room_id)["revision"], booked["revision"])
        self.expect(press(first_token, status["window"]), 409)

        self.assertFalse(pressed["armed"])
        self.assertGreater(pressed["remainingMs"], 0)
        self.expect(press(first_token, pressed["window"]), 409)
        closed = self.submit_correct(self.host, booked, self.quiz["answer"])
        self.assertEqual(closed["phase"], "roundEnd")
        self.assertEqual(team_by_id(closed, team_a)["score"], 3)
        self.expect(self.bruno.request("POST", revoke, {"teamId": team_a}), 403)
        self.expect(self.host.request("POST", revoke, {"teamId": team_a}), json_body=False)
        self.expect(device.request("GET", "/api/device", headers=first_token), 401)
        self.expect(press(first_token, pressed["window"]), 401)
        second_token = enroll(team_b)
        room = self.start(self.host, self.room_view(self.host, room_id), "draw")
        waiting = self.expect(device.request("GET", "/api/device", headers=second_token))
        self.assertEqual(waiting["mode"], "idle")
        self.assertFalse(waiting["armed"])
        room = self.begin_team(self.alba, room, self.host)
        self.assertNotIn(team_a, room["deviceTeams"])
        self.assertIn(team_b, room["deviceTeams"])
        self.assertEqual(room["currentTeamId"], team_b)
        timer = self.expect(device.request("GET", "/api/device", headers=second_token))
        self.assertEqual(timer["mode"], "timer")
        self.assertFalse(timer["armed"])
        self.assertGreater(timer["remainingMs"], 0)
        self.expect(press(second_token, timer["window"]), 409)
        self.move(self.alba, room, "answered", window=room["window"])
        self.assertEqual(self.room_view(self.host, room_id)["phase"], "verdict")

    def test_signalr_authorization_and_revision_notifications(self):
        room, _ = self.teams(self.host, [[self.host], [self.bruno]])
        foreign = self.create_room(self.carla)
        tv = self.pair_tv(self.host, room)
        negotiate = "/hub/negotiate?negotiateVersion=1"
        self.expect(
            self.browser().request("POST", negotiate, {}, headers={"Origin": self.base_url}),
            401, json_body=False,
        )
        self.expect(
            self.host.request(
                "POST", negotiate, {}, headers={"Origin": "https://unrelated.invalid"}
            ),
            403, json_body=False,
        )

        player_hub = SignalR(self.bruno, self.expect)
        self.addCleanup(player_hub.close)
        tv_hub = SignalR(tv, self.expect)
        self.addCleanup(tv_hub.close)
        for connection in (player_hub, tv_hub):
            self.assertIn("error", connection.watch(foreign["id"]))
            self.assertNotIn("error", connection.watch(room["id"]))
        playing = self.start(self.host, self.room_view(self.host, room["id"]), "quiz")
        for connection in (player_hub, tv_hub):
            changed = connection.receive(
                lambda message: message.get("type") == 1
                and message.get("target", "").lower() == "changed"
            )
            self.assertEqual(changed["arguments"], [playing["revision"]])
        self.assertEqual(self.room_view(tv, room["id"])["revision"], playing["revision"])

    @staticmethod
    def checkpoint_fields(room):
        fields = (
            "id", "revision", "phase", "game", "teams", "members", "currentTeamId",
            "answerTeamId", "windowNumber", "remainingMs", "responseRemainingMs",
            "proposal", "moves", "resumeTeamIds", "card",
        )
        return {key: room[key] for key in fields}

    def prepare_checkpoint(self, path, credentials):
        owner = self.browser()
        owner.identity = self.expect(owner.request("POST", "/api/register", credentials))
        self.import_cards(owner, *(fixture_quiz(i) for i in range(1, 5)))
        opponent = self.register()
        room, (owner_team, _) = self.teams(owner, [[owner], [opponent]])
        from portraits import approve_people
        approve_people(self, owner, ("Pietra Verde", 84, 1))
        room = self.start(owner, room, "morph")
        room = self.move(owner, room, "buzz")
        suspended = self.move(owner, room, "suspend")
        self.assertEqual(suspended["phase"], "suspended")
        running, _ = self.teams(owner, [[owner], [opponent]])
        running = self.start(owner, running, "quiz", seconds=90)
        automatic, _ = self.teams(owner, [[owner], [opponent]])
        automatic = self.move(owner, automatic, "board", rounds=2,
                              board={"weights":{"quiz":1},"confirmation":"auto","countdown":1})
        deadline = time.monotonic() + 10
        while automatic["phase"] != "playing" and time.monotonic() < deadline:
            time.sleep(.15)
            automatic = self.room_view(owner, automatic["id"])
            if automatic["phase"] == "boardReady":
                first = self.move(owner, automatic, "confirmReady")
                self.move(opponent, first, "confirmReady")
        self.assertEqual(automatic["phase"], "playing")
        with path.open("x", encoding="utf-8") as file:
            json.dump(
                {"baseUrl": self.base_url, "ownerTeam": owner_team,
                 "running": running["id"], "automatic": automatic["id"],
                 "board": automatic["board"], "view": self.checkpoint_fields(suspended)},
                file,
                indent=2,
            )

    def verify_checkpoint(self, path, credentials):
        checkpoint = json.loads(path.read_text(encoding="utf-8"))
        self.assertEqual(checkpoint["baseUrl"], self.base_url)
        owner = self.browser()
        self.expect(owner.request("POST", "/api/login", credentials))
        board = self.room_view(owner, checkpoint["automatic"])
        self.assertEqual(board["phase"], "suspended")
        self.assertEqual(board["board"], checkpoint["board"])
        board = self.move(owner, board, "restore")
        self.assertEqual(board["phase"], "playing")
        self.assertEqual(board["turn"], 1)
        self.assertEqual(board["board"], checkpoint["board"])
        technical = self.room_view(owner, checkpoint["running"])
        self.assertEqual(technical["phase"], "suspended")
        self.assertGreater(technical["remainingMs"], 0)
        time.sleep(0.3)
        restored_game = self.move(owner, technical, "restore")
        self.assertEqual(restored_game["phase"], "playing")
        self.assertLessEqual(restored_game["remainingMs"], technical["remainingMs"])
        self.assertEqual(restored_game["moves"], [])
        snapshot = checkpoint["view"]
        suspended = self.room_view(owner, snapshot["id"])
        self.assertEqual(self.checkpoint_fields(suspended), snapshot)
        restored = self.move(owner, suspended, "restore")
        self.assertEqual(restored["phase"], "answering")
        self.assertEqual(restored["answerTeamId"], checkpoint["ownerTeam"])
        self.assertEqual(restored["remainingMs"], snapshot["remainingMs"])
        final = self.submit_correct(owner, restored, "Pietra Verde")
        self.assertEqual(final["phase"], "roundEnd")
        self.assertEqual(team_by_id(final, checkpoint["ownerTeam"])["score"], 3)


def main():
    parser = argparse.ArgumentParser(description="MoscoGame local HTTPS integration tests")
    parser.add_argument("--base-url", default="https://localhost:8443")
    parser.add_argument("--ca-file", help="Trust this local CA or self-signed PEM certificate")
    checkpoint = parser.add_mutually_exclusive_group()
    checkpoint.add_argument("--prepare-checkpoint", type=Path)
    checkpoint.add_argument("--verify-checkpoint", type=Path)
    parser.add_argument("tests", nargs="*", help="Optional unittest test names to run")
    args = parser.parse_args()

    try:
        MoscoGameIntegration.base_url = loopback_origin(args.base_url)
    except ValueError as error:
        parser.error(str(error))
    MoscoGameIntegration.ca_file = args.ca_file
    if args.prepare_checkpoint or args.verify_checkpoint:
        try:
            credentials = {
                "name": os.environ["MOSCO_CHECKPOINT_NAME"],
                "password": os.environ["MOSCO_CHECKPOINT_PASSWORD"],
            }
        except KeyError:
            parser.error("set MOSCO_CHECKPOINT_NAME and MOSCO_CHECKPOINT_PASSWORD")
        fixture = MoscoGameIntegration()
        if args.prepare_checkpoint:
            if args.prepare_checkpoint.exists():
                parser.error("--prepare-checkpoint needs a new path")
            fixture.prepare_checkpoint(args.prepare_checkpoint, credentials)
            print("Created suspended match checkpoint.")
        else:
            fixture.verify_checkpoint(args.verify_checkpoint, credentials)
            print("Verified and restored suspended match checkpoint.")
        return 0

    suite = unittest.defaultTestLoader
    tests = suite.loadTestsFromNames(args.tests, sys.modules[__name__]) if args.tests else (
        suite.loadTestsFromTestCase(MoscoGameIntegration)
    )
    result = unittest.TextTestRunner(verbosity=2).run(tests)
    return 0 if result.wasSuccessful() else 1


if __name__ == "__main__":
    sys.exit(main())
