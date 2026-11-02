#!/bin/bash
# w_row bench: runs/seed from a WR round's w_sticks checkpoint (61) through the row house, w_row and the Wall of Flesh.
# usage: scripts/wrow_bench.sh <tag> <source round, e.g. wrn18> <runs> <seeds...>
tag=$1; src=$2; n=$3; shift 3
cd "$(dirname "$0")/.."
for s in "$@"; do for i in $(seq 1 $n); do
  nohup python3 scripts/run_campaign.py --route scripts/campaign_wrow_bench.json --seed $s --evil crimson --run ${tag}_s${s}_$i --no-build \
    --resume .runs/${src}_s$s/w0/out/checkpoints/61 --at b_wood --timeout 14400 > .runs/${tag}_s${s}_$i.out 2>&1 &
done; done
echo started
