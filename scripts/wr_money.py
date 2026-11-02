#!/usr/bin/env python3
"""Money a WR runner can collect by the jungle exit, read from a world file (scripts/desert_prefilter.read_world).

What a chest is worth to the route: its coins plus what the shop pays for the items the route sells (Purse.Junk in
mod/BossPilot/Campaign/WrShopping.cs, ported below; sale price = Item.value / 5). Item values come from the kernel's
item table (work/speedrun-kb: docs/kb/data/items.jsonl), passed with --items or found at .runs/_kb/items.jsonl.

Two uses:
  * `--table seeds...`: the expected value of a chest by its type and style and depth layer, averaged over many
    worlds. That is what a runner can know before opening one (the world generator's loot tables, not the
    contents); printed as the C# table ChestDetour.Expected (mod/BossPilot/Campaign/WrShopping.cs) uses.
  * `score(world)`: the money reachable along the planned route by the jungle exit (desert_prefilter adds it):
    the pyramid's chests, chests and Gold Coin Piles near the walks spawn -> pyramid and spawn -> jungle, and the
    jungle crawl's nearest chests (5, the route opens 4-8 in ~15-25 min).
"""

import argparse
import json
import math
import sys
from collections import defaultdict
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import desert_prefilter as dp  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
KB_ITEMS = ROOT / ".runs" / "_kb" / "items.jsonl"
COINS = {71, 72, 73, 74}
BOTTLE = 857
GOLD_PILE = 332  # TileID.GoldCoinPile: one Gold Coin per tile (CampsiteBiome)
KEEP_ACCESSORIES = {"SandstorminaBottle", "CloudinaBottle", "HermesBoots", "FlurryBoots", "SailfishBoots", "SandBoots",
                    "AnkletoftheWind", "LuckyHorseshoe", "ShinyRedBalloon"}
BOMBS = {"Bomb", "StickyBomb", "BouncyBomb", "Dynamite", "StickyDynamite", "BouncyDynamite", "Grenade", "StickyGrenade",
         "BouncyGrenade", "ScarabBomb", "DirtBomb", "StickyDirtBomb", "BombFish", "PartyGirlGrenade", "MolotovCocktail"}
SOLD_NAMED = {"CopperBar", "TinBar", "CopperOre", "TinOre", "Stinger", "Vine", "BeeWax", "JungleRose", "Bezoar",
              "AntlionMandible", "Feather", "Lens", "AmberMosquito", "FossilOre", "Amethyst", "Topaz", "Sapphire",
              "Emerald", "Ruby", "Diamond", "Amber", "GoodieBag", "HoneyDispenser", "SandcastleBucket", "SharkBait",
              "HerbBag", "FlareGun", "AncientChisel", "Radar"}
ARROW, BULLET = 40, 97
LAYERS = ("surface", "underground", "cavern", "underworld")

_items = None


def items(path=None):
    global _items
    if _items is None:
        _items = {}
        for line in open(path or KB_ITEMS):
            o = json.loads(line)
            _items[o["id"]] = o
    return _items


def sells(o, seen):
    """Purse.Junk for one item (route kit and route items aside: chests do not hold them)."""
    if o["value"] < 50 or o["key"] in BOMBS or o["pick"] > 0 or o["axe"] > 0 or o["hammer"] > 0 or "Hook" in o["key"]:
        return False
    if o["heal_life"] > 0 or o["buff"] > 0 and o["consumable"] or o["ammo"] == ARROW:
        return False
    if o["accessory"]:
        if o["key"] in KEEP_ACCESSORIES and o["key"] not in seen:
            seen.add(o["key"])
            return False
        return True
    return (o["head"] >= 0 or o["body"] >= 0 or o["legs"] >= 0) or o["damage"] > 0 and o["ammo"] == 0 \
        or o["ammo"] == BULLET or o["use_ammo"] == BULLET or "FishingPole" in o["key"] or o["key"] in SOLD_NAMED


def chest_value(chest, seen=None):
    """Copper the route gets from a chest: coins plus the shop price of what it sells."""
    it, seen, v = items(), set() if seen is None else seen, 0
    for iid, n in chest["items"]:
        o = it.get(iid)
        if o is None:
            continue
        if iid in COINS or o["key"] in ("CopperCoin", "SilverCoin", "GoldCoin", "PlatinumCoin"):
            v += o["value"] // 5 * n
        elif sells(o, seen):
            v += o["value"] // 5 * n
    return v


def layer(h, y):
    if y < h["surface"]:
        return 0
    if y < h["rock"]:
        return 1
    return 2 if y < h["maxY"] - 200 else 3


def locked(walls, my, c):
    """Dungeon chests (locked gold, biome chests) sit on dungeon walls."""
    return walls[c["x"] * my + c["y"]] in (7, 8, 9, 94, 95, 96, 97, 98, 99)


def table(worlds):
    """Mean value per (tile, style, layer) over the worlds' unlocked, non-dungeon chests."""
    acc = defaultdict(list)
    for path in worlds:
        h, walls, tiles, chests = dp.read_world(path)
        for c in chests:
            if c["tile"] is None or locked(walls, h["maxY"], c) or any(i == BOTTLE for i, _ in c["items"]):
                continue
            acc[(c["tile"], c["style"], layer(h, c["y"]))].append(chest_value(c))
    return acc


def dist_to_segment(px, py, ax, ay, bx, by):
    dx, dy = bx - ax, by - ay
    t = 0 if dx == dy == 0 else max(0, min(1, ((px - ax) * dx + (py - ay) * dy) / (dx * dx + dy * dy)))
    return math.hypot(px - (ax + t * dx), py - (ay + t * dy))


def jungle_span(h, tiles):
    my, cols = h["maxY"], []
    for x in range(0, h["maxX"], 4):
        for y in range(50, int(h["rock"])):
            t = tiles[x * my + y] - 1
            if t in (59, 60):
                cols.append(x)
                break
            if t >= 0 and t not in (3, 5, 20, 61, 74, 73, 71, 72, 233, 82, 83, 84, 185, 186, 187, 4, 10, 11, 15, 18, 14):
                break
    return (min(cols), max(cols)) if cols else None


# ChestValue.Expected in mod/BossPilot/Campaign/WrShopping.cs (wr_money.py --table over 124 worlds): copper by
# (tile, style, layer); any other chest takes its layer's mean. What a runner knows before opening a chest.
EXPECTED = {
    (21, 0, 0): 5254, (21, 0, 1): 5260, (21, 1, 0): 11652, (21, 1, 1): 11225, (21, 1, 2): 15128,
    (21, 4, 2): 42500, (21, 4, 3): 45806, (21, 8, 1): 10821, (21, 8, 2): 14100,
    (21, 10, 1): 19680, (21, 10, 2): 23395, (21, 11, 1): 11257, (21, 11, 2): 15570,
    (21, 12, 0): 6932, (21, 12, 1): 5243, (21, 13, 0): 6614, (21, 15, 1): 1320, (21, 15, 2): 8132,
    (21, 16, 2): 7500, (21, 17, 0): 19685, (21, 17, 1): 21716, (21, 17, 2): 23929,
    (21, 32, 2): 16542, (21, 50, 2): 15258, (21, 51, 2): 17755,
    (467, 4, 1): 11766, (467, 4, 2): 15752, (467, 10, 1): 6311, (467, 10, 2): 9765,
}
BY_LAYER = [7300, 13430, 15728, 45796]
# A pyramid chest (48 over ~160 worlds: Sandstorm in a Bottle 23, Flying Carpet 17, Pharaoh's set 6): coins and
# shop value, the bottle kept; mean 0.64 g, the best 1.7 g.
PYRAMID_EV = 6416


def expected_value(h, c):
    l = layer(h, c["y"])
    return EXPECTED.get((c["tile"], c["style"], l), BY_LAYER[l])


def score(path, near=30, jungle_chests=5, sell_rate=1.0, world=None):
    """Money (copper) and Life Crystals along the planned route, by source. Money is the expected value of each chest
    (EXPECTED, by type and depth: what a runner can know; 'actual_*' is the contents, for reference) plus Gold Coin
    Piles (seen on the ground). The walks are straight lines: spawn -> the best bottle chest, spawn -> the jungle's
    near edge, 'near' tiles either side; the jungle crawl's 5 chests nearest that edge; the hellevator column straight
    down from spawn to the underworld (crystals within 'near' tiles of it count apart: 'crystals_shaft')."""
    h, walls, tiles, chests = world or dp.read_world(path)
    my, sx, sy = h["maxY"], h["spawnX"], h["spawnY"]
    surf = h["surface"]
    bottles = [c for c in chests if any(i == BOTTLE for i, _ in c["items"])]
    bottles.sort(key=lambda c: abs(c["x"] - sx) + max(0, c["y"] - sy))
    out = {"pyramid": 0, "near_path": 0, "piles": 0, "jungle": 0, "actual_pyramid": 0, "actual_near": 0, "actual_jungle": 0,
           "n_pyramid": 0, "n_near": 0, "n_piles": 0}
    taken = set()

    def add(key, c):
        out[key] += PYRAMID_EV if key == "pyramid" else expected_value(h, c)
        out["actual_" + ("near" if key == "near_path" else key)] += chest_value(c)
        taken.add((c["x"], c["y"]))

    if bottles:
        b = bottles[0]
        for c in chests:  # the pyramid: chests on Sandstone Brick near the bottle chest
            if abs(c["x"] - b["x"]) < 110 and -80 < c["y"] - b["y"] < 120 and dp.kind(walls, tiles, my, c["x"], c["y"]) == "pyramid":
                add("pyramid", c)
                out["n_pyramid"] += 1
    js = jungle_span(h, tiles)
    jx = None if js is None else (js[0] if abs(js[0] - sx) < abs(js[1] - sx) else js[1])
    legs = []
    if bottles:
        legs.append((sx, sy, bottles[0]["x"], bottles[0]["y"]))
    if jx is not None:
        legs.append((sx, sy, jx, surf + 20))
    for c in chests:
        if (c["x"], c["y"]) in taken or locked(walls, my, c) or not legs:
            continue
        if min(dist_to_segment(c["x"], c["y"], *leg) for leg in legs) <= near:
            add("near_path", c)
            out["n_near"] += 1
    for x in range(h["maxX"]):
        base = x * my
        for y in range(int(surf) - 100, min(my, int(h["rock"]) + 150)):
            if tiles[base + y] - 1 == GOLD_PILE and legs and min(dist_to_segment(x, y, *leg) for leg in legs) <= near:
                out["piles"] += 10000
                out["n_piles"] += 1
    jungle_at = []
    if js is not None:
        # The crawl takes the nearest chests by Resources.TravelEstimate from the jungle's near edge.
        jc = [c for c in chests if (c["x"], c["y"]) not in taken and js[0] - 40 <= c["x"] <= js[1] + 40
              and c["y"] < h["rock"] + 150 and not locked(walls, my, c)]
        te = lambda c: abs(c["x"] - jx) * 5 + max(0, c["y"] - surf) * 12
        for c in sorted(jc, key=te)[:jungle_chests]:
            add("jungle", c)
            jungle_at.append((jx, surf + 20, c["x"], c["y"]))
    shaft = (sx, surf, sx, my - 200)
    route = legs + jungle_at
    out["crystals_route"] = sum(1 for x, y in h.get("crystals", ()) if route and min(dist_to_segment(x, y, *leg) for leg in route) <= near)
    out["crystals_shaft"] = sum(1 for x, y in h.get("crystals", ()) if dist_to_segment(x, y, *shaft) <= near
                                and not (route and min(dist_to_segment(x, y, *leg) for leg in route) <= near))
    out["life_by_skeletron"] = min(400, 100 + 20 * (out["crystals_route"] + out["crystals_shaft"]))
    out["total"] = round((out["pyramid"] + out["near_path"] + out["jungle"]) * sell_rate) + out["piles"]
    out["actual_total"] = out["actual_pyramid"] + out["actual_near"] + out["actual_jungle"] + out["piles"]
    return out


def rank_row(path):
    try:
        world = dp.read_world(path)
    except Exception as e:  # noqa: BLE001 (a world still being written)
        return None
    items()
    h = world[0]
    b = dp.scan_world(world)
    o = score(path, world=world)
    o.update(seed=int(Path(path).parent.parent.name.split("_c")[1]), accepted=b["accepted"], bottle=bool(b["bottles"]))
    return o


def report(rows, gold=25, crystals=8):
    def dist(key, scale=1e4):
        v = sorted(r[key] / scale for r in rows)
        q = lambda f: v[min(len(v) - 1, int(f * len(v)))]
        return f"min {v[0]:.1f}  p25 {q(.25):.1f}  median {q(.5):.1f}  p75 {q(.75):.1f}  p90 {q(.9):.1f}  max {v[-1]:.1f}"
    acc = [r for r in rows if r["accepted"]]
    print(f"{len(rows)} worlds, {sum(r['bottle'] for r in rows)} with a bottle chest, {len(acc)} accepted (bottle in reach)")
    print("expected gold, all worlds:", dist("total"))
    print("actual gold, all worlds:  ", dist("actual_total"))
    cr = lambda r: r["crystals_route"] + r["crystals_shaft"]
    for r in rows:
        r["crystals"] = cr(r)
    print("crystals route+shaft:     ", dist("crystals", 1))
    ok = [r for r in acc if r["total"] >= gold * 1e4 and cr(r) >= crystals]
    print(f"accepted with >= {gold} g expected and >= {crystals} crystals: {len(ok)}")
    best = sorted(acc, key=lambda r: (r["total"], cr(r)), reverse=True)[:10]
    print("top 10 accepted by expected gold:")
    for r in best:
        print(f"  seed {r['seed']:>4}: {r['total'] / 1e4:5.1f} g expected ({r['actual_total'] / 1e4:5.1f} actual; pyramid {r['pyramid'] / 1e4:.1f}"
              f" near {r['near_path'] / 1e4:.1f} piles {r['piles'] / 1e4:.0f} jungle {r['jungle'] / 1e4:.1f}); crystals {r['crystals_route']} route + {r['crystals_shaft']} shaft")


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--items", help="items.jsonl (default .runs/_kb/items.jsonl)")
    ap.add_argument("--table", nargs="+", help="world files: print the expected value table")
    ap.add_argument("--score", nargs="+", help="world files: print the route money score")
    ap.add_argument("--rank", nargs="+", help="world files: score every one (4 processes), print the distribution and the best")
    ap.add_argument("--out", help="with --rank: write every row as JSON here")
    a = ap.parse_args()
    items(a.items)
    if a.table:
        acc = table(a.table)
        by_layer = defaultdict(list)
        for (t, s, l), v in acc.items():
            by_layer[l] += v
        for l in range(4):
            v = by_layer[l]
            print(f"// layer {LAYERS[l]}: {len(v)} chests, mean {sum(v) / max(1, len(v)):.0f} c")
        for (t, s, l), v in sorted(acc.items()):
            if len(v) >= 5:
                print(f"[({t}, {s}, {l})] = {round(sum(v) / len(v))},  // n {len(v)}")
    if a.score:
        for p in a.score:
            print(p, score(p))
    if a.rank:
        from multiprocessing import Pool
        with Pool(4) as pool:
            rows = [r for r in pool.map(rank_row, a.rank) if r]
        if a.out:
            Path(a.out).write_text(json.dumps(rows, indent=0) + "\n")
        report(rows)


if __name__ == "__main__":
    main()
