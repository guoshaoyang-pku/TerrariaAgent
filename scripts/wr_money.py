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


KEEP_TYPES = {"RecallPotion", "MagicMirror", "IceMirror", "CellPhone", "IronBar", "LeadBar", "IronOre", "LeadOre",
              "IronskinPotion", "RegenerationPotion", "SwiftnessPotion", "ArcheryPotion", "EndurancePotion", "LifeforcePotion",
              "HeartreachPotion", "WrathPotion", "RagePotion", "ThornsPotion", "ObsidianSkinPotion"}
ROUTE_TYPES = {"Wood", "StoneBlock", "Gel", "Cobweb", "Mushroom", "SandBlock", "WorkBench", "WoodenChair", "WoodenDoor", "Torch",
               "WoodPlatform", "LesserHealingPotion", "WoodenArrow", "FlamingArrow", "JestersArrow", "FallenStar", "Bottle"}
SOLID_OR_ROPE = {213, 4}  # rope, torches (blocks are judged by create_tile below)


def sells(o, seen):
    """Purse.Junk (wide): everything without a route use sells. Kept: coins, tools, explosives, hooks, healing and the
    BuffTask potions, Recall/mirrors, arrows, blocks/platforms/torches/rope, route items, Iron/Lead bars and ores (the
    bow's metal is decided in the bag: other bars count as sold here), and one of each mobility accessory (worn)."""
    k = o["key"]
    if o["value"] < 50 or k in BOMBS or k in KEEP_TYPES or k in ROUTE_TYPES or o["pick"] > 0 or o["axe"] > 0 or o["hammer"] > 0 or "Hook" in k:
        return False
    if o["heal_life"] > 0 or o["ammo"] == ARROW:
        return False
    if o["create_tile"] >= 0 and (k.endswith("Block") or k.endswith("Platform") or o["create_tile"] in SOLID_OR_ROPE):
        return False
    if o["accessory"] and k in KEEP_ACCESSORIES and k not in seen:
        seen.add(k)
        return False
    return True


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
    (21, 0, 0): 5495, (21, 0, 1): 5352, (21, 1, 0): 12346, (21, 1, 1): 13737, (21, 1, 2): 20617, (21, 4, 2): 63467, (21, 4, 3): 66773, (21, 8, 1): 13744, (21, 8, 2): 19882, (21, 10, 1): 21471, (21, 10, 2): 29063, (21, 11, 1): 17985, (21, 11, 2): 23625, (21, 12, 0): 13181, (21, 12, 1): 13277, (21, 13, 0): 16985, (21, 15, 1): 10743, (21, 15, 2): 16940, (21, 16, 2): 41566, (21, 17, 0): 20486, (21, 17, 1): 23470, (21, 17, 2): 27133, (21, 32, 2): 27105, (21, 50, 1): 14778, (21, 50, 2): 21970, (21, 51, 1): 6931, (21, 51, 2): 23372, (467, 4, 1): 14345, (467, 4, 2): 21642, (467, 10, 1): 13523, (467, 10, 2): 21751,
}
BY_LAYER = [9095, 16119, 23508, 66751]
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
    # Explosives found on the way: Dynamite (167) and Bombs (166) in chests within 'near' of the walks, the crawl's
    # chests or the hellevator column (pots give Bombs, 1-4 on 1 pot in 7 at best: left out).
    out["dynamite_route"] = out["dynamite_shaft"] = out["bombs"] = 0
    for c in chests:
        if locked(walls, my, c):
            continue
        on_route = (c["x"], c["y"]) in taken or route and min(dist_to_segment(c["x"], c["y"], *leg) for leg in route) <= near
        on_shaft = dist_to_segment(c["x"], c["y"], *shaft) <= near
        if not (on_route or on_shaft):
            continue
        for iid, n in c["items"]:
            if iid == 167:
                out["dynamite_route" if on_route else "dynamite_shaft"] += n
            elif iid == 166:
                out["bombs"] += n
    out["life_by_skeletron"] = min(400, 100 + 20 * (out["crystals_route"] + out["crystals_shaft"]))
    out["total"] = round((out["pyramid"] + out["near_path"] + out["jungle"]) * sell_rate) + out["piles"]
    out["actual_total"] = out["actual_pyramid"] + out["actual_near"] + out["actual_jungle"] + out["piles"]
    return out


NON_SOLID = {3, 4, 5, 10, 11, 12, 13, 14, 15, 16, 18, 20, 21, 24, 26, 27, 28, 31, 33, 42, 49, 50, 51, 52, 61, 62, 69, 71, 72,
             73, 74, 77, 78, 79, 81, 82, 83, 84, 85, 86, 87, 88, 89, 90, 91, 92, 93, 94, 95, 96, 97, 98, 99, 100, 101,
             102, 103, 104, 105, 106, 110, 113, 114, 115, 125, 126, 128, 129, 132, 133, 134, 135, 136, 139, 141, 142,
             143, 144, 149, 165, 171, 172, 173, 174, 178, 184, 185, 186, 187, 201, 205, 207, 209, 210, 212, 215, 216,
             217, 218, 219, 220, 227, 228, 231, 233, 236, 237, 238, 240, 241, 242, 243, 244, 245, 246, 247, 254, 269,
             270, 271, 275, 276, 277, 278, 279, 280, 281, 282, 283, 285, 286, 287, 288, 289, 290, 291, 292, 293, 294,
             295, 296, 297, 298, 299, 300, 301, 302, 303, 304, 305, 306, 307, 308, 309, 310, 314, 316, 317, 318, 319,
             320, 323, 324, 330, 331, 332, 333, 334, 335, 337, 338, 339, 349, 352, 354, 355, 356, 358, 359, 360, 361,
             362, 363, 364, 372, 373, 374, 375, 376, 377, 378, 382, 386, 387, 388, 389, 390, 391, 392, 393, 394, 395}


def blast_shaft(world, x, blast=7, near=30):
    """A dynamite hellevator straight down at column x from the surface to the underworld: tiles within 'blast' of the
    column are gone (Dynamite's radius), so every cave they cut into opens; flood the open tiles from the shaft inside
    'near' columns either side. Returns (crystals within 'near' of the column, crystals on a cave the shaft opens,
    Dynamite in chests on those caves)."""
    h, walls, tiles, chests = world
    my = h["maxY"]
    y0, y1 = int(h["surface"]), my - 200
    x0, x1 = x - near, x + near
    seen = set()
    stack = [(i, j) for i in range(x - blast, x + blast + 1) for j in range(y0, y1)]
    seen.update(stack)
    while stack:
        i, j = stack.pop()
        for a, b in ((i + 1, j), (i - 1, j), (i, j + 1), (i, j - 1)):
            if x0 <= a <= x1 and y0 <= b < y1 and (a, b) not in seen:
                t = tiles[a * my + b] - 1
                if t < 0 or t in NON_SOLID:
                    seen.add((a, b))
                    stack.append((a, b))
    near_c = [(cx, cy) for cx, cy in h.get("crystals", ()) if abs(cx - x) <= near and y0 <= cy < y1]
    opened = [c for c in near_c if any((i, j) in seen for i in range(c[0] - 1, c[0] + 3) for j in range(c[1] - 1, c[1] + 3))]
    dyn = sum(n for c in chests if (c["x"], c["y"]) in seen and not locked(walls, my, c) for i, n in c["items"] if i == 167)
    return len(near_c), len(opened), dyn


def trees_near(world, x, near=80):
    """Forest trees within 'near' columns of x: (trees, trunk tiles, trees at least 15 tall). A trunk tile is about one Wood when felled
    (user, 2026-11-08: tall trees near spawn make the chop much faster)."""
    h, walls, tiles, chests = world
    my = h["maxY"]
    trees = tall = trunk = 0
    for i in range(max(0, x - near), min(h["maxX"], x + near + 1)):
        run = 0
        for j in range(40, int(h["surface"]) + 20):
            if tiles[i * my + j] - 1 == 5:
                run += 1
            else:
                if run >= 4:
                    trees += 1
                    trunk += run
                    tall += run >= 15
                run = 0
    return trees, trunk, tall


def rank_row(path):
    try:
        world = dp.read_world(path)
    except Exception as e:  # noqa: BLE001 (a world still being written)
        return None
    items()
    h = world[0]
    b = dp.scan_world(world)
    o = score(path, world=world)
    import re
    walls, chests = world[1], world[3]
    dyn = [0, 0, 0, 0]
    for c in chests:
        if not locked(walls, h["maxY"], c):
            dyn[layer(h, c["y"])] += sum(n for i, n in c["items"] if i == 167)
    o.update(seed=int(re.search(r"(\d+)$", Path(path).parent.parent.name).group(1)), accepted=b["accepted"], bottle=bool(b["bottles"]),
             size=h["maxX"], dynamite_world=dyn, blast_shaft=blast_shaft(world, h["spawnX"]),
             # The column a runner who knows the map would blast: the most crystals opened within 100 tiles of spawn.
             best_shaft=max((blast_shaft(world, h["spawnX"] + dx) + (dx,) for dx in range(-100, 101, 10)), key=lambda r: (r[1], -abs(r[3]))), crystals_world=len(h.get("crystals", ())),
             trees=trees_near(world, h["spawnX"]),
             pyramids=sum(1 for c in chests if c["tile"] in (21, 467) and dp.kind(walls, world[2], h["maxY"], c["x"], c["y"]) == "pyramid"))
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
