using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>
/// Picks up what lies around after a fight (boss drops, segment drops): every item within `radius` tiles
/// of `around`, nearest first, until nothing reachable is left. Drops in the air get a moment to land.
/// </summary>
internal sealed class LootTask(Vector2 around, float radius) : Step
{
    private int wait;

    public override void Start(Player p) { }

    public override void Control(Player p)
    {
        Tick++;
        if (++wait < 120)
        {
            Brake(p);
            return;
        }
        var types = new HashSet<int>();
        for (int i = 0; i < Main.maxItems; i++)
        {
            Item it = Main.item[i];
            if (it.active && !it.IsAir && Vector2.Distance(it.Center, around) < radius * 16f) types.Add(it.type);
        }
        if (types.Count == 0 || !Collect(p, types, around, radius)) Result = "success";
    }

    public override object Detail => new { around = new[] { (int)(around.X / 16), (int)(around.Y / 16) }, radius };
}

/// <summary>
/// Cuts plants that drop an item (Vile Mushrooms on corrupt grass, surface Mushrooms) with the pickaxe swing
/// and picks the drop up, nearest reachable first, until `count` are held.
/// </summary>
internal sealed class PlantTask(int item, int count) : Step
{
    /// <summary>Plant tiles that drop the item when cut (WorldGen.KillTile_GetItemDrops): tile type and frameX.</summary>
    private static readonly Dictionary<int, (int tile, int frameX)[]> Sources = new()
    {
        [ItemID.VileMushroom] = [(TileID.CorruptPlants, 144)],
        [ItemID.Mushroom] = [(TileID.Plants, 144), (TileID.HallowedPlants, 144)],
        // Herbs: mature or blooming, the frame column is the herb (WorldGen.KillTile_GetItemDrops, 313 + style).
        [ItemID.Daybloom] = [(TileID.MatureHerbs, 0), (TileID.BloomingHerbs, 0)],
        [ItemID.Blinkroot] = [(TileID.MatureHerbs, 36), (TileID.BloomingHerbs, 36)],
        [ItemID.Waterleaf] = [(TileID.MatureHerbs, 72), (TileID.BloomingHerbs, 72)],
        [ItemID.Fireblossom] = [(TileID.MatureHerbs, 90), (TileID.BloomingHerbs, 90)],
    };

    private enum Phase { Select, Approach, Cut, Collect }
    private Phase phase;
    private Point plant;
    private int phaseTicks, cut, seen;
    private readonly HashSet<Point> skip = [];

    public override void Start(Player p)
    {
        if (!Sources.ContainsKey(item)) Result = $"fail: no plant source known for {Bag.Name(item)}";
        // Fireblossoms grow in the underworld: a pilot up top goes down the hellevator first.
        else if (item == ItemID.Fireblossom && Bag.Count(p, item) < count && p.position.Y / 16f < Main.UnderworldLayer - 40) Result = "fail: not in the underworld";
    }

    private bool IsPlant(int x, int y)
    {
        Tile t = Main.tile[x, y];
        return t.HasTile && Sources[item].Any(s => s.tile == t.TileType && s.frameX == t.TileFrameX);
    }

    private Point? Nearest(Player p)
    {
        Point at = Navigator.NodeOf(p);
        Point? best = null;
        float bestD = float.MaxValue;
        seen = 0;
        // Fireblossom grows in the underworld: the whole map for it, else the surface.
        int y1 = item == ItemID.Fireblossom ? Main.maxTilesY - 20 : (int)Main.worldSurface + 20;
        for (int x = 45; x < Main.maxTilesX - 45; x++)
        for (int y = 40; y < y1; y++)
        {
            if (!IsPlant(x, y)) continue;
            seen++;
            if (skip.Contains(new Point(x, y))) continue;
            float d = Resources.TravelEstimate(at, new Point(x, y)) + Math.Abs(y - at.Y) * 20f;
            if (d < bestD)
            {
                bestD = d;
                best = new Point(x, y);
            }
        }
        return best;
    }

    public override void Control(Player p)
    {
        Tick++;
        phaseTicks++;
        if (Bag.Count(p, item) >= count)
        {
            Result = "success";
            return;
        }
        switch (phase)
        {
            case Phase.Select:
            {
                Point? t = Nearest(p);
                if (t == null)
                {
                    Result = $"fail: no reachable {Bag.Name(item)} ({Bag.Count(p, item)}/{count})";
                    return;
                }
                plant = t.Value;
                Nav.SetGoal(new ReachGoal([plant], Navigator.PickBoost(p)));
                Set(Phase.Approach);
                break;
            }
            case Phase.Approach:
                if (!IsPlant(plant.X, plant.Y))
                {
                    Set(Phase.Select);
                    break;
                }
                if (Nav.Arrived || Navigator.Grounded(p) && Navigator.InReach(p, plant, Navigator.PickBoost(p)))
                {
                    Set(Phase.Cut);
                    break;
                }
                Nav.Control(p);
                if (Nav.Failure != null || phaseTicks > 3600)
                {
                    skip.Add(plant);
                    Set(Phase.Select);
                }
                break;
            case Phase.Cut:
                if (!IsPlant(plant.X, plant.Y))
                {
                    cut++;
                    Set(Phase.Collect);
                    break;
                }
                if (phaseTicks > 300 || !Navigator.InReach(p, plant, Navigator.PickBoost(p)))
                {
                    skip.Add(plant);
                    Set(Phase.Select);
                    break;
                }
                Brake(p);
                UseAt(p, Kit.PickSlot, plant);
                break;
            case Phase.Collect:
                if (phaseTicks < 20) break;
                if (!Collect(p, [item], new Vector2(plant.X * 16 + 8, plant.Y * 16 + 8), 8f) || phaseTicks > 600) Set(Phase.Select);
                break;
        }
    }

    private void Set(Phase ph)
    {
        phase = ph;
        phaseTicks = 0;
    }

    public override bool UsesItem => phase == Phase.Cut;
    public override object Detail => new { item = Bag.Name(item), cut, skipped = skip.Count, in_world = seen };
}

/// <summary>
/// Digs plain blocks out of the ground near the pilot until `count` of the item are held: dirt (from dirt
/// or grass, within 15 rows) or stone (down to 90 rows: caves, or under the dirt layer), exposed tiles
/// first (open air beside them, no liquid), each mined from where the pickaxe reaches it, drops picked up.
/// </summary>
internal sealed class DigTask(int item, int count) : Step
{
    private enum Phase { Select, Approach, Mine, Collect }
    private Phase phase;
    private Point tile;
    private int phaseTicks, mined;
    private readonly HashSet<Point> skip = [];

    private bool Wanted(int x, int y)
    {
        Tile t = Main.tile[x, y];
        if (!t.HasTile || t.IsActuated) return false;
        bool ok = item == ItemID.StoneBlock ? t.TileType == TileID.Stone : t.TileType is TileID.Dirt or TileID.Grass;
        if (!ok) return false;
        // Exposed: open air on a side (no liquid next to it), so mining it never opens a pocket of water
        // onto the pilot; not holding up furniture or a tree.
        Tile a = Main.tile[x, y - 1];
        if (a.HasTile && (Main.tileFrameImportant[a.TileType] || Main.tileAxe[a.TileType])) return false;
        bool open = false;
        foreach ((int dx, int dy) in new[] { (0, -1), (1, 0), (-1, 0), (0, 1) })
        {
            Tile n = Main.tile[x + dx, y + dy];
            if (n.LiquidAmount > 0) return false;
            open |= !Navigator.SolidTile(x + dx, y + dy);
        }
        return open;
    }

    private Point? Nearest(Player p)
    {
        Point at = Navigator.NodeOf(p);
        Point? best = null;
        float bestD = float.MaxValue;
        // Dirt lies at hand; stone may be down a cave or the first layer under the dirt.
        int down = item == ItemID.StoneBlock ? 90 : 15;
        for (int x = Math.Max(45, at.X - 150); x < Math.Min(Main.maxTilesX - 45, at.X + 150); x++)
        for (int y = Math.Max(40, at.Y - 15); y < Math.Min(Main.UnderworldLayer, at.Y + down); y++)
        {
            if (!Wanted(x, y) || skip.Contains(new Point(x, y))) continue;
            // Not the floor the pilot stands on (columns under the body).
            if (y == at.Y + 2 && x >= at.X && x <= at.X + 1) continue;
            float d = Math.Abs(x - at.X - 1) * 2f + Math.Abs(y - at.Y) * 6f;
            if (d < bestD)
            {
                bestD = d;
                best = new Point(x, y);
            }
        }
        return best;
    }

    public override void Start(Player p) { }

    public override void Control(Player p)
    {
        Tick++;
        phaseTicks++;
        if (Bag.Count(p, item) >= count)
        {
            Result = "success";
            return;
        }
        switch (phase)
        {
            case Phase.Select:
            {
                Point? t = Nearest(p);
                if (t == null)
                {
                    Result = $"fail: no {Bag.Name(item)} to dig ({Bag.Count(p, item)}/{count})";
                    return;
                }
                tile = t.Value;
                if (Navigator.Grounded(p) && Navigator.InReach(p, tile, Navigator.PickBoost(p))) Set(Phase.Mine);
                else
                {
                    Nav.SetGoal(new ReachGoal([tile], Navigator.PickBoost(p)));
                    Set(Phase.Approach);
                }
                break;
            }
            case Phase.Approach:
                if (Nav.Arrived || Navigator.Grounded(p) && Navigator.InReach(p, tile, Navigator.PickBoost(p)))
                {
                    Set(Phase.Mine);
                    break;
                }
                Nav.Control(p);
                if (Nav.Failure != null || phaseTicks > 1200)
                {
                    skip.Add(tile);
                    Set(Phase.Select);
                }
                break;
            case Phase.Mine:
                if (!Main.tile[tile.X, tile.Y].HasTile)
                {
                    mined++;
                    Set(Phase.Collect);
                    break;
                }
                if (phaseTicks > 300 || !Navigator.InReach(p, tile, Navigator.PickBoost(p)))
                {
                    skip.Add(tile);
                    Set(Phase.Select);
                    break;
                }
                Brake(p);
                UseAt(p, Kit.PickSlot, tile);
                break;
            case Phase.Collect:
                // Blocks fly to the pilot when near; fetch the ones that fell away.
                if (phaseTicks < 10) break;
                if (!Collect(p, [item], new Vector2(tile.X * 16 + 8, tile.Y * 16 + 8), 6f) || phaseTicks > 240) Set(Phase.Select);
                break;
        }
    }

    private void Set(Phase ph)
    {
        phase = ph;
        phaseTicks = 0;
    }

    public override bool UsesItem => phase == Phase.Mine;
    public override object Detail => new { item = Bag.Name(item), mined, skipped = skip.Count };
}

/// <summary>
/// To the edge of the nearest pond or lake (water within the player's crafting reach, Player.AdjTiles sets
/// adjWater), for recipes that need water at hand (Bottled Water).
/// </summary>
internal sealed class WaterTask : Step
{
    private Point water;

    public override void Start(Player p)
    {
        Point at = Navigator.NodeOf(p);
        Point? best = null;
        float bestD = float.MaxValue;
        for (int x = Math.Max(45, at.X - 500); x < Math.Min(Main.maxTilesX - 45, at.X + 500); x++)
        for (int y = 60; y < (int)Main.rockLayer; y++)
        {
            Tile t = Main.tile[x, y];
            if (t.LiquidAmount < 200 || t.LiquidType != LiquidID.Water || t.HasTile && Main.tileSolid[t.TileType]) continue;
            // The surface of a body of water with ground beside it.
            if (Main.tile[x, y - 1].LiquidAmount > 0) continue;
            float d = Resources.TravelEstimate(at, new Point(x, y));
            if (d < bestD)
            {
                bestD = d;
                best = new Point(x, y);
            }
        }
        if (best == null) Result = "fail: no water within 500 tiles";
        else
        {
            water = best.Value;
            Nav.SetGoal(new BoxGoal(water.X - 4, water.Y - 4, water.X + 2, water.Y));
        }
    }

    private static bool NearWater(Player p)
    {
        int cx = (int)(p.Center.X / 16f), cy = (int)(p.Center.Y / 16f);
        for (int x = cx - 4; x <= cx + 4; x++)
        for (int y = cy - 3; y <= cy + 3; y++)
            if (Main.tile[x, y].LiquidAmount > 0 && Main.tile[x, y].LiquidType == LiquidID.Water) return true;
        return false;
    }

    public override void Control(Player p)
    {
        Tick++;
        if (Navigator.Grounded(p) && NearWater(p) && !p.wet)
        {
            Result = "success";
            return;
        }
        Nav.Control(p);
        if (Nav.Failure != null || Tick > 7200) Result = "fail: cannot get to the water at " + water + ": " + (Nav.Failure ?? "timeout");
    }

    public override object Detail => new { water = new[] { water.X, water.Y } };
}
