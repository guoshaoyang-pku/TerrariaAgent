#!/usr/bin/env python3
"""Worlds smaller than the game's small one (4200x1200), made by the game's own world generation.

One dedicated server per world: -autocreate with BOSSPILOT_WORLD_SIZE=WxH (Common/Headless/HeadlessSim.cs
LoadWorldSized sets the size right before the game generates), an empty job so the server exits after the
world is saved and loaded; a second server run loads the saved world again (load time alone); the .wld is then
read directly (desert_prefilter.read_world) for what the world holds. Every generation runs under a timeout:
worldgen at unusual sizes can loop forever or throw.

  python3 scripts/tiny_worlds.py --sizes 1750x900 1400x600 --seeds 1-3 --out .runs/_tiny_sweep --parallel 24
  python3 scripts/tiny_worlds.py --table .runs/_tiny_sweep         # the per-size table from the stats files

Output: <out>/<WxH>/<seed>/Worlds/tiny.wld (+ .twld), gen.log, load.log, stats.json; <out>/rows.jsonl.
"""
import argparse
import json
import os
import re
import shutil
import signal
import statistics
import subprocess
import sys
import time
from collections import Counter
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import run_trials as rt  # noqa: E402
import desert_prefilter as dp  # noqa: E402

LINE = re.compile(r"\[BossPilot\] world (created and loaded|loaded): (\d+)x(\d+) in ([0-9.]+) s")
# Tile ids (Terraria.ID.TileID) counted per world.
T = {"jungle_grass": 60, "mud": 59, "hive": 225, "lihzahrd": 226, "ash": 57, "hellstone": 58, "obsidian_brick": 75,
     "hellstone_brick": 76, "snow": 147, "ice": 161, "sand": 53, "cloud": 189, "crimson_grass": 199, "crimstone": 203,
     "corrupt_grass": 23, "ebonstone": 25, "orb_or_heart": 31, "pot": 28, "mushroom_grass": 70, "spider_web": 51,
     "copper": 7, "tin": 166, "iron": 6, "lead": 167, "silver": 9, "tungsten": 168, "gold": 8, "platinum": 169,
     "dungeon_blue": 41, "dungeon_green": 43, "dungeon_pink": 44, "marble": 367, "granite": 368, "shimmer_block": 659}
CHEST_STYLES = {0: "wood", 1: "gold", 2: "locked_gold", 4: "locked_shadow", 8: "rich_mahogany", 10: "ivy", 11: "frozen",
                12: "living_wood", 13: "skyware", 15: "web", 16: "lihzahrd", 17: "water", 32: "mushroom", 50: "granite",
                51: "marble"}


def run_server(d, args, log, timeout, **env):
    """One server to its exit or the timeout (then its whole process group is killed). Returns (status, seconds)."""
    t0 = time.time()
    with open(log, "w") as f:
        p = subprocess.Popen(rt.server_cmd(d, args), cwd=rt.TML, env=rt.env(BOSSPILOT_JOB=d / "empty_job.json", BOSSPILOT_OUT=d / "out", **env),
                             stdin=subprocess.DEVNULL, stdout=f, stderr=subprocess.STDOUT, start_new_session=True)
        try:
            rc = p.wait(timeout=timeout)
            status = f"exit {rc}"
        except subprocess.TimeoutExpired:
            os.killpg(p.pid, signal.SIGKILL)
            p.wait()
            status = "timeout"
    return status, round(time.time() - t0, 1)


def world_stats(wld):
    h, walls, tiles, chests = dp.read_world(wld)
    mx, my = h["maxX"], h["maxY"]
    hell = my - 200  # Main.UnderworldLayer
    rock = int(h["rock"])
    count = Counter(tiles)
    open_cavern = cells_cavern = open_hell = 0
    for x in range(mx):
        col = tiles[x * my:(x + 1) * my]
        if hell > rock:
            open_cavern += col[rock:hell].count(0)
        open_hell += col[max(hell, 0):].count(0)
    cells_cavern = mx * max(hell - rock, 0)
    styles = Counter(CHEST_STYLES.get(c["style"], f"style{c['style']}") if c["tile"] == 21 else f"t{c['tile']}_{c['style']}" for c in chests)
    sx, sy = h["spawnX"], h["spawnY"]
    near = lambda pts, r: sum(1 for (x, y) in pts if abs(x - sx) <= r and abs(y - sy) <= r)
    cr = h["crystals"]
    return {
        "w": mx, "h": my, "spawn": [sx, sy], "surface": round(h["surface"]), "rock": rock, "underworld_row": hell,
        "dungeon": [h["dungeonX"], h["dungeonY"]], "crimson": h["crimson"],
        "chests": len(chests), "chest_styles": dict(styles.most_common()), "crystals": len(cr),
        "chests_300": near([(c["x"], c["y"]) for c in chests], 300), "crystals_300": near(cr, 300),
        "crystals_below_surface_min_depth": min((y - round(h["surface"]) for _, y in cr), default=None),
        "cavern_rows": max(hell - rock, 0), "cavern_open_frac": round(open_cavern / cells_cavern, 3) if cells_cavern else 0,
        "hell_open_frac": round(open_hell / (mx * 200), 3),
        "tiles": {k: count.get(v + 1, 0) for k, v in T.items()},
    }


def one(out, size, seed, timeout, evil):
    d = out / size / str(seed)
    wld = d / "Worlds" / "tiny.wld"
    row = {"size": size, "seed": seed}
    if d.exists():
        shutil.rmtree(d)
    rt.stage_save_dir(d, TMOD)
    (d / "empty_job.json").write_text('{"scenarios": []}\n')
    env = {"BOSSPILOT_WORLD_EVIL": evil}
    if size != "default":
        env["BOSSPILOT_WORLD_SIZE"] = size
    row["gen_status"], row["gen_wall_s"] = run_server(d, ["-autocreate", "1", "-worldname", "tiny", "-seed", str(seed), "-world", str(wld)], d / "gen.log", timeout, **env)
    lines = [l for l in (d / "gen.log").read_text(errors="replace").replace("\r", "\n").splitlines() if l.strip()]
    m = LINE.search("\n".join(lines))
    row["create_and_load_s"] = float(m.group(4)) if m else None
    row["made"] = wld.exists()
    if not wld.exists():
        # The pass that threw (the line after the game's error line), the exception, and for a hang the last progress line.
        k = next((i for i, l in enumerate(lines) if "problem was encountered during world generation" in l), None)
        row["fail_pass"] = lines[k + 1].strip() if k is not None and k + 1 < len(lines) else None
        row["error"] = next((l.strip()[:200] for l in lines if "Exception" in l and "Cannot read keys" not in l and "environment-server" not in l), None)
        row["last_progress"] = next((l.strip() for l in reversed(lines) if "% - " in l), None)
    else:
        row["wld_bytes"] = wld.stat().st_size
        row["twld_bytes"] = wld.with_suffix(".twld").stat().st_size if wld.with_suffix(".twld").exists() else 0
        row["load_status"], row["load_wall_s"] = run_server(d, ["-world", str(wld)], d / "load.log", 300, **env)
        m = LINE.search((d / "load.log").read_text(errors="replace"))
        row["load_s"] = float(m.group(4)) if m else None
        row["gen_s"] = round(row["create_and_load_s"] - row["load_s"], 2) if m and row["create_and_load_s"] else None  # includes the save
        row["size_loaded"] = f"{m.group(2)}x{m.group(3)}" if m else None
        try:
            row.update(world_stats(wld))
        except Exception as e:  # a file the reader cannot follow is a result too
            row["read_error"] = f"{type(e).__name__}: {e}"
    shutil.rmtree(d / "Mods", ignore_errors=True)  # the staged .tmod copy: 0.9 MB per world
    (d / "stats.json").write_text(json.dumps(row, indent=1))
    return row


def med(xs):
    xs = [x for x in xs if x is not None]
    return round(statistics.median(xs), 1) if xs else None


def table(out):
    rows = [json.loads(f.read_text()) for f in sorted(out.glob("*/*/stats.json"))]
    by = {}
    for r in rows:
        by.setdefault(r["size"], []).append(r)
    key = lambda s: (0, 0) if s == "default" else tuple(-int(v) for v in s.split("x"))
    print(f"{'size':>10} {'ok':>5} {'gen_s':>6} {'c+l_s':>6} {'load_s':>6} {'wld_MB':>6} {'chests':>12} {'crystals':>10} {'cav_rows':>8} {'cav_open':>8} {'jungle':>7} {'ash':>7} {'dungeon':>7} {'spawn'}")
    for size in sorted(by, key=key):
        rs = by[size]
        ok = [r for r in rs if r.get("made") and "chests" in r]
        rng = lambda k: f"{min(r[k] for r in ok)}-{max(r[k] for r in ok)}" if ok else "-"
        tl = lambda k: med([r["tiles"][k] for r in ok])
        dung = med([r["tiles"]["dungeon_blue"] + r["tiles"]["dungeon_green"] + r["tiles"]["dungeon_pink"] for r in ok])
        print(f"{size:>10} {len(ok):>2}/{len(rs):<2} {med([r['gen_s'] for r in ok])!s:>6} {med([r['create_and_load_s'] for r in ok])!s:>6} {med([r['load_s'] for r in ok])!s:>6} "
              f"{med([r['wld_bytes'] / 1e6 for r in ok])!s:>6} {rng('chests'):>12} {rng('crystals'):>10} {med([r['cavern_rows'] for r in ok])!s:>8} "
              f"{med([r['cavern_open_frac'] * 100 for r in ok])!s:>8} {tl('jungle_grass')!s:>7} {tl('ash')!s:>7} {dung!s:>7} {' '.join(str(r['spawn']) for r in ok[:3])}")
        for r in rs:
            if r not in ok:
                print(f"{'':>10}   seed {r['seed']}: {r['gen_status']} after {r['gen_wall_s']} s; pass {r.get('fail_pass')!r}; {r.get('error') or r.get('read_error') or ''}; last {r.get('last_progress')!r}")


def main():
    global TMOD
    ap = argparse.ArgumentParser()
    ap.add_argument("--sizes", nargs="+", default=[])
    ap.add_argument("--seeds", default="1-3", help="a-b or a,b,c")
    ap.add_argument("--out", default=".runs/_tiny_sweep")
    ap.add_argument("--parallel", type=int, default=8)
    ap.add_argument("--timeout", type=int, default=900)
    ap.add_argument("--evil", default=rt.DEFAULT_EVIL)
    ap.add_argument("--resume", action="store_true", help="skip the worlds whose stats.json is there")
    ap.add_argument("--table", help="print the table of an output folder and exit")
    a = ap.parse_args()
    if a.table:
        table(Path(a.table))
        return
    out = Path(a.out).resolve()
    seeds = list(range(int(a.seeds.split("-")[0]), int(a.seeds.split("-")[1]) + 1)) if "-" in a.seeds else [int(s) for s in a.seeds.split(",")]
    TMOD = rt.BUILD / "Mods" / "BossPilot.tmod"
    if not TMOD.exists():
        sys.exit(f"no build at {TMOD}")
    rt.kernel_dll()
    jobs = [(size, seed) for size in a.sizes for seed in seeds if not (a.resume and (out / size / str(seed) / "stats.json").exists())]
    out.mkdir(parents=True, exist_ok=True)
    with ThreadPoolExecutor(a.parallel) as ex, open(out / "rows.jsonl", "a") as f:
        for row in ex.map(lambda j: one(out, j[0], j[1], a.timeout, a.evil), jobs):
            f.write(json.dumps(row) + "\n")
            f.flush()
            print(f"{row['size']} seed {row['seed']}: {row['gen_status']} made={row['made']} gen {row.get('gen_s')} s, load {row.get('load_s')} s, "
                  f"chests {row.get('chests')}, crystals {row.get('crystals')}", flush=True)
    table(out)


if __name__ == "__main__":
    main()
