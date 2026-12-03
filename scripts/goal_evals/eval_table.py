#!/usr/bin/env python3
"""Reproduce the frozen table of the last learning-stack evaluation (l2e_1 + l2e_2).

Reads the episode rows of both runs, pairs the arms on the same starts, and prints
  1) per arm: n, mean collected value (seconds), deaths;
  2) paired differences against base+sdx2, t8nt+spd, t16nt+spd and t64nt+spd, with a
     90% interval from a bootstrap that resamples WORLDS (the `seed` field, seeds 41-48),
     not starts. 10,000 resamples, fixed RNG seed, so the table is deterministic.

What the arms mean (quoted from learn/goal_loop.py's header):
  c64k7 = "a shortlist that keeps candidate 0: the reflex ranks P unpreviewed
           candidates, candidate 0 and its top K of the others are previewed and the
           tail-off teacher picks among those."
  Here P=64 and K=7. The reflex is a net that ranks candidates without previews; the
  tail-off teacher then scores the 1+7 previewed candidates with value - seconds.
  base+sdx2      = base policy (candidate 0) with strike and defence, replayed twice.
  t8nt / t16nt / t64nt = tail-off teacher over 8 / 16 / 64 candidates, strike+place+defence.
  r64@A40/D40    = reflex net (no previews) that picks among 64 candidates, using net
                   r_A40.pt or r_D40.pt.
  c64k7@A40/D40  = the shortlist above using r_A40.pt or r_D40.pt.
  c64k7@A40+spdb = the same with blind labels (previews do not write the base policy's
                   chunks into the candidate), so candidates stay unpreviewed proposals.

Usage (the default reads the two rows files over ssh; local paths also work):
  python3 scripts/goal_evals/eval_table.py --ssh pro5kvrdma3
  python3 scripts/goal_evals/eval_table.py .runs/goal/l2e_1/rows.jsonl .runs/goal/l2e_2/rows.jsonl
"""
import argparse
import json
import random
import subprocess
import sys

REMOTE_DIR = "/data/terraria_agent/lanes/shaftrl/repo/.runs/goal"
REMOTE_FILES = ("l2e_1/rows.jsonl", "l2e_2/rows.jsonl")
REFS = ("base+sdx2", "t8nt+spd", "t16nt+spd", "t64nt+spd")
# The order the runs were launched in (learn/goal_loop.py --arms), so the table is stable.
ORDER = ("base+sdx2", "t16nt+spd", "r64@A40+spd", "r64@D40+spd", "t8nt+spd",
         "c64k7@A40+spd", "c64k7@A40+spdb", "c64k7@D40+spd", "t64nt+spd")
DRAWS = 10000
RNG_SEED = 20261203


def read_remote(host):
    rows = []
    for rel in REMOTE_FILES:
        cmd = ["ssh", "-o", "BatchMode=yes", "-o", "ConnectTimeout=15", host,
               "cat", f"{REMOTE_DIR}/{rel}"]
        out = subprocess.run(cmd, check=True, capture_output=True, text=True).stdout
        rows.extend(json.loads(line) for line in out.splitlines() if line.strip())
    return rows


def read_local(paths):
    rows = []
    for p in paths:
        with open(p) as f:
            rows.extend(json.loads(line) for line in f if line.strip())
    return rows


def index(rows):
    """arm -> {(state, start_seed): row}; the key is the pairing unit across arms."""
    by_arm = {}
    for r in rows:
        key = (r["state"], int(r["start_seed"]))
        arm = by_arm.setdefault(r["arm"], {})
        if key in arm:
            raise SystemExit(f"duplicate episode {key} for arm {r['arm']}")
        arm[key] = r
    return by_arm


def percentile(sorted_vals, q):
    """Linear interpolation, the same convention as numpy.percentile's default."""
    if not sorted_vals:
        return float("nan")
    pos = (len(sorted_vals) - 1) * q / 100.0
    lo = int(pos)
    hi = min(lo + 1, len(sorted_vals) - 1)
    frac = pos - lo
    return sorted_vals[lo] * (1.0 - frac) + sorted_vals[hi] * frac


def world_interval(per_world, draws=DRAWS, seed=RNG_SEED):
    """90% interval for the mean difference, resampling worlds (not starts)."""
    groups = [per_world[w] for w in sorted(per_world)]
    rng = random.Random(seed)  # fixed: the same interval every run
    n = len(groups)
    means = []
    for _ in range(draws):
        means.append(sum(groups[rng.randrange(n)] for _ in range(n)) / n)
    means.sort()
    return percentile(means, 5), percentile(means, 95)


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("rows", nargs="*", help="rows.jsonl files (episodes of one or more runs)")
    ap.add_argument("--ssh", metavar="HOST",
                    help=f"read the default l2e files from HOST:{REMOTE_DIR} instead of local paths")
    a = ap.parse_args()
    if a.ssh and a.rows:
        ap.error("give either local rows paths or --ssh HOST, not both")
    if a.ssh:
        rows = read_remote(a.ssh)
        source = f"{a.ssh}:{REMOTE_DIR}/{' + '.join(REMOTE_FILES)}"
    elif a.rows:
        rows = read_local(a.rows)
        source = " + ".join(a.rows)
    else:
        ap.error("give rows paths or --ssh HOST (see --help)")

    by_arm = index(rows)
    arms = [a for a in ORDER if a in by_arm] + sorted(x for x in by_arm if x not in ORDER)
    worlds = sorted({str(r["seed"]) for r in rows})
    print(f"source: {source}")
    print(f"episodes: {len(rows)}, arms: {len(arms)}, worlds: {len(worlds)} ({', '.join(worlds)})")
    print()

    base_n = len(by_arm.get(REFS[0], {}))
    print(f"{'arm':18s} {'n':>4s} {'mean_value_s':>13s} {'deaths':>7s}")
    for arm in arms:
        rs = list(by_arm[arm].values())
        n = len(rs)
        mean = sum(r["value"] for r in rs) / n
        deaths = sum(r["end"] == "died" for r in rs)
        flag = "" if n == base_n else f"   <-- n differs from {REFS[0]} ({base_n})"
        print(f"{arm:18s} {n:4d} {mean:13.2f} {deaths:7d}{flag}")
    print()

    check = 0.0
    for ref in REFS:
        if ref not in by_arm:
            print(f"! reference arm {ref} is not in the data")
            continue
        print(f"paired difference vs {ref} (positive = the arm collects more value)")
        print(f"{'arm':18s} {'n_pairs':>7s} {'worlds':>6s} {'mean_d_s':>9s}   {'90% CI':>18s}")
        for arm in arms:
            if arm == ref:
                continue
            keys = sorted(set(by_arm[arm]) & set(by_arm[ref]),
                          key=lambda k: (str(by_arm[arm][k]["seed"]), int(k[1]), k[0]))
            diffs = {k: by_arm[arm][k]["value"] - by_arm[ref][k]["value"] for k in keys}
            pooled = sum(diffs.values()) / len(diffs)
            per_world = {}
            for k, d in diffs.items():
                per_world.setdefault(str(by_arm[arm][k]["seed"]), []).append(d)
            per_world = {w: sum(v) / len(v) for w, v in per_world.items()}
            lo, hi = world_interval(per_world)
            world_mean = sum(per_world.values()) / len(per_world)
            check = max(check, abs(pooled - world_mean))
            print(f"{arm:18s} {len(diffs):7d} {len(per_world):6d} {pooled:+9.2f}   [{lo:+7.2f}, {hi:+7.2f}]")
        print()

    print(f"check: pooled mean and the average of per-world means agree within {check:.2e} s on every pair")


if __name__ == "__main__":
    main()
