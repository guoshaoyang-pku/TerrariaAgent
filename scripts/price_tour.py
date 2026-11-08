#!/usr/bin/env python3
"""The best chest tour on the pilot's own plans: rows from a `chest_price` step (scripts/chest_price.json), not straight lines.
Randomised insertion over the leg matrix, from the spawn, ending anywhere (HOME seconds of 小退 back). Gold is sale value.
The tour opens with the stops that bring an explosive and 50 silver in coin within NEED_BY seconds: the Merchant and Demolitionist
move in by day only, on what the bag carries, and goods do not count (tours E-G: 34 of 90 runs timed out at the shop at night, 13
never saw the Merchant). Of the openings that fit, the one with the best tour wins.
With `--deep` (seed_deep.py rows) the bottle's chest is a stop that sells for nothing, and its legs are capped at 1.5x a straight line
+ 30 s: d_bottle goes in from above (f30: 90-137 s from the spawn) where the planner's chest goal tunnels in (seed 2219: 396 s).
    python3 scripts/price_tour.py run_dir [run_dir ...] --budget 245 400 --deep rows.jsonl --out tours.jsonl
"""
import argparse
import json
import random
from pathlib import Path

OPEN, HOME, TRIES, NEED_BY, COINS, OPENINGS = 1.0, 6.0, 150, 200, 5000, 8


def load(run):
    for line in open(Path(run) / "w0/out/segments.jsonl"):
        r = json.loads(line)
        if r["segment"] == "price":
            d = r["detail"]
            return d["chests"], {(i, j): s / 10 for i, j, s in d["legs"]}, d
    raise SystemExit(f"{run}: no price row")


def cost(path, legs):
    return sum(legs.get(ab, 1e9) + OPEN for ab in zip(path, path[1:]))


def straight(a, b):
    dy = b["y"] - a["y"]
    return abs(b["x"] - a["x"]) / 11 + (dy / 6 if dy > 0 else -dy / 4)


def cap_bottle(chests, legs, b):
    for i, c in enumerate(chests):
        if i != b:
            for ab, s in (((i, b), straight(c, chests[b])), ((b, i), straight(chests[b], c))):
                legs[ab] = min(legs.get(ab, 1e9), s * 1.5 + 30)


def openings(chests, legs, bottle):
    """Up to OPENINGS stop lists, cheapest first, that carry an explosive and COINS by NEED_BY; [[]] if none fits."""
    near = [i for i in range(1, len(chests)) if i != bottle and legs.get((0, i), 1e9) <= NEED_BY]
    fits = []
    for a in near:
        for path in [[a]] + [[a, b] for b in range(1, len(chests)) if b not in (a, bottle)]:
            got = [chests[i] for i in path]
            if any(c.get("bomb") for c in got) and sum(c.get("coins", 0) for c in got) >= COINS and cost([0] + path, legs) <= NEED_BY:
                fits.append((cost([0] + path, legs), path))
    return [p for _, p in sorted(fits)[:OPENINGS]] or [[]]


def best_tour(chests, legs, budget, rng, bottle=None):
    best = max((one_tour(chests, legs, budget, rng, bottle, first) for first in openings(chests, legs, bottle)), key=lambda t: t[1])
    return best


def one_tour(chests, legs, budget, rng, bottle, first):
    worth = [0 if i == bottle else c["value"] for i, c in enumerate(chests)]
    start = [0] + first + ([] if bottle is None else [bottle])
    last = 0 if bottle is None else 1  # the bottle ends the tour: its way out is d_bottle's 小退, not a leg
    best, best_gold = start, 0
    for _ in range(TRIES):
        path, gold, spent = list(start), sum(worth[i] for i in first), cost(start, legs)
        noise = {i: rng.uniform(0.6, 1.4) for i in range(len(chests))}
        while True:
            pick = None
            for n in range(1, len(chests)):
                if n in path or worth[n] <= 0:
                    continue
                for k in range(1 + len(first), len(path) + 1 - last):
                    d = cost(path[:k] + [n] + path[k:], legs) - spent
                    if spent + d + HOME <= budget and (pick is None or worth[n] * noise[n] / max(d, 0.5) > pick[0]):
                        pick = (worth[n] * noise[n] / max(d, 0.5), n, k, d)
            if pick is None:
                break
            _, n, k, d = pick
            path.insert(k, n)
            spent += d
            gold += worth[n]
        if gold > best_gold:
            best, best_gold = path, gold
    return best, best_gold


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("runs", nargs="+")
    ap.add_argument("--budget", type=int, nargs="+", default=[245, 400])
    ap.add_argument("--deep")
    ap.add_argument("--out")
    a = ap.parse_args()
    deep = {r["seed"]: r for r in map(json.loads, open(a.deep))} if a.deep else {}
    rows = []
    for run in a.runs:
        chests, legs, d = load(run)
        seed = int(Path(run).name.split("_")[1][1:])
        info = deep.get(seed)
        bottle = next((i for i, c in enumerate(chests) if info and c["x"] == info["spawn"][0] + info["bottle_dx"]), None)
        if bottle is not None:
            cap_bottle(chests, legs, bottle)
        row = {"run": Path(run).name, "seed": seed, "spawn": info and info["spawn"], "bottle_dx": info and info["bottle_dx"], "has_bottle": bottle is not None, "chests": len(chests) - 1, "planned": d["planned"], "unreached": d["unreached"], "ms": d["ms"],
               "nearest_s": round(min(s for (i, _), s in legs.items() if i == 0), 1)}
        for b in a.budget:
            path, gold = best_tour(chests, legs, b, random.Random(1), bottle)
            row[f"tour_{b}"] = {"gold": round(gold / 1e4, 1), "stops": len(path) - 1, "seconds": round(cost(path, legs) + HOME),
                                "stops_xy": [[chests[i]["x"], chests[i]["y"], 1, round(legs[ab] + 0.5)] for i, ab in zip(path[1:], zip(path, path[1:]))]}
        rows.append(row)
        print(row["run"], row["chests"], "chests,", row["unreached"], "of", row["planned"], "legs unreached, nearest", row["nearest_s"], "s |",
              " | ".join(f"{b} s: {row[f'tour_{b}']['gold']} g in {row[f'tour_{b}']['stops']} stops" for b in a.budget))
    if a.out:
        Path(a.out).write_text("".join(json.dumps(r) + "\n" for r in rows))


if __name__ == "__main__":
    main()
