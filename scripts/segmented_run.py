#!/usr/bin/env python3
"""A segmented campaign run from its branched stages (scripts/run_branches.py ledger).

Each stage of a branched run keeps its fastest branch; the segmented-run time is the sum of the chosen
branches' game times, next to the plain one-try time (each stage's first branch, what a single unbranched
run would have taken there) and the sum of the stage medians.

    python3 scripts/segmented_run.py summary --prefix cr
    python3 scripts/segmented_run.py render --prefix cr -o videos/crimson_segmented.mp4 [--travel-speed 64]

Stages are the ledger rows (.runs/_branches/ledger.jsonl) whose stage name starts with --prefix, in ledger
order; a stage run again counts once, with its last row. render draws each chosen branch's recordings
(.runs/<chosen run>/rec/*.bprec, BOSSPILOT_RECORD) with scripts/render_recording.py and joins them back to back.
"""
import argparse
import json
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
RUNS = ROOT / ".runs"
LEDGER = RUNS / "_branches" / "ledger.jsonl"


def stages(prefix):
    rows = {}
    for line in LEDGER.read_text().splitlines():
        if line.strip():
            r = json.loads(line)
            if r["stage"].startswith(prefix):
                rows.pop(r["stage"], None)
                rows[r["stage"]] = r
    return list(rows.values())


def hms(s):
    s = int(round(s))
    return f"{s // 3600}:{s // 60 % 60:02d}:{s % 60:02d}"


def summary(a):
    rows = stages(a.prefix)
    chosen = one = med = 0.0
    one_ok = True
    print(f"{'stage':16} {'to':18} {'chosen':>9} {'one try':>9} {'median':>9} {'branches':>8}  run")
    for r in rows:
        o = r.get("one_try_seconds")
        one_ok &= o is not None
        chosen += r["chosen_seconds"]
        one += o or 0.0
        med += r["median_seconds"]
        print(f"{r['stage']:16} {r['stop_after']:18} {hms(r['chosen_seconds']):>9} {hms(o) if o is not None else 'failed':>9} "
              f"{hms(r['median_seconds']):>9} {r['branches']:>8}  {r['chosen_run']}")
    print(f"\nsegmented run (chosen branches): {hms(chosen)} game time ({chosen:.0f} s) over {len(rows)} stages")
    print(f"one try (first branch of each stage): {hms(one)}" + ("" if one_ok else " (a first branch failed somewhere: a lower bound)"))
    print(f"sum of stage medians: {hms(med)}")


def render(a):
    rows = stages(a.prefix)
    work = RUNS / "_branches" / "video" / a.prefix
    work.mkdir(parents=True, exist_ok=True)
    parts = []
    for r in rows:
        recs = sorted((RUNS / r["chosen_run"] / "rec").glob("*.bprec"))
        if not recs:
            print(f"{r['stage']}: no recording in {r['chosen_run']}/rec", file=sys.stderr)
            continue
        for k, rec in enumerate(recs):
            out = work / f"{r['stage']}_{k}.mp4"
            if not out.exists() or out.stat().st_mtime < rec.stat().st_mtime:
                print(f"rendering {r['stage']} ({rec.name}) ...", flush=True)
                subprocess.run([sys.executable, str(ROOT / "scripts" / "render_recording.py"), str(rec), "-o", str(out),
                                "--travel-speed", str(a.travel_speed), "--fight-speed", str(a.fight_speed), "--codec", a.codec],
                               check=True)
            parts.append(out)
    if not parts:
        sys.exit("nothing to render")
    lst = work / "parts.txt"
    lst.write_text("".join(f"file '{p}'\n" for p in parts))
    subprocess.run(["ffmpeg", "-y", "-loglevel", "error", "-f", "concat", "-safe", "0", "-i", str(lst), "-c", "copy", a.out], check=True)
    print(f"{len(parts)} parts -> {a.out}")


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("action", choices=["summary", "render"])
    ap.add_argument("--prefix", required=True, help="stage name prefix of this run's stages")
    ap.add_argument("-o", "--out")
    ap.add_argument("--travel-speed", type=float, default=64.0)
    ap.add_argument("--fight-speed", type=float, default=1.0)
    ap.add_argument("--codec", choices=["h265", "h264"], default="h264")
    a = ap.parse_args()
    if a.action == "summary":
        summary(a)
    else:
        if not a.out:
            sys.exit("-o is required")
        render(a)


if __name__ == "__main__":
    main()
