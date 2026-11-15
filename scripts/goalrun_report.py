#!/usr/bin/env python3
"""Tables of the goal loop's measuring runs (scripts/goalrun_launch.sh): per arm on the starts every listed arm
finished, paired differences with 90% intervals resampled by world (learn/goal_loop.by_world: worlds, then starts
within a world; one world: its starts only), the spread of a difference over worlds, and the speed per process.

    python3 scripts/goalrun_report.py OUT [OUT ...] --arms base,base+sdx2,t16nt+spdx2 --pairs t16nt+spdx2:base+sdx2 \
        [--dev 1836] [--worlds 1-40] [--min-card 3] [--json out.json]
OUT: a driver's folder (holds rows.jsonl). --dev: world seeds reported apart (the development world of the old
states). --worlds: only these world seeds (a-b or a list). A start = (state, start seed); starts some arm did not
finish are left out and counted. An episode ends "done" when everything on its card is collected: value is then at
the card's ceiling and only the seconds differ (printed for the starts where both arms of a pair ended so)."""
import argparse
import collections
import json
import sys
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent.parent / "learn"))
from goal_loop import by_world  # noqa: E402


def seeds_of(text):
    out = set()
    for part in text.split(","):
        if "-" in part:
            a, b = part.split("-")
            out |= set(range(int(a), int(b) + 1))
        elif part:
            out.add(int(part))
    return out


def load(outs):
    rows = []
    for o in outs:
        for line in open(Path(o) / "rows.jsonl"):
            r = json.loads(line)
            r["run"] = Path(o).name
            rows.append(r)
    return rows


def arm_table(rs):
    mins = sum(r["ticks"] for r in rs) / 3600.0
    dec = sum(r["decisions"] for r in rs)
    prev = [r for r in rs if r.get("previews")]
    return {
        "episodes": len(rs), "worlds": len({r["seed"] for r in rs}),
        "value_s": round(float(np.mean([r["value"] for r in rs])), 2),
        "any_target": round(float(np.mean([r["first_tick"] > 0 for r in rs])), 3),
        "deaths": sum(r["end"] == "died" for r in rs),
        "death_share": round(float(np.mean([r["end"] == "died" for r in rs])), 3),
        "hits_per_min": round(sum(r["hits"] for r in rs) / mins, 2),
        "life_lost_per_min": round(sum(r["life_lost"] for r in rs) / mins, 1),
        "time_out_with_nothing": sum(r["end"] == "time" and r["value"] == 0 for r in rs),
        "done": sum(r["end"] == "done" for r in rs),
        "game_s_per_episode": round(float(np.mean([r["ticks"] for r in rs])) / 60.0, 1),
        "decisions": dec,
        "decisions_per_s": round(float(np.mean([r["dps"] for r in rs])), 2),
        "engine_ticks_per_s": round(float(np.mean([r["engine_tps"] for r in rs])), 0),
        "game_ticks_per_s": round(float(np.mean([r["game_tps"] for r in rs])), 0),
        "wall_s_per_episode": round(float(np.mean([r["wall_s"] for r in rs])), 1),
        "take_ms_per_decision": round(sum(r["take_ms"] for r in prev) / max(1, sum(r["decisions"] for r in prev)), 1) if prev else None,
        "preview_ms_per_decision": round(sum(r["preview_ms"] for r in prev) / max(1, sum(r["decisions"] for r in prev)), 0) if prev else None,
        "process_hours": round(sum(r["wall_s"] for r in rs) / 3600.0, 2),
        "replays": sum("replay_part" in r for r in rs), "replays_same": sum(r.get("replay_part") == -1 for r in rs),
        "preview_misses": sum(r.get("preview_misses", 0) for r in rs), "preview_checks": sum(r.get("preview_checks", 0) for r in rs),
        "leaks": sum(r.get("leaks", 0) for r in rs), "leak_checks": sum(r.get("leak_checks", 0) for r in rs),
        "servers": sorted({r.get("servers") for r in rs}),
    }


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("outs", nargs="+")
    ap.add_argument("--arms", required=True)
    ap.add_argument("--pairs", default="")
    ap.add_argument("--dev", default="")
    ap.add_argument("--worlds", default="")
    ap.add_argument("--min-card", type=int, default=0, help="only starts with at least this many targets on the episode's card")
    ap.add_argument("--max-card", type=int, default=0, help="only starts with at most this many targets on the card (0: no limit)")
    ap.add_argument("--json")
    a = ap.parse_args()
    arms = a.arms.split(",")
    pairs = [tuple(p.split(":")) for p in a.pairs.split(",") if p]
    dev, only = seeds_of(a.dev), seeds_of(a.worlds)
    rows = [r for r in load(a.outs) if r["arm"] in arms and (not only or int(r["seed"]) in only)]
    by = collections.defaultdict(dict)
    for r in rows:
        by[(r["state"], r["start_seed"])][r["arm"]] = r
    full = {k: v for k, v in by.items() if all(arm in v for arm in arms)}
    if a.min_card or a.max_card:
        # The card is the same for every arm of a start (it is laid before the first decision), so this is no selection on outcomes.
        full = {k: v for k, v in full.items() if v[arms[0]]["card"] >= a.min_card and (not a.max_card or v[arms[0]]["card"] <= a.max_card)}
        print(f"only starts with {a.min_card} to {a.max_card or 'any number of'} targets on the card")
    out = {"starts_all_arms": len(full), "starts_some_arm_missing": len(by) - len(full), "arms": arms}
    print(f"starts with every arm: {len(full)}; with some arm missing (left out): {len(by) - len(full)}")
    for name, keep in (("train", lambda s: s not in dev), ("dev", lambda s: s in dev)):
        starts = {k: v for k, v in full.items() if keep(int(v[arms[0]]["seed"]))}
        if not starts:
            continue
        worlds = sorted({int(v[arms[0]]["seed"]) for v in starts.values()})
        print(f"\n== {name}: {len(starts)} starts, {len(worlds)} worlds {worlds if len(worlds) <= 12 else str(worlds[:3]) + '...' + str(worlds[-1])}")
        print(f"{'arm':14}{'n':>5}{'value s':>9}{'target':>8}{'deaths':>7}{'hits/min':>9}{'life/min':>9}{'nothing':>8}{'done':>6}{'game s':>7}{'dec/s':>7}{'eng t/s':>8}{'wall s':>8}{'take ms':>8}{'prev ms':>8}{'replay':>9}{'miss':>10}{'leaks':>8}")
        for arm in arms:
            t = arm_table([v[arm] for v in starts.values()])
            out[f"{name}/{arm}"] = t
            print(f"{arm:14}{t['episodes']:>5}{t['value_s']:>9.2f}{t['any_target']:>8.3f}{t['deaths']:>7}{t['hits_per_min']:>9.2f}{t['life_lost_per_min']:>9.1f}"
                  f"{t['time_out_with_nothing']:>8}{t['done']:>6}{t['game_s_per_episode']:>7.1f}{t['decisions_per_s']:>7.2f}{t['engine_ticks_per_s']:>8.0f}{t['wall_s_per_episode']:>8.1f}"
                  f"{str(t['take_ms_per_decision']):>8}{str(t['preview_ms_per_decision']):>8}{t['replays_same']:>5}/{t['replays']:<3}"
                  f"{t['preview_misses']:>4}/{t['preview_checks']:<6}{t['leaks']:>3}/{t['leak_checks']:<5}")
        for x, y in pairs:
            keys = list(starts)
            w = [int(starts[k][x]["seed"]) for k in keys]
            d = {}
            for field, f in (("value", lambda r: r["value"]), ("hits", lambda r: r["hits"]), ("died", lambda r: float(r["end"] == "died")),
                             ("any_target", lambda r: float(r["first_tick"] > 0))):
                m, lo, hi, per = by_world([f(starts[k][x]) - f(starts[k][y]) for k in keys], w)
                d[field] = {"mean": round(m, 3), "lo": round(lo, 3), "hi": round(hi, 3), "by_world": per}
            pw = np.array(list(d["value"]["by_world"].values()))
            d["world_spread"] = {"worlds": len(pw), "min": float(pw.min()), "q25": float(np.percentile(pw, 25)), "median": float(np.median(pw)),
                                 "q75": float(np.percentile(pw, 75)), "max": float(pw.max()), "sd": round(float(pw.std(ddof=1)), 2) if len(pw) > 1 else 0.0,
                                 "positive": int((pw > 0).sum()), "zero": int((pw == 0).sum()), "negative": int((pw < 0).sum())}
            d["n"] = len(keys)
            # Where both arms collected everything on the card (value is then the same, the card's ceiling): the seconds it took.
            both = [k for k in keys if starts[k][x]["end"] == "done" and starts[k][y]["end"] == "done"]
            if len(both) > 1:
                m, lo, hi, _ = by_world([(starts[k][x]["ticks"] - starts[k][y]["ticks"]) / 60.0 for k in both], [int(starts[k][x]["seed"]) for k in both])
                d["both_done"] = {"n": len(both), "d_seconds": round(m, 2), "lo": round(lo, 2), "hi": round(hi, 2)}
            d["deaths"] = [sum(starts[k][z]["end"] == "died" for k in keys) for z in (x, y)]
            d["same_traj"] = sum(starts[k][x]["traj"] == starts[k][y]["traj"] for k in keys)
            out[f"{name}/{x}-{y}"] = d
            v, s = d["value"], d["world_spread"]
            print(f"{x} - {y}: n={len(keys)}, value {v['mean']:+.2f} s [{v['lo']:+.2f}, {v['hi']:+.2f}]; hits {d['hits']['mean']:+.2f} [{d['hits']['lo']:+.2f}, {d['hits']['hi']:+.2f}]; "
                  f"died {d['died']['mean']:+.3f} [{d['died']['lo']:+.3f}, {d['died']['hi']:+.3f}] ({d['deaths'][0]} vs {d['deaths'][1]}); target {d['any_target']['mean']:+.3f} "
                  f"[{d['any_target']['lo']:+.3f}, {d['any_target']['hi']:+.3f}]; same trajectory {d['same_traj']}")
            if "both_done" in d:
                b = d["both_done"]
                print(f"    both collected everything on {b['n']} starts: seconds {b['d_seconds']:+.2f} [{b['lo']:+.2f}, {b['hi']:+.2f}]")
            if len(pw) <= 6:
                print(f"    by world {v['by_world']}")
            else:
                print(f"    over {s['worlds']} worlds: min {s['min']:+.1f}, q25 {s['q25']:+.1f}, median {s['median']:+.1f}, q75 {s['q75']:+.1f}, max {s['max']:+.1f}, sd {s['sd']}; "
                      f"positive {s['positive']}, zero {s['zero']}, negative {s['negative']}")
    if a.json:
        Path(a.json).write_text(json.dumps(out, indent=1))


if __name__ == "__main__":
    main()
