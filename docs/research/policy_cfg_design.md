# 政策 CFG：把跑图技能变成可进化的类型化语法

状态：设计稿，2026-12-03。只读参考 task-infra；代码引用的基准是 `.claude/worktrees/campaign-eoc` 与 `.claude/worktrees/shaft-rl`（行号按当日快照）。

## 0. 结论

先 CFG 化**丛林开箱（jungle chest tour）**，不是竖井。它已有正基线（敌军在时 1.28 金/分）、稠密适应度和一页能写完的旋钮；竖井 0/22 没有可做 L2 基线对齐的父代。基因组约 **40 个数**（硬上限 120），冻结约 **1.4 万行**技能实现。

## 1. task-infra 的七条规则（提炼）

- **R1 类型在字母表，不在程序。** 每个 op 自带字段表（`swiglu` 只有 `input`，`joint_attention` 有 `r,h`），引用只准指向已声明且拓扑在前的端口：`main/grammars/policy-cfg/v1/grammar.py:11-13, 28-54, 93-98`。
- **R2 结构验证先于运行。** 拓扑 id、R/H 符号轴、活跃性（所有输出都被读到）、动作总数 29、参数/MAC 上限都在 `resolve()` 里拒绝，且先于 import torch：`policy-cfg/v1/grammar.py:97-101, 107-108, 147-150`；`main/gens/test_policy_cfg.py:57-84`。
- **R3 一条产生式 = 一个字段或一个图地址。** 改宽度是 `_patch(s,("width",),…)`；插/删节点只动一个拓扑位置并重编号：`main/gens/policy_cfg.py:13-19, 39-50, 93-122`；`operator-cfg/v1/GRAMMAR.md:50-55`。
- **R4 每个标量和规模都有界。** `bounded(x,lo,hi,step)` 强制 int、区间和步长；节点数、深度、readout 组数、参数量各有独立上限：`policy-cfg/v1/grammar.py:22-25, 65, 91, 100, 118, 142, 149`；`operator-cfg/v1/grammar.py:49-51, 96-98`。
- **R5 规范化确定身份。** 先补默认（`setdefault`），保留分支/停止顺序（顺序影响浮点与语义），再对排序键的 JSON 做命名空间哈希；环境/任务不进模型键：`policy-cfg/v1/grammar.py:67, 82-84, 154-159`；`operator-cfg/v1/grammar.py:192-200`；`cfg_protocol/__init__.py:100-108`。
- **R6 提案先过滤再限量。** 每个子代先 `resolve`（失败即丢），按 `model_key` 去重并排除父代/已见；再按编辑族轮转取样，最多 8 条：`policy-cfg/v1/grammar.py:124-166`；`gens/operator_cfg.py:149-168`。
- **R7 证据分三级。** L1 可执行（类型/形状/闭包），L2 基线逐位或逐样本一致（旧 checkpoint 的 state_dict 与前向相等），L3 种子化单步编辑回放与独立导出：`operator-cfg/v1/GRAMMAR.md:70-84`；`gens/test_policy_cfg.py:87-106, 109-141`；receipt 的 execution/setting 绑定见 `cfg_protocol/__init__.py:65-84, 127-148`。

## 2. 先做哪个技能

| 技能 | 已测数字 | 证据 / 风险 |
| --- | --- | --- |
| 丛林开箱 | 20 starts × 5 seeds：正常刷怪/无敌/无刷怪 = **4.50 / 5.25 / 7.55 箱/局**，**1.28 / 1.72 / 2.67 金/分**；有敌时金率减半，收益在“不为敌人停下”（`shaft-rl/docs/handoff/memory_snapshot.md:271`） | 有正基线可做 L2；fitness 稠密；旋钮已集中：`ChestTour.cs:11-19, 75, 111-118`，`WrShopping.cs:323, 398-416, 232-234` |
| 竖井下降 | 17 个手写选项 PPO 48h **0/20**；修 bug 后搜索 **0/22** 骑到地狱，中位 536 s（纯镐 843 s）；WR 的“下落循环”不在计划库（`shaft-rl/docs/issues/2026-12-03-growable-code.md:11-16`） | 结构收益最大，但没有成功父代；L2 只能对“0 次 + 深度/秒”代理，留作第二目标 |

选择理由：CFG 的第一价值是**可验证的局部编辑**。开箱的预算/放弃/权重规则在代码里已是 6 个显式数字，改一个就能在同一张图上配对比较；竖井的 0/22 让“一次变异是否更好”只剩稀疏信号。

## 3. 类型化语法：JungleTour v1

```text
Tour    ::= Stop{0..16}
Stop    ::= Visit | Skip | Detour | Sell
Visit   ::= chest-ref Guard Budget          -- 一个箱子 = 一个节点
Skip    ::= Guard                            -- 命中则不访问
Detour  ::= Pots(radius) | Chest(cap)
Sell    ::= Pool
Guard   ::= True | Fact | Not(Guard) | And(Guard,Guard) | Or(Guard,Guard)
Fact    ::= TimeLeft > τ | Price ≥ p | Distance ≤ d | Depth ≤ h
          | CrossesEvil | Night | Has(item)
Budget  ::= clamp(min(a·est, b·price+c), lo, hi) ∧ plan ≤ d·plan_est+e
chest-ref ::= Coord | Style(int) | Rank(metric)   -- metric ∈ {nearest, value_per_s}
Pool    ::= {Junk | Accessory | Ore | Wood | …}
```

**类型洞与边界**（全部有默认，`resolve` 补全）：

| 洞 | 类型 | 区间 | 步长 | 默认 |
| --- | --- | --- | --- | --- |
| budget_s | int | 300..1200 | 15 | 615 |
| max_chests | int | 1..16 | 1 | 8 |
| depth_max | int | 0..80 | 5 | 40 |
| a（est 系数） | float | 1.5..4.0 | 0.25 | 2.0 |
| b（price 系数） | float | 1.0..3.0 | 0.2 | 1.6 |
| c（price 常数） | float | 0..30 s | 2 | 10 |
| lo / hi（单站夹紧） | int | 6..150 s | 6 | 6 / 150 |
| d / e（计划上限） | float | 1.0..2.5 / 0..20 s | 0.1 / 1 | 1.5 / 10 |
| τ（剩余时间守卫） | int | 0..300 s | 15 | 60 |
| p（金/秒守卫） | float | 0..0.1 | 0.005 | 0.02 |
| style 权重 | float | 0.4..2.0 | 0.1 | 0.6 / 1.6 |
| pot_radius | int | 0..20 | 1 | 10 |
| NoProgress | int | 300..1800 ticks | 60 | 1800 |

**不变量**：`lo ≤ hi`、`a,b,d ≥ 1`、`τ < budget_s`；Stop 坐标唯一且顺序即语义（规范化**不得排序**）；Guard 是闭项（每个 Fact 在该站可观测）；`sell ∩ keep = ∅`（路线物品不得卖，参照 `WrShopping.cs:44-80` 的 `MetalsKept`）；`depth_max` 相对 `Main.rockLayer`（`WrShopping.cs:405`）；坐标**晚绑定**——bench 种子的箱子坐标是地图数据，不进 genome，selector/rank 才进；全局 Guard 节点 ≤6、Stop ≤16、Sell ≤3。

## 4. 一个完整 spec 及其含义

```json
{
  "kind": "jungle_chest_tour",
  "model": {
    "budget_s": 615,
    "max_chests": 8,
    "depth_max": 40,
    "order": "value_per_s",
    "stop": {
      "guard": [
        {"op": ">", "lhs": "time_left", "rhs": 60},
        {"op": "not", "x": {"op": "crosses_evil"}},
        {"op": ">", "lhs": "value_per_s", "rhs": 0.02}
      ],
      "cap": {"op": "clamp", "x": {"op": "min", "a": 2.0, "b": "est"}, "lo": 6, "hi": 150},
      "let_go": {"op": "max", "a": 60, "b": {"op": "mul", "a": 2.0, "b": "price"}},
      "plan": {"op": "min", "a": 1.5, "b": {"op": "add", "a": "plan_est", "b": 10}}
    },
    "styles": {"8": 0.6, "10": 0.6, "0": 1.6},
    "pots": {"radius": 10},
    "sell": ["junk"],
    "keep": ["Dynamite", "WoodenArrow", "Bottle"]
  }
}
```

含义：在已知地图上按“每秒金币”排序候选箱；直线穿过腐化/猩红或收益 <0.02 金/秒的箱子跳过；剩余时间不足 60 s 结束；每站预算取 `min(2×旅行估计, 150 s)` 且夹紧到 [6,150] s；计划超过 `max(60 s, 2×箱子标价)` 就放弃；丛林样式 8/10 的距离权重 0.6、木箱（样式 0）1.6（样式取自 `WrShopping.cs:413-416` 的实测金价）；路过 10 格内的罐子顺手敲；最多 8 箱、总预算 615 s；最后只卖 junk，保留炸药/箭/瓶子。`resolve` 会补 `order=nearest`、空的 guards/sell 等默认值后哈希。

## 5. FROZEN 与 EVOLVABLE

- **冻结（不可进化）**：`mod/BossPilot` 全树 **55,052 行**；技能相关层 `Explore/*` + 两个 Campaign 文件 **13,964 行**，其中 Navigator **1,596**、Planner **608**、Guard **794**、Combat **1,056**、ChestTour **147**、WrShopping **1,241**（均 `wc -l`）。安全反射、A*、MPC、开箱交互、KernelFork 全冻结：`Navigator.cs:474-660, 737-814`；`Planner.cs:296`；`KernelFork.cs:15-22, 160-254`。
- **可进化**：一个 JSON spec，**约 40 个数**，硬上限 120；外加地图数据（箱坐标列表）。解释器是新增的冻结代码（估 300–500 行，未实现）。
- 94 步路线本身已是类型化 JSON（34 种 type，`scripts/campaign_wr.json`），但它是 route 层的 spec，不与本技能 genome 混用。

## 6. 变异产生式（10 条，一条一个字段/节点）

| id | 一次编辑 | 可采纳检查 | 编辑族 |
| --- | --- | --- | --- |
| m1 budget_scale | budget_s ±10% | 300..1200，且 > τ | 数值 |
| m2 depth_cap | depth_max ±5 | 0..80；脚本首站不得更深 | 数值 |
| m3 cap_slope | a ±0.25 | 1.5..4，`lo≤hi` | 数值 |
| m4 letgo_price | b ±0.2 | 1..3，cap ≥ lo | 数值 |
| m5 guard_time | τ ±15 | 0..300，τ < budget_s | 数值 |
| m6 order_rule | nearest ↔ value_per_s | 枚举值合法 | 枚举 |
| m7 guard_edit | 加/删一个 Guard 节点 | ≤6 节点；闭项；不重复；删空则 True | 结构 |
| m8 stop_swap | 交换相邻两站 | 唯一；leg 重算；canonical key 变化 | 排列 |
| m9 style_weight | 一个样式权重 ±0.1 | 0.4..2.0；样式存在于地图 | 数值 |
| m10 sell_toggle | 增/删一个 Pool | 与 keep 不相交 | 集合 |

每个提案批次：先 `resolve`（失败丢），按 `model_key` 去重并排除父代，再按族轮转取 8 条（`gens/operator_cfg.py:149-168` 的做法）。五个族覆盖数值/枚举/结构/排列/集合，避免只做参数微调。

## 7. 规范身份与证据等级

- **规范化**：补默认、保留停止顺序（顺序是语义；operator 明确拒绝排序，`operator-cfg/v1/grammar.py:192-193`），再 `sha256` 排序 JSON；键为 `jungle-tour-cfg-v1:<hash>`，模型键不含种子/任务（`policy-cfg/v1/grammar.py:154-159`）。
- **L1 可执行**：`resolve/check/build` + 一个种子局能启动并产出一行；失败带 path 关闭（`cfg_protocol/__init__.py:100-108`）。
- **L2 基线对齐**：同 5 seeds × 20 starts 复现 tour3 的 4.50/5.25/7.55 箱与 1.28/1.72/2.67 金/分（`memory_snapshot.md:271`）；这是 `test_policy_cfg.py:87-106` 的跑图版。
- **L3 种子回放**：canonical key + seed ⇒ 决策日志逐位一致；一条编辑可回放；用 KernelFork `Take/Restore`（`KernelFork.cs:15-22, 160-254`）和 GoalEnv 的 `leaks/preview_misses/replay_part` 护栏（`GoalEnv.cs:34-40`）。
- L4 不宣称：整局 4730 s vs 目标 947 s 是另一层评估（`growable-code.md:11`）。

## 8. 与学习栈的连接

分工固定：**短名单网络在局内分配预演**（64 候选挑 8 条，同预算 +7.6±4.7 s，`growable-code.md:15`；`goal_loop.py:40-42, 58-60` 的 `c<P>k<K>` 臂）；**进化在局间改 spec**。两者不混：net 权重不进 `model_key`，spec 不进 net 训练，各自 RNG；共享冻结引擎与同图配对 Δ（`growable-code.md:40-44`）。三个层次要分清：GoalEnv 的 proposer（局内候选，`GoalEnv.cs:950-1027`）≠ 本文的 grammar production（局间变异）≠ shortlist net（局内选择）。

## 9. 未验证

- tour3 原始 rows 是否仍在 `.runs/tour3_*`；本文只引文档数字。
- 536 s 的统计口径（按文档原话引用，未重算）。
- 每个种子实际可开箱数未统计；`j_chests` 的 `max_seconds=300` 见 `scripts/campaign_wr.json`。
- `CampaignSpec.cs` 的完整字段 schema 未读，只检查了 94 步 JSON 的形状。
- 行号是 2026-12-03 worktree 快照，合并/重排后可能漂移。
