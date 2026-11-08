using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Bosses.BeeSkelWof;
using BossPilot.Campaign;
using BossPilot.Common;
using BossPilot.Common.Movement;
using BossPilot.Common.Tactics;
using BossPilot.Explore;

namespace BossPilot.Bosses;

/// <summary>
/// The WR's Skeletron trick without his ledge (tactic "sk:...,pit<n>"). He throws sticks on a brick parapet 16 rows up and drops
/// to the floor, so the head, which hovers with its center ~220 px over the pilot's, sits in the pile when the 5 s fuses end. The
/// climb was what failed (claude/wr-survive rounds 1-4: 0-4/20). Here the ground is the ledge: the pilot throws on the surface beside
/// a shaft dug before the summon (SkPitTask) and drops in. A stick's 250 px box reaches the head's center from 11 rows down and 10 columns
/// across, the pilot from 9 rows and 8. Each blast drops the next stick of a pile ~6 rows and a stick thrown across rolls 13-45 tiles
/// (p2), so a volley is n/2 sticks straight down at 5 columns each side of the shaft: going off at 0 and 6 rows they stay 10+ rows over
/// the pilot at the foot of a 16-row shaft, with the head (center ~2 rows down, over the shaft) in every box. One pile 9 columns out
/// missed by a row or two (p6). The pits are spent: a volley's holes take the next pile out of reach, so each volley has its own shaft.
/// Out on a jump and the bottle. One volley a hover; the spin belongs to the plan (kite, bow).
/// </summary>
internal sealed class SkeletronPit(int volley)
{
    private enum State { Free, Throw, Cross, Drop, Wait, Climb }

    /// <summary>Hover clock (ai[2], 0..800) after which no volley starts: throws, drop and fuse must end before the spin.</summary>
    private const int LastStart = 380, Stand = 5;

    private State state;
    private int side = 1, t, thrown, slot = -1, held, before, fuseEnd, volleys, clock, pile;
    public int Volleys => volleys;

    private Point? Pit => volleys < Campaign.SkPitTask.Pits.Count ? Campaign.SkPitTask.Pits[volleys] : Campaign.SkPitTask.Pits.Count > 0 && state != State.Free ? Campaign.SkPitTask.Pits[^1] : null;

    private static int Sticks(Player p) => Bag.Count(p, ItemID.Dynamite);

    private static float CenterX(Point pit) => (pit.X + 1) * 16f;

    /// <summary>Where the plan walks during a hover: the stand beside the shaft. Null: the plan's own goal.</summary>
    public float? GoalX(Player p, NPC head)
    {
        if (Pit is not Point pit || state != State.Free || head.ai[1] != 0f || Sticks(p) == 0) return null;
        return CenterX(pit) + side * Stand * 16f;
    }

    public void After(Player p, NPC head)
    {
        clock++;
        if (Pit is not Point pit || head == null || head.type != NPCID.SkeletronHead) return;
        t++;
        foreach (Projectile pr in Main.projectile)
            if (pr.active && pr.type == ProjectileID.Dynamite && pr.owner == p.whoAmI && pr.timeLeft == 3)
                Trace.Line($"pit blast at {pr.Center / 16f} {state} pilot d {(p.Center - pr.Center) / 16f} head d {(head.Center - pr.Center) / 16f} head hp {head.life} life {p.statLife}");
        bool spin = head.ai[1] != 0f;
        // Off the sticks once the volley is out: the plan's Gun fires what is held (p3: a fifth stick at the shaft's foot, 240).
        if (state != State.Throw && p.HeldItem.type == ItemID.Dynamite)
        {
            p.controlUseItem = false;
            if (p.itemAnimation == 0) p.selectedItem = before;
        }
        float dx = p.Center.X - CenterX(pit);
        bool inShaft = Math.Abs(dx) < 40f && p.Bottom.Y / 16f > pit.Y + 3f;
        switch (state)
        {
            case State.Free:
                if (inShaft) Set(State.Climb);
                else if (!spin && head.ai[2] <= LastStart && Math.Abs(head.Center.X - p.Center.X) < 112f && Sticks(p) > 0 && Navigator.Grounded(p) && Math.Abs(p.Center.X - (CenterX(pit) + side * Stand * 16f)) < 20f)
                {
                    thrown = 0;
                    pile = 0;
                    held = Sticks(p);
                    before = p.selectedItem;
                    Set(State.Throw);
                    Trace.Line($"pit volley {volleys + 1}: at {p.Center / 16f} head {head.Center / 16f} hp {head.life} clock {head.ai[2]}");
                }
                return;
            case State.Throw:
                Stop(p);
                thrown = held - Sticks(p);
                if (pile == 0 && thrown >= (volley + 1) / 2 && Sticks(p) > 0 && !spin)
                {
                    pile = 1;
                    side = -side;
                    Set(State.Cross);
                    return;
                }
                if (thrown >= volley || Sticks(p) == 0 || spin || t > volley * 60 + 30)
                {
                    fuseEnd = clock + StickSim.Fuse;
                    Set(State.Drop);
                    return;
                }
                if (slot < 0 || p.inventory[slot].type != ItemID.Dynamite) slot = Array.FindIndex(p.inventory, 0, 50, it => it.type == ItemID.Dynamite && it.stack > 0);
                if (p.itemAnimation == 0 && slot >= 0) p.selectedItem = slot;
                if (p.selectedItem != slot) return;
                // Straight down: a stick thrown across rolls on for 13-45 tiles (p2: every one of a volley ended at one low spot).
                FightContext.Aim(StickSim.AimPoint(p.Center, MathHelper.PiOver2));
                p.controlUseItem = p.itemAnimation == 0 && (t & 1) == 0;
                return;
            case State.Cross:
                // Over the shaft on a hop, to the stand on its far side.
                float to = CenterX(pit) + side * Stand * 16f - p.Center.X;
                p.controlUseItem = false;
                p.controlRight = to > 6f;
                p.controlLeft = to < -6f;
                p.controlJump = Math.Abs(dx) < 56f && Math.Abs(dx) > 16f && Navigator.Grounded(p) || p.jump > 0;
                if (Math.Abs(to) <= 12f && Navigator.Grounded(p)) Set(State.Throw);
                else if (inShaft || t > 150) Set(State.Drop);
                return;
            case State.Drop:
                p.controlJump = false;
                p.controlUseItem = false;
                p.controlLeft = dx > 6f;
                p.controlRight = dx < -6f;
                if (inShaft && Navigator.Grounded(p)) Set(State.Wait);
                else if (t > 300) Set(State.Free);
                return;
            case State.Wait:
                // Still at the foot; the plan's bow may go on shooting up at the head.
                p.controlLeft = p.controlRight = p.controlJump = false;
                if (clock > fuseEnd + 12 + volley * 40 || spin)
                {
                    volleys++;
                    Set(State.Climb);
                }
                return;
            case State.Climb:
                bool grounded = Navigator.Grounded(p);
                p.controlJump = Bottles.Climb(grounded, p.jump, t % 3 == 0, Bottles.Used(p), Bottles.Of(p).Length);
                bool above = p.Bottom.Y / 16f < pit.Y + 0.5f;
                p.controlRight = above && side > 0;
                p.controlLeft = above && side < 0;
                if (above && grounded || t > 240) Set(State.Free);
                // Back at the foot with the climb spent: the plan's Escape is off here, so a second try.
                else if (grounded && t > 60 && !above) t = 0;
                return;
        }
    }

    private void Set(State s)
    {
        Trace.Line($"pit {state} -> {s} after {t} ticks, clock {clock}, thrown {thrown}, pilot {Main.LocalPlayer.Center / 16f} life {Main.LocalPlayer.statLife}");
        state = s;
        t = 0;
    }

    private static void Stop(Player p)
    {
        p.controlLeft = p.controlRight = p.controlJump = p.controlDown = false;
        p.controlUseItem = false;
    }
}


/// <summary>
/// Skeletron by piles in small holes (tactic "sk:...,holes<n>"), the kernel side of the WR's two pits. Dug before the summon (SkPitTask with a gap): a
/// stand shaft and a 2x2 hole `Gap` columns either side of it. A volley: down into a hole, n sticks straight down at the feet (the hole's walls stop
/// the roll, 13-45 tiles on open ground), out, and down the stand. From its foot the hovering head's center, 220 px over the pilot's, is ~6 rows
/// over the ground, inside a pile's box 10 columns off (reach 11 rows, 10.3 columns); the pilot, 10 columns off, is out of it (8.5). Sticks leave the
/// hand 40 ticks apart, so a pile goes off in a train of 40-tick steps, past the head's immunity after a hit. Each hole is good for one volley: its
/// crater takes the next pile out of reach. The spin belongs to the plan.
/// </summary>
internal sealed class SkeletronHoles(int volley)
{
    public const int Gap = 10;
    private enum State { Free, ToHole, Throw, ToStand, Wait, Climb }

    /// <summary>Hover clock (ai[2], 0..800) after which no volley starts.</summary>
    private const int LastStart = 560;

    private State state;
    private int t, clock, thrown, held, slot = -1, before, fuseEnd, volleys, side = 1, lastHp;
    public int Volleys => volleys;

    /// <summary>Stand of the volley under way or next; two volleys a stand.</summary>
    private static Point? StandOf(int v) => v / 2 < Campaign.SkPitTask.Pits.Count ? Campaign.SkPitTask.Pits[v / 2] : null;

    private static int Sticks(Player p) => Bag.Count(p, ItemID.Dynamite);

    /// <summary>The script holds fire while sticks and holes are left, so the damage is theirs.</summary>
    public bool Holds(Player p) => StandOf(volleys) != null && Sticks(p) > 0;

    public float? GoalX(Player p, NPC head)
    {
        if (StandOf(volleys) is not Point s || state != State.Free || head.ai[1] != 0f || Sticks(p) == 0) return null;
        return (s.X + 5) * 16f;
    }

    public void After(Player p, NPC head)
    {
        clock++;
        if (head == null || head.type != NPCID.SkeletronHead) return;
        t++;
        foreach (Projectile pr in Main.projectile)
            if (pr.active && pr.type == ProjectileID.Dynamite && pr.owner == p.whoAmI && pr.timeLeft == 3)
                Trace.Line($"hole blast at {pr.Center / 16f} {state} pilot d {(p.Center - pr.Center) / 16f} head d {(head.Center - pr.Center) / 16f} head hp {head.life} was {lastHp} clock {head.ai[2]} spin {head.ai[1]} fight {clock}");
        lastHp = head.life;
        if (StandOf(Math.Min(volleys, 99)) is not Point stand && state == State.Free) return;
        Point st = StandOf(volleys) ?? StandOf(volleys - 1) ?? default;
        Point hole = Campaign.SkPitTask.Hole(st, side, Gap);
        bool spin = head.ai[1] != 0f;
        if (state != State.Throw && p.HeldItem.type == ItemID.Dynamite)
        {
            p.controlUseItem = false;
            if (p.itemAnimation == 0) p.selectedItem = before;
        }
        float toHole = (hole.X + 1) * 16f - p.Center.X, toStand = (st.X + 1) * 16f - p.Center.X;
        bool inStand = Math.Abs(toStand) < 20f && p.Bottom.Y / 16f > st.Y + 3f;
        bool grounded = Navigator.Grounded(p);
        switch (state)
        {
            case State.Free:
                if (inStand) { Set(State.Climb); return; }
                if (!spin && head.ai[2] <= LastStart && Sticks(p) > 0 && Math.Abs(head.Center.X - p.Center.X) < 240f && Math.Abs(toStand) < 240f)
                {
                    side = volleys % 2 == 0 ? 1 : -1;
                    before = p.selectedItem;
                    Trace.Line($"hole volley {volleys + 1}: pilot {p.Center / 16f} head {head.Center / 16f} hp {head.life} clock {head.ai[2]} fight {clock} life {p.statLife}");
                    Set(State.ToHole);
                }
                return;
            case State.ToHole:
                Stop(p);
                p.controlRight = toHole > 3f;
                p.controlLeft = toHole < -3f;
                if (Math.Abs(toHole) < 10f && grounded && t > 8)
                {
                    thrown = 0;
                    held = Sticks(p);
                    Set(State.Throw);
                }
                else if (t > 240 || spin) Set(State.Free);
                return;
            case State.Throw:
                Stop(p);
                thrown = held - Sticks(p);
                if (thrown >= volley || Sticks(p) == 0 || t > volley * 60 + 30)
                {
                    fuseEnd = clock + StickSim.Fuse - (thrown - 1) * 40;
                    Set(State.ToStand);
                    return;
                }
                if (slot < 0 || p.inventory[slot].type != ItemID.Dynamite) slot = Array.FindIndex(p.inventory, 0, 50, it => it.type == ItemID.Dynamite && it.stack > 0);
                if (p.itemAnimation == 0 && slot >= 0) p.selectedItem = slot;
                if (p.selectedItem != slot) return;
                FightContext.Aim(StickSim.AimPoint(p.Center, MathHelper.PiOver2));
                p.controlUseItem = p.itemAnimation == 0 && (t & 1) == 0;
                return;
            case State.ToStand:
                Stop(p);
                p.controlRight = toStand > 3f;
                p.controlLeft = toStand < -3f;
                p.controlJump = Math.Abs(toHole) < 40f && (grounded || p.jump > 0);
                if (inStand && grounded) Set(State.Wait);
                else if (t > 200) { volleys++; Set(State.Free); }
                return;
            case State.Wait:
                Stop(p);
                if (clock > fuseEnd + volley * 40 + 12 || spin)
                {
                    volleys++;
                    Set(State.Climb);
                }
                return;
            case State.Climb:
                p.controlJump = Bottles.Climb(grounded, p.jump, t % 3 == 0, Bottles.Used(p), Bottles.Of(p).Length);
                bool above = p.Bottom.Y / 16f < st.Y + 0.5f;
                p.controlRight = above;
                if (above && grounded || t > 240) Set(State.Free);
                else if (grounded && t > 60 && !above) t = 0;
                return;
        }
    }

    private void Set(State s)
    {
        Trace.Line($"hole {state} -> {s} after {t} ticks, fight {clock}, thrown {thrown}, pilot {Main.LocalPlayer.Center / 16f} life {Main.LocalPlayer.statLife}");
        state = s;
        t = 0;
    }

    private static void Stop(Player p)
    {
        p.controlLeft = p.controlRight = p.controlJump = p.controlDown = false;
        p.controlUseItem = false;
    }
}

/// <summary>
/// The WR's script on brick (tactic "sk:...,perch<n>"; docs/kb/wr_runs/skeletron_trace/multi_run.md). A blast cannot break dungeon tiles (Projectile.CanExplodeTile), so
/// a pile on brick stays where it was thrown and goes off whole, one stick every 40 ticks; in dirt the first blast's crater drops or rolls the rest out
/// of reach (holes: 4 of 99 blasts had the head in the box). The perch is any brick top 10-18 rows over a floor, beside a free column: up on a jump and the bottle, n
/// sticks at the feet, off and down the column. The head follows, ~220 px over the pilot, so it parks in the pile's box (11 rows) with the pilot out of it (9),
/// as the 5 s fuses end. The same perch serves every volley. The spin belongs to the plan.
/// </summary>
internal sealed class SkeletronPerch(int volley)
{
    private enum State { Walk, Up, Throw, Off, Wait }

    /// <summary>Hover clock (ai[2], 0..800) after which no volley starts. Volleys in the spin too cost the fight: pg4 lasted 107 s, ph4 and pi4 20-46 s.</summary>
    private const int LastStart = 640;

    private State state;
    private int t, clock, thrown, held, slot = -1, before, fuseEnd, volleys;
    private int perchX = -1, perchY, column, floor;
    private bool looked;
    private readonly List<(int X, int Y, int Column, int Floor)> perches = [];

    private static int Sticks(Player p) => Bag.Count(p, ItemID.Dynamite);

    public bool Holds(Player p) => perchX >= 0 && Sticks(p) > 0;

    /// <summary>The column's foot; a low perch's sticks reach the pilot there, so while they burn the goal is 10 columns out (the head's box still reaches a hover over it).</summary>
    public float? GoalX(Player p, NPC head)
    {
        if (perchX < 0 || head.ai[1] != 0f || state is not (State.Walk or State.Wait)) return null;
        if (state == State.Wait && floor - perchY < 10) return (perchX + 1 + Math.Sign(column - perchX) * 10) * 16f;
        // On the perch's level (a slab's edge): to its top; under it: to the column's foot.
        if (Sticks(p) == 0) return null;
        return Math.Abs(p.Bottom.Y / 16f - perchY) < 3f ? (perchX + 1) * 16f : (column + 1) * 16f;
    }

    private static bool Air(int x, int y) => !Navigator.SolidTile(x, y) && Main.tile[x, y].LiquidAmount == 0;

    /// <summary>Brick tops within 60 columns of `from`, each with a free two-wide column beside it down to a floor 3-18 rows below, above the world's surface line; high ones first, then the nearest.</summary>
    private void Find(Point from)
    {
        looked = true;
        var found = new List<(int Rank, int X, int Y, int Column, int Floor)>();
        for (int x = from.X - 60; x <= from.X + 60; x++)
            for (int y = from.Y - 40; y < from.Y + 12; y++)
            {
                if (!Main.tile[x, y].HasTile || !Main.tileDungeon[Main.tile[x, y].TileType] || !Main.tile[x + 1, y].HasTile || !Main.tileDungeon[Main.tile[x + 1, y].TileType]) continue;
                if (!Air(x, y - 1) || !Air(x, y - 2) || !Air(x, y - 3) || !Air(x + 1, y - 1) || !Air(x + 1, y - 2) || !Air(x + 1, y - 3)) continue;
                foreach (int c in new[] { x - 2, x + 2 })
                {
                    int f = y - 3;
                    while (f < y + 20 && Air(c, f) && Air(c + 1, f)) f++;
                    // On the pilot's level: the plan walks there dodging (pj, by navigator to any level: fights of 30-60 s against pg4's 107 s).
                    // Or the slab's own edge, its top on the pilot's level (the Old Man stands on a brick slab 50+ columns wide on the bench seeds): no climb to start.
                    bool edge = Math.Abs(y - from.Y) <= 2 && f - y >= 10;
                    if (f - y is < 3 or > 18 || Math.Abs(f - from.Y) > 4 && !edge || f >= Main.worldSurface || !Navigator.SolidTile(c, f) && !Navigator.SolidTile(c + 1, f)) continue;
                    found.Add(((f - y < 10 ? 1000 : 0) + Math.Abs(c - from.X) + (edge ? Math.Abs(y - from.Y) : Math.Abs(f - from.Y)), x, y, c, f));
                }
            }
        found.Sort();
        foreach (var q in found) perches.Add((q.X, q.Y, q.Column, q.Floor));
        Trace.Line($"perch: {perches.Count} near {from}");
        NextPerch();
    }

    private void NextPerch()
    {
        if (perches.Count == 0)
        {
            perchX = -1;
            return;
        }
        (perchX, perchY, column, floor) = perches[0];
        perches.RemoveAt(0);
        Trace.Line($"perch at {perchX},{perchY} column {column} floor {floor} ({floor - perchY} rows)");
    }

    public void After(Player p, NPC head)
    {
        clock++;
        if (head == null || head.type != NPCID.SkeletronHead) return;
        if (!looked) Find(new Point((int)(p.Center.X / 16f), (int)(p.Bottom.Y / 16f)));
        if (perchX < 0) return;
        t++;
        foreach (Projectile pr in Main.projectile)
            if (pr.active && pr.type == ProjectileID.Dynamite && pr.owner == p.whoAmI && pr.timeLeft == 3)
                Trace.Line($"hole blast at {pr.Center / 16f} {state} pilot d {(p.Center - pr.Center) / 16f} head d {(head.Center - pr.Center) / 16f} head hp {head.life} was {head.life} clock {head.ai[2]} spin {head.ai[1]} fight {clock}");
        bool spin = head.ai[1] != 0f, grounded = Navigator.Grounded(p);
        // The WR drinks at ~20; a volley's climb can cost 40.
        if (p.statLife <= 40 && p.potionDelay == 0 && !p.HasBuff(BuffID.PotionSickness)) p.QuickHeal();
        if (state != State.Throw && p.HeldItem.type == ItemID.Dynamite)
        {
            p.controlUseItem = false;
            if (p.itemAnimation == 0) p.selectedItem = before;
        }
        float toCol = (column + 1) * 16f - p.Center.X, toPerch = (perchX + 1) * 16f - p.Center.X;
        switch (state)
        {
            case State.Walk:
                if (Sticks(p) == 0 || spin) return;
                // Already on the perch (the slab's edge): straight to the throw.
                if (grounded && Math.Abs(p.Bottom.Y / 16f - perchY) < 1f && Math.Abs(toPerch) < 24f && head.ai[2] <= LastStart && Math.Abs(head.Center.X - p.Center.X) < 200f)
                {
                    before = p.selectedItem;
                    thrown = 0;
                    held = Sticks(p);
                    Trace.Line($"hole volley {volleys + 1} from the top: pilot {p.Center / 16f} head {head.Center / 16f} hp {head.life} clock {head.ai[2]} fight {clock} life {p.statLife}");
                    Set(State.Throw);
                    return;
                }
                if (!(grounded && Math.Abs(toCol) < 24f && Math.Abs(p.Bottom.Y / 16f - floor) <= 2f)) return;
                if (head.ai[2] <= LastStart && Math.Abs(head.Center.X - p.Center.X) < 200f)
                {
                    before = p.selectedItem;
                    Trace.Line($"hole volley {volleys + 1}: pilot {p.Center / 16f} head {head.Center / 16f} hp {head.life} clock {head.ai[2]} fight {clock} life {p.statLife}");
                    Set(State.Up);
                }
                return;
            case State.Up:
                Stop(p);
                p.controlJump = Bottles.Climb(grounded, p.jump, t % 3 == 0, Bottles.Used(p), Bottles.Of(p).Length);
                float steer = p.Bottom.Y / 16f < perchY - 0.2f ? toPerch : toCol;
                p.controlRight = steer > 4f;
                p.controlLeft = steer < -4f;
                if (grounded && t > 10 && Math.Abs(p.Bottom.Y / 16f - perchY) < 1f)
                {
                    thrown = 0;
                    held = Sticks(p);
                    Set(State.Throw);
                }
                else if (t > 200 || grounded && t > 60) Set(State.Walk);
                return;
            case State.Throw:
                Stop(p);
                thrown = held - Sticks(p);
                if (thrown >= volley || Sticks(p) == 0 || t > volley * 60 + 30)
                {
                    fuseEnd = clock + StickSim.Fuse - (thrown - 1) * 40;
                    Set(State.Off);
                    return;
                }
                if (slot < 0 || p.inventory[slot].type != ItemID.Dynamite) slot = Array.FindIndex(p.inventory, 0, 50, it => it.type == ItemID.Dynamite && it.stack > 0);
                if (p.itemAnimation == 0 && slot >= 0) p.selectedItem = slot;
                if (p.selectedItem != slot) return;
                FightContext.Aim(StickSim.AimPoint(p.Center, MathHelper.PiOver2));
                p.controlUseItem = p.itemAnimation == 0 && (t & 1) == 0;
                return;
            case State.Off:
                Stop(p);
                p.controlRight = toCol > 4f;
                p.controlLeft = toCol < -4f;
                if (grounded && p.Bottom.Y / 16f > perchY + 1.5f || t > 200)
                {
                    volleys++;
                    Trace.Line($"hole down: pilot {p.Center / 16f} head {head.Center / 16f} after {t} ticks, life {p.statLife}");
                    Set(State.Wait);
                }
                return;
            case State.Wait:
                if (clock > fuseEnd + volley * 40 + 12 || spin) Set(State.Walk);
                return;
        }
    }

    private void Set(State s)
    {
        Trace.Line($"hole {state} -> {s} after {t} ticks, fight {clock}, thrown {thrown}, pilot {Main.LocalPlayer.Center / 16f} life {Main.LocalPlayer.statLife}");
        state = s;
        t = 0;
    }

    private static void Stop(Player p)
    {
        p.controlLeft = p.controlRight = p.controlJump = p.controlDown = false;
        p.controlUseItem = false;
    }
}

/// <summary>
/// The 46:32 run's niche on brick (tactic "sk:...,niche<n>"; multi_run.md section 8). A pile resting 4 rows over the pilot's center is in the box of a head hovering right over
/// the pilot (13.75 rows up, reach 11), so the pilot never has to go under it: no climb back through the parked head (perch: half the climbs failed, 25 a touch). A notch of
/// two bricks in a dungeon wall, its floor 5 rows over the pilot's, mined in the head's approach (above the surface line any pick cuts brick, at half rate). Against the wall,
/// n sticks up into it, 10 columns out (pilot's reach 8.5, the head's 10.3) until the last has gone off, and back. The notch's brick floor does not break.
/// </summary>
internal sealed class SkeletronNiche(int volley)
{
    private enum State { Walk, Mine, Throw, Away }

    private const int Base = 5, Out = 11;

    private State state;
    private int t, clock, thrown, held, slot = -1, before, fuseEnd, volleys, side;
    private int column = -1, floor;
    private bool looked, going;
    private readonly Navigator nav = new();
    private readonly List<(int Column, int Floor, int Side)> sites = [];

    private static int Sticks(Player p) => Bag.Count(p, ItemID.Dynamite);

    public bool Holds(Player p) => column >= 0 && Sticks(p) > 0;

    public float? GoalX(Player p, NPC head) => column >= 0 && state == State.Away ? (column - side * Out + 0.5f) * 16f : null;

    private static bool Air(int x, int y) => !Navigator.SolidTile(x, y) && Main.tile[x, y].LiquidAmount == 0;

    private static bool Brick(int x, int y) => Main.tile[x, y].HasTile && Main.tileDungeon[Main.tile[x, y].TileType];

    /// <summary>Floor cells with a brick wall beside them and 12 columns of clear floor out the other way, above the surface line, nearest first.</summary>
    private void Find(Point from)
    {
        looked = true;
        var found = new List<(int Rank, int Column, int Floor, int Side)>();
        for (int c = from.X - 60; c <= from.X + 60; c++)
            for (int f = from.Y - 24; f < from.Y + 14; f++)
            {
                if (!Navigator.SolidTile(c, f) || !Air(c, f - 1) || !Air(c, f - 2) || !Air(c, f - 3) || f >= Main.worldSurface) continue;
                foreach (int s in new[] { -1, 1 })
                {
                    int x = c + s;
                    if (!Brick(x, f - Base) || !Brick(x, f - Base - 3) || !Brick(x + s, f - Base - 1) || !Brick(x + s, f - Base - 2)) continue;
                    if (!Air(c, f - Base - 1) || !Air(c, f - Base - 2)) continue;
                    bool clear = true;
                    for (int d = 1; d <= 12 && clear; d++) clear = Air(c - s * d, f - 1) && Air(c - s * d, f - 2) && (Navigator.SolidTile(c - s * d, f) || Navigator.SolidTile(c - s * d, f + 1));
                    if (clear) found.Add((Math.Abs(c - from.X) + 2 * Math.Abs(f - from.Y), c, f, s));
                }
            }
        found.Sort();
        foreach (var q in found) sites.Add((q.Column, q.Floor, q.Side));
        Trace.Line($"niche: {sites.Count} near {from}");
        NextSite();
    }

    private void NextSite()
    {
        going = false;
        if (sites.Count == 0)
        {
            column = -1;
            return;
        }
        (column, floor, side) = sites[0];
        sites.RemoveAt(0);
        Trace.Line($"niche at column {column} floor {floor} side {side}");
    }

    public void After(Player p, NPC head)
    {
        clock++;
        if (head == null || head.type != NPCID.SkeletronHead) return;
        if (!looked) Find(new Point((int)(p.Center.X / 16f), (int)(p.Bottom.Y / 16f)));
        if (column < 0) return;
        t++;
        foreach (Projectile pr in Main.projectile)
            if (pr.active && pr.type == ProjectileID.Dynamite && pr.owner == p.whoAmI && pr.timeLeft == 3)
                Trace.Line($"hole blast at {pr.Center / 16f} {state} pilot d {(p.Center - pr.Center) / 16f} head d {(head.Center - pr.Center) / 16f} head hp {head.life} was {head.life} clock {head.ai[2]} spin {head.ai[1]} fight {clock}");
        bool grounded = Navigator.Grounded(p);
        if (p.statLife <= 40 && p.potionDelay == 0 && !p.HasBuff(BuffID.PotionSickness)) p.QuickHeal();
        if (state != State.Throw && state != State.Mine && p.HeldItem.type == ItemID.Dynamite)
        {
            p.controlUseItem = false;
            if (p.itemAnimation == 0) p.selectedItem = before;
        }
        int nx = column + side;
        Point low = new(nx, floor - Base - 1), high = new(nx, floor - Base - 2);
        float toCol = (column + 0.5f) * 16f - p.Center.X;
        switch (state)
        {
            case State.Walk:
                if (Sticks(p) == 0) return;
                if (!(grounded && Math.Abs(toCol) < 14f && Math.Abs(p.Bottom.Y / 16f - floor) <= 1.5f))
                {
                    if (!going) nav.SetGoal(new BoxGoal(column, floor - 1, column, floor - 1));
                    going = true;
                    nav.Control(p);
                    if (nav.Failure != null)
                    {
                        Trace.Line($"niche: no way to column {column} floor {floor}: {nav.Failure}");
                        NextSite();
                    }
                    return;
                }
                going = false;
                before = p.selectedItem;
                Trace.Line($"hole volley {volleys + 1}: pilot {p.Center / 16f} head {head.Center / 16f} hp {head.life} clock {head.ai[2]} fight {clock} life {p.statLife}");
                Set(Main.tile[low.X, low.Y].HasTile || Main.tile[high.X, high.Y].HasTile ? State.Mine : State.Throw);
                thrown = 0;
                held = Sticks(p);
                return;
            case State.Mine:
                // Reach is 4 rows: the notch is cut on the hop (nk: 107 of 116 stood under it, "would not cut"), held to the wall against the hands' knocks.
                Stop(p);
                p.controlRight = side > 0 ? true : toCol > 8f;
                p.controlLeft = side < 0 ? true : toCol < -8f;
                p.controlJump = grounded || p.jump > 0;
                Point cell = Main.tile[low.X, low.Y].HasTile ? low : high;
                if (!Main.tile[cell.X, cell.Y].HasTile)
                {
                    Set(State.Throw);
                    return;
                }
                if (t > 600)
                {
                    Trace.Line($"niche: brick at {cell} would not cut");
                    NextSite();
                    Set(State.Walk);
                    return;
                }
                int pick = Array.FindIndex(p.inventory, 0, 50, it => it.pick > 0);
                if (pick < 0)
                {
                    Set(State.Throw);
                    return;
                }
                if (p.itemAnimation == 0) p.selectedItem = pick;
                if (p.selectedItem != pick) return;
                Navigator.Aim(cell);
                p.controlUseItem = true;
                return;
            case State.Throw:
                if (p.HeldItem.pick > 0 && p.itemAnimation != 0) return;
                Stop(p);
                p.controlRight = side > 0;
                p.controlLeft = side < 0;
                thrown = held - Sticks(p);
                if (thrown >= volley || Sticks(p) == 0 || t > volley * 60 + 30)
                {
                    fuseEnd = clock + StickSim.Fuse - (thrown - 1) * 40;
                    volleys++;
                    Set(State.Away);
                    return;
                }
                if (slot < 0 || p.inventory[slot].type != ItemID.Dynamite) slot = Array.FindIndex(p.inventory, 0, 50, it => it.type == ItemID.Dynamite && it.stack > 0);
                if (p.itemAnimation == 0 && slot >= 0) p.selectedItem = slot;
                if (p.selectedItem != slot) return;
                FightContext.Aim(StickSim.AimPoint(p.Center, -MathHelper.PiOver2 + side * 0.2f));
                p.controlUseItem = p.itemAnimation == 0 && (t & 1) == 0;
                return;
            case State.Away:
                // Out at a run first; once clear, the plan holds the spot and dodges.
                if (t < 60)
                {
                    Stop(p);
                    p.controlRight = side < 0;
                    p.controlLeft = side > 0;
                }
                if (clock > fuseEnd + volley * 40 + 12) Set(State.Walk);
                return;
        }
    }

    private void Set(State s)
    {
        Trace.Line($"hole {state} -> {s} after {t} ticks, fight {clock}, thrown {thrown}, pilot {Main.LocalPlayer.Center / 16f} life {Main.LocalPlayer.statLife}");
        state = s;
        t = 0;
    }

    private static void Stop(Player p)
    {
        p.controlLeft = p.controlRight = p.controlJump = p.controlDown = false;
        p.controlUseItem = false;
    }
}

/// <summary>
/// Skeletron on the brick floor (tactic "sk:...,floor<n>"): no climb, no perch. The hovering head's center is ~230 px over a floor stick, 60 px out of its box, so floor sticks only reach
/// the head in the spin, when it comes down at the pilot. A rollout of AI_011 (scratch corr.py, 7 of 7 in box, none on the pilot): n sticks at the feet from hover clock 560-680, whole
/// on brick, then 9-10 columns aside: the head, 1.5 px/tick in the spin, sinks into the pile's box and stays in it (10.3 columns) with the pilot out of it (8.5).
/// </summary>
internal sealed class SkeletronFloor(int volley)
{
    private enum State { Walk, Throw, Away }

    private const int FirstClock = 560, LastClock = 600, Aside = 11, Far = 13;

    private State state;
    private int t, clock, thrown, held, slot = -1, before, fuseEnd, volleys;
    private int column = -1, floor, dir;
    private bool crossed;
    private bool looked;

    private static int Sticks(Player p) => Bag.Count(p, ItemID.Dynamite);

    public bool Holds(Player p) => column >= 0 && Sticks(p) > 0;

    public float? GoalX(Player p, NPC head)
    {
        if (column < 0 || Sticks(p) == 0 && state == State.Walk) return null;
        if (state == State.Away) return (column + 0.5f + (crossed ? -dir * Far : dir * Aside)) * 16f;
        // The spin too: the plan's own kite ran the pilot off cliffs 45-100 columns out (fm: 80 of 87 falls in this state).
        return state == State.Walk ? (column + 0.5f + (head.ai[1] != 0f ? dir * Aside : 0)) * 16f : null;
    }

    private static bool Air(int x, int y) => !Navigator.SolidTile(x, y) && Main.tile[x, y].LiquidAmount == 0;

    private static bool Brick(int x, int y) => Main.tile[x, y].HasTile && Main.tileDungeon[Main.tile[x, y].TileType];

    /// <summary>The nearest flat brick on the pilot's level with 12 columns of walkable floor one way, above the surface line.</summary>
    private void Find(Point from)
    {
        looked = true;
        for (int d = 0; d <= 60; d++)
            foreach (int sgn in new[] { 1, -1 })
            {
                int c = from.X + sgn * d;
                for (int f = from.Y - 4; f <= from.Y + 4; f++)
                {
                    if (f >= Main.worldSurface || !Brick(c - 1, f) || !Brick(c, f) || !Brick(c + 1, f) || !Air(c, f - 1) || !Air(c, f - 2) || !Air(c, f - 3)) continue;
                    foreach (int s in new[] { 1, -1 })
                    {
                        bool clear = true;
                        for (int k = -15; k <= 12 && clear; k++) clear = k == 0 || Air(c + s * k, f - 1) && Air(c + s * k, f - 2) && (Navigator.SolidTile(c + s * k, f) || Navigator.SolidTile(c + s * k, f + 1));
                        if (!clear) continue;
                        (column, floor, dir) = (c, f, s);
                        Trace.Line($"floor at column {c} row {f} away {s}, {d} columns from {from}");
                        return;
                    }
                }
            }
        Trace.Line($"floor: none near {from}");
    }

    public void After(Player p, NPC head)
    {
        clock++;
        if (head == null || head.type != NPCID.SkeletronHead) return;
        if (!looked) Find(new Point((int)(p.Center.X / 16f), (int)(p.Bottom.Y / 16f)));
        if (column < 0) return;
        t++;
        foreach (Projectile pr in Main.projectile)
            if (pr.active && pr.type == ProjectileID.Dynamite && pr.owner == p.whoAmI && pr.timeLeft == 3)
                Trace.Line($"hole blast at {pr.Center / 16f} {state} pilot d {(p.Center - pr.Center) / 16f} head d {(head.Center - pr.Center) / 16f} head hp {head.life} was {head.life} clock {head.ai[2]} spin {head.ai[1]} fight {clock}");
        if (p.statLife <= 40 && p.potionDelay == 0 && !p.HasBuff(BuffID.PotionSickness)) p.QuickHeal();
        if (state != State.Throw && p.HeldItem.type == ItemID.Dynamite)
        {
            p.controlUseItem = false;
            if (p.itemAnimation == 0) p.selectedItem = before;
        }
        if (state == State.Walk && Math.Abs(p.Center.X - (column + 0.5f) * 16f) > 30 * 16f)
        {
            bool east = p.Center.X > (column + 0.5f) * 16f;
            p.controlLeft = east;
            p.controlRight = !east;
        }
        switch (state)
        {
            case State.Walk:
                float toCol = (column + 0.5f) * 16f - p.Center.X;
                if (Sticks(p) > 0 && head.ai[1] == 0f && head.ai[2] is >= FirstClock and <= LastClock && Navigator.Grounded(p) && Math.Abs(toCol) < 32f && Math.Abs(p.Bottom.Y / 16f - floor) <= 1.5f)
                {
                    before = p.selectedItem;
                    thrown = 0;
                    held = Sticks(p);
                    Trace.Line($"hole volley {volleys + 1}: pilot {p.Center / 16f} head {head.Center / 16f} hp {head.life} clock {head.ai[2]} fight {clock} life {p.statLife}");
                    Set(State.Throw);
                }
                return;
            case State.Throw:
                Stop(p);
                thrown = held - Sticks(p);
                // Out before the first fuse ends, whatever the count.
                if (thrown >= volley || Sticks(p) == 0 || t > 260)
                {
                    fuseEnd = clock + StickSim.Fuse - (thrown - 1) * 40;
                    volleys++;
                    Set(State.Away);
                    return;
                }
                if (slot < 0 || p.inventory[slot].type != ItemID.Dynamite) slot = Array.FindIndex(p.inventory, 0, 50, it => it.type == ItemID.Dynamite && it.stack > 0);
                if (p.itemAnimation == 0 && slot >= 0) p.selectedItem = slot;
                if (p.selectedItem != slot) return;
                FightContext.Aim(StickSim.AimPoint(p.Center, MathHelper.PiOver2));
                p.controlUseItem = p.itemAnimation == 0 && (t & 1) == 0;
                return;
            case State.Away:
                // The rollout's plan (scripts/skeletron_floor_rollout.py, 5 of 5 in box, no touch): aside through the hover, across to the far side at full run as
                // the spin starts (the diving head passes over the pile after the pilot, the first fuse ~60 ticks later), there till the last blast, then away.
                float target = (column + 0.5f + (crossed ? -dir * Far : dir * Aside)) * 16f;
                if (!crossed && head.ai[1] != 0f) crossed = true;
                if (t < 60 || crossed && Math.Abs(target - p.Center.X) > 24f && clock <= fuseEnd)
                {
                    Stop(p);
                    p.controlRight = target > p.Center.X;
                    p.controlLeft = target < p.Center.X;
                }
                if (clock > fuseEnd + volley * 40 + 12)
                {
                    crossed = false;
                    Set(State.Walk);
                }
                return;
        }
    }

    private void Set(State s)
    {
        Trace.Line($"hole {state} -> {s} after {t} ticks, fight {clock}, thrown {thrown}, pilot {Main.LocalPlayer.Center / 16f} life {Main.LocalPlayer.statLife}");
        state = s;
        t = 0;
    }

    private static void Stop(Player p)
    {
        p.controlLeft = p.controlRight = p.controlJump = p.controlDown = false;
        p.controlUseItem = false;
    }
}

/// <summary>
/// The user's two holes, on brick (tactic "sk:...,lip<n>"): a shaft dug in the dirt beside the dungeon's brick floor before the summon (SkPitTask, target "brick"), the pile on the
/// brick at its lip, where no blast cuts (Projectile.CanExplodeTile), the pilot at the shaft's foot `depth` rows down: out of the pile's reach (9.2 rows), the hovering head
/// (13.75 rows over the pilot) inside it (11 rows). The chase rollout's window (scratch chase.py: perch 14-18 rows, 7 of 8 in box, 2 touches) without a climb up: the climb is out
/// of a shaft, straight up on the bottle. One volley a hover.
/// </summary>
internal sealed class SkeletronLip(int volley)
{
    private enum State { Walk, Throw, Drop, Wait, Climb }

    private const int LastStart = 640;

    private State state;
    private int t, clock, thrown, held, slot = -1, before, fuseEnd, volleys;

    private static Point? Pit => Campaign.SkPitTask.Pits.Count > 0 ? Campaign.SkPitTask.Pits[0] : null;

    private static int Sticks(Player p) => Bag.Count(p, ItemID.Dynamite);

    public bool Holds(Player p) => Pit != null && Sticks(p) > 0;

    private static float StandX(Point pit) => (pit.X + 1 + Campaign.SkPitTask.BrickSide(pit) * 2.5f) * 16f;

    public float? GoalX(Player p, NPC head) => Pit is Point pit && Sticks(p) > 0 && state == State.Walk && head.ai[1] == 0f ? StandX(pit) : null;

    public void After(Player p, NPC head)
    {
        clock++;
        if (Pit is not Point pit || head == null || head.type != NPCID.SkeletronHead || Campaign.SkPitTask.BrickSide(pit) == 0) return;
        t++;
        foreach (Projectile pr in Main.projectile)
            if (pr.active && pr.type == ProjectileID.Dynamite && pr.owner == p.whoAmI && pr.timeLeft == 3)
                Trace.Line($"hole blast at {pr.Center / 16f} {state} pilot d {(p.Center - pr.Center) / 16f} head d {(head.Center - pr.Center) / 16f} head hp {head.life} was {head.life} clock {head.ai[2]} spin {head.ai[1]} fight {clock}");
        if (p.statLife <= 40 && p.potionDelay == 0 && !p.HasBuff(BuffID.PotionSickness)) p.QuickHeal();
        if (state != State.Throw && p.HeldItem.type == ItemID.Dynamite)
        {
            p.controlUseItem = false;
            if (p.itemAnimation == 0) p.selectedItem = before;
        }
        bool spin = head.ai[1] != 0f, grounded = Navigator.Grounded(p);
        float mid = (pit.X + 1) * 16f, toStand = StandX(pit) - p.Center.X;
        bool inShaft = Math.Abs(p.Center.X - mid) < 20f && p.Bottom.Y / 16f > pit.Y + 3f;
        int side = Campaign.SkPitTask.BrickSide(pit);
        switch (state)
        {
            case State.Walk:
                if (inShaft) { Set(State.Climb); return; }
                if (!spin && Sticks(p) > 0 && head.ai[2] <= LastStart && grounded && Math.Abs(toStand) < 10f && Math.Abs(head.Center.X - p.Center.X) < 200f)
                {
                    before = p.selectedItem;
                    thrown = 0;
                    held = Sticks(p);
                    Trace.Line($"hole volley {volleys + 1}: pilot {p.Center / 16f} head {head.Center / 16f} hp {head.life} clock {head.ai[2]} fight {clock} life {p.statLife}");
                    Set(State.Throw);
                }
                return;
            case State.Throw:
                Stop(p);
                thrown = held - Sticks(p);
                if (thrown >= volley || Sticks(p) == 0 || t > volley * 60 + 30)
                {
                    fuseEnd = clock + StickSim.Fuse - (thrown - 1) * 40;
                    volleys++;
                    Set(State.Drop);
                    return;
                }
                if (slot < 0 || p.inventory[slot].type != ItemID.Dynamite) slot = Array.FindIndex(p.inventory, 0, 50, it => it.type == ItemID.Dynamite && it.stack > 0);
                if (p.itemAnimation == 0 && slot >= 0) p.selectedItem = slot;
                if (p.selectedItem != slot) return;
                FightContext.Aim(StickSim.AimPoint(p.Center, MathHelper.PiOver2));
                p.controlUseItem = p.itemAnimation == 0 && (t & 1) == 0;
                return;
            case State.Drop:
                Stop(p);
                p.controlRight = mid - p.Center.X > 3f;
                p.controlLeft = mid - p.Center.X < -3f;
                if (inShaft && grounded) Set(State.Wait);
                else if (t > 120) Set(State.Walk);
                return;
            case State.Wait:
                Stop(p);
                if (clock > fuseEnd + volley * 40 + 12) Set(State.Climb);
                return;
            case State.Climb:
                Stop(p);
                p.controlJump = Bottles.Climb(grounded, p.jump, t % 3 == 0, Bottles.Used(p), Bottles.Of(p).Length);
                bool above = p.Bottom.Y / 16f < pit.Y + 0.5f;
                p.controlRight = above && side > 0;
                p.controlLeft = above && side < 0;
                if (above && grounded || t > 240) Set(State.Walk);
                else if (grounded && t > 60 && !above) t = 0;
                return;
        }
    }

    private void Set(State s)
    {
        Trace.Line($"hole {state} -> {s} after {t} ticks, fight {clock}, thrown {thrown}, pilot {Main.LocalPlayer.Center / 16f} life {Main.LocalPlayer.statLife}");
        state = s;
        t = 0;
    }

    private static void Stop(Player p)
    {
        p.controlLeft = p.controlRight = p.controlJump = p.controlDown = false;
        p.controlUseItem = false;
    }
}

/// <summary>
/// Skeletron by sticks with no terrain (tactic "sk:...,line<n>"). The hover head's center is 220 px over the pilot's and a stick's box reaches it
/// from 176 px, so a stick on the ground misses the hovering head by 44 px. At the spin (hover clock 800) the head comes down at the pilot, so a
/// stick thrown at clock 530-640 goes off with the head 30-140 ticks into its dive. The line is n sticks straight down, 8 columns apart (a blast
/// breaks the ground within 7 and would drop its neighbour 6 rows). The pilot walks back to its middle and holds, so the head hovers over it, and
/// runs past the far end as the spin starts: the spinning head moves 1.5 px/tick, the first version left it trailing the pilot past the sticks.
/// The plan's bow chips in between, down to HoldFire of the head's life; the rest is left to the sticks and the Grenades (the WR opens with 3).
/// </summary>
internal sealed class SkeletronLine(int count)
{
    private enum State { Free, Lay, Hold, Clear }

    private const int FirstClock = 520, LastClock = 600, Spacing = 8, Away = 10;
    public const float HoldFire = 0.12f;

    private State state;
    private int dir = 1, laid, slot = -1, before, held, t;
    private float nextX;

    public int Lines { get; private set; }

    public static bool Holds(NPC head) => head.life < head.lifeMax * HoldFire;

    private static int Sticks(Player p) => Bag.Count(p, ItemID.Dynamite);

    /// <summary>Where the plan walks while the line goes down. Null: its own goal.</summary>
    public float? GoalX => state == State.Free ? null : nextX;

    private static bool Open(int col, int row) => !Navigator.SolidTile(col, row - 1) && !Navigator.SolidTile(col, row - 2);

    private static int Room(int col, int row, int d)
    {
        int n = 0, y = row;
        for (int k = 1; k <= 40; k++)
        {
            int c = col + k * d, up = y;
            // Steps of up to 2 rows either way count as walkable.
            while (Navigator.SolidTile(c, up - 1) && y - up < 3) up--;
            while (!Navigator.SolidTile(c, up) && up - y < 3) up++;
            if (Math.Abs(up - y) > 2 || !Open(c, up)) break;
            y = up;
            n++;
        }
        return n;
    }

    public void After(Player p, NPC head)
    {
        if (head == null || head.type != NPCID.SkeletronHead) return;
        t++;
        foreach (Projectile pr in Main.projectile)
            if (pr.active && pr.type == ProjectileID.Dynamite && pr.owner == p.whoAmI && pr.timeLeft == 3)
                Trace.Line($"line blast {state} clock {head.ai[1]}/{head.ai[2]} pilot d {(p.Center - pr.Center) / 16f} head d {(head.Center - pr.Center) / 16f} hp {head.life} life {p.statLife}");
        bool spin = head.ai[1] != 0f;
        if (state != State.Lay && p.HeldItem.type == ItemID.Dynamite)
        {
            p.controlUseItem = false;
            if (p.itemAnimation == 0) p.selectedItem = before;
        }
        switch (state)
        {
            case State.Free:
                if (spin || head.ai[2] < FirstClock || head.ai[2] > LastClock || Sticks(p) < 1 || !Navigator.Grounded(p) || Math.Abs(head.Center.X - p.Center.X) > 200f
                    || p.statLife < p.statLifeMax2 * 0.5f) return;
                int col = (int)(p.Center.X / 16f), feet = (int)((p.Bottom.Y + 1f) / 16f);
                int r = Room(col, feet, 1), l = Room(col, feet, -1);
                int need = (count - 1) * Spacing + Away;
                if (Math.Max(l, r) < need) return;
                dir = r >= l ? 1 : -1;
                before = p.selectedItem;
                held = Sticks(p);
                laid = 0;
                nextX = p.Center.X;
                t = 0;
                state = State.Lay;
                Trace.Line($"line {Lines + 1}: at {p.Center / 16f} room {l}/{r} head {head.Center / 16f} hp {head.life} clock {head.ai[2]} life {p.statLife}");
                return;
            case State.Lay:
                laid = held - Sticks(p);
                if (laid >= count || Sticks(p) == 0 || spin || t > 240)
                {
                    Lines++;
                    // Back to the line's middle: the head hovers over the pilot, so it is over the sticks when the spin starts.
                    nextX = lastAt - dir * (laid - 1) * Spacing * 8f;
                    t = 0;
                    state = State.Hold;
                    return;
                }
                nextX = p.Center.X + dir * 48f;
                if (slot < 0 || p.inventory[slot].type != ItemID.Dynamite) slot = Array.FindIndex(p.inventory, 0, 50, it => it.type == ItemID.Dynamite && it.stack > 0);
                if (slot < 0) return;
                // Stick by stick: the next one 8 columns on from the last.
                float gone = Math.Abs(p.Center.X - lastAt);
                if (laid == 0 || gone >= Spacing * 16f)
                {
                    if (p.itemAnimation == 0) p.selectedItem = slot;
                    if (p.selectedItem == slot)
                    {
                        FightContext.Aim(StickSim.AimPoint(p.Center, MathHelper.PiOver2));
                        p.controlUseItem = p.itemAnimation == 0 && p.releaseUseItem;
                        if (p.controlUseItem) lastAt = p.Center.X;
                    }
                }
                else
                {
                    p.controlUseItem = false;
                    if (p.HeldItem.type == ItemID.Dynamite && p.itemAnimation == 0) p.selectedItem = before;
                }
                return;
            case State.Hold:
                if (spin || head.ai[2] >= 775f)
                {
                    nextX = lastAt + dir * (Away + 2) * 16f;
                    t = 0;
                    state = State.Clear;
                }
                return;
            case State.Clear:
                if (t > 160) state = State.Free;
                return;
        }
    }

    private float lastAt;
}
