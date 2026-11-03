using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>
/// "desert_loot", after the bottle: a tour of the desert's chests and pots for money, for `budgetSeconds`. The stops are
/// the unlocked chests and the pots within `radius` columns of where the step starts (the bottle chest), from 80 rows
/// over the surface line to 150 under the cavern line. Each next stop is the one with the most expected gold per
/// second: a chest's worth is ChestValue (by type and depth, never its contents: a runner knows where chests are, not
/// what they hold), a pot's ~0.9 s underground and ~0.4 s at the surface (WorldGen.SpawnThingsFromPot, loot_audit's
/// 1.2-1.8 g from 130-170 desert pots); the seconds are the travel estimate (Resources.TravelEstimate / 25) plus the
/// opening. A stop whose estimate overruns what is left of the budget is not started.
/// </summary>
internal sealed class DesertLootTask(double budgetSeconds, int radius = 250) : Step
{
    private ChestCrawl crawl;
    private int targetChest = -1;
    private Point pot = new(-1, -1), center;
    private readonly List<Point> pots = [];
    private readonly HashSet<int> chestsTried = [];
    private readonly HashSet<Point> potsTried = [];
    private readonly List<object> log = [];
    private int stopTicks, stopBudget, chests, potsBroken;
    private float stopEv, stopEst;
    private uint start;
    private long coins0, value0;

    private double Seconds => (Main.GameUpdateCount - start) / 60.0;

    public override void Start(Player p)
    {
        start = Main.GameUpdateCount;
        center = Navigator.NodeOf(p);
        coins0 = Purse.Copper(p);
        value0 = Purse.Copper(p) + Purse.Sellable(p).total;
        int y0 = (int)Main.worldSurface - 80, y1 = (int)Main.rockLayer + 150;
        for (int x = Math.Max(10, center.X - radius); x <= Math.Min(Main.maxTilesX - 10, center.X + radius); x++)
        for (int y = Math.Max(10, y0); y <= Math.Min(Main.maxTilesY - 10, y1); y++)
        {
            Tile t = Main.tile[x, y];
            if (t.HasTile && t.TileType == TileID.Pots && t.TileFrameX % 36 == 0 && t.TileFrameY % 36 == 0) pots.Add(new Point(x, y));
        }
        crawl = new ChestCrawl(Nav, (i, _) => i == targetChest ? 1f : null);
        Next(p);
    }

    private bool InBox(int x, int y) => Math.Abs(x - center.X) <= radius && y >= Main.worldSurface - 80 && y <= Main.rockLayer + 150;

    private void Next(Player p)
    {
        targetChest = -1;
        pot = new(-1, -1);
        Nav.PlanCost = -1f;
        probed = false;
        double left = budgetSeconds - Seconds;
        Point at = Navigator.NodeOf(p);
        float best = 0;
        int bestChest = -1;
        Point bestPot = new(-1, -1);
        for (int i = 0; i < Main.maxChests; i++)
        {
            Chest c = Main.chest[i];
            if (c == null || chestsTried.Contains(i) || !InBox(c.x, c.y)) continue;
            Tile t = Main.tile[c.x, c.y];
            if (!t.HasTile || !TileID.Sets.BasicChest[t.TileType] || Chest.IsLocked(c.x, c.y) || !c.item.Any(it => it != null && !it.IsAir)) continue;
            float est = Resources.TravelEstimate(at, new Point(c.x, c.y)) / 25f + 2f;
            float rate = ChestValue.Of(c.x, c.y) / est;
            if (est > left || rate <= best) continue;
            (best, bestChest, bestPot, stopEst) = (rate, i, new(-1, -1), est);
        }
        foreach (Point q in pots)
        {
            if (potsTried.Contains(q) || !Main.tile[q.X, q.Y].HasTile || Main.tile[q.X, q.Y].TileType != TileID.Pots) continue;
            float est = Resources.TravelEstimate(at, q) / 25f + 1f;
            float rate = (q.Y < Main.worldSurface ? 40f : 90f) / est;
            if (est > left || rate <= best) continue;
            (best, bestChest, bestPot, stopEst) = (rate, -1, q, est);
        }
        stopTicks = 0;
        stopBudget = (int)Math.Clamp(stopEst * 2 * 60, 360, 3600);
        if (bestChest >= 0)
        {
            targetChest = bestChest;
            chestsTried.Add(bestChest);
            stopEv = ChestValue.Of(Main.chest[bestChest].x, Main.chest[bestChest].y);
            if (!crawl.Next(p)) Next(p);
        }
        else if (bestPot.X >= 0)
        {
            pot = bestPot;
            potsTried.Add(bestPot);
            stopEv = pot.Y < Main.worldSurface ? 40 : 90;
            Nav.SetGoal(new ReachGoal([pot, new Point(pot.X + 1, pot.Y), new Point(pot.X, pot.Y + 1), new Point(pot.X + 1, pot.Y + 1)]));
        }
        else Result = "success";
    }

    private void Done(string kind, Point at, string result, long coins, long value)
    {
        // Where the stop's time went: the navigator's mode per controlled tick; ticks the runner gave to fights
        // (this Control not called) as "fight"; tiles mined by type against the kernel's pick rate.
        var modes = modeTicks.ToDictionary(kv => kv.Key, kv => Math.Round(kv.Value / 60.0, 1));
        modes["fight"] = Math.Round((Main.GameUpdateCount - stopStart - stopTicks) / 60.0, 1);
        var mined = Navigator.MineStats.Where(kv => kv.Value.n > mine0.GetValueOrDefault(kv.Key).n).ToDictionary(kv => TileID.Search.GetName(kv.Key),
            kv => new { n = kv.Value.n - mine0.GetValueOrDefault(kv.Key).n, s = Math.Round((kv.Value.ticks - mine0.GetValueOrDefault(kv.Key).ticks) / 60.0, 1),
                kernel_s = Math.Round((kv.Value.expect - mine0.GetValueOrDefault(kv.Key).expect) / 60.0, 1) });
        log.Add(new { kind, at = new[] { at.X, at.Y }, result, ev = stopEv, est_s = Math.Round(stopEst, 1), plan_s = Math.Round(firstPlan / 60.0, 1),
            took_s = Math.Round((Main.GameUpdateCount - stopStart) / 60.0, 1), coins, value, t = Math.Round(Seconds, 1), modes, mined });
        modeTicks.Clear();
        firstPlan = -1;
    }

    private readonly Dictionary<string, int> modeTicks = [];
    private Dictionary<int, (int n, long ticks, long expect)> mine0 = [];
    private uint stopStart;
    private float firstPlan = -1;

    private long stopCoins, stopValue;

    public override void Control(Player p)
    {
        if (Result != null) return;
        if (stopTicks == 0)
        {
            stopCoins = Purse.Copper(p);
            stopValue = Purse.BagValue(p);
            stopStart = Main.GameUpdateCount;
            mine0 = new(Navigator.MineStats);
        }
        stopTicks++;
        string mode = Nav.Arrived ? "open" : Nav.Mode ?? "none";
        modeTicks[mode] = modeTicks.GetValueOrDefault(mode) + 1;
        if (firstPlan < 0 && Nav.PlanCost >= 0) firstPlan = Nav.PlanCost;
        if (targetChest >= 0)
        {
            Chest c = Main.chest[targetChest];
            Point at = new(c.x, c.y);
            // The travel estimate knows nothing of the pyramid's bricks or the sandstone (m0 runs: chests estimated at
            // 45-75 s planned at 130-500 s and ran out): once the navigator's first plan reaches the chest, its cost
            // decides. A chest planned over 60 s, or past the budget left, is let go at once; one kept gets 1.5x its
            // plan + 10 s.
            if (!probed && Nav.PlanCost >= 0)
            {
                probed = true;
                float planS = Nav.PlanCost / 60f + 2f;
                stopBudget = Math.Max(stopBudget, (int)((planS * 1.5f + 10f) * 60));
                if (planS > budgetSeconds - Seconds || planS > 60f)
                {
                    rejected++;
                    log.Add(new { kind = "chest", at = new[] { at.X, at.Y }, result = "rejected", ev = stopEv, est_s = Math.Round(stopEst, 1), plan_s = Math.Round(planS, 1), t = Math.Round(Seconds, 1) });
                    modeTicks.Clear();
                    Next(p);
                    return;
                }
            }
            if (crawl.Step(p, stopBudget, Seconds))
            {
                bool opened = !c.item.Any(it => it != null && !it.IsAir);
                if (opened) chests++;
                Done("chest", at, opened ? "opened" : "skipped", Purse.Copper(p) - stopCoins, Purse.BagValue(p) - stopValue);
                Finish(p);
            }
            return;
        }
        if (pot.X < 0)
        {
            Finish(p);
            return;
        }
        Tile t = Main.tile[pot.X, pot.Y];
        bool gone = !t.HasTile || t.TileType != TileID.Pots;
        // A broken pot's drops land on it: a moment to pick them up.
        if (gone && stopTicks > 0 && potGoneAt == 0) potGoneAt = stopTicks;
        if (gone && stopTicks - potGoneAt > 20 || stopTicks > stopBudget || Nav.Failure != null)
        {
            if (gone) potsBroken++;
            Done("pot", pot, gone ? "broken" : "skipped", Purse.Copper(p) - stopCoins, Purse.BagValue(p) - stopValue);
            potGoneAt = 0;
            Finish(p);
            return;
        }
        if (gone) return;
        if (!Nav.Arrived)
        {
            Nav.Control(p);
            return;
        }
        Brake(p);
        UseAt(p, Kit.PickSlot, pot);
    }

    private int potGoneAt, rejected;
    private bool probed;

    private void Finish(Player p)
    {
        if (Seconds >= budgetSeconds) Result = "success";
        else Next(p);
    }

    public override object Detail
    {
        get
        {
            Player p = Main.LocalPlayer;
            return new
            {
                budget_s = budgetSeconds, seconds = Math.Round(Seconds, 1), radius, chests, rejected, pots = potsBroken, pots_in_box = pots.Count,
                coins_gained = Purse.Copper(p) - coins0, money_gained = Purse.Copper(p) + Purse.Sellable(p).total - value0,
                coins = Purse.Text(Purse.Copper(p)), sellable = Purse.Sellable(p).total, stops = log,
            };
        }
    }

    public override bool UsesItem => targetChest >= 0 && Nav.Arrived || pot.X >= 0 && Nav.Arrived;
}
