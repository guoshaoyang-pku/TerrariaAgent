#!/usr/bin/env python3
"""Director: a model makes a campaign's goal-level decisions; the existing steps do the work.

The campaign runs in director mode (job "director": true, mod/BossPilot/Campaign/Director.cs): at each
boundary the runner writes out/mailbox/report-NNNN.json (what the last batch did, deaths and their causes,
the bag, the gear, the world's events) and the game waits, with no game time passing, for command-NNNN.json
(the next batch of segments, its budget and interrupts). This script answers.

A decision is one script call with parameters, chosen by the decider at a goal boundary:
  slice NAME          a stretch of a fixed route (configs/director.json "slices": hm1, worm, bridge, ...)
  craft ITEM COUNT    gather what the craft plan lacks (the runner's own CraftPlan, reported on request) from
                      the item sources in configs/director.json, then craft; loops without asking the model
  farm ITEM COUNT     gather one item from its source until held
  fight               the boss fight slice once
  wait day|night
Then the executor turns it into batches and runs them until it is done or hands back: the budget is spent,
the same death cause comes three times in a row, an event starts (Blood Moon, eclipse, invasion), a batch
fails, or a craft lacks something with no known source. Only then is the decider asked again.

Deciders: "codex" (the local Codex CLI, codex exec, like scripts/llm_router.py) and "rule" (the fixed
route's order, for comparison and for testing the plumbing without model calls).

  python3 scripts/director.py run --name dir1 --resume .runs/_milestones/wof_molten --goal destroyer --decider codex
  python3 scripts/director.py run --name dir1r --resume ... --host pro5kvrdma1      # server on a worker node
  python3 scripts/director.py report .runs/dir1                                     # the run's numbers

Output in .runs/<name>/director/: decisions.jsonl (each decision: prompt size, latency, answer, reason, and
what came of it), batches.jsonl (each batch sent and the report it ended with), summary.json.
"""
import argparse
import json
import os
import re
import subprocess
import sys
import tempfile
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "scripts"))
import run_campaign as rc  # noqa: E402
import run_trials as rt  # noqa: E402

CATALOG = json.loads((ROOT / "configs" / "director.json").read_text())
# The game-data dump (work/speedrun-kb worktree, docs/kb/data): drops, shops, recipes by item.
KB_DIRS = [ROOT.parent / "kb" / "docs" / "kb" / "data", ROOT / ".worktrees" / "kb" / "docs" / "kb" / "data",
           ROOT.parents[2] / ".worktrees" / "kb" / "docs" / "kb" / "data"]
_kb = None


def kb():
    global _kb
    if _kb is None:
        d = next((p for p in KB_DIRS if (p / "items.jsonl").exists()), None)
        _kb = {"items": {}, "drops": [], "shops": [], "recipes": set()}
        if d:
            for it in map(json.loads, open(d / "items.jsonl")):
                _kb["items"][it["key"]] = it["name"]
            _kb["drops"] = [json.loads(x) for x in open(d / "drops.jsonl")]
            _kb["shops"] = [json.loads(x) for x in open(d / "shops.jsonl")]
            _kb["recipes"] = {json.loads(x)["result_name"] for x in open(d / "recipes.jsonl")}
    return _kb


# A world has one ore of each pair; an item named after one has its twin from the other (round 4: Codex asked for
# a Mythril Anvil and Palladium armor pieces in worlds with the other ore, and gathering made no progress).
ORE_TWINS = [("Copper", "Tin"), ("Iron", "Lead"), ("Silver", "Tungsten"), ("Gold", "Platinum"), ("Demonite", "Crimtane"),
             ("Cobalt", "Palladium"), ("Mythril", "Orichalcum"), ("Adamantite", "Titanium")]


def twins(item):
    """The item and its other-ore twins that exist in the game data, e.g. MythrilAnvil -> MythrilAnvil|OrichalcumAnvil."""
    names = item.split("|")
    known = kb()["items"]
    for n in list(names):
        for a, b in ORE_TWINS:
            for x, y in ((a, b), (b, a)):
                t = n.replace(x, y) if n.startswith(x) else None
                if t and t not in names and (t in known or not known):
                    names.append(t)
    return names


def kb_sources(key):
    """What the game data says about where an item comes from (for a hand-back the model reads)."""
    k = kb()
    name = k["items"].get(key, key)
    drops = [f"{d['name']} ({x['rate']:.2g})" for d in k["drops"] for x in d["drops"] or []
             if x["name"] == name and not any("Expert" in c for c in x["conditions"] or [])]
    shops = [f"{s['npc_name']} ({e['price']} copper)" for s in k["shops"] for e in s["entries"] if e["name"] == name]
    parts = [f"dropped by {', '.join(drops[:6])}" if drops else "", f"sold by {', '.join(shops)}" if shops else "",
             "craftable" if name in k["recipes"] else ""]
    return f"{name}: " + ("; ".join(p for p in parts if p) or "no drop, shop or recipe in the game data (mined, a plant, or a biome drop)")
REMOTE = "/data/terraria_agent/campaign"
# Game seconds a decision gets at least (the first Codex runs gave hm1 180 s at a time: a model call per three minutes).
MIN_BUDGET = 1800
REMOTE_ENV = (f"BOSSPILOT_TML=/data/terraria_agent/tml BOSSPILOT_DOTNET_ROOT=/data/terraria_agent/dotnet "
              f"BOSSPILOT_BUILD={REMOTE}/build")


# ---------------------------------------------------------------- mailbox

class Mailbox:
    """report-NNNN.json in, command-NNNN.json out; on a worker node over ssh."""

    def __init__(self, path, host=None):
        self.path, self.host = str(path), host

    def _ssh(self, cmd, **kw):
        return subprocess.run(["ssh", "-o", "BatchMode=yes", "-o", "ConnectTimeout=15", self.host, cmd], text=True, **kw)

    def wait(self, n, alive, timeout=10 ** 6):
        f = f"{self.path}/report-{n:04d}.json"
        t0 = time.time()
        while time.time() - t0 < timeout:
            if self.host:
                r = self._ssh(f"for i in $(seq 120); do [ -f {f} ] && cat {f} && exit 0; sleep 0.5; done; exit 3", capture_output=True)
                if r.returncode == 0:
                    return json.loads(r.stdout)
            else:
                p = Path(f)
                for _ in range(120):
                    if p.exists():
                        return json.loads(p.read_text())
                    time.sleep(0.5)
            if not alive():
                return None
        return None

    def send(self, n, cmd):
        text = json.dumps(cmd, ensure_ascii=False)
        f = f"{self.path}/command-{n:04d}.json"
        if self.host:
            self._ssh(f"cat > {f}.tmp && mv {f}.tmp {f}", input=text, check=True)
        else:
            Path(f + ".tmp").write_text(text)
            Path(f + ".tmp").rename(f)


# ---------------------------------------------------------------- scripts -> segments

def route_slice(name):
    s = CATALOG["slices"][name]
    segs = rc.load_route(ROOT / "scripts" / s["file"])["segments"]
    labels = [x["name"] for x in segs]
    i, j = labels.index(s["from"]), labels.index(s["to"])
    return [dict(x) for x in segs[i:j + 1]]


ORE_ITEMS = {"copper": "CopperOre", "tin": "TinOre", "iron": "IronOre", "lead": "LeadOre", "silver": "SilverOre", "tungsten": "TungstenOre",
             "gold": "GoldOre", "platinum": "PlatinumOre", "cobalt": "CobaltOre", "palladium": "PalladiumOre", "mythril": "MythrilOre",
             "orichalcum": "OrichalcumOre", "adamantite": "AdamantiteOre", "titanium": "TitaniumOre", "chlorophyte": "ChlorophyteOre"}


def route_items():
    """Every item a catalog slice or source names (and the runner adds their ingredients): kept in the bag across
    batches. The fixed route keeps what any later segment names; a batch alone named too little (dR2: the Furnace
    crafted early in hm1 went out as clutter during a wait, and the anvil could not be made)."""
    names = set()
    segs = [x for k in CATALOG["slices"] for x in route_slice(k)] + [x for v in CATALOG["sources"].values() for x in v.get("segments", [])]
    for x in segs:
        names.update((x.get("item") or "").split("|"))
        for key in ("items", "skip_if", "skip_any"):
            names.update((x.get(key) or {}).keys())
        names.update(ORE_ITEMS[o] for o in x.get("ores") or [] if o in ORE_ITEMS)
    names.update(CATALOG["sources"])
    return sorted(n for n in names if n)


def fill(template, n):
    """A source template with {n} filled in (strings "{n}" become the count)."""
    return json.loads(json.dumps(template).replace('"{n}"', str(n)))


def prefixed(segs, tag):
    """Unique labels per batch (the runner resolves jumps by label); references outside the batch are dropped."""
    names = {s.get("name") for s in segs}
    out = []
    for k, s in enumerate(segs):
        s = dict(s)
        s["name"] = f"{tag}_{s.get('name') or s['type'] + str(k)}"
        for key in ("on_fail", "on_death", "target"):
            if key in s and s[key] in names and (key != "target" or s["type"] == "jump"):
                s[key] = f"{tag}_{s[key]}"
            elif key in ("on_fail", "on_death") and key in s:
                del s[key]
        if s["type"] == "jump" and s.get("target", "").split("_", 1)[0] != tag:
            continue
        out.append(s)
    return out


# Segments of a slice that finished while the slice itself did not (cut by a budget or an interrupt): the next
# call of that slice skips them.
SLICE_DONE = {}


KEEP = route_items()


class Executor:
    """One decision: turns its script into batches; next() gives a command or None when it hands back."""

    def __init__(self, decision, budget_s, budget_d, interrupts=True):
        self.d = decision
        self.interrupts = interrupts
        self.budget_s, self.budget_d = budget_s, budget_d
        self.spent_s = 0.0
        self.deaths = 0
        self.batches = 0
        self.outcome = None
        self.pending_plan = None
        self.last_missing = None
        self.stale = 0
        self.fails = 0

    def cmd(self, segs, plan=None, checkpoint=False):
        left = max(60.0, self.budget_s - self.spent_s) if self.budget_s else 0
        c = {"segments": segs, "budget_seconds": left, "budget_deaths": max(1, self.budget_d - self.deaths) if self.budget_d else 0,
             "same_death": 3 if self.interrupts else 0, "events": self.interrupts, "keep": KEEP}
        if checkpoint:
            c["checkpoint"] = True
        return c

    def account(self, report):
        self.spent_s += report.get("batch_game_seconds") or 0
        self.deaths += len(report.get("deaths_batch") or [])

    def next(self, report, tag):
        """The next command, or None (self.outcome says why it handed back)."""
        script = self.d["script"]
        if self.batches > 0:
            reason = report["reason"]
            # A plan answer repeats the last batch's figures: counted once, with that batch.
            if reason != "plan":
                self.account(report)
                if reason == "batch done" and not report.get("batch"):
                    # Every segment skipped itself (round 4's dA1: a chop underground, 73000 empty batches).
                    self.outcome = "nothing ran: every segment of the batch skipped itself"
                    return None
            if script == "slice":
                done = SLICE_DONE.setdefault(self.d["name"], set())
                done.update(b["segment"].split("_", 1)[1] for b in report.get("batch") or [] if b["result"] == "success")
                if not (reason.startswith("interrupted") or reason.startswith("failed")):
                    SLICE_DONE.pop(self.d["name"], None)
            gathering = script in ("craft", "farm")
            if reason.startswith("interrupted") or (reason.startswith("failed") and not gathering):
                self.outcome = reason
                return None
            if gathering and reason.startswith("failed"):
                # A gathering batch that failed (a hunt cut short, the sky farm's collect timing out) has often made
                # progress: gather again; three failed batches in a row go back to the decider.
                self.fails += 1
                if self.fails >= 3:
                    self.outcome = f"{reason} (three failed gathering batches in a row)"
                    return None
            elif gathering and reason != "plan":
                self.fails = 0
            if self.budget_s and self.spent_s >= self.budget_s:
                self.outcome = f"budget spent ({self.spent_s:.0f} s)"
                return None
        if script in ("slice", "fight", "wait", "buy"):
            if self.batches > 0:
                self.outcome = "done"
                return None
            if script == "slice":
                full = route_slice(self.d["name"])
                # Finished segments are skipped, but not the ones a death or a failure loops back to (h_smash's
                # on_death h_wait_day: without it two deaths failed the slice, and the decider called it again forever).
                loops = {x.get(k) for x in full for k in ("on_fail", "on_death")}
                skip = SLICE_DONE.get(self.d["name"], set()) - loops
                # ... nor the ones that check for themselves whether they are needed (skip_if: restocking arrows
                # and potions after deaths; without them round 3's altar loop ran dry and died 590 times).
                segs = [x for x in full if x["name"] not in skip or x.get("skip_if") or x.get("skip_any")] or full
            elif script == "fight" and self.d.get("here"):
                # A boss already in the world (a mech boss that came on its own): fought where the pilot is.
                segs = [{"type": "fight", "boss": CATALOG.get("bosses", {}).get(self.d.get("boss"), "destroyer"), "arena": "here",
                         "max_seconds": 1500, "attempts": 1}, {"type": "loot", "radius": 90, "max_seconds": 600, "optional": True, "attempts": 1}]
            elif script == "fight":
                segs = route_slice("fight")
            elif script == "buy":
                segs = [{"type": "shop", "target": self.d.get("npc", "Merchant"), "items": self.d.get("items", {}), "max_seconds": 900, "attempts": 2}]
            else:
                segs = [{"type": "wait", "until": self.d.get("until", "night"), "max_seconds": 1500, "optional": True, "attempts": 1}]
            self.batches += 1
            return self.cmd(prefixed(segs, tag), checkpoint=True)
        if script in ("craft", "farm"):
            item, count = self.d["item"], int(self.d.get("count", 1))
            inv = report.get("inventory") or {}
            if script == "farm":
                if inv.get(item, 0) >= count:
                    self.outcome = f"done: {inv.get(item)} {item} held"
                    return None
                segs = source_segments(item, count)
                if segs is None:
                    self.outcome = f"no known source for {item} ({kb_sources(item)})"
                    return None
                self.batches += 1
                return self.cmd(prefixed(segs, tag), checkpoint=self.batches == 1)
            # craft: ask the runner for the plan first (answered at once, no game time). "A|B": either item, the one
            # whose plan lacks least (dA1 asked for a Mythril Anvil in a world with orichalcum).
            alts = twins(item)
            held = next((a for a in alts if inv.get(a, 0) >= count), None)
            if held:
                self.outcome = f"done: {inv.get(held)} {held} held"
                return None
            plans = (report.get("plans") or {}) if report["reason"] == "plan" else {}
            if not all(a in plans for a in alts):
                return {"plan": {a: count for a in alts}}
            item = min(alts, key=lambda a: (not plans[a].get("ok"), sum((plans[a].get("leaves") or {}).values()) or 10 ** 6))
            plan = plans[item]
            if plan.get("ok"):
                self.batches += 1
                return self.cmd(prefixed([{"type": "craft", "item": item, "count": count, "attempts": 2}], tag), checkpoint=self.batches == 1)
            leaves = plan.get("leaves") or {}
            if not leaves:
                self.outcome = f"cannot craft {item}: missing {plan.get('missing')} stations {plan.get('stations')}"
                return None
            if leaves == self.last_missing:
                self.stale += 1
                if self.stale >= 2:
                    self.outcome = f"no progress gathering {leaves}"
                    return None
            else:
                self.stale = 0
            self.last_missing = leaves
            segs = []
            for name, n in leaves.items():
                src = source_segments(name, n + inv.get(name, 0))
                if src is None:
                    self.outcome = f"no known source for {name} (missing {n}; {kb_sources(name)})"
                    return None
                segs += src
            self.batches += 1
            return self.cmd(prefixed(segs, tag), checkpoint=self.batches == 1)
        self.outcome = f"unknown script {script}"
        return None


def source_segments(item, n):
    src = CATALOG["sources"].get(item)
    if src is None:
        return None
    if "slice" in src:
        return route_slice(src["slice"])
    return fill(src["segments"], n)


# ---------------------------------------------------------------- deciders

def summarize(r):
    """The report as the model reads it: short."""
    inv = r.get("inventory") or {}
    keys = ["SoulofNight", "SoulofFlight", "Feather", "RottenChunk", "Vertebrae", "MechanicalWorm", "IronBar", "LeadBar", "IronOre", "LeadOre",
            "HealingPotion", "LesserHealingPotion", "GreaterHealingPotion", "ArcheryPotion", "IronskinPotion", "WoodenArrow", "JestersArrow",
            "HellfireArrow", "Wood", "StoneBlock", "MythrilAnvil", "OrichalcumAnvil", "DemonWings", "AngelWings", "PalladiumOre", "CobaltOre",
            "MythrilOre", "OrichalcumOre", "Pwnhammer", "HallowedBar"]
    bows = [k for k in inv if k.endswith("Bow") or k in ("Marrow", "MoltenFury", "HellwingBow", "DaedalusStormbow", "Minishark", "Shotgun")]
    deaths = {}
    for d in r.get("deaths_batch") or []:
        deaths[d.get("cause")] = deaths.get(d.get("cause"), 0) + 1
    arrows = sum(v for k, v in inv.items() if k.endswith("Arrow"))
    heals = sum(v for k, v in inv.items() if k.endswith("HealingPotion"))
    coins = (r.get("player") or {}).get("coins_copper", 0)
    warnings = [w for w, bad in (("no arrows: the bow cannot shoot", arrows == 0), ("under 300 arrows", 0 < arrows < 300),
                                 ("no healing potions", heals == 0), ("under 1 gold: cannot buy much", coins < 10000)) if bad]
    return {
        "game_hours": round(r["game_seconds"] / 3600, 2), "boundary": r["reason"], "deaths_total": r["deaths_total"],
        "last_batch": [{k: b[k] for k in ("segment", "result", "seconds", "deaths")} for b in (r.get("batch") or [])][-12:],
        "deaths_last_batch_by_cause": deaths,
        "player": r["player"], "bows": bows,
        "supplies": {"arrows": arrows, "healing_potions": heals, "coins_gold": round(coins / 10000, 1)}, "warnings": warnings,
        "inventory": {k: inv[k] for k in keys if k in inv},
        "world": r["world"],
    }


def prompt(objective, report, history):
    lines = [
        "You direct a Terraria speedrun agent (a scripted pilot, headless, Classic). Scripts do the work; you choose the next",
        "script and its parameters at goal boundaries. Game time and deaths are the cost; model calls are cheap next to them.",
        f"Objective: {CATALOG['objectives'][objective]}",
        "Scripts:",
        '- {"script": "slice", "name": NAME}: run a stretch of the fixed route. Slices:',
    ]
    for k, v in CATALOG["slices"].items():
        lines.append(f"    {k}: {v['desc']} ({v.get('baseline', '')})")
    lines.append("  A slice called again after it was cut short resumes after the segments it already finished.")
    lines += [
        '- {"script": "craft", "item": ITEM, "count": N}: gather what the craft plan lacks from the item sources, then craft (loops on its own).',
        '  ITEM can be "A|B" (e.g. "MythrilAnvil|OrichalcumAnvil": a world has one ore of each hardmode pair): the one that lacks least.',
        '- {"script": "farm", "item": ITEM, "count": N}: gather one item from its source until N are held.',
        "  Item sources: " + "; ".join(f"{k}: {v['desc']}" for k, v in CATALOG["sources"].items()),
        '- {"script": "fight"}: the boss fight slice once (needs a Mechanical Worm and the bridge).',
        '- {"script": "fight", "here": true}: fight the objective boss where the pilot stands, when it is already in the world',
        '  (world.bosses in the state; a mech boss can come on its own at night before the first is beaten; no worm used).',
        '- {"script": "wait", "until": "day"|"night"}',
        '- {"script": "buy", "npc": "Merchant"|"ArmsDealer"|..., "items": {ITEM: N}}: walk to the town NPC and buy (coins in the state).',
        "Every call also takes \"budget_seconds\" (game seconds, at least 1800: smaller budgets are raised) and \"budget_deaths\";",
        "the script hands back when either runs out, after 3 deaths in a row to the same cause, when an event starts, or when a",
        "step fails. Each of your calls costs about 20 s of wall time and no game time; give a script a budget it can finish in.",
        "Evidence:",
    ]
    lines += [f"- {e}" for e in CATALOG["evidence"].get(objective, [])]
    lines.append("Decisions so far and what came of them (latest last):")
    for h in history[-12:]:
        lines.append(f"- {json.dumps(h['decision'], ensure_ascii=False)} -> {h.get('outcome')} "
                     f"({h.get('game_seconds', 0):.0f} game s, {h.get('deaths', 0)} deaths)")
    lines.append("Current state:")
    lines.append(json.dumps(summarize(report), ensure_ascii=False))
    lines.append('Answer with JSON only: {"script": ..., <parameters>, "budget_seconds": N, "budget_deaths": N, "reason": "<one sentence>"}')
    return "\n".join(lines)


# The user's local Codex on its own login, not a relay profile: pinned so ~/.codex/config.toml or CODEX_HOME cannot
# switch it (the same pin as scripts/llm_router.py). Recorded in every decision row and the summary.
CODEX_MODEL = "gpt-6-astra"
CODEX_ARGS = ["-c", 'model_provider="openai"', "-m", CODEX_MODEL]


def ask_codex(text):
    env = {k: v for k, v in os.environ.items() if k != "CODEX_HOME"}
    answer = ""
    with tempfile.TemporaryDirectory() as d:
        out = Path(d) / "answer.txt"
        # A call that hangs is retried once; then the decision falls back to the rule (dA1's director died on a
        # 900 s timeout).
        for timeout in (600, 600):
            try:
                subprocess.run(["codex", "exec", *CODEX_ARGS, "--skip-git-repo-check", "--ephemeral", "-s", "read-only", "-o", str(out), "-"],
                               input=text, text=True, cwd=d, capture_output=True, timeout=timeout, env=env)
            except subprocess.TimeoutExpired:
                continue
            answer = out.read_text() if out.exists() else ""
            break
    m = re.search(r"\{.*\}", answer, re.S)
    try:
        return json.loads(m.group(0)) if m else {"script": None, "raw": answer[-500:]}
    except json.JSONDecodeError:
        return {"script": None, "raw": answer[-500:]}


RULE_ORDER = [
    {"script": "slice", "name": "hm1", "when": lambda inv: not ({"MythrilAnvil", "OrichalcumAnvil"} & set(inv))},
    {"script": "slice", "name": "restock"},
    {"script": "craft", "item": "MechanicalWorm", "count": 1},
    {"script": "slice", "name": "bridge"},
    {"script": "slice", "name": "potions"},
    {"script": "slice", "name": "armor"},
    {"script": "craft", "item": "DemonWings", "count": 1},
    {"script": "fight"},
]


def decide_rule(report, history):
    """The fixed route's order, one script at a time; after a lost fight: a worm, then the fight again."""
    inv = report.get("inventory") or {}
    done = [h["decision"] for h in history if str(h.get("outcome", "")).startswith("done")]
    if history and history[-1]["decision"].get("script") == "fight" and not report["world"]["downed"].get("destroyer"):
        return {"script": "craft", "item": "MechanicalWorm", "count": 1, "reason": "lost the fight: another worm"}
    if history and history[-1]["decision"].get("script") == "craft" and history[-1]["decision"].get("item") == "MechanicalWorm" \
            and any(d.get("script") == "fight" for d in done):
        return {"script": "fight", "reason": "worm in hand"}
    for step in RULE_ORDER:
        key = {k: v for k, v in step.items() if k != "when"}
        if key in [{k: v for k, v in d.items() if k in key} for d in done]:
            continue
        if "when" in step and not step["when"](inv):
            continue
        return {**key, "reason": "fixed route order"}
    return {"script": "fight", "reason": "fixed route order: fight again"}


# ---------------------------------------------------------------- run

def launch(args, job_path):
    cmd = ["--route", str(job_path), "--run", args.name, "--resume", args.resume, "--timeout", str(args.timeout), "--no-build"]
    if args.record:
        cmd += ["--record", f".runs/{args.name}/rec"]
    if not args.host:
        p = subprocess.Popen([sys.executable, str(ROOT / "scripts" / "run_campaign.py"), *cmd], cwd=ROOT,
                             stdout=open(ROOT / ".runs" / f"{args.name}.out", "w"), stderr=subprocess.STDOUT)
        return Mailbox(rt.RUNS / args.name / "w0" / "out" / "mailbox"), (lambda: p.poll() is None)
    host = args.host
    save = Path(args.resume)
    rsync = ["rsync", "-az", "--exclude", "__pycache__"]
    subprocess.run(["ssh", host, f"mkdir -p {REMOTE}/repo/.runs/_saves {REMOTE}/build/Mods"], check=True)
    subprocess.run([*rsync, str(ROOT / "scripts"), str(ROOT / "configs"), f"{host}:{REMOTE}/repo/"], check=True)
    subprocess.run([*rsync, str(rt.BUILD / "Mods" / "BossPilot.tmod"), f"{host}:{REMOTE}/build/Mods/"], check=True)
    subprocess.run([*rsync, "--exclude", "out", *map(str, (p for p in rt.RUNS.glob("_world*") if p.is_dir())), f"{host}:{REMOTE}/repo/.runs/"], check=True)
    subprocess.run([*rsync, str(save) + "/", f"{host}:{REMOTE}/repo/.runs/_saves/{save.name}/"], check=True)
    remote_job = f".runs/_saves/{args.name}.job.json"
    subprocess.run([*rsync, str(job_path), f"{host}:{REMOTE}/repo/{remote_job}"], check=True)
    rcmd = [c if c != str(job_path) else remote_job for c in cmd]
    rcmd[rcmd.index("--resume") + 1] = f".runs/_saves/{save.name}"
    subprocess.run(["ssh", host, f"cd {REMOTE}/repo && rm -rf .runs/{args.name} && nohup env {REMOTE_ENV} python3 scripts/run_campaign.py "
                    + " ".join(rcmd) + f" > .runs/{args.name}.out 2>&1 &"], check=True)
    mb = Mailbox(f"{REMOTE}/repo/.runs/{args.name}/w0/out/mailbox", host)
    # [r]: the pattern must not match the shell that runs pgrep.
    return mb, (lambda: subprocess.run(["ssh", host, f"pgrep -f '[r]un_campaign.py.*--run {args.name} '"], capture_output=True).returncode == 0)


def run(args):
    out = rt.RUNS / args.name / "director"
    out.mkdir(parents=True, exist_ok=True)
    job = {"director": True, "goal": args.goal, "spawns": True, "max_deaths": 100000, "max_game_hours": args.max_game_hours,
           "director_timeout": 4 * 3600, "segments": []}
    job_path = out / "job.json"
    job_path.write_text(json.dumps(job, indent=1))
    mb, alive = launch(args, job_path)
    decisions = open(out / "decisions.jsonl", "a")
    batches = open(out / "batches.jsonl", "a")
    history, ex, n = [], None, 1
    t0, model_s, calls = time.time(), 0.0, 0
    first = last = None
    end = None
    while True:
        r = mb.wait(n, alive)
        if r is None:
            end = "no report: the server stopped"
            print(end, flush=True)
            break
        n = r["n"]
        first, last = first or r, r
        batches.write(json.dumps({"n": n, "reason": r["reason"], "game_seconds": r["game_seconds"], "batch": r.get("batch"),
                                  "deaths": r.get("deaths_batch")}) + "\n")
        batches.flush()
        if r.get("goal_defeated"):
            end = f"goal {args.goal} defeated"
            mb.send(n, {"finish": end})
            if history:
                history[-1]["outcome"] = "goal defeated"
            break
        cmd = ex.next(r, f"x{n}") if ex else None
        while cmd is None and end is None:
            if ex:
                h = history[-1]
                h.update(outcome=ex.outcome, game_seconds=ex.spent_s, deaths=ex.deaths)
                decisions.write(json.dumps({"n": n, "outcome": ex.outcome, "game_seconds": ex.spent_s, "deaths": ex.deaths}) + "\n")
                print(f"  -> {ex.outcome} ({ex.spent_s:.0f} game s, {ex.deaths} deaths)", flush=True)
                tail = [str(x.get("outcome")) for x in history[-args.max_fails:]]
                if len(tail) == args.max_fails and len(set(re.sub(r"x\d+_", "", t) for t in tail)) == 1 and not tail[0].startswith("done"):
                    end = f"director: stuck, {args.max_fails} decisions in a row ended {tail[0]}"
                    print(end, flush=True)
                    mb.send(n, {"finish": end})
                    break
            text = prompt(args.goal, r, history)
            t1 = time.time()
            if args.decider == "codex":
                dec = ask_codex(text)
                calls += 1
            else:
                dec = decide_rule(r, history)
            lat = time.time() - t1
            model_s += lat
            if not dec.get("script"):
                dec = decide_rule(r, history) | {"reason": "model gave no script: rule fallback", "raw": dec.get("raw")}
            print(f"[{r['game_seconds'] / 3600:.2f} h] decide ({args.decider}, {lat:.0f} s): {json.dumps(dec, ensure_ascii=False)}", flush=True)
            decisions.write(json.dumps({"n": n, "game_seconds": r["game_seconds"], "decider": args.decider,
                                        "model": CODEX_MODEL if args.decider == "codex" else None, "latency_s": round(lat, 1),
                                        "prompt_chars": len(text), "decision": dec}, ensure_ascii=False) + "\n")
            decisions.flush()
            history.append({"decision": {k: v for k, v in dec.items() if k not in ("reason", "raw", "budget_seconds", "budget_deaths")}})
            # The rule decider runs each script to its end, like the fixed route (no budget).
            budget = 0.0 if args.decider == "rule" else max(MIN_BUDGET, float(dec.get("budget_seconds") or args.budget))
            # ... and without the hand-backs on death streaks and events, which the fixed route never had.
            ex = Executor(dec, budget, int(dec.get("budget_deaths") or 0), interrupts=args.decider != "rule")
            cmd = ex.next(r, f"x{n}")
        if end:
            break
        mb.send(n, cmd)
        n += 1
    last, first = last or {}, first or {}
    summary = {"name": args.name, "decider": args.decider, "model": CODEX_MODEL if args.decider == "codex" else None,
               "provider": "openai" if args.decider == "codex" else None, "from": args.resume, "goal": args.goal, "end": end,
               "goal_defeated": bool(last.get("goal_defeated")),
               "game_seconds": round(last.get("game_seconds", 0) - first.get("game_seconds", 0), 1),
               "game_hours_at_end": round(last.get("game_seconds", 0) / 3600, 2),
               "deaths": last.get("deaths_total", 0) - first.get("deaths_total", 0),
               "decisions": len(history), "model_calls": calls, "model_seconds": round(model_s, 1),
               "director_wait_seconds": last.get("director_wait_seconds"),
               "wall_seconds": round(time.time() - t0, 1), "cheat_counters": last.get("cheat_counters")}
    (out / "summary.json").write_text(json.dumps(summary, indent=1))
    print(json.dumps(summary), flush=True)
    if args.host:
        subprocess.run(["rsync", "-az", "--exclude", "Worlds", "--exclude", "Mods", "--exclude", "*.wld", "--exclude", "*.twld",
                        f"{args.host}:{REMOTE}/repo/.runs/{args.name}/", f"{rt.RUNS / args.name}/"])


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = ap.add_subparsers(dest="cmd", required=True)
    r = sub.add_parser("run")
    r.add_argument("--name", required=True)
    r.add_argument("--resume", required=True)
    r.add_argument("--goal", default="destroyer")
    r.add_argument("--decider", choices=["codex", "rule"], default="codex")
    r.add_argument("--host", help="worker node for the server (the director stays here)")
    r.add_argument("--budget", type=float, default=7200, help="game seconds when a decision names none")
    r.add_argument("--timeout", type=int, default=7 * 24 * 3600, help="wall seconds for the whole run")
    r.add_argument("--record", action="store_true")
    r.add_argument("--max-game-hours", type=float, default=250, help="the run's whole game clock (the save's included) before it stops")
    r.add_argument("--max-fails", type=int, default=8, help="stop after this many decisions in a row with the same failed outcome")
    rp = sub.add_parser("report")
    rp.add_argument("run_dir")
    a = ap.parse_args()
    if a.cmd == "run":
        run(a)
    else:
        print((Path(a.run_dir) / "director" / "summary.json").read_text())


if __name__ == "__main__":
    main()
