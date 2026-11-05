using System;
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
