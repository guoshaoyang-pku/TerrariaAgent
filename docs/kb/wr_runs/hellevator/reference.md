> CORRECTION (see `per_stick_481_513.md`): the "falls 2-3 tiles above each blast" reading below is wrong. No blast is visible on screen; the sticks fall away below him and blow off screen. He stays about one fuse of descent ahead of the blast front, braked by the Flying Carpet.

# Hellevator in the 46:32 WR (Sn0wMak3r, v1.4.5.8, 1080p60): dynamite down a shaft, video 470-557 s

Source: `videos/reference/classic_ml_sn0wmak3r_4632/video_1080.mp4` (not in git). Run timer = video s - 6.7 s (video 470 = 7:03.3, 557 = 8:30). Frames: `hellevator/frames/` (`4632_025s_*` = 0.25 s crops around the player, `4632_1s_gs_*` = 1 s game view, `4632_hotbar_life_hs_*` = hotbar slot counts and life per second). Conf: **[high]** read from HUD numbers, **[med]** clear frame, **[low]** interpretation. Full 0.25 s coverage only for 478-484; the rest is 1 s frames plus 1 s counters.

## Short answer
- **Technique confirmed, with a correction.** He **throws one lit Dynamite straight down from his hand about once per second while falling, and falls behind the sticks.** A stick leaves the hand, falls below him with a spark trail, blows up a few tiles ahead/below, and he drops into the hole it makes. It is **not a stack of sticks all released together** and he never waits stationary for a blast. "雨落 + 雷管" fits only in the sense that a vertical line of fuse sparks rains down the shaft ahead of the player [med].
- **Rate: 86 Dynamite at 471 -> 8 at 557 = 78 sticks in 86 s = 0.9 per second [high]**, 1.0-1.5 /s in the dense stretches (81 -> 66 over 480-493: 15 in 13 s). He never switches off Dynamite except to loot, swap to Glowsticks/Flares, and place a few Bombs (slot 7 Bomb 25 -> 22 in the whole run, 3 bombs).
- **Damage: none. Life 100/100 -> 120/120 (a Life Crystal at 482 and 534-546 hearts), never below.** No enemy attacked him in the shaft.

## 1. Start (video 470-482)
| Video s | Event | Conf |
|---|---|---|
| 470-476 | on the surface NPC house (the platform house of `../surface_house/reference.md`), at the **right end of the building's floor next to the open alcove**; Piggy Bank / chest open at 470-472 (stores) then closes; slot 8 swaps from a gem to Dynamite at 470-471 | med |
| 473-477 | Life-Wood bed/dresser placed (tooltips `生命木床`, `生命木梳妆台`) as house furniture; `巨大 铜镐` selected at 475 | med |
| 478.0-479.75 | **first sticks:** he stands at the right edge of the platform, throws a stick straight down onto the ground/rope column beside the house at 478.25 (red stick with a spark trail below him), second at 479.0, third at 479.5; each stick falls about 6-8 tiles (0.4 s) to the grass | med |
| 480.0-480.75 | **he steps off the platform and falls with the stick** (he is beside the rope, ~8 tiles above the grass; from here he is falling in every frame) | med |
| 481-482 | lands the blast zone at the lip of the **natural chasm** east of the house (a grass-topped cleft about 5 tiles wide: grass lip left and right, sand and stone below), then drops into the open air of the cleft; first pickups `土块 (13)` at 482.25 are blown dirt from the first blasts [med] |
So he does **not dig a pit**. The "hellevator" start is a **natural cave/chasm next to the house** (the 446-s explosion at the surface in the overview was the earlier blast on its edge); the shaft below is cut by stick blasts through dirt, stone, mud and sand.

## 2. Falling (482-549)
- **Shaft width:** the cut is **about 5 tiles wide** at 481-486 (the player is 2 wide; walls are ~1.5 player widths away on both sides) and stays 4-6 wide through the dirt; later frames at 500-513 show the dark shaft about as wide as the lit area (4-6 tiles) [low-med]. It is vertical: the camera stays centred on a shaft with walls on both sides, no lateral digging.
- **Where he stands relative to the hole:** **in the hole, falling, 2-3 tiles above the active blast, at screen centre, facing left/right alternately**; the throw is made while falling (the sprite is in the fall pose with the arm out, red cape trailing up) [med].
- **Release:** a single stick each throw, thrown nearly straight down (slightly lateral); sparks mark each stick's path. In 0.25 s frames at 481.75-483.75 there is one stick per throw, at 0.75-1 s spacing [med]. The cadence in the counter: counts drop **1-2 per second** in 480-499 (81, 81, 80, 79, 78, 77, 75, 74, 73, 71, 70, 68, 67, 66, 64, 63, 62, 60, 59, 58) [high].
- **Fall with or wait?** **Falls with the sticks.** The sticks fall faster than a stationary player's terminal fall? No: the stick and the player fall at the same speed; the fuse (about 3 s for Dynamite here? see §4) and the stick's fall speed put the blast about 3-6 tiles below the player when it goes off, so he arrives at the crater as the rubble clears and picks up the dropped tiles on the way (pickups `土块`, `石块 (33)`, `铂金矿`, `锡矿`, `紫晶`, `泥块` appear as text every 1-2 s) [med].
- **Per stick:** the stack counts of Stone Block rise 33 -> 84 -> 258 over 483-517 (the stone you pick up by falling through blasts). Exact rows per stick is not readable (each pop-up is a running total, not a delta), but the shaft descends at **roughly 1 stick = 3-5 rows of 5 tiles** [low] (the sticks per row can't be counted from the frames).

## 3. Obstacles
| Video s | Obstacle | What he does | Conf |
|---|---|---|---|
| 482-499 | dirt/stone | nothing special: sticks one per second, no pickaxe use (the pickaxe is only selected at 475 for the house) | high |
| 500-505 | cave, gold chest on a ledge | switches to Glowsticks (slot 35, 48 -> 45) at 500-501, opens a **Gold Chest** (`金箱`) at 502, takes loot (`照明弹 34`, `小丑之箭 34`, `铂金锭 6`, `夜猫子药水`, `火把 25`, **`雷管`**, 2 gold) at 503: the chest gives him Dynamite (58 -> 58 after the throw count dips to 51) | high |
| 505-513 | stone | sticks continue; counts 56 -> 47; `铂金矿`, `锡矿`, `紫晶` (ores blasted open) | high |
| 514-517 | mud/loot area | inventory opened at 514-517 (rearranging: Dynamite 47 -> 40 -> 44); a green jar/pot lit at 515-517 | med |
| 518 | | two blasts in a row (sparks + dirt cloud) | med |
| 519-523 | wooden cabin with a **second Gold Chest** (`金箱`, 2 gold 2 silver 51 copper, `蛛网`, `板条墙`) | lands on it, loots at 521-523 (swaps items: Glowstick `荧光棒 (21)`, `泰拉哥特式`?) | med |
| 523-533 | **water pool** (breath bubbles 523-533) | **does not build or swim a path**: keeps throwing sticks into/through the water; the blasts clear the water by displacing it? (the water drains as the cut proceeds); breath bubbles drop to ~7 of 10 at 531-532 (a loss of ~3 bubbles of 10) and refill at 533; no drowning damage | med |
| 534 | `生命水晶` pickup (a Life Crystal drops from blasted loot) and `生命水晶` again at 546; he eats them? life stays 120 | med |
| 535-541 | lava-glow cave (red light at 535-541) | lava on the right in frames 529-541 (red wash); sticks continue, he stays in the shaft centre and falls past it; **no lava contact** (life 120) | med |
| 542-543 | big blast (the orange sparks cloud) into a cavern | | med |
| 544-549 | ore cavern (Obsidian/mud) | 544-545: breaks a **wooden/herb pot** (`木材`, `板条墙 (46)`, `铁矿`, `2 银`) | med |
At **545** the Pickaxe appears under the cursor (a mining pickaxe is held for a second); this is the moment he stops the throw-down loop for the lava cavern.

## 4. Bombs vs Dynamite
- **He uses Dynamite throughout** and only a few **Bombs**: slot 7 (Bomb) goes 25 -> 24 (523) -> 23 (529) -> 22 (530) -> 22 until 557: **3 bombs total** (one in the water cabin area 523, one at 529, one at 530), used to blow a side nook/loot jar, not for the shaft [high counts, low what for].
- **No grenades** thrown in this stretch (slot 1 Grenade 110 flat).
- Dynamite is the main tool until **557** (count 8). From 557 to 613 he continues with the **pickaxe + ropes + the last bombs** (see `../hell_row/reference.md` §1), no Dynamite counts in slot 8 (empty at 600).

## 5. Time and totals
| | |
|---|---|
| start of shaft (first stick) | video 478.25 (timer 7:31) |
| last Dynamite use | video ~557 (timer 8:30) |
| time falling with sticks | ~79 s for **78 sticks** (+ about 6-8 from the chest) |
| life | 100 -> 120/120 (a Life Crystal between 481 and 483, text `生命水晶` at 534/546) never damaged |
| hell arrival | 613 (see hell_row), i.e. **~135 s from the first stick to hell** (the user's "~129 s") |

## 6. Rules for the campaign
1. Throw Dynamite **down, from the hand, while falling, about 1 per second** (0.7-1.5 s). Do not stack them.
2. Keep falling; don't wait for blasts. Stay at the shaft centre of a 5-wide cut; the shaft is vertical.
3. Don't build a bridge over water in the shaft; keep the cadence through water and loot the two gold chests on the way (Dynamite refill + coins) only when they sit on the line (502-505 and 521-523, each ~3 s).
4. Bombs are an extra for side loot (3 in total); Dynamite does the descent.
5. 78 sticks is the budget for ~80 s of shaft; the user's "雨落" idea (many sticks released at once ahead) is **not what he does**; releasing them one by one costs the same sticks per tile but keeps him out of the blast radius (a stick lands 3-6 tiles below him).

## 7. Unresolved
- Blast radius per stick in rows [low]; the exact fuse time (sticks in the frames fall ~0.4 s between the hand and the first blast, which would put the fuse near 3 s at the fall speed: not measured).
- Whether the 5-tile-wide cleft at 481 is purely natural: the grass lip at both sides looks natural; the earlier 446-s blast at the surface edge may have widened it.
- Depth in tiles of the full shaft: not measured (no depth readout in the view).
