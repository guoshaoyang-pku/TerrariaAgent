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
        // Where a stick dropped now lies when it goes off, against where the wall will be then.
        float gap = (p.Center.X - wof.Center.X) * wof.direction;
        float travel = Math.Abs(wof.velocity.X) * Fuse;
        // The stick rests ~Toss behind the pilot; the wall should reach it as the fuse ends (the
        // mouth and box overlap from ~10 tiles before to ~10 after).
        float meet = gap - Toss - travel;
        bool inReach = meet > -80f && meet < 200f;
        // Out of the window the plan's gun (slot 0) takes over: it finishes a wall the late sticks
        // keep missing (at 3.25 px/tick the window is ~70 tiles ahead, more than the pilot keeps).
        if (p.itemAnimation == 0) p.selectedItem = inReach ? Slot : 0;
        if (p.selectedItem != Slot) return r;
        FightContext.Aim(p.Center + new Vector2(-wof.direction * 120f, 40f));
        bool press = inReach && p.inventory[Slot].stack > 0 && p.itemAnimation == 0 && (ticks & 1) == 0;
        p.controlUseItem = press;
        if (press) throws++;
        return true;
    }
}
