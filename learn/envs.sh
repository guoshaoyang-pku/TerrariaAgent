#!/bin/bash
# On a worker node, in the lane's repo: more environment servers for a trainer already running on PORT.
#   bash learn/envs.sh TAG PORT N_PER_STATE STATE...
set -u
TAG=$1; PORT=$2; N=$3; shift 3
cd "$(dirname "$0")/.." || exit 1
export BOSSPILOT_TML=/data/terraria_agent/tml BOSSPILOT_DOTNET_ROOT=/data/terraria_agent/dotnet BOSSPILOT_BUILD=$(pwd)/../build
ROUTE=${ROUTE:-scripts/learn_shaft.json}
for st in "$@"; do
  seed=$(echo $st | sed -E 's/.*_s([0-9]+)_.*/\1/')
  for i in $(seq 1 $N); do
    run=rl_${TAG}_${st}_$i
    BOSSPILOT_LEARN_TRACE=${TRACE:-0} BOSSPILOT_LEARN_ORACLE=${ORACLE:-} BOSSPILOT_LEARN_ORACLE_LEVELS=${ORACLE_LEVELS:-} BOSSPILOT_LEARN_MAXS=${MAXS:-} BOSSPILOT_LEARN_STALLS=${STALLS:-} BOSSPILOT_LEARN_ADDR=127.0.0.1:$PORT BOSSPILOT_LEARN_ID=${st}_$i setsid nohup python3 scripts/run_campaign.py --no-build --run $run \
      --route $ROUTE --seed $seed --evil crimson --resume .runs/_hv30/$st/30 --at x_hkit --stop-after x_learn \
      --timeout 172800 < /dev/null > .runs/$run.out 2>&1 &
  done
done
echo "started $(( N * $# )) servers for the trainer on $PORT"
