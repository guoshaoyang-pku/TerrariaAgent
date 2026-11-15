#!/usr/bin/env python3
"""Start states for learn_goal on the tiny worlds (2100x800, seeds 1-64; scripts/tiny_worlds.py made the templates).

A start state is a campaign checkpoint (world.wld/.twld, Pilot.plr/.tplr, resume_state.json, tiles.gz) of a fresh
character standing at the spawn point of a never-played template, saved before the kit step, as the old states under
.runs/_hv30/<state>/30 were: a learn_goal server resumes it with --at x_hkit --stop-after x_learn and the learn
route's x_hkit grants the kit (so the kit is data of the learn route, not of the checkpoint).

  python3 scripts/tiny_starts.py make --seeds 1-64 --parallel 16   # .runs/_tinystart/<seed>/ + rows.jsonl
  python3 scripts/tiny_starts.py load --seeds 7,29,44,57           # resume + kit step + end; load_rows.jsonl
  python3 scripts/tiny_starts.py targets                           # .runs/_tinystart/targets.json (reads the .wld)
  python3 scripts/tiny_starts.py link                              # .runs/_hv30/tiny_s<seed>_1/30 -> the start state
  python3 scripts/tiny_starts.py hello --seeds 1-4                 # a learn_goal server up to its hello, no episode

Run in the lane's repo with BOSSPILOT_TML, BOSSPILOT_DOTNET_ROOT and BOSSPILOT_BUILD set (learn/launch.sh). Every
server runs with BOSSPILOT_WORLD_SIZE=2100x800, so the harness takes the staged template .runs/_world_c<seed>_2100x800
and never generates a 4200x1200 one. A server loading a world uses 2-3 cores for about 20 s: --parallel at most a
third of the core budget. Child PIDs are appended to .runs/_tinystart/pids.txt (kill by those, never by pattern).

targets: what learn_goal's Scan (mod/BossPilot/Learn/GoalEnv.cs) finds with the round-1 card of scripts/learn_goal.json
("Heart:LifeCrystal", "Containers"): the connected cells of one priced tile type are one target; "radius" = a target
with a cell in the square of `radius` tiles around the pilot's anchor cell (clamped 10 cells off the world's edge),
"world" = the same with no radius. Split by the depth band of the target's centre row (surface: above the world's
surface row, underground: to the rock row, cavern: to the underworld row maxY-200, underworld), and for chests by
whether the game calls them locked (Chest.IsLocked: Containers styles 2, 4, 23-27, 36, 38, 40).
"""
import argparse
import json
import math
import os
import re
import shutil
import statistics
import subprocess
import sys
import threading
import time
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import run_trials as rt  # noqa: E402
import desert_prefilter as dp  # noqa: E402

SIZE = "2100x800"
SCRIPTS = Path(__file__).resolve().parent
OUT = rt.RUNS / "_tinystart"
FILES = ("world.wld", "world.twld", "Pilot.plr", "Pilot.tplr", "resume_state.json", "tiles.gz")
HEART, CONTAINERS = 12, 21  # TileID.Heart (Life Crystal), TileID.Containers: the card's two tile kinds
LOCKED = {2, 4, 23, 24, 25, 26, 27, 36, 38, 40}  # Chest.IsLocked for tile 21, as styles (frameX / 36)
BANDS = ("surface", "underground", "cavern", "underworld")
LAUNCH = threading.Lock()


def seeds_arg(s):
    out = []
    for part in s.split(","):
        a, _, b = part.partition("-")
        out += range(int(a), int(b or a) + 1)
    return out


def split_of(seed):
    f = SCRIPTS / "tiny_split.json"
    if f.exists():
        sp = json.loads(f.read_text())
        for k in ("train", "validation", "test"):
            if seed in sp[k]:
                return k
    return None


def campaign(run, args, gap, **env):
    """One scripts/run_campaign.py to its end. Returns (exit code, the time it was started)."""
    with LAUNCH:  # servers started apart: two at once can take the same free port or tML log name
        t0 = time.time()
        out = open(rt.RUNS / f"{run}.out", "w")
        p = subprocess.Popen([sys.executable, str(SCRIPTS / "run_campaign.py"), "--no-build", "--run", run, *args],
                             cwd=rt.ROOT, env=dict(os.environ, BOSSPILOT_WORLD_SIZE=SIZE, **env), stdin=subprocess.DEVNULL,
                             stdout=out, stderr=subprocess.STDOUT)
        with open(OUT / "pids.txt", "a") as f:
            f.write(f"{p.pid} {run}\n")
        time.sleep(gap)
    rc = p.wait()
    out.close()
    return rc, t0


def log_facts(run):
    """What the server's log says about the load, the character and the saves."""
    d = rt.RUNS / run / "w0"
    text = "".join(f.read_text(errors="replace") for f in sorted(d.glob("server*.log")))
    facts = {}
    for key, pat in (("world_load", r"\[BossPilot\] world (?:created and loaded|loaded): (\d+x\d+ in [0-9.]+ s)"),
                     ("fresh", r"campaign: fresh character (.*)"), ("resumed", r"campaign: resumed at (.*)"),
                     ("restore", r"campaign: restore check (.*)"), ("grant", r"campaign: editor grant (\S+ x\d+)"),
                     ("checkpoint_ms", r"campaign: checkpoint \S+ \([^)]*?(\d+) ms\)"), ("position", r"campaign: (position not restored.*)")):
        m = re.findall(pat, text)
        if m:
            facts[key] = m[-1].strip() if key != "checkpoint_ms" else [int(x) for x in m]
    c = d / "out" / "campaign.json"
    if c.exists():
        cj = json.loads(c.read_text())
        facts.update(result=cj.get("result"), server_wall_s=cj.get("wall_seconds"), game_s=cj.get("game_seconds"),
                     cheat_total=cj.get("cheat_audit", {}).get("total"))
    return facts


def make_one(seed, gap):
    run, dst = f"tinystart_s{seed}", OUT / str(seed)
    row = {"seed": seed, "split": split_of(seed), "run": run}
    if not (rt.RUNS / f"_world_c{seed}_{SIZE}" / "Worlds" / "arena.wld").exists():
        return {**row, "ok": False, "error": f"no template .runs/_world_c{seed}_{SIZE} (scripts/tiny_worlds.py)"}
    shutil.rmtree(rt.RUNS / run, ignore_errors=True)
    row["exit"], t0 = campaign(run, ["--route", str(SCRIPTS / "tiny_start.json"), "--seed", str(seed), "--evil", "crimson",
                                     "--stop-after", "s_fresh", "--timeout", "600"], gap)
    row["campaign_wall_s"] = round(time.time() - t0, 1)  # run_campaign.py looks at its server every 3 s
    row.update(log_facts(run))
    cps = sorted((rt.RUNS / run / "w0" / "out" / "checkpoints").glob("[0-9][0-9]"))
    cp = cps[-1] if cps else rt.RUNS / run / "none"  # the save --stop-after s_fresh makes (the route's only one)
    missing = [f for f in FILES if not (cp / f).exists()]
    if missing or row.get("result") != "stopped after s_fresh":
        return {**row, "ok": False, "error": f"result {row.get('result')!r}, missing {missing}, see .runs/{run}.out and .runs/{run}/w0/server.log"}
    dst.mkdir(parents=True, exist_ok=True)
    for f in FILES:
        shutil.copy2(cp / f, dst / f)
    st = json.loads((dst / "resume_state.json").read_text())
    row.update(ok=True, wall_s=round(time.time() - t0, 1), bytes=sum((dst / f).stat().st_size for f in FILES),
               position=st["Position"], pilot_pos=st["Pilot"]["Pos"], pilot_vel=st["Pilot"]["Vel"], life=st["Pilot"]["Life"],
               ticks=st["Ticks"], starting_items=st["StartingItems"], grounded=st["Pilot"]["Vel"] == [0, 0])
    (dst / "start.json").write_text(json.dumps(row, indent=1))
    return row


def load_one(seed, gap):
    run = f"tinyload_s{seed}"
    row = {"seed": seed, "split": split_of(seed), "run": run}
    shutil.rmtree(rt.RUNS / run, ignore_errors=True)
    row["exit"], t0 = campaign(run, ["--route", str(SCRIPTS / "tiny_load.json"), "--seed", str(seed), "--evil", "crimson",
                                     "--resume", str(OUT / str(seed)), "--at", "x_hkit", "--stop-after", "x_hkit", "--timeout", "600"], gap)
    row["wall_s"] = round(time.time() - t0, 1)
    row.update(log_facts(run))
    seg = rt.RUNS / run / "w0" / "out" / "segments.jsonl"
    for line in seg.read_text().splitlines() if seg.exists() else []:
        r = json.loads(line)
        if r.get("segment") == "x_hkit":
            row["kit"] = {k: r.get(k) for k in ("result", "life", "defense", "items_gained", "equipped", "detail", "start_time")}
            row["kit"]["grants"] = [f"{g['item']} x{g['n']}" for g in r.get("editor_grants", [])]
    row["ok"] = (row.get("result") == "stopped after x_hkit" and str(row.get("restore", "")).startswith("exact")
                 and "position" not in row and (row.get("kit") or {}).get("result") == "success")
    return row


def batch(fn, seeds, parallel, gap, rows_file):
    OUT.mkdir(parents=True, exist_ok=True)
    rows = []
    with ThreadPoolExecutor(parallel) as ex, open(OUT / rows_file, "a") as f:
        for row in ex.map(lambda s: fn(s, gap), seeds):
            rows.append(row)
            f.write(json.dumps(row) + "\n")
            f.flush()
            print(json.dumps({k: row.get(k) for k in ("seed", "ok", "wall_s", "result", "world_load", "restore", "error")}), flush=True)
    ok = [r for r in rows if r.get("ok")]
    ws = sorted(r["wall_s"] for r in ok)
    if ws:
        print(f"{len(ok)}/{len(rows)} ok; wall s per state: min {ws[0]} median {statistics.median(ws)} max {ws[-1]}")
    return rows


# ---------------------------------------------------------------- targets (what learn_goal's Scan sees)

def objects(tiles, my, kind):
    """Connected cells (4 neighbours) of one tile type, as learn_goal's Scan joins them: a list of cell lists."""
    want = kind + 1  # the reader stores type + 1
    cells = {i for i, t in enumerate(tiles) if t == want}
    out = []
    while cells:
        todo, obj = [cells.pop()], []
        while todo:
            i = todo.pop()
            obj.append(divmod(i, my))
            for n in (i + my, i - my, i + 1, i - 1):  # x+1, x-1, y+1, y-1 (a 2100x800 world's objects never touch the border)
                if n in cells:
                    cells.remove(n)
                    todo.append(n)
        out.append(obj)
    return out


def targets_one(seed, radius, d=None, anchor=None):
    """`d`: any checkpoint folder in place of the seed's start state; `anchor`: the scan's centre cell in place of the
    saved pilot's (a server's hello gives its own as "start")."""
    d = Path(d) if d else OUT / str(seed)
    h, _walls, tiles, chests = dp.read_world(d / "world.wld")
    mx, my = h["maxX"], h["maxY"]
    st = json.loads((d / "resume_state.json").read_text())
    px, py = st["Pilot"]["Pos"]
    ax, ay = anchor or (math.floor((px + 3) / 16), math.floor((py + 42 - 1) / 16))  # GoalEnv.Anchor (the body is 42 px high)
    surface, rock, hell = h["surface"], h["rock"], my - 200
    x0, x1, y0, y1 = max(10, ax - radius), min(mx - 11, ax + radius), max(10, ay - radius), min(my - 11, ay + radius)
    style = {(c["x"], c["y"]): c["style"] for c in chests if c["tile"] == CONTAINERS}

    def band(obj):
        ys = [y for _, y in obj]
        cy = min(ys) + (max(ys) - min(ys) + 1) // 2  # Rectangle.Center of the target's cells
        return "surface" if cy < surface else "underground" if cy < rock else "cavern" if cy < hell else "underworld"

    def blank():
        return {"crystals": 0, "chests": 0, "locked_chests": 0, "by_band": {b: {"crystals": 0, "chests": 0, "locked_chests": 0} for b in BANDS}}

    res = {"radius": blank(), "world": blank()}
    odd = []
    for kind, name in ((HEART, "crystals"), (CONTAINERS, "chests")):
        for obj in objects(tiles, my, kind):
            locked = False
            if kind == CONTAINERS:
                styles = [style[c] for c in obj if c in style]
                if len(obj) != 4 or len(styles) != 1:
                    odd.append({"kind": name, "cells": len(obj), "chest_entries": len(styles), "at": list(min(obj))})
                locked = any(s in LOCKED for s in styles)
            elif len(obj) != 4:
                odd.append({"kind": name, "cells": len(obj), "at": list(min(obj))})
            b = band(obj)
            for scope, hit in (("world", any(10 <= x <= mx - 11 and 10 <= y <= my - 11 for x, y in obj)),
                               ("radius", any(x0 <= x <= x1 and y0 <= y <= y1 for x, y in obj))):
                if not hit:
                    continue
                for t in (res[scope], res[scope]["by_band"][b]):
                    t[name] += 1
                    t["locked_chests"] += locked
    return {"seed": seed, "split": split_of(seed), "size": [mx, my], "anchor": [ax, ay], "box": [x0, y0, x1, y1],
            "surface_row": round(surface), "rock_row": round(rock), "underworld_row": hell,
            "radius": res["radius"], "world": res["world"],
            "not_on_card": {"containers2_chests": sum(1 for c in chests if c["tile"] == 467),
                            "chest_entries_without_chest_tile": sum(1 for c in chests if c["tile"] is None)},
            "odd_objects": odd}


def mmm(xs):
    return {"min": min(xs), "median": statistics.median(xs), "max": max(xs)}


def summary(rows):
    out = {"n_worlds": len(rows)}
    for scope in ("radius", "world"):
        s = out[scope] = {}
        for k in ("crystals", "chests", "locked_chests"):
            s[k] = mmm([r[scope][k] for r in rows])
        s["open_chests"] = mmm([r[scope]["chests"] - r[scope]["locked_chests"] for r in rows])
        s["targets"] = mmm([r[scope]["crystals"] + r[scope]["chests"] for r in rows])
        s["by_band"] = {b: {k: mmm([r[scope]["by_band"][b][k] for r in rows]) for k in ("crystals", "chests", "locked_chests")} for b in BANDS}
    return out


def targets(seeds, radius, parallel):
    seeds = [s for s in seeds if (OUT / str(s) / "world.wld").exists()]
    with ThreadPoolExecutor(parallel) as ex:  # threads only start processes: the .wld reader is pure Python
        procs = [(s, ex.submit(subprocess.run, [sys.executable, __file__, "targets-one", "--seeds", str(s), "--radius", str(radius)],
                               capture_output=True, text=True)) for s in seeds]
        rows = []
        for s, fut in procs:
            r = fut.result()
            if r.returncode != 0:
                sys.exit(f"seed {s}: {r.stderr[-2000:]}")
            rows.append(json.loads(r.stdout))
    card = {}
    route = SCRIPTS / "learn_goal.json"
    if route.exists():
        card = next((s for s in json.loads(route.read_text())["segments"] if s.get("type") == "learn_goal"), {})
    doc = {
        "_doc": "Targets learn_goal's Scan finds from each tiny start state (scripts/tiny_starts.py targets): objects of the "
                "round-1 card's tile kinds (Life Crystal tile 12, chest tile 21), 'radius' = in the square of `radius` tiles "
                "around the start's anchor cell (the step's own scan), 'world' = anywhere; by the depth band of the object's "
                "centre row; locked_chests = chests the game calls locked (counted inside chests). Read from the checkpoint's "
                "world.wld, not from a running server.",
        "radius": radius, "card_items": card.get("items", {"Heart:LifeCrystal": 60, "Containers": 20}), "size": SIZE,
        "summary": {"all": summary(rows), **{k: summary([r for r in rows if r["split"] == k]) for k in ("train", "validation", "test")
                                             if any(r["split"] == k for r in rows)}},
        "worlds": {str(r["seed"]): r for r in rows},
    }
    (OUT / "targets.json").write_text(json.dumps(doc, indent=1))
    a = doc["summary"]["all"]
    print(f"{len(rows)} worlds, radius {radius}; min / median / max")
    for scope in ("radius", "world"):
        for k in ("crystals", "chests", "locked_chests", "open_chests", "targets"):
            v = a[scope][k]
            print(f"  {scope:6} {k:14} {v['min']:>4} {v['median']:>6} {v['max']:>4}")
        for b in BANDS:
            print(f"  {scope:6} {b:11} " + "  ".join(f"{k} {v['min']}/{v['median']}/{v['max']}" for k, v in a[scope]["by_band"][b].items()))
    odd = sum(len(r["odd_objects"]) for r in rows)
    print(f"objects that are not one 2x2 with one chest entry: {odd}; wrote {OUT / 'targets.json'}")


# ---------------------------------------------------------------- hello (a learn_goal server on a start state, no episode)

def hello(seeds, parallel, gap):
    """Starts learn_goal servers the way learn/goal_launch.sh does (through the .runs/_hv30 links), takes each one's
    hello message (GoalEnv.Serve: int32 type, int32 length, JSON) and closes the connection, so the server ends before
    its first episode. Rows in hello_rows.jsonl: the hello and whether its target counts equal targets.json's."""
    import socket
    import struct
    test = set(json.loads((SCRIPTS / "tiny_split.json").read_text())["test"])
    if test & set(seeds):
        sys.exit(f"seeds {sorted(test & set(seeds))} are the clean test set: no learn server there")
    table = json.loads((OUT / "targets.json").read_text())["worlds"] if (OUT / "targets.json").exists() else {}
    srv = socket.socket()
    srv.bind(("127.0.0.1", 0))
    srv.listen(64)
    port = srv.getsockname()[1]
    got = {}

    def serve():
        while True:
            try:
                c, _ = srv.accept()
            except OSError:
                return
            with c:
                c.settimeout(60)
                buf = b""
                try:
                    while len(buf) < 8 or len(buf) < 8 + struct.unpack_from("<ii", buf)[1]:
                        part = c.recv(1 << 16)
                        if not part:
                            break
                        buf += part
                    kind, n = struct.unpack_from("<ii", buf)
                    msg = json.loads(buf[8:8 + n])
                    got[msg.get("id")] = {"msg_type": kind, **msg}
                except Exception as e:  # a server of another protocol is a result too
                    got[f"error{len(got)}"] = {"error": f"{type(e).__name__}: {e}", "bytes": len(buf)}

    threading.Thread(target=serve, daemon=True).start()

    def one(seed, gap):
        st, run = f"tiny_s{seed}_1", f"tinyhello_s{seed}"
        row = {"seed": seed, "split": split_of(seed), "run": run, "state": st}
        shutil.rmtree(rt.RUNS / run, ignore_errors=True)
        row["exit"], t0 = campaign(run, ["--route", str(SCRIPTS / "tiny_hello.json"), "--seed", str(seed), "--evil", "crimson", "--resume", f".runs/_hv30/{st}/30",
                                         "--at", "x_hkit", "--stop-after", "x_learn", "--timeout", "600"], gap,
                                   BOSSPILOT_LEARN_ADDR=f"127.0.0.1:{port}", BOSSPILOT_LEARN_ID=st)
        row["wall_s"] = round(time.time() - t0, 1)
        row.update(log_facts(run))
        row["hello"] = got.get(st)
        text = "".join(f.read_text(errors="replace") for f in sorted((rt.RUNS / run / "w0").glob("server*.log")))
        m = re.search(r"unknown segment type \S+|\[BossPilot\] learn_goal: .*", text)
        row["server_says"] = m.group(0)[:300] if m else None
        want = table.get(str(seed), {}).get("radius")
        if row["hello"] and "targets" in row["hello"] and want:
            names = [k["name"].split(":")[0] for k in row["hello"]["kinds"]]
            seen = dict(zip(names, row["hello"]["targets"]))
            row["table"] = {"Heart": want["crystals"], "Containers": want["chests"]}
            row["targets_match"] = all(seen.get(k) == v for k, v in row["table"].items())
            row["start_match"] = row["hello"].get("start") == table[str(seed)]["anchor"]
        row["ok"] = bool(row["hello"]) and "error" not in row["hello"] and str(row.get("restore", "")).startswith("exact")
        return row

    rows = batch(one, seeds, parallel, gap, "hello_rows.jsonl")
    srv.close()
    for r in rows:
        h = r.get("hello") or {}
        print(r["seed"], "hello" if h else "NO HELLO", {k: h.get(k) for k in ("targets", "start", "pick", "hit_ticks", "run_ticks", "jump_reach", "life", "floor", "budget_s", "take_ms", "night")},
              "table", r.get("table"), "match", r.get("targets_match"), r.get("start_match"), "|", r.get("result"), "|", r.get("server_says"))
    return rows


def link(seeds):
    """learn/goal_launch.sh reads a state as .runs/_hv30/<state>/30 with the seed in the name (_s<seed>_)."""
    n = 0
    for s in seeds:
        if not (OUT / str(s) / "resume_state.json").exists():
            continue
        d = rt.RUNS / "_hv30" / f"tiny_s{s}_1"
        d.mkdir(parents=True, exist_ok=True)
        if not (d / "30").exists():
            (d / "30").symlink_to(Path("..") / ".." / "_tinystart" / str(s))
        n += 1
    print(f"{n} links under {rt.RUNS / '_hv30'} (tiny_s<seed>_1/30 -> ../../_tinystart/<seed>)")


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("cmd", choices=["make", "load", "targets", "targets-one", "link", "hello"])
    ap.add_argument("--seeds", default="1-64", help="a-b and/or a,b,c")
    ap.add_argument("--parallel", type=int, default=8)
    ap.add_argument("--gap", type=float, default=2.0, help="seconds between two server starts")
    ap.add_argument("--radius", type=int, default=400, help="targets: the learn step's radius (scripts/learn_goal.json x_learn)")
    ap.add_argument("--dir", help="targets-one: a checkpoint folder (world.wld, resume_state.json) in place of the seed's start state")
    ap.add_argument("--anchor", help="targets-one: x,y of the scan's centre cell in place of the saved pilot's")
    a = ap.parse_args()
    seeds = seeds_arg(a.seeds)
    if a.cmd == "targets-one":
        print(json.dumps(targets_one(seeds[0], a.radius, a.dir, [int(v) for v in a.anchor.split(",")] if a.anchor else None)))
    elif a.cmd == "targets":
        targets(seeds, a.radius, a.parallel)
    elif a.cmd == "link":
        link(seeds)
    else:
        if not (rt.BUILD / "Mods" / "BossPilot.tmod").exists():
            sys.exit(f"no build at {rt.BUILD}")
        rt.kernel_dll()
        if a.cmd == "hello":
            rows = hello(seeds, a.parallel, a.gap)
        else:
            rows = batch(make_one if a.cmd == "make" else load_one, seeds, a.parallel, a.gap, "rows.jsonl" if a.cmd == "make" else "load_rows.jsonl")
        sys.exit(0 if all(r.get("ok") for r in rows) else 1)


if __name__ == "__main__":
    main()
