# Wall of Flesh in the 48:12 WR (Sn0wMak3r, v1.4.4.9, 1080p60)

Source: `videos/reference/classic_ml_sn0wmak3r_4812/video_1080.mp4`. Times are video seconds; the run timer is video − ~19 s here (video 969.4 = 0:15:50.3). Confidence: **[high]** HUD/overlay, **[med]** clear frame, **[low]** interpretation. Pictures in `frames/`. This continues `../hell_house/reference.md` (the spawn box at video 627–642 s).

> **Correction (see `fight_kinematics.md`):** he does not stand on the 34-block row. He runs ~175 tiles right along a long pre-existing platform bridge while throwing (26 sticks every 0.73 s, fuse ~3.3 s), and the Wall never gets closer than ~33 tiles.

## Short answer
1. **Back to hell:** after the dungeon (Skeletron 786–814, bones farming 818–940), he **save-and-quits (小退) at 942.5 from inside the dungeon**, reloads at 944.2 **in the hell spawn box** (bed spawn), recalls to the surface house at 945.8 (shop visit 946–968), then **recalls again at ~969 and arrives in the box at 969.5**. No death, no second descent, no 大退.
2. **Summon:** he **kills the NPC living in the box by pouring lava on it**: an empty-bucket tooltip (空桶) after the pour, an NPC named "Marty 209/250" burning in the box at 970.15–970.6 (the Guide's name tag; the NPC type is not readable). No Voodoo Doll is used and none is visible.
3. **Arena:** a dirt row about 34 blocks long laid below the box (dirt 1720 → 1686 between 970.75 and 976.0) plus a short end wall; he stands on it, with a lava fall to its right, and **the boss reaches him from the left**.
4. **Fight:** thrown Dynamite only, **26 sticks (108 → 82) between 979.6 and ~1000**, boss HP 8000 → 0, **no damage taken (180/180 throughout)**; the Wall's HP first drops at 983.4 and it dies at ~1000.3, i.e. **~29 s after the summon (~971.5)**.

## 1. From the Recall at 641.5 to the box again
| Video s | Timer | Event | Conf |
|---|---|---|---|
| 641.5–642 | 10:22 | Recall from the box, arrives at the surface spawn house, an NPC shop dialog open | high |
| 642–~730 | | shop, then to the dungeon (crimson, minecart): see `../skeletron_trace/` | high |
| 786.2 | 12:45 | summons Skeletron; killed ~814.5 | high |
| 818–940 | 13:20–15:20 | **correction**: not a fixed bone farm; a dungeon loot run (Mechanic, 5 chests, Muramasa) ending with a skeleton pack (bones 0 → 31); life 149–180; see `../dungeon_loot/reference.md` | high |
| **942.0–943.5** | **15:21** | **save-and-quit (小退)**: "Saving world data 84%", then the title screen and "Settling liquids 3%" tip screens (`01_smallquit_942-947.jpg`) | high |
| **944.2** | **15:23.5** | in the game again **inside the hell spawn box** (bed spawn, same box as 630–642 s) with the Guide/NPC standing inside | high |
| 945.0–945.8 | 15:24.7 | uses Recall at the box (black screen at 945.8) | high |
| 946.2 | 15:25.5 | on the surface spawn house, which has 4 NPCs standing on its floor | high |
| 946–968 | 15:25–15:47 | shop and inventory work at the house (shop grids at 948–958, an NPC dialog at 946 and 962); no longer than 22 s; he leaves with **Dynamite ×108** in slot 8 (it was 44 at 655 s) and Grenade ×85, Bomb ×21, Dirt ×1720, Rope/Platforms unchanged | high counts; purchases not itemised |
| 968.5–969.4 | 15:48 | second Recall; black screen | high |
| **969.5** | 15:50 | **arrives in the hell box**, health 180/180 | high |

So 小退 is used **once, from the dungeon**, to relocate to the hell bed (the spawn point set at 634) without spending a Recall; the two Recalls then shuttle surface ⇄ box. This agrees with the Recall comment on benshapiro's run ("recalling to both the bed in hell and the beginning spawn point").

> **Teleport mechanics:** see `../hell_house/spawn_teleports.md`: every potion/reload destination in this section is explained there (room-validity check of the box bed, chimney door).

## 2. How the Wall is summoned
(`03_lava_pour_on_guide_969.4-971.1.jpg`, `02_surface_shop_966-971.jpg`)
- At 969.55 the box (about 6 × 5 tiles, hanging on the rope from the west cliff) contains an NPC (orange hair, standing on the left half) and the bed on the right half **[med]**. Cyan sparkles from the arrival teleport cover the bed.
- 969.7–970.15: he holds a **Lava Bucket**, aims at the box's floor next to the NPC and pours: orange lava appears in the box's left half (969.85–970.3) **[med]**; the tooltip after the pour is **空桶 (Empty Bucket)** at 970.5 **[high]**.
- 970.15–970.6: the NPC's name tag "**Marty 209/250**" then "208/250"; red damage numbers (41); a speech bubble; it burns inside the box.
- By 970.75 the NPC and the lava are gone (box shown only as a fire and a health bar), and **the Wall's HP bar "8000/8000" is on screen from 972.5** (the first frame where the screen centre shows the bar; the bar slot is hidden by the black/dark frames before that).
- So: **kill the housed NPC with lava, in the box, from below the box**. The NPC type is not readable (name Marty); in this game the Guide's death in the Underworld is the summon (the Voodoo Doll is only the Guide's doll). It was not carried down: the NPC was **already living in the box**, so the box counted as a house (the earlier note in `../hell_house/` said otherwise: **correction: the box is NPC-valid**, since an NPC moved in between 642 and 944 s).
- No Voodoo Doll in the hotbar or the inventory screens at 945–970.

## 3. Arena (video 970.5–981)
(`04_arena_row_972-981.jpg`)
- He drops from the box to a **wooden platform stub** about 12 tiles below the box at 970.5–971.5 (the player stands on a 20-tile-long wood platform line to the right of the 15-tile rope hanging under the box) **[med]**, with the first ruin (the landing ruin) 30 tiles to the right.
- Dirt placed: **1720 → 1718 (971.0) → 1715 (971.5) → 1712 (972.0) → 1709 → 1706 → 1703 → 1700 → 1697 → 1694 (975.0) → 1691 → 1688 → 1686 (976.5)**: **34 dirt blocks in 5.5 s** (970.8–976.3) **[high]**. They form a **horizontal row extending left** along the platform (visible at 975–980 as a pale row under the player) and, at 976.8–980, a **short vertical wall at the row's left end** (the pink placement preview at 976.8–977.6 is a 5-block column, 4–5 tall). So the arena is **an L**: row ~20 tiles + 5-tall end wall at the **left** end, just in front of where the boss arrives **[med]**.
- Position: the row is ~15 tiles below and ~5 tiles right of the box; a **lava fall** runs vertically 5–10 tiles to its right (the bright orange vertical line in 972–981) and a lava lake lies below **[med]**. The player stands at the right part of the row; the Wall approaches from the **left** (chains of the hungry hands at 976.8–981.0 come from the dark cliff on the left) **[high]**.
- No row is built before the summon; **all of it is built after the NPC dies**, while the boss is arriving (the Wall spawns at the left edge of the hell cavern and moves to the player).
- Dirt used just before/at the summon: 1720 → 1686 (34), of which 3 (1720 → 1715) before 971.5.

## 4. The fight (`05`–`08` HUD strips)
| Video s | Timer | Boss HP | Dynamite (slot 8) | Life | What |
|---|---|---|---|---|---|
| 972.5 | 15:53 | 8000 | 108 | 180 | bar visible; he is still laying the row |
| 979.0–979.5 | 16:00 | 8000 | **selects 雷管 (Dynamite) at 979.4** (previous item Dirt Block) | 180 | the arena is complete |
| 979.6 | | 8000 | 108 | 180 | |
| 983.4 | 16:04 | **7126** | 104 (983.0) | 180 | first blast lands (−874) |
| 984.5 | | 7511 (regen) → 7235 (985) | 101 | 180 | |
| 986.0 | | 6719 | 99 | 180 | |
| 988.0 | | 6021 | 97 | 180 | |
| 990.0 | | 5084 | 94 | 180 | |
| 992.5 | | 4157 | 91 | 180 | |
| 994.5 | | 3354 | 88 | 180 | |
| 995.5 | | 2872 | 86 | 180 | |
| 997.0 | | 1856 | 84 | 180 | |
| 998.5 | | 1392 | 82 | 180 | |
| 999.5 | | **427** | 82 | 180 | |
| ~1000.3 | **16:19** | **dead** (bar gone at 1000.5) | 82 | 180 | split 16:19 |

- Damage per Dynamite hit is 200–300 with three exceptions (a −290 from a close pair); the HP drop rate is **~400 HP/s** during 989–1000. 26 sticks were thrown between 979.6 and 1000: ~1 per 0.8 s.
- **No hits taken**: life is 180/180 at every frame of 969–1004 **[high]**; the Wall's hands and lasers never reach him in the frames.
- After the kill (1000.5–1004): lava floods in with the Wall's death (red sheets over the whole screen at 1000–1003), the screen shows no bar after 1000.5; the next split is the Molten Pickaxe.

## 5. What a clone needs
1. Have an NPC (the Guide) living in the spawn box in hell; or bring a housed NPC down via the bed spawn.
2. Fetch: Lava Bucket (empty bucket shown after the pour), Dirt ≥ 40, Dynamite ≥ 26 (he carries 108), Recall or the bed spawn, Wood Platforms (an existing row).
3. Arrive at the box, pour lava on the NPC (floor of the box), drop 12 tiles to the platform row, lay 34 dirt blocks leftwards plus a 5-tall end wall, select Dynamite when the hands appear, throw continuously for ~20 s while staying at the row's right end.
4. Expect no damage with 180 max life.

## 6. Not read / open
The identity of "Marty" (Guide vs another NPC), the Lava Bucket's source (collected from lava with the empty bucket in slot 9, `空桶` after the pour), where the 64 extra Dynamite were bought (the surface shop 946–968; items not itemised), the exact aim point of each throw, and the row's precise length.
