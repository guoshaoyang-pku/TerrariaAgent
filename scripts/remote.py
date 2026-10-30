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
ENV = (f"BOSSPILOT_TML={REMOTE}/tml BOSSPILOT_DOTNET_ROOT={REMOTE}/dotnet "
       f"BOSSPILOT_BUILD={REMOTE}/build")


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
    ssh(host, f"mkdir -p {REMOTE}/repo/.runs {REMOTE}/build/Mods")
    sh(["rsync", "-az", "--exclude", "__pycache__", str(ROOT / "scripts"), str(ROOT / "configs"), f"{host}:{REMOTE}/repo/"])
    tmod = Path(build) / "Mods" / "BossPilot.tmod"
    if not tmod.exists():
        sys.exit(f"no build at {tmod}")
    sh(["rsync", "-az", str(tmod), f"{host}:{REMOTE}/build/Mods/"])
    worlds = [p for p in (ROOT / ".runs").glob("_world*") if p.is_dir()]
    if worlds:
        sh(["rsync", "-az", "--exclude", "out", *map(str, worlds), f"{host}:{REMOTE}/repo/.runs/"])
    print(f"{host}: pushed scripts, configs, {tmod.name} ({tmod.stat().st_size // 1024} KB), {len(worlds)} world templates")


def pull(host, run, into):
    """Result rows and logs, not the per-worker world and mod copies."""
    into.mkdir(parents=True, exist_ok=True)
    sh(["rsync", "-az", "--exclude", "Worlds", "--exclude", "Mods", "--exclude", "*.wld", "--exclude", "*.twld",
        f"{host}:{REMOTE}/repo/.runs/{run}/", f"{into}/"])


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


def run(hosts, run_name, args):
    names = scenario_names(args)
    rest = strip_selection(args)
    shards = {h: names[i::len(hosts)] for i, h in enumerate(hosts)} if len(hosts) > 1 and names else {hosts[0]: None}

    def one(host, shard):
        cmd_args = ["--scenario", *shard, *rest] if shard else args
        quoted = " ".join(f"'{a}'" for a in cmd_args)
        ssh(host, f"cd {REMOTE}/repo && {ENV} python3 scripts/run_trials.py --no-build --run {run_name} {quoted}"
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
    sub = ap.add_subparsers(dest="cmd", required=True)
    p = sub.add_parser("push")
    p.add_argument("hosts")
    p.add_argument("--build", default=None, help="build dir holding Mods/BossPilot.tmod (default BOSSPILOT_BUILD or .runs/_build)")
    r = sub.add_parser("run")
    r.add_argument("hosts")
    r.add_argument("run")
    r.add_argument("rest", nargs=argparse.REMAINDER)
    q = sub.add_parser("pull")
    q.add_argument("host")
    q.add_argument("run")
    a = ap.parse_args()
    if a.cmd == "push":
        import os
        build = a.build or os.environ.get("BOSSPILOT_BUILD") or str(ROOT / ".runs" / "_build")
        for h in a.hosts.split(","):
            push(h, build)
    elif a.cmd == "run":
        rest = a.rest[1:] if a.rest and a.rest[0] == "--" else a.rest
        run(a.hosts.split(","), a.run, rest)
    else:
        pull(a.host, a.run, ROOT / ".runs" / a.run / a.host)


if __name__ == "__main__":
    main()
