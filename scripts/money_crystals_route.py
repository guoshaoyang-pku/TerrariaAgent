"""Life Crystals near a run's traced path up to Skeletron (k_fight): per crystal the distance to the path, the segment
passing nearest, whether it shows (an open tile next to it) and the there-and-back detour estimate (ChestValue.DetourSeconds:
TravelEstimate both ways / 25 + 3 s, plus ~2 s to mine it). The hellevator's shaft (x_hellevator, dyn_hellevator) counts apart.
Usage: python3 scripts/money_crystals_route.py <run dir> [<run dir>...]   (seed from the dir name's _s<seed>)"""
import glob, json, re, sys, collections
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parent))
import desert_prefilter as dp

ROOT = Path(__file__).resolve().parent.parent
SHAFT = ("x_hellevator", "hl_down", "w_dig")


def te(a, b):
    dx, dy = abs(b[0] - a[0]), b[1] - a[1]
    return dx * 5 + (dy * 12 if dy > 0 else -dy * 18)


def exposed(tiles, my, x, y):
    for i in range(x - 1, x + 3):
        for j in range(y - 1, y + 3):
            if (x <= i <= x + 1 and y <= j <= y + 1):
                continue
            if tiles[i * my + j] == 0:
                return True
    return False


def run(rd):
    seed = int(re.search(r"_s(\d+)", rd.name).group(1))
    h, walls, tiles, chests = dp.read_world(ROOT / f".runs/_world_c{seed}/Worlds/arena.wld")
    my = h["maxY"]
    pts = []
    files = sorted(glob.glob(str(rd / "w0/out/trace-*.jsonl")), key=lambda f: int(Path(f).name.split("-")[1]) * 1000 + int(Path(f).name.split("-")[2]))
    for f in files:
        seg = re.sub(r"^trace-\d+-\d+-", "", Path(f).name)[:-6].replace("return_", "")
        if seg.startswith("k_fight"):
            break
        for line in open(f):
            o = json.loads(line)
            if "x" in o:
                pts.append((o["x"], o["y"], seg))
    grid = collections.defaultdict(list)
    for x, y, s in pts:
        grid[(int(x) // 10, int(y) // 10)].append((x, y, s))
    out = []
    for cx, cy in h["crystals"]:
        best = (1e9, None, None)
        for gx in range(cx // 10 - 4, cx // 10 + 5):
            for gy in range(cy // 10 - 4, cy // 10 + 5):
                for x, y, s in grid.get((gx, gy), ()):
                    d = max(abs(x - cx), abs(y - cy))
                    if d < best[0]:
                        best = (d, s, (x, y))
        if best[0] > 30:
            continue
        at = best[2]
        cost = (te(at, (cx, cy)) + te((cx, cy), at)) / 25 + 3 + 2
        out.append({"x": cx, "y": cy, "d": round(best[0]), "seg": best[1], "shaft": best[1] in SHAFT,
                    "shows": exposed(tiles, my, cx, cy), "cost_s": round(cost, 1)})
    return seed, out


if __name__ == "__main__":
    for a in sys.argv[1:]:
        seed, out = run(Path(a))
        sh = [o for o in out if o["shaft"]]
        rest = [o for o in out if not o["shaft"]]
        life = lambda n: min(400, 100 + 20 * n)
        print(f"== {Path(a).name}: {len(out)} crystals within 30 tiles ({sum(o['shows'] for o in out)} showing); off the shaft {len(rest)}, by the shaft {len(sh)}"
              f"; life by Skeletron if all taken: off-shaft {life(len(rest))}, all {life(len(out))}")
        for o in sorted(out, key=lambda o: o["cost_s"]):
            print(f"   {o['x']},{o['y']} d {o['d']:2} {o['seg']:14} {'shaft' if o['shaft'] else '     '} {'shows' if o['shows'] else 'hidden'} detour ~{o['cost_s']} s")
