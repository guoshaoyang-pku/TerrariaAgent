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
| 2345 | 16.3 g | 26.6 g | 0 | 8 Grenade, 11 Bomb | 205 | 641 | −1541 | 422 | 226 |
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
