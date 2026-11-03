# Hell arrival and hell house in the 48:12 WR (Sn0wMak3r, v1.4.4.9, 1080p60)

Source: `videos/reference/classic_ml_sn0wmak3r_4812/video_1080.mp4`. Times are video seconds; the run timer reads video − ~19 s in this stretch (video 546.0 = 0:08:47.3, video 626.5 = 0:10:07.3). Positions are tiles relative to the player at video 556 s (inside the shaft; +x right, +y down), from camera tracking, about ±5 %. Confidence: **[high]** read from HUD/overlay, **[med]** clear key frame, **[low]** interpretation. Pictures are in `frames/`.

## Short answer
The "hell house" is **a spawn box, not a valid NPC house**: a dirt-block ring about 6 wide × 5 tall, one torch, a workbench, a bed (the game prints "spawn point set"), a door, on a wood platform hung off a rope on the far west cliff of the hell cave, about 120 tiles west of the hellevator landing, built in about 14 s and left by Recall. Between the landing and the box he lays a 1-block-thick **dirt bridge** westward. **There is no cover built at the landing**; **the box is later NPC-valid** (an NPC moves in by 944 s and is burned there to summon the Wall: see `../wof/reference.md`); he takes 2 hits in hell (fire projectile, then a small fire creature) and ends at 59–77 / 120 life.

## 1. State at hell arrival (video 556–566 s, timer ~8:57–9:07)
| | |
|---|---|
| life | **120 / 120 [high]** (100 until ~410 s, 120 from ~480 s: one crystal eaten) |
| armor | **none**: head, body and legs slots are the empty placeholders (`frames/10_equipment_556.jpg`) **[high]** |
| accessories | 3 filled: green boot with a wing (Hermes/Flurry-type boots), a red scroll-like item with yellow stripes, a green necklace with a pink gem; 3 other accessory slots empty **[med; names not certain]** |
| weapons | no gun or sword in the hotbar. Throwing weapons only: Grenade ×116 → 112 (slot 1), Bomb ×14 (slot 7), Throwing Knife ×194 (slot 3, per the later tooltip), Dynamite (slot 8 earlier, see below); Copper Pickaxe slot 2 **[high]** |
| hotbar at 556 | 1 Grenade 116, 2 Copper Pickaxe, 3 Throwing Knife 194, 4 Wood Platform 116, 5 **Dirt Block 1904**, 6 **Rope 505**, 7 Bomb 14, 8 obsidian-like stack 46 (dynamite swapped out), 9 **Bed**, 0 Recall Potion ×29 **[high counts]** |
| potions/inventory | Recall ×29, 2 Lesser-Healing-type potions, orange and several other single potions, 2 Heart-type potions, 4 Life Crystals still uneaten, Bottle ×43, Water Bottle ×16, Torch ×51, Glowstick ×126, Stone ×1993, Minecart Track ×23, Chest, Campfire, Chandelier, Anvil, ammo: Arrows ×272 and ×38, 2 blue arrows (inventory grid, `frames/09_inventory_556.jpg`) |
| coins | silver ×7, copper ×8 (very little money) **[med]** |
| dynamite | slot 8 held **Dynamite 91 at 400 s, 87 at 410 s, 28 at 540 s**: the hellevator ate ~59 sticks; at 545 s slot 8 becomes the stack of 46 (obsidian-like) and the 28 dynamite stay in the inventory; 44 in slot 8 again from 655 s (after the shop visit) **[high counts, med interpretation]** |
| buffs | none visible as icons in the strip |

## 2. Timeline from landing to the spawn box (video s)
| Video s | Timer | What | Conf |
|---|---|---|---|
| 540–545 | 8:44 | enters the lava-lined cavern layer; bombs 29 → 24 (545) → 16 (550) → 14 (555): ~15 bombs spent clearing the last 15 tiles; Obsidian/bridge material set to slot 8 | high |
| 551–558 | 8:52–8:59 | descends a vertical 3–4-wide shaft **with water** (breath bubbles on screen) **[med]**; blasts through the hell ceiling at **559.0** (grenades 117 → 112 in 556–566) | med |
| 560–566 | 9:00–9:07 | lands on the roof of the first obsidian-brick ruin (a 6-wide, 5-tall tower), life 120/120, nothing attacking | high |
| 566–578 | 9:07–9:20 | **bridge phase 1**: Dirt Block 1917 → 1893 → 1881 → 1855 (-62 by 580). Lays a one-block-thick dirt line **westward** (leftwards) off the ruin roof and then continues, stepping down 1–2 blocks at each ledge; cursor with yellow placement preview, walks on the new blocks (`02_bridge_start_566-579.jpg`) | high |
| 582.5 | 9:23 | **hit 1** (see §3) | high |
| 590–615 | 9:31–9:56 | bridge continues; at 589.7 a hook swing up to a ceiling, crossing a stone arch; second obsidian ruin ahead. Dirt 1822 (590) → 1798 (600) → 1783 (610) → 1771 (615): ~25 blocks per 10 s, **a 1-wide bridge that follows the terrain at 3–4 tiles/s** | high |
| 598–606 | 9:40 | "Furnace", "Stone (20)" tooltips and Obsidian 46 → 26 (-20 at 600–605): obsidian made/used when the bridge meets lava: **[low]** | low |
| 610–619 | 9:50–10:00 | breaks pots/loot in the second ruin (pickups "2 silver 6 copper", "Hellstone Brick (3)", heart +20 at 620) | med |
| 616.7 | 9:58 | **hit 2** (see §3) | high |
| 620–623 | 10:01–10:04 | last stretch of dirt bridge to the west cliff (dirt 1768 (620) → 1756 (625)) | high |
| 623.9–626.5 | 10:05–10:07 | **climbs a rope** he places straight up the west wall (Rope 505 → 495: 10 blocks) next to a lava-fall; places a wood platform on top (Platforms 116 → 112 → 106) | high |
| 627.8–631.5 | 10:09–10:12 | **walls**: builds a dirt-block ring ~6 wide × 5 tall on the platform, the left wall and the top first (an open "C" at 627.8–629.1), the right wall closes at ~631 (`05_rope_and_frame_620-630.jpg`); torch inside at 629.1 | high |
| 630.4–631.5 | 10:11 | a Hellbat (40 HP bar) arrives; a Grenade explosion (128 damage number at 631.5) kills it; Grenade 107 → 106 | high |
| 632.8–634.1 | 10:13–10:15 | places the **bed** on the right side of the ring; **"spawn point set"** message at 634.1 and 638 (bottom-left text) | high |
| 635.4–636.7 | 10:16–10:18 | **workbench** tooltip then placed inside on the left; Wood Door selected (slot 9) at 636.7 | high |
| 638–641.9 | 10:19–10:23 | a banner/painting-type decor goes on the left wall (639.3), door placed (slot 9 = door at 640), pickaxe used to open a gap on the top (640.6–641.9) | med |
| ~641.5 | 10:22 | **Recall Potion** (slot 0 29 → 28) | high |
| 642 | 10:23 | back on the surface at the spawn house, NPC shop dialog open (which NPC is not readable); life 80/120 | high |

House, from first wall block (627.8) to recall (~641.5): **~14 s**; from landing (560) to recall: **~82 s**; from the first bridge block (566) to the box: **~62 s**. "Roof on" is the top row of the ring (closed by ~631); "door" at ~640; there is **no valid-housing state**: no background walls, no chair; the sole function is the spawn point (the message at 634.1) **[med]**.

Materials used **[high counts]**: Dirt Block 1904 → 1734 (−170: bridge + ring), Wood Platform 116 → 106, Rope 505 → 495, plus a Bed, Workbench, Torch, Door (each 1), Grenades 117 → 106 (−11: ~10 spent in hell), Bombs 29 → 14 (earlier), no dynamite in hell.

## 3. Hits taken in hell (life every 0.5 s: `frames/11_life_series_556-643.jpg`)
| Video s | Damage | Source | What he did |
|---|---|---|---|
| none before 582 s | | 22 s with no damage after landing | |
| **582.5** | **−24 immediately, then −2 per 0.5 s until 589.5** (96 → 69, so −51 in total) **[high]** | a **fire projectile** (a stream of flame sparks) flying in from the left along the bridge at head height; the pink "24" damage number appears at 582.75; the following drain is the **On Fire!** debuff **[med; likely a Fire Imp burning sphere]** | he had thrown a bomb at an enemy at the bridge's east end at 582.3 (52/51 damage numbers); keeps walking and placing dirt, no reaction |
| 589.5–616.5 | none; life regenerates 69 → 79 | | |
| **616.7** | **−32 (79 → 47)** **[high]** | a **small fire creature in the second ruin** (orange body with a green health bar, appears at 617.0 at the left of the screen; pink "33" at 617.5) **[low: Lava Slime or Fire Imp]** | kills it with a Grenade/Bomb explosion at 618.0 (damage numbers on screen) while picking "Hellstone Brick (3)"; heart drop **+20 at 619.5** |
| 619.5–641 | none; life 67 → 77 | | |

Nothing else hits him in hell (no lava damage, no falls). He never drinks a potion or heals in hell. Minimum life **47 / 120** (at 617.5), arrival at the surface 80/120.

Avoidance and cover: **none built**. He keeps moving, throws Grenades/Bombs at anything that comes within ~10 tiles, and relies on the 1-wide bridge staying 3–4 tiles above the lava. No cover is placed first; the lava sea is 10+ tiles below the bridge in most frames, and he never builds a wall against the projectile.

## 4. Geometry: where the box sits
(Camera tracking from 556 s; origin = the player in the shaft at 556 s.)
- **Landing**: the roof of the first ruin at (+21, +41) at 566 s, after a 41-tile fall from the shaft; the water-filled shaft column hangs above it.
- **Bridge**: runs **west** at y ≈ +40…+46 for **≈ 120 tiles** (x from +37 at 570 s to −85 at 615 s and −98 at 622 s), with 1–2-tile steps; it passes through the second ruin at x ≈ −85.
- **Box**: at (−99, +31) at 630–642 s, i.e. **~120 tiles west of the landing and ~10 tiles above the bridge level**, on a wood platform at the top of a 15-tile rope against the **west cliff**, with a lava-fall 3–5 tiles to its left at x ≈ −102…−104 and the **lava sea 10–20 tiles below** to the south (the orange glow in `06_bed_bench_door_631-642.jpg`).
- The lava lake is south of the bridge the whole way; the bridge height is chosen so that lava stays 10+ tiles below; the box is above it and out of the fall line of the lava-fall.

## 5. What a clone needs
1. Arrive with 120 life, no armor, Grenades ~110, Bombs ≥ 14, Dirt ≥ 200, Rope ≥ 10, Wood Platforms ≥ 10, Bed, Torch, Workbench, Door, Recall Potion (the stack of 29 is far more than needed).
2. Land on the first ruin roof; lay a 1-wide dirt line west following the terrain; throw an explosive at anything within ~10 tiles.
3. At the west cliff: rope up 10 tiles, 1 platform, dirt ring 6×5, torch, bed, bench, door; confirm the "spawn point set" message; Recall.
4. Expect two hits (−24 +burn, −32): 120 → 47 minimum; do not plan on armor.

## 6. Uncertain / not read
Exact item names of the three accessories; the fire creature type; whether the 46-stack in slot 8 is Obsidian (it fell by 20 around 600–605 s); coin balances (silver ×7 only); armor/potion buffs (none shown).
