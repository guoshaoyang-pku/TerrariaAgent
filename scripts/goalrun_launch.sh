#!/bin/bash
# The measuring runs of the goal loop (curves over N, tiny worlds, route starts): learn/goal_launch.sh with the start
# states, the checkpoint number, the world size, the step to resume at and the driver as parameters.
#   bash scripts/goalrun_launch.sh TAG PORT N_PER_STATE "DRIVER ARGS" STATE[:N]...
# A STATE is a folder name under $STATES whose seed is read from "_s<seed>_" (g10_s1088_1, tiny_s17_1, tour_s47_2);
# STATE:N starts N servers for it instead of N_PER_STATE. The driver (scripts/goalrun_driver.py: learn/goal_loop.py
# plus the modifier b, blind labels) writes .runs/goal/TAG; each server's run is .runs/goal_TAG_<state>_<i>.
# Environment:
#   STATES      folder of the start states (.runs/_hv30)
#   CP          checkpoint number inside a state's folder (30; CP=- : the state's folder is the checkpoint)
#   AT          the step the servers resume at (x_hkit: the kit step before x_learn)
#   WORLD_SIZE  WxH of the worlds (tiny worlds: 2100x800), exported as BOSSPILOT_WORLD_SIZE
#   ROUTE, CARD, K, CHUNKS, MAX_LB, PRICES, STAGGER, BUILD_DIR as in learn/goal_launch.sh; any BOSSPILOT_GOAL_*
#   variable set before this command reaches the servers as it is (HALF, the tables' half width).
#   FINAL_TEST=1  lets tiny worlds 49-64 through (the clean test set: proto2_brief.md R4); refused without it.
# .runs/goal/TAG/pids holds the driver's PID and every server launcher's (each leads its own process group).
# Stop a tag:  for p in $(cat .runs/goal/TAG/pids); do kill -- -$p 2>/dev/null || kill $p; done
set -u
TAG=$1; PORT=$2; N=$3; DARGS=$4; shift 4
cd "$(dirname "$0")/.." || exit 1
export BOSSPILOT_TML=/data/terraria_agent/tml BOSSPILOT_DOTNET_ROOT=/data/terraria_agent/dotnet BOSSPILOT_BUILD=${BUILD_DIR:-$(pwd)/../build}
if [ -n "${WORLD_SIZE:-}" ]; then export BOSSPILOT_WORLD_SIZE=$WORLD_SIZE; fi
CARD=${CARD:-scripts/learn_goal_card.json}
if [ -f "$CARD" ]; then export BOSSPILOT_GOAL_CARD=$(realpath "$CARD"); else echo "no card $CARD"; exit 1; fi
STATES=${STATES:-.runs/_hv30}; CP=${CP:-30}; AT=${AT:-x_hkit}; ROUTE=${ROUTE:-scripts/learn_goal.json}
total=0
for s in "$@"; do
  st=${s%%:*}
  seed=$(echo $st | sed -E 's/.*_s([0-9]+)_.*/\1/')
  case $seed in ''|*[!0-9]*) echo "no seed in the state name $st"; exit 1;; esac
  if [ -n "${WORLD_SIZE:-}" ] && [ "$seed" -ge 49 ] && [ "$seed" -le 64 ] && [ "${FINAL_TEST:-0}" != 1 ]; then
    echo "tiny world $seed is in the clean test set (49-64): refused"; exit 1
  fi
  cp=$STATES/$st; if [ "$CP" != - ]; then cp=$cp/$CP; fi
  if [ ! -f "$cp/resume_state.json" ]; then echo "no checkpoint at $cp"; exit 1; fi
  case $s in *:*) total=$(( total + ${s##*:} ));; *) total=$(( total + N ));; esac
done
mkdir -p .runs/goal/$TAG
setsid nohup /data/env/a3b/bin/python scripts/goalrun_driver.py --port $PORT --out .runs/goal/$TAG --servers $total $DARGS \
  < /dev/null > .runs/goal/$TAG/driver.out 2>&1 &
echo $! > .runs/goal/$TAG/pids
sleep 2
for s in "$@"; do
  st=${s%%:*}; n=$N; case $s in *:*) n=${s##*:};; esac
  seed=$(echo $st | sed -E 's/.*_s([0-9]+)_.*/\1/')
  cp=$STATES/$st; if [ "$CP" != - ]; then cp=$cp/$CP; fi
  for i in $(seq 1 $n); do
    run=goal_${TAG}_${st}_$i
    BOSSPILOT_GOAL_K=${K:-} BOSSPILOT_GOAL_CHUNKS=${CHUNKS:-} BOSSPILOT_GOAL_MAX_LB=${MAX_LB:-} BOSSPILOT_GOAL_PRICES=${PRICES:-} \
    BOSSPILOT_LEARN_ADDR=127.0.0.1:$PORT BOSSPILOT_LEARN_ID=${st}_$i setsid nohup python3 scripts/run_campaign.py --no-build --run $run \
      --route $ROUTE --seed $seed --evil crimson --resume $cp --at $AT --stop-after x_learn \
      --timeout 172800 < /dev/null > .runs/$run.out 2>&1 &
    echo $! >> .runs/goal/$TAG/pids
    sleep ${STAGGER:-0}
  done
done
echo "started the driver on $PORT and $total servers"
