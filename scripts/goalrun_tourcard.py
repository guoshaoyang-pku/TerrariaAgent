#!/usr/bin/env python3
"""The chest tour's stop lists as a task card of learn_goal (scripts/learn_goal_card_tour.json): every stop of
scripts/chain_c.json's t_before.tour is a single target of the card, priced by the gold it paid in the round-1 tour runs
(the median shop value of what the stop put in the bag over the visits that opened it, all arms) times a number of
seconds per gold; a stop no run opened gets the median of its world's other stops. No kind has a price of its own, so
the card holds the listed stops only. Every stop is listed under both chest tile kinds (Containers, Containers2: the list
does not say which tile a stop's chest is), so the server's hello counts one unmatched entry a stop.

    python3 scripts/goalrun_tourcard.py RUNS_JSONL [--s-per-gold 47] [--out scripts/learn_goal_card_tour.json]
RUNS_JSONL: the tour builder's extract (scratchpad tour3/runs.jsonl). 47 s a gold = 60 / 1.28, the scripted tour's own
rate with spawns on (arm A: 1.28 gold a minute)."""
import argparse
import json
import statistics as st
from collections import defaultdict
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
ap = argparse.ArgumentParser()
ap.add_argument("runs")
ap.add_argument("--s-per-gold", type=float, default=47.0)
ap.add_argument("--radius", type=int, default=1300)
ap.add_argument("--budget", type=int, default=400)
ap.add_argument("--out", default=str(ROOT / "scripts" / "learn_goal_card_tour.json"))
a = ap.parse_args()

route = json.loads((ROOT / "scripts" / "chain_c.json").read_text())
tour = next(s for s in route["segments"] if s.get("name") == "t_before")["tour"]
vals = defaultdict(list)
for line in open(a.runs):
    r = json.loads(line)
    if r["arm"] == "pre" or r.get("missing"):
        continue
    for row in r["rows"]:
        if row["segment"] != "t_before":
            continue
        for s in (row.get("detail") or {}).get("stops", []):
            if s["modes"].get("open", 0) > 0:
                vals[(str(r["seed"]),) + tuple(s["at"])].append(s["value"] / 1e4)
targets, gold, guessed = {}, {}, {}
for seed, stops in tour.items():
    known = [st.median(vals[(seed, x, y)]) for x, y, _ in stops if vals.get((seed, x, y))]
    targets[seed], gold[seed], guessed[seed] = [], [], []
    for x, y, leg in stops:
        v = vals.get((seed, x, y))
        g = st.median(v) if v else st.median(known)
        if not v:
            guessed[seed].append([x, y])
        gold[seed].append([x, y, round(g, 2), leg])
        for kind in ("Containers", "Containers2"):
            targets[seed].append({"x": x, "y": y, "kind": kind, "price": round(g * a.s_per_gold, 1)})
card = {
    "_doc": "Task card of learn_goal for the route starts against the scripted chest tour (made by scripts/goalrun_tourcard.py): the targets are the tour's own stops (scripts/chain_c.json, t_before.tour, by world seed), each priced gold x s_per_gold seconds, where gold is the median shop value the stop paid in the round-1 tour runs (stops in `guessed` were never opened there: the median of their world's stops). No kind has a price, so nothing else is on the card; every stop is listed under both chest tile kinds (the hello's `unmatched` is then one a stop). The start is the checkpoint's own place (no teleport), the budget 400 game seconds. Run with BOSSPILOT_GOAL_HALF=1300 so every stop's table covers the start. A chest is had when the body is inside the game's interaction reach of it; it is never opened.",
    "s_per_gold": a.s_per_gold,
    "gold": gold,
    "guessed": guessed,
    "kinds": {},
    "targets": targets,
    "radius": a.radius,
    "budget_s": a.budget,
    "life_floor": 40,
    "start": "route",
    "locked": False,
    "spend": [],
    "death_s": 30,
}
Path(a.out).write_text(json.dumps(card, indent=1) + "\n")
print(a.out, {s: len(t) // 2 for s, t in targets.items()}, "guessed", guessed)
