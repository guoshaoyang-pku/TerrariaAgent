import json,sys,re,glob
for d in sorted(glob.glob(sys.argv[1]+"_s*_[0-9]")):
    try: res=open(f"{d}.out").read()
    except: continue
    m=re.search(r"^result: (.*)$",res,re.M); r=m.group(1)[:50] if m else "?"
    segs=[json.loads(l) for l in open(f"{d}/w0/out/segments.jsonl")] if glob.glob(f"{d}/w0/out/segments.jsonl") else []
    xg=[s for s in segs if s["segment"]=="x_grenades"]
    hh=[s for s in segs if s["segment"]=="h_house"]
    arr={}
    for lg in sorted(glob.glob(f"{d}/w0/server*.log")):
        for l in open(lg,errors="ignore"):
            mm=re.search(r"town NPC in: ([\w ]+?) at (\d+) s in (\S+)",l)
            if mm and mm.group(1) in ("Merchant","Nurse","Demolitionist","Arms Dealer","Dryad") and mm.group(1) not in arr: arr[mm.group(1)]=int(mm.group(2))
    x=xg[-1] if xg else None
    house=f"{hh[-1]['detail'].get('note')} at {round(hh[-1]['start_s'])}" if hh else "-"
    xs=f"x_grenades at {round(x['start_s'])} {x['result'][:22]} {x['seconds']}s bought {x['detail'].get('bought')} demo_at {x['detail'].get('demolitionist_at_s')} rooms {[ (c['valid'],c['home']) for c in x['detail'].get('room_checks') or []]}" if x else "no x_grenades"
    print(f"{d}: {r} | house {house} | arrivals {arr} | {xs}")
