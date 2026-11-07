import itertools,sys
# Cycle on a flat brick floor, Classic AI_011 head, pile of n at x=0 from hover clock c0.
# Pilot policy: after the throw stand at a1 (cols, signed); at clock tc cross to a2 at speed v; in the spin keep retreating (away from the head) at speed r
# within [a2-band, a2+band]; touch = head rect (80x102) over pilot rect (20x42), one hit per 40 ticks, 26 each.
def run(c0,n,a1,tc,a2,v,r,band=6,hx0=None,late=0):
    px=0.; hx=px if hx0 is None else hx0; hy=-21-220.; hvx=hvy=0.; sc=0; spin=False
    sticks=[];hits=selfh=touch=0;last=-99
    for clock in range(0,1200):
        # pilot
        if c0<=clock<c0+40*n:
            if (clock-c0)%40==0: sticks.append(clock+300)
            tgt=0.
        elif clock<tc: tgt=a1*16
        elif not spin: tgt=a2*16
        elif clock<c0+300+40*(n-1)+late: tgt=a2*16
        else:
            away=1 if px>hx else -1
            tgt=px+away*r*20
            lo,hi=sorted(((a2-band)*16,(a2+band)*16)); tgt=max(lo,min(hi,tgt)) if r<9 else tgt
        sp=v if clock>=tc else 3.
        if abs(tgt-px)>0.5: px+=max(-sp,min(sp,tgt-px))
        # head
        pcx,pcy=px,-21.
        if spin:
            dx,dy=pcx-hx,pcy-hy; L=(dx*dx+dy*dy)**.5 or 1; hvx,hvy=dx/L*1.5,dy/L*1.5; sc+=1
            if sc>=400: spin=False; sc=0
        else:
            sc+=1
            if sc>=800: spin=True; sc=0
            ty=-21-220.
            if hy>ty:
                if hvy>0: hvy*=.98
                hvy-=.02
            elif hy<ty:
                if hvy<0: hvy*=.98
                hvy+=.02
            hvy=max(-2,min(2,hvy))
            if hx>pcx:
                if hvx>0: hvx*=.98
                hvx-=.05
            elif hx<pcx:
                if hvx<0: hvx*=.98
                hvx+=.05
            hvx=max(-8,min(8,hvx))
        hx+=hvx; hy+=hvy
        if abs(hx-pcx)<50 and abs(hy-pcy)<72 and clock-last>=40: touch+=1; last=clock
        for tb in sticks:
            if tb==clock or tb==clock+1200:
                if abs(hx)<=165 and abs(-8-hy)<=176: hits+=1
                if abs(px)<=135 and abs(-8-pcy)<=146: selfh+=1
    return hits,selfh,touch
res=[]
for c0,n,a1,tc,a2,v,r,late in itertools.product(range(520,760,40),[5,6,7],[-14,-11,9,11,14],[740,800,840],[9,11,13,15,-11,-15],[3,6],[1.5,3,6,99],[-80,-40,0,40]):
    if c0+40*n>tc and tc<800: continue
    h,s,t=run(c0,n,a1,tc,a2,v,r,late=late)
    res.append((round(260*h-26*t-600*s),h,s,t,c0,n,a1,tc,a2,v,r,late))
res.sort(reverse=True)
print('score hits self touch c0 n a1 tc a2 v r late')
for x in res[:14]: print(x)
base=run(600,7,9,99999,9,3,0); print('old plan (pile, 9 aside, stand):',base)
for x in [y for y in res if y[3]==0][:6]: print('no touch',x)
