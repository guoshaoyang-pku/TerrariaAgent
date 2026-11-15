#!/usr/bin/env python3
"""learn/goal_loop.py as it is, with one more arm modifier: b = blind labels (the server's flag 32: a preview does not
write the base policy's chunks into its candidate, so every candidate stays what a run with no previews proposes; the
previews and the teacher's pick are as ever). t64nt+spdb is the tail-off teacher at N=64 with everything on, labelling
blind: its samples are the 64-candidate decisions a net that sees no previews can be trained on.

    /data/env/a3b/bin/python scripts/goalrun_driver.py --port 47700 --out .runs/goal/t1 --arms base,t16nt+spd,t64nt+spdb
(scripts/goalrun_launch.sh starts it with its servers.)"""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent / "learn"))
import goal_loop  # noqa: E402

goal_loop.MODS["b"] = 32

if __name__ == "__main__":
    goal_loop.main()
