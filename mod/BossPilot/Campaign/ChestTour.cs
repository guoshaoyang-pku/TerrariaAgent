using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>
/// "chest_tour": a runner who knows the map (a fixed bench seed) opens these chests in this order, for `budgetSeconds`. A stop
/// gets twice its travel estimate, at least 6 s, or 1.6x its price + 10 s when the stop carries one ([x, y, seconds] from
/// price_tour.py: far legs plan by windows and never report a full cost); once the navigator's plan is in, 1.5x the plan + 10 s,
/// and a plan past the time left, or past 60 s and twice the price, is let go. Where each stop's time went is in the detail.
/// The plan is read as travel seconds (Navigator.PlanTicks), not the danger-priced search cost: with hostiles near, the priced
/// cost ran past 1.5x the no-enemy plan on 17 of 107 legs and 9 of those were let go (tour3 arm B, 2026-11-15). A stop's price
/// is the leg from the previous stop; after a stop that was not opened the pilot is elsewhere, so the stop is priced again
/// from where it stands (the travel estimate) and the larger of the two caps holds.
/// </summary>
internal sealed class ChestTourTask(int[][] stops, double budgetSeconds, string segment = null) : Step
{
    private ChestCrawl crawl;
    private int next, target = -1, stopTicks, stopBudget, opened, rejected, price, repriced;
    private float est;
    private bool chained = true;
    private bool probed;
    private uint start, stopStart;
    private long coins0, value0, stopCoins, stopValue;
    private float firstPlan = -1, firstTravel = -1;
    private readonly List<object> log = [];
    private readonly Dictionary<string, int> modes = [];

    private double Seconds => (Main.GameUpdateCount - start) / 60.0;

    /// <summary>The stop being worked, as CampaignRunner.ReloadEntry.Leg.</summary>
    public string Leg => target >= 0 ? $"stop {next - 1}" : null;

    private IReadOnlySet<string> skip = new HashSet<string>();
    private int skipped;

    public override void Start(Player p)
    {
        start = Main.GameUpdateCount;
        coins0 = Purse.Copper(p);
        value0 = Purse.BagValue(p);
        if (CampaignRunner.Current?.RepeatLegs(segment ?? "") is { Count: > 0 } legs) skip = legs;
        crawl = new ChestCrawl(Nav, (i, _) => i == target ? 1f : null);
        Next(p);
    }

    private void Next(Player p)
    {
        target = -1;
        Nav.PlanCost = -1f;
        Nav.PlanTicks = -1f;
        probed = false;
        firstPlan = -1;
        firstTravel = -1;
        modes.Clear();
        while (next < stops.Length && Seconds < budgetSeconds)
        {
            int[] s = stops[next++];
            if (skip.Contains($"stop {next - 1}"))
            {
                skipped++;
                chained = false;
                continue;
            }
            int i = Chest.FindChest(s[0], s[1]);
            if (i < 0 || !Main.chest[i].item.Any(it => it != null && !it.IsAir)) continue;
            est = Resources.TravelEstimate(Navigator.NodeOf(p), new Point(s[0], s[1])) / 25f + 2f;
            target = i;
            stopTicks = 0;
            price = s.Length > 2 ? s[2] : 0;
            stopBudget = (int)Math.Clamp(Math.Max(est * 2, price * 1.6f + 10f) * 60, 360, 9000);
            stopCoins = Purse.Copper(p);
            stopValue = Purse.BagValue(p);
            stopStart = Main.GameUpdateCount;
            if (crawl.Next(p)) return;
            target = -1;
        }
        Result = "success";
    }

    private void Done(Player p, Point at, string result)
    {
        chained = result == "opened";
        log.Add(new { at = new[] { at.X, at.Y }, result, plan_s = Math.Round(firstPlan / 60.0, 1), travel_s = Math.Round(firstTravel / 60.0, 1), price, took_s = Math.Round((Main.GameUpdateCount - stopStart) / 60.0, 1),
            coins = Purse.Copper(p) - stopCoins, value = Purse.BagValue(p) - stopValue, t = Math.Round(Seconds, 1),
            modes = modes.ToDictionary(kv => kv.Key, kv => Math.Round(kv.Value / 60.0, 1)) });
    }

    public override void Control(Player p)
    {
        if (Result != null) return;
        if (target < 0)
        {
            Next(p);
            return;
        }
        stopTicks++;
        string mode = Nav.Arrived ? "open" : Nav.Mode ?? "none";
        modes[mode] = modes.GetValueOrDefault(mode) + 1;
        if (firstPlan < 0 && Nav.PlanCost >= 0) { firstPlan = Nav.PlanCost; firstTravel = Nav.PlanTicks; }
        Chest c = Main.chest[target];
        Point at = new(c.x, c.y);
        if (!probed && Nav.PlanCost >= 0)
        {
            probed = true;
            // The stop's time budget keeps the priced cost (harassment does cost time); the let-go test reads travel.
            stopBudget = Math.Max(stopBudget, (int)(((Nav.PlanCost / 60f + 2f) * 1.5f + 10f) * 60));
            float planS = (Common.Fixes.On('a') ? Math.Max(0f, Nav.PlanTicks) : Nav.PlanCost) / 60f + 2f;
            float cap = Math.Max(60f, price * 2f);
            if (!chained && Common.Fixes.On('a'))
            {
                cap = Math.Max(cap, est * 2f);
                repriced++;
            }
            if (planS > budgetSeconds - Seconds || planS > cap)
            {
                rejected++;
                Done(p, at, "rejected");
                Next(p);
                return;
            }
        }
        if (crawl.Step(p, stopBudget, Seconds))
        {
            bool empty = !c.item.Any(it => it != null && !it.IsAir);
            if (empty) opened++;
            Done(p, at, empty ? "opened" : "skipped");
            Next(p);
        }
    }

    public override object Detail
    {
        get
        {
            Player p = Main.LocalPlayer;
            return new { budget_s = budgetSeconds, listed = stops.Length, reached = next, opened, rejected, repriced, skipped_repeat_deaths = skipped, skip = skip.ToArray(), seconds = Math.Round(Seconds, 1),
                coins_gained = Purse.Copper(p) - coins0, money_gained = Purse.BagValue(p) - value0, coins = Purse.Text(Purse.Copper(p)), stops = log };
        }
    }

    public override bool UsesItem => target >= 0 && Nav.Arrived;
}
