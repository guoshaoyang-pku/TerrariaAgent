#!/usr/bin/env python3
"""Film a campaign route in the real game picture, segment-parallel, on GUI clients of this Mac.

The tModLoader client needs a logged-in Steam (its ownership check), so this runs where Steam runs; the
checkpoints come from a headless run on the nodes. A run's step checkpoints cut the route into clips. Each clip
starts one hidden client from its checkpoint and films until the next clip's step begins (ClientJob,
BOSSPILOT_VIDEO_STOP_AT) or its budget of game time runs out. A death with reloads on ends the client like a
headless server: the clip goes on from reload_request.json in a new client, as a new part. The parts are joined in
route order with a title card each.

Every clip is a RERUN from its checkpoint, not a piece of one continuous run: the game's random numbers differ, so
a clip can end differently from the headless run, and the next clip still starts from the headless run's state.

  python3 scripts/film_route.py film --src .runs/film_src/vid_legal_s55 --seed 55 --out .runs/film/s55 --parallel 8
  python3 scripts/film_route.py film ... --from x_hellevator --to w_guide_home     # clips starting in that range
  python3 scripts/film_route.py film ... --only hl_down --limit 60                  # one clip, 60 game s
  python3 scripts/film_route.py film ... --hell                                     # trip 1 and trip 2 only
  python3 scripts/film_route.py join --out .runs/film/s55 --name 55 --to-dir videos/2026-11-04/full --note "..."
  python3 scripts/film_route.py index --dir videos/2026-11-04/full
A clip with a clip.json is done and is not filmed again. Unfilmed neighbouring steps share a client up to --merge game
seconds. Clients run with scripts/quiet_client.m injected, so they never take the focus on this Mac.
"""
import argparse
import json
import shutil
import subprocess
import sys
import threading
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import run_campaign as rc  # noqa: E402
import run_trials as rt  # noqa: E402

FFMPEG = "/opt/homebrew/bin/ffmpeg"
FFPROBE = "/opt/homebrew/bin/ffprobe"
FONT = "/System/Library/Fonts/Supplemental/Arial.ttf"
W, H, STRIDE = 1280, 720, 2
FPS = 60 // STRIDE
ENCODER = "-c:v h264_videotoolbox -b:v 4M -pix_fmt yuv420p -movflags +faststart"
MERGE_S = 5    # a step shorter than this rides in the clip before it
MIN_BUDGET_S, MAX_BUDGET_S, LAST_BUDGET_S = 240, 1800, 900
MAX_PARTS = 12
RUN_LIMIT_S, RUN_PARTS = 4 * 3600, 80  # a whole filmed run
STUCK_S = 120  # a client whose video has not grown for this long is killed
# Trip 1 (the runway) and trip 2 (the Guide and the Wall).
HELL = {"x_hellevator", "w_site", "hl_down", "hl_dig", "hl_row", "hl_house", "hl_guide", "hl_home",
        "w_down", "w_fill", "w_hell", "w_guide_home", "w_row", "w_guide", "w_voodoo", "w_doll", "w_fight", "w_loot"}


def client_dll():
    """tModLoader.dll under a name of our own, so `pkill -f tModLoader.dll` elsewhere leaves filming alone."""
    alias = rt.RUNS / "_kernel" / "BossPilotClient.dll"
    if not alias.is_symlink():
        alias.parent.mkdir(parents=True, exist_ok=True)
        alias.symlink_to(rt.TML / "tModLoader.dll")
    return alias


def quiet_dylib():
    """scripts/quiet_client.m built for this Mac: the client never takes the focus (SDL shows and raises the window)."""
    src, lib = Path(__file__).with_name("quiet_client.m"), rt.RUNS / "_kernel" / "quiet_client.dylib"
    if not lib.exists() or lib.stat().st_mtime < src.stat().st_mtime:
        lib.parent.mkdir(parents=True, exist_ok=True)
        subprocess.run(["clang", "-dynamiclib", "-fobjc-arc", "-framework", "AppKit", "-o", str(lib), str(src)], check=True)
    return lib


def client_config():
    """config.json for a fresh save dir: no first-launch menus, windowed at a fixed size, muted."""
    return {
        "LastLaunchedVersion": 279,  # Terraria 1.4.4.9; below 219 most settings are ignored
        "LastLaunchedTModLoaderVersion": "2026.8.3.0",
        "SeenFirstLaunchModderWelcomeMessage": True, "BetaUpgradeWelcomed144": True,
        "ShowNewUpdatedModsInfo": False, "ShowModMenuNotifications": False,
        "Language": "en-US", "Fullscreen": False, "WindowMaximized": False, "WindowBorderless": False,
        "DisplayWidth": W, "DisplayHeight": H,
        "VolumeSound": 0.0, "VolumeAmbient": 0.0, "VolumeMusic": 0.0,
        "ThrottleWhenInactive": False, "AutoSave": False, "AutoPause": False,
        "FrameSkipMode": 2, "GraphicsQuality": 1, "Zoom": 1.0, "UIScale": 1.0,
    }


def plan_clips(src):
    """Clips of a run: its step checkpoints in game-time order (not the rolling ones), short steps merged."""
    cps = []
    for f in (Path(src) / "out" / "checkpoints").glob("*/resume_state.json"):
        if f.parent.name.endswith("r"):
            continue
        s = json.loads(f.read_text())
        if s.get("SegmentName"):
            cps.append({"cp": str(f.parent.resolve()), "step": s["SegmentName"], "ticks": s["Ticks"], "deaths": len(s.get("Deaths") or [])})
    cps.sort(key=lambda c: c["ticks"])
    end = json.loads((Path(src) / "out" / "campaign.json").read_text())["game_seconds"] * 60
    clips = []
    for i, c in enumerate(cps):
        nxt = cps[i + 1]["ticks"] if i + 1 < len(cps) else end
        if clips and clips[-1]["end"] - clips[-1]["ticks"] < MERGE_S * 60:
            clips[-1]["end"] = nxt  # the short one before it grows to cover this step
            clips[-1]["steps"].append(c["step"])
            continue
        clips.append({**c, "end": nxt, "steps": [c["step"]]})
    for i, c in enumerate(clips):
        c["n"] = i
        c["stop_at"] = clips[i + 1]["step"] if i + 1 < len(clips) else None
    return clips


def merge_clips(clips, a):
    """Unfilmed neighbours into one clip of about --merge game seconds: one client launch films them all."""
    out = []
    for c in clips:
        done = (Path(a.out) / f"c{c['n']:03d}_{c['step']}" / "clip.json").exists()
        last = out[-1] if out else None
        if not done and last and not last["done"] and last["last_n"] + 1 == c["n"] and (last["end"] - last["ticks"]) / 60 < a.merge:
            last.update(end=c["end"], stop_at=c["stop_at"], steps=last["steps"] + c["steps"], last_n=c["n"])
        else:
            out.append({**c, "done": done, "last_n": c["n"]})
    return out


def launcher(a, clip, budget_ticks):
    def launch(d, jf, log):
        (d / "config.json").write_text(json.dumps(client_config(), indent=1))
        (d / "video").mkdir(exist_ok=True)
        natives = rt.TML / "Libraries" / "Native" / "OSX"
        extra = dict(BOSSPILOT_JOB=jf, BOSSPILOT_OUT=d / "out", BOSSPILOT_WORLD=d / "Worlds" / "world.wld",
                     BOSSPILOT_VIDEO_DIR=d / "video", BOSSPILOT_WINDOW="hidden", BOSSPILOT_FFMPEG=FFMPEG,
                     BOSSPILOT_VIDEO_ARGS=ENCODER, BOSSPILOT_VIDEO_STRIDE=STRIDE, BOSSPILOT_VIDEO_LIGHT=a.light,
                     BOSSPILOT_VIDEO_TAG=f"seed {a.seed}, rerun", BOSSPILOT_VIDEO_MAX_TICKS=budget_ticks,
                     BOSSPILOT_VIDEO_STOP_AT=clip["stop_at"] or "", SDL_MAC_BACKGROUND_APP=1,
                     DYLD_INSERT_LIBRARIES=quiet_dylib(), BOSSPILOT_QUIET_LOG=d / "quiet.log",
                     DYLD_LIBRARY_PATH=natives, VK_ICD_FILENAMES=natives / "MoltenVK_icd.json")
        if a.debug_reloads:
            extra["BOSSPILOT_DEBUG_RELOADS"] = a.debug_reloads
        if a.cmd == "run":
            extra["BOSSPILOT_VIDEO_MARKS"] = 1
        # cwd = the tML install: it resolves Libraries/ and tModLoader-Logs/ relative to it, like the servers.
        return subprocess.Popen([str(rt.DOTNET), str(client_dll()), "-tmlsavedirectory", str(d)], cwd=rt.TML, env=rt.env(**extra),
                                stdin=subprocess.DEVNULL, stdout=log, stderr=subprocess.STDOUT)
    return launch


def wait_client(p, d, deadline):
    """Waits for the client: the mod quits the game after the job; a hung exit or a stuck client is killed.
    A client whose video stopped growing is stuck too (seed 47: frozen for good on "Setting hard mode" after the Wall)."""
    done = d / "out" / "client_done"
    while p.poll() is None:
        videos = [v.stat().st_mtime for v in (d / "video").glob("*.mp4")]
        stuck = videos and time.time() - max(videos) > STUCK_S
        if time.time() > deadline or stuck or done.exists() and time.time() - done.stat().st_mtime > 10:
            p.kill()
        time.sleep(1)


def film_clip(a, job, clip, tmod, stagger):
    run_dir = Path(a.out) / f"c{clip['n']:03d}_{clip['step']}"
    if (run_dir / "clip.json").exists():
        return
    shutil.rmtree(run_dir, ignore_errors=True)
    run_dir.mkdir(parents=True)
    span = (clip["end"] - clip["ticks"]) / 60
    budget = a.limit or min(MAX_BUDGET_S, max(LAST_BUDGET_S if clip["stop_at"] is None else MIN_BUDGET_S, span * 2))
    left = int(budget * 60)
    t0 = time.time()
    d = run_dir / "w0"
    parts, cp, patch, retry, result, reload_log, crashes = [], clip["cp"], None, 0, None, [], 0
    with stagger:  # tML picks its log file name at startup
        time.sleep(3)
    for part in range(a.max_parts):
        for f in ("client_done", "campaign.json", "reload_request.json"):
            (d / "out" / f).unlink(missing_ok=True)
        made = len(list((d / "video").glob("*.mp4")))
        p, log, d = rc.stage(run_dir, job, tmod, None, cp, retry, at=clip["step"] if retry == 0 else None, patch=patch,
                             launch=launcher(a, clip, left))
        wait_client(p, d, time.time() + a.timeout)
        log.close()
        f = d / "out" / "campaign.json"
        c = json.loads(f.read_text()) if f.exists() else None
        result = c["result"].replace("crash: film: ", "") if c else f"client exit {p.returncode}"
        if not c and len(list((d / "video").glob("*.mp4"))) == made and crashes < 3:
            crashes += 1  # the runtime fell over before the first frame (seen once: SIGBUS in a dispatch stub)
            retry = 2000 + part
            continue
        req = d / "out" / "reload_request.json"
        sides = sorted((d / "video").glob("*.json"), key=lambda s: s.stat().st_mtime)
        left -= json.loads(sides[-1].read_text())["fight_ticks"] if sides else 0
        if not (c and result == "reload" and req.exists()) or left <= 0:
            break
        r = json.loads(req.read_text())
        reload_log = r["reloads"]
        retry = 1000 + part
        cp = r["checkpoint"]
        patch = {"Ticks": r["ticks"], "Reloads": r["reloads"], "ReloadFrom": r["checkpoint"], **({"SegmentName": r["segment"]} if r.get("segment") else {})}
    for s in sorted((d / "video").glob("*.json"), key=lambda s: s.stat().st_mtime):
        m = json.loads(s.read_text())
        parts.append({"video": str(Path(m["video"]).resolve()), "seconds": m["fight_seconds"], "frames": m["frames"], "wall": m["wall_seconds"]})
    time.sleep(3)  # a killed client leaves its ffmpeg to finish the file
    for v in sorted((d / "video").glob("*.mp4"), key=lambda v: v.stat().st_mtime):
        if not v.with_suffix(".json").exists():
            seconds = float(subprocess.check_output([FFPROBE, "-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", v], text=True))
            parts.append({"video": str(v.resolve()), "seconds": seconds, "frames": round(seconds * 30), "wall": 0})
    c = c or {}
    rel = (c.get("reloads") or {}).get("log") or []
    (run_dir / "clip.json").write_text(json.dumps({
        **clip, "budget_s": budget, "result": result, "parts": parts, "wall_s": round(time.time() - t0, 1), "reload_log": reload_log,
        "game_s": round(sum(q["seconds"] for q in parts), 1),
        "deaths": (c.get("death_log") or [])[clip["deaths"]:],
        "reloads": [{"segment": x.get("Segment"), "cause": x.get("Cause") or "unknown"} for x in rel[len(json.loads((Path(clip["cp"]) / "resume_state.json").read_text()).get("Reloads") or []):]],
    }, indent=1))
    print(f"{run_dir.name}: {result}, {len(parts)} parts, {sum(q['seconds'] for q in parts):.0f} game s in {time.time() - t0:.0f} s", flush=True)
    for junk in run_dir.glob("w0/out/checkpoints"):
        shutil.rmtree(junk, ignore_errors=True)


def film_run(a):
    """--attempts fresh runs of the route from the run's start checkpoint, each one client chain from start to finish.
    A run that does not kill the Wall loses its videos. Reruns are not replays: this is a new run, never the source run."""
    src = Path(a.src)
    job = {k: v for k, v in json.loads((src / "job.json").read_text()).items() if k != "resume"}
    start = src / "out" / "checkpoints" / a.cp
    tmod = rt.BUILD / "Mods" / "BossPilot.tmod"
    stagger = threading.Lock()
    a.limit, a.max_parts = a.limit or RUN_LIMIT_S, RUN_PARTS

    def attempt(i):
        out = Path(a.out) / f"film_s{a.seed}_{i}"
        one = argparse.Namespace(**{**vars(a), "out": str(out)})
        clip = {"cp": str(start.resolve()), "step": json.loads((start / "resume_state.json").read_text())["SegmentName"], "ticks": 0, "deaths": 0, "end": 0, "steps": ["o_wood"], "n": 0, "stop_at": None}
        film_clip(one, job, clip, tmod, stagger)
        d = next(out.glob("c000_*"))
        won = any("campaign_wall_of_flesh: victory" in f.read_text(errors="replace") for f in (d / "w0").glob("server*.log"))
        c = json.loads((d / "clip.json").read_text())
        c["wall_dead"] = won
        (d / "clip.json").write_text(json.dumps(c, indent=1))
        print(f"{out.name}: {'WALL DEAD' if won else 'lost'}, {c['result']}, {len(c['parts'])} parts, {c['wall_s']:.0f} s", flush=True)
        if not won and a.cp == "00":
            for v in (d / "w0" / "video").glob("*.mp4"):
                v.unlink()

    threads = [threading.Thread(target=attempt, args=(i,)) for i in range(a.first, a.first + a.attempts)]
    for t in threads:
        t.start()
    for t in threads:
        t.join()


def frames_of(part):
    """[(run clock ticks, step, step type)] per frame of a part, from its .marks file."""
    rows = [l.split("\t") for l in Path(part["video"]).with_suffix(".marks").read_text().splitlines()]
    return [(int(r[0]), r[1], r[2]) for r in rows if len(r) == 3]


def ass_time(s):
    return f"{int(s // 3600)}:{int(s // 60 % 60):02d}:{s % 60:05.2f}"


ASS_HEAD = f"""[Script Info]
ScriptType: v4.00+
PlayResX: {W}
PlayResY: {H}

[V4+ Styles]
Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding
Style: Cap,Arial,24,&H00FFFFFF,&H00FFFFFF,&H00000000,&H00000000,0,0,0,0,100,100,0,0,1,2,0,1,12,12,8,1
Style: Ban,Arial,30,&H006060FF,&H00FFFFFF,&H00000000,&H00000000,1,0,0,0,100,100,0,0,1,2,0,8,12,12,110,1

[Events]
Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
"""


def cut_version(c, name, legal, label, to, tmp):
    """One version of a filmed run: the parts in order, captioned afterwards; legal drops what the reloads took back.
    The run clock never rewinds, so a reload's lost time is one interval of it: (checkpoint, death + load]."""
    cuts = [(r["CheckpointTicks"], r["DeathTicks"] + 600, r) for r in c["reload_log"] if not r.get("Fallback")][1 - len(c["parts"]):] if len(c["parts"]) > 1 else []
    lst, ass, t = [], [ASS_HEAD], 0.0
    spans, n_reload = {}, 0
    for i, part in enumerate(c["parts"]):
        marks = frames_of(part)
        scale = part["frames"] / max(1, len(marks))  # the first and last frames can miss a mark
        cut = cuts[i] if i < len(cuts) else None
        keep = next((k for k, m in enumerate(marks) if m[0] > cut[0]), len(marks)) if legal and cut else len(marks)
        if i and not legal:
            r = cuts[i - 1][2]
            ass.append(f"Dialogue: 1,{ass_time(t)},{ass_time(t + 4)},Ban,,0,0,0,,RELOAD {i}: death in {r['Segment']} ({r['Cause'] or 'unknown'}), {r['Lost'] / 60:.0f} s lost\n")
        done = [x for x in cuts[:i]]
        lost = sum(x[2]["Lost"] for x in done)
        for k in range(0, keep, FPS):
            tick, step, kind = marks[k]
            clock_s = (tick - lost if legal else tick) / 60
            at = t + k * scale / FPS
            speed = "  time-lapse" if kind == "wait" else ""
            text = (f"{label}  {step}  legal clock {clock(clock_s)}{speed}" if legal else f"{label}  {step}  run clock {clock(clock_s)}  reloads {i}{speed}")
            ass.append(f"Dialogue: 0,{ass_time(at)},{ass_time(at + FPS * scale / FPS)},Cap,,0,0,0,,{text}\n")
            spans.setdefault(step, [at, at])[1] = at + 1
        if keep:
            lst.append(f"file '{part['video']}'\n" + (f"outpoint {keep * scale / FPS:.3f}\n" if keep < len(marks) else ""))
            t += (keep * scale if keep < len(marks) else part["frames"]) / FPS
    title = tmp / f"{name}_title.mp4"
    card(title, [label, "debug: every death and reload" if not legal else "legal cut: reloaded-away time removed"])
    (tmp / f"{name}.ass").write_text("".join(ass))
    (tmp / f"{name}.txt").write_text("".join(lst))
    body = tmp / f"{name}_body.mp4"
    subprocess.run([FFMPEG, "-v", "error", "-y", "-f", "concat", "-safe", "0", "-i", str(tmp / f"{name}.txt"), "-vf", f"subtitles={tmp / (name + '.ass')}",
                    "-r", str(FPS), *ENCODER.split(), str(body)], check=True)
    seq = tmp / f"{name}_seq.txt"
    seq.write_text(f"file '{title}'\nfile '{body}'\n")
    subprocess.run([FFMPEG, "-v", "error", "-y", "-f", "concat", "-safe", "0", "-i", str(seq), "-c", "copy", "-movflags", "+faststart", str(to / f"{name}.mp4")], check=True)
    body.unlink()
    return {"seconds": probe(to / f"{name}.mp4"), "steps": {k: [v[0] + 1.5, v[1] + 1.5] for k, v in spans.items()}}


def cut(a):
    """debug_<name>.mp4 and legal_<name>.mp4 from a filmed run, plus Skeletron and Wall clips of the legal cut."""
    d = next(Path(a.run).glob("c000_*"))
    c = json.loads((d / "clip.json").read_text())
    to = Path(a.to_dir)
    to.mkdir(parents=True, exist_ok=True)
    tmp = (d / "_cut").resolve()
    tmp.mkdir(exist_ok=True)
    meta = {"name": a.name, "note": a.note, "result": c["result"], "wall_dead": c.get("wall_dead"), "reloads": c["reload_log"], "render_s": c["wall_s"], "parts": len(c["parts"])}
    meta["debug"] = cut_version(c, f"debug_{a.name}", False, a.label, to, tmp)
    meta["legal"] = cut_version(c, f"legal_{a.name}", True, a.label, to, tmp)
    last = frames_of(c["parts"][-1])[-1][0]
    meta["run_clock_s"] = last / 60
    meta["legal_clock_s"] = (last - sum(r["Lost"] for r in c["reload_log"] if not r.get("Fallback"))) / 60
    for step, tag in (("k_fight", "skeletron"), ("w_fight", "wall")):
        span = meta["legal"]["steps"].get(step)
        if span:
            subprocess.run([FFMPEG, "-v", "error", "-y", "-ss", str(max(0, span[0] - 3)), "-to", str(span[1] + 2), "-i", str(to / f"legal_{a.name}.mp4"), *ENCODER.split(), str(to / f"{tag}_{a.name}.mp4")], check=True)
    (to / f"{a.name}.json").write_text(json.dumps(meta, indent=1))
    print(f"{a.name}: debug {clock(meta['debug']['seconds'])}, legal {clock(meta['legal']['seconds'])}, run clock {clock(meta['run_clock_s'])}, legal clock {clock(meta['legal_clock_s'])}")


def film(a):
    a.max_parts = MAX_PARTS
    clips = plan_clips(a.src)
    names = [c["step"] for c in clips]
    if a.only:
        clips = [c for c in clips if c["step"] in a.only]
    elif a.hell:
        clips = [c for c in clips if HELL & set(c["steps"])]
    else:
        lo = names.index(a.from_step) if a.from_step else 0
        hi = names.index(a.to_step) + 1 if a.to_step else len(names)
        clips = clips[lo:hi]
    clips = merge_clips(clips, a)
    job = rc.load_route(Path(a.route))
    job["kind"] = "campaign"
    tmod = rt.BUILD / "Mods" / "BossPilot.tmod"
    Path(a.out).mkdir(parents=True, exist_ok=True)
    todo = sorted(clips, key=lambda c: c["ticks"] - c["end"])  # longest first
    print(f"{len(todo)} clips: {' '.join(c['step'] for c in clips)}", flush=True)
    lock, stagger = threading.Lock(), threading.Lock()

    def worker():
        while True:
            with lock:
                if not todo:
                    return
                clip = todo.pop(0)
            try:
                film_clip(a, job, clip, tmod, stagger)
            except Exception as e:
                print(f"{clip['step']}: {type(e).__name__}: {e}", flush=True)

    t0 = time.time()
    threads = [threading.Thread(target=worker) for _ in range(a.parallel)]
    for t in threads:
        t.start()
    for t in threads:
        t.join()
    print(f"filmed in {time.time() - t0:.0f} s", flush=True)


def probe(video):
    r = subprocess.run([FFPROBE, "-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", str(video)], capture_output=True, text=True)
    return float(r.stdout.strip() or 0)


def card(path, lines):
    esc = [s.replace("\\", "").replace(":", "\\:").replace("'", "") for s in lines]
    vf = ",".join(f"drawtext=fontfile={FONT}:text='{t}':fontcolor=white:fontsize={44 if i == 0 else 26}:x=(w-text_w)/2:y={280 + 62 * i}" for i, t in enumerate(esc))
    subprocess.run([FFMPEG, "-v", "error", "-y", "-f", "lavfi", "-i", f"color=c=0x15171c:s={W}x{H}:r={FPS}:d=1.5", "-vf", vf, *ENCODER.split(), str(path)], check=True)


def clock(s):
    s = int(s)
    return f"{s // 3600}:{s // 60 % 60:02d}:{s % 60:02d}"


def join(a):
    """Title card + parts of every finished clip, in route order, into <to-dir>/<name>.mp4 and <name>.json."""
    clips = sorted((json.loads(f.read_text()) for f in Path(a.out).glob("c*/clip.json")), key=lambda c: c["n"])
    if a.hell:
        clips = [c for c in clips if HELL & set(c["steps"])]
    clips = [c for c in clips if c["parts"]]
    tmp = Path(a.out) / "_cards"
    tmp.mkdir(exist_ok=True)
    seq, t = [], 0.0
    for c in clips:
        c["video_start"] = t
        for i, part in enumerate(c["parts"]):
            cd = tmp / f"{c['n']:03d}_{i}.mp4"
            title = " + ".join(c["steps"][:4]) + (" ..." if len(c["steps"]) > 4 else "")
            sub = f"route {clock(c['ticks'] / 60)} in the headless run, rerun from its checkpoint" if i == 0 else f"after reload {i} ({(c['reloads'][i - 1]['cause'] if i - 1 < len(c['reloads']) else '')})"
            card(cd, [title, sub])
            seq += [cd, Path(part["video"])]
            t += probe(cd) + probe(part["video"])
    lst = tmp / f"{a.name}.txt"
    lst.write_text("".join(f"file '{p.resolve()}'\n" for p in seq))
    to = Path(a.to_dir)
    to.mkdir(parents=True, exist_ok=True)
    subprocess.run([FFMPEG, "-v", "error", "-y", "-f", "concat", "-safe", "0", "-i", str(lst), "-c", "copy", "-movflags", "+faststart", str(to / f"{a.name}.mp4")], check=True)
    (to / f"{a.name}.json").write_text(json.dumps({"note": a.note, "seconds": probe(to / f"{a.name}.mp4"), "clips": clips}, indent=1))
    print(f"{to / (a.name + '.mp4')}: {len(clips)} clips, {clock(probe(to / (a.name + '.mp4')))}")


def index(a):
    """index.md beside the videos, from the <name>.json files join wrote."""
    d = Path(a.dir)
    out = ["# Campaign route in the real game picture", "",
           "Every clip is a **rerun from a checkpoint of the headless run, not one continuous run**. The rerun's random numbers",
           "differ, so a clip can end differently from the headless run, and the next clip still starts from the headless run's",
           "state: what happens in one clip does not carry into the next. Reloads inside a clip do carry on, as the next part",
           "(with its own title card). Waits run as a time-lapse (marked in the caption). 1280x720, 30 fps, h264; a light floor",
           "keeps dark caves visible (drawing only). The caption shows the step and the route clock.", ""]
    for f in sorted(d.glob("*.json"), key=lambda f: int(f.stem) if f.stem.isdigit() else 0):
        v = json.loads(f.read_text())
        wall = sum(c["wall_s"] for c in v["clips"])
        out += [f"## {f.stem}.mp4 ({clock(v['seconds'])})", "", v["note"], "",
                f"Render time: {clock(wall)} of client time over {len(v['clips'])} clips, run in parallel.", "",
                "| video | step(s) | route time | rerun result | game s | render s | reloads and deaths in the rerun |",
                "|---|---|---|---|---|---|---|"]
        for c in v["clips"]:
            events = [f"reload: {r['cause']} ({r['segment']})" for r in c["reloads"]]
            events += [f"death: {x.get('cause') or 'unknown'} ({x.get('segment')})" for x in c["deaths"]]
            steps = ", ".join(c["steps"])
            out.append(f"| {clock(c['video_start'])} | {steps} | {clock(c['ticks'] / 60)} | {c['result']} | {c['game_s']:.0f} | {c['wall_s']:.0f} | {'; '.join(events) or '-'} |")
        out.append("")
    (d / "index.md").write_text("\n".join(out))
    print(d / "index.md")


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = ap.add_subparsers(dest="cmd", required=True)
    f = sub.add_parser("film")
    f.add_argument("--src", required=True, help="pulled run: <src>/out/{checkpoints,campaign.json}")
    f.add_argument("--seed", type=int, required=True)
    f.add_argument("--route", default=str(Path(__file__).resolve().parent / "campaign_wr.json"))
    f.add_argument("--parallel", type=int, default=4)
    f.add_argument("--light", type=float, default=0.3, help="video only: minimum tile light")
    f.add_argument("--debug-reloads", type=int, help="the source run's BOSSPILOT_DEBUG_RELOADS")
    f.add_argument("--limit", type=int, help="game seconds per clip (else from the headless run's step times)")
    f.add_argument("--timeout", type=int, default=3600, help="wall seconds per client")
    f.add_argument("--merge", type=int, default=600, help="game seconds of neighbouring steps per client launch")
    f.add_argument("--only", nargs="*")
    f.add_argument("--hell", action="store_true", help="only the clips of the two hell trips")
    j = sub.add_parser("join")
    j.add_argument("--name", required=True)
    j.add_argument("--to-dir", required=True)
    j.add_argument("--note", default="")
    j.add_argument("--hell", action="store_true")
    for p in (f, j):
        p.add_argument("--out", required=True)
    f.add_argument("--from", dest="from_step")
    f.add_argument("--to", dest="to_step")
    r = sub.add_parser("run", help="fresh filmed runs of a route from start to finish")
    r.add_argument("--src", required=True, help="run holding job.json and out/checkpoints/00")
    r.add_argument("--seed", type=int, required=True)
    r.add_argument("--out", required=True)
    r.add_argument("--attempts", type=int, default=4)
    r.add_argument("--first", type=int, default=1, help="number of the first attempt")
    r.add_argument("--cp", default="00", help="start checkpoint (00 = the fresh character; others for a test)")
    r.add_argument("--limit", type=int, help="game seconds (test)")
    r.add_argument("--light", type=float, default=0.3)
    r.add_argument("--timeout", type=int, default=7200)
    r.add_argument("--debug-reloads", type=int)
    q = sub.add_parser("cut", help="debug_<name>.mp4 and legal_<name>.mp4 from a filmed run")
    q.add_argument("--run", required=True)
    q.add_argument("--name", required=True)
    q.add_argument("--label", required=True, help="caption: what this run is")
    q.add_argument("--note", default="")
    q.add_argument("--to-dir", required=True)
    x = sub.add_parser("index")
    x.add_argument("--dir", required=True)
    a = ap.parse_args()
    if a.cmd == "index":
        return index(a)
    if a.cmd == "cut":
        return cut(a)
    a.out = str(Path(a.out).resolve())  # clients run in the tML folder
    {"film": film, "run": film_run, "join": join}[a.cmd](a)


if __name__ == "__main__":
    main()
