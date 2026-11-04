# WR surface NPC house (Sn0wMak3r 48:12, video seconds; timer = video - 20.7 s)

Built 155-203 s, about 45 s, on stilts in the forest near spawn. Frames in `frames/`.

## Layout (1 tile = 16 px at 1080p; counted from `02_house_200s.png`)
| Part | What the frames show | Conf |
|---|---|---|
| Main block | 4 side-by-side rooms, 21 tiles wide in total, 5-tile pitch | med |
| Room interior | about 4 wide x 6 tall, wall zone only | med |
| Ceiling | one continuous Wood Platform row, plus one extension row to the right alcove | high |
| Side columns | stacked single Wood Platforms (dash column, 1 wide) at x = 0, 5, 10, 15, 20; they run only the height of the wall zone, not into the bay below | high |
| Back walls | full Wood Wall (dark log texture) in every room, no gaps; the 4th room finishes last (~203 s) | high |
| Torches | 1 per room, at the same height, upper third | high |
| Doors | none, at 200 s, 380 s or 405 s | high |
| Floor | row of Wood Platforms under the walls, then a 2-tile open bay with a Wood Table + Wood Chair under each room, then a lower long platform row (tan, thick, the walk-on floor with a few loose platform ends) | med |
| Standing level | NPCs (Dryad, Merchant/Demolitionist) stand in the bay at the bottom, not in the wall zone | med |
| Alcove right | a separate small box of light tan blocks (~4x6), torch, table, chair, joined by two platform rows (top and middle); a ledge at the middle row carries an Anvil + Piggy Bank (380 s) | med |
| Ground | none; the structure floats on rope/platform stilts about 6+ tiles above forest ground | high |

## Timeline
| s | Event |
|---|---|
| 140-150 | chops wood: slot 4 (Wood Platform) 213, wood stack row2 302 |
| 160 | starts a rope + platform column (stilt) |
| 165-175 | alcove box + 4 Tables / 4 Chairs crafted (slots 6,7); first floor strip |
| 180-185 | ceiling platform row and column platforms |
| 190-203 | Wood Walls, one room at a time left to right: slot 8 walls 116 (185) -> 102 (190) -> 64 (195) -> 25 (200) -> 20 (205) |
| 380 | 4 torches, two NPCs home, Anvil + Piggy Bank on the alcove ledge |
| 405 | same shape; extra furniture (bed, dresser, loom) is being placed in the crafting list only |

## Materials (hotbar counts, `04_hotbar_140-205s.png`)
- Wood Platforms: 213 (150) -> 134 (190): about 80 used, including the stilt/rope parts.
- Wood Walls: ~116 -> 20: about 96 used.
- Tables 4, Chairs 4 (all placed), torches about 15 [low: the slot-0 stack 150 -> 135 may be torches or ropes], rope for the stilt.
- Alcove blocks: slot 5 stack 61 -> 29 (~32; hover text at 180 s reads 土块 Dirt Block, but the alcove looks light tan: material [low]).

## Differences from "8x4 rooms, platform ceiling + side columns, Wood Wall, ground floor, no doors"
1. Rooms are ~4x6 interior (24 tiles), not 8x4 (32).
2. Floor is not on the ground: the structure floats; there is a 2-tile table bay under the walls and a separate platform floor.
3. The bay below the walls has no background wall.
4. Furniture lives in the bay; the Guide-style table+chair+torch per room is what makes rooms valid, not a bed.
5. Right-hand small box is solid blocks, with a ledge for Anvil/Piggy Bank.
6. No door anywhere (agrees with yours).
