"""Exercise the private portrait archive against a disposable HTTPS server."""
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


def photo(name, seed, *, mask=False, room_id=""):
    # Synthetic tiled gradients. No real people, external assets or metadata.
    rgb = bytearray()
    for y in range(480):
        for x in range(0, 480, 8):
            rgb.extend(bytes(((x + seed) % 256, (y + 3 * seed) % 256, ((x ^ y) + 7 * seed) % 256)) * 8)
    return {
        "name": name, "aliases": [] if mask else [f"Alias {name}"],
        "mask": mask, "scope": "room" if room_id else "private", "roomId": room_id,
        "category": "Teatro", "era": "Anni 90", "nationality": "Italia", "difficulty": 1,
        "source": "Prova sintetica locale", "license": "CC0", "active": True, "points": POINTS,
        "rgb": base64.b64encode(rgb).decode("ascii"), "consent": True,
    }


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


def exercise(case):
    expect = case.expect
    owner, opponent = case.register(), case.register()
    room, (red, blue) = case.teams(owner, [[owner], [opponent]])
    second, _ = case.teams(owner, [[owner], [opponent]])
    tv = case.pair_tv(owner, room)
    guest = case.browser()
    expect(guest.request("POST", "/api/guest", {"code": room["code"], "name": "Faro"}))
    mask = photo("Maschera", 5, mask=True)
    personal = photo("Stella Verde", 84)
    scoped = photo("Luna Rossa", 171, room_id=room["id"])
    by_room = API + "?roomId=" + room["id"]

    def upload(body):
        return expect(owner.request("POST", API, body))["id"]

    def listing(path=API):
        data = expect(owner.request("GET", path))
        case.assertFalse(data["canPublish"])
        case.assertNotIn('"rgb"', json.dumps(data))
        case.assertNotIn("data:image", json.dumps(data))
        return {entry["id"]: entry for entry in data["items"]}

    expect(case.browser().request("GET", API), 401)
    for actor in (guest, tv):
        expect(actor.request("GET", by_room), 403)
        expect(actor.request("POST", API, mask), 403)
    expect(owner.request("POST", API, {**mask, "scope": "global"}), 403)
    expect(opponent.request("POST", API, scoped), 403)
    expect(opponent.request("GET", by_room), 403)

    for change in (
        {"rgb": "not-base64!"}, {"rgb": mask["rgb"][:-4]}, {"rgb": mask["rgb"] + "AAAA"},
        {"consent": False}, {"difficulty": 6}, {"points": POINTS[:-1]},
        {"points": [[480, 166], *POINTS[1:]]},
    ):
        expect(owner.request("POST", API, {**mask, **change}), 400)
    case.assertFalse(listing())

    mask_id, private_id, scoped_id = map(upload, (mask, personal, scoped))
    case.assertEqual(set(listing()), {mask_id, private_id})
    archive = listing(by_room)
    case.assertEqual(set(archive), {mask_id, private_id, scoped_id})
    case.assertTrue(all(entry["mine"] and entry["personId"] for entry in archive.values()))
    case.assertNotIn(scoped_id, listing(API + "?roomId=" + second["id"]))
    case.assertFalse(expect(opponent.request("GET", API))["items"])
    mask_status = f"{API}/{mask_id}/status"
    expect(opponent.request("POST", mask_status, {"active": False}), 403)
    expect(opponent.request("DELETE", f"{API}/{private_id}"), 403)

    # A real archive mask, staggered landmarks and more frames than workers.
    preview = dict(maskId=mask_id, points=[[x + 27, y - 9] for x, y in POINTS], rgb=personal["rgb"])
    def render(user=owner, status=200):
        return expect(user.request("POST", "/api/people/preview", preview), status)

    render(opponent, 403)
    frames = render()["frames"]
    case.assertEqual(len(frames), 10)
    case.assertEqual(len(set(frames)), 10)
    case.assertTrue(frames == render()["frames"], "Non-deterministic sequence")
    assert_endpoint(case, "data:image/png;base64," + frames[0], mask)
    assert_endpoint(case, "data:image/png;base64," + frames[-1], personal)
    # At t=4/9 the nose moves from (240,240) to (267,231) through grid point (252,236).
    # Check that the sampled colours follow the moving landmark, not a flat dissolve.
    middle = decode_frame(case, "data:image/png;base64," + frames[4])
    source, target = (base64.b64decode(body["rgb"]) for body in (mask, personal))
    t = 4/9
    blend = t*t*(3-2*t)
    for channel in range(3):
        a = source[(240*480 + 240)*3 + channel]
        b = target[(231*480 + 267)*3 + channel]
        case.assertAlmostEqual(middle[(236*480 + 252)*3 + channel], a + (b-a)*blend, delta=2)

    options = dict(portraits=True, maskId=mask_id, portraitScope="all", category="Teatro",
                   policies={"defaults": POLICY, "overrides": {}}, seconds=4, responseSeconds=10,
                   profile=PROFILE, skip=True)
    for delta in ({"penaltyPoints": -1}, {"skipWindows": 11}, {"finalSeconds": 61}):
        invalid = {**options, "policies": {"defaults": {**POLICY, **delta}, "overrides": {}}}
        case.move(owner, room, "start", game="morph", status=400, **invalid)
    case.assertFalse(expect(owner.request("POST", mask_status, {"active": False}))["active"])
    case.move(owner, room, "start", game="morph", status=403, **options)
    case.assertTrue(expect(owner.request("POST", mask_status, {"active": True}))["active"])
    case.assertEqual(case.room_view(owner, room["id"])["revision"], room["revision"])

    connector = Connector(case, owner)
    case.assertIsNone(connector.poll())
    generated = {**options, "provider": "chatgpt", "generate": True}
    case.move(owner, room, "start", game="morph", status=400, **generated)
    case.assertIsNone(connector.poll())
    case.move(owner, room, "start", game="morph", portraitConsent=True, status=400, **generated)
    case.move(opponent, room, "start", game="morph", status=403, **options)
    case.assertIsNone(connector.poll())

    def private(data):
        encoded = json.dumps(data, ensure_ascii=False)
        for key in (mask_id, private_id, scoped_id, *[entry["personId"] for entry in archive.values()]):
            case.assertNotIn(key, encoded)
        for photo_data in (mask, personal, scoped):
            case.assertNotIn(photo_data["rgb"][:120], encoded)
        case.assertNotIn('"rgb"', encoded)
        case.assertNotIn('"points"', encoded)

    # A named deck must still respect room scoping. The mask is never counted as a target.
    deck = {"ids": ["portrait:" + scoped_id], "deck": "Compagnia"}
    expect(owner.request("POST", "/api/decks/morph/move", deck))
    for candidate, count in ((room, 2), (second, 1)):
        summary = expect(owner.request("GET", "/api/decks?roomId=" + candidate["id"]))
        morph = next(row for row in summary["games"] if row["game"] == "morph")
        case.assertEqual(morph["approved"], count)
        case.assertEqual("Compagnia" in {d["name"] for d in morph["decks"]}, candidate == room)
    selected = {"morph": {"mode": "deck", "decks": ["Compagnia"]}}
    case.move(owner, second, "start", game="morph", status=400, sources=selected, **options)
    playing = case.start(owner, room, "morph", sources=selected, **options)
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
        for person in (personal, scoped):
            case.assertNotIn(person["name"], encoded)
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
    proposed = case.move(owner, wrong, "propose", value="wrong")
    ready = case.move(opponent, proposed, "accept")
    case.assertEqual(team_by_id(ready, blue)["score"], -2)
    partial = case.move(owner, ready, "resume")
    resumed = case.move(opponent, partial, "resume")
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
    assert_endpoint(case, first, mask)
    assert_endpoint(case, last, scoped)
    final_booked = case.move(opponent, final, "buzz")
    time.sleep(.25)
    stopped = case.room_view(tv, room["id"])
    case.assertEqual(stopped["remainingMs"], final_booked["remainingMs"])
    case.assertEqual(hidden(stopped), last)
    verdict = case.move(opponent, stopped, "submit", value=scoped["aliases"][0])
    case.assertTrue(verdict["answerMatches"])
    proposal = case.move(owner, verdict, "propose", value="correct")
    closed = case.move(opponent, proposal, "accept")
    case.assertEqual(closed["phase"], "roundEnd")
    case.assertEqual(case.room_view(tv, room["id"])["card"]["answer"], scoped["name"])
    for suffix in ("", "?roomId=" + second["id"]):
        cards = expect(owner.request("GET", "/api/decks/morph" + suffix))["cards"]
        case.assertNotIn("Compagnia", {card["deck"] for card in cards})
    scoped_path = "/api/decks/morph?roomId=" + room["id"]
    case.expect(opponent.request("GET", scoped_path), 403)
    cards = expect(owner.request("GET", scoped_path))["cards"]
    case.assertEqual(next(card["uses"] for card in cards if card["deck"] == "Compagnia"), 1)

    # A legacy request cannot turn AI back on. A new room cannot see the previous room's portrait.
    expect(owner.request("POST", "/api/chat/revoke", {}))
    case.move(owner, second, "start", game="morph", status=400, **{
        **generated, "portraitConsent": True, "profile": {**PROFILE, "fallback": True}})
    case.move(owner, second, "start", game="morph", status=400, **{**options, "portraitScope": "room"})
    offline = case.start(owner, second, "morph", **{
        **options, "policies": {"defaults": {**POLICY, "finalSeconds": 0}, "overrides": {}}})
    case.assertEqual(offline["generationResult"]["source"], "archive")
    case.assertEqual(offline["frameCount"], 4)
    case.assertEqual(offline["finalSeconds"], 0)
    case.assertLessEqual(offline["remainingMs"], 4000)
    time.sleep(offline["remainingMs"] / 1000 + .2)
    expired = case.room_view(opponent, second["id"])
    case.assertEqual(expired["phase"], "roundEnd")
    case.assertEqual(expired["card"]["answer"], personal["name"])

    case.assertTrue(expect(owner.request("DELETE", f"{API}/{scoped_id}"))["deleted"])
    case.assertNotIn(scoped_id, listing(by_room))
    # Owner can still play directly without AI. Per-game overrides take priority over defaults.
    direct_room, _ = case.teams(owner, [[owner], [opponent]])
    direct = case.start(owner, direct_room, "morph", **{
        **options, "portraitScope": "private",
        "policies": {"defaults": POLICY, "overrides": {"morph": {**POLICY, "finalSeconds": 2}}},
    })
    case.assertEqual(direct["generationResult"]["source"], "archive")
    case.assertEqual(direct["finalSeconds"], 2)
    case.move(owner, direct, "suspend")

    print("OK: portrait archive rights, scoped selection, consent, single-frame privacy, timing and no substitution.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--ca-file", required=True)
    parser.add_argument("--base-url", type=loopback_origin, default="https://localhost:8443")
    args = parser.parse_args()
    fixture = MoscoGameIntegration()
    fixture.base_url = args.base_url
    fixture.ca_file = args.ca_file
    exercise(fixture)
