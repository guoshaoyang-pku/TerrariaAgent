#!/usr/bin/env python3
"""Full-map score of chosen seeds for the fixed bench (a runner who knows the map): what the route could take, and how well
the world fits the shaft, the bridge and the dungeon trip. Run from a lane's repo like seed_scan.py:
    python3 scripts/seed_deep.py 1704,1635 --tmod ../build/Mods/BossPilot.tmod --parallel 16 --out .runs/seed_deep.jsonl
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

BOOTS = {"HermesBoots", "FlurryBoots", "SailfishBoots", "SandBoots"}
MOVE = {"CloudinaBottle", "ShinyRedBalloon", "AnkletoftheWind", "FlyingCarpet", "Aglet", "LuckyHorseshoe", "BandofRegeneration",
        "MagicMirror", "IceMirror", "GrapplingHook", "Umbrella", "CreativeWings", "WaterWalkingBoots", "Extractinator"}
KEEP = BOOTS | {"RecallPotion", "Rope", "ThrowingKnife", "Shuriken", "LesserHealingPotion", "HealingPotion", "CloudinaBottle",
                "AnkletoftheWind", "SandstorminaBottle", "MagicMirror", "IceMirror", "FlyingCarpet", "Umbrella", "ShinyRedBalloon"}
SHAFT_NEAR, BRIDGE_ROWS, BRIDGE_REACH = 100, range(0, 70), 200
RUN, DOWN, UP, OPEN, HOME = 11.0, 6.0, 4.0, 1.0, 6.0  # tiles/s, seconds; f30's opening runs and digs at about these
WANT_EXPLOSIVE, WANT_BOOTS, WANT_RECALL, WANT_CRYSTAL = 30000, 30000, 15000, 15000  # copper-equivalents a stop is worth for these


def shaft(h, tiles, x):
    """Solid rows on a 1-wide column from the surface to the underworld."""
    my = h["maxY"]
    y0, y1 = int(h["surface"]) - 40, my - 200
    return sum(1 for y in range(y0, y1) if tiles[x * my + y] - 1 >= 0 and tiles[x * my + y] - 1 not in wm.NON_SOLID)


def runway(h, tiles, x):
    """The longest open stretch on one hell row through column x's neighbourhood: a straight bridge with nothing to dig."""
    my = h["maxY"]
    top = my - 200
    best = (0, 0, 0)
    for dy in BRIDGE_ROWS:
        y, run, start = top + dy, 0, None
        for c in range(max(50, x - BRIDGE_REACH), min(h["maxX"] - 50, x + BRIDGE_REACH)):
            t = tiles[c * my + y] - 1
            if t < 0 or t in wm.NON_SOLID:
                start = c if run == 0 else start
                run += 1
                if run > best[0] and start <= x + 40 and c >= x - 40:
                    best = (run, y, start)
            else:
                run = 0
    return best


def worth(names, c):
    """What a chest brings to a shop stop: coins and the sale value (value / 5) of all that isn't kept for the route."""
    v, kept = 0, {}
    for i, n in c["items"]:
        o = names.get(i, {})
        k = o.get("key", str(i))
        if k in KEEP or k in wm.BOMBS:
            kept[k] = kept.get(k, 0) + n
        else:
            v += o.get("value", 0) // 5 * n  # a coin's value field is 5x what it is worth, as any sale is
    return v, kept


def leg(a, b):
    """Seconds between two map points for a pilot with no boots: run across, dig or fall down, climb up."""
    dy = b[1] - a[1]
    return abs(b[0] - a[0]) / RUN + (dy / DOWN if dy > 0 else -dy / UP)


def tour(h, walls, chests, names, budget, first=None):
    """A map-knowing runner's best stops in `budget` seconds: spawn, the bottle, then the stop with the most worth per added
    second, inserted where it costs least, until nothing fits. It ends anywhere: a 小退 is the way home (HOME seconds)."""
    my = h["maxY"]
    start = (h["spawnX"], h["spawnY"])
    pool = []
    for c in chests:
        if wm.locked(walls, my, c) or c["y"] >= my - 200:
            continue
        v, kept = worth(names, c)
        pool.append({"at": (c["x"], c["y"]), "v": v, "kept": kept, "crystal": 0})
    pool += [{"at": tuple(p), "v": 0, "kept": {}, "crystal": 1} for p in h.get("crystals", ()) if p[1] < my - 200]
    chest_at = {n["at"] for n in pool if not n["crystal"]} | ({(first["x"], first["y"])} if first else set())
    path = [start] + ([(first["x"], first["y"])] if first else [])
    used = {path[-1]} if first else set()
    gold, held, crystals = 0, {}, 0
    if first:
        v, kept = worth(names, first)
        gold += v
        for k, n in kept.items():
            held[k] = held.get(k, 0) + n

    def bonus(n):
        b = n["v"] + (WANT_CRYSTAL if n["crystal"] and crystals < 5 else 0)
        if any(k in wm.BOMBS for k in n["kept"]) and not any(k in wm.BOMBS for k in held):
            b += WANT_EXPLOSIVE
        if any(k in BOOTS for k in n["kept"]) and not any(k in BOOTS for k in held):
            b += WANT_BOOTS
        if "RecallPotion" in n["kept"] and "RecallPotion" not in held:
            b += WANT_RECALL
        return b

    spent = sum(leg(a, b) for a, b in zip(path, path[1:])) + OPEN * (len(path) - 1)
    while True:
        best = None
        for n in pool:
            if n["at"] in used:
                continue
            w = bonus(n)
            if w <= 0:
                continue
            for i in range(1, len(path) + 1):
                d = leg(path[i - 1], n["at"]) + OPEN
                if i < len(path):
                    d += leg(n["at"], path[i]) - leg(path[i - 1], path[i])
                if spent + d + HOME <= budget and (best is None or w / max(d, 0.5) > best[0]):
                    best = (w / max(d, 0.5), n, i, d)
        if best is None:
            break
        _, n, i, d = best
        path.insert(i, n["at"])
        used.add(n["at"])
        spent += d
        gold += n["v"]
        crystals += n["crystal"]
        for k, c in n["kept"].items():
            held[k] = held.get(k, 0) + c
    return {"gold": round(gold / 1e4, 1), "stops": len(path) - 1, "seconds": round(spent + HOME), "crystals": crystals, "held": held,
            "path": [[x - start[0], y - int(h["surface"])] for x, y in path[1:]], "stops_xy": [[x, y, int((x, y) in chest_at)] for x, y in path[1:]]}


def deep(wld, seed):
    world = dp.read_world(wld)
    h, walls, tiles, chests = world
    my, sx, sy = h["maxY"], h["spawnX"], h["spawnY"]
    names = wm.items()
    name = lambda i: names.get(i, {}).get("key", str(i))
    money = wm.score(wld, world=world)
    bottles = sorted((c for c in chests if any(i == wm.BOTTLE for i, _ in c["items"])), key=lambda c: abs(c["x"] - sx))
    js = wm.jungle_span(h, tiles)
    jx = None if js is None else (js[0] if abs(js[0] - sx) < abs(js[1] - sx) else js[1])
    legs = ([(sx, sy, bottles[0]["x"], bottles[0]["y"])] if bottles else []) + ([(sx, sy, jx, h["surface"] + 20)] if jx is not None else [])
    if bottles and jx is not None:
        legs.append((bottles[0]["x"], bottles[0]["y"], jx, h["surface"] + 20))
    cand = [c for c in chests if not wm.locked(walls, my, c) and c["y"] < h["rock"] + 150]
    near = [c for c in cand if legs and min(wm.dist_to_segment(c["x"], c["y"], *l) for l in legs) <= 30]
    if js is not None:
        jc = sorted((c for c in cand if js[0] - 40 <= c["x"] <= js[1] + 40), key=lambda c: abs(c["x"] - jx) * 5 + max(0, c["y"] - h["surface"]) * 12)
        near += [c for c in jc[:8] if c not in near]
    got = {}
    for c in near:
        for i, n in c["items"]:
            got[name(i)] = got.get(name(i), 0) + n
    columns = sorted(range(sx - SHAFT_NEAR, sx + SHAFT_NEAR + 1, 5), key=lambda x: shaft(h, tiles, x))
    col = columns[0]
    run = max((runway(h, tiles, x) + (x,) for x in columns[:6]), key=lambda r: r[0])
    return {
        "seed": seed, "spawn": [sx, sy], "bottle_dx": bottles[0]["x"] - sx if bottles else None,
        "jungle_dx": None if jx is None else jx - sx, "dungeon_dx": h["dungeonX"] - sx,
        "same_side": bool(bottles and jx is not None and (bottles[0]["x"] - sx) * (jx - sx) > 0),
        "chests": len(near), "money_g": round(sum(wm.chest_value(c) for c in near) / 1e4, 1), "piles_g": money["piles"] // 10000,
        "route_money_g": round(money["actual_total"] / 1e4, 1),
        "boots": {k: v for k, v in got.items() if k in BOOTS}, "move": {k: v for k, v in got.items() if k in MOVE},
        "explosives": {k: v for k, v in got.items() if k in wm.BOMBS}, "recall": got.get("RecallPotion", 0),
        "knives": got.get("ThrowingKnife", 0) + got.get("Shuriken", 0), "heals": got.get("LesserHealingPotion", 0) + got.get("HealingPotion", 0),
        "rope": got.get("Rope", 0), "crystals_route": money["crystals_route"], "crystals_shaft": money["crystals_shaft"],
        "shaft": {"column_dx": col - sx, "solid_rows": shaft(h, tiles, col), "at_spawn": shaft(h, tiles, sx)},
        "runway": {"len": run[0], "row": run[1], "from_dx": run[2] - sx, "column_dx": run[3] - sx},
        "best_blast": wm.blast_shaft(world, col),
        "tour_245": tour(h, walls, chests, names, 245, bottles[0] if bottles else None),
        "tour_400": tour(h, walls, chests, names, 400, bottles[0] if bottles else None),
    }


def one(tmod, seed):
    d = rt.world_dir(seed, "crimson")
    keep = d.exists()
    wld = rt.ensure_world(Path(tmod), seed, "crimson")
    row = deep(wld, seed)
    if not keep:
        shutil.rmtree(d, ignore_errors=True)
    return row


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("seeds", type=dp.seeds_arg)
    ap.add_argument("--tmod", required=True)
    ap.add_argument("--parallel", type=int, default=16)
    ap.add_argument("--out", type=Path, required=True)
    a = ap.parse_args()
    wm.items()
    rt.kernel_dll()
    with ThreadPoolExecutor(a.parallel) as ex, a.out.open("a") as f:
        for row in ex.map(lambda s: one(a.tmod, s), a.seeds):
            f.write(json.dumps(row) + "\n")
            f.flush()


if __name__ == "__main__":
    main()
