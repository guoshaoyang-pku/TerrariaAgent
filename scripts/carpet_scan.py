#!/usr/bin/env python3
"""Flying Carpet and double-jump census over screened seeds (desert_prefilter's world reader and bound).

For each seed: regenerate the small Classic Crimson world (as seed_scan.py does, deleted after unless it was cached),
read its chests (desert_prefilter.read_world) and list every chest holding a Flying Carpet (934) or a double-jump bottle:
Sandstorm in a Bottle 857, Cloud in a Bottle 53, Blizzard in a Bottle 987, Tsunami in a Bottle 3201. Each find has its
kind (pyramid / underground desert / other, desert_prefilter.kind), dx from spawn and whether it is within the
prefilter's bound (|dx| <= 600 and y <= rockLayer + 150). One JSON row per seed, appended.

    python3 scripts/carpet_scan.py --seeds-from .runs/seed_scan_3.jsonl --tmod ../build/Mods/BossPilot.tmod --parallel 24 --out .runs/carpet_scan_3.jsonl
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

CARPET = 934
DOUBLE_JUMPS = {857: "SandstorminaBottle", 53: "CloudinaBottle", 987: "BlizzardinaBottle", 3201: "TsunamiinaBottle"}


def one(tmod, seed):
    d = rt.world_dir(seed, "crimson")
    keep = d.exists()
    wld = rt.ensure_world(Path(tmod), seed, "crimson")
    h, walls, tiles, chests = dp.read_world(wld)
    finds = []
    for c in chests:
        ids = {i for i, _ in c["items"]}
        got = [n for i, n in DOUBLE_JUMPS.items() if i in ids] + (["FlyingCarpet"] if CARPET in ids else [])
        if not got:
            continue
        dx = c["x"] - h["spawnX"]
        finds.append({"items": got, "x": c["x"], "y": c["y"], "dx": dx, "kind": dp.kind(walls, tiles, h["maxY"], c["x"], c["y"]),
                      "in_bound": abs(dx) <= dp.MAX_DX and c["y"] <= h["rock"] + dp.CAVERN_MARGIN,
                      "above_hell": c["y"] < h["maxY"] - 200})
    if not keep:
        shutil.rmtree(d, ignore_errors=True)
    carpet_pyr = any("FlyingCarpet" in f["items"] and f["kind"] == "pyramid" and f["in_bound"] for f in finds)
    dj_bound = any(set(f["items"]) & set(DOUBLE_JUMPS.values()) and f["in_bound"] for f in finds)
    dj_any = any(set(f["items"]) & set(DOUBLE_JUMPS.values()) and f["above_hell"] for f in finds)
    bottle = any("SandstorminaBottle" in f["items"] and f["in_bound"] for f in finds)
    return {"seed": seed, "carpet_pyramid_in_bound": carpet_pyr, "double_jump_in_bound": dj_bound, "double_jump_above_hell": dj_any,
            "bottle_in_bound": bottle, "finds": finds}


def safe(tmod, seed):
    try:
        return one(tmod, seed)
    except Exception as e:  # a world that fails to generate is listed, not fatal
        return {"seed": seed, "error": repr(e)[:200]}


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--seeds-from", required=True, help="a seed_scan jsonl: its rows' seeds")
    ap.add_argument("--tmod", required=True)
    ap.add_argument("--parallel", type=int, default=16)
    ap.add_argument("--out", type=Path, required=True)
    a = ap.parse_args()
    seeds = sorted({json.loads(l)["seed"] for l in open(a.seeds_from) if l.strip()})
    done = {json.loads(l)["seed"] for l in open(a.out)} if a.out.exists() else set()
    todo = [s for s in seeds if s not in done]
    print(f"{len(seeds)} seeds, {len(todo)} to scan", flush=True)
    with ThreadPoolExecutor(a.parallel) as ex, open(a.out, "a") as f:
        for row in ex.map(lambda s: safe(a.tmod, s), todo):
            f.write(json.dumps(row) + "\n")
            f.flush()


if __name__ == "__main__":
    main()
