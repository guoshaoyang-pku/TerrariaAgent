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

    /// <summary>
    /// The altar room as Golem's plan measures it (walls 6 tiles above the floor, ceiling over the altar):
    /// left..right, top..floor (the floor row is the altar's base + 1).
    /// </summary>
    public static (int left, int right, int top, int floor)? Room()
    {
        if (Altar() is not Point a) return null;
        int floor = a.Y + 2, probe = floor - 6;
        int left = a.X, right = a.X + 2, top = probe;
        while (left > a.X - 120 && !Bosses.JungleTempleOcean.Arenas.Solid(left - 1, probe)) left--;
        while (right < a.X + 120 && !Bosses.JungleTempleOcean.Arenas.Solid(right + 1, probe)) right++;
        while (top > floor - 120 && !Bosses.JungleTempleOcean.Arenas.Solid(a.X + 1, top - 1)) top--;
        return (left, right, top, floor);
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
            List<Point> rim = Bosses.JungleTempleOcean.Arenas.RoomOpenings(r.left - m + 1, r.right + m - 1, r.top - m + 1, r.floor);
            if (best == null || rim.Count < best.Count) best = rim;
        }
        return best ?? [];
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
