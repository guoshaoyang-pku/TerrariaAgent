#!/usr/bin/env python3
"""Skeletron fight table from fight-only runs: sk_pool.py TAG... (rows .runs/<tag>_<checkpoint>_<rep>/w0/out/segments.jsonl)."""
import collections, glob, json, re, sys

st = collections.defaultdict(lambda: collections.Counter())
for tag in sys.argv[1:]:
    for d in glob.glob(f".runs/{tag}_*/"):
        cp = re.sub(rf"^\.runs/{tag}_(.*)_\d+/$", r"\1", d)
        try:
            rows = [json.loads(l) for l in open(d + "w0/out/segments.jsonl")]
        except FileNotFoundError:
            st[(tag, cp)]["missing"] += 1
            continue
        f = [r for r in rows if r["segment"] == "k_fight"]
        if not f:
            st[(tag, cp)]["no fight"] += 1
            continue
        r = f[-1]
        det = r.get("detail") or {}
        key = "win" if r["result"] == "success" else ("died before the plan" if not det.get("plan") else "lost")
        st[(tag, cp)][key] += 1
        st[(tag, cp)]["_n"] += 1
for k in sorted(st):
    c = st[k]
    print(f"{k[0]:6s} {k[1]:14s} n {c['_n']:2d} win {c['win']:2d} lost {c['lost']:2d} pre-plan deaths {c['died before the plan']:2d} other {c['no fight'] + c['missing']}")
