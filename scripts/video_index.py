#!/usr/bin/env python3
"""index.md for a folder of rendered runs (scripts/render_run.py's <name>.json): per video the seed, the mode, its length, the
end of the run, reloads per step, the video time of each step's first start, and each death or failed step with its cause.

    python3 scripts/video_index.py videos/2026-11-04 --runs .runs/vid_{name}
"""
import argparse
import collections
import glob
import json
import re
from pathlib import Path


def t(s):
    s = int(s)
    return f"{s // 3600}:{s % 3600 // 60:02d}:{s % 60:02d}"


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("folder")
    ap.add_argument("--runs", default=".runs/vid_{name}", help="the run folder, {name} = the video's name")
    a = ap.parse_args()
    out = Path(a.folder)
    lines = ["# Recorded runs, 2026-11-04", "",
             "Fresh full runs of the Classic WR route (scripts/campaign_wr.json, hell kit and Hermes Boots as logged grants), rendered h264 with fights at 1x and travel at 16x.",
             "**legal**: the normal rules (4 reloads a step). **debug**: BOSSPILOT_DEBUG_RELOADS=20, 20 reloads a step: a debug pass to see whether the route gets through at all, not a legal run.",
             "Times are on the video (h:mm:ss). The clock in the picture's status line restarts at each reload (each reload is a new server process, a new recording part).", ""]
    for j in sorted(out.glob("*.json")):
        d = json.loads(j.read_text())
        name = j.stem
        mode, seed = name.split("_s")
        run = Path(a.runs.format(name=name))
        segs = [json.loads(l) for l in (run / "w0/out/segments.jsonl").read_text().splitlines()]
        res = re.search(r"^result: (.*)$", Path(str(run) + ".out").read_text(), re.M)
        result = res.group(1) if res else "?"
        causes = []
        for lg in sorted(glob.glob(str(run / "w0/server*.log"))):
            for l in open(lg, errors="ignore"):
                m = re.search(r"campaign: death in (\S+) \((.*)\)", l)
                if m:
                    causes.append((m.group(1), m.group(2) or "?"))
        rel = collections.Counter(s["segment"] for s in segs if "reload" in s["result"])
        dead = collections.Counter(s["segment"] for s in segs if s["result"].startswith("death"))
        lines += [f"## {name}.mp4", "", f"- Seed {seed}, mode **{mode}**{' (not a legal run)' if mode == 'debug' else ''}",
                  f"- Length {t(d['length_s'])} ({d['parts']} parts joined at reloads), {sum(dead.values())} deaths, {sum(rel.values())} reloads",
                  f"- Ended: {result[:110]}",
                  "- Reloads by step: " + (", ".join(f"{k} {v}" for k, v in rel.most_common()) or "none"), "", "Steps (first start):", ""]
        seen = set()
        row = []
        for m in d["marks"]:
            g = re.match(r"segment (\S+) attempt \d+$", m["mark"])
            if g and g.group(1) not in seen:
                seen.add(g.group(1))
                row.append(f"{t(m['video_s'])} {g.group(1)}")
        lines += ["; ".join(row), "", "Deaths and failed steps:", "", "| video | step | result | cause | clip |", "|---|---|---|---|---|"]
        used = collections.Counter()
        for e in d["events"]:
            step = e["step"]
            cs = [c for c in causes if c[0] == step]
            cause = ""
            if e["result"].startswith("death"):
                cause = cs[used[step]][1] if used[step] < len(cs) else "?"
                used[step] += 1
            lines.append(f"| {t(e['video_s'])} | {step} | {e['result'][:40]} | {cause} | [{Path(e['clip']).name}]({e['clip']}) |")
        lines.append("")
    (out / "index.md").write_text("\n".join(lines))
    print(out / "index.md")


if __name__ == "__main__":
    main()
