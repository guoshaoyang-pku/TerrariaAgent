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
