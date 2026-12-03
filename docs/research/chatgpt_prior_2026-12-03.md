# ChatGPT 旧讨论（公开分享）：代码演化 + RL + 泰拉瑞亚

来源：<https://chatgpt.com/share/6b1170a5-a624-83ea-945e-2006adca796d>，标题「氧化算法结合强化学习」。
读取方式：公开分享的 backend-api 返回的 JSON（66 条非空消息，约 3.2 万字符，只读可见分支）。读取时间 2026-12-03。
注意：这是 ChatGPT 的说法，下面标“未核实”的部分没有独立验证。

另一条私有链接 `/c/6affd654-...` 需要登录（backend-api 返回 401），本环境没有已登录的浏览器，暂时读不到。需要用户导出或生成分享链接。

## 它讨论的

1. 代码演化的已有工作：PSN、Trace、SpeedRunner、ShinkaEvolve；泰拉瑞亚侧的 TerrariaAI（gmtrooll，另一个仓库）与 TerraBlind（Reisenbug）。
2. 一次对我方仓库公开版本 198b770（2026-10-29）的代码阅读，给出四条批评。
3. Expert Iteration：用更强搜索产生决策，再训练网络指导搜索。
4. IDBD / 持续学习文章（oaklab）：逐参数学习率、在线交叉验证；结论是它适合在线校正预测模型，不直接解决代码演化和时间信用分配。

## 相关工作（它列的，均未核实）

| 工作 | 它说做到了什么 | 和我们的关系 |
|---|---|---|
| PSN（Evolving Programmatic Skill Networks, 2026） | 技能组成程序图；按执行轨迹定位失败技能；优先改不可靠技能、保护成熟技能；结构重构与回滚 | 最贴近“技能库生长 + 失败归因” |
| Trace（Microsoft）+ 2025 论文 | 标记可优化的 Python 函数；跟踪调用与数据依赖；用执行反馈让 LLM 改函数 | 对应“改哪段代码” |
| SpeedRunner（JHU CLSP, 2026） | 读轨迹增删改技能、抽公共函数；修改阶段没有回放验证 | 对应“经验固化成脚本”，缺验证 |
| ShinkaEvolve（Sakana） | 代码变异、并行评测、保留候选、限定可改区块 | 外层演化循环 |
| TerrariaAI（gmtrooll） | 规划 + PPO 导航，无头服务器训练 | **不是我们的仓库**；只能当外部参照 |
| TerraBlind（Reisenbug） | LLM 写 JS 脚本、任务依赖图、脚本修订、失败现场记录 | 脚本执行与修订的接入参照；演示用了无敌/关刷怪，不能当正常规则速通证据 |

## 它对我们代码的四条批评，以及现在的状态

它读的是公开分支 198b770（10-29）。我们用 `claude/campaign-eoc` 559c695（11-15）核对：

| 批评 | 核对结果 |
|---|---|
| MPC 候选主要由手写近似模型预测（`Kinematics.Step`、`PilotModel.Step`），真实内核只负责执行 | **部分仍成立**：跑图候选仍走近似模型；学习栈的 `learn_goal` 已改成真实内核整世界预演 |
| 跑图导航没有纳入怪和弹幕的未来轨迹，`ExploreRunner.Defend` 只挥剑 | **已修**：`Navigator.Threats`（Navigator.cs:27）、`ExploreRunner.cs:212` 注入、`NavGrid.AddDanger` 参与代价 |
| `run_trials.py` 的 `ensure_world` 换了 seed 仍用旧世界 | **不成立**：`world_dir(seed, evil)` 目录名带 seed（scripts/run_trials.py:103-109） |
| `WorldSnapshot` 不是完整状态快照 | **已被取代**：`shaft-rl` 上的 `KernelFork` 保存全部模拟静态、箱子、液体、方块，同进程 320/320 一致 |

它给的方法论里，值得保留的三点：

1. **失败分三类**：预测错（模型）、候选里没有好动作（生成/预算）、有却不选（打分/价值）。这和我们自己的诊断一致，可以做成标准字段。
2. **Expert Iteration 摊销搜索**：强搜索产生候选，小网络排序；我们已经看到短名单（网络排 64 选 8 预演）有效，但“仅模仿当前近似打分不会变强”，需要更强搜索或真实执行结果提供新信息。
3. **IDBD 适合残差动力学模型**（`s_{t+1} = F(s_t,a_t) + r_θ`），不适合直接做代码演化；代码分支没有可微敏感度。

## 对我们当前计划的增量

- 我们的 CFG/类型化 spec 思路（task-infra 风格）在这段对话里没有出现，是新的。
- PSN 的“按失败轨迹定位技能、保护成熟技能、回滚验证”可以直接借来做变异准入。
- Trace 的“只改被标记的函数”和 ShinkaEvolve 的“限定可改区块”正好对应“冻结机制、只演化 spec”。
- SpeedRunner、PSN 的 token 成本（PSN 自报每任务约 107K token，Voyager 约 30K，未核实）提醒：LLM 变异要少量、只用在精英上。

## 待办

- 私有会话 `/c/6affd654-...`：需要用户生成分享链接或导出。
- 相关工作需独立核实（PSN/Trace/SpeedRunner/ShinkaEvolve 的代码与论文）。
- 给 ChatGPT 的追问稿在 `docs/research/chatgpt_followup_prompt.md`。
