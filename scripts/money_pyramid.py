"""Money audit, pyramid: every chest in or near each seed's bottle pyramid with its sale value (value/5).
Usage: python3 scripts/money_pyramid.py <dir holding items.jsonl from work/speedrun-kb docs/kb/data>"""
import sys,json,collections
sys.path.insert(0,'scripts')
import desert_prefilter as dp
S=sys.argv[1]
items={}
for l in open(S+'/items.jsonl'):
    o=json.loads(l); items[o['id']]=(o['key'],o['value'])
COIN=('CopperCoin','SilverCoin','GoldCoin','PlatinumCoin')
for seed in [15,34,47,55]:
    h,walls,tiles,chests=dp.read_world(f'.runs/_world_c{seed}/Worlds/arena.wld')
    my=h['maxY']; T=lambda x,y: tiles[x*my+y]-1
    W=lambda x,y: walls[x*my+y]
    bot=[c for c in chests if any(items.get(i,('',0))[0]=='SandstorminaBottle' for i,n in c['items'])]
    print('== seed',seed,'spawn',h['spawnX'],h['spawnY'],'surface',round(h['surface']))
    for b in bot:
        bx,by=b['x'],b['y']
        # pyramid extent: sandstone brick tiles (151) / wall 34 near the chest
        xs=[x for x in range(bx-120,bx+120) for y in range(by-120,by+60) if 0<=x<h['maxX'] and 0<y<my and T(x,y)==151]
        x0,x1=min(xs),max(xs)
        ys=[y for x in range(x0,x1+1) for y in range(by-120,by+60) if T(x,y)==151]
        y0,y1=min(ys),max(ys)
        print(f' bottle chest {bx},{by} dx {bx-h["spawnX"]}; pyramid x {x0}-{x1} y {y0}-{y1}')
        tot=0
        for c in chests:
            if x0-30<=c['x']<=x1+30 and y0-30<=c['y']<=y1+30:
                v=[(items.get(i,('?',0))[0],n,items.get(i,('',0))[1]//5*n) for i,n in c['items']]
                s=sum(a[2] for a in v); coins=sum(a[2] for a in v if a[0] in COIN); tot+=s
                print(f'  chest {c["x"]},{c["y"]} sell {s/1e4:.2f} g (coins {coins/1e4:.2f}) dist {abs(c["x"]-bx)+abs(c["y"]-by)}', [f'{a[0]}x{a[1]}' for a in v])
        pots=collections.Counter(); piles=0
        for x in range(x0-30,x1+31):
            for y in range(y0-30,y1+31):
                t=T(x,y)
                if t==28: pots[(x//2,y//2)]+=1
                if t==330 or t==332: piles+=1
        print(f'  pots (approx) {len(pots)//2 if pots else 0}, coin pile tiles {piles}; chests total sell {tot/1e4:.2f} g')
    # other desert-area chests within 150 cols of bottle chest, above rock
    for b in bot[:1]:
        near=[c for c in chests if abs(c['x']-b['x'])<150 and c['y']<h['rock'] and (c['x'],c['y'])!=(b['x'],b['y'])]
        for c in near:
            v=[(items.get(i,('?',0))[0],n,items.get(i,('',0))[1]//5*n) for i,n in c['items']]
            print(f'   nearby chest {c["x"]},{c["y"]} dxb {c["x"]-b["x"]} dyb {c["y"]-b["y"]} sell {sum(a[2] for a in v)/1e4:.2f} g', [a[0] for a in v][:6])
