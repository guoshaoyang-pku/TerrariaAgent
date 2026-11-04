import json,sys,glob,collections
# Trip-1 hell exposure by phase: seconds and hits (a life drop between 0.5 s samples), from the traces of
# hl_down/hl_dig (landing), hl_row (pillar / laying / fighting / other) and hl_house; respawn walks (over row 990) left out.
S=collections.Counter(); H=collections.Counter(); runs=0
for run in sys.argv[1:]:
    out=f"{run}/w0/out"
    fs=sorted(glob.glob(f"{out}/trace-*-hl_*.jsonl"))
    if not fs: continue
    runs+=1
    for f in fs:
        seg=f.split("-")[-1].split(".")[0]
        prev=None
        for l in open(f):
            if '"mode"' not in l: continue
            d=json.loads(l)
            if d["y"]<990: prev=None; continue
            m=d["mode"]; a=m.split(":")[0]
            if seg in ("hl_down","hl_dig"): k="landing"
            elif seg=="hl_row": k="fighting" if a=="fight" else "pillar" if a=="pillar" else "laying" if a.startswith("lay") else "row other("+a+")"
            elif seg=="hl_house": k="house"
            else: k=seg
            S[k]+=0.5
            if prev is not None and prev-d["hp"]>=8: H[k]+=1
            prev=d["hp"]
tot_s=sum(S.values()); tot_h=sum(H.values())
print(f"runs {runs}: in hell {tot_s/60:.1f} min, {tot_h} hits, {tot_h/(tot_s/60):.2f} hits/min (WR ~1.5)")
for k,v in sorted(S.items(),key=lambda kv:-kv[1]):
    print(f"  {k:18} {v/60:6.1f} min {H[k]:4} hits {H[k]/(v/60) if v else 0:5.2f}/min")
