#!/usr/bin/env python3
import argparse
import concurrent.futures
import math
import time
from dataclasses import dataclass
from functools import partial

from client import Client, Response, loopback_origin
from run import MoscoGameIntegration, team_by_id


ROOMS = 10
NS_PER_MS = 1_000_000


@dataclass(frozen=True)
class Match:
    lobby: dict
    players: tuple[Client, Client]
    team_ids: list[str]
    card: dict


@dataclass(frozen=True)
class Sample:
    started_at: int
    elapsed_ms: float
    response: Response


def prepare(case, seed):
    organiser = case.register()
    opponent = case.register()
    lobby, team_ids = case.teams(organiser, [[organiser], [opponent]])
    card = case.expect(
        organiser.request(
            "POST",
            "/api/cards",
            {"game": "quiz", "prompt": f"Quanto fa {seed} più {seed + 1}?", "answer": str(2 * seed + 1)},
        )
    )
    return Match(lobby, (organiser, opponent), team_ids, card)


def timed_buzz(case, player, room_id, payload):
    start = time.perf_counter_ns()
    response = case.move_request(player, room_id, payload)
    return Sample(start, (time.perf_counter_ns() - start) / NS_PER_MS, response)


def verify_and_score(case, match, playing, samples, foreign_room):
    responses = [sample.response for sample in samples]
    case.assertCountEqual([response.status for response in responses], [200, 409], playing["id"])
    winner = next(index for index, response in enumerate(responses) if response.status == 200)
    loser = 1 - winner
    case.expect(responses[loser], 409)
    booked = case.expect(responses[winner])
    winning_team = match.team_ids[winner]
    case.assertEqual(booked["phase"], "answering")
    case.assertEqual(booked["revision"], playing["revision"] + 1)
    case.assertEqual(booked["answerTeamId"], winning_team)
    case.assertEqual(booked["moves"], [])
    for player in match.players:
        view = case.room_view(player, playing["id"])
        case.assertEqual(view["id"], playing["id"])
        case.assertEqual(view["answerTeamId"], winning_team)
        case.assertEqual(view["ownerId"], match.players[0].identity["id"])
        case.assertCountEqual([team["id"] for team in view["teams"]], match.team_ids)
        case.assertCountEqual(
            [member["id"] for member in view["members"]],
            [participant.identity["id"] for participant in match.players],
        )
        case.assertEqual(view["card"]["prompt"], match.card["prompt"])
        case.assertFalse(view["card"].get("answer"))
        listed = case.expect(player.request("GET", "/api/rooms"))
        case.assertEqual([room["id"] for room in listed], [playing["id"]])
        case.expect(player.request("GET", f"/api/rooms/{foreign_room}"), 403)

    answer = case.move(match.players[winner], booked, "submit", value=match.card["answer"])
    case.assertIs(answer["answerMatches"], True)
    proposal = case.move(match.players[loser], answer, "propose", value="correct")
    finished = case.move(match.players[winner], proposal, "accept")
    case.assertEqual(finished["phase"], "roundEnd")
    case.assertEqual(finished["card"]["answer"], match.card["answer"])
    case.assertEqual(len(finished["moves"]), 1)
    points = 3 if winning_team == playing["currentTeamId"] else 2
    case.assertEqual((finished["moves"][0]["teamId"], finished["moves"][0]["amount"]), (winning_team, points))
    case.assertEqual(team_by_id(finished, winning_team)["score"], points)
    case.assertEqual(team_by_id(finished, match.team_ids[loser])["score"], 0)


def print_latencies(label, samples):
    values = sorted(sample.elapsed_ms for sample in samples)
    p50 = values[math.ceil(0.50 * len(values)) - 1]
    p95 = values[math.ceil(0.95 * len(values)) - 1]
    print(
        f"{label:14} n={len(values):2}  min={values[0]:7.2f} ms  "
        f"p50={p50:7.2f} ms  p95={p95:7.2f} ms  max={values[-1]:7.2f} ms"
    )


def main():
    parser = argparse.ArgumentParser(description="MoscoGame local 10-room concurrency smoke test")
    parser.add_argument("--base-url", default="https://localhost:8443")
    parser.add_argument("--ca-file", help="Trust this local CA or self-signed PEM certificate")
    args = parser.parse_args()
    case = MoscoGameIntegration()
    try:
        case.base_url = loopback_origin(args.base_url)
    except ValueError as error:
        parser.error(str(error))
    case.ca_file = args.ca_file

    with concurrent.futures.ThreadPoolExecutor(max_workers=4) as pool:
        matches = list(pool.map(partial(prepare, case), range(11, 11 + ROOMS)))
    room_ids = [match.lobby["id"] for match in matches]
    case.assertEqual(len(set(room_ids)), ROOMS)
    playing = case.parallel(
        *(
            partial(case.start, match.players[0], match.lobby, "quiz", cardId=match.card["id"])
            for match in matches
        )
    )
    for match, room in zip(matches, playing):
        case.assertEqual(room["id"], match.lobby["id"])
        case.assertEqual(room["card"]["prompt"], match.card["prompt"])

    samples = case.parallel(
        *(
            partial(timed_buzz, case, player, room["id"], case.payload(room, "buzz"))
            for match, room in zip(matches, playing)
            for player in match.players
        )
    )
    case.parallel(
        *(
            partial(
                verify_and_score, case, match, room, samples[2 * index:2 * index + 2],
                room_ids[(index + 1) % ROOMS],
            )
            for index, (match, room) in enumerate(zip(matches, playing))
        )
    )

    start_times = [sample.started_at for sample in samples]
    start_spread = (max(start_times) - min(start_times)) / NS_PER_MS
    print(f"{ROOMS} concurrent quizzes: one winner and one score per room, cross-room reads denied.")
    print(f"Client request start spread: {start_spread:.2f} ms")
    print_latencies("All presses", samples)
    print_latencies("Accepted", [sample for sample in samples if sample.response.status == 200])
    print_latencies("Conflict", [sample for sample in samples if sample.response.status == 409])


if __name__ == "__main__":
    main()
