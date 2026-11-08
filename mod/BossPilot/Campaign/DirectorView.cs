using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>
/// What a director's report shows of the pilot's surroundings, so a model can choose where to go: unopened chests near the
/// pilot (where, what kind, a rough travel time; never what is inside), the town NPCs and where they live, and the world's
/// landmarks. Chest kinds are what a runner sees on the sprite.
/// </summary>
internal static class DirectorView
{
    private static readonly Dictionary<int, string> Styles = new()
    {
        [0] = "wooden", [1] = "gold", [2] = "locked gold", [3] = "shadow", [4] = "locked shadow", [5] = "barrel", [7] = "ebonwood",
        [8] = "rich mahogany", [10] = "ivy", [11] = "frozen", [12] = "living wood", [13] = "skyware", [14] = "shadewood",
        [15] = "web covered", [17] = "water",
    };

    public static string Kind(Chest c)
    {
        Tile t = Main.tile[c.x, c.y];
        if (t.TileType == TileID.Containers) return Styles.GetValueOrDefault(t.TileFrameX / 36, $"style {t.TileFrameX / 36}");
        return t.TileType == TileID.Containers2 ? $"containers2 style {t.TileFrameX / 36}" : TileID.Search.GetName(t.TileType);
    }

    /// <summary>
    /// Unopened chests within `rangeX` x `rangeY` tiles of the pilot, nearest by rough travel first. "Unopened" means not yet
    /// emptied: the pilot empties what it opens, so this is what a runner would remember.
    /// </summary>
    public static List<object> Chests(Player p, int max = 30, int rangeX = 700, int rangeY = 450)
    {
        Point at = new((int)(p.Center.X / 16), (int)(p.Center.Y / 16));
        Point node = Navigator.NodeOf(p);
        var rows = new List<(float est, object row)>();
        for (int i = 0; i < Main.maxChests; i++)
        {
            Chest c = Main.chest[i];
            if (c == null || !WorldGen.InWorld(c.x, c.y, 2) || !c.item.Any(it => it != null && !it.IsAir)) continue;
            int dx = c.x - at.X, dy = c.y - at.Y;
            if (Math.Abs(dx) > rangeX || Math.Abs(dy) > rangeY) continue;
            float est = Resources.TravelEstimate(node, new Point(c.x, c.y)) / 25f + 2f;
            rows.Add((est, new
            {
                id = i, tile = new[] { c.x, c.y }, kind = Kind(c), dx, dy, est_s = (int)Math.Round(est),
                depth = c.y < Main.worldSurface ? "surface" : c.y < Main.rockLayer ? "underground" : c.y < Main.UnderworldLayer ? "cavern" : "underworld",
                dungeon = Main.wallDungeon[Main.tile[c.x, c.y].WallType],
            }));
        }
        return rows.OrderBy(r => r.est).Take(max).Select(r => r.row).ToList();
    }

    public static object Town() => Main.npc.Where(n => n.active && n.townNPC).Select(n => new
    {
        name = n.TypeName, tile = new[] { (int)(n.Center.X / 16), (int)(n.Center.Y / 16) },
        home = n.homeless ? null : new[] { n.homeTileX, n.homeTileY },
    }).ToArray();

    public static object Landmarks() => new
    {
        spawn = new[] { Main.spawnTileX, Main.spawnTileY },
        dungeon = new[] { Main.dungeonX, Main.dungeonY },
        world_size = new[] { Main.maxTilesX, Main.maxTilesY },
        surface_row = (int)Main.worldSurface, cavern_row = (int)Main.rockLayer, underworld_row = Main.UnderworldLayer,
    };
}
