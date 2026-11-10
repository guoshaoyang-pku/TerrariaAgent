#!/bin/bash
# On a worker node, in the lane's repo: start the trainer and N environment servers per start state.
#   bash learn/launch.sh TAG PORT N_PER_STATE "TRAINER ARGS" STATE...
# A STATE is a checkpoint dir name under .runs/_hv30 (its seed is read from the name: g10_s<seed>_<k>).
# The trainer writes .runs/rl/TAG; each server's run is .runs/rl_TAG_<state>_<i>.
set -u
TAG=$1; PORT=$2; N=$3; TARGS=$4; shift 4
cd "$(dirname "$0")/.." || exit 1
export BOSSPILOT_TML=/data/terraria_agent/tml BOSSPILOT_DOTNET_ROOT=/data/terraria_agent/dotnet BOSSPILOT_BUILD=$(pwd)/../build
mkdir -p .runs/rl/$TAG
OMP_WAIT_POLICY=PASSIVE setsid nohup /data/env/a3b/bin/python learn/shaft_ppo.py --port $PORT --out .runs/rl/$TAG $TARGS \
  < /dev/null > .runs/rl/$TAG/trainer.out 2>&1 &
sleep 3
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
echo "started trainer on $PORT and $(( N * $# )) servers"
