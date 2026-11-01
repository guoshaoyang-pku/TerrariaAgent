#!/usr/bin/env python3
"""Where a hellevator run's ticks go: blast intervals, why no stick was thrown, and the state mix.

Usage: hellevator_blocks.py .runs/hv11_s3 [.runs/hv11_s5 ...]   (reads w0/out/trace-dyn_hellevator-0.jsonl)
Needs the `dbg blast N tT` and `dbg nothrow tT reason=n ...` log lines of HellevatorTask.
"""
import collections, json, re, sys


def analyse(run):
    rows = [json.loads(l) for l in open(f"{run}/w0/out/trace-dyn_hellevator-0.jsonl")]
    blasts = [int(m.group(1)) for r in rows if "log" in r and (m := re.match(r"dbg blast \d+ t(\d+)", r["log"]))]
    modes = {r["t"]: r["mode"].split("+")[0] for r in rows if "mode" in r}
    end = max(r["t"] for r in rows)
    block = collections.Counter(); long_block = collections.Counter(); long_state = collections.Counter()
    nothrow = []
    for r in rows:
        if "log" in r and (m := re.match(r"dbg nothrow t(\d+) (.*)", r["log"])):
            nothrow.append((int(m.group(1)), {k: int(v) for k, v in (kv.split("=") for kv in m.group(2).split())}))
    gaps = [(a, b) for a, b in zip(blasts, blasts[1:])]
    longs = [(a, b) for a, b in gaps if b - a > 50]
    def inlong(t): return any(a < t <= b for a, b in longs)
    for t, d in nothrow:
        for k, v in d.items():
            block[k] += v
            if inlong(t): long_block[k] += v
    for t, m in modes.items():
        if inlong(t): long_state[m] += 1
    n = len(blasts)
    longticks = sum(b - a for a, b in longs)
    print(f"{run}: {end} ticks, {n} blasts, {end / max(n, 1):.1f} ticks/blast; {len(longs)} intervals >50 ticks = {longticks} ticks ({100 * longticks // max(end, 1)}%)")
    tot = sum(long_block.values()) or 1
    print("  blocked ticks in long intervals: " + ", ".join(f"{k} {100 * v // tot}%" for k, v in long_block.most_common()))
    ts = sum(long_state.values()) or 1
    print("  state in long intervals: " + ", ".join(f"{k} {100 * v // ts}%" for k, v in long_state.most_common(7)))


for run in sys.argv[1:]:
    analyse(run.rstrip("/"))
