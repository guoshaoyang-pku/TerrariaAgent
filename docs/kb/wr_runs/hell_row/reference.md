# Hell leg in the 46:32 WR (Sn0wMak3r, v1.4.5.8, 1080p60): landing to recall

Source: `videos/reference/classic_ml_sn0wmak3r_4632/video_1080.mp4` (not in git). Video s; run timer = video s - 6.7 s here (video 554 = 8:57, 614 = 9:57.3, 647 = 10:30). Frames at 1 s in `hell_row/frames/` (1 s sheets of the game view; `4632_hotbar_life_*` = hotbar slot counts and life text per second, 600-647). Conf: **[high]** read from HUD numbers, **[med]** clear frame, **[low]** interpretation. This is the **46:32 run**, not the 48:12 route in `../hell_house/reference.md`; the two differ.

## Short answer
- **The hell leg is 33 s: lands at video 613-614 (timer 9:57), recall at 647 (10:30).** Life **120/120 the whole time [high]**: no hit at all in hell, no healing item used, no enemy seen attacking in any 1 s frame [med].
- **He does not fight, dodge or throw anything in hell.** He builds a 1-block-thick **dirt bridge** eastward (right) off the first ruin roof and runs on it; no enemy ever reaches him because the leg is short and he is above the cave floor; the bridge is the only action.
- **One 25-tile build at the end: the box** (a small wood house on a rope/platform stilt, with a **door**, bed/workbench, one chair) built 636-646 at the end of the bridge, then Recall (647 = jungle surface).

## 1. Before the bridge, 554-613 (not hell proper: stone cavern, ore, then the lava-rimmed ash cavern)
| Video s | Timer | What | Conf |
|---|---|---|---|
| 554-561 | 8:57-9:04 | descending a vertical shaft with Breath bubbles (water) ; lava pools beside it; dirt/stone pickups | med |
| 562-577 | 9:05-9:20 | cave with ore; blasts through blocks (flashes 574-577, dirt/mud pickups, `矿车轨道 (8)`), no enemy | med |
| 578-593 | 9:21-9:36 | digs down past red lava pools with the pickaxe, laying rope; pickups of Obsidian (`黑曜石`), mud, cobweb; lava pools are left and right of the shaft, never touched | med |
| 594-605 | 9:37-9:48 | bombs / explosions at 602-604 (damage number 50), `黑曜石 (46)` stack, mud shaft with red ash | med |
| 606-612 | 9:49-9:55 | final ash/obsidian shaft, rope (`绳 (10)`), many pickups (`铂金矿`, `锡矿`, `泥沙块`); a breath bar again at 607-608 (a water pocket) | med |
| **613** | **9:56** | exits the roof of hell into the open hell cave (big dark-red backdrop) | high |
Life at 600: 110/120, regenerating +1/s to 120 by 608 [high] (the earlier loss is before 600; not examined). Hotbar at 600-610: 1 Grenade 109-110, 2 Pickaxe, 3 Throwing Knife 152, 4 Wood Platform 57, 5 Wood-like stack 54 at 600 (then the dirt slot), 6 Rope 194 -> 264, 7 Bomb 3 -> 2 -> gone at 606, 9 vine/rope-like item, 0 potion [high].

## 2. The bridge, 614-632 (timer 9:57-10:15)
**Direction: east (the player moves right; the ruin passes to the left).** Build trace from the Dirt Block slot (slot 5):
| Video s | Dirt Block count | Notes |
|---|---|---|
| 616 | 50 -> (swap) | picks up the pickaxe (slot 2) at 616-617, mines a ledge corner |
| 617 | 1547 | bridge starts: standing on the roof of the first ruin (a 6 wide x 5 tall obsidian-brick tower with chandeliers), first dirt placed at 616.5 |
| 618 | 1542 | -5 |
| 619 | 1538 | -4 |
| 620 | 1533 | -5 |
| 621 | 1526 | -7 |
| 622 | 1520 | -6 |
| 623 | 1515 | -5 |
| 624 | 1513 | -2 (picks up loot from the ruin: `狱炎箭 (15)`, 2 silver 84 copper) |
| 625 | 1505 | -8 |
| 626 | 1498 | -7 |
| 627 | 1490 | -8 |
| 628 | 1483 | -7 |
| 629 | 1475 | -8 |
| 630 | 1468 | -7 |
| 631 | 1467 | -1; he switches to the **Rope** (slot 6, 264 -> 252) |
| 632 | 1467 | rope placed straight down/up (12 ropes: 264 -> 252) |
- **Cadence:** **~5-8 dirt blocks per second, i.e. about 6.5 tiles per second** (= **1.5 s per 10 tiles**) on the flat stretch 625-630; the whole bridge 616.5-631 = **80 blocks in 14.5 s = 5.5 /s** [high, from the counts]. The bridge is **one block thick**, follows the terrain by stepping up or down one block when it meets a ledge or a ruin roof (frames 618-630: it runs on top of the ruins at the same height, stepping up at the second ruin at 622 and down after it at 626-630) [med].
- **Height above lava:** the bridge is at the level of the ruin roofs; the red lava glow is a band 10-20 tiles below it in the frames, and lava falls (orange columns) run vertically next to it at 614-622 (the bridge passes 5+ tiles to the side of them) [low]; **it never touches lava and never dips to the lava level**. 
- **How far ahead:** he places the next block at the cursor about **3-4 tiles ahead** of the player (the yellow placement preview is a few tiles right of him in every frame 618-632) and walks onto it; no gap is ever left open behind or in front [med].
- **Ruins:** two obsidian-brick ruins are passed (first at 614-620, second at 622-632 with a purple-lit interior, glowing red lights); he does not enter them (the pickups at 624 are from loot lying on the roof / in a pot) [low].
- Life during the bridge: 120/120, 1 s resolution, no flash of damage [high].

## 3. The box, 633-646
| Video s | What | Conf |
|---|---|---|
| 632-633 | rope hung beneath the end of the bridge, `木平台` (slot 4, 57 -> 52): platform on a rope ladder at the bridge's end, climbs the rope | high |
| 634-636 | dirt (1461 -> 1450) placed as the box floor/walls ~11 blocks; platform 50 | med |
| 636-641 | dirt 1450 -> 1445 more; picks `木平台`, `工作台` (Workbench), `木椅` (chair) tooltips: Workbench + Wood Chair placed inside a roughly 5-wide, 4-tall frame, a torch (the yellow flame in 641-646 frames) | med |
| 642 | **door picked up** (slot 7 becomes the Wood Door); 643-644 door placed (slot count -1); dirt 1444 -> 1440 | high |
| 644-646 | bed placed / spawn set (the box ends with the bed and a torch inside, door shut); 646 the cursor is at the top, `空闲` | med |
| 647 | **Recall** (video 647: jungle surface, a house) | high |
Box time: 633 -> 646 = **~13 s** (the 48:12 box was 14 s). It is **not built at the landing**; it is the end of the bridge, 33 tiles (16 s of bridge * 6.5/s ~ 100 tiles) east of the landing.

## 4. Enemies and reactions
- **None seen.** In every 1 s frame 613-647 no hell enemy (no imp, no lava slime, no demon, no fire sprite) is on screen, life is 120/120 from 608 on, and the numbers pop-up (damage text) never appears near the player. The earlier shaft (554-612) has no enemies in view either; the only damage text is `50` at 604 (an explosion on the bomb hit on a block, not on him).
- Reason (my reading): the bridge sits high in the cave and the leg is only 33 s, so hell spawns do not arrive; he never stops moving until the box.
- So there is **nothing to dodge, throw at or ignore**; the campaign's `hl_row` should expect **no combat if the route stays this short** and plan the bridge as a straight-line build at **5.5 blocks/s (80 blocks in 14.5 s)** plus a **13 s box**.

## 5. What differs from the 48:12 hell leg (`../hell_house/reference.md`)
| | 48:12 | 46:32 |
|---|---|---|
| direction | west (cliff + rope) | **east** |
| time in hell | 546-626 = ~80 s (descent shaft + bridge 566-623 + rope climb) | **33 s** (614-647) |
| damage taken | 2 hits (fire projectile 582.5, small fire creature 616.7), life 59-77/120 | **0 hits, 120/120** |
| bridge speed | ~25 blocks per 10 s (2.5 /s) | **~55 per 10 s (5.5 /s)** |
| the box | on a rope/platform on the west cliff, 14 s | on a rope/platform stilt at the end of the bridge, **13 s**, **with a door** |
| life | 120 (one crystal eaten) | 120 |
| armor | none | not checked; the screen shows no armor equipment in the strip |

## 6. Unresolved
- Exact tile length of the bridge (dirt count 1547 -> 1461 = 86 blocks, plus the box 21 = 107; matches ~100 tiles) [med]; exact y relative to the lava floor [low]; whether any enemy spawned off-screen [low].
- What happened to the 10 life lost before 600 and the first 40 s of the shaft (554-600): not read frame by frame.
