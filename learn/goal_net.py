#!/usr/bin/env python3
"""The learned choosers of the goal loop (learn/goal_loop.py): one small net, two ways to feed it.

  STUDENT  sees the context (tile grid, pilot vector, tags) and, per candidate, its proposer, tag, chunks and the SHORT
           preview summary (no tail).
  REFLEX   the same net with the summary block zeroed and only the chunks a server knows before any preview (the open
           chunks; chunk 0 of a closed-loop candidate), so it needs no rollout at decision time.

Both score a set of candidates (a shared context encoder, a per-candidate encoder, a max-pool over the set, a score per
candidate) and are trained on saved decisions (OUT/samples/*.npz of goal_loop.py): listwise cross-entropy to the
teacher's pick mixed with soft targets from the teacher's scores, plus a value head on the realized return-to-go
(seconds of value collected after the decision; unknown ones are left out of that loss). The teacher's scores are
computed again here from the saved summaries: --label short = value - seconds + potential after the candidate's own
chunks (the tail-off teacher), --label tail = the same after the base-policy tail (samples saved with a tail only),
--label shortfix = short with a negative potential counted as 0 (the floored teacher of goal_loop.py; any saved
decision can be labelled again with it). --feat 2 lets the potential's difference to candidate 0 run to +-60 s on the
value's scale (feat 1 cut it at +-10 s, which hid how much potential a collecting candidate gives up).

Split: files of the held-out world seed (--heldout) are never trained on; 10% of the other starts (state, start seed)
are the validation set that picks the epoch.

  /data/env/a3b/bin/python learn/goal_net.py train --data .runs/goal/gf_tr/samples .runs/goal/gf_ho/samples \
      --out .runs/goal/nets/student_g1.pt --previews 1
  /data/env/a3b/bin/python learn/goal_net.py agree --net .runs/goal/nets/student_g1.pt --data .runs/goal/gf_ho/samples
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

N_PROP, N_SUM = 6, 21


def layout(hello):
    c = hello["chunks"]
    return {"c": c, "sum": 4 + 3 * c, "tail": 4 + 3 * c + hello["sum_n"], "kt": hello["kt"], "nv": hello["nv"],
            "gw": hello["gw"], "gh": hello["gh"], "floor": hello["floor"]}


def teacher_scores(cands, lay, valid, tail, fix=False):
    """The teacher's masked scores [B,N] (float64) from the summaries: value - seconds + potential (`fix`: a negative
    potential counts as 0), after the tail (`tail`) or after the candidate's own chunks; a candidate that died or
    ended under the life floor is rejected unless all are. Only previewed candidates count."""
    c = cands.double()
    s, t = lay["sum"], lay["tail"]
    if tail:
        secs, life, died, value, pot, ran = c[..., t + 1], c[..., t + 2], c[..., t + 3], c[..., t + 4], c[..., t + 5], c[..., t]
    else:
        secs, life, died, value, pot, ran = c[..., s + 1], c[..., s + 15], c[..., s + 3], c[..., s + 4], c[..., s + 14], c[..., s]
    valid = valid & (ran > 0.5)
    score = value - secs + (pot.clamp(min=0) if fix else pot)
    ok = valid & (died < 0.5) & (life >= lay["floor"])
    masked = torch.where(ok.any(-1, keepdim=True), torch.where(ok, score, torch.full_like(score, -1e9)),
                         torch.where(died < 0.5, score, score - 1e6))
    return masked.masked_fill(~valid, -1e12)


def features(grid, vec, tags, cands, lay, previews, feat=1):
    """Tensors of a batch of decisions -> (planes [B,8,H,W], ctx [B,*], cf [B,N,F], valid [B,N])."""
    B, N = cands.shape[:2]
    c, s0, kt = lay["c"], lay["sum"], lay["kt"]
    g = grid.long()
    planes = torch.cat([torch.stack([(g[:, 0] >> b) & 1 for b in range(7)], 1).float(), g[:, 1:2].float() / 255.0], 1)
    tg = torch.stack([tags[..., 0], tags[..., 1] / 40, tags[..., 2] / 40, tags[..., 3] / 60, tags[..., 4].clamp(max=60) / 20,
                      tags[..., 6], tags[..., 7]], -1)
    ctx = torch.cat([vec, tg.flatten(1)], 1)
    valid = cands[..., 0] > 0.5
    prop = F.one_hot(cands[..., 1].long().clamp(0, N_PROP - 1), N_PROP).float()
    slot = cands[..., 2].long()
    slot1 = F.one_hot((slot + 1).clamp(0, kt), kt + 1).float()
    own = torch.gather(tg, 1, slot.clamp(0, kt - 1)[..., None].expand(-1, -1, tg.shape[-1])) * (slot >= 0)[..., None]
    opn = cands[..., 3]
    ch = cands[..., 4:4 + 3 * c].reshape(B, N, c, 3)
    idx = torch.arange(c, device=cands.device)
    known = ch[..., 0] >= 0
    closed = idx >= opn[..., None]
    if not previews:
        known = known & (~closed | ((opn[..., None] == 0) & (idx == 0)))
    chl = ch.long().clamp(min=0)
    prim = torch.cat([F.one_hot(chl[..., 0].clamp(max=2), 3), F.one_hot(chl[..., 1].clamp(max=3), 4),
                      F.one_hot(chl[..., 2].clamp(max=10), 11)], -1).float() * known[..., None]
    S = cands[..., s0:s0 + 16]
    if previews:
        pot = S[..., 14].clamp(-100, 100)
        ok = ((S[..., 3] < 0.5) & (S[..., 15] >= lay["floor"])).float()
        dpot = (pot - pot[:, :1]).clamp(-60, 60) / 20 if feat >= 2 else (pot - pot[:, :1]).clamp(-10, 10) / 2
        rel = torch.stack([(S[..., 4] - S[:, :1, 4]) / 20, S[..., 1] - S[:, :1, 1], dpot,
                           (S[..., 15] - S[:, :1, 15]) / 20], -1)
        summ = torch.cat([S[..., 0:1], S[..., 1:2] / 1.25, S[..., 2:3] / 50, S[..., 3:4], S[..., 4:5] / 60, S[..., 5:9].clamp(-10, 10) / 5,
                          S[..., 9:11] / 5, S[..., 11:12], S[..., 12:14] / 10, pot[..., None] / 60, S[..., 15:16] / 100, ok[..., None], rel], -1)
        summ = summ * (S[..., 0:1] > 0.5)
    else:
        summ = torch.zeros(B, N, N_SUM, device=cands.device)
    cf = torch.cat([prop, slot1, own, opn[..., None] / c, known.float(), closed.float(), prim.flatten(2), summ], -1)
    return planes, ctx, cf, valid


class Net(nn.Module):
    def __init__(self, lay, width=128):
        super().__init__()
        c, kt = lay["c"], lay["kt"]
        fc = N_PROP + (kt + 1) + 7 + 1 + 2 * c + 18 * c + N_SUM
        self.conv = nn.Sequential(nn.Conv2d(8, 16, 3, padding=1), nn.ReLU(), nn.Conv2d(16, 32, 3, stride=2, padding=1), nn.ReLU(),
                                  nn.Conv2d(32, 32, 3, stride=2, padding=1), nn.ReLU(), nn.Conv2d(32, 16, 3, stride=2, padding=1), nn.ReLU(),
                                  nn.Flatten())
        with torch.no_grad():
            flat = self.conv(torch.zeros(1, 8, lay["gh"], lay["gw"])).shape[1]
        self.ctx = nn.Sequential(nn.Linear(flat + lay["nv"] + kt * 7, width), nn.ReLU(), nn.Linear(width, width), nn.ReLU())
        self.cand = nn.Sequential(nn.Linear(fc + width, width), nn.ReLU(), nn.Linear(width, width), nn.ReLU())
        self.score = nn.Sequential(nn.Linear(3 * width, width), nn.ReLU(), nn.Linear(width, 1))
        self.value = nn.Sequential(nn.Linear(2 * width, 64), nn.ReLU(), nn.Linear(64, 1))

    def forward(self, planes, ctx, cf, valid):
        e = self.ctx(torch.cat([self.conv(planes), ctx], 1))
        ee = e[:, None].expand(-1, cf.shape[1], -1)
        h = self.cand(torch.cat([cf, ee], -1))
        pool = h.masked_fill(~valid[..., None], 0.0).max(1).values
        s = self.score(torch.cat([h, pool[:, None].expand_as(h), ee], -1)).squeeze(-1)
        return s.masked_fill(~valid, -1e9), self.value(torch.cat([e, pool], 1)).squeeze(-1)


class Chooser:
    """A trained net for the driver: scores of one decision's candidates."""

    def __init__(self, path):
        ck = torch.load(path, map_location="cpu", weights_only=False)
        self.meta, self.lay, self.previews = ck["meta"], ck["meta"]["lay"], bool(ck["meta"]["previews"])
        self.feat, self.tail, self.fix = ck["meta"].get("feat", 1), ck["meta"]["label"] == "tail", ck["meta"]["label"] == "shortfix"
        self.net = Net(self.lay, ck["meta"]["width"])
        self.net.load_state_dict(ck["state"])
        self.net.eval()

    @torch.no_grad()
    def scores(self, grid, vec, tags, cands):
        """grid u8 [2,gh,gw], vec [nv], tags [kt,tf], cands [n,cf] (numpy) -> scores [n], value (seconds)."""
        t = [torch.from_numpy(np.ascontiguousarray(x))[None] for x in (grid, vec, tags, cands)]
        s, v = self.net(*features(*t, self.lay, self.previews, self.feat))
        return s[0].numpy(), float(v[0]) * 60.0


# ---------------------------------------------------------------------------------------------- data


def start_key(state, seed):
    return zlib.crc32(f"{state}:{seed}".encode()) % 10


def load(dirs, heldout):
    """Every shard under `dirs` -> arrays (cands padded to nmax) + split (0 train, 1 validation, 2 held-out world) +
    ret (return-to-go in seconds, NaN = unknown). Shards without `ret` (the first teacher runs) get it from the run's
    rows.jsonl where it is exact: all of the episode's value before its first target, 0 after the first target when
    that was the only one."""
    parts, hello = [], None
    for d in dirs:
        d = Path(d)
        rows = {}
        rj = d.parent / "rows.jsonl"
        if rj.exists():
            for line in open(rj):
                r = json.loads(line)
                rows[(r["id"], r["start_seed"], r["n"], r["tail"])] = r
        for f in sorted(glob.glob(str(d / "*.npz"))):
            z = np.load(f)
            hello = hello or json.loads(str(z["hello"]))
            sid = Path(f).stem.rsplit("_", 1)[0]
            state = sid.rsplit("_", 1)[0]
            m = len(z["pick"])
            seeds = z["start_seed"]
            if "ret" in z.files:
                ret = z["ret"].astype(np.float32)
            else:
                price = {k["name"]: k["price"] for k in json.loads(str(z["hello"]))["kinds"]}
                ret = np.full(m, np.nan, np.float32)
                for i in range(m):
                    r = rows.get((sid, int(seeds[i]), int(z["n"][i]), int(z["tail"][i])))
                    if r is None:
                        continue
                    if r["first_tick"] < 0 or z["tick"][i] < r["first_tick"]:
                        ret[i] = r["value"]
                    elif r["value"] == price.get(r["first_kind"], -1):
                        ret[i] = 0.0
            split = np.array([2 if f"_s{heldout}_" in sid + "_" else 1 if start_key(state, int(s)) == 0 else 0 for s in seeds], np.int8)
            parts.append({"grid": z["grid"], "vec": z["vec"], "tags": z["tags"], "cands": z["cands"], "n": z["n"], "tail": z["tail"],
                          "exec": z["exec"] if "exec" in z.files else z["pick"], "ret": ret, "split": split})
    data = {k: np.concatenate([p[k] for p in parts]) for k in parts[0]}
    return data, hello


def batch(data, idx, lay, mode, keep=None):
    """Tensors of the decisions `idx`: features, the teacher's masked scores and pick among the kept candidates.
    `mode` = (previews, tail label, floored potential, feature version)."""
    previews, tail, fix, feat = mode
    t = {k: torch.from_numpy(data[k][idx]) for k in ("grid", "vec", "tags", "cands")}
    planes, ctx, cf, valid = features(t["grid"], t["vec"], t["tags"], t["cands"], lay, previews, feat)
    if keep is not None:
        valid = valid & keep
    ts = teacher_scores(t["cands"], lay, valid, tail, fix)
    return planes, ctx, cf, valid, ts, ts.argmax(-1), torch.from_numpy(data["ret"][idx])


@torch.no_grad()
def evaluate(net, data, idx, lay, mode, bs=2048):
    """Agreement with the teacher on the decisions `idx`: top-1 (the same index), tie-aware top-1 (a pick the teacher
    scores within 0.01 s of its best), the share of picks the teacher rejects (died or under the life floor while an
    acceptable candidate existed), the regret of the other picks (seconds of teacher score, each capped at 60; and the
    share above 5 s), the same for the rule "always candidate 0", and the value head's error."""
    net.eval()
    out = {}
    hit, tie, rej, reg, nreg, verr, vn, vvar = [], [], [], 0.0, 0, 0.0, 0, []
    ns, big, hit0, tie0, reg0 = [], 0, [], [], 0.0
    for i in range(0, len(idx), bs):
        j = np.sort(idx[i:i + bs])
        planes, ctx, cf, valid, ts, lab, ret = batch(data, j, lay, mode)
        s, v = net(planes, ctx, cf, valid)
        s = s.masked_fill(ts < -1e11, -1e9)
        pick = s.argmax(-1)
        best, got = ts.max(-1).values, ts.gather(1, pick[:, None])[:, 0]
        gap = best - got
        hit.append((pick == lab).numpy())
        tie.append((gap <= 0.01).numpy())
        r = (gap > 1e5) & (best > -1e8)
        rej.append(r.numpy())
        reg += float(gap[gap < 1e5].clamp(max=60).sum())
        nreg += int((gap < 1e5).sum())
        big += int(((gap > 5) & (gap < 1e5)).sum())
        g0 = best - ts[:, 0]
        hit0.append((lab == 0).numpy())
        tie0.append((g0 <= 0.01).numpy())
        reg0 += float(g0[g0 < 1e5].clamp(max=60).sum()) / max(1, int((g0 < 1e5).sum())) * len(j)
        k = ~torch.isnan(ret)
        verr += float((v[k] * 60 - ret[k]).abs().sum())
        vn += int(k.sum())
        vvar.append(ret[k].numpy())
        ns.append(data["n"][j])
    hit, tie, rej, ns, hit0, tie0 = (np.concatenate(x) for x in (hit, tie, rej, ns, hit0, tie0))
    out = {"decisions": int(len(idx)), "top1": round(float(hit.mean()), 4), "top1_tie": round(float(tie.mean()), 4),
           "rejected_pick": round(float(rej.mean()), 4), "regret_s": round(reg / max(1, nreg), 4), "regret_over_5s": round(big / max(1, nreg), 4),
           "cand0_top1": round(float(hit0.mean()), 4), "cand0_tie": round(float(tie0.mean()), 4), "cand0_regret_s": round(reg0 / max(1, len(idx)), 4),
           "value_mae_s": round(verr / max(1, vn), 2), "value_n": vn}
    if vn:
        r = np.concatenate(vvar)
        out["value_mae_of_mean_s"] = round(float(np.abs(r - r.mean()).mean()), 2)
    for n in sorted(set(ns.tolist())):
        k = ns == n
        out[f"n{n}"] = {"decisions": int(k.sum()), "top1": round(float(hit[k].mean()), 4), "top1_tie": round(float(tie[k].mean()), 4),
                        "cand0_top1": round(float(hit0[k].mean()), 4), "cand0_tie": round(float(tie0[k].mean()), 4)}
    return out


def usable(data, tail):
    """Decisions with a label: previewed (a tail when the label is the tail teacher's)."""
    return (data["tail"] > 0) if tail else (data["tail"] >= 0)


def train(a):
    torch.set_num_threads(a.threads)
    torch.manual_seed(a.seed)
    rng = np.random.default_rng(a.seed)
    t0 = time.time()
    data, hello = load(a.data, a.heldout)
    lay = layout(hello)
    tail = a.label == "tail"
    mode = (bool(a.previews), tail, a.label == "shortfix", a.feat)
    use = usable(data, tail)
    tr, va, ho = (np.flatnonzero(use & (data["split"] == k)) for k in (0, 1, 2))
    print(f"loaded {len(data['n'])} decisions in {time.time() - t0:.0f} s: train {len(tr)}, validation {len(va)}, held-out {len(ho)}", flush=True)
    net = Net(lay, a.width)
    if a.init:
        net.load_state_dict(torch.load(a.init, map_location="cpu", weights_only=False)["state"])
    params = sum(p.numel() for p in net.parameters())
    steps = a.epochs * (len(tr) // a.batch)
    opt = torch.optim.AdamW(net.parameters(), lr=a.lr, weight_decay=1e-4)
    sched = torch.optim.lr_scheduler.OneCycleLR(opt, max_lr=a.lr, total_steps=steps, pct_start=0.1)
    best, log = None, []
    for ep in range(a.epochs):
        net.train()
        perm = rng.permutation(tr)
        tot, nb = np.zeros(3), 0
        for i in range(0, len(perm) - a.batch + 1, a.batch):
            j = np.sort(perm[i:i + a.batch])
            # Candidate dropout: a random subset of the set (candidate 0 always stays), the label taken again in it.
            keep = torch.rand(len(j), data["cands"].shape[1]) < torch.tensor(rng.choice([1.0, 1.0, 0.5, 0.25], len(j)))[:, None]
            keep[:, 0] = True
            planes, ctx, cf, valid, ts, lab, ret = batch(data, j, lay, mode, keep)
            s, v = net(planes, ctx, cf, valid)
            logp = F.log_softmax(s, -1)
            hard = F.nll_loss(logp, lab)
            q = F.softmax(((ts - ts.max(-1, keepdim=True).values) / a.temp).float(), -1)
            soft = -(q * logp.masked_fill(~valid, 0.0)).sum(-1).mean()
            k = ~torch.isnan(ret)
            vl = F.smooth_l1_loss(v[k], ret[k] / 60.0) if k.any() else torch.zeros(())
            loss = 0.5 * hard + 0.5 * soft + a.value_weight * vl
            opt.zero_grad()
            loss.backward()
            nn.utils.clip_grad_norm_(net.parameters(), 5.0)
            opt.step()
            sched.step()
            tot += [hard.item(), soft.item(), vl.item()]
            nb += 1
        m = evaluate(net, data, va, lay, mode)
        log.append({"epoch": ep, "hard": round(tot[0] / nb, 4), "soft": round(tot[1] / nb, 4), "value": round(tot[2] / nb, 4), "val": m})
        print(f"epoch {ep} {time.time() - t0:.0f}s loss hard {tot[0] / nb:.3f} soft {tot[1] / nb:.3f} value {tot[2] / nb:.4f} | val top1 {m['top1']} "
              f"tie {m['top1_tie']} rejected {m['rejected_pick']} regret {m['regret_s']} s vmae {m['value_mae_s']}", flush=True)
        key = (m["top1_tie"] - m["rejected_pick"], -m["regret_s"])
        if best is None or key > best[0]:
            best = (key, ep, {k: v.clone() for k, v in net.state_dict().items()})
    net.load_state_dict(best[2])
    meta = {"lay": lay, "width": a.width, "previews": int(a.previews), "label": a.label, "feat": a.feat, "params": params, "epoch": best[1], "data": a.data,
            "decisions": {"train": len(tr), "validation": len(va), "heldout": len(ho)}, "train_s": round(time.time() - t0), "threads": a.threads,
            "val": evaluate(net, data, va, lay, mode), "heldout": evaluate(net, data, ho, lay, mode) if len(ho) else None,
            "log": log}
    Path(a.out).parent.mkdir(parents=True, exist_ok=True)
    torch.save({"state": net.state_dict(), "meta": meta}, a.out)
    Path(a.out).with_suffix(".json").write_text(json.dumps(meta, indent=1))
    print(json.dumps({k: meta[k] for k in ("params", "epoch", "decisions", "train_s", "val", "heldout")}), flush=True)


def agree(a):
    torch.set_num_threads(a.threads)
    ch = Chooser(a.net)
    data, _ = load(a.data, a.heldout)
    label = a.label or ch.meta["label"]
    tail = label == "tail"
    use = usable(data, tail)
    out = {"net": a.net, "data": a.data, "label": label}
    for name, k in (("train", 0), ("validation", 1), ("heldout", 2)):
        idx = np.flatnonzero(use & (data["split"] == k))
        if len(idx):
            out[name] = evaluate(ch.net, data, idx, ch.lay, (ch.previews, tail, label == "shortfix", ch.feat))
    print(json.dumps(out), flush=True)
    if a.out:
        Path(a.out).write_text(json.dumps(out, indent=1))


def main():
    ap = argparse.ArgumentParser()
    sub = ap.add_subparsers(dest="cmd", required=True)
    t = sub.add_parser("train")
    t.add_argument("--data", nargs="+", required=True, help="samples folders (OUT/samples of goal_loop.py)")
    t.add_argument("--out", required=True)
    t.add_argument("--previews", type=int, default=1, help="1 STUDENT (sees the short summaries), 0 REFLEX")
    t.add_argument("--label", default="short", choices=["short", "tail", "shortfix"])
    t.add_argument("--feat", type=int, default=1, help="feature version (2: the potential's difference to candidate 0 on the value's scale)")
    t.add_argument("--init", help="start from this net")
    t.add_argument("--epochs", type=int, default=10)
    t.add_argument("--batch", type=int, default=512)
    t.add_argument("--lr", type=float, default=2e-3)
    t.add_argument("--temp", type=float, default=1.0, help="seconds: the temperature of the soft targets")
    t.add_argument("--value-weight", type=float, default=0.5)
    t.add_argument("--width", type=int, default=128)
    t.add_argument("--seed", type=int, default=1)
    g = sub.add_parser("agree")
    g.add_argument("--net", required=True)
    g.add_argument("--data", nargs="+", required=True)
    g.add_argument("--out")
    g.add_argument("--label", help="score against this teacher instead of the net's own")
    for p in (t, g):
        p.add_argument("--heldout", default="1836")
        p.add_argument("--threads", type=int, default=24)
    a = ap.parse_args()
    (train if a.cmd == "train" else agree)(a)


if __name__ == "__main__":
    main()
