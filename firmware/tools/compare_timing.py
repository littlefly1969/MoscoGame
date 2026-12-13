#!/usr/bin/env python3
"""Compare direct and coordinator traces collected on a MoscoGame bench."""

import argparse
import csv
import itertools
import math
import re
import sys
from collections import defaultdict
from dataclasses import dataclass


MARKER = "MOSCO_TIMING,"
ANSI_SEQUENCE = re.compile(r"\x1b\[[0-9;]*m")


@dataclass(frozen=True)
class RoundTrip:
    transport: str
    device: str
    request: str
    edge_us: int
    sent_us: int
    finished_us: int
    attempts: int
    outcome: str


@dataclass(frozen=True)
class Arrival:
    transport: str
    trial: str
    device: str
    request: str
    reference_us: int
    arrival_us: int


def round_trips(stream, source):
    seen = set()
    for line_number, raw in enumerate(stream, start=1):
        if MARKER not in raw:
            continue
        line = ANSI_SEQUENCE.sub("", raw).strip().split(MARKER, maxsplit=1)[1]
        try:
            transport, device, request, edge, sent, finished, attempts, outcome = next(csv.reader([line]))
            sample = RoundTrip(transport, device, request, int(edge), int(sent),
                               int(finished), int(attempts), outcome)
            if sample.attempts < 0 or sample.edge_us < 0:
                raise ValueError("conteggi e timestamp di acquisizione devono essere non negativi")
            if sample.attempts == 0 and (sample.sent_us != -1 or sample.finished_us != -1):
                raise ValueError("i timestamp mancanti devono essere -1")
            if sample.attempts > 0 and not sample.edge_us <= sample.sent_us <= sample.finished_us:
                raise ValueError("i timestamp devono essere monotoni sullo stesso dispositivo")
        except ValueError as exc:
            raise ValueError(f"{source}:{line_number}: {exc}") from exc
        if sample in seen:
            continue
        seen.add(sample)
        yield sample


def arrive_rows(stream, source):
    for line_number, row in enumerate(csv.DictReader(stream), start=2):
        try:
            sample = Arrival(row["transport"], row["trial"], row["device"], row["request_id"],
                             int(row["reference_us"]), int(row["arrival_us"]))
            if sample.reference_us < 0 or sample.arrival_us < -1:
                raise ValueError("timestamp non validi")
            if 0 <= sample.arrival_us < sample.reference_us:
                raise ValueError("ricezione antecedente al segnale di riferimento")
        except (KeyError, TypeError, ValueError) as exc:
            raise ValueError(f"{source}:{line_number}: {exc}") from exc
        yield sample


def load_samples(paths, reader):
    samples = []
    for path in paths:
        if path == "-":
            samples.extend(reader(sys.stdin, "stdin"))
        else:
            with open(path, encoding="utf-8", errors="replace", newline="") as stream:
                samples.extend(reader(stream, path))
    if not samples:
        raise ValueError("nessun campione trovato")
    return samples


def percentiles(values):
    ordered = sorted(values)
    if not ordered:
        return "—"
    p50, p95, p99 = (
        ordered[math.ceil(quantile * len(ordered)) - 1] / 1000
        for quantile in (0.50, 0.95, 0.99)
    )
    return f"{p50:.2f} / {p95:.2f} / {p99:.2f} (p95−p50 {p95 - p50:.2f})"


def latency_summary(samples):
    groups = defaultdict(list)
    for sample in set(samples):
        groups[(sample.transport, None)].append(sample)
        groups[(sample.transport, sample.device)].append(sample)
    print("Trasporto | Modulo | Pressioni | Confermate | Non inviate | Ritentate | "
          "Acquisizione→invio (ms) | Invio→esito HTTP (ms) | Acquisizione→esito HTTP (ms)")
    print("|".join(["---"] * 9))
    for (transport, device), group in sorted(groups.items(), key=lambda item: (item[0][0], item[0][1] or "")):
        sent = [sample for sample in group if sample.attempts > 0]
        confirmed = sum(sample.outcome in {"confirmed", "won"} for sample in group)
        retried = sum(sample.attempts > 1 for sample in group)
        print(f"{transport} | {device or 'tutti'} | {len(group)} | {confirmed} | "
              f"{len(group) - len(sent)} | {retried} | "
              f"{percentiles(sample.sent_us - sample.edge_us for sample in sent)} | "
              f"{percentiles(sample.finished_us - sample.sent_us for sample in sent)} | "
              f"{percentiles(sample.finished_us - sample.edge_us for sample in sent)}")


def first_on(values, key):
    ordered = sorted(values, key=key)
    if not ordered or (len(ordered) > 1 and key(ordered[0]) == key(ordered[1])):
        return None
    return ordered[0]


def order_summary(samples, near_us):
    trials = defaultdict(list)
    for sample in samples:
        trials[(sample.transport, sample.trial)].append(sample)
    reports = defaultdict(lambda: defaultdict(int))
    for (transport, trial), arrivals in trials.items():
        report = reports[transport]
        report["trials"] += 1
        unique = {}
        for arrival in sorted(arrivals, key=lambda event: (event.arrival_us == -1, event.arrival_us)):
            previous = unique.get(arrival.request)
            if previous is None:
                unique[arrival.request] = arrival
            elif (arrival.device, arrival.reference_us) != (previous.device, previous.reference_us):
                raise ValueError(f"{transport}/{trial}: request_id riutilizzato per pressioni distinte")
            else:
                report["retries"] += 1

        physical_order = sorted(unique.values(), key=lambda event: event.reference_us)
        received = [event for event in physical_order if event.arrival_us >= 0]
        report["lost"] += len(physical_order) - len(received)
        if len(physical_order) < 2:
            continue
        if physical_order[1].reference_us - physical_order[0].reference_us <= near_us:
            report["near"] += 1
        first_physical = first_on(physical_order, lambda event: event.reference_us)
        first_received = first_on(received, lambda event: event.arrival_us)
        if first_physical is None or first_received is None:
            report["ambiguous"] += 1
        elif first_physical.request != first_received.request:
            report["different"] += 1
        for first, second in itertools.combinations(received, 2):
            if first.reference_us < second.reference_us and first.arrival_us > second.arrival_us:
                report["inversions"] += 1

    print(f"Pressioni ravvicinate entro {near_us} µs sul segnale di riferimento.")
    print("Trasporto | Prove | Ravvicinate | Primo differente | Primo indeterminato | "
          "Coppie riordinate | Eventi persi | Ritrasmissioni")
    print("|".join(["---"] * 8))
    for transport, report in sorted(reports.items()):
        keys = ("trials", "near", "different", "ambiguous", "inversions", "lost", "retries")
        print(transport + " | " + " | ".join(str(report[key]) for key in keys))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    latency = commands.add_parser("latency", help="Confronta le righe MOSCO_TIMING dei moduli")
    latency.add_argument("files", nargs="+", help="Log seriali o '-' per stdin")
    order = commands.add_parser("order", help="Confronta le tracce su una base tempi comune")
    order.add_argument("files", nargs="+", help="CSV o '-' per stdin")
    order.add_argument("--near-us", required=True, type=int, help="Intervallo di confronto in microsecondi")
    args = parser.parse_args()
    try:
        if args.command == "latency":
            latency_summary(load_samples(args.files, round_trips))
        else:
            if args.near_us < 0:
                parser.error("--near-us deve essere non negativo")
            order_summary(load_samples(args.files, arrive_rows), args.near_us)
    except (OSError, ValueError) as exc:
        parser.exit(2, f"{exc}\n")


if __name__ == "__main__":
    main()
