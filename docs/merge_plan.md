# 合并记录与准备

## 已合并（2026-10-30）

- `work/master-mode` 已合进 main：合并提交 `5434f26`（`--no-ff`），合并后的代码树和 `work/master-mode` 的 a531bf8 完全一样，没有冲突。`work/master-mode` 已快进到 `5434f26`，以后接着在它上面开发。
- main 工作区里 Verdent 那三个未提交的文件（`AutoPilot.cs`、`LoadoutGiver.cs`、`TrialRunner.cs`）保留着，改动一行没变。合并改到了 `TrialRunner.cs`，所以先把它恢复成提交版本，合并后再三方合回 Verdent 的改动（无冲突）。合并前的备份在 `refs/backup/verdent-wip-20261030`（没用 stash）。main + 这些未提交改动编译通过，冒烟测试 8 个场景（史王、克眼、骷髅王、血肉墙天桥、毁灭者、双子、世纪之花、光女）各 1 次，8/8 赢，5 次无伤。
- 没有推送。
- 通关模式会话（`claude/campaign-eoc`）接着把 main 合进它的分支，自己解冲突。下面"第三次试合并"列的 8 个文件就是要解的。
- 其余分支（月球事件修复、录像、跑图战斗层、知识库、调参）还没合。

## 合并准备（试合并）

几条分支都还没合进 main。为了让合并时心里有数，在本地临时分支 `scratch/integration` 上从 main 开始依次试合并，记录冲突和合并后的回归结果。没有推送，也没有改动任何一条真实分支。

## 分支

| 分支 | 比 main 多 | 内容 | 试合并 |
|---|---|---|---|
| `work/master-mode` | 50 个提交 | 大师模式方案、冲刺、矿车、骑枪、打法层、专家 AI 模型、随机配装、共用弹道、路由、护士、瓶子二段跳、邪恶子弹、风暴弓；毁灭者打身体 / 箭雨选点、双子按 AI 预测、战术叠加、配装清空弹药栏 | 干净 |
| `fix/lunar-event-leak` | 1 | 每次尝试之间清掉月球事件、片尾字幕和困难模式转换 | 干净 |
| `work/record-video` | 6 | GUI 客户端录像 | 干净 |
| `claude/epic-cray-07ddae` | 3 | 跑图战斗层（开着自然刷怪） | 干净 |
| `claude/campaign-eoc` | 24（到 d9c0608；试合并用的是 51fad9c） | 通关模式：新角色 → 克眼 → 世吞 → 血肉墙，城镇房屋和商店，困难模式路线 | 两处小冲突：`HeadlessSim.cs`（两边都加了屏蔽错误弹窗，保留战斗层那份的 `SuppressErrorDialogs()`，加上作弊审计的安装）；`EaterOfWorlds.cs` 天桥代价（两边都改了同一行，合起来：下桥 1e5，没有摔落保护时 1e9，跑出桥两端 3000） |
| `claude/beautiful-pike-34aa31` | 6 | 弱场景调参：猪龙鱼桥到世界边缘，玩家模型加水和世界边界，血肉墙按实时属性重算路线 | **冲突大**，见下 |
| `work/speedrun-kb` | 12 | 只有 `docs/kb/`，和其他分支不重叠 | 未试，应当干净 |

## 第三次试合并（`git merge-tree`，不建工作区）

`work/master-mode`（8642669 之后）和 `claude/campaign-eoc`（20cf139）现在有 8 个文件冲突：

- `Bosses/BeeSkelWof/Pilot.cs`、`Bosses/Destroyer.cs`、`Bosses/EaterOfWorlds.cs`、`Bosses/WallOfFlesh.cs`
- `Bosses/Mechs/MechPlan.cs`、`Bosses/Mechs/Planner.cs`
- `Common/BossPlan.cs`、`Common/ScenarioConfig.cs`

通关模式为了打毁灭者、血肉墙，改了和这边一样的战斗代码（毁灭者瞄准、天桥、探测器优先级、激光躲避）。冲突会随两边继续开发变多。

建议的顺序：先把 `work/master-mode` 合进 main，再让通关会话把 main 合进它的分支，自己解冲突，因为它最清楚自己的改动。毁灭者两边的做法要合成一份：这边按身体选点 / 沿身体直射，那边按真实箭速和天桥。

## 调参分支的冲突

调参分支和 `work/master-mode` 改了同几处的玩家模型，而且方向不同：

- `JungleTempleOcean/Pilot.cs`：
  - 调参分支给 `PilotSim` 加了自己的冲刺（只模型 1 号冲刺）和水、世界边界模型，用 `Planner.Ocean` 开关。
  - 本分支把冲刺换成了共用的 `Common/Movement/Dash`（三种冲刺），删掉了 `Gunnery`，改用共用弹道。
- `BeeSkelWof/Pilot.cs`：调参分支给规划器加了"参考候选"（`nRef`）；本分支加了冲刺候选和矿车。
- `WallOfFlesh.cs`：调参分支按实时属性重算自然地狱的步行路线；本分支的自然地狱已经改成骑矿车，经典和大师都是。

这几处要逐个按设计合：
- 水和世界边界模型可以搬进共用的玩家模型，冲刺用共用模块。
- 血肉墙自然地狱用矿车，步行路线的重算就用不到了。

建议由调参会话在 `work/master-mode` 之上重做它的猪龙鱼改动，比在合并时硬解冲突稳。

## 合并后的结果（不含调参分支）

`scratch/integration` = main + master-mode + 月球事件修复 + 录像 + 跑图战斗层 + 通关模式（db16124）：

- 编译通过；冒烟测试史王、拴绳空洞世纪之花都赢。
- 经典全量回归，每场景 2 次：92/94，54 次无伤。`work/master-mode` 自己最近一轮是 89/94；多出来的是血肉墙自然地狱改骑矿车和世吞的波动。
- 通关模式（新角色 → 克眼，默认路线）：见下表。

| 构建 | 第 1 次 | 第 2 次 | 第 3 次 |
|---|---|---|---|
| 只有 `claude/campaign-eoc`（db16124） | 通关，死 23 次 | 超过游戏时间上限 | 回程超时 |
| 试合并（含本分支） | 祭坛段重开超过 30 次 | 通关，死 6 次 | 超过游戏时间上限 |

- 两边都是 1/3。失败都在去祭坛的沙漠地下（蚁狮）和超时，和本分支无关；这条默认路线在 db16124 上本来就不稳。通关模式的会话已经在做地狱段。
- 作弊审计在试合并上也是 0：125 个方法、175 个调用点。本分支新加的代码（随机配装、打法层、弹道）在通关模式里不会被调用到。

## 建议的合并顺序

1. `fix/lunar-event-leak`、`work/record-video`、`claude/epic-cray-07ddae`、`work/speedrun-kb`：都和别的分支不冲突，可以先合。
2. `work/master-mode`：合进 main 是干净的。
3. `claude/campaign-eoc`：只有 `HeadlessSim.cs` 那一处小冲突，按上面的方式解决。
4. `claude/beautiful-pike-34aa31`：建议在 `work/master-mode` 之上重做。

`scratch/integration` 留着，可以直接看合并结果。合并要你点头才做。

## 第二次试合并（2026-10-30 晚）

`scratch/integration` 再合上 `work/master-mode` 5368c4a（含当天的护士推广、瓶子二段跳、邪恶子弹、风暴弓等）和 `claude/campaign-eoc` 51fad9c：
- 只多了 `EaterOfWorlds.cs` 一处冲突，解法见上表。
- 经典全量回归，每场景 2 次：**94/94**，46 次无伤（第一次试合并是 92/94）。
- 通关模式之后又有新提交（到 d9c0608），真正合并时用最新的。

