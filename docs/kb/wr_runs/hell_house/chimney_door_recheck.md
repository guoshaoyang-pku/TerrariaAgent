# Chimney door / roof at R1, R3, R4 (re-read of spawn_teleports.md §3, video_1080.mp4)

Geometry (frames 20–23): the box is a left room (banner, table, torch; the Guide lives here at R2–R4) plus a bed alcove on the right under a thin platform roof. A **1-wide, ~3–4 tile shaft ("chimney")** stands on the roof where the left room meets the alcove. A door is in the shaft's right side.

| | R1 (642.2) | R3 (945.5) | R4 (969.45) |
|---|---|---|---|
| door | present; at 641.9–642.15 drawn as a wide outline (open leaf) next to him **[med]** | thin at 944.0–944.3 (closed); after RMB at 944.77 the highlight is 2 tiles wide (open) at 944.9–945.5 **[med]** | thin, no highlight (closed) at 969.7 **[med]** |
| block in the 3×3 above the bed | none seen (thin platform roof only) | none seen | none seen |
| roof cell at the shaft base, right of the left room | **empty gap** (platform line starts after it) | **empty**: at 944.0 and 944.6 the cursor shows a yellow Sand Block preview on this cell | **filled**: a small yellow (sand-coloured) tile at the same cell at 969.7 and 970.5 |
| he holds | Wood Platform (木平台) | Sand Block (沙块) from 944.6 to 945.5 | n/a (surface) |

Answers:
1. **Door present** at both drinks and probably **open** at R1 and R3 (he stands inside the shaft right next to it). Not absent, not half-built: the shaft has side walls and a door.
2. **Nothing in the 3×3 above the bed or in its column** at R1 or R3. The only change between the failing and passing drinks that I can see is the **roof cell at the shaft base**: empty at R1/R3 (a one-tile hole between the left room's roof and the alcove platform), sand-coloured tile there at R4.
3. RMB at 944.77 acts on the **door** (the highlight appears on it right after and widens). Before the drink at 945.53 I see him holding a Sand Block with the cursor at the shaft top/door; I could not see a block placed or mined between 944.8 and 945.5 (the yellow/orange square near the cursor is the held-item icon). **[low]**
4. Between 944.0 and 969.7 the box differs in: the roof-cell tile (empty → filled), the door (open-looking → thin/closed). He is on the surface 946–969, so the tile must have been placed before 945.9 (during 944.2–945.5) or by something else; I cannot see the placement. The Guide stays in the left room throughout. After R4 (970.5–972) the Guide burns (lava) and the box is flooded, as in wof/reference.md.

So the open-door hypothesis is **not proven**: the gap in the roof cell at the shaft base is an equal candidate (CheckRoom fails on a hole, and a Sand Block fills it). A kernel test should vary both: door open/closed, and that one roof cell present/absent.

## Addendum: the roof cell up close (frames/24, 3x nearest-neighbour)

- **Where it is:** one tile in the roof row, between the end of the left room's roof (tan wood-like blocks) and the start of the alcove's thin platform roof (same row, diagonal brace under it). The shaft stands on the left room's roof, immediately **left** of this cell, so the cell is not the shaft base itself.
- **(1) Under it:** air. The left room's right wall post with the torch is one tile to the left; the bed is further right and lower. At 944.0 the player stands in the alcove below the cell, so there is no furniture, platform or banner directly under it.
- **(2) R4 tile:** it is in the **roof row itself** (969.7, 970.0, 970.3), not one row up. It is small (about one tile, ~25 px at 3x vs 45 px for the held-item icon) with a light corner, so it looks like a thin or partial tile. Colour is sand/platform-yellow; I cannot tell Sand Block from Wood Platform. It does not fall in 970.0-970.3, which a loose Sand Block over air would do **[med]**.
- **(3) R3:** the cursor with the yellow held-item icon is on the roof cell at 944.0 and again at 944.6; at 944.3 a small sand-coloured sprite with dust sits in the cell (just placed or landing). The item name 沙块 appears at 944.6 (slot switched to Sand Block). From 944.8 he is in the shaft with the cursor at the door/shaft top, and the square above the shaft is the cursor icon, not a tile. So the sand is aimed at the roof cell, not the shaft top; a resting tile is **not visible** after 944.3 in this crop **[low]**.
- **(4)** Yes to both: the alcove platform is in the same row directly right of the cell, and the left room's roof ends directly left of it.
