# 学习栈最后一轮评估（l2e）冻结表

9 个臂、8 个世界（种子 41–48）、每臂 192 个起点。`value` 是收集目标的标价之和（秒），不是金币。
一句话：短名单 `c64k7@D40+spd` 比 N=8 老师多收 **+7.60 [ +2.71, +12.60] 秒**，仍落后 N=64 老师 7.60 秒、落后 N=16 老师 2.81 秒。

## 复现

在 worktree 根目录（`.../.claude/worktrees/shaft-rl`）执行：

```sh
python3 -I scripts/goal_evals/eval_table.py --ssh pro5kvrdma3
```

数据源：`pro5kvrdma3:/data/terraria_agent/lanes/shaftrl/repo/.runs/goal/l2e_1/rows.jsonl` 和 `l2e_2/rows.jsonl`（各 864 行）。
也可以先把两个 `rows.jsonl` 拉到本地，再传入路径：`python3 scripts/goal_evals/eval_table.py .runs/goal/l2e_1/rows.jsonl .runs/goal/l2e_2/rows.jsonl`。
脚本只用标准库；固定 RNG 种子，重跑输出一致。

臂名速记：`c64k7` 是保留 0 号候选的短名单——反射网给 64 个未预演候选排序，0 号候选与它的前 7 名一起预演，再由 no-tail 老师从中挑选（P=64，K=7）。`@A40` / `@D40` 指所用的反射网 `r_A40.pt` / `r_D40.pt`；`b` 是 blind labels（预演不把基础策略的 chunks 写进候选）。

## 输出（逐字）

```text
source: pro5kvrdma3:/data/terraria_agent/lanes/shaftrl/repo/.runs/goal/l2e_1/rows.jsonl + l2e_2/rows.jsonl
episodes: 1728, arms: 9, worlds: 8 (41, 42, 43, 44, 45, 46, 47, 48)

arm                   n  mean_value_s  deaths
base+sdx2           192         19.79      87
t16nt+spd           192         88.12      10
r64@A40+spd         192         19.48      83
r64@D40+spd         192         14.17      92
t8nt+spd            192         77.71      23
c64k7@A40+spd       192         77.08      30
c64k7@A40+spdb      192         76.98      23
c64k7@D40+spd       192         85.31      27
t64nt+spd           192         92.92       8

paired difference vs base+sdx2 (positive = the arm collects more value)
arm                n_pairs worlds  mean_d_s               90% CI
t16nt+spd              192      8    +68.33   [ +57.08,  +78.75]
r64@A40+spd            192      8     -0.31   [  -1.67,   +1.04]
r64@D40+spd            192      8     -5.62   [ -10.21,   -1.46]
t8nt+spd               192      8    +57.92   [ +48.23,  +68.02]
c64k7@A40+spd          192      8    +57.29   [ +47.92,  +66.98]
c64k7@A40+spdb         192      8    +57.19   [ +46.67,  +66.67]
c64k7@D40+spd          192      8    +65.52   [ +54.06,  +75.83]
t64nt+spd              192      8    +73.12   [ +60.21,  +85.73]

paired difference vs t8nt+spd (positive = the arm collects more value)
arm                n_pairs worlds  mean_d_s               90% CI
base+sdx2              192      8    -57.92   [ -68.02,  -48.23]
t16nt+spd              192      8    +10.42   [  +7.40,  +13.44]
r64@A40+spd            192      8    -58.23   [ -67.40,  -49.17]
r64@D40+spd            192      8    -63.54   [ -74.38,  -53.54]
c64k7@A40+spd          192      8     -0.62   [  -4.27,   +2.81]
c64k7@A40+spdb         192      8     -0.73   [  -5.62,   +4.48]
c64k7@D40+spd          192      8     +7.60   [  +2.71,  +12.60]
t64nt+spd              192      8    +15.21   [ +10.42,  +20.21]

paired difference vs t16nt+spd (positive = the arm collects more value)
arm                n_pairs worlds  mean_d_s               90% CI
base+sdx2              192      8    -68.33   [ -78.75,  -57.08]
r64@A40+spd            192      8    -68.65   [ -78.33,  -58.13]
r64@D40+spd            192      8    -73.96   [ -84.58,  -63.54]
t8nt+spd               192      8    -10.42   [ -13.44,   -7.40]
c64k7@A40+spd          192      8    -11.04   [ -15.83,   -6.98]
c64k7@A40+spdb         192      8    -11.15   [ -14.58,   -7.81]
c64k7@D40+spd          192      8     -2.81   [  -5.31,   -0.00]
t64nt+spd              192      8     +4.79   [  +2.08,   +7.81]

paired difference vs t64nt+spd (positive = the arm collects more value)
arm                n_pairs worlds  mean_d_s               90% CI
base+sdx2              192      8    -73.12   [ -85.73,  -60.21]
t16nt+spd              192      8     -4.79   [  -7.81,   -2.08]
r64@A40+spd            192      8    -73.44   [ -85.31,  -61.04]
r64@D40+spd            192      8    -78.75   [ -91.56,  -65.83]
t8nt+spd               192      8    -15.21   [ -20.21,  -10.42]
c64k7@A40+spd          192      8    -15.83   [ -23.23,   -9.79]
c64k7@A40+spdb         192      8    -15.94   [ -20.94,  -11.15]
c64k7@D40+spd          192      8     -7.60   [ -11.56,   -3.65]

check: pooled mean and the average of per-world means agree within 1.42e-14 s on every pair
```

## 注意

- **（a）不是干净测试集。** 种子 41–48 是**验证世界**，已经用于 gating（选网络、定参数），因此这些差值和区间不是留出测试的结论；干净测试集是 49–64，本表没有碰。rows 里的 `split` 字段写成 `"train"` 只是驱动器的默认标签，与实际用途无关。
- **（b）每臂 192 个起点**：8 个世界 × 24 个起点。`l2e_1` 覆盖 41–44，`l2e_2` 覆盖 45–48；两个文件合并后按 `(state, start_seed)` 与臂配对。
- **（c）`value` 是收集目标的标价之和（单位秒），不是金币。** 死亡的对局也保留死前已收集的部分。
- **（d）n 无不一致。** 本表所有臂都是 n=192，配对 n_pairs=192；脚本会把 n 与 `base+sdx2` 不同的臂标成 `<-- n differs`，这次没有触发。

## 二法核对

取 `c64k7@A40+spd − t8nt+spd`：直接对所有配对求池化均值 = **−0.625 秒**。第二法先按世界求平均（41: −9.1667，42: 0，43: −10.8333，44: +0.8333，45: 0，46: +7.5，47: −0.8333，48: +7.5），再对 8 个世界等权平均 = **−0.625 秒**。两者一致（差 0）；表中显示为 −0.62。脚本对全部配对自动做同一核对，最大差 1.42e-14 秒。

区间方法：对 8 个世界有放回重采样 10,000 次（每次等权），取 5%/95% 分位；随机种子固定为 20261203。
