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
internal sealed class ForkTestTask(int ticks, int timed, int slot, bool shaft = false, bool rain = false) : Step
{
    private int phase, t;
    private KernelFork.Rollout r1, r2;
    private readonly List<Vector2> realPos = [];
    private readonly List<int> realLife = [];
    private long hash0, hash1, hash2;
    private double takeMs, runMs;
    private object detail;
    private string[] playerDiff = [];
    private string parts0, parts1;
    private long world0, world2;

    /// <summary>Every tile of the world (tile, wall, liquid, frames): outside the region too.</summary>
    private static long WorldHash()
    {
        var h = new HashCode();
        for (int x = 0; x < Main.maxTilesX; x++)
            for (int y = 0; y < Main.maxTilesY; y++)
            {
                Tile t = Main.tile[x, y];
                h.Add(t.HasTile); h.Add(t.TileType); h.Add(t.WallType); h.Add(t.LiquidAmount); h.Add(t.TileFrameX); h.Add(t.TileFrameY);
            }
        return h.ToHashCode();
    }
    private string[] tileDiff = [];

    private static string[] Tiles(Rectangle r)
    {
        var a = new string[r.Width * r.Height];
        for (int x = 0; x < r.Width; x++)
            for (int y = 0; y < r.Height; y++)
            {
                Tile t = Main.tile[r.X + x, r.Y + y];
                a[x * r.Height + y] = $"{(t.HasTile ? 1 : 0)}/{t.TileType}/{t.WallType}/{t.LiquidAmount}/{t.TileFrameX},{t.TileFrameY}";
            }
        return a;
    }

    public override object Detail => detail;

    /// <summary>The policy alone drives the real ticks (the combat layer would part them from the rollouts).</summary>
    public override bool OwnsControls => true;

    private void Policy(Player p, int k)
    {
        if (rain)
        {
            // Sticks straight down every 45 ticks while falling free, 600 ticks: what the ride's rollouts do to the tiles.
            if (k % 45 < 3)
            {
                p.selectedItem = global::BossPilot.Explore.Kit.DynamiteSlot;
                global::BossPilot.Common.FightContext.Aim(p.Center + new Vector2(0, 240));
                p.controlUseItem = true;
            }
            return;
        }
        if (shaft)
        {
            // y = 0: the pickaxe at the tile under the feet every tick (the swings' tile damage must go back too).
            if (slot == 0)
            {
                p.selectedItem = global::BossPilot.Explore.Kit.PickSlot;
                global::BossPilot.Explore.Navigator.Aim(new Point((int)(p.Center.X / 16f) + (k / 40 % 2), (int)(p.Bottom.Y / 16f)));
                p.controlUseItem = true;
                return;
            }
            // The WR's shaft: no steering, one stick of Dynamite straight down every second.
            if (k % 60 < 3)
            {
                p.selectedItem = global::BossPilot.Explore.Kit.DynamiteSlot;
                global::BossPilot.Common.FightContext.Aim(p.Center + new Vector2(0, 200));
                p.controlUseItem = true;
            }
            return;
        }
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
                var region = rain || shaft ? ForkRideTask.RegionFor(me) : shaft ? new Rectangle((int)(me.Center.X / 16) - 20, (int)(me.Center.Y / 16) - 20, 40, 270)
                    : new Rectangle((int)(me.Center.X / 16) - 120, (int)(me.Center.Y / 16) - 80, 240, 160);
                hash0 = Hash(region);
                world0 = WorldHash();
                parts0 = Parts(region);
                var tiles0 = Tiles(region);
                var fh0 = KernelFork.FieldHashes(me);
                KernelFork.State s = KernelFork.Take(region);
                takeMs = s.TakeMs;
                r1 = KernelFork.Run(s, Policy, ticks);
                hash1 = Hash(region);
                parts1 = Parts(region);
                var tiles1 = Tiles(region);
                tileDiff = Enumerable.Range(0, tiles0.Length).Where(i => tiles0[i] != tiles1[i]).Take(6)
                    .Select(i => $"{region.X + i / region.Height},{region.Y + i % region.Height}: {tiles0[i]} -> {tiles1[i]}").ToArray();
                var fh1 = KernelFork.FieldHashes(me);
                playerDiff = fh0.Where(kv => fh1.GetValueOrDefault(kv.Key) != kv.Value).Select(kv => kv.Key).Take(12).ToArray();
                r2 = KernelFork.Run(s, Policy, ticks);
                hash2 = Hash(region);
                world2 = WorldHash();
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
            shaft, region_tiles = rain || shaft ? (Main.maxTilesX - 2) * (Main.maxTilesY - 2) : 240 * 160, leaks = r1.Leaks + r2.Leaks, world_same = world0 == world2, first_leak = r1.FirstLeak ?? r2.FirstLeak, ticks, rollout_ticks = r1.Ticks, real_ticks = realPos.Count,
            twice_part = twice, real_part = real,
            restore_hash_same = hash0 == hash1 && hash1 == hash2, player_fields_differ = playerDiff, tile_diff = tileDiff, parts_before = parts0 == parts1 ? null : parts0, parts_after = parts0 == parts1 ? null : parts1,
            take_ms = Math.Round(takeMs, 2), rollout_ms = Math.Round(runMs, 2),
            ticks_per_s = runMs > 0 ? Math.Round(r1.Ticks / (runMs / 1000.0)) : 0,
            hurt_rollout = r1.Hurt, died_rollout = r1.Died,
            at_part = at < 0 ? null : new { tick = at, rollout = new[] { r1.Pos[at].X, r1.Pos[at].Y, r1.Life[at] }, real = new[] { realPos[at].X, realPos[at].Y, realLife[at] } },
        };
        Result = world0 != world2 ? "fail: world tiles changed" : twice < 0 && real < 0 && hash0 == hash1 && hash1 == hash2 ? "success" : "fail: rollout and game differ";
    }

    /// <summary>A hash of what a rollout may touch: the pilot, NPCs, projectiles, items, both generators and the region's tiles.</summary>
    /// <summary>Which parts of Hash differ: pilot, npcs, projectiles, items, rand, time, tiles.</summary>
    private static string Parts(Rectangle region)
    {
        Player p = Main.LocalPlayer;
        var a = new HashCode(); a.Add(p.position); a.Add(p.velocity); a.Add(p.statLife); a.Add(p.immuneTime); a.Add(p.itemAnimation);
        foreach (Item it in p.inventory) { a.Add(it.type); a.Add(it.stack); }
        var hh = new HashCode(); if (p.hitTile?.data != null) foreach (var d in p.hitTile.data) { hh.Add(d.X); hh.Add(d.Y); hh.Add(d.damage); }
        var n = new HashCode(); foreach (NPC x in Main.npc) if (x.active) { n.Add(x.type); n.Add(x.position); n.Add(x.life); }
        var pr = new HashCode(); foreach (Projectile x in Main.projectile) if (x.active) { pr.Add(x.type); pr.Add(x.position); pr.Add(x.timeLeft); }
        var it2 = new HashCode(); foreach (Item x in Main.item) if (x.active) { it2.Add(x.type); it2.Add(x.position); it2.Add(x.stack); }
        var tl = new HashCode();
        for (int x = region.Left; x < region.Right; x++)
            for (int y = region.Top; y < region.Bottom; y++) { Tile t = Main.tile[x, y]; tl.Add(t.HasTile); tl.Add(t.TileType); tl.Add(t.WallType); tl.Add(t.LiquidAmount); }
        return $"pilot {a.ToHashCode()} hit {hh.ToHashCode()} npc {n.ToHashCode()} proj {pr.ToHashCode()} item {it2.ToHashCode()} tiles {tl.ToHashCode()} time {Main.time}";
    }

    private static long Hash(Rectangle region)
    {
        var h = new HashCode();
        Player p = Main.LocalPlayer;
        h.Add(p.position); h.Add(p.velocity); h.Add(p.statLife); h.Add(p.immuneTime); h.Add(p.itemAnimation);
        if (p.hitTile?.data != null) foreach (var d in p.hitTile.data) { h.Add(d.X); h.Add(d.Y); h.Add(d.damage); }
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
