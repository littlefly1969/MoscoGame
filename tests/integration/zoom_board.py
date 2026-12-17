"""Play personal Zoom cards from a board without any external photo or AI requests."""
import argparse
import base64
import struct
import time
import zlib

from run import MoscoGameIntegration, loopback_origin


def frame(shade):
    def chunk(name, data):
        return struct.pack(">I", len(data)) + name + data + struct.pack(">I", zlib.crc32(name + data))

    header = struct.pack(">IIBBBBB", 1, 1, 8, 2, 0, 0, 0)
    scan = zlib.compress(bytes([0, shade, 0, 0]))
    png = bytes.fromhex("89504e470d0a1a0a") + chunk(b"IHDR", header) + chunk(b"IDAT", scan) + chunk(b"IEND", b"")
    return "data:image/png;base64," + base64.b64encode(png).decode("ascii")


def exercise(case):
    owner, other = case.register(), case.register()
    room, _ = case.teams(owner, [[owner], [other]])
    config = dict(rounds=1, board={"weights": {"zoom": 1}, "interval": 2, "countdown": 1},
                  zoomPhotos=True, generate=True, profile={"fallback": False})
    credit = dict(pageId=42, title="File:Flower.jpg", author="Ada", license="CC BY-SA 4.0")
    flower = dict(game="zoom", answer="Fiore", frames=[frame(i) for i in range(4)], photoCredit=credit)
    apple = dict(game="zoom", answer="Mela", frames=[frame(i) for i in range(10, 14)])

    def save(user, card):
        return case.expect(user.request("POST", "/api/cards", card))["id"]

    def wait(phase):
        deadline = time.monotonic() + 12
        while time.monotonic() < deadline:
            current = case.room_view(owner, room["id"])
            if current["phase"] == phase:
                return current
            time.sleep(.15)
        case.fail(f"Expected {phase}, got {current['phase']}")

    def ready():
        view = wait("boardReady")
        case.assertIsNone(view["card"])
        view = case.move(owner, view, "confirmReady")
        case.move(other, view, "confirmReady")

    def play(delete=()):
        view = wait("playing")
        case.assertEqual(view["game"], "zoom")
        case.assertEqual(view["generationResult"]["source"], "archive")
        case.assertFalse(view["generationResult"]["requestedAI"])
        frozen = case.move(owner, view, "buzz")
        public = case.room_view(other, room["id"])["card"]
        case.assertFalse(public["answer"])
        case.assertFalse(public["explanation"])
        case.assertIsNone(public.get("photoCredit"))
        case.assertNotIn("frames", public)
        case.assertEqual(public["frame"], frozen["card"]["frame"])
        original = next(c for c in (flower, apple) if public["frame"] in c["frames"])
        for card_id in delete:
            case.expect(owner.request("DELETE", "/api/cards/" + card_id), 204, json_body=False)
        verdict = case.move(owner, frozen, "submit", value=original["answer"])
        case.assertTrue(verdict["answerMatches"])
        proposal = case.move(other, verdict, "propose", value="correct")
        closed = case.move(owner, proposal, "accept")
        case.assertEqual(closed["card"]["answer"].casefold(), original["answer"].casefold())
        case.assertEqual(closed["card"]["frame"], original["frames"][-1])
        case.assertEqual(closed["card"].get("photoCredit"), original.get("photoCredit"))
        return original

    # Neither a teammate's archive nor a duplicate solution fills the second slot.
    save(other, apple)
    ids = [save(owner, flower), save(owner, {**flower, "answer": "FIORE"})]
    case.move(owner, room, "board", status=400, **config)
    ids.append(save(owner, apple))
    case.move(owner, room, "board", status=400, rounds=1, board={"weights": {"quiz": 1}}, zoomPhotos=True)
    case.move(owner, room, "board", **config)
    ready()
    first = play(delete=ids)

    # Removing an active photo preserves that round. Re-adding its subject with
    # a new ID must not permit repetition or a silent fallback to the starter deck.
    save(owner, first)
    ready()
    blocked = wait("boardBlocked")
    case.assertEqual(blocked["turn"], 1)
    case.assertIn("Zoom", blocked["board"]["notice"])
    case.assertIsNone(blocked["card"])
    save(owner, apple if first == flower else flower)
    case.move(owner, blocked, "retryBoard")
    ready()
    case.assertNotEqual(first, play())
    case.assertEqual(case.room_view(owner, room["id"])["phase"], "finished")
    print("OK: Zoom personale, archivio privato, crediti, esaurimento e ripresa del tabellone.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--ca-file", required=True)
    parser.add_argument("--base-url", type=loopback_origin, default="https://localhost:8443")
    args = parser.parse_args()
    fixture = MoscoGameIntegration()
    fixture.base_url = args.base_url
    fixture.ca_file = args.ca_file
    exercise(fixture)
