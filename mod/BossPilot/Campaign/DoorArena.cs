using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>
/// Skeletron's arena at the dungeon door, levelled before the summon (route type "door_arena", charged to the clock): a
/// runway of `length` columns from the first column past the dungeon's walls and bricks, five rows of headroom over it,
/// climbing a row a column where the ground does and running level (a block a column) where it falls away; the side
/// with fewer cells to work. The fight then
/// starts there at once ("fight" arena "door"): no walk under Skeletron (sb2: the 30 s walk to ArenaSites.DungeonRun set
/// the outcome by the life it left, s55 10/20, s47 8/20).
/// Not on the route: sd2, 2 fights from each of the 20 pre-summon checkpoints: s55 1/20, s47 0/20. The ground past both
/// doors falls away, so the runway is a bridge out from the door or a cut through a hill; Skeletron's spin pinned the pilot
/// in the cut or in a hole left by a skipped cell (hits every 40 ticks at ~0 speed).
/// </summary>
internal sealed class DoorArenaTask(int length) : Step
{
    /// <summary>The last built runway: its middle on the floor row (the fight's site), or null.</summary>
    public static Point? Site;

    private const int Gap = 3, Head = 5;
    private readonly List<Point> mine = [], fill = [];
    private int dir, row, x0, span, mined, placed, skipped, cellTicks;
    private Point? current;
    private bool lastDig;
    private readonly HashSet<Point> bad = [];
    private string note;

    public override void Start(Player p)
    {
        NPC man = null;
        foreach (NPC n in Main.npc)
            if (n.active && n.type == NPCID.OldMan) man = n;
        if (man == null) { Result = NPC.downedBoss3 ? "success" : "fail: no Old Man at the dungeon"; return; }
        int ox = (int)(man.Center.X / 16f);
        row = (int)((man.Bottom.Y - 2f) / 16f);
        // Each side: the first column out of the dungeon's walls and bricks (the entrance's overhang reaches past the door),
        // then a profile from there that only climbs (a row a column at most) or runs level over whatever falls away;
        // the side with less work wins.
        int best = int.MaxValue;
        var profile = new System.Text.StringBuilder();
        int[] bestH = null;
        foreach (int d in new[] { Main.dungeonX < Main.maxTilesX / 2 ? 1 : -1, Main.dungeonX < Main.maxTilesX / 2 ? -1 : 1 })
        {
            int from = ox + d * Gap;
            while (Math.Abs(from - ox) < 40 && Dungeonish(from)) from += d;
            int r = Ground(from, row);
            if (Math.Abs(from - ox) >= 40 || r < 0) { profile.Append($" side {d}: none;"); continue; }
            int[] h = Profile(from, d, r, out int cost);
            profile.Append($" side {d}: from {from} rows");
            for (int i = 0; i < length; i += 5) profile.Append($" {h[i] - r}");
            profile.Append($" cost {(cost == int.MaxValue ? "-" : cost.ToString())};");
            if (cost < best)
            {
                best = cost;
                dir = d;
                x0 = from;
                bestH = h;
            }
        }
        Nav.Log?.Invoke($"door arena: Old Man at {ox},{row};{profile}");
        if (bestH == null) { Result = "fail: no side of the door to level"; return; }
        heights = bestH;
        span = length;
        for (int i = 0; i < span; i++)
        {
            int x = x0 + dir * i, y = heights[i];
            for (int k = Head; k >= 0; k--)
                if (Navigator.SolidTile(x, y - k)) mine.Add(new Point(x, y - k));
            if (!Navigator.SolidTile(x, y + 1)) fill.Add(new Point(x, y + 1));
        }
        // The fight starts 8 columns in from the door's end (the rest of the runway is the plan's room to run).
        row = heights[8];
        Site = new Point(x0 + dir * 8, row);
        note = $"runway {x0}..{x0 + dir * (span - 1)} rows {heights[0]}..{heights[span - 1]} ({(dir > 0 ? "right" : "left")} of the Old Man at {ox}): {mine.Count} to mine, {fill.Count} to fill";
        Nav.Log?.Invoke("door arena: " + note);
    }

    private int[] heights;

    /// <summary>
    /// The runway's standing row per column: the ground's, clamped to one row up or two down from the column before (a
    /// pit, no ground within 15 rows: the row before, bridged). `cost`: cells to mine (rises and headroom) plus two per
    /// block to place; int.MaxValue with dungeon brick or liquid in the way.
    /// </summary>
    private int[] Profile(int from, int d, int r, out int cost)
    {
        var h = new int[length];
        cost = 0;
        int prev = r;
        for (int i = 0; i < length; i++)
        {
            int x = from + d * i;
            if (!WorldGen.InWorld(x, prev, 50)) { cost = int.MaxValue; return h; }
            int g = Ground(x, prev);
            // Up a row at most where the ground climbs, never down: where it falls away the floor goes on level, a block a
            // column (sd0: following the slope past both doors, 15-31 rows down over 40 columns, both fights died fast).
            int y = g < 0 ? prev : Math.Clamp(g, prev - 1, prev);
            h[i] = y;
            prev = y;
            for (int k = 0; k <= Head; k++)
            {
                Tile t = Main.tile[x, y - k];
                if (t.LiquidAmount > 0 || t.HasTile && t.TileType is TileID.BlueDungeonBrick or TileID.GreenDungeonBrick or TileID.PinkDungeonBrick) { cost = int.MaxValue; return h; }
                if (Navigator.SolidTile(x, y - k)) cost++;
            }
            if (!Navigator.SolidTile(x, y + 1)) cost += 2;
        }
        return h;
    }

    /// <summary>A dungeon wall or brick in the column within 8 rows over the door's floor row.</summary>
    private bool Dungeonish(int x)
    {
        for (int k = -1; k <= 8; k++)
        {
            Tile t = Main.tile[x, row - k];
            if (Main.wallDungeon[t.WallType] || t.HasTile && t.TileType is TileID.BlueDungeonBrick or TileID.GreenDungeonBrick or TileID.PinkDungeonBrick) return true;
        }
        return false;
    }

    /// <summary>The standing row (air over a solid floor) in column x nearest `near` within 15 rows, or -1.</summary>
    private static int Ground(int x, int near)
    {
        for (int k = 0; k <= 15; k++)
            foreach (int y in new[] { near + k, near - k })
                if (WorldGen.InWorld(x, y, 20) && !Navigator.SolidTile(x, y) && !Navigator.SolidTile(x, y - 1) && Navigator.SolidTile(x, y + 1)) return y;
        return -1;
    }

    public override void Control(Player p)
    {
        Tick++;
        if (Tick > 60 * 150) { Result = mine.Count + fill.Count == 0 ? "success" : $"fail: runway unfinished after 150 s ({Left()} cells left)"; Finish(); return; }
        // Next cell along the runway from the door: a column's rise first, then its floor.
        Point? next = null;
        bool dig = false;
        for (int i = 0; i < span && next == null; i++)
        {
            int x = x0 + dir * i;
            foreach (Point c in mine)
                if (c.X == x && !bad.Contains(c) && Navigator.SolidTile(c.X, c.Y)) { next = c; dig = true; break; }
            if (next == null)
                foreach (Point c in fill)
                    if (c.X == x && !bad.Contains(c) && !Navigator.SolidTile(c.X, c.Y)) { next = c; break; }
        }
        if (next == null)
        {
            Result = "success";
            Finish();
            return;
        }
        Point cell = next.Value;
        if (current != cell)
        {
            if (current is Point done && !bad.Contains(done)) { if (lastDig) mined++; else placed++; }
            current = cell;
            lastDig = dig;
            cellTicks = 0;
        }
        if (++cellTicks > 600)
        {
            bad.Add(cell);
            skipped++;
            return;
        }
        if (!Navigator.InReach(p, cell, dig ? Navigator.PickBoost(p) : 0) || BodyOver(p, cell))
        {
            // Stand on the runway two columns short of the cell (the part already done).
            int sx = cell.X - dir * 2, si = Math.Clamp((sx - x0) * dir, 0, span - 1), sy = heights[si];
            if (Nav.Goal is not BoxGoal b || b.X0 != sx - 1) Nav.SetGoal(new BoxGoal(sx - 1, sy - 2, sx + 1, sy));
            Nav.Control(p);
            if (Nav.Failure != null) { bad.Add(cell); skipped++; Nav.SetGoal(null); }
            return;
        }
        Brake(p);
        if (dig)
        {
            if (p.itemAnimation == 0) p.selectedItem = Kit.PickSlot;
            Navigator.Aim(cell);
            p.controlUseItem = p.selectedItem == Kit.PickSlot;
        }
        else
        {
            if (Kit.Blocks(p) <= 0) { Bag.RefillBlocks(p); if (Kit.Blocks(p) <= 0) { bad.Add(cell); skipped++; return; } }
            if (p.itemAnimation == 0) p.selectedItem = Kit.BlockSlot;
            Navigator.Aim(cell);
            p.controlUseItem = p.selectedItem == Kit.BlockSlot;
        }
    }

    private static bool BodyOver(Player p, Point c) =>
        new Rectangle(c.X * 16, c.Y * 16, 16, 16).Intersects(new Rectangle((int)p.position.X, (int)p.position.Y, p.width, p.height));

    private int Left()
    {
        int n = 0;
        foreach (Point c in mine) if (Navigator.SolidTile(c.X, c.Y)) n++;
        foreach (Point c in fill) if (!Navigator.SolidTile(c.X, c.Y)) n++;
        return n;
    }

    private void Finish() => Nav.Log?.Invoke($"door arena: done ({Left()} left, {skipped} skipped) in {Tick / 60f:F0} s");

    public override bool UsesItem => true;
    public override object Detail => new { note, mined, placed, skipped, left = Left(), seconds = Math.Round(Tick / 60.0, 1), site = Site is Point s ? new[] { s.X, s.Y } : null };
}

/// <summary>
/// Before the summon (route type "fill_pits", charged to the clock): the dips on the ground between the Old Man and
/// Skeletron's fight site (ArenaSites.DungeonRun, 20 columns past it too) filled with blocks up to the lower of their
/// rims: a column 3+ rows under the lower of the highest ground within 8 columns either side. Chasms over 12 rows get
/// one block at the rim's row (a bridge); 80 blocks at most. The walk under Skeletron stalled in such dips and the plan,
/// starting there, never got out (kg/se1: losses pinned in a pit at s47 x~813, s55 x~780 and x~628).
/// Not on the route: with the stuck escape, sp2 won 1/20 (s55) and 7/20 (s47); 11-31 of 41-57 cells placed in 80-90 s.
/// </summary>
internal sealed class PitFillTask(bool liquidOnly = false) : Step
{
    private readonly List<Point> cells = [];
    private readonly HashSet<Point> bad = [];
    private Point? current;
    private int cellTicks, walkTicks, placed;
    private string note;

    public override void Start(Player p)
    {
        NPC man = null;
        foreach (NPC npc in Main.npc)
            if (npc.active && npc.type == NPCID.OldMan) man = npc;
        if (man == null) { Result = "success"; return; }
        int ox = (int)(man.Center.X / 16f), oy = (int)((man.Bottom.Y - 2f) / 16f);
        Point site = Common.ArenaSites.DungeonRun();
        int d = Math.Sign(site.X - ox), end = site.X + d * 20, n = Math.Abs(end - ox) + 1;
        var h = new int[n];
        int prev = oy;
        for (int i = 0; i < n; i++)
        {
            int x = ox + d * i, g = -1;
            for (int k = 0; k <= 40 && g < 0; k++)
                foreach (int y in new[] { prev + k, prev - k })
                    if (g < 0 && WorldGen.InWorld(x, y, 20) && !Navigator.SolidTile(x, y) && !Navigator.SolidTile(x, y - 1) && Navigator.SolidTile(x, y + 1)
                        && Main.tile[x, y].LiquidAmount == 0) g = y;
            h[i] = g < 0 ? prev + 41 : g;
            prev = g < 0 ? prev : g;
        }
        // Target "liquid": walking the surface out from the door, every column whose ground drops more than 2 rows (or that
        // has none within 40) with water or lava in the drop, at the surface's support row, so each block has the
        // opening's edge or the previous one beside it; the surface holds across the opening (s47: the site is a one-row
        // crust over a pond, open at x870-875 in the bench's states but x867-882 and x884-897 in fresh runs, f15, where
        // the dip rule below kept only the middle columns of the first, none placeable over open water, and the second
        // has its water 20 rows down under a dry floor).
        if (liquidOnly)
        {
            int surface = oy;
            for (int i = 0; i < n && cells.Count < 80; i++)
            {
                int x = ox + d * i, g = -1;
                // Up at most a step (f15 state 6: a block row 9 over the open pond read as the surface from there on).
                for (int k = 0; k <= 40 && g < 0; k++)
                    foreach (int y in k <= 3 ? new[] { surface - k, surface + k } : new[] { surface + k })
                        if (g < 0 && WorldGen.InWorld(x, y, 20) && !Navigator.SolidTile(x, y) && !Navigator.SolidTile(x, y - 1) && Navigator.SolidTile(x, y + 1)
                            && Main.tile[x, y].LiquidAmount == 0) g = y;
                if (g >= 0 && g <= surface + 2) { surface = g; continue; }
                bool wet = false;
                for (int y = surface + 1; y <= (g < 0 ? surface + 40 : g + 1) && !wet; y++)
                    wet = WorldGen.InWorld(x, y, 20) && Main.tile[x, y].LiquidAmount > 0;
                if (!wet) { surface = g < 0 ? surface : g; continue; }
                if (!Navigator.SolidTile(x, surface + 1)) cells.Add(new Point(x, surface + 1));
            }
            // Only openings in a crust: an edge of the run solid with liquid within 3 rows under it (s55: a 17-column lake
            // at x652-668 between the door and the site, 0 placed in 90 s, then the Old Man out of reach in 4 of 20).
            var keep = new List<Point>();
            for (int a = 0, b; a < cells.Count; a = b)
            {
                for (b = a + 1; b < cells.Count && Math.Abs(cells[b].X - cells[b - 1].X) == 1 && cells[b].Y == cells[a].Y; b++) { }
                int y = cells[a].Y, lo = Math.Min(cells[a].X, cells[b - 1].X) - 1, hi = Math.Max(cells[a].X, cells[b - 1].X) + 1;
                bool crust = false;
                foreach (int e in new[] { lo, hi })
                    for (int k = 1; k <= 3 && !crust; k++)
                        crust = Navigator.SolidTile(e, y) && Main.tile[e, y + k].LiquidAmount > 0;
                // And near the fight's level (s55: the walk follows a cliff into a cave, 80 rows under the door; f15 state 6:
                // the site on a block row 9 over the pond).
                if (crust && Math.Abs(y - site.Y) <= 15) keep.AddRange(cells.GetRange(a, b - a));
            }
            cells.Clear();
            cells.AddRange(keep);
        }
        int deep = 0;
        for (int i = 1; i < n - 1 && cells.Count < 80 && !liquidOnly; i++)
        {
            int l = int.MaxValue, r = int.MaxValue;
            for (int k = 1; k <= 8; k++)
            {
                if (i - k >= 0) l = Math.Min(l, h[i - k]);
                if (i + k < n) r = Math.Min(r, h[i + k]);
            }
            int rim = Math.Max(l, r);
            if (rim == int.MaxValue || h[i] - rim < 3) continue;
            int x = ox + d * i;
            if (h[i] - rim > 12)
            {
                deep++;
                cells.Add(new Point(x, rim + 1));
                continue;
            }
            for (int y = h[i]; y > rim && cells.Count < 80; y--)
                cells.Add(new Point(x, y));
        }
        // Bottom up per column (a block needs one under or beside it), columns from the door out.
        cells.Sort((a, b) => a.X != b.X ? Math.Abs(a.X - ox).CompareTo(Math.Abs(b.X - ox)) : b.Y.CompareTo(a.Y));
        note = $"door {ox} -> site {site.X}: {cells.Count} cells in dips ({deep} bridged over chasms)";
        Nav.Log?.Invoke("fill pits: " + note + (liquidOnly ? " " + string.Join(" ", cells.Select(c => $"{c.X},{c.Y}")) : ""));
    }

    public override void Control(Player p)
    {
        Tick++;
        Point? next = null;
        foreach (Point c in cells)
            if (!bad.Contains(c) && !Navigator.SolidTile(c.X, c.Y)) { next = c; break; }
        if (next == null || Tick > 60 * 110)
        {
            Nav.Log?.Invoke($"fill pits: {placed} placed, {bad.Count} skipped in {Tick / 60f:F0} s");
            Result = "success";
            return;
        }
        Point cell = next.Value;
        if (current != cell)
        {
            if (current is Point done && Navigator.SolidTile(done.X, done.Y)) placed++;
            current = cell;
            cellTicks = walkTicks = 0;
        }
        bool over = new Rectangle(cell.X * 16, cell.Y * 16, 16, 16).Intersects(new Rectangle((int)p.position.X, (int)p.position.Y, p.width, p.height));
        bool reach = Navigator.InReach(p, cell) && !over;
        // 8 s at the cell, 20 s to get there: a first cell that times out on the walk leaves every one past it with
        // nothing beside it to attach to (sd5, f15 states 6, 7 and 9: the first cell skipped at reach False, the rest
        // held in reach with the block out and never placed, 0 of 5-13).
        if (reach ? ++cellTicks > 480 : ++walkTicks > 1200)
        {
            Tile t = Main.tile[cell.X, cell.Y];
            Nav.Log?.Invoke($"fill pits: skip {cell.X},{cell.Y} at {(int)(p.Center.X / 16f)},{(int)(p.Center.Y / 16f)} reach {Navigator.InReach(p, cell)} blocks {Kit.Blocks(p)} held {p.HeldItem.Name} tile {t.HasTile}/{t.TileType} liquid {t.LiquidAmount}");
            bad.Add(cell);
            return;
        }
        if (!reach)
        {
            // Over the cell: a step off it on the side already stood on (the box over it would hold the pilot there).
            int side = p.Center.X / 16f < cell.X + 0.5f ? -1 : 1;
            var box = over ? new BoxGoal(Math.Min(cell.X + side * 2, cell.X + side * 5), cell.Y - 8, Math.Max(cell.X + side * 2, cell.X + side * 5), cell.Y - 1)
                : new BoxGoal(cell.X - 3, cell.Y - 8, cell.X + 3, cell.Y - 1);
            if (Nav.Goal is not BoxGoal b || b.X0 != box.X0) Nav.SetGoal(box);
            Nav.Control(p);
            if (Nav.Failure != null) { bad.Add(cell); Nav.SetGoal(null); }
            return;
        }
        Brake(p);
        if (Kit.Blocks(p) <= 0) Bag.RefillBlocks(p);
        if (Kit.Blocks(p) <= 0) { bad.Add(cell); return; }
        if (p.itemAnimation == 0) p.selectedItem = Kit.BlockSlot;
        Navigator.Aim(cell);
        p.controlUseItem = p.selectedItem == Kit.BlockSlot;
    }

    public override bool UsesItem => true;
    public override object Detail => new { note, placed, skipped = bad.Count, seconds = Math.Round(Tick / 60.0, 1) };
}
