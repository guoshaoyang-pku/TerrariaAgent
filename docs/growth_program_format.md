# 可生长代码：程序格式与变异算子（G1）

代码：`learn/grow/program.py`（格式、校验、编码）、`learn/grow/mutate.py`（三个算子）、`learn/grow/test_grow.py`。
测试：`cd <worktree> && python3 -m unittest discover -s learn/grow -v`（28 项，全过）。

## 程序格式 `terra-grow/1`

程序 = `format` + `name` + `params`（带类型的洞）+ `body`（块）。块有四种：

- `seq`：`{"op":"seq","items":[...]}`
- `if`：`{"op":"if","cond":<条件>,"then":<块>,"else":<块，可省>}`
- `loop_until`：`{"op":"loop_until","cond":<条件>,"body":<块>,"max_iters":<int 或洞>}`（先查条件，为真则不再迭代；`max_iters` 必须有界）
- 叶：`{"op":"prim","move":"left|none|right","jump":"none|tap|hold|down","use":<用途>}`，或 `{"op":"base"}`（此后交给基础策略，线上是 `Move=255 → -1`）

`use` 种类：

- `{"kind":"none"}`
- `{"kind":"dig","target":{"dir":0..7}}` 或 `{"cell":{"dx":..,"dy":..}}`（必须是八个 `CostToGo.Moves` 之一）、`{"tag_tile":true}`、`{"stick":true}`
- `{"kind":"place","mode":"pillar|bridge|wall","dir":"left|none|right"}`（`dir` 只对 bridge 有意义）
- `{"kind":"strike","hand":"melee|shot|thrown","entity":{"nearest_hostile":true}}`
- 任何 `use` 可带 `slot`（帮助人读；见"未验证"）

条件只用通用上下文谓词，不含敌名/图格 id：`grounded`、`vel`/`vel_sign`（x/y 速度）、`life`（below/above，可 `of_max`）、`tag`（`dx`/`dy`/`price`/`ctg`）、`has_item`（`property` = dig/place/damage/heal，可限 `hand`）、`time_left`；另有 `and`/`or`/`not`。

洞：`{"$param":"名字"}`，在 `params` 里声明类型 `int`（带 min/max）、`cell_offset`（`{dx,dy}`）、`slot`。常量与洞都先校验类型；编码时用 `bindings` 填洞。

示例（一个桥 + 一个按 `dy` 特化的挖/等）：

```json
{"format":"terra-grow/1","name":"bridge_then_climb",
 "params":[{"name":"dx","type":"int","min":-2,"max":2},
           {"name":"slot","type":"slot"}],
 "body":{"op":"seq","items":[
   {"op":"prim","move":"right","jump":"none",
    "use":{"kind":"place","mode":"bridge","dir":"right","slot":{"$param":"slot"}}},
   {"op":"if","cond":{"pred":"tag","field":"dy","cmp":"lt","value":0},
    "then":{"op":"prim","move":"none","jump":"hold",
            "use":{"kind":"dig","target":{"cell":{"dx":{"$param":"dx"},"dy":-1}}}},
    "else":{"op":"prim","move":"none","jump":"none","use":{"kind":"none"}}}]}}
```

## 三个算子（纯函数、不改输入、给定 seed 确定）

块路径：从 `body` 出发，整数是 `seq.items` 下标，`"then"`/`"else"` 进分支，`[]` 为整个 body。

- `splice(program, fragment, position, seed=0)`：把 `fragment`（一串 `prim`/`base`，或一个 `seq`）插进 `position=(块路径, 下标)` 指向的 `seq`。`seed` 保留给统一接口，本算子不吃随机。
- `specialize(program, guard, block_path)`：把该位置的块换成 `if guard then <原块>`（无 else）。
- `compose(a, b, mode, guard=None, seed=0)`：`mode="seq"` → `seq[a.body, b.body]`；`mode="cond"` → `if guard then a.body else b.body`。不给 `guard` 时按 `seed` 从内置通用守卫里取，保证纯且可复现。

## 已验证 / 未验证（编码器）

已从 `GoalEnv.cs` 对齐：一个原语 = 一个 chunk = K tick；`move` 0/1/2、`vert` 0/1/2/3、`use` 0..16（1–8 挖方向、9 目标块、10 粘身格、11 柱/12 桥/13 墙、14/15/16 挥/射/投）；`DIRS` 与 `CostToGo.Moves` 一致；`NUse=17`。线上候选的 chunk 是 `(move, vert, use)` 三个 float，未分配 = `(-1,-1,-1)`（C# 的 255）。

编码器 `encode()` 输出"一 chunk 一个 int"：`code = move + 3*vert + 12*use`（`-1` = base 哨兵）。这是**本地紧致编码，不是线上格式**，已用全空间往返测试与 `decode_chunk` 互验；TODO：若训练端真按整数接收，再把这个公式固化进协议。

未验证 / TODO：`use.slot` 在 GoalEnv 里由物品类型解析（`Pace.PickSlot/BlockSlot/...`），本格式只当元数据，不编码；cell 偏移超出八方向不能编码（明确报错，TODO 扩展）；`heal` 属性未在 hello 的 bag 字段里出现；`loop_until`/`if` 是新增控制流，GoalEnv 本身只吃摊平的 chunk，所以编码需要上下文 `ctx`。

## G2 / G3 怎么用

G2 用同一张图的同一 start：先跑父程序的 chunk 序列，再跑子程序，得到配对 `Δ = score(子) − score(父)`（score = −时间 + 收集价值，死亡/低于血量下限硬拒）。G3 把 `splice/specialize/compose` 当 proposer，从精英档案取父代、从成功轨迹取片段，种群按配对 Δ 的多图分位数选择；程序 id/parent id 带进 rows，便于回溯。

## 开放问题

1. 线上能否接受整数 chunk？若不能，`encode_triples()` 已给出同样的 `(move, vert, use)`。
2. `loop_until` 是否需要"至少执行一次"（do-until）语义。
3. cell 偏移与 `dir` 的对应是否要扩展到非单位移动（例如直接给世界坐标）。
4. `slot` 若要与 GoalEnv 的物品解析一致，需要把道具属性（dig/place/damage）并入参数系统。
