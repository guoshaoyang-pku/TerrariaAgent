#!/usr/bin/env python3
"""Run a serial playthrough ("campaign") headless on one tModLoader dedicated server.

One world (a never-played template generated from the seed, in the chosen difficulty: Classic by default)
and one fresh character: the job's
segments run in order, each continuing from the state the last one left. Nothing is granted, restored or
forced; mod/BossPilot/Campaign/CheatAudit.cs counts every harness shortcut, and the run is only valid with
all counters at 0. Results: .runs/<run>/w0/out/campaign.json (timeline, crafted items, deaths, final result,
cheat audit), segments.jsonl (one row per segment attempt), trace-*.jsonl, checkpoints/<k>/ (world + player
saved by the game after segment k-1). A server that dies mid-run is resumed from its last checkpoint.

Usage:
    python3 scripts/run_campaign.py                       # scripts/campaign_eoc.json, seed 20261028, Classic Crimson world
    python3 scripts/run_campaign.py --route scripts/campaign_evil.json   # ... -> Eye of Cthulhu -> Eater of Worlds
    python3 scripts/run_campaign.py --difficulty master   # a Master world of the same seed (later target)
    python3 scripts/run_campaign.py --route my_route.json --run my-run
    python3 scripts/run_campaign.py --resume .runs/<run>/w0/out/checkpoints/07
"""

import argparse
import json
import os
import shutil
import subprocess
import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import run_trials as rt  # noqa: E402  (build, server command, env)
import run_explore as rx  # noqa: E402  (template world per seed)

ROUTE = Path(__file__).resolve().parent / "campaign_eoc.json"
GAME_MODES = {"classic": 0, "expert": 1, "master": 2}


def campaign_world(tmod, seed, difficulty, evil=rt.DEFAULT_EVIL):
    """Never-played template world for (seed, difficulty, evil). Classic is the boss harness's own template for the
    seed and evil; other worlds are generated once by a server whose config sets difficulty=N, which is how a
    dedicated server picks the game mode of an -autocreate world (Main.LoadDedConfig, then WorldFile.CreateMetadata).
    The evil is forced before worldgen picks one (BOSSPILOT_WORLD_EVIL, Common/Headless/HeadlessSim.cs)."""
    if difficulty == "classic":
        return rx.ensure_world(tmod, seed, evil)
    tag = {"random": "", "crimson": "c", "corruption": "e"}[evil]
    d = rt.RUNS / f"_world_{tag}{seed}_{difficulty}"
    wld = d / "Worlds" / "campaign.wld"
    if wld.exists():
        return wld
    rt.stage_save_dir(d, tmod)
    (d / "empty_job.json").write_text('{"scenarios": []}\n')
    cfg = d / "serverconfig.txt"
    cfg.write_text(f"difficulty={GAME_MODES[difficulty]}\n")
    print(f"generating {difficulty} world (seed {seed}, evil {evil}) ...", flush=True)
    with open(d / "server.log", "w") as log:
        subprocess.run(rt.server_cmd(d, ["-autocreate", "1", "-worldname", "campaign", "-seed", str(seed), "-world", str(wld),
                                         "-config", str(cfg)]),
                       cwd=rt.TML, env=rt.env(BOSSPILOT_JOB=d / "empty_job.json", BOSSPILOT_OUT=d / "out", BOSSPILOT_WORLD_EVIL=evil),
                       stdin=subprocess.DEVNULL, stdout=log, stderr=subprocess.STDOUT, timeout=900)
    if not wld.exists():
        sys.exit(f"world generation failed, see {d / 'server.log'}")
    return wld


def load_route(path):
    """A route JSON; "include": "other.json" (same directory) puts that route's segments first, so each
    milestone's route extends the previous one (the job keys of the including file win). "include_to": a label
    takes the other route only up to that segment (the WR-order route reuses the opening, not the Eye fight)."""
    job = json.loads(path.read_text(encoding="utf-8"))
    inc = job.pop("include", None)
    upto = job.pop("include_to", None)
    if inc:
        base = load_route(path.parent / inc)
        own = job.get("segments", [])
        if upto:
            base["segments"] = base["segments"][:[s.get("name") for s in base["segments"]].index(upto) + 1]
        # The base route's "end" (its milestone reached) now continues with this route's first segment.
        segs = [{"name": s.get("name", "end"), "type": "jump", "target": own[0]["name"]} if s.get("type") == "end" and own else s
                for s in base["segments"]]
        job = {**base, **job, "segments": segs + own}
    return {k: v for k, v in job.items() if not k.startswith("_")}


def stage(run_dir, job, tmod, wld, checkpoint=None, retry=0, at=None, patch=None, launch=None):
    d = run_dir / "w0"
    if retry == 0:
        rt.stage_save_dir(d, tmod)
    (d / "Worlds").mkdir(parents=True, exist_ok=True)
    (d / "Players").mkdir(parents=True, exist_ok=True)
    if checkpoint is None:
        for ext in (".wld", ".twld"):
            if wld.with_suffix(ext).exists():
                shutil.copy2(wld.with_suffix(ext), d / "Worlds" / ("world" + ext))
    else:
        cp = Path(checkpoint)
        for ext in (".wld", ".twld"):
            if (cp / ("world" + ext)).exists():
                shutil.copy2(cp / ("world" + ext), d / "Worlds" / ("world" + ext))
        for ext in (".plr", ".tplr"):
            if (cp / ("Pilot" + ext)).exists():
                shutil.copy2(cp / ("Pilot" + ext), d / "Players" / ("Pilot" + ext))
        shutil.copy2(cp / "resume_state.json", d / "resume_state.json")
        if (cp / "tiles.gz").exists():
            # The checkpoint's cell dump: CheckRestore tells the load's own settling from a real difference with it.
            shutil.copy2(cp / "tiles.gz", d / "tiles.gz")
        if at and retry == 0:
            # Resume at another segment than the checkpoint's own next one (a branch's stage start).
            st = json.loads((d / "resume_state.json").read_text())
            st["SegmentName"] = at
            (d / "resume_state.json").write_text(json.dumps(st, indent=2))
        if patch:
            # A reload's clock, log and origin, written before the server reads the state.
            st = json.loads((d / "resume_state.json").read_text())
            st.update(patch)
            (d / "resume_state.json").write_text(json.dumps(st, indent=2))
        job = {**job, "resume": True}
    jf = d / "job.json"
    jf.write_text(json.dumps(job, ensure_ascii=False, indent=1))
    log = open(d / ("server.log" if retry == 0 else f"server.retry{retry}.log"), "w")
    # launch(d, job file, log): film_route.py starts a GUI client on the staged folder instead.
    p = launch(d, jf, log) if launch else subprocess.Popen(rt.server_cmd(d, ["-world", str(d / "Worlds" / "world.wld")]),
                         cwd=rt.TML, env=rt.env(BOSSPILOT_JOB=jf, BOSSPILOT_OUT=d / "out"),
                         stdin=subprocess.DEVNULL, stdout=log, stderr=subprocess.STDOUT)
    return p, log, d


def latest_checkpoint(d):
    cps = sorted((d / "out" / "checkpoints").glob("*/resume_state.json"))
    return cps[-1].parent if cps else None


def report(d):
    f = d / "out" / "campaign.json"
    if not f.exists():
        print("no campaign.json")
        return None
    c = json.loads(f.read_text())
    print(f"\n{'#':>3} {'segment':26} {'result':28} {'start_s':>8} {'secs':>7} {'deaths':>6} life")
    for t in c["timeline"]:
        if "rescue" in t:
            print(f"    rescue in {t['rescue']} at {t['at']} ({t['game_seconds']} s): recall item used")
            continue
        if "segment" not in t or str(t.get("result", "")).startswith("skipped"):
            continue
        print(f"{t['index']:>3} {t['segment'][:26]:26} {str(t['result'])[:28]:28} {t.get('start_s', ''):>8} {t.get('seconds', ''):>7} "
              f"{t.get('deaths', ''):>6} {t.get('life', '')}")
    downed = [b for b, v in c['world'].get('downed', {}).items() if v]
    print(f"\nresult: {c['result']}  world: {c['world'].get('difficulty', 'classic')}  goal {c.get('goal', 'eye_of_cthulhu')} defeated: {c['boss_defeated']}"
          f"  game {c['game_seconds']} s  wall {c['wall_seconds']} s (x{c['speedup']})  deaths {c['deaths']}")
    if downed:
        print("bosses down:", ", ".join(downed))
    skipped = sum(1 for t in c["timeline"] if str(t.get("result", "")).startswith("skipped"))
    rl = c.get("reloads") or {}
    if rl.get("deaths_avoided") or rl.get("fallbacks"):
        print(f"reloads: {rl['deaths_avoided']} deaths avoided, {rl['ticks_lost'] / 60:.0f} game s lost, {rl['fallbacks']} fallbacks to respawn; per segment {rl['per_segment']}")
    cps = sum(1 for t in c["timeline"] if "checkpoint" in t)
    print(f"({skipped} segments skipped by skip_if/only, {cps} checkpoints saved, {c.get('rescues', 0)} rescues)")
    print("crafted:", ", ".join(f"{k} {v}" for k, v in c["crafted"].items()) or "-")
    for dd in c["death_log"]:
        print("death:", json.dumps(dd))
    a = c["cheat_audit"]
    print(f"weapon grants: {c.get('weapon_grants', 0)}; luck setting: {c.get('luck', 0)}")
    print(f"cheat audit: total {a['total']} over {a['instrumented_methods']} instrumented methods / {a['call_sites']} call sites;"
          f" entry counters {sum(a['entry_counters'].values())} ({len(a['entry_counters'])} helpers)")
    for k, v in a["executed_call_sites"].items():
        print(f"  executed: {k} x{v}")
    exc = d / "out" / "exception_counts.json"
    if exc.exists():
        print("exceptions:", exc.read_text().strip())
    return c


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--route", default=str(ROUTE), help="campaign job JSON (segments, spawns...)")
    ap.add_argument("--run", default="campaign-" + time.strftime("%Y%m%d-%H%M%S"))
    ap.add_argument("--seed", type=int, default=20261028)
    ap.add_argument("--difficulty", choices=list(GAME_MODES),
                    help="world difficulty: a new world is generated in it and the runner checks it (default classic; "
                         "with --resume the checkpoint world's own)")
    ap.add_argument("--evil", choices=["crimson", "corruption", "random"], default=rt.DEFAULT_EVIL,
                    help="world evil of a new world (default crimson, the route's; with --resume the checkpoint world's own)")
    ap.add_argument("--record", help="state recording folder (BOSSPILOT_RECORD: one .bprec per server process, "
                                     "scripts/render_recording.py); also taken from the environment")
    ap.add_argument("--resume", help="checkpoint directory to continue from")
    ap.add_argument("--at", help="with --resume: the segment to continue at (default: the checkpoint's next one)")
    ap.add_argument("--stop-after", help="stop, with a checkpoint, once this segment succeeds (one stage of a branched run)")
    ap.add_argument("--timeout", type=int, default=7200, help="wall seconds")
    ap.add_argument("--no-build", action="store_true")
    ap.add_argument("--report", help="only print the report of an existing run dir (.runs/<run>)")
    a = ap.parse_args()

    if a.report:
        c = report(Path(a.report) / "w0")
        sys.exit(0 if c and c["boss_defeated"] and c["cheat_audit"]["total"] == 0 and not c.get("weapon_grants") else 1)

    job = load_route(Path(a.route))
    job["kind"] = "campaign"
    if a.stop_after:
        job["stop_after"] = a.stop_after
    difficulty = a.difficulty or ("classic" if not a.resume else None)
    if difficulty:
        job["difficulty"] = difficulty
    if not a.resume and a.evil != "random":
        job["evil"] = a.evil
    if a.record:
        # rt.env starts from this process's environment, so every server of the run records.
        os.environ["BOSSPILOT_RECORD"] = str(Path(a.record).resolve())
    tmod = rt.BUILD / "Mods" / "BossPilot.tmod" if a.no_build else rt.build_mod()
    wld = campaign_world(tmod, a.seed, difficulty or "classic", a.evil)
    run_dir = rt.RUNS / a.run
    run_dir.mkdir(parents=True, exist_ok=True)
    print(f"run {run_dir.name}: {len(job['segments'])} segments, seed {a.seed}, {difficulty or 'checkpoint world'}"
          + ("" if a.resume else f" {a.evil}") + f", spawns {'on' if job.get('spawns', True) else 'off'}"
          + (f", resume from {a.resume}" if a.resume else ""), flush=True)
    p, log, d = stage(run_dir, job, tmod, wld, a.resume, at=a.at)
    t0 = time.time()
    deadline = t0 + a.timeout
    retry = 0
    reloads = 0
    while True:
        if time.time() > deadline:
            p.kill()
            print("timeout: killed the server")
            break
        time.sleep(3)
        rt.check_mod_loaded([(p, log, d)])
        if p.poll() is None:
            continue
        log.close()
        c = json.loads((d / "out" / "campaign.json").read_text()) if (d / "out" / "campaign.json").exists() else None
        req = d / "out" / "reload_request.json"
        if c and c["result"] == "reload" and req.exists() and reloads < 300:
            # Death recovery (job "reload"): restart from the newest checkpoint before the death, with the clock at
            # the death plus the reload's cost and the reload log carried on.
            r = json.loads(req.read_text())
            req.unlink()
            reloads += 1
            last = r['reloads'][-1]
            cells = f", row {last['RowCells']} cells, {last['Cells']} this attempt" if last.get('Cells') is not None else ""
            print(f"reload {reloads}: {last['Segment']} ({last['Cause']}){cells}, from {Path(r['checkpoint']).name}", flush=True)
            p, log, d = stage(run_dir, job, tmod, wld, r["checkpoint"], 1000 + reloads,
                              patch={"Ticks": r["ticks"], "Reloads": r["reloads"], "ReloadFrom": r["checkpoint"],
                                     **({"SegmentName": r["segment"]} if r.get("segment") else {})})
            continue
        if c and c["result"] != "running":
            break
        cp = latest_checkpoint(d)
        logf = d / ("server.log" if retry == 0 else f"server.retry{retry}.log")
        if c is None and retry < 2 and logf.exists() and "Address already in use" in logf.read_text(errors="replace"):
            # Two servers started at once took the same free port (rt.free_port): start this one again.
            retry += 1
            print(f"server lost its port at start; starting again (retry {retry})", flush=True)
            time.sleep(3)
            p, log, d = stage(run_dir, job, tmod, wld, cp or a.resume, retry, at=a.at)
            continue
        if retry >= 2 or cp is None:
            print(f"server exited {p.returncode} mid-campaign, see {d / 'server.log'}")
            break
        retry += 1
        print(f"server exited {p.returncode} mid-campaign; resuming from checkpoint {cp.name} (retry {retry})", flush=True)
        time.sleep(5)
        p, log, d = stage(run_dir, job, tmod, wld, cp, retry)
    if not log.closed:
        log.close()
    c = report(d)
    print(f"\nwall time (server start to exit): {time.time() - t0:.0f} s")
    print(f"results: {d / 'out'}")
    reached = c and (c["boss_defeated"] or str(c["result"]).startswith("stopped after"))
    sys.exit(0 if reached and c["cheat_audit"]["total"] == 0 and not c.get("weapon_grants") else 1)


if __name__ == "__main__":
    main()
