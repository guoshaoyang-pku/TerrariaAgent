#!/usr/bin/env python3
"""The issue ledger: every hazard of a batch as one list, by cost. An issue is a signature (step | kind | cause) with its count and
its cost in seconds and life across the batch; kinds are generic (time, stall, harm, waste), never a rule per bug. The list is
compared with the previous batch (new, worse, fixed) and written to issues/<batch>.md as one evidence pack per issue, for an LLM
session to take the top ones together; the next batch's ledger judges the fix. issues/human.json holds the notes from video review
in the same format.

    python3 scripts/issues.py f25_s47 f25_s55 f25_s308 --batch f25 --prev f24      # .runs/<tag>_* here
    python3 scripts/issues.py f25_s47 --scan raw_f25_a.jsonl                        # on a node: scan only
    python3 scripts/issues.py --batch f25 --from raw_f25_*.jsonl --prev f24         # merge node scans, report

Scan rows are kept in issues/raw/<batch>.jsonl, so --prev needs no re-scan. Per step a rolling median of seconds is kept in
issues/baseline.json; a step's time issue is what a run spent over it (the WR's phase length where fresh_report has one).
Cost = seconds + 0.5 x life (~2 life a second of regeneration).
"""
import argparse
import collections
import glob
import json
import os
import re
import statistics
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "issues"
LIFE_SECONDS = 0.5
STALL_S, STALL_BOX, IDLE_S, LOOP_WINDOW_S, LOOP_PATH, LOOP_NET = 20, 6, 15, 60, 150, 25
MAKES = {"chop", "dig", "ore", "hunt", "plants"}
SHOT_S = 0.33


def wanted(step):
    """What a gathering step is there to bring (the route's own words); pickups on the way are not its product."""
    try:
        g = next(x for x in json.load(open("scripts/campaign_wr.json"))["segments"] if x.get("name") == step)
    except (OSError, ValueError, StopIteration):
        return set()
    return {g.get("item")} | set(g.get("items") or {}) | {o.capitalize() + "Ore" for o in g.get("ores") or []}


def rows_of(path):
    for line in open(path, errors="ignore"):
        try:
            yield json.loads(line)
        except ValueError:
            continue


def emit(out, run, step, kind, cause, count=1, sec=0.0, life=0.0, tick=None):
    out.append({"run": run, "sig": f"{step} | {kind} | {cause}", "step": step, "kind": kind, "count": count, "sec": round(sec, 1), "life": round(life, 1), "tick": tick})


def scan_trace(run, step, path, out):
    """stall: 20+ s in a 6-tile box while moving somewhere; idle: 15+ s waiting; loop: 60 s windows with a long path and no net way made."""
    pts = [(o["t"], o["x"], o["y"], o.get("mode") or "?") for o in rows_of(path) if "x" in o and "t" in o]
    if len(pts) < 2:
        return
    i = 0
    while i < len(pts):
        j, x0, x1, y0, y1 = i, pts[i][1], pts[i][1], pts[i][2], pts[i][2]
        while j + 1 < len(pts):
            t, x, y, _ = pts[j + 1]
            nx0, nx1, ny0, ny1 = min(x0, x), max(x1, x), min(y0, y), max(y1, y)
            if nx1 - nx0 > STALL_BOX or ny1 - ny0 > STALL_BOX:
                break
            x0, x1, y0, y1, j = nx0, nx1, ny0, ny1, j + 1
        sec = (pts[j][0] - pts[i][0]) / 60
        modes = collections.Counter(p[3].split(":")[-1] for p in pts[i:j + 1])
        mode = modes.most_common(1)[0][0]
        if mode in ("idle", "arrived", "gather", "mine", "fight", "pillar", "Bridge", "bridge") and sec >= IDLE_S:
            emit(out, run, step, "time", "waiting: " + mode, sec=sec, tick=pts[i][0])
        elif sec >= STALL_S:
            emit(out, run, step, "stall", "no progress: " + mode, sec=sec, tick=pts[i][0])
        i = max(j, i + 1)
    # Circling: path against net displacement, window by window.
    w = LOOP_WINDOW_S * 60
    start = 0
    while start < len(pts) - 1:
        end, path_len = start, 0.0
        while end + 1 < len(pts) and pts[end + 1][0] - pts[start][0] <= w:
            path_len += abs(pts[end + 1][1] - pts[end][1]) + abs(pts[end + 1][2] - pts[end][2])
            end += 1
        net = abs(pts[end][1] - pts[start][1]) + abs(pts[end][2] - pts[start][2])
        if path_len >= LOOP_PATH and net <= LOOP_NET and (pts[end][0] - pts[start][0]) >= w * 0.9:
            emit(out, run, step, "stall", "circling", sec=(pts[end][0] - pts[start][0]) / 60, tick=pts[start][0])
        start = max(end, start + 1)


def dedup(lines):
    """Older scans: a stuck step counted as a stall is not waste too; a pickup is no product."""
    def keep(r):
        if "sig" not in r or r["kind"] != "waste":
            return True
        m = re.search(r"made, never used: (\w+)", r["sig"])
        return "stuck" not in r["sig"] and (m is None or m.group(1) in wanted(r["step"]))
    return [r for r in lines if keep(r)]


def scan_run(d):
    run = Path(d).name
    o = Path(d) / "w0" / "out"
    out = []
    if not (o / "segments.jsonl").exists():
        return out, {}
    rows = list(rows_of(o / "segments.jsonl"))
    seconds = collections.Counter()
    used_after = collections.defaultdict(int)
    for r in rows:
        for it in (r.get("items_used") or {}):
            used_after[it] = max(used_after[it], r.get("index", 0))
    last = max((r.get("index", 0) for r in rows), default=0)
    for r in rows:
        step, res, sec = r["segment"], str(r.get("result", "")), r.get("seconds", 0) or 0
        seconds[step] += sec
        if res == "timeout" or "stuck" in res:
            emit(out, run, step, "stall", res.split(":")[-1].strip()[:40] or res, sec=sec)
        m = re.match(r"fail: (missing|out of|no )(.*)", res)
        if m:
            emit(out, run, step, "waste", "short: " + re.sub(r"\d+", "N", (m.group(1) + m.group(2)))[:50])
        elif res.startswith("fail") and "stuck" not in res:
            emit(out, run, step, "waste", "failed: " + re.sub(r"\d+", "N", res[6:])[:50], sec=sec)
        c = r.get("combat") or {}
        road = c.get("road") or {}
        hits = road.get("hits") or {}
        dmg = r.get("damage_taken", 0) or 0
        if r.get("hits"):
            by = collections.Counter()
            for k, v in hits.items():
                by[k.split("/")[0]] += v
            total = sum(by.values())
            if total:
                for cause, n in by.items():
                    emit(out, run, step, "harm", "hit: " + cause, count=n, life=dmg * n / total)
            else:
                emit(out, run, step, "harm", "hit", count=r["hits"], life=dmg)
        for k, v in (road.get("split") or {}).items():
            if k.startswith(("burn|", "fire|", "dot|")):
                name = k.split("|")[0] if k.startswith(("burn|", "fire|")) else "debuff"
                emit(out, run, step, "harm", {"burn": "Burning", "fire": "On Fire"}.get(name, k[:40]), life=v)
        missed = sum(v[3] + v[4] for v in (c.get("shot_log") or {}).values())
        if missed:
            emit(out, run, step, "waste", "shots missed", count=missed, sec=missed * SHOT_S)
        if r.get("type") in MAKES and sec > 10 and last - r.get("index", 0) >= 10:
            for it, n in (r.get("items_gained") or {}).items():
                if n >= 10 and it in wanted(step) and used_after.get(it, -1) <= r.get("index", 0):
                    emit(out, run, step, "waste", "made, never used: " + it, count=n, sec=sec)
    def did(step, ok=lambda r: str(r.get("result", "")) == "success"):
        return any(r["segment"] == step and ok(r) for r in rows)
    stages = {"hl_row": [did("hl_row", lambda r: True), did("hl_row")],
              "hl_house": [did("hl_house", lambda r: True), did("hl_house")],
              "home": [did("hl_home", lambda r: True), did("hl_home")],
              "door": [did("k_go", lambda r: True), did("k_fight", lambda r: True)],
              "Skeletron": [did("k_fight", lambda r: True), did("k_fight")],
              "trip 2": [did("w_down", lambda r: True), did("w_fight", lambda r: True)],
              "summon": [did("w_fight", lambda r: True), did("w_fight", lambda r: "no boss" not in str(r.get("result")))],
              "Wall": [did("w_fight", lambda r: "no boss" not in str(r.get("result"))), did("w_fight")]}
    summary = {}
    try:
        summary = json.load(open(o / "campaign.json"))
    except (OSError, ValueError):
        pass
    for x in (summary.get("reloads") or {}).get("log", []) or []:
        emit(out, run, x.get("Segment") or "?", "harm", "death: " + str(x.get("Cause")), sec=(x.get("Lost") or 0) / 60, tick=x.get("DeathTicks"))
    for x in summary.get("death_log") or []:
        emit(out, run, x.get("segment") or "?", "harm", "death, no reload: " + str(x.get("cause")), sec=60)
    for by, items in ((summary.get("editor_grants") or {}).get("by_step") or {}).items():
        for it, n in (items.items() if isinstance(items, dict) else []):
            emit(out, run, by, "waste", "grant: " + it, count=n)
    for e in summary.get("timeline") or []:
        if isinstance(e, dict) and e.get("rescue"):
            emit(out, run, str(e["rescue"]), "stall", "rescue", sec=30)
    out.append({"run": run, "stages": stages, "luck": summary.get("luck", 0), "weapon": summary.get("weapon_grants", 0)})
    if summary.get("weapon_grants"):
        emit(out, run, "run", "waste", "weapon grant", count=summary["weapon_grants"], sec=600)
    audit = (summary.get("cheat_audit") or {}).get("total") or 0
    if audit:
        emit(out, run, "run", "waste", "cheat audit", count=audit, sec=600)
    for t in sorted(glob.glob(str(o / "trace-*.jsonl"))):
        scan_trace(run, Path(t).stem.split("-", 3)[-1], t, out)
    return out, dict(seconds)


def scan(tags):
    lines = []
    for tag in tags:
        for d in sorted(glob.glob(f".runs/{tag}_*/")):
            if not re.search(r"_\d+/$", d):
                continue
            out, secs = scan_run(d.rstrip("/"))
            lines += out
            lines.append({"run": Path(d).name, "steps": secs})
    return lines


def load(paths):
    return [r for p in paths for r in rows_of(p)]


def fold(lines, batch, prev_median):
    runs = {r["run"] for r in lines}
    steps = collections.defaultdict(list)
    for r in lines:
        for s, v in (r.get("steps") or {}).items():
            steps[s].append(v)
    median = {s: statistics.median(v) for s, v in steps.items()}
    issues = {}

    def add(r):
        i = issues.setdefault(r["sig"], {"sig": r["sig"], "step": r["step"], "kind": r["kind"], "count": 0, "sec": 0.0, "life": 0.0, "runs": set(), "worst": None})
        i["count"] += r["count"]
        i["sec"] += r["sec"]
        i["life"] += r["life"]
        i["runs"].add(r["run"])
        c = r["sec"] + r["life"] * LIFE_SECONDS
        if i["worst"] is None or c > i["worst"][0]:
            i["worst"] = (c, r["run"], r.get("tick"))

    for r in lines:
        if "sig" in r:
            add(r)
        for s, v in (r.get("steps") or {}).items():
            base = prev_median.get(s, median[s])
            if v > base * 1.25 + 5:
                add({"run": r["run"], "sig": f"{s} | time | over baseline", "step": s, "kind": "time", "count": 1, "sec": v - base, "life": 0})
    for i in issues.values():
        i["runs"] = len(i["runs"])
        i["cost"] = round(i["sec"] + i["life"] * LIFE_SECONDS)
        i["worst"] = i["worst"][1:]
    return sorted(issues.values(), key=lambda i: -i["cost"]), median, len(runs)


def funnel(lines):
    """Reached and passed per stage, with the rate of each and their product: the stage that limits kills."""
    names = ["hl_row", "hl_house", "home", "door", "Skeletron", "trip 2", "summon", "Wall"]
    t = {n: [0, 0] for n in names}
    for r in lines:
        for n, (a, b) in (r.get("stages") or {}).items():
            t.setdefault(n, [0, 0])
            t[n][0] += a
            t[n][1] += b
    out, prod = [], 1.0
    for n in names:
        rate = t[n][1] / t[n][0] if t[n][0] else 0.0
        prod *= rate
        out.append(f"{n} {t[n][1]}/{t[n][0]} ({rate:.0%})")
    luck = sorted({r["luck"] for r in lines if "luck" in r})
    tail = f"; product {prod:.1%}; weapon grants {sum(r.get('weapon', 0) for r in lines)}; luck {luck}"
    return " -> ".join(out) + tail if any(v[0] for v in t.values()) else "no stage data in this scan"


def suspected(step, kind, route):
    typ = next((g.get("type") for g in route.get("segments", []) if g.get("name") == step), None)
    src = (ROOT / "mod/BossPilot/Campaign/CampaignRunner.cs").read_text(errors="ignore")
    cls = None
    if typ:
        m = re.search(rf'case "{re.escape(typ)}"[^\n]*\n(?:[^\n]*\n){{0,6}}?\s*return new (\w+)', src)
        cls = m.group(1) if m else None
    where = []
    if cls:
        for f in (ROOT / "mod/BossPilot").rglob("*.cs"):
            if re.search(rf"class {cls}\b", f.read_text(errors="ignore")):
                where.append(str(f.relative_to(ROOT)))
    extra = {"harm": "mod/BossPilot/Explore/Combat.cs, RoadMpc.cs, Threats.cs", "stall": "mod/BossPilot/Explore/Navigator.cs, Planner.cs"}.get(kind, "")
    return f"{typ or '?'} -> {cls or '?'} ({', '.join(where) or 'not found'}); {extra}".rstrip("; ")


def write(batch, issues, prev, runs, route, threshold, line=""):
    OUT.mkdir(exist_ok=True)
    old = {i["sig"]: i for i in prev}
    for i in issues:
        o = old.get(i["sig"])
        i["status"] = "new" if prev and o is None else "" if o is None else "worse" if i["cost"] > o["cost"] * 1.25 + 30 else "better" if i["cost"] < o["cost"] * 0.75 - 30 else "same"
        i["was"] = o["cost"] if o else None
    fixed = [o for s, o in old.items() if s not in {i["sig"] for i in issues} and o["cost"] >= threshold]
    human = json.load(open(OUT / "human.json")) if (OUT / "human.json").exists() else []
    w = [f"# Issues: {batch} ({runs} runs)", "", "Funnel: " + line, "", "Cost = seconds + 0.5 x life, summed over the batch. Sorted by cost.", "",
         "| # | signature | cost | sec | life | count | runs | vs last |", "|---|---|---|---|---|---|---|---|"]
    top = [i for i in issues if i["cost"] >= threshold]
    for n, i in enumerate(top, 1):
        w.append(f"| {n} | {i['sig']} | {i['cost']} | {i['sec']:.0f} | {i['life']:.0f} | {i['count']} | {i['runs']} | {i['status']}{'' if i['was'] is None else ' (' + str(i['was']) + ')'} |")
    if fixed:
        w += ["", "Gone since last batch: " + "; ".join(f"{o['sig']} ({o['cost']})" for o in fixed[:20])]
    w += ["", "## Evidence packs", ""]
    for n, i in enumerate(top[:40], 1):
        run, tick = i["worst"]
        seed = re.search(r"_s(\d+)_", run)
        w += [f"### {n}. {i['sig']}", f"- What: {i['kind']} in {i['step']}, {i['count']} events on {i['runs']} of {runs} runs.",
              f"- How much: {i['sec']:.0f} s and {i['life']:.0f} life ({i['cost']} cost); {i['status'] or 'first batch'}.",
              f"- Worst: {run}" + (f", tick {tick}" if tick is not None else "") + f"; .runs/{run}/w0/out/ (trace of {i['step']}).",
              f"- Clip: `python3 scripts/run_campaign.py --run clip_{run} --seed {seed.group(1) if seed else '?'} --evil crimson --record .runs/clip_{run}/rec --resume .runs/{run}/w0/out/checkpoints/<before {i['step']}> --at {i['step']} --stop-after {i['step']} && python3 scripts/render_run.py .runs/clip_{run} --name {i['step']} --out videos/issues`",
              f"- Suspected code: {suspected(i['step'], i['kind'], route)}", ""]
    if human:
        w += ["## From video review", ""] + [f"- **{h['sig']}** ({h.get('status', 'open')}): {h['what']} _{h.get('source', '')}_" for h in human]
    (OUT / f"{batch}.md").write_text("\n".join(w) + "\n")
    return top


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("tags", nargs="*")
    ap.add_argument("--batch")
    ap.add_argument("--prev")
    ap.add_argument("--scan", help="scan only, rows to this file")
    ap.add_argument("--from", dest="raw", nargs="*", default=[])
    ap.add_argument("--threshold", type=int, default=60)
    ap.add_argument("--top", type=int, default=15)
    a = ap.parse_args()
    lines = scan(a.tags) if a.tags else []
    if a.scan:
        with open(a.scan, "w") as f:
            for r in lines:
                f.write(json.dumps(r) + "\n")
        return
    lines = dedup(lines + load(a.raw))
    batch = a.batch or a.tags[0].split("_")[0]
    (OUT / "raw").mkdir(parents=True, exist_ok=True)
    with open(OUT / "raw" / f"{batch}.jsonl", "w") as f:
        for r in lines:
            f.write(json.dumps(r) + "\n")
    base_file = OUT / "baseline.json"
    base = json.load(open(base_file)) if base_file.exists() else {}
    prev, prev_median = [], {s: statistics.median(v[-5:]) for s, v in base.items()}
    if a.prev and (OUT / "raw" / f"{a.prev}.jsonl").exists():
        prev, _, _ = fold(load([OUT / "raw" / f"{a.prev}.jsonl"]), a.prev, prev_median)
    issues, median, runs = fold(lines, batch, prev_median)
    route = json.load(open(ROOT / "scripts/campaign_wr.json"))
    line = funnel(lines)
    print("Funnel:", line)
    top = write(batch, issues, prev, runs, route, a.threshold, line)
    for s, v in median.items():
        base.setdefault(s, []).append(round(v, 1))
    base_file.write_text(json.dumps(base, indent=0))
    for n, i in enumerate(top[:a.top], 1):
        print(f"{n:2} {i['cost']:7} {i['sec']:8.0f}s {i['life']:7.0f}hp x{i['count']:<5} {i['runs']:2}r {i['status']:6} {i['sig']}")
    print(f"{batch}: {len(issues)} signatures, {len(top)} over {a.threshold}; issues/{batch}.md")


if __name__ == "__main__":
    main()
