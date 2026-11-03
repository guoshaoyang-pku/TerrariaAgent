#!/usr/bin/env python3
"""hl_house exposure by phase: scripts/phase_pool.py GLOB... (trace-*-hl_house.jsonl). Each 30-tick sample is 0.5 s in the phase of
its mode prefix ("Craft:air" -> Craft); fight samples count to the last phase seen. Hurts and deaths go to the phase then."""
import collections, glob, json, sys
rows_all = collections.defaultdict(lambda: dict(s=0.0, hits=0, dmg=0, deaths=0, fight=0.0))
built = collections.defaultdict(lambda: dict(s=0.0, hits=0))
n_ok = n_all = 0
for g in sys.argv[1:]:
    for t in glob.glob(g):
        rows = [json.loads(l) for l in open(t)]
        ph = "Site"; per = collections.defaultdict(lambda: dict(s=0.0, hits=0)); ok = False
        n_all += 1
        for r in rows:
            if "mode" in r:
                m = r["mode"]
                if m != "fight" and ":" in m: ph = m.split(":")[0]
                a = rows_all[ph]; a["s"] += 0.5; per[ph]["s"] += 0.5
                if m == "fight": a["fight"] += 0.5
            elif "hurt" in r:
                rows_all[ph]["hits"] += 1; rows_all[ph]["dmg"] += r["hurt"]; per[ph]["hits"] += 1
            elif "death" in r:
                rows_all[ph]["deaths"] += 1
        seg = t.rsplit("/", 1)[0] + "/segments.jsonl"
        idx = int(t.rsplit("/", 1)[1].split("-")[1])
        try:
            segs = [json.loads(l) for l in open(seg) if '"hl_house"' in l]
        except FileNotFoundError:
            segs = []
        # The attempt that built it: the last hl_house trace of a run whose last hl_house segment succeeded.
        traces = sorted(glob.glob(t.rsplit("/", 1)[0] + "/trace-*-hl_house.jsonl"))
        if segs and segs[-1]["result"] == "success" and t == traces[-1]:
            n_ok += 1
            for k, v in per.items():
                built[k]["s"] += v["s"]; built[k]["hits"] += v["hits"]
order = ["Site", "Craft", "Build", "Shell", "Unshell", "Spawn", "Vent", "Recall", "Walk", "Plug", "Done"]
print(f"all {n_all} attempts: phase, seconds (share), of which fighting, hits, hits/min, damage, deaths")
tot = sum(a["s"] for a in rows_all.values()) or 1
for k in sorted(rows_all, key=lambda k: order.index(k) if k in order else 99):
    a = rows_all[k]
    print(f"  {k:8s} {a['s']:8.0f} s ({a['s'] / tot:4.0%})  fight {a['fight']:6.0f} s  hits {a['hits']:4d} ({a['hits'] / max(a['s'], 1) * 60:4.1f}/min)  dmg {a['dmg']:6d}  deaths {a['deaths']:3d}")
print(f"the {n_ok} attempts that built the house: mean seconds and hits per phase")
for k in sorted(built, key=lambda k: order.index(k) if k in order else 99):
    print(f"  {k:8s} {built[k]['s'] / max(n_ok, 1):6.1f} s  {built[k]['hits'] / max(n_ok, 1):4.1f} hits")
