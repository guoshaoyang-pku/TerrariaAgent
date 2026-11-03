# Classic speedrun WR study (text-only pass)

Scope: 48 Normal-difficulty Moon Lord runs from speedrun.com (game `kdk4e21m`, category `zd3yzvn2`), listed in `runs.csv`. Of these, 36 are on YouTube and had description, chapters, top comments and auto-captions fetched (captions-only via yt-dlp, no video downloaded); 12 are Twitch or bilibili and carry only leaderboard data.

Mix: 1.4.4.X Random NMA top 14, Seeded NMA top 3, 1.4.5+ NMA top 3, older 1.4.x NMA (3 each), 1.3 NMA and 1.3 Glitched (8 runs), and 1.4.4 Glitched (5 runs) for context. Glitched runs (3–8 minute any% skips) are in the CSV but not used for route conclusions.

**How strong the evidence is.** It is weak for the questions that matter most. Almost no WR-tier runner talks, and the Sn0wMak3r WRs have no captions and almost no description. What the text gives us is chapter timestamps for 11 runs, a few runner comments, and some caption lines from two streamed runs. The money, Merchant, Demolitionist, dynamite count, grenade count and Skeletron life and gear fields are `unknown (needs frames)` for nearly every run. Statements below are marked **[src]** (quoted from a description, caption or comment) or **[inf]** (inference). Terraria game-mechanic facts are from general knowledge and should be checked against our kernel data.

The speedrun.com guides (`/guides/bnjag` and others) sit behind a bot check and returned 403 to both the built-in browser and WebFetch, so they were not read. The earlier KB note says the same.

## 1. The WR has moved

- Sn0wMak3r has a newer WR: **46:32 on v1.4.5.8** (2026-09-22), Random Seed NMA. Our 48:12 reference (1.4.4.9, 2026-01-11) is now second. Video: https://www.youtube.com/watch?v=nQH2wRw3Mds. The description reads "no arms dealer again but nice cell" and "weapons' modifiers are so bad" **[src]**. Top comments say the Moon Lord died before the builder potion ran out and that Skeletron was fought "13 minutes in" **[src]**.
- 1.4.5+ is a different version from our 1.4.4.X target. Check whether our mod build matches the version we are copying.
- Runner-up cluster on 1.4.4.X Random NMA: 51:46 (benshapirohamburgerhelper), 52:35 (tjruk), 52:42 (afroman). Earlier history: 1.4.3.x was 78–92 min in 2022; the sub-60 jump came in 2023–2025.
- Seeded (fixed seed `1.1.2.1057617676`, small crimson): Sh00g7 43:01, Goobanator 49:07.

## 2. Common core route (chapter data, 6 chaptered 1.4.4 runs)

| Milestone | benshapiro 51:46 | afroman 52:42 | Sh00g7 54:36 | Sn0wMak3r 48:12 (timer) |
|---|---|---|---|---|
| Pyramid / desert | 0:27 | 0:24–2:10 | n/a | ~0:30–2:00 (KB frames) |
| House | 2:10 | 0:24 | 1:40 | ~2:30–3:00 (KB frames) |
| Jungle loot | 4:15 | 2:10 | 3:45 | ~3:30–5:30 (KB frames) |
| Hellevator | 6:40 | 6:08 | 7:10 | KB frames: 7:00–9:00 |
| WoF bridge | — | — | 11:00 | n/a |
| Crimson / vertebra | 10:52 | 10:55 | – | KB frames: 11:00–12:30 |
| Skeletron | 13:02 | 13:01 | 14:15 | 13:14 |
| Wall of Flesh | 15:27 | 16:39 | 17:20 | 16:19 |

Order in every one of the 1.4.4 runs: pyramid or desert chests, small house, jungle loot, hellevator, crimson vertebra (needed to summon Skeletron), Skeletron, dungeon and bones, Wall of Flesh. Skeletron lands at 13:00–14:15 and the Wall of Flesh 2.5–4 minutes later. This matches our order (desert bottle, house, jungle, hellevator, hell house, Skeletron plus bones, WoF) **[src]**.

After the Wall of Flesh: Molten Pickaxe, altars, souls of Night and Light, ores, Shimmer, then Destroyer (30–34 min), Prime and Twins, Plantera, Golem, Cultist, the four pillars, Moon Lord.

**Older runs (2021–22)** put Skeletron at 15:00–18:00 and the WoF at 18:00–25:00, with the same order. The 2022 field already had hellevator before Skeletron and bones from the dungeon.

## 3. Branch points where runs differ

1. **WoF bridge timing.** Sh00g7 has a separate "WoF Bridge" split at 11:00, before Skeletron at 14:15 **[src]**. The other chaptered runs fold the bridge into the Wall of Flesh chapter. Building the bridge in the hell trip before the dungeon trip is consistent with a short round trip hell → dungeon → hell **[inf]**. His pace is slower overall (WoF 17:20), so this is not proven faster.
2. **Skeletron-first vs Wall-first.** All runs here do Skeletron first. The 2022 tek_69 split has Skeletron at 17:56 and the WoF at 25:01. The reason is the dungeon trip: it passes the Bone/vertebra area, and the Skeletron drops are needed later **[inf]**.
3. **Pyramid first vs house first.** benshapiro goes pyramid search first (0:27), then housing (2:10). afroman builds houses at 0:24 and does "Pyramid and Jungle" from 2:10. Both reach the hellevator within 30 s of each other (6:08 vs 6:40) **[src]**; the difference is small.
4. **Arms Dealer.** The 46:32 WR does not use one ("again" suggests the earlier WR route skipped it too) **[src]**. tek_69 only built the Arms Dealer house after the mechs (52:51) **[src]**. For us: no Arms Dealer in the pre-WoF route.
5. **Nurse.** benshapiro's comments note the Nurse moved in, and one commenter says he did not need the Eclipse for her **[src]**. This concerns the later part of the run; the pre-WoF route has no Nurse in the sources we have.
6. **Souls.** Souls of Night are farmed after the WoF in the Underworld, on crimstone (KB frame notes). Two-dynamite throws at the souls are advised by one commenter **[src]**.
7. **Mech order.** Destroyer separate from Prime and Twins in benshapiro, Sh00g7 and afroman (31:17–35:20); Sn0wMak3r kills the Twins and Prime together **[src, KB]**.
8. **Time lost on single misses.** afroman: 40 s from forgetting the Pwnhammer **[src]**. Plantera at 17 min for tjruk in 2022 **[src]**. Bulb search is 5–8 min in most runs, which makes Plantera RNG-heavy.
9. **Hellevator pace.** 3:32 to hell in Patrik2569's (seeded) run; 6:08–7:10 for the random-seed field. Earliest hellevator chapters in the older field are 9:42 (tek_69) and 12:34 (PsiOnyx 2022) **[src]**.

## 4. Classic money plan for dynamite and grenades

What the sources say:
- **30 gold** from the pyramid, together with the Sandstorm in a Bottle, in the alacarra stream (caption 2:03) **[src]**. This seems to match our desert bottle opening.
- **40 gold on entering the jungle** (6:03) with the remark "now you buy dynamite" (5:35) **[src]**.
- Jungle bags are worth ~10 gold if sold (8:03) **[src]**.
- PsiOnyx (66:30 run): "17 gold out of jungle" **[src]**, i.e. the variance between seeds is 17–40 gold.
- A chat comment in the stream says Crimson (brain) loot sold funds "half the run" **[src, speaker unclear]**; the stream speaker also says he makes Crimson armor to lower costs. Treat as unverified.
- afroman: bought grenades at ~6:35 ("should have bought more grenades") and ran short of dynamite at 22:28 ("forgot to buy more dite") **[src]**. This tells us grenades and dynamite are bought **before** the hellevator at ~6:30 and that a second purchase is needed after the Wall of Flesh (when souls are farmed).
- Rules from the PsiOnyx comment: do not house any NPC other than the Guide in the wall-less spawn house until you have a gun and bullets, or the Dryad moves in **[src]**. NPC arrival affects who can be housed; NPC arrival conditions were not discussed in any source (check the kernel).

What we cannot say from the sources: how many dynamite sticks are used at Skeletron, how many grenades, or the Merchant and Demolitionist purchase lists. Gold sources besides pyramid and jungle loot are not named. No run said it sold anything to reach a target.

Implication **[inf]**: the sources point to **pyramid chests plus jungle loot** (30 + ~10 gold, plus whatever is sold) as the dynamite money, and to buying right before the hellevator, i.e. the Merchant and Demolitionist are housed at the spawn-side house around 2–6 min. For our harness, the gap is that our Classic seeds sometimes give < 50 silver. The WR route does not hide this: PsiOnyx reports 17 gold, which is comfortably above our "< 50 silver". Check whether our seeds' desert chests and pyramid loot are being sold and opened.

## 5. Skeletron method (what we know)

- **WR runners fight Skeletron at ~13:00 [src].** There is no commentary on the method in the WR videos.
- **Dynamite.** benshapiro commenters: "abusing the bosses AI to kill them with dynamite" and "gotta love le dynamite" **[src]**. The alacarra stream: "I hooked in the room ... hooked in the roof and then just started throwing Dynamite", five dynamite thrown on top of the roof before summoning Skeletron (17:53, **[src]**). That means: grapple to the dungeon roof, stay out of the boss's reach, and throw dynamite at the skull when it comes to the player. Skeletron's AI follows the player, so hanging in a fixed spot lets it re-enter the blast.
- Count, life, armor and weapons: unknown; need frames. Our 100 life with a bow failing on some seeds is consistent with the WR approach being **not** a weapon fight but a dynamite fight from the roof **[inf]**.
- Bones: afroman has a 3.6 min "Skeletron / Farming Bones" chapter (13:01–16:39); Max_Overpower (1.3) separated "Getting 30 bones" (21:52–24:54) **[src]**. Bones drop from dungeon skeletons **[inf]**; the bones farming shows up as dungeon time in the chapter lists. What the runners craft from them is not stated in the sources.

## 6. Contradictions / checks against our current route

1. **Reference time.** The reference is no longer the WR: 46:32 on 1.4.5.8. Retarget.
2. **Sh00g7 builds the WoF bridge before Skeletron (11:00)**, our route builds it after (hell house, then Skeletron, then WoF). Not contradicting, but his order saves a hell trip.
3. **No Arms Dealer in WR runs.** Our route does not use one either, so this is consistent.
4. **Money.** WR-tier money for dynamite is 17–40 gold at the jungle exit, far above our < 50 silver failure. Either our seeds do not open the same chests or we are not selling jungle loot.
5. **Skeletron method.** The WR approach seems to be throw-dynamite-from-roof, not a bow. A 100-life bow fight is not what the top runners do.

## 7. Open questions only frames can answer

1. How many dynamite sticks, grenades and bombs does Sn0wMak3r 46:32 carry at Skeletron, and how many are thrown? (Frame the inventory at ~12:30 and the fight 13:00–13:30.)
2. What is the exact money at the Merchant and Demolitionist, and the full buy list?
3. Skeletron fight geometry: where is the player (roof, platform, hook), what life and defense (armor, potions) does the player have?
4. WoF bridge: length, material, built before or after Skeletron; how much lava is crossed in the 46:32 and 48:12 runs?
5. Is save-and-quit used between steps (the "bed in hell and spawn" recall comment suggests two spawn points)? Frame: respawn after recall.
6. What is bought from the Merchant by 6:30 (grenades, arrows, bottle)?
7. Does the 46:32 run use the same hellevator method as 48:12 (minecart rails near 8:30 in the 48:12 run)?
8. The Demolitionist: how is it housed (the sources give none)?

**Suggested frame budget (needs approval before downloading):** two runs, Sn0wMak3r 46:32 and benshapiro 51:46, 480p, first 18 minutes only (about 60–120 MB each), sampled every 5–10 s around 2:00–8:00 (shopping) and 12:00–17:00 (Skeletron, WoF). No download has been done.

## 8. Frame analysis (two runs, first 18 min; video files deleted afterwards)

Runs: Sn0wMak3r 46:32 (v1.4.5.8, 854x480) and benshapiro 51:46 (1.4.4.9). Frames were sampled every 10 s (every 4 s around Skeletron) and read by Haiku agents; the Skeletron hotbar, life and boss-bar numbers for Sn0wMak3r were re-read by me from zoomed crops, which is why they are the high-confidence ones. Haiku-only readings are marked **[low]**. In-game timer = video time minus ~15–20 s for Sn0wMak3r. Cited crops are in `frames/`.

### Skeletron (the main finding)

| | Sn0wMak3r 46:32 | benshapiro 51:46 |
|---|---|---|
| Max life | **320** (16 hearts, `frames/snow_life_320.png`; 279/320 at 12:40) | **180** (Haiku, low) |
| Weapon | dynamite only (selected item 雷管) | dynamite only |
| Dynamite stack | 68 (video 778 s) → ~64 (786 s) → 54 (794 s) | 49 (782 s) → 25 (818 s) |
| Duration | summoned 774 s, dead ~800 s: ~25 s | awoke ~790 s, dead ~820 s: ~30 s |
| Life in fight | 279 → 253 → 224 → ~176 (about 100 damage taken) | 180 → 112 → 180 |
| Position | on the grass slope outside the dungeon entrance wall, on the surface, at night | at the dungeon entrance, surface **[low]** |
| Hook | none | none |
| Timer split | 13:03 (Skeletron segment) | 13:14 |

Hotbar of Sn0wMak3r at the fight (`frames/snow_skeletron_hotbar_770-794s.png`): slot 1 stack ~97–100, slot 2 large-prefix copper pickaxe, 3 stack 162, 4 stack 47 (unidentified), 5 stack 1450 (probably blocks), 6 hammer, 7 stack 20–27 (grey; bombs or grenades, unconfirmed), 8 dynamite, 9 bucket, 0 recall potion. There are seven buff icons. He does NOT carry a grappling hook and does not hang from a roof, and the fight is out in the open at the dungeon mouth, not a roof hook as in the earlier alacarra stream caption.

Conclusions **[inf]**:
1. The WR does not out-sustain Skeletron with a weapon; it out-damages it with about 14–25 dynamite sticks in 25–30 s, standing close enough to be hit (100 damage taken at 320 max).
2. The life pool matters: 320 for the WR run, 180 for the 4th-place run. Both are far above our 100–125. The Skeletron failures at 100 life with a bow are therefore not on the WR's path: with 100 life Skeletron's hand hits (about 35 on Normal plus contact) can kill in a few hits, and the WR runner took ~100 damage.
3. Skeletron has 4400 HP; dynamite does ~150 base (the boss bar dropped 4224 → 2794 in 8 s and to ~1100 in 16 s). Number of sticks needed is roughly 4400 / (hit damage, defense 0 on the skull) ≈ 15–25.

### Where the money for dynamite goes

- benshapiro opened the Merchant and Demolitionist shops at timer 6:24–6:34 (Demolitionist "Bazin has arrived" at ~6:24 on the screen, `frames/ben_demolitionist_shop_411-421s.jpg`). While the shop was open, items were sold to the shop (a Diamond (2) tooltip at 67 s 40 c, a Shine Potion at 2 s 24 c): the runner sells jungle and cave loot to fund dynamite **[inf]** since the purchase screen itself was not readable.
- His dynamite stack was ~146 at video 440 s and ~138 at 470 s **[low]**, 49 at Skeletron (782 s): about 90 sticks were spent between 470 s and 782 s, i.e. during the hellevator and descent. Dynamite is the digging tool for the hellevator, not just for Skeletron.
- Sn0wMak3r placed a Piggy Bank in his second house at ~430 s and opened it twice around 890–910 s (dungeon), i.e. coins stored for shops.
- Merchant arrival at ~318 s, Demolitionist ~398 s (benshapiro) **[low]**; Sn0wMak3r's NPC houses are on stilts above spawn, all on a wooden platform.

### Hellevator and hell trip

Sn0wMak3r: a vertical shaft one tile wide from ~480 s (dirt/stone counts, wood platforms), minecart track items (24) being collected around 600–700 s, obsidian in the crafting list at ~600 s **[low]**. benshapiro: vertical shaft 480–530 s. Both are in hell by about 9:00–10:00, then back to the surface by recall (recall potions: stack of ~9–10 visible in the hotbar of Sn0wMak3r, and in the inventory of benshapiro at ~450 s).

### Wall of Flesh

- Sn0wMak3r: the Wall of Flesh bar shows 8000/8000 at video 945 s (timer 15:25) and 4333 at 960 s; dead by ~970 s (timer 15:47). The fight takes place in a hell house, a vertical structure with platforms and shafts; there are no long lava bridges in view.
- benshapiro: WoF awoke ~960 s (timer ~15:20), dead ~985 s (timer 15:59). Dynamite stack 50 → 33 (17 sticks). The Dirt Block count fell from 1057 to 1014 (~43 blocks) in the 6 s before the summon: **a dirt bridge** built right before the fight **[low]**. Sn0wMak3r's hotbar slot 5 holds 1450 of a block item all the way through (likely dirt) **[low]**.

### Save-and-quit

Sn0wMak3r reached the title screen and character select at video ~1020 s (timer 16:45), right after the Molten Pickaxe split (16:42), then reloaded in the surface house (shop open at 16:55). So 小退 is used once, **after the Wall of Flesh, as a free trip home from hell**, instead of a recall potion. No 大退 (game restart) was seen in either run. This agrees with the project's note that 小退 is a legal route op.

### Hook

Neither run carries a grappling hook at Skeletron or the Wall of Flesh. A "Topaz Hook" pickup in benshapiro at ~520 s was flagged by Haiku and is **unconfirmed**. Do not plan a hook purchase on this evidence.

### Corrections to earlier sections

- Section 3 item 1: Sn0wMak3r does not build a runway before Skeletron; Skeletron is fought at the surface dungeon entrance.
- Section 5 (Skeletron method): the roof-hook dynamite throw came from a stream caption of a different, unverified run; the WR run does not do it.
- The speedrun timer split order for the 46:32 run: 13:03 Skeletron, 15:47 Wall of Flesh, 16:42 Molten Pickaxe.

### Still unknown (not answerable from these frames)

Exact Merchant and Demolitionist purchase lists and coin balances (the shop panels were too small at 480p); what the stack of 47 in slot 4 and the stack of 97–100 in slot 1 are; whether slot 7 is grenades; what the WoF runway looks like (not visible in the sampled frames); armor and accessories. Answering these needs full-resolution frames of 6:00–7:00 and 15:00–15:30 (a second download at 1080p, about 60–80 MB for those windows).

## 9. Follow-up: seed rules, dynamite money, max-life timeline (text, kernel and existing frames only)

### 9.1 Category rules: random worlds, seeds, rerolling

- The speedrun.com API returns no written rules for the game (`rules` is null), and the Moon Lord category rule is only "Timing of this category stops when Moon Lord's death message appears in the chat log." The website rules page and the guides are behind a bot check (403 for the built-in browser and WebFetch). **The exact seed and reroll wording is therefore not verified.** Someone with a normal browser should read https://www.speedrun.com/terraria.
- What the sources say:
  - Runner descriptions (afroman, `mr257g7y`): "Must play on a randomly generated world / Classic difficulty / No major abuses/glitches (such as duping or hoiking)" and "A macro was used for world and character creation" **[src]**. PsiOnyx's rules line: "Random seed (world generation)... NMA: No major abuses (duping, hoiking, multiple worlds, etc.)" **[src]**.
  - The speedrun.com Terraria page note surfaced by search: since the seed is no longer displayed by default in world creation, the Random Seed rules were changed **[src, snippet only]**.
  - A world-creation macro only makes sense if runners generate many worlds and discard the unwanted ones; the video timer starts after world generation (Sn0wMak3r's timer starts ~20 s into the video; benshapiro's chapter 0:00 is "World Generation" and the timer reads 6:24 at video 411 s) **[inf]**. Title "Spawnpoints are not my friend" (zoethecat) and Sn0wMak3r's "bro just beat wr four times in a row" comment fit a reset-until-good loop **[inf]**.
- Working conclusion **[inf, unverified]**: Random Seed means the runner does not choose the seed, but may reset and regenerate worlds between attempts; the world is judged by what the run shows early (desert/pyramid, jungle layout, spawn). A prefilter that rerolls bad worlds is consistent with how runners play. Seeded categories use fixed lists (for example `1.1.2.1057617676`) and are separate leaderboards.
- Worlds in the sample are small, Classic, crimson (`1.1.2.*`): benshapiro `1.1.2.331962758`, afroman `1.1.2.1500122792`, Sh00g7 `1.1.2.218692056`, tjruk `1.1.2.2039337884`, PsiOnyx `1.1.2.151448546` **[src]**.

### 9.2 Where the money for ~146 dynamite comes from

Prices (read from the decompiled sources; identical in the 1.4.4.9 decompile, the 2026.08.3.0 kernel and `tModLoader-1.4.5-src`; **no version difference**):

| Item | value (copper) | Demolitionist stock |
|---|---|---|
| Grenade | 75 | always |
| Bomb | 3 s = 300 | always |
| Dynamite | 20 s = 2000 | always |
| Diamond | 15000 (sells base 3000 each) | n/a |

The Demolitionist's shop (`NPCShop(38)`: Grenade, Bomb, Dynamite, then hardmode items) has no condition on the three explosives in 1.4.4.9, 2026.08.3.0, or 1.4.5. 146 dynamite at list price is 146 × 20 s = **29.2 gold**.

Frame evidence in the benshapiro run (timer 6:24–6:34, `frames/ben_demolitionist_shop_411-421s.jpg`): a Diamond (2) tooltip reads 67 s 40 c, i.e. 33 s 70 c each against a base of 30 s, a factor of 1.123 = 1 / 0.89. So the shop applies a price adjustment of about 0.89 (NPC happiness); dynamite would cost ≈ 17.8 s each and 146 sticks ≈ **26 gold** **[inf]**. Sales are boosted by the same factor.

Sources of that gold, from the sources:
1. **Pyramid chests and desert**: the alacarra stream says "30 gold pyramid with Sandstorm" at 2:03 **[src, one stream]**; benshapiro starts with a pyramid search (0:27–2:10). So the pyramid contributes the largest early lump of coin.
2. **Jungle loot and caves** (benshapiro chests at about video 250, 350 (Rich Mahogany) and 390 s (Ivy) **[low]**): the loot is sold to the Merchant/Demolitionist when they open at 6:24: diamonds (≈34 s each), potions (a Shine Potion sells for 2 s 24 c).
3. alacarra: "40 gold entering jungle", jungle bags ~10 gold if sold; PsiOnyx: "17 gold out of jungle" **[src]**.
4. No run in the text says it sells gold bars or ore for dynamite; none farms enemies for coins.
5. Sn0wMak3r uses a Piggy Bank (placed 430 s, opened 890–910 s): a coin store for shop purchases that can be reached from the shop.

So 26–29 gold ≈ pyramid coin (up to ~30 gold on a good world) plus sold jungle/cave loot. A seed without a pyramid, or a pyramid with poor loot, cannot afford ~150 dynamite; that is why runners reroll worlds, and why our "< 50 silver" failure cannot be fixed by route changes alone. What is spent: ~90 of benshapiro's 146 sticks are used between 470 s and 782 s, i.e. the hellevator and hell trip; about 24 at Skeletron; 17 at the Wall of Flesh.

### 9.3 Max-life timeline (two runs)

Life crystals are collected during the descent and caves, then **eaten in a batch from the inventory right before Skeletron**; they are not used one at a time.

| Run | Max life steps (video time → timer) |
|---|---|
| Sn0wMak3r 46:32 | 100 until ~470 s; **120 at ~480 s** (first crystal, in the vertical shaft); 120 through 720 s; **180 at ~730 s; 320 at ~740 s**, i.e. +200 in 20 s with the inventory open (10 crystals consumed together, `frames/snow_maxlife_timeline_520-1070s.png`); 320 through the Wall of Flesh and the reload |
| benshapiro 51:46 | 100 through ~670 s; **180 at ~690 s** (4 crystals eaten at once); 180 through Skeletron, WoF and 1070 s (`frames/ben_maxlife_timeline_520-1070s.png`) |

Where the crystals come from: the first at about 480 s (hellevator shaft), the other 10 between 480 and 730 s, i.e. while digging down through caves and the hell trip (600–700 s shows obsidian, minecart tracks and hell sky), plus the jungle (benshapiro's chest-opening). I could not read the pickup moments at 10 s sampling. After Skeletron the max stays flat. So 100 → 120 → 320 is a late spike, not a ramp; before the batch the runner is exposed at 100–120 life for 8–12 minutes and the frames show it: Sn0wMak3r dips to 12/100 at 410 s and 40–54/100 at 270–320 s in the jungle, benshapiro dips to 63–69.

Open: how many crystals each seed gives (Sn0wMak3r's 11 crystals total versus benshapiro's 4 shows a large spread), and whether the batch could be eaten earlier (it is not: both runs wait until after the hellevator).

## 10. Follow-up: world size and options, where benshapiro's dynamite came from, crystal moments

Worked from the 10-second frame samples (kept in the scratchpad until deleted), the leaderboard variables and the seed strings; no new downloads. Crops: `frames/ben_hotbar_timeline_240-470s.png`, `frames/ben_coin_panel_390-450s.png`, `frames/snow_lifecrystal_stack_470-640s.png`.

### 10.1 World size and world options

- The leaderboard has **no world-size variable**. The Moon Lord Normal variables are Difficulty, Seeds (Random or Seeded), Version, Patch/Game mode and Special Seeds. All 48 sampled runs have Special Seeds = **None** (no For the Worthy, Get Fixed Boi, Don't Dig Up or Skyblock).
- Seed strings (from descriptions): 19 of the 21 that give one start `1.1.2.` (all five 1.4.4.9 Random runs with a seed shown: benshapiro `1.1.2.331962758`, tjruk `1.1.2.2039337884`, afroman `1.1.2.1500122792`, Sh00g7 `1.1.2.218692056`, PsiOnyx `1.1.2.151448546`; also every 2020–2022 Random run). The `1.1.2` prefix reads as size 1 (Small), difficulty 1 (Classic), evil 2 (Crimson) per the existing KB note **[inf]**; two others differ (`1.3.2.` Patrik2569, a Seeded run, and the `1.0.2.` seeds of a glitched Seeded run).
- So the sampled Random runs are all Small + Classic + **Crimson**. Nineteen of 19 on one prefix is not what a free choice of evil biome gives (2^-19 if Corruption/Crimson were random): the runners generate worlds until the evil is Crimson, or the category fixes it **[inf]**. The Crimson requirement matches the WR route: the crimstone/vertebrae for the Skeletron summon item and the crimson-armor hint ("crimson armor reduces costs", alacarra caption).
- Version effect on generation: I did not diff world generation across 1.4.0 → 1.4.4 → 1.4.5. The Skeletron trip, Wall of Flesh and shop prices are the same across the versions in the sample (see section 9.2), and the 2026 kernel matches. Mark worldgen-by-version as **unverified**.
- The minimap does not give a size reading at this resolution.

### 10.2 benshapiro's ~146 sticks: bought, not found

Hotbar slot readings every 10 s (video time):

| Video s | Slot 1 | Slot 5 | Slot 7 | Coins (2nd coin slot) |
|---|---|---|---|---|
| 260–400 | 41–256 (throwing knives, picked up from 250 s) | 13–14 bombs | 9 (grey, bombs) | 64 (390 s), 69 (400 s) |
| 410 | 9 | 13 | **red dynamite icon appears** (stack unreadable) | 27 |
| 420 | 9 | 13 | dynamite | 71 |
| 430 | **160** | 13 | **146** | slot empty; first slot shows 2 |
| 440–460 | 160 | 13 | 146 → 145 | |

- Before the shop opens at 410 s, **no dynamite** is in the hotbar and none is visible in the open inventory at 400 s. The 146 dynamite and 160 grenades (slot 1 went 9 → 160, +151) both appear between 410 and 430 s, while the Demolitionist shop is open (Demolitionist "arrived" message at 6:24 on the run timer). So they were **bought**, not found in chests, pots or crates. Chests at ~250, ~350 (Rich Mahogany) and ~390 s (Ivy) gave stacks of throwing knives, rope-like items and 199/334 of other stackables, not dynamite.
- Cost at list price: 146 × 20 s = 29.2 gold for dynamite and 151 × 75 c = 1.1 gold for grenades, about 30 gold. At the 0.89 price factor from section 9.2 that is ~27 gold.
- Coins: the coin panel shows two-digit counts in the second coin slot at 390–420 s (64, 69, 27, 71) that go to empty at 430 s, i.e. he spends most of the money at the shop. **Which denomination those slots are is not readable at this resolution** (icon colors do not match the usual order). If it is gold, he held ~65–70 gold at 6:30 and ~71 after selling loot at 420 s, which is far above a 10–16 gold "by the jungle exit" estimate and would match alacarra's "40 gold entering jungle" and "30 gold pyramid" captions; if it is silver, the 146 sticks do not add up. The explosives alone use ~27–30 gold, so the former reading is the one that fits.
- So the money must come from the early route (pyramid/desert in the first 2 minutes, surface and jungle chests, selling diamonds and potions: a Diamond (2) tooltip showed 67 s 40 c at 411 s), and gets converted into dynamite and grenades in one visit. A 277-world scan that gives 10–16 gold at the jungle exit is not consistent with this run unless the scan misses pyramid chest coins or the loot he sells.

### 10.3 Sn0wMak3r's dynamite and grenades

His dynamite stack (hotbar slot 8) reads 85 at 470 s, ~65 at 490 s, 46 at 510 s, 34 at 520 s, 30 at 530 s, 28 at 540 s and ~4 at 560 s, then the slot is **empty from 610 s to 670 s**; at 680 s it reads **72** (and 68 at 740 s). So he buys dynamite twice: a first stack of about 90 before the hellevator (also consumed digging down), and a second stack of ~72 after coming home from the first hell visit (video ~670 s, the surface house at night). Grenades are hotbar slot 1 (stack ~110 at 470 s, 100 at 770 s, 97 at 778–794 s): about 100 sticks are carried to Skeletron and only ~3 are thrown. These counts are readable on the frames; the purchase moments themselves are in the unsampled gaps.

### 10.4 Life-crystal moments

Life crystals are carried as a stack in the main inventory and eaten in batches:

- **benshapiro**: a stack of **5** in inventory row 2 at 400–440 s (picked up before 6:40, i.e. in the first 6.5 min on the surface, jungle and caves); max life stays 100 until ~670 s, then 180 at ~690 s (4 eaten at the surface house after coming back from the hellevator, 1 left over).
- **Sn0wMak3r**: stack of ~5 at 470 s (row 4 of the inventory), **one eaten at ~480 s (120 max)**, then the stack grows 5 → 6 (530–540 s) → 9 (560 s) → **10 at 570 s** and stays 10 until 700 s. He is in the underground shaft and then at the top of the Underworld (red glow at 560–580 s) while it grows, so ~5 crystals are collected in the descent between 540 and 570 s, the rest before the shaft, i.e. in the first 8 minutes (surface, jungle, caves). Max life then goes 120 → 180 (730 s) → **320 (740 s)**, all ten consumed at once with the inventory open, right before the dungeon trip.
- So crystals come from caves along the route, early (5 before 6:40/7:50) and while digging down (5 more in ~30 s of video near the bottom of the descent), not from a dedicated detour; nothing is eaten until the hellevator is done, except one at 480 s. The run is therefore at 100–120 life for ~12 minutes. Where on the map each crystal was taken is not recoverable at 10 s sampling.

### 10.5 What this means for the contradiction

- 320 life = 11 crystals is real (Sn0wMak3r), but benshapiro finishes Skeletron on 180 (5 crystals) at 51:46, so the route does not need 11; Skeletron is killed in ~30 s at both 180 and 320 max life.
- The dynamite money is large (~27–30 gold) and spent at one shop visit at 6:30–7:00; ~26–29 gold exceeds what the scan found by the jungle exit, so either the runners' worlds are selected for rich pyramids/chests (consistent with rerolling to Crimson and picking good worlds), or the scan under-counts coin sources.

## 11. Skeletron trace (48:12, 1080p) supersedes parts of section 8

The frame-by-frame trace of the 48:12 reference is in `skeletron_trace/` (`setup.md`, `procedure.md`, `trace.json`, key frames). It corrects section 8 for this run: **Sn0wMak3r's 48:12 does use a grappling hook (key presses at 788.98, 790.23, 805.15 video s) and a minecart on the approach**, fights at 180 max life with 3 Grenades then 18 Dynamite in three fuse-timed volleys, and finishes at 16/180 life. The "no hook" finding in section 8 applies to the 46:32 run's first 18 minutes at 480p only.
