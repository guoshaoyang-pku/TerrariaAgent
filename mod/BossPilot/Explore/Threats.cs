using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace BossPilot.Explore;

/// <summary>Axis-aligned box by center and half extents (world pixels).</summary>
internal struct HitBox
{
    public float X, Y, HW, HH;

    public HitBox(float x, float y, float hw, float hh)
    {
        X = x; Y = y; HW = hw; HH = hh;
    }

    public static HitBox Of(Vector2 topLeft, int w, int h) => new(topLeft.X + w * 0.5f, topLeft.Y + h * 0.5f, w * 0.5f, h * 0.5f);

    public readonly bool Overlaps(in HitBox o, float pad = 0f) =>
        Math.Abs(X - o.X) < HW + o.HW + pad && Math.Abs(Y - o.Y) < HH + o.HH + pad;

    /// <summary>Gap between the boxes (0 when touching or overlapping).</summary>
    public readonly float Gap(in HitBox o) =>
        Math.Max(0f, Math.Max(Math.Abs(X - o.X) - HW - o.HW, Math.Abs(Y - o.Y) - HH - o.HH));

    public readonly Vector2 Center => new(X, Y);
}

/// <summary>
/// One hostile entity and its predicted hurt box for every tick of the horizon. Models are
/// transcribed from the kernel AIs (NPC.cs) of the enemies an early-game route meets: AI_001 slime
/// hops, AI_005 Eater of Souls and other homing flyers (per-type speed/acceleration and wobble),
/// aiStyle 17 vultures (perched until the player is within 100 px), demon eyes and bats, ground
/// walkers (AI_003 fighters), worms and water-bound piranhas; hostile projectiles fly straight or
/// as arrows. The player is assumed to hold still (it only steers homing and hop direction), and
/// boxes grow with lead time to absorb model error.
/// </summary>
internal sealed class Threat
{
    public const int Horizon = 90;

    public readonly HitBox[] Track = new HitBox[Horizon + 1];
    public int Npc = -1, Proj = -1, Type, Damage, Life;
    /// <summary>Anchored shooters/biters (antlions, man eaters): they never come at the pilot.</summary>
    public bool Flyer, Ground, Turret;
    /// <summary>First tick whose box touches the standing player's box (int.MaxValue if none).</summary>
    public int Contact;

    public Entity Entity => Npc >= 0 ? Main.npc[Npc] : Main.projectile[Proj];
}

internal sealed class ThreatSet
{
    public readonly List<Threat> All = [];
    private readonly Stack<Threat> pool = new();
    public float Range = 60f * 16f;

    /// <summary>Earliest contact over all threats with the standing player (int.MaxValue if none).</summary>
    public int Contact { get; private set; } = int.MaxValue;

    /// <summary>
    /// Enemies that hurt on contact. Tiny ones count only as spells (AI_009: Burning Sphere, Chaos Ball, Water
    /// Sphere, Vile Spit: 1 life, launched straight at the player), the rest of them are critters' kin. And the
    /// Martian Probe, harmless itself: once it has scanned the pilot and flown off, Martian Madness starts, and
    /// any invasion stops the Cultist's ritual (NPC.AnyDanger; cu1/cu5 never saw it come back).
    /// </summary>
    public static bool Hostile(NPC n) =>
        n.active && !n.friendly && !n.townNPC && (n.damage > 0 || n.type == NPCID.MartianProbe) && (n.lifeMax > 5 || n.aiStyle == 9) && !(n.dontTakeDamage && n.hide);

    // The nearest wyvern rolled forward as a chain (AI_006 head, body on its path), the Destroyer plan's model:
    // segment by segment homing put the body nowhere near it (cr5_dst: 87 deaths to wyverns on the sky farm).
    private readonly Bosses.Mechs.WormPredictor wyvern = new();
    private readonly Dictionary<int, int> wyvernSegment = [];

    public void Build(Player p)
    {
        foreach (Threat t in All) pool.Push(t);
        All.Clear();
        Contact = int.MaxValue;
        Vector2 pc = p.Center;
        wyvernSegment.Clear();
        if (NPC.AnyNPCs(NPCID.WyvernHead) && wyvern.Build(p, NPCID.WyvernHead))
            for (int j = 0; j <= wyvern.Segments; j++) wyvernSegment[wyvern.SegmentNpc(j)] = j;
        HitBox body = HitBox.Of(p.position, p.width, p.height);
        float r2 = Range * Range;
        for (int i = 0; i < Main.maxNPCs; i++)
        {
            NPC n = Main.npc[i];
            if (!Hostile(n) || Vector2.DistanceSquared(n.Center, pc) > r2) continue;
            Threat t = Rent();
            t.Npc = i;
            t.Type = n.type;
            t.Damage = n.damage;
            t.Life = n.life;
            if (wyvernSegment.TryGetValue(i, out int seg)) PredictChain(n, seg, t);
            else PredictNpc(n, pc, t);
            Finish(t, body);
        }
        for (int i = 0; i < Main.maxProjectiles; i++)
        {
            Projectile pr = Main.projectile[i];
            if (!pr.active || !pr.hostile || pr.damage <= 0 || Vector2.DistanceSquared(pr.Center, pc) > r2) continue;
            Threat t = Rent();
            t.Proj = i;
            t.Type = -pr.type;
            t.Damage = pr.damage;
            t.Flyer = true;
            PredictProjectile(pr, t);
            Finish(t, body);
        }
        // The pilot's own grenades (Projectile.BombsHurtPlayers: the 128 px blast on the last tick of the fuse hurts its
        // thrower): a miss that bounces back is dodged like any hit.
        for (int i = 0; i < Main.maxProjectiles; i++)
        {
            Projectile pr = Main.projectile[i];
            if (!pr.active || pr.owner != p.whoAmI || pr.type != ProjectileID.Grenade || Vector2.DistanceSquared(pr.Center, pc) > 400f * 400f) continue;
            Threat t = Rent();
            t.Proj = i;
            t.Type = -pr.type;
            t.Damage = pr.damage;
            t.Flyer = true;
            Vector2 c = pr.Center, v = pr.velocity;
            float ai0 = pr.ai[0];
            for (int k = 0; k <= Threat.Horizon; k++)
            {
                if (k > 0)
                {
                    if (++ai0 > 10f) v.Y += 0.2f;
                    if (!Collision.SolidCollision(c + v - new Vector2(7f), 14, 14)) c += v;
                    else v = Vector2.Zero;
                }
                // The blast from 20 ticks before the fuse ends, a tile wider: a bounce or roll the track leaves out
                // (sk1_s34: the pilot walked into misses it saw only 3 ticks ahead).
                t.Track[k] = k >= pr.timeLeft - 20 && k <= pr.timeLeft ? new HitBox(c.X, c.Y, 80f, 80f) : default;
            }
            Finish(t, body);
        }
    }

    private Threat Rent()
    {
        Threat t = pool.Count > 0 ? pool.Pop() : new Threat();
        t.Npc = t.Proj = -1;
        t.Flyer = t.Ground = t.Turret = false;
        t.Life = 0;
        All.Add(t);
        return t;
    }

    private void Finish(Threat t, in HitBox body)
    {
        t.Contact = int.MaxValue;
        for (int k = 0; k <= Threat.Horizon; k++)
            if (t.Track[k].HW > 0f && t.Track[k].Overlaps(body))
            {
                t.Contact = k;
                break;
            }
        Contact = Math.Min(Contact, t.Contact);
    }

    /// <summary>Whether a body box at tick k (0 = now) touches any predicted threat.</summary>
    public bool Hits(in HitBox body, int k, out int damage)
    {
        damage = 0;
        if (k > Threat.Horizon) return false;
        foreach (Threat t in All)
        {
            HitBox b = t.Track[k];
            if (b.HW > 0f && b.Overlaps(body)) damage = Math.Max(damage, t.Damage);
        }
        return damage > 0;
    }

    // ---------------------------------------------------------------- NPC models

    private static float Grow(int t) => 2f + 0.05f * t;

    private static void PredictNpc(NPC n, Vector2 player, Threat t)
    {
        switch (n.aiStyle)
        {
            case NPCAIStyleID.Slime:
                t.Ground = true;
                PredictSlime(n, player, t.Track);
                return;
            case NPCAIStyleID.Flying: // AI_005: Eater of Souls, hornets, ...
            {
                t.Flyer = true;
                (float speed, float acc) = n.type switch
                {
                    NPCID.EaterofSouls or NPCID.Crimera => (4f, Main.expertMode && n.type == NPCID.EaterofSouls ? 0.035f : 0.02f),
                    NPCID.Hornet or >= 231 and <= 235 => (3.5f, 0.021f),
                    NPCID.MeteorHead => (1f, 0.03f),
                    _ => (6f, 0.05f),
                };
                bool eater = n.type is NPCID.EaterofSouls or NPCID.Crimera;
                bool doubled = !eater && n.type is not (NPCID.Hornet or >= 231 and <= 235);
                PredictEater(n, player, speed, acc, eater, doubled, t.Track);
                return;
            }
            case NPCAIStyleID.DemonEye:
                t.Flyer = true;
                PredictHoming(n, player, 4f, 0.1f, 1.6f, t.Track);
                return;
            case NPCAIStyleID.Bat:
                t.Flyer = true;
                PredictHoming(n, player, 4f, 0.1f, 2.5f, t.Track);
                return;
            case NPCAIStyleID.Spider: // wall creepers and recluses crawl along background walls
                t.Flyer = true;
                PredictHoming(n, player, n.type == NPCID.JungleCreeperWall ? 3f : n.type == NPCID.DesertScorpionWall ? 4f : 2f,
                    n.type == NPCID.JungleCreeperWall ? 0.12f : n.type == NPCID.DesertScorpionWall ? 0.16f : 0.08f, 1.5f, t.Track);
                return;
            case NPCAIStyleID.Vulture:
                t.Flyer = true;
                PredictVulture(n, player, t.Track);
                return;
            case NPCAIStyleID.Worm:
                t.Flyer = true;
                PredictHoming(n, player, Math.Max(n.velocity.Length(), 6f), 0.12f, 2.5f, t.Track);
                return;
            case NPCAIStyleID.Piranha:
                PredictSwimmer(n, player, t.Track);
                return;
            case NPCAIStyleID.Fighter:
                t.Ground = true;
                PredictWalker(n, player, t.Track);
                return;
            case NPCAIStyleID.Antlion: // buried, lobs sand balls every 200 ticks at a player above it
            case NPCAIStyleID.ManEater:
                t.Turret = true;
                PredictLinear(n, t.Track);
                return;
            case NPCAIStyleID.SpikeBall:
                t.Flyer = t.Turret = true;
                PredictOrbit(n, t.Track);
                return;
            default:
                t.Flyer = n.noGravity;
                PredictLinear(n, t.Track);
                return;
        }
    }

    /// <summary>AI_001_Slimes: ground timer, then a hop (-6/+2 or -8/+3 every third) toward the player.</summary>
    private static void PredictSlime(NPC n, Vector2 player, HitBox[] track)
    {
        Vector2 c = n.Center, v = n.velocity;
        float hw = n.width * 0.5f, hh = n.height * 0.5f;
        float ai0 = n.ai[0];
        int dir = n.direction == 0 ? 1 : n.direction;
        bool ground = v.Y == 0f;
        bool angry = !Main.dayTime || n.life != n.lifeMax || n.position.Y > Main.worldSurface * 16.0;
        float inc = 1f + (angry ? 1f : 0f);
        const float lim = -1000f;
        float floor = FloorBelow(c.X, c.Y + hh - 2f);
        track[0] = new HitBox(c.X, c.Y, hw, hh);
        for (int k = 1; k <= Threat.Horizon; k++)
        {
            if (ground)
            {
                v.X *= 0.8f;
                if (Math.Abs(v.X) < 0.1f) v.X = 0f;
                ai0 += inc;
                int jump = ai0 >= 0f ? 1 : ai0 >= lim && ai0 <= lim * 0.5f ? 2 : ai0 >= lim * 2f && ai0 <= lim * 1.5f ? 3 : 0;
                if (jump > 0)
                {
                    dir = player.X < c.X ? -1 : 1;
                    if (jump == 3) { v.Y = -8f; v.X += 3 * dir; ai0 = -200f; }
                    else { v.Y = -6f; v.X += 2 * dir; ai0 = -120f + (jump == 1 ? lim : lim * 2f); }
                    ground = false;
                }
            }
            else if (dir == 1 && v.X < 3f || dir == -1 && v.X > -3f)
            {
                if (dir == -1 && v.X < 0.01f || dir == 1 && v.X > -0.01f) v.X += 0.2f * dir;
                else v.X *= 0.93f;
            }
            if (!ground)
            {
                v.Y = Math.Min(v.Y + 0.3f, 10f);
                Vector2 next = c + v;
                if (Solid(next.X + Math.Sign(v.X) * hw, next.Y)) v.X = 0f; // walls stop the drift
                c.X += v.X;
                c.Y += v.Y;
                if (v.Y > 0f)
                {
                    floor = FloorBelow(c.X, c.Y + hh - v.Y - 2f);
                    if (c.Y + hh >= floor)
                    {
                        c.Y = floor - hh;
                        v.Y = 0f;
                        ground = true;
                    }
                }
            }
            float g = 2f * Grow(k);
            track[k] = new HitBox(c.X, c.Y, hw + g, hh + g);
        }
    }

    /// <summary>
    /// AI_005_EaterOfSouls: per-axis acceleration toward the player at the type's speed, the slow
    /// sinusoid-like wobble beyond 100 px and the extra pull within 150 px (Eater of Souls, Crimera).
    /// </summary>
    private static void PredictEater(NPC n, Vector2 player, float speed, float acc, bool eater, bool doubled, HitBox[] track)
    {
        Vector2 c = n.Center, v = n.velocity;
        float hw = n.width * 0.5f, hh = n.height * 0.5f;
        float ai0 = n.ai[0];
        track[0] = new HitBox(c.X, c.Y, hw, hh);
        for (int k = 1; k <= Threat.Horizon; k++)
        {
            Vector2 d = player - c;
            float dist = d.Length();
            Vector2 want = dist > 0f ? d * (speed / dist) : v;
            if (eater)
            {
                if (dist > 100f)
                {
                    ai0 += 1f;
                    v.Y += ai0 > 0f ? 0.023f : -0.023f;
                    v.X += ai0 < -100f || ai0 > 100f ? 0.023f : -0.023f;
                    if (ai0 > 200f) ai0 = -200f;
                }
                if (dist < 150f) v += want * 0.007f;
            }
            Accel(ref v, want, acc, doubled);
            c += v;
            float g = Grow(k) * 1.5f;
            track[k] = new HitBox(c.X, c.Y, hw + g, hh + g);
        }
    }

    private static void Accel(ref Vector2 v, Vector2 want, float acc, bool doubled)
    {
        if (v.X < want.X) { v.X += acc; if (doubled && v.X < 0f && want.X > 0f) v.X += acc; }
        else if (v.X > want.X) { v.X -= acc; if (doubled && v.X > 0f && want.X < 0f) v.X -= acc; }
        if (v.Y < want.Y) { v.Y += acc; if (doubled && v.Y < 0f && want.Y > 0f) v.Y += acc; }
        else if (v.Y > want.Y) { v.Y -= acc; if (doubled && v.Y > 0f && want.Y < 0f) v.Y -= acc; }
    }

    private static void PredictHoming(NPC n, Vector2 player, float speed, float acc, float spread, HitBox[] track)
    {
        Vector2 c = n.Center, v = n.velocity;
        float hw = n.width * 0.5f, hh = n.height * 0.5f;
        track[0] = new HitBox(c.X, c.Y, hw, hh);
        for (int k = 1; k <= Threat.Horizon; k++)
        {
            Vector2 d = player - c;
            float len = d.Length();
            if (len > 0.01f) Accel(ref v, d * (speed / len), acc, true);
            c += v;
            float g = Grow(k) * spread;
            track[k] = new HitBox(c.X, c.Y, hw + g, hh + g);
        }
    }

    /// <summary>aiStyle 17: perched until the player is inside a 100 px margin, then x accel 0.1 (cap 3), y toward 100 px above.</summary>
    private static void PredictVulture(NPC n, Vector2 player, HitBox[] track)
    {
        Vector2 c = n.Center, v = n.velocity;
        float hw = n.width * 0.5f, hh = n.height * 0.5f;
        bool flying = n.ai[0] != 0f;
        track[0] = new HitBox(c.X, c.Y, hw, hh);
        for (int k = 1; k <= Threat.Horizon; k++)
        {
            if (!flying && Math.Abs(player.X - c.X) < hw + 110f && Math.Abs(player.Y - c.Y) < hh + 121f)
            {
                flying = true;
                v.Y -= 6f;
            }
            if (flying)
            {
                int dir = player.X < c.X ? -1 : 1;
                if (dir == -1 && v.X > -3f) v.X = Math.Max(v.X - (v.X > 0f ? 0.15f : 0.1f), -3f);
                else if (dir == 1 && v.X < 3f) v.X = Math.Min(v.X + (v.X < 0f ? 0.15f : 0.1f), 3f);
                float ty = player.Y - 21f - hh - (Math.Abs(c.X - player.X) > 50f ? 100f : 0f);
                if (c.Y - hh < ty) v.Y += v.Y < 0f ? 0.06f : 0.05f;
                else v.Y -= v.Y > 0f ? 0.06f : 0.05f;
                v.Y = Math.Clamp(v.Y, -3f, 3f);
                c += v;
            }
            float g = Grow(k) * 1.5f;
            track[k] = new HitBox(c.X, c.Y, hw + g, hh + g);
        }
    }

    /// <summary>Piranhas and other swimmers: home on the player while in water; out of water they fall back in.</summary>
    private static void PredictSwimmer(NPC n, Vector2 player, HitBox[] track)
    {
        Vector2 c = n.Center, v = n.velocity;
        float hw = n.width * 0.5f, hh = n.height * 0.5f;
        track[0] = new HitBox(c.X, c.Y, hw, hh);
        for (int k = 1; k <= Threat.Horizon; k++)
        {
            if (Wet(c.X, c.Y))
            {
                Vector2 d = player - c;
                float len = d.Length();
                if (len > 0.01f) Accel(ref v, d * (4f / len), 0.15f, true);
                Vector2 next = c + v;
                // The surface holds them except for a short leap.
                if (!Wet(next.X, next.Y - hh) && v.Y < -3f) v.Y = -3f;
            }
            else v.Y = Math.Min(v.Y + 0.3f, 10f);
            c += v;
            float g = Grow(k) * 2f;
            track[k] = new HitBox(c.X, c.Y, hw + g, hh + g);
        }
    }

    /// <summary>AI_003 fighters, coarsely: walk toward the player (accel 0.07, about 1.5 px/tick), hop walls, gravity.</summary>
    private static void PredictWalker(NPC n, Vector2 player, HitBox[] track)
    {
        Vector2 c = n.Center, v = n.velocity;
        float hw = n.width * 0.5f, hh = n.height * 0.5f;
        float max = Math.Max(1.5f, Math.Abs(v.X));
        float floor = FloorBelow(c.X, c.Y + hh - 2f);
        track[0] = new HitBox(c.X, c.Y, hw, hh);
        for (int k = 1; k <= Threat.Horizon; k++)
        {
            int dir = player.X < c.X ? -1 : 1;
            v.X = Math.Clamp(v.X + 0.07f * dir, -max, max);
            if (Solid(c.X + dir * (hw + 2f), c.Y + hh - 8f) && v.Y == 0f) v.Y = -6f;
            if (c.Y + hh < floor || v.Y < 0f) v.Y = Math.Min(v.Y + 0.3f, 10f);
            c += v;
            if (v.Y >= 0f)
            {
                floor = FloorBelow(c.X, c.Y + hh - v.Y - 2f);
                if (c.Y + hh >= floor) { c.Y = floor - hh; v.Y = 0f; }
            }
            float g = Grow(k) * 2f;
            track[k] = new HitBox(c.X, c.Y, hw + g, hh + g);
        }
    }

    /// <summary>Wyvern segment j along the predictor's chain (its horizon, then on at the last step's velocity).</summary>
    private void PredictChain(NPC n, int j, Threat t)
    {
        t.Flyer = true;
        const int h = Bosses.Mechs.Threats.H;
        float hw = n.width * 0.5f, hh = n.height * 0.5f;
        Vector2 last = wyvern.SegmentAt(j, h), step = last - wyvern.SegmentAt(j, h - 1);
        for (int k = 0; k <= Threat.Horizon; k++)
        {
            Vector2 c = k <= h ? wyvern.SegmentAt(j, k) : last + step * (k - h);
            float g = k == 0 ? 0f : Grow(k) * (k <= h ? 1f : 2f);
            t.Track[k] = new HitBox(c.X, c.Y, hw + g, hh + g);
        }
    }

    private static void PredictLinear(NPC n, HitBox[] track)
    {
        Vector2 c = n.Center, v = n.velocity;
        float hw = n.width * 0.5f, hh = n.height * 0.5f;
        bool grav = !n.noGravity;
        float floor = grav ? FloorBelow(c.X, c.Y + hh - 2f) : float.PositiveInfinity;
        track[0] = new HitBox(c.X, c.Y, hw, hh);
        for (int k = 1; k <= Threat.Horizon; k++)
        {
            if (grav && c.Y + hh < floor) v.Y = Math.Min(v.Y + 0.3f, 10f);
            c += v;
            if (grav && c.Y + hh > floor) { c.Y = floor - hh; v.Y = 0f; }
            float g = Grow(k) * 2f;
            track[k] = new HitBox(c.X, c.Y, hw + g, hh + g);
        }
    }

    /// <summary>
    /// AI_020 Spike Ball: circles its chain's anchor (ai[1], ai[2]) at 6-14 px/tick; a straight-line track left the swing's
    /// far side out (wrn16 k_bones: 3 of 5 dungeon deaths were Spike Ball hits at a hunting spot inside the orbit).
    /// </summary>
    private static void PredictOrbit(NPC n, HitBox[] track)
    {
        Vector2 o = new(n.ai[1], n.ai[2]), r = n.Center - o;
        float hw = n.width * 0.5f, hh = n.height * 0.5f, r2 = r.LengthSquared();
        float w = r2 > 1f ? (r.X * n.velocity.Y - r.Y * n.velocity.X) / r2 : 0f;
        track[0] = new HitBox(n.Center.X, n.Center.Y, hw, hh);
        for (int k = 1; k <= Threat.Horizon; k++)
        {
            Vector2 c = o + r.RotatedBy(w * k);
            float g = Grow(k);
            track[k] = new HitBox(c.X, c.Y, hw + g, hh + g);
        }
    }

    // ---------------------------------------------------------------- projectiles

    private static void PredictProjectile(Projectile pr, Threat t)
    {
        HitBox[] track = t.Track;
        float hw = pr.width * 0.5f, hh = pr.height * 0.5f;
        Vector2 c = pr.Center, v = pr.velocity;
        float ai0 = pr.ai[0];
        int updates = 1 + pr.extraUpdates, life = pr.timeLeft;
        bool arrow = pr.aiStyle == ProjAIStyleID.Arrow, falling = pr.aiStyle == ProjAIStyleID.FallingTile, alive = true;
        // Demon Sickles (Projectile.AI aiStyle 18): slow for 30 ticks, then x1.06 a tick up to tick 100. Taken as
        // flying on at the slow speed, a sickle 10 tiles off read as never arriving (wb0: 3 of 12 hell deaths).
        bool sickle = pr.aiStyle == 18 && pr.type is not (ProjectileID.IceSickle or ProjectileID.DeathSickle);
        track[0] = new HitBox(c.X, c.Y, hw, hh);
        for (int k = 1; k <= Threat.Horizon; k++)
        {
            for (int u = 0; u < updates && alive; u++)
            {
                ai0++;
                if (arrow && ai0 >= 15f) v.Y = Math.Min(v.Y + 0.1f, 16f);
                else if (sickle && ai0 >= 30f && ai0 < 100f) v *= 1.06f;
                else if (falling) v.Y = Math.Min(v.Y + 0.41f, 10f);
                c += v;
                if (pr.tileCollide && Solid(c.X, c.Y)) alive = false;
                if (--life <= 0) alive = false;
            }
            float g = 2f + 0.03f * k;
            track[k] = alive ? new HitBox(c.X, c.Y, hw + g, hh + g) : default;
        }
    }

    // ---------------------------------------------------------------- tiles

    public static bool Solid(float wx, float wy)
    {
        int x = (int)(wx / 16f), y = (int)(wy / 16f);
        if (x < 0 || y < 0 || x >= Main.maxTilesX || y >= Main.maxTilesY) return true;
        Tile t = Main.tile[x, y];
        return t.HasTile && !t.IsActuated && Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType];
    }

    private static bool Wet(float wx, float wy)
    {
        int x = (int)(wx / 16f), y = (int)(wy / 16f);
        if (x < 0 || y < 0 || x >= Main.maxTilesX || y >= Main.maxTilesY) return false;
        return Main.tile[x, y].LiquidAmount > 0;
    }

    /// <summary>World Y of the first floor (solid or platform top) at or below wy in column wx; +inf within 40 tiles.</summary>
    public static float FloorBelow(float wx, float wy)
    {
        int x = (int)(wx / 16f), y0 = Math.Max(0, (int)(wy / 16f));
        if (x < 0 || x >= Main.maxTilesX) return float.PositiveInfinity;
        for (int y = y0; y < y0 + 40 && y < Main.maxTilesY; y++)
        {
            Tile t = Main.tile[x, y];
            if (t.HasTile && !t.IsActuated && Main.tileSolid[t.TileType]) return y * 16f;
        }
        return float.PositiveInfinity;
    }
}
