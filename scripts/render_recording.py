#!/usr/bin/env python3
"""Render a BossPilot state recording (.bprec, Common/Recording/StateRecorder.cs) into a small video.

The recording holds the tile map, the pilot and everything near it, so a run recorded headless can
be rendered at any time, at any speed, without the game. The picture is the minimap's view: the
game's own map colors per tile and wall (from the recording's header), the pilot, NPCs and
projectiles as shapes (bosses outlined, hostile shots red, the pilot's own white) and a status line
(game clock, life, the current mark).

Quiet stretches play fast: frames are shown at --fight-speed while a boss is on screen or the pilot
took damage in the last few seconds, at --travel-speed otherwise (default 1x and 16x), so a long
campaign compresses to the parts worth watching.

  python3 scripts/render_recording.py REC.bprec -o out.mp4 [--width 1280 --height 720 --tile 4]
  python3 scripts/render_recording.py REC.bprec --marks        # list the marks and stop
  python3 scripts/render_recording.py REC.bprec --from-mark "attempt tw_flat_night 0" --to-mark "result tw_flat_night"

Needs numpy, Pillow and ffmpeg (libx265; --codec h264 for players without HEVC).
"""
import argparse
import gzip
import json
import struct
import subprocess
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFont

FPS = 30
FONT = ImageFont.load_default(size=18)


def read_records(path):
    with gzip.open(path, "rb") as f:
        while True:
            head = f.read(5)
            if len(head) < 5:
                return
            kind, n = struct.unpack("<Bi", head)
            payload = f.read(n)
            if len(payload) < n:
                return
            yield kind, payload


CELL = np.dtype([("tile", "<u2"), ("wall", "<u2"), ("liq", "u1")])
DIFF = np.dtype([("x", "<u2"), ("y", "<u2"), ("tile", "<u2"), ("wall", "<u2"), ("liq", "u1")])
NPC = np.dtype([("type", "<u2"), ("dx", "<i2"), ("dy", "<i2"), ("hw", "u1"), ("hh", "u1"), ("life", "u1"), ("rot", "u1"), ("flags", "u1")])
PROJ = np.dtype([("type", "<u2"), ("dx", "<i2"), ("dy", "<i2"), ("hw", "u1"), ("hh", "u1"), ("rot", "u1"), ("flags", "u1")])
PLAYER = struct.Struct("<IffhhbHBBHHhB")

LIQUID = {0: (40, 90, 220), 1: (230, 90, 20), 2: (230, 180, 40), 3: (200, 120, 230)}
SKY_DAY, SKY_NIGHT, UNDERGROUND = (120, 170, 230), (16, 22, 48), (52, 40, 32)


def parse_frame(p):
    (tick, x, y, vx, vy, d, item, anim, rot, life, lifemax, mount, flags) = PLAYER.unpack_from(p, 0)
    off = PLAYER.size
    (n,) = struct.unpack_from("<H", p, off)
    off += 2
    npcs = np.frombuffer(p, NPC, n, off)
    off += n * NPC.itemsize
    (m,) = struct.unpack_from("<H", p, off)
    off += 2
    projs = np.frombuffer(p, PROJ, m, off)
    return dict(tick=tick, x=x, y=y, life=life, lifemax=lifemax, mount=mount, dead=flags & 1, item=item, anim=anim), npcs, projs


class World:
    def __init__(self, head):
        self.w, self.h = head["width"], head["height"]
        self.tile = np.zeros((self.h, self.w), np.uint16)
        self.wall = np.zeros((self.h, self.w), np.uint16)
        self.liq = np.zeros((self.h, self.w), np.uint8)
        tiles = np.array(head["tiles"], np.uint8)
        walls = np.array(head["walls"], np.uint8)
        # Index 0 = no tile; tile codes are type + 1 (bit 15: actuated, drawn like an empty cell).
        self.tile_rgb = np.vstack([np.zeros((1, 3), np.uint8), tiles])
        self.wall_rgb = walls
        self.surface = head.get("surface", self.h // 4)

    def put_rows(self, p):
        x0, y0, w, h = struct.unpack_from("<iiii", p, 0)
        cells = np.frombuffer(p, CELL, w * h, 16).reshape(h, w)
        self.tile[y0:y0 + h, x0:x0 + w] = cells["tile"]
        self.wall[y0:y0 + h, x0:x0 + w] = cells["wall"]
        self.liq[y0:y0 + h, x0:x0 + w] = cells["liq"]

    def put_diff(self, p):
        (_, n) = struct.unpack_from("<Ii", p, 0)
        d = np.frombuffer(p, DIFF, n, 8)
        self.tile[d["y"], d["x"]] = d["tile"]
        self.wall[d["y"], d["x"]] = d["wall"]
        self.liq[d["y"], d["x"]] = d["liq"]

    def view(self, tx0, ty0, tw, th, day):
        """RGB tiles for the window [tx0, tx0+tw) x [ty0, ty0+th), clipped at the world edge."""
        out = np.zeros((th, tw, 3), np.uint8)
        sx0, sy0 = max(tx0, 0), max(ty0, 0)
        sx1, sy1 = min(tx0 + tw, self.w), min(ty0 + th, self.h)
        if sx1 <= sx0 or sy1 <= sy0:
            return out
        rows = np.arange(sy0, sy1)[:, None]
        sky = np.where(rows < self.surface, 1, 0)
        bg = np.where(sky[..., None] == 1, np.array(SKY_DAY if day else SKY_NIGHT, np.uint8), np.array(UNDERGROUND, np.uint8))
        bg = np.broadcast_to(bg, (sy1 - sy0, sx1 - sx0, 3)).copy()
        wall = self.wall[sy0:sy1, sx0:sx1]
        has_wall = wall > 0
        bg[has_wall] = (self.wall_rgb[np.minimum(wall[has_wall], len(self.wall_rgb) - 1)] * 0.6).astype(np.uint8)
        liq = self.liq[sy0:sy1, sx0:sx1]
        for kind, rgb in LIQUID.items():
            m = (liq > 0) & ((liq >> 6) == kind)
            bg[m] = rgb
        tile = self.tile[sy0:sy1, sx0:sx1]
        solid = (tile > 0) & (tile < 0x8000)
        bg[solid] = self.tile_rgb[np.minimum(tile[solid], len(self.tile_rgb) - 1)]
        out[sy0 - ty0:sy1 - ty0, sx0 - tx0:sx1 - tx0] = bg
        return out


def box(img, cx, cy, hw, hh, rgb, outline=None):
    h, w, _ = img.shape
    x0, x1 = int(max(cx - hw, 0)), int(min(cx + hw, w))
    y0, y1 = int(max(cy - hh, 0)), int(min(cy + hh, h))
    if x1 <= x0 or y1 <= y0:
        return
    img[y0:y1, x0:x1] = rgb
    if outline is not None:
        img[y0:y1, x0:min(x0 + 2, x1)] = outline
        img[y0:y1, max(x1 - 2, x0):x1] = outline
        img[y0:min(y0 + 2, y1), x0:x1] = outline
        img[max(y1 - 2, y0):y1, x0:x1] = outline


def bar(img, x, y, w, frac, rgb):
    img[y:y + 6, x:x + w] = (40, 40, 40)
    img[y:y + 6, x:x + int(w * max(0.0, min(1.0, frac)))] = rgb


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("recording")
    ap.add_argument("-o", "--out")
    ap.add_argument("--width", type=int, default=1280)
    ap.add_argument("--height", type=int, default=720)
    ap.add_argument("--tile", type=int, default=4, help="screen pixels per tile (4: 320x180 tiles on screen)")
    ap.add_argument("--fight-speed", type=float, default=1.0)
    ap.add_argument("--travel-speed", type=float, default=16.0)
    ap.add_argument("--from-mark")
    ap.add_argument("--to-mark")
    ap.add_argument("--from-tick", type=int, help="start at this game tick (a clip by time, not by mark)")
    ap.add_argument("--to-tick", type=int, help="stop at this game tick")
    ap.add_argument("--timeline", help="write the marks as JSON lines: game seconds, video seconds, text")
    ap.add_argument("--marks", action="store_true", help="list marks and exit")
    ap.add_argument("--clock-offset", type=int, default=0, help="ticks added to the clock shown (a recording's ticks start at its process)")
    ap.add_argument("--label", default="", help="text at the start of the status line")
    ap.add_argument("--codec", choices=["h265", "h264"], default="h265")
    ap.add_argument("--crf", type=int, default=30)
    a = ap.parse_args()

    recs = read_records(a.recording)
    kind, p = next(recs)
    assert kind == 1, "not a recording"
    head = json.loads(p)
    if a.marks:
        for kind, p in recs:
            if kind == 5:
                (tick,) = struct.unpack_from("<I", p, 0)
                print(f"{tick / 60:9.1f} s  {p[4:].decode()}")
        return
    if not a.out:
        sys.exit("-o is required")

    world = World(head)
    every = head.get("every", 2)
    W, H, T = a.width, a.height, a.tile
    tw, th = W // T + 2, H // T + 2
    enc = ["-c:v", "libx265", "-crf", str(a.crf), "-preset", "medium", "-tag:v", "hvc1", "-x265-params", "log-level=error"] \
        if a.codec == "h265" else ["-c:v", "libx264", "-crf", str(a.crf - 7), "-preset", "medium"]
    ff = subprocess.Popen(["ffmpeg", "-y", "-loglevel", "error", "-f", "rawvideo", "-pix_fmt", "rgb24", "-s", f"{W}x{H}",
                           "-r", str(FPS), "-i", "-", *enc, "-pix_fmt", "yuv420p", a.out], stdin=subprocess.PIPE)

    active = a.from_mark is None
    timeline = open(a.timeline, "w") if a.timeline else None
    mark, day, clock = "", True, 0.0
    last_life, hurt_until = None, -1
    acc = 0.0          # game ticks owed to the next output frame
    frames = 0
    cam = None
    for kind, p in recs:
        if kind == 2:
            world.put_rows(p)
        elif kind == 3:
            world.put_diff(p)
        elif kind == 6:
            (_, clock, d) = struct.unpack_from("<IfB", p, 0)
            day = bool(d)
        elif kind == 5:
            text = p[4:].decode()
            mark = text
            if timeline:
                (mt,) = struct.unpack_from("<I", p, 0)
                timeline.write(json.dumps({"game_s": round(mt / 60, 1), "video_s": round(frames / FPS, 2), "mark": text}) + "\n")
            if a.from_mark and text.startswith(a.from_mark):
                active = True
            if a.to_mark and active and text.startswith(a.to_mark):
                break
        elif kind == 4 and active:
            pl, npcs, projs = parse_frame(p)
            if a.from_tick is not None and pl["tick"] < a.from_tick:
                continue
            if a.to_tick is not None and pl["tick"] > a.to_tick:
                break
            if last_life is not None and pl["life"] < last_life:
                hurt_until = pl["tick"] + 180
            last_life = pl["life"]
            boss = bool(len(npcs)) and bool((npcs["flags"] & 1).any())
            speed = a.fight_speed if boss or pl["tick"] < hurt_until else a.travel_speed
            acc += every
            # One output frame per (60 / FPS) * speed game ticks.
            if acc < 60.0 / FPS * speed:
                continue
            acc = 0.0
            target = np.array([pl["x"], pl["y"]])
            cam = target if cam is None else cam + (target - cam) * 0.25
            if np.abs(target - cam).max() > 2000:
                cam = target
            tx0 = int(cam[0] / 16) - tw // 2
            ty0 = int(cam[1] / 16) - th // 2
            img = world.view(tx0, ty0, tw, th, day)
            img = np.repeat(np.repeat(img, T, 0), T, 1)
            ox, oy = (cam[0] / 16 - tw // 2 - tx0) * T, (cam[1] / 16 - th // 2 - ty0) * T
            img = np.ascontiguousarray(img[int(oy):int(oy) + H, int(ox):int(ox) + W])
            if img.shape[0] < H or img.shape[1] < W:
                img = np.pad(img, ((0, H - img.shape[0]), (0, W - img.shape[1]), (0, 0)))
            s = T / 16.0

            def at(dx, dy):
                return W / 2 + (pl["x"] + dx - cam[0]) * s, H / 2 + (pl["y"] + dy - cam[1]) * s

            for pr in projs:
                cx, cy = at(int(pr["dx"]), int(pr["dy"]))
                rgb = (255, 70, 60) if pr["flags"] & 1 else (255, 255, 255) if pr["flags"] & 4 else (255, 220, 120)
                box(img, cx, cy, max(1.5, pr["hw"] * 2 * s), max(1.5, pr["hh"] * 2 * s), rgb)
            for n in npcs:
                cx, cy = at(int(n["dx"]), int(n["dy"]))
                hw, hh = max(2.0, n["hw"] * 2 * s), max(2.0, n["hh"] * 2 * s)
                if n["flags"] & 1:
                    box(img, cx, cy, hw, hh, (190, 40, 160), outline=(255, 255, 255))
                    bar(img, int(cx - 30), int(cy - hh - 10), 60, n["life"] / 255, (220, 40, 40))
                elif n["flags"] & 6:
                    box(img, cx, cy, hw, hh, (90, 200, 90))
                else:
                    box(img, cx, cy, hw, hh, (220, 120, 40), outline=(60, 20, 0))
            px, py = at(0, 0)
            box(img, px, py, 10 * s * 2, 21 * s * 2, (40, 230, 255) if not pl["dead"] else (120, 120, 120), outline=(0, 0, 0))
            bar(img, 16, 16, 200, pl["life"] / max(pl["lifemax"], 1), (230, 50, 50))
            t_sec = (pl["tick"] + a.clock_offset) / 60
            frame = Image.fromarray(img)
            draw = ImageDraw.Draw(frame)
            hh, mm = divmod(int(clock // 60 + (270 if day else 1170)) % 1440, 60)
            status = (f"{a.label}{int(t_sec // 3600)}:{int(t_sec // 60) % 60:02d}:{int(t_sec) % 60:02d}  "
                      f"{'day' if day else 'night'} {hh:02d}:{mm:02d}  life {pl['life']}/{pl['lifemax']}  x{speed:g}  {mark}")
            draw.text((17, 29), status, fill=(0, 0, 0), font=FONT)
            draw.text((16, 28), status, fill=(255, 255, 255), font=FONT)
            ff.stdin.write(frame.tobytes())
            frames += 1
            if frames % (FPS * 60) == 0:
                print(f"{frames / FPS / 60:.0f} min of video, game {t_sec / 60:.1f} min, mark: {mark}", flush=True)
    ff.stdin.close()
    ff.wait()
    if timeline:
        timeline.close()
    print(f"wrote {a.out}: {frames} frames ({frames / FPS:.1f} s)")


if __name__ == "__main__":
    main()
