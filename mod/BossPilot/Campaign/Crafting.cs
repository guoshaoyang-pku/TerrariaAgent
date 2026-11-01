using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Enums;
using Terraria.ID;
using Terraria.ObjectData;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>
/// Recipe planning over tModLoader's own recipe list (Main.recipe): which crafts, in which order, turn the
/// materials held into the wanted item, including intermediate items (bars from ore, torches from gel)
/// and the crafting stations those need (a station that is neither carried nor standing nearby is
/// crafted too, if it has a recipe). Simulated on a copy of the inventory counts; groups such as
/// "any wood" or "iron or lead bar" are matched with Recipe.AcceptedByItemGroups like the game does.
/// </summary>
internal sealed class CraftPlan
{
    public readonly List<(Recipe recipe, int times)> Steps = [];
    public readonly Dictionary<int, int> Missing = [];
    public readonly HashSet<int> MissingStations = [];
    /// <summary>Station tiles this plan uses (placed from the inventory, or already in the world nearby).</summary>
    public readonly HashSet<int> Stations = [];
    public bool Ok;

    private Dictionary<int, int> have;
    private HashSet<int> stationsAvail;
    private readonly HashSet<int> expanding = [];

    public static IEnumerable<Recipe> RecipesFor(int type)
    {
        for (int i = 0; i < Recipe.numRecipes; i++)
        {
            Recipe r = Main.recipe[i];
            if (r.createItem.type == type && !r.Disabled) yield return r;
        }
    }

    /// <summary>Items that place a station tile type.</summary>
    public static IEnumerable<int> StationItems(int tile) =>
        ContentSamples.ItemsByType.Values.Where(it => it.createTile == tile && it.type < ItemID.Count).Select(it => it.type);

    public static string TileName(int tile) => TileID.Search.TryGetName(tile, out string n) ? n : tile.ToString();

    public static CraftPlan Make(Dictionary<int, int> inventory, HashSet<int> stationsNearby, int item, int count)
    {
        var plan = new CraftPlan { have = new Dictionary<int, int>(inventory), stationsAvail = new HashSet<int>(stationsNearby) };
        // Carried station items count as available stations (they are placed when needed).
        foreach (int type in inventory.Keys)
        {
            int tile = ContentSamples.ItemsByType.TryGetValue(type, out Item s) ? s.createTile : -1;
            if (tile >= 0 && IsStation(tile)) plan.stationsAvail.Add(tile);
        }
        plan.Ok = plan.Need(item, count, 0);
        return plan;
    }

    public static bool IsStation(int tile)
    {
        for (int i = 0; i < Recipe.numRecipes; i++)
            if (Main.recipe[i].requiredTile.Contains(tile)) return true;
        return false;
    }

    private int Have(int type) => have.GetValueOrDefault(type);

    private bool Need(int type, int n, int depth)
    {
        int h = Have(type);
        if (h >= n)
        {
            have[type] = h - n;
            return true;
        }
        int lack = n - h;
        // Deep enough for the bed from ore: Bed > Silk > Loom > Sawmill > Chain > Anvil > Lead Bar > Furnace (depth 7).
        if (depth > 10 || !expanding.Add(type))
        {
            Missing[type] = Missing.GetValueOrDefault(type) + lack;
            return false;
        }
        try
        {
            // Recipes whose ingredients are already held first (fewest sub-crafts).
            foreach (Recipe r in RecipesFor(type).OrderBy(Shortfall))
            {
                var save = Save();
                have[type] = 0;
                int times = (lack + r.createItem.stack - 1) / r.createItem.stack;
                if (TryRecipe(r, times, depth))
                {
                    Steps.Add((r, times));
                    have[type] = Have(type) + times * r.createItem.stack - lack;
                    return true;
                }
                Restore(save);
            }
        }
        finally
        {
            expanding.Remove(type);
        }
        Missing[type] = Missing.GetValueOrDefault(type) + lack;
        return false;
    }

    private bool TryRecipe(Recipe r, int times, int depth)
    {
        foreach (Item req in r.requiredItem)
        {
            if (req.type == 0) break;
            int need = req.stack * times;
            // Held items the recipe accepts (exact type or a member of an accepted group).
            foreach (int t in have.Keys.ToList())
            {
                if (need <= 0) break;
                if (t != req.type && !r.AcceptedByItemGroups(t, req.type)) continue;
                int take = Math.Min(need, Have(t));
                have[t] = Have(t) - take;
                need -= take;
            }
            if (need <= 0) continue;
            bool ok = false;
            foreach (int cand in Candidates(r, req))
            {
                var save = Save();
                if (Need(cand, need, depth + 1))
                {
                    ok = true;
                    break;
                }
                Restore(save);
            }
            if (!ok) return false;
        }
        foreach (int tile in r.requiredTile)
        {
            if (tile < 0) break;
            if (stationsAvail.Contains(tile))
            {
                Stations.Add(tile);
                continue;
            }
            bool made = false;
            foreach (int item in StationItems(tile).Where(i => RecipesFor(i).Any()))
            {
                var save = Save();
                if (Need(item, 1, depth + 1))
                {
                    have[item] = Have(item) + 1; // placed and picked up again, not used up
                    stationsAvail.Add(tile);
                    Stations.Add(tile);
                    made = true;
                    break;
                }
                Restore(save);
            }
            if (!made)
            {
                MissingStations.Add(tile);
                return false;
            }
        }
        return true;
    }

    /// <summary>Types an ingredient may be made as: itself, then the members of its accepted groups.</summary>
    private static IEnumerable<int> Candidates(Recipe r, Item req)
    {
        yield return req.type;
        foreach (int g in r.acceptedGroups)
            if (RecipeGroup.recipeGroups.TryGetValue(g, out RecipeGroup group) && group.ValidItems.Contains(req.type))
                foreach (int v in group.ValidItems)
                    if (v != req.type) yield return v;
    }

    private int Shortfall(Recipe r)
    {
        int s = 0;
        foreach (Item req in r.requiredItem)
        {
            if (req.type == 0) break;
            int held = have.Where(kv => kv.Key == req.type || r.AcceptedByItemGroups(kv.Key, req.type)).Sum(kv => kv.Value);
            if (held < req.stack) s++;
        }
        return s;
    }

    private (Dictionary<int, int>, HashSet<int>, int, int) Save() => (new(have), new(stationsAvail), Steps.Count, Missing.Count);

    private void Restore((Dictionary<int, int> h, HashSet<int> s, int steps, int missing) save)
    {
        have = save.h;
        stationsAvail = save.s;
        Steps.RemoveRange(save.steps, Steps.Count - save.steps);
    }

    public override string ToString() => Ok
        ? string.Join(", ", Steps.Select(s => $"{Bag.Name(s.recipe.createItem.type)} x{s.times}"))
        : "missing " + string.Join(", ", Missing.Select(kv => $"{Bag.Name(kv.Key)} {kv.Value}").Concat(MissingStations.Select(t => "station " + TileName(t))));
}

/// <summary>Nodes from which a tile is inside Player.AdjTiles' crafting box (center +-4 columns, feet row -3..+2).</summary>
internal sealed class StationGoal(List<Point> tiles) : IGoal
{
    // Node (x, y) has its center column at x + 1 and its floor row at y + 1.
    private const int Left = 3, Right = 5, Up = 2, Down = 2;
    private readonly Rectangle box = Bounds(tiles);

    private static Rectangle Bounds(List<Point> t)
    {
        int x0 = t.Min(p => p.X), y0 = t.Min(p => p.Y), x1 = t.Max(p => p.X), y1 = t.Max(p => p.Y);
        return new Rectangle(x0, y0, x1 - x0, y1 - y0);
    }

    public static bool InBox(int nx, int ny, Point t) => t.X >= nx - Left && t.X <= nx + Right && t.Y >= ny - Up && t.Y <= ny + Down;

    public bool Contains(int x, int y) => tiles.Any(t => InBox(x, y, t));

    public float H(int x, int y)
    {
        int dx = x < box.Left - Right ? box.Left - Right - x : x > box.Right + Left ? x - box.Right - Left : 0;
        int dy = y < box.Top - Down ? box.Top - Down - y : y > box.Bottom + Up ? y - box.Bottom - Up : 0;
        return dx * Planner.WalkCost + dy * (y < box.Top ? 3f : 6f);
    }

    public bool Overlaps(int x0, int y0, int x1, int y1) =>
        x0 <= box.Right + Left && x1 >= box.Left - Right && y0 <= box.Bottom + Up && y1 >= box.Top - Down;

    public Point Nearest(Point f) => new(Math.Clamp(f.X, box.Left - Right, box.Right + Left), Math.Clamp(f.Y, box.Top - Down, box.Bottom + Up));
    public Point Anchor => box.Center;
    public override string ToString() => $"station[{tiles.Count} tiles @{Anchor}]";
}

/// <summary>Placement of a furniture/station item from the inventory, the way PlaceThing does it from a click.</summary>
internal static class Placing
{
    /// <summary>
    /// A spot beside the player for a WxH object resting on the floor row: every cell empty and dry, solid
    /// (or solid-top) floor under every column, at least one cell inside the crafting box, not over the
    /// player's own columns. Returns the object's top-left tile, or null. With a miner, solid cells the held
    /// pickaxe can break in reach are allowed too and returned in `carve` (dig the niche first, as a player
    /// does in a cramped tunnel).
    /// </summary>
    public static Point? Spot(Player p, int w, int h, HashSet<Point> taken, Miner miner, out List<Point> carve)
    {
        carve = [];
        Point n = Navigator.NodeOf(p);
        int cx = n.X + 1;
        int pl = (int)(p.position.X / 16f), pr = (int)((p.position.X + p.width - 1) / 16f);
        // Nearest columns first, the player's own floor row first; uneven ground can put the object's floor a
        // row or two higher or lower and still inside the crafting box (feet row -3..+2).
        foreach (int d in new[] { 2, 3, 1, 4, 5, 6 })
        foreach (int dx in new[] { d, -d - w + 1 })
        foreach (int df in new[] { 1, 0, 2, -1 })
        {
            int x0 = cx + dx, floor = n.Y + df;
            if (x0 <= pr && x0 + w - 1 >= pl) continue;
            int y0 = floor - h;
            bool ok = true;
            var dig = new List<Point>();
            for (int x = x0; x < x0 + w && ok; x++)
            {
                // Furniture anchors need a full block (no slope or half block) under every column.
                // A block or a platform: the tops of benches, tables and anvils are floors to walk on (NavGrid.TopTile)
                // but no anchor for a station (seed 11: a furnace aimed at a bench, seed 7: a bench at an anvil).
                Tile f = Main.tile[x, floor];
                if (!(Navigator.SolidTile(x, floor) || f.HasTile && TileID.Sets.Platforms[f.TileType]) || f.IsHalfBlock
                    || f.Slope != Terraria.ID.SlopeType.Solid) ok = false;
                for (int y = y0; y < floor && ok; y++)
                {
                    Tile t = Main.tile[x, y];
                    if (t.LiquidAmount > 0 || taken.Contains(new Point(x, y))) ok = false;
                    else if (t.HasTile)
                    {
                        // TileObject.CanPlace refuses any tile in the area, plants included (only single blocks
                        // replace grass): those and diggable blocks are cleared with the pickaxe first. So is minecart
                        // track (a pickaxe picks it up; wr5_s7 crafted its anvil in a track tunnel, every floor cell railed).
                        bool clearable = Main.tileCut[t.TileType] || t.TileType == TileID.MinecartTrack
                            || Main.tileSolid[t.TileType] && miner?.Ticks(x, y) > 0;
                        if (miner != null && clearable && Navigator.InReach(p, new Point(x, y), Navigator.PickBoost(p))) dig.Add(new Point(x, y));
                        else ok = false;
                    }
                }
            }
            // The whole footprint in reach (the placement origin can be any of its cells).
            if (ok && Navigator.InReach(p, new Point(x0, floor - 1)) && Navigator.InReach(p, new Point(x0 + w - 1, y0)))
            {
                carve = dig;
                return new Point(x0, y0);
            }
        }
        return null;
    }

    /// <summary>Objects that stand on a table, work bench or platform only (a placed Bottle, candles).</summary>
    public static bool TableOnly(Item item)
    {
        TileObjectData d = TileObjectData.GetTileData(item.createTile, item.placeStyle);
        return d != null && (d.AnchorBottom.type & AnchorType.Table) != 0 && (d.AnchorBottom.type & AnchorType.SolidTile) == 0;
    }

    /// <summary>
    /// A free cell on top of a platform, work bench or table inside the crafting box and in reach (what
    /// TileObject.CanPlace accepts for AnchorType.Table), or null.
    /// </summary>
    public static Point? TableSpot(Player p, HashSet<Point> taken)
    {
        Point n = Navigator.NodeOf(p);
        for (int x = n.X - 3; x <= n.X + 5; x++)
        for (int y = n.Y - 2; y <= n.Y + 2; y++)
        {
            Tile t = Main.tile[x, y], b = Main.tile[x, y + 1];
            if (t.HasTile || t.LiquidAmount > 0 || taken.Contains(new Point(x, y)) || !b.HasTile || b.IsHalfBlock) continue;
            bool table = TileID.Sets.Platforms[b.TileType] ? WorldGen.PlatformProperTopFrame(b.TileFrameX)
                : Main.tileSolid[b.TileType] && Main.tileSolidTop[b.TileType] || Main.tileTable[b.TileType] && b.BlockType == BlockType.Solid;
            if (table && Navigator.InReach(p, new Point(x, y))) return new Point(x, y);
        }
        return null;
    }

    /// <summary>The tile to aim at (the object's placement origin) for a top-left position.</summary>
    public static Point AimTile(Item item, Point topLeft)
    {
        TileObjectData d = TileObjectData.GetTileData(item.createTile, item.placeStyle);
        return d == null ? topLeft : new Point(topLeft.X + d.Origin.X, topLeft.Y + d.Origin.Y);
    }

    public static (int w, int h) Size(Item item)
    {
        TileObjectData d = TileObjectData.GetTileData(item.createTile, item.placeStyle);
        return d == null ? (1, 1) : (d.Width, d.Height);
    }
}
