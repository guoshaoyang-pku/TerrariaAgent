#!/usr/bin/env python3
"""Pooled guard bench table: guard_pool.py ARM=TAG,TAG... ARM=TAG,... (rows from .runs/<tag>_<arm>_*/w0/out/segments.jsonl)."""
import collections, glob, json, sys

BIOME = {"hellbats": "hell", "demon": "hell", "serpent": "hell", "hell_mix": "hell", "bones": "dungeon", "casters": "dungeon",
         "bones_walk": "dungeon", "hornets": "jungle", "maneaters": "jungle", "maneaters_walk": "jungle"}
st = collections.defaultdict(lambda: [0, 0, 0])
arms = []
for spec in sys.argv[1:]:
    arm, tags = spec.split("=")
    arms.append(arm)
    for tag in tags.split(","):
        for f in glob.glob(f".runs/{tag}_{arm}_*/w0/out/segments.jsonl"):
            for l in open(f):
                r = json.loads(l)
                if r["type"] != "guard_bench":
                    continue
                s = st[(r["detail"]["scenario"], arm)]
                s[0] += 1
                s[1] += 1 if r["deaths"] or "death" in r["result"] else 0
                s[2] += r["damage_taken"]
tot = collections.defaultdict(lambda: [0, 0])
for sc in sorted({k[0] for k in st}, key=lambda x: (BIOME.get(x, ""), x)):
    row = [f"{BIOME.get(sc, '?'):8s} {sc:15s}"]
    for arm in arms:
        n, d, dm = st[(sc, arm)]
        row.append(f"{arm} {d:3d}/{n:<3d} ({d / max(1, n):4.0%}) dmg {dm / max(1, n):5.0f}")
        t = tot[(BIOME.get(sc, "?"), arm)]
        t[0] += n
        t[1] += d
    print("  ".join(row))
for b in ("hell", "dungeon", "jungle"):
    print(f"{b:8s} " + "  ".join(f"{arm} {tot[(b, arm)][1]}/{tot[(b, arm)][0]} ({tot[(b, arm)][1] / max(1, tot[(b, arm)][0]):.0%})" for arm in arms))
