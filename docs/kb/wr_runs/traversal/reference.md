# Fast traversal in the 46:32 WR (video 647-773, jungle recall to the dungeon): speeds and tricks

Source: `videos/reference/classic_ml_sn0wmak3r_4632/video_1080.mp4`. Frames: `traversal/frames/4632_1s_*` (1 s, game view). Speed measured by phase-correlating the tile layer between consecutive 8 fps frames (`flow_647-773_8fps.npy`: rows dx, dy in pixels per 1/8 s, correlation peak). **Scale: 16 px = 1 tile** (the player sprite is ~45 px tall at 1080p, zoom 1.0 [med]). Per-second values with peak < 0.5 (dark sky, no foreground) are unreliable and are not quoted. Conf: [high] HUD/clear frame, [med] clear but interpretation mine, [low] guess. 48:12 was not studied here.

## Short answer
- **He never builds anything to cross a gap, lake or chasm on the surface leg.** He **flies**: a **Flying Carpet** (the red cloth under the player in nearly every frame 694-770 [med]; the same red scroll item with yellow stripes seen in the accessories) plus **Hermes-class boots** (run speed 17-27 tiles/s [high]). Terrain that is flat or a cliff he flies over; water he crosses in one carpet hop.
- Extra tricks seen: a **blue chain/hook line** shot ahead at 695, 715-716, 731, 748, 755, 766 (a grappling hook or similar chain, thrown horizontally or diagonally: 5-6 times, each followed by a speed burst) [low-med]; **a pickaxe tap** to clear a ledge corner (708 pickaxe icon, 716 `寒霜棘` pickups) [low]; **dynamite blasts to cut through a crimson hill** at 741-744 (large blast then `猩红石块 (209)`, `手里剑 (10)`, `土块` pickups at 745-746) and bomb/dynamite pops at 723-725, 731-732, 753-758 (the damage numbers 130, 58, 65, 60, 6420 are on enemies) [med]; **a mushroom heal** (蘑菇 15 life) at 763 [high].

## 1. Timeline (video s; timer = s - 6.7)
| Video s | What | Speed (tiles/s, horizontal) | Conf |
|---|---|---|---|
| 647-665 | recall in the jungle, house work (the Dryad/Guide house at 660-668; `木平台` etc.): stationary (0 tiles/s) | 0 | high |
| 666-669 | leaves the house: 2.5-3 tiles/s (walking) | 3 | med |
| 670-681 | **runs east along the jungle surface** with the carpet; steady **15-27 tiles/s** (670: 14.8, 671: 20.5, 673: 27.3, 678: 24.4, 679: 19.2, 680: 24.0) | **~20** | med-high |
| 683-696 | surface forest then a **vine-covered cliff** (frames 696-698: green vines/ivy on the wall; he is hugging the cliff face and flying the carpet up it); 17-26 tiles/s on the flats (684-691), rising 10-15 tiles up the cliff at 685-686 and 694-696 (dy up 10-14 tiles/s) | 17-26 | med |
| 697-705 | snow biome, **carpet hover over valleys** (night, aurora): the sprite is high above ground in 699-705; low correlation, speed not quoted | ? (0-4 unreliable) | low |
| 706-708 | **the lake**: at 706 mid-air at the shore, **707 under water (breath bubbles 10/10)** next to the shore, 708 out of the water on the far shore with the pickaxe icon: the crossing takes **~2 s**; he does **not** swim strokes or build; it is a carpet hop that dips into the water at the end [low-med] | ? | low-med |
| 709-719 | frozen hills east; 709-715 dy up -1..-8 and dx 9-26 tiles/s (climbs the hillside with the carpet + hook line at 715/716); 713: 20.9, 715: 19.5, 716: 26.4 | **~19** | med |
| 720-744 | **crimson biome**: stationary spells at 720-722, 725-732, 738-744 with blasts and enemy hits (not traversal; he fights/farm Face Monsters/Blood Crawlers: `椎骨 (Vertebra)` pickups at 725 and 759; the 741-744 blasts open the hill) | 0 with bursts of 10-13 | med |
| 745-760 | digging through the crimson hill with blasts, then fast again: 747: 13.6, 748: 13.2, 749: 11.7, 757: 25.2, 760: 15.7 | 11-25 | med |
| 762-768 | desert/dungeon approach: 766: 11.9, 767: 25.9, 768: 25.6, 769: 16.1; blue hook line at 766; the dungeon facade appears at 769 | ~20 | med |
| 770-773 | arrives at the Old Man, summon at 773.5 (see `skeletron_trace/multi_run.md` §8) | | high |
Average over the clear stretches (670-696, 709-719, 745-769, ~60 s): **~18 tiles/s horizontal**. Total from 666 to 773 is **107 s**, of which ~45 s is moving at speed.

## 2. How to cross (what a careful bridge-builder wouldn't do)
- **Cliffs/chasms/valleys:** he flies the carpet over them (no rope, no platform, no stairs) at full run speed; the carpet's hover time is short, so he chains it with the **double jump from the bottle** (Cloud in a Bottle-type double jump; the sprite shows the jump puffs at 699-700, 712) and a **hook line** to re-attach and keep altitude [low-med: not seen frame-by-frame].
- **Water:** a lake at 706-708 is crossed in 1-2 s by gliding; he touches the water only at the last tile, then walks/flies out.
- **Ledges and hills:** he runs straight into them with the carpet's lift; when blocked he uses a **blast to cut the hill** (741-744) instead of walking around.
- **Enemies on the way** (crimson): he does not stop to fight except to clear the path (explosives + pickups), no damage text on the player (the numbers 130/58/65/60 are on enemies).

## 3. What to implement (campaign rollout)
1. **Equip the Flying Carpet and boots before the surface leg** (the carpet is the main traversal tool; its source is the 108 s pyramid chest, see `accessories/`).
2. **Do not build bridges on the surface**; use carpet + double jump + hook.
3. **One lake hop** at ~706 (snow biome). Dive the last tile, don't swim.
4. **Cut the crimson hill with 2-3 Dynamite** at ~741 rather than going around.
5. The measured steady speed is 17-27 tiles/s; a rollout's surface leg of ~600-700 tiles should take about 40 s of movement (plus 20 s of fights/pauses).

## 4. Unresolved
- The carpet's flight time per hop and the exact hop/jump pattern (each frame set is 1 s; the sprite is small; needs 0.25 s tracking of the bottle jump puffs).
- Whether the blue chain line is a Grappling Hook or another item (not in the hotbar reads I made).
- 48:12 traversal not studied.
