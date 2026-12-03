# Fork 回传（2026-12-03）：审计、GitHub、清理、issue、文献、精度、L1–L5

写给主线：这一段是 fork 做的全部工作，交接后由主线单线程继续。

## 1. GitHub 已全部推送

- 仓库 `guoshaoyang-pku/TerrariaAgent`。推送前远端只有 `main=198b770`。
- 现在 `main=5434f26`（10-30 大师模式合并），**34 个本地分支全部推送**：`claude/campaign-eoc=2b3053b`、`claude/shaft-rl=e61b2c6`、`claude/llm-director`、`claude/wr-video-research-b5af36`、`claude/master-boss-909b37=71a296a`、`work/master-mode` 等。
- 远端 34 个 head，仓库 414 KB。
- 本轮新提交：可生长代码 issue、G0 冻结表+脚本、G1 程序格式+28 个测试、三份研究备忘录、文献综述、master-boss 的 SkeletronPrime WIP、campaign-eoc 的 7 个实验 route 文件。
- 大文件（`.runs`、22 GB `videos`、`third_party`）没有进 Git。

## 2. 内容审计：没有批量删除

- 本地 34 个分支头部仍是 11-15 的提交，29 个 worktree 全在；跟踪文件 main 182 / campaign-eoc 460 / shaft-rl 493；reflog 无异常。
- 腾讯云 `pro5kvrdma3`：`/data/terraria_agent` 244 GB，lane 全在（campaign、campaign2、campaign3、film、hellguard、master、master2、shaftrl、vid5），学习实验 79 个 run 目录在。
- `pro5kvrdma5`：172 GB，tinyworld 的 64 张超小世界完整。
- 11 月临时 Pro5k 五台已回收（22 端口连不上），Terraria 数据没落在那里。北京 5090 七台是别的项目。

## 3. 3 号节点清理完成（用户授权）

先归档元数据再删旧 run：每个 run 只留 `results/segments/summary/args/campaign/events/rows`，打包到 `.runs/_archive/<lane>/`（共约 44 MB），然后删目录。

| lane | 清理前 | 清理后 |
|---|---|---|
| shaftrl | 50 G | 941 M |
| campaign | 23 G | 341 M |
| campaign2 | 58 G | 302 M |
| campaign3 | 81 G | 697 M |

`/data` 空闲 920 G → **1.2 T**，释放约 250 GB。保留：`goal` 515 M（rows+samples）、`_hv30`、`_tinystart`、`_world_*`、`_kernel`；hellguard 16 G 和 vid5 15 G 视频 lane 未动。

## 4. 整理的 issue 已写好并推送

路径：`.claude/worktrees/shaft-rl/docs/issues/2026-12-03-growable-code.md`（`claude/shaft-rl`，e61b2c6）。

内容：
- 一句话主张：纯代码弱在不会变异；
- 现状六个关键数字；
- 代码当基因组的对照表；
- 五个变异算子（拼接、抽象、特化、组合、LLM 改写）；
- reward 三层 + 三条护栏（相对适应度、泛化、生态位）；
- **G0–G6 任务清单**（产出/验收/算力/依赖）；
- 不做什么、风险、分发说明；
- 新增“先看别人做到了哪”一节，链到文献综述。

**G0**（l2e 冻结表，`scripts/goal_evals/eval_table.py`）和 **G1**（`learn/grow`：`terra-grow/1` 格式、splice/specialize/compose、28 个测试）已完成并验证；G2–G6 未做。

## 5. 文献调研（mcp-true 桥接不可用）

本机没有 `neon_head` / `neon_workers_m5` 网关工具；预检显示 M5 无登记标签页、无专用浏览器目录，登录和 Pro 未验证。所以没走 GPT 派单，改为直接联网。

结论在 `docs/research/literature_2026-12-03.md`：

| 工作 | 要点 |
|---|---|
| PSN（COLM 2026） | 可执行技能图；沿轨迹符号反向传播定位故障；成熟度门控；重构回滚；Minecraft 钻石 32±10 次迭代 6/6，Voyager 2/6 |
| SpeedRunner（JHU） | wake/sleep 改技能库；每条测试轨迹 $0.18 对 ASI $0.86、OPO $2.01 |
| ShinkaEvolve | LLM 变异 + 岛屿存档 + 新颖性拒绝 + bandit；圆堆积 150 样本 SOTA |
| PASE | 程序化技能 + 验证门控“不低于前代才提交” |
| TRACE / Trace2Skill | 从轨迹蒸馏技能库 |
| AlphaEvolve / DGM | 进化代码库 / 自改写智能体存档 |
| TerraBlind | 泰拉瑞亚：LLM 写 JS + Jev 快决策；肉山 14:15，但 3 倍速且开无敌/关刷怪 |
| terraria-agent-harness | 快脑寻路 + 慢脑目标，70 场景 Gym |

我们的候选增量只有四点：确定性引擎可回滚试跑当适应度；类型化有界策略基因组；多地图生态位；学到的“预演谁”短名单。

## 6. 精度（百步穿杨）为什么有误差

代码在它建模的东西上精确：弹速、重力延迟、extraUpdates、风暴弓头顶生成、提前量迭代。误差三类：

1. **不可约：武器散布。** 链式机枪每帧每轴 ±1.5 px、约 19 px/帧 → 方向抖动 ±4.5°；500 px 外横偏 ±39 px，目标 24 px 宽，命中上限约 60%（实测教徒悬停 0.59–0.62、机械骷髅王悬停 0.68–0.72）。只能靠靠近或换武器。
2. **可约：目标模型。** 提前量假设匀速，Boss 会加速转向；PrimePredictor 复刻 AI 后 0.72→0.75，提升小说明散布占大头。
3. **可约：飞行/开火细节。** 出生点、光标量化、连发节奏、风暴弓多箭、遮挡。

ShotLog 已记录 ArrowErr（10 帧时求解弹道与实际弹道偏差）、TargetErr（会合时刻目标位置偏差）和命中/墙/飞过/目标消失。精度研究 = 用引擎 oracle 测每个武器与距离的命中上限，把未命中拆成散布/模型/细节；若代码已贴着 oracle，继续调瞄准无用，应改交战距离和武器选择。之前派的精度研究文档没写出来（会话结束时被中断），需要重派。

## 7. L1–L5 是什么

| 编号 | 问题 | 对比 | 通过标准 |
|---|---|---|---|
| L1 | 精确引擎当适应度是不是必需品 | 同一技能、同算力：CFG 进化 vs 只读轨迹改库 | 留出地图上配对比较金币/分和死亡 |
| L2 | 验证门禁有没有用 | 有门禁 vs 每个补丁都接受 | 分数不差、回退和过拟合少 |
| L3 | 单血脉 vs 生态位 | 按地图特征保留精英 vs 一条线；训练 1–40，测 49–64 和新种子 | 分布偏移下更稳 |
| L4 | 短名单网络是不是真增益 | 网络挑 8 条 vs 随机 8 条 vs 前 8 条 | 配对优势显著（之前 +7.6 秒） |
| L5 | 精确 fork 的速度优势 | 同墙钟：1000 次短 fork vs 10 次完整跑局 | fork 组找到更好 spec |

五组都输，就等于用更慢的方式重做 PSN/SpeedRunner。

## 8. 待办与需要决定

1. G2–G6 分发：G2 父子配对评估驱动；G3 演化 proposer；G4 竖井 DSL；G5 库生长；G6 干净测试 49–64。
2. L1–L5 先做哪个，建议 L1。
3. 精度研究文档重派。
4. 分支合并：campaign-eoc 518 个提交、shaft-rl 526 个，仍未合入 main，合并会冲突。
5. 3 号节点已回到 1.2 T 空闲；5 号节点 2 T 空闲，不用清。
