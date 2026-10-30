using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace BossPilot.Bosses.Mechs;

/// <summary>
/// Where Skeletron Prime's head will be over the next ticks, from its AI (aiStyle 32):
///   hover (ai[1] 0, 600 ticks): per axis, keep its top 200-500 px above the pilot's top (vy by
///     0.03, cap 4; Classic 0.1, 2) and its center within 100 px of the pilot's (vx by 0.07, cap 9.5;
///     Classic 0.1, 8), damping x0.98 a velocity that points the wrong way; nothing inside the band.
///     The caps sit on the kernel's own (odd) side and are kept as written.
///   spin (ai[1] 1, 400 ticks): straight at the pilot at 6 px/tick (Classic 2), x1.05 beyond 150 px
///     and x1.1 more per 50 px beyond 200 up to 600 (Expert and up).
/// Day rage (ai[1] 2) and the rest keep their current velocity. The pilot follows the planner's best
/// trajectory, as in TwinPredictor.
/// </summary>
public static class PrimePredictor
{
    public const int T = 60;

    public static bool Path(NPC n, Player p, Vector2[] path, PState[] pilot = null)
    {
        Vector2 c = n.Center, v = n.position - n.oldPosition;
        path[0] = c;
        float mode = n.ai[1], a = n.ai[2];
        if (mode != 0f && mode != 1f)
        {
            for (int t = 1; t <= T; t++) path[t] = path[t - 1] + v;
            return false;
        }
        bool x = Main.expertMode;
        float accY = x ? 0.03f : 0.1f, capY = x ? 4f : 2f, accX = x ? 0.07f : 0.1f, capX = x ? 9.5f : 8f;
        float halfH = n.height * 0.5f;
        for (int t = 1; t <= T; t++)
        {
            Vector2 pc = Pilot(p, pilot, t);
            if (mode == 0f)
            {
                float top = c.Y - halfH, pTop = pc.Y - p.height * 0.5f;
                if (top > pTop - 200f)
                {
                    if (v.Y > 0f) v.Y *= 0.98f;
                    v.Y -= accY;
                    if (v.Y > capY) v.Y = capY;
                }
                else if (top < pTop - 500f)
                {
                    if (v.Y < 0f) v.Y *= 0.98f;
                    v.Y += accY;
                    if (v.Y < -capY) v.Y = -capY;
                }
                if (c.X > pc.X + 100f)
                {
                    if (v.X > 0f) v.X *= 0.98f;
                    v.X -= accX;
                    if (v.X > capX) v.X = capX;
                }
                if (c.X < pc.X - 100f)
                {
                    if (v.X < 0f) v.X *= 0.98f;
                    v.X += accX;
                    if (v.X < -capX) v.X = -capX;
                }
                if (++a >= 600f) { mode = 1f; a = 0f; }
            }
            else
            {
                Vector2 d = pc - c;
                float dist = d.Length(), s = x ? 6f : 2f;
                if (x)
                {
                    if (dist > 150f) s *= 1.05f;
                    for (float r = 200f; r <= 600f; r += 50f) if (dist > r) s *= 1.1f;
                }
                if (dist > 1e-3f) v = d * (s / dist);
                if (++a >= 400f) { mode = 0f; a = 0f; }
            }
            c += v;
            path[t] = c;
        }
        return true;
    }

    private static Vector2 Pilot(Player p, PState[] pilot, int t)
    {
        if (pilot == null) return p.Center + p.velocity * t;
        int h = pilot.Length - 1;
        PState s = pilot[Math.Min(t, h)];
        return new Vector2(s.X, s.Y) + (t > h ? new Vector2(s.VX, s.VY) * (t - h) : Vector2.Zero);
    }
}
