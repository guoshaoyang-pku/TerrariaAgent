# Boss 试炼 harness（无窗口、可并行）

## 内核：dedicated server 当无头单机

`scripts/run_trials.py` 为每个 worker 起一个 `tModLoader.dll -server -nosteam` 进程（独立
`-tmlsavedirectory`、独立世界副本、空闲端口）。BossPilot 的 `HeadlessSim` 在服务端主循环回调
`Main.OnTickForThirdPartySoftwareOnly` 里接管：

- `netMode = 0`、`myPlayer = 0`，0 号槽放一个 Pilot 玩家 → 物理、出招、受击、Boss AI 全按单机逻辑走；
- `dedServ` 保持为真 → 不渲染、不出声、不开窗口，不抢前台；
- 不受 60 Hz 限制，每次回调跑满 50 ms 的 tick（`speedup` 列给出实际倍速）；
- 致命错误弹窗被拦截，只写控制台；`Main.Update` 吞掉的异常记到 `out/exceptions.log`。

## 运行

```bash
python3 scripts/run_trials.py --boss king_slime --attempts 5 --parallel 2
python3 scripts/run_trials.py --scenario ks_flat_day eoc_flat_night
python3 scripts/run_trials.py --all --parallel 12
python3 scripts/run_trials.py --all --difficulty master   # 覆盖所有场景的世界难度
```

场景字段 `difficulty`（classic / expert / master，默认 classic）在每次试炼开始时写入 `Main.GameMode`，
之后生成的 NPC 按该模式缩放；大师模式的路线与基线见 `docs/master_mode.md`。

首次运行会构建 Mod 到 `.runs/_build/`、生成小世界模板到 `.runs/_world/`（约 3 分钟，之后复用）。
`--seed N` 换一张世界：默认种子 20261028 用 `.runs/_world/`，其他种子各自生成到 `.runs/_world_<N>/`。
某个 worker 中途退出（端口被抢、被外部进程杀掉）时，会在新的世界副本上带着它还欠的尝试重启，最多 3 次；
旧日志改名为 `server.<n>.log`。
结果：`.runs/<run>/w<k>/out/results.jsonl`（每次尝试一行）、`.runs/<run>/summary.json`；
6 Hz 状态快照在同目录 `*.jsonl`，可离线可视化。

每行字段：`result`（victory / death / timeout / despawn / spawn_failed / crash:…）、`seconds`（游戏内秒）、
`hits`、`damage_taken`、`boss_hp_frac`、`plan`、`speedup`。

`victory` 要求某个被追踪的 NPC 以 `npc.boss == true` 死亡（内核自己的击败标记：双子只有后死的那只、
世吞只有最后一节带这个标记，拳头/手/飞眼怪从不带）。打掉部件后 Boss 脱战消失记为 `despawn`。

## 写一个 Boss 方案

在 `mod/BossPilot/Bosses/` 下每个 Boss 一个文件，继承 `Common/BossPlan.cs` 的 `BossPlan`，按 `Boss` 键
（`BossCatalog` 名）自动发现，不需要改注册表：

| 覆盖 | 作用 | 默认 |
|---|---|---|
| `GrantLoadout(p, s)` | 配装：武器、弹药、盔甲、饰品、药水、生命/魔力上限 | `LoadoutGiver`（Minishark/Megashark） |
| `ArenaSite(s)` | 场地中心（地板行，图格坐标） | 按群落：海洋取左边缘、地狱取底部、太空取高空… |
| `DecorateArena(site, s)` | 场地加工（营火、心灯、神庙砖墙、地牢墙…） | 无 |
| `SpawnBoss(p, s)` | 召唤方式 | `NPC.SpawnOnPlayer`（等同召唤物） |
| `Control(p, boss, ctx)` | 每 tick 设置 `p.controlLeft/Right/Jump/Down/UseItem` 等，`FightContext.Aim(world)` 瞄准；返回 false 交给 AutoPilot | false |

控制在 `ModPlayer.SetControls` 阶段调用（`PreUpdate` 设置的控制会被输入层覆盖）。

18 个 Boss 都有方案。没有方案的 Boss 退回 AutoPilot 自己的流程：`BiomeSite` 选址（WoF 自然地狱走跑道评分）、
`LoadoutGiver` 配装、`BeginFight` 里的默认召唤，外加 `LogAutoPilotState` 调试日志。
GUI 自动运行（`scripts/run_trial.sh`）在进入世界约 1 秒后才准备场地；无头服务器在 `Start` 时立即准备。
`buffs: "standard"` 包含营火、心灯、铁皮、再生、敏捷、耐力、吃饱、生命力。
`ctx.Memory` 可存跨 tick 的状态；`ctx.Tick` 是本次战斗的 tick 数。

生命/魔力上限用 `LoadoutGiver.SetMaxStats(p, life, mana)`：tML 每 tick 按已吃生命水晶/果重算
`statLifeMax`，直接写 `statLifeMax` 下一 tick 就被改回 100。

`Player.Update` 在调用 `SetControls` 之前把 `maxRunSpeed`/`runAcceleration`/`jumpSpeed` 等重置为基础值
（饰品加成稍后才加回），所以 `Control` 里读到的是基础值；需要真实值时在 `ModPlayer.PostUpdateRunSpeeds` 缓存。

每次尝试开始前，整张世界的图格/墙/液体/箱子恢复成模板世界（`Explore.WorldSnapshot`），`NPC.downed*` 进度标记、
雨/沙尘暴/风也恢复；上一场搭的场地、天桥、刷过色的群落地板、挖开的大厅都不会留到下一场。
城镇 NPC 也按模板世界放回原来的 NPC 槽位（打死骷髅王会带走地牢老人）。Boss 一律从 1 号槽位起生成
（`NewNPC(..., Start: 1)`，和原版 `NPC.SpawnBoss` 一样）：毁灭者的头若在 0 号槽位，身体节第一 tick 就全部自毁。
`Main.hardMode` 每次试炼开始按 `BossCatalog` 的 `Hardmode` 设定，方案可在 `ArenaSite`/`GrantLoadout` 里覆盖。
`ArenaSites.SurfaceAt` 从太空层以下开始找、跳过平台（否则下一次尝试会建在上一场的顶层平台或太空场地上）；
太空场地放在太空层下沿（`0.35 × worldSurface`），玩家在第 41 格以上会被钳住。

同一 worker 上前一场留下的世界事件，`JobRunner.ClearWorldEvents` 在每次恢复模板世界前清掉：

- 击杀拜月教邪教徒会开启月球事件（`NPC.LunarApocalypseIsUp`、`TowerActive*`、`ShieldStrengthTower*`）。
  下一场清掉所有 NPC 后，四柱被当成已击败，`MoonLordCountdown` 开始倒数，月亮领主会出现在后面的场景里。
  实测（无头，`lc_dungeon_day` → `boc_surface_flat` → `ks_flat_day`）：倒数在克脑那场开始，史莱姆王那场被月总
  打了 3 下；GUI 录像里克脑开打 6 秒就被幻影眼打死。
- 击杀血肉墙后，困难模式转换（`WorldGen.smCallBack`，线程池线程）在恢复世界时还在写神圣/腐化带：
  `wof_bridge` 之后那场史莱姆王结束时，“恢复好”的世界里有 74007 格神圣方块（模板是 0）。现在先等
  `WorldGen.IsGeneratingHardMode` 结束再恢复。
- 击杀月亮领主后的片尾字幕（只影响画面和音乐）。

全量矩阵按矩阵顺序分配时，邪教徒只排在邪教徒/月总前面，所以月球事件以前没暴露；但同一 worker 上排在血肉墙
胜局之后的场景（矩阵里是史莱姆皇后起的肉后 Boss）都是在部分转换成神圣/腐化的世界里打的，对结果影响多大没测。
血月、日食、史莱姆雨和入侵只在昼夜切换或中午前开始，而场景从正午 / 晚上 7:30 开打，一场打不到下一个切换点，
所以不用清。

## 无头模式已处理的坑（`Common/Headless/`）

服务端从不初始化客户端子系统，而 `netMode = 0` 会让原本只在客户端跑的代码执行。已修：
光照引擎（Legacy 模式，有上限）、相机视图矩阵、屏幕滤镜/天空/覆盖层占位（`NullEffects`）、
成就管理器、`Main.hasFocus`（否则 `SetControls` 不被调用）、群落判定（`SceneMetrics` 只由客户端光照引擎
每 4 帧重扫，无头时每 4 tick 调 `ForceUpdateBiomes`，否则丛林/腐化/猩红/雪原等 Zone 一直是出生点的值）、网络线程会把无客户端的玩家槽设为不活跃、
云/血肉/伤害数字/拾取文字/RGB 键盘、死亡时存档线程崩溃、致命错误弹窗。
新出现的问题看 `out/exception_counts.json`：除 `Throw.OutOfBounds`（tML 日志钩子）和网络类异常外应为空；
任何 `Main.DoUpdate`/`Player.Update` 下的异常都意味着该 tick 被截断，结果不可信。

## 约束

- 只用无头服务器跑试炼，不启动游戏客户端窗口。
- 世界规则、Boss AI 以 `third_party/kernel/tModLoader-v2026.08.3.0/`（运行时内核，Terraria 1.4.4.9）为准。
- 目标：标准平台场地、对应群落/时间，尽量无伤（`hits == 0`）且用时最短；配装要符合该 Boss 的流程阶段。
