using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.UI;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>
/// The WR opening's first segment ("desert_bottle"): from spawn with the starting tools, to the chest holding a
/// Sandstorm in a Bottle (the pyramid's, or an underground desert chest), dug and walked to by the navigator;
/// the chest is emptied like ChestTask does it (right click, LootAll) and the bottle worn (Bag.Equip). The chest
/// is the one at x/y when given (scripts/desert_prefilter.py's position), else the loaded chest holding a bottle
/// nearest by travel estimate; worlds without one are rejected before the run (scripts/wr_seeds.json).
/// </summary>
internal sealed class DesertBottleTask(int? x, int? y) : Step
{
    private int chest = -1, openTicks, fallbacks, reachTicks = -1, hop, hopDir, hops;
    /// <summary>The bottle chest (a chest detour leaves it alone).</summary>
    public int TargetChest => chest;
    /// <summary>Game ticks (Main.GameUpdateCount), not Tick: the combat layer's turns count too.</summary>
    private uint startTick;
    private readonly List<string> taken = [];
    private List<string> equipped = [];
    private Point at;
    private PyramidEntry entry;
    private bool inside, atColumn;
    private int entryTicks = -1;
    private string entryFailure;

    public override void Start(Player p)
    {
        startTick = Main.GameUpdateCount;
        if (Bag.Owned(p, ItemID.SandstorminaBottle) > 0)
        {
            equipped = Bag.Equip(p);
            Result = "success";
            return;
        }
        Point from = Navigator.NodeOf(p);
        float best = float.MaxValue;
        for (int i = 0; i < Main.maxChests; i++)
        {
            Chest c = Main.chest[i];
            if (c == null || !c.item.Any(it => it != null && it.type == ItemID.SandstorminaBottle)) continue;
            float d = x is int cx && y is int cy ? Vector2.Distance(new Vector2(c.x, c.y), new Vector2(cx, cy)) : Resources.TravelEstimate(from, new Point(c.x, c.y));
            if (d < best)
            {
                best = d;
                chest = i;
            }
        }
        if (chest < 0)
        {
            Result = "fail: no chest holds a Sandstorm in a Bottle";
            return;
        }
        Chest ch = Main.chest[chest];
        at = new Point(ch.x, ch.y);
        Nav.Log?.Invoke($"bottle chest {chest} at {ch.x},{ch.y} (dx {ch.x - Main.spawnTileX}, dy {ch.y - Main.spawnTileY})");
        entry = PyramidEntry.Find(at);
        if (entry != null)
        {
            Nav.Log?.Invoke($"pyramid entry: column {entry.Column}, {entry.Blocks} blocks to row {entry.Row}, {entry.Walk} tiles of rooms to the chest");
            int g = Landmarks.GroundY(entry.Column);
            Nav.SetGoal(new SurfaceFirst(new BoxGoal(entry.Column - 1, g - 3, entry.Column, g - 1), entry.Column - 1, entry.Column + 1));
            return;
        }
        ToChest(p);
    }

    /// <summary>
    /// Surface first (ChestCrawl's way): seed 221's walk tunnelled into the sand dune heaped against the pyramid's
    /// side 44 columns short of the chest and was buried there (no path on every attempt); over the dune instead.
    /// Once inside the pyramid, through its rooms: no surface stage is left and bricks are charged.
    /// </summary>
    private void ToChest(Player p)
    {
        List<Point> cells = [at, new Point(at.X + 1, at.Y), new Point(at.X, at.Y + 1), new Point(at.X + 1, at.Y + 1)];
        IGoal goal = new ReachGoal(cells, Navigator.PickBoost(p));
        Nav.SetGoal(inside ? new RoomsFirst(goal) : new SurfaceFirst(goal, at.X - 4, at.X + 5));
    }

    public override void Control(Player p)
    {
        // The entry stage: down the column into the pyramid's rooms; a stage that fails falls back on the plain way.
        if (entry != null && !inside)
        {
            if (!Nav.Arrived && Nav.Failure == null)
            {
                Nav.Control(p);
                HopAntlion(p);
                return;
            }
            // On top of the column: straight down it.
            if (!atColumn && Nav.Failure == null)
            {
                atColumn = true;
                Nav.SetGoal(entry.Goal);
                return;
            }
            entryTicks = Ticks;
            entryFailure = Nav.Failure;
            inside = Nav.Failure == null;
            if (!inside) entry = null;
            ToChest(p);
        }
        if (!Nav.Arrived)
        {
            FollowNav(p);
            HopAntlion(p);
            return;
        }
        if (reachTicks < 0) reachTicks = Ticks;
        Chest c = Main.chest[chest];
        // In reach: a right click on the chest, the way ChestTask opens one (the direct open when it never fires headless).
        if (p.chest != chest)
        {
            Brake(p);
            Navigator.Aim(at);
            p.controlUseTile = ++openTicks % 2 == 1;
            if (openTicks > 30)
            {
                fallbacks++;
                p.OpenChest(c.x, c.y, chest);
            }
            return;
        }
        taken.AddRange(c.item.Where(it => it != null && !it.IsAir).Select(it => $"{Bag.Name(it.type)} x{it.stack}"));
        ChestUI.LootAll();
        p.chest = -1;
        Main.playerInventory = false;
        equipped = Bag.Equip(p);
        bool worn = Enumerable.Range(3, 7).Any(a => p.armor[a].type == ItemID.SandstorminaBottle);
        Result = worn ? "success" : "fail: bottle not worn";
    }

    private const int HopTicks = 45;

    /// <summary>
    /// A buried Antlion on the path is jumped over: a full jump, the direction held through the whole arc (from a
    /// standstill a 20-tick hop gains ~1 tile across, k_s47: it landed back on the Antlion nine times). The navigator walks
    /// into it: each bite knocks the pilot back, it walks in again (h_s19: two deaths in one spot, 10 life per bite
    /// plus its sand), and the copper sword cannot kill it (45 life, 10 defense).
    /// </summary>
    private void HopAntlion(Player p)
    {
        if (hop > 0)
        {
            hop--;
            p.controlJump = hop > HopTicks - 20;
            p.controlLeft = hopDir < 0;
            p.controlRight = hopDir > 0;
            return;
        }
        int dir = p.controlRight ? 1 : p.controlLeft ? -1 : 0;
        if (dir == 0 || !Navigator.Grounded(p) || !p.releaseJump) return;
        foreach (NPC n in Main.ActiveNPCs)
        {
            if (n.type != NPCID.Antlion) continue;
            float dx = (n.Center.X - p.Center.X) * dir, dy = n.Center.Y - p.Center.Y;
            if (dx < 0 || dx > 5 * 16 || System.Math.Abs(dy) > 4 * 16) continue;
            hop = HopTicks;
            hopDir = dir;
            hops++;
            Nav.Log?.Invoke($"antlion ahead at {dx / 16:F1},{dy / 16:F1}: hop");
            return;
        }
    }

    private int Ticks => (int)(Main.GameUpdateCount - startTick);

    public override bool UsesItem => chest >= 0 && Nav.Arrived && (entry == null || inside);

    /// <summary>
    /// On the way: no evasive jumps at what the starting copper sword cannot reach (db_s47b: three deaths to Vultures,
    /// 65 s of dodging on the open sand 80 tiles short of the pyramid); the pilot runs on like a runner does and
    /// still swings at whatever comes into reach.
    /// </summary>
    public override bool HoldStill => !Nav.Arrived;

    public override object Detail => new { chest = new[] { at.X, at.Y }, dx = at.X - Main.spawnTileX, dy = at.Y - Main.spawnTileY, reach_ticks = reachTicks, ticks = Ticks, taken, equipped, open_fallbacks = fallbacks, antlion_hops = hops,
        entry = entry == null ? null : new { column = entry.Column, row = entry.Row, blocks = entry.Blocks, walk = entry.Walk, ticks = entryTicks }, entry_failure = entryFailure };
}

/// <summary>
/// The way into a buried pyramid with the fewest blocks. A runner's housing query shows the oversized room under the desert
/// and its outline, and they dig straight down onto the entrance (user note on debug_s308: our pilot went through the
/// sandstone body, 48 bricks on seed 47). Here: the rooms and tunnels are the open cells behind Sandstone Brick wall joined
/// to the chest; each one's roof column is counted up to the ground line, a brick at 2 (the sand over it digs in half the
/// hits), and the column with the lowest count plus a quarter of the walk through the rooms to the chest is the entry.
/// Null when the chest is not in a pyramid's rooms.
/// </summary>
internal sealed class PyramidEntry
{
    public int Column, Row, Blocks, Walk;
    public IGoal Goal;

    private const int MinRooms = 60, Span = 180, Above = 130, Below = 12;

    public static PyramidEntry Find(Point chest)
    {
        Dictionary<Point, int> rooms = [];
        Queue<Point> open = new();
        for (int x = chest.X - 1; x <= chest.X + 2; x++)
        for (int y = chest.Y - 2; y <= chest.Y + 2; y++)
            if (IsRoom(x, y) && rooms.TryAdd(new Point(x, y), 0)) open.Enqueue(new Point(x, y));
        while (open.Count > 0)
        {
            Point c = open.Dequeue();
            foreach (Point n in new[] { new Point(c.X + 1, c.Y), new Point(c.X - 1, c.Y), new Point(c.X, c.Y + 1), new Point(c.X, c.Y - 1) })
            {
                if (Math.Abs(n.X - chest.X) > Span || n.Y < chest.Y - Above || n.Y > chest.Y + Below || !IsRoom(n.X, n.Y) || !rooms.TryAdd(n, rooms[c] + 1)) continue;
                open.Enqueue(n);
            }
        }
        if (rooms.Count < MinRooms) return null;
        PyramidEntry best = null;
        float bestCost = float.MaxValue;
        foreach ((Point c, int walk) in rooms)
        {
            if (rooms.ContainsKey(new Point(c.X, c.Y - 1))) continue;
            int blocks = 0;
            float cost = walk / 4f;
            for (int y = c.Y - 1; y >= Landmarks.GroundY(c.X); y--)
            {
                if (!Navigator.SolidTile(c.X, y)) continue;
                blocks++;
                cost += Main.tile[c.X, y].TileType == TileID.SandstoneBrick ? 2f : 1f;
            }
            if (cost >= bestCost) continue;
            bestCost = cost;
            best = new PyramidEntry { Column = c.X, Row = c.Y, Blocks = blocks, Walk = walk };
        }
        // Worth a tunnel's walk only at a third of the digging (s47: 84 -> 64 s; s55, 7 blocks: 72 -> 81 s; s308, 26 blocks: 118 -> 173 s).
        int direct = 0;
        for (int y = chest.Y - 1; y >= Landmarks.GroundY(chest.X); y--)
            if (Navigator.SolidTile(chest.X, y)) direct++;
        if (best == null || best.Blocks * 3 > direct) return null;
        best.Goal = new EntryGoal(new BoxGoal(best.Column - 6, best.Row - 1, best.Column + 6, best.Row + 16), [.. rooms.Keys], best.Column);
        return best;
    }

    private static bool IsRoom(int x, int y) => !Navigator.SolidTile(x, y) && Main.tile[x, y].WallType == WallID.SandstoneBrick;
}

/// <summary>A standing node in the pyramid's rooms under the entry column; every column off it is charged (ShaftGoal's rule, dearer: the shaft is short).</summary>
internal sealed class EntryGoal(BoxGoal box, HashSet<Point> rooms, int column) : IGoal
{
    public bool Contains(int x, int y) => box.Contains(x, y) && rooms.Contains(new Point(x, y));
    public float H(int x, int y) => box.H(x, y);
    public float Step(int x, int y) => Math.Max(0, Math.Abs(x - column) - 1) * 30f;
    public Point Anchor => box.Anchor;
    public bool Overlaps(int x0, int y0, int x1, int y1) => box.Overlaps(x0, y0, x1, y1);
    public Point Nearest(Point f) => box.Nearest(f);
}

/// <summary>Inside the pyramid: a brick on the way costs 60 more, so the plan walks the tunnel instead of mining a straight line to the chest.</summary>
internal sealed class RoomsFirst(IGoal inner) : IGoal
{
    public bool Contains(int x, int y) => inner.Contains(x, y);
    public float H(int x, int y) => inner.H(x, y);
    public float Step(int x, int y) => Navigator.SolidTile(x, y) ? 60f : 0f;
    public Point Anchor => inner.Anchor;
    public bool Overlaps(int x0, int y0, int x1, int y1) => inner.Overlaps(x0, y0, x1, y1);
    public Point Nearest(Point f) => inner.Nearest(f);
}
