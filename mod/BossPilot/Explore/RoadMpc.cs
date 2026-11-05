using System;
using System.Collections.Generic;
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
internal sealed partial class RoadMpc
{
    private const int H = 45, Hold = 6, Every = 3, MaxSims = 12, Immunity = 40;
    private const float HitWeight = 10f, Near = 26f * 16f;

    private enum Kind : byte { Track, Homing, Eater, Walker, Bat, Worm }

    /// <summary>One threat as the rollout steps it (ThreatSet.PredictHoming/PredictEater/PredictWalker, player = the rollout).</summary>
    private struct Sim
    {
        public Kind Kind;
        public Threat T;
        public Vector2 C, V;
        public float HW, HH, Speed, Acc, Spread, Ai, Floor;
        public bool Doubled, Eater;
        public int Life, Armor;
    }

    private static readonly Policy[] Candidates = BuildCandidates();
    private readonly Sim[] sims = new Sim[MaxSims], work = new Sim[MaxSims];
    private int count, tick, holdT = -1;
    private PolicyRun run;

    public int Overrides, Searches;
    public double Ms, MaxMs;

    /// <summary>One search as the hit diagnostic reads it: what the path's own run was predicted to take, whether any move was predicted free, what was done.</summary>
    private readonly record struct Snap(uint Tick, float OwnHarm, bool AnyFree, bool TookFree);

    private readonly Snap[] snaps = new Snap[32];
    private int snapAt;

    private readonly record struct Due(uint Tick, int Npc, int Type, int Lead, Vector2 At);

    private readonly System.Collections.Generic.List<Due> dues = [];
    private readonly Vector2[,] capture = new Vector2[MaxSims, 3];
    private bool capturing;
    private uint lastCapture;
    /// <summary>Per enemy type and lead (15/30/45 ticks): samples and summed px between predicted and real position.</summary>
    public readonly System.Collections.Generic.SortedDictionary<string, float[]> Error = [];
    /// <summary>Every real hit by class: unseen (searches saw none coming), took_free_hit (a free move taken, hit anyway), free_not_taken, no_free (none predicted free), no_search (no search in the last 45 ticks: a fight or a work edge).</summary>
    public readonly System.Collections.Generic.SortedDictionary<string, int> HitClass = [];

    /// <summary>Once a tick from Combat.Begin: predictions come due against where the NPC really is.</summary>
    public void Tick()
    {
        uint now = Main.GameUpdateCount;
        for (int i = dues.Count - 1; i >= 0; i--)
        {
            Due d = dues[i];
            if (now < d.Tick) continue;
            dues.RemoveAt(i);
            NPC n = Main.npc[d.Npc];
            if (!n.active || n.type != d.Type) continue;
            string name = Lang.GetNPCNameValue(d.Type);
            if (!Error.TryGetValue(name, out float[] e)) Error[name] = e = new float[6];
            int k = d.Lead / 15 - 1;
            e[k * 2]++;
            e[k * 2 + 1] += Vector2.Distance(n.Center, d.At);
        }
    }

    /// <summary>A real hit: sorted by what the searches of the last 45 ticks saw.</summary>
    public string NoteHit(string by)
    {
        uint now = Main.GameUpdateCount;
        bool any = false, predicted = false, free = false, took = false;
        foreach (Snap s in snaps)
        {
            if (s.Tick == 0 || now - s.Tick > H) continue;
            any = true;
            if (s.OwnHarm > 0f) predicted = true;
            free |= s.AnyFree;
            took |= s.TookFree;
        }
        string how = !any ? "no_search" : !predicted ? "unseen" : took ? "took_free_hit" : free ? "free_not_taken" : "no_free";
        foreach (string key in new[] { how, by + "/" + how }) HitClass[key] = HitClass.GetValueOrDefault(key) + 1;
        return how;
    }

    private void Snapshot(float own, bool free, bool took) => snaps[snapAt++ % snaps.Length] = new Snap(Main.GameUpdateCount, own, free, took);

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

    /// <summary>Flag road_mpc2: the long search, attacks in the plan, work edges and fights covered (RoadPlan).</summary>
    public static bool V2;
    /// <summary>The kernel's bat and worm models and boxes sized by measured error (flags road_mpc2, fight_mpc).</summary>
    public static bool Models;

    private int lastHits;
    private uint lastDeep;
    public int ShotDamage, UseTime = 20;

    private bool StepDeep(Player p, Navigator nav, ThreatSet threats)
    {
        Load(p, threats);
        if (count == 0 || !nav.Walking)
        {
            lineLen = 0;
            planCount = 0;
            return false;
        }
        uint now = Main.GameUpdateCount;
        bool surprise = p.immune && p.immuneTime > Immunity - 3 && now - lastDeep > 3;
        if (planStep < planCount && !surprise && now - lastDeep < Hold)
        {
            FollowPlan(p);
            return true;
        }
        Searches++;
        MoveStats m = MoveStats.From(p);
        SimState s0 = SimState.From(p);
        int immune = p.immune ? p.immuneTime : 0;
        int dir = p.controlRight ? 1 : p.controlLeft ? -1 : 0;
        var own = new Policy { Dir = (sbyte)dir, DirTo = short.MaxValue, JumpHold = (byte)(p.controlJump ? 15 : 0), CloudDelay = Policy.Never };
        Rollout(own, s0, m, nav, immune, out float ownHarm);
        lineLen = 0;
        lastDeep = now;
        planCount = 0;
        if (ownHarm <= 0f)
        {
            Snapshot(0f, true, false);
            Predict(own, s0, m, nav, immune);
            return false;
        }
        float harm = Deep(s0, m, nav, immune, dir, ShotDamage, UseTime);
        Snapshot(ownHarm, harm == 0f, harm == 0f);
        if (harm < 0f || harm >= ownHarm)
        {
            planCount = 0;
            return false;
        }
        Overrides++;
        FollowPlan(p);
        return true;
    }

    private void FollowPlan(Player p)
    {
        if (planLeft <= 0 && planStep < planCount) planLeft = Lengths[planStep];
        Use(p, Inputs(planActs[planStep]));
        if (--planLeft <= 0) planStep++;
    }

    /// <summary>A shot on its way that will kill: out of the plan until it lands.</summary>
    public void Doom(int npc, int ticks) => doomed[npc] = Main.GameUpdateCount + (uint)ticks;

    /// <summary>
    /// Flag fight_mpc: the feet of the stop-and-fight layer from the same search (sp, 54 runs a bench: 278 of 418 and 545 of 751 hits
    /// with no search running came in a fight): hits and hot tiles, no path to keep to, a small charge on moving so the aim stays
    /// steady when nothing is coming. The shots stay Combat's. True while this tick's feet are the search's.
    /// </summary>
    public bool Fight(Player p, ThreatSet threats)
    {
        long t0 = Stopwatch.GetTimestamp();
        bool held = FightStep(p, threats);
        double ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        Ms += ms;
        MaxMs = Math.Max(MaxMs, ms);
        return held;
    }

    private bool FightStep(Player p, ThreatSet threats)
    {
        if (holdT >= 0 && holdT < Hold)
        {
            Use(p, run.Next(holdT++, SimState.From(p)));
            return true;
        }
        holdT = -1;
        if (p.mount.Active || ++tick % Every != 0) return false;
        Load(p, threats);
        bool hot = Combat.HotMove && Collision.HurtTiles(p.position, p.width, p.height, null).type >= 0;
        if (count == 0 && !hot) return false;
        Searches++;
        MoveStats m = MoveStats.From(p);
        SimState s0 = SimState.From(p);
        int immune = p.immune ? p.immuneTime : 0;
        var stand = new Policy { Dir = 0, DirTo = short.MaxValue, CloudDelay = Policy.Never };
        float standCost = Rollout(stand, s0, m, null, immune, out float standHarm);
        if (standHarm <= 0f)
        {
            Snapshot(0f, true, false);
            return false;
        }
        float best = standCost, pickHarm = standHarm;
        Policy pick = stand;
        bool any = false, free = false;
        foreach (Policy pol in Candidates)
        {
            float cost = Rollout(pol, s0, m, null, immune, out float harm);
            free |= harm <= 0f;
            if (cost < best) (best, pick, any, pickHarm) = (cost, pol, true, harm);
        }
        Snapshot(standHarm, free, pickHarm <= 0f);
        Predict(pick, s0, m, null, immune);
        if (!any) return false;
        Overrides++;
        run = new PolicyRun(pick);
        holdT = 0;
        Use(p, run.Next(holdT++, s0));
        return true;
    }

    private bool Step(Player p, Navigator nav, ThreatSet threats)
    {
        if (V2) return StepDeep(p, nav, threats);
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
        if (ownHarm <= 0f)
        {
            Snapshot(0f, true, false);
            Predict(own, s0, m, nav, immune);
            return false;
        }
        float best = ownCost, pickHarm = ownHarm;
        Policy pick = own;
        bool any = false, free = false;
        foreach (Policy pol in Candidates)
        {
            float cost = Rollout(pol, s0, m, nav, immune, out float harm);
            free |= harm <= 0f;
            if (cost < best) (best, pick, any, pickHarm) = (cost, pol, true, harm);
        }
        Snapshot(ownHarm, free, pickHarm <= 0f);
        Predict(pick, s0, m, nav, immune);
        if (!any) return false;
        Overrides++;
        run = new PolicyRun(pick);
        holdT = 0;
        Use(p, run.Next(holdT++, s0));
        return true;
    }

    /// <summary>Twice a second: the taken rollout again, its enemy positions at 15/30/45 ticks kept to compare with the real ones.</summary>
    private void Predict(Policy pol, SimState s, MoveStats m, Navigator nav, int immune)
    {
        uint now = Main.GameUpdateCount;
        if (now - lastCapture < 30) return;
        lastCapture = now;
        capturing = true;
        Rollout(pol, s, m, nav, immune, out _);
        capturing = false;
        for (int i = 0; i < count; i++)
            if (sims[i].T.Npc >= 0)
                for (int j = 0; j < 3; j++)
                    if (capture[i, j] != Vector2.Zero) dues.Add(new Due(now + (uint)(15 * (j + 1)), sims[i].T.Npc, sims[i].T.Type, 15 * (j + 1), capture[i, j]));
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
        Vector2 start = s.Pos;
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
                if (capturing && k % 15 == 0) capture[i, k / 15 - 1] = b.Center;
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
        float rest = nav != null ? nav.PathLeft(s.Node(m.Width, m.Height)) : Vector2.Distance(s.Pos, start) / 16f * 0.5f;
        return (damage + s.Damage + pending) * HitWeight + hazard * 15f + rest;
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
            case Kind.Bat:
            {
                // NPC.AI aiStyle 14 (Hellbats, Demons, cave bats): each axis on its own toward the target, 0.1 up to 4 across and
                // 0.04 up to 1.5 up and down, half speed back on a wall or floor.
                int dx = player.X < a.C.X ? -1 : 1, dy = player.Y < a.C.Y ? -1 : 1;
                a.V.X = Math.Clamp(a.V.X + dx * (a.Acc + (a.V.X * dx < 0f ? -a.Acc * 0.5f : 0f)), -a.Speed, a.Speed);
                a.V.Y = Math.Clamp(a.V.Y + dy * (a.Ai + (a.V.Y * dy < 0f ? -a.Ai * 0.75f : 0f)), -1.5f, 1.5f);
                if (ThreatSet.Solid(a.C.X + a.V.X + Math.Sign(a.V.X) * a.HW, a.C.Y)) a.V.X = -0.5f * a.V.X;
                if (ThreatSet.Solid(a.C.X, a.C.Y + a.V.Y + Math.Sign(a.V.Y) * a.HH)) a.V.Y = -0.5f * a.V.Y;
                a.C += a.V;
                break;
            }
            case Kind.Worm:
            {
                // NPC.AI_006 head: homing while in tiles, falling at 0.11 in open air (a Bone Serpent over the hell caverns).
                if (ThreatSet.Solid(a.C.X, a.C.Y) || ThreatSet.Solid(a.C.X, a.C.Y + 24f) || ThreatSet.Solid(a.C.X + 24f, a.C.Y) || ThreatSet.Solid(a.C.X - 24f, a.C.Y))
                {
                    Vector2 d = player - a.C;
                    float len = d.Length();
                    if (len > 0.01f) ThreatSet.Accel(ref a.V, d * (a.Speed / len), a.Acc, true);
                }
                else a.V.Y = Math.Min(a.V.Y + 0.11f, a.Speed);
                a.C += a.V;
                break;
            }
            default:
                return a.T.Track[Math.Min(k, Threat.Horizon)];
        }
        // V2: the box grows with the model's measured error (dg: 10-20 px at 15 ticks, 30-50 at 45).
        float g = 2f + (Models ? 0.4f : 0.03f) * k * a.Spread;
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
            if (doomed.TryGetValue(t.Npc, out uint until) && Main.GameUpdateCount < until) continue;
            if (Vector2.DistanceSquared(t.Track[0].Center, p.Center) > near) continue;
            sims[count++] = Build(t, p);
        }
    }

    /// <summary>NPCs a shot in the air is predicted to kill, until it lands: out of the plan.</summary>
    private readonly Dictionary<int, uint> doomed = [];

    private static Sim Build(Threat t, Player p)
    {
        Sim a = new() { Kind = Kind.Track, T = t };
        if (t.Npc < 0) return a;
        NPC n = Main.npc[t.Npc];
        (a.C, a.V, a.HW, a.HH, a.Ai, a.Spread, a.Life, a.Armor) = (n.Center, n.velocity, n.width * 0.5f, n.height * 0.5f, n.ai[0], 1f, n.life, n.defense);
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
            case NPCAIStyleID.Bat:
                if (Models) (a.Kind, a.Speed, a.Acc, a.Ai) = (Kind.Bat, 4f, 0.1f, 0.04f);
                else (a.Kind, a.Speed, a.Acc, a.Spread) = (Kind.Homing, n.type == NPCID.Hellbat ? 6f : 4f, 0.1f, 2f);
                break;
            case NPCAIStyleID.Spider: // Blood Crawlers on walls among them
                (a.Kind, a.Speed, a.Acc) = (Kind.Homing, Math.Max(2f, n.velocity.Length()), 0.12f);
                break;
            case NPCAIStyleID.Worm when n.realLife < 0 || n.realLife == n.whoAmI: // heads; the body keeps its track
                if (Models) (a.Kind, a.Speed, a.Acc, a.Spread) = (Kind.Worm, Math.Max(n.velocity.Length(), 8f), 0.07f, 2f);
                else (a.Kind, a.Speed, a.Acc, a.Spread) = (Kind.Homing, Math.Max(n.velocity.Length(), 6f), 0.12f, 2f);
                break;
            case NPCAIStyleID.Fighter: // Zombies, Face Monsters, Blood Crawlers on the ground
                (a.Kind, a.Speed, a.Spread) = (Kind.Walker, Math.Max(1.5f, Math.Abs(n.velocity.X)), 2f);
                a.Floor = ThreatSet.FloorBelow(a.C.X, a.C.Y + a.HH - 2f);
                break;
        }
        return a;
    }
}
