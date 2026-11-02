using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.UI;
using Terraria.ID;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>
/// The Lihzahrd Temple's tiles: the locked door (Lihzahrd door style, frameY 594..646, frameX under 54),
/// the altar, and chests holding a Lihzahrd Power Cell. Lihzahrd bricks need 210 pickaxe power, so the
/// way in is the door and the way through is the temple's own corridors.
/// </summary>
internal static class Temple
{
    /// <summary>Top cell of the temple's Lihzahrd door: locked only, or any (closed, or open once unlocked), or null.</summary>
    public static Point? Door(bool lockedOnly)
    {
        for (int x = 60; x < Main.maxTilesX - 60; x++)
        for (int y = (int)Main.worldSurface; y < Main.UnderworldLayer; y++)
        {
            Tile t = Main.tile[x, y];
            if (!t.HasTile || t.TileFrameY != 594) continue;
            if (t.TileType == TileID.ClosedDoor && (!lockedOnly || WorldGen.IsLockedDoor(x, y))) return new Point(x, y);
            if (t.TileType == TileID.OpenDoor && !lockedOnly) return new Point(x, y);
        }
        return null;
    }

    /// <summary>The Lihzahrd Altar's top-left cell, or null.</summary>
    public static Point? Altar()
    {
        for (int x = 60; x < Main.maxTilesX - 60; x++)
        for (int y = (int)Main.worldSurface; y < Main.UnderworldLayer; y++)
        {
            Tile t = Main.tile[x, y];
            if (t.HasTile && t.TileType == TileID.LihzahrdAltar && t.TileFrameX == 0 && t.TileFrameY == 0) return new Point(x, y);
        }
        return null;
    }

    private static (int left, int right, int top, int floor)? room;

    /// <summary>Lihzahrd brick (or the altar): what the room is made of and the pilot can never change.</summary>
    public static bool Brick(int x, int y) => Main.tile[x, y] is { HasTile: true } t && t.TileType is TileID.LihzahrdBrick or TileID.LihzahrdAltar;

    /// <summary>
    /// The altar room as Golem's plan measures it (walls 6 tiles above the floor, ceiling over the altar):
    /// left..right, top..floor (the floor row is the altar's base + 1). Measured on the bricks alone and
    /// cached (gc8: a navigator bridge across the room became its ceiling, the room shrank to 13 rows, its
    /// gaps were walled up and the pilot was boxed in with Golem).
    /// </summary>
    public static (int left, int right, int top, int floor)? Room()
    {
        if (room != null) return room;
        if (Altar() is not Point a) return null;
        int floor = a.Y + 2, probe = floor - 6;
        int left = a.X, right = a.X + 2, top = probe;
        while (left > a.X - 120 && !Brick(left - 1, probe)) left--;
        while (right < a.X + 120 && !Brick(right + 1, probe)) right++;
        while (top > floor - 120 && !Brick(a.X + 1, top - 1)) top--;
        return room = (left, right, top, floor);
    }

    /// <summary>
    /// The cells that wall the altar room in: the rim of the room's box widened by 1..12 tiles, the width
    /// whose rim the room's open cells cross least (the corridors' narrowest necks; the box itself cuts
    /// through alcoves under a closed ceiling).
    /// </summary>
    public static List<Point> Openings((int left, int right, int top, int floor) r)
    {
        List<Point> best = null;
        for (int m = 1; m <= 12; m++)
        {
            List<Point> rim = Bosses.JungleTempleOcean.Arenas.RoomOpenings(r.left - m + 1, r.right + m - 1, r.top - m + 1, r.floor, Brick);
            if (best == null || rim.Count < best.Count) best = rim;
        }
        return best ?? [];
    }

    /// <summary>
    /// Cheapest route over the tiles from one cell to another inside the temple and 40 tiles around it:
    /// Lihzahrd brick and the altar impassable, open cells 1, liquid 3, other solids 6 (dug), spikes 40.
    /// Null when there is none.
    /// </summary>
    public static List<Point> Route(Point from, Point to)
    {
        // The whole temple and 40 tiles around it (gc7: a box round the two ends cut off the maze's far loop).
        Rectangle box = Bounds();
        int x0 = Math.Min(Math.Min(from.X, to.X) - 10, box.Left - 40), x1 = Math.Max(Math.Max(from.X, to.X) + 10, box.Right + 40);
        int y0 = Math.Min(Math.Min(from.Y, to.Y) - 10, box.Top - 40), y1 = Math.Max(Math.Max(from.Y, to.Y) + 10, box.Bottom + 40);
        x0 = Math.Max(x0, 20); y0 = Math.Max(y0, 20); x1 = Math.Min(x1, Main.maxTilesX - 20); y1 = Math.Min(y1, Main.maxTilesY - 20);
        int w = x1 - x0 + 1, h = y1 - y0 + 1;
        var cost = new int[w * h];
        var prev = new int[w * h];
        Array.Fill(cost, int.MaxValue);
        var open = new PriorityQueue<int, int>();
        int Idx(Point q) => (q.Y - y0) * w + (q.X - x0);
        cost[Idx(from)] = 0;
        prev[Idx(from)] = -1;
        open.Enqueue(Idx(from), 0);
        int goal = Idx(to);
        while (open.TryDequeue(out int i, out int ci))
        {
            if (ci > cost[i]) continue;
            if (i == goal) break;
            int cx = i % w + x0, cy = i / w + y0;
            foreach ((int dx, int dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                int nx = cx + dx, ny = cy + dy;
                if (nx < x0 || nx > x1 || ny < y0 || ny > y1) continue;
                Tile t = Main.tile[nx, ny];
                int step;
                if (t.HasTile && t.TileType is TileID.LihzahrdBrick or TileID.LihzahrdAltar) continue;
                if (t.HasTile && t.TileType == TileID.WoodenSpikes) step = 40;
                else if (t.HasTile && t.TileType == TileID.PressurePlates) step = 60;
                else if (Navigator.SolidTile(nx, ny) && !(t.TileType is TileID.ClosedDoor)) step = 6;
                else
                {
                    // Open: dearer far above any floor (the walk falls where the route floats: gw7/gw8 into a spike pit).
                    step = t.LiquidAmount > 0 ? 3 : 1;
                    bool floor = false;
                    for (int d = 1; d <= 4 && !floor; d++) floor = Navigator.SolidTile(nx, ny + d) || Main.tile[nx, ny + d] is { HasTile: true } u && TileID.Sets.Platforms[u.TileType];
                    if (!floor) step += 2;
                    // Away from spike walls and floors (the body is 2x3 and the route hugged them).
                    bool spiky = false;
                    for (int ddx = -2; ddx <= 2 && !spiky; ddx++)
                    for (int ddy = -2; ddy <= 3 && !spiky; ddy++)
                        spiky = Main.tile[nx + ddx, ny + ddy] is { HasTile: true, TileType: TileID.WoodenSpikes };
                    if (spiky) step += 25;
                }
                int n = (ny - y0) * w + (nx - x0), nc = ci + step;
                if (nc >= cost[n]) continue;
                cost[n] = nc;
                prev[n] = i;
                open.Enqueue(n, nc);
            }
        }
        if (cost[goal] == int.MaxValue) return null;
        var path = new List<Point>();
        for (int i = goal; i >= 0; i = prev[i]) path.Add(new Point(i % w + x0, i / w + y0));
        path.Reverse();
        return path;
    }

    private static Rectangle? bounds;

    /// <summary>The Lihzahrd bricks' extent (cached; the bricks never change).</summary>
    public static Rectangle Bounds()
    {
        if (bounds != null) return bounds.Value;
        int bx0 = int.MaxValue, bx1 = -1, by0 = int.MaxValue, by1 = -1;
        for (int x = 60; x < Main.maxTilesX - 60; x++)
        for (int y = (int)Main.worldSurface; y < Main.UnderworldLayer; y++)
            if (Main.tile[x, y] is { HasTile: true, TileType: TileID.LihzahrdBrick })
            {
                bx0 = Math.Min(bx0, x); bx1 = Math.Max(bx1, x);
                by0 = Math.Min(by0, y); by1 = Math.Max(by1, y);
            }
        bounds = bx1 < 0 ? new Rectangle(0, 0, 0, 0) : new Rectangle(bx0, by0, bx1 - bx0 + 1, by1 - by0 + 1);
        return bounds.Value;
    }

    private static Point? entrance;

    /// <summary>
    /// Where the way into the temple leaves the jungle: a flood from the altar through everything but
    /// Lihzahrd brick (doors, mud and the like are passable or diggable) to the first open cell with no
    /// Lihzahrd wall behind it. Found with or without the door (gd1: the opened Lihzahrd door broke away
    /// and left the way open). Cached; the bricks never change.
    /// </summary>
    public static Point? Entrance()
    {
        if (entrance != null) return entrance;
        if (Altar() is not Point a) return null;
        var start = new Point(a.X + 1, a.Y - 2);
        var seen = new HashSet<Point> { start };
        var queue = new Queue<Point>();
        queue.Enqueue(start);
        while (queue.Count > 0 && seen.Count < 200000)
        {
            Point c = queue.Dequeue();
            Tile t = Main.tile[c.X, c.Y];
            if (!Navigator.SolidTile(c.X, c.Y) && t.WallType != WallID.LihzahrdBrickUnsafe && !(t.HasTile && t.TileType is TileID.ClosedDoor or TileID.OpenDoor))
                return entrance = c;
            foreach (Point n in new[] { new Point(c.X + 1, c.Y), new Point(c.X - 1, c.Y), new Point(c.X, c.Y + 1), new Point(c.X, c.Y - 1) })
            {
                if (!WorldGen.InWorld(n.X, n.Y, 10)) continue;
                Tile nt = Main.tile[n.X, n.Y];
                if (nt.HasTile && nt.TileType is TileID.LihzahrdBrick or TileID.LihzahrdAltar) continue;
                if (seen.Add(n)) queue.Enqueue(n);
            }
        }
        return null;
    }

    /// <summary>
    /// Which side of the temple door is outside, and where the way in leaves the temple: from each side, a
    /// flood through everything but Lihzahrd brick (mud and the like can be dug) until an open cell with no
    /// Lihzahrd wall behind it (the jungle). Both sides of this world's door have Lihzahrd wall; the way out
    /// runs 93 cells to a shaft at the temple's top, four cells of mud from the jungle.
    /// </summary>
    public static (int dir, Point exit) OutsideOf(Point door)
    {
        foreach (int dir in new[] { 1, -1 })
        {
            var start = new Point(door.X + dir, door.Y + 1);
            var seen = new HashSet<Point> { start };
            var queue = new Queue<Point>();
            queue.Enqueue(start);
            while (queue.Count > 0 && seen.Count < 60000)
            {
                Point c = queue.Dequeue();
                Tile t = Main.tile[c.X, c.Y];
                if (!Navigator.SolidTile(c.X, c.Y) && t.WallType != WallID.LihzahrdBrickUnsafe) return (dir, c);
                foreach (Point n in new[] { new Point(c.X + 1, c.Y), new Point(c.X - 1, c.Y), new Point(c.X, c.Y + 1), new Point(c.X, c.Y - 1) })
                {
                    if (!WorldGen.InWorld(n.X, n.Y, 10) || n.X == door.X && n.Y >= door.Y && n.Y <= door.Y + 2) continue;
                    Tile nt = Main.tile[n.X, n.Y];
                    if (nt.HasTile && nt.TileType is TileID.LihzahrdBrick or TileID.LihzahrdAltar) continue;
                    if (seen.Add(n)) queue.Enqueue(n);
                }
            }
        }
        return (-1, new Point(door.X - 3, door.Y + 1));
    }

    /// <summary>
    /// A right click on a tile the way the game handles one (Player.TileInteractionsCheck: a locked temple
    /// door takes the Temple Key and unlocks, a closed door opens, the altar takes a Power Cell and calls
    /// Golem). Headless the input path never reaches it, so the step calls it on the pilot's own click.
    /// </summary>
    public static void RightClick(Player p, Point tile)
    {
        Navigator.Aim(tile);
        p.tileInteractAttempted = true;
        p.releaseUseTile = true;
        p.TileInteractionsCheck(tile.X, tile.Y);
    }
}

/// <summary>
/// Unlocks the temple door with the Temple Key and opens it, standing on its outside. Success once the
/// door stands open (or was already unlocked and open).
/// </summary>
internal sealed class TempleDoorTask : Step
{
    private Point door;
    private int dir, clicks;

    public override void Start(Player p)
    {
        Point? d = Temple.Door(lockedOnly: false);
        if (d == null || Main.tile[d.Value.X, d.Value.Y].TileType != TileID.ClosedDoor)
        {
            // Open (tile 11) or broken: the way is already in.
            Result = "success";
            return;
        }
        door = d.Value;
        dir = Temple.OutsideOf(door).dir;
        if (WorldGen.IsLockedDoor(door.X, door.Y) && Bag.Count(p, ItemID.TempleKey) == 0) Result = "fail: no Temple Key";
    }

    public override void Control(Player p)
    {
        Tick++;
        Tile t = Main.tile[door.X, door.Y];
        if (!t.HasTile || t.TileType != TileID.ClosedDoor)
        {
            Result = "success";
            return;
        }
        // Stand two columns out from the door, on the row under it (node: center column - 1, floor row - 1).
        int cx = door.X + 2 * dir;
        bool near = Math.Abs(p.Center.X / 16f - cx) <= 1.5f && Math.Abs(p.Bottom.Y / 16f - (door.Y + 3)) <= 1.5f;
        if (!near || !Navigator.Grounded(p))
        {
            if (Nav.Goal is not BoxGoal) Nav.SetGoal(new BoxGoal(cx - 2, door.Y + 2, cx, door.Y + 2));
            Nav.Control(p);
            if (Nav.Failure != null || Tick > 14400) Result = "fail: cannot reach the temple door: " + (Nav.Failure ?? "timeout");
            return;
        }
        Brake(p);
        p.direction = -dir;
        if (Tick % 20 == 0)
        {
            Temple.RightClick(p, new Point(door.X, door.Y + 1));
            if (++clicks > 30) Result = WorldGen.IsLockedDoor(door.X, door.Y) ? "fail: the door stays locked" : "fail: the door does not open";
        }
    }

    public override object Detail => new { door = new[] { door.X, door.Y }, dir, clicks };
}

/// <summary>
/// A Lihzahrd Power Cell from the nearest temple chest that holds one (the chest emptied into the bag);
/// success once one is held.
/// </summary>
internal sealed class PowerCellTask : Step
{
    private Point chest = new(-1, -1);
    private int lootTicks, tries;

    public override void Start(Player p)
    {
        if (Bag.Count(p, ItemID.LihzahrdPowerCell) > 0)
        {
            Result = "success";
            return;
        }
        Point at = Navigator.NodeOf(p);
        float best = float.MaxValue;
        foreach (Chest c in Main.chest)
        {
            if (c == null || !c.item.Any(i => i != null && i.type == ItemID.LihzahrdPowerCell)) continue;
            float d = Resources.TravelEstimate(at, new Point(c.x, c.y));
            if (d < best)
            {
                best = d;
                chest = new Point(c.x, c.y);
            }
        }
        if (chest.X < 0) Result = "fail: no chest with a Lihzahrd Power Cell";
    }

    public override void Control(Player p)
    {
        Tick++;
        if (Bag.Count(p, ItemID.LihzahrdPowerCell) > 0)
        {
            if (p.chest >= 0) p.chest = -1;
            Main.playerInventory = false;
            Result = "success";
            return;
        }
        if (Navigator.InReach(p, chest) && Navigator.Grounded(p))
        {
            Brake(p);
            int idx = Chest.FindChest(chest.X, chest.Y);
            if (idx < 0)
            {
                Result = "fail: the chest is gone";
                return;
            }
            Bag.MakeRoom(p, 8);
            if (p.chest != idx)
            {
                // Opened the way a right click does (Player.OpenChest, as the hell bridge's chest looting).
                Navigator.Aim(chest);
                p.controlUseTile = ++lootTicks % 2 == 1;
                if (lootTicks > 30) p.OpenChest(chest.X, chest.Y, idx);
                return;
            }
            ChestUI.LootAll();
            p.chest = -1;
            Main.playerInventory = false;
            if (++tries > 3) Result = "fail: the cell did not come out of the chest";
            return;
        }
        if (Nav.Goal is not ReachGoal) Nav.SetGoal(new ReachGoal([chest], 0));
        Nav.Control(p);
        if (Nav.Failure != null) Result = "fail: cannot reach the chest: " + Nav.Failure;
    }

    public override bool UsesItem => true;
    public override object Detail => new { chest = new[] { chest.X, chest.Y }, tries };
}

/// <summary>
/// Calls Golem at the Lihzahrd Altar with a Power Cell (the altar's right click), from beside it. Site
/// for the fight: (altar column, room floor).
/// </summary>
internal sealed class GolemAltarTask : Step
{
    public Point Site { get; private set; } = new(-1, -1);
    private Point altar;
    private int clicks;

    public override void Start(Player p)
    {
        if (NPC.AnyNPCs(NPCID.Golem))
        {
            Result = "success";
            return;
        }
        Point? a = Temple.Altar();
        if (a == null)
        {
            Result = "fail: no Lihzahrd Altar";
            return;
        }
        altar = a.Value;
        Site = new Point(altar.X, altar.Y + 2);
        if (Bag.Count(p, ItemID.LihzahrdPowerCell) == 0) Result = "fail: no Lihzahrd Power Cell";
    }

    public override void Control(Player p)
    {
        Tick++;
        if (NPC.AnyNPCs(NPCID.Golem))
        {
            Result = "success";
            return;
        }
        if (Navigator.InReach(p, altar) && Navigator.Grounded(p))
        {
            Brake(p);
            if (Tick % 20 == 0)
            {
                Temple.RightClick(p, altar);
                if (++clicks > 30) Result = "fail: the altar does not take the cell";
            }
            return;
        }
        if (Nav.Goal is not ReachGoal) Nav.SetGoal(new ReachGoal([altar], 0));
        Nav.Control(p);
        if (Nav.Failure != null || Tick > 14400) Result = "fail: cannot reach the altar: " + (Nav.Failure ?? "timeout");
    }

    public override object Detail => new { altar = new[] { altar.X, altar.Y }, clicks };
}

/// <summary>
/// Through the temple's corridors to the altar room (655 cells of switchbacks from the door here: the
/// navigator's own plan ran out of budget, gc5/gc6). A cheapest route over the tiles (Lihzahrd brick
/// impassable, spikes dear, mud diggable), walked by giving the navigator the route cell some 12 ahead of
/// the pilot's place on it, again and again. Pressure plates and spikes on the way ahead are mined first
/// (gw2: the traps the plates fire, spiky balls and a spear, killed the pilot from full life; Lihzahrd
/// traps need 210 pickaxe power, their plates any). Success beside the altar; `outward`, the same walk back
/// to where the way in leaves the jungle (gk1: home from the altar room ran the planner out of budget).
/// </summary>
internal sealed class TempleWalkTask(bool outward = false) : Step
{
    private List<Point> route;
    private Point target, goalCell = new(-1, -1), clearing = new(-1, -1);
    private int at, bestAt, lastProgress, fails, cleared, clearTicks;
    private readonly HashSet<Point> given = [];

    public override void Start(Player p)
    {
        if (Temple.Altar() is not Point a)
        {
            Result = "fail: no Lihzahrd Altar";
            return;
        }
        if (outward)
        {
            if (Temple.Entrance() is not Point e)
            {
                Result = "fail: no way out of the temple";
                return;
            }
            target = e;
        }
        else
        {
            // The open cell over the altar (the room's floor around it is lumpy brick).
            target = new Point(a.X + 1, a.Y - 1);
            while (target.Y > a.Y - 10 && Navigator.SolidTile(target.X, target.Y)) target.Y--;
        }
        route = Temple.Route(new Point((int)(p.Center.X / 16f), (int)(p.Center.Y / 16f)), target);
        if (route == null) Result = "fail: no route through the temple";
    }

    public override void Control(Player p)
    {
        Tick++;
        var c = new Point((int)(p.Center.X / 16f), (int)(p.Center.Y / 16f));
        if (Math.Abs(c.X - target.X) <= 4 && Math.Abs(c.Y - target.Y) <= 3 && (outward || Navigator.Grounded(p)))
        {
            Result = "success";
            return;
        }
        // The pilot's place on the route: the nearest route cell around the last one.
        int best = at, bestD = int.MaxValue;
        for (int i = Math.Max(0, at - 30); i < Math.Min(route.Count, at + 60); i++)
        {
            int d = Math.Abs(route[i].X - c.X) + Math.Abs(route[i].Y - c.Y);
            if (d < bestD)
            {
                bestD = d;
                best = i;
            }
        }
        at = best;
        if (at > bestAt)
        {
            bestAt = at;
            lastProgress = Tick;
        }
        if (ClearAhead(p)) return;
        int ahead = Math.Min(route.Count - 1, bestAt + 12 + 12 * Math.Min(fails, 3));
        Point g = route[ahead];
        if (g != goalCell || Nav.Arrived || Nav.Failure != null)
        {
            if (Nav.Failure != null && g == goalCell) fails++;
            else if (g != goalCell) fails = 0;
            goalCell = g;
            // Node (x, y): center column x + 1, floor row y + 1; any stand around the route cell.
            Nav.SetGoal(new BoxGoal(g.X - 2, g.Y - 1, g.X + 1, g.Y + 2));
        }
        Nav.Control(p);
        if (Tick - lastProgress > 7200 || Tick > 54000) Result = $"fail: stuck in the temple at route {bestAt}/{route.Count}";
    }

    /// <summary>A pressure plate or spike on (or just under) the next 20 route cells, mined from where the pilot stands.</summary>
    private bool ClearAhead(Player p)
    {
        if (clearing.X >= 0)
        {
            Tile t = Main.tile[clearing.X, clearing.Y];
            bool gone = !t.HasTile || t.TileType is not (TileID.PressurePlates or TileID.WoodenSpikes);
            if (gone) cleared++;
            if (gone || ++clearTicks > 180 || !Navigator.InReach(p, clearing, Navigator.PickBoost(p)))
            {
                given.Add(clearing);
                clearing = new Point(-1, -1);
                return false;
            }
            Brake(p);
            UseAt(p, Kit.PickSlot, clearing);
            return true;
        }
        if (!Navigator.Grounded(p)) return false;
        var cands = new List<Point>();
        // Every plate within six tiles (gw3/gw4: the ones beside the door fired the ceiling traps), and the
        // spikes on or just under the route ahead.
        int px = (int)(p.Center.X / 16f), py = (int)(p.Center.Y / 16f);
        for (int x = px - 6; x <= px + 6; x++)
        for (int y = py - 6; y <= py + 6; y++)
            if (Main.tile[x, y].HasTile && Main.tile[x, y].TileType == TileID.PressurePlates) cands.Add(new Point(x, y));
        // Spikes within three tiles of the next 25 route cells (shafts here are lined with them; gw5/gw6 took
        // 250 life from spikes per walk).
        var near = new HashSet<Point>();
        for (int i = bestAt; i < Math.Min(route.Count, bestAt + 25); i++)
            for (int dx = -3; dx <= 3; dx++)
            for (int dy = -3; dy <= 3; dy++)
            {
                var c = new Point(route[i].X + dx, route[i].Y + dy);
                if (Main.tile[c.X, c.Y] is { HasTile: true, TileType: TileID.WoodenSpikes } && near.Add(c)) cands.Add(c);
            }
        cands.Sort((a, b) => (Math.Abs(a.X - px) + Math.Abs(a.Y - py)).CompareTo(Math.Abs(b.X - px) + Math.Abs(b.Y - py)));
        foreach (Point c in cands)
        {
            if (given.Contains(c) || !Navigator.InReach(p, c, Navigator.PickBoost(p))) continue;
            clearing = c;
            clearTicks = 0;
            Brake(p);
            UseAt(p, Kit.PickSlot, c);
            return true;
        }
        return false;
    }

    public override bool UsesItem => clearing.X >= 0;
    public override object Detail => new { route = route?.Count ?? 0, at = bestAt, fails, cleared };
}

/// <summary>
/// Skeletron from the Old Man at the dungeon door, at night: his "Curse" button (Main's chat UI calls
/// NPC.SpawnSkeletron for the talking player, the server does the same on its net message), from beside him
/// like a right click's talk range. Success once Skeletron's head is up.
/// </summary>
internal sealed class OldManTask : Step
{
    private int oldMan = -1, tries, restTicks;

    public override void Start(Player p)
    {
        if (NPC.AnyNPCs(NPCID.SkeletronHead))
        {
            Result = "success";
            return;
        }
        for (int i = 0; i < Main.maxNPCs; i++)
            if (Main.npc[i].active && Main.npc[i].type == NPCID.OldMan) oldMan = i;
        if (oldMan < 0) Result = NPC.downedBoss3 ? "success" : "fail: no Old Man at the dungeon";
    }

    public override void Control(Player p)
    {
        Tick++;
        if (NPC.AnyNPCs(NPCID.SkeletronHead))
        {
            Result = "success";
            return;
        }
        NPC m = Main.npc[oldMan];
        if (!m.active || m.type != NPCID.OldMan)
        {
            Result = "fail: the Old Man is gone";
            return;
        }
        if (Main.IsItDay())
        {
            Result = "fail: the Old Man curses only at night";
            return;
        }
        var at = new Point((int)(m.Center.X / 16f), (int)(m.Bottom.Y / 16f));
        if (Vector2.Distance(p.Center, m.Center) < 4f * 16f && Navigator.Grounded(p))
        {
            Brake(p);
            // Life back first, standing (regeneration), while the night has 4 minutes left and for 90 s at most: with the
            // fight on the door's runway there is no walk left to spend it on, the plan starts with what this leaves.
            if (p.statLife < p.statLifeMax2 * 0.9f && restTicks++ < 5400 && Main.time < 32400.0 - 4 * 3600.0)
            {
                if (restTicks % 600 == 1) Nav.Log?.Invoke($"old man: resting at {p.statLife}/{p.statLifeMax2} before the summon");
                return;
            }
            if (Tick % 30 == 0)
            {
                NPC.SpawnSkeletron(p.whoAmI);
                if (++tries > 10) Result = "fail: Skeletron does not come";
            }
            return;
        }
        if (Nav.Goal is not BoxGoal) Nav.SetGoal(new BoxGoal(at.X - 4, at.Y - 1, at.X + 2, at.Y - 1));
        Nav.Control(p);
        if (Nav.Failure != null || Tick > 7200) Result = "fail: cannot reach the Old Man: " + (Nav.Failure ?? "timeout");
    }

    public override object Detail => new { oldMan, tries, rested = Math.Round(restTicks / 60.0, 1) };
}
