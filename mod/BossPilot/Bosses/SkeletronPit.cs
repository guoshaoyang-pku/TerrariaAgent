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
