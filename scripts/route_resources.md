# Classic WR route: resource plan (scripts/campaign_wr.json)

What each phase needs, where the route gets it, and what it still falls short of on fresh-character runs. Numbers are medians of the first fresh batch (fr_s47/fr_s55/fr_s308, 30 runs from o_wood, 2026-11-03; segments.jsonl items_gained/items_used, first attempt of each step). Editor grants (segment `grant`, logged as `editor_grants`, outside the cheat audit) fill only what the route is still short of, never what it already gets. The goal is to drive them to zero.

| Phase | Need | Source on the route | Fresh-run median | Short (fr batch) | Grant now |
|---|---|---|---|---|---|
| Opening (o_*) | ~30 Wood: bench, sword, bow | o_wood chop 100 | +103 Wood | – | – |
| Desert (d_*) | Sandstorm in a Bottle | d_bottle (pyramid chest), +54 Wood on the way | 1.2 s purse | – | – |
| House (h_*) | ~140 Wood: walls 33, 5 benches 50, chairs 16, doors 30; 3 Gel, 8 Torches | h_wood chop 280, h_gel hunt | +153 Wood, +9 Torch | – | – |
| Jungle (g_gate, j_*) | Stone 27 + Wood 27 for 750 arrows; money for the Demolitionist; accessories | j_chests crawl (coins, potions, webs), digging | +675 Wooden Arrow, purse 0.66 → 0.88 g | j_chests death 11/30 | – |
| Prep (x_*) | 300 Flaming Arrows (30 Torches); 20+35 Cobweb (hell house beds); 5 Mushroom + 10 Gel + 6 Sand (→ Glass → Bottle) for 10 Lesser Healing Potions; 116 Wood | x_flaming, x_webs/hl_webs, x_mush, x_gel, x_sand, x_potions | +300 Flaming, +3 Mushroom, +0 Sand | **x_sand timed out 16/16 (seeds 55, 308)** → x_potions "missing Glass" 8/30; **x_mush 3 of 5** (seed 47) → "missing Mushroom" 2/30 | x_potions: SandBlock to 6, Mushroom to 5 |
| Hell (hl_ore, x_hellevator, hl_house) | 109 Iron/Lead ore = 33 bars (anvil, Sawmill, ore bow 7, Empty Bucket 3, helmet 15); 35 Cobweb; house wood | hl_ore, hellevator blasts (+112 Stone, +33 Cobweb) | +55 Lead Ore | hl_ore timeout 10/30 | – |
| Skeletron (k_*) | ore bow + helmet + bucket (k_kit); ~700 arrows, 400 Flaming; 100 Grenades (71 c each) | k_bow_ore / k_kit ore, k_wood/k_stone/k_arrows, k_grenades (shop) | purse 2.9 g at k_grenades | **k_kit without a helmet 5/9**; k_jester "missing FallenStar" 3/9 (optional) | k_jester: one helmet (Iron) if none is held or worn |
| Bones, WoF (k_bones, w_*) | 30 Bones; 40 Dynamite (Skeletron's 5 g pays); bench, door, bucket wood | k_bones, w_sticks | +30 Bone, +40 Dynamite, purse 10.5 g | w_sticks money short 3/20 (A/B batch) | – |

## Not resources: what ends the fresh runs (fr batch, 0/30 WoF)
- **hl_house: 18 of 30 runs never got past it.** 76 lava deaths ("other 2"), then Hellbats and Burning Spheres. The traces show the pilot knocked off a bridge's head over the lava lake between the hellevator's landing and the house site on the row's start (fd4bea7 moved the house there; earlier fresh batches died about once per 4 runs here). Fix in progress: over a lava lake the fight never dodges and steps back to 4 tiles of footing first (Combat.Fight, Navigator.OverLava).
- x_hellevator stalls ("cannot dig", "no path") leave the pilot above the underworld: hl_house "not in the underworld", 9 runs.
- Skeletron (bow fight, before the sk:count1,walk stopgap and reload_to): 4 of 9 runs that reached it.

## Grant total per batch
| Batch | Runs | Grants (items) | Notes |
|---|---|---|---|
| fr (baseline) | 30 | 0 | no grants; WoF 0/30, Skeletron 4/30 |
| f2 (round 1) | 30 | 108 (SandBlock 72, Mushroom 36) | WoF 0/30, Skeletron 8/30 (sk:count1,walk; reload_to). Sand granted on every s55/s308 run: x_sand never gets it there. The helmet grant never fired: k_kit called the worn Lead Helmet "missing" (counted the bag only; fixed). x_potions "missing StoneBlock" 5/10 on s308 (Furnace): StoneBlock to 20 added. |
| f3 (round 2) | 30 | 312 (StoneBlock 216, SandBlock 67, Mushroom 29) | WoF 0/30, Skeletron 10/30 (s55 phase median 17:21 vs WR 13:00). w_site near the landing: hell deaths s55 59→32, s308 39→25, s47 16→17. Stone is granted on most runs: the arrows (j_arrows, x_arrows) spend it before x_potions' Furnace, so the plan needs ~20 stone kept back there. |
| f4b (round 3) | 30 | 178 (StoneBlock 85, SandBlock 73, Mushroom 20) | WoF 0/30, Skeletron 15/30. d_sand timed out on every s55/s308 run with no sand: DigTask matched dirt for every item but stone (x_sand had the same bug since it was added; fixed after f4b). Stone still short on s308 (x_arrows "missing StoneBlock" 3/10 with the 20 kept back). |
| f5 (round 4) | 30 | 252 (StoneBlock 195, SandBlock 43, Mushroom 13, IronHelmet 1) | WoF 0/30, Skeletron 12/30 (s308 7/10, phase median 17:57 vs WR 13:00). Sand fixed on s55 (73 → 9); s308 still 34. Stone: the 20 kept back starved x_arrows on s308 (7/10): j_stone 30 → 60. |
| f6 (round 5) | 30 | 292 (StoneBlock 193, SandBlock 85, Mushroom 84) | WoF 0/30, Skeletron 7/30 (regressed from 12). hl_house deaths up (16 runs ended there): the survival session's lava rail went up in every guarded step, not only w_row (Hellbat deaths 17 → 44, Burning Sphere 13 → 28) and spent the house's wood; gated to w_row after f6. Mushroom grants rose with 15 potions (x_mush brings ~3). |
| f8 (round 6) | 30 | 324 (StoneBlock 179, SandBlock 72, Mushroom 60) | WoF 0/30, Skeletron 8/30 (phase median 16:07 s55, 18:30 s47 vs WR 13:00). Rail limited to w_row; ruin blocks a hard reject in the row site (options: s47 straight 3 / stepped 3 / none 4; s55 past the ruin 7 / none 3; s308 none 9 / past 1). hl_house deaths end 17 of 30 runs. |
| f10b (WR hell kit, step 1) | 30 | 248 (StoneBlock 164, SandBlock 69, Mushroom 64) | WoF 0/30, Skeletron 14/30 (s308 7/10, s47 6/10). The hell house's pieces crafted on the surface (x_kit_), 60 Grenades bought before the hellevator. Hell trip (landing to Recall) median s308 2:35 / 3 hits (f9: 11:59 / 23), s47 6:53 / 12, s55 7:55 / 22 (WR 82 s, 2 hits); travel 35-57 % of it. x_kit_bed failed 20/30 in a cave (no flat ground): x_kit_home first. 4 stray Walls in w_row (Guide dead): both doors shut in every phase. |

## After f3: what ends the runs now
- Past Skeletron, the Wall's row: w_row deaths, "cannot get onto the row: no path", "keeps falling off the row", timeouts (8 of the 10 runs past Skeletron).
- x_hellevator stalls (hl_house "not in the underworld"): 6 runs.
- hl_house deaths: 6 runs (was 14 in f2).
