#!/usr/bin/env python3
"""The tour route from campaign_wr.json: house first, then the chest tour around the bottle, then the shop with what it paid.
Stops come from seed_deep.py rows (`--deep`, one JSON row per seed); `--tour 245|400` picks the list, `--budget` the seconds.
    python3 scripts/make_tour_route.py --deep rows.jsonl --tour 245 --budget 300 --out scripts/tour_a.json
"""
import argparse
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parent
DROP = {"h_home", "g_gate", "j_chests", "g_topup", "j_arrows"}
HOUSE = ["h_wood", "h_walls", "h_bench", "h_chair", "h_door", "h_gel", "h_torch", "h_house"]


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--deep", required=True)
    ap.add_argument("--tour", default="245")
    ap.add_argument("--budget", type=int, default=300)
    ap.add_argument("--out", required=True)
    ap.add_argument("--dynamite", type=int, default=170)
    a = ap.parse_args()
    r = json.load(open(ROOT / "campaign_wr.json"))
    by = {s["name"]: s for s in r["segments"]}
    before, after = {}, {}
    for line in open(a.deep):
        row = json.loads(line)
        chests = [[x, y, *price] for x, y, is_chest, *price in row["tour_" + a.tour]["stops_xy"] if is_chest]
        bottle = [row["spawn"][0] + row["bottle_dx"]]
        i = next((n for n, c in enumerate(chests) if c[0] == bottle[0]), 0)
        before[str(row["seed"])], after[str(row["seed"])] = chests[:i], chests[i + 1:]
    by["h_house"].pop("grant", None)
    by["h_house"].pop("grant_why", None)
    t_a = {"name": "t_before", "type": "chest_tour", "tour": before, "count": a.budget, "max_seconds": a.budget + 120, "optional": True, "attempts": 1}
    t_b = {"name": "t_after", "type": "chest_tour", "tour": after, "count": a.budget, "max_seconds": a.budget + 120, "optional": True, "attempts": 1, "checkpoint": True}
    x_dyn = dict(by["x_dynamite"], count=a.dynamite, max_seconds=300)
    x_dyn.pop("flag", None)
    head = [by[n] for n in ("o_wood", "o_bench", "o_sword", "o_bow")] + [by[n] for n in HOUSE] + [t_a, by["d_bottle"], by["d_equip"], t_b, by["j_equip"], by["j_back"], x_dyn]
    used = {s["name"] for s in head} | DROP | {"d_sand"}
    r["segments"] = head + [s for s in r["segments"] if s["name"] not in used]
    Path(a.out).write_text(json.dumps(r, ensure_ascii=False, indent=1) + "\n")
    print(a.out, len(r["segments"]), "segments;", {k: len(before[k]) + len(after[k]) for k in before})


if __name__ == "__main__":
    main()
