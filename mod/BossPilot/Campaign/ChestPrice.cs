using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>
/// "chest_price": what the navigator itself would plan between this world's chests, for pricing a tour on paper before a run
/// (seed_deep.py's straight lines gave 34 g in 245 s where the pilot took 1-5 g). The pilot stands still; a plan a tick, each from
/// the floor beside one chest to reach of another, with the same goal as ChestCrawl. Legs longer than `maxLegSeconds` on a straight
/// line are left out. Measures only: nothing in the world changes.
/// </summary>
internal sealed class ChestPriceTask(int maxChests, double maxLegSeconds, int blocks) : Step
{
    private const int Margin = 60;
    private readonly List<Point> at = [];
    private readonly List<object> chests = [], legs = [];
    private int from, to, planned, unreached;
    private double ms;

    public override void Start(Player p)
    {
        JumpTemplates.Use(MoveStats.From(p));
        Point spawn = Navigator.NodeOf(p);
        at.Add(spawn);
        chests.Add(new { x = spawn.X, y = spawn.Y, value = 0L, coins = 0L, bomb = false });
        var pool = Main.chest.Where(c => c != null && Main.tile[c.x, c.y].HasTile && !Chest.IsLocked(c.x, c.y) && c.y < Main.rockLayer + 150 && c.item.Any(it => it != null && !it.IsAir))
            .OrderBy(c => Math.Abs(c.x - spawn.X) + Math.Abs(c.y - spawn.Y)).Take(maxChests);
        foreach (Chest c in pool)
        {
            at.Add(new Point(c.x, c.y));
            long value = c.item.Sum(Purse.Value);
            bool bomb = c.item.Any(it => it != null && !it.IsAir && ItemID.Sets.ItemsThatCountAsBombsForDemolitionistToSpawn[it.type]);
            long coins = c.item.Where(it => it != null && it.IsACoin).Sum(Purse.Value);
            chests.Add(new { x = c.x, y = c.y, value, coins, bomb });
        }
    }

    private static double Straight(Point a, Point b) => Math.Abs(a.X - b.X) / 11.0 + (b.Y > a.Y ? (b.Y - a.Y) / 6.0 : (a.Y - b.Y) / 4.0);

    private void Price(Player p, int i, int j)
    {
        Point a = at[i], b = at[j];
        int x0 = Math.Max(45, Math.Min(a.X, b.X) - Margin), y0 = Math.Max(45, Math.Min(a.Y, b.Y) - Margin);
        int w = Math.Min(Main.maxTilesX - 45, Math.Max(a.X, b.X) + Margin) - x0, h = Math.Min(Main.maxTilesY - 45, Math.Max(a.Y, b.Y) + Margin) - y0;
        var grid = new NavGrid(x0, y0, w, h, new Miner(p, p.inventory[Kit.PickSlot]), null);
        Point start = a;
        for (int dy = 1; dy >= -3 && start == a && i > 0; dy--)
        for (int dx = -2; dx <= 3; dx++)
            if (grid.Standable(a.X + dx, a.Y + dy))
            {
                start = new Point(a.X + dx, a.Y + dy);
                break;
            }
        IGoal goal = new SurfaceFirst(new ReachGoal([b, new Point(b.X + 1, b.Y), new Point(b.X, b.Y + 1), new Point(b.X + 1, b.Y + 1)]), b.X - 4, b.X + 5);
        var plan = new Planner(grid, goal, start.X, start.Y, blocks, maxExpand: 400000);
        plan.Run(int.MaxValue);
        ms += plan.Ms;
        planned++;
        if (plan.ReachedGoal) legs.Add(new[] { i, j, (int)Math.Round(plan.PathCost / 6f) });
        else unreached++;
    }

    public override void Control(Player p)
    {
        if (Result != null) return;
        while (from < at.Count)
        {
            if (++to >= at.Count)
            {
                from++;
                to = 0;
                continue;
            }
            if (to == 0 || from == to || Straight(at[from], at[to]) > maxLegSeconds) continue;
            Price(p, from, to);
            return;
        }
        Result = "success";
    }

    public override object Detail => new { planned, unreached, ms = Math.Round(ms), tenths_of_seconds = true, chests, legs };
}
