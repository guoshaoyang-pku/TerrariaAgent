#!/usr/bin/env python3
"""PPO trainer for the hellevator environment (mod/BossPilot/Learn/ShaftEnv.cs, route step "learn_shaft").

Each headless server runs the step and connects here (BOSSPILOT_LEARN_ADDR). Every K ticks it sends an observation
(a 15 x 64 tile grid around the pilot, one byte a cell, and an 86-float vector: pilot, live sticks, enemies, goal,
wants) plus the reward since its last action, and waits for the next action (move, vertical, use: three discrete
heads). Episodes are KernelFork rollouts from the step's start state, so a reset costs nothing but a Restore.

Training is synchronous PPO over all connected servers: requests are answered in batches; once `--steps` transitions
are in, every server waits on its pending request while the update runs. A kickstart term (cross-entropy to the
scripted expert's action sent with each observation) starts at --bc and decays to 0 over --bc-updates updates.

  /data/env/a3b/bin/python learn/shaft_ppo.py --port 47100 --out runs/ppo1
  /data/env/a3b/bin/python learn/shaft_ppo.py --port 47100 --eval runs/ppo1/policy.pt --episodes 40
"""
import argparse
import json
import os
import select
import socket
import struct
import time
from collections import defaultdict
from pathlib import Path

import numpy as np
import torch
import torch.nn as nn
import torch.nn.functional as F

MSG_HELLO, MSG_STEP, MSG_ACTION, MSG_VALUE = 1, 2, 3, 4


class Spec:
    def __init__(self, hello):
        self.gw, self.gh, self.nvec = hello["grid_w"], hello["grid_h"], hello["nvec"]
        self.heads = hello.get("heads") or [hello["nmove"], hello["nvert"], hello["nuse"]]
        self.options = hello.get("options")


def recv_exact(sock, n):
    buf = bytearray()
    while len(buf) < n:
        chunk = sock.recv(n - len(buf))
        if not chunk:
            raise ConnectionError("env closed")
        buf += chunk
    return bytes(buf)


class Env:
    """One connected server: its socket, its pending observation and its transitions since the last update."""

    def __init__(self, sock, addr):
        self.sock, self.addr = sock, addr
        self.hello = None
        self.pending = None      # (grid, vec, expert) awaiting an action
        self.last = None         # (grid, vec, action, logp, value, expert) awaiting its reward
        self.steps = []          # transitions: grid, vec, action, logp, value, expert, reward, done, boot
        self.episode_reward = 0.0
        self.reset_due = False
        self.cands = None

    def read(self, spec):
        t = struct.unpack("<i", recv_exact(self.sock, 4))[0]
        if t == MSG_HELLO:
            n = struct.unpack("<i", recv_exact(self.sock, 4))[0]
            self.hello = json.loads(recv_exact(self.sock, n))
            return ("hello", self.hello)
        if t == MSG_VALUE:
            n = struct.unpack("<i", recv_exact(self.sock, 4))[0]
            gs, vs = [], []
            for _ in range(n):
                gs.append(np.frombuffer(recv_exact(self.sock, spec.gw * spec.gh), dtype=np.uint8).copy())
                vs.append(np.frombuffer(recv_exact(self.sock, 4 * spec.nvec), dtype="<f4").copy())
            return ("value", (gs, vs))
        if t != MSG_STEP:
            raise ConnectionError(f"bad message {t}")
        ep, dec, rew, done = struct.unpack("<iifi", recv_exact(self.sock, 16))
        grid = np.frombuffer(recv_exact(self.sock, spec.gw * spec.gh), dtype=np.uint8).copy()
        vec = np.frombuffer(recv_exact(self.sock, 4 * spec.nvec), dtype="<f4").copy()
        expert = struct.unpack("<iii", recv_exact(self.sock, 12))
        mask = struct.unpack("<i", recv_exact(self.sock, 4))[0]
        n = struct.unpack("<i", recv_exact(self.sock, 4))[0]
        info = json.loads(recv_exact(self.sock, n)) if n else None
        return ("step", (ep, dec, rew, done, grid, vec, expert, info, mask))

    def reply(self, action, flags=0, wants=(0, 0, 0, 0)):
        act = [int(x) for x in action] + [0, 0, 0]
        self.sock.sendall(struct.pack("<iiiii4f", MSG_ACTION, *act[:3], flags, *wants))


class Net(nn.Module):
    def __init__(self, spec, width=256):
        super().__init__()
        self.spec = spec
        self.conv = nn.Sequential(
            nn.Conv2d(5, 16, 3, padding=1), nn.ReLU(),
            nn.Conv2d(16, 32, 3, stride=2, padding=1), nn.ReLU(),
            nn.Conv2d(32, 32, 3, stride=2, padding=1), nn.ReLU(),
        )
        with torch.no_grad():
            n = self.conv(torch.zeros(1, 5, spec.gh, spec.gw)).numel()
        self.vec = nn.Sequential(nn.Linear(spec.nvec, 128), nn.ReLU())
        self.trunk = nn.Sequential(nn.Linear(n + 128, width), nn.ReLU(), nn.Linear(width, width), nn.ReLU())
        self.pi = nn.ModuleList(nn.Linear(width, h) for h in spec.heads)
        self.v = nn.Linear(width, 1)

    @staticmethod
    def planes(grid, spec):
        g = grid.view(-1, spec.gh, spec.gw).long()
        return torch.stack([((g >> b) & 1).float() for b in range(5)], dim=1)

    def forward(self, grid, vec):
        x = self.conv(self.planes(grid, self.spec)).flatten(1)
        h = self.trunk(torch.cat([x, self.vec(vec)], dim=1))
        return [head(h) for head in self.pi], self.v(h).squeeze(-1)


def mask_bits(masks, n):
    """Option masks (int bitmasks from the env, -1 = all) as a bool tensor [B, n]."""
    m = torch.tensor([[(mk >> o) & 1 for o in range(n)] for mk in masks], dtype=torch.bool)
    m[m.sum(1) == 0] = True
    return m


def sample(net, grids, vecs, greedy=False):
    with torch.inference_mode():
        logits, v = net(torch.from_numpy(np.stack(grids)), torch.from_numpy(np.stack(vecs)))
        acts, logp = [], torch.zeros(len(grids))
        for lg in logits:
            ls = torch.log_softmax(lg, -1)
            # Gumbel-max: a sample of the categorical without the distribution object's overhead.
            a = lg.argmax(-1) if greedy else (ls - torch.log(-torch.log(torch.rand_like(ls).clamp_(1e-9, 1.0)))).argmax(-1)
            logp += ls.gather(1, a[:, None]).squeeze(1)
            acts.append(a)
        return torch.stack(acts, 1).numpy(), logp.numpy(), v.numpy()


def sample_topk(net, grids, vecs, k=3, masks=None):
    """Options with the MPC shield: k distinct options per request (Gumbel top-k of the policy), with their log-probs."""
    with torch.inference_mode():
        logits, v = net(torch.from_numpy(np.stack(grids)), torch.from_numpy(np.stack(vecs)))
        lg = logits[0]
        if masks is not None:
            lg = lg.masked_fill(~mask_bits(masks, lg.shape[1]), -1e9)
        ls = torch.log_softmax(lg, -1)
        g = ls - torch.log(-torch.log(torch.rand_like(ls).clamp_(1e-9, 1.0)))
        top = g.topk(min(k, ls.shape[1]), dim=1).indices
        return top.numpy(), ls.gather(1, top).numpy(), v.numpy(), ls.numpy()


def values(net, grids, vecs):
    with torch.no_grad():
        return net(torch.from_numpy(np.stack(grids)), torch.from_numpy(np.stack(vecs)))[1].numpy()


class Stats:
    def __init__(self):
        self.ep = []
        self.all = []

    def add(self, info, reward):
        if info:
            self.ep.append({**info, "reward": reward})
        self.all.append({**info, "reward": reward})

    def summary(self):
        if not self.ep:
            return {}

        allep = self.ep
        arch = [e for e in allep if e.get("start_band", 0) > 0]
        self.ep = [e for e in allep if e.get("start_band", 0) == 0] or allep[:0]
        ends = defaultdict(int)
        for e in self.ep:
            ends[e["end"]] += 1
        hell = [e["ticks"] / 60 for e in self.ep if e["end"] == "hell"]
        causes = defaultdict(int)
        for e in self.ep:
            if e["end"] == "died":
                h = e.get("hurts") or []
                if h and h[-1].get("By"):
                    causes[h[-1]["By"]] += 1
                else:
                    causes["lava" if e.get("lava") else "drowned" if e.get("breath", 200) <= 0 else "no hurt"] += 1
        rows = [e["rows"] for e in self.ep]
        night = [e for e in self.ep if not e.get("day_start")]
        out = {"episodes": len(self.ep), "ends": dict(ends), "hell_rate": round(len(hell) / len(self.ep), 3),
               "ride_s_median": round(float(np.median(hell)), 1) if hell else None,
               "ride_s_best": round(min(hell), 1) if hell else None,
               "rows_median": float(np.median(rows)), "reward_mean": round(float(np.mean([e["reward"] for e in self.ep])), 2),
               "throws_made_mean": round(float(np.mean([e["throws_made"] for e in self.ep])), 1),
               "opts": dict(sorted(sum((__import__("collections").Counter(e.get("opts") or {}) for e in self.ep), __import__("collections").Counter()).items(), key=lambda kv: -kv[1])[:8]),
               "carpet_share": round(float(np.mean([1.0 if e.get("carpet") else 0.0 for e in self.ep])), 2),
               "leaks": int(sum(e.get("leaks", 0) for e in self.ep)),
               "shield": {"checks": int(sum(e.get("shield_checks", 0) for e in self.ep)), "rejects": int(sum(e.get("shield_rejects", 0) for e in self.ep)),
                          "ms_per_episode": round(float(np.mean([e.get("shield_ms", 0) for e in self.ep])))},
               "death_causes": dict(sorted(causes.items(), key=lambda kv: -kv[1])[:5]),
               "night": {"episodes": len(night), "died": sum(1 for e in night if e["end"] == "died"),
                         "rows_median": float(np.median([e["rows"] for e in night])) if night else None}} if self.ep else {}
        if arch:
            out["archive_starts"] = {"episodes": len(arch), "hell": sum(1 for e in arch if e["end"] == "hell"),
                                     "died": sum(1 for e in arch if e["end"] == "died"),
                                     "depth_median": float(np.median([e["depth"] for e in arch])),
                                     "bands": int(max(e.get("archive", 0) for e in arch))}
        out["deepest"] = int(max([e.get("depth", 0) for e in allep] or [0]))
        self.ep = []
        return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--port", type=int, default=47100)
    ap.add_argument("--host", default="0.0.0.0")
    ap.add_argument("--out", default="runs/ppo")
    ap.add_argument("--steps", type=int, default=32768, help="transitions per update")
    ap.add_argument("--epochs", type=int, default=2)
    ap.add_argument("--minibatch", type=int, default=4096)
    ap.add_argument("--lr", type=float, default=3e-4)
    ap.add_argument("--gamma", type=float, default=0.995)
    ap.add_argument("--lam", type=float, default=0.95)
    ap.add_argument("--clip", type=float, default=0.2)
    ap.add_argument("--ent", type=float, default=0.01)
    ap.add_argument("--vf", type=float, default=0.5)
    ap.add_argument("--bc", type=float, default=1.0, help="kickstart weight at the start")
    ap.add_argument("--bc-updates", type=int, default=40)
    ap.add_argument("--bc-label", default="expert", choices=["expert", "pick"],
                    help="kickstart target: the env's scripted expert, or the pickaxe below while steering to the column")
    ap.add_argument("--carpet", type=float, default=0.0, help="share of episodes with the carpet worn")
    ap.add_argument("--day", type=float, default=0.5, help="share of training surface starts moved to daytime (hostiles cleared)")
    ap.add_argument("--archive", type=float, default=0.5, help="share of training episodes started from a found mid-shaft state")
    ap.add_argument("--wants", default="0,0,0,0", help="reward weights: ore, gems, Life Crystals, gold")
    ap.add_argument("--updates", type=int, default=100000)
    ap.add_argument("--threads", type=int, default=32)
    ap.add_argument("--window", type=float, default=4.0, help="ms the oldest request may wait for a fuller batch")
    ap.add_argument("--resume", help="checkpoint to continue from")
    ap.add_argument("--eval", help="policy to evaluate greedily (no training)")
    ap.add_argument("--episodes", type=int, default=40, help="with --eval: episodes, then every env is stopped")
    ap.add_argument("--per-env", type=int, default=0, help="with --eval: stop each env after this many episodes (0: use --episodes)")
    ap.add_argument("--expert", action="store_true", help="act with the scripted expert (a baseline)")
    ap.add_argument("--mpc", action="store_true", help="with --shield: the env rolls all 3 candidates and executes the best by reward + value")
    ap.add_argument("--mpc-bc", type=float, default=0.5, help="with --mpc: cross-entropy weight toward the option the MPC executed")
    ap.add_argument("--shield", action="store_true", help="options: send 3 candidates; the env executes the first its rollouts find safe")
    a = ap.parse_args()
    evaluating = bool(a.eval) or a.expert
    # Few threads while serving (batches are small and the threads would spin between requests); all of them for updates.
    torch.set_num_threads(min(4, a.threads))
    out = Path(a.out)
    out.mkdir(parents=True, exist_ok=True)
    wants = tuple(float(x) for x in a.wants.split(","))
    rng = np.random.default_rng(0)

    srv = socket.socket()
    srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    srv.bind((a.host, a.port))
    srv.listen(1024)
    srv.setblocking(False)
    envs = {}
    spec, net, opt = None, None, None
    stats = Stats()
    update, total_steps, t0 = 0, 0, time.time()
    log = open(out / "log.jsonl", "a")
    eval_done = 0

    def flags_next():
        f = 2 if rng.random() < a.carpet else 0
        if a.shield:
            f |= 8
        if a.mpc:
            f |= 32
        if not evaluating and rng.random() < a.day:
            f |= 16
        if not evaluating and rng.random() < a.archive:
            f |= 4
        return f

    def build(hello):
        nonlocal spec, net, opt, update
        spec = Spec(hello)
        net = Net(spec)
        opt = torch.optim.Adam(net.parameters(), lr=a.lr, eps=1e-5)
        src = a.eval or a.resume
        if src:
            ck = torch.load(src, map_location="cpu")
            net.load_state_dict(ck["net"])
            if a.resume and "opt" in ck:
                opt.load_state_dict(ck["opt"])
                update = ck.get("update", 0)
        print(f"model: {sum(p.numel() for p in net.parameters())} parameters; grid {spec.gw}x{spec.gh}, vec {spec.nvec}, heads {spec.heads}", flush=True)

    first_pending = None
    while True:
        # Requests are batched: inference waits until half the servers are waiting or the oldest has waited --window ms.
        n_pend = sum(1 for e in envs.values() if e.pending is not None)
        wait = 0.05 if not n_pend else max(0.0, a.window / 1000 - (time.time() - first_pending))
        r, _, _ = select.select([srv] + [e.sock for e in envs.values()], [], [], wait)
        for s in r:
            if s is srv:
                try:
                    c, addr = srv.accept()
                except BlockingIOError:
                    continue
                c.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
                c.setblocking(True)
                envs[c] = Env(c, addr)
                continue
            e = envs[s]
            try:
                kind, msg = e.read(spec)
            except (ConnectionError, OSError) as ex:
                print(f"env {e.addr} {e.hello and e.hello.get('id')}: {ex}", flush=True)
                envs.pop(s)
                s.close()
                continue
            if kind == "value":
                vals = values(net, msg[0], msg[1])
                s.sendall(struct.pack("<ii", MSG_VALUE, len(vals))[:4] + struct.pack(f"<{len(vals)}f", *vals))
                continue
            if kind == "hello":
                if spec is None:
                    build(msg)
                print(f"env {e.addr}: {json.dumps(msg)}", flush=True)
                e.reply((1, 0, 0), flags_next(), wants)
                continue
            ep, dec, rew, done, grid, vec, expert, info, mask = msg
            if e.last is not None and e.cands is not None:
                # The shield executed one of the candidates: that one is the transition's action.
                g0, v0, act, lp, val, ex0, mk0 = e.last
                # The executed option may be one the MPC added (the expert's, a random one): its log-prob from the full row.
                ex_opt = int(expert[1])
                e.last = (g0, v0, np.array([ex_opt]), float(e.cands[2][ex_opt]), val, ex0, mk0 | (1 << ex_opt) if mk0 != -1 else -1)
                e.cands = None
            if e.last is not None:
                g0, v0, act, lp, val, ex0, mk0 = e.last
                boot = 0.0
                if done == 2:
                    boot = float(values(net, [grid], [vec])[0])
                e.steps.append((g0, v0, act, lp, val, ex0, rew, done, boot, mk0))
                total_steps += 1
                e.episode_reward += rew
                e.last = None
            if done:
                stats.add(info, e.episode_reward)
                e.episode_reward = 0.0
                if evaluating:
                    eval_done += 1
                    e.done_eps = getattr(e, "done_eps", 0) + 1
                    stop = eval_done >= a.episodes or (a.per_env > 0 and e.done_eps >= a.per_env)
                    e.reply((1, 0, 0), (1 if stop else 0) | flags_next(), wants)
                else:
                    e.reply((1, 0, 0), flags_next(), wants)
                continue
            e.pending = (grid, vec, expert, mask)
            if first_pending is None:
                first_pending = time.time()

        ready = [e for e in envs.values() if e.pending is not None]
        due = ready and (len(ready) * 2 >= len(envs) or time.time() - first_pending >= a.window / 1000)
        if due and net is not None:
            first_pending = None
            grids = [e.pending[0] for e in ready]
            vecs = [e.pending[1] for e in ready]
            shield = a.shield and len(spec.heads) == 1
            if a.expert:
                acts = np.array([e.pending[2][:len(spec.heads)] for e in ready])
                _, _, vals = sample(net, grids, vecs)
                logp = np.zeros(len(ready))
                tops = tlp = None
                if shield:
                    # The expert's option, checked by the shield (three times the same candidate: kept if safe).
                    tops = np.repeat(acts[:, :1], 3, axis=1)
                    tlp = np.zeros((len(ready), 3))
                    lsall = np.zeros((len(ready), spec.heads[0]))
            elif shield:
                tops, tlp, vals, lsall = sample_topk(net, grids, vecs, masks=[e.pending[3] for e in ready])
                if a.eval:
                    with torch.inference_mode():
                        lg = net(torch.from_numpy(np.stack(grids)), torch.from_numpy(np.stack(vecs)))[0][0]
                        lg = lg.masked_fill(~mask_bits([e.pending[3] for e in ready], lg.shape[1]), -1e9)
                        order = lg.argsort(dim=1, descending=True)[:, :3].numpy()
                    tops = order
                acts, logp = tops[:, :1], tlp[:, 0]
            else:
                acts, logp, vals = sample(net, grids, vecs, greedy=bool(a.eval))
                tops = tlp = None
            for i, (e, act, lp, val) in enumerate(zip(ready, acts, logp, vals)):
                e.last = (e.pending[0], e.pending[1], act, lp, val, np.array(e.pending[2][:len(spec.heads)]), e.pending[3])
                e.pending = None
                if shield:
                    e.cands = (tops[i], tlp[i], lsall[i])
                    e.reply(tops[i][:3], 8 | (32 if a.mpc else 0), wants)
                else:
                    e.reply(act, 0, wants)

        if evaluating:
            if (eval_done >= a.episodes or a.per_env > 0) and not envs and eval_done > 0:
                s = stats.summary()
                print(json.dumps({"eval": a.eval or "expert", **s}), flush=True)
                (out / "eval.json").write_text(json.dumps(s, indent=1))
                (out / "eval_episodes.jsonl").write_text("".join(json.dumps(x) + "\n" for x in stats.all))
                return
            continue

        if net is None or total_steps < a.steps:
            continue
        # ------------------------------------------------------------ the update (every env waits on its request)
        batch = []
        for e in envs.values():
            if not e.steps:
                continue
            nv = float(e.last[4]) if e.last is not None else 0.0
            # e.last holds the action just sent: its value bootstraps the segment's end (the reply is already out).
            gae = 0.0
            seq = e.steps
            adv = np.zeros(len(seq), dtype=np.float32)
            for i in range(len(seq) - 1, -1, -1):
                g0, v0, act, lp, val, ex0, rew, done, boot, mk0 = seq[i]
                if done == 1:
                    nv, gae = 0.0, 0.0
                elif done == 2:
                    nv, gae = boot, 0.0
                delta = rew + a.gamma * nv - val
                gae = delta + a.gamma * a.lam * gae
                adv[i] = gae
                nv = val
            for i, st in enumerate(seq):
                batch.append((st[0], st[1], st[2], st[3], st[4], st[5], adv[i], adv[i] + st[4], st[9]))
            e.steps = []
        total_steps = 0
        if not batch:
            continue
        G = torch.from_numpy(np.stack([b[0] for b in batch]))
        V = torch.from_numpy(np.stack([b[1] for b in batch]))
        A = torch.from_numpy(np.stack([b[2] for b in batch]).astype(np.int64))
        LP = torch.tensor([b[3] for b in batch], dtype=torch.float32)
        EX = torch.from_numpy(np.stack([b[5] for b in batch]).astype(np.int64))
        if a.bc_label == "pick":
            EX = torch.tensor([[3, 0, 7]], dtype=torch.int64).expand(len(batch), 3).clone()
        ADV = torch.tensor([b[6] for b in batch], dtype=torch.float32)
        RET = torch.tensor([b[7] for b in batch], dtype=torch.float32)
        MK = mask_bits([b[8] for b in batch], spec.heads[0]) if len(spec.heads) == 1 else None
        ADV = (ADV - ADV.mean()) / (ADV.std() + 1e-8)
        bc = a.bc * max(0.0, 1.0 - update / max(1, a.bc_updates))
        n = len(batch)
        tu = time.time()
        torch.set_num_threads(a.threads)
        for _ in range(a.epochs):
            idx = torch.randperm(n)
            for s0 in range(0, n, a.minibatch):
                mb = idx[s0:s0 + a.minibatch]
                logits, v = net(G[mb], V[mb])
                newlp = torch.zeros(len(mb))
                ent = torch.zeros(len(mb))
                bcl = torch.zeros(())
                if MK is not None:
                    logits = [logits[0].masked_fill(~MK[mb], -1e9)]
                for h, lg in enumerate(logits):
                    d = torch.distributions.Categorical(logits=lg)
                    newlp = newlp + d.log_prob(A[mb, h])
                    ent = ent + d.entropy()
                    if bc > 0:
                        bcl = bcl + F.cross_entropy(lg, EX[mb, h])
                # Expert iteration: the option the MPC executed is also a target (policy improvement by search).
                mpcl = F.cross_entropy(logits[0], A[mb, 0]) if a.mpc else torch.zeros(())
                ratio = torch.exp(newlp - LP[mb])
                pg = -torch.min(ratio * ADV[mb], torch.clamp(ratio, 1 - a.clip, 1 + a.clip) * ADV[mb]).mean()
                vl = F.mse_loss(v, RET[mb])
                loss = pg + a.vf * vl - a.ent * ent.mean() + bc * bcl + a.mpc_bc * mpcl
                opt.zero_grad()
                loss.backward()
                nn.utils.clip_grad_norm_(net.parameters(), 0.5)
                opt.step()
        torch.set_num_threads(min(4, a.threads))
        update += 1
        with torch.no_grad():
            agree = (A == EX).all(1).float().mean().item()
        s = stats.summary()
        row = {"update": update, "t": round(time.time() - t0), "samples": n, "envs": len(envs), "update_s": round(time.time() - tu, 1),
               "bc": round(bc, 3), "pg": round(pg.item(), 4), "vl": round(vl.item(), 3), "ent": round(ent.mean().item(), 3),
               "expert_agree": round(agree, 3), **s}
        print(json.dumps(row), flush=True)
        log.write(json.dumps(row) + "\n")
        log.flush()
        if update % 5 == 0 or update == 1:
            ck = {"net": net.state_dict(), "opt": opt.state_dict(), "update": update, "spec": vars(spec)}
            torch.save(ck, out / "ckpt.pt")
            torch.save({"net": net.state_dict(), "spec": vars(spec)}, out / "policy.pt")
        if update >= a.updates:
            for e in envs.values():
                try:
                    e.reply((1, 0, 0), 1, wants)
                except OSError:
                    pass
            return


if __name__ == "__main__":
    main()
