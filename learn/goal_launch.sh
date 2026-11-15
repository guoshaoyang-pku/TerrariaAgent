#!/bin/bash
# On a worker node, in the lane's repo: start the goal driver (learn/goal_loop.py) and environment servers.
#   bash learn/goal_launch.sh TAG PORT N_PER_STATE "DRIVER ARGS" STATE[:N]...
# A STATE is a checkpoint dir name under .runs/_hv30 (its seed is read from the name: g10_s<seed>_<k>); STATE:N starts
# N servers for it instead of N_PER_STATE. The driver writes .runs/goal/TAG; each server's run is .runs/goal_TAG_<state>_<i>.
# Environment: K, CHUNKS (ticks a chunk, chunks a candidate), MAX_LB, PRICES (see Learn/GoalEnv.cs), ROUTE, and CARD: the
# task card file (default scripts/learn_goal_card.json: kinds and prices, single targets' prices, radius, budget, life
# floor, start mode micro or route, locked chests, what may be spent, a death's price). Any BOSSPILOT_GOAL_* variable set
# before this command reaches the servers as it is: CENSUS=1 (every static of the game compared after each episode),
# LEAK_K (the world's hash around the previews of every K-th decision, 50), RESEED (1 or 2: previews on a random stream
# that is not the real one, in every episode), SEED_RAND=0, and round 1's behaviour for a comparison run: POT_OLD=1,
# REACH_OLD=1.
# Arms (learn/goal_loop.py): <core>[+modifiers][x2], e.g. base, base+sd, t16nt, t16nt+spd, t16nt+spdr, basex2.
# Learned choosers: put --student NET and/or --reflex NET (learn/goal_net.py) in DRIVER ARGS for the s<N>, r<N>, rl<N>, a<P>k<K> arms.
# STAGGER: seconds between two server starts (0), for bringing a large pool up in steps.
# .runs/goal/TAG/pids holds the driver's PID and every server launcher's (each leads its own process group, the game
# server is its child). Stop a tag:  for p in $(cat .runs/goal/TAG/pids); do kill -- -$p 2>/dev/null || kill $p; done
set -u
TAG=$1; PORT=$2; N=$3; DARGS=$4; shift 4
cd "$(dirname "$0")/.." || exit 1
export BOSSPILOT_TML=/data/terraria_agent/tml BOSSPILOT_DOTNET_ROOT=/data/terraria_agent/dotnet BOSSPILOT_BUILD=${BUILD_DIR:-$(pwd)/../build}
CARD=${CARD:-scripts/learn_goal_card.json}
if [ -f "$CARD" ]; then export BOSSPILOT_GOAL_CARD=$(realpath "$CARD"); fi
total=0
for s in "$@"; do case $s in *:*) total=$(( total + ${s##*:} ));; *) total=$(( total + N ));; esac; done
mkdir -p .runs/goal/$TAG
setsid nohup /data/env/a3b/bin/python learn/goal_loop.py --port $PORT --out .runs/goal/$TAG --servers $total $DARGS \
  < /dev/null > .runs/goal/$TAG/driver.out 2>&1 &
echo $! > .runs/goal/$TAG/pids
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
    echo $! >> .runs/goal/$TAG/pids
    sleep ${STAGGER:-0}
  done
done
echo "started the driver on $PORT and $total servers"
