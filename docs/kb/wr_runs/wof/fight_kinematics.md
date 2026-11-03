# Wall of Flesh fight kinematics in the 48:12 WR (video 970–1001 s)

Source: `videos/reference/classic_ml_sn0wmak3r_4812/video_1080.mp4`. Adds to `reference.md` §3–4 and **corrects it**: he does not stand at the right end of a 34-block row. He **runs away from the Wall to the right for ~175 tiles along a long platform bridge while throwing**, so the Wall never gets close. Confidence: **[high]** HUD/overlay/counter, **[med]** camera tracking or a clear frame, **[low]** eyeballed from grid frames (±4 tiles). Data: `fight_player_x.csv`, `fight_throws.csv`. Frames `10`–`14`.

Method: player x = cumulative FFT phase correlation of the play area (480×270 → tiles at 16 px/tile, camera follows the player), checked against a ruin landmark (982→984: 13.7 tiles by eye vs 13.9 tracked). Wall distance = the front edge of its mouths against a grid centred on the player (the player is at screen centre). Throws = steps of the slot-8 Dynamite count crop at 60 fps (the LMB overlay flickers at ~6 Hz and is useless for throws).

## 1. Player drift
| Video s | Player Δx from first throw (tiles, + = right) | Speed (tiles/s) | What |
|---|---|---|---|
| 970–975 | +2 → −6 | ~−1.5 | A held (970.3–974.5): moves **left** while laying dirt |
| 975–979 | −6 | 0 | stands still, hook/space taps at 975.8, 976.05, 978.0–978.5 |
| 980.1 | 0 | | first throw; D (right) held from here |
| 982–989 | +9 → +56 | **6.6** | runs right along the bridge, throws every 0.72 s |
| 990–999 | +67 → +152 | **~9.5** (noisy) | faster; airborne from ~991 (space presses 991.4–998.2, a red flying seat/carpet-like item under him from 995) |
| 1000.3 | **+175 (±15)** | | Wall dead |

**He retreats on the side opposite the Wall (rightwards) the whole fight, ~175 tiles in 20 s, i.e. a 6.6→~9.5 tiles/s run.** The Wall came from the **left**; whether that is "toward the world centre" is not readable from the video (no coordinates).

## 2. The Wall
| Video s | Front of the Wall relative to the player (tiles, − = left) | Note |
|---|---|---|
| 971.5 | not on screen (≥60) | summon (NPC dead 970.7) |
| 973.7–974.0 | ≈−60 | first pink flesh and demons at the left screen edge |
| 975 | −48 | pillar −55…−47, hands/chains visible |
| 976 | −38 | |
| 978–980 | −33…−35 | stopped closing while he stood still (**[low]**) |
| 982–988 | −35…−38 | constant while he runs at 6.6 tiles/s |
| 989 / 990 / 991 / 992 | −42 / −47 / −52 / −56 | he speeds up, gap opens by ~3–4 tiles/s |
| 993–995 | −58, then only the right fringe at the screen edge | |
| 996–998 | off screen (>60); only hands/lasers cross the screen to ~−35 | |
| 999–1000 | nothing of the Wall on screen | dies 1000.3 |

- **First appears ~2.3 s after the summon, ≥60 tiles away on the left.** Closing speed 973.7→976: **(60−38)/2.3 ≈ 9 tiles/s** relative (his speed there is −1.5/s, so the Wall's own speed ≈ **7–8 tiles/s [low]**).
- While he runs at 6.6 tiles/s the gap stays ~35 → **the Wall's speed ≈ 6.6–7 tiles/s** (≈1.8 px/tick); after 989 the gap grows by 3–4 tiles/s while he does 9.5–10 → Wall ≈ 6–7 tiles/s still.
- It never came closer than **~33 tiles** (hands/chains: ~20 tiles at 981–986, no damage). He took **0 damage**.

## 3. Throws
`fight_throws.csv`: **26 sticks**, first at **980.12** (Dynamite selected 979.4), then every **0.72–0.75 s** (mean 0.73 s ≈ 44 ticks) until **998.43**; count 108 → 82.
- **Fuse ≈ 3.3 s**: first throw 980.12 → first HP drop 983.4 (3.28 s); throw 996.98 → death 1000.3 (3.3 s).
- **The last two sticks (997.70, 998.43) are wasted**: they would explode at 1001.0/1001.7, after the death. 24 sticks did the job (8000 HP / 24 ≈ 333 per stick, incl. the 200–300 per-hit values).
- **Live sticks at any time ≈ 3.3 / 0.73 ≈ 4–5.** Explosions show up **40–50 tiles left of his position at the moment they go off** (frames 984–992). With him moving 22–30 tiles during the fuse, a stick lands **~15–20 tiles left of where he throws it** **[low]**, i.e. ahead of the Wall's path; successive sticks are **~5 tiles apart along the bridge at 6.6 tiles/s (0.73 s × 6.6 ≈ 4.8) and ~7 tiles apart at 9.5 tiles/s** (spacing = cadence × his speed, assuming a constant throw offset; aim point not readable).

## 4. Ground
- He fights on a **long 1-tile-thick platform bridge** that already exists (Platforms count stays 104 and Dirt stays 1686 from 976; no new tiles placed after the row). It runs from the box area to the right for **well over 175 tiles**: flat, then steps/diagonal stairs (990–992 diagonal; 997–998 steps), through a **ruined obsidian-brick house at 984–990** (he runs along the floor inside it) and another ruin at 998–999.
- The **34-dirt row (971–976) is only the left end**: a short extension with a **5-tile wall at its left end** (the vertical line at ~−30…−33 in frames 978–981). He leaves it at **980.5**; it is not where the fight happens. The "Wall approaches from the left" statement stands, but "he stands on the row" does **not**.
- The ground is a **built bridge, not natural terrain**; the hell cavern around is open, with lava below.
- Hook pressed only at 978.0 and 1001.3; no other tools used during the run.

## 5. What this changes for the sim
- The Wall does not catch a **moving** player at 6.6–9.5 tiles/s; it reaches a **standing** player in (distance/its speed): with 60 tiles at ~7 tiles/s, ~9 s, which fits your 13 s for 75 tiles at ~5.8 tiles/s. So he is not tanking: he **kites**.
- To copy him you need a **long platform bridge** to the right of the box (≥ 180 tiles, or ≥ 20 s of running), run right with D held from 980, and throw every ~44 ticks aiming left; stop throwing once the last stick that can explode in time has been thrown (HP-based: last useful throw at the time Wall HP < one stick).
- Open: exact aim point, whether he rides a mount (red item under him from 995), absolute world x.
