# 内核导出数据

由 `scripts/dump_game_data.py` 生成：一台无头服务器运行 `{"kind": "dump"}` 任务（`mod/BossPilot/Common/Headless/GameData.cs`），每行一个 JSON 对象。名称是英文（服务器语言），用 `id` / `key` 关联。

| 文件 | 行数 | 每行 |
|---|---|---|
| `items.jsonl` | 5455 | `id, key, name, damage, damage_type, crit, knockback, use_time, use_animation, auto_reuse, channel, mana, shoot, shoot_speed, use_ammo, ammo, defense, accessory, head/body/legs, wings, wing_fly_time, wing_run_speed, wing_run_accel, mount, pick/axe/hammer, heal_life, heal_mana, buff, buff_time, consumable, max_stack, create_tile, value, rare, boss_bag, tooltip[]` |
| `recipes.jsonl` | 2940 | `result, result_name, stack, ingredients[{id,name,stack}], groups[]（如 Any Wood）, stations[{id,name}], conditions[]` |
| `npcs.jsonl` | 687 | `id, key, name, boss, town, friendly, ai_style, width, height, npc_slots, no_gravity, no_tile_collide, value, stats{classic,expert,master: {life,damage,defense,knockback_resist}}` |
| `drops.jsonl` | 427 | `source（npc / item）, id, name, drops[{item,name,min,max,rate,conditions[]}]`；`source = item` 是宝藏袋、箱子类物品 |
| `shops.jsonl` | 24 | `npc, npc_name, shop, entries[{item,name,price（铜币）,conditions[]}]` |
| `mounts.jsonl` | 54 | `id, key, minecart, run_speed, dash_speed, acceleration, jump_speed, jump_height, flight_time, uses_hover, swim_speed, fall_damage, block_extra_jumps, constant_jump, buff, upgrade_run_speed, upgrade_dash_speed`（像素/帧；物品的 `mount` 字段对应这里的 `id`） |

要点：

- `stats` 是单人模式下 `SetDefaults` 在三种难度里的结果，多人加成没算。
- 掉落概率是内核 `ReportDroprates` 给出的。条件里的 "This is an Expert Mode drop rate" 这类文字表示只在专家/大师生效。
- 价格单位是铜币（100 铜 = 1 银，100 银 = 1 金）。

查询示例：

```bash
# 某个物品的所有配方
python3 -c "import json;[print(r) for r in map(json.loads,open('docs/kb/data/recipes.jsonl')) if r['result_name']=='Minecart']"
# 哪些 NPC 卖某个物品
python3 -c "import json;[print(s['npc_name'],e) for s in map(json.loads,open('docs/kb/data/shops.jsonl')) for e in s['entries'] if e['name']=='Jousting Lance']"
```
