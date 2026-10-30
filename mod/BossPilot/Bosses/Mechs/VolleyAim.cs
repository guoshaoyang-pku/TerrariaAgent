using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace BossPilot.Bosses.Mechs;

/// <summary>
/// Picks the Daedalus Stormbow cursor that makes one volley of piercing arrows hit the most
/// Destroyer segments. Every segment shares the head's life, but a piercing hit leaves that
/// segment immune to the pilot's projectiles for 10 ticks (Projectile.Damage: nPC.immune[owner]
/// = 10), so damage scales with distinct segments per volley, not with arrows on one segment.
///
/// The volley is the kernel's (Player.ItemCheck_Shoot, type 3029): 2-3 Jester's Arrows (3-4 for
/// ammo outside FiresFewerFromDaedalusStormbow), arrow k spawning at
/// ((cursorX + w/2 - dir*U[0,200]) * 10 + pilotX) / 11 + U[-100,100], pilotY - 600 - 150k, aimed
/// at the cursor, then vx *= U[0.75,1.5] and the spawn moved by U[-50,50]. A fixed sample of
/// such volleys is flown against the WormPredictor's chain (segment j at tick t); an arrow hits a
/// segment when it crosses the segment's row within half its width. A volley falling along a
/// climbing column of body hits many segments, one across a level stretch hits one per arrow.
/// </summary>
public sealed class VolleyAim
{
    private const int H = Threats.H;
    // Enough volleys that the best of ~40 candidate cursors is not just the luckiest sample.
    private const int Volleys = 40, MaxArrows = 4;
    // Per sampled arrow: spread r1, spawn jitter r2, velocity jitter, vx scale, line shift r3.
    private static readonly float[,] S = Samples();
    private static readonly int[] Count = Counts();
    private Vector2[] pos = new Vector2[128 * (H + 1)];
    private float[] half = new float[128], weight = new float[128];
    private int[] immune = new int[128];
    private bool[] hit = new bool[128];
    private readonly float[] hitT = new float[128], hitW = new float[128];
    private const float Falloff = 0.9f;
    private int n;

    /// <summary>Expected distinct segments the last chosen volley hits (weighted by defense).</summary>
    public float Expected { get; private set; }
    /// <summary>Expected damage of the last chosen straight shot, in first-hit body hits (defense and the per-hit falloff included).</summary>
    public float RayExpected { get; private set; }

    /// <summary>Snapshots the chain (segment j at tick t) and each segment's immunity; false without a worm.</summary>
    public bool Load(Player p, WormPredictor worm)
    {
        n = 0;
        if (worm.Head < 0) return false;
        n = Math.Min(worm.Segments + 1, 128);
        for (int j = 0; j < n; j++)
        {
            NPC s = Main.npc[worm.SegmentNpc(j)];
            half[j] = s.width * 0.5f + 5f; // arrow hitbox 10x10
            // Damage per hit after defense (head 0, body 30, tail 35), relative to a body hit.
            weight[j] = s.type == NPCID.TheDestroyer ? 1.25f : s.type == NPCID.TheDestroyerTail ? 0.95f : 1f;
            immune[j] = s.dontTakeDamage ? int.MaxValue : s.immune[p.whoAmI];
            for (int t = 0; t <= H; t++) pos[j * (H + 1) + t] = worm.SegmentAt(j, t);
        }
        return true;
    }

    /// <summary>
    /// Best cursor for a straight piercing shot of the given px/tick from the pilot (a repeater's
    /// Jester's Arrow: no spread, no gravity). Pays off when the body runs along a line through
    /// the pilot, as it does behind a head that homes on the pilot from below.
    /// </summary>
    public Vector2? BestRay(Player p, float speed)
    {
        Vector2 o = p.Center;
        Vector2? best = null;
        float bestScore = 0f;
        for (int j = 0; j < n; j++)
        {
            Vector2 c = pos[j * (H + 1)];
            if (Vector2.Distance(c, o) > speed * 60f) continue;
            for (int it = 0; it < 2; it++) c = At(j, Vector2.Distance(c, o) / speed);
            Vector2 u = c - o;
            if (u.LengthSquared() < 1f) continue;
            u.Normalize();
            float end = Flight(o.X, o.Y, u.X * speed, u.Y * speed);
            int m = 0;
            for (int k = 0; k < n; k++)
            {
                // When the arrow reaches segment k's place along the ray (two fixed-point steps).
                float t = Vector2.Dot(pos[k * (H + 1)] - o, u) / speed;
                if (t < 0f || t > end) continue;
                Vector2 q = At(k, t);
                t = Vector2.Dot(q - o, u) / speed;
                if (t < 0f || t > end || t < immune[k]) continue;
                q = At(k, t) - o;
                if (Math.Abs(q.X * u.Y - q.Y * u.X) < half[k]) { hitT[m] = t; hitW[m++] = weight[k]; }
            }
            // Jester's Arrow keeps 0.9 of its damage after each hit (Projectile.Damage, type 5).
            Array.Sort(hitT, hitW, 0, m);
            float score = 0f, keep = 1f;
            for (int i = 0; i < m; i++, keep *= Falloff) score += hitW[i] * keep;
            if (score > bestScore) { bestScore = score; best = c; }
        }
        RayExpected = bestScore;
        return best;
    }

    /// <summary>Best cursor for the next Daedalus Stormbow volley (after Load), or null when no segment is in reach.</summary>
    public Vector2? Best(Player p, float speed, bool fewer)
    {
        Expected = 0f;
        if (n == 0) return null;
        float top = p.MountedCenter.Y - 600f;
        Vector2? best = null;
        float bestScore = 0f;
        for (int j = 0; j < n; j += 2)
        {
            Vector2 c = pos[j * (H + 1)];
            if (c.Y < top + 40f || Math.Abs(c.X - p.Center.X) > 1100f) continue;
            // Cursor on where segment j will be when the first arrow gets there.
            for (int it = 0; it < 2; it++)
            {
                float t = Vector2.Distance(c, new Vector2(c.X, top)) / speed;
                c = At(j, t);
            }
            float score = Score(p, c, speed, fewer, top);
            if (score > bestScore) { bestScore = score; best = c; }
        }
        Expected = bestScore;
        return best;
    }

    private float Score(Player p, Vector2 cursor, float speed, bool fewer, float top)
    {
        int dir = cursor.X >= p.Center.X ? 1 : -1;
        float total = 0f;
        int a = 0;
        for (int v = 0; v < Volleys; v++)
        {
            Array.Clear(hit, 0, n);
            int arrows = fewer ? Count[v] : Count[v] + 1;
            for (int k = 0; k < arrows; k++, a++)
            {
                int i = a % S.GetLength(0);
                float x0 = cursor.X + p.width * 0.5f - dir * S[i, 0];
                float sx = (x0 * 10f + p.Center.X) / 11f + S[i, 1];
                float sy = top - 150f * k;
                float dx = cursor.X - sx, dy = Math.Max(20f, Math.Abs(cursor.Y - sy));
                float len = MathF.Sqrt(dx * dx + dy * dy);
                float vx = (dx / len * speed + S[i, 2]) * S[i, 3], vy = dy / len * speed + S[i, 2];
                sx += S[i, 4];
                float end = Flight(sx, sy, vx, vy);
                for (int j = 0; j < n; j++)
                {
                    if (hit[j]) continue;
                    // Tick at which the arrow crosses segment j's row (two fixed-point steps).
                    float t = (pos[j * (H + 1)].Y - sy) / vy;
                    if (t < 0f || t > end) continue;
                    Vector2 q = At(j, t);
                    t = (q.Y - sy) / vy;
                    if (t < 0f || t > end || t < immune[j]) continue;
                    q = At(j, t);
                    if (Math.Abs(sx + vx * t - q.X) < half[j]) { hit[j] = true; total += weight[j]; }
                }
            }
        }
        return total / Volleys;
    }

    /// <summary>
    /// Ticks until the arrow breaks: its 60-tick life (Jester's Arrow: timeLeft 120 at two updates
    /// a tick) or the first solid tile on its line (platforms let arrows through). Under a sky bridge
    /// the ground is where the worm burrows, and arrows stop at its surface.
    /// </summary>
    private static float Flight(float x, float y, float vx, float vy)
    {
        float step = 12f / MathF.Max(1f, MathF.Sqrt(vx * vx + vy * vy));
        for (float t = 0f; t < 60f; t += step)
        {
            int i = (int)((x + vx * t) / 16f), j = (int)((y + vy * t) / 16f);
            if (!WorldGen.InWorld(i, j, 1)) return t;
            Tile tile = Main.tile[i, j];
            if (tile.HasTile && !tile.IsActuated && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType]) return t;
        }
        return 60f;
    }

    private Vector2 At(int j, float t)
    {
        int k = Math.Clamp((int)(t + 0.5f), 0, H);
        return pos[j * (H + 1) + k];
    }

    private static float[,] Samples()
    {
        var r = new Random(3029);
        var s = new float[Volleys * MaxArrows, 5];
        for (int i = 0; i < s.GetLength(0); i++)
        {
            s[i, 0] = r.Next(201);
            s[i, 1] = r.Next(-100, 101);
            s[i, 2] = r.Next(-40, 41) * 0.03f * 2f; // per update; Jester's Arrow has one extra update
            s[i, 3] = r.Next(75, 150) * 0.01f;
            s[i, 4] = r.Next(-50, 51);
        }
        return s;
    }

    private static int[] Counts()
    {
        var r = new Random(19);
        var c = new int[Volleys];
        for (int v = 0; v < Volleys; v++) c[v] = r.Next(3) == 0 ? 2 : 3;
        return c;
    }
}
