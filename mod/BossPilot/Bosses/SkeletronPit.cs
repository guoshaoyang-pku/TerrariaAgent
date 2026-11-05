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
/// a shaft dug before the summon (SkPitTask) and drops in. Numbers: a stick's 250 px box reaches the head's center from 176 px and the
/// pilot's from 146 px, so 10+ rows of shaft keep the pilot out of the box while the head comes down into it (0.02 px/tick², ~130
/// ticks for 224 px). A blast's tile circle sits 100 px up and left of the stick (StickSim.Crater), so the ground under the pile stays.
/// Out again on a jump and the bottle (~22 rows). One volley a hover; the spin belongs to the plan (kite, bow).
/// </summary>
internal sealed class SkeletronPit(int volley)
{
    private enum State { Free, Throw, Drop, Wait, Climb }

    /// <summary>Hover clock (ai[2], 0..800) after which no volley starts: throws, drop and fuse must end before the spin.</summary>
    private const int LastStart = 400, Stand = 5;

    private State state;
    private int side = 1, t, thrown, slot = -1, held, fuseEnd, volleys, clock;
    public int Volleys => volleys;

    private static Point? Pit => Campaign.SkPitTask.Pit;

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
        bool spin = head.ai[1] != 0f;
        float dx = p.Center.X - CenterX(pit);
        bool inShaft = Math.Abs(dx) < 40f && p.Bottom.Y / 16f > pit.Y + 3f;
        switch (state)
        {
            case State.Free:
                if (inShaft) Set(State.Climb);
                else if (!spin && head.ai[2] <= LastStart && Sticks(p) > 0 && Navigator.Grounded(p) && Math.Abs(p.Center.X - (CenterX(pit) + side * Stand * 16f)) < 20f)
                {
                    thrown = 0;
                    held = Sticks(p);
                    Set(State.Throw);
                    Trace.Line($"pit volley {volleys + 1}: at {p.Center / 16f} head {head.Center / 16f} hp {head.life} clock {head.ai[2]}");
                }
                return;
            case State.Throw:
                Stop(p);
                thrown = held - Sticks(p);
                if (thrown >= volley || Sticks(p) == 0 || spin || t > volley * 60 + 30)
                {
                    fuseEnd = clock + StickSim.Fuse - (thrown > 0 ? 0 : StickSim.Fuse);
                    volleys++;
                    Set(State.Drop);
                    return;
                }
                if (slot < 0 || p.inventory[slot].type != ItemID.Dynamite) slot = Array.FindIndex(p.inventory, 0, 50, it => it.type == ItemID.Dynamite && it.stack > 0);
                if (p.itemAnimation == 0 && slot >= 0) p.selectedItem = slot;
                if (p.selectedItem != slot) return;
                // Low and outward: the sticks lie 3-6 columns further from the shaft than the pilot.
                FightContext.Aim(StickSim.AimPoint(p.Center, side > 0 ? 0.3f : MathHelper.Pi - 0.3f));
                p.controlUseItem = p.itemAnimation == 0 && (t & 1) == 0;
                return;
            case State.Drop:
                p.controlJump = false;
                p.controlUseItem = false;
                p.controlLeft = dx > 6f;
                p.controlRight = dx < -6f;
                if (inShaft && Navigator.Grounded(p)) Set(State.Wait);
                else if (t > 180) Set(State.Free);
                return;
            case State.Wait:
                // Still at the foot; the plan's bow may go on shooting up at the head.
                p.controlLeft = p.controlRight = p.controlJump = false;
                if (clock > fuseEnd + 12 || spin)
                {
                    side = -side;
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
                return;
        }
    }

    private void Set(State s)
    {
        state = s;
        t = 0;
    }

    private static void Stop(Player p)
    {
        p.controlLeft = p.controlRight = p.controlJump = p.controlDown = false;
        p.controlUseItem = false;
    }
}
