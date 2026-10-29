#!/usr/bin/env python3
"""Generate the knowledge base's data tables (docs/kb/generated/*.md) from docs/kb/data/*.jsonl.

Every number in these tables comes from the kernel dump (scripts/dump_game_data.py), so they can be
regenerated after a game update instead of being edited by hand.

Usage:
    python3 scripts/kb_tables.py
"""

import json
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
DATA = ROOT / "docs" / "kb" / "data"
OUT = ROOT / "docs" / "kb" / "generated"

# Bosses in progression order: (label, NPC ids whose stats matter, summon item names).
BOSSES = [
    ("史莱姆王", [50], ["Slime Crown"]),
    ("克苏鲁之眼", [4], ["Suspicious Looking Eye"]),
    ("世界吞噬怪", [13, 14, 15], ["Worm Food"]),
    ("克苏鲁之脑", [266, 267], ["Bloody Spine"]),
    ("蜂王", [222], ["Abeemination"]),
    ("骷髅王", [35, 36], ["Clothier Voodoo Doll"]),
    ("独眼巨鹿", [668], ["Deer Thing"]),
    ("血肉墙", [113, 114, 115], ["Guide Voodoo Doll"]),
    ("史莱姆皇后", [657], ["Gelatin Crystal"]),
    ("双子魔眼", [125, 126], ["Mechanical Eye"]),
    ("毁灭者", [134, 135, 136, 139], ["Mechanical Worm"]),
    ("机械骷髅王", [127, 128, 129, 130, 131], ["Mechanical Skull"]),
    ("世纪之花", [262, 263, 264], []),
    ("石巨人", [245, 246, 247, 248], ["Lihzahrd Power Cell"]),
    ("猪龙鱼公爵", [370], ["Truffle Worm"]),
    ("光之女皇", [636], ["Prismatic Lacewing"]),
    ("拜月教邪教徒", [439, 440], []),
    ("天界柱", [517, 422, 493, 507], []),
    ("月亮领主", [398, 396, 397], ["Celestial Sigil"]),
]

# Kernel facts not in the dump: minimum pickaxe power per tile (Player.GetPickaxeDamage, 1.4.4.9).
PICK_POWER = [
    ("Meteorite", 50), ("Demonite / Crimtane（地表以下）", 55), ("Obsidian", 55),
    ("Ebonstone / Crimstone / Pearlstone", 65), ("Hellstone", 65), ("Dungeon brick（地表以下）", 100),
    ("Cobalt / Palladium", 100), ("Mythril / Orichalcum", 110), ("Adamantite / Titanium", 150),
    ("Chlorophyte", 200), ("Lihzahrd brick / Lihzahrd altar / traps", 210),
]


def load(name):
    return [json.loads(l) for l in (DATA / name).read_text().splitlines() if l.strip()]


def money(copper):
    g, rest = divmod(int(copper), 10000)
    s, c = divmod(rest, 100)
    parts = [f"{g}金" if g else "", f"{s}银" if s else "", f"{c}铜" if c and not g else ""]
    return "".join(parts) or "0"


def main():
    items = {i["id"]: i for i in load("items.jsonl")}
    by_name = {i["name"]: i for i in items.values()}
    npcs = {n["id"]: n for n in load("npcs.jsonl")}
    recipes = load("recipes.jsonl")
    drops = load("drops.jsonl")
    shops = load("shops.jsonl")
    OUT.mkdir(parents=True, exist_ok=True)

    # Boss stats per mode.
    lines = ["# Boss 数值（三种难度）", "", "来源：`docs/kb/data/npcs.jsonl`（内核 `SetDefaults` 在各难度下的结果，单人）。血量是该 NPC 本身；多部件 Boss 各部件分列。", "",
             "| Boss | NPC | 经典 血/伤/防 | 专家 血/伤/防 | 大师 血/伤/防 |", "|---|---|---|---|---|"]
    for label, ids, _ in BOSSES:
        for k, nid in enumerate(ids):
            n = npcs.get(nid)
            if not n:
                continue
            st = n["stats"]
            cell = lambda m: f"{st[m]['life']} / {st[m]['damage']} / {st[m]['defense']}"
            lines.append(f"| {label if k == 0 else ''} | {n['name']} ({nid}) | {cell('classic')} | {cell('expert')} | {cell('master')} |")
    (OUT / "boss_stats.md").write_text("\n".join(lines) + "\n")

    # Summon items: their recipes, or where they come from.
    rec_by_result = {}
    for r in recipes:
        rec_by_result.setdefault(r["result_name"], []).append(r)
    src = {}
    for d in drops:
        for e in d["drops"]:
            src.setdefault(e["name"], []).append(f"{d['name']}（{e['rate']:.3g}）")
    for sh in shops:
        for e in sh["entries"]:
            cond = "；".join(c for c in e["conditions"] if c)
            src.setdefault(e["name"], []).append(f"{sh['npc_name']} 商店 {money(e['price'])}" + (f"（{cond}）" if cond else ""))
    lines = ["# 召唤物", "", "来源：配方 `recipes.jsonl`，掉落 `drops.jsonl`，商店 `shops.jsonl`。", "",
             "| Boss | 召唤物 | 配方（工作站） | 掉落 / 商店 |", "|---|---|---|---|"]
    for label, _, summons in BOSSES:
        for s in summons:
            rs = rec_by_result.get(s, [])
            rtxt = "<br>".join(", ".join(f"{x['name']}×{x['stack']}" for x in r["ingredients"]) + f"（{'/'.join(t['name'] for t in r['stations']) or '徒手'}）" for r in rs) or "—"
            stxt = "<br>".join(src.get(s, [])[:4]) or "—"
            lines.append(f"| {label} | {s} | {rtxt} | {stxt} |")
    (OUT / "summons.md").write_text("\n".join(lines) + "\n")

    # Treasure bags: everything they always drop, plus the chance drops.
    lines = ["# 宝藏袋内容（专家 / 大师）", "", "来源：`drops.jsonl` 里 `source = item` 的宝藏袋。`rate` 是概率，条件为空表示无条件。", ""]
    for d in drops:
        if d["source"] != "item" or not items.get(d["id"], {}).get("boss_bag"):
            continue
        sure = [e for e in d["drops"] if e["rate"] >= 0.999 and not e["conditions"]]
        acc = [e["name"] for e in sure if items.get(e["item"], {}).get("accessory")]
        lines.append(f"- **{d['name']}**：必出 {', '.join(e['name'] for e in sure) or '—'}" + (f"；其中饰品 {', '.join(acc)}" if acc else ""))
    (OUT / "boss_bags.md").write_text("\n".join(lines) + "\n")

    # Mining tools and the tiles they unlock.
    lines = ["# 镐力", "", "## 矿物所需最低镐力", "", "内核 `Player.GetPickaxeDamage`（1.4.4.9）。", "", "| 方块 | 最低镐力 |", "|---|---|"]
    lines += [f"| {t} | {p} |" for t, p in PICK_POWER]
    lines += ["", "## 镐子 / 钻头", "", "来源：`items.jsonl`（`pick` 字段）与配方。", "", "| 物品 | 镐力 | 用时 | 配方 |", "|---|---|---|---|"]
    for i in sorted((i for i in items.values() if i["pick"] > 0), key=lambda i: (i["pick"], i["use_time"])):
        rs = rec_by_result.get(i["name"], [])
        rtxt = "; ".join(", ".join(f"{x['name']}×{x['stack']}" for x in r["ingredients"]) for r in rs[:1]) or "—"
        lines.append(f"| {i['name']} | {i['pick']} | {i['use_time']} | {rtxt} |")
    (OUT / "pickaxes.md").write_text("\n".join(lines) + "\n")

    # Shops, condensed.
    lines = ["# NPC 商店", "", "来源：`shops.jsonl`（tML 的 `NPCShopDatabase`，含出售条件）。", ""]
    for sh in shops:
        lines.append(f"## {sh['npc_name']}（{sh['shop']}）")
        lines.append("")
        for e in sh["entries"]:
            cond = "；".join(c for c in e["conditions"] if c)
            lines.append(f"- {e['name']} — {money(e['price'])}" + (f"（{cond}）" if cond else ""))
        lines.append("")
    (OUT / "shops.md").write_text("\n".join(lines) + "\n")
    print("written:", ", ".join(p.name for p in sorted(OUT.glob("*.md"))))


if __name__ == "__main__":
    main()
