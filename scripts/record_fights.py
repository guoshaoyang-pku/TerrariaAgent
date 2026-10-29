#!/usr/bin/env python3
"""Record boss fights as real rendered gameplay (mp4) on tModLoader GUI clients.

Each client is one windowed `tModLoader.dll` process (launched under a symlink alias) with its own
save directory, world copy and job file. BossPilot's ClientJob enters the world from the main menu
and runs the job with the same JobRunner as the headless harness; FightRecorder copies the back
buffer after every drawn frame into ffmpeg. Video frame i is fight tick i, so a video is exactly as
long as the logged fight. Each client's window shows for the ~10 s of tModLoader loading (without
taking focus; sound muted) and hides once the world is entered; hidden, unfocused or behind other
windows it still renders every frame at real time.

Outputs: .runs/<run>/videos/<scenario>.mp4 (+ .json sidecar, .ffmpeg.log, frame PNGs),
.runs/<run>/c<k>/out/results.jsonl (same rows as run_trials.py), .runs/<run>/c<k>/client.log.

Usage:
    python3 scripts/record_fights.py --scenario ks_flat_day eol_hallow_night wof_bridge
    python3 scripts/record_fights.py --boss king_slime --parallel 3
    python3 scripts/record_fights.py --scenario wof_bridge --width 1920 --height 1080 --codec videotoolbox
"""

import argparse
import json
import shutil
import subprocess
import sys
import time
from pathlib import Path

import run_trials as rt

FFMPEG = "/opt/homebrew/bin/ffmpeg"
FFPROBE = "/opt/homebrew/bin/ffprobe"
CODECS = {
    "x264": "-c:v libx264 -preset veryfast -crf 20 -pix_fmt yuv420p -movflags +faststart",
    "videotoolbox": "-c:v h264_videotoolbox -b:v 10M -pix_fmt yuv420p -movflags +faststart",
}


def client_dll():
    """tModLoader.dll under a name of our own, so `pkill -f tModLoader.dll` elsewhere leaves recorders alone."""
    alias = rt.RUNS / "_kernel" / "BossPilotClient.dll"
    if not alias.is_symlink():
        alias.parent.mkdir(parents=True, exist_ok=True)
        alias.symlink_to(rt.TML / "tModLoader.dll")
    return alias


def client_config(width, height):
    """config.json for a fresh save dir: no first-launch menus, windowed at a fixed size, muted."""
    return {
        "LastLaunchedVersion": 279,  # Terraria 1.4.4.9; below 219 most settings are ignored
        "LastLaunchedTModLoaderVersion": "2026.8.3.0",
        "SeenFirstLaunchModderWelcomeMessage": True,
        "BetaUpgradeWelcomed144": True,
        "ShowNewUpdatedModsInfo": False,
        "ShowModMenuNotifications": False,
        "Language": "en-US",
        "Fullscreen": False, "WindowMaximized": False, "WindowBorderless": False,
        "DisplayWidth": width, "DisplayHeight": height,
        "VolumeSound": 0.0, "VolumeAmbient": 0.0, "VolumeMusic": 0.0,
        "ThrottleWhenInactive": False,
        "AutoSave": False, "AutoPause": False,
        "FrameSkipMode": 2,  # Subtle: one update per drawn frame, so a slow frame slows the game instead of dropping it
        "GraphicsQuality": 1,  # High; Auto lowers dust/lighting quality whenever the frame rate dips
        "Zoom": 1.0, "UIScale": 1.0,
    }


def launch(k, run_dir, scenarios, attempts, tmod, wld, a):
    d = run_dir / f"c{k}"
    rt.stage_save_dir(d, tmod)
    (d / "Worlds").mkdir(exist_ok=True)
    for ext in (".wld", ".twld"):
        if wld.with_suffix(ext).exists():
            shutil.copy2(wld.with_suffix(ext), d / "Worlds" / ("arena" + ext))
    (d / "config.json").write_text(json.dumps(client_config(a.width, a.height), indent=1))
    job = d / "job.json"
    job.write_text(json.dumps({"scenarios": scenarios, "attempts": attempts}, ensure_ascii=False, indent=1))
    natives = rt.TML / "Libraries" / "Native" / "OSX"
    extra = dict(BOSSPILOT_JOB=job, BOSSPILOT_OUT=d / "out", BOSSPILOT_WORLD=d / "Worlds" / "arena.wld",
                 BOSSPILOT_VIDEO_DIR=run_dir / "videos", BOSSPILOT_WINDOW=a.window,
                 BOSSPILOT_FFMPEG=FFMPEG, BOSSPILOT_VIDEO_ARGS=CODECS[a.codec],
                 DYLD_LIBRARY_PATH=natives, VK_ICD_FILENAMES=natives / "MoltenVK_icd.json")
    if not a.foreground:
        extra["SDL_MAC_BACKGROUND_APP"] = 1  # SDL hint: do not activate (steal focus) on launch
    log = open(d / "client.log", "w")
    # cwd = the tML install: it resolves Libraries/ and tModLoader-Logs/ relative to it, like the servers.
    p = subprocess.Popen([str(rt.DOTNET), str(client_dll()), "-tmlsavedirectory", str(d)],
                         cwd=rt.TML, env=rt.env(**extra),
                         stdin=subprocess.DEVNULL, stdout=log, stderr=subprocess.STDOUT)
    return p, log, d


def probe_seconds(video):
    r = subprocess.run([FFPROBE, "-v", "error", "-show_entries", "format=duration:stream=nb_frames",
                        "-of", "json", str(video)], capture_output=True, text=True)
    if r.returncode != 0:
        return None, None
    info = json.loads(r.stdout)
    frames = info.get("streams", [{}])[0].get("nb_frames")
    return float(info["format"]["duration"]), int(frames) if frames else None


def extract_frames(video, seconds, n):
    """PNG stills at evenly spaced fight times, for a quick visual check."""
    out = []
    for i in range(n):
        t = seconds * (i + 1) / (n + 1)
        png = video.with_name(f"{video.stem}_t{t:05.1f}.png")
        subprocess.run([FFMPEG, "-v", "error", "-y", "-ss", f"{t:.2f}", "-i", str(video), "-frames:v", "1", str(png)])
        if png.exists():
            out.append(png.name)
    return out


def summarise(run_dir, frames_per_video):
    rows = []
    for f in sorted(run_dir.glob("c*/out/results.jsonl")):
        rows += [json.loads(line) for line in f.read_text().splitlines() if line.strip()]
    index = []
    print(f"\n{'video':32} {'result':9} {'fight_s':>8} {'video_s':>8} {'frames':>7} {'rep':>5} {'wall_s':>7} {'rt_x':>5}")
    for side in sorted((run_dir / "videos").glob("*.json")):
        if side.name == "index.json":
            continue
        meta = json.loads(side.read_text())
        video = Path(meta["video"])
        dur, nb = probe_seconds(video) if video.exists() else (None, None)
        meta["probe_seconds"], meta["probe_frames"] = dur, nb
        if dur and frames_per_video:
            meta["stills"] = extract_frames(video, dur, frames_per_video)
        index.append(meta)
        print(f"{video.name:32} {meta['result'] or '-':9} {meta['fight_seconds']:>8.2f} {dur or 0:>8.2f} "
              f"{meta['frames']:>7} {meta['repeated_frames']:>5} {meta['wall_seconds']:>7.1f} {meta['realtime_factor']:>5.2f}")
    (run_dir / "videos" / "index.json").write_text(json.dumps({"videos": index, "results": rows}, ensure_ascii=False, indent=1))
    return index, rows


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--boss", nargs="*", default=[])
    ap.add_argument("--scenario", nargs="*", default=[])
    ap.add_argument("--attempts", type=int, default=1)
    ap.add_argument("--parallel", type=int, default=1, help="GUI clients at once (each opens a window)")
    ap.add_argument("--width", type=int, default=1280)
    ap.add_argument("--height", type=int, default=720)
    ap.add_argument("--window", choices=["normal", "minimized", "hidden"], default="hidden",
                    help="what the window does once the world is entered")
    ap.add_argument("--foreground", action="store_true", help="let the window take focus on launch")
    ap.add_argument("--codec", choices=sorted(CODECS), default="x264")
    ap.add_argument("--stills", type=int, default=3, help="PNG frames to extract per video")
    ap.add_argument("--timeout", type=int, default=1800, help="seconds per client")
    ap.add_argument("--run", default="rec-" + time.strftime("%Y%m%d-%H%M%S"))
    ap.add_argument("--seed", type=int, default=20261028, help="template world seed (same as run_trials.py)")
    ap.add_argument("--no-build", action="store_true")
    a = ap.parse_args()

    scenarios = [s for s in rt.load_scenarios() if s["boss"] in a.boss or s["name"] in a.scenario]
    if not scenarios:
        sys.exit("no scenarios selected (use --boss or --scenario)")
    tmod = rt.BUILD / "Mods" / "BossPilot.tmod" if a.no_build else rt.build_mod()
    wld = rt.ensure_world(tmod, a.seed)
    run_dir = rt.RUNS / a.run
    (run_dir / "videos").mkdir(parents=True, exist_ok=True)

    n = min(a.parallel, len(scenarios))
    chunks = [scenarios[k::n] for k in range(n)]
    print(f"run {run_dir.name}: {len(scenarios)} scenarios x {a.attempts} attempts on {n} GUI clients "
          f"({a.width}x{a.height}, window {a.window})", flush=True)
    t0 = time.time()
    clients = []
    first = len(list(run_dir.glob("c*")))  # a repeated --run adds clients (e.g. a second window size)
    for k, chunk in enumerate(chunks):
        clients.append(launch(first + k, run_dir, chunk, a.attempts, tmod, wld, a))
        time.sleep(5)  # stagger: tML picks its log file name at startup
    deadline = time.time() + a.timeout
    while any(p.poll() is None for p, _, _ in clients):
        for p, _, d in clients:
            text = (d / "client.log").read_text(errors="replace")
            if p.poll() is None and "An error occurred while loading BossPilot" in text:
                p.kill()
                print(f"{d.name}: BossPilot failed to load, see {d / 'client.log'}")
            # The mod quits the game after the job; give the exit (settings save) a grace period.
            done = d / "out" / "client_done"
            if p.poll() is None and done.exists() and time.time() - done.stat().st_mtime > 30:
                p.kill()
        if time.time() > deadline:
            for p, _, d in clients:
                if p.poll() is None:
                    p.kill()
                    print(f"timeout: killed {d.name}")
            break
        time.sleep(2)
    for p, log, d in clients:
        p.wait()
        log.close()
        print(f"{d.name}: exit {p.returncode}, {time.time() - t0:.0f}s since launch"
              f"{'' if (d / 'out' / 'client_done').exists() else ' (job did not finish)'}")
    summarise(run_dir, a.stills)
    print(f"\nvideos: {run_dir / 'videos'}")


if __name__ == "__main__":
    main()
