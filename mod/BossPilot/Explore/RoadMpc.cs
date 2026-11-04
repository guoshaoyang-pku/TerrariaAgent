using System;
using System.Diagnostics;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace BossPilot.Explore;

/// <summary>
/// Flag road_mpc: the walk layer's dodge (user's definition: a search for the move that does not get hit and still completes
/// the goal displacement). After the navigator set this tick's controls, the path's own run is rolled out through the kinematic
/// model; with a hit coming, run, jump, drop and double-jump policies are rolled out too and the cheapest is held for Hold ticks,
/// then searched again. Cost = hits + fall damage + hot tiles + the path left from where the rollout ends (Navigator.PathLeft):
/// no stand bias, and the task is never frozen, the path goes on under it. Enemies that chase are stepped against the rollout's
/// own position each tick (ThreatSet's static tracks assume a pilot holding still, so a moving dodge was scored against where it
/// had been: rd1, 44 deaths against 31 in j_chests); everything else keeps its track. Work edges (mining, bridging, pillaring)
/// and item steps are left to Combat's preempts.
/// </summary>
internal sealed class RoadMpc
{
    private const int H = 45, Hold = 6, Every = 3, MaxSims = 12, Immunity = 40;
    private const float HitWeight = 10f, Near = 26f * 16f;

    private enum Kind : byte { Track, Homing, Eater, Walker }

    /// <summary>One threat as the rollout steps it (ThreatSet.PredictHoming/PredictEater/PredictWalker, player = the rollout).</summary>
    private struct Sim
    {
        public Kind Kind;
        public Threat T;
        public Vector2 C, V;
        public float HW, HH, Speed, Acc, Spread, Ai, Floor;
        public bool Doubled, Eater;
    }

    private static readonly Policy[] Candidates = BuildCandidates();
    private readonly Sim[] sims = new Sim[MaxSims], work = new Sim[MaxSims];
    private int count, tick, holdT = -1;
    private PolicyRun run;

    public int Overrides, Searches;
    public double Ms, MaxMs;

    private static Policy[] BuildCandidates()
    {
        var list = new System.Collections.Generic.List<Policy> { new() { Dir = 0, DirTo = short.MaxValue, CloudDelay = Policy.Never } };
        foreach (sbyte d in new sbyte[] { -1, 1 })
        {
            list.Add(new Policy { Dir = d, DirTo = short.MaxValue, CloudDelay = Policy.Never });
            foreach (byte jh in new byte[] { 6, 15 })
                list.Add(new Policy { Dir = d, DirTo = short.MaxValue, JumpHold = jh, CloudDelay = Policy.Never });
            list.Add(new Policy { Dir = d, DirTo = short.MaxValue, JumpHold = 15, CloudDelay = 0 });
            list.Add(new Policy { Dir = d, DirTo = short.MaxValue, Down = true, CloudDelay = Policy.Never });
        }
        list.Add(new Policy { Dir = 0, DirTo = short.MaxValue, JumpHold = 15, CloudDelay = Policy.Never });
        return list.ToArray();
    }

    /// <summary>After the task's controls. True while this tick's movement is the MPC's.</summary>
    public bool Apply(Player p, Navigator nav, ThreatSet threats)
    {
        long t0 = Stopwatch.GetTimestamp();
        bool held = Step(p, nav, threats);
        double ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        Ms += ms;
        MaxMs = Math.Max(MaxMs, ms);
        return held;
    }

    private bool Step(Player p, Navigator nav, ThreatSet threats)
    {
        if (holdT >= 0 && holdT < Hold && nav.Walking)
        {
            Use(p, run.Next(holdT++, SimState.From(p)));
            return true;
        }
        holdT = -1;
        if (!nav.Walking || p.mount.Active || ++tick % Every != 0) return false;
        Load(p, threats);
        if (count == 0) return false;
        Searches++;
        MoveStats m = MoveStats.From(p);
        SimState s0 = SimState.From(p);
        int immune = p.immune ? p.immuneTime : 0;
        var own = new Policy { Dir = (sbyte)(p.controlRight ? 1 : p.controlLeft ? -1 : 0), DirTo = short.MaxValue, JumpHold = (byte)(p.controlJump ? 15 : 0), CloudDelay = Policy.Never };
        float ownCost = Rollout(own, s0, m, nav, immune, out float ownHarm);
        if (ownHarm <= 0f) return false;
        float best = ownCost;
        Policy pick = own;
        bool any = false;
        foreach (Policy pol in Candidates)
        {
            float cost = Rollout(pol, s0, m, nav, immune, out _);
            if (cost < best) (best, pick, any) = (cost, pol, true);
        }
        if (!any) return false;
        Overrides++;
        run = new PolicyRun(pick);
        holdT = 0;
        Use(p, run.Next(holdT++, s0));
        return true;
    }

    private static void Use(Player p, Input c)
    {
        p.controlLeft = c.Left;
        p.controlRight = c.Right;
        p.controlJump = c.Jump;
        p.controlDown = c.Down;
    }

    private float Rollout(Policy pol, SimState s, MoveStats m, Navigator nav, int immune, out float harm)
    {
        Array.Copy(sims, work, count);
        var r = new PolicyRun(pol);
        int vulnerable = immune, hazard = 0;
        float damage = 0f;
        for (int t = 0; t < H; t++)
        {
            Kinematics.Step(ref s, m, r.Next(t, s));
            harm = float.MaxValue;
            if (s.Lava) return float.MaxValue;
            int k = t + 1;
            HitBox body = HitBox.Of(s.Pos, m.Width, m.Height);
            int dmg = 0;
            for (int i = 0; i < count; i++)
            {
                HitBox b = Advance(ref work[i], body.Center, k);
                if (k > vulnerable && b.HW > 0f && b.Overlaps(body)) dmg = Math.Max(dmg, work[i].T.Damage);
            }
            if (dmg > 0)
            {
                damage += dmg * (k < 30 ? 1f : 0.6f);
                vulnerable = k + Immunity;
            }
            if (Collision.HurtTiles(s.Pos, m.Width, m.Height, null).type >= 0) hazard++;
            if (Combat.OnPlate(s.Pos, m.Width, m.Height)) return float.MaxValue;
        }
        int pending = s.Vel.Y != 0f && !s.WasWet ? Math.Max(0, (int)(s.Pos.Y / 16f) - s.FallStart - 25) * 10 : 0;
        harm = damage + s.Damage + pending + hazard;
        return (damage + s.Damage + pending) * HitWeight + hazard * 15f + nav.PathLeft(s.Node(m.Width, m.Height));
    }

    private static HitBox Advance(ref Sim a, Vector2 player, int k)
    {
        switch (a.Kind)
        {
            case Kind.Homing:
            {
                Vector2 d = player - a.C;
                float len = d.Length();
                if (len > 0.01f) ThreatSet.Accel(ref a.V, d * (a.Speed / len), a.Acc, true);
                a.C += a.V;
                break;
            }
            case Kind.Eater:
            {
                Vector2 d = player - a.C;
                float dist = d.Length();
                Vector2 want = dist > 0f ? d * (a.Speed / dist) : a.V;
                if (a.Eater)
                {
                    if (dist > 100f)
                    {
                        a.Ai += 1f;
                        a.V.Y += a.Ai > 0f ? 0.023f : -0.023f;
                        a.V.X += a.Ai < -100f || a.Ai > 100f ? 0.023f : -0.023f;
                        if (a.Ai > 200f) a.Ai = -200f;
                    }
                    if (dist < 150f) a.V += want * 0.007f;
                }
                ThreatSet.Accel(ref a.V, want, a.Acc, a.Doubled);
                a.C += a.V;
                break;
            }
            case Kind.Walker:
            {
                int dir = player.X < a.C.X ? -1 : 1;
                a.V.X = Math.Clamp(a.V.X + 0.07f * dir, -a.Speed, a.Speed);
                if (ThreatSet.Solid(a.C.X + dir * (a.HW + 2f), a.C.Y + a.HH - 8f) && a.V.Y == 0f) a.V.Y = -6f;
                if (a.C.Y + a.HH < a.Floor || a.V.Y < 0f) a.V.Y = Math.Min(a.V.Y + 0.3f, 10f);
                a.C += a.V;
                if (a.V.Y >= 0f)
                {
                    a.Floor = ThreatSet.FloorBelow(a.C.X, a.C.Y + a.HH - a.V.Y - 2f);
                    if (a.C.Y + a.HH >= a.Floor)
                    {
                        a.C.Y = a.Floor - a.HH;
                        a.V.Y = 0f;
                    }
                }
                break;
            }
            default:
                return a.T.Track[Math.Min(k, Threat.Horizon)];
        }
        float g = 2f + 0.03f * k * a.Spread;
        return new HitBox(a.C.X, a.C.Y, a.HW + g, a.HH + g);
    }

    /// <summary>The nearest threats, chasers as stepping models (speeds as in ThreatSet.PredictNpc; walkers at their measured speed).</summary>
    private void Load(Player p, ThreatSet threats)
    {
        count = 0;
        float near = Near * Near;
        foreach (Threat t in threats.All)
        {
            if (count == MaxSims) break;
            if (Vector2.DistanceSquared(t.Track[0].Center, p.Center) > near) continue;
            ref Sim a = ref sims[count++];
            a = new Sim { Kind = Kind.Track, T = t };
            if (t.Npc < 0) continue;
            NPC n = Main.npc[t.Npc];
            (a.C, a.V, a.HW, a.HH, a.Ai, a.Spread) = (n.Center, n.velocity, n.width * 0.5f, n.height * 0.5f, n.ai[0], 1f);
            switch (n.aiStyle)
            {
                case NPCAIStyleID.Flying:
                    a.Kind = Kind.Eater;
                    (a.Speed, a.Acc) = n.type switch
                    {
                        NPCID.EaterofSouls or NPCID.Crimera => (4f, Main.expertMode && n.type == NPCID.EaterofSouls ? 0.035f : 0.02f),
                        NPCID.Hornet or >= 231 and <= 235 => (3.5f, 0.021f),
                        NPCID.MeteorHead => (1f, 0.03f),
                        _ => (6f, 0.05f),
                    };
                    a.Eater = n.type is NPCID.EaterofSouls or NPCID.Crimera;
                    a.Doubled = !a.Eater && n.type is not (NPCID.Hornet or >= 231 and <= 235);
                    break;
                case NPCAIStyleID.DemonEye:
                    (a.Kind, a.Speed, a.Acc) = (Kind.Homing, 4f, 0.1f);
                    break;
                case NPCAIStyleID.Bat: // Hellbats run at up to 6-7 (NPC.AI aiStyle 14), the cave bats at 4
                    (a.Kind, a.Speed, a.Acc, a.Spread) = (Kind.Homing, n.type == NPCID.Hellbat ? 6f : 4f, 0.1f, 2f);
                    break;
                case NPCAIStyleID.Spider: // Blood Crawlers on walls among them
                    (a.Kind, a.Speed, a.Acc) = (Kind.Homing, Math.Max(2f, n.velocity.Length()), 0.12f);
                    break;
                case NPCAIStyleID.Worm when n.realLife < 0 || n.realLife == n.whoAmI: // heads; the body keeps its track
                    (a.Kind, a.Speed, a.Acc, a.Spread) = (Kind.Homing, Math.Max(n.velocity.Length(), 6f), 0.12f, 2f);
                    break;
                case NPCAIStyleID.Fighter: // Zombies, Face Monsters, Blood Crawlers on the ground
                    (a.Kind, a.Speed, a.Spread) = (Kind.Walker, Math.Max(1.5f, Math.Abs(n.velocity.X)), 2f);
                    a.Floor = ThreatSet.FloorBelow(a.C.X, a.C.Y + a.HH - 2f);
                    break;
            }
        }
    }
}
