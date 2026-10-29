#!/usr/bin/env python3
"""Per-scenario statistics of harness runs, for reports and for choosing a tactic per boss.

Reads .runs/<run>/w*/out/results.jsonl of each run given and prints (or writes) one row per
(run, scenario): the scenario's base name and tactic (scenarios run with --tactic are named
<base>.<tactic>), boss, difficulty, plan, wins, no-hit wins, attempts, best and median winning
time, and median hits.

Usage:
    python3 scripts/run_stats.py mc_reg_void cc_reg_void            # table on stdout
    python3 scripts/run_stats.py --csv out.csv v3_m_pin j_long8     # CSV
"""

import argparse
import csv
import json
import statistics
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
RUNS = ROOT / ".runs"
FIELDS = ["run", "scenario", "base", "tactic", "boss", "difficulty", "plan",
          "wins", "nohit", "attempts", "best_s", "median_s", "median_hits"]


def rows_of(run):
    by = {}
    for f in sorted((RUNS / run).glob("w*/out/results.jsonl")):
        for line in f.read_text().splitlines():
            r = json.loads(line)
            by.setdefault(r["scenario"], []).append(r)
    for scenario, rs in sorted(by.items()):
        base, _, tactic = scenario.split("@")[0].partition(".")
        wins = [r for r in rs if r["result"] == "victory"]
        secs = [r["seconds"] for r in wins]
        yield {
            "run": run, "scenario": scenario, "base": base, "tactic": rs[0].get("tactic") or tactic,
            "boss": rs[0]["boss"], "difficulty": rs[0].get("difficulty", "classic"), "plan": rs[0]["plan"],
            "wins": len(wins), "nohit": sum(r["hits"] == 0 for r in wins), "attempts": len(rs),
            "best_s": min(secs) if secs else "", "median_s": round(statistics.median(secs), 2) if secs else "",
            "median_hits": statistics.median(r["hits"] for r in rs),
        }


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("runs", nargs="+")
    ap.add_argument("--csv", help="write CSV here instead of a table on stdout")
    a = ap.parse_args()
    rows = [r for run in a.runs for r in rows_of(run)]
    if a.csv:
        with open(a.csv, "w", newline="", encoding="utf-8") as f:
            w = csv.DictWriter(f, FIELDS)
            w.writeheader()
            w.writerows(rows)
        print(f"{len(rows)} rows -> {a.csv}")
        return
    w = csv.DictWriter(sys.stdout, FIELDS, delimiter="\t")
    w.writeheader()
    w.writerows(rows)


if __name__ == "__main__":
    main()
