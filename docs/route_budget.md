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

**Correction, 2026-11-05: the first paper tour was wrong.** `seed_deep.py` priced legs as straight lines through solid ground at
11 tiles/s and gave 33–40 g in 245 s on the bench. The pilot took 0–4 g, and the claim that a tour explains the WR's 18–32 g does not
hold on those numbers. Its 245 s and 400 s columns below and in `bench_seeds.json` are kept only as the old score.

`chest_price` now asks the pilot's own planner for every leg between the 60 chests nearest the spawn, and `scripts/price_tour.py`
solves the tour on those legs, bottle last (the way out is a 小退), the bottle's legs capped at 1.5x straight + 30 s (an assumption).
Gold is sale value without the bottle. Paper now matches the runs:

| Seed | Paper 400 s | Tour E gold (6 runs, median) | Paper 520 s | Tour F gold (median) | Tour F Dynamite bought |
|---|---|---|---|---|---|
| 2219 | 19.3 | 17.7 | 21.7 | 18.4 | 2–63 |
| 1933 | 10.9 | 10.9 | 16.6 | 16.8 | 63–78 |
| 2487 | 15.3 | 9.4 | 16.9 | 9.1 | 0–60 |
| 1039 | 10.2 | 10.5 | 14.5 | 15.1 | 0–88 |
| 47 | 7.5 | 0.0 | 12.7 | 5.9 | 0–62 |

No Copper grant in these runs. Earlier tours, true gold: A 0–3.8, B 0–3.5, C 0–3.2, D 0–11.3.

Over the 90 worlds priced (bottle reachable, chests in the nearest 60): median 4.8 g in 245 s, 10.8 g in 400 s, 14.9 g in 520 s. Best
10.9, 19.8 and 32.7 g. At 400 s 12 worlds reach 16 g and none 23 g; at 520 s 42 reach 16 g and 9 reach 23 g. On the five WR seeds,
without forcing the bottle: 7–14 g in 245 s, 12–24 g in 400 s, against the 18–32 g the runners had by about 380 s.

**So the money is not free on paper.** The WR's desert and jungle take 332 s. The pilot's planner, with a Copper Pickaxe and no
boots, needs about 520 s for the same gold on most worlds, so this stage is slower than the WR on paper and has to be redesigned, not
tuned. Mining is 43–56% of tour time. Options: boots from an early stop, a faster pick, Bombs instead of Dynamite (16 g), and a
screen that scores real legs.

The old bench was picked on the wrong score. On real legs at 400 s, 2219 ranks 2nd of 90, 2487 18th, 1933 43rd, 1039 49th; seed 47
has no bottle chest in the nearest 60 under this count. The best at 520 s: 1088 (32.7 g), 1266 (28.8), 1652 (28.4).

### Shop, 2026-11-05

Town NPCs need two things by day: 50 silver in coin for the Merchant (goods do not count) and an explosive for the Demolitionist. Tours
now open with both within 200 s (`price_tour.py`). Tour H against tour F, 30 runs each: shop timeouts 11 to 8, runs that bought 50+
Dynamite 14 and 14, shop end earlier on four seeds and later on 47. The shop still ends at 845–1,748 s against the WR's 410 s.

### Hellevator with real sticks, 2026-11-05

f32 bought 50–79 Dynamite in 16 runs and threw at most one stick per descent: bought sticks sat outside the slot the chain throws from.

| Variant | Armed runs through | Deaths | Median s (through) | Best s |
|---|---|---|---|---|
| Pick only (J, slot fixed, old stretch rule) | 9/15 | 37 | 623 | 384 |
| Chain from the top, hover (I) | 0/13 | 65 | - | - |
| Rim feed from the surface (K, `chain_first`) | 16/17 | 17 | 604 | 329 |
| WR | | | 129 | |

I killed itself: the hover needs slow fall, which the route lacks. K survives, but 70 sticks open only about 100–290 rows in 58 s, about 2–4
rows a stick against the WR's 10, and the pick then does the rest at about 1.4 rows/s. Still far slower than the WR.

### Full route on real money, 2026-11-05

30 runs each on the bench, zero weapon grants, luck 1, no Copper grant. Hermes Boots, Stone, Mushroom and Sand grants remain.

| Round | hl_row | hl_house | home | door | Skeletron | trip 2 | summon | Wall | Product | Cheat audit |
|---|---|---|---|---|---|---|---|---|---|---|
| f31, old route, Copper grant | 17/27 | 6/17 | 6/6 | 6/6 | 5/6 | 5/5 | 5/5 | 2/5 | 7.4% | 0 |
| f32, tour F | 23/30 | 14/23 | 13/14 | 13/13 | 9/13 | 8/9 | 3/8 | 2/3 | 6.7% | 0 |
| f33, tour H + rim feed | 19/30 | 8/19 | 7/8 | 7/7 | 7/7 | 3/7 | 3/3 | 1/3 | 3.3% | 1 |

The f33 audit count is `f33_s47_2`: a reload left 1 tile cell different, in `hl_row`. That run does not count; it did not kill the Wall.
Rim feed does not pay yet: hellevator end 2,479 s median against f32's 2,513 s, and its sticks are not there for later stages.

Stage ends, median (best), WR in brackets: f33 house 298 (220) [182], shop 1,214 (764) [410], hellevator 2,479 (2,078) [539], hell
3,027 (2,580) [621], Skeletron 5,893 (3,996) [794], Wall 8,816 [979], one kill. f32: Wall 5,184 (4,989).

`x_wood` has `where: surface` and is skipped when `x_webs` ends underground. hl_house failed 8 of 14 such runs against 12 of 28 where it ran.

## Chain first (user ruling, 2026-11-05)

Headline until done: complete runs where explosives killed both Skeletron and the Wall, weapon grants 0, audit 0. A slow run counts.
Money stays at the 520 s tour and is marked slower than the WR for a later round. Luck 1.

Route `scripts/chain_b.json` (`make_chain_route.py`): no bed in hell (stage 9 option B without 小退 yet: a Recall Potion takes it home),
heals bought after the junk sale, shopping split (`x_dynamite` 1, `k_sticks` 30 home from hell, `w_sticks` 40 after the dungeon), shaft
by pick (`pick_shaft`), no crystal detour. The Merchant sells no Empty Bucket. Option A still works with the split: `k_sticks` comes before
Skeletron.

| Round, 30 runs on the new bench unless noted | hl_row | hl_house | home | door | Skeletron | trip 2 | summon | Wall | Product |
|---|---|---|---|---|---|---|---|---|---|
| g1a rim feed, 15 runs | 7/13 | 7/7 | 6/7 | 6/6 | 5/6 | 1/5 | 0/1 | 0/0 | 0% |
| g1b pick, 15 runs | 11/14 | 11/11 | 11/11 | 11/11 | 11/11 | 3/11 | 2/3 | 1/2 | 7.1% |
| g2 pick, `w_down` fixed | 17/26 | 17/17 | 17/17 | 17/17 | 16/17 | 15/16 | 6/15 | 4/6 | 15.4% |

g2: weapon grants 0, audit 0, luck 1. Stage ends, median (best): house 304 (230), tour 1302, hellevator 2408 (1164), hl_row 2972 (2485),
Skeletron 4218 (3895), Wall 5818 (5549). All 4 Walls fell to Dynamite (~8000 damage, 0–45 by arrow). All 16 Skeletrons fell to arrows.
**Complete explosive runs: 0.**

What was broken:
- `f33_s47_2` audit: a 2-tall stalactite with lava in its lower cell at save. The game's own load settled the lava to obsidian and the upper
  cell went with the object. The world file was exact; `WorldPrint.Classify` now counts that as the load's. 0 audit hits in the 60 runs since.
- Trip 2 (f33 3/7): `w_down` passed the bag's sticks to a new hellevator, which threw them in the dug shaft: 4 of 7 runs died there, 219–229
  from the pilot's own stick. It now takes no budget.
- Summon (f32 3/8): `w_hell` trashed the full Lava Bucket for room on 3 of the 5 losses. Buckets now stay in the bag. In g2 summon is still
  6/15, from deaths in hell while waiting and pouring (27 in `w_guide`), not from one bug.

## First complete explosive runs (g3)

`scripts/chain_c.json`: `chain_b` with `sk:count1,walk,gfin15`, no `k_sticks`, no rolling save with the bucket poured. 30 fresh runs.

| Round | hl_row | hl_house | home | door | Skeletron | trip 2 | summon | Wall | Product |
|---|---|---|---|---|---|---|---|---|---|
| g3 | 19/26 | 19/19 | 19/19 | 19/19 | 14/19 | 10/12 | 7/10 | 5/7 | 22.4% |

**Complete runs: 5/30**, weapon grants 0, audit 0, luck 1. All five: Skeletron's killing blow by Grenade, Wall by Dynamite.

| Run | Wall dead s | Deaths |
|---|---|---|
| g3_s1088_2 | 4,730 | 7 |
| g3_s2345_6 | 5,795 | 10 |
| g3_s1088_3 | 5,838 | 16 |
| g3_s1266_5 | 5,866 | 20 |
| g3_s1266_1 | 7,265 | 13 |

Stage ends, median (best): house 284 (214), tour 1462 (856), hellevator 2426 (1884), hl_row 2766 (2092), Skeletron 4598 (2746), trip 2's row
5646 (4106), Wall 5838 (4730). Skeletron kills: Grenade 12, arrow 2, Falling Star 1. The explosive share of Skeletron is small: arrows deal ~85% (3,500
of 4,400), Grenades the last ~650. All five died 7–20 times along the way and were reloaded, so they are not clean runs.

## Skeletron on brick (holes, then perch)

Dungeon tiles cannot be blown up (`Projectile.CanExplodeTile`), so a pile on brick stays put and goes off whole. In dirt the first crater moves the rest.
The WR clips clear enough to judge (48:12, 51:45) lay sticks on brick and put none in holes (`docs/kb/wr_runs/skeletron_trace/multi_run.md`); 46:32 is unchecked.
All rows: 8 states x 2, Dynamite from `harness_kit dyn40` (a bench grant, not a route result).

| Test | Blasts with head in box | Most Dynamite in one fight | Fights won by the script |
|---|---|---|---|
| `holes4/6`: 2x2 holes in dirt | 4/99 | 288 | 0 |
| `perch4` first pass | 30/37 | 2,024 | 0 |
| `perch4` with blast hazards, low perches (pg4) | 58/101 | 4,107 of 4,400 in 107 s | 0 |

Every blast with the head parked on the pile takes ~250, so 18 sticks is the WR's number. pg4's best fight: 5 volleys of 4, one per hover, head at 293 when the
pilot, at 7 life, died; no potion was used. Open: no perch found in 41 of 66 fights (floor must be on the pilot's level), 25 of 56 climbs fail, one volley per hover is
~20 s a volley against the WR's 28 s total, heal in the wait.

**First script kill (pl5, seed 1039, state f32_s1039_1):** 5 volleys of 5 from one 17-row perch, one volley per hover, Dynamite 4,530 of 4,542 damage, killing blow Dynamite, 90 s from summon, life 160/160 at the end.
It is 1 win in 85 fights of pl4 and pl5; the other 12 wins are the bow plus Grenade fallback, mostly on states with no perch in reach. Bench Dynamite and potions (`dyn40pot15`), so not yet a route result.

| Later rounds, 16 runs each | Change | Head in box | Script kills |
|---|---|---|---|
| ph4/5 | any level by navigator, volleys in the spin | 63/193 | 0, fights of 20-40 s |
| pi4/5 | + feint, potions | 78/166 | 0 |
| pj4/5 | hover only again | 70/211 | 0 |
| nk, nl | notch in a brick wall (46:32) | 1/18 | 0: sticks fall back to the floor, notch takes 8 s or more to cut |
| pk4/5 | own level, 16-row limit (lost seed 1039's perch) | 29/55 | 0 |
| pl4/5 | own level, 18-row limit, Planner walks, heal at 40 | 78/155 | 1 |

What separates them: walking by the Planner, which dodges, and hover-only volleys. g5, g3's exact build and route again, 30 runs: 1/30 complete, product 3.7% (hl_row 17/27, Skeletron 9/14, summon 1/7).
So g3's 5/30 was a lucky round, and g4 was not a regression. Pooled over 90 runs: 7 complete, 8%.

**Brick floor (`sk:floor<n>`).** A hovering head is ~60 px out of a floor stick's box, so floor sticks only reach it in the spin. An AI_011 rollout picked a pile of 7 at the feet from hover
clock 560-680, then 9-10 columns aside: 7/7 in box, none on the pilot. No climb, and a brick floor was found near the door in almost every fight. Bench sticks and potions, 8 states x 2 x 2 stick counts.

| Round | Change | Head in box | Pilot in box | Most Dynamite | Script kills |
|---|---|---|---|---|---|
| fl5/7 | first pass | 159/528 (30%) | 57 | 3,681 | 0 |
| fm6/7 | leash 14 columns in the wait | 161/287 (56%) | 65 | 3,372 | 0 |
| fn5/6 | site held through the spin, 11 columns aside | 94/233 (40%) | 17 | 2,364 | 0 |
| fo6/7 | 80 px band in the spin | 116/203 (57%) | 31 | 2,385 | 0 |

Falls (55 to 17) and own blasts (31 to 14) came down; the head now does the killing (132 deaths in fo). Holding the pilot near the pile keeps the head in the box and on the pilot: that is the trade-off still open.
Each hit ~260, as in the spin at defense 0. g6 (`chain_c`, gfin15, Guide wait spanning the next day), 29 of 30 runs read: 3/30 complete, product 11.8%; hl_row 18/28, summon 5/9, Wall 3/5. Within noise of 7/90.

**Floor with touches in the rollout (fp5/6).** The rollout with head touches costed (26 each) picked: 5 at the feet from clock 560, 11 columns aside, across to the far side at a run
as the spin starts, away after the last blast: 5/5 in box, no touch, against 1 hit and 8 touches for the old plan. In the game: 74/127 blasts in box (58%), no script kill; the head
still touches ~300 times over the bench, mostly outside the volleys. The WR's 46:32 hits come in hover and chase, never in the spin (multi_run.md section 9), so the floor's spin window
is not the WR's.

**Bought sticks (bs, 14 g6 states from k_home, 30 sticks bought in-run).** 7 of 14 bought none or few: money (short 0.5-4.5 g) or under the Merchant's 50 silver. perch5 won 5
(4 by Grenade last hit, best Dynamite 1,026), floor6 won 2 (best Dynamite 3,846). Explosive majority 0. The chain condition is not met.

**hl_row (hr, 28 g6 checkpoints, with and without pillar_apron).** Rows done 15/28 and 16/28, 47 deaths each, 43-48 of them lava: the apron changes nothing. Attempts that start
with a pillar succeed 5 times in 41 (34 deaths); those that continue a laid row do far better. The pillar up from the lava shore is the loss.

**Recall.** g6's 3 "no recall item": 2 trashed theirs for room (now kept, Bag.Keep), 1 never had one. g7's 3: none trashed; 2 never had one, 1 spent its 3 on surface trips home
(now one is held back while hl_home is ahead, HomeTask.Reserve). Guide not respawning (g6, 2 runs): dead by day, no town spawn for the rest of that day; cause not found.

g7 (`chain_c`, gfin15, Guide wait over the next day, recall kept in the bag): 4/30 complete (3 by explosive last hit), product 16.7%; hl_row 16/27, summon 4/6, Wall 4/4.
Pooled g3-g7: 14/150 (9%).

**hl_row siting (from g6 checkpoint 30, w_shaft on, 28 states each).** Rows done / hell deaths (hl_down, hl_dig, hl_row) / attempts that start on a pillar:

| Route | Rows | Hell deaths | Pillar starts |
|---|---|---|---|
| chain_c (default) | 17/28 | 79 | 54 of 75 |
| no_pillar (siting: pier only at the row's height) | 14/28 | 82 | 59 of 89 |
| bridge_rise off | 14/28 | 108 | 63 of 108 |
| descent_0, bridge_rise off (row within 3 of the landing) | 18/28 | 49 | 21 of 75 |

Pillars come from the landing's dig down falling into caverns under the row, not from siting. descent_0 in the chain (g8): 0/30 complete. Up to trip 2 it did better
(Skeletron reached 15, trip 2 11, against g7's 12 and 8) but summon 5/11 and the Wall 0/5: Wall fights died in 21-31 s after 2,900-7,400 Dynamite, and w_guide failed by the
door and on stalls. The low row suits trip 1 and not the Wall. chain_c stays the default. Gold at k_home, median: g7 4.7 g (12 runs), g8 1.8 g (15).

**Skeletron on a brick lip.** No site in 62 tries: around the Old Man every door on the bench seeds is a brick slab 50+ columns wide, with air past its edges (tile maps in the
k_pit log), so there is no dirt beside the brick to dig, and 12 rows of brick at half rate is ~30 s. The slab's own edge is a perch with the pilot already on top; the perch search missed it
(it wants the floor on the pilot's level).

**Wall deaths by cause, g3-g8 (killing blow, 54 deaths in 63 fights).** The Hungry 21, lava 10, the Wall 8, own Dynamite 5, other 255 5, the rest 1 each. g8 (low row): Hungry 9 of 11.
Hits in the g6-g8 Wall logs on the nodes: The Hungry (NPC 115/116) ~2,300 of the damage and 15 of 22 last hits; own Dynamite once (215, one g7 fight). Own blasts are not the Wall's killer.

**Opening house (chain_h: house_prison, no doors, 60 platforms, 128 walls, 140 wood; 5 seeds x 3, run to x_grenades).** Valid 15/15 (doors: 13/15), house done 284 s median (312),
chop 24 s (80), build 158 s (138). x_grenades failed for money 5 times (1). The sky house on stilts is not built yet. Kernel: platforms are room walls and doors (CheckRoom stops at
tileSolid; CountsAsDoor has 19); a room needs 60 tiles with its frame (the WR's 4x6 interior is ~48); the NPC's home spot needs a solid, non-platform floor tile with solid
neighbours (ScoreRoom); a wall or block goes next to any active tile, a tree trunk included.

g9 (chain_h): 1/30 complete, product 3.8%; hl_row 17/26, Skeletron 10/15, summon 1/9 (w_guide: 4 stuck, 4 deaths). Summon over g6-g9: 15/35.

g10 (chain_ht, the re-picked bench 1088/1266/1836/2062/47): 1/30 complete (2062, Wall at 7,534 s), product 3.8%; hl_row 15/29, hl_house 15/15, home 15/15, door 15/15,
Skeletron 12/15, trip 2 10/11, summon 3/10, Wall 1/3. Explosive last hit 0, majority 0, Skeletron kill 182 s median. Weapon grants 0. **Audit 2 at run time**:
g10_s47_1 and g10_s47_3, reload restore "2 cells differ", both a shaft stalactite (165) the load broke and lava and water settled into as obsidian
(2234,817; 2243-2244,818); `WorldPrint.Classify` now counts that as the load's, as for f33_s47_2. Neither run completed. Seed 47 reached hl_row 0/5.
Hellevator (x_hellevator + hl_down + hl_dig, every attempt counted): 757 s median, 65 deaths in 30 runs, 25 of 55 x_hellevator attempts ended in a death reload;
pick only (`pick_shaft`, no sticks thrown).

## Skill 1: Featherfall hellevator (羽落 + 雷管), 2026-11-08, partial

Acceptance (parent): median time to the hell landing of 200 s or less with bought or found sticks, deaths no more than pick-only.
Not met. "雨落" in the user's note is read as 羽落, the Featherfall Potion: the pilot rides behind a Dynamite chain under slow fall.

Bench: 10 surface states, g10 runs 1 and 3 of each bench seed, resumed at `w_shaft` from checkpoint 30 (`hvl30.sh`); 2 runs each.
Checkpoint 31 was not usable: 7 of its 10 states were mid-shaft (later attempts re-saved it 360-720 rows down).
Time = x_hellevator + hl_down + hl_dig, every attempt; a death reloads x_hellevator's start at the surface.
Kit (harness, logged): Dynamite, 3 Featherfall Potions, 100 Wood Platforms. The route has no grappling hook, so every "latch the wall" rule
in `HellevatorTask` was dead code.

| Run | Ride | Landed | Median | Best | Deaths | Own Dynamite |
|---|---|---|---|---|---|---|
| bp | pick only (`pick_shaft`) | 17/20 | 843 s | 539 s | 31 | 0 |
| bm | chain under Featherfall, motion search, perch, 150 sticks | 20/20 | 579 s | 151 s | 69 | 39 |
| bm2 | + jump fixes, stall hand-over, 150 sticks | 18/20 | 511 s | 214 s | 55 | 28 |
| bm3 / bm6 | same, 250 sticks | 20/20, 18/20 | 530 s, 593 s | 129 s, 123 s | 60, 61 | 32, 31 |
| bm4 | search before duck, least-bad fallback | 17/20 | 831 s | 164 s | 95 | 57 |
| bm5 | bm3 without the perch (`ride_perch` off) | 18/20 | 624 s | 137 s | 49 | 17 |

What works: on a clean ride the chain goes ~6 rows/s (677 rows in 114 s on 150 sticks), and single runs land in 123-164 s, the WR's 129 s.
The motion search (`RideMpc`): Kinematics plans (left/none/right x up/neutral/down, held or switched to a hover, a jump when grounded)
against every live stick's StickSim blast at its own tick; the predicted blasts were exact at every death checked (0.0-0.2 tiles).
What fails: the pilot is boxed in against a wall or a crater lip with no plan that clears the box, and a death sends it back to the surface,
so the median is set by deaths, not pace. Sticks: ~4.7 rows a stick (Dynamite's tile radius is 7, about 6 rows a blast at best);
150 sticks reach 650-700 rows, short of hell (~800 rows): ~30 g at 20 silver a stick.
Kept: least-bad fallback reverted (bm4); perch made optional (flag `ride_perch`).

**WR technique (research 375fdee, 46:32 video):** one lit stick thrown straight down about once a second while falling behind it, never
stacking or waiting; 78 sticks surface to hell, first stick to hell ~135 s, life never under 100/120; the start is a natural chasm ~5 tiles
wide beside the house; 3 Bombs, no Grenades; Gold Chests looted mid-fall. Applied as the ride's cadence: one stick per 60 ticks, at most 5 live.

| Run (250 sticks, no perch) | Landed | Median | Best | Deaths (own Dynamite) | Rides reaching hell | Rows a stick |
|---|---|---|---|---|---|---|
| bm7 WR cadence | 19/20 | 494 s | 139 s | 58 (26) | 4 | 5.6 |
| bm8 + Featherfall retried after a reload | 17/20 | 543 s | 144 s | **31 (15)** | 4 | |
| bm9 + the search steers cave falls off lava | 19/20 | 531 s | 148 s | 50 (28) | 7 | |
| bp pick only | 17/20 | 843 s | 539 s | 31 | | |

A ride that reaches hell takes 139-176 s, faster than the WR's 135 s only once; the median is set by the rides that stall in the lava layer
(rows 680-960: no stick over open air, the guard vetoing falls onto lava) and hand over to the navigator, which then takes ~320-360 s.
bm8 met the deaths bound once; across bm7-bm9 the same controller gave 31-58 deaths on 20 runs, so that bound is not yet reliable.
Still open: the lava layer (a way down that is not the navigator's), the reload restoring the pilot into lava (bm7 1088_3_2 died 4 times
at t=0 in lava at 2234,930 from checkpoint 32r: a harness reload bug), and sticks (130-160 used against the WR's 78).

**Plain fall (bn1, the parent's check; same controller, no Featherfall):** 19/20 landed, median 730 s, best 345 s, deaths 133 (79 own
Dynamite, 32 falls), 67 sticks; no ride reached hell (17 ended in a death). Featherfall stays for this controller. The WR falls without it
(research: one stick down a second, falling behind it), which is a different technique that keeps pace behind a falling stick; that is
the next candidate for KernelFork rollouts (claude/llm-director, not merged here yet).

**Tree shake and fruit (chain_ht, flag tree_shake, 15 runs to x_grenades).** 35 shakes over the 15 runs: the hook rarely finds a trunk in reach in walk mode. The chop already drops
fruit (the old route kept ~1 a run and never ate it); about one a run is eaten now (Well Fed, buff 26). x_grenades done at 1,795 s median against 2,055 for chain_h, within the spread.

**Trees near spawn (85 accepted seeds rescanned, trunk tiles within 80 columns of spawn).** Median 264, best 571 (2034). Bench: 47 286, 1266 262, 1088 223, 1836 193, 2345 165.
Most trunk and gold: 1734 (467 trunk, 16 trees 15+ tall, 12.6 g paper), 1923 (448, 9.7 g), 1966 (448, 9.0 g), 2004 (386, 10.5 g).

**Real-leg price of the tall-tree seeds, 2026-11-08.** 15 unpriced seeds with 299+ trunk tiles got `chest_price` runs (campaign3, nodes 3-5) and
`seed_deep` rows; tours from the 11-05 rule's version of `price_tour.py` (the shop-opening version moves 1088 from 32.7 to 22.1 g and 2219's
400 s from 19.3 to 5.0, so the rule keeps the version it was defined on). Paper gold does not carry over: most tall-tree worlds are poor on real legs.

| Seed | Trunk tiles | Trees 15+ tall | 400 s tour | 520 s tour | Runway | Shaft solid rows | Boots |
|---|---|---|---|---|---|---|---|
| 2062 | 396 | 13 | 11.0 g | **31.8 g** | 303 | 343 | Sand Boots |
| 1769 | 335 | 11 | 11.0 g | 19.0 g | 316 | 332 | - |
| 1966 | 448 | 16 | 11.8 g | 18.7 g | 222 | 406 | - |
| 1359 | 421 | 15 | 13.2 g | 17.4 g | 400 | 361 | - |
| 2004 | 386 | 14 | 14.3 g | 16.3 g | 309 | 442 | - |
| 2034 | 571 | 23 | 11.9 g | 15.0 g | 268 | 284 | - |
| 1734 (priced before) | 467 | 16 | 17.2 g | 22.1 g | 400 | 392 | - |
| 1327 (priced before) | 476 | 18 | 17.2 g | 21.7 g | 275 | 386 | - |

The other nine: 9.6-16.2 g at 520 s. Only 2062 meets the 23 g rule.

**Bench re-picked: 2062 replaces 2345.** Of the worlds that meet the rule (23 g+, bottle, runway 175+, shaft), trees break the tie: 2062 beats 2345 on gold
(31.8 against 26.6), trunk (396 against 165), runway (303 against 226) and has Sand Boots; its shaft is 85 columns out with 343 solid rows (2345: 10 out, 422).
1646 (25.4 g, 264 trunk) loses to 1836 on gold and runway (201 against 374). Bench now 1088, 1266, 1836, 2062, 47; trunk tiles 223, 262, 193, 396, 286.

**Perch from a brick slab's edge (pm4/pm5, 8 states x 2).** Thrown from the top 39 times; head in box 119/268; one more script kill on state f32_s1039_1 (4,396 Dynamite, 189 s, life 160/160).
Script kills across all perch rounds: 2.

Metrics from now on: explosive last hit, explosive majority (80% of Skeletron's damage), summon to kill. Complete runs: g3 5/30 last hit, 0 majority, 160 s median kill;
g4 1/30 last hit, 0 majority, 174 s. WR ~28 s. g4 funnel: hl_row 13/24, hl_house 13/13, home 13/13, door 13/13, Skeletron 8/13, trip 2 8/8, summon 4/8, Wall 1/4, product 4.2%.
g4 is down on g3 from hl_row on, a step the g4 changes barely touch; cause not established.

## Skeletron by explosives: what was tried

Bench: 8 pre-summon states, 2 runs each, harness kit of 40–60 sticks for the Dynamite rows. The bow's `sk:count1,walk` is the baseline.

| Variant | Won | Explosive damage | Killed by explosive |
|---|---|---|---|
| Bow | 11/16 | 0 | 0 |
| `gspin`: Grenades in every spin | 4/16 | 7,500 | 1 |
| Pit, one pile 9 columns out (p6) | 8/16 | under 1,100 | 0 |
| Pit, two piles 5 columns out (p7, 12 runs) | 7/12 | 1,533 | 0 |
| `line3`, stick line before the spin (l3) | 0/16 | 5,504 | 0 |
| `line3` + `gspin` (l4) | 3/16 | 3,632 + 11,291 Grenade | 2 |
| `gfin15` standing throws (r1) | 5/16 | 7,219 | 2 |
| **`gfin15` with the bottle hop (r3)** | **7/16** | **7,103** | **5** |

`gfin15`: the bow's fight down to 15% of the head's life, then Grenades only. Standing throws can't reach the hover head, so the pilot jumps with the
bottle from 6–14 columns off and throws from under 200 px: 16–20 Grenades, wins at 122–167 s.

Dynamite is not the tool here, on this evidence: only 33 of ~400 line blasts had the head in the box (median 13 columns and 13 rows off). Wood
Platforms can't make the WR's ledge: sticks fall through them (AI_016; `shaft_feed` depends on it). Solid blocks break at the first blast. So the
platform stand was not built. The WR's 18-stick kill is not cloned.

## Shaft: Bomb against Dynamite

Kernel: `Projectile.PrepareBombToBlow`, `Kill`, `ExplodeTiles`, `Item.SetDefaults`.

| Item | Blast radius | Fuse | Throw | Price | Box reaches pilot | Rows per throw, paper | Measured |
|---|---|---|---|---|---|---|---|
| Dynamite | 7 | 300 ticks | 40 ticks | 20 s | 9 rows | 6 | 2.7–5.2 rows (open rows included) |
| Bomb | 4 | 180 ticks | 25 ticks | 3 s | 5 rows | 2–3 | 0.8 rows |
| Grenade | none: not in the tile list | 180 ticks | 45 ticks | 75 c | – | 0 | dropped |

`StickSim.Crater` was wrong: Kill sets the projectile back to 10 x 10 before ExplodeTiles, so the circle sits on the stick, not 100 px up
and left. Fixed. The Wall and hellevator planners call `StickSim.Throw` with no blasts, so neither reads it; their plans don't change.

`shaft_feed` is new: a Wood Platform over the hole, sticks straight down through it, the bottle's jump before the floor. Measured stage: 40
sticks open 110–210 rows in ~30 s, against 1.4 rows/s by pick. 83 sticks reached 395 rows in 98 s on s1088. Measured to the hell landing,
10 states per plan, 7 of the 40 still unfinished when counted:

| Plan | Reached hell | Median s | Best s | Deaths | Stock used in a full stage |
|---|---|---|---|---|---|
| Pick only | 9/10 | 635 | 456 | 2 | 0 |
| Dynamite stages of 120 rows | 6/10 | 620 | 393 | 8 | 23–43 sticks |
| Dynamite stages of 240 rows | 6/10 | 588 | 450 | 9 | 42–83 sticks |
| Bomb | 9/10 | 683 | 396 | 5 | 84 bombs |

Same state, feed that ran against pick: s1266_1 450 against 627, s1088_1 519 against 635, s1088_5 588 against 790. On 4–5 of 10 states
the feed never starts ("no room to prime"), and the second perch nearly always fails, so the pick does the rest. WR 129 s; f33's rim feed 604 s.

With the platform bridge laid cell by cell (s4d, 240-row stages): reached 9/10, median 536 s, deaths 6, against pick's 9/10, 635 s, 2 deaths. Reach
now matches pick. Not in the chain route yet: deaths are 3x, and it costs 8–17 g the first shop must find.

Paper Pareto at measured rates, `scripts/shaft_search.py` on real tiles, best column within 100 of the pilot. **It assumes every stage works,
which has not happened yet**, and its pick-only column is 351–443 s against 635 s measured.

| Seed | Solid / open rows | All Dynamite | 50% | 25% | 25% Bomb | Pick only |
|---|---|---|---|---|---|---|
| 1088 | 554 / 304 | 126 s, 23.6 g | 270 s, 11.8 g | 338 s, 5.9 g | 388 s, 4.9 g | 406 s, 0 g |
| 1266 | 607 / 287 | 143 s, 25.8 g | 293 s, 12.9 g | 368 s, 6.4 g | 423 s, 5.3 g | 443 s, 0 g |
| 1836 | 473 / 393 | 116 s, 20.1 g | 238 s, 10.0 g | 294 s, 5.0 g | 337 s, 4.2 g | 351 s, 0 g |
| 2345 | 479 / 361 | 116 s, 20.4 g | 239 s, 10.2 g | 297 s, 5.1 g | 340 s, 4.2 g | 354 s, 0 g |
| 47 | 501 / 496 | 124 s, 21.3 g | 253 s, 10.6 g | 314 s, 5.3 g | 359 s, 4.4 g | 374 s, 0 g |

Bombs save 17% of the gold per row (3.5 s/row against 4.2 s/row, measured) at under a third of the speed. No Bomb plan matches a Dynamite
plan. The 3 s price looked like a quarter of the cost only because the paper rows were 3.5x too high. Why Bombs make 0.8 rows is not known yet.

Rows per stick: the WR's ~10 counts open rows. These lines are 35–50% open, so ~59 sticks and 15 Bombs over ~850 rows fits ~6 solid rows a
stick. Rim feed's 2–4 came from angled throws hitting crater walls and a fuse that reaches ~290 rows. This is inferred from counts; the WR
frames were not re-read. His hotbar carries Wood Platform 116 and Rope 505.

Detours (`--detours`, second layer, kept apart): 1–3 chests sit within 10 columns of the best line on each seed and pay at ~1.5 g for ~5 s,
at the tour's 0.05 g/s bar. The value is a flat guess, not priced per chest. Crystals are skipped.

## Fixed bench

`scripts/bench_seeds.json`, re-picked 2026-11-05 at the user's ruling, because the first pick used paper tours. Rule: the 520 s tour on
the pilot's own plans at 23 g or more (9 of 90 screened worlds), a reachable bottle, a runway of 175+ tiles, a usable shaft, boots if
the choice is close. Keep it fixed from here. Seed 47 stays as the regression seed and does not meet the rule. 1652 failed on its
114-tile runway; 2219 on 21.7 g.

| Seed | 400 s tour | 520 s tour | Hermes in reach | Explosives in reach | Bottle dx | Jungle dx | Dungeon dx | Shaft solid rows | Runway |
|---|---|---|---|---|---|---|---|---|---|
| 1088 | 16.8 g | 32.7 g | 1 | 9 Grenade, 13 Bomb | −453 | −612 | 1392 | 382 | 400 |
| 1266 | 17.0 g | 28.8 g | 1 | 3 Grenade, 38 Bomb | 295 | 492 | −1499 | 318 | 332 |
| 1836 | 16.0 g | 25.9 g | 0 | 14 Grenade | −390 | −596 | 1422 | 398 | 374 |
| 2062 (was 2345 until 2026-11-08) | 11.0 g | 31.8 g | 0 (Sand Boots) | 4 Grenade, 30 Bomb | −508 | −489 | 1527 | 343 | 303 |
| 47 | 7.1 g | 16.7 g | 1 | 14 Bomb, 2 Dynamite | 405 | 722 | −1307 | 359 | 400 |

Shaft: the best column within 100 tiles of spawn. Runway: longest open hell row through that area, in tiles; the Wall run needs ~175.
It stands in for the Wall's mouth fit, which isn't scored directly.

## Luck

Route setting `"luck": 1`, the game's cap, set through the game's `ModifyLuck` hook. It is logged in every row and summary and
is not a grant. Smoke run: rows read luck 1, weapon grants 0, audit 0.

It barely matters. It changes no chest, shop price, NPC move-in or enemy spawn. What it moves, at luck 1:

| Roll | Normal | Luck 1 |
|---|---|---|
| Heart from a kill (1 in 6) | 16.7% | 26.1% |
| Golden Key (1 in 65) | 1.5% | 2.2% |
| Other drops and pot Coin Portals | p | about 1.4 p |
| Coins from a kill | one roll | better of two, always |
| Our damage / damage taken (±15%) | mean 0 | +5% / −5% |
| Gold critters (1 in 400) | 0.25% | 0.35% |

Bones are unaffected: they drop at 97–100% already. Hearts and the 5% damage swing are the useful part, small next to seed choice,
which moves the 245 s tour from 17 g to 48 g.

## Grants

Weapon grants: 0 from now on. `weapon_grants` is in each run's summary; `run_campaign.py` fails a run with any.

| Step | Grant | Status |
|---|---|---|
| `h_house` | 1 explosive | **Removed** |
| `hl_down` | Grenade 116, Bomb 14, Throwing Knife 194 | **Removed** |
| `w_sticks_check` | Dynamite 30 | **Removed** (not in the request; it is an explosive) |
| `h_house` | Copper to 50 silver | Stays, logged, until the tour replaces it. It funds shop purchases, so it reaches weapons indirectly |
| `hl_down` | Hermes Boots | Stays, logged, until the tour replaces it |
| `x_potions` | Sand 8, Mushroom 8, Stone 20 | Stays, logged; goes with `x_potions` |
| `k_jester` | Helmet | Stays, logged; goes with the kit |
| `w_bucket_check` | Empty Bucket | Stays, logged |

Other paths checked: the starting kit is the game's own (Copper Shortsword, Pickaxe, Axe). `Kit.Grant`, `HarnessKit` and
`GuardBench` give items but are harness-only, and the campaign route uses none of them. The bow and arrows are crafted.

## Funnel, f30, with hand-offs

hl_row 17/29 (59%) → hl_house 13/17 (76%) → home 13/13 → door 13/13 → Skeletron 12/13 (92%) → trip 2 11/12 (92%) →
summon 6/11 (55%) → Wall 3/6 (50%). Product 10.3%, equal to 3 kills from 29 runs.

### fb1: the hellevator as a KernelFork search (2026-11-08, partial)

The ride (`fork_hellevator`, ForkRideTask) uses plain falling, no Featherfall, and 250 Dynamite. Every 30 ticks it takes a 40 x 290 region and rolls 31 open-loop plans 330 ticks on the real kernel:
- steer;
- throw now or wait 30 ticks, and the angle;
- pickaxe at the floor;
- perch and drop;
- climb with a platform at each jump's apex;
- and the current plan carried on.

The score is depth gained, minus a death or hurt (including a pending fall by the game's rule, and a live stick whose blast box holds the pilot), minus ending on a ledge. Live sticks below that will miss the pilot add the rows they will dig.

Same bench as bm/bn (10 surface states x 2):

| | landed | slice median | best | deaths | ride reached hell | sticks per ride |
|---|---|---|---|---|---|---|
| fb1 fork search | 19/20 | 528 s | 338 s | 23 | 0/20 | 0 (34 in 2 rides) |
| bp pick only | 17/20 | 843 s | 539 s | 31 | - | - |
| bm7 Featherfall ride | 19/20 | 494 s | - | 58 | - | - |

Search cost: Take 7.5 ms, rollouts 2.1 s per decision (about 4x slower than real time). Real ticks followed the rollouts on 212,923 of 213,310 checked ticks (387 partings, mostly float noise).

**Blocker (measured):** the search ends up as a guided pickaxe dig. In a 2-wide shaft every throw is lethal at its fuse (210-218 damage at tick ~300-329). The climb-and-throw plans gain 8 rows, which is short of the 250 px blast box. The rides stall in 20 s windows at rows 236-726, and the navigator takes over. The WR's falling cycle is not in the plan library yet.

**Fixed on the way:**
- KernelFork's tile stride (Main.tile.Height): Take/Restore never restored the pilot's own column on small worlds.
- Player.hitTile, now deep-copied.
- Combat/guard layers overriding a search step's real ticks (TaskExec.OwnsControls).

### Blast envelope, ladder and carpet A/B (2026-11-09, partial)

**Dynamite (type 29), from the code:**
- The fuse is ~297 ticks. At timeLeft <= 3 the stick resizes to 250 x 250 px with 250 base damage, and breaks tiles in radius 7.
- The owner is hurt only on the tick timeLeft <= 1 (BombsHurtPlayers). The hurt needs a rectangle intersection with the player's hitbox, a player not immune, and a dodgeable hit; there is no falloff.
- Falling sticks pass through platforms (fallThrough stays true).

**Envelope, measured** (blast_envelope; 4 states; one stick resting on the floor; pilot on a dx/dy/vy grid at the blast):
- Hurt (lethal at 100-140 life) whenever |dx| <= 8 tiles and the feet are from 4 below to 8 above the stick.
- Safe with the feet 9+ tiles above standing, or 10-12 above while falling at 5-10 px/tick, or 9+ tiles sideways.
- Each stick opens 6-7 rows.

**Kit correction:** the bench pilot already wears Cloud in a Bottle, Hermes Boots, Feral Claws and Sandstorm in a Bottle. The granted Flying Carpet went into accessory 5.

**Bench** (10 surface states x 2, plain fall, 250 Dynamite):

| arm | landed | slice median | best | deaths | ride to hell | sticks/ride median (max) | rollouts per decision | plans |
|---|---|---|---|---|---|---|---|---|
| pick only (bp) | 17/20 | 843 s | 539 s | 31 | - | - | - | - |
| fork, no carpet, ladder in set (fn1) | 19/20 | 566 s | 373 s | 8 | 0/20 | 0 (6) | 3.06 s | 45 |
| fork + carpet (fc3) | 20/20 | 566 s | 346 s | 22 | 0/20 | 0 (41) | 3.07 s | 45 |
| fork + carpet, Jump from the floor (fc4) | 17/20 | 594 s | 348 s | 33 | 0/20 | 0 (2) | 3.13 s | 49 |

**What the search chose (top 8 plans per ride, summed):**
- fn1: pick 5669, ladder 557.
- fc3: pick 4312, ladder 478, carpet 153.
- fc4: pick 1982, carpet 740. Its rides stall sooner (median depth 40 rows).

**Blocker, measured: the bootstrap.** Every bench state starts on a closed floor (the surface, or the bottom of a dug 2-wide shaft). Within the 330-tick horizon (about one fuse), no plan gets the pilot 9+ rows over a resting stick and then lets it blow. So the search keeps the pickaxe, or hovers without throwing.

The WR's cycle (research e0767df: braking with the carpet, the blast front more than 33 tiles below) runs once there are open rows below. It starts from a natural chasm.

**Seeds** (carpet_scan.py over the 1377 screened seeds 1000-2653):
- 129 have a Flying Carpet in a pyramid chest within the prefilter's bound; 127 have the Sandstorm in a Bottle, and only 2 have both.
- Of the 129, 79 also have a double-jump bottle within the bound (Cloud 1288, Blizzard 202, Sandstorm 127 in-bound chests overall), and all 129 have one somewhere above hell.

### Phased ride: Head / Rain / pick (2026-11-09, partial, did not meet the bar)

Flag `ride_phased`; the candidates are 19 structured phase actions plus the current plan carried on. Horizon 600 ticks, 60 committed. An own blast's hurt rejects a plan.
- **Head:** lob a stick into the column every 45 ticks from 10 tiles aside until D in {14, 21, 28} rows are open, then walk over and drop in.
- **Rain:** keep the feet G in {10, 12, 16} rows over the danger row (the nearest own live stick below, else the floor); a stick straight down every 45 or 75 ticks; brake on the carpet or a platform; drop through at G+4; climb (jump, the two bottle jumps, a platform) when closer.
- **Pick:** 3 pickaxe plans.

Benched from the surface (w_shaft start, 10 states x 2) and from mid-shaft (checkpoint 31, 4 states):

| arm | landed | slice median | best | slice deaths | ride deaths | rides to hell | ride depth median | decisions pick / rain / head |
|---|---|---|---|---|---|---|---|---|
| surface, no carpet (pn2) | 20/20 | 634 s | 379 s | 23 | 2 | 0/20 | 136 rows | 3006 / 584 / 166 |
| surface, carpet (pc2) | 20/20 | 643 s | 375 s | 39 | 26 (Zombie 28 hits, own Dynamite 11) | 0/20 | 197 rows | 3179 / 65 / 543 |
| mid-shaft, no carpet (rn2) | 4/4 | 664 s | 290 s | 5 | 0 | 0/4 | 14 rows | 418 / 32 / 36 |
| mid-shaft, carpet (rc2) | 3/4 | 1089 s | 302 s | 13 | 0 | 0/4 | 58 rows | 308 / 15 / 45 |

Cost: Take 8-11 ms; rollouts 2.4-2.6 s per decision (20 candidates x 600 ticks); a decision every 60 ticks, so about 2.5x slower than real time. Partings: 98 of 226,756 checked ticks (pn2), 159 of 224,150 (pc2).

The best single ride (smoke pc1, 1088, carpet) went from the surface to row 592 in about 60 s on Rain, then died to a fall past the horizon.

**Blockers, measured:**
1. The search still takes the pickaxe in about 75% of decisions. A Head's payoff (one fuse plus the chain) mostly lands past what the depth score credits.
2. With the combat layer off (OwnsControls), surface Zombies kill the pilot during Head at night (pc2: 28 hits).
3. Rare big partings, where the real floor breaks under a standing rollout (pc1, row ~767), near the Explosives deaths. Cause not yet named.

## Shaft round 3 (2026-11-10): two bugs that voided every earlier shaft bench, then a valid no-carpet bench

**The carpet arm is dropped.** The user ruled that the Sandstorm in a Bottle beats the carpet and that a carpet pyramid is a reroll. The shaft skill is for the bottle kit only.

### Bugs found (97bf5b7)
1. **Restore wiped the rollout's readings.** `KernelFork.Restore` puts back every BossPilot static and snapshotted object, including the ride task's own fields.
   - endSticks, endVy, endFloor, endBad and endFallStart were reset before Score read them.
   - Every earlier score used the real state: stick value 0, no pending-fall check and no own-blast check at the horizon.
   - Fixed with a per-rollout `End` object allocated after Take.
2. **The Dynamite slot held Wood.** On the checkpoint-30 surface states, slot 12 holds 232 Wood and the kit's sticks sit elsewhere.
   - The swap fired only when slot 12 was empty, and the throw check looked at the stack, not the item type.
   - No surface Head/Rain plan ever threw a stick. fb1, fn1, fc3/4, pn2/pc2 and pn3/pc3 are void for throw plans.
   - Fixed by swapping by item type (`HasSticks`).
3. **Head with no progress won the safe tier.** pn3: 20/20 rides stalled at the start, with no movement and 94 % "structured safe" wins. A structured plan now needs progress for tier 2: 2+ rows gained, or a live stick below at the horizon.

### Bench pn4 / rn4 (bottle kit, no carpet; same 10 surface states × 2, 4 mid-shaft states)
| arm | runs | slice median | best | deaths | rides to hell | wins (structured / pick / unsafe) | leaks per ride | partings per decision | per decision |
|---|---|---|---|---|---|---|---|---|---|
| pick-only (reference) | 20 | 843 s | | 31 | 0 | | | | |
| pn4 surface | 20 | 536 s | 344 s | 28 | 0/22 rides | 36 / 56 / 8 % | 0 | 0.22 | rollouts 66 ms, Take 1.0 ms |
| rn4 mid-shaft | 4 | 668 s | 213 s | 13 | 0/4 | 28 / 69 / 4 % | 0 | 0.69 | rollouts 53 ms, Take 0.8 ms |

- The time counts per decision are averaged over all candidates. A decision runs about 21 rollouts of 600 ticks; the worst decision took 3.5 s.
- **Fork test (fs9, 2062_3):** with fork_test owning its controls, all four whole-world tests pass (world_same, real_part −1). The earlier partings came from the combat layer acting in the test's real ticks. The old-region test still parts, as expected.
- **What the per-kind scores show** (pd5 smoke, 1266_1):
  - Head opens 19–27 rows and wins tier 2 at the surface.
  - Rain then drops into the opened column, can't climb back 9+ rows inside the 2-wide shaft, and takes its own blast at about tick 300.
  - After that the pickaxe wins the safe tier by default, and the ride stalls 0–130 rows down.
- **Deaths:** Explosives tiles 9, boulders 5, own Dynamite 2, fall 2.
- **Partings are high** (207 of 925 decisions) now that real sticks fly. Not yet explained.
- **Done criteria:** ≤200 s is not met. Deaths ≤31 is met (28). No new grants.
