#!/bin/bash
# On a worker node, in the lane's repo: start the goal driver (learn/goal_loop.py) and environment servers.
#   bash learn/goal_launch.sh TAG PORT N_PER_STATE "DRIVER ARGS" STATE[:N]...
# A STATE is a checkpoint dir name under .runs/_hv30 (its seed is read from the name: g10_s<seed>_<k>); STATE:N starts
# N servers for it instead of N_PER_STATE. The driver writes .runs/goal/TAG; each server's run is .runs/goal_TAG_<state>_<i>.
# Environment: K, CHUNKS (ticks a chunk, chunks a candidate), MAX_LB, PRICES (see Learn/GoalEnv.cs), ROUTE.
# Learned choosers: put --student NET and/or --reflex NET (learn/goal_net.py) in DRIVER ARGS for the s<N>, r<N>, rl<N>, a<P>k<K> arms.
# Stop everything of a tag: pkill -f "goal_TAG_" ; pkill -f "goal/TAG "
set -u
TAG=$1; PORT=$2; N=$3; DARGS=$4; shift 4
cd "$(dirname "$0")/.." || exit 1
export BOSSPILOT_TML=/data/terraria_agent/tml BOSSPILOT_DOTNET_ROOT=/data/terraria_agent/dotnet BOSSPILOT_BUILD=$(pwd)/../build
total=0
for s in "$@"; do case $s in *:*) total=$(( total + ${s##*:} ));; *) total=$(( total + N ));; esac; done
mkdir -p .runs/goal/$TAG
setsid nohup /data/env/a3b/bin/python learn/goal_loop.py --port $PORT --out .runs/goal/$TAG --servers $total $DARGS \
  < /dev/null > .runs/goal/$TAG/driver.out 2>&1 &
sleep 2
ROUTE=${ROUTE:-scripts/learn_goal.json}
for s in "$@"; do
  st=${s%%:*}; n=$N; case $s in *:*) n=${s##*:};; esac
  seed=$(echo $st | sed -E 's/.*_s([0-9]+)_.*/\1/')
  for i in $(seq 1 $n); do
    run=goal_${TAG}_${st}_$i
    BOSSPILOT_GOAL_K=${K:-} BOSSPILOT_GOAL_CHUNKS=${CHUNKS:-} BOSSPILOT_GOAL_MAX_LB=${MAX_LB:-} BOSSPILOT_GOAL_PRICES=${PRICES:-} \
    BOSSPILOT_LEARN_ADDR=127.0.0.1:$PORT BOSSPILOT_LEARN_ID=${st}_$i setsid nohup python3 scripts/run_campaign.py --no-build --run $run \
      --route $ROUTE --seed $seed --evil crimson --resume .runs/_hv30/$st/30 --at x_hkit --stop-after x_learn \
      --timeout 172800 < /dev/null > .runs/$run.out 2>&1 &
  done
done
echo "started the driver on $PORT and $total servers"
