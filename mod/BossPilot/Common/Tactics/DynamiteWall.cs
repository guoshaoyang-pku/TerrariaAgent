using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Bosses;

namespace BossPilot.Common.Tactics;

/// <summary>
/// The runners' Wall of Flesh kill (Classic WR, Sn0wMak3r 48:12, video 16:09-16:40): run the
/// hellbridge ahead of the wall and leave lit Dynamite on the bridge behind, so the wall walks
/// into each stick as its fuse ends (8000 -> 0 in ~20 s). A stick explodes ~295 ticks after the
/// throw into a 250 x 250 px box doing 250 (the mouth has 12 defense, the eyes 0; all share one
/// life), so it only lands if the wall reaches it within the fuse: the pilot keeps no further
/// ahead than the wall travels in a fuse (1.5 px/tick at full life, faster as its life drops) and
/// throws back toward it once it is close enough. The wrapped WallOfFlesh plan does the running
/// and dodging; this only takes over the hands.
/// </summary>
public sealed class DynamiteWall : BossPlan
{
    public readonly WallOfFlesh Inner;
    private int ticks, throws, lastLife = -1;
    private bool moved;
    private const int Fuse = 295, Slot = 9;
    /// <summary>How far behind the pilot a stick thrown back at a run comes to rest (blast log: ~8 tiles).</summary>
    private const float Toss = 128f;

    public DynamiteWall(BossPlan inner)
    {
        Inner = inner as WallOfFlesh ?? throw new ArgumentException("dynamite_wall wraps the Wall of Flesh plan");
    }

    public override string Boss => Inner.Boss;
    public override string Name => $"DynamiteWall({Inner.Name})";
    public override Point ArenaSite(ScenarioConfig s) => Inner.ArenaSite(s);
    /// <summary>
    /// The plan's bridge, then a Hellstone deck under it and a Hellstone roof `Roof` rows over it.
    /// Explosions cannot break Hellstone before Hardmode, so sticks stay on the deck (on platforms
    /// they fell through the holes the first blasts made). The wall centers itself between the
    /// floor and ceiling it finds (scanning from 7 rows off its center, 15 solid cells across its
    /// width), so a 3-row deck and roof 16 rows apart hold its mouth ~8 rows over the deck, inside
    /// a stick's blast box; over the open lava it rode ~18 rows up, out of reach.
    /// </summary>
    public override void DecorateArena(Point site, ScenarioConfig s)
    {
        ticks = throws = 0;
        lastLife = -1;
        // One fuse of wall travel plus the ~8 tiles a stick lands behind the pilot; at the late wall
        // speeds (3.25 px/tick) that is ~70 tiles, and the fight covers ~600: a 900-tile run.
        Inner.KeepCap = wof => Math.Abs(wof.velocity.X) * Fuse + Toss;
        Inner.AheadTiles = Ahead;
        Inner.DecorateArena(site, s);
        int f = site.Y - 2;
        while (f < site.Y + 12 && !Main.tile[site.X, f].HasTile) f++;
        for (int x = site.X - Ahead - 20; x <= site.X + Ahead + 20; x++)
        {
            if (!WorldGen.InWorld(x, f, 20)) continue;
            for (int y = f - Roof - 3; y <= f + 2; y++)
            {
                Tile t = Main.tile[x, y];
                t.ClearEverything();
                if (y >= f || y < f - Roof) WorldGen.PlaceTile(x, y, TileID.Hellstone, mute: true, forced: true);
            }
        }
        deck = f;
        JoustLog.Line($"dynamite_wall deck row {f}, roof rows {f - Roof - 3}..{f - Roof - 1}, site {site}");
    }

    private const int Roof = 16, Ahead = 900;
    private int deck;
    public override void SpawnBoss(Player p, ScenarioConfig s) { moved = false; Inner.SpawnBoss(p, s); }

    /// <summary>
    /// Moves the wall (once it has its index) 40 tiles behind the pilot: the WR burns the Guide
    /// Voodoo Doll in a lava pocket beside its start, not 400 tiles back.
    /// </summary>
    private void PullIn(Player p, NPC wof)
    {
        moved = true;
        // The wall spawns behind the run, on the side it then sweeps from.
        int dir = Math.Sign(p.Center.X - wof.Center.X);
        float dx = p.Center.X - 40 * 16f * dir - wof.Center.X;
        // And down to where the deck and roof hold it: from higher up its ceiling scan (which starts
        // 7 rows over its center) passes the roof and it never comes down.
        float dy = (deck - 8) * 16f - wof.Center.Y;
        foreach (NPC n in Main.npc)
            if (n.active && n.type is NPCID.WallofFlesh or NPCID.WallofFleshEye or NPCID.TheHungry) n.position += new Vector2(dx, dy);
        Main.wofDrawAreaTop = Main.wofDrawAreaBottom = -1;
    }

    public override NPC Focus(Player p) => Inner.Focus(p);

    public override void GrantLoadout(Player p, ScenarioConfig s)
    {
        Inner.GrantLoadout(p, s);
        p.inventory[Slot].SetDefaults(ItemID.Dynamite);
        p.inventory[Slot].stack = 999;
    }

    /// <summary>The sticks thrown and when they go off: each expected hit takes ~490 (mouth + an eye) then.</summary>
    private readonly System.Collections.Generic.List<(int tick, bool hit)> pending = new();

    /// <summary>
    /// The mouth's center x `t` ticks from now: |vx| = 1.5, +0.25 under 75% life, +0.4 under 50%,
    /// +0.5 under 25%, +0.6 under 10% (Classic, AI_027), with the pending sticks' hits taken off
    /// its life as they land.
    /// </summary>
    private float WallX(NPC wof, int t)
    {
        float x = wof.Center.X, life = wof.life;
        int dir = wof.velocity.X >= 0 ? 1 : -1;
        for (int i = 1; i <= t; i++)
        {
            foreach (var e in pending) if (e.hit && e.tick == ticks + i) life -= 490f;
            float f = life / wof.lifeMax, v = 1.5f;
            if (f < 0.75f) v += 0.25f;
            if (f < 0.5f) v += 0.4f;
            if (f < 0.25f) v += 0.5f;
            if (f < 0.1f) v += 0.6f;
            x += dir * v;
        }
        return x;
    }

    public override bool Control(Player p, NPC boss, FightContext ctx)
    {
        ticks++;
        bool r = Inner.Control(p, boss, ctx);
        NPC wof = Main.wofNPCIndex >= 0 ? Main.npc[Main.wofNPCIndex] : null;
        if (wof == null || !wof.active || wof.type != NPCID.WallofFlesh) return r;
        if (!moved) PullIn(p, wof);
        if (ticks % 60 == 0)
        {
            JoustLog.Line($"dynamite_wall t {ticks / 60}s life {wof.life} (-{(lastLife < 0 ? 0 : lastLife - wof.life)}/s) throws {throws} gap {(p.Center.X - wof.Center.X) * wof.direction / 16f:F0} tiles wall v {wof.velocity.X:F2} pilot {p.statLife}/{p.statLifeMax2}");
            lastLife = wof.life;
        }
        foreach (Projectile pr in Main.projectile)
            if (pr.active && pr.type == ProjectileID.Dynamite && pr.owner == p.whoAmI && pr.timeLeft == 3)
            {
                string parts = "";
                foreach (NPC n in Main.npc)
                    if (n.active && n.type is NPCID.WallofFlesh or NPCID.WallofFleshEye)
                        parts += $" {(n.type == NPCID.WallofFlesh ? "mouth" : "eye")}({(n.Center.X - pr.Center.X) / 16f:F0},{(n.Center.Y - pr.Center.Y) / 16f:F0}){(n.Hitbox.Intersects(new Rectangle((int)pr.Center.X - 125, (int)pr.Center.Y - 125, 250, 250)) ? "HIT" : "")}";
                JoustLog.Line($"dynamite_wall blast t {ticks} pilot dx {(p.Center.X - pr.Center.X) / 16f:F0} dy {(p.Center.Y - pr.Center.Y) / 16f:F0}:{parts}");
            }
        // Planned throws: for each angle, where the stick goes off (StickSim) against where the mouth
        // will be then (WallX: its speed steps with its life, and the sticks already thrown take
        // ~490 each when they land). Throw the angle that lands nearest the mouth's center, if any
        // lands within reach of it; otherwise the plan's gun (slot 0) fires.
        pending.RemoveAll(e => e.tick <= ticks);
        float best = float.NaN, bestErr = float.MaxValue;
        Vector2 bestAt = Vector2.Zero;
        float mouthAt = WallX(wof, Fuse);
        if (p.inventory[Slot].stack > 0)
            for (int k = 0; k < 36; k++)
            {
                float a = k * MathHelper.TwoPi / 36f;
                var res = StickSim.Throw(p.Center + p.velocity, a);
                float err = Math.Abs(res.At.X - mouthAt);
                // The 250 px box must also reach the mouth's 100 px hitbox in height.
                if (Math.Abs(res.At.Y - wof.Center.Y) > 125f + wof.height / 2f - 8f) continue;
                // And never the pilot, wherever it runs meanwhile (it keeps ahead of the wall).
                if (err < bestErr) { bestErr = err; best = a; bestAt = res.At; }
            }
        bool planned = !float.IsNaN(best) && bestErr < 125f + wof.width / 2f - 30f;
        if (p.itemAnimation == 0) p.selectedItem = planned ? Slot : 0;
        if (p.selectedItem != Slot) return r;
        if (planned)
        {
            Vector2 aim = StickSim.AimPoint(p.Center, best);
            FightContext.Aim(aim);
        }
        bool press = planned && p.itemAnimation == 0 && (ticks & 1) == 0;
        p.controlUseItem = press;
        if (press)
        {
            throws++;
            pending.Add((ticks + Fuse, true));
            if (throws % 5 == 1)
                JoustLog.Line($"dynamite_wall throw {throws} angle {MathHelper.ToDegrees(best):F0} lands {bestAt.X / 16f:F1} mouth then {mouthAt / 16f:F1} (err {bestErr / 16f:F1} tiles)");
        }
        return true;
    }
}
