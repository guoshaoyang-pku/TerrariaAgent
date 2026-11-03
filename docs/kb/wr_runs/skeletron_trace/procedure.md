# Skeletron procedure, as a script (Sn0wMak3r 48:12, v1.4.4.9)

Everything below is read from the video's input overlay and HUD at 60 fps / 0.5 s, plus key frames. Times are video seconds (run timer = video − 20.7). Positions are tiles relative to the Old Man spot (x right, y down), from camera tracking **[med]**. `trace.json` has the per-0.1 s data; `keyframes/` has the pictures.

Summary: 3 Grenades at point blank, then run and grapple 16 tiles up to a parapet, switch to Dynamite, throw continuously at ~7 clicks/s so that **sticks pile up where the head will be 5 s later**, drop down and repeat in two more volleys while retreating; the head dies from fuse-delayed blasts, **18 Dynamite + 3 Grenades in 28 s, ending at 16/180 life**.

## Facts that drive the routine
- Dynamite fuse is about 5 s: a stick thrown at t explodes at ≈ t+5. HP drops at 796.0–800 match throws at 791.2–794.8, drops at 802.5–807.5 match throws at 797.5–802.9, drops at 812.8–814.5 match throws at 807.6–809.9 **[high]**.
- LMB is pressed at 6–8 Hz (0.13–0.16 s period, each press 0.07–0.12 s) for the whole of every volley; the stack falls by 1 per 0.6–1.0 s, so most presses do not throw (use delay), i.e. he holds/mashes LMB and lets the item delay set the rate **[high]**.
- Each Dynamite that connects takes 210–275 HP off the 4400 (HP steps: 3915, 3692, 3419, 3196, 2923, 2688, 2416, 2184, 1962, 1717, 1479, 1254, 1021, 806, 596, 339, 106) **[high]**.
- Grenades: 98, 58, 116 per hit (HP 4400 → 4302 → 4244 → 4128).
- Contact damage taken: 16–18 per hit early (146 → 133 → 115 → 98 in 3 s steps 791.4, 794.4, 801.4), 33 at 808.5, then 18, 14, and a final 30 → 16 at 814.1; he drinks a potion at 814.22 (life 16 → 116), and Skeletron's HP reaches 106 at 814.0 and the bar is gone by 815.

## Phases
### P0 — arrival (≈ 779–786.2)
Drops into the entrance corridor next to the Old Man (see setup.md). Keys: A (left) 785.27–786.1, then D (right) 786.15–787.2. Hotbar slot 1 (Grenade) is selected with key 1 at 785.53 (`h1`).
Trigger to the next phase: standing at the Old Man.

### P1 — summon (786.22)
RMB (0.1 s) on the Old Man at night → "Skeletron has awoken!". Head and hands appear on top of the player and the Old Man at 786.85 (centre x≈ −2, y≈ −2 tiles) **[med]**. Boss bar at 787.0 shows 4400/4400 then 4302 at 787.0.

### P2 — grenade opener (786.77–788.6)
10 LMB presses (786.77, 786.97, 787.10, 787.27, 787.42, 787.58, 787.73, 787.87, 788.42, 788.57), 3 Grenades consumed (94 → 91), thrown at the head at point blank while the player is at the Old Man spot; damage 98/58/116. Movement: D (787.58–787.75, 787.87–788.32), jump (space held 787.27–788.34), A taps (788.33, 788.83) so the player slides right along the floor and then **up the stepped slope** to the pit edge at x ≈ +13, y ≈ −4 by 788 s. Life stays ~146.
Reaction: the first head pass at 788.4 (face at (−8,−3)); hands left behind at the floor.

### P3 — grapple to the parapet (788.98–791.1)
Hook key presses: 788.98 (0.18 s) and 790.23 (0.13 s): two grapples up the right wall of the pit (the chain goes up-left to the underside of a brick overhang at 789.3–790.5; the player hangs below it, standing in the red minecart's wreck/with the cart under the feet), then a third swing lands on top of the parapet. Camera: y −3.7 → −16.2, x 22.7 → 13.7. The head hovers around (+8…+13, −13…−14) and then drops to the player's level at 791.5–792.3.
At 790.85 he presses **V** (selects slot 8, Dynamite) **before the volley starts**.

### P4 — volley 1 from the parapet (791.15–794.77)
Standing on the parapet top (a 4-tile brick stub; the head comes from the right at (+9,−5) at 791.55, over his head at (−1,−8) at 792.0, and (+2,−10) at 792.3), mashing LMB 28 times in 3.6 s (791.15–794.77): 6 Dynamite are thrown (39 → 34). Sticks land on the parapet around the player and above (`k1_throw_start_791.png`). Player does not move (no A/D) from 790.9 to 794.8; the head's bite takes 16 (791.4) and 18 (794.4).
Trigger to leave: the stack is at 34 (6 thrown) → at 794.82 he presses **S** for 0.48 s and walks/falls off the parapet down the pit to the corridor floor (camera y −16.2 → +1.9 by 795.8, i.e. an 18-tile drop to the same floor level as the Old Man).

### P5 — wait for the blasts on the floor (794.8–797.5)
A held 0.52 s at 795.25 (moves left 2 tiles). The head follows to above the parapet (head at (+2…+4, −20…−25) at 795.4–796.0) and sits **over the sticks lying on the parapet**; at 796.0–796.4 the first sticks detonate on the head (213 dmg, `k4_first_blast_795.8-796.4.jpg`). The player stays on the floor at the Old Man spot.

### P6 — volley 2 while retreating left (797.55–802.9)
LMB ×~34 presses (797.55 → 802.9), Dynamite 34 → 26 (8 thrown). He keeps moving: A held 797.4–797.7, 797.0–797.3, 799.5, 800.35 (1.47 s), 802.3–803.9… (x from +10 at 798 to −18 at 802 to −31 at 803.3), jumping once at 805.0. The head follows him leftwards along the corridor ceiling (head x +10…+24 in the LLM reading, i.e. it trails to the right). Blasts of volley 1 keep landing at 796–800 (HP 3915 → 2688) and volley 2's sticks at 802.5–807.5 (2416 → 806).
Reaction points in this phase: life 115 → 98 at 801.4 (head bite): no action change.

### P7 — repositioning to a perch (803.3–807.1)
He stops throwing (LMB off 803.3→804.85) and cycles tools: torch key 803.7 and 804.1 (placing a torch), hotbar glowstick 805.0, **hook 805.15** (0.15 s) + jump (805.0, 0.45 s) up the dungeon's outer west wall, then **Dirt Block selected 805.5 (slot 5; count 1720 → 1719 = one block placed)**, **Copper Pickaxe 806.0 (slot 2) with LMB held 806.13–807.1 (mines the block again; count back to 1720 by 814)**, then V at 807.13 → Dynamite again. Net: he climbs to x ≈ −56, y ≈ −10 (10 tiles above the floor) and stands there from 806.0 to 810 with the head chasing him (`k5`, `k6`). The placed-and-mined dirt block is a foothold/placement trick for the climb **[med]**.

### P8 — volley 3 from the perch (807.6–809.9)
LMB ×~17 presses (807.60 → 809.92), Dynamite 26 → 22 (4 thrown, 2 more between 807.5 and 808.5). Camera stable at (−56, −10). Life 99 → 66 at 808.5 (a −33 hit) and 66 → 48 at 812.5.
Trigger to leave: stack at 22 and the previous blasts landed (HP 806 and not dropping until 813): at 809.97 he presses **S** for 1.08 s (drops 12 tiles to the floor, camera y −10.5 → +1.9 by 811).

### P9 — last blasts, potion, kill (810–815)
No more throws except 3 LMB taps at 811.65, 811.85, 812.27 (no stack change). The last sticks detonate at 812.8–814.5 (HP 596 → 339 → 106 → dead). Life falls 48 → 30 (813.5) → 16 (814.1). **Heal key at 814.22** → 116. HP reaches 0 at ≈ 814.4–814.9; the boss bar disappears at 815 and the split "13:14" is stamped (timer 13:14 = video 814.7).

## Where he reacts instead of following the script (with triggers)
1. After the grenade opener, he leaves the floor when the head is on top of him (head at (−2,−3) at 787.0): runs right along the floor toward the pit. Trigger: head contact (life ≥ 146 kept; no damage reading until 791.4).
2. Hook re-attempts (788.98, 790.23) fail/succeed according to the overhang: two presses 1.25 s apart; the third swing (no key; momentum) lands on the parapet.
3. S drops (794.82, 809.97) happen right after the 6th/last stick of a volley is thrown, i.e. a stack-based trigger (34 and 22) or a time trigger (3.6 s / 2.3 s after the start of the volley) rather than a life trigger (life was 133 and 66 at those points).
4. Torch/glowstick/dirt/pickaxe sequence (803.7–807.1) is a repositioning when the head is far to the right (x +24 to +29 per the LLM reading) and the blasts are landing; he uses the time to climb.
5. Heal key only at 16 HP, 0.2 s after the last hit; no earlier healing (life 115 → 98 → 66 → 48 → 30 → 16 never triggers it earlier): the heal trigger is life ≲ 20 **[med]**.

## What a clone needs to copy
- Open with 3 grenades at point blank on the first frame the head is visible (Skeletron's head spawns on top of the player).
- Move 14 tiles right and 16 up to the parapet using the hook; select Dynamite (key V) on the way; do not throw until standing.
- Throw continuously (hold/mash LMB) for 3.6 s, then drop down and let the 5 s fuse land on the head that is hovering over the pile.
- Repeat from a second position (retreat left 40–55 tiles, climb 10 tiles) with the head following; third volley of 4 sticks; drop down; wait.
- Budget: 18 Dynamite, 3 Grenades, ~28 s from the summon (786.2) to the kill (~814.5); the 29 HP lost in the first three bites and the late −33/−18/−14/−30 hits mean the run ends at 16/180.
