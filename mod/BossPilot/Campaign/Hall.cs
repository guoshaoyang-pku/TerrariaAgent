using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>
/// The Plantera hall the campaign digs: the smallest harness hall that still wins with the campaign kit
/// (pl_hall_60x30: 121 wide, 30 tall, platform rows 12 and 24 above the floor; 2/3, where 191x14 and
/// 81x24 lost every time).
/// </summary>
internal static class HallPlan
{
    public const int Half = 60, Height = 30;
    public static readonly int[] Rows = [12, 24];
}

/// <summary>
/// Digs the hall next to the nearest Plantera's Bulb by hand. Its floor is the row under the bulb, which
/// stays standing in it. Top-down: 3-row bands swept column by column toward the far end, standing on the
/// next band's rock (a band's goal alone let the navigator walk the open band above and dig nothing); the
/// rock rows 24 and 12 above the floor are turned into platforms from on top of them (mine the cell ahead,
/// place a platform, step on); then the floor's holes are filled and what the bands left is mined. The
/// navigator places no blocks in the rows already swept (pl2c: its bridges and pillars split the hall).
/// Site: (bulb column, floor row).
/// Temple mode readies Golem's altar room instead (harness: sealed, spikes mined and potions 4/6 with platform
/// rows 11/22/33, 2/3 without rows; unprepared 0/9): its Wooden Spikes and any block that is not Lihzahrd
/// brick mined, then the corridor neck walled up from the room side so Lihzahrds and Flying Snakes stay out.
/// The navigator places nothing in the room (gc8: its bridge across the room boxed the pilot in).
/// With `at` (the Cultist's floor beside the dungeon, CultistArena) the same digging levels a given row of the
/// surface: hills in the box above it cut away, its holes over valleys filled, `half` tiles either side.
/// </summary>
internal sealed class HallTask(bool temple = false, Point? at = null, int half = HallPlan.Half) : Step
{
    public Point Site { get; private set; } = new(-1, -1);
    private enum Op { Band, Platforms, Floor, Seal, Clean }
    private List<Point> seals = [];
    private readonly List<(Op op, int row, int dir)> ops = [];
    private int opIndex, opTicks, x0, x1, floor, top, nextX, tries, navTries, skipped, mined, lastMine;
    private Point bulb, cleaning = new(-1, -1);
    private readonly HashSet<Point> skip = [];
    private string note;

    public override void Start(Player p)
    {
        if (temple)
        {
            if (Temple.Room() is not { } room || Temple.Altar() is not Point a)
            {
                Result = "fail: no Lihzahrd altar room";
                return;
            }
            (x0, x1, top, floor) = (room.left, room.right, room.top, room.floor);
            bulb = new Point(-10, -10);
            Site = new Point(a.X, floor);
            seals = Temple.Openings(room);
            for (int x = x0 - 12; x <= x1 + 12; x++)
            for (int y = top - 12; y <= floor; y++)
                NavGrid.NoPlace.Add(NavGrid.Key(x, y));
            ops.Add((Op.Clean, 0, 0));
            ops.Add((Op.Seal, 0, 0));
            Begin(p);
            return;
        }
        if (at is Point site)
        {
            bulb = new Point(-10, -10);
            Site = site;
        }
        else
        {
            Point? b = NearestBulb(Navigator.NodeOf(p));
            if (b == null)
            {
                Result = "fail: no Plantera's Bulb in the world";
                return;
            }
            bulb = b.Value;
            Site = new Point(bulb.X, bulb.Y + 2);
        }
        floor = Site.Y;
        top = floor - HallPlan.Height;
        x0 = Site.X - half;
        x1 = Site.X + half;
        int[] plat = HallPlan.Rows.Select(r => floor - r).ToArray();
        int dir = 1;
        // Sections between the platform rows, top-down; each in bands of three rows standing on the row below.
        int r0 = top;
        foreach (int split in plat.OrderBy(r => r).Append(floor))
        {
            for (int b0 = r0; b0 < split; b0 += 3)
            {
                ops.Add((Op.Band, Math.Min(b0 + 2, split - 1), dir));
                dir = -dir;
            }
            if (split != floor) ops.Add((Op.Platforms, split, 1));
            r0 = split + 1;
        }
        ops.Add((Op.Floor, floor, 1));
        ops.Add((Op.Clean, 0, 0));
        Begin(p);
    }

    /// <summary>Plantera's Bulb (tile 238) top-left cells; the nearest by travel.</summary>
    public static Point? NearestBulb(Point from)
    {
        Point? best = null;
        float bestD = float.MaxValue;
        for (int x = 60; x < Main.maxTilesX - 60; x++)
        for (int y = (int)Main.worldSurface; y < Main.UnderworldLayer; y++)
        {
            Tile t = Main.tile[x, y];
            if (!t.HasTile || t.TileType != TileID.PlanteraBulb || t.TileFrameX != 0 || t.TileFrameY != 0) continue;
            float d = Resources.TravelEstimate(from, new Point(x, y));
            if (d < bestD)
            {
                bestD = d;
                best = new Point(x, y);
            }
        }
        return best;
    }

    private static uint bulbScan;
    private static Point? bulbSeen;

    /// <summary>Whether a bulb has grown anywhere (the world scanned at most every ten seconds).</summary>
    public static bool AnyBulb()
    {
        if (Main.GameUpdateCount - bulbScan >= 600 || bulbScan == 0)
        {
            bulbScan = Math.Max(1u, Main.GameUpdateCount);
            bulbSeen = NearestBulb(new Point(Main.spawnTileX, Main.spawnTileY));
        }
        return bulbSeen != null;
    }

    /// <summary>
    /// The navigator never digs a bulb or the two tiles it stands on (pl3c: a dig under it broke it and
    /// Plantera came for the pilot halfway through the hall). Only BulbTask breaks it.
    /// </summary>
    public static void Protect()
    {
        if (!AnyBulb()) return;
        Point b = bulbSeen.Value;
        for (int x = b.X; x <= b.X + 1; x++)
        for (int y = b.Y; y <= b.Y + 2; y++)
            NavGrid.Blacklist.Add(NavGrid.Key(x, y));
    }

    private bool InBulb(int x, int y) => x >= bulb.X && x <= bulb.X + 1 && y >= bulb.Y && y <= bulb.Y + 1;

    /// <summary>
    /// Rock to mine: in the Plantera hall anything but the bulb; in the altar room only what the pilot can
    /// and may take (spikes, its own pillars), never the bricks, the altar or the blocks walling it in.
    /// </summary>
    private bool Solid(int x, int y)
    {
        if (!Navigator.SolidTile(x, y) || InBulb(x, y)) return false;
        if (!temple) return true;
        return !Temple.Brick(x, y) && !seals.Contains(new Point(x, y));
    }

    private void Begin(Player p)
    {
        opTicks = 0;
        tries = 0;
        if (opIndex >= ops.Count) return;
        (Op op, int row, int dir) = ops[opIndex];
        switch (op)
        {
            case Op.Band:
                // The band's rows and all above them stay open (rows below are swept later, blocks and all).
                for (int x = x0; x <= x1; x++)
                for (int y = top; y <= row; y++)
                    NavGrid.NoPlace.Add(NavGrid.Key(x, y));
                nextX = dir > 0 ? x0 : x1;
                lastMine = 0;
                cleaning = new Point(-1, -1);
                Nav.SetGoal(null);
                break;
            case Op.Clean:
                // No pillars or bridges in the open hall (pl2c: the navigator's blocks split it and hid
                // Plantera); wings and the platform rows reach the high cells. (The altar room's first clean,
                // its spikes, comes before the rows the navigator pillars up to.)
                if (!temple || opIndex > 0)
                    for (int x = x0; x <= x1; x++)
                    for (int y = top; y < floor; y++)
                        NavGrid.NoPlace.Add(NavGrid.Key(x, y));
                lastMine = 0;
                skip.Clear();
                break;
            case Op.Seal:
                nextX = 0;
                break;
            case Op.Platforms:
            case Op.Floor:
                // From the row's west end, standing on it (on the rock for a platform row, the floor for the floor).
                nextX = x0 + 1;
                Nav.SetGoal(new BoxGoal(x0 - 1, row - 1, x0 + 1, row - 1));
                break;
        }
    }

    public override void Control(Player p)
    {
        Tick++;
        opTicks++;
        if (opIndex >= ops.Count)
        {
            // The hall as dug: # solid, - platform, B bulb, ~ liquid, . open.
            for (int y = top - 1; y <= floor; y++)
                Nav.Log?.Invoke($"hall {y,4}: " + string.Concat(Enumerable.Range(x0 - 1, x1 - x0 + 3).Select(x =>
                    InBulb(x, y) ? 'B' : Solid(x, y) ? '#' : Main.tile[x, y].HasTile && TileID.Sets.Platforms[Main.tile[x, y].TileType] ? '-'
                    : Main.tile[x, y].LiquidAmount > 0 ? '~' : '.')));
            Result = "success";
            return;
        }
        (Op op, int row, int dir) = ops[opIndex];
        switch (op)
        {
            case Op.Band:
                Sweep(p, row, dir);
                break;
            case Op.Platforms:
            case Op.Floor:
                Row(p, row, op == Op.Platforms);
                break;
            case Op.Clean:
                Clean(p);
                break;
            case Op.Seal:
                Seal(p);
                break;
        }
    }

    /// <summary>Walls up the altar room's corridor mouths, one block per cell, each from within reach.</summary>
    private void Seal(Player p)
    {
        while (nextX < seals.Count && (Navigator.SolidTile(seals[nextX].X, seals[nextX].Y) || skip.Contains(seals[nextX]))) nextX++;
        if (nextX >= seals.Count || opTicks > 36000)
        {
            Next(p);
            return;
        }
        Point c = seals[nextX];
        if (c != cleaning)
        {
            cleaning = c;
            tries = 0;
            navTries = 0;
        }
        if (Navigator.InReach(p, c) && Navigator.Grounded(p))
        {
            Brake(p);
            int slot = Bag.FindBlock(p);
            if (slot < 0)
            {
                note = "out of blocks to seal";
                nextX = seals.Count;
                return;
            }
            UseAt(p, slot, c);
            if (++tries > 120)
            {
                skipped++;
                skip.Add(c);
            }
            return;
        }
        // From the room's side of the neck (the pilot must end up inside with Golem, not walled out).
        int side = (x0 + x1) / 2 > c.X ? 1 : -1;
        BoxGoal want = new(Math.Min(c.X + side, c.X + 4 * side) - 1, c.Y - 2, Math.Max(c.X + side, c.X + 4 * side) - 1, c.Y + 4);
        if (Nav.Goal is not BoxGoal g || g.X0 != want.X0 || g.Y0 != want.Y0 || Nav.Failure != null)
        {
            if (Nav.Failure != null && ++navTries > 3)
            {
                skipped++;
                skip.Add(c);
                return;
            }
            Nav.SetGoal(want);
        }
        Nav.Control(p);
    }

    private void Next(Player p)
    {
        opIndex++;
        Begin(p);
    }

    /// <summary>
    /// One band (rows row-2..row): the next column toward the far end with rock in the band, its cells top
    /// first, mined from within reach; standing 1-3 columns short of it on the rock under the band when the
    /// navigator can get there, anywhere near it otherwise. Open columns (caves) are passed over.
    /// </summary>
    private void Sweep(Player p, int row, int dir)
    {
        int r0 = Math.Max(top, row - 2);
        while (nextX >= x0 && nextX <= x1 && Enumerable.Range(r0, row - r0 + 1).All(y => !Solid(nextX, y) || skip.Contains(new Point(nextX, y))))
            nextX += dir;
        if (nextX < x0 || nextX > x1)
        {
            Next(p);
            return;
        }
        // Stalled: a minute near the work with nothing mined (the way there can take minutes, pl3c).
        if (Math.Abs(p.Center.X / 16f - nextX) > 8f || Math.Abs(p.Center.Y / 16f - row) > 8f) lastMine = opTicks;
        if (opTicks - lastMine > 3600 || opTicks > 36000)
        {
            skipped++;
            note = $"band {row} stalled at x {nextX}";
            Next(p);
            return;
        }
        int cy = Enumerable.Range(r0, row - r0 + 1).First(y => Solid(nextX, y) && !skip.Contains(new Point(nextX, y)));
        var c = new Point(nextX, cy);
        if (c != cleaning)
        {
            if (cleaning.X >= 0 && !Solid(cleaning.X, cleaning.Y))
            {
                mined++;
                lastMine = opTicks;
            }
            cleaning = c;
            tries = 0;
            navTries = 0;
        }
        if (Navigator.InReach(p, c, Navigator.PickBoost(p)) && Navigator.Grounded(p))
        {
            Brake(p);
            UseAt(p, Kit.PickSlot, c);
            if (++tries > 240) skip.Add(c);
            return;
        }
        // Node (x, y): center column x + 1, floor row y + 1.
        int a = c.X - 3 * dir - 1, b = c.X - dir - 1;
        BoxGoal want = navTries < 2 ? new BoxGoal(Math.Min(a, b), row - 1, Math.Max(a, b), row + 1) : new BoxGoal(c.X - 4, c.Y - 3, c.X + 3, c.Y + 3);
        if (Nav.Goal is not BoxGoal g || g.X0 != want.X0 || g.Y0 != want.Y0 || g.X1 != want.X1 || Nav.Failure != null)
        {
            if (Nav.Failure != null && ++navTries > 4)
            {
                skip.Add(c);
                return;
            }
            Nav.SetGoal(want);
        }
        Nav.Control(p);
    }

    /// <summary>
    /// Along a row from west to east, standing on it: a platform row replaces its rock cell by cell (mine
    /// the cell ahead, place a platform in it, step on); the floor only gets a block where it has a hole.
    /// </summary>
    private void Row(Player p, int row, bool platforms)
    {
        if (nextX > x1 - 1)
        {
            Next(p);
            return;
        }
        if (opTicks > 36000)
        {
            note = $"row {row} stopped at x {nextX}";
            skipped++;
            Next(p);
            return;
        }
        var cell = new Point(nextX, row);
        Tile t = Main.tile[cell.X, cell.Y];
        bool done = platforms ? t.HasTile && TileID.Sets.Platforms[t.TileType] : Navigator.SolidTile(cell.X, cell.Y) || InBulb(cell.X, cell.Y);
        if (done)
        {
            nextX++;
            tries = 0;
            return;
        }
        if (!Navigator.Grounded(p) || !Navigator.InReach(p, cell, Navigator.PickBoost(p)) || Math.Abs(p.Center.X / 16f - cell.X) > 3f)
        {
            // Stand two tiles short of the cell, on the row (node: center column - 1, floor row - 1).
            int stand = cell.X - 2;
            if (Nav.Goal is not BoxGoal g || g.X0 != stand - 1)
                Nav.SetGoal(new BoxGoal(stand - 1, row - 1, stand - 1, row - 1));
            Nav.Control(p);
            if (Nav.Failure != null && ++tries > 3)
            {
                nextX++;
                tries = 0;
            }
            return;
        }
        Brake(p);
        if (platforms && t.HasTile && !TileID.Sets.Platforms[t.TileType])
        {
            UseAt(p, Kit.PickSlot, cell);
            return;
        }
        int slot = platforms ? Bag.Find(p, it => it.createTile >= 0 && TileID.Sets.Platforms[it.createTile]) : Bag.FindBlock(p);
        if (slot < 0)
        {
            // The rest of a platform row is mined by Clean (an open hall beats a rock row splitting it).
            note = platforms ? $"out of platforms at x {nextX}" : "out of blocks";
            nextX = x1;
            return;
        }
        UseAt(p, slot, cell);
        if (++tries > 120)
        {
            nextX++;
            tries = 0;
        }
    }

    /// <summary>
    /// Mines what the bands left inside the hall (the platform rows' rock and the navigator's blocks too),
    /// nearest first, until a minute passes with nothing mined (at most fifteen minutes).
    /// </summary>
    private void Clean(Player p)
    {
        if (opTicks > 54000 || opTicks - lastMine > 3600)
        {
            Next(p);
            return;
        }
        Point at = Navigator.NodeOf(p);
        Point c = new(-1, -1);
        int bestD = int.MaxValue;
        for (int x = x0; x <= x1; x++)
        for (int y = top; y < (temple ? floor + 1 : floor); y++)
        {
            if (!Solid(x, y) || skip.Contains(new Point(x, y))) continue;
            // The altar room's floor row: only its spikes (its other blocks are the floor).
            if (temple && y == floor && Main.tile[x, y].TileType != TileID.WoodenSpikes) continue;
            int d = Math.Abs(x - at.X) + Math.Abs(y - at.Y);
            if (d < bestD)
            {
                bestD = d;
                c = new Point(x, y);
            }
        }
        if (c.X < 0)
        {
            Next(p);
            return;
        }
        if (c != cleaning)
        {
            if (cleaning.X >= 0 && !Solid(cleaning.X, cleaning.Y))
            {
                mined++;
                lastMine = opTicks;
            }
            cleaning = c;
            tries = 0;
        }
        if (Navigator.InReach(p, c, Navigator.PickBoost(p)) && (Navigator.Grounded(p) || p.velocity.Y == 0f))
        {
            Brake(p);
            UseAt(p, Kit.PickSlot, c);
            if (++tries > 240) skip.Add(c);
            return;
        }
        if (Nav.Goal is not BoxGoal g || Math.Abs(g.X0 + 3 - c.X) > 1 || Nav.Failure != null)
        {
            if (Nav.Failure != null) skip.Add(c);
            Nav.SetGoal(new BoxGoal(c.X - 3, c.Y - 3, c.X + 2, c.Y + 3));
        }
        Nav.Control(p);
    }

    public override bool UsesItem => opIndex < ops.Count && ops[opIndex].op != Op.Band;
    public override object Detail => new { temple, bulb = new[] { bulb.X, bulb.Y }, op = opIndex, ops = ops.Count, skipped, mined, left = Left(), skip = skip.Count, seals = seals.Count, note };

    /// <summary>Solid cells still inside the hall (the bulb aside).</summary>
    private int Left()
    {
        int n = 0;
        for (int x = x0; x <= x1 && opIndex > 0; x++)
        for (int y = top; y < floor; y++)
            if (Solid(x, y)) n++;
        return n;
    }
}

/// <summary>Breaks the nearest Plantera's Bulb with the pickaxe (WorldGen.KillTile: Plantera comes when a player is within 50 tiles).</summary>
internal sealed class BulbTask : Step
{
    private Point bulb;
    private int swings;

    public override void Start(Player p)
    {
        Point? b = HallTask.NearestBulb(Navigator.NodeOf(p));
        if (b == null) Result = NPC.AnyNPCs(NPCID.Plantera) ? "success" : "fail: no Plantera's Bulb";
        else bulb = b.Value;
    }

    public override void Control(Player p)
    {
        Tick++;
        if (NPC.AnyNPCs(NPCID.Plantera))
        {
            Result = "success";
            return;
        }
        Tile t = Main.tile[bulb.X, bulb.Y];
        if (!t.HasTile || t.TileType != TileID.PlanteraBulb)
        {
            if (Tick > 120) Result = "fail: the bulb broke but no Plantera came";
            return;
        }
        if (Navigator.Grounded(p) && Navigator.InReach(p, bulb, Navigator.PickBoost(p)))
        {
            Brake(p);
            UseAt(p, Kit.PickSlot, bulb);
            if (++swings > 1200) Result = "fail: the bulb does not break";
            return;
        }
        if (Nav.Goal is not BoxGoal) Nav.SetGoal(new BoxGoal(bulb.X - 4, bulb.Y - 2, bulb.X + 3, bulb.Y + 1));
        Nav.Control(p);
        if (Nav.Failure != null || Tick > 7200) Result = "fail: cannot get to the bulb: " + (Nav.Failure ?? "timeout");
    }

    public override bool UsesItem => true;
    public override object Detail => new { bulb = new[] { bulb.X, bulb.Y }, swings };
}
