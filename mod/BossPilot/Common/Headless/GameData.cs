using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Terraria;
using Terraria.GameContent.ItemDropRules;
using Terraria.ID;
using Terraria.ModLoader;

namespace BossPilot.Common.Headless;

/// <summary>
/// Dumps the kernel's own game data for the speedrun knowledge base (docs/kb/data): items, recipes,
/// NPC stats per game mode, NPC and treasure-bag drops, and NPC shops, one JSON object per line.
/// Run as a job with "kind": "dump" (scripts/dump_game_data.py); values are what this build
/// computes, not wiki transcriptions.
/// </summary>
public static class GameData
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    public static void Dump(string dir)
    {
        Directory.CreateDirectory(dir);
        Write(dir, "items.jsonl", Items());
        Write(dir, "recipes.jsonl", Recipes());
        Write(dir, "npcs.jsonl", Npcs());
        Write(dir, "drops.jsonl", Drops());
        Write(dir, "shops.jsonl", Shops());
        Write(dir, "mounts.jsonl", Mounts());
    }

    private static void Write(string dir, string name, IEnumerable<object> rows)
    {
        using var w = new StreamWriter(Path.Combine(dir, name));
        int n = 0, failed = 0;
        foreach (object row in Safe(rows, () => failed++))
        {
            w.WriteLine(JsonSerializer.Serialize(row, Json));
            n++;
        }
        Console.WriteLine($"[BossPilot] dump {name}: {n} rows, {failed} failed");
    }

    // One bad entry (a sample that throws in SetDefaults) must not end the file.
    private static IEnumerable<object> Safe(IEnumerable<object> rows, Action onFail)
    {
        using IEnumerator<object> e = rows.GetEnumerator();
        while (true)
        {
            object cur;
            try
            {
                if (!e.MoveNext()) yield break;
                cur = e.Current;
            }
            catch (Exception) { onFail(); continue; }
            yield return cur;
        }
    }

    private static string ItemName(int type) => type > 0 && type < ItemID.Count ? Lang.GetItemNameValue(type) : $"#{type}";
    private static string NpcName(int type) => Lang.GetNPCNameValue(type);
    private static string TileName(int type) => TileID.Search.TryGetName(type, out string n) ? n : $"#{type}";

    private static IEnumerable<object> Items()
    {
        for (int t = 1; t < ItemID.Count; t++)
        {
            Item i = ContentSamples.ItemsByType[t];
            var tip = Lang.GetTooltip(t);
            var lines = new List<string>();
            for (int k = 0; k < tip.Lines; k++) lines.Add(tip.GetLine(k));
            yield return new
            {
                id = t, key = ItemID.Search.GetName(t), name = ItemName(t),
                damage = i.damage, damage_type = i.DamageType?.Name, crit = i.crit, knockback = i.knockBack,
                use_time = i.useTime, use_animation = i.useAnimation, auto_reuse = i.autoReuse, channel = i.channel,
                mana = i.mana, shoot = i.shoot, shoot_speed = i.shootSpeed, use_ammo = i.useAmmo, ammo = i.ammo,
                defense = i.defense, accessory = i.accessory, vanity = i.vanity,
                head = i.headSlot, body = i.bodySlot, legs = i.legSlot, wings = i.wingSlot, mount = i.mountType,
                pick = i.pick, axe = i.axe, hammer = i.hammer, tile_boost = i.tileBoost,
                heal_life = i.healLife, heal_mana = i.healMana, buff = i.buffType, buff_time = i.buffTime,
                consumable = i.consumable, max_stack = i.maxStack, create_tile = i.createTile, create_tile_name = i.createTile >= 0 ? TileName(i.createTile) : null,
                wing_fly_time = i.wingSlot > 0 ? ArmorIDs.Wing.Sets.Stats[i.wingSlot].FlyTime : 0,
                wing_run_speed = i.wingSlot > 0 ? ArmorIDs.Wing.Sets.Stats[i.wingSlot].AccRunSpeedOverride : 0f,
                wing_run_accel = i.wingSlot > 0 ? ArmorIDs.Wing.Sets.Stats[i.wingSlot].AccRunAccelerationMult : 0f,
                value = i.value, rare = i.rare, boss_bag = ItemID.Sets.BossBag[t], tooltip = lines,
            };
        }
    }

    private static IEnumerable<object> Recipes()
    {
        for (int r = 0; r < Recipe.numRecipes; r++)
        {
            Recipe rc = Main.recipe[r];
            if (rc?.createItem == null || rc.createItem.type <= 0) continue;
            yield return new
            {
                result = rc.createItem.type, result_name = ItemName(rc.createItem.type), stack = rc.createItem.stack,
                ingredients = rc.requiredItem.Where(i => i.type > 0).Select(i => new { id = i.type, name = ItemName(i.type), stack = i.stack }).ToList(),
                groups = rc.acceptedGroups.Select(g => RecipeGroup.recipeGroups.TryGetValue(g, out RecipeGroup grp) ? grp.GetText() : $"#{g}").ToList(),
                stations = rc.requiredTile.Where(t => t >= 0).Select(t => new { id = t, name = TileName(t) }).ToList(),
                conditions = rc.Conditions.Select(c => c.Description.Value).ToList(),
            };
        }
    }

    /// <summary>Stats as SetDefaults scales them in each game mode (single player).</summary>
    private static IEnumerable<object> Npcs()
    {
        int mode = Main.GameMode;
        try
        {
            for (int t = 1; t < NPCID.Count; t++)
            {
                var per = new Dictionary<string, object>();
                foreach ((string label, int gm) in new[] { ("classic", GameModeID.Normal), ("expert", GameModeID.Expert), ("master", GameModeID.Master) })
                {
                    Main.GameMode = gm;
                    var n = new NPC();
                    n.SetDefaults(t);
                    per[label] = new { life = n.lifeMax, damage = n.damage, defense = n.defense, knockback_resist = n.knockBackResist };
                }
                var s = ContentSamples.NpcsByNetId[t];
                yield return new
                {
                    id = t, key = NPCID.Search.GetName(t), name = NpcName(t), boss = s.boss, town = s.townNPC, friendly = s.friendly,
                    ai_style = s.aiStyle, width = s.width, height = s.height, npc_slots = s.npcSlots, no_gravity = s.noGravity,
                    no_tile_collide = s.noTileCollide, value = s.value, stats = per,
                };
            }
        }
        finally { Main.GameMode = mode; }
    }

    private static object Rates(int itemOrNpc, List<IItemDropRule> rules)
    {
        var list = new List<DropRateInfo>();
        var feed = new DropRateInfoChainFeed(1f);
        foreach (IItemDropRule rule in rules) rule.ReportDroprates(list, feed);
        return list.Select(d => new
        {
            item = d.itemId, name = ItemName(d.itemId), min = d.stackMin, max = d.stackMax, rate = Math.Round(d.dropRate, 5),
            conditions = d.conditions?.Select(c => c is IProvideItemConditionDescription p ? p.GetConditionDescription() ?? c.GetType().Name : c.GetType().Name).ToList(),
        }).ToList();
    }

    private static IEnumerable<object> Drops()
    {
        for (int t = 1; t < NPCID.Count; t++)
        {
            List<IItemDropRule> rules = Main.ItemDropsDB.GetRulesForNPCID(t, includeGlobalDrops: false);
            if (rules.Count == 0) continue;
            yield return new { source = "npc", id = t, name = NpcName(t), drops = Rates(t, rules) };
        }
        for (int t = 1; t < ItemID.Count; t++)
        {
            List<IItemDropRule> rules = Main.ItemDropsDB.GetRulesForItemID(t);
            if (rules.Count == 0) continue;
            yield return new { source = "item", id = t, name = ItemName(t), drops = Rates(t, rules) };
        }
    }

    /// <summary>Mount physics (Mount.mounts): what a minecart or mount gives the pilot.</summary>
    private static IEnumerable<object> Mounts()
    {
        for (int m = 0; m < Mount.mounts.Length; m++)
        {
            Mount.MountData d = Mount.mounts[m];
            if (d == null) continue;
            yield return new
            {
                id = m, key = MountID.Search.TryGetName(m, out string k) ? k : null, minecart = d.Minecart,
                run_speed = d.runSpeed, dash_speed = d.dashSpeed, acceleration = d.acceleration, jump_speed = d.jumpSpeed,
                jump_height = d.jumpHeight, flight_time = d.flightTimeMax, uses_hover = d.usesHover, swim_speed = d.swimSpeed,
                fall_damage = d.fallDamage, block_extra_jumps = d.blockExtraJumps, constant_jump = d.constantJump, buff = d.buff,
                upgrade_run_speed = d.Minecart ? d.MinecartUpgradeRunSpeed : 0f, upgrade_dash_speed = d.Minecart ? d.MinecartUpgradeDashSpeed : 0f,
            };
        }
    }

    private static IEnumerable<object> Shops()
    {
        foreach (NPCShop shop in NPCShopDatabase.AllShops.OfType<NPCShop>())
            yield return new
            {
                npc = shop.NpcType, npc_name = NpcName(shop.NpcType), shop = shop.Name,
                entries = shop.Entries.Select(e => new
                {
                    item = e.Item.type, name = ItemName(e.Item.type), price = e.Item.shopCustomPrice ?? e.Item.value,
                    conditions = e.Conditions.Select(c => c.Description.Value).ToList(),
                }).ToList(),
            };
    }
}
