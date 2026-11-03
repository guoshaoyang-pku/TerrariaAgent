# The dungeon phase after Skeletron in the 48:12 WR (video 814–942 s)

Source: `videos/reference/classic_ml_sn0wmak3r_4812/video_1080.mp4` (run timer = video − ~20.7 s: 814 = 0:13:13, 942 = 0:15:21). Confidence: **[high]** HUD/inventory/overlay read, **[med]** frame reading, **[low]** inference. Frames in `frames/`; position trace `player_xy.csv` (camera tracking, ±10%, origin = the dungeon entrance at 814; + = right/down).

## Short answer: this is not a bones farm at a fixed spot
It is a **~2-minute dungeon run: free the Mechanic, loot gold chests with dungeon keys, fight twice, and finish with a skeleton pack that fills the Bone stack (0 → 31)**. He walks/flies deeper the whole time (about **385–460 tiles below the entrance**) and ends at a dungeon floor with a pack of skeleton enemies. Then he leaves by 小退 (942.0). Things he gains: Agile Muramasa, Recall Potions, Teleportation Potion, Healing Potions, Dynamite, a Magic Missile, Cobalt Shield (Furious?), Mechanic NPC, Bones.

## 1. Where / route
| Video s | Position (tiles from the entrance, + right/down) | What | Conf |
|---|---|---|---|
| 814 | 0, 0 | surface dungeon entrance, Skeletron just dead, **30/180** life; "heal" key at 814.2; **180/180 at 818** | high |
| 818 | 0, 0 | pickup lines: Dungeon Shelf ×2, Water Candle, Pink Brick Wall ×3, Healing Potion ×6, Dirt, **1 gold 33 silver 57 copper** (a dropped pile at the entrance; origin not read) | med |
| 820–852 | 0…+60, down to **+430 by 848** | **descends zig-zag corridors** (diagonal pink-brick shafts) in ~30 s; from 826 a **red flying carpet-like seat is under him** (space bursts, 816–833 and later), glowsticks thrown for light | med |
| **834.7** | +76, +263 | **RMB on the Bound Mechanic** ("受缚机械师 250/250"), shop panel open at 838 (Mechanic shop: nothing bought visible) | high |
| 852–864 | −8…+70, ~420–445 | corridors and rooms; hook bursts 853–860; "5 silver 82 copper", Rope(26) pickups | med |
| 864–870 | +70, 431–455 | **fight 1** (see §3), −31 life | high |
| 872–878 | +74, **493 (deepest)** | big blue-lit room with spike walls (red) and a row of blue orbs; Wood Platform ×3 placed (107 → 104, key 4 at 872.7); first **Bone pickup text 878** | med |
| 880–896 | 65…110, 474→408 | back up and right through corridors; hook bursts 877–899 | med |
| **898–930** | **+15…+30, 380–420** | **the chest area: one stretch of rooms with gold chests** (§4) | med |
| 924–940 | +0 → −80, 392 → 460 | drops to a lower dungeon floor ≈ 80 tiles left and 460 deep; fight 2 | med |
| 936–941 | −80, 446–460 | **final skeleton pack** (§3) | high |
| **942.0** | | 小退 (save-and-quit), see `../wof/reference.md` | high |

He does not hold a spot: he moves almost continuously, the only quasi-static stretch is **898–924** (±15 tiles). In/out route: **in** through the surface entrance (814–820), **out** by 小退 from the lower floor (no walk back).

## 2. Resources over time (hotbar slots 1–0 and inventory) [high]
| Video s | Life | Grenade (1) | Knives (3) | Platform (4) | Bomb (7) | Dynamite (8) | Recall (0) | Bones (inv) | Golden keys |
|---|---|---|---|---|---|---|---|---|---|
| 814 | 30 | 91 | 185 | 107 | 19 | 22 | 31 | 0 | 0 |
| 842 | 180 | 91 | 176 | 107 | 19 | 22 | 31 | 0 | 0 |
| 866 | 180 | 89 | 161 | 107 | 19 | 22 | 31 | – | – |
| 870 | 149 | 87 | 158 | 107 | 19 | 22 | – | – | – |
| 890 | 156 | 87 | 147 | 104 | 19 | 22 | 31 | 3 | 3 |
| 902 | 167 | 87 | 147 | 104 | 19 | 22 | 31 | 3 | 2 |
| 910 | 176 | 85 | 146 | 104 | 19 | 22 | – | 5 | 2 |
| 914 | 180 | 85 | (Muramasa) | 104 | 19 | 23 | 34 | – | – |
| 922 | 180 | 85 | Muramasa | 104 | 19 | 23 | 34 | 8 | 1 |
| 930 | 151 | 85 | Muramasa | 104 | 19 | 24 | ~37 | 17 | 0 |
| 938 | 152 | 85 | Muramasa | 104 | 21 | 24 | ~37 | 19 | – |
| 940.5 | ~172 | 85 | Muramasa | 104 | 21 | 24 | ~37 | 29 | – |
| **942** | **180** | 85 | Muramasa | 104 | 21 | 24 | ~37 | **31** | – |

- **Bones: 0 at 842, 3 at 890, 8 at 922, 17 at 930, 31 at 942.** About **22 of the 31 come in the last 20 s (922–942)**, 10 of them in 938–941 from the final pack (pickup texts "骨头 (2) / (5) / (12) / (14)").
- Throwing knives: 185 → 146 (**39 thrown**, mostly 822–890 while roaming), then replaced by the Muramasa in slot 3 at 914. Grenades: 6 thrown (91 → 85). Platforms: 3 placed. No dirt, torches or blocks placed to shape spawns **[high]**.
- Recall stack grew by 3 twice (the "回忆药水 (3)" pickups at 914 and 930): the units digit is hard to read, my earlier 29/30/31 readings in `../hell_house/spawn_teleports.md` may really be 3x; the −1 per drink is unaffected.

## 3. Enemies and hits
- **Fight 1 (865–870, ~+70/455 at the entrance side of a tall pink-brick room):** he throws **Grenades** down at something on the floor (89 → 87; damage numbers 66, 53, 64, 31, 18), standing mid-room; **−31 life at 867.6 (180 → 149)**; an enemy near the floor is a skeleton-type; type not individually readable **[low]**. Golden keys appear in the inventory by 890 (not there at 842): source not read; a Dungeon Slime-type drop is plausible **[low]**.
- **Fight 2 (926–929):** damage numbers 8, 18, 29, 22, 9 on a ledge by a chest, **−29 at 926.7 (180 → 151)**; chest open at 927.8.
- **Final pack (936–941.5):** he lands on a dungeon floor strip (about 40 tiles wide) with a spike row at its left, bookcases and a pile of green-glowing drops. **About 6–8 skeleton-type enemies** (green-tinted bony figures; green blobs = Cursed-skull-like drops/enemies) come from the **right** and from above in 3–4 s; he kills them with the **Agile Muramasa** (a blue crescent at 940.5) plus **Bomb/area hits** ("炸弹" pickup at 937.5, damage numbers 10–43 stacked, up to ~15 per frame); each kill drops bones and coins ("10 silver 20 copper" at 940.5, "12 silver 21 copper" at 941.5). **Hearts** are picked up (life 152 → 173 at 939 → 172 at 941 → 180 at 942). Pack arrival rate ≈ 8 kills in ~4 s. Enemy names are **not** readable at this resolution (they look like Angry Bones/Skeleton sprites, not Dark Casters).
- Life stays 149–180 after the fight-1 hit; **no hit below 149**.

## 4. Chests (RMB events + pickup texts) [high for times, med for contents]
| Video s | Event | Loot read |
|---|---|---|
| 834.7 | Bound Mechanic freed | the Mechanic joins the housing (shop 838) |
| 899.4–900.7 | chest 1 (**key used: keys 3 → 2**) | pickups at 902: Suspicious Looking Eye, Glowsticks (22), 1 gold, Healing Potion (5), Cobalt Shield (prefix "愤怒") |
| 911.1 | chest 2 (**key**, keys 2 → 1) | Torch, Healing Potion (5), 1 gold, **Recall Potion (3)**, **Dynamite**, **Agile Muramasa** (slot 3 from 914) |
| 916.8 | chest 3 (Gold Chest panel open at 918, no key) | 2 silver |
| 920.6 | RMB (chest/door) | nothing read |
| 927.8–928 | chest 4 (**last key**, keys 1 → 0) | **Teleportation Potion**, **Magic Missile**, Glowsticks (21), 2 silver 54 copper, **Recall Potion (3)**, Dynamite |
| 932.4–932.7 | chest 5 | 9 silver 36 copper |

So the chest area (**898–933**) is where the Muramasa, +3×2 Recall potions, +2 Dynamite (22 → 24), the Teleportation Potion and the Magic Missile come from; the number of keys (3) limits the locked chests.

## 5. Why he leaves
No bones target is displayed. He leaves **1 s after the last kill of the final pack** (941.5, bones 31), with life 180/180 and all chests used; 小退 at 942.0 is the planned relocation to the hell bed (`../wof/reference.md`). Time spent in the dungeon: 814 → 942 = **128 s**.

## 6. What a clone needs (shortest read)
1. Enter at the surface dungeon entrance with ≥150 life items ready; descend ~400+ tiles (carpet/hook/glowsticks).
2. Free the Bound Mechanic on the way (~834).
3. Get **3 Golden Keys** (source unknown) and open 3 locked + 2 gold chests in one stretch at ~380–420 tiles below the entrance (Muramasa, recall potions, Dynamite, Teleportation Potion).
4. Fight the skeleton pack on the lower floor (~460 deep, ~80 tiles left of the entrance column) with the Muramasa and Bombs for **bones (≈ 31 total)**, then 小退.
5. Weapons: 39 throwing knives, 6 grenades, Muramasa; no blocks/torches; hits taken **−31 and −29** only.

## 7. Not read / open
Enemy species per kill, the source of the Golden Keys and the 818 loot pile, what the Mechanic shop sold, what the red seat is (carpet?), the exact depth (camera integration drift), what the Bones are for in the plan, and whether the Teleportation Potion is used later.
