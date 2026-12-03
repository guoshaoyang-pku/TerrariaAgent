# 文献调研：可生长代码 / 程序演化 + 长时程游戏（2026-12-03）

目标：在我们动手做“可生长的代码”之前，确认是否已有人做过同样的事，逐条对比我们的设计，找出真实空白。

mcp-true 的桥接在本机不可用（没有 `neon_head` / `neon_workers_m5` 网关工具；预检显示 M5 没有登记标签页和专用浏览器目录，`signed_in` 与 `pro_selected` 均未验证）。本文件是直接联网检索的结果，链接均给出；论文数字来自摘要、项目页或检索摘要，标“未核实”的没有读全文。

## 已经有人做了，而且很近

| 工作 | 做法 | 证据/数字 | 和我们的重叠 |
|---|---|---|---|
| **PSN**（Evolving Programmatic Skill Networks，COLM 2026，[项目页](https://evolving-skill-networks.github.io/)，arXiv 2601.03509） | 技能是可执行程序，组成有向图；沿执行轨迹做“符号反向传播”定位故障，成熟度门控决定哪些技能可改；合并/抽取/剪枝有回滚；规划器先用符号反链再用 LLM | Minecraft 钻石工具 32±10 次迭代 6/6，Voyager 2/6 | 技能库生长、失败归因、结构重构 |
| **SpeedRunner**（JHU CLSP，[项目页](https://jhu-clsp.github.io/speedrunner/)，arXiv 2608.11338） | 技能是程序；wake 阶段跑轨迹，sleep 阶段由一个 coding agent 增删改写函数；“只从轨迹学，不重放、不单独验证” | Crafter 200 条轨迹、30 条留出；每条测试轨迹 \$0.18，ASI \$0.86，OPO \$2.01 | 可执行技能、库的重写、成本随训练下降 |
| **ShinkaEvolve**（Sakana AI，[代码](https://github.com/SakanaAI/ShinkaEvolve)，arXiv 2509.19349） | LLM 当变异算子；岛屿模型存档、代码新颖性拒绝采样、bandit 选模型 | 圆堆积新 SOTA，仅 150 个样本 | 变异算子、存档、样本效率 |
| **PASE**（arXiv 2611.14019，[代码](https://github.com/NEUIR/PASE)） | 技能 = 可编辑程序 + 说明；ReAct 提议补丁；**验证门控：分数不低于前代才提交** | SpreadsheetBench 等，+2.8% | 准入检验、程序化技能 |
| **TRACE / Trace2Skill**（arXiv 2608.22793 / 2603.25158） | 从轨迹蒸馏技能库；描述 + 规则，或把局部经验归纳成可迁移技能 | CAR-bench；跨模型迁移 | 从轨迹挖技能 |
| **AlphaEvolve**（DeepMind 2025，arXiv 2506.13131） | 进化整个代码库，评估函数返回标量；Gemini 集成变异 | 4×4 复数矩阵 48 次乘法；调度回收 0.7% 算力 | 评估驱动、代码级进化 |
| **Darwin Gödel Machine**（Sakana/UBC，arXiv 2505.22954） | 智能体改写自己的代码，保留全部后代的存档 | SWE-bench 20.0→50.0，Polyglot 14.2→30.7 | 存档、经验验证替代理论证明 |

泰拉瑞亚侧已有两个直接对手：

- **TerraBlind**（[GitHub](https://github.com/Reisenbug/TerraBlind)）：LLM 写 JavaScript 行为程序（Code as Policies），Jev 快速决策模型做 Boss 走位/武器选择，任务 DAG + 技能库。肉山演示 **14 分 15 秒（3 倍速）**，即约 42 分 45 秒游戏时间；用了 Gills/Shine、关闭刷怪、无敌、快进等辅助，作者要求披露。
- **terraria-agent-harness**（[GitHub](https://github.com/hamnaanaa/terraria-agent-harness)）：快脑做实时地图/寻路，慢脑做长程目标，70 个场景的 Gym；准备过装备的 Boss 能赢，但不稳定。

## 我们和它们真正不一样的地方

1. **适应度来自精确引擎，而不是 LLM 自评或少量留出。** KernelFork 同进程重放 320/320 一致，整世界快照 13 ms，一台节点约 70 局/秒（60 秒对局、96 进程），一天可做上千万次局部试验。文献里没有把“确定性游戏内核的可回滚 fork”当作进化适应度的做法；PSN/SpeedRunner/PASE 的反馈来自 LLM 读轨迹，AlphaEvolve 的评估器是批处理程序。
2. **策略是类型化 CFG，产生式一次只改一个字段/一个节点。** 这是从 task-infra 借的：类型在字母表、结构验证先于运行、每个标量有界、规范化身份、提案先过滤再限量。PSN 的技能是任意 JS 程序，SpeedRunner 的函数库也是自由文本代码；没有“基因组大小”约束。
3. **多地图生态位 + 父子配对。** 我们的增益随地图从 +2.8 到 +18.8 秒，必须同图配对；小地图 9 秒一张，可做 MAP-Elites 式生态位。文献里 ShinkaEvolve 有岛屿模型，但没有“环境即考卷”的生态位划分。
4. **学到的不是打分，而是“预演谁”。** 手写打分 + 引擎预演已经很强（+30.7 秒）；学到的价值替代打分更差（89→47 秒），唯一有效的是短名单：64 个候选里挑 8 条预演（+7.6 秒，逼近 N=16 老师）。PSN/SpeedRunner 里没有这种“分配验证预算”的角色。

## 可证伪的对照实验

| 编号 | 对比 | 判定 |
|---|---|---|
| L1 | 同一技能（丛林开箱）上，CFG 进化 vs SpeedRunner 式“只读轨迹改库” | 在留出地图上同算力谁的分更高；若轨迹式不差，我们的引擎验证不是必需品 |
| L2 | 引擎验证准入 vs 无验证（PASE 的“不低于前代”去掉） | 前者是否显著减少回退和过拟合 |
| L3 | 单血脉 vs 生态位存档（按地图特征） | 分布偏移下（换 16 张没见过的图）谁更稳 |
| L4 | 短名单网络 vs 均匀预演 8 条 | 我们的 +7.6 秒能否复现；不能则网络角色重估 |
| L5 | 我们的精确 fork 适应度 vs 只用少量完整跑局 | 同样评估预算下进化速度 |

## 结论

“可生长代码”不是空白；PSN、SpeedRunner、ShinkaEvolve、PASE 已经把“程序即技能 + 失败归因 + 库重构 + 验证准入”做出来了，TerraBlind 也在泰拉瑞亚上验证了 Code-as-Policies 的可行性。我们可能的增量是**把确定性引擎的可回滚试跑当作适应度与验证器**，以及**类型化、有界的策略基因组 + 多地图生态位 + 学到的预演分配**。这三点需要 L1–L5 的对照来证明；否则我们只是在重做 PSN/SpeedRunner，而且更慢。

## 来源

- PSN: https://evolving-skill-networks.github.io/ ，arXiv 2601.03509
- SpeedRunner: https://jhu-clsp.github.io/speedrunner/ ，arXiv 2608.11338
- ShinkaEvolve: https://github.com/SakanaAI/ShinkaEvolve ，arXiv 2509.19349
- PASE: https://github.com/NEUIR/PASE ，arXiv 2611.14019
- TRACE: arXiv 2608.22793；Trace2Skill: arXiv 2603.25158
- AlphaEvolve: arXiv 2506.13131；Darwin Gödel Machine: arXiv 2505.22954
- TerraBlind: https://github.com/Reisenbug/TerraBlind
- terraria-agent-harness: https://github.com/hamnaanaa/terraria-agent-harness
