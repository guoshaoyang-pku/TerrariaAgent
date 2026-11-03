#!/usr/bin/env python3
"""Seed prefilter for the Classic WR route: keep only worlds with a reachable Sandstorm in a Bottle.

The route's first segment (step `desert_bottle`, mod/BossPilot/Campaign/DesertBottle.cs) walks from spawn to a
chest holding a Sandstorm in a Bottle; a world without one is rerolled (the user's rule). For each seed this
generates the small Classic Crimson template world the harness already uses (run_trials.ensure_world, one
server -autocreate per seed, cached in .runs/_world_c<seed>) and reads the .wld file directly (format as in
Terraria/IO/WorldFile.cs: file-format header, header, tiles, chests), so no extra server run is needed.

Per bottle chest: tile position, horizontal distance and depth from spawn, depth below the surface layer, and
the kind: the pyramid (Sandstone Brick wall behind the chest), the underground desert (sandstone / hardened sand
wall) or other. Accepted = at least one bottle chest within the bound:

  |dx| <= 600 tiles  and  y <= rockLayer + 150 (the upper cavern layer).

Why that bound: the WR spends ~90 s of a 48 min run on the desert (0:30-2:00 in Sn0wMak3r's video). With the
opening's gear (no boots) the pilot runs ~11 tiles/s on open ground and digs ~2-4 tiles/s straight down through
sand and hardened sand, so 600 tiles across (~60 s, more on hills) plus a few hundred rows down keeps the
segment around 2-3 minutes; deeper chests sit in sandstone caves full of Antlions and Tomb Crawlers, which a
100 HP character with copper tools does not survive reliably. The cavern layer's bottom (the underworld) is
far too deep for the opening.

Seeds 1-60 (scripts/wr_seeds.json): 8 worlds hold a bottle, every one in a pyramid chest 54 rows above to 18 rows below the
surface line (no underground desert chest had one); 6 within the bound (10%), 36 and 52 too far (dx -637, -778).

Accepted worlds also get a money score (scripts/wr_money.py score: coins and shop value of the pyramid's chests,
chests and Gold Coin Piles within 30 tiles of the walks to the pyramid and the jungle, and the jungle crawl's 5
nearest chests) against MONEY_GOAL, the Demolitionist's dynamite and grenades; it is reported, not a filter.

Usage:
    python3 scripts/desert_prefilter.py --seeds 1-40               # generate + scan, writes scripts/wr_seeds.json
    python3 scripts/desert_prefilter.py --wld path/to/world.wld    # scan one existing world, print it
"""

import argparse
import json
import struct
import sys
from array import array
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import run_trials as rt  # noqa: E402

BOTTLE = 857  # ItemID.SandstorminaBottle
OUT = Path(__file__).resolve().parent / "wr_seeds.json"
MAX_DX, CAVERN_MARGIN = 600, 150
# Skeletron's 25 Dynamite + 25 for the Wall of Flesh (20 s each) and 100 Grenades (75 c): 10 g 75 s, in copper.
MONEY_GOAL = 50 * 2000 + 100 * 75
PYRAMID_WALLS = {34}  # WallID.SandstoneBrick
DESERT_WALLS = {187, 216, 217, 218, 219, 220, 221, 222, 275, 304, 305, 306, 307, 308, 309, 310}  # sandstone / hardened sand walls
HEART = 12  # TileID.Heart (Life Crystal)
CHEST_TILES = (21, 467)  # TileID.Containers, Containers2: style = frameX / 36
ITEM_NAMES = {857: "SandstorminaBottle", 848: "PharaohsMask", 866: "PharaohsRobe", 934: "FlyingCarpet",
              4056: "AncientChisel", 4276: "SandBoots", 4262: "MagicConch", 4263: "DemonConch", 4341: "ThunderZapper",
              5053: "MysticCoilSnake", 3017: "Flamelash"}


class Reader:
    def __init__(self, data):
        self.d, self.p = data, 0

    def take(self, fmt):
        v = struct.unpack_from(fmt, self.d, self.p)
        self.p += struct.calcsize(fmt)
        return v[0] if len(v) == 1 else v

    def string(self):
        n, shift = 0, 0
        while True:
            b = self.d[self.p]
            self.p += 1
            n |= (b & 0x7F) << shift
            shift += 7
            if b < 128:
                break
        s = self.d[self.p:self.p + n].decode("utf-8", "replace")
        self.p += n
        return s


def read_world(path):
    """Header fields the filter needs, the wall of every tile and the chests (WorldFile.LoadFileFormatHeader,
    LoadHeader, LoadWorldTiles, LoadChests)."""
    r = Reader(Path(path).read_bytes())
    version = r.take("<i")
    r.p += 20  # FileMetadata: magic+type (8), revision (4), flags (8)
    positions = [r.take("<i") for _ in range(r.take("<h"))]
    n_imp = r.take("<H")
    importance, b, mask = [], 0, 128
    for _ in range(n_imp):
        if mask == 128:
            b, mask = r.d[r.p], 1
            r.p += 1
        else:
            mask <<= 1
        importance.append(b & mask == mask)
    r.p = positions[0]
    h = {"name": r.string(), "seed": r.string()}
    r.p += 8 + 16 + 4 + 16  # generator version, guid, world id, world bounds
    h["maxY"], h["maxX"] = r.take("<i"), r.take("<i")
    h["mode"] = r.take("<i")
    r.p += 8 if version >= 267 else 7  # drunk, good, tenth, dontstarve, notthebees, remix, notraps, zenith
    r.p += 8 + 1 + 4 * 17  # creation time, moon type, tree/cave back X and styles, ice/jungle/hell back
    h["spawnX"], h["spawnY"] = r.take("<i"), r.take("<i")
    h["surface"], h["rock"] = r.take("<d"), r.take("<d")
    r.p += 8 + 1 + 4 + 1 + 1
    h["dungeonX"], h["dungeonY"] = r.take("<i"), r.take("<i")
    h["crimson"] = r.take("<?")

    mx, my = h["maxX"], h["maxY"]
    walls = array("H", bytes(2 * mx * my))
    tiles = array("H", bytes(2 * mx * my))  # tile type + 1 (0 = no tile)
    d, p = r.d, positions[1]
    frames = {}  # chest tiles (x, y) -> (type, frameX)
    hearts = h["crystals"] = []  # Life Crystals: each 2x2's top-left tile
    for x in range(mx):
        y = 0
        base = x * my
        while y < my:
            b4 = d[p]; p += 1
            b1 = b2 = 0
            if b4 & 1:
                b1 = d[p]; p += 1
                if b1 & 1:
                    b2 = d[p]; p += 1
                    if b2 & 1:
                        p += 1
            ttype = 0
            if b4 & 2:
                if b4 & 0x20:
                    t = d[p] | (d[p + 1] << 8); p += 2
                else:
                    t = d[p]; p += 1
                if importance[t]:
                    if t in CHEST_TILES:
                        frames[(x, y)] = (t, d[p] | (d[p + 1] << 8))
                    elif t == HEART and d[p] % 36 == 0 and d[p + 2] % 36 == 0:
                        hearts.append((x, y))
                    p += 4
                if b2 & 8:
                    p += 1
                ttype = t + 1
            wall = 0
            if b4 & 4:
                wall = d[p]; p += 1
                if b2 & 0x10:
                    p += 1
            if b4 & 0x18:
                p += 1
            if b2 & 0x40:
                wall |= d[p] << 8; p += 1
            k = (b4 & 0xC0) >> 6
            if k == 0:
                run = 0
            elif k == 1:
                run = d[p]; p += 1
            else:
                run = d[p] | (d[p + 1] << 8); p += 2
            for j in range(y, min(y + run + 1, my)):
                walls[base + j] = wall
                tiles[base + j] = ttype
            y += run + 1

    r.p = positions[2]
    chests = []
    n, per = r.take("<h"), r.take("<h")
    for _ in range(n):
        cx, cy, _name = r.take("<i"), r.take("<i"), r.string()
        items = []
        for _ in range(per):
            stack = r.take("<h")
            if stack != 0:
                iid, _prefix = r.take("<i"), r.take("<B")
                items.append((iid, max(stack, 1)))
        tile, fx = frames.get((cx, cy), (None, 0))
        chests.append({"x": cx, "y": cy, "items": items, "tile": tile, "style": fx // 36})
    return h, walls, tiles, chests


def kind(walls, tiles, my, x, y):
    """Pyramid if Sandstone Brick (wall or tile 151) dominates around the chest, underground desert if the
    sandstone / hardened sand walls do."""
    pyr = des = 0
    for i in range(x - 6, x + 8):
        for j in range(y - 6, y + 8):
            w, t = walls[i * my + j], tiles[i * my + j] - 1
            pyr += w in PYRAMID_WALLS or t == 151
            des += w in DESERT_WALLS or t in (396, 397, 53)
    if pyr >= 20 and pyr >= des:
        return "pyramid"
    return "underground_desert" if des >= 20 else "other"


def scan(path):
    return scan_world(read_world(path), path)


def scan_world(world, path=None):
    h, walls, tiles, chests = world
    my = h["maxY"]
    found = []
    for c in chests:
        if not any(i == BOTTLE for i, _ in c["items"]):
            continue
        dx = c["x"] - h["spawnX"]
        found.append({
            "x": c["x"], "y": c["y"], "dx": dx, "dy": c["y"] - h["spawnY"],
            "depth_below_surface": round(c["y"] - h["surface"]), "below_rock": round(c["y"] - h["rock"]),
            "kind": kind(walls, tiles, my, c["x"], c["y"]),
            "items": [f"{ITEM_NAMES.get(i, i)} x{s}" for i, s in c["items"]],
            "reachable": abs(dx) <= MAX_DX and c["y"] <= h["rock"] + CAVERN_MARGIN,
        })
    found.sort(key=lambda f: (not f["reachable"], abs(f["dx"]) + max(0, f["dy"])))
    money = None
    if path and any(f["reachable"] for f in found):
        import wr_money  # noqa: E402 (imports this module)
        if wr_money.KB_ITEMS.exists():
            money = wr_money.score(path)
            money["enough"] = money["total"] >= MONEY_GOAL
    return {"seed": h["seed"], "crimson": h["crimson"], "mode": h["mode"], "spawn": [h["spawnX"], h["spawnY"]],
            "surface": round(h["surface"]), "rock": round(h["rock"]), "size": [h["maxX"], my], "bottles": found,
            "accepted": any(f["reachable"] for f in found), "money": money}


def seeds_arg(s):
    out = []
    for part in s.split(","):
        a, _, b = part.partition("-")
        out += list(range(int(a), int(b or a) + 1))
    return out


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--seeds", type=seeds_arg, help="e.g. 1-40 or 3,7,11")
    ap.add_argument("--wld", help="scan one existing .wld file and print it")
    ap.add_argument("--parallel", type=int, default=4, help="world generators at once (shared machine)")
    ap.add_argument("--out", type=Path, default=OUT)
    a = ap.parse_args()
    if a.wld:
        print(json.dumps(scan(a.wld), indent=1))
        return
    tmod = rt.build_mod()
    rt.kernel_dll()  # once, before the generators race to create the symlink
    with ThreadPoolExecutor(a.parallel) as ex:
        worlds = list(ex.map(lambda s: (s, rt.ensure_world(tmod, s, "crimson")), a.seeds))
    rows = []
    for seed, wld in worlds:
        row = scan(wld)
        row["seed"] = seed
        row["world"] = str(wld.relative_to(rt.ROOT))
        rows.append(row)
        best = row["bottles"][0] if row["bottles"] else None
        print(f"seed {seed:>4}: {len(row['bottles'])} bottle chest(s)"
              + (f"; best {best['kind']} at ({best['x']},{best['y']}) dx {best['dx']:+d} below surface {best['depth_below_surface']}"
                 f" below rock {best['below_rock']}" if best else "") + ("  ACCEPT" if row["accepted"] else "")
              + (f"  money {row['money']['total'] / 1e4:.1f} g" + (" ENOUGH" if row["money"]["enough"] else "") if row.get("money") else ""), flush=True)
    acc = [r for r in rows if r["accepted"]]
    print(f"\naccepted {len(acc)}/{len(rows)} ({100 * len(acc) / max(1, len(rows)):.0f}%)")
    a.out.write_text(json.dumps({
        "_doc": "scripts/desert_prefilter.py: Classic Crimson small worlds with a Sandstorm in a Bottle chest within "
                f"|dx| <= {MAX_DX} of spawn and above rockLayer + {CAVERN_MARGIN}; 'bottles' lists every bottle chest, best first.",
        "accepted": [r["seed"] for r in acc], "scanned": len(rows),
        "seeds": rows}, indent=1) + "\n")
    print(f"wrote {a.out}")


if __name__ == "__main__":
    main()
