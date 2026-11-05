#!/usr/bin/env python3
"""Rich-seed scan on a node: generate small Classic Crimson worlds, score each (wr_money.rank_row), keep the rows, delete
the world (a seed regenerates the same world). Run from a lane's repo with its BOSSPILOT_* environment:
    python3 scripts/seed_scan.py 1000-1599 --tmod ../build/Mods/BossPilot.tmod --parallel 64 --out .runs/seed_scan_1000.jsonl
Rows are appended as each world finishes, so a stopped scan keeps what it has and resumes past it.
"""
import argparse
import json
import shutil
import sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import desert_prefilter as dp  # noqa: E402
import run_trials as rt  # noqa: E402
import wr_money as wm  # noqa: E402


def one(tmod, seed):
    d = rt.world_dir(seed, "crimson")
    keep = d.exists()
    wld = rt.ensure_world(Path(tmod), seed, "crimson")
    row = wm.rank_row(wld)
    if not keep:
        shutil.rmtree(d, ignore_errors=True)
    return row


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("seeds", type=dp.seeds_arg)
    ap.add_argument("--tmod", required=True)
    ap.add_argument("--parallel", type=int, default=32)
    ap.add_argument("--out", type=Path, required=True)
    a = ap.parse_args()
    wm.items()
    rt.kernel_dll()
    done = {json.loads(l)["seed"] for l in a.out.open()} if a.out.exists() else set()
    todo = [s for s in a.seeds if s not in done]
    with ThreadPoolExecutor(a.parallel) as ex, a.out.open("a") as f:
        for row in ex.map(lambda s: one(a.tmod, s), todo):
            if row:
                f.write(json.dumps(row) + "\n")
                f.flush()


if __name__ == "__main__":
    main()
