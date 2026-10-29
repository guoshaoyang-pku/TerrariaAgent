using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Terraria;
using Terraria.ID;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>
/// Read-only world/recipe dump for planning a route ("probe" segment): the recipes of the listed items as
/// tModLoader has them (ingredients, groups, stations), the starting state, altars and trees near spawn.
/// </summary>
internal sealed class ProbeTask(List<string> items, string outDir) : Step
{
    public override void Start(Player p)
    {
        var recipes = new Dictionary<string, object>();
        foreach (string name in items)
        {
            if (!ItemID.Search.TryGetId(name, out int id)) continue;
            recipes[name] = CraftPlan.RecipesFor(id).Select(r => new
            {
                stack = r.createItem.stack,
                ingredients = r.requiredItem.Where(i => i.type > 0).Select(i => $"{Bag.Name(i.type)} x{i.stack}").ToArray(),
                groups = r.acceptedGroups.Select(g => RecipeGroup.recipeGroups.TryGetValue(g, out var rg) ? rg.GetText() : g.ToString()).ToArray(),
                stations = r.requiredTile.Where(t => t >= 0).Select(CraftPlan.TileName).ToArray(),
            }).ToArray();
        }
        int altars = 0, trees = 0;
        for (int x = 45; x < Main.maxTilesX - 45; x++)
        for (int y = 40; y < Main.UnderworldLayer; y++)
        {
            Tile t = Main.tile[x, y];
            if (t.HasTile && t.TileType == TileID.DemonAltar && t.TileFrameX % 54 == 0 && t.TileFrameY % 36 == 0) altars++;
            if (System.Math.Abs(x - Main.spawnTileX) < 160 && ChopTask.IsTrunk(x, y)) trees++;
        }
        var info = new
        {
            spawn = new[] { Main.spawnTileX, Main.spawnTileY },
            world = new { Main.maxTilesX, Main.maxTilesY, surface = (int)Main.worldSurface, rock = (int)Main.rockLayer, WorldGen.crimson, Main.GameMode, seed = Main.ActiveWorldFileData?.SeedText },
            time = new { Main.dayTime, Main.time },
            altars,
            trees_near_spawn = trees,
            player = new { life = p.statLifeMax, inv = Bag.Counts(p).ToDictionary(kv => Bag.Name(kv.Key), kv => kv.Value) },
            landmarks = Landmarks.Info(),
            recipes,
        };
        File.WriteAllText(Path.Combine(outDir, "probe.json"), JsonSerializer.Serialize(info, new JsonSerializerOptions { WriteIndented = true }));
        Result = "success";
    }

    public override void Control(Player p) { }
}

/// <summary>
/// Development check only (never in a campaign route): does NPC.SpawnOnPlayer place the Eye on this
/// headless server? It sets night and calls the spawn directly, so the cheat audit counts it.
/// </summary>
internal sealed class DevSpawnTest : Step
{
    private int t;

    public override void Start(Player p)
    {
        Main.dayTime = false;
        Main.time = 0;
        NPC.SpawnOnPlayer(p.whoAmI, NPCID.EyeofCthulhu);
    }

    public override void Control(Player p)
    {
        if (++t < 5) return;
        NPC eye = Main.npc.FirstOrDefault(n => n.active && n.type == NPCID.EyeofCthulhu);
        where = eye != null ? $"eye at {(int)(eye.Center.X / 16)},{(int)(eye.Center.Y / 16)}, player {(int)(p.Center.X / 16)},{(int)(p.Center.Y / 16)}" : null;
        Result = eye != null ? "success" : "fail: no eye";
        if (eye != null) eye.active = false;
    }

    private string where;
    public override object Detail => new { where };
}
