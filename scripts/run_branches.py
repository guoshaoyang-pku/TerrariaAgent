#!/usr/bin/env python3
"""Branched campaign stage: K runs of one stage from the same save, in parallel; the fastest wins.

Every branch resumes from --resume (at --at), or starts a new world and character without it (the first
stage), runs the route until --stop-after succeeds (the runner then saves a checkpoint and stops), and is
timed in game seconds from the save. Branches differ by a variant
(--variants: route segment overrides and environment) or only by chance: Terraria's random numbers do not
repeat across processes, so one branch time is one sample; repeat a variant to see its spread.

    python3 scripts/run_branches.py --route scripts/campaign_pillars.json --resume .runs/_milestones/nebula \\
        --stop-after lu_o_home --branches 6 --parallel 6 --run br_solar --save-as solar_br

variants.json is a list; branch i gets variants[i % len]:
    [{"name": "walk", "set": {"lu_o_edge": {"max_seconds": 1200}}, "env": {"BOSSPILOT_ML_STAND": "0,300"}}, ...]

Results: .runs/<run>/branches.json (every branch, the chosen one), the chosen branch's checkpoint copied to
.runs/<run>/chosen (and .runs/_milestones/<save-as>), one row appended to .runs/_branches/ledger.jsonl
with the stage's chosen time and its first branch's time (a plain one-try run) for the segmented total.
With --record each branch gets BOSSPILOT_RECORD=.runs/<run>_b<i>/rec (the state recorder). Every branch's
segments.jsonl rows get the stage, the branch and whether it was chosen ("chosen": true on the kept one).
"""
import argparse
import json
import os
import signal
import shutil
import statistics
import subprocess
import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import run_campaign as rc  # noqa: E402
import run_trials as rt  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent


def branch_route(route, variant):
    """The route with all includes resolved and the variant's segment overrides applied."""
    job = rc.load_route(Path(route))
    for seg in job["segments"]:
        over = variant.get("set", {}).get(seg.get("name"))
        if over:
            seg.update(over)
    return job


def stage_time(run_dir, start_s, start_deaths=0):
    """(result, game seconds of the stage, its deaths, cheat total, checkpoint dir) of a finished branch."""
    d = run_dir / "w0"
    c = json.loads((d / "out" / "campaign.json").read_text()) if (d / "out" / "campaign.json").exists() else None
    if c is None:
        return "no result", None, None, None, None
    cp = rc.latest_checkpoint(d)
    return c["result"], round(c["game_seconds"] - start_s, 1), c["deaths"] - start_deaths, c["cheat_audit"]["total"], cp


def progress(run_dir, start_s):
    """Game seconds a running branch has spent in the stage so far (its last segment row's end)."""
    f = run_dir / "w0" / "out" / "segments.jsonl"
    try:
        last = f.read_text().strip().splitlines()[-1]
        r = json.loads(last)
        return r["start_s"] + r["seconds"] - start_s
    except (OSError, IndexError, ValueError, KeyError):
        return 0.0


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--route", required=True)
    ap.add_argument("--resume", help="the save the stage starts from (a checkpoint directory; none: a new world)")
    ap.add_argument("--evil", choices=["crimson", "corruption"], default=rt.DEFAULT_EVIL, help="world evil of a new world")
    ap.add_argument("--at", help="segment to start at (default: the save's next one)")
    ap.add_argument("--stop-after", required=True, help="the segment whose success ends the stage")
    ap.add_argument("--branches", type=int, default=6)
    ap.add_argument("--parallel", type=int, default=6)
    ap.add_argument("--variants", help="JSON list of {name, set: {segment: {field: value}}, env: {VAR: value}}")
    ap.add_argument("--run", required=True)
    ap.add_argument("--timeout", type=int, default=7200, help="wall seconds per branch")
    ap.add_argument("--record", action="store_true", help="BOSSPILOT_RECORD per branch")
    ap.add_argument("--save-as", help="copy the chosen checkpoint to .runs/_milestones/<name>")
    ap.add_argument("--no-cut", action="store_true", help="let branches already slower than the best finished one run on")
    a = ap.parse_args()

    variants = json.loads(Path(a.variants).read_text()) if a.variants else [{"name": "same"}]
    run_root = rt.RUNS / a.run
    run_root.mkdir(parents=True, exist_ok=True)
    start = json.loads((Path(a.resume) / "resume_state.json").read_text()) if a.resume else {"Ticks": 0, "SegmentName": f"new {a.evil} world"}
    start_s = start["Ticks"] / 60.0
    start_deaths = len(start.get("Deaths") or [])
    print(f"stage {a.run}: {a.branches} branches from {a.resume or 'the start'} ({start.get('SegmentName')}) to {a.stop_after}, "
          f"{len(variants)} variant(s), {a.parallel} at a time", flush=True)

    jobs = []
    for i in range(a.branches):
        v = variants[i % len(variants)]
        name = f"{a.run}_b{i}"
        route = run_root / f"route_b{i}.json"
        route.write_text(json.dumps(branch_route(a.route, v), ensure_ascii=False, indent=1))
        env = {**os.environ, **{k: str(x) for k, x in v.get("env", {}).items()}}
        if a.record:
            env["BOSSPILOT_RECORD"] = str(rt.RUNS / name / "rec")
        cmd = [sys.executable, str(ROOT / "scripts" / "run_campaign.py"), "--route", str(route), "--run", name,
               "--stop-after", a.stop_after, "--timeout", str(a.timeout), "--no-build"]
        cmd += ["--resume", str(a.resume)] if a.resume else ["--evil", a.evil]
        if a.at:
            cmd += ["--at", a.at]
        jobs.append({"i": i, "variant": v.get("name", str(i % len(variants))), "name": name, "cmd": cmd, "env": env})

    running, done = [], []
    t0 = time.time()
    while jobs or running:
        while jobs and len(running) < a.parallel:
            j = jobs.pop(0)
            j["log"] = open(run_root / f"b{j['i']}.out", "w")
            # Own process group: a cut takes the branch's server with it.
            j["p"] = subprocess.Popen(j["cmd"], cwd=ROOT, env=j["env"], stdout=j["log"], stderr=subprocess.STDOUT, start_new_session=True)
            j["t"] = time.time()
            running.append(j)
            # Staggered starts: the servers share one machine's disk at load.
            time.sleep(2)
        best = min((r[1] for r in (stage_time(rt.RUNS / d["name"], start_s, start_deaths) for d in done)
                    if str(r[0]).startswith("stopped after") and r[3] == 0 and r[1] is not None), default=None)
        for j in list(running):
            if j["p"].poll() is None:
                # A branch already past the best finished time cannot be chosen (cr3a_wof: one ran on for
                # ten minutes of wall time after two had finished). The first runs on: it is the one-try time.
                if best is not None and not a.no_cut and j["i"] > 0 and not j.get("cut") and progress(rt.RUNS / j["name"], start_s) > best:
                    j["cut"] = True
                    print(f"  b{j['i']}: past the best ({best} s), cut", flush=True)
                    os.killpg(j["p"].pid, signal.SIGTERM)
                continue
            j["log"].close()
            j["wall"] = round(time.time() - j["t"])
            running.remove(j)
            done.append(j)
            r = stage_time(rt.RUNS / j["name"], start_s, start_deaths)
            print(f"  b{j['i']} {j['variant']}: {r[0]}  stage {r[1]} s  deaths {r[2]}  audit {r[3]}  wall {j['wall']} s", flush=True)
        time.sleep(3)

    rows = []
    for j in sorted(done, key=lambda j: j["i"]):
        result, secs, deaths, audit, cp = stage_time(rt.RUNS / j["name"], start_s, start_deaths)
        rows.append({"branch": j["i"], "variant": j["variant"], "run": j["name"], "result": result, "stage_seconds": secs,
                     "deaths": deaths, "cheat_audit": audit, "wall_seconds": j["wall"], "checkpoint": str(cp) if cp else None})
    ok = [r for r in rows if str(r["result"]).startswith("stopped after") and r["cheat_audit"] == 0 and r["checkpoint"]]
    chosen = min(ok, key=lambda r: r["stage_seconds"]) if ok else None
    by_variant = {}
    for r in ok:
        by_variant.setdefault(r["variant"], []).append(r["stage_seconds"])
    summary = {"stage": a.run, "from": str(a.resume), "at": a.at, "stop_after": a.stop_after, "start_game_seconds": start_s,
               "branches": rows, "chosen": chosen["branch"] if chosen else None,
               "variants": {k: {"n": len(v), "best": min(v), "median": statistics.median(v)} for k, v in by_variant.items()},
               "wall_seconds": round(time.time() - t0)}
    (run_root / "branches.json").write_text(json.dumps(summary, ensure_ascii=False, indent=1))
    for r in rows:
        seg = rt.RUNS / r["run"] / "w0" / "out" / "segments.jsonl"
        if seg.exists():
            tag = {"stage": a.run, "branch": r["branch"], "chosen": chosen is not None and r["branch"] == chosen["branch"]}
            lines = [json.dumps({**json.loads(l), **tag}) for l in seg.read_text().splitlines() if l.strip()]
            seg.write_text("".join(l + "\n" for l in lines))
    print(f"\n{len(ok)}/{len(rows)} branches reached {a.stop_after} (audit 0)")
    for k, v in summary["variants"].items():
        print(f"  {k}: n {v['n']}  best {v['best']} s  median {v['median']} s")
    if not chosen:
        print("no branch reached the stage end")
        sys.exit(1)
    dest = run_root / "chosen"
    if dest.exists():
        shutil.rmtree(dest)
    shutil.copytree(chosen["checkpoint"], dest)
    if a.save_as:
        ms = rt.RUNS / "_milestones" / a.save_as
        if ms.exists():
            shutil.rmtree(ms)
        shutil.copytree(chosen["checkpoint"], ms)
    first = rows[0]
    ledger = rt.RUNS / "_branches"
    ledger.mkdir(exist_ok=True)
    with open(ledger / "ledger.jsonl", "a") as f:
        f.write(json.dumps({"stage": a.run, "stop_after": a.stop_after, "chosen_run": chosen["run"],
                            "chosen_seconds": chosen["stage_seconds"],
                            "one_try_seconds": first["stage_seconds"] if first in ok else None,
                            "median_seconds": statistics.median(r["stage_seconds"] for r in ok), "branches": len(rows)}) + "\n")
    print(f"chosen b{chosen['branch']} ({chosen['variant']}): {chosen['stage_seconds']} s game time -> {dest}"
          + (f" and .runs/_milestones/{a.save_as}" if a.save_as else ""))


if __name__ == "__main__":
    main()
