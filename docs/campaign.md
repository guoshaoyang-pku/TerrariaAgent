# 串行通关（campaign）

目标见 Spec 1.2：在一个固定随机种子上，用一个新角色把正常流程走完。Boss 试炼（`docs/boss_harness.md`）
在准备好的场地上发装备、直接召唤；campaign 反过来：**一个世界、一个新角色、所有东西都来自玩家自己的操作**。

第一个里程碑：一次无头运行，从新世界、新角色开始，到击败克苏鲁之眼（EoC）为止，不发任何物品或属性。

## 运行

```bash
python3 scripts/run_campaign.py                                  # 路线 scripts/campaign_eoc.json，种子 20261028
python3 scripts/run_campaign.py --route my_route.json --run my-run
python3 scripts/run_campaign.py --resume .runs/<run>/w0/out/checkpoints/21   # 从存档点继续
python3 scripts/run_campaign.py --report .runs/<run>                         # 只打印已有运行的报告
```

一个 `-server -nosteam` 进程（同 `run_trials.py` 的无头 harness），世界是种子生成后从未进过的模板
（`.runs/_world/Worlds/arena.wld`，小世界、经典难度），角色是新建的软核角色。
服务器中途退出时，脚本从最近的存档点自动续跑（最多 2 次）。
续跑按分段名字找回位置（路线改过也能接上）；读档的角色总是出现在出生点，所以续跑先插入一个
`return_<段名>` 分段走回存档时站的位置。
只有击败 EoC 且作弊计数全为 0 时退出码才是 0。

输出在 `.runs/<run>/w0/out/`：

| 文件 | 内容 |
|---|---|
| `campaign.json` | 总结：结果、分段时间线、合成清单与日志、死亡记录、起始物品、最终角色状态、作弊审计 |
| `segments.jsonl` | 每个分段每次尝试一行：结果、游戏内起止时间、受击、物品增减、合成、战斗统计 |
| `trace-<k>-<段名>-<尝试>.jsonl` | 0.5 s 一条的位置/血量/模式轨迹，加导航与战斗日志 |
| `checkpoints/<k>/` | 标了 `checkpoint` 的分段完成后，由游戏自己的存档代码保存的世界（`.wld/.twld`）、角色（`.plr/.tplr`）和 `resume_state.json`（下一个分段的序号和名字、已用游戏时间、场地位置、角色站的位置、时间线、合成清单） |

## 结构（`mod/BossPilot/Campaign/`）

- `CampaignRunner`：按顺序执行路线里的分段，状态（世界、角色、时间）在分段之间原样延续：
  没有 `WorldSnapshot` 恢复、没有重置、没有发装。每个分段外面套探索的战斗层（`Explore/Combat.cs`，
  自然刷怪开着），分段失败按 `attempts` 重试，`on_fail` 可跳回前面的分段（例如打输了回去刷晶状体）。
  死亡是游戏自己的：角色在出生点复活（软核只掉钱），当前分段从那里重来。
- `Steps.cs`：在探索任务（地标、矿、宝箱、生命水晶，`Explore/Tasks.cs`）之上的新步骤：
  `chop` 砍树、`craft` 合成、`hunt` 守点杀怪捡掉落、`wait` 等时间、`use` 使用消耗品、`equip` 穿戴、
  `altar` 走到祭坛旁、`arena` 用背包里的物品搭场地、`summon` 用召唤物、`fight` Boss 战。
- `Crafting.cs`：合成执行器。读 tModLoader 的 `Main.recipe`，在背包计数的副本上规划合成顺序
  （含中间产物，例如矿→锭、凝胶→火把，以及缺的制作站：工作台、熔炉、铁砧本身也有配方），
  组材料（任意木材、铁或铅锭）按 `Recipe.AcceptedByItemGroups` 匹配。
  执行时把需要的制作站从背包放到身边（选中物品、对准、按使用，同一次点击），打开背包让
  `Player.AdjTiles` 看到制作站，每次合成都走 UI 点配方的同一路径：`Recipe.FindRecipes` 确认可做 →
  `Main.CraftItem`（`Recipe.Create` 真实扣材料）→ 成品从光标放进背包。合成完再用镐把制作站挖回来带走。
- `Bag.cs`：背包只做 UI 能做的事（换格、穿戴、丢进垃圾格），并维持导航/战斗层读取的固定格位：
  0 镐、1 土块、2 平台、3 火把、6 回血药、7 近战、8 弓、9 工作格、弹药格放箭。
- `Character.cs`：新角色按 `UICharacterCreation` 的做法生成：铜短剑、铜镐、铜斧（各带随机前缀），
  再加各 Mod 的起始物品（BossPilot 没有）；生命 100、魔力 20。
- `TrialRunner.Adopt`：Boss 战接管世界里已经存在的 Boss（玩家用召唤物召出来的），不建场地、不发装、
  不加增益、不改时间、不召唤，然后由该 Boss 的方案 `Control` 驱动，结束条件与试炼相同。
  EoC 方案本来就按手持武器计算弹道（`Gunner.Ballistics(p.HeldItem)`），所以直接用玩家自己做的弓和箭。
- `Probe.cs`：只读的配方/世界信息导出（`"type": "probe"`），用于规划路线；`dev_spawn_test` 只用于开发，
  它直接调用 `NPC.SpawnOnPlayer`，会被审计记上（见下）。

## EoC 路线（`scripts/campaign_eoc.json`）

种子 20261028 的小世界：出生点 (2102, 234)，铁/锡/银/铂金，腐化（两段，左侧 1469–1877），51 个恶魔祭坛
分布在地下各处（探针）。新角色开局是第一天早上（`Main.time` 13500）。

| 阶段 | 分段 | 说明 |
|---|---|---|
| 开局 | `wood` 砍 100 木 → `bench` 工作台 → `sword` 木剑 → `bow0` 木弓 | 斧子砍树根，整棵树掉木头，再走过去捡 |
| 宝箱 | `chests` 4 个 → `equip0` → `home0` | 地表/浅层宝箱：铁锭、箭、火把、回城药水、绳子、靴子、治疗药水；回城药水回家 |
| 武器 | `iron`（已有 12 铁锭则跳过）→ `anvil` 铁砧 → `bow` 铁弓（或铅/银/金…中最先能做的）→ `arrows0` | 制作站从背包放下、合成、挖回 |
| 地下 | `crystals` 生命水晶（捡到立即使用）→ `bars` 铂金/金/银（可选）→ `home` | 地下最危险的一段，100 生命、0 防御 |
| 家里 | `wood2` → `gel` → `furnace` → `bow2`（可选更好的弓）→ `arrows` 400 → `flaming` 火焰箭 200 → 南瓜套（可选）→ `potions` 治疗药水（可选）→ `equip` | 规划器自动补中间产物（火把、锭、玻璃→瓶子） |
| 场地 | `wood3` → `platforms` → `campfire` → `arena` | 离出生点 ≥80 格（向导的城镇范围会让刷怪减半）、离腐化 ≥140 格、平地；土块立柱做锚点，再往右放一排平台，中间放营火 |
| 晶状体 | `restock_*`（木头、箭、药水）→ `to_arena` → `lens` 夜里在场地守点 | 失败（天亮还不够 6 个或死亡）跳回 `restock_wood`，下一夜继续；已有召唤物则全部跳过 |
| 召唤 | `altar` 走到最近能到的祭坛旁 → `eye` 合成可疑眼球（6 晶状体）→ `back` 回场地 → `night` → `summon` → `fight` | 召唤物走游戏自己的使用路径；打输跳回 `restock_wood` |

## 鲁棒性（无钩爪、无云瓶的角色）

探索层原本按固定装备（金镐、赫尔墨斯靴、云瓶、钩爪）调过，新角色没有这些，所以：

- 规划器的跳跃模板和坠落上限按**实时属性**生成（`JumpTemplates.Use`，只在 campaign 打开）：
  没有云瓶时不再规划 25 格以上的坠落（之前 44 格的坠落把 100 生命的角色摔死）。
- 铜镐/铜斧的 `tileBoost` 是 -1，挖矿、砍树、挖壁龛的可达判断按工具自己的值算。
- **卡住救援**：导航在 90 s 内身体移动不到 4 格（例如掉进没云瓶出不来的水坑）时，像玩家一样喝回城药水/用魔镜，
  这次尝试记为失败，按分段的重试规则继续。
- **回家兜底**：没有回城物品且走不出去时，挖开头顶、跳起来在脚下放土块（垒柱）一直到地表，再走回去。
- 制作站放不下时先找 40 格内的平地，地道里则用镐挖出一个壁龛。
- 生命水晶捡到就用；每段开始时整理背包（固定格位）、穿上更好的装备、空间不够时把最没用的一堆丢进垃圾格。

## 作弊审计（`CheatAudit.cs`）

campaign 任务在模组加载时（任何内容运行之前）给 BossPilot 自己的代码打 IL 钩子：

1. **入口计数**：`LoadoutGiver.Grant/SetMaxStats`、`Explore.Kit.Grant`、每个 Boss 方案的
   `GrantLoadout/DecorateArena/SpawnBoss/SpawnAbove`、`ArenaBuilder.Build`、`TrialRunner.Start/Prepare/
   ApplyWorldFlags/ApplyBuffs/BeginFight`、`WorldSnapshot.Restore`、`JobRunner.ResetWorld`、`ExploreRunner.StartTask`。
2. **调用点计数**：扫描整个 BossPilot 程序集的 IL，凡是调用或写入以下游戏 API 的指令前都插一个计数器：
   `NPC.NewNPC/SpawnOnPlayer/SpawnBoss`、`NPC.downed*`、`WorldGen.Place*/KillTile/KillWall`、
   `Tile` 的写操作（`ResetToType/ClearTile/HasTile/TileType/LiquidAmount…`）、`Player.AddBuff/Teleport/QuickSpawnItem`、
   最大生命/魔力（`statLifeMax*`、`ConsumedLifeCrystals` 等）、`Entity.position`、
   `Item.SetDefaults/NewItem`、`Item.stack/type`、`Main.hardMode/dayTime/time/raining`、降雨/沙尘暴开关。

计数只在第一个分段开始后生效（新角色的起始物品单独报告）。玩家自己的操作经过的是游戏代码
（挖掘、放置、合成、使用物品），不是 BossPilot 的 IL，不会被计数；所以计数全为 0，就说明世界和角色的
每一处变化都来自这些路径。报告见 `campaign.json` 的 `cheat_audit`：`total`、每个入口的计数、
实际执行过的调用点（带所在方法）。

探针任务验证过审计本身：`dev_spawn_test` 的三处（`Main.dayTime`、`Main.time`、`NPC.SpawnOnPlayer`）都被记下。

## 无头相关

- `NPC.SpawnOnPlayer` 在自然地形上能正常放出 EoC（探针：玩家右侧约 150 格、同一高度），
  所以召唤物走的是游戏自己的 `Player.ItemCheck` 路径。
- 合成站只在背包打开时计入（`Player.Update` 里 `if (Main.playerInventory) AdjTiles()`），合成步骤会先开背包一帧。
- `HeadlessSim` 默认禁止角色存档（见 boss_harness）；存档点通过 `HeadlessSim.SavePlayerNow` 临时放行，
  续跑时 `EnterAsLocalPlayer` 读入 `Players/Pilot.plr`。手工建的 `PlayerFileData` 要有 `Metadata`，
  否则存档抛异常，tML 接着调用 `WorldGen.SaveAndQuit` 在线程池里再存一次并让进程崩溃（现在无头时是空操作）。
  存档时 `Player.InternalSaveMap` 会抛一次 NRE（服务器没有地图），被游戏自己吞掉，角色文件照常写出。

## 结果（种子 20261028，`.runs/c16`）

一次不中断的运行（`python3 scripts/run_campaign.py --run c16`）：新世界、新角色 → **击败克苏鲁之眼**。
游戏内 7963 s（约 2.2 游戏小时，第 4 个夜晚），墙钟约 7 分钟（同机 2–3 个服务器并行）；
**作弊审计 0**（108 个方法、154 个调用点、63 个入口全为 0）。

| 阶段 | 游戏时间 | 结果 |
|---|---|---|
| 开局到宝箱（木头 100、工作台、木剑、木弓、4 个宝箱） | 0–260 s | 宝箱给了铁锭、箭、火把、回城药水 |
| 铁砧、铁弓、箭；地下（水晶、铂金） | 260–1230 s | 生命水晶 0 个，铂金矿 27（不够 28） |
| 熔炉、400 箭、200 火焰箭、平台、营火、场地 | 1230–1293 s | 场地在出生点右侧 ~100 格（x 2184–2208） |
| 晶状体循环（白天挖铂金/水晶、夜里守点） | 1293–6469 s | 3 个夜晚凑齐 6 个晶状体；祭坛路上死 5 次（沙漠地下的蚁狮、仙人掌、落沙） |
| 祭坛合成可疑眼球 → 回场地 → 在场地上合成**铂金弓** | 6469–6633 s | 铂金矿在第三轮白天凑齐 28 |
| 等到下一夜开头召唤 → 战斗 | 7875–7963 s | **88 s 击杀，受击 1 次（18 伤害）**，用掉 203 支火焰箭 |

合成（全部来自 `Main.recipe`，材料真实扣除）：工作台 ×3、熔炉 ×2、铁砧 ×2、木剑、木弓、铁弓、铂金锭 ×7、
铂金弓、木箭 ×975、火焰箭 ×320、火把 ×12、平台 ×30、营火、玻璃 ×3、瓶子 ×6、可疑眼球。
死亡 6 次（祭坛 5、回程 1），6 次卡住救援（回城药水）。最终 100 生命（没拿到生命水晶）、3 防御。

同一构建的第二次独立运行 `.runs/c15` 也通关：游戏内 9478 s，死亡 11 次，EoC 123 s 击杀、受击 1 次，作弊审计 0。
两次的死亡大多在去祭坛的路上：最近的非腐化祭坛在沙漠地下（蚁狮、滚动仙人掌、落沙）。

开发过程中的观察（同一路线、同一种子的其他运行）：

- 铁弓 + 火焰箭打 EoC：4–9 DPS，整夜打不完，天亮时 EoC 剩 2.7%–20% 逃走（c8r3、c11r、c13），或被仆从磨死。
- 铂金弓 + 火焰箭：f3、f4（从 c11r 的存档点重放同一场战斗）两次 107 s 击杀，c14r 一次在 EoC 剩 4% 时死亡，c16 88 s 击杀。
- 主要失败原因依次是：没有云瓶时规划了 44 格坠落；铜工具 `tileBoost` −1；城镇 NPC 范围内刷怪减半；
  打不到的敌怪占满刷怪上限；场地选在浮空岛；家具放置区有草；Boss 规划器在自然地形上走下悬崖。都已修复（见上节）。

## 后续里程碑

每一步都在同一个 campaign 存档上接着跑（从上一个里程碑的存档点 `--resume`），仍然要求作弊计数为 0。

1. **腐化/猩红 Boss**：魔矿/猩红矿需要 55 镐力（`GetPickaxeDamage`），先用铂金/金镐（59/55）；
   用暗影珠/猩红之心（锤子打碎，需要 `hammer` 步骤）或在祭坛合成蠕虫诱饵/血腥脊椎（需要腐化/猩红材料），
   打世吞或克脑；世吞需要穿体攻击（`Explore` 的弓箭打不到埋在地里的节），可能要新武器选择逻辑。
2. **地狱石 → 血肉墙**：魔矿/猩红矿锭做梦魇镐/死亡使者镐（65 镐力）→ 地狱石 + 黑曜石（需要水接岩浆或
   挖黑曜石）→ 熔岩装备/熔火套；向导巫毒娃娃需要向导（入住：要会**建房**，Spec 15）丢进地狱岩浆；
   地狱桥由玩家自己放平台（`arena` 步骤推广到长桥）。
3. **困难模式开端**：打碎祭坛（需要 Pwnhammer，血肉墙掉落）出钴/秘银/精金矿 → 对应镐和装备；
   刷灵魂（光明之魂/暗影之魂：神圣/腐化地下的怪），高空的飞翔之魂。
4. **机械 Boss 召唤物**：机械眼/机械虫/机械骷髅头（灵魂 + 铁/铅 + 灵魂合成，在秘银/山铜砧），
   三王的方案已有（`Bosses/Mechs`），需要改成读真实背包。
5. **世纪之花**：丛林地下找世纪之花球茎（三王后才出现），世纪之花方案已有。
6. **神庙钥匙 + 能量电池 → 石巨人**：世纪之花掉钥匙开神庙门（ChestTask 类似的交互），
   神庙里的能量电池用在祭坛上召唤。
7. **拜月教徒**：石巨人后地牢入口出现教徒，直接打。
8. **四柱**：日耀/星旋/星云/星尘柱各自的守卫怪和柱子本体，需要群怪处理（战斗层的威胁预测要扩大）。
9. **月亮领主**：四柱后自动召唤；方案已有（`MoonLord.cs`），装备要来自前面的合成链。

EoC 这一段还可以改进：祭坛也避开沙漠地下（现在只避开腐化/猩红）；放置的瓶子当炼药站总是放不上
（可能需要桌子），所以治疗药水只来自宝箱；地下段（水晶、铂金）对 100 生命的角色最危险也最慢。

横向要补的能力：建房与 NPC 入住（自然召唤 EoC 也需要 4 个城镇 NPC）、钱与商人购物、药水合成
（炼药台/放置的瓶子）、钓鱼与宝匣（可选）、更强的地形脱困（没有云瓶/钩爪时的水坑与竖井）。
