# 世界知识层：类型化事实、成本与可生长代码的接口

状态：设计稿，2026-12-03。只做设计，未跑新实验；除标注“已验证”的引文外，数字与方案均为**未验证**。
范围：知识从哪来、怎么存、怎么标价、怎么接进 growable code。不下载 wiki，不碰 `learn/grow`。

## 1. 已有的事实与缺口

现有两条抽取路径，互相校验：

| 事实类 | 代码/函数 | 字段 | 规模 |
|---|---|---|---|
| item | `GraphDump.Tables` 遍历 `ContentSamples.ItemsByType`（GraphDump.cs:78-88） | id/name/value/maxStack/pick/axe/hammer/damage/defense/heal/ammo/createTile/placeStyle/consumable/shimmer_to | 5424 种（HANDOFF:203） |
| recipe | `Main.recipe` 循环（GraphDump.cs:142-154） | result/count/ingredients(含 acceptedGroups)/stations/conditions | 2940 个（HANDOFF:203） |
| group | `RecipeGroup.recipeGroups`（GraphDump.cs:155） | 组名与合法物品 | 未单独计数 |
| shop | `NPCShopDatabase.AllShops`（GraphDump.cs:157-161） | shop/npc/item/price/currency/conditions | 25 店 897 条（HANDOFF:203） |
| drop | `Main.ItemDropsDB.GetRulesForNPCID` + `ReportDroprates`（GraphDump.cs:64-73,164-172） | from/item/min/max/chance/conditions | 2165 条（HANDOFF:203；题述 2159 差 6，未核对） |
| bag/open | `GetRulesForItemID`（GraphDump.cs:171-172） | 同上，来源是物品/袋 | 含在 2165 内，未拆分 |
| chest | 扫 `Main.chest`，按 kind/style/深度带/wall/locked/contents（GraphDump.cs:183-201） | 每只箱子的实际内容 | 每个已加载世界全量；统计见 `chest_stats`（acq_graph.py:125-145） |
| tile | 反射 `WorldGen.KillTile_GetItemDrops` 与 `Player.GetPickaxeDamage`（GraphDump.cs:90-139） | drop/drop2/drop_by_frame/min_pick | 全部 TileID |
| world | 种子、宽高、surface/rock/underworld（GraphDump.cs:58-62） | 深度带边界 | 每世界 |

验证结果（已验证，HANDOFF:203-205）：反向链覆盖路线 27/27 个合成步骤、4/4 个购买步骤、真实跑局 41/41 个“物品-工作台”组合；超小/普通世界箱子战利品 575 项里仅 4 项不同（3 项空岛箱）。

缺的事实（HANDOFF:206，原因逐条核对）：坠落之星、生命水晶对应的物块、岩浆桶、罐子、城镇 NPC 入住规则、Boss 召唤物、刷怪率、实际成交价（炸药表价 20 银，实测 19–21.2 银）。为什么缺：多格物件走 `WorldGen.Check*` 而非 KillTile 探针（GraphDump.cs:90-93）；NPC 入住是代码不是表（GraphDump.cs:178）；价格由 `Player.GetItemExpectedPrice` 按幸福度运行时调整（WrShopping.cs:883-887）；刷怪/坠星在 Main 更新循环里。**最大缺口是“条件语义”**：表里有 `Conditions.*` 键，但没有键的含义、触发时机和可满足性。

## 2. 类型化事实 schema

统一信封：`{"type","id","source":"engine:<version>","verified","fields"}`。事实只读，按游戏版本整体重导；`verified` 区分引擎导出/实测/假设。以下例子除引文数字外均为**示意**，不作为已验证数据。

**item**（静态属性 + 用途入口）
```json
{"type":"item","id":"Dynamite","source":"engine:1.4.4","verified":true,
 "fields":{"value":2000,"maxStack":99,"damage":250,"createTile":null,"heal":0,"consumable":true}}
```

**recipe**（结果、数量、原料、站；站是前置）
```json
{"type":"recipe","id":"Bed@0","verified":true,
 "fields":{"result":"Bed","count":1,"ingredients":[["Wood",15],["Silk",5]],
 "stations":["Loom"],"conditions":[]}}
```

**shop**（条目、条件、价格；currency<0 表铜币）
```json
{"type":"shop","id":"Demolitionist:Dynamite","verified":true,
 "fields":{"npc":"Demolitionist","item":"Dynamite","price":2000,"currency":-1,
 "conditions":["Demolitionist alive","shop open"],"price_source":"table"}}
```

**drop**（来源、概率、数量、条件）
```json
{"type":"drop","id":"WallofFlesh:Pwnhammer","verified":true,
 "fields":{"source":"WallofFlesh","item":"Pwnhammer","chance":1.0,"min":1,"max":1,
 "conditions":["Wall of Flesh killed"],"where":["Underworld"]}}
```

**chest**（种类、深度带、内容分布；分布来自多世界统计，不是单箱）
```json
{"type":"chest","id":"GoldChest/cavern","verified":"measured",
 "fields":{"kind":"GoldChest","band":"cavern","wall":null,"locked":"GoldenKey",
 "n":"<measured>","items":{"HermesBoots":[0.11,1.0],"GoldCoin":[0.34,2.1]},"sell_copper":20617}}
```

**use**（物品的用途属性：挖/放/打/治）
```json
{"type":"use","id":"CopperPickaxe","verified":true,
 "fields":{"pick":35,"axe":0,"hammer":0,"damage":-1,"place":null,"heal":0,
 "ammo":0,"use_ammo":0,"consumable":false,"slot_hint":"pick"}}
```

## 3. 成本：事实如何变成“秒”

原始单位沿用 `acq_graph.py`，**它只给原始量、不给秒**（acq_graph.py:5-6,61-98）：craft=`{crafts:times}`；buy=`{copper|currencyN:price*count}`；drop=`{kills:count/rate, hp:kills*npc.life}`；open=`{opened:count/rate}`；chest=`{chests:count/(share*mean_stack)}`；mine=`{tiles:count}`；shimmer=`{shimmered:count}`。

换算规则（现有，按“实测/假设”标注）：

- 行走：`TravelEstimate = dx*5 + down*dy*12 + up*(-dy)*18` ticks；绕行秒数=`(去+回)/25 + 3`（Resources.cs:97-102，WrShopping.cs:1207-1211）。等价 5 tiles/s 平走、下 2、上 1.4。
- 挖矿：`Miner.Ticks` 直接调用内核 `GetPickaxeDamage`，按真实镐和格计算（NavGrid.cs:10-31）。
- 爆破/镐竖井：镐 1.4 行/s；雷管 6 行/s、4.7 行/根；炸弹 1.9 行/s、0.85 行/颗；下落 30 行/s（shaft_search.py:38-55；实测见 route_budget.md:406-446）。
- 箱子：按 (tile,style,layer) 的期望铜币表（WrShopping.cs:1177-1205）；规则阈值 **300 铜币/秒**（0.03 g/s，CampaignRunner.cs:828-831,857）。
- 生命水晶：低于 300 生命时价值 **30 秒**，到 400 线性归零；成本=绕行秒数+2 秒挖（CampaignRunner.cs:899-940）；竖井内固定 40 格/25 秒（CampaignRunner.cs:797-805）。
- 买入：表价 vs 运行时 `GetItemExpectedPrice` 幸福度价，缺省 2000（WrShopping.cs:883-887,1011）。

**现有不一致（应在新层里消灭）**：
1. 单位撞名：route_budget.md:74 的 “Bomb 3 s, Dynamite 20 s” 是**银**，同一节又用秒；“20 s”极易被读成 20 秒。
2. 铜币/秒汇率不唯一：箱子规则 300 c/s（CampaignRunner.cs:857），竖井绕行 0.05 g/s=500 c/s（shaft_search.py:59）；水晶用“30 秒”而非铜币，无法与两者直接比较。
3. 表价与成交价：表 20 银，实测 19–21.2 银（HANDOFF:206）；route_budget 的 23 g 账按表价。
4. 纸面与实测：shaft_search 的纯镐列 351–443 s 对实测 635 s，且“假设每一段都成功”（route_budget.md:434-435）。
5. 箱子价值用“期望、非实际内容”是刻意的（WrShopping.cs:1177-1180），但水晶价值 30 s 被注明“等战斗实测”（CampaignRunner.cs:900-901）——当前应为**假设**。

必须实测：镐/爆破行速、走/落、幸福度成交价、水晶真实省时、击杀耗时（ttk，目前完全缺失）。可以假设：开箱 3 s、绕行 2 倍估时、路线阶段的 g/s 目标。

## 4. 前置条件与获取图

- 反向链：`Graph.options` 递归 craft/buy/drop/open/chest/mine/shimmer；`path` 防自环、`depth` 截断、`loop()` 识别“产物再变回原料”的伪配方（acq_graph.py:56-98,114-122）。
- 合成环：`CraftPlan.Need/TryRecipe` 用 `expanding` 集合 + depth>10 防环；站若不在身上也不在附近，会就地合成（Crafting.cs:70-107,139-166）。深度例：Bed > Silk > Loom > Sawmill > Chain > Anvil > Lead Bar > Furnace，d=7（Crafting.cs:79）。
- 站依赖：`requiredTile` + 物品 `createTile` 反查“谁能放这个站”（GraphDump.cs:84；Crafting.cs:42-44）；判定用 `Player.AdjTiles` 的 4×3 盒（Crafting.cs:206-235）；Bottle 只能放桌/台/平台（Crafting.cs:299-323）。
- 商店条件：NPC 在场、`Conditions.*`、货币；NPC 到场本身是前置链：商人需随身 50 银（WrShopping.cs:845；campaign_wr.json:121-125），爆破手需爆炸物+房子+商人，护士需用过生命水晶；游戏生成优先级商人→护士→爆破手（campaign_wr.json:425）。房屋需 60 格、墙/门/光/家具（route_budget.md:285-287）。
- 宝箱：`locked` 需金钥匙，kind/band/wall 决定分布（GraphDump.cs:183-201）。
- 引擎可验证：配方、组、站邻接、掉落规则、商店条目与条件、箱内实物、格的 drop/frame/min_pick、物品用途、实际成交价。以上都可由现有 mod 反射再探，**不需要 wiki**。
- 需要 wiki/人的语义（未下载）：条件键的含义、刷怪率与刷怪位置、坠星/罐子/心形石的生成规则、Boss 召唤物的使用条件、NPC 入住意图、箱子期望值的战场取舍。先把它们标 `source:"wiki-needed"`，不阻塞主链。

## 5. 与可生长代码的接口

事实是**冻结的 production schema**：`achievement(item,n)` 的产生式集合 = `craft | buy | drop | open | chest | mine | shimmer`，每条带 `pre`（事实谓词）、`price`（第 3 节，带 measured/assumed）、`body`（编译成 `terra-grow/1` 的 `seq`/`if`/`loop_until`/`prim`）。进化只改 body、guard、params 和选择，**永不改事实表**；事实更新只能由引擎重导或人工评审。现格式的 `has_item(property=dig/place/damage/heal)` 正是 use 事实的谓词，`slot` 解析也应读 item/use 事实（growth_program_format.md:23,56,67）。

例 1，craft Bed（数据来自 campaign_wr.json:241-252,404-413 与 Bed 配方链）：
```json
{"production":"craft","item":"Bed","count":1,
 "pre":["station:Loom","have:Wood>=15","have:Silk>=5"],
 "frozen":{"recipe":"Bed","stations":["Loom"]},
 "children":[{"production":"craft","item":"Silk","count":5,"pre":["station:Loom","have:Cobweb>=35"]}],
 "price":{"crafts":2,"seconds":{"measured":["cobweb_rate"],"assumed":["loom_setup"]}},
 "body":[{"goto_station":"Loom"},{"seq_craft":["Silk x5","Bed x1"]}]}
```
例 2，buy Dynamite（campaign_wr.json:213-224；价格与条件见第 3、4 节）：
```json
{"production":"buy","item":"Dynamite","count":170,
 "pre":["npc:Demolitionist@shop","coins>=2000*count"],
 "frozen":{"shop":"Demolitionist:Dynamite","table_price":2000,"currency":"copper"},
 "price":{"copper":340000,"walk_s":"TravelEstimate","actual_price":"runtime:happiness"},
 "body":[{"goto":"Demolitionist"},{"open_shop":true},{"buy":{"item":"Dynamite","n":170}}]}
```

## 6. 先建的三件事（成本/通过标准）

1. **事实库 + 重导**（本地 1–2 天）：`graph.json`/`chest_stats.json` 落到 `.runs/graph` 的版本化目录，加 schema 校验与加载器（提交脚本不提交大数据）。通过：计数与 HANDOFF:203 一致；每条 recipe 的 station 都能找到放置它的 item 或明确为空；`acq_graph.py validate scripts/campaign_wr.json` 报 27/27、4/4、41/41；路线涉及物品无 “NO SOURCE”。
2. **带出处的价格编译器**（本地 2–3 天）：一个汇率注册表（走/落/镐/爆/开箱/幸福度价/水晶），每个选项输出 `seconds` 及 measured/assumed；先修 s=银 vs 秒、300 vs 500 c/s。通过：27 合成 + 4 购买全部有价且无未标注假设；在 ≥20 条真实跑局上预测与实测的中位相对误差 ≤50%（首版门槛，达不到就只认名次相关 ≥0.6）。
3. **缺口探针**（2–4 天，可与 2 并行）：扩 `GraphDump` 采心形石/罐子/坠星/岩浆桶与 NPC 入住条件、Boss 召唤使用条件；实测炸药幸福度价与水晶省时。通过：路线所有 raw 材料至少一种来源；炸药实测价落在表价 ±10%；水晶 30 s 若测不出就永久标 `assumed` 并禁止用于跨阶段比较。
