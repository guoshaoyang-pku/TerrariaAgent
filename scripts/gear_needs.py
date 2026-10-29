#!/usr/bin/env python3
"""What gear each boss plan needs, from runs with random period gear (--loadout random_stage).

For every boss, splits the attempts by whether the kit had wings, by the weapon's nominal
DPS (damage x 60 / use time, before defense, crits and buffs) and by the weapon itself (with
--weapons), and prints the win rate in each group. A group that keeps losing where another
wins is a requirement of that plan: the gap a tactic router should report (or fill) before
the fight. The main weapon is the first one in the snapshot that is not a throwable (the
Eater's kit lists its grenades first), as RandomLoadout picks it.

Usage:
    python3 scripts/gear_needs.py cc_rand3 [more runs]
    python3 scripts/gear_needs.py --json configs/gear_needs.json cc_rand3
"""

import argparse
import collections
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
RUNS = ROOT / ".runs"
BANDS = [0, 60, 120, 240, 480, 1e9]
# Consumable throwables a kit carries beside its main weapon (the snapshot does not mark them).
THROWN = {"Grenade", "Sticky Grenade", "Bouncy Grenade", "Beenade", "Bomb", "Dynamite", "Spiky Ball", "Throwing Knife", "Shuriken"}


def attempts(runs):
    for run in runs:
        for f in sorted((RUNS / run).glob("w*/out/results.jsonl")):
            for line in f.read_text().splitlines():
                r = json.loads(line)
                g = r.get("gear") or {}
                w = next((w for w in g.get("Weapons") or [] if w.get("Name") not in THROWN), {})
                dps = (w.get("Damage") or 0) * 60 / max(1, w.get("UseTime") or 60)
                yield {
                    "boss": r["boss"], "win": r["result"] == "victory", "wings": (g.get("WingFlyTime") or 0) > 0,
                    "dps": dps, "weapon": w.get("Name"), "life": g.get("Life"), "defense": g.get("Defense"),
                }


def band(dps):
    for lo, hi in zip(BANDS, BANDS[1:]):
        if lo <= dps < hi:
            return f"{lo:g}-{hi:g}" if hi < 1e9 else f"{lo:g}+"
    return "?"


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("runs", nargs="+")
    ap.add_argument("--json", help="also write the table as JSON here")
    ap.add_argument("--weapons", action="store_true", help="also print the win rate per main weapon")
    a = ap.parse_args()
    by = collections.defaultdict(list)
    for x in attempts(a.runs):
        by[x["boss"]].append(x)
    out = {}
    for boss, xs in sorted(by.items()):
        rate = lambda ys: f"{sum(y['win'] for y in ys)}/{len(ys)}"
        wings = {k: rate([y for y in xs if y["wings"] == k]) for k in (True, False) if any(y["wings"] == k for y in xs)}
        dps = {}
        for y in xs:
            dps.setdefault(band(y["dps"]), []).append(y)
        dps = {k: rate(v) for k, v in sorted(dps.items(), key=lambda kv: float(kv[0].split("-")[0].rstrip("+")))}
        weapons = {}
        for y in xs:
            weapons.setdefault(y["weapon"] or "?", []).append(y)
        weapons = {k: rate(v) for k, v in sorted(weapons.items(), key=lambda kv: (-sum(y["win"] for y in kv[1]) / len(kv[1]), kv[0]))}
        out[boss] = {"all": rate(xs), "wings": {str(k).lower(): v for k, v in wings.items()}, "dps": dps, "weapons": weapons}
        print(f"{boss:18} all {rate(xs):6} | wings {wings.get(True, '-'):6} no wings {wings.get(False, '-'):6} | dps " +
              "  ".join(f"{k}:{v}" for k, v in dps.items()))
        if a.weapons:
            print(" " * 19 + "weapons " + "  ".join(f"{k}:{v}" for k, v in weapons.items()))
    if a.json:
        Path(a.json).write_text(json.dumps(out, ensure_ascii=False, indent=2) + "\n")


if __name__ == "__main__":
    main()
