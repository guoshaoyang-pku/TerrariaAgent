# Skeletron setup (Sn0wMak3r 48:12, v1.4.4.9, 1080p60)

Source: `videos/reference/classic_ml_sn0wmak3r_4812/video_1080.mp4`. Times are video seconds; run timer = video − 20.7 s (video 790.0 = 0:12:49.3). Origin for tile positions = the player when talking to the Old Man (t = 786.22); +x right, +y down, 16 px per tile at the video's zoom (grid in the key frames is 5 tiles). Confidence tags: **[high]** read off the HUD or the input overlay, **[med]** from camera tracking or a clear key frame, **[low]** LLM frame reading.

The video shows a live input overlay (hotbar keys 1–5 X C V B, LMB, RMB, W, hook, mount, A, S, D, heal, torch, space); every press below comes from it at 60 fps.

## The world at the summon
- Pink dungeon (crimson world), night; the moon is up. The entrance is a pink-brick corridor on the dungeon's east face at the surface edge of a crimson stone cliff (`keyframes/k0_approach_781-786.png`, `k2_summon_786.png`).
- The Old Man stands 4 tiles left of the player on a pink brick floor between two 2-wide brick pillars (about 8 tiles tall) **[med]**. The corridor floor continues about 14 tiles right and ends in a stepped slope into a vertical pit with a mossy east wall.
- 16 tiles above the floor and ~14 tiles to the right there is a pink-brick parapet (a 4-tile-high stub of the dungeon wall) beside the crimson cliff: this is where he stands for the first dynamite volley **[med]**.
- The player's camera is centred; the player is the blue-helmet sprite riding a red minecart **only in the approach**; in the fight the cart is gone.
- Streamer texture pack: Skeletron's head is drawn as a human face; hands are long bone arms.

## Player state at the summon (t = 786.2) **[high]**
| | |
|---|---|
| life / max | 146 / 180 (it was 180 at 764–770 and dropped to 143 at 771; slow regen +1 per 0.5 s) |
| slot 1 | Grenade ×94 |
| slot 2 | Copper Pickaxe; slot 3 stack 185 (rope-like); slot 4 stack 107 (platforms); slot 5 Dirt Block ×1720 |
| slot 6 | hammer; slot 7 Bomb ×19; **slot 8 Dynamite ×40**; slot 9 bucket; slot 0 potion stack ×31 (28 before 772) |
| buffs | five timers of 2–4 minutes (icons under the hotbar), not individually read |
| keys | slot 1 = key 1; Dynamite is selected with the **V** key (slot 8), and the heal key is the "heal" overlay button |
| gear | unreadable at 1080p without the equipment panel; the equipment panel was not opened in the window |
| inventory | opened at 769–778 and 779–785.6 (while riding the cart): sorting/quick-stacking; chest at the crimson cave mouth opened at 772.4 (RMB ×2: 772.37, 773.98) which added +3 Grenades, +4 Bombs and +3 of slot 0 (92→95, 15→19, 28→31) **[high counts, med action]** |

Approach consumption before the summon: Grenade 100 → 92 between 751 and 771 (8 thrown at crimson-surface monsters and one tree, 752–766, plus explosions at 757–760, 765–767, 771), then +3 from the chest. Dynamite 40 and Bomb 14–19 untouched until the fight.

## Tile changes before the summon **[med/high]**
1. **9 Dirt Blocks placed at 783.5–784.5**: the dirt count falls 1729 → 1726 → 1723 → 1720 (three blocks per half second). They form a vertical column at the cliff lip just above the dungeon entrance (the cream-coloured vertical strip in `k0_approach_781-786.png` at 783.5–785.0, x ≈ +2…+5 tiles from the player, rising ~8 tiles). He rides the cart to the lip, drops beside the column and falls into the corridor at ~785.2. The purpose is not visible (likely a stop/guide so the cart or the player lands in the entrance corridor, or a hook anchor). The column is never used again in the fight.
2. Torches: the overlay "torch" key is pressed at 785.0 and 785.28 (placing/using a torch, ~2 torches) and at 777.8, 781.6, 782.2, 782.8, 784.9 on the way (the approach agent saw "火把 (4)" pick-up text at 787.15) **[low]**.
3. No blocks are removed before the summon; no platforms are placed; no sticks are pre-thrown (Dynamite stays at 40 until 791.0).
4. Terrain blasts on the way: grenades/bombs thrown at the crimson surface 757–760 and 765–767 to kill monsters (damage numbers 67, 112) **[med]**.

## Standing spot and terrain at the moment of the summon
- On the pink-brick floor of the entrance corridor, between the second pillar and the Old Man (player at pillar-2 foot, Old Man 4 tiles left). Floor 1 tile thick over open void; the stepped slope descends to the right.
- Night: the Old Man only talks at night; the run reaches it at timer 12:45 (the first night is ending, moon high).

## Version check
- This is v1.4.4.9, same as our kernel. The 46:32 run (v1.4.5.8) was seen only at 480p from the first 18 minutes (notes in `../analysis.md` §8): there Skeletron is fought on the open grass slope outside the dungeon entrance with 320 max life, 68 dynamite, ~100 grenades and no minecart/hook visible in the hotbar; the procedure (grenade opener then dynamite) is probably similar but the geometry and life are different. The 1080p of 46:32 would be needed to confirm (needs a download, which needs the user's permission; not done).
