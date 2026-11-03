# Spawn and teleport sequence in the 48:12 WR (video 630–970 s)

Source: `videos/reference/classic_ml_sn0wmak3r_4812/video_1080.mp4`; key presses come from the on-screen input overlay (60 fps), messages from the bottom-left game log (yellow lines) read at 1 fps, stacks from the HUD. Frames in `frames/12–16`. Confidence tags: **[high]** read directly, **[med]** clear frame, **[low]** interpretation.

## 1. The four teleports
| # | Video s (arrive) | Cause | Item / input | From → to (scenery, minimap) | Spawn message in the log |
|---|---|---|---|---|---|
| R1 | 642.2 key, **642.5 arrives** | potion | hotbar **key 0** at 642.17 (the cyan potion stack in slot 0: **29 → 28**) **[high]**; cyan dust on departure and arrival | hell box → **surface**, a forest ledge at the shaft top next to the spawn house; the minimap switches to the surface view **[high]** | none new at 642 (see §2) |
| R2 | 944.2 (after the 小退 at 942.5) | world reload | none; slot 0 stays **31 → 31** (942 → 944) **[high]** | dungeon → **inside the hell box**, beside the bed, the Guide-like NPC on the left; minimap hell view **[high]** | none |
| R3 | 945.53 key, **945.9 arrives** | potion | hotbar **key 0** at 945.53; slot 0 **31 → 30** (946.5) **[high]** | hell box (he stands in the chimney on top of the box) → **surface**, same ledge as R1 **[high]** | none |
| R4 | 969.13 key, **969.45 arrives** | potion | hotbar **key 0** at 969.13; slot 0 reads 30 → ~29 (970.0, the digit is blurred) **[med]** | surface house → **inside the hell box**, bed on the right, the NPC on the left **[high]** | none |

- No Magic Mirror, Teleportation Potion, Cell Phone or Conch is used: every teleport is a **slot-0 drink** (stack −1 each) or the reload, and key 0 is the only hotbar key pressed within ±1 s of R1, R3 and R4 (`keys` overlay; no other hotbar or "heal" key). The icon is the cyan flask that has been in slot 0 since the start (29 at 400 s) **[high]**; I cannot read its tooltip name, but a stack that falls by exactly 1 per teleport with the dust effect and `Spawn()` landing matches the **Potion of Return (Recall)**, item 4870 in the kernel **[med]**.
- Other right-clicks near the teleports: RMB at **641.28** (box, before R1), **944.77** (box, after the reload) and **946.7** (surface). RMB at 641.28 and 944.77 coincide with him standing in the chimney (door); RMB at 946.7 is next to the spawn house **[low: what was clicked is not readable]**.

## 2. Spawn-point messages and bed clicks, 628–972 s
Scan of the yellow game-log lines every second (`生成位置已设置！` = SpawnPointSet, `生成位置已移除！` = SpawnPointRemoved, `这是个实心块！` = RoomCheckStartedInASolidTile):
- **634–644: `生成位置已设置！` (spawn point set)** appears once, with the bed placed at 632.8–634.1 and clicked **[high]**.
- **638–648: `这是个实心块！`** appears once, 4 s later (a room-check started in a solid tile; produced by the bed click / spawn check) **[med]**.
- **No `SpawnPointRemoved` and no second `SpawnPointSet` anywhere in 628–972** **[high, 1 s sampling; a message lasts ~10 s so none can be missed]**. No yellow line at R1, R2, R3 or R4.
- So the stored spawn point is the **hell box bed from 634 onward**, and nothing in the log changes it.

## 3. Why two of the potion drinks go to the surface (hypothesis from the kernel code)
Game code (`tml_decompiled/Terraria/Player.cs`, `WorldGen.cs`):
1. A Potion of Return drink calls `Spawn(RecallFromItem)`; so does a world load. `Spawn()` runs `FindSpawn()` and then **`CheckSpawn(SpawnX, SpawnY)`; if that fails it sets SpawnX/SpawnY = −1 and places the player at the WORLD spawn instead** (the bed entry in the player file is not deleted, so the next `Spawn()` tries the bed again).
2. `CheckSpawn` needs: the bed tile above the point, no solid tile in the 3×3 above it (`BedObstructed` message otherwise), and **`WorldGen.StartRoomCheck`**: a flood fill of the room that fails on a hole (`HoleInWallIsTooBig`: any room tile without a wall or solid tile within ±2 tiles in both x and y), on a room under 60 tiles, or over the maximum. **A closed door is a boundary; an open door is walkable space** (`TileLoader.CloseDoorID` with frameX 0/54/72/126 = closed frames).
3. **Observation:** the box has a 1-wide chimney with a door on top (`frames/15_box_chimney_door_each_teleport.jpg`). At R1 (642.15) he is standing in that chimney while building it (platform at 641.2, door at 641.9) and at R3 (945.3–945.55) he is again standing in the chimney with a block selected, just after RMB at 944.77 (a door click). At R2 (944.1) and R4 (969.45) the door sits closed in the chimney and he is not in it **[med from the frames; door open/closed is judged from its look]**.
4. **Consistent reading:** whenever the chimney door is open or being built (R1, R3), the room is not closed → `CheckSpawn` fails → Recall drops him on the **world spawn (surface)**; whenever it is closed (R2 reload, R4 drink), `CheckSpawn` passes → the **hell box bed**. The NPC living in the box (it moved in by 944.1) is a second sign that the closed box is a valid room.
5. **Open point:** nothing visible closes the door between R3 (945.9) and R4 (969.45), when he is on the surface; the likely actor is the NPC inside the box (town NPCs open and close doors as they walk), but this is not seen. An alternative cause (an obstruction above the bed at R3) is ruled out only by the absence of the yellow `BedObstructed` message.

## 4. Active spawn point per interval
| Interval (video s) | Stored bed spawn | Where a Spawn() lands |
|---|---|---|
| before 634 | none seen (this window starts at 628) | world spawn (surface) |
| 634 → 642.5 | **hell box bed set at 634** | R1 (642.5) lands on the surface: box room not closed at that instant |
| 642.5 → 942 | box bed (never removed) | not tested (no Spawn() in this stretch) |
| 942.5 → 944.2 | box bed | **R2 lands in the box** (room valid) |
| 944.2 → 945.9 | box bed | **R3 lands on the surface** (he drinks from inside the open chimney) |
| 945.9 → 969.45 | box bed | **R4 lands in the box** (door closed again) |

## 5. Verification still needed
A test in the kernel: build the box, call `Player.CheckSpawn` with the chimney door open and closed. If it behaves as in §3, the behaviour is reproducible and a clone can use it deliberately (recall to the surface from the box with the door open, to the box with the door closed).
