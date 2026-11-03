#!/usr/bin/env python3
"""WR Skeletron clone grid: wr_grid.py PREFIX VARIANT... (runs .runs/<PREFIX><variant>_fv_wh_s<seed>_<state>_1/).

Per variant and seed: wins, median win time, median boss hp left, loss causes, fights that reached a volley. Then the
best single variant (honest: one setting for every state) and the per-state best ("oracle": picked on the outcome, a
rewind in a real run, so only an upper bound)."""
import collections, glob, json, re, statistics, sys

prefix, variants = sys.argv[1], sys.argv[2:]
res = {}  # (variant, seed, state) -> (win, seconds, hp left, cause, volleys)
for v in variants:
    for d in glob.glob(f".runs/{prefix}{v}_fv_wh_s*_1/"):
        m = re.search(r"_fv_wh_s(\d+)_(.+)_1/$", d)
        seed, state = m.group(1), m.group(2)
        try:
            segs = {json.loads(l)["segment"]: json.loads(l) for l in open(d + "w0/out/segments.jsonl")}
        except FileNotFoundError:
            continue
        f = segs.get("k_fight")
        if not f:
            res[(v, seed, state)] = (False, None, None, "no fight: " + (segs.get("k_setup", {}).get("result") or "?")[:30], 0)
            continue
        det = f.get("detail") or {}
        cause = ""
        for t in glob.glob(d + "w0/out/trace-*k_fight*"):
            for l in open(t):
                if '"death"' in l:
                    cause = json.loads(l)["death"]
        logs = glob.glob(d + "w0/out/bsw_campaign_*.log")
        vol = open(logs[0]).read().count("-> Volley") if logs else 0
        win = f["result"] == "success"
        res[(v, seed, state)] = (win, det.get("seconds"), 0.0 if win else det.get("boss_hp_frac"), "" if win else (cause or f["result"][:20]), vol)

seeds = sorted({k[1] for k in res})
print(f"{'variant':8s} " + "  ".join(f"s{s}: wins  t_med  hp_med volley" for s in seeds))
for v in variants:
    row = []
    for s in seeds:
        rs = [r for k, r in res.items() if k[0] == v and k[1] == s]
        wins = [r for r in rs if r[0]]
        t = statistics.median([r[1] for r in wins]) if wins else None
        hp = statistics.median([r[2] for r in rs if r[2] is not None]) if rs else None
        row.append(f"s{s}: {len(wins):2d}/{len(rs):2d} {str(t if t is None else round(t)):>5} {str(hp if hp is None else round(hp, 2)):>6} {sum(r[4] > 0 for r in rs):3d}")
    print(f"{v:8s} " + "  ".join(row))
for s in seeds:
    causes = collections.Counter(r[3] for k, r in res.items() if k[1] == s and not r[0])
    print(f"s{s} loss causes (all variants):", dict(causes.most_common(6)))
    states = sorted({k[2] for k in res if k[1] == s})
    oracle = [st for st in states if any(res.get((v, s, st), (False,))[0] for v in variants)]
    print(f"s{s} oracle (any variant wins the state): {len(oracle)}/{len(states)}")
