using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;

namespace BossPilot.Explore;

/// <summary>
/// RoadMpc's long search (flag road_mpc2; user: the MPC could look much further, equivalent states compressed): macro actions
/// (run left, right or none, jump held or not, drop) through 3 s, 6-tick steps first and 36-tick steps last, beam-limited, states
/// merged per step on tile cell, speed, footing, immunity, kills and the nearest live threat's coarse cell, the cheapest kept.
/// Each node carries its own threats, stepped against that node's body. The shots the pilot will fire are in the rollout too
/// (one per weapon use at the nearest threat in range), so a predicted kill takes its threat out of the rest of the plan.
/// Terminal cost: the path left. The last search's best line is kept (Line): the shot solver aims against it.
/// </summary>
internal sealed partial class RoadMpc
{
    private static readonly int[] Lengths = [6, 6, 6, 6, 12, 12, 12, 12, 36, 36, 36];
    private const int SimCap = 1800, ShotRange = 18 * 16;

    private struct Macro { public sbyte Dir; public bool Jump, Down; }

    private sealed class Node
    {
        public SimState S;
        public Sim[] Th = new Sim[MaxSims];
        public float G, Rank;
        public int Vulnerable, Kills, NextShot, Parent = -1, Time;
        public Macro Act;
        public float Harm;
    }

    private readonly List<Node> arena = [];
    private int arenaUsed, simTicks;
    private readonly Dictionary<long, int> seen = [];
    private readonly List<int> frontier = [], next = [];
    private readonly Vector2[] line = new Vector2[Threat.Horizon + 1];
    private int lineLen;
    private Macro[] planActs = new Macro[Lengths.Length];
    private int planStep, planLeft, planCount;
    public int DeepSearches, MaxSimTicks;

    private Node Rent()
    {
        if (arenaUsed == arena.Count) arena.Add(new Node());
        return arena[arenaUsed++];
    }

    private static Macro[] Actions(int depth, int pathDir)
    {
        int d = pathDir == 0 ? 1 : pathDir;
        if (depth < 4)
            return [new() { Dir = (sbyte)d }, new() { Dir = (sbyte)d, Jump = true }, new() { Dir = 0 }, new() { Dir = (sbyte)-d }, new() { Dir = (sbyte)-d, Jump = true }, new() { Dir = 0, Jump = true }, new() { Dir = (sbyte)d, Down = true }];
        if (depth < 8) return [new() { Dir = (sbyte)d }, new() { Dir = (sbyte)d, Jump = true }, new() { Dir = 0 }, new() { Dir = (sbyte)-d }];
        return [new() { Dir = (sbyte)d }, new() { Dir = (sbyte)d, Jump = true }];
    }

    /// <summary>The search from here; best first action into planActs. Returns the best line's harm, or -1 with no line.</summary>
    private float Deep(SimState s0, MoveStats m, Navigator nav, int immune, int pathDir, int shotDamage, int useTime)
    {
        arenaUsed = 0;
        simTicks = 0;
        DeepSearches++;
        Node root = Rent();
        root.S = s0;
        Array.Copy(sims, root.Th, count);
        (root.G, root.Vulnerable, root.Kills, root.NextShot, root.Parent, root.Time, root.Harm) = (0f, immune, 0, 0, -1, 0, 0f);
        frontier.Clear();
        frontier.Add(0);
        int best = -1;
        float bestRank = float.MaxValue;
        for (int depth = 0; depth < Lengths.Length; depth++)
        {
            int beam = depth < 4 ? 6 : depth < 8 ? 4 : 2, len = Lengths[depth];
            seen.Clear();
            next.Clear();
            Macro[] acts = Actions(depth, pathDir);
            foreach (int i in frontier)
                foreach (Macro a in acts)
                {
                    if (simTicks >= SimCap) break;
                    Node n = Rent();
                    Node from = arena[i];
                    n.S = from.S;
                    Array.Copy(from.Th, n.Th, count);
                    (n.G, n.Vulnerable, n.Kills, n.NextShot, n.Parent, n.Time, n.Act, n.Harm) = (from.G, from.Vulnerable, from.Kills, from.NextShot, i, from.Time, a, from.Harm);
                    if (!Run(n, a, len, m, shotDamage, useTime)) { arenaUsed--; continue; }
                    Point cell = n.S.Node(m.Width, m.Height);
                    n.Rank = n.G + nav.PathLeft(cell);
                    long key = Key(n, cell);
                    if (seen.TryGetValue(key, out int other))
                    {
                        if (arena[other].Rank <= n.Rank) { arenaUsed--; continue; }
                        next.Remove(other);
                    }
                    seen[key] = arenaUsed - 1;
                    next.Add(arenaUsed - 1);
                }
            if (next.Count == 0) break;
            next.Sort((a, b) => arena[a].Rank.CompareTo(arena[b].Rank));
            if (next.Count > beam) next.RemoveRange(beam, next.Count - beam);
            frontier.Clear();
            frontier.AddRange(next);
            if (arena[next[0]].Rank < bestRank || depth >= 3) (best, bestRank) = (next[0], arena[next[0]].Rank);
            if (simTicks >= SimCap) break;
        }
        MaxSimTicks = Math.Max(MaxSimTicks, simTicks);
        if (best < 0) return -1f;
        // The line back to the root: its macros, and the body along it for the shot solver.
        planCount = 0;
        for (int i = best; arena[i].Parent >= 0; i = arena[i].Parent) planCount++;
        int k = planCount;
        for (int i = best; arena[i].Parent >= 0; i = arena[i].Parent) planActs[--k] = arena[i].Act;
        planStep = 0;
        planLeft = 0;
        Line(s0, m);
        return arena[best].Harm;
    }

    /// <summary>The body along the plan, tick by tick, for Solve.</summary>
    private void Line(SimState s, MoveStats m)
    {
        line[0] = s.Pos + new Vector2(m.Width, m.Height) * 0.5f;
        int t = 0;
        for (int d = 0; d < planCount && t < Threat.Horizon; d++)
            for (int i = 0; i < Lengths[d] && t < Threat.Horizon; i++)
            {
                Kinematics.Step(ref s, m, Inputs(planActs[d]));
                line[++t] = s.Pos + new Vector2(m.Width, m.Height) * 0.5f;
            }
        lineLen = t;
    }

    private static Input Inputs(Macro a) => new() { Left = a.Dir < 0, Right = a.Dir > 0, Jump = a.Jump, Down = a.Down };

    private bool Run(Node n, Macro a, int len, MoveStats m, int shotDamage, int useTime)
    {
        Input c = Inputs(a);
        for (int t = 0; t < len; t++)
        {
            simTicks++;
            n.Time++;
            int k = n.Time;
            Kinematics.Step(ref n.S, m, c);
            if (n.S.Lava || Combat.OnPlate(n.S.Pos, m.Width, m.Height)) return false;
            HitBox body = HitBox.Of(n.S.Pos, m.Width, m.Height);
            int dmg = 0, near = -1;
            float nearD = ShotRange;
            for (int i = 0; i < count; i++)
            {
                if ((n.Kills & 1 << i) != 0) continue;
                HitBox b = Advance(ref n.Th[i], body.Center, Math.Min(k, Threat.Horizon));
                if (k > n.Vulnerable && b.HW > 0f && b.Overlaps(body)) dmg = Math.Max(dmg, n.Th[i].T.Damage);
                float d = Vector2.Distance(b.Center, body.Center);
                if (n.Th[i].T.Npc >= 0 && b.HW > 0f && d < nearD) (near, nearD) = (i, d);
            }
            if (dmg > 0)
            {
                float w = dmg * (k < 60 ? 1f : k < 120 ? 0.7f : 0.4f);
                n.Harm += w;
                n.G += w * HitWeight;
                n.Vulnerable = k + Immunity;
            }
            // The shot of this use: into the nearest threat, killing it on the tick it lands.
            if (near >= 0 && k >= n.NextShot && shotDamage > 0)
            {
                n.NextShot = k + useTime;
                n.Th[near].Life -= Math.Max(1, shotDamage - n.Th[near].Armor / 2);
                if (n.Th[near].Life <= 0) n.Kills |= 1 << near;
            }
        }
        if (Collision.HurtTiles(n.S.Pos, m.Width, m.Height, null).type >= 0) n.G += 15f * len;
        n.G += n.S.Damage * HitWeight;
        n.S.Damage = 0;
        return true;
    }

    private long Key(Node n, Point cell)
    {
        int vx = (int)Math.Round(n.S.Vel.X / 1.5f) + 8, vy = n.S.Vel.Y == 0f ? 0 : n.S.Vel.Y < 0f ? 1 : 2;
        int imm = Math.Clamp((n.Vulnerable - n.Time) / 15, 0, 3), jump = n.S.Jump > 0 ? 1 : 0, cloud = n.S.CloudAvail ? 1 : 0;
        long near = 0;
        float d = float.MaxValue;
        for (int i = 0; i < count; i++)
        {
            if ((n.Kills & 1 << i) != 0 || n.Th[i].Kind == Kind.Track) continue;
            float e = Vector2.DistanceSquared(n.Th[i].C, n.S.Pos);
            if (e < d) (d, near) = (e, ((long)(n.Th[i].C.X / 64f) & 255) << 8 | (long)(n.Th[i].C.Y / 64f) & 255);
        }
        return (long)cell.X | (long)cell.Y << 13 | (long)vx << 25 | (long)vy << 30 | (long)imm << 32 | (long)jump << 34 | (long)cloud << 35 | (long)(n.Kills & 255) << 36 | near << 44;
    }

    /// <summary>
    /// The shot for this tick, or false: the target stepped along the plan's own body, the aim solved for each meeting tick from the
    /// real flight (speed, delay, gravity, a thrown weapon's drag) at a point in the upper body, then flown tick by tick with its box
    /// against tiles and the target. Fired only on a predicted hit (sh2: 196 of 1905 shots went into the ground a tile short).
    /// </summary>
    public bool Solve(Player p, Threat target, float speed, float grav, float delay, out Vector2 aim)
    {
        aim = default;
        if (speed <= 0.1f || target.Npc < 0) return false;
        Sim a = default;
        bool found = false;
        for (int i = 0; i < count && !found; i++)
            if (sims[i].T == target) (a, found) = (sims[i], true);
        if (!found) a = Build(target, p);
        int horizon = MaxFlight;
        Span<Vector2> at = stackalloc Vector2[horizon + 1];
        at[0] = Main.npc[target.Npc].Center;
        float hw = Main.npc[target.Npc].width * 0.5f, hh = Main.npc[target.Npc].height * 0.5f;
        for (int k = 1; k <= horizon; k++)
        {
            Vector2 body = lineLen > 0 ? line[Math.Min(k + (int)(Main.GameUpdateCount - lastDeep), lineLen)] : p.Center + p.velocity * k;
            at[k] = Advance(ref a, body, k).Center;
        }
        Vector2 from = p.RotatedRelativePoint(p.MountedCenter) + p.velocity;
        foreach (float high in High)
        {
            int ft = (int)(Vector2.Distance(from, at[0]) / speed) + 1;
            for (int it = 0; it < 4; it++)
            {
                Vector2 q = at[Math.Min(ft, horizon)] - new Vector2(0f, hh * high);
                float g = Math.Max(0f, ft - delay);
                Vector2 disp = q - from - new Vector2(0f, 0.5f * grav * g * (g + 1f));
                ft = Math.Clamp((int)MathF.Round(disp.Length() / speed), 1, horizon);
                aim = from + disp;
            }
            if (Fly(from, aim, speed, grav, delay, at, hw, hh, horizon)) return true;
        }
        return false;
    }

    public static Vector2 SolvedArrow10, SolvedMeet;
    public static int SolvedTick;

    /// <summary>
    /// The longest flight fired: v3's misses met the target 34-40 px from where it was predicted (hits 18), past its half width,
    /// and the error is 10-20 px at 15 ticks and doubles by 30 (dg): past this the shot is a guess, whatever the solver says.
    /// </summary>
    private const int MaxFlight = 16;

    private static readonly float[] High = [0.35f, 0f, 0.65f];

    private static bool Fly(Vector2 from, Vector2 aim, float speed, float grav, float delay, Span<Vector2> at, float hw, float hh, int horizon)
    {
        Vector2 v = aim - from, pos = from;
        if (v.LengthSquared() < 1f) return false;
        v = Vector2.Normalize(v) * speed;
        bool thrown = grav >= 0.3f;
        for (int k = 1; k <= horizon; k++)
        {
            if (k > delay)
            {
                v.Y = Math.Min(v.Y + grav, 16f);
                if (thrown) v.X *= 0.97f;
            }
            pos += v;
            SolvedArrow10 = k == 10 ? pos : SolvedArrow10;
            Vector2 c = at[k];
            // The target's box less 2 px: a graze of the model is no hit.
            if (Math.Abs(pos.X - c.X) < hw + 3f && Math.Abs(pos.Y - c.Y) < hh + 3f)
            {
                (SolvedMeet, SolvedTick) = (c, k);
                if (k < 10) SolvedArrow10 = default;
                return true;
            }
            if (Collision.SolidCollision(pos - new Vector2(5f), 10, 10)) return false;
        }
        return false;
    }
}
