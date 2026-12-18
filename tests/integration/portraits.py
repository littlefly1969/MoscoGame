"""Only an approved person with a photo can be the target of a Morphing turn."""
import argparse
import base64
import json
import struct
import time
import zlib

from chatlink import Connector, PROFILE
from run import MoscoGameIntegration, loopback_origin, team_by_id


API = "/api/portraits"
POINTS = [[150, 166], [330, 166], [240, 240], [240, 315], [240, 404]]
POLICY = {"penaltyPoints": 2, "skipWindows": 1, "finalSeconds": 5, "readmitFinal": True}


def photo(seed):
    # Synthetic tiled gradients. No real people, external assets or metadata.
    rgb = bytearray()
    for y in range(480):
        for x in range(0, 480, 8):
            rgb.extend(bytes(((x + seed) % 256, (y + 3 * seed) % 256, ((x ^ y) + 7 * seed) % 256)) * 8)
    return {"source": "Prova sintetica locale", "license": "CC0", "points": POINTS,
            "rgb": base64.b64encode(rgb).decode("ascii"), "consent": True}


def approve_people(case, owner, *subjects, link=None):
    """Prepare a batch via the normal organiser and connector APIs, with no external model."""
    link = link or Connector(case, owner)
    case.assertIsNone(link.poll())
    root = "/api/people"
    options = dict(scope="private", target=len(subjects), category="Teatro", nationality="Italia",
                   era="Anni 90", model="", difficulty=0, instructions="", topic="Teatro", audience="Adulti")
    case.expect(owner.request("POST", root, options))
    people = {name: dict(name=name, aliases=[f"Alias {name}"], category="Teatro", nationality="Italia",
                        era="Anni 90", profession="Attore", difficulty=difficulty, biography="Attore di teatro",
                        birthYear=1961, works=[], facts=["Ha diretto uno spettacolo."],
                        clues=["Uno", "Due", "Tre", "Quattro", "Cinque"])
              for name, _, difficulty in subjects}
    for _ in range(150):
        if job := link.poll():
            break
        time.sleep(.1)
    else:
        case.fail("No people request was issued")
    case.assertEqual(job["game"], "people")
    case.assertEqual(job["people"]["count"], len(people))
    link.result(job, {"people": list(people.values())})
    for _ in range(180):
        drafts = case.expect(owner.request("GET", root))["drafts"]
        if len(drafts) == len(people) and all(row["state"] != "search" for row in drafts):
            break
        time.sleep(.1)
    else:
        case.fail("The synthetic portraits did not reach review")
    for name, seed, _ in subjects:
        draft = next(row for row in drafts if row["name"] == name)
        body = dict(action="approve", revision=draft["revision"], sheet=people[name], photo=photo(seed))
        case.expect(owner.request("POST", root + "/draft/" + draft["id"], body))
    approved = case.expect(owner.request("GET", root + "/approved"))
    return {row["name"]: row for row in approved if row["name"] in people}


def set_active(case, owner, person, active, status=200):
    path = "/api/people/approved/" + person["id"] + "/status"
    return case.expect(owner.request("POST", path, {"active": active}), status)


def decode_frame(case, data_url):
    # Decode the server's 8-bit RGB PNG with Sub row filter, independent of the C# renderer.
    image = base64.b64decode(data_url.split(",", 1)[1], validate=True)
    case.assertEqual(image[:8], b"\x89PNG\r\n\x1a\n")
    case.assertEqual(struct.unpack_from(">IIBB", image, 16), (480, 480, 8, 2))
    start = 8
    stream = bytearray()
    while start < len(image):
        length, kind = struct.unpack_from(">I4s", image, start)
        if kind == b"IDAT":
            stream.extend(image[start + 8:start + 8 + length])
        start += 12 + length
    rows = bytearray(zlib.decompress(stream))
    case.assertEqual(len(rows), 480 * 1441)
    rgb = bytearray()
    for row in range(480):
        offset = row * 1441
        case.assertEqual(rows[offset], 1)
        for i in range(offset + 4, offset + 1441):
            rows[i] = (rows[i] + rows[i - 3]) % 256
        rgb.extend(rows[offset + 1:offset + 1441])
    return rgb


def assert_endpoint(case, data_url, original):
    case.assertTrue(decode_frame(case, data_url) == base64.b64decode(original["rgb"]),
                    "Unexpected endpoint pixels")


def assert_neutral(case, frame):
    # Independent check of the fixed neutral illustration, including both eyes and mouth.
    rgb = decode_frame(case, frame)
    for x, y, colour in [(0, 0, (29, 20, 46)), (240, 120, (114, 81, 199)),
                         (157, 177, (255, 230, 108)), (323, 177, (255, 230, 108)),
                         (240, 253, (255, 230, 108)), (240, 317, (255, 230, 108))]:
        offset = (480 * y + x) * 3
        case.assertEqual(tuple(rgb[offset:offset+3]), colour)


def exercise(case):
    expect = case.expect
    owner, opponent = case.register(), case.register()
    room, (red, blue) = case.teams(owner, [[owner], [opponent]])
    second, _ = case.teams(owner, [[owner], [opponent]])
    tv = case.pair_tv(owner, room)
    guest = case.browser()
    expect(guest.request("POST", "/api/guest", {"code": room["code"], "name": "Faro"}))
    by_room = API + "?forGame=true&roomId=" + room["id"]
    expect(case.browser().request("GET", API), 401)
    for actor in (guest, tv, opponent):
        expect(actor.request("GET", by_room), 403)

    personal, selected = photo(84), photo(171)
    trial = {"points": [[x + 27, y - 9] for x, y in POINTS], "rgb": personal["rgb"]}

    def preview(data, code=200):
        return expect(owner.request("POST", "/api/people/preview", data), code)

    for change in ({"rgb": personal["rgb"][:-4]}, {"points": POINTS[:-1]},
                   {"points": [[480, 166], *POINTS[1:]]}):
        preview({**trial, **change}, 400)
    frames = preview(trial)["frames"]
    case.assertEqual(len(frames), 10)
    case.assertEqual(len(set(frames)), 10)
    case.assertTrue(frames == preview(trial)["frames"], "Non-deterministic sequence")
    neutral = "data:image/png;base64," + frames[0]
    assert_neutral(case, neutral)
    assert_endpoint(case, "data:image/png;base64," + frames[-1], personal)
    # A preview never adds a face to the game.
    case.assertFalse(expect(owner.request("GET", by_room))["items"])
    case.move(owner, room, "start", game="morph", status=400)

    connector = Connector(case, owner)
    records = approve_people(case, owner, ("Stella Verde", 84, 5), ("Luna Rossa", 171, 1), link=connector)
    case.assertFalse(expect(opponent.request("GET", API))["items"])
    catalog = expect(owner.request("GET", by_room))["items"]
    case.assertEqual(len(catalog), 2)
    for row in catalog:
        case.assertTrue(row["personKey"] and row["available"] and row["mine"])
        case.assertFalse({"rgb", "points", "aliases", "source", "license"} & row.keys())
    for name in records:
        case.assertNotIn(name, json.dumps(catalog))
    set_active(case, opponent, records["Luna Rossa"], False, 403)
    # Obsolete launch controls must never bypass the neutral start and approved-person selection.
    for field, value in (("maskId", "custom"), ("morphImports", True), ("portraitConsent", True), ("portraits", True)):
        case.move(owner, room, "start", game="morph", status=400, **{field: value})
        case.move(owner, room, "board", rounds=1, board={"weights": {"morph": 1}}, status=400, **{field: value})

    options = dict(portraitScope="all", category="Teatro",
                   policies={"defaults": POLICY, "overrides": {}}, seconds=4, responseSeconds=10,
                   profile=PROFILE, skip=True)
    for delta in ({"penaltyPoints": -1}, {"skipWindows": 11}, {"finalSeconds": 61}):
        invalid = {**options, "policies": {"defaults": {**POLICY, **delta}, "overrides": {}}}
        case.move(owner, room, "start", game="morph", status=400, **invalid)
    for invalid in ({"portraitScope": "room"}, {"category": "Sport"}, {"portraitScope": "global"},
                    {"generate": True}, {"cardId": "nonexistent"}):
        case.move(owner, room, "start", game="morph", status=400, **{**options, **invalid})
    case.move(opponent, room, "start", game="morph", status=403, **options)
    case.assertIsNone(connector.poll())

    def private(data):
        encoded = json.dumps(data, ensure_ascii=False)
        for record in records.values():
            case.assertNotIn(record["personId"], encoded)
        for body in (personal, selected):
            case.assertNotIn(body["rgb"][:120], encoded)
        case.assertNotIn('"rgb"', encoded)
        case.assertNotIn('"points"', encoded)

    # A deck assignment is shared by the person sheet and its photo.
    chosen = "people:" + records["Luna Rossa"]["personId"]
    deck = {"ids": [chosen], "deck": "Compagnia"}
    expect(owner.request("POST", "/api/decks/morph/move", deck))
    for game in ("person", "morph"):
        cards = expect(owner.request("GET", "/api/decks/" + game))["cards"]
        case.assertEqual(next(card["id"] for card in cards if card["deck"] == "Compagnia"), chosen)
    source = {"morph": {"mode": "deck", "decks": ["Compagnia"]}}
    playing = case.start(owner, room, "morph", sources=source, **options)
    case.assertEqual(playing["generationResult"]["source"], "archive")
    case.assertFalse(playing["generationResult"]["requestedAI"])
    case.assertIsNone(connector.poll())
    case.assertEqual(playing["phase"], "playing")
    case.assertEqual(playing["frameCount"], 4)
    case.assertEqual(playing["finalSeconds"], 5)
    case.assertFalse(playing["finalPhase"])
    case.assertGreater(playing["remainingMs"], 5000)
    case.assertLessEqual(playing["remainingMs"], 9000)

    def hidden(view):
        private(view)
        case.assertFalse(view["card"].get("answer"))
        case.assertNotIn("frames", view["card"])
        case.assertNotIn("generationResult", view)
        encoded = json.dumps(view)
        for name in records:
            case.assertNotIn(name, encoded)
        case.assertEqual(encoded.count("data:image/png;base64,"), 1)
        return view["card"]["frame"]

    booked = case.move(opponent, playing, "buzz")
    case.assertEqual(booked["answerTeamId"], blue)
    first = hidden(booked)
    time.sleep(1.15)
    for actor in (tv, guest):
        frozen = case.room_view(actor, room["id"])
        case.assertEqual(hidden(frozen), first)
        case.assertEqual(frozen["remainingMs"], booked["remainingMs"])
        case.assertLess(frozen["responseRemainingMs"], booked["responseRemainingMs"])
        case.assertFalse(frozen["finalPhase"])
    wrong = case.move(opponent, booked, "submit", value="Non lo so")
    case.assertEqual(team_by_id(wrong, blue)["score"], -2)
    case.assertEqual(hidden(case.room_view(tv, room["id"])), first)
    resumed = case.after_feedback(opponent, wrong)
    case.assertEqual(resumed["skipRemaining"][blue], 1)
    case.assertEqual(resumed["eligibleTeamIds"], [red])
    case.move(opponent, resumed, "buzz", status=403)

    # Use the server's deadline. A correct final phase cannot be inferred merely from the last frame.
    time.sleep(max(0, resumed["remainingMs"] / 1000 - 4.8))
    final = case.room_view(tv, room["id"])
    last = hidden(final)
    case.assertTrue(final["finalPhase"])
    case.assertEqual(final["card"]["frameIndex"], 3)
    case.assertIn(blue, final["eligibleTeamIds"])
    case.assertGreater(final["remainingMs"], 0)
    case.assertLessEqual(final["remainingMs"], 5000)
    case.assertTrue(first == neutral, "The preview and game must begin with the same neutral image")
    assert_endpoint(case, last, selected)
    final_booked = case.move(opponent, final, "buzz")
    time.sleep(.25)
    stopped = case.room_view(tv, room["id"])
    case.assertEqual(stopped["remainingMs"], final_booked["remainingMs"])
    case.assertEqual(hidden(stopped), last)
    closed = case.submit_correct(opponent, stopped, "Alias Luna Rossa")
    case.assertEqual(closed["phase"], "roundEnd")
    case.assertEqual(case.room_view(tv, room["id"])["card"]["answer"], "Luna Rossa")
    cards = expect(owner.request("GET", "/api/decks/morph"))["cards"]
    case.assertEqual(next(card["uses"] for card in cards if card["id"] == chosen), 1)
    # A repeat keeps the original deck and cannot switch to a different person outside it.
    case.move(owner, closed, "repeat", status=400)
    expect(owner.request("POST", "/api/chat/revoke", {}))
    set_active(case, owner, records["Luna Rossa"], False)
    case.move(owner, second, "start", game="morph", status=400, sources=source, **options)
    offline = case.start(owner, second, "morph", **{
        **options, "policies": {"defaults": {**POLICY, "finalSeconds": 0}, "overrides": {}}})
    case.assertEqual(offline["generationResult"]["source"], "archive")
    case.assertEqual(offline["frameCount"], 4)
    case.assertTrue(offline["card"]["frame"] == neutral)
    case.assertEqual(offline["finalSeconds"], 0)
    case.assertLessEqual(offline["remainingMs"], 4000)
    time.sleep(offline["remainingMs"] / 1000 + .2)
    expired = case.room_view(opponent, second["id"])
    case.assertEqual(expired["phase"], "roundEnd")
    case.assertEqual(expired["card"]["answer"], "Stella Verde")
    assert_endpoint(case, expired["card"]["frame"], personal)
    set_active(case, owner, records["Luna Rossa"], True)
    repeated = case.move(owner, expired, "repeat")
    case.assertEqual(repeated["turn"], 2)
    case.assertEqual(repeated["frameCount"], 4)
    case.assertTrue(repeated["card"]["frame"] == neutral)
    closed = case.submit_correct(owner, case.move(owner, repeated, "buzz"), "Luna Rossa")
    assert_endpoint(case, closed["card"]["frame"], selected)

    # Owner can still play directly without AI. Per-game overrides take priority over defaults.
    direct_room, _ = case.teams(owner, [[owner], [opponent]])
    direct = case.start(owner, direct_room, "morph", **{
        **options, "portraitScope": "private",
        "policies": {"defaults": POLICY, "overrides": {"morph": {**POLICY, "finalSeconds": 2}}},
    })
    case.assertEqual(direct["generationResult"]["source"], "archive")
    case.assertEqual(direct["finalSeconds"], 2)
    case.move(owner, direct, "suspend")

    print("OK: approved people only, neutral mask, exact photos, repeat, privacy, timing and no substitution.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--ca-file", required=True)
    parser.add_argument("--base-url", type=loopback_origin, default="https://localhost:8443")
    args = parser.parse_args()
    fixture = MoscoGameIntegration()
    fixture.base_url = args.base_url
    fixture.ca_file = args.ca_file
    exercise(fixture)
