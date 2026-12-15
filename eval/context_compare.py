"""Compare matched model runs without treating wire payloads as model usage."""
from __future__ import annotations

import argparse
import csv
import json
import statistics
from pathlib import Path


METRICS = ("http", "bytes", "tool_body_o200k", "input", "cached", "uncached", "output")


def _read(folder, filename, arm):
    with (folder / filename).open(encoding="utf-8-sig", newline="") as stream:
        return [row for row in csv.DictReader(stream) if row["arm"] == arm]


def _index(rows, fields):
    result = {}
    for row in rows:
        key = tuple(row[k] for k in fields)
        if not all(key) or key in result:
            raise ValueError(f"Empty or duplicate key: {key}")
        result[key] = row
    if not result:
        raise ValueError("No rows for selected arm")
    return result


def read_run(folder: Path, arm: str):
    sessions = _index(_read(folder, "sessions.csv", arm), ("group", "rep"))
    checks = _index(_read(folder, "checks.csv", arm), ("group", "rep", "id"))
    totals = {k: [0, 0] for k in sessions}
    for key, row in checks.items():
        session = key[:2]
        if session not in sessions or row["slot"] != sessions[session]["slot"]:
            raise ValueError(f"Unmatched check: {key}")
        if row["ok"] not in ("true", "false") or (row["ok"] == "true" and row["evidence"] != "true"):
            raise ValueError(f"Invalid result or missing evidence: {key}")
        totals[session][0] += 1
        totals[session][1] += row["ok"] == "true"
    for key, row in sessions.items():
        if (row["rc"] != "0" or not row["initial_state"] or not row["token_preset"]
                or int(row["n"]) < 1 or totals[key] != [int(row["n"]), int(row["pass"])]):
            raise ValueError(f"Incomplete session: {key}")
        if (any(int(row[k]) < 0 for k in METRICS) or int(row["input"]) == 0
                or int(row["input"]) != int(row["cached"]) + int(row["uncached"])):
            raise ValueError(f"Invalid usage: {key}")
    return sessions, checks


def compare(before, after):
    left, previous = before
    right, current = after
    if left.keys() != right.keys() or previous.keys() != current.keys():
        raise ValueError("Mismatched session or check sets")
    for key in left:
        if any(left[key][k] != right[key][k] for k in ("initial_state", "token_preset")):
            raise ValueError(f"Different starting conditions: {key}")
    lost = sorted(k for k in previous if previous[k]["ok"] == "true" and current[k]["ok"] != "true")
    gained = sorted(k for k in previous if previous[k]["ok"] != "true" and current[k]["ok"] == "true")
    failed = sorted(k for k, row in current.items() if row["ok"] != "true")
    metrics = {}
    for field in METRICS:
        pairs = [(int(left[k][field]), int(right[k][field])) for k in left]
        a, b = map(sum, zip(*pairs))
        changes = [100 * (y - x) / x for x, y in pairs if x]
        metrics[field] = {
            "before": a, "after": b, "total_change_pct": 100 * (b - a) / a if a else None,
            "median_pair_pct": statistics.median(changes) if changes else None,
            "defined_pairs": len(changes),
        }
    tool = metrics["tool_body_o200k"]
    return {
        "pairs": len(left), "checks_per_arm": len(previous),
        "passed": [sum(x["ok"] == "true" for x in rows.values()) for rows in (previous, current)],
        "lost": lost, "gained": gained, "metrics": metrics,
        "all_previous_checks_retained": not lost,
        "failed_candidate_checks": failed,
        "all_candidate_checks_passed": not failed,
        "tool_median_down_20pct": tool["defined_pairs"] == len(left) and tool["median_pair_pct"] <= -20,
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for side in ("before", "after"):
        parser.add_argument("--" + side, type=Path, required=True)
        parser.add_argument("--" + side + "-arm", required=True)
    parser.add_argument("--require-all", action="store_true",
                        help="Exit 1 if any candidate check fails, even if both arms failed it.")
    args = parser.parse_args()
    try:
        result = compare(read_run(args.before, args.before_arm), read_run(args.after, args.after_arm))
    except (OSError, ValueError, TypeError, KeyError, csv.Error) as error:
        parser.error(str(error))
    print(json.dumps(result, indent=2, ensure_ascii=False))
    if args.require_all and not result["all_candidate_checks_passed"]:
        raise SystemExit(1)


if __name__ == "__main__":
    main()

# Producer:Betsy
