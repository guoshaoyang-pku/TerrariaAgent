#!/usr/bin/env python3
"""Driver for the goal environment (mod/BossPilot/Learn/GoalEnv.cs, route step "learn_goal"): the chooser of the closed
loop "code proposes futures, the engine previews, a chooser picks".

Each headless server connects here (BOSSPILOT_LEARN_ADDR). Per episode this driver sends the start (a micro start's
seed), the number of candidates N, the tail ticks and whether previews run; at every decision the server sends one
fixed-size message (layout below, sizes in its hello) and waits for the index of the picked candidate.

  message = 6 ints (episode, decision, tick, n, tail or -1 when not previewed or -2 when a shortlist is asked,
                    value collected so far)
          + grid   uint8 [2, gh, gw]     plane 0 bits: 1 blocks, 2 platform, 4 water, 8 lava, 16 outside, 32 tag tile,
                                         64 undiggable; plane 1: pickaxe ticks / 2 (255 = cannot)
          + vec    float32 [nv]          pilot (20) + 4 nearest hostiles x 5
          + tags   float32 [kt, tf]      present, dx, dy (tiles), price (s), cost-to-go (s), kind, item kind, base's tag
          + cands  float32 [nmax, cf]    valid, proposer, tag slot, open chunks, chunks x (move, vert, use),
                                         sum[16] = previewed, seconds, life lost, died, value (s), d cost-to-go x 4 (s),
                                                   vx, vy, grounded, dx, dy (tiles), potential (s), life
                                         tail[6] = ran, seconds, life, died, value (s), potential (s)
  proposer: 0 base, 1 another tag, 2 the last winner shifted, 3 deviation, 4 mutation, 5 random, 6 evade and keep going,
            7 place (bridge, pillar).   use: 0 none, 1-10 dig, 11-13 place, 14-16 strike (the hello's n_prop, n_use).

Choosers: BASE = candidate 0 (the base policy toward the best tag). TEACHER = argmax of value - seconds + potential,
measured after the base-policy tail (or after the candidate's own chunks when the tail is off); a candidate that dies
or ends under the life floor is rejected unless all are. Every arm uses that one score: the potential is the server's
and never negative (round 1's -999 and negative worths come back with the modifier `o`, for a comparison). STUDENT =
argmax of a net (learn/goal_net.py, --student) that sees the context and every candidate's short preview summary.
REFLEX = the same net fed no summaries (--reflex).

Arms: <core>[+<modifiers>][x2].
  core       base (N=1, no previews), basep (N=1, previewed), baset (N=1, a Take and a Restore a decision, no preview),
             t<N> (teacher, tail on), t<N>nt (tail off; t<N>f is the same arm under its round-1 name), s<N> (student,
             short previews), r<N> (reflex, no previews), rl<N> (reflex picks; the candidates are previewed all the same
             so the teacher can label them, and stay what a run with no previews proposes), a<P>k<K> (amortized: the
             reflex ranks P unpreviewed candidates, its top K are previewed and the tail-off teacher picks among those).
  modifiers  what the episode's hands and base policy have beyond digging (none = round 1's set): s strike (swing,
             shoot), p place (bridge, pillar, wall), d the base policy's defence and the evading candidates; r / R the
             previews on a random stream that is not the real one (one a decision / one a candidate: a standing check);
             o round 1's potential. base+sd is the base policy that defends itself; t16nt+spd has everything.
  x2         the fork's standing check: the episode's picks are played again from the same start (row: replay_part).
Arms with a learned leaf value (learn/goal_value.py) and arms that name their net:
  core       v<N> (the tail-off teacher with a net V where the hand potential stood: argmax of value - seconds + V at
             the preview's end, the same mask; a net of goal_value.py with --target ret or tp), m<N> (the same with
             potential + a learned residual R; --target resid or tpresid), c<P>k<K> (a
             shortlist that keeps candidate 0: the reflex ranks P unpreviewed candidates, candidate 0 and its top K
             of the others are previewed and the tail-off teacher picks among those), x<N> (the tail-off teacher
             that, with probability --explore at a decision, follows a random candidate its mask accepts to that
             candidate's end instead of its pick: episodes that come to states a candidate's preview ends in, with
             what was really collected after them, for training a leaf value).
  @name      after the core: the net the arm uses, one of --net name=path (r64@w40+spd, v16@g1+spd, c64k7@w40+spd);
             without it r/rl/a/c arms use --reflex, s arms --student, v arms --vnet, m arms --mixnet.
  modifier   b blind labels (the server's flag 32: a preview does not write the base policy's chunks into its
             candidate, so every candidate stays what a run with no previews proposes).

A server takes a whole start of its state (the id without its last _i) and runs every arm on it, so the arms of a
start share a process; the servers of a state share its queue of starts. Rows: OUT/rows.jsonl (one per episode);
OUT/samples/*.npz (every decision the teacher scored, whoever picked: grid, vec, tags, cands, score, pick = the
teacher's, exec = the pick executed, ret = value collected after the decision) for distillation and relabelling
(DAgger); `--report OUT...` prints the table again, paired differences with intervals resampled by world.

  /data/env/a3b/bin/python learn/goal_loop.py --port 47300 --out .runs/goal/g1 --arms base,base+sd,t16nt+spd --starts 20
"""
import argparse
import collections
import json
import re
import socket
import struct
import threading
import time
from pathlib import Path

import numpy as np

MSG_HELLO, MSG_DECIDE, MSG_PICK, MSG_END, MSG_RESET, MSG_SHORT = 1, 2, 3, 4, 5, 6


def recv_exact(sock, n):
    buf = bytearray(n)
    view, got = memoryview(buf), 0
    while got < n:
        k = sock.recv_into(view[got:], n - got)
        if not k:
            raise ConnectionError("env closed")
        got += k
    return buf


def rint(sock):
    return struct.unpack("<i", recv_exact(sock, 4))[0]


MODS = {"s": 128, "p": 256, "d": 512, "r": 1024, "R": 2048, "o": 4096, "b": 32}
NET = re.compile(r"@([A-Za-z0-9_.-]+)")


def arm_spec(name, tail):
    """name -> (chooser, n, tail ticks, the server's flags, shortlist size). Flags: 2 previews, 8 take only, 16
    shortlist, 32 blind, 64 twice (a final x2: the server plays the episode's picks again from the same start with no
    previews; the row's replay_part is the first tick where the pilot's track parted, -1: none), and the modifiers
    after a `+` (MODS)."""
    name = NET.sub("", name)
    if name.endswith("x2"):
        chooser, n, t, flags, short = arm_spec(name[:-2], tail)
        return (chooser, n, t, flags | 64, short)
    if "+" in name:
        core, mods = name.split("+")
        chooser, n, t, flags, short = arm_spec(core, tail)
        return (chooser, n, t, flags | sum(MODS[c] for c in mods), short)
    if name in ("base", "baset"):
        return ("base", 1, 0, 8 if name == "baset" else 0, 0)
    if name == "basep":
        return ("base", 1, tail, 2, 0)
    if m := re.fullmatch(r"a(\d+)k(\d+)f?", name):
        return ("amortized", int(m[1]), 0, 16, int(m[2]))
    if m := re.fullmatch(r"c(\d+)k(\d+)", name):
        return ("amortized0", int(m[1]), 0, 16, int(m[2]))
    if m := re.fullmatch(r"(v|m|x)(\d+)", name):
        return ({"v": "vteacher", "m": "mix", "x": "explore"}[m[1]], int(m[2]), 0, 2, 0)
    m = re.fullmatch(r"(t|s|rl|r)(\d+)(nt|f)?", name)
    kind, n = m[1], int(m[2])
    if kind == "t":
        return ("teacher", n, 0 if m[3] else tail, 2, 0)
    return ("student", n, 0, 2, 0) if kind == "s" else ("reflex", n, 0, 34 if kind == "rl" else 0, 0)


class Layout:
    def __init__(self, h):
        self.h = h
        self.grid = 2 * h["gw"] * h["gh"]
        self.nv, self.kt, self.tf, self.nmax, self.cf, self.c = h["nv"], h["kt"], h["tf"], h["nmax"], h["cf"], h["chunks"]
        self.size = self.grid + 4 * (self.nv + self.kt * self.tf + self.nmax * self.cf)
        self.sum = 4 + 3 * self.c
        self.tail = self.sum + h["sum_n"]

    def floats(self, body):
        return np.frombuffer(body, dtype="<f4", offset=self.grid)

    def cands(self, body):
        return self.floats(body)[self.nv + self.kt * self.tf:].reshape(self.nmax, self.cf)

    def parts(self, body, n):
        """grid, vec, tags, the first n candidates: what a net scores."""
        f = self.floats(body)
        return (np.frombuffer(body, np.uint8, self.grid).reshape(2, self.h["gh"], self.h["gw"]), f[:self.nv],
                f[self.nv:self.nv + self.kt * self.tf].reshape(self.kt, self.tf), self.cands(body)[:n])


def teacher(c, tail, floor, L):
    """The teacher's scores of the candidates `c` [n, cf] and its pick (previewed candidates only)."""
    if tail > 0:
        secs, life, died, value, pot, ran = (c[:, L.tail + i] for i in (1, 2, 3, 4, 5, 0))
    else:
        secs, life, died, value, pot, ran = (c[:, L.sum + i] for i in (1, 15, 3, 4, 14, 0))
    score = value - secs + pot
    ok = (ran > 0.5) & (died < 0.5) & (life >= floor)
    masked = np.where(ok, score, -1e9) if ok.any() else np.where(died < 0.5, score, score - 1e6)
    masked = np.where(ran > 0.5, masked, -1e12)
    return int(np.argmax(masked)), masked.astype(np.float32)


class Samples:
    """Decisions the teacher scored, kept for distillation: shards of `shard` decisions, one file each."""

    def __init__(self, folder, name, L, shard):
        self.folder, self.name, self.L, self.shard, self.k = folder, name, L, shard, 0
        self.rows, self.count = [], 0
        folder.mkdir(parents=True, exist_ok=True)

    def add(self, rows):
        """An episode's decisions: (body, score, the teacher's pick, n, tail, start seed, decision, tick, the pick
        executed, the chooser's code, value collected after the decision)."""
        self.rows += rows
        if len(self.rows) >= self.shard:
            self.flush()

    def flush(self):
        if not self.rows:
            return
        L, m = self.L, len(self.rows)
        f = np.stack([L.floats(r[0]) for r in self.rows])
        score = np.full((m, L.nmax), -1e9, np.float32)
        for i, r in enumerate(self.rows):
            score[i, :len(r[1])] = r[1]
        meta = np.array([r[2:] for r in self.rows], np.int32)
        np.savez_compressed(
            self.folder / f"{self.name}_{self.k:03d}.npz",
            grid=np.stack([np.frombuffer(r[0], np.uint8, L.grid) for r in self.rows]).reshape(m, 2, L.h["gh"], L.h["gw"]),
            vec=f[:, :L.nv], tags=f[:, L.nv:L.nv + L.kt * L.tf].reshape(m, L.kt, L.tf),
            cands=f[:, L.nv + L.kt * L.tf:].reshape(m, L.nmax, L.cf), score=score,
            pick=meta[:, 0], n=meta[:, 1], tail=meta[:, 2], start_seed=meta[:, 3], decision=meta[:, 4], tick=meta[:, 5],
            exec=meta[:, 6], chooser=meta[:, 7], ret=meta[:, 8].astype(np.float32), hello=json.dumps(L.h))
        self.count += m
        self.k += 1
        self.rows = []


class Jobs:
    def __init__(self, a):
        self.a, self.lock, self.queues = a, threading.Lock(), {}
        self.deadline = time.time() + a.max_wall
        self.arms = a.arms.split(",")

    def next(self, state):
        """The next start of the state: the server that takes it runs every arm on it."""
        with self.lock:
            if state not in self.queues:
                self.queues[state] = collections.deque(range(self.a.start0, self.a.start0 + self.a.starts))
            q = self.queues[state]
            return q.popleft() if q and time.time() < self.deadline else None


CHOOSERS = {"base": 0, "teacher": 1, "student": 2, "reflex": 3, "amortized": 4, "vteacher": 5, "mix": 6, "amortized0": 7, "explore": 8}
# The net an arm uses when it names none (--student, --reflex, --vnet, --mixnet).
DEFAULT_NET = {"student": "student", "reflex": "reflex", "amortized": "reflex", "amortized0": "reflex", "vteacher": "vnet", "mix": "mixnet"}


def serve(sock, a, jobs, nets, out, lock, live):
    samples, name = None, "?"
    try:
        assert rint(sock) == MSG_HELLO
        hello = json.loads(recv_exact(sock, rint(sock)))
        L, name = Layout(hello), hello["id"]
        state = name.rsplit("_", 1)[0]
        with lock:
            with open(out / "hello.jsonl", "a") as f:
                f.write(json.dumps(hello) + "\n")
        if a.samples:
            samples = Samples(out / "samples", name, L, a.shard)
        episode = 0
        todo = []
        while True:
            if not todo:
                seed = jobs.next(state)
                todo = [] if seed is None else [(seed, arm) for arm in jobs.arms]
            if not todo or time.time() > jobs.deadline:
                sock.sendall(struct.pack("<6i", MSG_RESET, -1, 1, 0, 1, 0))
                break
            seed, arm = todo.pop(0)
            chooser, n, tail, flags, short = arm_spec(arm, a.tail)
            net = nets.get(NET.search(arm)[1] if NET.search(arm) else DEFAULT_NET.get(chooser))
            sock.sendall(struct.pack("<6i", MSG_RESET, seed if a.micro else -1, n, tail, flags | (4 if episode < a.trace else 0), a.budget))
            t0, info, kept = time.time(), None, []
            labelled = same = tied = 0
            explore, follow = np.random.default_rng(abs(seed) * 1009 + 7), 0
            while info is None:
                t = rint(sock)
                if t == MSG_END:
                    info = json.loads(recv_exact(sock, rint(sock)))
                    break
                _, decision, tick, nc, mode, sofar = struct.unpack("<6i", recv_exact(sock, 24))
                body = recv_exact(sock, L.size)
                if mode == -2:
                    # The shortlist: the reflex's top candidates; the server previews them and sends the decision again.
                    rank = net.scores(*L.parts(body, nc))[0]
                    if chooser == "amortized0":
                        # Candidate 0 is always previewed, the K others are the reflex's best of the rest.
                        rank = rank.copy()
                        rank[0] = np.inf
                    top = np.argsort(-rank, kind="stable")[:short + (chooser == "amortized0")]
                    mask = sum(1 << int(i) for i in top)
                    sock.sendall(struct.pack("<iII", MSG_SHORT, mask & 0xffffffff, mask >> 32))
                    continue
                pick = 0
                if chooser in ("student", "reflex"):
                    pick = int(np.argmax(net.scores(*L.parts(body, nc))[0]))
                if mode >= 0 and chooser != "base":
                    tpick, score = teacher(L.cands(body)[:nc], mode, hello["floor"], L)
                    if chooser in ("teacher", "amortized", "amortized0"):
                        pick = tpick
                    elif chooser in ("vteacher", "mix"):
                        pick = net.pick(*L.parts(body, nc), a.budget or hello["budget_s"], hello["floor"])[0]
                    elif chooser == "explore":
                        # A random accepted candidate is followed to its end: its first chunk now, then the shifted
                        # winner (candidate 1) for the four decisions after, so the episode really comes to the state
                        # that candidate's preview ended in. Otherwise the teacher's pick.
                        pick, ok = tpick, np.flatnonzero(score > -1e8)
                        if follow > 0 and nc > 1 and L.cands(body)[1, 1] == 2 and score[1] > -1e8:
                            pick, follow = 1, follow - 1
                        elif len(ok) and explore.random() < a.explore:
                            pick, follow = int(explore.choice(ok)), L.c - 1
                        else:
                            follow = 0
                    labelled += 1
                    same += pick == tpick
                    tied += score[pick] >= score[tpick] - 0.01
                    if samples and chooser not in ("amortized", "amortized0"):
                        kept.append((bytes(body), score, tpick, nc, mode, seed, decision, tick, pick, CHOOSERS[chooser], sofar))
                    if a.decisions:
                        with lock:
                            with open(out / "decisions.jsonl", "a") as f:
                                f.write(json.dumps({"id": name, "arm": arm, "start_seed": seed, "d": decision, "tick": tick, "pick": pick,
                                                    "teacher": tpick, "score": float(score[pick]), "best": float(score[tpick]), "base": float(score[0])}) + "\n")
                late = time.time() > jobs.deadline + a.grace
                sock.sendall(struct.pack("<3i", MSG_PICK, pick, 1 if late else 0))
                if late:
                    return
            wall = max(1e-6, time.time() - t0)
            first = info["first_tick"] / 60.0 if info["first_tick"] > 0 else None
            row = dict(info, arm=arm, chooser=chooser, state=state, split="heldout" if f"_s{a.heldout}_" in name else "train",
                       wall_s=round(wall, 2), dps=round(info["decisions"] / wall, 2), game_tps=round(info["ticks"] / wall, 1),
                       engine_tps=round((info["ticks"] + info["preview_ticks"]) / wall, 1), t_first=first,
                       eff=round(info["lb_s"] / first, 4) if first else None, labelled=labelled, same=int(same), tied=int(tied),
                       servers=a.servers)
            with lock:
                with open(out / "rows.jsonl", "a") as f:
                    f.write(json.dumps(row) + "\n")
            if samples and kept:
                samples.add([r[:-1] + (int(info["value"]) - r[-1],) for r in kept])
            episode += 1
    except (ConnectionError, OSError, AssertionError) as e:
        print(f"{name}: {type(e).__name__}: {e}", flush=True)
    finally:
        if samples:
            samples.flush()
        sock.close()
        with lock:
            live[0] -= 1


def mean_se(x):
    x = np.asarray(x, float)
    return (float(x.mean()), float(x.std(ddof=1) / np.sqrt(len(x))) if len(x) > 1 else 0.0) if len(x) else (float("nan"), 0.0)


def by_world(d, worlds, draws=4000):
    """The mean of the paired differences `d` with a 90% interval that resamples worlds, then starts within a world
    (one world: its starts only), and the mean per world."""
    d, worlds = np.asarray(d, float), np.asarray(worlds)
    groups = [d[worlds == w] for w in sorted(set(worlds))]
    rng = np.random.default_rng(0)
    means = []
    for _ in range(draws):
        pick = rng.integers(0, len(groups), len(groups)) if len(groups) > 1 else [0]
        means.append(np.concatenate([rng.choice(groups[i], len(groups[i])) for i in pick]).mean())
    lo, hi = np.percentile(means, [5, 95])
    return float(d.mean()), float(lo), float(hi), {str(w): round(float(g.mean()), 2) for w, g in zip(sorted(set(worlds)), groups)}


PROPOSERS = ("base", "tag", "shift", "dev", "mut", "rand", "evade", "place")
USE_KINDS = ("none", "dig", "place", "strike")
USES = ("dig", "place", "swing", "shot", "throw")


def report(outs, arms=None, pairs=()):
    """The table of one or more runs (`label=OUT` puts `label.` before that run's arm names), then paired differences
    A - B on the starts both arms finished (`pairs` = [(A, B)]; every arm against base when none are given), with 90%
    intervals resampled by world."""
    rows = []
    for o in outs:
        label, _, path = str(o).rpartition("=")
        for l in open(Path(path) / "rows.jsonl"):
            r = json.loads(l)
            r["arm"] = f"{label}.{r['arm']}" if label else r["arm"]
            rows.append(r)
    arms = arms or sorted({r["arm"] for r in rows}, key=lambda s: (len(s), s))
    pairs = list(pairs) or [(arm, b) for arm in arms for b in arms if b.split(".")[-1] == "base" and arm != b]
    summary = {}
    for split in ("train", "heldout"):
        by = {arm: {(r["state"], r["start_seed"]): r for r in rows if r["arm"] == arm and r["split"] == split} for arm in arms}
        for arm in arms:
            rs = list(by[arm].values())
            if not rs:
                continue
            mins = sum(r["ticks"] for r in rs) / 3600.0
            got = [r for r in rs if r["t_first"]]
            v = mean_se([r["value"] for r in rs])
            lab = sum(r.get("labelled", 0) for r in rs)
            tot = lambda key, names: {n: sum(r[key][i] for r in rs if key in r and i < len(r[key])) for i, n in enumerate(names)}
            spent = collections.Counter()
            for r in rs:
                spent.update(r.get("spent", {}))
            summary[f"{split}/{arm}"] = s = {
                "episodes": len(rs), "worlds": len({r["seed"] for r in rs}), "value_s": round(v[0], 2), "value_se": round(v[1], 2),
                "any_target": round(len(got) / len(rs), 3),
                "eff_when_got": round(float(np.mean([r["eff"] for r in got])), 3) if got else None,
                "eff_all": round(float(np.mean([r["eff"] or 0 for r in rs])), 3),
                "t_first_s": round(float(np.mean([r["t_first"] for r in got])), 1) if got else None,
                "hits_per_min": round(sum(r["hits"] for r in rs) / mins, 2), "life_lost_per_min": round(sum(r["life_lost"] for r in rs) / mins, 1),
                "deaths": sum(r["end"] == "died" for r in rs), "death_cost_s": round(float(np.mean([r.get("death_cost", 0) for r in rs])), 2),
                "decisions_per_s": round(float(np.mean([r["dps"] for r in rs])), 2),
                "game_ticks_per_s": round(float(np.mean([r["game_tps"] for r in rs])), 1),
                "engine_ticks_per_s": round(float(np.mean([r["engine_tps"] for r in rs])), 1),
                "wall_s_per_episode": round(float(np.mean([r["wall_s"] for r in rs])), 1),
                "process_hours": round(sum(r["wall_s"] for r in rs) / 3600.0, 2),
                "same_as_teacher": round(sum(r.get("same", 0) for r in rs) / lab, 4) if lab else None,
                "tied_with_teacher": round(sum(r.get("tied", 0) for r in rs) / lab, 4) if lab else None,
                "preview_checks": sum(r.get("preview_checks", 0) for r in rs), "preview_misses": sum(r.get("preview_misses", 0) for r in rs),
                "replays": sum("replay_part" in r for r in rs), "replays_same": sum(r.get("replay_part") == -1 for r in rs),
                "replays_with_hits": sum("replay_part" in r and r["hits"] > 0 for r in rs),
                "leak_checks": sum(r.get("leak_checks", 0) for r in rs), "leaks": sum(r.get("leaks", 0) for r in rs),
                "census_diffs": sum(r.get("census_diff", 0) for r in rs) if any("census_diff" in r for r in rs) else None,
                "picks": tot("picks", PROPOSERS), "use_picks": tot("use_picks", USE_KINDS), "uses": tot("uses", USES), "spent": dict(spent),
                "use_codes": [sum(r["use_codes"][i] for r in rs if "use_codes" in r) for i in range(17)],
                "threat_share": round(sum(r.get("threat_ticks", 0) for r in rs) / max(1, sum(r["ticks"] for r in rs)), 3),
                "reach_old": sum(r.get("reach_old", 0) for r in rs), "reach_new": sum(r.get("reach_new", 0) for r in rs),
                "reach_old_locked": sum(r.get("reach_old_locked", 0) for r in rs), "reach_new_locked": sum(r.get("reach_new_locked", 0) for r in rs),
            }
            print(f"{split:8s}{arm:12s} n={s['episodes']:4d} ({s['worlds']} worlds) value {s['value_s']:6.2f}+-{s['value_se']:.2f}s any {s['any_target']:.2f} "
                  f"eff {s['eff_when_got']} (all {s['eff_all']}) t1 {s['t_first_s']}s hits/min {s['hits_per_min']} life/min {s['life_lost_per_min']} "
                  f"deaths {s['deaths']} (cost {s['death_cost_s']} s an episode) dec/s {s['decisions_per_s']} ticks/s {s['game_ticks_per_s']} "
                  f"(engine {s['engine_ticks_per_s']}) wall {s['wall_s_per_episode']}s ({s['process_hours']} process-h) same as teacher "
                  f"{s['same_as_teacher']} (tied {s['tied_with_teacher']}) preview misses {s['preview_misses']}/{s['preview_checks']} replays the same "
                  f"{s['replays_same']}/{s['replays']} ({s['replays_with_hits']} with hits) leaks {s['leaks']}/{s['leak_checks']} census diffs "
                  f"{s['census_diffs']}\n{'':20s} picks {s['picks']} by use {s['use_picks']} (by code 0-16 {s['use_codes']}) uses {s['uses']} spent {s['spent']} threat share "
                  f"{s['threat_share']} chests come to: old rule {s['reach_old']} ({s['reach_old_locked']} locked), game's reach {s['reach_new']} "
                  f"({s['reach_new_locked']} locked)", flush=True)
        for x, y in pairs:
            both = [k for k in by.get(x, {}) if k in by.get(y, {})]
            if not both:
                continue
            worlds = [by[x][k]["seed"] for k in both]
            dv = by_world([by[x][k]["value"] - by[y][k]["value"] for k in both], worlds)
            dn = by_world([by[x][k]["value"] - by[x][k].get("death_cost", 0) - by[y][k]["value"] + by[y][k].get("death_cost", 0) for k in both], worlds)
            dl = by_world([by[x][k]["life_lost"] - by[y][k]["life_lost"] for k in both], worlds)
            dh = by_world([by[x][k]["hits"] - by[y][k]["hits"] for k in both], worlds)
            dd = [sum(by[z][k]["end"] == "died" for k in both) for z in (x, y)]
            summary[f"{split}/{x}-{y}"] = {
                "paired_n": len(both), "worlds": len(set(worlds)), "d_value": round(dv[0], 2), "d_value_90": [round(dv[1], 2), round(dv[2], 2)],
                "d_value_by_world": dv[3], "d_value_less_death_cost": round(dn[0], 2), "d_value_less_death_cost_90": [round(dn[1], 2), round(dn[2], 2)],
                "d_life_lost": round(dl[0], 1), "d_life_lost_90": [round(dl[1], 1), round(dl[2], 1)], "d_hits": round(dh[0], 2),
                "d_hits_90": [round(dh[1], 2), round(dh[2], 2)], "deaths": dd, "same_traj": sum(by[x][k]["traj"] == by[y][k]["traj"] for k in both)}
            print(f"{split:8s}{x} - {y} on {len(both)} starts, {len(set(worlds))} worlds: value {dv[0]:+.2f} s [{dv[1]:+.2f}, {dv[2]:+.2f}] by world {dv[3]}, "
                  f"less the deaths' price {dn[0]:+.2f} [{dn[1]:+.2f}, {dn[2]:+.2f}], life lost {dl[0]:+.1f} [{dl[1]:+.1f}, {dl[2]:+.1f}], "
                  f"hits {dh[0]:+.2f} [{dh[1]:+.2f}, {dh[2]:+.2f}], deaths {dd[0]} vs {dd[1]}, same trajectory {summary[f'{split}/{x}-{y}']['same_traj']}", flush=True)
    return summary


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--port", type=int, default=47300)
    ap.add_argument("--out", default=".runs/goal/run")
    ap.add_argument("--report", nargs="+", help="only print the table of existing OUTs (label=OUT puts the label before its arm names)")
    ap.add_argument("--pairs", default="", help="paired differences to print, A:B,C:D (default: every arm against base)")
    ap.add_argument("--arms", default="base,base+sd,t16nt+spd", help="<core>[+modifiers][x2]: base, basep, baset, t<N>, t<N>nt, s<N>, r<N>, rl<N>, a<P>k<K>; modifiers s strike, p place, d defence, r/R reseeded previews, o round 1's potential; a final x2 = played twice (the fork's check)")
    ap.add_argument("--student", help="the STUDENT's net (learn/goal_net.py), for s<N>")
    ap.add_argument("--reflex", help="the REFLEX's net, for r<N>, rl<N>, a<P>k<K>, c<P>k<K>")
    ap.add_argument("--vnet", help="the leaf value V (learn/goal_value.py, --target ret), for v<N>")
    ap.add_argument("--mixnet", help="the learned residual R (learn/goal_value.py, --target resid), for m<N>")
    ap.add_argument("--explore", type=float, default=0.1, help="x<N> arms: the chance at a decision to start following a random accepted candidate to its end")
    ap.add_argument("--net", action="append", default=[], help="name=path: a net an arm names with @name (a chooser of goal_net.py or a leaf value of goal_value.py; path*0.25 scales a leaf value's output)")
    ap.add_argument("--starts", type=int, default=10, help="micro starts per state (seeds start0..start0+starts-1)")
    ap.add_argument("--start0", type=int, default=0)
    ap.add_argument("--micro", type=int, default=1, help="0: every episode from the step's own start")
    ap.add_argument("--tail", type=int, default=90, help="ticks of the base policy after a candidate's chunks")
    ap.add_argument("--budget", type=int, default=0, help="an episode's game seconds (0: the step's max_seconds)")
    ap.add_argument("--heldout", default="1836", help="world seed reported apart")
    ap.add_argument("--samples", type=int, default=1, help="keep the teacher's decisions (OUT/samples)")
    ap.add_argument("--shard", type=int, default=2000)
    ap.add_argument("--decisions", type=int, default=0, help="1: a JSON row per teacher decision (OUT/decisions.jsonl)")
    ap.add_argument("--trace", type=int, default=0, help="the first episodes of every server print a line per decision in their log")
    ap.add_argument("--max-wall", type=float, default=36000, help="seconds after which no new episode starts")
    ap.add_argument("--grace", type=float, default=600, help="seconds after that at which running episodes are cut")
    ap.add_argument("--idle", type=float, default=900, help="seconds to wait for the first server")
    ap.add_argument("--servers", type=int, default=1, help="servers expected (the driver ends when that many came and all left)")
    a = ap.parse_args()
    pairs = [tuple(p.split(":")) for p in a.pairs.split(",") if p]
    if a.report:
        report(a.report, pairs=pairs)
        return
    out = Path(a.out)
    out.mkdir(parents=True, exist_ok=True)
    (out / "args.json").write_text(json.dumps(vars(a)))
    jobs, lock, live, seen = Jobs(a), threading.Lock(), [0], 0
    nets = {}
    if a.student or a.reflex:
        import torch
        import goal_net
        torch.set_num_threads(1)
        nets = {k: goal_net.Chooser(p) for k, p in (("student", a.student), ("reflex", a.reflex)) if p}
    named = [x.split("=", 1) for x in a.net] + [[k, p] for k, p in (("vnet", a.vnet), ("mixnet", a.mixnet)) if p]
    if named:
        import torch
        import goal_net
        import goal_value
        torch.set_num_threads(1)
        for k, p in named:
            p, _, scale = p.partition("*")
            value = torch.load(p, map_location="cpu", weights_only=False)["meta"].get("kind") == "value"
            nets[k] = goal_value.Value(p, float(scale or 1.0)) if value else goal_net.Chooser(p)
    for net in nets.values():
        # Torch's first calls in this thread, before the servers' threads share the nets.
        if hasattr(net, "warm"):
            net.warm()
    for arm in jobs.arms:
        # Every learned arm has its net, and a leaf value of the kind the arm adds up (v: V alone, m: potential + R).
        chooser = arm_spec(arm, a.tail)[0]
        key = NET.search(arm)[1] if NET.search(arm) else DEFAULT_NET.get(chooser)
        if key is not None:
            assert key in nets, f"arm {arm}: no net {key}"
            want = {"vteacher": False, "mix": True}.get(chooser)
            assert getattr(nets[key], "mix", None) == want, f"arm {arm}: net {key} is not the kind of net the arm needs"
    srv = socket.socket()
    srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    srv.bind(("127.0.0.1", a.port))
    srv.listen(512)
    srv.settimeout(5)
    t0 = time.time()
    print(f"listening on {a.port}, arms {jobs.arms}, {a.starts} starts a state", flush=True)
    while True:
        try:
            s, _ = srv.accept()
            s.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
            with lock:
                live[0] += 1
            seen += 1
            threading.Thread(target=serve, args=(s, a, jobs, nets, out, lock, live), daemon=True).start()
        except socket.timeout:
            pass
        if (seen >= a.servers and live[0] == 0) or (seen < a.servers and time.time() - t0 > a.idle and live[0] == 0) \
                or time.time() > jobs.deadline + a.grace + 60:
            break
    print(f"done: {seen} servers, {time.time() - t0:.0f} s", flush=True)
    if (out / "rows.jsonl").exists():
        (out / "summary.json").write_text(json.dumps(report([out], jobs.arms, pairs), indent=1))
    n = sum(len(np.load(f)["pick"]) for f in (out / "samples").glob("*.npz")) if (out / "samples").exists() else 0
    print(f"samples: {n} decisions in {out / 'samples'}", flush=True)


if __name__ == "__main__":
    main()
