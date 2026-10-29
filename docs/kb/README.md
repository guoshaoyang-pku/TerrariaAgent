# 速通知识库

这是 Terraria 速通 Agent 要用到的游戏知识：上层规划（路线、配装、资源）查它，下层脚本（打 Boss、跑图、合成）按它实现。内核版本 tModLoader v2026.08.3.0（Terraria 1.4.4.9），与 `third_party/kernel/` 一致。

## 目录

| 文件 | 内容 |
|---|---|
| [routes.md](routes.md) | 参考速通（经典 / 大师，只打到月总 / 全 Boss），各阶段流程，经典与大师的差别 |
| [progression.md](progression.md) | 通往月亮领主的必经门槛、各阶段关键物品和获取方式 |
| [techniques.md](techniques.md) | 速通技巧：矿车、矿车骑枪、护士回血、冲刺、地狱井、用床传送、睡觉跳时间、炸药 |
| [bosses.md](bosses.md) | 逐个 Boss：召唤条件、经典与专家/大师的 AI 差别、场地，以及没有好平台时怎么打 |
| [equipment_aware.md](equipment_aware.md) | 让打 Boss 的脚本按身上实际装备行动的设计 |
| [generated/](generated/) | 由数据自动生成的表：Boss 三难度数值、召唤物、宝藏袋、镐力、NPC 商店 |
| [data/](data/) | 从内核导出的原始数据（JSON lines）：物品、配方、NPC、掉落、商店 |

## 可信度标记

正文里每条事实都标了来源：

- **[内核]** 读过 `third_party/kernel` 的源码，或者来自 `data/` 的导出。这一类最可信。
- **[数据]** `data/` 或 `generated/` 里的数值。
- **[wiki]** terraria.wiki.gg。wiki 写的是 1.4.5.x，和 1.4.4.9 可能有出入，用之前要核对内核。
- **[视频]** 速通视频的描述、分段或弹幕。
- **[推断]** 由上面几类推出来、还没验证的结论。

## 更新

```bash
python3 scripts/dump_game_data.py   # 起一台无头服务器导出 data/*.jsonl（约 1 分钟）
python3 scripts/kb_tables.py        # 由 data/ 重新生成 generated/*.md
```
