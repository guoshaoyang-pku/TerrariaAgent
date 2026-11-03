#!/usr/bin/env python3
"""w_row bench table: row_pool.py TAG... (runs .runs/<tag>_<state>_<rep>/ from .runs/_hg/hg.sh, --stop-after w_row).

Per state: tries, rows completed (w_row success), deaths, hits taken, retreats, and how far each try's row got (detail
"at" between its start and the span's far end). Then deaths by cause (trace "death" lines) and the other failures."""
import collections, glob, json, re, sys

rows = collections.defaultdict(list)
causes = collections.Counter()
fails = collections.Counter()
for tag in sys.argv[1:]:
    for d in sorted(glob.glob(f".runs/{tag}_*_[0-9]*/")):
        state = re.sub(rf"^\.runs/{tag}_(.*)_\d+/$", r"\1", d)
        try:
            segs = [json.loads(l) for l in open(d + "w0/out/segments.jsonl")]
        except FileNotFoundError:
            rows[state].append(dict(done=False, deaths=0, hits=0, retreats=0, frac=None))
            continue
        att = [s for s in segs if s["segment"] == "w_row"]
        traces = sorted(glob.glob(d + "w0/out/trace-*w_row*.jsonl"))
        dead = [json.loads(l)["death"] for t in traces for l in open(t) if '"death"' in l]
        causes.update(dead)
        done = any(s["result"] == "success" for s in att)
        for s in att:
            if s["result"] != "success" and not s["result"].startswith("death"):
                fails[re.sub(r"\d+", "#", s["result"])[:60]] += 1
        frac = None
        if att:
            det = att[-1].get("detail") or {}
            span, start, at = det.get("span"), det.get("start"), det.get("at")
            if span and start is not None and at is not None:
                end = span[1] if abs(span[1] - start) >= abs(span[0] - start) else span[0]
                frac = 1.0 if done else (max(0.0, min(1.0, (at - start) / (end - start))) if end != start else None)
        retreats = sum(open(t).read().count("retreat to the hell house") for t in traces)
        rows[state].append(dict(done=done, deaths=len(dead), hits=sum(s.get("hits") or 0 for s in att), retreats=retreats, frac=frac))

print(f"{'state':12s} tries done deaths hits retreats  row reached (each try)")
tot = collections.Counter()
for st in sorted(rows):
    rs = rows[st]
    tot["tries"] += len(rs)
    tot["done"] += sum(r["done"] for r in rs)
    tot["deaths"] += sum(r["deaths"] for r in rs)
    print(f"{st:12s} {len(rs):5d} {sum(r['done'] for r in rs):4d} {sum(r['deaths'] for r in rs):6d} {sum(r['hits'] for r in rs):4d}"
          f" {sum(r['retreats'] for r in rs):8d}  " + " ".join("-" if r["frac"] is None else f"{r['frac']:.2f}" for r in rs))
print(f"total: {tot['done']}/{tot['tries']} rows done, {tot['deaths']} deaths")
print("deaths by cause:", dict(causes.most_common()))
print("other failures:", dict(fails.most_common(8)))
