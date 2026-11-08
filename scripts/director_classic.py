#!/usr/bin/env python3
"""Classic director: a model decides, during a fresh-character run to the Wall of Flesh, where the pilot goes and what it does
next. The route's own steps (scripts/chain_c.json) do the work.

The server runs in director mode (job "director": true, mod/BossPilot/Campaign/Director.cs). At each boundary it writes a
report (the last batch's steps and deaths, the pilot, the bag, the town, the unopened chests near the pilot with their kind and
a rough travel time, never their contents) and waits, with no game time passing, for the next command. This script answers
with one batch per decision:

  {"script": "slice", "name": NAME, "skip": [STEP, ...]}   a stretch of chain_c (configs/director_classic.json), minus
                                                          optional steps the decider skips
  {"script": "tour", "chests": [ID, ...], "seconds": S}    open these chests in this order (ids from the report), for S s
  {"script": "buy", "item": "Dynamite"|"Grenade"|"Bomb", "count": N}   at the Demolitionist, selling loot first
  {"script": "shop", "npc": NAME, "items": {ITEM: N}}      buy from a town NPC
  {"script": "chop", "count": N}                           wood near the pilot
  {"script": "home"} | {"script": "wait", "until": "day"|"night"} | {"script": "stop", "reason": ...}

A reload (a death undone from a checkpoint) restarts the server, which reports "start" again with the step it resumed at;
the rest of the batch is sent again, and no decision is asked.

Deciders: "claude" (the local Claude Code CLI, `claude -p`), "codex" (scripts/director.py's pinned Codex), and "rule"
(chain_c's order of stretches, the comparison).

  python3 scripts/director_classic.py run --name lc1 --seed 1088 --decider claude --host pro5kvrdma4
  python3 scripts/director_classic.py run --name lr1 --seed 1088 --decider rule --host pro5kvrdma4

Output in .runs/<name>/director/: decisions.jsonl (prompt size, latency, answer, outcome), batches.jsonl, summary.json.
"""
import argparse
import json
import re
import subprocess
import sys
import tempfile
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "scripts"))
import director as dr  # noqa: E402
import run_campaign as rc  # noqa: E402
import run_trials as rt  # noqa: E402

CATALOG = json.loads((ROOT / "configs" / "director_classic.json").read_text())
ROUTE = rc.load_route(ROOT / CATALOG["route"])
SEGS = {s["name"]: s for s in ROUTE["segments"]}
LABELS = [s["name"] for s in ROUTE["segments"]]
LANE = "/data/terraria_agent/lanes/llmdir"
REMOTE_ENV = (f"BOSSPILOT_TML=/data/terraria_agent/tml BOSSPILOT_DOTNET_ROOT=/data/terraria_agent/dotnet "
              f"BOSSPILOT_BUILD={LANE}/build")
CLAUDE_MODEL = "claude-sonnet-5-5"
# Items the bag keeps across batches: everything any step of the route names.
KEEP = sorted({n for s in ROUTE["segments"] for n in [*(s.get("item") or "").split("|"), *(s.get("items") or {}), *(s.get("skip_if") or {}),
                                                      *(s.get("skip_any") or {})] if n} | {"Dynamite", "Grenade", "Bomb", "RecallPotion"})


def slice_segments(name, skip=()):
    s = CATALOG["slices"][name]
    i, j = LABELS.index(s["from"]), LABELS.index(s["to"])
    segs = [dict(x) for x in ROUTE["segments"][i:j + 1]]
    # Only optional steps may be skipped: a skipped required step would fail the batch anyway.
    return [x for x in segs if not (x["name"] in skip and x.get("optional"))]


def tagged(segs, tag):
    """Unique labels per batch; jumps and on_fail/on_death targets outside the batch are dropped (the decider handles those)."""
    names = {s["name"] for s in segs}
    out = []
    for s in segs:
        s = dict(s)
        s["name"] = f"{tag}_{s['name']}"
        for key in ("on_fail", "on_death", "reload_to"):
            if key in s:
                if s[key] in names:
                    s[key] = f"{tag}_{s[key]}"
                else:
                    del s[key]
        if s["type"] == "jump":
            if s.get("target") not in names:
                continue
            s["target"] = f"{tag}_{s['target']}"
        out.append(s)
    return out


def segments_for(dec, report):
    """The batch a decision runs (untagged), or a string saying why it can't."""
    script = dec.get("script")
    if script == "slice":
        if dec.get("name") not in CATALOG["slices"]:
            return f"unknown slice {dec.get('name')}"
        return slice_segments(dec["name"], set(dec.get("skip") or []))
    if script == "tour":
        known = {c["id"]: c for c in report.get("chests") or []}
        stops = [[*known[i]["tile"], int(known[i]["est_s"])] for i in dec.get("chests") or [] if i in known]
        if not stops:
            return "no known chest ids in the tour"
        seed = report["world"].get("seed") or ""
        secs = int(dec.get("seconds") or 300)
        return [{"name": "tour", "type": "chest_tour", "tour": {seed: stops}, "count": secs, "max_seconds": secs + 120,
                 "optional": True, "attempts": 1, "checkpoint": True}]
    if script == "buy":
        return [{"name": "buy", "type": "buy_dynamite", "item": dec.get("item", "Dynamite"), "count": int(dec.get("count") or 1),
                 "sell": ["auto"], "max_seconds": 420, "optional": True, "attempts": 1}]
    if script == "shop":
        return [{"name": "shop", "type": "shop", "target": dec.get("npc", "Merchant"), "items": dec.get("items") or {},
                 "max_seconds": 300, "optional": True, "attempts": 1}]
    if script == "chop":
        return [{"name": "chop", "type": "chop", "count": int(dec.get("count") or 50), "max_seconds": 900, "attempts": 1, "optional": True}]
    if script == "home":
        return [{"name": "home", "type": "home", "max_seconds": 1500, "optional": True, "attempts": 1}]
    if script == "wait":
        return [{"name": "wait", "type": "wait", "until": dec.get("until", "night"), "max_seconds": 1500, "optional": True, "attempts": 1}]
    return f"unknown script {script}"


# ---------------------------------------------------------------- deciders

KEY_ITEMS = ["Dynamite", "Grenade", "Bomb", "RecallPotion", "LesserHealingPotion", "HealingPotion", "SandstorminaBottle", "HermesBoots",
             "EmptyBucket", "LavaBucket", "Wood", "DirtBlock", "WoodenArrow", "FlamingArrow", "LifeCrystal", "Bone", "GoldenKey",
             "WoodPlatform", "Torch", "Rope", "WoodenDoor", "WorkBench"]


def state(r):
    inv = r.get("inventory") or {}
    p = r.get("player") or {}
    w = r.get("world") or {}
    deaths = {}
    for d in r.get("deaths_batch") or []:
        deaths[d.get("cause")] = deaths.get(d.get("cause"), 0) + 1
    return {
        "game_seconds": r["game_seconds"], "day": w.get("day"), "time": w.get("time"), "boundary": r["reason"],
        "deaths_total": r["deaths_total"], "deaths_last_batch_by_cause": deaths,
        "last_batch": [{k: b.get(k) for k in ("segment", "result", "seconds", "deaths", "gained")} for b in (r.get("batch") or [])][-14:],
        "life": [p.get("life"), p.get("life_max")], "coins_silver": round((p.get("coins_copper") or 0) / 100, 1),
        "tile": p.get("tile"), "accessories": p.get("accessories"), "free_slots": p.get("free_slots"),
        "items": {k: inv[k] for k in KEY_ITEMS if k in inv},
        "downed": {k: v for k, v in (w.get("downed") or {}).items() if v},
        "town": w.get("town"), "landmarks": w.get("landmarks"), "bridge": w.get("bridge"),
        "chests_near": r.get("chests") or [],
    }


def prompt(r, history):
    lines = [
        "You direct a Terraria Classic speedrun agent: a scripted pilot on a fresh character, headless, aiming to kill the Wall of",
        "Flesh as early as possible on the game clock. Scripts do the moving, digging, fighting; you decide at each boundary what to",
        "do next and where to go. The game is paused while you think.",
        "Route rules (from the user; not negotiable):",
        *[f"- {f}" for f in CATALOG["rules"]],
        "Facts:",
        *[f"- {f}" for f in CATALOG["facts"]],
        "Route stretches (slices, in the usual order; wr_end_s = the world record's run time at the end of that stage):",
    ]
    for k in CATALOG["order"] + ["regroup"]:
        v = CATALOG["slices"][k]
        extra = "".join(f", {key} {v[key]}" for key in ("wr_end_s", "our_median_end_s") if key in v)
        opt = [x["name"] for x in slice_segments(k) if x.get("optional")]
        lines.append(f"- {k}: {v['desc']}{extra}. Optional steps: {', '.join(opt) or 'none'}")
    lines += [
        "Scripts (answer exactly one):",
        '- {"script": "slice", "name": NAME, "skip": [optional step names]}',
        '- {"script": "tour", "chests": [chest ids from chests_near, in visiting order], "seconds": S}: open these chests within S s',
        '  (gold, ivy, rich mahogany and other underground chests carry the money and gear; est_s is a rough one-way time from here)',
        '- {"script": "buy", "item": "Dynamite"|"Grenade"|"Bomb", "count": N}: at the Demolitionist, selling loot first, buys what coins allow',
        '- {"script": "shop", "npc": "Merchant", "items": {"LesserHealingPotion": 10}}',
        '- {"script": "chop", "count": N}, {"script": "home"}, {"script": "wait", "until": "day"|"night"}',
        '- {"script": "stop", "reason": "..."}: give the run up',
        "A slice that failed part-way can be called again; its finished steps re-check themselves. After a lost Skeletron fight,",
        "use regroup, then skeletron again. The fixed order is a fallback, not a rule: reorder, skip optional steps, tour chests you",
        "choose, buy what the next stages need. Keep the coins for the Dynamite the Wall and Skeletron need.",
        "Decisions so far (latest last):",
    ]
    for h in history[-16:]:
        lines.append(f"- {json.dumps(h['decision'], ensure_ascii=False)} -> {h.get('outcome')} "
                     f"({h.get('game_seconds', 0):.0f} game s, {h.get('deaths', 0)} deaths)")
    lines.append("Current state:")
    lines.append(json.dumps(state(r), ensure_ascii=False))
    lines.append('Answer with JSON only: {"script": ..., <parameters>, "reason": "<one sentence>"}')
    return "\n".join(lines)


def ask_claude(text):
    with tempfile.TemporaryDirectory() as d:
        for timeout in (300, 300):
            try:
                r = subprocess.run(["claude", "-p", "--model", CLAUDE_MODEL, "--output-format", "text"], input=text, text=True,
                                   cwd=d, capture_output=True, timeout=timeout)
            except subprocess.TimeoutExpired:
                continue
            m = re.search(r"\{.*\}", r.stdout, re.S)
            try:
                return json.loads(m.group(0)) if m else {"script": None, "raw": r.stdout[-500:]}
            except json.JSONDecodeError:
                return {"script": None, "raw": r.stdout[-500:]}
    return {"script": None, "raw": "timeout"}


def violation(dec, history):
    """A required stretch (CATALOG "required": stretch -> the stretch it must come before) not yet run, or None."""
    if dec.get("script") != "slice":
        return None
    done = {h["decision"].get("name") for h in history if h["decision"].get("script") == "slice"}
    order = CATALOG["order"]
    if dec.get("name") not in order:
        return None
    for need, before in CATALOG["required"].items():
        if need not in done and order.index(dec["name"]) >= order.index(before):
            return need
    return None


def decide_rule(r, history):
    """chain_c's order: each stretch once; a lost Skeletron fight regroups and tries again (three times)."""
    done = [h["decision"].get("name") for h in history if h["decision"].get("script") == "slice"]
    last = history[-1] if history else None
    if last and last["decision"].get("name") == "skeletron" and not (r["world"].get("downed") or {}).get("skeletron"):
        if done.count("skeletron") >= 3:
            return {"script": "stop", "reason": "Skeletron lost three times"}
        return {"script": "slice", "name": "regroup", "reason": "lost Skeletron: regroup"}
    if last and last["decision"].get("name") == "regroup":
        return {"script": "slice", "name": "skeletron", "reason": "again after regroup"}
    for k in CATALOG["order"]:
        if k not in done:
            return {"script": "slice", "name": k, "reason": "fixed order"}
    return {"script": "stop", "reason": "fixed order finished"}


# ---------------------------------------------------------------- run

def launch(args, job_path):
    cmd = ["--route", str(job_path), "--run", args.name, "--seed", str(args.seed), "--evil", args.evil, "--timeout", str(args.timeout),
           "--no-build"]
    if args.record:
        cmd += ["--record", f".runs/{args.name}/rec"]
    if not args.host:
        p = subprocess.Popen([sys.executable, str(ROOT / "scripts" / "run_campaign.py"), *cmd], cwd=ROOT,
                             stdout=open(ROOT / ".runs" / f"{args.name}.out", "w"), stderr=subprocess.STDOUT)
        return dr.Mailbox(rt.RUNS / args.name / "w0" / "out" / "mailbox"), (lambda: p.poll() is None)
    host = args.host
    rsync = ["rsync", "-az", "--exclude", "__pycache__"]
    subprocess.run(["ssh", host, f"mkdir -p {LANE}/repo/.runs/_saves {LANE}/build/Mods"], check=True)
    subprocess.run([*rsync, str(ROOT / "scripts"), str(ROOT / "configs"), f"{host}:{LANE}/repo/"], check=True)
    subprocess.run([*rsync, str(rt.BUILD / "Mods" / "BossPilot.tmod"), f"{host}:{LANE}/build/Mods/"], check=True)
    # The node's shared world templates into the lane (never overwrites).
    subprocess.run(["ssh", host, f"for w in /data/terraria_agent/repo/.runs/_world*; do [ -e {LANE}/repo/.runs/$(basename $w) ] || "
                                 f"rsync -a --exclude out $w {LANE}/repo/.runs/; done"], check=True)
    remote_job = f".runs/_saves/{args.name}.job.json"
    subprocess.run([*rsync, str(job_path), f"{host}:{LANE}/repo/{remote_job}"], check=True)
    rcmd = [c if c != str(job_path) else remote_job for c in cmd]
    # The server detached in its own group, so this ssh returns at once (a backgrounded "a && b &" would hold the channel).
    subprocess.run(["ssh", host, f"cd {LANE}/repo && rm -rf .runs/{args.name} && (setsid nohup env {REMOTE_ENV} python3 scripts/run_campaign.py "
                    + " ".join(rcmd) + f" > .runs/{args.name}.out 2>&1 < /dev/null &)"], check=True, stdin=subprocess.DEVNULL)
    mb = dr.Mailbox(f"{LANE}/repo/.runs/{args.name}/w0/out/mailbox", host)
    return mb, (lambda: subprocess.run(["ssh", host, f"pgrep -f '[r]un_campaign.py.*--run {args.name} '"], capture_output=True).returncode == 0)


def outcome(r, segs):
    rows = r.get("batch") or []
    bad = [f"{b['segment'].split('_', 1)[1]} {b['result']}" for b in rows if b["result"] != "success"]
    return f"{r['reason']}; {len(rows)}/{len(segs)} steps ran" + (f"; not success: {', '.join(bad)}" if bad else "")


def run(args):
    out = rt.RUNS / args.name / "director"
    out.mkdir(parents=True, exist_ok=True)
    job = {k: v for k, v in ROUTE.items() if k not in ("segments", "_doc")}
    job.update({"director": True, "segments": [], "director_timeout": 4 * 3600, "max_game_hours": args.max_game_hours})
    job_path = out / "job.json"
    job_path.write_text(json.dumps(job, indent=1))
    mb, alive = launch(args, job_path)
    decisions = open(out / "decisions.jsonl", "a")
    batches = open(out / "batches.jsonl", "a")
    history, n = [], 1
    t0, model_s, calls, reloads = time.time(), 0.0, 0, 0
    sent = None  # the running batch's segments (tagged), for a reload's resend
    start_s = deaths0 = None
    end = None
    while True:
        r = mb.wait(n, alive)
        if r is None:
            end = "no report: the server stopped"
            break
        n = r["n"]
        if start_s is None:
            start_s, deaths0 = r["game_seconds"], r["deaths_total"]
        batches.write(json.dumps({"n": n, "reason": r["reason"], "game_seconds": r["game_seconds"], "batch": r.get("batch"),
                                  "deaths": r.get("deaths_batch"), "resumed_at": r.get("resumed_at")}) + "\n")
        batches.flush()
        if r.get("goal_defeated"):
            end = "goal wall_of_flesh defeated"
            if history:
                history[-1]["outcome"] = "Wall of Flesh defeated"
            mb.send(n, {"finish": end})
            break
        if r["reason"] == "start" and sent:
            # A reload: the rest of the batch from the step it resumed at (from its start when the checkpoint was the
            # batch's own first one, saved before its steps were added).
            reloads += 1
            names = [s["name"] for s in sent]
            rest = sent[names.index(r["resumed_at"]):] if r.get("resumed_at") in names else sent
            print(f"  reload {reloads}: resending {len(rest)} steps from {r.get('resumed_at') or 'the batch start'}", flush=True)
            mb.send(n, {"segments": rest, "keep": KEEP, "same_death": 0, "events": False})
            n += 1
            continue
        if history and "outcome" not in history[-1]:
            h = history[-1]
            h.update(outcome=outcome(r, sent or []), game_seconds=r["game_seconds"] - h["at_s"], deaths=r["deaths_total"] - h["at_deaths"])
            decisions.write(json.dumps({"n": n, "outcome": h["outcome"], "game_seconds": h["game_seconds"], "deaths": h["deaths"]}) + "\n")
            print(f"  -> {h['outcome']} ({h['game_seconds']:.0f} game s, {h['deaths']} deaths)", flush=True)
        if len(history) >= args.max_decisions:
            end = f"director: {args.max_decisions} decisions"
            mb.send(n, {"finish": end})
            break
        text = prompt(r, history)
        t1 = time.time()
        if args.decider == "claude":
            dec = ask_claude(text)
            calls += 1
        elif args.decider == "codex":
            dec = dr.ask_codex(text)
            calls += 1
        else:
            dec = decide_rule(r, history)
        need = violation(dec, history)
        if need and args.decider != "rule":
            # A route rule broken: asked once more with the rule named, then the required stretch runs.
            calls += 1
            again = text + f"\nRejected: slice {dec.get('name')} needs slice {need} first (route rules). Answer again."
            dec = ask_claude(again) if args.decider == "claude" else dr.ask_codex(again)
            if violation(dec, history) or not dec.get("script"):
                dec = {"script": "slice", "name": need, "reason": f"route rule: {need} before {CATALOG['required'][need]}"}
        lat = time.time() - t1
        model_s += lat
        segs = segments_for(dec, r) if dec.get("script") not in (None, "stop") else None
        if dec.get("script") is None or isinstance(segs, str):
            why = dec.get("raw") if dec.get("script") is None else segs
            dec = decide_rule(r, history) | {"reason": f"fallback to the rule: {why}"[:300]}
            segs = segments_for(dec, r) if dec["script"] != "stop" else None
        print(f"[{r['game_seconds']:.0f} s] decide ({args.decider}, {lat:.0f} s): {json.dumps(dec, ensure_ascii=False)}", flush=True)
        decisions.write(json.dumps({"n": n, "game_seconds": r["game_seconds"], "decider": args.decider,
                                    "model": CLAUDE_MODEL if args.decider == "claude" else dr.CODEX_MODEL if args.decider == "codex" else None,
                                    "latency_s": round(lat, 1), "prompt_chars": len(text), "decision": dec}, ensure_ascii=False) + "\n")
        decisions.flush()
        if dec["script"] == "stop":
            end = f"director stopped: {dec.get('reason')}"
            mb.send(n, {"finish": end})
            break
        history.append({"decision": {k: v for k, v in dec.items() if k not in ("reason", "raw")}, "at_s": r["game_seconds"],
                        "at_deaths": r["deaths_total"]})
        sent = tagged(segs, f"d{len(history)}")
        # Budgets and interrupts stay off: each batch runs to its end like the fixed route, so the two compare.
        mb.send(n, {"segments": sent, "keep": KEEP, "same_death": 0, "events": False, "checkpoint": True})
        n += 1
    last = r or {}
    summary = {"name": args.name, "seed": args.seed, "decider": args.decider,
               "model": CLAUDE_MODEL if args.decider == "claude" else dr.CODEX_MODEL if args.decider == "codex" else None,
               "end": end, "wall_defeated": end == "goal wall_of_flesh defeated",
               "game_seconds": last.get("game_seconds"), "deaths": (last.get("deaths_total") or 0) - (deaths0 or 0), "reloads": reloads,
               "decisions": len(history), "model_calls": calls, "model_seconds": round(model_s, 1),
               "director_wait_seconds": last.get("director_wait_seconds"), "wall_seconds": round(time.time() - t0, 1),
               "cheat_counters": last.get("cheat_counters")}
    (out / "summary.json").write_text(json.dumps(summary, indent=1))
    print(json.dumps(summary), flush=True)
    if args.host:
        subprocess.run(["rsync", "-az", "--exclude", "Worlds", "--exclude", "Mods", "--exclude", "*.wld", "--exclude", "*.twld",
                        "--exclude", "checkpoints", f"{args.host}:{LANE}/repo/.runs/{args.name}/", f"{rt.RUNS / args.name}/"])


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("cmd", choices=["run", "prompt"])
    ap.add_argument("--name")
    ap.add_argument("--seed", type=int, default=1088)
    ap.add_argument("--evil", default="crimson")
    ap.add_argument("--decider", choices=["claude", "codex", "rule"], default="claude")
    ap.add_argument("--host", help="worker node for the server (the director stays here)")
    ap.add_argument("--timeout", type=int, default=12 * 3600, help="wall seconds for the whole run")
    ap.add_argument("--record", action="store_true")
    ap.add_argument("--max-game-hours", type=float, default=6)
    ap.add_argument("--max-decisions", type=int, default=60)
    ap.add_argument("--report", help="prompt: a report json to render the prompt for")
    a = ap.parse_args()
    if a.cmd == "prompt":
        print(prompt(json.loads(Path(a.report).read_text()), []))
    else:
        run(a)


if __name__ == "__main__":
    main()
