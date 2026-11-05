using System;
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
internal sealed class SkPitTask(int depth) : Step
{
    private const string Key = "sk_pit";
    private enum Phase { Walk, Dig, Out }

    public static Point? Pit => HouseTask.Planned.TryGetValue(Key, out int[] v) && v is { Length: 3 } ? new Point(v[0], v[1]) : null;
    private static int Depth => HouseTask.Planned.TryGetValue(Key, out int[] v) && v is { Length: 3 } ? v[2] : 0;

    private Phase phase;
    private int x, rim, phaseTicks, mined, climbs;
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
        for (int d = 25; d < 220; d++)
        {
            int c = from.X + dir * d, s = Surface(c);
            if (s < 0) continue;
            bool ok = true;
            for (int k = -9; k <= 10 && ok; k++)
                ok = Surface(c + k) is int e && e >= 0 && Math.Abs(e - s) <= 3;
            for (int y = s; y < s + depth + 1 && ok; y++)
                ok = Diggable(c - 1, y) && Diggable(c, y) && Diggable(c + 1, y) && Diggable(c + 2, y);
            if (!ok || !Navigator.SolidTile(c, s + depth) && !Navigator.SolidTile(c + 1, s + depth)) continue;
            (x, rim) = (c, s);
            return true;
        }
        return false;
    }

    public override void Start(Player p)
    {
        if (Pit is Point held && Depth > 0)
        {
            int open = 0;
            for (int y = held.Y; y < held.Y + Depth; y++) if (!Navigator.SolidTile(held.X, y)) open++;
            if (open >= Depth - 3)
            {
                Result = "success";
                note = "dug already";
                return;
            }
        }
        NPC man = Array.Find(Main.npc, n => n.active && n.type == NPCID.OldMan);
        Point from = man != null ? new Point((int)(man.Center.X / 16f), (int)(man.Center.Y / 16f)) : new Point(Main.dungeonX, Main.dungeonY);
        if (!Find(from))
        {
            Result = "fail: no level ground for the pit";
            return;
        }
        note = $"pit {x},{rim} from {from.X},{from.Y}";
        Nav.Log?.Invoke("sk_pit: " + note);
        Nav.SetGoal(new BoxGoal(x, rim - 1, x + 1, rim - 1));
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
                for (int y = rim; y < rim + depth; y++)
                    foreach (int c in new[] { x, x + 1 })
                        if (Navigator.SolidTile(c, y))
                        {
                            UseAt(p, Kit.PickSlot, new Point(c, y));
                            if (phaseTicks > 7200) Result = $"fail: digging took two minutes, at {c},{y} tile {Main.tile[c, y].TileType}, pilot {p.Center / 16f}";
                            return;
                        }
                HouseTask.Planned[Key] = [x, rim, depth];
                Next(Phase.Out);
                return;
            case Phase.Out:
                bool grounded = Navigator.Grounded(p);
                p.controlJump = Common.Movement.Bottles.Climb(grounded, p.jump, phaseTicks % 3 == 0, Common.Movement.Bottles.Used(p), Common.Movement.Bottles.Of(p).Length);
                bool above = p.Bottom.Y / 16f < rim + 0.5f;
                p.controlRight = above || p.Center.X / 16f > x + 3;
                if (grounded && p.Center.X / 16f > x + 3)
                {
                    Result = "success";
                    note += $", dug in {Tick / 60} s, out in {phaseTicks} ticks";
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
