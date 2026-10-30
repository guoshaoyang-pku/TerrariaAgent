using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace BossPilot.Bosses.Mechs;

/// <summary>
/// Where a twin will be over the next ticks, from its own AI rather than its current velocity.
/// Every hover form (aiStyle 30/31) steers each tick toward a point set off from the pilot, at
/// full speed whatever the distance, per axis by acc (twice that while still moving the other
/// way): it never settles and swings back and forth across that point, so a constant-velocity
/// lead lands behind it (41% of Stormbow arrows hit Spazmatism's first-form hover that way).
///   Retinazer form 1: (±300, -300), 8.25 / 0.115 (Classic 7 / 0.1), 600 ticks, then dashes.
///   Retinazer form 2: (0, -300), 9.5 / 0.175 (8 / 0.15) for 300 ticks, then (±340, 0),
///     9.5 / 0.25 (8 / 0.2) for 180 ticks, and back.
///   Spazmatism form 1: (±400, 0), 12 / 0.4, 600 ticks, then dashes.
/// The side is the one the twin is on, measured from the pilot's right edge. Dashes (ai[1] 1, 2)
/// follow ShotSchedule.DashParams: straight at the pilot, held, then decaying, re-aimed each
/// period. Spazmatism's second-form chase keeps its current velocity. The pilot follows the
/// planner's best trajectory (then keeps its last velocity), or its current velocity without one.
/// </summary>
public static class TwinPredictor
{
    public const int T = 60;

    private readonly record struct Hover(float Dx, float Dy, float Speed, float Acc, float Ticks);

    /// <summary>Fills path[0..T] with the twin's predicted center; true when its AI was modelled.</summary>
    public static bool Path(NPC n, Player p, Vector2[] path, PState[] pilot = null)
    {
        Vector2 c = n.Center, v = n.position - n.oldPosition;
        path[0] = c;
        bool ret = n.type == NPCID.Retinazer;
        Hover? hover = HoverOf(ret, n.ai[0], n.ai[1]);
        bool dash = ShotSchedule.DashParams(n, out float speed, out int hold, out float decay, out float hoverTicks, out float period, out float inc, out int count)
            && (n.ai[1] == 1f || n.ai[1] == 2f);
        if (hover == null && !dash)
        {
            for (int t = 1; t <= T; t++) path[t] = path[t - 1] + v;
            return false;
        }
        float a = n.ai[2], k = n.ai[3], ai1 = n.ai[1];
        // 0 hover, 1 dash start, 2 dashing.
        int mode = hover != null ? 0 : ai1 == 1f ? 1 : 2;
        for (int t = 1; t <= T; t++)
        {
            Vector2 pc = Pilot(p, pilot, t);
            if (mode == 0)
            {
                Hover h = hover.Value;
                float right = pc.X + p.width * 0.5f;
                int side = c.X < right ? -1 : 1;
                Vector2 d = new Vector2(pc.X + side * h.Dx, pc.Y + h.Dy) - c;
                float len = d.Length();
                if (len > 1e-3f) d *= h.Speed / len;
                v.X = Approach(v.X, d.X, h.Acc);
                v.Y = Approach(v.Y, d.Y, h.Acc);
                if (++a >= h.Ticks)
                {
                    a = 0f;
                    if (ret && n.ai[0] == 3f) { ai1 = ai1 == 0f ? 1f : 0f; hover = HoverOf(true, 3f, ai1); }
                    else { mode = 1; k = 0f; }
                }
            }
            else if (mode == 1)
            {
                Vector2 d = pc - c;
                if (d.LengthSquared() > 1e-3f) v = Vector2.Normalize(d) * speed;
                mode = 2; a = 0f;
            }
            else
            {
                a += inc;
                if (a >= hold) v *= decay;
                if (a >= period)
                {
                    if (++k >= count) { for (int u = t; u <= T; u++) path[u] = path[u - 1] + v; return true; }
                    mode = 1;
                }
            }
            c += v;
            path[t] = c;
        }
        return true;
    }

    private static Hover? HoverOf(bool ret, float ai0, float ai1)
    {
        bool x = Main.expertMode;
        if (ret && ai0 == 0f && ai1 == 0f) return new Hover(300f, -300f, x ? 8.25f : 7f, x ? 0.115f : 0.1f, 600f);
        if (ret && ai0 == 3f && ai1 == 0f) return new Hover(0f, -300f, x ? 9.5f : 8f, x ? 0.175f : 0.15f, 300f);
        if (ret && ai0 == 3f && ai1 == 1f) return new Hover(340f, 0f, x ? 9.5f : 8f, x ? 0.25f : 0.2f, 180f);
        if (!ret && ai0 == 0f && ai1 == 0f) return new Hover(400f, 0f, 12f, 0.4f, 600f);
        return null;
    }

    private static Vector2 Pilot(Player p, PState[] pilot, int t)
    {
        if (pilot == null) return p.Center + p.velocity * t;
        int h = pilot.Length - 1;
        PState s = pilot[Math.Min(t, h)];
        return new Vector2(s.X, s.Y) + (t > h ? new Vector2(s.VX, s.VY) * (t - h) : Vector2.Zero);
    }

    // The kernel's per-axis step: toward the wanted velocity by acc, twice that while still moving the other way.
    private static float Approach(float v, float want, float acc)
    {
        if (v < want) { v += acc; if (v < 0f && want > 0f) v += acc; }
        else if (v > want) { v -= acc; if (v > 0f && want < 0f) v -= acc; }
        return v;
    }
}
