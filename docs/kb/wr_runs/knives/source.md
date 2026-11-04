# Where the 194 Throwing Knives come from (48:12 WR, video_1080.mp4)

Answer: **two chests, no shop.** Both chests are plain loot chests; no coins are spent on knives and no Blood Moon is involved (the sky is day at 246 s and the jungle is dark underground at 340 s).
Timer = video − 20.7 s.

| Video s (timer) | Event | Knife count | Evidence |
|---|---|---|---|
| ≤ 246 | none; slot 1 holds Shuriken (21–44) | 0 | frames/04 |
| 246.5–248 (3:45.8–3:47) | surface forest, opens a chest titled **宝箱** (wooden Chest), loot-all. Pickup texts: 投刀 (156), 发光棒/glowsticks (45), 手榴弹/grenades (4), lead bars (5), Climbing Claws (奥秘 prefix), Recall Potion (4), Night Owl Potion, Rope (54), Lesser Healing Potion, 23 s 67 c | **+156 → 156** (slot 1 at 249–250) | frames/01, 02 |
| 280 | thrown ~4 | 152 | frames/05 |
| 340–341 (5:19.3–5:20.3) | jungle, opens a chest titled **金箱** (Gold Chest). Pickup text 投刀 (45), plus a Healing potion, Ichor-like potions, 木箭 (15) | **+45 → 197** | frames/03 |
| 370 | stack moved to hotbar slot 3 (slot 1 becomes grenades) | 197 | frames/05 |
| 556 | tooltip in the hell-house frames | 194 (3 thrown) | hell_house/reference.md |

Notes:
- The stack icon in slot 1 right after 250 looks like a thin vertical stick at hotbar size; the pickup texts (投刀 156 and 45) and the sum 156 − 4 + 45 = 197 pin it down. 156 − 4 = 152 matches the reading at 280 s exactly.
- The chest at 246 s is a normal surface/shallow cave Chest; I did not read the chest's world position. The Gold Chest at 340 s is in the jungle next to the green Ivy-chest brick room visible in the 331–335 s frames.
- Whether 156 knives is a normal chest stack in this seed or an RNG outlier is unknown; the Merchant is not involved. For the plan: the knives are a **lucky chest find (seed/world dependent)**, not purchasable on a normal day. The jungle chest's +45 and the surface chest's +156 both come from `Chest` loot, not from `Chest.SetupShop`.
