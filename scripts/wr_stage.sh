#!/bin/bash
# Staged WR test: from a round's x_wood checkpoint (the route from x_wood on) up to and including segment <stop>.
# usage: scripts/wr_stage.sh <tag> <source round, e.g. wrn18> <stop segment> <runs> <seeds...>
tag=$1; src=$2; stop=$3; n=$4; shift 4
cd "$(dirname "$0")/.."
for s in "$@"; do
  cp=$(for d in .runs/${src}_s$s/w0/out/checkpoints/*/; do python3 -c "import json,sys;sys.exit(0 if json.load(open('$d/resume_state.json'))['SegmentName']=='x_wood' else 1)" && { echo ${d%/}; break; }; done)
  for i in $(seq 1 $n); do
    nohup python3 scripts/run_campaign.py --route scripts/campaign_wr.json --seed $s --evil crimson --run ${tag}_s${s}_$i --no-build \
      --resume $cp --at x_wood --stop-after $stop --timeout 14400 > .runs/${tag}_s${s}_$i.out 2>&1 &
  done
done
echo started
