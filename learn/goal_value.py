#!/usr/bin/env python3
"""A learned leaf value for the goal loop (learn/goal_loop.py, arms v<N> and m<N>).

The hand teacher scores a previewed candidate by value collected - seconds + the hand potential at the preview's end
(the best open tag's price less its cost-to-go, never under 0). Here a net stands where the potential stood:

  v<N>   argmax of value - seconds + V(state at the preview's end)               a net trained with --target ret
  m<N>   argmax of value - seconds + potential + R(state at the preview's end)   a net trained with --target resid

with the teacher's own mask (a candidate that dies or ends under the life floor is rejected unless all are). V is
trained on the realized rest of episodes that were really played: for a state the episode came to, the value it
collected after that state (seconds of price; a target never collected counts 0) less the row's death cost when the
episode ended in a death. R is trained on that less the hand potential of the same state.

Two readings of "the realized rest" (--target):
  ret / resid    the value collected after the state, whenever it came (resid: less the potential). A second saved is
                 worth nothing to this target unless the budget runs out, so its argmax has no reason to hurry.
  tp / tpresid   time-priced, the hand potential's own form summed over everything the episode went on to collect: each
                 later target counts its price less the seconds it took from the state, never under 0 (the potential
                 is this for the best tag alone, with the table's lower bound for the seconds).
Both take the death cost off when the episode ended in a death.

What the net is given of a state, and nothing else (no potential, no teacher score, no preview summary):
  grid   21 x 21 cells around the body, cut from the 33 x 33 grid the server sent at the decision 5 chunks BEFORE the
         state and moved by the body's displacement in tiles since then; cells that grid did not cover are marked
         unknown. 9 planes: blocks, platform, liquid, lava, outside, a tag's tile, undiggable, pickaxe ticks, unknown.
  body   velocity, grounded, life / max life, max life, seconds left, the kit's pick power, hit ticks, run ticks and
         jump reach, the life floor (11 numbers).
  foes   the four nearest hostiles as they were 5 chunks before: offset from where the body is now, velocity, damage.
  tags   up to 4 open tags, the best worth first: dx, dy (tiles), price (s), cost-to-go (s), kind, item kind, whether
         the cost-to-go fits in the time left.

A training state is the real state at decision t+5 of an episode seen from decision t (grid and foes of t, the rest of
t+5; the displacement comes from the tags' offsets of consecutive decisions). At a decision the state at a candidate's
preview end is put together the same way from the decision's message and the candidate's summary: displacement, end
velocity, grounded, life, seconds, and each tag's cost-to-go change; a tag whose price the candidate collected is
closed (the summary gives the value collected, not which tag: the tags with the least cost-to-go at the end whose
prices add up to it). A candidate that was not previewed, died, or whose preview ended the episode has leaf 0.

A net of this kind is on-policy: it knows the realized rest of states the teacher came to, and is asked about states
a candidate would come to. --choosers 1,8 adds the episodes of the exploring teacher (goal_loop.py arm x<N>), whose
states are not all the teacher's own.

  /data/env/a3b/bin/python learn/goal_value.py train --data .runs/goal/c2bt/samples --val .runs/goal/c2bv/samples \
      --target ret --out .runs/goal/nets/v_g1.pt
  /data/env/a3b/bin/python learn/goal_value.py offline --net .runs/goal/nets/v_g1.pt --data .runs/goal/c2bv/samples
  /data/env/a3b/bin/python learn/goal_value.py agree --net .runs/goal/nets/v_g1.pt --data .runs/goal/c2bv/samples
"""
import argparse
import glob
import json
import time
import zlib
from pathlib import Path

import numpy as np
import torch
import torch.nn as nn
import torch.nn.functional as F

from goal_net import one_thread

G, R = 33, 10
W = 2 * R + 1
STEPS = 5
TEST_WORLDS = set(range(49, 65))
CHOOSER_NAMES = {0: "base", 1: "teacher", 2: "student", 3: "reflex", 4: "amortized", 5: "vteacher", 6: "mix", 7: "amortized0", 8: "explore"}

# ---------------------------------------------------------------------------------------------- a state's features


def crop(grid, disp):
    """grid u8 [B,2,33,33] (the body's anchor in the centre), disp int [B,2] (tiles the body moved since, x then y)
    -> planes float32 [B,9,W,W] around where the body is now."""
    B = len(grid)
    off = np.arange(-R, R + 1)
    xs, ys = G // 2 + disp[:, 0:1] + off[None], G // 2 + disp[:, 1:2] + off[None]
    okx, oky = (xs >= 0) & (xs < G), (ys >= 0) & (ys < G)
    xs, ys = xs.clip(0, G - 1), ys.clip(0, G - 1)
    b = np.arange(B)[:, None, None]
    g0, g1 = grid[b, 0, ys[:, :, None], xs[:, None, :]], grid[b, 1, ys[:, :, None], xs[:, None, :]]
    known = oky[:, :, None] & okx[:, None, :]
    planes = np.empty((B, 9, W, W), np.float32)
    for k in range(7):
        planes[:, k] = (g0 >> k) & 1
    planes[:, 7] = g1 / 255.0
    planes[:, :8] *= known[:, None]
    planes[:, 8] = ~known
    return planes


def body_feats(vx, vy, grounded, life_frac, vec, tleft):
    """[B,11]: velocity, grounded, life, max life, seconds left, the kit's four numbers, the life floor. `vec` is the
    decision's pilot vector (max life, kit and floor do not change in 5 chunks)."""
    return np.stack([vx / 10.0, vy / 10.0, grounded, life_frac, vec[:, 5], tleft / 60.0, vec[:, 12], vec[:, 13], vec[:, 14], vec[:, 15], vec[:, 16]], 1).astype(np.float32)


def foe_feats(vec, disp):
    """[B,24]: the decision's four nearest hostiles, their offsets taken from where the body is now."""
    f = vec[:, 20:40].reshape(-1, 4, 5)
    here = f[..., 4] > 0
    out = np.stack([here, (f[..., 0] - disp[:, None, 0] / 40.0) * here, (f[..., 1] - disp[:, None, 1] / 40.0) * here, f[..., 2], f[..., 3], f[..., 4]], -1)
    return out.reshape(len(vec), -1).astype(np.float32)


def worth(price, ctg, tleft):
    """The server's Worth: the price when the cost-to-go fits in the time left, less the cost-to-go."""
    return np.where(ctg <= tleft, price, 0.0) - ctg


def tag_feats(open_, dx, dy, price, ctg, kind, item, tleft):
    """[B,kt,8], the open tags sorted by worth (best first), the closed ones zeroed at the end."""
    w = np.where(open_, worth(price, ctg, tleft[:, None]), -np.inf)
    order = np.argsort(-w, axis=1, kind="stable")
    t = np.stack([open_.astype(np.float32), dx / 40.0, dy / 40.0, price / 60.0, np.minimum(ctg, 60.0) / 20.0, kind, item, (ctg <= tleft[:, None]).astype(np.float32)], -1)
    t = t * open_[..., None]
    return np.take_along_axis(t, order[..., None], 1).astype(np.float32)


def potential(open_, price, ctg, tleft):
    """The hand potential of a state from its tags: the best open tag's worth, never under 0."""
    w = np.where(open_, worth(price, ctg, tleft[:, None]), -np.inf)
    return np.maximum(0.0, w.max(1)).astype(np.float32)


SUBSETS = np.array([[(m >> i) & 1 for i in range(4)] for m in range(16)], bool)


def leaf_states(grid, vec, tags, cands, lay, budget):
    """The states at the preview ends of one decision's candidates, from the message alone.
    grid u8 [2,33,33], vec [nv], tags [kt,tf], cands [n,cf] -> (planes, body, foes, tagf, live [n], pot [n], odd):
    live = previewed, alive, the episode still going with something open; pot = the summary's potential (the server's,
    only the mix arm adds it); odd = candidates whose collected value no set of the decision's tags adds up to."""
    n, kt, s0 = len(cands), tags.shape[0], lay["sum"]
    S = cands[:, s0:s0 + 16]
    disp = np.stack([np.floor(vec[2] + S[:, 12] + 3 / 16.0), np.floor(1.0 + vec[3] + S[:, 13] - 1 / 16.0)], 1).astype(np.int64)
    V = np.broadcast_to(vec, (n, len(vec)))
    tleft = vec[11] * budget - S[:, 1]
    lifemax = max(1.0, vec[5] * 400.0)
    body = body_feats(S[:, 9], S[:, 10], S[:, 11], S[:, 15] / lifemax, V, tleft)
    here = tags[:, 0] > 0.5
    ctg = tags[None, :, 4] + S[:, 5:5 + kt]
    open_ = np.broadcast_to(here, (n, kt)) & (ctg < 900.0)
    price = np.broadcast_to(tags[:, 3], (n, kt))
    # Which tags the candidate collected: the subset of the decision's tags whose prices add up to the value it
    # collected, the one with the least cost-to-go at the end.
    got = S[:, 4]
    sub = SUBSETS[:, :kt] if kt <= 4 else np.array([[(m >> i) & 1 for i in range(kt)] for m in range(1 << kt)], bool)
    sums = (sub * tags[None, :, 3]).sum(1)
    fits = (np.abs(sums[None] - got[:, None]) < 0.5) & ~(sub[None] & ~here[None, None]).any(-1)
    cost = (sub[None] * np.where(here[None], np.minimum(ctg, 999.0), 0.0)[:, None]).sum(-1)
    best = np.where(fits, cost, np.inf).argmin(1)
    odd = ~fits.any(1) & (got > 0.5)
    closed = np.where(fits.any(1)[:, None], sub[best], False)
    open_ = open_ & ~closed
    tagf = tag_feats(open_, tags[None, :, 1] - disp[:, 0:1], tags[None, :, 2] - disp[:, 1:2], price, ctg,
                     np.broadcast_to(tags[:, 5], (n, kt)), np.broadcast_to(tags[:, 6], (n, kt)), tleft)
    whole = S[:, 1] > lay["c"] * lay["k"] / 60.0 - 1e-3
    live = (S[:, 0] > 0.5) & (S[:, 3] < 0.5) & whole & (tleft > 0) & open_.any(1)
    return crop(np.broadcast_to(grid, (n,) + grid.shape), disp), body, foe_feats(V, disp), tagf, live, S[:, 14], int(odd.sum())


def leaf_pick(c, floor, s0, leaf, pot_too):
    """The pick of value - seconds + leaf (+ the summary's potential), under the teacher's mask; `c` = candidates [n,cf]."""
    secs, life, died, value, pot, ran = (c[:, s0 + i] for i in (1, 15, 3, 4, 14, 0))
    score = value - secs + leaf + (pot if pot_too else 0.0)
    ok = (ran > 0.5) & (died < 0.5) & (life >= floor)
    masked = np.where(ok, score, -1e9) if ok.any() else np.where(died < 0.5, score, score - 1e6)
    masked = np.where(ran > 0.5, masked, -1e12)
    return int(np.argmax(masked)), masked.astype(np.float32)


class VNet(nn.Module):
    """`grid` 0 leaves the tile grid out (body, foes and tags only); `drop` is the dropout on the grid's features (an
    episode's states share their place, so a net that leans on the grid learns places by heart)."""

    def __init__(self, width=128, grid=1, drop=0.0):
        super().__init__()
        self.grid = grid
        flat = 0
        if grid:
            self.conv = nn.Sequential(nn.Conv2d(9, 16, 3, padding=1), nn.ReLU(), nn.Conv2d(16, 32, 3, stride=2, padding=1), nn.ReLU(),
                                      nn.Conv2d(32, 32, 3, stride=2, padding=1), nn.ReLU(), nn.Conv2d(32, 16, 3, stride=2, padding=1), nn.ReLU(), nn.Flatten())
            with torch.no_grad():
                flat = self.conv(torch.zeros(1, 9, W, W)).shape[1]
            self.drop = nn.Dropout(drop)
        self.tag = nn.Sequential(nn.Linear(8, 48), nn.ReLU(), nn.Linear(48, 48), nn.ReLU())
        self.head = nn.Sequential(nn.Linear(flat + 11 + 24 + 96 + 32, width), nn.ReLU(), nn.Linear(width, width), nn.ReLU(), nn.Linear(width, 1))

    def forward(self, planes, body, foes, tagf):
        e = self.tag(tagf) * tagf[..., :1]
        rest = [body, foes, e.sum(1), e.max(1).values, tagf.flatten(1)]
        return self.head(torch.cat(([self.drop(self.conv(planes))] if self.grid else []) + rest, 1)).squeeze(-1)


class Value:
    """A trained leaf value for the driver. `target`: ret (V, stands for the potential) or resid (R, added to it)."""

    def __init__(self, path, scale=1.0):
        ck = torch.load(path, map_location="cpu", weights_only=False)
        self.meta, self.target, self.lay, self.scale = ck["meta"], ck["meta"]["target"], ck["meta"]["lay"], scale
        self.mix = self.target in ("resid", "tpresid")
        self.net = VNet(ck["meta"]["width"], ck["meta"].get("grid", 1), ck["meta"].get("drop", 0.0))
        self.net.load_state_dict(ck["state"])
        self.net.eval()
        # No gradient is ever asked of this net: the driver's threads then never switch the grad mode (96 threads
        # doing torch's first calls at once died with "RuntimeError: unknown parameter type" in set_grad_enabled).
        for q in self.net.parameters():
            q.requires_grad_(False)
        self.odd = 0

    def warm(self):
        """One made-up decision through the whole path, in the caller's thread: torch's first calls happen here."""
        c, kt = self.lay["c"], self.lay["kt"]
        cands = np.zeros((4, 4 + 3 * c + 16 + 6), np.float32)
        cands[:, 0] = cands[:, self.lay["sum"]] = 1.0
        cands[:, self.lay["sum"] + 1] = c * self.lay["k"] / 60.0
        cands[:, self.lay["sum"] + 15] = 100.0
        vec, tags = np.zeros(40, np.float32), np.zeros((kt, 8), np.float32)
        vec[[4, 5, 11]] = 1.0, 0.25, 1.0
        tags[0] = [1, 5, 5, 20, 3, 1, 0, 1]
        return self.pick(np.zeros((2, G, G), np.uint8), vec, tags, cands, 60.0, 40.0)

    def leaf(self, grid, vec, tags, cands, budget):
        """Seconds per candidate [n]: V (or R) at its preview's end, 0 where the candidate is not live."""
        planes, body, foes, tagf, live, _, odd = leaf_states(grid, vec, tags, cands, self.lay, budget)
        self.odd += odd
        out = np.zeros(len(cands), np.float32)
        if live.any():
            k = np.flatnonzero(live)
            one_thread()
            out[k] = self.net(*[torch.from_numpy(np.ascontiguousarray(x[k])) for x in (planes, body, foes, tagf)]).numpy() * (60.0 * self.scale)
        return out

    def pick(self, grid, vec, tags, cands, budget, floor):
        """The arm's pick among one decision's candidates and its masked scores."""
        return leaf_pick(cands, floor, self.lay["sum"], self.leaf(grid, vec, tags, cands, budget), self.mix)


# ---------------------------------------------------------------------------------------------- data


def start_key(state, seed):
    return zlib.crc32(f"{state}:{seed}".encode()) % 10


def worlds_of(text):
    out = set()
    for part in str(text).split(","):
        if "-" in part:
            a, b = part.split("-")
            out |= set(range(int(a), int(b) + 1))
        elif part:
            out.add(int(part))
    return out


def step_disp(ta, tb):
    """The anchor's move between two consecutive decisions from their tags [M,kt,tf]: a tag both lists hold gives it as
    the change of its offset; of the pairs with the same price and kind the move most pairs agree on, the smallest
    first. -> disp int [M,2], ok [M]."""
    M, kt = ta.shape[:2]
    d = np.stack([ta[:, :, None, 1] - tb[:, None, :, 1], ta[:, :, None, 2] - tb[:, None, :, 2]], -1).reshape(M, kt * kt, 2)
    same = ((ta[:, :, None, 0] > 0.5) & (tb[:, None, :, 0] > 0.5) & (ta[:, :, None, 3] == tb[:, None, :, 3]) & (ta[:, :, None, 5] == tb[:, None, :, 5])).reshape(M, kt * kt)
    ok = same & (np.abs(d[..., 0]) <= 8) & (np.abs(d[..., 1]) <= 14)
    votes = ((d[:, :, None] == d[:, None]).all(-1) & ok[:, :, None] & ok[:, None]).sum(-1)
    key = np.where(ok, votes * 1000.0 - np.abs(d).sum(-1), -np.inf)
    best = key.argmax(1)
    return d[np.arange(M), best].astype(np.int64), ok.any(1)


def load(dirs, worlds, ns=None, choosers=None, want_cands=False):
    """Every shard under `dirs` of the worlds asked for -> a dict of arrays, one row a decision, episodes whole and in
    order: grid, vec, tags, ret (value collected after the decision), g (ret less the death cost of an episode that
    ended in a death), n, chooser, world, split key, episode id, pos (the anchor relative to the episode's start, from
    the tags), bad (decisions so far in the episode whose move could not be read)."""
    parts, hello = [], None
    assert not (set(worlds) & TEST_WORLDS), "tiny worlds 49-64 are the clean test set: never loaded here"
    for d in dirs:
        d = Path(d)
        rows = {}
        for line in open(d.parent / "rows.jsonl"):
            r = json.loads(line)
            rows[(r["id"], r["start_seed"], r["n"], r["chooser"])] = r
        args = json.loads((d.parent / "args.json").read_text()) if (d.parent / "args.json").exists() else {}
        for f in sorted(glob.glob(str(d / "*.npz"))):
            z = np.load(f)
            h = json.loads(str(z["hello"]))
            if int(h["seed"]) not in worlds:
                continue
            hello = hello or h
            sid = Path(f).stem.rsplit("_", 1)[0]
            n, ch, seeds, dec = z["n"], z["chooser"], z["start_seed"], z["decision"]
            keep = np.ones(len(n), bool)
            if ns:
                keep &= np.isin(n, list(ns))
            if choosers:
                keep &= np.isin(ch, list(choosers))
            if not keep.any():
                continue
            new = np.ones(len(n), bool)
            new[1:] = (dec[1:] <= dec[:-1]) | (seeds[1:] != seeds[:-1]) | (n[1:] != n[:-1]) | (ch[1:] != ch[:-1])
            cost = np.zeros(len(n), np.float32)
            for i in np.flatnonzero(new):
                r = rows.get((sid, int(seeds[i]), int(n[i]), CHOOSER_NAMES[int(ch[i])]))
                j = i + 1
                while j < len(n) and not new[j]:
                    j += 1
                cost[i:j] = r.get("death_cost", 0.0) if r else np.nan
            state = sid.rsplit("_", 1)[0]
            p = {"grid": z["grid"][keep], "vec": z["vec"][keep], "tags": z["tags"][keep], "ret": z["ret"][keep].astype(np.float32),
                 "n": n[keep], "chooser": ch[keep], "new": new[keep], "cost": cost[keep],
                 "world": np.full(int(keep.sum()), int(h["seed"]), np.int32), "exec": z["exec"][keep], "pick": z["pick"][keep], "tick": z["tick"][keep],
                 "key": np.array([start_key(state, int(s)) for s in seeds[keep]], np.int8),
                 "budget": np.full(int(keep.sum()), float(args.get("budget") or h["budget_s"]), np.float32)}
            if want_cands:
                p["cands"], p["score"] = z["cands"][keep], z["score"][keep]
            parts.append(p)
    D = {k: np.concatenate([p[k] for p in parts]) for k in parts[0]}
    D["g"] = D["ret"] - D["cost"]
    M = len(D["n"])
    D["episode"] = np.cumsum(D["new"]) - 1
    # The time-priced rest: what was collected between two decisions is dated at the later one (15 ticks apart).
    gt = np.zeros(M, np.float32)
    first = np.flatnonzero(D["new"])
    for i0, i1 in zip(first, list(first[1:]) + [M]):
        r, T = D["ret"][i0:i1], D["tick"][i0:i1].astype(np.float32)
        amt = np.append(r[:-1] - r[1:], r[-1])
        when = np.append(T[1:], T[-1] + 15.0)
        e = np.flatnonzero(amt > 0)
        if len(e):
            dt = (when[e][None] - T[:, None]) / 60.0
            gt[i0:i1] = (np.maximum(0.0, amt[e][None] - dt) * (dt > 0)).sum(1)
    D["gt"] = gt - D["cost"]
    disp, ok = step_disp(D["tags"][:-1], D["tags"][1:])
    inside = ~D["new"][1:]
    step = np.zeros((M, 2), np.int64)
    step[1:] = disp * (inside & ok)[:, None]
    bad = np.zeros(M, np.int64)
    bad[1:] = inside & ~ok
    # Running sums from the file's start; only differences inside an episode are used.
    D["pos"], D["bad"] = np.cumsum(step, 0), np.cumsum(bad)
    return D, hello


def pairs(D, steps=STEPS):
    """(src, dst): decisions t and t+steps of one episode with every move between them read, the realized rest known."""
    M = len(D["n"])
    src = np.arange(M - steps)
    dst = src + steps
    ok = (D["episode"][src] == D["episode"][dst]) & (D["bad"][dst] == D["bad"][src]) & ~np.isnan(D["g"][dst])
    return src[ok], dst[ok]


def real_states(D, src, dst, flip=None, g="g"):
    """Features of the real states at `dst` seen from `src`, the hand potential there, and the realized rest (`g`:
    "g" the value collected after, "gt" the time-priced one).
    `flip` [B] bool: those states mirrored left to right about the body (training only: the body is two columns wide,
    so the mirrored grid is cut one column further and reversed, a tag's dx becomes 1 - dx)."""
    disp = D["pos"][dst] - D["pos"][src]
    v, t = D["vec"][dst], D["tags"][dst]
    tleft = v[:, 11] * D["budget"][dst]
    open_ = t[..., 0] > 0.5
    if flip is None:
        flip = np.zeros(len(src), bool)
    sign = np.where(flip, -1.0, 1.0).astype(np.float32)
    tagf = tag_feats(open_, np.where(flip[:, None], 1.0 - t[..., 1], t[..., 1]), t[..., 2], t[..., 3], t[..., 4], t[..., 5], t[..., 6], tleft)
    body = body_feats(v[:, 0] * 10.0 * sign, v[:, 1] * 10.0, v[:, 8], v[:, 4], v, tleft)
    planes = crop(D["grid"][src], disp + np.stack([flip.astype(np.int64), np.zeros(len(src), np.int64)], 1))
    planes[flip] = planes[flip][..., ::-1]
    foes = foe_feats(D["vec"][src], disp).reshape(len(src), 4, 6)
    foes[..., 1] *= sign[:, None]
    foes[..., 3] *= sign[:, None]
    return planes, body, foes.reshape(len(src), -1), tagf, potential(open_, t[..., 3], t[..., 4], tleft), D[g][dst]


def tensors(x):
    return [torch.from_numpy(a) for a in x]


@torch.no_grad()
def predict(net, D, src, dst, bs=4096, g="g"):
    """-> (the net's output in seconds, the hand potential, the realized rest) over the pairs."""
    net.eval()
    out, pots, gs = [], [], []
    for i in range(0, len(src), bs):
        planes, body, foes, tagf, pot, g_ = real_states(D, src[i:i + bs], dst[i:i + bs], None, g)
        g__ = g_
        out.append(net(*tensors((planes, body, foes, tagf))).numpy() * 60.0)
        pots.append(pot)
        gs.append(g__)
    return np.concatenate(out), np.concatenate(pots), np.concatenate(gs)


def errors(pred, g):
    e = pred - g
    return {"mae_s": round(float(np.abs(e).mean()), 3), "rmse_s": round(float(np.sqrt((e ** 2).mean())), 3), "bias_s": round(float(e.mean()), 3),
            "corr": round(float(np.corrcoef(pred, g)[0, 1]), 4) if pred.std() > 0 and g.std() > 0 else None}


def by_world_err(pred, g, world, draws=2000):
    """RMSE with a 90% interval resampled by world."""
    ws = sorted(set(world.tolist()))
    se = [((pred - g)[world == w] ** 2) for w in ws]
    rng = np.random.default_rng(0)
    out = [np.sqrt(np.concatenate([se[i] for i in rng.integers(0, len(ws), len(ws))]).mean()) for _ in range(draws)]
    return [round(float(x), 3) for x in np.percentile(out, [5, 95])]


def offline_table(nets, D, src, dst, fit=None, gkey="g"):
    """How well each predictor gives the realized rest of the states (src -> dst; `gkey` "g" the value collected after,
    "gt" the time-priced one): the nets (a residual net is added to the hand potential), the hand potential itself,
    the potential after the straight line fitted on `fit` (a, b), and the mean of the realized rest on `fit`."""
    out, pot, g = {}, None, None
    preds = {}
    for name, v in nets.items():
        p, pot, g = predict(v.net, D, src, dst, g=gkey)
        preds[name] = p + pot if v.mix else p
    if pot is None:
        _, _, _, _, pot, g = real_states(D, src, dst, None, gkey)
    preds["hand potential"] = pot
    if fit is not None:
        preds["a + b x potential (fitted on training worlds)"] = fit[0] + fit[1] * pot
        preds["constant (mean of training worlds)"] = np.full_like(g, fit[2])
    w = D["world"][dst]
    for name, p in preds.items():
        out[name] = dict(errors(p, g), rmse_90_by_world=by_world_err(p, g, w))
    # Paired by world: the net's squared error less the potential's.
    for name in nets:
        d = (preds[name] - g) ** 2 - (pot - g) ** 2
        ws = sorted(set(w.tolist()))
        per = [d[w == x] for x in ws]
        rng = np.random.default_rng(0)
        bs = [np.concatenate([per[i] for i in rng.integers(0, len(ws), len(ws))]).mean() for _ in range(2000)]
        out[f"{name}: squared error less the potential's (s^2)"] = {"mean": round(float(d.mean()), 2), "lo": round(float(np.percentile(bs, 5)), 2),
                                                                     "hi": round(float(np.percentile(bs, 95)), 2), "worlds_better": int(sum(x.mean() < 0 for x in per)), "worlds": len(ws)}
    out["states"], out["worlds"], out["mean_rest_s"], out["sd_rest_s"] = int(len(g)), len(set(w.tolist())), round(float(g.mean()), 2), round(float(g.std()), 2)
    return out


def train(a):
    torch.set_num_threads(a.threads)
    torch.manual_seed(a.seed)
    rng = np.random.default_rng(a.seed)
    t0 = time.time()
    ns = [int(x) for x in a.n.split(",")] if a.n else None
    chs = [int(x) for x in a.choosers.split(",")] if a.choosers else None
    D, hello = load(a.data, worlds_of(a.worlds), ns, chs)
    src, dst = pairs(D)
    sel = D["key"][dst] == 0
    tr, va = np.flatnonzero(~sel), np.flatnonzero(sel)
    if a.max_states and len(tr) > a.max_states:
        tr = np.sort(rng.choice(tr, a.max_states, replace=False))
    print(f"loaded {len(D['n'])} decisions of {len(set(D['world'].tolist()))} worlds, {int(D['new'].sum())} episodes in {time.time() - t0:.0f} s; "
          f"states (t -> t+{STEPS}): {len(src)} of which training {len(tr)}, kept for picking the epoch {len(va)}; moves not read {int(D['bad'][-1])}", flush=True)
    net = VNet(a.width, a.grid, a.drop)
    if a.init:
        net.load_state_dict(torch.load(a.init, map_location="cpu", weights_only=False)["state"])
    steps = a.epochs * (len(tr) // a.batch)
    opt = torch.optim.AdamW(net.parameters(), lr=a.lr, weight_decay=a.decay)
    sched = torch.optim.lr_scheduler.OneCycleLR(opt, max_lr=a.lr, total_steps=steps, pct_start=0.1)
    resid, gkey = a.target in ("resid", "tpresid"), "gt" if a.target.startswith("tp") else "g"
    best, log = None, []
    for ep in range(a.epochs):
        net.train()
        perm = rng.permutation(tr)
        tot, nb = 0.0, 0
        for i in range(0, len(perm) - a.batch + 1, a.batch):
            j = np.sort(perm[i:i + a.batch])
            planes, body, foes, tagf, pot, g = real_states(D, src[j], dst[j], rng.random(len(j)) < 0.5 if a.flip else None, gkey)
            y = torch.from_numpy((g - pot if resid else g) / 60.0)
            loss = F.smooth_l1_loss(net(*tensors((planes, body, foes, tagf))), y)
            opt.zero_grad()
            loss.backward()
            nn.utils.clip_grad_norm_(net.parameters(), 5.0)
            opt.step()
            sched.step()
            tot += loss.item()
            nb += 1
        p, pot, g = predict(net, D, src[va], dst[va], g=gkey)
        m = errors(p + pot if resid else p, g)
        log.append({"epoch": ep, "loss": round(tot / max(1, nb), 5), "val": m})
        print(f"epoch {ep} {time.time() - t0:.0f}s loss {tot / max(1, nb):.5f} | kept starts: mae {m['mae_s']} rmse {m['rmse_s']} corr {m['corr']} "
              f"(potential: {errors(pot, g)})", flush=True)
        if best is None or m["rmse_s"] < best[0]:
            best = (m["rmse_s"], ep, {k: v.clone() for k, v in net.state_dict().items()})
    net.load_state_dict(best[2])
    lay = {"c": hello["chunks"], "k": hello["k"], "sum": 4 + 3 * hello["chunks"], "kt": hello["kt"], "floor": hello["floor"]}
    # The straight line potential -> realized rest on the training states, and their mean: the offline table's yardsticks.
    _, _, _, _, pot, g = real_states(D, src[tr[:200000]], dst[tr[:200000]], None, gkey)
    b, c = np.polyfit(pot, g, 1)
    meta = {"kind": "value", "target": a.target, "lay": lay, "width": a.width, "grid": a.grid, "drop": a.drop, "flip": a.flip, "decay": a.decay, "params": sum(p.numel() for p in net.parameters()), "epoch": best[1],
            "data": a.data, "worlds": sorted(set(D["world"].tolist())), "n": ns, "choosers": chs, "init": a.init,
            "states": {"train": int(len(tr)), "kept": int(len(va))}, "episodes": int(D["new"].sum()), "fit": [float(c), float(b), float(g.mean())],
            "train_s": round(time.time() - t0), "threads": a.threads, "log": log}
    v = Value.__new__(Value)
    v.net, v.target, v.meta, v.mix = net, a.target, meta, resid
    meta["kept"] = offline_table({a.target: v}, D, src[va], dst[va], meta["fit"], gkey)
    if a.val:
        Dv, _ = load(a.val, worlds_of(a.val_worlds), ns, chs)
        sv, dv = pairs(Dv)
        meta["validation"] = offline_table({a.target: v}, Dv, sv, dv, meta["fit"], gkey)
    Path(a.out).parent.mkdir(parents=True, exist_ok=True)
    torch.save({"state": net.state_dict(), "meta": meta}, a.out)
    Path(a.out).with_suffix(".json").write_text(json.dumps(meta, indent=1))
    print(json.dumps({k: meta[k] for k in ("target", "params", "epoch", "states", "train_s", "kept", "validation") if k in meta}), flush=True)


def offline(a):
    """The offline table on other samples: each net's error against the hand potential's as predictors of the realized rest."""
    torch.set_num_threads(a.threads)
    nets = {Path(p).stem: Value(p) for p in a.net}
    ns = [int(x) for x in a.n.split(",")] if a.n else None
    chs = [int(x) for x in a.choosers.split(",")] if a.choosers else None
    D, _ = load(a.data, worlds_of(a.worlds), ns, chs)
    src, dst = pairs(D)
    first = next(iter(nets.values()))
    out = offline_table(nets, D, src, dst, first.meta["fit"], "gt" if first.target.startswith("tp") else "g")
    out["data"], out["worlds_asked"] = a.data, a.worlds
    print(json.dumps(out, indent=1), flush=True)
    if a.out:
        Path(a.out).write_text(json.dumps(out, indent=1))


def agree(a):
    """The arm's picks on saved decisions, through the driver's own path (the state at each candidate's preview end
    from the message): how often it picks what the hand teacher picked, and what its picks give up by the hand score."""
    torch.set_num_threads(a.threads)
    v = Value(a.net)
    D, hello = load(a.data, worlds_of(a.worlds), [int(x) for x in a.n.split(",")] if a.n else None, None, want_cands=True)
    rng = np.random.default_rng(0)
    idx = np.sort(rng.choice(len(D["n"]), min(a.max, len(D["n"])), replace=False))
    same = tie = 0
    gap, leafs, pots, lives = [], [], [], 0
    t0 = time.time()
    for i in idx:
        n = int(D["n"][i])
        c = D["cands"][i][:n]
        pick, _ = v.pick(D["grid"][i], D["vec"][i], D["tags"][i], c, float(D["budget"][i]), hello["floor"])
        hand = D["score"][i][:n]
        same += pick == int(D["pick"][i])
        tie += hand[pick] >= hand.max() - 0.01
        if hand[pick] > -1e8 and hand.max() > -1e8:
            gap.append(float(hand.max() - hand[pick]))
        _, _, _, _, live, pot, _ = leaf_states(D["grid"][i], D["vec"][i], D["tags"][i], c, v.lay, float(D["budget"][i]))
        lf = v.leaf(D["grid"][i], D["vec"][i], D["tags"][i], c, float(D["budget"][i]))
        leafs += list(lf[live])
        pots += list(pot[live])
        lives += int(live.sum())
    out = {"net": a.net, "target": v.target, "decisions": int(len(idx)), "same_pick_as_hand": round(same / len(idx), 4), "tied_with_hand": round(tie / len(idx), 4),
           "hand_score_given_up_s": round(float(np.mean(gap)), 3), "live_candidates": lives, "odd_value_candidates": v.odd,
           "leaf_mean_s": round(float(np.mean(leafs)), 2), "potential_mean_s": round(float(np.mean(pots)), 2),
           "leaf_potential_corr": round(float(np.corrcoef(leafs, pots)[0, 1]), 4), "ms_per_decision": round((time.time() - t0) / len(idx) * 500, 2)}
    print(json.dumps(out), flush=True)
    if a.out:
        Path(a.out).write_text(json.dumps(out, indent=1))


def check(a):
    """The moves read from the tags against the grids: the grid of t+1 and the grid of t moved by the read displacement
    agree on which cells block (share of cells, over consecutive decisions of an episode)."""
    D, _ = load(a.data, worlds_of(a.worlds))
    M = len(D["n"])
    rng = np.random.default_rng(0)
    i = np.sort(rng.choice(M - 1, min(a.max, M - 1), replace=False))
    i = i[(D["episode"][i] == D["episode"][i + 1]) & (D["bad"][i] == D["bad"][i + 1])]
    disp = D["pos"][i + 1] - D["pos"][i]
    a0, b0 = crop(D["grid"][i], disp), crop(D["grid"][i + 1], np.zeros_like(disp))
    known = a0[:, 8] < 0.5
    same = ((a0[:, 0] == b0[:, 0]) & known).sum((1, 2)) / known.sum((1, 2))
    wrong = crop(D["grid"][i], disp + np.array([1, 0]))
    same_wrong = ((wrong[:, 0] == b0[:, 0]) & (wrong[:, 8] < 0.5)).sum((1, 2)) / (wrong[:, 8] < 0.5).sum((1, 2))
    s5, d5 = pairs(D)
    disp5 = D["pos"][d5] - D["pos"][s5]
    print(json.dumps({"decisions": M, "episodes": int(D["new"].sum()), "moves_not_read": int(D["bad"][-1]), "pairs_checked": int(len(i)),
                      "cells_same_mean": round(float(same.mean()), 4), "pairs_all_cells_same": round(float((same > 0.999).mean()), 4),
                      "pairs_under_90pct": round(float((same < 0.9).mean()), 4), "cells_same_when_shifted_one_more": round(float(same_wrong.mean()), 4),
                      "moved_pairs": round(float((np.abs(disp).sum(1) > 0).mean()), 4), "states_5_chunks": int(len(s5)),
                      "disp5_abs_x_mean": round(float(np.abs(disp5[:, 0]).mean()), 2), "disp5_abs_y_mean": round(float(np.abs(disp5[:, 1]).mean()), 2),
                      "disp5_over_crop": round(float((np.abs(disp5).max(1) > G // 2 - R).mean()), 4)}), flush=True)


def main():
    ap = argparse.ArgumentParser()
    sub = ap.add_subparsers(dest="cmd", required=True)
    t = sub.add_parser("train")
    t.add_argument("--data", nargs="+", required=True, help="samples folders (OUT/samples of goal_loop.py) of episodes really played")
    t.add_argument("--val", nargs="*", help="samples folders of the validation worlds (reported, never trained on or used to pick the epoch)")
    t.add_argument("--val-worlds", default="41-48")
    t.add_argument("--target", default="ret", choices=["ret", "resid", "tp", "tpresid"])
    t.add_argument("--out", required=True)
    t.add_argument("--init", help="start from this net")
    t.add_argument("--max-states", type=int, default=0)
    t.add_argument("--epochs", type=int, default=12)
    t.add_argument("--batch", type=int, default=512)
    t.add_argument("--lr", type=float, default=2e-3)
    t.add_argument("--width", type=int, default=128)
    t.add_argument("--seed", type=int, default=1)
    t.add_argument("--grid", type=int, default=1, help="0: the net sees no tile grid (body, foes, tags)")
    t.add_argument("--drop", type=float, default=0.0, help="dropout on the grid's features")
    t.add_argument("--flip", type=int, default=0, help="1: half of every batch mirrored left to right")
    t.add_argument("--decay", type=float, default=1e-4)
    o = sub.add_parser("offline")
    o.add_argument("--net", nargs="+", required=True)
    g = sub.add_parser("agree")
    g.add_argument("--net", required=True)
    c = sub.add_parser("check")
    for p in (o, g, c):
        p.add_argument("--data", nargs="+", required=True)
        p.add_argument("--out")
        p.add_argument("--max", type=int, default=4000)
    for p in (t, o, g, c):
        p.add_argument("--worlds", default="1-40" if p is t else "41-48", help="world seeds loaded (49-64 are refused)")
        p.add_argument("--n", default="", help="only decisions with these numbers of candidates")
        p.add_argument("--choosers", default="", help="only episodes of these choosers (1 teacher, 5 V-teacher, 6 mix)")
        p.add_argument("--threads", type=int, default=12)
    a = ap.parse_args()
    {"train": train, "offline": offline, "agree": agree, "check": check}[a.cmd](a)


if __name__ == "__main__":
    main()
