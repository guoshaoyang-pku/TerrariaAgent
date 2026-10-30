using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>
/// Hangs one rope down the whole hellevator (its rope column) from the top, so the way down is a slide and
/// the way back up a climb. Standing on the ground beside the shaft's top, each rope used on the top coil
/// goes on at the lowest one (Player.PlaceThing_Tiles_CheckRopeUsability walks down rope and platforms to
/// the first open cell, however far below); it stops on the row over the runway.
/// </summary>
internal sealed class RopeShaftTask(Func<RowPlan> plan) : Step
{
    private int uses, stuck, lastEnd = int.MinValue, side = -1, goalFails;

    public override void Start(Player p)
    {
        if (plan() == null) Result = "fail: no hellbridge yet";
    }

    internal static bool IsRope(int x, int y) => Main.tile[x, y].HasTile && Main.tileRope[Main.tile[x, y].TileType];

    internal static bool Platform(int x, int y) => Main.tile[x, y].HasTile && TileID.Sets.Platforms[Main.tile[x, y].TileType];

    /// <summary>What a rope chain runs through (the game walks rope, minecart track and platforms to its end).</summary>
    internal static bool Passable(int x, int y) => IsRope(x, y) || Platform(x, y) || Main.tile[x, y].HasTile && Main.tile[x, y].TileType == TileID.MinecartTrack;

    internal static int TopOf(RowPlan r) => r.Top > 0 ? r.Top : Math.Min(Landmarks.SurfaceY(r.Start - 2), Landmarks.SurfaceY(r.Start + 3));

    /// <summary>The lowest cell of the rope chain hanging from the shaft's top (top - 1: none yet).</summary>
    internal static int ChainEnd(RowPlan r)
    {
        int sx = r.Start, top = TopOf(r), end = top - 1;
        while (end + 1 < r.Row && Passable(sx, end + 1)) end++;
        return end;
    }

    public override void Control(Player p)
    {
        Tick++;
        RowPlan r = plan();
        int sx = r.Start, top = TopOf(r);
        int end = ChainEnd(r);
        if (end >= r.Row - 1)
        {
            Result = "success";
            return;
        }
        Tile next = Main.tile[sx, end + 1];
        if (end >= top && (next.HasTile || next.LiquidAmount > 0 && next.LiquidType == LiquidID.Lava))
        {
            Result = $"fail: the rope stops at {sx},{end + 1} ({(next.HasTile ? TileID.Search.GetName(next.TileType) : "lava")})";
            return;
        }
        int rope = Bag.Find(p, it => it.type == ItemID.Rope);
        if (rope < 0)
        {
            Result = $"fail: out of rope at row {end} ({end - top + 1} hung)";
            return;
        }
        // On the ground beside the shaft's top (left of it, else right), the top coil in reach.
        var topCell = new Point(sx, top);
        if (!Navigator.Grounded(p) || !Navigator.InReach(p, topCell, 3) || Math.Abs(p.Center.X / 16f - (sx + 1)) < 2f)
        {
            int nx = side < 0 ? sx - 5 : sx + 2;
            if (Nav.Goal is not BoxGoal b || b.X0 != nx) Nav.SetGoal(new BoxGoal(nx, top - 5, nx + 2, top - 1));
            Nav.Control(p);
            if (Nav.Failure != null)
            {
                if (++goalFails > 6) Result = "fail: cannot stand beside the shaft's top: " + Nav.Failure;
                side = -side;
                Nav.SetGoal(null);
            }
            return;
        }
        Brake(p);
        if (end == lastEnd)
        {
            if (++stuck > 300)
            {
                Result = $"fail: the rope will not hang on at {sx},{end + 1}";
                return;
            }
        }
        else
        {
            stuck = 0;
            lastEnd = end;
        }
        uses++;
        UseAt(p, rope, topCell);
    }

    public override bool UsesItem => true;
    public override object Detail => new { uses, chain_end = plan() is RowPlan r ? ChainEnd(r) : -1 };
}

/// <summary>
/// Back up the hellevator's rope from the runway to the surface: to the rope's foot over the runway, a press
/// up grabs it (Player.FindPulley), held up it climbs, and at the top a jump to the side lands on the ground.
/// </summary>
internal sealed class ClimbTask(Func<RowPlan> plan) : Step
{
    private int climbTicks, exitDir, exitTicks, lastRow = int.MaxValue, stallTicks, regoes;

    public override void Start(Player p)
    {
        RowPlan r = plan();
        if (r == null) Result = "fail: no hellbridge yet";
        else if (p.position.Y / 16f < Main.worldSurface) Result = "success"; // already up (a death, a resume)
        else if (RopeShaftTask.ChainEnd(r) < r.Row - 1) Result = "fail: the shaft is not roped down to the row";
    }

    public override void Control(Player p)
    {
        Tick++;
        RowPlan r = plan();
        int sx = r.Start, top = RopeShaftTask.TopOf(r);
        int feet = (int)((p.position.Y + p.height) / 16f);
        float col = p.Center.X / 16f;
        if (Navigator.Grounded(p) && !p.pulley && feet <= top + 1 && (col < sx - 0.5f || col > sx + 2.5f))
        {
            Result = "success";
            return;
        }
        if (Tick > 36000)
        {
            Result = "fail: climb timeout";
            return;
        }
        if (p.pulley)
        {
            climbTicks++;
            int head = (int)((p.position.Y - 8f) / 16f);
            if (head < lastRow)
            {
                lastRow = head;
                stallTicks = 0;
            }
            else if (++stallTicks > 600)
            {
                Result = $"fail: the climb stopped at row {head}";
                return;
            }
            if (RopeShaftTask.IsRope(sx, head - 1) || head > top + 1)
            {
                p.controlUp = true;
                return;
            }
            // At the top: off to the side with the lower ground (a jump releases the rope).
            exitDir = Landmarks.GroundY(sx - 1) >= Landmarks.GroundY(sx + 2) ? -1 : 1;
            p.controlJump = true;
            exitTicks = 1;
            return;
        }
        if (exitTicks > 0 && exitTicks++ < 60)
        {
            // Over the shaft's rim after the jump: keep going to that side, the jump held.
            p.controlJump = exitTicks < 15;
            if (exitDir < 0) p.controlLeft = true;
            else p.controlRight = true;
            return;
        }
        exitTicks = 0;
        if (feet <= top + 4)
        {
            // Up but not out: walk off the shaft's top.
            int nx = exitDir < 0 ? sx - 5 : sx + 2;
            if (Nav.Goal is not BoxGoal b || b.X0 != nx) Nav.SetGoal(new BoxGoal(nx, top - 5, nx + 2, top - 1));
            Nav.Control(p);
            return;
        }
        // To the rope's foot over the runway (or anywhere on the rope): under the rope column, press up.
        int ropeAt = -1;
        for (int y = feet - 3; y <= feet; y++)
            if (RopeShaftTask.IsRope(sx, y)) ropeAt = y;
        if (ropeAt >= 0 && Math.Abs(p.Center.X - (sx * 16f + 13f)) < 6f)
        {
            p.controlUp = true;
            return;
        }
        if (ropeAt >= 0)
        {
            float dx = sx * 16f + 13f - p.Center.X;
            if (dx > 2f) p.controlRight = true;
            else if (dx < -2f) p.controlLeft = true;
            return;
        }
        if (Nav.Goal is not BoxGoal g || g.X0 != sx - 1)
        {
            if (++regoes > 8)
            {
                Result = "fail: cannot get to the rope's foot";
                return;
            }
            Nav.SetGoal(new BoxGoal(sx - 1, r.Row - 1, sx, r.Row - 1));
        }
        Nav.Control(p);
        if (Nav.Failure != null) Nav.SetGoal(null);
    }

    public override object Detail => new { climb_ticks = climbTicks };
}

/// <summary>
/// Mines a tile that lies in or next to lava: obsidian (the crust of lava lakes), mined from beside it where
/// it is open to the air, never under the feet; or hellstone in the underworld, where a mined tile turns
/// into lava (WorldGen.KillTile) and no block can go back into a lava cell
/// (Player.PlaceThing_Tiles_CheckLavaBlocking): only hellstone sealed on all four sides by solid tiles,
/// from the floor 1-3 rows above it, so the lava stays shut in its pocket while the ore, within the grab
/// range, is pulled out through the tiles (a grabbed item moves without tile collision, Item.UpdateItem).
/// Work goes to the densest patch of the tile against the way there.
/// </summary>
internal sealed class LavaMineTask(int tileType, int itemType, int count) : Step
{
    private Point? site;
    private enum Phase { Select, Approach, Mine, Fill, Collect }
    private Phase phase;
    private Point tile;
    private int phaseTicks, mined, filled;
    private readonly HashSet<Point> skip = [];

    public override void Start(Player p)
    {
        // Hellstone is worked from the underworld: a pilot up top (a death) goes down the hellevator first.
        if (tileType == TileID.Hellstone && p.position.Y / 16f < Main.UnderworldLayer - 40) Result = "fail: not in the underworld";
    }

    private static bool Lava(int x, int y) => Main.tile[x, y].LiquidAmount > 0 && Main.tile[x, y].LiquidType == LiquidID.Lava;

    /// <summary>A mined tile turns into lava and the pilot is not immune to it (an Obsidian Skin potion makes it so).</summary>
    private bool LeavesLava(int y) => tileType == TileID.Hellstone && y > Main.UnderworldLayer && !immune;

    private bool immune;

    private bool Wanted(int x, int y)
    {
        Tile t = Main.tile[x, y];
        if (!t.HasTile || t.TileType != tileType || skip.Contains(new Point(x, y))) return false;
        if (LeavesLava(y))
        {
            // Sealed: four solid neighbors, the one above it a floor with air over it to stand in.
            foreach ((int dx, int dy) in new[] { (0, -1), (1, 0), (-1, 0), (0, 1) })
                if (!Navigator.SolidTile(x + dx, y + dy) || Main.tile[x + dx, y + dy].LiquidAmount > 0) return false;
            for (int k = 1; k <= 3; k++)
                if (Navigator.SolidTile(x, y - k) && !Navigator.SolidTile(x, y - k - 1) && Main.tile[x, y - k - 1].LiquidAmount == 0) return true;
            return false;
        }
        bool open = false;
        foreach ((int dx, int dy) in new[] { (0, -1), (1, 0), (-1, 0), (0, 1) })
            open |= !Navigator.SolidTile(x + dx, y + dy) && (immune || !Lava(x + dx, y + dy));
        return open;
    }

    /// <summary>The patch to work: the tile with the most of its kind within 12 tiles, against the way there.</summary>
    private Point? Site(Player p)
    {
        Point at = Navigator.NodeOf(p);
        var cells = new Dictionary<Point, int>();
        for (int x = 45; x < Main.maxTilesX - 45; x++)
        for (int y = 40; y < Main.maxTilesY - 20; y++)
            if (Wanted(x, y))
            {
                var c = new Point(x / 12, y / 12);
                cells[c] = cells.GetValueOrDefault(c) + 1;
            }
        Point? best = null;
        float bestScore = float.MaxValue;
        foreach ((Point c, int n) in cells)
        {
            int around = 0;
            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
                around += cells.GetValueOrDefault(new Point(c.X + dx, c.Y + dy));
            var at2 = new Point(c.X * 12 + 6, c.Y * 12 + 6);
            float score = Resources.TravelEstimate(at, at2) - Math.Min(around, count) * 40f;
            if (score < bestScore)
            {
                bestScore = score;
                best = at2;
            }
        }
        return best;
    }

    private Point? Nearest(Player p)
    {
        Point at = Navigator.NodeOf(p);
        site ??= Site(p);
        if (site == null) return null;
        Point s0 = site.Value;
        Point? best = null;
        float bestD = float.MaxValue;
        for (int x = Math.Max(45, s0.X - 40); x < Math.Min(Main.maxTilesX - 45, s0.X + 40); x++)
        for (int y = Math.Max(40, s0.Y - 30); y < Math.Min(Main.maxTilesY - 20, s0.Y + 30); y++)
        {
            if (!Wanted(x, y)) continue;
            float d = Resources.TravelEstimate(at, new Point(x, y)) + Math.Max(0, y - at.Y) * 8f;
            if (d < bestD)
            {
                bestD = d;
                best = new Point(x, y);
            }
        }
        return best;
    }

    /// <summary>The tile within the player's item grab range (Player.GrabItems: the hitbox grown by the range).</summary>
    private static bool InGrab(Player p, Point t) =>
        new Rectangle((int)p.position.X - Player.defaultItemGrabRange, (int)p.position.Y - Player.defaultItemGrabRange,
            p.width + Player.defaultItemGrabRange * 2, p.height + Player.defaultItemGrabRange * 2).Intersects(new Rectangle(t.X * 16 + 2, t.Y * 16 + 2, 12, 12));

    /// <summary>The cell under the body's feet or beside its legs: mining it would put the lava on the pilot.</summary>
    private static bool UnderFoot(Player p, Point t)
    {
        int x0 = (int)(p.position.X / 16f), x1 = (int)((p.position.X + p.width - 1) / 16f), feet = (int)((p.position.Y + p.height) / 16f);
        return t.X >= x0 - 1 && t.X <= x1 + 1 && t.Y >= feet - 3 && t.Y <= feet;
    }

    public override void Control(Player p)
    {
        Tick++;
        phaseTicks++;
        if (Bag.Count(p, itemType) >= count)
        {
            Result = "success";
            return;
        }
        // Obsidian Skin: lava does not hurt, so any hellstone open to the air will do and the ore is picked
        // up wherever it fell. Another potion as the last one runs out.
        bool was = immune;
        immune = p.lavaImmune || p.HasBuff(BuffID.ObsidianSkin);
        if (!immune || p.buffTime[Math.Max(0, p.FindBuffIndex(BuffID.ObsidianSkin))] < 300)
        {
            int pot = Bag.Find(p, it => it.type == ItemID.ObsidianSkinPotion);
            if (pot >= 0 && p.itemAnimation == 0 && phase != Phase.Mine)
            {
                Bag.Hold(p, pot);
                p.controlUseItem = p.releaseUseItem && p.selectedItem == pot;
                return;
            }
        }
        if (was != immune && phase == Phase.Approach) Set(Phase.Select);
        switch (phase)
        {
            case Phase.Select:
            {
                Point? t = Nearest(p);
                if (t == null && site != null)
                {
                    // This patch is done: the next one.
                    site = null;
                    t = Nearest(p);
                }
                if (t == null)
                {
                    Result = $"fail: no {TileID.Search.GetName(tileType)} left to mine ({Bag.Count(p, itemType)}/{count})";
                    return;
                }
                tile = t.Value;
                if (LeavesLava(tile.Y))
                {
                    // Standing on the floor over it, the tile inside the grab range.
                    int floor = tile.Y - 1;
                    while (floor > tile.Y - 3 && Navigator.SolidTile(tile.X, floor - 1)) floor--;
                    Nav.SetGoal(new BoxGoal(tile.X - 3, floor - 4, tile.X + 1, floor - 1));
                }
                else Nav.SetGoal(new ReachGoal([tile], Navigator.PickBoost(p)));
                Set(Phase.Approach);
                break;
            }
            case Phase.Approach:
                if (!Wanted(tile.X, tile.Y))
                {
                    Set(Phase.Select);
                    break;
                }
                if ((Nav.Arrived || Navigator.Grounded(p) && Navigator.InReach(p, tile, Navigator.PickBoost(p))) && !UnderFoot(p, tile)
                    && (!LeavesLava(tile.Y) || InGrab(p, tile)))
                {
                    Set(Phase.Mine);
                    break;
                }
                Nav.Control(p);
                if (Nav.Failure != null || phaseTicks > 2400 || Nav.Arrived && UnderFoot(p, tile))
                {
                    skip.Add(tile);
                    Set(Phase.Select);
                }
                break;
            case Phase.Mine:
                if (!Main.tile[tile.X, tile.Y].HasTile)
                {
                    mined++;
                    Set(LeavesLava(tile.Y) ? Phase.Collect : Phase.Fill);
                    break;
                }
                if (phaseTicks > 400 || !Navigator.InReach(p, tile, Navigator.PickBoost(p)) || UnderFoot(p, tile))
                {
                    skip.Add(tile);
                    Set(Phase.Select);
                    break;
                }
                Brake(p);
                UseAt(p, Kit.PickSlot, tile);
                break;
            case Phase.Fill:
            {
                // The lava it left: a block in its place (until it takes, or the lava has run off).
                Tile c = Main.tile[tile.X, tile.Y];
                int block = Bag.FindBlock(p);
                if (c.HasTile || block < 0 || phaseTicks > 90)
                {
                    if (c.HasTile) filled++;
                    Set(Phase.Collect);
                    break;
                }
                Brake(p);
                UseAt(p, block, tile);
                break;
            }
            case Phase.Collect:
                if (phaseTicks < 10) break;
                // Out of a sealed pocket the ore comes to the pilot on its own: never walk over to it.
                if (LeavesLava(tile.Y))
                {
                    Brake(p);
                    if (phaseTicks > 60 || !Main.item.Any(i => i.active && i.type == itemType && Vector2.Distance(i.Center, p.Center) < 80f)) Set(Phase.Select);
                    break;
                }
                if (!Collect(p, [itemType], new Vector2(tile.X * 16 + 8, tile.Y * 16 + 8), 5f) || phaseTicks > 300) Set(Phase.Select);
                break;
        }
    }

    private void Set(Phase ph)
    {
        phase = ph;
        phaseTicks = 0;
    }

    public override bool UsesItem => phase is Phase.Mine or Phase.Fill;
    public override object Detail => new { tile = TileID.Search.GetName(tileType), mined, filled, skipped = skip.Count, site = site is Point q ? new[] { q.X, q.Y } : null };
}

/// <summary>
/// Into an underground biome (the corruption's or crimson's for Souls of Night, the hallow's for Souls of
/// Light; hardmode enemies there drop them): the standing spot nearest the pilot's travel with the biome's
/// stone thick around it (the game's zone check counts those tiles), in the cavern layer.
/// </summary>
internal sealed class BiomeGotoTask(string biome) : Step
{
    private Point spot;
    /// <summary>Spots already gone to this run: a hunt that came back empty there moves on to the next one.</summary>
    private static readonly List<Point> Tried = [];

    // "hallow_surface": the hallowed grass band (Pixies, Unicorns); "evil_surface": the corruption's or crimson's
    // (Vertebrae and Rotten Chunks before hardmode); otherwise under the cavern line.
    private bool Surface => biome is "hallow_surface" or "evil_surface";

    private bool Biome(Tile t) => t.HasTile && (biome is "hallow" or "hallow_surface"
        ? t.TileType is TileID.Pearlstone or TileID.HallowedIce or TileID.HallowSandstone or TileID.HallowHardenedSand or TileID.Pearlsand
            || Surface && t.TileType == TileID.HallowedGrass
        : Surface && t.TileType is TileID.CorruptGrass or TileID.CrimsonGrass
            || t.TileType is TileID.Ebonstone or TileID.Crimstone or TileID.CorruptIce or TileID.FleshIce or TileID.CorruptSandstone
            or TileID.CrimsonSandstone or TileID.CorruptHardenedSand or TileID.CrimsonHardenedSand or TileID.Ebonsand or TileID.Crimsand);

    public override void Start(Player p)
    {
        Point at = Navigator.NodeOf(p);
        // Biome stone per 8x8 cell under the cavern line.
        int cw = Main.maxTilesX / 8 + 1, ch = Main.maxTilesY / 8 + 1;
        var cells = new int[cw, ch];
        int y0 = Surface ? (int)(Main.worldSurface * 0.35) : (int)Main.rockLayer, y1 = Surface ? (int)Main.worldSurface + 20 : Main.UnderworldLayer - 20;
        for (int x = 45; x < Main.maxTilesX - 45; x++)
        for (int y = y0; y < y1; y++)
            if (Biome(Main.tile[x, y])) cells[x / 8, y / 8]++;
        Point? best = null;
        float bestScore = float.MaxValue;
        for (int cx = 1; cx < cw - 1; cx++)
        for (int cy = y0 / 8 + 1; cy < y1 / 8 - 1; cy++)
        {
            int n = 0;
            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
                n += cells[cx + dx, cy + dy];
            // The zone needs a few hundred of its tiles on screen; a 24x24 block thick with them (on the
            // surface the grass is one tile deep: a lighter block).
            if (n < (Surface ? 60 : 250)) continue;
            // A standing spot in the block: solid floor, two free rows over it, no liquid.
            for (int x = cx * 8; x < cx * 8 + 8; x++)
            for (int y = cy * 8; y < cy * 8 + 8; y++)
            {
                if (!Navigator.SolidTile(x, y) || !Navigator.SolidTile(x + 1, y)) continue;
                bool free = true;
                for (int k = 1; k <= 3 && free; k++)
                    free = !Navigator.SolidTile(x, y - k) && !Navigator.SolidTile(x + 1, y - k) && Main.tile[x, y - k].LiquidAmount == 0;
                if (!free) continue;
                if (Tried.Any(t => Math.Abs(t.X - x) < 40 && Math.Abs(t.Y - y) < 30)) continue;
                // Room for spawns: enemies come on open cells near the pilot (cr5_dst: 26 of 30 Soul of Night hunts
                // in pockets of a hardmode crimson stripe ended "quiet spot").
                if (!Surface && OpenCells(x, y) < 250) continue;
                // Not in a spider cave: Black Recluses on its walls killed 44 Soul of Night hunts in cr5_dst.
                if (SpiderWalls(x, y) > 30) continue;
                float score = Resources.TravelEstimate(at, new Point(x, y)) - n * 2f;
                if (score < bestScore)
                {
                    bestScore = score;
                    best = new Point(x, y);
                }
            }
        }
        if (best == null && Tried.Count > 0)
        {
            // All tried: start over.
            Tried.Clear();
            Start(p);
            return;
        }
        if (best == null)
        {
            Result = $"fail: no underground {biome} to stand in";
            return;
        }
        spot = best.Value;
        Tried.Add(spot);
        Nav.SetGoal(new BoxGoal(spot.X - 2, spot.Y - 4, spot.X + 1, spot.Y - 1));
    }

    private static int SpiderWalls(int x, int y)
    {
        int n = 0;
        for (int cx = x - 30; cx <= x + 30; cx++)
        for (int cy = y - 24; cy <= y + 12; cy++)
            if (WorldGen.InWorld(cx, cy, 1) && Main.tile[cx, cy].WallType == WallID.SpiderUnsafe) n++;
        return n;
    }

    /// <summary>
    /// Free cells (no solid tile, no liquid) joined to the standing spot within the 40 x 24 box around it:
    /// open cells in a neighbouring pocket only hold enemies the pilot cannot reach (cr5b_dst: a Giant Bat five
    /// tiles away behind rock for a whole hunt, twenty hunts in a row).
    /// </summary>
    private static int OpenCells(int x, int y)
    {
        int x0 = x - 20, y0 = y - 18, w = 41, h = 25;
        var seen = new bool[w * h];
        var queue = new Queue<Point>();
        bool Free(int cx, int cy) => WorldGen.InWorld(cx, cy, 1) && !Navigator.SolidTile(cx, cy) && Main.tile[cx, cy].LiquidAmount == 0;
        void Visit(int cx, int cy)
        {
            if (cx < x0 || cy < y0 || cx >= x0 + w || cy >= y0 + h || seen[(cx - x0) + (cy - y0) * w] || !Free(cx, cy)) return;
            seen[(cx - x0) + (cy - y0) * w] = true;
            queue.Enqueue(new Point(cx, cy));
        }
        Visit(x, y - 1);
        int n = 0;
        while (queue.Count > 0)
        {
            Point c = queue.Dequeue();
            n++;
            Visit(c.X + 1, c.Y); Visit(c.X - 1, c.Y); Visit(c.X, c.Y + 1); Visit(c.X, c.Y - 1);
        }
        return n;
    }

    public override void Control(Player p)
    {
        Tick++;
        // Already standing in the zone (underground for the stone biomes): the hunt can start here. A fight
        // with wall crawlers out of line at the edge of the zone leaves the walk only seconds at a time.
        bool zone = biome switch
        {
            "hallow_surface" => p.ZoneHallow && !p.ZoneRockLayerHeight,
            "hallow" => p.ZoneHallow && p.ZoneRockLayerHeight,
            "evil_surface" => (p.ZoneCorrupt || p.ZoneCrimson) && !p.ZoneRockLayerHeight,
            _ => (p.ZoneCorrupt || p.ZoneCrimson) && p.ZoneRockLayerHeight,
        };
        if (zone && Navigator.Grounded(p) && Tick > 60)
        {
            Result = "success";
            return;
        }
        if (Nav.Arrived && Navigator.Grounded(p))
        {
            Result = "success";
            return;
        }
        Nav.Control(p);
        if (Nav.Failure != null)
        {
            if (++fails > 6) Result = "fail: cannot get to the underground " + biome + ": " + Nav.Failure;
            else Nav.SetGoal(new BoxGoal(spot.X - 2, spot.Y - 4, spot.X + 1, spot.Y - 1));
        }
    }

    private int fails;
    public override object Detail => new { biome, spot = new[] { spot.X, spot.Y } };
}
