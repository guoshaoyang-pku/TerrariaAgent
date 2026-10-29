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
    };

    private enum Phase { Select, Approach, Cut, Collect }
    private Phase phase;
    private Point plant;
    private int phaseTicks, cut, seen;
    private readonly HashSet<Point> skip = [];

    public override void Start(Player p)
    {
        if (!Sources.ContainsKey(item)) Result = $"fail: no plant source known for {Bag.Name(item)}";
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
        for (int x = 45; x < Main.maxTilesX - 45; x++)
        for (int y = 40; y < (int)Main.worldSurface + 20; y++)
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
