#!/usr/bin/env python3
"""Guard bench (harness only): fixed waves of the route's killers (GuardBenchTask), guard flag on or off.

  python3 scripts/guard_bench.py run  TAG ARM CHECKPOINT [--scenarios a,b] [--trials 10] [--seconds 120] [--mode wait] [--period 20] [--shards 1]
  (shards: that many processes per scenario, `trials` each)
  python3 scripts/guard_bench.py report TAG...

ARM is "guard" (job flag guard on), "box" (guard + guard_box) or "base". Each scenario runs as its own campaign process from the checkpoint
(a hell checkpoint: the hell site is where the pilot stands; dungeon and jungle sites are searched in the same world).
"""
import json
import subprocess
import sys
from collections import defaultdict
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
RUNS = ROOT / ".runs"
SCENARIOS = ["hellbats", "demon", "serpent", "hell_mix", "bones", "casters", "hornets", "maneaters", "maneaters_walk", "bones_walk"]


def route(arm, scenario, trials, seconds, mode, period):
    segs = [{"name": f"g_{scenario}_{i}", "type": "guard_bench", "target": scenario, "mode": mode, "max_seconds": seconds, "count": period,
             "optional": True, "attempts": 1, "spawns": False} for i in range(trials)]
    return {"_doc": "guard bench (scripts/guard_bench.py)", "spawns": False, "max_game_hours": 60, "max_deaths": 1000,
            "goal": "wall_of_flesh", "reload": False, "flags": {"guard": arm in ("guard", "box"), "guard_box": arm == "box"}, "segments": segs}


def run(tag, arm, cp, scenarios, trials, seconds, mode, period, shards=1):
    d = RUNS / "_guard"
    d.mkdir(parents=True, exist_ok=True)
    procs = []
    for sc, k in [(sc, k) for sc in scenarios for k in range(shards)]:
        name = f"{tag}_{arm}_{sc}" + (f"_{k}" if shards > 1 else "")
        rf = d / f"{name}.json"
        rf.write_text(json.dumps(route(arm, sc, trials, seconds, mode, period), indent=1))
        out = open(RUNS / f"{name}.out", "w")
        procs.append(subprocess.Popen([sys.executable, str(ROOT / "scripts/run_campaign.py"), "--no-build", "--route", str(rf),
                                       "--resume", cp, "--at", f"g_{sc}_0", "--run", name, "--timeout", "5400"],
                                      stdout=out, stderr=subprocess.STDOUT, cwd=ROOT))
    for p in procs:
        p.wait()


def rows(name):
    f = RUNS / name / "w0" / "out" / "segments.jsonl"
    if not f.exists():
        return []
    return [json.loads(l) for l in f.read_text().splitlines() if l.strip() and '"guard_bench"' in l]


def report(tags):
    for tag in tags:
        stats = defaultdict(lambda: [0, 0, 0, 0, 0])  # trials, deaths, damage, kills, seconds
        for d in sorted(RUNS.glob(f"{tag}_*")):
            if not d.is_dir():
                continue
            for r in rows(d.name):
                key = (d.name[len(tag) + 1:].split("_")[0], r["detail"]["scenario"])
                s = stats[key]
                s[0] += 1
                s[1] += 1 if r["deaths"] or "death" in r["result"] else 0
                s[2] += r["damage_taken"]
                s[3] += r["detail"]["kills"]
                s[4] += r["seconds"]
        print(f"### {tag}")
        for (arm, sc), s in sorted(stats.items(), key=lambda kv: (kv[0][1], kv[0][0])):
            n = max(1, s[0])
            print(f"{sc:10s} {arm:6s} n {s[0]:2d} deaths {s[1]:2d} dmg/trial {s[2] / n:6.1f} kills/trial {s[3] / n:4.1f} s/trial {s[4] / n:5.1f}")


if __name__ == "__main__":
    a = sys.argv[1:]
    if a[0] == "report":
        report(a[1:])
    else:
        opts = dict(scenarios=",".join(SCENARIOS), trials="12", seconds="120", mode="wait", period="20", shards="1")
        pos = []
        i = 1
        while i < len(a):
            if a[i].startswith("--"):
                opts[a[i][2:]] = a[i + 1]
                i += 2
            else:
                pos.append(a[i])
                i += 1
        run(pos[0], pos[1], pos[2], opts["scenarios"].split(","), int(opts["trials"]), float(opts["seconds"]), opts["mode"], int(opts["period"]), int(opts["shards"]))
