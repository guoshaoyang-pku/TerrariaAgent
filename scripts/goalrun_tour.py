#!/usr/bin/env python3
"""Route starts of the goal loop against the scripted chest tour (round 1's arm A: spawns on, no cheats), on the same
pre-tour checkpoints and the tour's own stop lists (scripts/learn_goal_card_tour.json).

    python3 scripts/goalrun_tour.py --outs OUT [OUT ...] --tour RUNS_JSONL [--card CARD] [--json out.json] [--show 12]
OUT: a driver's folder: rows.jsonl and traces/<server id>.trace.gz, the servers' trace lines (the lines "goal trace ..."
of .runs/goal_<TAG>_<state>_<i>/w0/server.log; --trace 1000 on the driver). RUNS_JSONL: the tour builder's extract
(scratchpad tour3/runs.jsonl).

"Reached" is not the same thing in the two columns. Loop: the body came inside the game's interaction reach of the
chest (never opened, nothing taken). Tour: the chest was opened and looted. Gold for the loop is the card's price of
the reached stops / s_per_gold, i.e. what the tour's runs were paid at those stops.

The last 20 s of every loop episode are classified from its trace (one line a decision, every 15 ticks):
  killed          the episode ended in a death (the last hurt's source is given; "stuck first" when the 20 s and more
                  before it brought under 2 s of cost-to-go)
  water           the body was in liquid in at least half of the window's decisions
  going           the cost-to-go of the tag fell by at least 0.25 s a second over the window (time ran out on the way)
  digging slowly  not going, and the base policy's hand was the pickaxe in at least half of the decisions
  gap             not going, not digging, the anchor's columns stayed within 12 tiles (10th to 90th percentile) and the
                  body was in the air (vy != 0) in at least 30% of the decisions: it keeps jumping at or falling off
                  something it does not get over
  table wrong     not going, not digging, within 12 columns and at rest: the base policy holds a move key toward the
                  table's next cell and the body does not enter it (it stands or shuffles between two cells)
  wandering       not going, not digging, and the anchor moved over more than 12 columns (back and forth)
The same signatures classify every stretch of 20 s or more in which the tag's cost-to-go stayed inside a 2.5 s band
("no progress"), wherever in the episode it lies.
"""
import argparse
import collections
import gzip
import json
import re
import statistics as st
from pathlib import Path

import numpy as np

LINE = re.compile(r"goal trace e(\d+) d(\d+) t(\d+) at\((-?\d+),(-?\d+)\) v\((-?[\d.]+),(-?[\d.]+)\) life (-?\d+) anim (\d+) still (\d+) stick (\d+) wet (\d) "
                  r"tag (-?\d+): (?:none|(\w+) d\((-?\d+),(-?\d+)\) ctg ([\d.]+)s tile (\d)) base m(\d+) v(\d+) u(\d+) pick (\d+) p(\d+) .* value ([\d.]+) open (\d+)")


def traces(path):
    """{episode number: [decision dicts]} of one server's trace file."""
    eps = collections.defaultdict(list)
    op = gzip.open if str(path).endswith(".gz") else open
    with op(path, "rt", errors="replace") as f:
        for line in f:
            m = LINE.search(line)
            if not m:
                continue
            g = m.groups()
            eps[int(g[0])].append(dict(d=int(g[1]), t=int(g[2]), x=int(g[3]), y=int(g[4]), vx=float(g[5]), vy=float(g[6]), life=int(g[7]), still=int(g[9]),
                                       wet=int(g[11]), tag=int(g[12]), kind=g[13], dx=int(g[14]) if g[14] else None, dy=int(g[15]) if g[15] else None,
                                       ctg=float(g[16]) if g[16] else None, bm=int(g[18]), bv=int(g[19]), bu=int(g[20]), prop=int(g[22]), value=float(g[23]), open=int(g[24])))
    return eps


def signature(w):
    """What the decisions `w` look like: shares in liquid, with the base's hand on the pickaxe, in the air, the anchor's
    10th-90th percentile box."""
    xs, ys = [q["x"] for q in w], [q["y"] for q in w]
    return dict(wet=round(float(np.mean([q["wet"] for q in w])), 2), dig=round(float(np.mean([1 <= q["bu"] <= 10 for q in w])), 2),
                air=round(float(np.mean([q["vy"] != 0 for q in w])), 2), jump_asked=round(float(np.mean([q["bv"] == 2 for q in w])), 2),
                box=(int(np.percentile(xs, 90) - np.percentile(xs, 10)), int(np.percentile(ys, 90) - np.percentile(ys, 10))))


def stuck_class(sig):
    if sig["wet"] >= 0.5:
        return "water"
    if sig["dig"] >= 0.5:
        return "digging slowly"
    if sig["box"][0] <= 12:
        return "gap" if sig["air"] >= 0.3 else "table wrong"
    return "wandering"


def classify(row, tr, window=1200):
    """The last `window` ticks of an episode: (class, the numbers it was read from)."""
    end = row["ticks"]
    w = [q for q in tr if q["t"] >= end - window] or tr[-1:]
    tag = w[-1]["tag"]
    same = [q for q in w if q["tag"] == tag and q["ctg"] is not None]
    secs = max(1e-6, (same[-1]["t"] - same[0]["t"]) / 60.0) if len(same) > 1 else 1e-6
    rate = (same[0]["ctg"] - same[-1]["ctg"]) / secs if len(same) > 1 else 0.0
    # Seconds at the end that brought under 2 s of cost-to-go to the last tag.
    whole = [q for q in tr if q["tag"] == tag and q["ctg"] is not None]
    low = min(q["ctg"] for q in whole) if whole else None
    since = next((q["t"] for q in whole if q["ctg"] <= low + 2.0), end) if whole else end
    info = dict(signature(w), decisions=len(w), ctg_end=w[-1]["ctg"], ctg_rate=round(rate, 2), life_end=w[-1]["life"], at=(w[-1]["x"], w[-1]["y"]),
                to_tag=(w[-1]["dx"], w[-1]["dy"]), tags_in_window=len({q["tag"] for q in w}), no_progress_s=round((end - since) / 60.0, 1))
    if row["end"] == "died":
        by = row["hurts"][-1]["By"] if row["hurts"] else "no hit recorded"
        return "killed", dict(info, by=by)
    if info["wet"] >= 0.5:
        return "water", info
    if rate >= 0.25:
        return "going", info
    return stuck_class(info), info


def plateaus(tr, secs=20.0, band=2.5):
    """Stretches of at least `secs` seconds with one tag whose cost-to-go stays inside a `band`-second band (greedy):
    [(seconds, class, cost-to-go, anchor, tiles to the tag)]."""
    out, i = [], 0
    while i < len(tr):
        if tr[i]["ctg"] is None:
            i += 1
            continue
        lo = hi = tr[i]["ctg"]
        j = i
        while j + 1 < len(tr) and tr[j + 1]["tag"] == tr[i]["tag"] and tr[j + 1]["ctg"] is not None:
            c = tr[j + 1]["ctg"]
            if max(hi, c) - min(lo, c) > band:
                break
            lo, hi = min(lo, c), max(hi, c)
            j += 1
        dur = (tr[j]["t"] - tr[i]["t"]) / 60.0
        if dur >= secs:
            out.append((dur, stuck_class(signature(tr[i:j + 1])), tr[i]["ctg"], (tr[i]["x"], tr[i]["y"]), (tr[j]["dx"], tr[j]["dy"])))
            i = j + 1
        else:
            i += 1
    return out


def stalls(tr, secs=20, box=6):
    """Seconds spent in stalls: stretches of at least `secs` seconds with the anchor inside a `box`-tile box (greedy)."""
    total, i = 0.0, 0
    while i < len(tr):
        x0 = x1 = tr[i]["x"]
        y0 = y1 = tr[i]["y"]
        j = i
        while j + 1 < len(tr):
            q = tr[j + 1]
            nx0, nx1, ny0, ny1 = min(x0, q["x"]), max(x1, q["x"]), min(y0, q["y"]), max(y1, q["y"])
            if nx1 - nx0 > box or ny1 - ny0 > box:
                break
            x0, x1, y0, y1 = nx0, nx1, ny0, ny1
            j += 1
        dur = (tr[j]["t"] - tr[i]["t"]) / 60.0
        if dur >= secs:
            total += dur
            i = j + 1
        else:
            i += 1
    return total


def tour_arm(path, arm="A", limit=400.0):
    """Per start (seed, k) of the scripted tour's arm: clock, chests reached (opened and not undone by a reload), gold,
    deaths; and the same inside the first `limit` seconds of the tour's clock."""
    out = {}
    for line in open(path):
        r = json.loads(line)
        if r["arm"] != arm or r.get("missing") or r["k"] not in ("1", "2", "3", "4"):
            continue
        rows = [x for x in r["rows"] if x["segment"] == "t_before"]
        if not rows:
            continue
        t0, tend = rows[0]["start_s"], rows[-1]["start_s"] + rows[-1]["seconds"]
        rlog = [x for x in ((r.get("reloads") or {}).get("log") or []) if not x.get("Fallback")]
        ri, by = 0, collections.defaultdict(list)
        for row in rows:
            back = None
            if row["result"] == "death (reload)" and ri < len(rlog):
                back = rlog[ri]["CheckpointTicks"]
                ri += 1
            for s in (row.get("detail") or {}).get("stops", []):
                end = row["start_s"] + s["t"]
                by[tuple(s["at"])].append(dict(end=end - t0, reached=s["modes"].get("open", 0) > 0, value=s["value"] / 1e4,
                                               reverted=back is not None and end * 60 > back + 1))
        fin = [next((e for e in reversed(es) if e["reached"] and not e["reverted"]), None) for es in by.values()]
        fin = [e for e in fin if e]
        death_t = [x["DeathTicks"] / 60.0 - t0 for x in rlog if x.get("Segment") == "t_before" and "DeathTicks" in x]
        n_deaths = len(rlog) + sum(1 for d in r["death_log"] if d.get("segment") == "t_before")
        out[(r["seed"], int(r["k"]))] = dict(
            clock=tend - t0, reached=len(fin), gold=sum(e["value"] for e in fin), deaths=n_deaths, listed=len(by),
            first_s=min((e["end"] for e in fin), default=None),
            reached_lim=sum(e["end"] <= limit for e in fin), gold_lim=sum(e["value"] for e in fin if e["end"] <= limit),
            deaths_lim=sum(t <= limit for t in death_t), clock_lim=min(limit, tend - t0), hits=sum(x.get("hits", 0) for x in rows),
            life_lost=sum(x.get("damage_taken", 0) for x in rows))
    return out


def boot_ratio(units, num, den, draws=4000, seed=0):
    """A ratio of sums over starts with a 90% interval that resamples worlds, then starts within a world."""
    rng = np.random.default_rng(seed)
    worlds = sorted({u["seed"] for u in units})
    groups = [[u for u in units if u["seed"] == w] for w in worlds]
    f = lambda us: sum(num(u) for u in us) / max(1e-9, sum(den(u) for u in us))
    vals = []
    for _ in range(draws):
        pick = rng.integers(0, len(groups), len(groups))
        us = [groups[i][j] for i in pick for j in rng.integers(0, len(groups[i]), len(groups[i]))]
        vals.append(f(us))
    lo, hi = np.percentile(vals, [5, 95])
    return f(units), float(lo), float(hi)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--outs", nargs="+", required=True)
    ap.add_argument("--tour", required=True)
    ap.add_argument("--card", default=str(Path(__file__).resolve().parent / "learn_goal_card_tour.json"))
    ap.add_argument("--json")
    ap.add_argument("--show", type=int, default=12, help="episodes printed one by one, per list")
    a = ap.parse_args()
    card = json.loads(Path(a.card).read_text())
    spg = card["s_per_gold"]
    rows, order = [], collections.defaultdict(int)
    for o in a.outs:
        for line in open(Path(o) / "rows.jsonl"):
            r = json.loads(line)
            r["out"] = str(o)
            order[(o, r["id"])] += 1
            r["episode"] = order[(o, r["id"])]  # the server's episode number: its rows come in the order it played them
            rows.append(r)
    tr_cache = {}
    for r in rows:
        key = (r["out"], r["id"])
        if key not in tr_cache:
            # A server id is unique inside a driver's folder only: the traces are looked up there.
            folder = Path(r["out"]) / "traces"
            f = next((q for q in (folder / f"{r['id']}.trace.gz", folder / f"{r['id']}.trace") if q.exists()), None)
            tr_cache[key] = traces(f) if f else {}
        r["trace"] = tr_cache[key].get(r["episode"], [])
        m = re.match(r".*_s(\d+)_(\d+)_\d+$", r["id"])
        r["seed"], r["k"] = int(m[1]), int(m[2])
        r["chests"] = sum(r["got"])
        r["gold"] = r["value"] / spg
        r["minutes"] = r["ticks"] / 3600.0
        if r["trace"]:
            t = r["trace"]
            tag0 = t[0]["tag"]
            leg = [q["ctg"] for q in t if q["tag"] == tag0 and q["ctg"] is not None]
            r["ctg0"], r["ctg_min"] = (leg[0], min(leg)) if leg else (None, None)
            r["leg_decisions"] = len(leg)
            r["dist0"] = max(abs(t[0]["dx"]), abs(t[0]["dy"])) if t[0]["dx"] is not None else None
            r["class"], r["info"] = classify(r, t)
            r["stall_s"] = stalls(t)
            r["plateaus"] = plateaus(t)
            r["wet_share"] = float(np.mean([q["wet"] for q in t]))
            r["dig_share"] = float(np.mean([1 <= q["bu"] <= 10 for q in t]))
    arms = sorted({r["arm"] for r in rows}, key=lambda s: (len(s), s))
    tour = tour_arm(a.tour)
    out = {"s_per_gold": spg}
    print(f"loop episodes: {len(rows)}; with a trace: {sum(bool(r['trace']) for r in rows)}; states {len({(r['seed'], r['k']) for r in rows})}; start seeds {sorted({r['start_seed'] for r in rows})}")
    print("reached: LOOP = body inside the game's interaction reach of the chest (never opened); TOUR = chest opened and looted")
    hdr = f"{'':22}{'n':>4}{'worlds':>7}{'min/run':>8}{'reached/run':>12}{'reached/min':>24}{'gold/min':>22}{'any':>6}{'deaths/run':>11}{'deaths/min':>11}{'hits/min':>9}{'life/min':>9}"
    print("\n" + hdr)

    def line(name, units, reached, gold, minutes, deaths, hits=None, life=None):
        n = len(units)
        rp = boot_ratio(units, reached, minutes)
        gp = boot_ratio(units, gold, minutes)
        tot_min = sum(minutes(u) for u in units)
        d = dict(n=n, worlds=len({u["seed"] for u in units}), minutes_per_run=round(tot_min / n, 2), reached_per_run=round(sum(reached(u) for u in units) / n, 2),
                 reached_per_min=[round(x, 3) for x in rp], gold_per_min=[round(x, 3) for x in gp], any_reached=round(sum(reached(u) > 0 for u in units) / n, 3),
                 deaths_per_run=round(sum(deaths(u) for u in units) / n, 2), deaths_per_min=round(sum(deaths(u) for u in units) / tot_min, 3),
                 hits_per_min=round(sum(hits(u) for u in units) / tot_min, 2) if hits else None, life_per_min=round(sum(life(u) for u in units) / tot_min, 1) if life else None)
        out[name] = d
        print(f"{name:22}{n:>4}{d['worlds']:>7}{d['minutes_per_run']:>8.2f}{d['reached_per_run']:>12.2f}{rp[0]:>9.3f} [{rp[1]:.3f}, {rp[2]:.3f}]{gp[0]:>8.3f} [{gp[1]:.3f}, {gp[2]:.3f}]"
              f"{d['any_reached']:>6.2f}{d['deaths_per_run']:>11.2f}{d['deaths_per_min']:>11.3f}{str(d['hits_per_min']):>9}{str(d['life_per_min']):>9}")

    tu = [dict(v, seed=k[0], k=k[1]) for k, v in tour.items()]
    line("tour A, whole", tu, lambda u: u["reached"], lambda u: u["gold"], lambda u: u["clock"] / 60.0, lambda u: u["deaths"], lambda u: u["hits"], lambda u: u["life_lost"])
    line("tour A, first 400 s", tu, lambda u: u["reached_lim"], lambda u: u["gold_lim"], lambda u: u["clock_lim"] / 60.0, lambda u: u["deaths_lim"])
    for arm in arms:
        rs = [r for r in rows if r["arm"] == arm]
        line(f"loop {arm}", rs, lambda u: u["chests"], lambda u: u["gold"], lambda u: u["minutes"], lambda u: float(u["end"] == "died"), lambda u: u["hits"], lambda u: u["life_lost"])
    first = [v["first_s"] for v in tour.values() if v["first_s"] is not None]
    out["tour_first_chest_s"] = dict(n=len(first), of=len(tour), median=st.median(first), min=min(first), max=max(first))
    print(f"\ntour A: seconds of tour clock to the first opened chest that stood: n={len(first)} of {len(tour)} runs, median {st.median(first):.0f}, min {min(first):.0f}, max {max(first):.0f}")
    for arm in arms:
        rs = [r for r in rows if r["arm"] == arm]
        got = [r["first_tick"] / 60.0 for r in rs if r["first_tick"] > 0]
        print(f"loop {arm}: seconds to the first reached chest: n={len(got)} of {len(rs)} episodes" + (f", median {st.median(got):.0f}, min {min(got):.0f}, max {max(got):.0f}" if got else ""))
        out[f"loop {arm} first_chest_s"] = dict(n=len(got), of=len(rs), median=st.median(got) if got else None)

    print("\n== first leg: cost-to-go of the tag the episode starts with, at the start and its minimum while that tag was followed ==")
    for arm in arms:
        rs = [r for r in rows if r["arm"] == arm and r.get("ctg0")]
        if not rs:
            continue
        frac = [1 - r["ctg_min"] / r["ctg0"] for r in rs]
        d = dict(n=len(rs), ctg0_median=st.median(r["ctg0"] for r in rs), ctg_min_median=st.median(r["ctg_min"] for r in rs), dist0_median=st.median(r["dist0"] for r in rs),
                 covered_median=round(st.median(frac), 3), covered_mean=round(float(np.mean(frac)), 3), covered_q25=round(float(np.percentile(frac, 25)), 3),
                 covered_q75=round(float(np.percentile(frac, 75)), 3), under_10s=sum(r["ctg_min"] < 10 for r in rs), covered_half=sum(f >= 0.5 for f in frac),
                 by_world={str(w): round(st.median(1 - r["ctg_min"] / r["ctg0"] for r in rs if r["seed"] == w), 3) for w in sorted({r["seed"] for r in rs})},
                 stall_share=round(sum(r["stall_s"] for r in rs) / max(1e-9, sum(r["ticks"] / 60.0 for r in rs)), 3),
                 wet_share=round(float(np.mean([r["wet_share"] for r in rs])), 3), dig_share=round(float(np.mean([r["dig_share"] for r in rs])), 3))
        out[f"first_leg {arm}"] = d
        print(f"{arm:14} n={d['n']}: start {d['ctg0_median']:.1f} s (median; {d['dist0_median']:.0f} tiles away), minimum {d['ctg_min_median']:.1f} s; share of the leg covered: median {d['covered_median']:.2f}, "
              f"mean {d['covered_mean']:.2f}, quartiles {d['covered_q25']:.2f}-{d['covered_q75']:.2f}; half or more covered in {d['covered_half']}, under 10 s left in {d['under_10s']}; by world {d['by_world']}")
        print(f"{'':14} stalls (20 s inside a 6-tile box) {d['stall_share']:.1%} of game time; in liquid {d['wet_share']:.1%} of decisions; base hand on the pickaxe {d['dig_share']:.1%}")
        game_s = sum(r["ticks"] / 60.0 for r in rs)
        pl = [q for r in rs for q in r["plateaus"]]
        by_class = collections.defaultdict(float)
        for q in pl:
            by_class[q[1]] += q[0]
        d["no_progress"] = dict(share=round(sum(q[0] for q in pl) / max(1e-9, game_s), 3), stretches=len(pl), episodes_with=sum(bool(r["plateaus"]) for r in rs),
                                median_s=round(st.median(q[0] for q in pl), 1) if pl else None, median_ctg=round(st.median(q[2] for q in pl), 1) if pl else None,
                                share_by_class={k: round(v / max(1e-9, game_s), 3) for k, v in sorted(by_class.items(), key=lambda kv: -kv[1])},
                                count_by_class=dict(collections.Counter(q[1] for q in pl)),
                                # Where the tag lies from the body in those stretches (tiles; dy < 0 = above), weighted by their seconds.
                                tag_above_4=round(sum(q[0] for q in pl if q[4][1] <= -4) / max(1e-9, sum(q[0] for q in pl)), 3),
                                tag_below_4=round(sum(q[0] for q in pl if q[4][1] >= 4) / max(1e-9, sum(q[0] for q in pl)), 3),
                                tag_within_40_columns=round(sum(q[0] for q in pl if abs(q[4][0]) <= 40) / max(1e-9, sum(q[0] for q in pl)), 3))
        n = d["no_progress"]
        print(f"{'':14} no progress (20 s and more with the tag's cost-to-go inside a 2.5 s band): {n['share']:.1%} of game time in {n['stretches']} stretches ({n['episodes_with']} of {len(rs)} episodes), "
              f"median {n['median_s']} s long at {n['median_ctg']} s from the tag; share of game time by class {n['share_by_class']}; stretches by class {n['count_by_class']}; "
              f"of those seconds the tag is 4 tiles or more above the body in {n['tag_above_4']:.0%}, 4 or more below in {n['tag_below_4']:.0%}, within 40 columns in {n['tag_within_40_columns']:.0%}")

    print("\n== the last 20 s of each episode, by class ==")
    for arm in arms:
        rs = [r for r in rows if r["arm"] == arm and r.get("class")]
        for name, sel in (("all", rs), ("no chest reached", [r for r in rs if r["chests"] == 0])):
            c = collections.Counter(r["class"] for r in sel)
            out[f"classes {arm} {name}"] = dict(c, n=len(sel))
            print(f"{arm:14} {name:17} n={len(sel):3}: " + ", ".join(f"{k} {v}" for k, v in c.most_common()))
        killed = collections.Counter(r["info"]["by"] for r in rs if r["class"] == "killed")
        stuck_first = sum(r["info"]["no_progress_s"] >= 20 for r in rs if r["class"] == "killed")
        out[f"killed_by {arm}"] = dict(killed, stuck_first=stuck_first)
        print(f"{'':14} killed by: " + ", ".join(f"{k} {v}" for k, v in killed.most_common()) + f"; stuck first (20 s and more without progress before the death) {stuck_first}")
    def show(r):
        i = r["info"]
        print(f"s{r['seed']}_{r['k']} start seed {r['start_seed']} {r['arm']}: {r['class']}" + (f" by {i['by']}" if "by" in i else "") + f"; {r['chests']} chests, ended {r['end']} at {r['ticks'] / 60:.0f} s at {i['at']}, "
              f"{i['to_tag']} tiles to the tag, cost-to-go {r['ctg0']} -> min {r['ctg_min']} on the first leg (end {i['ctg_end']}); last 20 s: rate {i['ctg_rate']} s/s, box {i['box']}, wet {i['wet']}, dig {i['dig']}, "
              f"air {i['air']}, jump asked {i['jump_asked']}, life {i['life_end']}; no progress for the last {i['no_progress_s']} s")

    for name, sel in (("base policy episodes (defended; none reached a chest)", [r for r in rows if r["arm"].startswith("base+") and r.get("class")]),
                      ("teacher episodes that ended without progress or in a death", [r for r in rows if r["arm"].startswith("t") and r.get("class") and r["class"] != "going"])):
        print(f"\n== {name}, one by one (first {a.show} of {len(sel)}) ==")
        for r in sel[:a.show]:
            show(r)
    if a.json:
        keep = ("id", "arm", "seed", "k", "start_seed", "end", "ticks", "value", "chests", "gold", "hits", "life_lost", "first_tick", "ctg0", "ctg_min", "dist0", "class", "info", "stall_s", "plateaus", "wet_share", "dig_share", "lb_s")
        out["episodes"] = [{k: r.get(k) for k in keep} for r in rows]
        out["tour_runs"] = {f"{k[0]}_{k[1]}": v for k, v in tour.items()}
        Path(a.json).write_text(json.dumps(out, indent=1, default=str))


if __name__ == "__main__":
    main()
