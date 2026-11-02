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


def score(path, near=30, jungle_chests=5, sell_rate=1.0):
    """Money (copper) along the planned route by the jungle exit, by source. The walks are straight lines at the
    surface line: spawn -> the best bottle chest -> spawn, spawn -> the jungle's near edge; 'near' tiles either side."""
    h, walls, tiles, chests = dp.read_world(path)
    my, sx, sy = h["maxY"], h["spawnX"], h["spawnY"]
    surf = h["surface"]
    bottles = [c for c in chests if any(i == BOTTLE for i, _ in c["items"])]
    bottles.sort(key=lambda c: abs(c["x"] - sx) + max(0, c["y"] - sy))
    out = {"pyramid": 0, "near_path": 0, "piles": 0, "jungle": 0, "n_near": 0, "n_piles": 0}
    taken = set()
    if bottles:
        b = bottles[0]
        for c in chests:  # the pyramid: chests on Sandstone Brick near the bottle chest
            if abs(c["x"] - b["x"]) < 110 and -80 < c["y"] - b["y"] < 120 and dp.kind(walls, tiles, my, c["x"], c["y"]) == "pyramid":
                out["pyramid"] += chest_value(c)
                taken.add((c["x"], c["y"]))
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
            out["near_path"] += chest_value(c)
            out["n_near"] += 1
            taken.add((c["x"], c["y"]))
    for x in range(h["maxX"]):
        base = x * my
        for y in range(int(surf) - 100, min(my, int(h["rock"]) + 150)):
            if tiles[base + y] - 1 == GOLD_PILE and legs and min(dist_to_segment(x, y, *leg) for leg in legs) <= near:
                out["piles"] += 10000
                out["n_piles"] += 1
    if js is not None:
        # The crawl takes the nearest chests by Resources.TravelEstimate from the jungle's near edge.
        jc = [c for c in chests if (c["x"], c["y"]) not in taken and js[0] - 40 <= c["x"] <= js[1] + 40
              and c["y"] < h["rock"] + 150 and not locked(walls, my, c)]
        te = lambda c: abs(c["x"] - jx) * 5 + max(0, c["y"] - surf) * 12
        out["jungle"] = sum(chest_value(c) for c in sorted(jc, key=te)[:jungle_chests])
    out["total"] = round((out["pyramid"] + out["near_path"] + out["jungle"]) * sell_rate) + out["piles"]
    return out


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--items", help="items.jsonl (default .runs/_kb/items.jsonl)")
    ap.add_argument("--table", nargs="+", help="world files: print the expected value table")
    ap.add_argument("--score", nargs="+", help="world files: print the route money score")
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


if __name__ == "__main__":
    main()
