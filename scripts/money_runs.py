"""Money audit, per run: seconds, coins, sellable bag value and the jungle crawl's pickup audit (jungle_accessories detail).
Usage: python3 scripts/money_runs.py <run> [run...]"""
import json,sys,ast,collections
runs=sys.argv[1:]
for run in runs:
    L=[json.loads(l) for l in open(f'.runs/{run}/w0/out/segments.jsonl')]
    secs=collections.Counter(); deaths=0; jv=[]; gains=collections.Counter(); kills=collections.Counter(); chestv=0; pots=0; opened=0
    for o in L:
        seg=o['segment'].replace('return_','')
        secs[seg]+=o['seconds'] or 0; deaths+=o.get('deaths') or 0
        d=o.get('detail') or {}
        if o['type']=='jungle_accessories':
            for k,v in (d.get('gains') or {}).items(): gains[k]+=v
            for k,v in (d.get('kills') or {}).items(): kills[k]+=v
            chestv+=d.get('chest_value') or 0; pots+=d.get('pots') or 0; opened+=d.get('opened') or 0
            jv.append((o['segment'],o['result'][:14],round(o['seconds']),d.get('value_start'),d.get('value_end'),d.get('sellable'),d.get('coins')))
    last=L[-1]; d=last.get('detail') or {}
    purse={o['segment']:o['purse'] for o in L}
    print(f"== {run} end {last['segment']} {last['result'][:20]} purse_end {last['purse']/1e4:.2f} g  deaths {deaths}")
    print('  secs', {k:round(v) for k,v in secs.items() if k in ('d_bottle','g_gate','j_stone','j_chests','j_back','h_house')})
    print('  purse after d_bottle', purse.get('d_bottle'), 'after g_gate', purse.get('g_gate'))
    for j in jv: print('  ', j)
    print('  chest_value', chestv, 'opened', opened, 'pots', pots, 'gains', dict(gains))
    print('  kills', dict(kills))
