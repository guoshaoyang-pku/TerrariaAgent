#!/usr/bin/env python3
"""Find the stalls in an exploration run: stretches where the pilot was navigating but stayed in place.

Reads every trace-*.jsonl (a body sample every 10 ticks plus the navigator's log lines) and the
results.jsonl rows under a run folder. A stall is a stretch of at least --seconds (default 20) in
which every sample fits in a --box x --box tile box (default 6) while the navigator was moving
somewhere: any mode but "arrived" (opening a chest) or "gather" (mining the vein it reached), and
for rail tasks, whose own mode is "idle", any mode at all. For each stall it prints the task, the time into the
task, the place, the seconds lost, the modes, and the planner lines logged meanwhile (banned
edges, no progress, infeasible jumps, failed work, STALL escalations), so a run shows where its
time went without watching the video. Tasks that log their targets (chests) also get the
stretches where every --slow seconds (default 30) brought the body no --gain tiles (default 3)
closer to the target: falling down a shaft and climbing back stays in no box but goes nowhere.

  python3 scripts/stall_report.py .runs/loot5
  python3 scripts/stall_report.py .runs/loot5 --json      # one JSON object per stall
"""
import argparse
import json
import re
from collections import Counter
from pathlib import Path

TICKS = 60
PLANNER = re.compile(r"banning edge|no progress|infeasible|failed|STALL|fallback|aborted|off path|stuck|skipped")


def task_types(out_dir):
    """task label -> task type, from the result rows (rail tasks report their own idle mode)."""
    res = out_dir / "results.jsonl"
    if not res.exists():
        return {}
    rows = [json.loads(line) for line in res.read_text().splitlines() if line.strip()]
    return {(r["task"], r["attempt"]): r for r in rows}


def stalls_in(trace, rail, seconds, box):
    rows = [json.loads(line) for line in trace.read_text().splitlines() if line.strip()]
    pts = [r for r in rows if "x" in r]
    logs = [r for r in rows if "log" in r]
    moving = (lambda m: True) if rail else (lambda m: m not in ("arrived", "gather"))
    found = []
    i = 0
    while i < len(pts):
        if not moving(pts[i]["mode"]):
            i += 1
            continue
        x0 = x1 = pts[i]["x"]
        y0 = y1 = pts[i]["y"]
        j = i
        while j + 1 < len(pts) and moving(pts[j + 1]["mode"]):
            q = pts[j + 1]
            nx0, nx1, ny0, ny1 = min(x0, q["x"]), max(x1, q["x"]), min(y0, q["y"]), max(y1, q["y"])
            if nx1 - nx0 >= box or ny1 - ny0 >= box:
                break
            x0, x1, y0, y1 = nx0, nx1, ny0, ny1
            j += 1
        t0, t1 = pts[i]["t"], pts[j]["t"]
        if t1 - t0 >= seconds * TICKS:
            inside = [l["log"] for l in logs if t0 <= l["t"] <= t1]
            lines = Counter(l.split("\n")[0] for l in inside if PLANNER.search(l.split("\n")[0]))
            found.append({
                "t0": round(t0 / TICKS, 1), "t1": round(t1 / TICKS, 1), "lost": round((t1 - t0) / TICKS, 1),
                "at": [round((x0 + x1) / 2), round((y0 + y1) / 2)], "box": [round(x1 - x0, 1), round(y1 - y0, 1)],
                "modes": dict(Counter(p["mode"] for p in pts[i:j + 1]).most_common(4)),
                "replans": sum(1 for l in inside if l.startswith("replan")),
                "lines": lines.most_common(8),
            })
            i = j + 1
        else:
            i += 1
    return merge(found, box)


TARGET = re.compile(r"at (\d+),(\d+): target")
DONE = re.compile(r": (looted|skipped)")


def no_progress_in(trace, seconds, gain):
    """
    Stretches in which every `seconds` window brought the body no `gain` tiles closer to its
    current target (net, end against start), merged where they overlap: the yo-yo a box test
    misses (down a shaft, back up, round again) and long detours. Needs the target lines a task
    logs (chest tasks: "chest N at X,Y: target").
    """
    rows = [json.loads(line) for line in trace.read_text().splitlines() if line.strip()]
    legs, target = [], None
    for r in rows:
        if "log" in r:
            m = TARGET.search(r["log"])
            if m:
                target = (int(m.group(1)), int(m.group(2)))
                legs.append((target, []))
            elif DONE.search(r["log"]):
                target = None
        elif target is not None and "x" in r and r.get("mode") != "arrived":
            d = ((r["x"] - target[0]) ** 2 + (r["y"] - target[1]) ** 2) ** 0.5  # x, y: body centre in tiles
            legs[-1][1].append((r["t"], d))
    found = []
    w = seconds * TICKS
    for target, pts in legs:
        spans = []
        j = 0
        for i, (t, d) in enumerate(pts):
            while j < len(pts) and pts[j][0] < t + w:
                j += 1
            if j == len(pts):
                break
            if pts[j][1] > d - gain:
                if spans and spans[-1][1] >= t:
                    spans[-1][1] = pts[j][0]
                else:
                    spans.append([t, pts[j][0]])
        for t0, t1 in spans:
            found.append({"t0": round(t0 / TICKS, 1), "t1": round(t1 / TICKS, 1), "lost": round((t1 - t0) / TICKS, 1),
                          "target": list(target), "dist": round(min(d for t, d in pts if t0 <= t <= t1))})
    return found


def merge(found, box):
    """One stall the scan cut in two (the box outgrew its limit by a tile): back-to-back, same place."""
    out = []
    for s in found:
        p = out[-1] if out else None
        if p and s["t0"] - p["t1"] <= 2 and abs(s["at"][0] - p["at"][0]) <= box and abs(s["at"][1] - p["at"][1]) <= box:
            p["t1"], p["lost"] = s["t1"], round(p["lost"] + s["lost"], 1)
            p["box"] = [max(p["box"][0], s["box"][0]), max(p["box"][1], s["box"][1])]
            p["modes"] = dict((Counter(p["modes"]) + Counter(s["modes"])).most_common(4))
            p["replans"] += s["replans"]
            p["lines"] = (Counter(dict(p["lines"])) + Counter(dict(s["lines"]))).most_common(8)
        else:
            out.append(s)
    return out


def report(run_dir, seconds=20.0, box=6.0, as_json=False, slow=30.0, gain=3.0):
    """Prints the stalls and no-progress stretches of every task attempt in the run; returns them."""
    run_dir = Path(run_dir)
    out, slow_out = [], []
    for out_dir in sorted({t.parent for t in run_dir.glob("**/out/trace-*.jsonl")}):
        rows = task_types(out_dir)
        for trace in sorted(out_dir.glob("trace-*.jsonl"), key=lambda f: f.stat().st_mtime):
            m = re.match(r"trace-(.+)-(\d+)\.jsonl", trace.name)
            if not m:
                continue
            task, attempt = m.group(1), int(m.group(2))
            row = rows.get((task, attempt), {})
            rail = row.get("type", "").startswith("rail")
            where = dict(worker=str(out_dir.parent.relative_to(run_dir)), task=task, attempt=attempt,
                         task_seconds=row.get("seconds"), result=row.get("result"))
            for s in stalls_in(trace, rail, seconds, box):
                out.append({**s, **where, "kind": "stall"})
            for s in no_progress_in(trace, slow, gain):
                slow_out.append({**s, **where, "kind": "no_progress"})
    if as_json:
        for s in out + slow_out:
            print(json.dumps(s, ensure_ascii=False))
        return out + slow_out
    total = sum(s["lost"] for s in out)
    print(f"\nstalls ({seconds:g} s in a {box:g}-tile box while navigating): {len(out)}, {total:.0f} s lost")
    for s in out:
        share = f" of {s['task_seconds']:.0f} s" if s.get("task_seconds") else ""
        modes = " ".join(f"{k}:{v}" for k, v in s["modes"].items())
        print(f"  {s['worker']} {s['task']}#{s['attempt']}  t {s['t0']:.0f}-{s['t1']:.0f} s  lost {s['lost']:.0f} s{share}"
              f"  at {s['at'][0]},{s['at'][1]}  box {s['box'][0]}x{s['box'][1]}  {s['replans']} replans  modes {modes}")
        for line, n in s["lines"]:
            print(f"      {n:3}x {line[:150]}")
    if slow_out:
        total = sum(s["lost"] for s in slow_out)
        print(f"no progress toward the target (no {gain:g} tiles closer in any {slow:g} s): {len(slow_out)}, {total:.0f} s")
        for s in slow_out:
            print(f"  {s['worker']} {s['task']}#{s['attempt']}  t {s['t0']:.0f}-{s['t1']:.0f} s  {s['lost']:.0f} s"
                  f"  target {s['target'][0]},{s['target'][1]}  closest {s['dist']} tiles")
    return out + slow_out


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("run", help="run folder, e.g. .runs/loot5")
    ap.add_argument("--seconds", type=float, default=20.0, help="shortest stall reported")
    ap.add_argument("--box", type=float, default=6.0, help="tiles the body stays within")
    ap.add_argument("--slow", type=float, default=30.0, help="window that must bring the body closer to the target")
    ap.add_argument("--gain", type=float, default=3.0, help="tiles closer that count as progress")
    ap.add_argument("--json", action="store_true")
    a = ap.parse_args()
    report(a.run, a.seconds, a.box, a.json, a.slow, a.gain)


if __name__ == "__main__":
    main()
