using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace BossPilot.Bosses.BeeSkelWof;

/// <summary>
/// Arena locations found from the actual world instead of the spawn column:
/// the real jungle for Queen Bee, a simulated natural route for the Wall of Flesh.
/// </summary>
public static class Sites
{
    private static Point? surfaceJungle, surfaceJungleBuilt, undergroundJungle;

    private static bool Solid(int x, int y)
    {
        Tile t = Main.tile[x, y];
        return t.HasTile && !t.IsActuated && Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType];
    }

    /// <summary>Top of the ground at column x (skips floating islands: needs 12 of the 15 tiles below solid).</summary>
    public static int GroundAt(int x, int y0 = 120)
    {
        for (int y = y0; y < Main.worldSurface + 60; y++)
        {
            if (!Solid(x, y) || Solid(x, y - 1)) continue;
            int n = 0;
            for (int k = 0; k < 15; k++) if (Solid(x, y + k) || Main.tile[x, y + k].LiquidAmount > 0) n++;
            if (n >= 12) return y;
        }
        return (int)Main.worldSurface;
    }

    /// <summary>
    /// Flattest 120-tile stretch of surface jungle (most jungle grass, least height change). The
    /// natural arena gets the best spot; built arenas take the best spot 200+ tiles away from it,
    /// so a flattened arena never replaces the natural terrain in a later attempt.
    /// </summary>
    public static Point SurfaceJungle(bool natural)
    {
        if (natural && surfaceJungle.HasValue) return surfaceJungle.Value;
        if (!natural && surfaceJungleBuilt.HasValue) return surfaceJungleBuilt.Value;
        int w = Main.maxTilesX;
        int[] h = new int[w];
        int[] jg = new int[w];
        for (int x = 50; x < w - 50; x++)
        {
            h[x] = GroundAt(x);
            for (int y = h[x]; y < h[x] + 4; y++)
                if (Main.tile[x, y].HasTile && Main.tile[x, y].TileType == TileID.JungleGrass) jg[x]++;
        }
        float best = float.MaxValue, best2 = float.MaxValue;
        Point site = new(Main.spawnTileX, h[Main.spawnTileX]), site2 = site;
        var scores = new System.Collections.Generic.List<(float score, Point p)>();
        for (int cx = 120; cx < w - 120; cx += 4)
        {
            int jungle = 0, rough = 0, water = 0;
            for (int x = cx - 60; x < cx + 60; x++)
            {
                if (jg[x] > 0) jungle++;
                rough += Math.Abs(h[x + 1] - h[x]);
                if (Main.tile[x, h[x] - 1].LiquidAmount > 0) water++;
            }
            if (jungle < 90) continue;
            float score = rough + water * 2 + Math.Abs(h[cx] - (float)Main.worldSurface) * 0.05f;
            scores.Add((score, new Point(cx, h[cx])));
            if (score < best)
            {
                best = score;
                site = new Point(cx, h[cx]);
            }
        }
        foreach (var (score, pt) in scores)
            if (Math.Abs(pt.X - site.X) >= 200 && score < best2) { best2 = score; site2 = pt; }
        surfaceJungle = site;
        surfaceJungleBuilt = best2 < float.MaxValue ? site2 : site;
        return natural ? site : surfaceJungleBuilt.Value;
    }

    /// <summary>Center of the densest underground jungle (mud + jungle grass) for a 100x50 box.</summary>
    public static Point UndergroundJungle()
    {
        if (undergroundJungle.HasValue) return undergroundJungle.Value;
        int y0 = (int)Main.rockLayer + 10, y1 = Main.UnderworldLayer - 120;
        int bestCount = -1;
        Point site = new(Main.spawnTileX, (int)Main.rockLayer + 60);
        for (int cx = 150; cx < Main.maxTilesX - 150; cx += 25)
        for (int cy = y0 + 50; cy < y1; cy += 20)
        {
            int n = 0;
            for (int x = cx - 50; x < cx + 50; x += 2)
            for (int y = cy - 50; y < cy + 10; y += 2)
            {
                Tile t = Main.tile[x, y];
                if (t.HasTile && (t.TileType == TileID.Mud || t.TileType == TileID.JungleGrass || t.TileType == TileID.Hive)) n++;
            }
            if (n > bestCount)
            {
                bestCount = n;
                site = new Point(cx, cy);
            }
        }
        undergroundJungle = site;
        return site;
    }

    /// <summary>
    /// Picks the natural underworld route by simulation: from drop points every 40 tiles, a narrow
    /// beam search (below) runs each way to screen the candidates; the farthest few are planned again
    /// with the full beam. Movement is the pilot's (Hermes speed, balloon + cloud jumps, water walking,
    /// kernel tile collision). The farthest planned route wins; its per-tick trajectory and inputs are
    /// what the pilot follows during the fight.
    /// </summary>
    public static HellPath HellRouteBySim()
    {
        var saved = (PilotPhysics.MaxRun, PilotPhysics.AccRun, PilotPhysics.RunAcc, PilotPhysics.RunSlow, PilotPhysics.JumpSpeed,
                     PilotPhysics.JumpHeight, PilotPhysics.Gravity, PilotPhysics.MaxFall, PilotPhysics.WaterWalk, PlayerSim.HasCloud);
        PilotPhysics.MaxRun = 4.2f; PilotPhysics.AccRun = 6f; PilotPhysics.RunAcc = 0.112f; PilotPhysics.RunSlow = 0.2f;
        PilotPhysics.JumpSpeed = 6.51f; PilotPhysics.JumpHeight = 20; PilotPhysics.Gravity = 0.4f; PilotPhysics.MaxFall = 10f;
        PilotPhysics.WaterWalk = true; PlayerSim.HasCloud = true;
        HellPath best = null;
        var tried = new System.Collections.Generic.List<(int reach, int x, int dir, SimState s)>();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            for (int x = 200; x < Main.maxTilesX - 200; x += 40)
            {
                var s = new SimState { Pos = new Vector2(x * 16 - 10, (Main.UnderworldLayer + 22) * 16), ReleaseJump = true, Cloud = true };
                if (Overlaps(s, solid: true)) continue;
                for (int t = 0; t < 300; t++)
                {
                    PlayerSim.Step(ref s, 0, false, false);
                    if (s.Vel.Y == 0f && t > 3) break;
                }
                if (s.Vel.Y != 0f || Overlaps(s, solid: false)) continue;
                foreach (int dir in new[] { -1, 1 })
                    tried.Add((PlanPath(s, dir, 2400, 16, 3).Reach, x, dir, s));
            }
            tried.Sort((a, b) => b.reach.CompareTo(a.reach));
            Trace.Line($"route candidates (reach, x, dir) in {sw.ElapsedMilliseconds} ms: " + string.Join(" ", tried.GetRange(0, Math.Min(8, tried.Count)).ConvertAll(c => (c.reach, c.x, c.dir))));
            for (int i = 0; i < Math.Min(4, tried.Count); i++)
            {
                HellPath hp = PlanPath(tried[i].s, tried[i].dir);
                Trace.Line($"  planned from x {tried[i].x} dir {tried[i].dir}: reach {hp.Reach} tiles in {hp.Center.Length} ticks (screen {tried[i].reach})");
                if (best == null || hp.Reach > best.Reach) best = hp;
            }
            if (best != null && best.State.Length > 0)
            {
                int dir = best.Dir;
                best = PlanPath(best.SolidStart(), dir);
            }
        }
        finally
        {
            Trace.Line($"route search {sw.ElapsedMilliseconds} ms");
            if (Trace.Verbose && best != null) DumpMap(best);
            (PilotPhysics.MaxRun, PilotPhysics.AccRun, PilotPhysics.RunAcc, PilotPhysics.RunSlow, PilotPhysics.JumpSpeed,
             PilotPhysics.JumpHeight, PilotPhysics.Gravity, PilotPhysics.MaxFall, PilotPhysics.WaterWalk, PlayerSim.HasCloud) = saved;
        }
        return best ?? new HellPath { Start = new Point(Main.spawnTileX, Main.maxTilesY - 100), Dir = -1, Center = [], Move = [], Jump = [], Down = [], Ground = [], State = [] };
    }

    // Macro actions of the route search: (move relative to the route direction, jump mode).
    // Jump mode 0 none, 1 hold, 2 release one tick then hold (cloud jump / fresh jump), 3 hold down.
    private static readonly (sbyte move, byte jump)[] Acts = [(1, 0), (1, 1), (1, 2), (0, 0), (-1, 0), (-1, 1), (-1, 2), (1, 3), (0, 1)];
    private const int Seg = 8;

    private struct Node
    {
        public SimState S;
        public int Parent;
        public byte Act;
    }

    private static void ActAt(int a, int k, int dir, out int move, out bool jump, out bool down)
    {
        (sbyte m, byte j) = Acts[a];
        move = m * dir;
        jump = j == 1 || (j == 2 && k > 0);
        down = j == 3;
    }

    /// <summary>
    /// Beam search for the farthest dry trajectory from s0 toward dir within maxTicks; returns it tick
    /// by tick. Uses the movement constants currently in PilotPhysics (the live pilot's mid-fight).
    /// </summary>
    public static HellPath PlanPath(SimState s0, int dir, int maxTicks = 4800, int beamWidth = 64, int perBucketCap = 6)
    {
        float x0 = s0.Center.X, y0 = s0.Pos.Y;
        float deathY = (Main.maxTilesY - 40) * 16f;
        var nodes = new System.Collections.Generic.List<Node> { new() { S = s0, Parent = -1, Act = 255 } };
        var beam = new System.Collections.Generic.List<int> { 0 };
        var cand = new System.Collections.Generic.List<(float score, Node n, long key)>();
        var seenKey = new System.Collections.Generic.HashSet<long>();
        var perBucket = new System.Collections.Generic.Dictionary<int, int>();
        int bestNode = 0, bestGen = 0;
        float bestProg = 0f;
        for (int gen = 1; gen * Seg <= maxTicks; gen++)
        {
            cand.Clear();
            foreach (int ni in beam)
            {
                for (int a = 0; a < Acts.Length; a++)
                {
                    SimState s = nodes[ni].S;
                    bool ok = true;
                    for (int k = 0; k < Seg && ok; k++)
                    {
                        ActAt(a, k, dir, out int m, out bool j, out bool d);
                        PlayerSim.Step(ref s, m, j, d);
                        ok = !Overlaps(s, solid: false) && s.Pos.Y < deathY;
                    }
                    if (!ok) continue;
                    float prog = (s.Center.X - x0) * dir;
                    // Progress first; then height (low ground is where pits and lava are), speed and a spare cloud jump.
                    float score = prog - 0.2f * (s.Pos.Y - y0) + 6f * s.Vel.X * dir + (s.Cloud ? 12f : 0f);
                    int vy = s.Vel.Y == 0f ? 0 : s.Vel.Y < 0f ? 1 : 2;
                    long key = ((long)(int)(s.Pos.X / 4f) << 24) ^ ((long)(int)(s.Pos.Y / 4f) << 6) ^ (vy << 2) ^ (s.Cloud ? 2 : 0) ^ (s.Jump > 0 ? 1 : 0);
                    cand.Add((score, new Node { S = s, Parent = ni, Act = (byte)a }, key));
                }
            }
            if (cand.Count == 0) break;
            cand.Sort((p, q) => q.score.CompareTo(p.score));
            beam.Clear();
            seenKey.Clear();
            perBucket.Clear();
            foreach (var (score, n, key) in cand)
            {
                if (!seenKey.Add(key)) continue;
                int bucket = (int)(n.S.Pos.X / 32f);
                perBucket.TryGetValue(bucket, out int used);
                if (used >= perBucketCap) continue;
                perBucket[bucket] = used + 1;
                nodes.Add(n);
                beam.Add(nodes.Count - 1);
                float prog = (n.S.Center.X - x0) * dir;
                if (prog > bestProg + 1f) { bestProg = prog; bestNode = nodes.Count - 1; bestGen = gen; }
                if (beam.Count >= beamWidth) break;
            }
            if (gen - bestGen > 40) break;
        }
        // Backtrack the actions, then replay them for the per-tick trajectory and inputs.
        var acts = new System.Collections.Generic.List<byte>();
        for (int ni = bestNode; nodes[ni].Parent >= 0; ni = nodes[ni].Parent) acts.Add(nodes[ni].Act);
        acts.Reverse();
        int n2 = acts.Count * Seg;
        var hp = new HellPath
        {
            Dir = dir, Reach = (int)(bestProg / 16f),
            Start = new Point((int)(s0.Center.X / 16f), FloorRow(s0)), StartState = s0,
            Center = new Vector2[n2], Move = new sbyte[n2], Jump = new bool[n2], Down = new bool[n2], Ground = new bool[n2],
            State = new SimState[n2],
        };
        SimState r = s0;
        for (int i = 0; i < acts.Count; i++)
        for (int k = 0; k < Seg; k++)
        {
            ActAt(acts[i], k, dir, out int m, out bool j, out bool d);
            PlayerSim.Step(ref r, m, j, d);
            int t = i * Seg + k;
            hp.Center[t] = r.Center; hp.Move[t] = (sbyte)m; hp.Jump[t] = j; hp.Down[t] = d; hp.Ground[t] = r.Vel.Y == 0f;
            hp.State[t] = r;
        }
        return hp;
    }

    /// <summary>Debug: ASCII map of the route's band (# solid, = platform, ~ water, L lava, h honey, o path) to out/hell_map.txt.</summary>
    private static void DumpMap(HellPath hp)
    {
        string dir0 = Common.Headless.HeadlessSim.OutDir;
        if (dir0 == null) return;
        Point start = hp.Start;
        int dir = hp.Dir, reach = hp.Reach;
        int xa = Math.Min(start.X - dir * 80, start.X + dir * (reach + 120)), xb = Math.Max(start.X - dir * 80, start.X + dir * (reach + 120));
        xa = Math.Max(xa, 5); xb = Math.Min(xb, Main.maxTilesX - 5);
        var sb = new System.Text.StringBuilder($"x {xa}..{xb} y {Main.UnderworldLayer}..{Main.maxTilesY - 20} start {start} dir {dir} reach {reach}\n");
        var onPath = new System.Collections.Generic.HashSet<(int, int)>();
        for (int i = 0; i < hp.Center.Length; i++)
        {
            onPath.Add(((int)(hp.Center[i].X / 16f), (int)(hp.Center[i].Y / 16f)));
            if (i % 60 == 0) sb.Append($"path t {i} at {hp.Center[i] / 16f}\n");
        }
        for (int y = Main.UnderworldLayer; y < Main.maxTilesY - 20; y++)
        {
            sb.Append($"{y,5} ");
            for (int x = xa; x <= xb; x++)
            {
                Tile t = Main.tile[x, y];
                char c = onPath.Contains((x, y)) ? 'o' : '.';
                if (t.HasTile && !t.IsActuated && Main.tileSolid[t.TileType]) c = Main.tileSolidTop[t.TileType] ? '=' : '#';
                else if (t.LiquidAmount > 0) c = t.LiquidType == LiquidID.Lava ? 'L' : t.LiquidType == LiquidID.Honey ? 'h' : '~';
                sb.Append(c);
            }
            sb.Append('\n');
        }
        System.IO.File.WriteAllText(System.IO.Path.Combine(dir0, "hell_map.txt"), sb.ToString());
    }

    /// <summary>Tile row the pilot stands on (the harness places the feet 2 px above its top).</summary>
    internal static int FloorRow(in SimState s) => (int)((s.Pos.Y + PlayerSim.H + 2f) / 16f);

    /// <summary>
    /// Landed on a block, not on a liquid surface: water walking only stops a pilot coming down onto
    /// the surface, so one placed a few px into the liquid would sink.
    /// </summary>
    internal static bool OnSolid(in SimState s)
    {
        int y = FloorRow(s);
        for (int x = (int)(s.Pos.X / 16f); x <= (int)((s.Pos.X + PlayerSim.W - 1) / 16f); x++)
            if (Main.tile[x, y].HasTile && Main.tileSolid[Main.tile[x, y].TileType]) return true;
        return false;
    }

    /// <summary>Pilot box touches liquid (solid: false) or a solid tile (solid: true).</summary>
    private static bool Overlaps(in SimState s, bool solid)
    {
        int x0 = (int)(s.Pos.X / 16f), x1 = (int)((s.Pos.X + PlayerSim.W - 1) / 16f);
        int y0 = (int)(s.Pos.Y / 16f), y1 = (int)((s.Pos.Y + PlayerSim.H - 1) / 16f);
        for (int x = x0; x <= x1; x++)
        for (int y = y0; y <= y1; y++)
        {
            if (!WorldGen.InWorld(x, y, 2)) return true;
            if (solid) { if (Solid(x, y)) return true; continue; }
            // Liquid fills the bottom of its tile; water walking stands on that surface (Collision.WaterCollision).
            int liquid = Main.tile[x, y].LiquidAmount;
            if (liquid > 0 && s.Pos.Y + PlayerSim.H > y * 16 + 16 - (liquid / 32 * 2 + 2) + 3) return true;
        }
        return false;
    }
}

/// <summary>
/// A planned natural underworld route: start, direction, and per tick t the input applied (Move,
/// Jump, Down) and the pilot center after it (Center), plus whether the pilot is on the ground then.
/// </summary>
public sealed class HellPath
{
    public Point Start;
    public int Dir, Reach;
    public Vector2[] Center;
    public sbyte[] Move;
    public bool[] Jump, Down, Ground;
    public SimState StartState;
    public SimState[] State;

    /// <summary>
    /// First point of the route on the ground over a block, as a standing start (the drop point may be
    /// a liquid surface, where a pilot placed a few px low would sink).
    /// </summary>
    public SimState SolidStart()
    {
        int i = 0;
        while (i < State.Length - 1 && !(State[i].Vel.Y == 0f && Sites.OnSolid(State[i]))) i++;
        SimState s = State[i];
        s.Vel = Vector2.Zero;
        s.Jump = 0;
        s.ReleaseJump = true;
        s.Cloud = PlayerSim.HasCloud;
        return s;
    }
}
