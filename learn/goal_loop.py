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

Choosers: BASE = candidate 0 (the base policy toward the best tag). TEACHER = argmax of value - seconds + potential,
measured after the base-policy tail (or after the candidate's own chunks when the tail is off); a candidate that dies
or ends under the life floor is rejected unless all are. STUDENT = argmax of a net (learn/goal_net.py, --student) that
sees the context and every candidate's short preview summary. REFLEX = the same net fed no summaries (--reflex).
Arms: base (N=1, no previews), basep (N=1, previewed: the restore check), baset (N=1, a Take and a Restore a decision,
no preview), t<N> (teacher, tail on), t<N>nt (tail off), s<N> (student, short previews), r<N> (reflex, no previews),
rl<N> (reflex picks; the candidates are previewed all the same so the teacher can label them, and stay what a run with
no previews proposes), a<P>k<K> (amortized: the reflex ranks P unpreviewed candidates, its top K are previewed and the
tail-off teacher picks among those). A final `f` (t16f, s16f, rl16f, a64k8f) scores with the floored teacher: the
potential counts as 0 when negative, tail off. The plain potential is -999 when targets are open but none is on a
table from where the candidate ends, and negative when the best open target cannot be had in the time left, so the
plain teacher often prefers standing next to a target to collecting it.

Every server of a state (the id without its last _i) draws from that state's queue of (start seed, arm), start by start,
so every arm runs the same starts. Rows: OUT/rows.jsonl (one per episode); OUT/samples/*.npz (every decision the
teacher scored, whoever picked: grid, vec, tags, cands, score, pick = the teacher's, exec = the pick executed, ret =
value collected after the decision) for distillation and relabelling (DAgger); `--report OUT...` prints the table again.

  /data/env/a3b/bin/python learn/goal_loop.py --port 47300 --out .runs/goal/g1 --arms base,t4,t16 --starts 20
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


def arm_spec(name, tail):
    """name -> (chooser, n, tail ticks, the server's flags (2 previews, 8 take only, 16 shortlist, 32 blind), shortlist
    size, the teacher's potential floored at 0)."""
    if name in ("base", "baset"):
        return ("base", 1, 0, 8 if name == "baset" else 0, 0, False)
    if name == "basep":
        return ("base", 1, tail, 2, 0, False)
    if m := re.fullmatch(r"a(\d+)k(\d+)(f)?", name):
        return ("amortized", int(m[1]), 0, 16, int(m[2]), bool(m[3]))
    m = re.fullmatch(r"(t|s|rl|r)(\d+)(nt|f)?", name)
    kind, n, fix = m[1], int(m[2]), m[3] == "f"
    if kind == "t":
        return ("teacher", n, 0 if m[3] else tail, 2, 0, fix)
    return ("student", n, 0, 2, 0, fix) if kind == "s" else ("reflex", n, 0, 34 if kind == "rl" else 0, 0, fix)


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


def teacher(c, tail, floor, L, fix=False):
    """The teacher's scores of the candidates `c` [n, cf] and its pick (previewed candidates only); `fix`: a negative
    potential counts as 0."""
    if tail > 0:
        secs, life, died, value, pot, ran = (c[:, L.tail + i] for i in (1, 2, 3, 4, 5, 0))
    else:
        secs, life, died, value, pot, ran = (c[:, L.sum + i] for i in (1, 15, 3, 4, 14, 0))
    score = value - secs + (np.maximum(pot, 0.0) if fix else pot)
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
        with self.lock:
            if state not in self.queues:
                self.queues[state] = collections.deque(
                    (s, arm) for s in range(self.a.start0, self.a.start0 + self.a.starts) for arm in self.arms)
            q = self.queues[state]
            return q.popleft() if q and time.time() < self.deadline else None

    def left(self):
        with self.lock:
            return sum(len(q) for q in self.queues.values())


CHOOSERS = {"base": 0, "teacher": 1, "student": 2, "reflex": 3, "amortized": 4}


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
        while True:
            job = jobs.next(state)
            if job is None:
                sock.sendall(struct.pack("<6i", MSG_RESET, -1, 1, 0, 1, 0))
                break
            seed, arm = job
            chooser, n, tail, flags, short, fix = arm_spec(arm, a.tail)
            sock.sendall(struct.pack("<6i", MSG_RESET, seed if a.micro else -1, n, tail, flags | (4 if episode < a.trace else 0), a.budget))
            t0, info, kept = time.time(), None, []
            labelled = same = tied = 0
            while info is None:
                t = rint(sock)
                if t == MSG_END:
                    info = json.loads(recv_exact(sock, rint(sock)))
                    break
                _, decision, tick, nc, mode, sofar = struct.unpack("<6i", recv_exact(sock, 24))
                body = recv_exact(sock, L.size)
                if mode == -2:
                    # The shortlist: the reflex's top candidates; the server previews them and sends the decision again.
                    top = np.argsort(-nets["reflex"].scores(*L.parts(body, nc))[0], kind="stable")[:short]
                    mask = sum(1 << int(i) for i in top)
                    sock.sendall(struct.pack("<iII", MSG_SHORT, mask & 0xffffffff, mask >> 32))
                    continue
                pick = 0
                if chooser in ("student", "reflex"):
                    pick = int(np.argmax(nets[chooser].scores(*L.parts(body, nc))[0]))
                if mode >= 0 and chooser != "base":
                    tpick, score = teacher(L.cands(body)[:nc], mode, hello["floor"], L, fix)
                    if chooser in ("teacher", "amortized"):
                        pick = tpick
                    labelled += 1
                    same += pick == tpick
                    tied += score[pick] >= score[tpick] - 0.01
                    if samples and chooser != "amortized":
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
                       eff=round(info["lb_s"] / first, 4) if first else None, labelled=labelled, same=int(same), tied=int(tied))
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


def report(outs, arms=None, pairs=()):
    """The table of one or more runs (`label=OUT` puts `label.` before that run's arm names), then paired differences
    A - B on the starts both arms finished (`pairs` = [(A, B)]; every arm against base when none are given)."""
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
            summary[f"{split}/{arm}"] = s = {
                "episodes": len(rs), "value_s": round(v[0], 2), "value_se": round(v[1], 2), "any_target": round(len(got) / len(rs), 3),
                "eff_when_got": round(float(np.mean([r["eff"] for r in got])), 3) if got else None,
                "eff_all": round(float(np.mean([r["eff"] or 0 for r in rs])), 3),
                "t_first_s": round(float(np.mean([r["t_first"] for r in got])), 1) if got else None,
                "hits_per_min": round(sum(r["hits"] for r in rs) / mins, 2), "life_lost_per_min": round(sum(r["life_lost"] for r in rs) / mins, 1),
                "deaths": sum(r["end"] == "died" for r in rs), "decisions_per_s": round(float(np.mean([r["dps"] for r in rs])), 2),
                "game_ticks_per_s": round(float(np.mean([r["game_tps"] for r in rs])), 1),
                "engine_ticks_per_s": round(float(np.mean([r["engine_tps"] for r in rs])), 1),
                "wall_s_per_episode": round(float(np.mean([r["wall_s"] for r in rs])), 1),
                "process_hours": round(sum(r["wall_s"] for r in rs) / 3600.0, 2),
                "same_as_teacher": round(sum(r.get("same", 0) for r in rs) / lab, 4) if lab else None,
                "tied_with_teacher": round(sum(r.get("tied", 0) for r in rs) / lab, 4) if lab else None,
                "preview_checks": sum(r.get("preview_checks", 0) for r in rs), "preview_misses": sum(r.get("preview_misses", 0) for r in rs),
            }
            print(f"{split:8s}{arm:9s} n={s['episodes']:4d} value {s['value_s']:6.2f}+-{s['value_se']:.2f}s any {s['any_target']:.2f} "
                  f"eff {s['eff_when_got']} (all {s['eff_all']}) t1 {s['t_first_s']}s hits/min {s['hits_per_min']} life/min {s['life_lost_per_min']} "
                  f"deaths {s['deaths']} dec/s {s['decisions_per_s']} ticks/s {s['game_ticks_per_s']} (engine {s['engine_ticks_per_s']}) "
                  f"wall {s['wall_s_per_episode']}s ({s['process_hours']} process-h) same as teacher {s['same_as_teacher']} (tied {s['tied_with_teacher']}) "
                  f"preview misses {s['preview_misses']}/{s['preview_checks']}", flush=True)
        for x, y in pairs:
            both = [k for k in by.get(x, {}) if k in by.get(y, {})]
            if not both:
                continue
            dv = mean_se([by[x][k]["value"] - by[y][k]["value"] for k in both])
            de = mean_se([(by[x][k]["eff"] or 0) - (by[y][k]["eff"] or 0) for k in both])
            da = mean_se([bool(by[x][k]["t_first"]) - bool(by[y][k]["t_first"]) for k in both])
            dl = mean_se([by[x][k]["life_lost"] - by[y][k]["life_lost"] for k in both])
            dd = [sum(by[z][k]["end"] == "died" for k in both) for z in (x, y)]
            summary[f"{split}/{x}-{y}"] = {
                "paired_n": len(both), "d_value": round(dv[0], 2), "d_value_se": round(dv[1], 2), "d_eff_all": round(de[0], 3), "d_eff_se": round(de[1], 3),
                "d_any_target": round(da[0], 3), "d_any_se": round(da[1], 3), "d_life_lost": round(dl[0], 1), "d_life_lost_se": round(dl[1], 1),
                "deaths": dd, "same_traj": sum(by[x][k]["traj"] == by[y][k]["traj"] for k in both)}
            print(f"{split:8s}{x} - {y} on {len(both)}: value {dv[0]:+.2f}+-{dv[1]:.2f} s, eff(all) {de[0]:+.3f}+-{de[1]:.3f}, any target {da[0]:+.3f}+-{da[1]:.3f}, "
                  f"life lost {dl[0]:+.1f}+-{dl[1]:.1f}, deaths {dd[0]} vs {dd[1]}, same trajectory {summary[f'{split}/{x}-{y}']['same_traj']}", flush=True)
    return summary


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--port", type=int, default=47300)
    ap.add_argument("--out", default=".runs/goal/run")
    ap.add_argument("--report", nargs="+", help="only print the table of existing OUTs (label=OUT puts the label before its arm names)")
    ap.add_argument("--pairs", default="", help="paired differences to print, A:B,C:D (default: every arm against base)")
    ap.add_argument("--arms", default="base,t4,t16", help="base, basep, baset, t<N>, t<N>nt, t<N>f, s<N>[f], r<N>, rl<N>[f], a<P>k<K>[f]")
    ap.add_argument("--student", help="the STUDENT's net (learn/goal_net.py), for s<N>")
    ap.add_argument("--reflex", help="the REFLEX's net, for r<N>, rl<N>, a<P>k<K>")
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
