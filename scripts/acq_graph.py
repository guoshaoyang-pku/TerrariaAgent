#!/usr/bin/env python3
"""Acquisition graph over the game's own tables (the dump of step dump_graph: mod/BossPilot/Learn/GraphDump.cs,
scripts/dump_graph.json). Backward chaining from a wanted item: craft (sub-recipes, stations), buy (shop, conditions,
copper), drop (NPC, chance, Bestiary tags), open (bags and crates), chest (share of chests of a kind and depth band,
from generated worlds), mine (tile, smallest pickaxe), shimmer. Every option carries a `cost` in raw units (copper,
kills, chests, tiles, crafts): data for a planner, no seconds.

  python3 scripts/acq_graph.py want LesserHealingPotion 15 [--depth 3] [--top 3] [--json]
  python3 scripts/acq_graph.py chests tiny='D/chests/tiny/*.json' normal='D/chests/normal/*.json'   # writes chest_stats.json
  python3 scripts/acq_graph.py validate scripts/campaign_wr.json
--data DIR holds graph.json, chest_stats.json and route_log.json (default .runs/graph)."""
import argparse
import glob
import json
import math
import random
from collections import defaultdict
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
BUY_STEPS = {"buy_dynamite": ("Demolitionist", "Dynamite")}  # route step type -> (shop NPC, default item)


class Graph:
    def __init__(self, data):
        g = json.loads((data / "graph.json").read_text())
        self.items, self.tiles, self.npcs, self.groups = g["items"], g["tiles"], g["npcs"], g["groups"]
        self.recipes, self.buy, self.drop, self.bag, self.mine, self.placers, self.shimmer, self.chest = (defaultdict(list) for _ in range(8))
        self.uses = defaultdict(int)
        for r in g["recipes"]:
            self.recipes[r["result"]].append(r)
            for i in r["ingredients"]:
                self.uses[i[0]] += 1
        for s in g["shops"]:
            for e in s["entries"]:
                self.buy[e["item"]].append({**e, "shop": s["shop"], "npc": s["npc"]})
        for d in g["drops"]:
            self.drop[d["item"]].append(d)
        for d in g["bag_drops"]:
            self.bag[d["item"]].append(d)
        for name, t in g["tiles"].items():
            for it, frame in [(t.get("drop"), None), (t.get("drop2"), None)] + [(v, k) for k, v in t.get("drop_by_frame", {}).items()]:
                if it and not any(m["tile"] == name for m in self.mine[it]):
                    self.mine[it].append({"tile": name, "frame": frame, **{k: t[k] for k in ("min_pick", "axe", "hammer") if k in t}})
        for name, it in g["items"].items():
            if "createTile" in it:
                self.placers[it["createTile"]].append(name)
            if "shimmer_to" in it:
                self.shimmer[it["shimmer_to"]].append(name)
        stats = data / "chest_stats.json"
        for label, s in (json.loads(stats.read_text()).items() if stats.exists() else []):
            for group, row in [kv for by in s["by"].values() for kv in by.items()]:
                for it, (share, stack) in row["items"].items():
                    self.chest[it].append({"set": label, "chest": group, "n": row["n"], "share": share, "mean_stack": stack})

    def loop(self, item, r):
        """A recipe that only turns a product of the item back into it (Glass from Glass Wall): the ingredient is itself
        made from the item, and the item is the base of the two (the ingredient of more recipes)."""
        return any(any(i[0] == item for i in q["ingredients"]) and self.uses[item] >= self.uses[i2[0]] for i2 in r["ingredients"] for q in self.recipes[i2[0]])

    def options(self, item, count, depth, top, path=()):
        out, loops = [], [r for r in self.recipes[item] if self.loop(item, r)]
        for r in [r for r in self.recipes[item] if r not in loops]:
            times = -(-count // r["count"])
            o = {"how": "craft", "times": times, "makes": r["count"], "stations": r["stations"], "conditions": r["conditions"], "cost": {"crafts": times}}
            if depth > 0 and item not in path:
                sub = lambda it, n, grp=(): {"want": it, "count": n, "any_of": [self.groups[str(x)]["name"] for x in grp],
                                             "options": self.options(it, n, depth - 1, top, path + (item,))}
                o["needs"] = [sub(i, n * times, grp) for i, n, grp in r["ingredients"]]
                o["needs"] += [{**sub(self.placers[t][0], 1), "station": t, "also_placed_by": self.placers[t][1:1 + top]} for t in r["stations"] if self.placers[t]]
            out.append(o)
        if loops:  # recipes that only turn the item's own products back into it
            out.append({"how": "uncraft", "from": [r["ingredients"][0][0] for r in loops][:top], "recipes": len(loops), "cost": {"crafts": count}})
        for e in sorted(self.buy[item], key=lambda e: e["price"]):
            out.append({"how": "buy", "shop": e["shop"], "conditions": e["conditions"], "each": e["price"], "currency": e["currency"],
                        "cost": {"copper" if e["currency"] < 0 else f"currency{e['currency']}": e["price"] * count}})
        for how, table in (("drop", self.drop), ("open", self.bag)):
            best = {}
            for d in table[item]:  # one row per display name and condition set, the best rate among its variants
                rate, npc = d["chance"] * (d["min"] + d["max"]) / 2, self.npcs.get(d["from"], {})
                o = {"how": how, "from": npc.get("name", d["from"]), "chance": round(d["chance"], 5), "stack": [d["min"], d["max"]], "conditions": d["conditions"],
                     "where": npc.get("where", []), "cost": {"kills": round(count / rate, 1), "hp": round(count / rate * npc["life"])} if npc else {"opened": round(count / rate, 1)}}
                k = (o["from"], tuple(d["conditions"]))
                if k not in best or o["cost"].get("kills", o["cost"].get("opened")) < best[k]["cost"].get("kills", best[k]["cost"].get("opened")):
                    best[k] = o
            out += sorted(best.values(), key=lambda o: (bool(o["conditions"]), o["cost"].get("hp", o["cost"].get("opened"))))
        for c in sorted((c for c in self.chest[item] if c["n"] >= 10), key=lambda c: -c["share"] * c["mean_stack"]):
            out.append({"how": "chest", **c, "cost": {"chests": round(count / (c["share"] * c["mean_stack"]), 1)}})
        out += [{"how": "mine", **m, "cost": {"tiles": count}} for m in self.mine[item]]
        out += [{"how": "shimmer", "from": s, "cost": {"shimmered": count}} for s in self.shimmer[item]]
        kept, n = [], defaultdict(int)
        for o in out:  # at most `top` options of a kind; the last one says how many more the tables hold
            n[o["how"]] += 1
            if n[o["how"]] <= top:
                kept.append(o)
            else:
                next(k for k in reversed(kept) if k["how"] == o["how"])["more"] = n[o["how"]] - top
        return kept

    def show(self, need, ind="", done=None):
        done = set() if done is None else done
        grp = f" (or any of: {', '.join(need['any_of'])})" if need.get("any_of") else ""
        again = need["want"] in done
        st = f" [station {need['station']}{', also placed by ' + ', '.join(need['also_placed_by']) if need.get('also_placed_by') else ''}]" if need.get("station") else ""
        print(f"{ind}{need['count']} {need['want']}{grp}{st}" + ("" if need["options"] else "   -- NO SOURCE in the tables") + ("   (sources above)" if again else ""))
        if all("needs" in o for o in need["options"] if o["how"] == "craft"):  # cut by --depth: shown in full the next time
            done.add(need["want"])
        for o in [] if again else need["options"]:
            f = {k: v for k, v in o.items() if k not in ("how", "needs", "cost") and v not in ([], 0, None)}
            print(f"{ind}  - {o['how']} {json.dumps(f, ensure_ascii=False)} cost={json.dumps(o['cost'])}")
            for n in o.get("needs", []):
                self.show(n, ind + "      ", done)

    def raw(self, item, seen):
        """Raw materials under an item: what the first non-loop recipes bottom out in, with the kinds of source each has."""
        rs = [r for r in self.recipes[item] if not self.loop(item, r)]
        if not rs or item in seen:
            return {item: sorted({o["how"] for o in self.options(item, 1, 0, 1)} - {"craft"})}
        out = {}
        for i in [x[0] for x in rs[0]["ingredients"]] + [self.placers[t][0] for t in rs[0]["stations"] if self.placers[t]]:
            out.update(self.raw(i, seen | {item}))
        return out


def chest_stats(files, items):
    by = {"kind/band": defaultdict(lambda: {"n": 0, "coins": 0, "sell": 0, "items": defaultdict(lambda: [0, 0]), "worlds": defaultdict(lambda: [0, 0])}),
          "kind/band/wall": None}
    by["kind/band/wall"] = defaultdict(by["kind/band"].default_factory)
    for f in files:
        d = json.loads(Path(f).read_text())
        for c in d["chests"]:
            sell = sum(items[i]["value"] // 5 * n for i, n in c["items"])
            coins = sum(items[i]["value"] // 5 * n for i, n in c["items"] if i.endswith("Coin"))
            for key, groups in by.items():
                g = groups["/".join(str(c[k]) for k in key.split("/"))]
                g["n"] += 1; g["coins"] += coins; g["sell"] += sell
                w = g["worlds"][d["world"]["seed"]]; w[0] += 1; w[1] += sell
                for i, n in c["items"]:
                    g["items"][i][0] += 1; g["items"][i][1] += n
    for groups in by.values():
        for g in groups.values():
            g["coins"] = round(g["coins"] / g["n"]); g["sell"] = round(g["sell"] / g["n"])
            g["items"] = {i: [round(k / g["n"], 4), round(s / k, 2)] for i, (k, s) in sorted(g["items"].items(), key=lambda kv: -kv[1][0])}
            g["worlds"] = list(g["worlds"].values())
    return {"worlds": len(files), "chests": sum(g["n"] for g in by["kind/band"].values()), "by": by}


def compare(a, b, la, lb, min_n=30):
    """Loot per (kind, band): mean sell value with a 95% interval of the difference resampled by world, and item shares (two-proportion z)."""
    rng, flagged, tested = random.Random(0), [], 0
    boot = lambda ws: (lambda s: sum(w[1] for w in s) / max(1, sum(w[0] for w in s)))([rng.choice(ws) for _ in ws])
    print(f"{'chest kind/band':34} n_{la:6} n_{lb:6} sell_{la:6} sell_{lb:6} diff [95% by world]      coins_{la:6} coins_{lb:6} items |z|>3")
    for k in sorted(set(a) & set(b), key=lambda k: -a[k]["n"]):
        x, y = a[k], b[k]
        if min(x["n"], y["n"]) < min_n:
            continue
        ds = sorted(boot(x["worlds"]) - boot(y["worlds"]) for _ in range(1000))
        zs = []
        for it in set(x["items"]) | set(y["items"]):
            p, q = x["items"].get(it, [0])[0], y["items"].get(it, [0])[0]
            pool = (p * x["n"] + q * y["n"]) / (x["n"] + y["n"])
            if max(p, q) >= 0.02 and 0 < pool < 1:
                zs.append(((p - q) / math.sqrt(pool * (1 - pool) * (1 / x["n"] + 1 / y["n"])), it, p, q))
        tested += len(zs)
        bad = [z for z in zs if abs(z[0]) > 3]
        flagged += [(k, *z) for z in bad]
        print(f"{k:34} {x['n']:8} {y['n']:8} {x['sell']:11} {y['sell']:11} {x['sell'] - y['sell']:+7} [{ds[25]:+.0f}, {ds[974]:+.0f}] {x['coins']:12} {y['coins']:12} {len(zs):5} {len(bad):3}")
    print(f"item shares tested: {tested} (kind/band groups with n >= {min_n} in both, share >= 2% in either); |z| > 3: {len(flagged)}")
    for k, z, it, p, q in sorted(flagged, key=lambda f: -abs(f[1])):
        print(f"  {k}: {it} share {la} {p:.3f} vs {lb} {q:.3f} (z {z:+.1f})")


def validate(g, route, log):
    segs = json.loads(Path(route).read_text())["segments"]
    seen = defaultdict(dict)  # item -> {station: rows in real runs}
    for item, station, n in log.get("crafted", []):
        seen[item][station] = n
    ok = miss = 0
    print("craft steps (covered = the dump has a recipe for every alternative, with the station real runs logged):")
    for s in [s for s in segs if s["type"] == "craft"]:
        notes, good = [], True
        for alt in s["item"].split("|"):
            rs = g.recipes[alt]
            used = [st for st in seen.get(alt, {}) if any(sorted(r["stations"]) == sorted(filter(None, st.split("+"))) for r in rs)]
            lost = [st for st in seen.get(alt, {}) if st not in used]
            good &= bool(rs) and not lost
            notes.append(f"{alt}: {len(rs)} recipes" + (f", logged at '{'+'.join(used)}' x{sum(seen[alt][u] for u in used)}" if used else ", not in the run log")
                         + (f", NOT FOUND station {lost}" if lost else ""))
        ok += good; miss += not good
        print(f"  {'covered' if good else 'MISSING':8} {s['name']:12} {'; '.join(notes)}")
    pairs = [(i, st) for i in seen for st in seen[i]]
    hit = [p for p in pairs if any(sorted(r["stations"]) == sorted(filter(None, p[1].split("+"))) for r in g.recipes[p[0]])]
    print(f"craft steps covered {ok}, missing {miss}; (item, station) pairs real runs crafted, intermediates included: {len(hit)} of {len(pairs)} in the dump"
          + (f"; missing {sorted(set(pairs) - set(hit))}" if len(hit) < len(pairs) else ""))
    print("buy steps:")
    for s in [s for s in segs if s["type"] in BUY_STEPS]:
        npc, default = BUY_STEPS[s["type"]]
        item = s.get("item", default)
        e = [e for e in g.buy[item] if e["npc"] == npc]
        paid = sorted({b[2] for b in log.get("bought", []) if b[0] == s["name"]})
        print(f"  {'covered' if e else 'MISSING':8} {s['name']:12} {item} from {npc}: " + (f"table price {e[0]['price']} copper, conditions {e[0]['conditions']}" if e else "no entry") + f"; paid in real runs {paid or 'no rows'}")
    raw = {}
    for s in segs:
        for alt in (s.get("item") or "").split("|") if s["type"] == "craft" else list(s.get("items", {})) if s["type"] == "hunt" else [s["item"]] if s["type"] in ("plants", "dig") else []:
            raw.update(g.raw(alt, frozenset()))
    print("raw materials under the route's crafts and its hunt/plants/dig steps, with the kinds of source the tables give:")
    for it, kinds in sorted(raw.items(), key=lambda kv: (bool(kv[1]), kv[0])):
        print(f"  {it:22} {', '.join(kinds) or 'NO SOURCE in the tables'}")


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("cmd", choices=["want", "chests", "validate"])
    ap.add_argument("args", nargs="*")
    ap.add_argument("--data", type=Path, default=ROOT / ".runs" / "graph")
    ap.add_argument("--depth", type=int, default=3)
    ap.add_argument("--top", type=int, default=3)
    ap.add_argument("--json", action="store_true")
    a = ap.parse_args()
    if a.cmd == "chests":
        items = json.loads((a.data / "graph.json").read_text())["items"]
        sets = {x.split("=")[0]: chest_stats(sorted(glob.glob(x.split("=", 1)[1])), items) for x in a.args}
        (a.data / "chest_stats.json").write_text(json.dumps(sets))
        for label, s in sets.items():
            print(f"{label}: {s['worlds']} worlds, {s['chests']} chests, {len(s['by']['kind/band'])} kind/band groups")
        (la, x), (lb, y) = list(sets.items())[:2]
        compare(x["by"]["kind/band"], y["by"]["kind/band"], la, lb)
        return
    g = Graph(a.data)
    if a.cmd == "validate":
        log = a.data / "route_log.json"
        return validate(g, a.args[0], json.loads(log.read_text()) if log.exists() else {})
    item, count = a.args[0], int(a.args[1]) if len(a.args) > 1 else 1
    if item not in g.items:
        raise SystemExit(f"unknown item {item} (internal names, e.g. LesserHealingPotion)")
    need = {"want": item, "count": count, "options": g.options(item, count, a.depth, a.top)}
    print(json.dumps(need, indent=1)) if a.json else g.show(need)


if __name__ == "__main__":
    main()
