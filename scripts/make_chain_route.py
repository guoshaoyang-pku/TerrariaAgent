#!/usr/bin/env python3
"""The explosive chain route from a tour route (make_tour_route.py): no bed in hell, heals and the bucket bought, shopping split.
Goal for now is a complete run, not the clock (route budget, "Chain first"). `--sticks` is what the first shop buys for the hellevator;
the rest stays coins for k_sticks after hell, as the WR's two purchases. `--rim` feeds the shaft from the surface rim.
    python3 scripts/make_chain_route.py --from scripts/tour_j.json --sticks 30 --rim --out scripts/chain_a.json
"""
import argparse
import json
from pathlib import Path

DROP = {"x_webs", "x_mush", "x_gel", "x_sand", "x_plat", "x_potions", "hl_ore", "hl_webs", "x_kit_bed"}


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--from", dest="src", required=True)
    ap.add_argument("--sticks", type=int, default=30)
    ap.add_argument("--rim", action="store_true")
    ap.add_argument("--skeletron", type=int, default=30)
    ap.add_argument("--tactic")
    ap.add_argument("--pit", type=int, default=0, help="rows of shaft for Skeletron's pit volleys (0: none)")
    ap.add_argument("--gap", type=int, default=0, help="with --pit: stands with a pile hole this many columns either side (Bosses.SkeletronHoles)")
    ap.add_argument("--kit", help="harness only: a harness_kit target after k_go, e.g. dyn40 (the Skeletron bench)")
    ap.add_argument("--attempts", default="", help="step=n,... retries per step")
    ap.add_argument("--out", required=True)
    a = ap.parse_args()
    tries = {k: int(v) for k, v in (t.split("=") for t in a.attempts.split(",") if t)}
    r = json.load(open(a.src))
    r["flags"]["no_bed"] = True
    r["flags"]["chain_first"] = a.rim
    # Life Crystals are no longer urgent (user, 2026-11-05): no detour for them; life at each fight stays in the rows.
    r["flags"]["shaft_crystals"] = False
    # No rim: the pick digs and every stick stays for Skeletron and the Wall (g1: 11/14 hl_row by pick against 7/13 by rim feed).
    r["flags"]["pick_shaft"] = not a.rim
    seg = []
    for s in r["segments"]:
        if s["name"] in DROP:
            continue
        if s["name"] == "x_dynamite":
            s["count"] = a.sticks
        if s["name"] == "hl_house":
            s.pop("items", None)
        if s["name"] in tries:
            s["attempts"] = tries[s["name"]]
        if a.tactic and s["name"] == "k_fight":
            s["tactic"] = a.tactic
        seg.append(s)
        if s["name"] == "x_grenades":
            seg.append({"name": "x_shop", "type": "shop", "target": "Merchant", "items": {"LesserHealingPotion": 15}, "max_seconds": 180,
                        "optional": True, "attempts": 1, "_why": "bought in place of x_mush, x_gel, x_sand and x_potions (route budget, stage 3), after x_grenades has sold the junk (g1: 39 copper to 6 silver at the old spot); no Empty Bucket in his stock"})
        if s["name"] == "k_go":
            if a.kit:
                seg.append({"name": "k_hkit", "type": "harness_kit", "target": a.kit, "count": 0})
            if a.pit:
                seg.append({"name": "k_pit", "type": "sk_pit", "count": a.pit, "target": "brick" if a.gap < 0 else str(a.gap) if a.gap else None, "max_seconds": 360, "optional": True, "attempts": 1,
                            "_why": "the shaft Skeletron's volleys drop into (Bosses.SkeletronPit): the WR's ledge turned upside down"})
        if s["name"] == "k_home" and a.skeletron:
            seg.append({"name": "k_sticks", "type": "buy_dynamite", "count": a.skeletron, "sell": ["auto"], "max_seconds": 240, "optional": True, "attempts": 1,
                        "_why": "the WR's second purchase, home from hell (~72 sticks): what the first shop left in coins, before Skeletron"})
    r["segments"] = seg
    Path(a.out).write_text(json.dumps(r, ensure_ascii=False, indent=1) + "\n")
    print(a.out, len(seg), "segments")


if __name__ == "__main__":
    main()
