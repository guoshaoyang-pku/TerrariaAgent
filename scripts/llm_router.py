#!/usr/bin/env python3
"""Top-level router experiment: who decides how to fight each boss, and does it hold up?

A decision point is one boss at one difficulty. Its options are the boss's arena scenarios in the
matrix crossed with the tactics that apply (plain, nurse, and the minecart tactics where they fit).
Deciders get the same brief: the boss's knowledge-base row, each option's arena and tactic, and in
the "evidence" condition the harness record of every option (wins, median time, hits). They answer
with one option id.

  rule    best evidence record (most wins, then fastest median): what scripts/route.py does
  codex   the local Codex CLI (codex exec) on its own ChatGPT login (provider "openai", never a relay
          such as phybench), model gpt-6-astra; both pinned on the command line (CODEX_ARGS)
  claude  the local Claude Code CLI (claude -p)

Stages (each writes JSON under .runs/router_exp/):
  options                   list the decision points and options
  explore RUN               run every option on the worker nodes (scripts/remote.py), the evidence
  decide  DECIDER COND      ask a decider for every decision point (COND: evidence | kb)
  validate RUN              run each decided option again, fresh attempts
  report                    per decider: validated win rate, time, regret against the best option

Prompts and answers are kept (decisions_*.json) so a decision can be read back.
"""
import argparse
import concurrent.futures as cf
import json
import os
import re
import statistics
import subprocess
import sys
import tempfile
from collections import defaultdict
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / ".runs" / "router_exp"
KB = ROOT.parent / "kb" / "docs" / "kb" / "bosses.md"  # the work/speedrun-kb worktree, when present

TACTICS = {
    "": "Plain: the boss plan's own way of fighting in this arena with the stage's route kit.",
    "nurse": "Nurse: a Nurse housed by the arena; the pilot flies or runs to her to heal mid-fight (costs coins and a detour).",
    "cart_gun": "Minecart gunner: an 81-tile shuttle track under the pilot, the cart bounces at 13 px/tick while the pilot fires the plan's weapon. Nothing dodges; the boss's body must not reach the track.",
    "joust": "Minecart joust: a 33-tile shuttle track and a Hallowed Jousting Lance, the cart rams through the boss at speed; trades hits for lance damage.",
    "joust_pin": "Lance pin: a 13-tile shuttle under a prepared ceiling the boss gets leashed to, the cart bounces under it with a lance pointed up.",
}
EXTRA = {"destroyer": ["cart_gun"], "plantera": ["joust", "joust_pin"], "queen_slime": ["joust_pin"]}
DIFFS = ["classic", "master"]


def matrix():
    """Scenarios per boss with the matrix defaults merged in (run_trials.load_scenarios)."""
    sys.path.insert(0, str(ROOT / "scripts"))
    import run_trials as rt
    out = defaultdict(list)
    for s in rt.load_scenarios():
        out[s["boss"]].append(s)
    return out


def describe(s):
    keys = ["arena", "biome", "time", "weather"]
    return ", ".join(f"{k} {s[k]}" for k in keys if s.get(k)) or "flat platform arena, forest, defaults"


def options():
    pts = []
    for boss, scen in matrix().items():
        for diff in DIFFS:
            opts = []
            for s in scen:
                for t in ["", "nurse", *EXTRA.get(boss, [])]:
                    opts.append({"id": f"{s['name']}{'.' + t if t else ''}", "scenario": s["name"], "tactic": t,
                                 "arena": describe(s), "tactic_text": TACTICS[t]})
            pts.append({"boss": boss, "difficulty": diff, "options": opts})
    return pts


def kb_row(boss):
    """The boss's row from docs/kb/bosses.md (Chinese), by its display name."""
    names = {"king_slime": "史莱姆王", "eye_of_cthulhu": "克苏鲁之眼", "eater_of_worlds": "世界吞噬怪", "brain_of_cthulhu": "克苏鲁之脑",
             "queen_bee": "蜂王", "skeletron": "骷髅王", "deerclops": "独眼巨鹿", "wall_of_flesh": "血肉墙", "queen_slime": "史莱姆皇后",
             "twins": "双子魔眼", "destroyer": "毁灭者", "skeletron_prime": "机械骷髅王", "plantera": "世纪之花", "golem": "石巨人",
             "duke_fishron": "猪龙鱼公爵", "empress_of_light": "光之女皇", "lunatic_cultist": "拜月教邪教徒", "moon_lord": "月亮领主"}
    if not KB.exists():
        return ""
    for line in KB.read_text().splitlines():
        if line.startswith(f"| {names.get(boss, boss)} |"):
            return line
    return ""


def results(run):
    rows = []
    for f in (ROOT / ".runs" / run).glob("*/w*/out/results.jsonl"):
        rows += [json.loads(l) for l in f.read_text().splitlines() if l.strip()]
    return rows


def evidence(rows, difficulty):
    ev = defaultdict(list)
    for r in rows:
        if r.get("difficulty") == difficulty:
            ev[r["scenario"]].append(r)
    out = {}
    for k, rs in ev.items():
        wins = [r for r in rs if r["result"] == "victory"]
        out[k] = {"attempts": len(rs), "wins": len(wins),
                  "median_s": round(statistics.median(r["seconds"] for r in wins), 1) if wins else None,
                  "mean_hits": round(statistics.mean(r["hits"] for r in rs), 1)}
    return out


def prompt(pt, ev):
    lines = [
        "You are the top-level router of a Terraria speedrun agent. Scripted fight plans already exist;",
        "you only choose HOW this boss is fought: which arena (scenario) and which tactic.",
        f"Boss: {pt['boss']}, difficulty: {pt['difficulty']} (Master: enemies hit ~3x harder).",
        "The pilot carries the route's gear for this point of a Classic Moon Lord speedrun on a Crimson world",
        "(no wings before Golem; Master endgame may ride the UFO). Goal: win as reliably as possible, then as fast as possible.",
    ]
    row = kb_row(pt["boss"])
    if row:
        lines += ["Knowledge-base row for this boss (Chinese; columns: summon/condition | Classic -> Expert/Master changes | arena and no-platform play):", row]
    lines.append("Options:")
    for o in pt["options"]:
        rec = ""
        if ev is not None:
            e = ev.get(o["id"])
            rec = (f" | record: {e['wins']}/{e['attempts']} wins, median {e['median_s']} s, mean hits {e['mean_hits']}"
                   if e else " | record: none")
        lines.append(f"- {o['id']}: arena {o['arena']}; {o['tactic_text']}{rec}")
    lines.append('Answer with JSON only: {"option": "<id>", "reason": "<one sentence>"}')
    return "\n".join(lines)


# The user's local Codex, not a third-party relay profile: pinned so ~/.codex/config.toml or CODEX_HOME cannot switch it.
CODEX_ARGS = ["-c", 'model_provider="openai"', "-m", "gpt-6-astra"]


def ask(decider, text):
    with tempfile.TemporaryDirectory() as d:
        if decider == "codex":
            out = Path(d) / "answer.txt"
            env = {k: v for k, v in os.environ.items() if k != "CODEX_HOME"}
            subprocess.run(["codex", "exec", *CODEX_ARGS, "--skip-git-repo-check", "--ephemeral", "-s", "read-only", "-o", str(out), "-"],
                           input=text, text=True, cwd=d, capture_output=True, timeout=600, env=env)
            answer = out.read_text() if out.exists() else ""
        elif decider == "claude":
            r = subprocess.run(["claude", "-p", "--output-format", "text"], input=text, text=True, cwd=d,
                               capture_output=True, timeout=600)
            answer = r.stdout
        else:
            raise ValueError(decider)
    m = re.search(r"\{.*\}", answer, re.S)
    try:
        return json.loads(m.group(0)) if m else {"option": None, "raw": answer[-500:]}
    except json.JSONDecodeError:
        return {"option": None, "raw": answer[-500:]}


def rule_pick(pt, ev):
    def key(o):
        e = ev.get(o["id"])
        if not e:
            return (-1, 0, 0)
        return (e["wins"] / e["attempts"], -(e["median_s"] or 9999), -e["mean_hits"])
    return {"option": max(pt["options"], key=key)["id"], "reason": "best record"}


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("stage", choices=["options", "explore", "decide", "validate", "report"])
    ap.add_argument("args", nargs="*")
    ap.add_argument("--hosts", default="pro5kvrdma1,pro5kvrdma2,pro5kvrdma3,pro5kvrdma4,pro5kvrdma5,pro5kvrdma6")
    ap.add_argument("--attempts", type=int, default=2)
    ap.add_argument("--jobs", type=int, default=6, help="decider calls in flight")
    a = ap.parse_args()
    OUT.mkdir(parents=True, exist_ok=True)
    pts = options()
    if a.stage == "options":
        print(f"{len(pts)} decision points, {sum(len(p['options']) for p in pts)} options")
        return
    if a.stage in ("explore", "validate"):
        run = a.args[0]
        if a.stage == "explore":
            todo = {(o["scenario"], o["tactic"], p["difficulty"]) for p in pts for o in p["options"]}
        else:
            todo = set()
            for f in OUT.glob("decisions_*.json"):
                for d in json.loads(f.read_text()):
                    o = next((o for o in d["point"]["options"] if o["id"] == d["answer"].get("option")), None)
                    if o:
                        todo.add((o["scenario"], o["tactic"], d["point"]["difficulty"]))
        groups = defaultdict(list)
        for scen, tac, diff in todo:
            groups[(tac, diff)].append(scen)

        def go(item):
            (tac, diff), scens = item
            name = f"{run}_{diff}_{tac or 'plain'}"
            cmd = [sys.executable, str(ROOT / "scripts" / "remote.py"), "run", a.hosts, name, "--",
                   "--scenario", *sorted(set(scens)), "--attempts", str(a.attempts), "--parallel", "64", "--difficulty", diff]
            if tac:
                cmd += ["--tactic", tac]
            subprocess.run(cmd, check=True, stdout=subprocess.DEVNULL)
            print(f"{name}: {len(set(scens))} scenarios done", flush=True)

        # Groups run side by side: each node has hundreds of cores.
        with cf.ThreadPoolExecutor(4) as ex:
            list(ex.map(go, sorted(groups.items())))
        (OUT / f"{a.stage}_{run}.json").write_text(json.dumps(sorted(groups.keys())))
        return
    if a.stage == "decide":
        decider, cond = a.args[0], a.args[1]
        ev_rows = [r for f in OUT.glob("explore_*.json") for r in results_for(json.loads(f.read_text()), f.stem[8:])]
        evs = {d: evidence(ev_rows, d) for d in DIFFS}
        def one(pt):
            ev = evs[pt["difficulty"]] if cond == "evidence" else None
            text = prompt(pt, ev)
            ans = rule_pick(pt, evs[pt["difficulty"]]) if decider == "rule" else ask(decider, text)
            return {"point": pt, "prompt": text, "answer": ans}
        with cf.ThreadPoolExecutor(a.jobs) as ex:
            decisions = list(ex.map(one, pts))
        (OUT / f"decisions_{decider}_{cond}.json").write_text(json.dumps(decisions, ensure_ascii=False, indent=1))
        bad = sum(1 for d in decisions if not any(o["id"] == d["answer"].get("option") for o in d["point"]["options"]))
        print(f"{decider}/{cond}: {len(decisions)} decisions, {bad} unparsable or unknown")
        return
    if a.stage == "report":
        report(pts)


def results_for(groups, run):
    rows = []
    for tac, diff in groups:
        name = f"{run}_{diff}_{tac or 'plain'}"
        for r in results(name):
            r["scenario"] = r["scenario"]  # names already carry ".tactic"
            rows.append(r)
    return rows


def report(pts):
    val = [r for f in OUT.glob("validate_*.json") for r in results_for(json.loads(f.read_text()), f.stem[9:])]
    exp = [r for f in OUT.glob("explore_*.json") for r in results_for(json.loads(f.read_text()), f.stem[8:])]
    vev = {d: evidence(val, d) for d in DIFFS}
    eev = {d: evidence(exp + val, d) for d in DIFFS}
    print(f"{'decider/cond':22} {'points':>6} {'win%':>6} {'median s':>9} {'regret win%':>11} {'picked best':>11}")
    for f in sorted(OUT.glob("decisions_*.json")):
        ds = json.loads(f.read_text())
        wins = att = 0
        times, regret, best_hits = [], [], 0
        for d in ds:
            diff = d["point"]["difficulty"]
            oid = d["answer"].get("option")
            e = vev[diff].get(oid)
            if not e:
                continue
            wins += e["wins"]; att += e["attempts"]
            if e["median_s"]:
                times.append(e["median_s"])
            allrec = [eev[diff].get(o["id"]) for o in d["point"]["options"]]
            best = max((r["wins"] / r["attempts"] for r in allrec if r), default=0)
            mine = eev[diff][oid]["wins"] / eev[diff][oid]["attempts"]
            regret.append(best - mine)
            best_hits += mine >= best
        name = f.stem[10:]
        print(f"{name:22} {len(ds):>6} {100 * wins / max(att, 1):>5.0f}% {statistics.median(times) if times else 0:>9.1f} "
              f"{100 * statistics.mean(regret) if regret else 0:>10.1f}% {best_hits:>5}/{len(ds)}")


if __name__ == "__main__":
    main()
