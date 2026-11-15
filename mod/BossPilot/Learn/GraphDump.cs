using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Terraria;
using Terraria.GameContent.Bestiary;
using Terraria.GameContent.ItemDropRules;
using Terraria.ID;
using Terraria.ModLoader;
using BossPilot.Campaign;
using BossPilot.Common.Headless;

namespace BossPilot.Learn;

/// <summary>
/// "dump_graph": the acquisition graph's edges as the running game holds them, for scripts/acq_graph.py. target "tables"
/// writes out/graph.json (items, tiles with the dropped item and the smallest pickaxe, recipes with stations, groups and
/// conditions, shops with conditions and prices, NPC and bag drop rates with conditions, NPCs with their Bestiary spawn
/// tags, shimmer transmutations); target "chests" writes out/chests.json (every chest of the loaded world: kind, depth
/// tier, wall behind it, contents); "all" (default) writes both. Names are the game's internal ones (ItemID.Search), as in
/// the route files. Reads only; the two tile probes write one air cell and put it back.
/// </summary>
internal sealed class GraphDumpTask(string what) : Step
{
    private readonly Dictionary<string, object> detail = [];
    private static string I(int type) => Bag.Name(type);
    private static string T(int tile) => CraftPlan.TileName(tile);
    private static string N(int netId) => netId < 0 ? "net" + netId + ":" + Lang.GetNPCNameValue(netId) : NPCID.Search.TryGetName(netId, out string n) ? n : netId.ToString();
    private static List<string> Conds(IEnumerable<Condition> c) => c?.Select(x => x.Description.Key.Replace("Conditions.", "")).ToList() ?? [];

    public override void Start(Player p)
    {
        try
        {
            if (what != "chests") Write("graph.json", Tables(p));
            if (what != "tables") Write("chests.json", Chests());
            Result = "success";
        }
        catch (Exception e)
        {
            detail["error"] = e.ToString();
            Result = "fail: " + e.Message;
        }
    }

    public override void Control(Player p) { }
    public override object Detail => detail;

    private void Write(string name, Dictionary<string, object> data)
    {
        string path = Path.Combine(HeadlessSim.OutDir, name);
        File.WriteAllText(path, JsonSerializer.Serialize(data));
        detail[name] = data.ToDictionary(kv => kv.Key, kv => kv.Value is System.Collections.ICollection c ? c.Count : 1);
    }

    private static Dictionary<string, object> World() => new()
    {
        ["seed"] = Main.ActiveWorldFileData.SeedText, ["w"] = Main.maxTilesX, ["h"] = Main.maxTilesY, ["surface"] = (int)Main.worldSurface,
        ["rock"] = (int)Main.rockLayer, ["underworld"] = Main.UnderworldLayer, ["game"] = Main.versionNumber, ["tml"] = BuildInfo.tMLVersion.ToString(),
    };

    private static List<object> Drops(IEnumerable<IItemDropRule> rules, string from)
    {
        var rates = new List<DropRateInfo>();
        foreach (IItemDropRule r in rules) r.ReportDroprates(rates, new DropRateInfoChainFeed(1f));
        return rates.Select(d => (object)new
        {
            from, item = I(d.itemId), min = d.stackMin, max = d.stackMax, chance = d.dropRate,
            conditions = d.conditions?.Select(c => c.GetConditionDescription() ?? c.GetType().Name).Where(s => s != "").ToList() ?? [],
        }).ToList();
    }

    private static Dictionary<string, object> Tables(Player p)
    {
        var items = new Dictionary<string, object>();
        foreach (Item it in ContentSamples.ItemsByType.Values.Where(it => it.type > 0 && it.type < ItemID.Count))
        {
            var d = new Dictionary<string, object> { ["id"] = it.type, ["name"] = Lang.GetItemNameValue(it.type), ["value"] = it.value, ["maxStack"] = it.maxStack };
            void Add(string k, int v, int none = 0) { if (v != none) d[k] = v; }
            Add("pick", it.pick); Add("axe", it.axe); Add("hammer", it.hammer); Add("damage", it.damage, -1); Add("defense", it.defense);
            Add("heal", it.healLife); Add("ammo", it.ammo); Add("useAmmo", it.useAmmo); Add("createWall", it.createWall, -1);
            if (it.createTile >= 0) { d["createTile"] = T(it.createTile); Add("placeStyle", it.placeStyle); }
            if (it.consumable) d["consumable"] = true;
            if (ItemID.Sets.ShimmerTransformToItem[it.type] > 0) d["shimmer_to"] = I(ItemID.Sets.ShimmerTransformToItem[it.type]);
            items[I(it.type)] = d;
        }

        // Tiles: the item a broken tile gives (WorldGen.KillTile_GetItemDrops, a switch in code) and the weakest real pickaxe
        // that damages it (Player.GetPickaxeDamage, also code), both asked on one air cell deep and off-center, where
        // the game's depth and dungeon gates are the strictest. What multi-cell objects give (a statue, a pot, a Life Crystal's
        // heart) comes from other code (WorldGen.Check*) and is not here.
        var drop = typeof(WorldGen).GetMethod("KillTile_GetItemDrops", BindingFlags.Static | BindingFlags.NonPublic);
        var pickDamage = typeof(Player).GetMethod("GetPickaxeDamage", BindingFlags.Instance | BindingFlags.NonPublic);
        int[] picks = ContentSamples.ItemsByType.Values.Where(it => it.pick > 0 && it.type < ItemID.Count).Select(it => it.pick).Distinct().OrderBy(v => v).ToArray();
        int sy = Main.UnderworldLayer + 30, sx = Enumerable.Range(Main.maxTilesX / 5, 400).First(x => !Main.tile[x, sy].HasTile && !Main.tile[x, sy - 1].HasTile);
        var tiles = new Dictionary<string, object>();
        var frames = new Dictionary<int, HashSet<(short, short)>>(); // the frames each framed tile type has in this world, 64 a type at most
        for (int x = 10; x < Main.maxTilesX - 10; x++)
        for (int y = 10; y < Main.maxTilesY - 10; y++)
        {
            Tile w = Main.tile[x, y];
            if (!w.HasTile || !Main.tileFrameImportant[w.TileType]) continue;
            if (!frames.TryGetValue(w.TileType, out var set)) frames[w.TileType] = set = [];
            if (set.Count < 64) set.Add((w.TileFrameX, w.TileFrameY));
        }
        Tile cell = Main.tile[sx, sy];
        for (int t = 0; t < TileID.Count; t++)
        {
            var d = new Dictionary<string, object> { ["id"] = t };
            if (Main.tileSolid[t]) d["solid"] = true;
            if (Main.tileAxe[t]) d["axe"] = true;
            if (Main.tileHammer[t]) d["hammer"] = true;
            if (Main.tileFrameImportant[t]) d["framed"] = true;
            cell.HasTile = true; cell.TileType = (ushort)t; cell.TileFrameX = 0; cell.TileFrameY = 0;
            try
            {
                object[] a = [sx, sy, cell, 0, 0, 0, 0, false];
                drop.Invoke(null, a);
                if ((int)a[3] > 0) d["drop"] = I((int)a[3]);
                if ((int)a[5] > 0) d["drop2"] = I((int)a[5]);
                // Styles (a mushroom among the grass plants, a gem, a herb): one frame for every other item the frames this world has give.
                var byFrame = new Dictionary<string, string>();
                foreach ((short fx, short fy) in frames.GetValueOrDefault(t) ?? [])
                {
                    cell.TileFrameX = fx; cell.TileFrameY = fy;
                    object[] b = [sx, sy, cell, 0, 0, 0, 0, false];
                    drop.Invoke(null, b);
                    if ((int)b[3] > 0 && (int)b[3] != (int)a[3] && !byFrame.ContainsValue(I((int)b[3]))) byFrame[fx + "," + fy] = I((int)b[3]);
                }
                if (byFrame.Count > 0) d["drop_by_frame"] = byFrame;
                cell.TileFrameX = 0; cell.TileFrameY = 0;
                if (!Main.tileAxe[t] && !Main.tileHammer[t])
                    d["min_pick"] = picks.Cast<int?>().FirstOrDefault(pw => (int)pickDamage.Invoke(p, [sx, sy, pw.Value, 0, cell]) > 0) ?? -1;
            }
            catch (Exception e) { d["error"] = (e.InnerException ?? e).GetType().Name; }
            tiles[T(t)] = d;
        }
        cell.HasTile = false; cell.TileType = 0;

        var recipes = new List<object>();
        for (int i = 0; i < Recipe.numRecipes; i++)
        {
            Recipe r = Main.recipe[i];
            if (r.Disabled || r.createItem.type <= 0) continue;
            recipes.Add(new
            {
                result = I(r.createItem.type), count = r.createItem.stack,
                ingredients = r.requiredItem.Where(q => q.type > 0).Select(q => new object[] { I(q.type), q.stack,
                    r.acceptedGroups.Where(g => RecipeGroup.recipeGroups.TryGetValue(g, out RecipeGroup rg) && rg.ValidItems.Contains(q.type)).ToList() }).ToList(),
                stations = r.requiredTile.Where(t => t >= 0).Select(T).ToList(), conditions = Conds(r.Conditions),
            });
        }
        var groups = RecipeGroup.recipeGroups.ToDictionary(kv => kv.Key.ToString(), kv => (object)new { name = kv.Value.GetText(), items = kv.Value.ValidItems.Select(I).ToList() });

        var shops = NPCShopDatabase.AllShops.Select(s => (object)new
        {
            shop = s.FullName, npc = N(s.NpcType),
            entries = s.ActiveEntries.Select(e => new { item = I(e.Item.type), price = e.Item.shopCustomPrice ?? e.Item.value, currency = e.Item.shopSpecialCurrency, conditions = Conds(e.Conditions) }).ToList(),
        }).ToList();

        var npcs = new Dictionary<string, object>();
        var drops = new List<object>();
        foreach (NPC n in ContentSamples.NpcsByNetId.Values.Where(n => n.type < NPCID.Count).OrderBy(n => n.netID))
        {
            var where = Main.BestiaryDB?.FindEntryByNPCID(n.netID)?.Info.OfType<IFilterInfoProvider>().Select(f => f.GetDisplayNameKey().Replace("Bestiary_", "")).ToList() ?? [];
            npcs[N(n.netID)] = new { id = n.netID, name = Lang.GetNPCNameValue(n.netID), life = n.lifeMax, damage = n.damage, defense = n.defense, town = n.townNPC, boss = n.boss, friendly = n.friendly, value = (int)n.value, where };
            drops.AddRange(Drops(Main.ItemDropsDB.GetRulesForNPCID(n.netID, includeGlobalDrops: false), N(n.netID)));
        }
        var bags = new List<object>();
        foreach (int type in ContentSamples.ItemsByType.Keys.Where(t => t < ItemID.Count)) bags.AddRange(Drops(Main.ItemDropsDB.GetRulesForItemID(type), I(type)));

        return new()
        {
            ["world"] = World(), ["items"] = items, ["tiles"] = tiles, ["recipes"] = recipes, ["groups"] = groups, ["shops"] = shops, ["npcs"] = npcs,
            ["drops"] = drops, ["global_drops"] = Drops(Main.ItemDropsDB.GetRulesForNPCID(int.MinValue), "any"), ["bag_drops"] = bags,
            // Town NPC arrival is code (Main.UpdateTime_SpawnTownNPCs, NPC.SpawnAllowed_*), not a table; the one set the game keeps as data:
            ["demolitionist_bombs"] = Enumerable.Range(1, ItemID.Count - 1).Where(t => ItemID.Sets.ItemsThatCountAsBombsForDemolitionistToSpawn[t]).Select(I).ToList(),
        };
    }

    private static Dictionary<string, object> Chests()
    {
        var rows = new List<object>();
        foreach (Chest c in Main.chest.Where(c => c != null))
        {
            Tile t = Main.tile[c.x, c.y];
            if (!t.HasTile || !TileID.Sets.BasicChest[t.TileType]) continue;
            int style = t.TileFrameX / 36;
            // The generator's own loot tiers (WorldGen.AddBuriedChest): 25 rows under the surface line, the rock line, 250 rows over the bottom.
            string band = c.y < Main.worldSurface + 25 ? "surface" : c.y < Main.rockLayer ? "underground" : c.y < Main.maxTilesY - 250 ? "cavern" : "deep";
            rows.Add(new
            {
                kind = (t.TileType == TileID.Containers ? Lang.chestType[style] : Lang.chestType2[style]).Value, tile = (int)t.TileType, style, c.x, c.y, band,
                locked = Chest.IsLocked(c.x, c.y), wall = WallID.Search.TryGetName(t.WallType, out string w) ? w : t.WallType.ToString(),
                items = c.item.Where(it => it != null && !it.IsAir).Select(it => new object[] { I(it.type), it.stack }).ToList(),
            });
        }
        return new() { ["world"] = World(), ["chests"] = rows };
    }
}
