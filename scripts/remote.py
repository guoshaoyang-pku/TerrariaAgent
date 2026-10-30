#!/usr/bin/env python3
"""Run the boss harness on remote worker nodes; the agent, the source and the builds stay here.

Each node holds /data/terraria_agent with its own tModLoader copy (tml/), .NET 8 runtime (dotnet/),
the harness scripts and configs (repo/), the mod build (build/) and the world templates
(repo/.runs/_world_*). `push` syncs what changed, `run` starts run_trials.py there (sharding the
scenarios over several nodes), streams each node's summary, and pulls the result rows back into
.runs/<run>/ here, one subfolder per node, so scripts/run_stats.py and the dashboard read them as usual.

  python3 scripts/remote.py push pro5kvrdma1 [--build DIR]
  python3 scripts/remote.py run pro5kvrdma1,pro5kvrdma2 RUN -- --all --attempts 2 --parallel 120 --difficulty master
  python3 scripts/remote.py pull pro5kvrdma1 RUN

--lane NAME (or BOSSPILOT_REMOTE_LANE) gives a session its own repo/ and build/ under
/data/terraria_agent/lanes/NAME, sharing tml/ and dotnet/, so sessions that push different builds
do not overwrite each other mid-run. `run --record` sets BOSSPILOT_RECORD there and pulls the
state recordings back with the result rows.

Nodes are set up once by hand (see docs/boss_harness.md, "remote workers"). Only the harness runs
there; nothing is pushed anywhere else.
"""
import argparse
import json
import subprocess
import sys
import threading
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
REMOTE = "/data/terraria_agent"
LANE = REMOTE  # repo/ and build/ live here; set_lane moves them to lanes/<name>


def set_lane(name):
    global LANE
    if name:
        LANE = f"{REMOTE}/lanes/{name}"


def env():
    return (f"BOSSPILOT_TML={REMOTE}/tml BOSSPILOT_DOTNET_ROOT={REMOTE}/dotnet "
            f"BOSSPILOT_BUILD={LANE}/build")


def sh(args, **kw):
    return subprocess.run(args, check=True, **kw)


def ssh(host, cmd, **kw):
    """Retries a connection that fails while it is being set up (ssh exits 255 within seconds)."""
    import time
    for tries in range(3):
        t0 = time.time()
        r = subprocess.run(["ssh", "-o", "BatchMode=yes", "-o", "ConnectTimeout=15", "-o", "ServerAliveInterval=30", host, cmd], **kw)
        if r.returncode == 0:
            return r
        if r.returncode != 255 or time.time() - t0 > 30:
            break
        time.sleep(5)
    raise subprocess.CalledProcessError(r.returncode, ["ssh", host, cmd])


def push(host, build):
    """Scripts, configs, the mod build and the world templates; rsync sends only what changed."""
    ssh(host, f"mkdir -p {LANE}/repo/.runs {LANE}/build/Mods")
    sh(["rsync", "-az", "--exclude", "__pycache__", str(ROOT / "scripts"), str(ROOT / "configs"), f"{host}:{LANE}/repo/"])
    tmod = Path(build) / "Mods" / "BossPilot.tmod"
    if not tmod.exists():
        sys.exit(f"no build at {tmod}")
    sh(["rsync", "-az", str(tmod), f"{host}:{LANE}/build/Mods/"])
    worlds = [p for p in (ROOT / ".runs").glob("_world*") if p.is_dir()]
    if worlds:
        sh(["rsync", "-az", "--exclude", "out", *map(str, worlds), f"{host}:{LANE}/repo/.runs/"])
    elif LANE != REMOTE:
        # A worktree without templates: copy the node's shared ones into the lane (never overwrites).
        ssh(host, f"for w in {REMOTE}/repo/.runs/_world*; do [ -e {LANE}/repo/.runs/$(basename $w) ] || "
                  f"rsync -a --exclude out $w {LANE}/repo/.runs/; done")
    print(f"{host}: pushed scripts, configs, {tmod.name} ({tmod.stat().st_size // 1024} KB), {len(worlds)} world templates")


def pull(host, run, into):
    """Result rows and logs, not the per-worker world and mod copies."""
    into.mkdir(parents=True, exist_ok=True)
    sh(["rsync", "-az", "--exclude", "Worlds", "--exclude", "Mods", "--exclude", "*.wld", "--exclude", "*.twld",
        f"{host}:{LANE}/repo/.runs/{run}/", f"{into}/"])


def scenario_names(args):
    """The scenarios run_trials.py would pick for these arguments (to shard them over nodes)."""
    sys.path.insert(0, str(ROOT / "scripts"))
    import run_trials as rt
    sc = rt.load_scenarios()
    names = [s["name"] for s in sc]
    if "--all" in args:
        return names
    picked = []
    for flag, key in (("--scenario", "name"), ("--boss", "boss")):
        if flag in args:
            i = args.index(flag) + 1
            while i < len(args) and not args[i].startswith("--"):
                picked += [s["name"] for s in sc if s[key] == args[i]]
                i += 1
    return picked


def strip_selection(args):
    out, skip = [], False
    for a in args:
        if a in ("--all", "--scenario", "--boss"):
            skip = a != "--all"
            continue
        if skip and not a.startswith("--"):
            continue
        skip = False
        out.append(a)
    return out


def split_attempts(names, hosts, rest):
    """Fewer scenarios than hosts: each scenario gets its share of the hosts, and its attempts are
    split between them (a host left without scenarios used to rerun the whole selection)."""
    rest = list(rest)
    attempts = 3
    if "--attempts" in rest:
        i = rest.index("--attempts")
        attempts = int(rest[i + 1])
        del rest[i:i + 2]
    groups = {n: [h for j, h in enumerate(hosts) if j % len(names) == k] for k, n in enumerate(names)}
    shards = {}
    for n, hs in groups.items():
        share = [attempts // len(hs) + (1 if j < attempts % len(hs) else 0) for j in range(len(hs))]
        for h, a in zip(hs, share):
            if a: shards[h] = ["--scenario", n, "--attempts", str(a), *rest]
    return shards


def run(hosts, run_name, args, record=False):
    names = scenario_names(args)
    rest = strip_selection(args)
    if len(hosts) > 1 and names and len(names) < len(hosts):
        shards = split_attempts(names, hosts, rest)
    elif len(hosts) > 1 and names:
        shards = {h: ["--scenario", *names[i::len(hosts)], *rest] for i, h in enumerate(hosts)}
    else:
        shards = {hosts[0]: args}

    def one(host, cmd_args):
        quoted = " ".join(f"'{a}'" for a in cmd_args)
        rec = f"BOSSPILOT_RECORD={LANE}/repo/.runs/{run_name}/rec " if record else ""
        ssh(host, f"cd {LANE}/repo && {env()} {rec}python3 scripts/run_trials.py --no-build --run {run_name} {quoted}"
                  f" > .runs/{run_name}.log 2>&1; tail -n +1 .runs/{run_name}.log | sed -n '/^scenario/,$p'")
        pull(host, run_name, ROOT / ".runs" / run_name / host)

    threads = [threading.Thread(target=one, args=(h, s)) for h, s in shards.items()]
    for t in threads:
        t.start()
    for t in threads:
        t.join()
    rows = 0
    for f in (ROOT / ".runs" / run_name).glob("*/w*/out/results.jsonl"):
        rows += sum(1 for line in f.read_text().splitlines() if line.strip())
    print(f"pulled {rows} result rows into .runs/{run_name}/ from {', '.join(shards)}")


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--lane", default=None, help="own repo/ and build/ under lanes/NAME (default BOSSPILOT_REMOTE_LANE)")
    sub = ap.add_subparsers(dest="cmd", required=True)
    p = sub.add_parser("push")
    p.add_argument("hosts")
    p.add_argument("--build", default=None, help="build dir holding Mods/BossPilot.tmod (default BOSSPILOT_BUILD or .runs/_build)")
    r = sub.add_parser("run")
    r.add_argument("hosts")
    r.add_argument("run")
    r.add_argument("--record", action="store_true", help="state recordings into .runs/RUN/rec on the node, pulled back")
    r.add_argument("rest", nargs=argparse.REMAINDER)
    q = sub.add_parser("pull")
    q.add_argument("host")
    q.add_argument("run")
    a = ap.parse_args()
    import os
    set_lane(a.lane or os.environ.get("BOSSPILOT_REMOTE_LANE"))
    if a.cmd == "push":
        build = a.build or os.environ.get("BOSSPILOT_BUILD") or str(ROOT / ".runs" / "_build")
        for h in a.hosts.split(","):
            push(h, build)
    elif a.cmd == "run":
        rest = a.rest[1:] if a.rest and a.rest[0] == "--" else a.rest
        run(a.hosts.split(","), a.run, rest, a.record)
    else:
        pull(a.host, a.run, ROOT / ".runs" / a.run / a.host)


if __name__ == "__main__":
    main()
