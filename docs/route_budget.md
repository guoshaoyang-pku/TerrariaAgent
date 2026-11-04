# Classic route budget against the WR

Target: Wall of Flesh dead at 15:47 (947 s), Sn0wMak3r's 46:32. No weapon, ammo or explosive grants.

WR times are run-timer seconds from the 48:12 run, the only run traced stage by stage (docs/kb/wr_runs on
claude/wr-video-research-b5af36; timer = video − 20.7 s). The 46:32 run gives only two checkpoints: Skeletron dead 13:03
(783 s) and Wall dead 15:47 (947 s). "f30" is the last batch: 30 fresh runs on seeds 47, 55, 308, medians over the runs that
passed the stage. Best is the fastest run in the batch.

## Budget per stage

| # | Stage | WR 48:12 s | WR ends | Old design, best case s | New design, best case s | Ends | f30 median s | f30 best s | Verdict |
|---|---|---|---|---|---|---|---|---|---|
| 1 | House, near spawn | 48 (after desert) | 182 | 175 | 105 (wood 43, build 62) | 105 | 308 | 175 | Redesigned: house first |
| 2 | Desert, pyramid, jungle in one sweep | 134 + ~198 | 380 | 90 + 371 | 245 | 350 | 137 + 583 | 90 + 371 | Redesigned: one sweep |
| 3 | Shop | ~30 | 410 | 576 | 30 | 380 | 1035 | 576 | Redesigned: bow chain gone |
| 4 | Hellevator | 129 | 539 | 505 | 129 | 509 | 719 | 505 | Redesigned: blast the shaft |
| 5 | Hell: bridge, box, leave | 82 | 621 | 295 | 82 | 591 | 493 | 295 | Same design as the WR |
| 6 | Home, crystals, shop, to the door | 144 | 765 | 452 | 144 | 735 | 357 + 867 | 172 + 280 | Redesigned: no kit, no wait |
| 7 | Skeletron | 29 | 794 | 142 | 29 | 764 | 704 | 142 | Redesigned: dynamite |
| 8 | Dungeon loot and 30 Bones | 128 | 921 | 183 | 128 | 892 | 222 | 183 | Design equal, pace not shown |
| 9 | Back to hell | 28 | 949 | 208 | 5 to 65 | 897 to 957 | 34 + 383 | 4 + 204 | Open: see below |
| 10 | Wall | 31 | 979 | 179 | 31 | 928 to 988 | 267 | 179 | Redesigned: run the bridge |
| | **Wall dead** | | **979** | ~3,180 | **928 to 988** | | **7,068** | **6,020** | Target 947 |

Skeletron dead: new design 764 s against 783 s (46:32) and 794 s (48:12). Night falls at 675 s on a new world, so the door at
735 s is in the first night. f30's `k_wait` (542 s) exists only because the route arrives on a later day.

The old design is each stage's fastest f30 run, so tuning can't do much better than its ~3,180 s. That is why eight of the ten
stages are redesigned rather than tuned.

## What each redesign removes or changes

1. **House first.** afroman's order: house at 0:24, then "Pyramid and Jungle" from 2:10, hellevator at 6:08, 42 s before
   Sn0wMak3r's 48:12. NPCs then move in during the sweep, which should remove the Demolitionist wait in `x_grenades`.
   Three rooms, not four: Merchant, Demolitionist, spare. Wood 200 at f30's 4.7 wood/s. Build 62 s is the measured
   `house_prison` time; the WR's 45 s is not yet reproduced.
2. **One sweep.** Seed filter: desert and jungle on the same side of spawn. afroman's sweep and return is 238 s.
3. **Shop.** Gone with the bow: `o_bow`, `j_arrows`, `x_arrows`, `x_flaming`, `k_bow_ore`, `k_bow`, `k_arrows`, `k_flaming`.
   Gone with bought heals (Merchant, 3 s each): `x_gel` (258 s), `x_mush`, `x_sand`, `x_potions`. Iron Anvil and Furnace are
   bought too, so `hl_ore` (291 s) shrinks to 3 bars for the bucket. `k_helmet` and `k_kit` (275 s) go.
4. **Hellevator.** WR: 59 Dynamite and 15 Bombs in 129 s. `x_hellevator` is the same step on a real stock; f30 digs by pick
   (670 s). Variant to test: Bombs instead of Dynamite, a quarter of the cost per row (see Money).
5. **Hell.** `hl_house` lost 4 of 17 runs: 2 had no bed materials, 2 had no bed. This is the 17 → 13 gap.
6. **To the door.** Dungeon distance becomes a seed filter. Boots at 22 tiles/s make ~1,300 tiles about 60 s.
7. **Skeletron.** 3 Grenades, then 18 Dynamite in volleys, fuse-timed, in 28 s at 180 life. This is the riskiest stage: no explosive
   fight of ours comes close yet. Minefield (2c62e7b) won 0/12. The WR clone `sk:wr` on claude/wr-survive won at best 3/20 on
   s55 and 1/20 on s47, in 129 s or more. The bow stopgap wins 20/20 on s55 and 4/20 on s47 on that bench, and 12/13 in f30.
8. **Dungeon.** Kept. Bones on the way down, as the WR does.
9. **Back to hell.** See the next section.
10. **Wall.** Stick every 0.73 s while running the trip-1 bridge away from the Wall, 26 sticks, 0 damage in the WR.

## Stage 9: three ways back to hell

The WR leaves the box by Recall with the room open, then returns to it by 小退 with the room closed. Who closes it is the
parked question (`wr_hell_box_reseal_open_question.md`).

| Option | Time | Needs | State |
|---|---|---|---|
| A. Side-gap sand seal | 5 s | One Recall Potion; all sticks bought before Skeletron | Kernel test next |
| B. No bed: 小退 to the world spawn, shop, fall the shaft | 65 s | Safe landing at the shaft's base | Buildable now |
| C. Walk down (f30) | 383 median | Nothing new | Current; 54 deaths in f30 |

Option A is my proposal, not WR-proven. Sand that lands in a roof hole falls through (babc1b9), but a gap in the box's side wall
has floor under it, so the sand should stay and close the room. Thrown from high enough, it lands after the Recall's check at
tick 10. It must be a Recall: 小退 saves the world first, so a falling block never reaches the save.

Option B also drops the bed: no Bed, so no `x_webs` (161 s) or `hl_webs` (99 s), and the bed failures in stage 5 go. It is 37 s
slower than the WR on this stage, more than the 30 s lead from stages 1–3, so the Wall dies at 988 s and misses the target. By
rule 3 it is a stopgap until A is tested.

## Money

Spend on paper, list prices (Grenade 75 c, Bomb 3 s, Dynamite 20 s):

| Item | Dynamite plan | Bomb plan |
|---|---|---|
| Hellevator | 59 Dynamite + 15 Bombs: 12.3 g | 175 Bombs: 5.3 g |
| Grenades, 60 | 0.5 g | 0.5 g |
| Skeletron, 20 sticks | 4 g | 4 g |
| Wall, 26 sticks | 5.2 g | 5.2 g |
| Heals, anvil, furnace | ~1 g | ~1 g |
| **Total** | **23 g** | **16 g** |

**Rich seeds won't fund the WR's plan with the money sources we model.** Scan so far (352 worlds, `scripts/seed_scan.py`, chest
contents and coin piles along the route, sold at value/5): median 6.4 g, 99th percentile 15.2 g, best 17.1 g. Pyramids hold at
most 0.8 g. Only about 1 world in 100 reaches the Bomb plan's 16 g, and none reaches 23 g.

**The WR's own worlds are not rich either.** Same scorer on the five published seeds, regenerated with our kernel:

| Runner | Seed | Route money | Pyramid |
|---|---|---|---|
| benshapiro | 331962758 | 10.3 g | no bottle chest found |
| tjruk | 2039337884 | 9.4 g | 0.1 g |
| afroman | 1500122792 | 8.6 g | 0.1 g |
| PsiOnyx | 151448546 | 8.5 g | 1.7 g |
| Sh00g7 | 218692056 | 8.0 g | 0.3 g |

benshapiro held enough for 146 Dynamite and 151 Grenades by 6:30 in a world we score at 10.3 g. So the missing ~20 g is a source
we don't model, not seed luck, and the "30 gold pyramid" caption isn't in these worlds. Either the scorer misses what runners
sell or open, or the worlds differ between versions. Reading benshapiro's shop at full resolution, 6:00–7:00, would settle it;
that needs a download. His world is also a usable bench: same map, known route.

Until then the plan is the Bomb plan on the top seeds, and its 175-Bomb shaft is paper only.

## Grants

Weapon grants: 0 from now on. `weapon_grants` is in each run's summary; `run_campaign.py` fails a run with any.

| Step | Grant | Status |
|---|---|---|
| `h_house` | 1 explosive | **Removed** |
| `hl_down` | Grenade 116, Bomb 14, Throwing Knife 194 | **Removed** |
| `w_sticks_check` | Dynamite 30 | **Removed** (not in the request; it is an explosive) |
| `h_house` | Copper to 50 silver | Stays, logged. It funds shop purchases, so it reaches weapons indirectly |
| `hl_down` | Hermes Boots | Stays, logged |
| `x_potions` | Sand 8, Mushroom 8, Stone 20 | Stays, logged; goes with `x_potions` |
| `k_jester` | Helmet | Stays, logged; goes with the kit |
| `w_bucket_check` | Empty Bucket | Stays, logged |

Other paths checked: the starting kit is the game's own (Copper Shortsword, Pickaxe, Axe). `Kit.Grant`, `HarnessKit` and
`GuardBench` give items but are harness-only, and the campaign route uses none of them. The bow and arrows are crafted.

## Funnel, f30, with hand-offs

hl_row 17/29 (59%) → hl_house 13/17 (76%) → home 13/13 → door 13/13 → Skeletron 12/13 (92%) → trip 2 11/12 (92%) →
summon 6/11 (55%) → Wall 3/6 (50%). Product 10.3%, equal to 3 kills from 29 runs.
