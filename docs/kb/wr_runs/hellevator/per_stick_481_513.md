# Hellevator 46:32: per-stick geometry, 481-513 s (answer to "why is the WR not hurt")

Video: 46:32 (v1.4.5.8 per the video description), 1080p60, `video_1080.mp4`.
Times are video seconds. Timer = video - 6.7 s here. Scale: 1 tile = 16 px (zoom 1.0).
Frames and data: `frames_481_513/`. Confidence: H / M / L.

## Bottom line

1. **No blast is visible on screen anywhere in 481-513 (H for what the test covers).**
   Brightness of the shaft region at 60 fps has no flash spike in 484-513.
   Wide, dark-boosted sheets of 488-505 show only fuse sparks and falling sticks.
   So I cannot give release-frame / explosion-frame / fuse for any stick.
   That is a measurement limit, not a no-explosion result.
   The camera shows 33 tiles above and below the player, so every blast happens more than about 33 tiles away from him, or it is hidden (M).
2. **My earlier reading in 375fdee ("falls 2-3 tiles above each blast") was wrong.**
   What I read as a stick 2-3 tiles under him is the stick just after release, still falling away.
   It is not a blast. Disregard that sentence (H that it was a misread; the offsets were also affected by the tile scale).
3. **He never stands near a blast. He is about one fuse of descent ahead of the blast front (M, inferred).**
   - Net descent in 481-513 is about 330 tiles in 32 s, about 10 tiles/s average (L-M, see caveats).
   - Sticks fall faster than he does and leave the 33-tile screen within about 1 s.
   - With a 5 s fuse (your measurement) and 10 tiles/s of descent, the floor where sticks rest and blow is about 50 tiles below him when he throws.
   - That is the geometry that keeps him unhurt: the blast is at depth, he arrives about 5 s later.
   - It also fits that the descent rate is set by blast rate x rows per blast (about 1.3 sticks/s x about 7 rows, about 9 tiles/s).

## 1. Sticks (items 1 of your list)

| Item | Reading | Conf |
|---|---|---|
| Release rate | Dynamite slot 8: 484 s 79, 488 s 73, 492 s 68, 496 s 62, 500 s 57, (505 s 58, slot unselected), 509 s 53, 512 s 49 | H |
| Sticks per second | 484-500: 22 in 16 s = 1.4/s; 505-512: 9 in 7 s = 1.3/s. (Whole run average 0.9/s.) | H |
| Live sticks at once | about 6-7 with a 5 s fuse | M (fuse is yours) |
| Release | One stick leaves his hand straight down, about 0.5-1 s apart; first one seen at 478-481 | M |
| Path | Thrown down, falls below him; red stick plus a yellow spark trail. At 481.0 it is already about 12 tiles below him, and about 30+ tiles/s faster than him | M |
| Rests on bottom before blasting? | Not observable on screen | - |
| Release frame, explosion frame, fuse (6 sticks) | **Not obtainable**: no blast on screen; red-pixel tracking of single sticks is too noisy (blood, items, sparks) to pair release with blast | - |

## 2. Player state at blasts (item 2)

He moves in a repeated pattern, never standing on a floor (fall-speed table `frames_481_513/fall_speed_20hz.csv`, from phase correlation of the wall, 20 Hz):

| Phase | Reading | Conf |
|---|---|---|
| Free fall | speed ramps 0 -> about 30 tiles/s in about 0.5 s, then stays at the 37.5 tiles/s cap (10 px/tick) when the run is long (482.1-483.1, 484.3-485.5, 497.6-498.8, 508.8-509.8) | M |
| Hover reset | speed drops to 0 within 1-2 samples, with a red cloth under the player for about 0.1-0.3 s (485.58-485.65) = Flying Carpet | M |
| Cycle | 0.3-1.25 s per fall segment, 2-34 tiles each (median about 5) | M |
| Up-hops | small upward moves (-7 = about 17 tiles/s) at 489.35-489.9, 493.9-494.2, 497.15-497.4, 499.95-500.4, 502.8-503.4, 512.3-512.7 | L-M |
| Pauses at 0 | 0.15-0.5 s with high correlation (c up to 0.95) at 481.6, 487.0, 492.1, 496.6, 502.6, 509.8: hover, not floor | M |
| Sideways | dx within about +-7 half-px per 3 frames = mostly vertical; he drifts about 100-150 px across the 5-wide shaft in 501-505 | L |
| Net | 481-513 = 330 tiles down in 32 s | L-M |

Caveats:
- 481-485 includes sky and hill parallax in the correlation, so values there are unreliable.
- The stretches in the dark (488-500) rely on fuse sparks and wall texture (correlation 0.3-0.9).
- Vertical speed between blasts in the dark is therefore a pattern, not an exact value.

## 3. Shaft bottom before and after a blast (item 3)

**Not observable.** The floor and the blasts are outside the frame, and the dark shaft shows no rows being removed.
From the cavity he is in at 481-487: it is a natural chasm about 15 tiles wide at 485 (770-1010 px = 15 tiles), narrowing to a 4-6 tile cut by 488-497.
At 501-505 he is in a lit cavern with water and a chest (stops for 2 s, no blasts nearby).
Rows per stick: not measurable here (L).
By geometry (descent about 10 tiles/s at about 1.3 sticks/s) it is about 7 rows per stick (L, inferred).

## 4. Life, buffs, gear (item 4)

- **Life:** 100/100 at 480-481 (inventory open); **120/120 from 484 onward** and through 513. He used one Life Crystal at about 481-484 (inventory shows 6 Life Crystals in slot row 4; hearts 5 -> 6). No damage seen (H).
- **Buffs on screen:**
  - 484: two icons (a gold ring-like one and a gray oval one).
  - 488-512: one gray oval/visor-like icon with "5 分" (5 minutes). Not identified (L). It does not look like Featherfall (feather) or Obsidian Skin.
  - No Ironskin-style icons seen.
  - Check `frames_481_513/hotbar_life_buffs_481-512.jpg`.
- **Armor:** none. All three armor slots are empty and the defense shield shows 0 (`frames_481_513/equip.png`, H).
- **Accessories:** slot 1 = Flying Carpet (red carpet icon, H). Slot 2 = a red ring/coil item (not identified, L). Slot 3 = a green item (not identified, L). Slots 4-5 empty (H). No wings, no boots visible.
- **Hotbar at 480:**
  - 1 Grenade? 110 (gray round items)
  - 2 pickaxe
  - 3 item x153
  - 4 wood x51
  - 5 wood x35
  - 6 rope x165
  - 7 Bomb x25
  - 8 Dynamite x82
  - 9 (a platform/green item)
  - 0 potion x10
  - Dynamite ends at 49 at 512.
  - Flare Gun (33 flares) is in a 11th slot at 505.
- At 480 he is at the right end of the surface house platform, on the screen edge. He steps off next to the first chasm.

## 5. Version (item 5)

No title, menu or settings screen in this range. The video description gives v1.4.5.8 (carried over from the earlier study, not seen on screen). The UI is Chinese (钱币 弹药, 5 分, 物品栏), and the stream overlay is Chinese.

## 6. What this means for the pilot (my reading, M)

- The WR is not "falling 2-3 tiles above a blast". He keeps the blast front about 5 s of descent below him, so the pilot only has to avoid reaching the bottom before the fuse is over.
- Practical rule to test in the game's kernel: with fuse F = 5 s, stick rate about 1.3/s and about 7 rows/blast, hold the pilot at least F x descent-rate (about 50 tiles) above the floor, or equivalently only descend after the stick that landed there has gone off.
- Flying Carpet hovering is used as the brake: it resets vertical speed to 0 (carpet appears), so he does not out-run the blast front.
- Blast damage kills a 120-HP, 0-defense character, so he cannot be near any blast. That matches your 210-218.
- He never walks or stands in the shaft; he falls and hovers the whole time.

## Open

- Release / explosion / fuse per stick: needs a view that shows blasts, or the full-size shaft frames brightened by 4x or more with per-pixel tracking.
- Rows removed per stick, and the shaft width after a blast.
- Identity of the gray "5 分" buff, accessories 2 and 3.
- The chasm width near 485 (15 tiles) disagrees with my earlier "4-6 wide" note: the wide part is natural, the cut below is 4-6.
