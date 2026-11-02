#!/bin/bash
# w_row bench: from a checkpoint whose next segment is w_row (a staged run's --stop-after w_hell), the route on to the
# Wall of Flesh (w_row, w_voodoo, w_doll, w_fight, w_loot, w_end), <runs> times.
# usage: scripts/wrow_bench.sh <tag> <source run dir under .runs> <seed> <runs>
tag=$1; src=$2; s=$3; n=$4
cd "$(dirname "$0")/.."
cp=$(for d in .runs/$src/w0/out/checkpoints/*/; do python3 -c "import json,sys;sys.exit(0 if json.load(open('$d/resume_state.json'))['SegmentName']=='w_row' else 1)" && { echo ${d%/}; break; }; done)
[ -z "$cp" ] && { echo "no w_row checkpoint in $src"; exit 1; }
for i in $(seq 1 $n); do
  nohup python3 scripts/run_campaign.py --route scripts/campaign_wr.json --seed $s --evil crimson --run ${tag}_s${s}_$i --no-build \
    --resume $cp --at w_row --timeout 14400 > .runs/${tag}_s${s}_$i.out 2>&1 &
done
echo "started from $cp"
