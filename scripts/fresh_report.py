#!/usr/bin/env python3
"""Fresh-character route batch table: fresh_report.py TAG... (rows .runs/<tag>_<n>/w0/out/segments.jsonl, campaign.json).

Per seed: WoF kills, Skeletron kills, game clock at the end of each phase (median over runs that got there) against
the WR's splits, editor grants (total and per item), cheat counters, the steps that came up short (results naming
what was missing), and death counts by phase.
"""
import collections, glob, json, re, statistics, sys

# Phase of a segment by its prefix (scripts/campaign_wr.json's naming).
PHASES = [("opening", "o_"), ("desert", "d_"), ("house", "h_"), ("jungle", ("g_gate", "j_")), ("prep", ("x_", "g_topup")),
          ("hell", ("hl_", "w_site", "x_hellevator")), ("skeletron", ("k_",)), ("wof", ("w_",))]
# WR phase lengths (Classic, Sn0wMak3r 48:12; the user's numbers): Skeletron's phase ~13:00, the Wall's ~16-17 min, so
# the way to the hell house ~19 min. Phase lengths here: Skeletron = its kill minus the hell phase's end; the Wall =
# its kill minus Skeletron's (the bones included, as in the WR).
WR = {"hell": 48.2 * 60 - 13 * 60 - 16.5 * 60, "skeletron": 13 * 60, "wof": 16.5 * 60}


def Shield(r):
    """k_dloot got the Cobalt Shield: its own "got" list (the shield is worn at once, so it is not in items_gained)."""
    d = r.get("detail") if isinstance(r.get("detail"), dict) else {}
    return "CobaltShield" in (r.get("items_gained") or {}) or "Cobalt Shield" in (d.get("got") or [])


def phase(seg):
    if seg in ("k_bones", "k_home2"):
        return "bones"
    for name, pre in PHASES:
        if seg.startswith(pre if isinstance(pre, tuple) else (pre,)):
            return name
    return "other"


def mmss(s):
    return "-" if s is None else f"{int(s // 60)}:{int(s % 60):02d}"


def runs(tag):
    for d in sorted(glob.glob(f".runs/{tag}_*/"), key=lambda x: int(re.search(r"_(\d+)/$", x).group(1))):
        try:
            rows = [json.loads(l) for l in open(d + "w0/out/segments.jsonl")]
        except FileNotFoundError:
            continue
        try:
            summ = json.load(open(d + "w0/out/campaign.json"))
        except (FileNotFoundError, json.JSONDecodeError):
            summ = {}
        out = open(d[:-1] + ".out").read() if glob.glob(d[:-1] + ".out") else ""
        yield d.rstrip("/").split("/")[-1], rows, summ, out


def main():
    for tag in sys.argv[1:]:
        n = wof = skel = 0
        ends = collections.defaultdict(list)
        grants = collections.Counter()
        grant_runs = []
        short = collections.Counter()
        deaths = collections.Counter()
        cheats = []
        last = collections.Counter()
        per_run = []
        for name, rows, summ, out in runs(tag):
            n += 1
            won = "defeated: True" in out
            wof += won
            if any(r["segment"] == "k_fight" and r["result"] == "success" for r in rows):
                skel += 1
            end = {}
            for r in rows:
                end[phase(r["segment"])] = r["start_s"] + r["seconds"]
                deaths[phase(r["segment"])] += r.get("deaths", 0)
                res = r["result"]
                if "missing" in res or "money" in res or "short" in res:
                    short[(r["segment"], re.sub(r"\d+", "#", res)[:70])] += 1
            # Skeletron's split: the fight won; the Wall's: its fight won (a run without the kill has no split).
            end.pop("skeletron", None)
            end.pop("wof", None)
            for seg, key in (("k_fight", "skeletron"), ("w_fight", "wof")):
                t = [r["start_s"] + r["seconds"] for r in rows if r["segment"] == seg and r["result"] == "success"]
                if t:
                    end[key] = t[0]
            for k, v in end.items():
                ends[k].append(v)
            per_run.append(end)
            # From the rows (a reload restarts the server and its summary): each step's latest attempt's grants.
            last_g = {}
            for r in rows:
                if r.get("editor_grants") is not None:
                    last_g[r["segment"]] = r["editor_grants"]
            g = collections.Counter()
            for es in last_g.values():
                for e in es:
                    g[e["item"]] += e["n"]
            grants.update(g)
            grant_runs.append(sum(v for k, v in g.items() if k != "Copper"))
            cheats.append(rows[-1].get("cheat_counters", 0) if rows else 0)
            if not won and rows:
                last[(rows[-1]["segment"], rows[-1]["result"][:40])] += 1
        print(f"== {tag}: {n} runs, WoF {wof}/{n}, Skeletron {skel}/{n}, cheat counters {sorted(set(cheats))}")
        print("   phase end (game clock, median of runs that got there; WR splits for Skeletron 13:00, the Wall 16:30):")
        prev = None
        for k in ["opening", "desert", "house", "jungle", "prep", "hell", "skeletron", "bones", "wof"]:
            v = ends.get(k)
            if v:
                med = statistics.median(v)
                print(f"     {k:10s} {len(v):2d} runs  ends median {mmss(med)}  best {mmss(min(v))}")
        print("   phase lengths (median; WR):")
        for k, a in (("hell", None), ("skeletron", "hell"), ("wof", "skeletron")):
            v = [e[k] - (e[a] if a else 0) for e in per_run if k in e and (a is None or a in e)]
            if v:
                med = statistics.median(v)
                print(f"     {k:10s} {len(v):2d} runs  median {mmss(med)}  best {mmss(min(v))}  WR {mmss(WR[k])}  x{med / WR[k]:.1f}")
        # The hell trip, as the WR's (82 s landing to Recall, 2 hits): the hellevator's end to hl_home's end, the hits on the way.
        hell_s, hell_hits = [], []
        for name, rows, summ, out in runs(tag):
            hv = [r for r in rows if r["segment"] == "x_hellevator"]
            home = [r for r in rows if r["segment"] == "hl_home" and r["result"] == "success"]
            if hv and home:
                hell_s.append(home[-1]["start_s"] + home[-1]["seconds"] - (hv[-1]["start_s"] + hv[-1]["seconds"]))
                hell_hits.append(sum(r["hits"] for r in rows if r["segment"] in ("w_site", "hl_house", "hl_guide", "hl_home")))
        # Where the hell trip's time goes (trace samples are 0.5 s; hl_house's mode starts with its phase).
        cats = collections.Counter()
        for name, rows, summ, out in runs(tag):
            for t in glob.glob(f".runs/{name}/w0/out/trace-*-w_site.jsonl") + glob.glob(f".runs/{name}/w0/out/trace-*-hl_house.jsonl") \
                    + glob.glob(f".runs/{name}/w0/out/trace-*-hl_guide.jsonl") + glob.glob(f".runs/{name}/w0/out/trace-*-hl_home.jsonl"):
                for l in open(t):
                    m = json.loads(l).get("mode")
                    if m is None:
                        continue
                    ph, _, sub = m.partition(":")
                    if m.startswith("fight") or sub.startswith("fight"):
                        cats["fight"] += 0.5
                    elif ph in ("Craft",):
                        cats["craft"] += 0.5
                    elif ph in ("Build", "Shell", "Unshell", "Spawn"):
                        cats["build"] += 0.5
                    elif ph in ("Vent", "Recall", "Walk", "Plug"):
                        cats["home"] += 0.5
                    elif any(k in m for k in ("Bridge", "bridge", "Pillar", "pillar")):
                        cats["bridge"] += 0.5
                    else:
                        cats["travel"] += 0.5
        if cats:
            tot = sum(cats.values())
            print("   hell trip time by kind (all runs, attempts included): " + ", ".join(f"{k} {mmss(v)} ({100 * v / tot:.0f}%)" for k, v in cats.most_common()))
        # The second descent (w_hell: from home down to the hell house after the bones), its own split.
        desc = [(r["seconds"], r["hits"]) for name, rows, summ, out in runs(tag) for r in rows if r["segment"] == "w_hell" and r["result"] == "success"]
        if desc:
            print(f"   second descent (w_hell, successful attempts): {len(desc)}, median {mmss(statistics.median(d[0] for d in desc))}, best {mmss(min(d[0] for d in desc))}, hits median {statistics.median(d[1] for d in desc)}")
        if hell_s:
            print(f"   hell trip (landing to recall; WR 82 s, 2 hits): {len(hell_s)} runs, median {mmss(statistics.median(hell_s))}, best {mmss(min(hell_s))}, hits median {statistics.median(hell_hits)}")
        # The dungeon loot run (k_dloot): the Cobalt Shield per run, and the trip-2 deaths (the w_ steps) with and without it.
        shield = {True: [0, 0], False: [0, 0]}
        dl = 0
        for name, rows, summ, out in runs(tag):
            if not any(r["segment"] == "k_dloot" for r in rows):
                continue
            dl += 1
            has = any(Shield(r) for r in rows if r["segment"] == "k_dloot")
            trip2 = [r for r in rows if r["segment"].startswith("w_")]
            if trip2:
                shield[has][0] += 1
                shield[has][1] += sum(r.get("deaths", 0) for r in trip2)
        if dl:
            got = sum(1 for name, rows, summ, out in runs(tag) if any(Shield(r) for r in rows if r["segment"] == "k_dloot"))
            print(f"   Cobalt Shield: {got} of {dl} runs that ran k_dloot; trip-2 deaths per run with it {shield[True][1] / max(1, shield[True][0]):.1f} ({shield[True][0]} runs), "
                  f"without {shield[False][1] / max(1, shield[False][0]):.1f} ({shield[False][0]} runs)")
        print(f"   deaths by phase: {dict(deaths)}")
        print(f"   editor grants: {dict(grants)} (items per run: {grant_runs})")
        print("   short steps:")
        for (seg, res), c in short.most_common(12):
            print(f"     {c:2d}  {seg}: {res}")
        print("   unfinished runs ended at:")
        for (seg, res), c in last.most_common(8):
            print(f"     {c:2d}  {seg}: {res}")


if __name__ == "__main__":
    main()
