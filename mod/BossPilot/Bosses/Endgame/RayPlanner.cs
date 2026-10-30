using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace BossPilot.Bosses.Endgame;

/// <summary>
/// Long-horizon escape search against Moon Lord's deathrays (the head's and the True Eyes'). A ray
/// sweeps for 180 ticks after a 180-tick charge-up, so whether a place is safe is settled 100-300
/// ticks before the beam gets there, beyond the main planner's 60-tick horizon. Every 3 ticks this
/// rolls ~220 two-segment input plans 300 ticks forward on the pilot model against the rays alone
/// (live ones, and casts due within the horizon, aimed by the kernel rule at the pilot's predicted
/// position) and the core chase that carries the head, and hands the main planner the safest plan's
/// heading as its goal. A kernel replica of the head ray (docs/master_mode.md section 29) shows that
/// from the chase geometry only the climbing diagonal on the pilot's side escapes it; this search
/// finds that too, and also weighs overlapping rays from the True Eyes. A True Eye stands still while
/// it charges, and its sweep outruns the UFO beyond ~700 px (0.0116 rad/tick), so a plan pays for
/// every pixel past 350 between the pilot and an eye at that eye's cast: a pilot left far from a
/// charging eye by a climb comes back while there is still time (the 300-tick horizon covers a cast
/// and the ~90 ticks its sweep needs to come round).
/// </summary>
public sealed class RayPlanner
{
    public const int Horizon = 300, Sample = 3;
    private static readonly int[] Splits = [15, 45, 90];

    private readonly List<Hazard> hazards = [];
    private readonly List<Shape> shapes = [];
    private readonly HashSet<CastDeathray> casts = [];
    private Vector2? goal;
    private int nextPlan = int.MinValue;
    /// <summary>Danger of the chosen plan (0 = the rays never come within the margin).</summary>
    public float LastDanger { get; private set; }

    public void Reset() { goal = null; nextPlan = int.MinValue; }

    /// <summary>
    /// A far goal along the safest plan's first 60 ticks, or null when holding still is already clear
    /// of every ray within the horizon.
    /// </summary>
    public Vector2? Goal(Player p, Planner planner, MoonFrame frame, Rectangle box, Vector2 home, int tick)
    {
        if (tick < nextPlan && tick >= nextPlan - 3) return goal;
        nextPlan = tick + 3;
        hazards.Clear();
        if (frame != null) hazards.Add(frame);
        int rays = Collect(frame);
        if (rays == 0) return goal = null;

        planner.Capture(p, out Mechs.PState s0);
        Vector2 start = new(s0.X, s0.Y);
        Rollout(planner, s0, 0, 0, Horizon, 0, 0, box, home, out _, out float hold);
        float best = float.MaxValue, bestDanger = 0;
        Vector2 bestAt60 = start;
        for (int ux = -1; ux <= 1; ux++)
        for (int uy = -1; uy <= 1; uy++)
        {
            Consider(ux, uy, Horizon, ux, uy);
            foreach (int split in Splits)
                for (int vx = -1; vx <= 1; vx++)
                for (int vy = -1; vy <= 1; vy++)
                    if (vx != ux || vy != uy) Consider(ux, uy, split, vx, vy);
        }
        LastDanger = bestDanger;
        if (hold <= 0f && bestDanger <= 0f) return goal = null;
        return goal = start + (bestAt60 - start) * 3f;

        void Consider(int ux1, int uy1, int split, int ux2, int uy2)
        {
            float cost = Rollout(planner, s0, ux1, uy1, split, ux2, uy2, box, home, out Vector2 at60, out float danger);
            if (cost < best) { best = cost; bestAt60 = at60; bestDanger = danger; }
        }
    }

    /// <summary>Ray hazards for the horizon after the frame; returns how many.</summary>
    private int Collect(MoonFrame frame)
    {
        int n = 0;
        foreach (Projectile pr in Main.projectile)
        {
            if (!pr.active || pr.type != ProjectileID.PhantasmalDeathray) continue;
            hazards.Add(new Deathray(pr, frame));
            n++;
        }
        int eyeCycle = MoonClock.EyeCycle;
        foreach (NPC npc in Main.npc)
        {
            if (!npc.active) continue;
            if (npc.type == NPCID.MoonLordHead && npc.ai[0] != -2f && frame != null)
            {
                for (int ahead = 1; ahead <= Horizon; ahead++)
                {
                    MoonClock.Slot s = MoonClock.PartAt(2, npc.ai[1], ahead);
                    if (s.Attack == 1 && s.Elapsed == 180) { hazards.Add(new CastDeathray(npc, frame, ahead)); n++; break; }
                }
            }
            else if (npc.type == NPCID.MoonLordFreeEye)
            {
                for (int ahead = 1; ahead <= Horizon; ahead++)
                {
                    MoonClock.Slot s = MoonClock.Eye((npc.ai[1] + ahead) % eyeCycle);
                    if (s.Attack != 4 || s.Elapsed != 180) continue;
                    // The eye chases the pilot until its charge-up, then brakes: model where it stops.
                    var body = new TrueEyeBody(npc);
                    hazards.Add(body);
                    hazards.Add(new CastDeathray(npc, null, ahead, body));
                    n++;
                    break;
                }
            }
        }
        return n;
    }

    private float Rollout(Planner planner, Mechs.PState s, int ux1, int uy1, int split, int ux2, int uy2,
        Rectangle box, Vector2 home, out Vector2 at60, out float danger)
    {
        foreach (Hazard h in hazards) h.Rewind();
        casts.Clear();
        danger = 0f;
        float bounds = 0f;
        at60 = new Vector2(s.X, s.Y);
        Vector2 half = new(10f, 29f);
        Vector2 pos = at60;
        for (int t = 1; t <= Horizon; t++)
        {
            bool first = t <= split;
            planner.Step(ref s, first ? ux1 : ux2, first ? uy1 : uy2);
            pos = new Vector2(s.X, s.Y);
            foreach (Hazard h in hazards) if (!h.Dead) h.Step(pos);
            if (t == 60) at60 = pos;
            foreach (Hazard h in hazards)
                if (h is CastDeathray cd && cd.FromEye && cd.CastRange > 350f && !casts.Contains(cd)) { casts.Add(cd); danger += (cd.CastRange - 350f) * 2f; }
            if (t % Sample != 0) continue;
            shapes.Clear();
            foreach (Hazard h in hazards) if (!h.Dead) h.Emit(shapes);
            float c = float.MaxValue;
            foreach (Shape sh in shapes) c = Math.Min(c, sh.Clearance(pos, half));
            c -= 10f;
            float w = Sample / (1f + t / 120f);
            if (c < 0f) danger += 1000f * w * (1f + Math.Min(-c, 60f) / 20f);
            else if (c < 40f) { float q = 1f - c / 40f; danger += 4f * w * q * q; }
            float ox = Math.Max(box.Left - pos.X, pos.X - box.Right);
            float oy = Math.Max(box.Top - pos.Y, pos.Y - box.Bottom);
            if (ox > 0) bounds += ox;
            if (oy > 0) bounds += oy;
            if (t % 9 == 0 && Collision.SolidCollision(pos - half, 20, 58)) bounds += 400f;
        }
        return danger + bounds * 0.5f + Vector2.Distance(pos, home) * 0.02f;
    }
}
