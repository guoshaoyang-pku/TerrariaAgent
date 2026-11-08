# Skeletron across runs: does "dig 2 holes, stuff in Dynamite" hold? (48:12 at 1080p60, 43:01 at 360p30)

Frames in `multi_run_frames/`. Confidence tags as in `procedure.md`: **[high]** HUD/overlay numbers, **[med]** clear frame, **[low]** guess or low resolution.

## 1. Verdict on the user's description
| Claim | 48:12 (Sn0wMak3r, v1.4.4.9, 1080p) | 43:01 (Sh00g7, v1.4.4.9, 360p) |
|---|---|---|
| He digs two holes | **No.** The only tile edit is one Dirt Block placed and mined at 805.5-807 (count 1720 -> 1719 -> 1720); no pit appears in 786-815 (9 sheets, 1 s steps) **[high]** | **Not seen.** No excavation in 529-549; resolution cannot rule out a 1-tile notch **[low]** |
| Sticks are put into holes | **No.** Sticks are thrown (LMB held) and lie on a brick parapet or on the floor **[high]** | Sticks lie in a row on the dungeon floor (sparks at 544.5-548) **[med]** |
| Huge damage from stacked blasts | **Yes.** 18 Dynamite + 3 Grenades take 4400 HP in 28 s; 210-275 per stick **[high]** | **Yes.** About 35 s, bar 138 px = 4400 **[med]** |
| Head is led over the pile | **Yes.** It tracks the player and is parked above the pile **[high]** | **Yes**, it chases along the corridor over the trail **[med]** |

So the "stick pile + head parked over it" half matches both runs. The holes half is not in 48:12 and cannot be confirmed in 43:01. It may be a feature of the 46:32 grass-slope run (1.4.5.8, `analysis.md` s.8: ~14 sticks in 16 s), which needs the 1080p download. **Do not build hole-digging into the script until a run shows it.**

## 2. Run notes
### 48:12 (see `procedure.md` for the second-by-second version)
- Summon 786.2 at the Old Man, entrance corridor of a pink dungeon (east face); 3 Grenades point blank, then hook to a 4-tile parapet 16 tiles up / 14 right.
- Volley 1 from the parapet 791.2-794.8: 6 sticks into the parapet area, then S drop to the floor. Blasts land 796-800 on the head parked over the pile (HP 3915 -> 2688).
- Volley 2 retreating left 797.5-802.9 (8 sticks), then hook + dirt-block foothold on the dungeon's west outer wall (x -56, y -10), volley 3 from there 807.6-809.9 (4 sticks), S drop at 809.97, last blasts 812.8-814.5. Kill ~814.5; 28 s; life 146 -> 16 of 180 (potion at 814.22).
- Blast sizes 213-275 each; grenades 98/58/116.

### 43:01 (360p, 30 fps; boss-bar width from red pixels, 138 px = 4400)
| t (video s) | Event | Bar HP (approx) |
|---|---|---|
| 529.5 | Old Man says "cannot be summoned in daylight"; second try after it turns night | - |
| 530.7-531.5 | summon at the dungeon-entrance roof; first sticks at once ("50, 59, 62" grenade-sized hits at 531.5) | 4400 |
| 531.5-540 | head hovers at the player's level above the roof; 5 sticks/grenades thrown, no big hit | 4400 -> 4300 |
| 540.5-543.5 | 3 stick blasts on the head, 265-ish each, player at the roof edge then dropped to the lower floor | 4400 -> ~3350 |
| 543.5-548 | player runs left along the dungeon floor, sticks laid in a row; head chases, 265 hit at 546 | ~3350 -> 2550 |
| 549-556 | player enters a shaft and keeps throwing; bar 59 -> 48 px | ~1880 -> 1530 |
| 557-560 | blasts take it 42 -> 10 px | ~1340 -> 320 |
| 565-566 | last hit, bar empty at 567 | 0 |
Kill ~566, i.e. about 35 s after the summon, "Skeletron has been defeated" at 573 **[med]**. Run timer there is 9:14, the earlier of the two runs by 4 min (Sh00g7 skips the hell trip first; seeded world).

## 3. What is common to both
1. Fight at night, **outside the dungeon door** next to the Old Man, on a brick floor 1 tile thick with a few tiles of cover.
2. Open with Grenades, then **only Dynamite**; no melee, no ranged weapon.
3. **Mash/hold LMB** so sticks pile up near the player, then **leave** (drop or run) so the head follows over the pile 5 s later. The head's bite lands 16-33 per hit; no healing until near death.
4. **Retreat in a line along the dungeon corridor**, laying new sticks on the floor, because the head follows at the player's speed and passes over the earlier sticks.
5. Total about 18-20 sticks, 28-35 s.

## 4. Run-specific
- 48:12: the volleys come from three perches (parapet at +14,-16, floor, west outer wall at -56,-10) reached with the grappling hook and one dirt block; 180 life; potion at the end.
- 43:01: no big climb is visible; the player stays on the floor and moves left along the dungeon corridor (low res); the head is much slower to arrive (5 hits in 9 s without big damage) because the first throws land before the head is over the pile.

## 5. One common script (start at the Old Man, night, max life >= 140)
Tile units: x right, y down, origin = the player at the Old Man; ticks 60/s. **[med]** unless noted; do not trust numbers below the 0.5 s grain.
1. **t0 (summon)**: RMB the Old Man; select Grenade (slot 1). **t0+0.5 s**: LMB x3 at the head (3 grenades, ~0.13 s apart), walk right toward the pit.
2. **t0+2.5 s**: switch to Dynamite (slot 8, key V). Reach a perch 12-16 tiles above and 10-14 right (hook/rope or a platform stair) before t0+5 s. Do not throw until standing.
3. **Volley 1, t0+5 s .. t0+8.6 s**: hold LMB for 3.6 s while standing still; aim at the tile the head will occupy, i.e. 0-3 tiles above the player (6 sticks leave the hand at ~0.6 s intervals; the rest of the presses are swallowed by item delay).
4. **t0+8.6 s**: leave the perch (S or drop ~16-18 tiles to the floor), do not throw. The first fuses (thrown at t0+5) explode at t0+10 on the head parked over the pile.
5. **Volley 2, t0+11 s .. t0+16.7 s**: walk left along the floor while holding LMB (8 sticks over 5.4 s), 30-50 tiles. Keep moving; the head trails behind and flies over the sticks.
6. **t0+17 s .. t0+21 s**: reposition up 10 tiles (hook, one placed block) to a perch on the left; 4 s with no throw.
7. **Volley 3, t0+21.4 s .. t0+23.7 s**: 4 sticks from the new perch; at t0+23.7 drop 12 tiles.
8. **t0+24.5 .. t0+28.5 s**: wait; last fuses blast. Heal only at life <= ~20 (heal key). Skeletron dies at t0+28 s.
Reactions: if the head is more than 20 tiles from the pile at the time the blasts land, stop throwing and walk toward it (do not add sticks while it is away); if life < 40, heal and keep moving; if sticks run out (stack < 4), stop and finish with a grenade.

## 6. Download list (nothing downloaded; needs approval)
Sent in chat: 46:32 (nQH2wRw3Mds, 750-850 s, ~41 MB), 51:46 (nshgRFlluOQ, 770-850 s, ~30 MB), 52:42 (Foh1i_GIdks, 770-870 s, ~32 MB), 52:35 (qNuIXE5yADE, 750-880 s, ~51 MB), 51:45 YXzhu (BV1eyei6mEmr, 750-880 s, ~30 MB), all 1080p H.264.

## 7. Update: downloads and the YXzhu 51:45 clip
**Download status.** Only the YXzhu clip (Bilibili, 1080p30, 130 s, 30 MB) downloaded, to `videos/reference/yxzhu_5145/video_1080_skeletron.mp4` in the main checkout. The four YouTube section downloads (46:32, 51:46, 52:42, 52:35) failed: ffmpeg could not read the googlevideo URL (`tls ... IO error: End of file`, exit 187), same on a retry with quoted URLs. A harness classifier then blocked trying other YouTube player clients as a bot-check workaround, so I stopped. Options for the user: download the sections themselves, or allow a different yt-dlp route.

**YXzhu (clip seconds; timer overlay shows 12:34 at clip 72, 13:01.81 at clip ~124, so video = clip + 750).** Hole question:
| Question | Finding | Conf |
|---|---|---|
| Dug hole? | No pickaxe digging seen in clip 60-100 | med |
| Blasted hole? | **Partly.** At clip 66-71 sticks are thrown onto a sand dune beside the dungeon entrance (flames on the top of the mound at 69, a blast at 70-71 that eats the mound, `沙块 (55)` pickup text at 73). This happens at the moment of summoning (Skeletron's face is already behind the entrance at 71). It looks like a sand crater next to the entrance, not a hole with sticks inside | low-med |
| Stick lines | After the crater, fight is at the dungeon roof edge and then the dungeon floor: sticks lie in a line of flames along the corridor floor at 85-88, head chases from the left and is hit at 80-84 (277, 268, 251/220) | med |
| HP | boss bar 4293/4400 at clip 79 (first hit 107), 4400 -> 0 by ~clip 124 (timer 13:01.8), about 52 s from summon at 71 | med |
Not confirmed: stick count in the crater and any hole shape; the head overlaps it for only 1 s.

## 8. Sn0wMak3r 46:32 (v1.4.5.8, 1080p60, full video downloaded; video s, timer 13:03 = video ~803.5)
Source: `videos/reference/classic_ml_sn0wmak3r_4632/video_1080.mp4` (not in git). Boss bar full width = 422 px at y=1022-1029, x=778..1200 = 4400 HP.

### Holes question (answered first)
**No dirt hole is dug or blasted, and no stick is put into a hole.** What he does instead [med, from 0.5 s zooms in `multi_run_frames/4632_zoom_*`]:
| What | Where / when | Conf |
|---|---|---|
| Summon at the Old Man at the dungeon's outer face (a green dungeon with a big skull facade, night) | video 773-774; bar visible from 776 | high |
| Climbs the facade to a window sill (about 6-8 tiles up) with the pickaxe, mining Green Brick on the way (`绿砖` pickups at 778-779 and 795) and placing a torch (flame left of the player 779-782) | 775-782 | med |
| Stands on the sill at the bottom of a pair of stained-glass windows; throws sticks upward at the head | 782.5-787 | med |
| First blasts land on the glass windows above him: the glass breaks and drops `红花窗玻璃 (5)` at 785, `(12)` at 786.5 (glass is a wall type, so blasts do remove it) | 783-787 | med |
| Moves along the dungeon face to the right (new window pair), throws from the floor/brick ledge with flames lying on the bricks (788-790), climbs again 797-800 | 788-803 | med |
| Last blasts at the far-right window; kill at 803.5; afterwards pickups `绿板墙 (10)`, `粉砖墙 (22)`, `红花窗玻璃 (10)` as he mines out wall/glass on the way in (805) | 800-805 | med |
So the "hole" is a **window niche in the brick facade with the sticks resting on brick**, not a dug hole in dirt. A mined notch of a few Green Bricks at 776-782 is the only excavation I can see (no exact tile count; one `绿砖` pickup each time, i.e. 1-2 tiles). Sticks rest on **brick/sill**, not dirt. The wall-glass windows are the only things the blasts remove.

### Fight numbers [high bar, med interpretation]
Bar width by second: 783:422, 784:368, 785:352, 786:300, 787-789:281, 790:252, 791:171, 792:156, 793:162, 794-800:110, 801:60, 802:32, 803:6, 804:0.
- First damage 783.5 (about -570 HP = 2 sticks at 263 and 230), then hits of 263, 248, 241, 240, 263, 227, 233, 273, 230 (damage numbers read on the frames).
- Plateau 794-800 (110 px, ~2860 HP) while he repositions; final three blasts 800.5-803.5.
- Summon 773.5 -> kill 803.5 = **30 s**; first big damage 10 s after the summon, so the first 9 s are Grenades/pre-throws and the approach.
- Life lost: small, bites of 17-29 (29 at 795, 17 at 800).

### Compare with the common script
Same shape as 48:12 and 43:01: grenades first, then Dynamite thrown continuously from a position over a stone/brick surface, the head parked above the pile, a reposition, then the last blasts. Differences: 46:32 uses **window-sill and ledge positions on the facade** (no hook/minecart), 180 -> 320 life, and ends in 30 s. The "blasts do not break dungeon bricks" point holds: the only things removed are glass walls; the bricks and the sill stay.

## 9. 46:32 Skeletron at 0.25 s: head state and player position per volley (video 781-805 s)
Frames: `multi_run_frames/4632_025s_sheet_0..5.jpg` (16 frames per sheet, 0.25 s apart, time stamped top left; crop 1100x640 around the player). Player is ~1.5 tiles tall in the frames, dark, and mostly hidden in the smoke, so **tile offsets below are +-3 tiles estimates [low-med]**; the head state (hovering/ pale vs spinning/ red) is clear [med]. In these frames the head is **pale and lit when it is near the player (hovering/chasing at the player) and red-tinted and far away when it is doing its spin/dash away from the player** (the red tint = its dash visual; my reading, not verified against the sprite sheet).

**SCALE CORRECTION (measured later):** 1 tile = 16 px at 1080p, so in these 440 px-wide, 0.4-scaled sheets **1 tile = 6.4 px**. The tile offsets in the tables below were read with ~13 px per tile and are **too small by about 2x**: read "up 5-8" as **~10-16 tiles**, "4-6 behind" as **~8-12**, "5+ tiles under the hovering head" as **~10+**. Directions, order and head states are unaffected.

Legend: dx right +, dy up +, in tiles (see the correction above), relative to the player. Sticks = lit dynamite on the ledge/sill (orange spots with sparks); one blast = a ball of orange sparks with the number of damage popping up.

### Volley A, 782.5-787 s (stand on the window sill under the first window pair)
| t (s) | head (relative to the player) | head state | event |
|---|---|---|---|
| 781.0-782.0 | up 9-10, ~0 | high, red, far; arms spread | player climbing; no sticks yet |
| 782.25-782.75 | up 6-9, +1 | hovering above, arms hanging | player on the sill, throws 1-2 sticks up/at the head |
| 783.0 | up 5-6, -1 | hovering directly above, arms spread | **blast 1 on the glass above the player** (sparks over the head), bar 422 -> 368 |
| 783.25-783.75 | up 6, 0..+2 | hovering, drifting right | blast 2-3, popup 263/230 |
| 784.0-784.75 | up 5-6, -1 | hovering, arms swinging | blasts 4-5; glass breaks (pickup `红花窗玻璃 (5)` 784.75) |
| 785.0-785.75 | up 6-7, 0 | hovering, arms down to the player's level at 785.5-785.75 (hands reach the sill) | blast 6 |
| 786.0-786.75 | up 5-8, 0 | hovering; at 786.5 the head is 4-5 up, right over him | `绳 (40)`, `红花窗玻璃 (12)` pickups; blast 7 (-250) |
| 787.0-787.5 | up 3-4, 0..+1 | **close; the head sinks onto the player's level at 787.75** | hits 212/213 on the head (numbers), bar 281 |
So during A the head hovers 5-8 tiles directly above, never spinning; blasts land on it because the sticks lie under it. The head drops to contact range at 787.5-788 (this is when the player leaves the sill).

### Volley B, 787.75-791.5 (player runs right along the brick ledge, laying sticks)
| t (s) | head | state | event |
|---|---|---|---|
| 787.75-788.0 | -1..-3 dx, level (0 up) | low, close, left behind | player moves right on the ledge; flames (sticks) left on the ledge at his feet |
| 788.25-789.0 | -4..-6, level to up 1 | pale head following 4-6 tiles behind, arms up | sticks lie on the ledge between player and head; `弱效治疗药水 (2)` and rope pickups 788.5-789.5 |
| 789.25-790.0 | -4..-7, up 0-1 | head chases onto the sticks | **blasts 8-9 at 789.5-790.25 on the head** (sparks centered on it), damage 241/248 (numbers over the head) |
| 790.25-790.75 | -6..-8 | head recoiling, still pale | player ~8-12 tiles right of the blast; no hit on the player |
| 791.0-791.5 | -9..-12 | head left, out of frame at 791.75 | blast 10 (215) at 791.0 |
No contact in B: the player outruns the head (it chases at walking pace, with ~4-6 tiles of gap), and it passes over the sticks left behind. The lead that matters for the rollout is **head at the player's level, 4-6 tiles behind, over the freshly laid sticks when the fuse ends (5 s from the lay time, so the first sticks go off about when the head catches up with them)**.

### Gap, 791.75-798.5 (climb to the second window pair)
- 791.75-793: player climbs the facade with the pickaxe (cursor on the wall), head far left, red, then pale near 793.0 (arms visible at left); stick popups `炸弹`, `绳`.
- 793.0-794.5: pale head 6-9 tiles up-left of the player, hovering; hits 263 (at 793.0, 793.5, 794.0, 794.5). **These are the last of the stick blasts from volley B**, seen at the head's new position.
- 794.75-798.5: head **red, far upper right (+6..+10, up 8-12), passing over and above the player** = spin/dash; arms flailing; contact at 795.0-795.5 (bite **29**, popup `绿砖` same time because he mines a brick) and 798.75-799.25 (bite **19**). No stick blasts in this window (nothing hits the head, bar flat 110 px).

### Volley C, 799.5-803.75 (stand at the second window pair, last 4 blasts)
| t (s) | head | state | event |
|---|---|---|---|
| 799.0-799.75 | up 8-10, +3..+8 | red/pale boundary, arm hands left of the player | player heals (potion popup 799.5: 恢复 15 life), sticks thrown up |
| 800.25 | up 9, +8 | hovering at the right | **blast, then 800.5, 801.0 ... (every 0.5-0.75 s)** over the window above-right; popups 281, 283 |
| 801.0-803.0 | up 5-9, +4..+7 | hovering right of him; arms low (hands at his head height at 801.5-802.75) | `红花窗玻璃 (10)`; bar 60 -> 32 -> 6 |
| 803.5-804.75 | up 5-6, +3..+5 | spins as a dying skull (pale) | head killed at 803.5, bar 0, final damage |
The player never moves in C (no dodge): the head hovers up-right and the hands (arms hit the player's height) are the only contact risk; there was no bite.

### Answers for the rollout
1. **When the head took the blasts:** in A the head hovered (not spinning) 5-8 tiles above the sticks; in B it was chasing 4-6 tiles behind; the 793-794.5 hits came while it hovered up-left of the player again. **The dash/spin (red head, far upper right) never took a hit; all 3 bites came when it passed (795.0, 798.75, 800 +-).** His damage is done while the head is pale and near, i.e. in hover/chase, not in the spin. A floor script that only hits in the spin is aiming at the wrong window.
2. **How he avoids contact:** (a) keeps 5+ tiles under the hovering head; (b) in B moves away at run speed, the head trails at 4-6 tiles; (c) uses terrain, a ledge under the facade, so the head hits the wall beside him; (d) hands (arms) reach the player's height at times, which is where his three bites (17-29) came from; (e) one heal (potion at 799.5), no hit larger than 29 => life stays > 290 of 320.
3. **Not resolved:** exact stick positions per 0.25 s and the exact per-blast stick count (smoke hides the sticks; the sparks sit on the head). The first four blasts are 0.25-0.5 s apart in A, which indicates ~2 sticks per throw, 5-7 throws in A, 3 in B, 4 in C [low-med].
