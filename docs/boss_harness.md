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
沙尘暴/暴风雪的覆盖层占位必须是 `SimpleOverlay`（`Player.UpdateBiomes` 会强转后设透明度，否则该 tick 的群落更新被截断）。
暴风雪循环音效：服务端 `SoundEngine.GetActiveSound` 恒为 null，`UpdateBiomes` 设音量时抛 NRE（内核自己会捕获），
启动时直接置 `Player.disabledBlizzardSound`。
近战：`Player.ItemCheck_ApplyUseStyle_Inner` 在 `dedServ` 下直接返回，`itemLocation` 停在 (0, 0)，挥砍判定框落在世界原点，
剑永远打不中；探索任务里已在 `Explore/ExploreHooks.cs` 修正（只对探索任务生效），Boss 方案若要用近战需同样处理。
新出现的问题看 `out/exception_counts.json`：除 `Throw.OutOfBounds`（tML 日志钩子）和网络类异常外应为空；
任何 `Main.DoUpdate`/`Player.Update` 下的异常都意味着该 tick 被截断，结果不可信。

## 录像：真实游戏画面 → mp4（`scripts/record_fights.py`）

无头服务器从不渲染。要看真实画面，起 tModLoader **GUI 客户端**跑同样的场景、同样的 Boss 方案，逐帧录成 mp4：

```bash
python3 scripts/record_fights.py --scenario ks_flat_day eol_hallow_night --parallel 2 --run demo
python3 scripts/record_fights.py --scenario wof_bridge --width 1920 --height 1080 --codec videotoolbox --run demo   # 同一 run 追加客户端
python3 scripts/record_fights.py --scenario sk_dungeon_flat --difficulty master     # 需要带 ScenarioConfig.Difficulty 的代码
python3 scripts/record_fights.py --explore dungeon copper life_crystal --spawns    # explore 任务（同 run_explore.py）
```

`--explore` 用 `scripts/explore_tasks.json` 的任务名，生成和 `run_explore.py` 一样的 `kind: explore` 任务，
客户端上由同一个 `ExploreRunner` 执行，每个任务一个视频（视频长度 = 任务的游戏时间）。

流程：

1. 每个客户端一个独立存档目录 `.runs/<run>/c<k>/`（`-tmlsavedirectory`：Mods、世界副本、脚本生成的
   `config.json`、`job.json`），不碰 `~/Library/Application Support/Terraria/tModLoader`。进程经软链
   `.runs/_kernel/BossPilotClient.dll` 启动，`pkill -f tModLoader.dll` 杀不到它。`config.json`：窗口化固定尺寸
   （默认 1280x720）、全部静音、跳过首次启动/语言菜单、关自动存档、FrameSkip=Subtle、画质固定 High。
2. `MenuBootstrap` 在主菜单创建 Pilot 角色，进入 `BOSSPILOT_WORLD`；`Common/Recording/ClientJob.cs` 用与无头
   **同一个 `JobRunner`** 跑 `job.json`（每次尝试前恢复模板世界；结果行和 6 Hz 状态快照写 `c<k>/out/`，格式同
   `run_trials.py`），做完退出游戏。
3. `Common/Recording/FightRecorder.cs`：每次 `Main.DoDraw` 之后用 `GraphicsDevice.GetBackBufferData` 读回后台缓冲
   （OpenGL 驱动，方向正确，720p 约 0.8–2 ms/帧），由后台线程按 rawvideo RGBA 管道喂给
   `/opt/homebrew/bin/ffmpeg`（默认 libx264 veryfast crf 20，`--codec videotoolbox` 为硬件编码）。不需要 macOS
   屏幕录制权限。**视频第 i 帧 = 战斗第 i tick**：没画出来的 tick 重复上一帧，同一 tick 画两次只取一次，
   所以视频时长严格等于日志里的战斗时间（`repeated_frames` 记录补帧数，目前都是 0）。
4. 输出 `.runs/<run>/videos/<scenario>.mp4`（`--videos` 可改目录；同名已存在则 `-2`、`-3`…），同名 `.json`
   （帧数、补帧、读回耗时、实际耗时与实时倍率、无焦点/最小化/隐藏的 tick 数、每次受击的视频时间和来源 `hurts`、
   对应结果行 `results_file` + `result_row`）、`.ffmpeg.log`、默认 3 张 PNG 截图（`--stills`），
   以及 `.runs/<run>/index.json`（含 ffprobe 时长和全部结果行）。

窗口：默认 `--window hidden`。tML 加载的约 10 秒窗口可见但不抢焦点（`SDL_MAC_BACKGROUND_APP=1`），进入世界后
`SDL_HideWindow`。`--window normal|minimized` 保留窗口，`--foreground` 允许启动时抢焦点。

客户端与无头的差异（`ClientJob` 已处理）：

- 单机模式窗口一失焦就暂停（`Main.DoUpdate`：`!hasFocus && netMode == 0` → `gamePaused`）。每次更新前把 FNA 的
  `Game.IsActive`（字段 `INTERNAL_isActive`）置真，`InactiveSleepTime` 置 0。
- macOS App Nap：窗口全部隐藏/最小化时进程被节流，实测只有 0.58×（最小化）/0.77×（隐藏）实时。
  `NSProcessInfo beginActivityWithOptions`（UserInitiated | LatencyCritical）关掉后，隐藏窗口恢复 1.00×。
- 光标就是瞄准点：瞄准点落在快捷栏、血条或 buff 图标上时 UI 置 `mouseInterface`，`Player.Update` 转成
  `delayUseItem`，而 `delayUseItem` 只在不按使用键的 tick 才清，按住自动武器时永远不清 → 永久停火。EoL 悬在玩家
  头顶，客户端因此 420 秒超时（无头约 73 秒胜）。`ClientJobPlayer.PreUpdate` 每 tick 清这两个标志，与无头
  （不画 UI）一致。`scripts/run_trial.sh` 的 GUI 试炼不走 `ClientJob`，仍有这个问题。
- 小地图关闭（1280x720 下挡住右侧四分之一，常常正好挡住 Boss）。
- 视野：缩放最小 1×，1280x720 只看得到左右各 40 格。`wof_bridge` 中肉山离玩家始终约 40–50 格，要用
  `--width 1920 --height 1080`（左右 60 格）才拍得到墙。

实测（M5 Max，同一模板世界，`.runs/final`）：

| 场景 | 结果 | 战斗 | mp4（ffprobe） | 帧数 | 补帧 | 战斗实际耗时 | 实时倍率 | 文件 |
|---|---|---|---|---|---|---|---|---|
| ks_flat_day（720p，2 客户端并行） | victory，0 伤 | 32.13 s | 32.13 s | 1928 | 0 | 36.7 s | 0.88× | 10 MB |
| eol_hallow_night（720p，2 客户端并行） | victory，0 伤 | 72.48 s | 72.48 s | 4349 | 0 | 78.3 s | 0.93× | 37 MB |
| wof_bridge（1080p，单客户端，libx264） | victory，0 伤 | 41.45 s | 41.45 s | 2487 | 0 | 60.3 s | 0.69× | 39 MB |

- 单个客户端 720p：正常窗口、前台或后台无焦点、隐藏（关 App Nap 后）都是 1.00× 实时；3 个隐藏客户端并行
  0.91–0.94×。录像跟不上时游戏本身变慢（Subtle 模式每画一帧才更新一次），视频不丢帧、时长不变。
- 1080p 下 libx264 veryfast 是瓶颈（合成画面也只有 2.3× 实时，真实画面更慢，上表 0.69×）；
  `--codec videotoolbox`（硬件编码，10 Mbps）同一场 wof_bridge 1080p 是 1.00× 实时，40 秒 50 MB。
- 启动开销：启动到开打约 13 秒（tML 加载约 10 秒 + 进世界 + 场地准备 105 tick），同一客户端相邻两场之间约 2 秒，
  结束后编码收尾 + 退出约 1–2 秒。单场 KS 从启动到进程退出 49 秒；3 场 KS 用 3 个客户端并行共 121 秒。

### 视频画廊（`scripts/video_gallery.py`）

按计划文件 `scripts/gallery_plan.json` 一次录一批：Boss（经典、大师各一组，每个 Boss 一个代表场景）、跑图
（地标）、资源搜集（矿石、生命水晶、开箱）。输出到主仓库的 `videos/<批次>/<组>/`（`videos/` 在
`.git/info/exclude` 里，不进 git；从 worktree 运行也写到主仓库）。

```bash
python3 scripts/video_gallery.py --parallel 3                       # 整个计划，批次名默认今天的日期
python3 scripts/video_gallery.py --only boss/master --batch 2026-10-29
python3 scripts/video_gallery.py --index --batch 2026-10-29         # 改完 reviews.json 后只重建 index.md
```

- 计划里每项的数字是预估游戏秒数（来自无头结果），只用来把视频装进每个约 `client_seconds` 的客户端；客户端按
  从长到短排队，最多 `--parallel` 个同时跑。默认 1920x1080、`h264_videotoolbox` 6 Mbps。
- 每个视频旁边生成 `.jpg`（12 帧等间隔缩略图）和 `_hits.jpg`（前 8 次受击前 0.1 秒的画面，标注时间、伤害、来源）。
- `manifest.json`：每个视频的元数据 + 对应结果行 + 每次录制的代码版本（渲染树 HEAD，以及沿第一父提交逐个
  拆开的合并来源分支和提交）。`index.md` 由它和人工点评 `reviews.json`（`{"<组>/<名>.mp4": "点评", "_summary": "总评"}`）生成。
- 各组都设了 `"light": 0.35`（`--light`，环境变量 `BOSSPILOT_VIDEO_LIGHT`）：每格光照下限，只影响画面。
  不设的话，跑图任务从清晨 4:30 开始，地表很暗，挖开的竖井和洞穴全黑（导航从不放火把），看不见人物；神庙、地牢、
  地下丛林和夜晚的 Boss 场地也接近全黑（0.25 时岩层可见、大厅内部仍暗）。光照不参与任何 AI 或玩家逻辑，
  无头服务器根本不算光照。
- `--pick <组>/<名>` 只补录几条（存为 `<名>-2.mp4`，`index.md` 里排在原视频后面）。
- 一个客户端里按矩阵顺序跑场景：杀死邪教徒会开启月球事件，2026-10-29 批次里它漏进了下一场（经典克脑开打 6 秒
  被月总的幻影眼打死）。`fix/lunar-event-leak` 起 `JobRunner.ClearWorldEvents` 在每次尝试前清掉月球事件和
  血肉墙的困难模式转换；按矩阵顺序跑仍保留，和无头全量矩阵一致。
  月总被杀后的片尾字幕（只影响画面和音乐）由 `ClientJob` 在每场开打前清掉。
- 要录最新打法，先建一个临时的 detached worktree，把各分支合在一起再录（只用于渲染，不移动任何分支）：

```bash
git worktree add --detach .worktrees/render work/record-video
git -C .worktrees/render merge --no-edit work/master-mode claude/epic-cray-07ddae
```

没有 `.runs/_world` 时脚本会自己生成模板世界（几分钟）；也可以从别的 worktree 复制同种子的 `.runs/_world`。

第一批（`videos/2026-10-29/`）：Boss 经典、大师各 18 个场景 + 跑图 6 + 搜集 5，共 47 条，14 个客户端、3 个并行，
29 分钟录完；另补录 5 条。1080p、`h264_videotoolbox` 6 Mbps，3 个客户端并行时每条都是 0.99–1.00× 实时，
52 条共 86 分钟、3.9 GB。

### 能否逐帧复现无头尝试

能否让客户端逐帧复现某次无头尝试：**不能**（试过，未保留代码）。在战斗第 0 tick 用固定种子重设
`Main.rand`，再对比 6 Hz 状态快照：两次**无头**、同种子、同 `GameUpdateCount` 的运行，Boss 血量在 0.3 秒内
就出现 1–2 点差（`Main.DamageVar` 的伤害浮动，说明有别的代码以不确定的次数消耗 `Main.rand`），位置在
1–4 秒后随之分叉。客户端与无头也一样：前 1–4 秒玩家和 Boss 位置逐位相同，之后分叉；设不设种子没有可测的区别。
要看某次无头尝试，只能看坐标回放；客户端录像是同一方案的另一次独立尝试。

## 约束

- 批量试炼只用无头服务器；GUI 客户端只用于录像（`scripts/record_fights.py`），其他场合不启动游戏客户端窗口。
- 世界规则、Boss AI 以 `third_party/kernel/tModLoader-v2026.08.3.0/`（运行时内核，Terraria 1.4.4.9）为准。
- 目标：标准平台场地、对应群落/时间，尽量无伤（`hits == 0`）且用时最短；配装要符合该 Boss 的流程阶段。
