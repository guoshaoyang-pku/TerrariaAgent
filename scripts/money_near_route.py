"""Money audit, along the route: unopened chests, Gold Coin Piles and pots within 5/15/30/50 tiles of a run's traced path.
Usage: python3 scripts/money_near_route.py <dir holding items.jsonl> <run> [run...]  (writes near.json into that dir)"""
# Money near the route: per run, trace positions up to j_equip -> chests (unopened), coin piles, pots within R tiles
import sys,json,glob,collections,math,re
sys.path.insert(0,'scripts')
import desert_prefilter as dp
S=sys.argv[1]; runs=sys.argv[2:]
items={}
for l in open(S+'/items.jsonl'):
    o=json.loads(l); items[o['id']]=(o['key'],o['value'])
COIN=('CopperCoin','SilverCoin','GoldCoin','PlatinumCoin')
KEEP=('SandstorminaBottle',)
worlds={}
res={}
for run in runs:
    seed=int(run.split('_s')[1])
    if seed not in worlds: worlds[seed]=dp.read_world(f'.runs/_world_c{seed}/Worlds/arena.wld')
    h,walls,tiles,chests=worlds[seed]; my=h['maxY']
    pts=[]; segt=collections.Counter()
    for f in sorted(glob.glob(f'.runs/{run}/w0/out/trace-*.jsonl')):
        seg=re.sub(r'trace-\d+-\d+-','',f.split('/')[-1])[:-6]
        for l in open(f):
            o=json.loads(l)
            if 'x' in o: pts.append((int(o['x']),int(o['y']),seg))
    grid=collections.defaultdict(list)
    for x,y,s in pts: grid[(x//8,y//8)].append((x,y,s))
    def dist(cx,cy):
        best=(1e9,None)
        for gx in range(cx//8-7,cx//8+8):
            for gy in range(cy//8-7,cy//8+8):
                for x,y,s in grid.get((gx,gy),()):
                    d=max(abs(x-cx),abs(y-cy))
                    if d<best[0]: best=(d,s)
        return best
    # opened chests: from segments log "chest ... at x,y" lines are hard; mark chests whose dist<=2 as probably opened by chest steps
    seglog=''.join(open(f).read() for f in glob.glob(f'.runs/{run}/w0/out/trace-*.jsonl'))
    opened=set((int(a),int(b)) for a,b in re.findall(r'chest \d+ at (\d+),(\d+): (?!target)',seglog))
    opened|=set((int(a),int(b)) for a,b in re.findall(r'bottle chest \d+ at (\d+),(\d+)',seglog))
    out=[]
    for c in chests:
        d,s=dist(c['x'],c['y'])
        if d>50: continue
        v=[(items.get(i,('?',0))[0],n,items.get(i,('',0))[1]//5*n) for i,n in c['items']]
        out.append({'kind':'chest','x':c['x'],'y':c['y'],'d':d,'seg':s,'opened':(c['x'],c['y']) in opened,
            'coins':sum(a[2] for a in v if a[0] in COIN),'sell':sum(a[2] for a in v if a[0] not in KEEP),'items':[a[0] for a in v][:5]})
    piles=collections.Counter()
    for x in range(0,h['maxX']):
        for y in range(0,my):
            t=tiles[x*my+y]-1
            if t==332: piles[(x//10,y//10)]+=1
    for (gx,gy),n in piles.items():
        d,s=dist(gx*10+5,gy*10+5)
        if d<=50: out.append({'kind':'campsite','x':gx*10+5,'y':gy*10+5,'d':d,'seg':s,'coins':n*10000,'sell':n*10000})
    potn=collections.Counter()
    for x,y,s in pts: pass
    # pots: count tile 28 2x2 tops within 4 tiles of path
    seen=set()
    for x in range(0,h['maxX']):
        for y in range(0,my):
            if tiles[x*my+y]-1==28 and (x//2,y//2) not in seen:
                seen.add((x//2,y//2))
    for (px,py) in seen:
        d,s=dist(px*2,py*2)
        if d<=4: potn[s]+=1
    res[run]={'pts':len(pts),'near':out,'pots_within4':dict(potn),'surface':h['surface'],'rock':h['rock']}
    tot=lambda r,k,ok: sum(o[k] for o in out if o['d']<=r and ok(o))
    print(f'== {run} trace pts {len(pts)} pots<=4 tiles {sum(potn.values())}')
    for r in (5,15,30,50):
        print(f'  within {r:2}: unopened chests {sum(1 for o in out if o["kind"]=="chest" and o["d"]<=r and not o["opened"])} sell {tot(r,"sell",lambda o:o["kind"]=="chest" and not o["opened"])/1e4:.2f} g (coins {tot(r,"coins",lambda o:o["kind"]=="chest" and not o["opened"])/1e4:.2f}); campsite gold {tot(r,"coins",lambda o:o["kind"]=="campsite")/1e4:.0f} g')
json.dump(res,open(S+'/near.json','w'))
