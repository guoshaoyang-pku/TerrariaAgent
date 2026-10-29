#!/usr/bin/env python3
"""Record a batch of gameplay videos (boss fights, exploration, gathering) into the video gallery.

A plan (scripts/gallery_plan.json) lists groups: boss scenarios at one difficulty, or explore tasks.
Every group goes to <gallery>/<batch>/<group dir>/; the clips are filmed by record_fights.py's GUI
clients (packed by estimated game seconds, --parallel at once). Afterwards each video gets a contact
sheet (<name>.jpg, 12 evenly spaced frames) and, if the pilot was hit, a strip of the first hits
(<name>_hits.jpg). manifest.json holds every clip's sidecar and result row; index.md is built from
it plus the reviewer's notes in reviews.json ({"<group dir>/<name>.mp4": "note"}).

The gallery defaults to videos/ in the main checkout (git-excluded), also when run from a worktree.

Usage:
    python3 scripts/video_gallery.py --parallel 3                  # whole plan, batch = today's date
    python3 scripts/video_gallery.py --only boss/master --batch 2026-10-29
    python3 scripts/video_gallery.py --pick boc_surface_flat --only boss/classic --batch 2026-10-29   # re-record one clip (-2)
    python3 scripts/video_gallery.py --index --batch 2026-10-29    # rebuild index.md after editing reviews.json
"""

import argparse
import json
import math
import re
import subprocess
import sys
import time
from pathlib import Path

import record_fights as rf
import run_trials as rt

PLAN = Path(__file__).resolve().parent / "gallery_plan.json"


def git(*args, cwd=rt.ROOT):
    return subprocess.run(["git", *args], cwd=cwd, capture_output=True, text=True).stdout.strip()


def default_gallery():
    common = Path(git("rev-parse", "--path-format=absolute", "--git-common-dir"))
    return common.parent / "videos"


def code_version():
    """HEAD, the branch tips merged into it (first-parent walk over merge commits) and whether the tree is dirty."""
    head = git("rev-parse", "--short", "HEAD")
    parts, c = [], "HEAD"
    while True:
        parents = git("rev-list", "--parents", "-n", "1", c).split()[1:]
        if len(parents) < 2:
            parts.append(git("rev-parse", "--short", c))
            break
        parts += [git("rev-parse", "--short", x) for x in reversed(parents[1:])]  # octopus merges too
        c = parents[0]
    named = []
    for sha in reversed(parts):
        name = git("name-rev", "--name-only", "--refs=refs/heads/*", "--no-undefined", sha) or "?"
        named.append({"commit": sha, "branch": name.split("~")[0].split("^")[0]})
    dirty = bool(git("status", "--porcelain", "--untracked-files=no"))
    return {"head": head, "merged": named, "dirty": dirty}


def pack(items, client_seconds):
    """Split {name: est_seconds} into bins of about client_seconds (longest first, into the lightest bin)."""
    total = sum(items.values())
    n = max(1, math.ceil(total / client_seconds))
    bins = [[0, []] for _ in range(min(n, len(items)))]
    for name, est in sorted(items.items(), key=lambda kv: -kv[1]):
        b = min(bins, key=lambda b: b[0])
        b[0] += est
        b[1].append(name)
    return [(est, names) for est, names in bins]


def build_jobs(plan, groups, batch_dir, attempts):
    scenarios = {s["name"]: s for s in rt.load_scenarios()}
    order = list(scenarios)
    jobs = []
    for g in groups:
        vdir = batch_dir / g["dir"]
        if "scenarios" in g:
            unknown = [n for n in g["scenarios"] if n not in scenarios]
            if unknown:
                sys.exit(f"{g['dir']}: unknown scenarios {unknown}")
            for est, names in pack(g["scenarios"], plan["client_seconds"]):
                # Matrix order within a client: world state a kill leaves behind is only cleared by the
                # plans that expect it (a Cultist kill starts the lunar event; only the Moon Lord kit
                # resets it, so a later non-endgame scenario got a Moon Lord mid-fight).
                names.sort(key=order.index)
                jobs.append((est, rf.boss_job([scenarios[n] for n in names], attempts, g.get("difficulty")), vdir, g.get("light")))
        else:
            for est, names in pack(g["tasks"], plan["client_seconds"]):
                jobs.append((est, rf.explore_job(names, attempts, g.get("spawns", False)), vdir, g.get("light")))
    jobs.sort(key=lambda j: -j[0])  # longest clients first
    return [j[1:] for j in jobs]


def contact_sheet(video, seconds, out, cols=4, rows=3, width=480):
    """cols x rows frames at evenly spaced times, tiled into one JPEG."""
    n = cols * rows
    fps = n / max(seconds, 0.1)
    subprocess.run([rf.FFMPEG, "-v", "error", "-y", "-i", str(video),
                    "-vf", f"fps={fps:.5f},scale={width}:-2,tile={cols}x{rows}:padding=4:color=black",
                    "-frames:v", "1", "-q:v", "4", str(out)])
    return out.exists()


def hit_strip(video, hurts, out, n=8, width=480):
    """The first n hits (0.1 s before each), tiled 4 wide, each labelled with its time and source."""
    if not hurts:
        out.unlink(missing_ok=True)
        return False
    frames = []
    tmp = out.with_suffix(".tmp")
    tmp.mkdir(exist_ok=True)
    for i, h in enumerate(hurts[:n]):
        png = tmp / f"{i:02d}.png"
        label = f"{h['t']:.1f}s -{h['damage']} {h['source']}".replace(":", " ").replace("'", "")
        subprocess.run([rf.FFMPEG, "-v", "error", "-y", "-ss", f"{max(0, h['t'] - 0.1):.2f}", "-i", str(video),
                        "-frames:v", "1", "-vf",
                        f"scale={width}:-2,drawtext=text='{label}':x=8:y=8:fontsize=20:fontcolor=white:box=1:boxcolor=black@0.6",
                        str(png)])
        if png.exists():
            frames.append(png)
    if frames:
        cols = min(4, len(frames))
        rows = math.ceil(len(frames) / cols)
        subprocess.run([rf.FFMPEG, "-v", "error", "-y", "-framerate", "1", "-i", str(tmp / "%02d.png"),
                        "-vf", f"tile={cols}x{rows}:padding=4:color=black", "-frames:v", "1", "-q:v", "4", str(out)])
    for f in tmp.iterdir():
        f.unlink()
    tmp.rmdir()
    return out.exists()


def take_order(side):
    """<name>.json, then its re-takes <name>-2.json, <name>-3.json..."""
    m = re.fullmatch(r"(.*)-(\d+)", side.stem)
    return (m.group(1), int(m.group(2))) if m else (side.stem, 1)


def collect(batch_dir, plan, meta):
    """manifest.json: every clip's sidecar + its result row + derived files, grouped as in the plan."""
    manifest = {**meta, "groups": []}
    for g in plan["groups"]:
        vdir = batch_dir / g["dir"]
        clips = []
        for side in sorted(vdir.glob("*.json"), key=take_order) if vdir.exists() else []:
            clip = json.loads(side.read_text())
            video = Path(clip["video"])
            row = {}
            res = Path(clip["results_file"]) if clip.get("results_file") else None
            if res and res.exists():
                lines = [l for l in res.read_text().splitlines() if l.strip()]
                if clip["result_row"] < len(lines):
                    row = json.loads(lines[clip["result_row"]])
            dur, _ = rf.probe_seconds(video) if video.exists() else (None, None)
            sheet = video.with_suffix(".jpg")
            if dur and not sheet.exists():
                contact_sheet(video, dur, sheet)
            hits = video.with_name(video.stem + "_hits.jpg")
            if dur and clip.get("hurts") and not hits.exists():
                hit_strip(video, clip["hurts"], hits)
            clips.append({
                "file": f"{g['dir']}/{video.name}", "name": clip["scenario"], "result": clip["result"],
                "seconds": clip["fight_seconds"], "video_seconds": dur,
                "size_mb": round(video.stat().st_size / 1e6, 1) if video.exists() else None,
                "sheet": f"{g['dir']}/{sheet.name}" if sheet.exists() else None,
                "hits_sheet": f"{g['dir']}/{hits.name}" if hits.exists() else None,
                "hurts": clip.get("hurts", []), "realtime_factor": clip["realtime_factor"],
                "repeated_frames": clip["repeated_frames"], "row": row,
            })
        manifest["groups"].append({**{k: v for k, v in g.items() if k not in ("scenarios", "tasks")}, "clips": clips})
    (batch_dir / "manifest.json").write_text(json.dumps(manifest, ensure_ascii=False, indent=1))
    return manifest


RESULT_ZH = {"victory": "胜", "defeat": "负", "death": "死亡", "timeout": "超时", "success": "完成"}


def write_index(batch_dir, manifest):
    reviews_path = batch_dir / "reviews.json"
    reviews = json.loads(reviews_path.read_text()) if reviews_path.exists() else {}
    clips = [c for g in manifest["groups"] for c in g["clips"]]
    total = sum(c["video_seconds"] or 0 for c in clips)
    size = sum(c["size_mb"] or 0 for c in clips)
    lines = [
        f"# 视频批次 {manifest['batch']}",
        "",
        f"- {len(clips)} 个视频，共 {total / 60:.1f} 分钟，{size / 1000:.2f} GB",
    ]
    for run in manifest["runs"]:
        v = run["code"]
        merged = " + ".join(f"`{m['branch']}` {m['commit']}" for m in v["merged"])
        what = ", ".join(run["groups"]) + (f"（补录 {', '.join(run['picked'])}）" if run.get("picked") else "")
        lines.append(f"- {run['recorded']} 录制 {what}：渲染树 {v['head']}"
                     f"{'（有未提交改动）' if v['dirty'] else ''} = {merged}")
    lines += [
        f"- 世界种子 {manifest['seed']}；{manifest['width']}x{manifest['height']} 60 fps；GUI 客户端实时渲染（视频第 i 帧 = 第 i 个游戏 tick）",
        "- 每个视频旁边：`.jpg` 是 12 帧缩略图（等间隔），`_hits.jpg` 是前几次受击前 0.1 秒的画面，`.json` 是录像元数据",
        "",
    ]
    if reviews.get("_summary"):
        lines += ["## 总评", "", reviews["_summary"], ""]
    for g in manifest["groups"]:
        if not g["clips"]:
            continue
        kind = "boss" if "difficulty" in g else "explore"
        lines += [f"## {g.get('title', g['dir'])}", ""]
        if kind == "boss":
            lines += ["| 视频 | 场景 | 难度 | 结果 | 用时 | 受击 / 伤害 | 点评 |", "|---|---|---|---|---|---|---|"]
        else:
            lines += ["| 视频 | 任务 | 结果 | 用时 | 受击 / 伤害 | 收获 | 点评 |", "|---|---|---|---|---|---|---|"]
        for c in g["clips"]:
            r = c["row"]
            res = RESULT_ZH.get(c["result"], c["result"] or "-")
            hits = f"{r.get('hits', len(c['hurts']))} / {r.get('damage_taken', sum(h['damage'] for h in c['hurts']))}"
            links = f"[mp4]({c['file']})" + (f" · [缩略]({c['sheet']})" if c["sheet"] else "") \
                + (f" · [受击]({c['hits_sheet']})" if c["hits_sheet"] else "")
            note = reviews.get(c["file"], "").replace("|", "\\|").replace("\n", " ")
            if kind == "boss":
                lines.append(f"| {links} | `{c['name']}` | {r.get('difficulty', g.get('difficulty'))} | {res} "
                             f"| {c['seconds']:.0f} s | {hits} | {note} |")
            else:
                gained = r.get("items_gained", {})
                skip = {"DirtBlock", "StoneBlock", "CopperCoin", "SilverCoin", "Gel", "Wood", "SnowBlock", "SandBlock",
                        "MudBlock", "ClayBlock", "AshBlock", "Cobweb", "Torch", "Rope"}
                top = ", ".join(f"{k} {n}" for k, n in sorted(gained.items(), key=lambda kv: -kv[1]) if k not in skip)
                lines.append(f"| {links} | `{c['name']}` | {res} | {c['seconds']:.0f} s | {hits} | {top[:80] or '-'} | {note} |")
        lines.append("")
    (batch_dir / "index.md").write_text("\n".join(lines), encoding="utf-8")
    return batch_dir / "index.md"


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--plan", type=Path, default=PLAN)
    ap.add_argument("--batch", default=time.strftime("%Y-%m-%d"))
    ap.add_argument("--gallery", type=Path, help="gallery root (default: videos/ in the main checkout)")
    ap.add_argument("--only", nargs="*", help="group dirs to record (default: all)")
    ap.add_argument("--pick", nargs="*", help="only these scenarios / tasks (name or <group dir>/name); a re-take is saved as <name>-2")
    ap.add_argument("--attempts", type=int, default=1)
    ap.add_argument("--index", action="store_true", help="only rebuild manifest.json and index.md")
    rf.add_client_args(ap)
    ap.set_defaults(parallel=3)
    a = ap.parse_args()

    plan = json.loads(a.plan.read_text(encoding="utf-8"))
    # The plan's video settings unless given on the command line.
    for k in ("width", "height", "codec", "video_args"):
        if k in plan and getattr(a, k) == ap.get_default(k):
            setattr(a, k, plan[k])
    batch_dir = (a.gallery or default_gallery()) / a.batch
    groups = [g for g in plan["groups"] if not a.only or g["dir"] in a.only]
    if a.pick:
        key = lambda g: "scenarios" if "scenarios" in g else "tasks"
        picked = lambda g, n: n in a.pick or f"{g['dir']}/{n}" in a.pick
        groups = [{**g, key(g): {n: e for n, e in g[key(g)].items() if picked(g, n)}} for g in groups]
        groups = [g for g in groups if g[key(g)]]
    meta_path = batch_dir / "manifest.json"
    meta = json.loads(meta_path.read_text()) if meta_path.exists() else {}
    if not a.index:
        jobs = build_jobs(plan, groups, batch_dir, a.attempts)
        tmod = rt.BUILD / "Mods" / "BossPilot.tmod" if a.no_build else rt.build_mod()
        wld = rt.ensure_world(tmod, a.seed)
        run_dir = rt.RUNS / f"gallery-{a.batch}"
        run_dir.mkdir(parents=True, exist_ok=True)
        batch_dir.mkdir(parents=True, exist_ok=True)
        n = sum(len(j["scenarios"]) if "scenarios" in j else len(j["tasks"]) for j, _, _ in jobs)
        print(f"batch {a.batch}: {n} clips on {len(jobs)} GUI clients, {a.parallel} at once -> {batch_dir}", flush=True)
        # One entry per recording session of this batch (--only re-records some groups with newer code).
        meta = {"batch": a.batch, "seed": a.seed, "width": a.width, "height": a.height, "runs": meta.get("runs", []) + [
            {"recorded": time.strftime("%Y-%m-%d %H:%M"), "code": code_version(), "groups": [g["dir"] for g in groups],
             "picked": a.pick or None, "run_dir": str(run_dir)}]}
        rf.run_clients(run_dir, jobs, tmod, wld, a)
    if not meta:
        sys.exit(f"no manifest in {batch_dir}; record first")
    manifest = collect(batch_dir, plan, {k: v for k, v in meta.items() if k != "groups"})
    print(f"index: {write_index(batch_dir, manifest)}")


if __name__ == "__main__":
    main()
