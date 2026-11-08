using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using BossPilot.Common.Headless;

namespace BossPilot.Campaign;

/// <summary>
/// "fork_test": checks KernelFork against the game itself. From the state after one tick it rolls a fixed policy `count`
/// ticks forward twice (the two must agree tick for tick, and the state after each Restore must hash like the state before),
/// then plays the same policy for real and compares the real ticks with the rollout's. `x` = rollouts timed for speed,
/// `y` = hotbar slot the policy uses every 45 ticks (-1: none). The detail has the first tick where they part, if any.
/// </summary>
internal sealed class ForkTestTask(int ticks, int timed, int slot) : Step
{
    private int phase, t;
    private KernelFork.Rollout r1, r2;
    private readonly List<Vector2> realPos = [];
    private readonly List<int> realLife = [];
    private long hash0, hash1, hash2;
    private double takeMs, runMs;
    private object detail;

    public override object Detail => detail;

    private void Policy(Player p, int k)
    {
        if (k % 120 < 60) p.controlRight = true;
        else p.controlLeft = true;
        p.controlJump = k % 40 < 12;
        if (slot >= 0 && k % 45 < 3)
        {
            p.selectedItem = slot;
            p.controlUseItem = true;
        }
    }

    public override void Start(Player p) { }

    public override void Control(Player p)
    {
        if (Result != null) return;
        if (phase == 0)
        {
            phase = 1;
            KernelFork.Enqueue(() =>
            {
                Player me = Main.LocalPlayer;
                var region = new Rectangle((int)(me.Center.X / 16) - 120, (int)(me.Center.Y / 16) - 80, 240, 160);
                hash0 = Hash(region);
                KernelFork.State s = KernelFork.Take(region);
                takeMs = s.TakeMs;
                r1 = KernelFork.Run(s, Policy, ticks);
                hash1 = Hash(region);
                r2 = KernelFork.Run(s, Policy, ticks);
                hash2 = Hash(region);
                double ms = 0;
                for (int i = 0; i < timed; i++) ms += KernelFork.Run(s, Policy, ticks).Ms;
                runMs = timed > 0 ? ms / timed : r1.Ms;
                phase = 2;
            });
            return;
        }
        if (phase == 1) return;
        // phase 2: the same policy for real; this Control sees the end of the previous tick.
        if (t > 0)
        {
            realPos.Add(p.position);
            realLife.Add(p.statLife);
        }
        if (t >= ticks || p.dead)
        {
            Finish();
            return;
        }
        Policy(p, t);
        t++;
    }

    private void Finish()
    {
        int Part(List<Vector2> a, List<int> la, List<Vector2> b, List<int> lb)
        {
            int n = Math.Min(a.Count, b.Count);
            for (int i = 0; i < n; i++)
                if (a[i] != b[i] || la[i] != lb[i]) return i;
            return a.Count == b.Count ? -1 : n;
        }
        int twice = Part(r1.Pos, r1.Life, r2.Pos, r2.Life);
        int real = Part(r1.Pos, r1.Life, realPos, realLife);
        int at = real >= 0 ? Math.Min(real, Math.Min(r1.Pos.Count, realPos.Count) - 1) : -1;
        detail = new
        {
            ticks, rollout_ticks = r1.Ticks, real_ticks = realPos.Count,
            twice_part = twice, real_part = real,
            restore_hash_same = hash0 == hash1 && hash1 == hash2,
            take_ms = Math.Round(takeMs, 2), rollout_ms = Math.Round(runMs, 2),
            ticks_per_s = runMs > 0 ? Math.Round(r1.Ticks / (runMs / 1000.0)) : 0,
            hurt_rollout = r1.Hurt, died_rollout = r1.Died,
            at_part = at < 0 ? null : new { tick = at, rollout = new[] { r1.Pos[at].X, r1.Pos[at].Y, r1.Life[at] }, real = new[] { realPos[at].X, realPos[at].Y, realLife[at] } },
        };
        Result = twice < 0 && real < 0 && hash0 == hash1 && hash1 == hash2 ? "success" : "fail: rollout and game differ";
    }

    /// <summary>A hash of what a rollout may touch: the pilot, NPCs, projectiles, items, both generators and the region's tiles.</summary>
    private static long Hash(Rectangle region)
    {
        var h = new HashCode();
        Player p = Main.LocalPlayer;
        h.Add(p.position); h.Add(p.velocity); h.Add(p.statLife); h.Add(p.immuneTime); h.Add(p.itemAnimation);
        foreach (Item it in p.inventory) { h.Add(it.type); h.Add(it.stack); }
        foreach (NPC n in Main.npc) if (n.active) { h.Add(n.type); h.Add(n.position); h.Add(n.life); h.Add(n.ai[0]); }
        foreach (Projectile pr in Main.projectile) if (pr.active) { h.Add(pr.type); h.Add(pr.position); h.Add(pr.timeLeft); }
        foreach (Item it in Main.item) if (it.active) { h.Add(it.type); h.Add(it.position); h.Add(it.stack); }
        // The generator's state, read without drawing from it.
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        foreach (string f in new[] { "inext", "inextp" }) h.Add(typeof(Terraria.Utilities.UnifiedRandom).GetField(f, flags).GetValue(Main.rand));
        foreach (int v in (int[])typeof(Terraria.Utilities.UnifiedRandom).GetField("SeedArray", flags).GetValue(Main.rand)) h.Add(v);
        h.Add(Main.time);
        for (int x = region.Left; x < region.Right; x++)
            for (int y = region.Top; y < region.Bottom; y++)
            {
                Tile tile = Main.tile[x, y];
                h.Add(tile.HasTile); h.Add(tile.TileType); h.Add(tile.WallType); h.Add(tile.LiquidAmount);
            }
        return h.ToHashCode();
    }
}
