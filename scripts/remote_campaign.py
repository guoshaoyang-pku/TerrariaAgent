#!/usr/bin/env python3
"""Campaign runs (scripts/run_campaign.py) on the remote worker nodes, in this session's own lane.

The lane (/data/terraria_agent/lanes/<lane>, default "campaign") holds its own repo/ (scripts, configs, routes,
checkpoints) and build/ (the .tmod); tml/ and dotnet/ are the node's shared copies. Nothing outside the lane is
written. Runs start detached (nohup) and keep going if this machine sleeps; `status` reads their result lines and
`pull` brings .runs/<tag>_* back here, so the usual tools read them.

  python3 scripts/remote_campaign.py push pro5kvrdma2
  python3 scripts/remote_campaign.py run pro5kvrdma2 ws2_s47 10 -- --route scripts/campaign_wr.json --seed 47 \
      --evil crimson --resume .runs/wr_s47_1/w0/out/checkpoints/61 --at w_sticks --stop-after w_loot --timeout 14400
  python3 scripts/remote_campaign.py status pro5kvrdma2 ws2_s47
  python3 scripts/remote_campaign.py pull pro5kvrdma2 ws2_s47
"""
import argparse
import os
import shlex
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
REMOTE = "/data/terraria_agent"


def lane_dir(lane):
    return f"{REMOTE}/lanes/{lane}"


def env(lane):
    size = os.environ.get("BOSSPILOT_WORLD_SIZE")  # WxH template worlds (run_trials.WORLD_SIZE), for the remote runs too
    return (f"BOSSPILOT_TML={REMOTE}/tml BOSSPILOT_DOTNET_ROOT={REMOTE}/dotnet "
            f"BOSSPILOT_BUILD={lane_dir(lane)}/build" + (f" BOSSPILOT_WORLD_SIZE={shlex.quote(size)}" if size else ""))


def ssh(host, cmd, **kw):
    return subprocess.run(["ssh", "-o", "BatchMode=yes", "-o", "ConnectTimeout=15", host, cmd], check=True, **kw)


def rsync(*args):
    subprocess.run(["rsync", "-az", *args], check=True)


def push(host, lane):
    L = lane_dir(lane)
    ssh(host, f"mkdir -p {L}/repo/.runs {L}/build/Mods")
    rsync("--exclude", "__pycache__", str(ROOT / "scripts"), str(ROOT / "configs"), f"{host}:{L}/repo/")
    tmod = ROOT / ".runs" / "_build" / "Mods" / "BossPilot.tmod"
    if not tmod.exists():
        sys.exit(f"no build at {tmod}")
    rsync(str(tmod), f"{host}:{L}/build/Mods/")
    # The node's shared world templates into the lane (never overwrites).
    ssh(host, f"for w in {REMOTE}/repo/.runs/_world*; do [ -e {L}/repo/.runs/$(basename $w) ] || "
              f"rsync -a --exclude out $w {L}/repo/.runs/; done")
    print(f"{host}: pushed scripts, configs, {tmod.name} ({tmod.stat().st_size // 1024} KB) to {L}")


def run(host, lane, tag, n, rest, first=1):
    L = lane_dir(lane)
    if "--resume" in rest:
        cp = rest[rest.index("--resume") + 1]
        rel = Path(cp).resolve().relative_to(ROOT)
        ssh(host, f"mkdir -p {L}/repo/{shlex.quote(str(rel.parent))}")
        rsync(str(ROOT / rel) + "/", f"{host}:{L}/repo/{rel}/")
    args = " ".join(shlex.quote(a) for a in rest)
    starts = " ".join(f"nohup python3 scripts/run_campaign.py --no-build --run {tag}_{i} {args} < /dev/null > .runs/{tag}_{i}.out 2>&1 &"
                      for i in range(first, first + n))
    ssh(host, f"cd {L}/repo || exit 1; export {env(lane)}; {starts}")
    print(f"{host}: started {tag}_{first}..{first + n - 1}")


def status(host, lane, tag):
    L = lane_dir(lane)
    ssh(host, f"cd {L}/repo/.runs && for f in {tag}_*.out; do echo \"$f: $(grep -m1 '^result' $f | cut -c1-150)\"; done")


def pull(host, lane, tag):
    L = lane_dir(lane)
    rsync("--exclude", "checkpoints/", "--include", f"{tag}_*", "--include", f"{tag}_*/**", "--exclude", "*",
          f"{host}:{L}/repo/.runs/", str(ROOT / ".runs") + "/")
    print(f"pulled {tag}_* from {host}")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("cmd", choices=["push", "run", "status", "pull"])
    ap.add_argument("host")
    ap.add_argument("tag", nargs="?")
    ap.add_argument("n", nargs="?", type=int, default=1)
    ap.add_argument("--lane", default="campaign")
    ap.add_argument("--first", type=int, default=1, help="run: the first run's index (<tag>_<first>..)")
    ap.add_argument("rest", nargs=argparse.REMAINDER)
    a = ap.parse_args()
    rest = a.rest
    # Options before "--" are this script's (argparse's REMAINDER takes them along with the rest); without "--" (push,
    # status, pull) all of them are (a "push host --lane x" once went to the default lane, under running runs).
    if "--" in rest or a.cmd != "run":
        mine, rest = (rest[:rest.index("--")], rest[rest.index("--") + 1:]) if "--" in rest else (rest, [])
        for k in range(0, len(mine) - 1, 2):
            if mine[k] == "--first":
                a.first = int(mine[k + 1])
            elif mine[k] == "--lane":
                a.lane = mine[k + 1]
            else:
                sys.exit(f"unknown option {mine[k]}")
    if a.cmd == "push":
        push(a.host, a.lane)
    elif a.cmd == "run":
        run(a.host, a.lane, a.tag, a.n, rest, a.first)
    elif a.cmd == "status":
        status(a.host, a.lane, a.tag)
    else:
        pull(a.host, a.lane, a.tag)


if __name__ == "__main__":
    main()
