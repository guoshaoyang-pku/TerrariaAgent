#!/usr/bin/env python3
"""Dump the kernel's game data into docs/kb/data (items, recipes, NPC stats per mode, drops, shops).

One headless server runs a {"kind": "dump"} job (BossPilot GameData) and exits; the JSON-lines files
it writes are copied into the knowledge base. Values come from this tModLoader build, so they match
what the boss plans and the campaign runner see.

Usage:
    python3 scripts/dump_game_data.py
"""

import shutil
import subprocess
import sys
import time

import run_trials as rt

OUT = rt.ROOT / "docs" / "kb" / "data"
FILES = ["items.jsonl", "recipes.jsonl", "npcs.jsonl", "drops.jsonl", "shops.jsonl", "mounts.jsonl"]


def main():
    tmod = rt.build_mod()
    wld = rt.ensure_world(tmod, 20261028)
    d = rt.RUNS / ("dump-" + time.strftime("%Y%m%d-%H%M%S"))
    rt.stage_save_dir(d, tmod)
    (d / "Worlds").mkdir(exist_ok=True)
    for ext in (".wld", ".twld"):
        shutil.copy2(wld.with_suffix(ext), d / "Worlds" / ("arena" + ext))
    job = d / "job.json"
    job.write_text('{"kind": "dump"}\n')
    with open(d / "server.log", "w") as log:
        subprocess.run(rt.server_cmd(d, ["-world", str(d / "Worlds" / "arena.wld")]),
                       cwd=rt.TML, env=rt.env(BOSSPILOT_JOB=job, BOSSPILOT_OUT=d / "out"),
                       stdin=subprocess.DEVNULL, stdout=log, stderr=subprocess.STDOUT, timeout=900)
    missing = [f for f in FILES if not (d / "out" / f).exists()]
    if missing:
        sys.exit(f"dump incomplete ({', '.join(missing)}), see {d / 'server.log'}")
    OUT.mkdir(parents=True, exist_ok=True)
    for f in FILES:
        shutil.copy2(d / "out" / f, OUT / f)
    for line in (d / "server.log").read_text(errors="replace").splitlines():
        if "[BossPilot] dump" in line:
            print(line.strip())
    print(f"written to {OUT}")


if __name__ == "__main__":
    main()
