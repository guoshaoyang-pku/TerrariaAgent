using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Common.Headless;
using BossPilot.Common.Tactics;
using Kit = global::BossPilot.Explore.Kit;
using Navigator = global::BossPilot.Explore.Navigator;

namespace BossPilot.Campaign;

/// <summary>
/// "fork_hellevator": the Dynamite hellevator as a search on the real kernel, in the WR's style (plain falling, a stick
/// thrown down about every second). Every `Commit` ticks it takes the column below (KernelFork.Take), rolls each candidate
/// open-loop input plan `Horizon` ticks ahead and commits the first `Commit` ticks of the best. A plan is plain inputs: a
/// steer, when the first stick goes and at what angle (then one a `Period`), and whether the pickaxe swings at the floor.
/// The rollouts show own-blast hurts, landing falls, liquid and what waits at the hell landing; the score is the depth
/// gained less a large price for any hurt or death and a small one for drifting off the column. Done on entering the
/// underworld; fails after `Stall` seconds without going 3 rows deeper (the next segment digs on).
/// </summary>
internal sealed class ForkRideTask(int maxSeconds) : Step
{
    public static int Horizon = 330, Commit = 30, Period = 60, Stall = 20;

    private sealed record Plan(int Steer, int For, int First, float Angle, bool Pick)
    {
        public override string ToString() => $"s{Steer}x{For} f{First} a{Angle:0} {(Pick ? "pick" : "-")}";
    }

    private static readonly List<Plan> Plans = Build();

    private static List<Plan> Build()
    {
        var l = new List<Plan>();
        foreach ((int s, int d) in new[] { (0, 0), (-1, 30), (1, 30), (-1, 150), (1, 150) })
        {
            l.Add(new Plan(s, d, 0, 0f, false));
            l.Add(new Plan(s, d, 30, 0f, false));
            l.Add(new Plan(s, d, -1, 0f, true));
        }
        foreach (float a in new[] { -15f, 15f }) l.Add(new Plan(0, 0, 0, a, false));
        return l;
    }

    private int startY, t = -1, tick, decisions, partings, checkedTicks, best = -1, bestTick, thrown0;
    private float holeX;
    private bool planning;
    private Plan plan;
    private List<Vector2> predicted;
    private double takeMs, rollMs, maxDecisionMs;
    private readonly Dictionary<string, int> picks = new();
    private string last = "";

    public override string Mode => plan?.ToString() ?? "plan";

    public override object Detail => new
    {
        depth = (int)(Main.LocalPlayer.Bottom.Y / 16f) - startY, decisions, sticks = Thrown(Main.LocalPlayer) - thrown0,
        partings, checked_ticks = checkedTicks,
        take_ms = decisions > 0 ? Math.Round(takeMs / decisions, 1) : 0, rollouts_ms = decisions > 0 ? Math.Round(rollMs / decisions, 1) : 0,
        max_decision_ms = Math.Round(maxDecisionMs, 1), candidates = Plans.Count, horizon = Horizon, commit = Commit,
        picks = picks.OrderByDescending(kv => kv.Value).Take(8).ToDictionary(kv => kv.Key, kv => kv.Value), last,
    };

    private static int Thrown(Player p) => -p.inventory.Where(i => i.type == ItemID.Dynamite).Sum(i => i.stack);

    public override void Start(Player p)
    {
        startY = (int)(p.Bottom.Y / 16f);
        holeX = p.Center.X;
        thrown0 = Thrown(p);
        best = startY;
    }

    /// <summary>The plan's controls at plan tick k: a function of the plan and the pilot's state only (open loop).</summary>
    private static void Inputs(Plan c, Player p, int k, float holeX)
    {
        KernelFork.ResetControls(p);
        int go = k < c.For ? c.Steer : Math.Abs(p.Center.X - holeX) > 6f ? Math.Sign(holeX - p.Center.X) : 0;
        p.controlLeft = go < 0;
        p.controlRight = go > 0;
        bool throwTick = c.First >= 0 && k >= c.First && (k - c.First) % Period < 4 && p.inventory[Kit.DynamiteSlot].stack > 0;
        if (throwTick && (p.itemAnimation == 0 || p.selectedItem == Kit.DynamiteSlot))
        {
            if (p.itemAnimation == 0) p.selectedItem = Kit.DynamiteSlot;
            float rad = MathHelper.ToRadians(90f + c.Angle);
            Common.FightContext.Aim(StickSim.AimPoint(p.Center, rad));
            p.controlUseItem = p.itemAnimation == 0;
            return;
        }
        if (c.Pick && (p.itemAnimation == 0 || p.selectedItem == Kit.PickSlot))
        {
            if (p.itemAnimation == 0) p.selectedItem = Kit.PickSlot;
            // The first solid tile under the hitbox (the row below the feet, then the next).
            int fy = (int)(p.Bottom.Y / 16f), x0 = (int)(p.position.X / 16f), x1 = (int)((p.position.X + p.width - 1) / 16f);
            Point aim = new((int)(p.Center.X / 16f), fy);
            for (int y = fy; y <= fy + 1; y++)
                for (int x = x0; x <= x1; x++)
                    if (WorldGen.SolidTile(x, y)) { aim = new Point(x, y); goto Found; }
            Found:
            Navigator.Aim(aim);
            p.controlUseItem = true;
        }
    }

    private static int FeetRow(Vector2 pos) => (int)((pos.Y + 42f) / 16f);

    private int endFallStart, endLife;
    private float endVy;
    private bool endWet;

    private bool Observe(Player p, int k)
    {
        endFallStart = p.fallStart;
        endVy = p.velocity.Y;
        endLife = p.statLife;
        endWet = p.wet;
        return true;
    }

    private double Score(KernelFork.Rollout r, int row0)
    {
        if (r.Pos.Count == 0) return -1e9;
        // A fall still under way at the horizon: the landing's damage by the game's rule (rows past 25, 10 a row).
        double pending = 0;
        if (!r.Died && endVy > 0f && !endWet)
        {
            int rows = (int)(r.Pos[^1].Y / 16f) - endFallStart;
            pending = Math.Max(0, (rows - 25) * 10);
        }
        Vector2 end = r.Pos[^1];
        int deepest = r.Pos.Max(FeetRow);
        double s = FeetRow(end) - row0 + 0.25 * (deepest - row0);
        if (r.Died || pending >= endLife) s -= 100000;
        else if (pending > 0) s -= 3000 + 20 * pending;
        s -= 3000 * r.Hurts.Count + 20 * r.Hurt;
        s -= 0.5 * Math.Abs(end.X + 10f - holeX) / 16f;
        // Ending on a ledge: the last second without a row of progress.
        if (r.Pos.Count > 60 && FeetRow(end) - FeetRow(r.Pos[^60]) < 1 && FeetRow(end) < Main.UnderworldLayer) s -= 15;
        if (FeetRow(end) > Main.UnderworldLayer + 2) s += 200;
        return s;
    }

    private void Make()
    {
        planning = false;
        Player p = Main.LocalPlayer;
        if (p.dead || Result != null) return;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        // A fresh stick stack into the throwing slot (as the inventory screen would).
        if (p.inventory[Kit.DynamiteSlot].stack <= 0 && p.itemAnimation == 0)
        {
            int more = Array.FindIndex(p.inventory, i => i.type == ItemID.Dynamite && i.stack > 0);
            if (more >= 0) (p.inventory[more], p.inventory[Kit.DynamiteSlot]) = (p.inventory[Kit.DynamiteSlot], p.inventory[more]);
        }
        int cx = (int)(p.Center.X / 16f), cy = (int)(p.Center.Y / 16f);
        var region = new Rectangle(cx - 20, cy - 25, 40, 290);
        KernelFork.State s = KernelFork.Take(region);
        takeMs += s.TakeMs;
        int row0 = FeetRow(p.position);
        Plan bestPlan = null;
        KernelFork.Rollout bestRoll = null;
        double bestScore = double.NegativeInfinity;
        float hx = holeX;
        foreach (Plan c in Plans)
        {
            KernelFork.Rollout r = KernelFork.Run(s, (pl, k) => Inputs(c, pl, k, hx), Horizon, Observe);
            rollMs += r.Ms;
            double sc = Score(r, row0) + (c == plan ? 2 : 0);
            if (sc > bestScore) { bestScore = sc; bestPlan = c; bestRoll = r; }
        }
        plan = bestPlan;
        predicted = bestRoll.Pos;
        t = 0;
        decisions++;
        picks[plan.ToString()] = picks.GetValueOrDefault(plan.ToString()) + 1;
        last = $"{plan} score {bestScore:0} hurt {bestRoll.Hurt} died {bestRoll.Died} end row {FeetRow(bestRoll.Pos[^1])}";
        double ms = sw.Elapsed.TotalMilliseconds;
        maxDecisionMs = Math.Max(maxDecisionMs, ms);
        if (decisions % 20 == 1) Console.WriteLine($"[BossPilot] fork_ride: decision {decisions} row {row0} {last} ({ms:0} ms)");
    }

    public override void Control(Player p)
    {
        if (Result != null) return;
        tick++;
        int feet = (int)(p.Bottom.Y / 16f);
        if (feet > Main.UnderworldLayer + 2 && Navigator.Grounded(p))
        {
            Result = "success";
            return;
        }
        if (feet >= best + 3) { best = feet; bestTick = tick; }
        if (tick - bestTick > Stall * 60)
        {
            Result = $"fail: ride stalled at row {feet}";
            return;
        }
        if (tick > maxSeconds * 60)
        {
            Result = "fail: time";
            return;
        }
        if (plan == null || t < 0)
        {
            KernelFork.ResetControls(p);
            if (!planning) { planning = true; KernelFork.Enqueue(Make); }
            return;
        }
        // The real tick against the rollout's (this Control sees the end of the previous tick).
        if (t > 0 && predicted != null && t - 1 < predicted.Count)
        {
            checkedTicks++;
            if (predicted[t - 1] != p.position && partings++ < 5)
                Console.WriteLine($"[BossPilot] fork_ride parting: decision {decisions} tick {t - 1} ({plan}) predicted {predicted[t - 1]} real {p.position}");
        }
        Inputs(plan, p, t, holeX);
        t++;
        if (t >= Commit && !planning)
        {
            // This tick runs the plan's last committed input; the next plan starts from the state after it.
            planning = true;
            KernelFork.Enqueue(Make);
            t = -1;
        }
    }
}
