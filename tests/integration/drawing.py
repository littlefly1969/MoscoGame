"""Drawing sheets are selected per turn from ordinary, non-captain phones."""
import argparse
import json

from run import MoscoGameIntegration, FIXTURE_DRAW, loopback_origin, team_by_id


def check(case):
    captain, artist, other, sheet, third = [case.register() for _ in range(5)]
    case.import_cards(captain, FIXTURE_DRAW, dict(game="draw", answer="Un mulino"))
    lobby, teams = case.teams(captain, [[captain, artist], [other, sheet], [third]])
    lobby = case.move(captain, lobby, "turnMode", value="auto")
    tv = case.pair_tv(captain, lobby)

    def view(client):
        return case.room_view(client, lobby["id"])

    def uid(client):
        return client.identity["id"]

    ready = case.start(captain, lobby, "draw", seconds=30)
    for client in (captain, artist, other, sheet, third, tv):
        state = view(client)
        case.assertIsNone(state["card"])
        case.assertEqual(state["remainingMs"], 30000)
        case.assertEqual("beginTeam" in state["actions"], client is artist)
    for invalid in ("", "missing", uid(captain), uid(other), uid(third)):
        case.move(artist, ready, "beginTeam", status=400, memberId=invalid, value="sheet")
    playing = case.move(artist, ready, "beginTeam", memberId=uid(sheet), value="sheet")
    secret = playing["card"]["answer"]
    case.assertTrue(secret)
    case.assertEqual(playing["drawingMemberId"], uid(sheet))
    for client in (captain, other, sheet, third, tv):
        state = view(client)
        case.assertNotIn(secret, str(state))
        case.assertEqual("stroke" in state["actions"], client is sheet)
        case.assertNotIn("answered", state["actions"])
    case.assertIn("answered", playing["actions"])
    case.move(captain, playing, "official", memberId=uid(sheet), teamId=teams[1], status=400)
    points = [[0.1, 0.3], [0.8, 0.9]]
    ink = json.dumps(points)
    for client in (captain, artist, other, third):
        case.move(client, playing, "stroke", status=403, value=ink)
    case.move(sheet, playing, "stroke", status=400, value="[[1.1,0.5],[0,0]]")
    written = case.move(sheet, playing, "stroke", value=ink)
    case.assertEqual(view(tv)["strokes"], [points])
    undone = case.move(sheet, written, "undo")
    case.assertEqual(undone["strokes"], [])
    written = case.move(sheet, undone, "stroke", value=ink)
    erased = case.move(sheet, written, "clear")
    case.assertEqual(view(tv)["strokes"], [])
    # A final stroke and the artist's tap may cross on the network.
    case.move(sheet, erased, "stroke", value=ink)
    verdict = case.move(artist, erased, "answered", window=erased["window"])
    case.assertEqual(verdict["phase"], "verdict")
    case.move(sheet, verdict, "stroke", status=403, value=ink)
    for judge in (other, third):
        case.assertEqual(view(judge)["card"]["answer"], secret)
    for viewer in (sheet, captain, tv):
        case.assertNotIn(secret, str(view(viewer)))
    resumed = case.move(other, verdict, "reject", window=verdict["window"])
    case.assertEqual(resumed["phase"], "playing")
    case.assertNotIn(secret, str(resumed))
    case.assertEqual(resumed["strokes"], [points])
    case.assertIn("stroke", view(sheet)["actions"])
    again = case.move(artist, resumed, "answered", window=resumed["window"])
    case.move(third, verdict, "accept", window=verdict["window"], status=409)
    done = case.move(third, again, "accept", window=again["window"])
    case.assertEqual(done["phase"], "roundEnd")
    case.assertEqual(team_by_id(done, teams[0])["score"], 3)
    case.move(other, again, "accept", window=again["window"], status=409)

    # Switch to paper on a later turn. No ink, permission or selection carries over.
    ready = case.start(captain, done, "draw")
    case.assertEqual(ready["drawingMemberId"], "")
    case.assertEqual(ready["strokes"], [])
    paper = case.move(sheet, ready, "beginTeam", value="paper")
    case.assertTrue(paper["card"]["answer"])
    for client in (captain, artist, other, sheet, third, tv):
        case.assertNotIn("stroke", view(client)["actions"])


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--base-url", default="https://localhost:8443")
    parser.add_argument("--ca-file")
    args = parser.parse_args()
    case = MoscoGameIntegration()
    case.base_url = loopback_origin(args.base_url)
    case.ca_file = args.ca_file
    check(case)
    print("OK: drawing across teams, TV, privacy, captain exclusion, a single approval and paper.")
