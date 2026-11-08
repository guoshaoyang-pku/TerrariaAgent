#!/usr/bin/env python3
"""Shaft plans on a seed's real tiles (a checkpoint's tiles.gz). For each column near the spawn: the solid and open rows down a 2-wide line, then
seconds against gold for every mix of perch-fed stretch and pick, at rates measured by shaft_feed runs, not paper. Blast rules from the kernel
(Projectile.Kill, ExplodeTiles): Dynamite radius 7, Bomb radius 4; Grenades break no tiles.
Second layer (--detours): chests, crystals and gems within reach of a column's line, priced in gold per second against the tour's own rate.
    python3 scripts/shaft_search.py --tiles dir --seeds 1088 1266 --dyn-rows 4.7 --dyn-rate 6 --bomb-rows 0.85 --bomb-rate 2 --pick-rate 1.4
"""
import argparse
import gzip
import json
from pathlib import Path

import numpy as np

W, H = 4200, 1200
HELL = 1100  # the underworld's first row on a small world
HEART, CHEST, GEMS = 12, (21, 467), (63, 64, 65, 66, 67, 68)
NONSOLID = {3, 4, 5, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 24, 26, 27, 28, 31, 33, 34, 35, 36, 42, 49, 50, 52, 55, 61, 62, 71, 72, 73, 74, 77, 78, 79, 80, 81, 82, 83, 84, 85, 86, 87, 88, 89, 90, 91, 92, 93, 94, 95, 96, 97, 98, 99, 100, 101, 102, 103, 104, 105, 106, 110, 113, 114, 115, 124, 125, 126, 128, 129, 132, 133, 134, 135, 136, 137, 138, 139, 141, 142, 143, 144, 149, 165, 171, 172, 173, 174, 178, 184, 185, 186, 187, 201, 205, 207, 209, 210, 212, 215, 216, 217, 218, 219, 220, 227, 228, 231, 233, 236, 237, 238, 240, 241, 242, 243, 244, 245, 246, 247}


def load(path):
    raw = gzip.open(path).read()
    a = np.frombuffer(raw, dtype=np.dtype([("t", "<i2"), ("w", "<u2"), ("l", "u1"), ("b", "u1")]))
    return a.reshape(W, H)


def line(m, c):
    """Rows of the 2-wide column from the surface to the underworld: solid, open, wet."""
    tile = m["t"][c:c + 2]
    solid = (tile >= 0) & ~np.isin(tile, list(NONSOLID))
    any_solid = solid.any(axis=0)
    top = int(np.argmax(any_solid[60:])) + 60
    body = any_solid[top:HELL]
    wet = (m["l"][c:c + 2, top:HELL] > 100).any(axis=0)
    return top, int(body.sum()), int((~body).sum()), int(wet.sum())


def plan(solid, open_, blast_rows, stick_rows, stick_rate, price, pick_rate, overhead, stage, fall=30.0):
    """Blast `blast_rows` of the solid rows, the pick the rest. Seconds, gold."""
    stages = -(-blast_rows // stage) if blast_rows else 0
    sticks = blast_rows / stick_rows
    secs = blast_rows / stick_rate + (solid - blast_rows) / pick_rate + open_ / fall + stages * overhead
    return secs, sticks * price / 10000.0, sticks


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--tiles", required=True)
    ap.add_argument("--seeds", type=int, nargs="+", default=[1088, 1266, 1836, 2062, 47])
    ap.add_argument("--dyn-rows", type=float, default=4.7)
    ap.add_argument("--dyn-rate", type=float, default=6.0)
    ap.add_argument("--bomb-rows", type=float, default=0.85)
    ap.add_argument("--bomb-rate", type=float, default=1.9)
    ap.add_argument("--pick-rate", type=float, default=1.4)
    ap.add_argument("--overhead", type=float, default=8.0)
    ap.add_argument("--stage", type=int, default=190)
    ap.add_argument("--reach", type=int, default=100)
    ap.add_argument("--detours", action="store_true")
    ap.add_argument("--tour-rate", type=float, default=0.05, help="gold per second the money stage earns")
    a = ap.parse_args()
    out = {}
    for seed in a.seeds:
        m = load(Path(a.tiles) / f"{seed}.gz")
        st = json.load(open(Path(a.tiles) / f"{seed}.json"))
        x0 = st["Position"][0]
        rows = []
        for c in range(max(50, x0 - a.reach), min(W - 50, x0 + a.reach), 2):
            top, solid, open_, wet = line(m, c)
            rows.append((solid + wet * 3, c, top, solid, open_, wet))
        rows.sort()
        best = rows[0]
        _, c, top, solid, open_, wet = best
        pts = []
        for name, sr, rate, price in (("Dynamite", a.dyn_rows, a.dyn_rate, 2000), ("Bomb", a.bomb_rows, a.bomb_rate, 300)):
            for frac in (0, 0.25, 0.5, 0.75, 1.0):
                s, g, n = plan(solid, open_, int(solid * frac), sr, rate, price, a.pick_rate, a.overhead, a.stage)
                pts.append((round(s), round(g, 1), name, frac, round(n)))
        pts.sort()
        front, low = [], 1e9
        for p in pts:
            if p[1] < low:
                front.append(p)
                low = p[1]
        print(f"seed {seed}: pilot column {x0}, best column {c} ({c - x0:+d}), top {top}, solid {solid}, open {open_}, wet {wet}; median solid {rows[len(rows) // 2][3]}")
        for p in front:
            print(f"   {p[0]:4d} s  {p[1]:5.1f} g  {p[2]:8s} on {int(p[3] * 100):3d}% of the solid rows, {p[4]} used")
        out[seed] = {"column": c, "solid": solid, "open": open_, "wet": wet, "front": front}
        if a.detours:
            hits = []
            t = m["t"]
            for x in range(c - 40, c + 42):
                for y in range(top, HELL):
                    k = t[x, y]
                    if k == HEART and t[x - 1, y] != HEART and t[x, y - 1] != HEART:
                        hits.append(("crystal", abs(x - c), y))
                    elif k in CHEST and t[x - 1, y] not in CHEST and t[x, y - 1] not in CHEST:
                        hits.append(("chest", abs(x - c), y))
            gems = int(np.isin(t[c - 12:c + 14, top:HELL], GEMS).sum())
            for kind, dx, y in sorted(hits, key=lambda h: h[1])[:8]:
                secs = 2 * dx / 8.0 + 4
                gold = 1.5 if kind == "chest" else 0.0
                verdict = "take" if gold / secs >= a.tour_rate else "skip"
                print(f"     detour {kind} {dx} columns off at row {y}: +{secs:.0f} s, ~{gold} g, {verdict}")
            print(f"     gem tiles within 12 columns: {gems}")
    return out


if __name__ == "__main__":
    main()
