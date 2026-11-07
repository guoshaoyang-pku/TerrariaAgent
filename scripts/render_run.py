#!/usr/bin/env python3
"""Render one recorded campaign run (.runs/<run>/rec/*.bprec, one per server process) into a single video.

Each .bprec is rendered with render_recording.py (h264, fights 1x, travel 16x) in parallel and the parts joined in
order; a clip of about 20 s before each death or failed step (1x) goes to <out dir>/<name>_clips/; <out dir>/<name>.json
has the video's length and the time of every step mark, death and failure on the joined video.

    python3 scripts/render_run.py .runs/vid_legal_s47 --name legal_s47 --out videos/2026-11-04 [--jobs 6]
"""
import argparse
import concurrent.futures as cf
import json
import re
import subprocess
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
R = [sys.executable, str(HERE / "render_recording.py")]


def part(rec, tmp, i, extra=()):
    mp4, tl = tmp / f"p{i:03d}.mp4", tmp / f"p{i:03d}.jsonl"
    subprocess.run(R + [str(rec), "-o", str(mp4), "--codec", "h264", "--timeline", str(tl), *extra], check=True, stdout=subprocess.DEVNULL)
    d = subprocess.run(["ffprobe", "-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", str(mp4)], capture_output=True, text=True).stdout.strip()
    return mp4, tl, float(d or 0)


def clip(rec, out, tick):
    subprocess.run(R + [str(rec), "-o", str(out), "--codec", "h264", "--from-tick", str(max(0, tick - 1200)), "--to-tick", str(tick + 120), "--travel-speed", "1"],
                   check=True, stdout=subprocess.DEVNULL)


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("run")
    ap.add_argument("--name", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--jobs", type=int, default=6)
    ap.add_argument("--cut", choices=["debug", "legal"], help="clock from the run's start and the reload count (debug), or the "
                    "reloaded-away time cut and the legal clock (legal), from <run>/w0/out/campaign.json")
    a = ap.parse_args()
    run, out = Path(a.run), Path(a.out)
    recs = sorted((run / "rec").glob("*.bprec"))
    tmp = out / f".{a.name}_parts"
    tmp.mkdir(parents=True, exist_ok=True)
    extra = [[] for _ in recs]
    if a.cut:
        # One recording per server process; process i ends in reload i, which goes back to that reload's checkpoint.
        # A recording's ticks count from its process, which starts at the death before it plus the reload's cost.
        log = [r for r in json.loads((run / "w0" / "out" / "campaign.json").read_text())["reloads"]["log"] if not r.get("Fallback")]
        assert len(log) + 1 == len(recs), (len(log), len(recs))
        start, lost = 0, 0
        for i in range(len(recs)):
            if a.cut == "debug":
                extra[i] = ["--clock-offset", str(start), "--label", f"run clock, reloads {i}  "]
            else:
                extra[i] = ["--clock-offset", str(start - lost), "--label", "legal clock  "]
                if i < len(log):
                    extra[i] += ["--to-tick", str(log[i]["CheckpointTicks"] - start)]
            if i < len(log):
                lost += log[i]["Lost"]
                start = log[i]["DeathTicks"] + 600
        if a.cut == "legal":
            keep = [i for i in range(len(recs)) if i == len(log) or log[i]["CheckpointTicks"] > (0 if i == 0 else log[i - 1]["DeathTicks"] + 600)]
            recs, extra = [recs[i] for i in keep], [extra[i] for i in keep]
    with cf.ThreadPoolExecutor(a.jobs) as ex:
        parts = list(ex.map(lambda t: part(t[1], tmp, t[0], extra[t[0]]), enumerate(recs)))
    lst = tmp / "list.txt"
    lst.write_text("".join(f"file '{p[0].resolve()}'\n" for p in parts if p[2] > 0))
    video = out / f"{a.name}.mp4"
    subprocess.run(["ffmpeg", "-y", "-loglevel", "error", "-f", "concat", "-safe", "0", "-i", str(lst), "-c", "copy", str(video)], check=True)
    marks, off, ends = [], 0.0, []
    for i, (mp4, tl, dur) in enumerate(parts):
        for line in Path(tl).read_text().splitlines():
            m = json.loads(line)
            m["video_s"] = round(m["video_s"] + off, 1)
            m["part"] = i
            marks.append(m)
        off += dur
    # Deaths and failed steps: the end marks ("segment X attempt N <result>").
    events = []
    for m in marks:
        g = re.match(r"segment (\S+) attempt (\d+) (.+)", m["mark"])
        if g and g.group(3) != "success" and not g.group(3).startswith("stopped"):
            events.append({"step": g.group(1), "attempt": int(g.group(2)), "result": g.group(3), "game_s": m["game_s"], "video_s": m["video_s"], "part": m["part"]})
    if a.cut == "legal":
        events = []  # the deaths are the cut-away part
    cdir = out / f"{a.name}_clips"
    cdir.mkdir(exist_ok=True)

    def one(t):
        i, e = t
        name = f"{i:03d}_{e['step']}_{re.sub(r'[^a-z]+', '_', e['result'].lower())[:24]}.mp4"
        clip(recs[e["part"]], cdir / name, int(e["game_s"] * 60))
        e["clip"] = f"{a.name}_clips/{name}"
    with cf.ThreadPoolExecutor(a.jobs) as ex:
        list(ex.map(one, enumerate(events)))
    (out / f"{a.name}.json").write_text(json.dumps({"video": video.name, "length_s": round(off, 1), "parts": len(parts), "marks": marks, "events": events}, indent=0))
    subprocess.run(["rm", "-rf", str(tmp)])
    print(f"{video}: {off / 60:.1f} min, {len(parts)} parts, {len(events)} deaths and failures clipped")


if __name__ == "__main__":
    main()
