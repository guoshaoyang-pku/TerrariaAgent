#!/usr/bin/env python3
"""Pick a way to fight a boss from the tactic catalog (configs/router.json), the gear at hand
and the harness record.

For each tactic of the boss: check its needs against a gear snapshot (the `gear` object every
result row carries, Common/Loadout.cs), and look up its record at this difficulty in the runs
the catalog names. The pick is the feasible tactic with the best win rate, then the shortest
median time; every tactic that would do better but is not feasible is listed with what it lacks
and what it needs built. This is the data a top-level router (an LLM, or the campaign) decides
from; it never fights.

Usage:
    python3 scripts/route.py plantera master gear.json
    python3 scripts/route.py plantera classic --run mc_reg_void --scenario pl_jungle_enclosed
        (takes the gear of that scenario's first attempt in that run)
"""

import argparse
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from run_stats import RUNS, rows_of  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent


def lacks(needs, gear):
    weapons = [w.get("Name") for w in gear.get("Weapons") or []]
    out = []
    if needs.get("weapon_any") and not any(n in weapons for n in needs["weapon_any"]):
        out.append("one of: " + ", ".join(needs["weapon_any"]))
    if needs.get("minecart") and not gear.get("Minecart"):
        out.append("a minecart")
    if needs.get("wings") and not (gear.get("WingFlyTime") or 0) > 0:
        out.append("wings")
    if needs.get("min_dps"):
        w = (gear.get("Weapons") or [{}])[0]
        dps = (w.get("Damage") or 0) * 60 / max(1, w.get("UseTime") or 60)
        if dps < needs["min_dps"]:
            out.append(f"a weapon of {needs['min_dps']}+ nominal DPS (has {dps:.0f})")
    return out


def record(tactic, difficulty):
    wins = n = 0
    times = []
    for run in tactic.get("runs", {}).get(difficulty, []):
        if not (RUNS / run).exists():
            continue
        for r in rows_of(run):
            if r["base"] != tactic["scenario"] or (r["tactic"] or "") != tactic["tactic"]:
                continue
            wins += r["wins"]
            n += r["attempts"]
            if r["median_s"] != "":
                times.append(r["median_s"])
    return wins, n, (sorted(times)[len(times) // 2] if times else None)


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("boss")
    ap.add_argument("difficulty", choices=["classic", "expert", "master"])
    ap.add_argument("gear", nargs="?", help="gear snapshot JSON file")
    ap.add_argument("--run")
    ap.add_argument("--scenario")
    a = ap.parse_args()
    if a.gear:
        gear = json.loads(Path(a.gear).read_text())
    elif a.run and a.scenario:
        gear = next(json.loads(l)["gear"] for f in sorted((RUNS / a.run).glob("w*/out/results.jsonl"))
                    for l in f.read_text().splitlines() if json.loads(l)["scenario"] == a.scenario)
    else:
        sys.exit("give a gear file, or --run and --scenario")
    catalog = json.loads((ROOT / "configs" / "router.json").read_text())["bosses"]
    if a.boss not in catalog:
        sys.exit(f"no tactics catalogued for {a.boss}: the boss's own plan with whatever it carries")
    rows = []
    for t in catalog[a.boss]:
        wins, n, med = record(t, a.difficulty)
        needs = {**t.get("needs", {}), **t.get("needs_by_difficulty", {}).get(a.difficulty, {})}
        rows.append({"id": t["id"], "lacks": lacks(needs, gear), "wins": wins, "n": n,
                     "rate": wins / n if n else 0.0, "median_s": med, "build": t.get("build", "")})
    rows.sort(key=lambda r: (-r["rate"], r["median_s"] if r["median_s"] is not None else 1e9))
    pick = next((r for r in rows if not r["lacks"]), None)
    for r in rows:
        tag = "PICK" if r is pick else ("ok" if not r["lacks"] else "lacks " + "; ".join(r["lacks"]))
        med = f"{r['median_s']:.0f} s" if r["median_s"] is not None else "-"
        print(f"{r['id']:16} {r['wins']}/{r['n']:<3} median {med:>6}  {tag}")
    better = [r for r in rows if r["lacks"] and (pick is None or r["rate"] > pick["rate"] or
              (r["rate"] == pick["rate"] and (r["median_s"] or 1e9) < (pick["median_s"] or 1e9)))]
    for r in better:
        print(f"\nto use {r['id']}: get {'; '.join(r['lacks'])}. Build: {r['build']}")


if __name__ == "__main__":
    main()
