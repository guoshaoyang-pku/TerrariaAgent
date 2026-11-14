#!/usr/bin/env python3
"""Run boss trials headless and in parallel on tModLoader dedicated servers.

Each worker is one `tModLoader.dll -server -nosteam` process with its own save
directory, world copy and job file; BossPilot's HeadlessSim drives the game
loop without a window and without the 60 Hz cap. Results land in
.runs/<run>/w<k>/out/results.jsonl and are summarised at the end.

Usage:
    python3 scripts/run_trials.py --boss king_slime --attempts 5
    python3 scripts/run_trials.py --scenario ks_flat_day eoc_flat_night --parallel 2
    python3 scripts/run_trials.py --all --parallel 12
"""

import argparse
import json
import os
import re
import shutil
import socket
import subprocess
import sys
import time
from collections import defaultdict
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
RUNS = ROOT / ".runs"
# BOSSPILOT_TML / BOSSPILOT_DOTNET_ROOT point a remote worker node (scripts/remote.py) at its own copies.
TML = Path(os.environ.get("BOSSPILOT_TML") or Path.home() / "Library/Application Support/Steam/steamapps/common/tModLoader")
DOTNET_ROOT = Path(os.environ.get("BOSSPILOT_DOTNET_ROOT") or Path.home() / ".dotnet")  # tModLoader stable needs .NET 8; Homebrew dotnet is .NET 10 only
DOTNET = DOTNET_ROOT / "dotnet"
# Workers copy the .tmod when they (re)launch: a run started while another is going builds elsewhere.
BUILD = Path(os.environ["BOSSPILOT_BUILD"]) if os.environ.get("BOSSPILOT_BUILD") else RUNS / "_build"
WORLD = RUNS / "_world"
DEFAULT_SEED = 20261028
DEFAULT_EVIL = "crimson"
# BOSSPILOT_WORLD_SIZE=WxH: template worlds of that size instead of the game's small one (the server reads the same
# variable through env(); Common/Headless/HeadlessSim.cs LoadWorldSized). Such worlds get their own template folders.
# The game's generator ends reliably from 2050x780 up (2100x800 is the tested pick); smaller sizes throw or hang.
WORLD_SIZE = os.environ.get("BOSSPILOT_WORLD_SIZE", "")
if WORLD_SIZE and not re.fullmatch(r"\d+x\d+", WORLD_SIZE):
    sys.exit(f"BOSSPILOT_WORLD_SIZE={WORLD_SIZE}: want WxH in tiles, e.g. 2100x800")


def env(**extra):
    e = dict(os.environ, DOTNET_ROOT=str(DOTNET_ROOT), DOTNET_CLI_TELEMETRY_OPTOUT="1")
    e["PATH"] = f"{DOTNET_ROOT}:{e['PATH']}"
    e.update({k: str(v) for k, v in extra.items()})
    # Servers run in the tModLoader folder: a relative recording folder would land inside the install.
    if e.get("BOSSPILOT_RECORD"):
        e["BOSSPILOT_RECORD"] = str(Path(e["BOSSPILOT_RECORD"]).resolve())
    return e


def load_scenarios():
    data = json.loads((ROOT / "configs" / "boss_matrix.json").read_text(encoding="utf-8"))
    out = []
    for boss, spec in data["bosses"].items():
        for s in spec["scenarios"]:
            merged = {**data["defaults"], "boss": boss,
                      "max_duration_seconds": spec.get("max_duration_seconds", 300), **s}
            if merged.pop("enabled", True):
                out.append(merged)
    return out


def build_mod():
    """Build BossPilot into .runs/_build (never the user's tModLoader Mods folder)."""
    BUILD.mkdir(parents=True, exist_ok=True)
    cmd = [str(DOTNET), "build", str(ROOT / "mod" / "BossPilot"), "-c", "Release", "-v", "q", "-nologo",
           f"-p:tMLTargets={TML / 'tMLMod.targets'}",
           f"-p:ExtraBuildModFlags=-tmlsavedirectory {BUILD}"]
    r = subprocess.run(cmd, env=env(), capture_output=True, text=True)
    tmod = BUILD / "Mods" / "BossPilot.tmod"
    if r.returncode != 0 or not tmod.exists():
        sys.exit(f"build failed:\n{r.stdout[-4000:]}\n{r.stderr[-2000:]}")
    return tmod


def free_port():
    # Several runners (one per subagent worktree) share this machine; never hard-code ports.
    with socket.socket() as s:
        s.bind(("127.0.0.1", 0))
        return s.getsockname()[1]


def kernel_dll():
    """tModLoader.dll under a name of our own. Other tools on this machine stop their game client with
    `pkill -f tModLoader.dll`, which would also kill every headless server. The .NET host resolves the
    symlink, so the app base, runtimeconfig and deps are still tModLoader's."""
    alias = RUNS / "_kernel" / "BossPilotHeadless.dll"
    if not alias.is_symlink():
        alias.parent.mkdir(parents=True, exist_ok=True)
        alias.symlink_to(TML / "tModLoader.dll")
    return alias


def server_cmd(save_dir, world_args):
    return [str(DOTNET), str(kernel_dll()), "-server", "-nosteam",
            "-tmlsavedirectory", str(save_dir), "-port", str(free_port()), "-players", "1", *world_args]


def stage_save_dir(d, tmod):
    (d / "Mods").mkdir(parents=True, exist_ok=True)
    shutil.copy2(tmod, d / "Mods" / "BossPilot.tmod")
    (d / "Mods" / "enabled.json").write_text('["BossPilot"]\n')


def world_dir(seed, evil):
    """The template world's folder: .runs/_world for the default seed with worldgen's own evil
    pick, .runs/_world_<seed> for other seeds; a forced evil adds c (Crimson) or e (Corruption)."""
    tag = {"random": "", "crimson": "c", "corruption": "e"}[evil]
    size = f"_{WORLD_SIZE}" if WORLD_SIZE else ""
    if seed == DEFAULT_SEED and not tag:
        return RUNS / f"_world{size}" if size else WORLD
    return RUNS / f"_world_{tag}{seed}{size}"


def ensure_world(tmod, seed, evil=DEFAULT_EVIL):
    """Generate the small template world once per seed and evil (an empty job makes the server
    exit after worldgen). The world evil defaults to Crimson, the speedrun route's: post-WoF
    souls and Ichor come easy there; the mod forces it before worldgen picks one."""
    d = world_dir(seed, evil)
    wld = d / "Worlds" / "arena.wld"
    if wld.exists():
        return wld
    stage_save_dir(d, tmod)
    job = d / "empty_job.json"
    job.write_text('{"scenarios": []}\n')
    print(f"generating template world (seed {seed}, evil {evil}) ...", flush=True)
    with open(d / "server.log", "w") as log:
        subprocess.run(server_cmd(d, ["-autocreate", "1", "-worldname", "arena", "-seed", str(seed),
                                             "-world", str(wld)]),
                       cwd=TML, env=env(BOSSPILOT_JOB=job, BOSSPILOT_OUT=d / "out", BOSSPILOT_WORLD_EVIL=evil),
                       stdin=subprocess.DEVNULL, stdout=log, stderr=subprocess.STDOUT, timeout=900)
    if not wld.exists():
        sys.exit(f"world generation failed, see {d / 'server.log'}")
    return wld


def launch(k, run_dir, scenarios, attempts, tmod, wld):
    d = run_dir / f"w{k}"
    stage_save_dir(d, tmod)
    (d / "Worlds").mkdir(exist_ok=True)
    for ext in (".wld", ".twld"):
        if wld.with_suffix(ext).exists():
            shutil.copy2(wld.with_suffix(ext), d / "Worlds" / ("arena" + ext))
    job = d / "job.json"
    job.write_text(json.dumps({"scenarios": scenarios, "attempts": attempts}, ensure_ascii=False, indent=1))
    log = open(d / "server.log", "w")
    # tML resolves its Libraries relative to cwd, so all servers share TML/tModLoader-Logs
    # (it picks server2.log, server3.log... for logs held open by another server).
    p = subprocess.Popen(server_cmd(d, ["-world", str(d / "Worlds" / "arena.wld")]),
                         cwd=TML, env=env(BOSSPILOT_JOB=job, BOSSPILOT_OUT=d / "out"),
                         stdin=subprocess.DEVNULL, stdout=log, stderr=subprocess.STDOUT)
    return p, log, d


def check_mod_loaded(workers):
    """tML disables a mod that throws while loading and the server then idles until the timeout."""
    for p, _, d in workers:
        text = (d / "server.log").read_text(errors="replace") if (d / "server.log").exists() else ""
        if "An error occurred while loading BossPilot" in text:
            for q, _, _ in workers:
                if q.poll() is None:
                    q.kill()
            i = text.index("An error occurred while loading BossPilot")
            sys.exit(f"BossPilot failed to load on {d.name}:\n{text[max(0, i - 600):i + 400]}")


def remaining(d, scenarios, attempts):
    """Attempts a worker still owes, one job entry per attempt, from the rows it has written."""
    results = d / "out" / "results.jsonl"
    done = defaultdict(int)
    if results.exists():
        for line in results.read_text().splitlines():
            if line.strip():
                done[json.loads(line)["scenario"]] += 1
    todo = []
    for s in scenarios:
        todo += [s] * max(0, attempts - done[s["name"]])
        done[s["name"]] = max(0, done[s["name"]] - attempts)
    return todo


def summarise(run_dir):
    rows = []
    for f in sorted(run_dir.glob("w*/out/results.jsonl")):
        rows += [json.loads(line) for line in f.read_text().splitlines() if line.strip()]
    by = defaultdict(list)
    for r in rows:
        by[r["scenario"]].append(r)
    print(f"\n{'scenario':28} {'att':>3} {'win':>3} {'nohit':>5} {'best_s':>7} {'min_hits':>8} {'hp_left':>7}  plan")
    summary = {}
    for name, rs in sorted(by.items()):
        wins = [r for r in rs if r["result"] == "victory"]
        nohit = [r for r in wins if r["hits"] == 0]
        best = min((r["seconds"] for r in wins), default=None)
        summary[name] = {"attempts": len(rs), "wins": len(wins), "nohit_wins": len(nohit), "best_seconds": best,
                         "results": [r["result"] for r in rs], "min_hits": min(r["hits"] for r in rs),
                         "min_hp_left": min(r["boss_hp_frac"] for r in rs), "plan": rs[0]["plan"]}
        s = summary[name]
        print(f"{name:28} {s['attempts']:>3} {s['wins']:>3} {s['nohit_wins']:>5} "
              f"{best if best is not None else '-':>7} {s['min_hits']:>8} {s['min_hp_left']:>7.2f}  {s['plan']}")
    (run_dir / "summary.json").write_text(json.dumps(summary, ensure_ascii=False, indent=1))
    return summary


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--boss", nargs="*", default=[])
    ap.add_argument("--scenario", nargs="*", default=[])
    ap.add_argument("--all", action="store_true")
    ap.add_argument("--attempts", type=int, default=3)
    ap.add_argument("--parallel", type=int, default=max(1, (os.cpu_count() or 4) - 4))
    ap.add_argument("--timeout", type=int, default=3600, help="seconds per worker")
    ap.add_argument("--run", default=time.strftime("%Y%m%d-%H%M%S"))
    ap.add_argument("--seed", type=int, default=DEFAULT_SEED)
    ap.add_argument("--evil", choices=["crimson", "corruption", "random"], default=DEFAULT_EVIL,
                    help="world evil of the template world (default crimson, the route's)")
    ap.add_argument("--no-build", action="store_true")
    ap.add_argument("--difficulty", choices=["classic", "expert", "master"],
                    help="override every scenario's world game mode (default: the matrix's, classic)")
    ap.add_argument("--tactic", help="wrap every scenario's plan in this tactic (renamed <name>.<tactic>)")
    ap.add_argument("--loadout", help="override every scenario's loadout tier, e.g. random_stage (renamed <name>@<loadout>)")
    a = ap.parse_args()

    scenarios = [s for s in load_scenarios()
                 if a.all or s["boss"] in a.boss or s["name"] in a.scenario]
    if not scenarios:
        sys.exit("no scenarios selected (use --boss, --scenario or --all)")
    if a.difficulty:
        scenarios = [{**s, "difficulty": a.difficulty} for s in scenarios]
    if a.loadout:
        scenarios = [{**s, "loadout": a.loadout, "name": f"{s['name']}@{a.loadout}"} for s in scenarios]
    if a.tactic:
        scenarios = [{**s, "tactic": a.tactic, "name": f"{s['name']}.{a.tactic}"} for s in scenarios]

    tmod = BUILD / "Mods" / "BossPilot.tmod" if a.no_build else build_mod()
    wld = ensure_world(tmod, a.seed, a.evil)
    run_dir = RUNS / a.run
    run_dir.mkdir(parents=True, exist_ok=True)

    # More servers than scenarios (a worker node has hundreds of cores): every attempt is its own job,
    # spread over the servers, instead of one server running a scenario's attempts back to back.
    # (A random_stage loadout then draws attempt 0's gear on each server.)
    per_attempt = a.parallel > len(scenarios)
    jobs = [s for s in scenarios for _ in range(a.attempts)] if per_attempt else scenarios
    job_attempts = 1 if per_attempt else a.attempts
    n = min(a.parallel, len(jobs))
    chunks = [jobs[k::n] for k in range(n)]
    print(f"run {run_dir.name}: {len(scenarios)} scenarios x {a.attempts} attempts on {n} servers", flush=True)
    workers = []
    for k, chunk in enumerate(chunks):
        workers.append(launch(k, run_dir, chunk, job_attempts, tmod, wld))
        time.sleep(3)  # stagger startup so two servers never race for the same log file name

    deadline = time.time() + a.timeout
    retries = [0] * n
    while True:
        for k, (p, log, d) in enumerate(workers):
            # A worker can stop before its job is done: free_port() releases its probe socket before the
            # server binds it, so another runner can take the port first, and other tools on this machine
            # may kill tModLoader processes. Relaunch it on a fresh world copy with what it still owes.
            if p.poll() is None or retries[k] >= 3:
                continue
            todo = remaining(d, chunks[k], job_attempts)
            if not todo:
                continue
            log.close()
            retries[k] += 1
            shutil.move(d / "server.log", d / f"server.{retries[k]}.log")
            print(f"{d.name} exited {p.returncode} with {len(todo)} attempts left, relaunching ({retries[k]}/3)", flush=True)
            workers[k] = launch(k, run_dir, todo, 1, tmod, wld)
        check_mod_loaded(workers)
        if all(p.poll() is not None for p, _, _ in workers):
            break
        if time.time() > deadline:
            for p, _, d in workers:
                if p.poll() is None:
                    p.kill()
                    print(f"timeout: killed {d.name}")
            break
        time.sleep(2)
    for p, log, d in workers:
        log.close()
        if p.returncode not in (0, None):
            print(f"{d.name} exited {p.returncode}, see {d / 'server.log'}")
    summarise(run_dir)
    print(f"\nresults: {run_dir}")


if __name__ == "__main__":
    main()
