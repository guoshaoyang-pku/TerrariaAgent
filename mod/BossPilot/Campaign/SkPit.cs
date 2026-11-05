using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>
/// The shaft Skeletron's pit volleys drop into (Bosses.SkeletronPit), dug before the summon: two columns, `depth` rows, on level ground
/// outside the dungeon on the side of the world's center. Route type "sk_pit" (count = depth). A Bomb or pick job a runner does in
/// seconds; kept in HouseTask.Planned, so a reload knows it.
/// </summary>
internal sealed class SkPitTask(int depth, int count = 3, int gap = 0) : Step
{
    private const string Key = "sk_pit";
    private const int Spacing = 24, HoleDepth = 2;

    /// <summary>The Hole of a stand dug with gap columns to its piles, either side (Bosses.SkeletronHoles).</summary>
    public static Point Hole(Point stand, int side, int gap) => new(stand.X + side * gap, Surface(stand.X + side * gap));
    private enum Phase { Walk, Dig, Out }

    /// <summary>The finished shafts in digging order, kept across checkpoints.</summary>
    public static List<Point> Pits
    {
        get
        {
            var l = new List<Point>();
            for (int i = 0; HouseTask.Planned.TryGetValue(Key + i, out int[] v) && v is { Length: 3 }; i++) l.Add(new Point(v[0], v[1]));
            return l;
        }
    }

    private Phase phase;
    private int x, rim, phaseTicks, mined, climbs, standX, standRim, cut;
    private readonly Queue<Point> holes = new();
    private string note;

    private static int Surface(int c)
    {
        for (int y = 40; y < Main.worldSurface + 60; y++)
            if (Navigator.SolidTile(c, y)) return y;
        return -1;
    }

    private static bool Diggable(int c, int y)
    {
        Tile t = Main.tile[c, y];
        if (t.LiquidAmount > 0) return false;
        // Falling sand fills the shaft as fast as it is dug (p4: "digging took a minute" on 7 of 10 runs, near the beach).
        if (t.HasTile && TileID.Sets.Falling[t.TileType]) return false;
        return !t.HasTile || !Main.tileDungeon[t.TileType] && t.TileType is not (TileID.Obsidian or TileID.Hellstone or TileID.Ebonstone or TileID.Crimstone or TileID.LihzahrdBrick);
    }

    /// <summary>The nearest site from the Old Man toward the center: level 9 columns either way, every cell of the shaft diggable.</summary>
    private bool Find(Point from)
    {
        int dir = from.X < Main.maxTilesX / 2 ? 1 : -1;
        List<Point> dug = Pits;
        int span = gap + 3, apart = gap > 0 ? 2 * gap + 6 : Spacing;
        for (int d = 25; d < 260; d++)
        {
            int c = from.X + dir * d, s = Surface(c);
            if (s < 0 || dug.Exists(q => Math.Abs(q.X - c) < apart)) continue;
            bool ok = true;
            for (int k = -Math.Max(9, span); k <= Math.Max(10, span) && ok; k++)
                ok = Surface(c + k) is int e && e >= 0 && Math.Abs(e - s) <= 3;
            for (int y = s; y < s + depth + 1 && ok; y++)
                ok = Diggable(c - 1, y) && Diggable(c, y) && Diggable(c + 1, y) && Diggable(c + 2, y);
            if (!ok || !Navigator.SolidTile(c, s + depth) && !Navigator.SolidTile(c + 1, s + depth)) continue;
            (x, rim) = (c, s);
            (standX, standRim) = (c, s);
            cut = depth;
            if (gap > 0)
                foreach (int side in new[] { -1, 1 }) holes.Enqueue(Hole(new Point(c, s), side, gap));
            return true;
        }
        return false;
    }

    public override void Start(Player p)
    {
        if (Pits.Count >= count)
        {
            Result = "success";
            note = "dug already";
            return;
        }
        Next(p);
    }

    private void Next(Player p)
    {
        if (holes.TryDequeue(out Point hole))
        {
            (x, rim, cut) = (hole.X, hole.Y, HoleDepth);
            note += $" hole {x},{rim}";
            Nav.SetGoal(new BoxGoal(x, rim - 1, x + 1, rim - 1));
            phase = Phase.Walk;
            phaseTicks = 0;
            return;
        }
        if (standX != 0)
        {
            HouseTask.Planned[Key + Pits.Count] = [standX, standRim, depth];
            standX = 0;
            if (Pits.Count >= count)
            {
                Result = "success";
                return;
            }
        }
        NPC man = Array.Find(Main.npc, n => n.active && n.type == NPCID.OldMan);
        Point from = man != null ? new Point((int)(man.Center.X / 16f), (int)(man.Center.Y / 16f)) : new Point(Main.dungeonX, Main.dungeonY);
        if (!Find(from))
        {
            Result = Pits.Count > 0 ? "success" : "fail: no level ground for the pit";
            note += $", {Pits.Count} of {count} (no more level ground)";
            return;
        }
        note += $" pit {x},{rim}";
        Nav.Log?.Invoke("sk_pit:" + note);
        Nav.SetGoal(new BoxGoal(x, rim - 1, x + 1, rim - 1));
        phase = Phase.Walk;
        phaseTicks = 0;
    }

    public override void Control(Player p)
    {
        Tick++;
        phaseTicks++;
        switch (phase)
        {
            case Phase.Walk:
                Nav.Control(p);
                if (Nav.Arrived || Math.Abs(p.Center.X / 16f - x - 1) < 1f && Navigator.Grounded(p)) Next(Phase.Dig);
                else if (Nav.Failure != null) Result = "fail: walk: " + Nav.Failure;
                else if (phaseTicks > 7200) Result = "fail: walk timed out";
                return;
            case Phase.Dig:
                Brake(p);
                float mid = (x + 1) * 16f - p.Center.X;
                p.controlRight = mid > 3f;
                p.controlLeft = mid < -3f;
                for (int y = rim; y < rim + cut; y++)
                    foreach (int c in new[] { x, x + 1 })
                        if (Main.tile[c, y].HasTile && Main.tileSolid[Main.tile[c, y].TileType])
                        {
                            UseAt(p, Kit.PickSlot, new Point(c, y));
                            if (phaseTicks > 7200) Result = $"fail: digging took two minutes, at {c},{y} tile {Main.tile[c, y].TileType}, pilot {p.Center / 16f}";
                            return;
                        }
                Next(Phase.Out);
                return;
            case Phase.Out:
                bool grounded = Navigator.Grounded(p);
                p.controlJump = Common.Movement.Bottles.Climb(grounded, p.jump, phaseTicks % 3 == 0, Common.Movement.Bottles.Used(p), Common.Movement.Bottles.Of(p).Length);
                bool above = p.Bottom.Y / 16f < rim + 0.5f;
                p.controlRight = above || p.Center.X / 16f > x + 3;
                if (grounded && p.Center.X / 16f > x + 3)
                {
                    note += $", out at {Tick / 60} s;";
                    Next(p);
                }
                else if (phaseTicks > 300)
                {
                    if (++climbs > 3) Result = "fail: cannot climb out of the pit";
                    phaseTicks = 0;
                }
                return;
        }
    }

    private void Next(Phase ph)
    {
        phase = ph;
        phaseTicks = 0;
    }

    public override object Detail => new { note, x, rim, depth, mined };
}
