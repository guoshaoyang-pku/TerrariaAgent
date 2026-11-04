import json,sys,glob,collections,re
# Per variant tag: kills, hl_row attempts by result, hl_row deaths by cause, hell minutes and hits (8+ drops) by phase.
tag=sys.argv[1]
out={"kills":0,"runs":0,"reached_fight":0,"attempts":collections.Counter(),"causes":collections.Counter(),"S":collections.Counter(),"H":collections.Counter(),"pillar_at_landing":0}
for run in glob.glob(f"{tag}_s*_[0-9]"):
    o=f"{run}/w0/out"
    try: res=open(f"{run}.out").read()
    except: continue
    out["runs"]+=1
    if "defeated: True" in res: out["kills"]+=1
    for l in open(f"{o}/segments.jsonl"):
        d=json.loads(l)
        if d["segment"]=="hl_row": out["attempts"][d["result"].split(" (")[0][:20]]+=1
        if d["segment"]=="w_fight": out["reached_fight"]+=1
    for lg in glob.glob(f"{run}/w0/server*.log"):
        for l in open(lg,errors="ignore"):
            m=re.search(r"campaign: death in hl_row \((.*)\)",l)
            if m: out["causes"][m.group(1) or "?"]+=1
    for f in glob.glob(f"{o}/trace-*-hl_*.jsonl"):
        seg=f.split("-")[-1].split(".")[0]; prev=None
        for l in open(f):
            if "pillar at the landing" in l: out["pillar_at_landing"]+=1
            if '"mode"' not in l: continue
            d=json.loads(l)
            if d["y"]<990: prev=None; continue
            a=d["mode"].split(":")[0]
            k="landing" if seg in ("hl_down","hl_dig") else ("fighting" if a=="fight" else "pillar" if a=="pillar" else "laying" if a.startswith("lay") else "row other") if seg=="hl_row" else "house" if seg=="hl_house" else seg
            out["S"][k]+=0.5
            if prev is not None and prev-d["hp"]>=8: out["H"][k]+=1
            prev=d["hp"]
print(json.dumps(out))
