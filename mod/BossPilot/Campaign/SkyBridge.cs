using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>Where a sky bridge stands (kept across attempts and checkpoints so a half-built one is finished).</summary>
public sealed class BridgePlan
{
    /// <summary>Fight-span center column, bridge row (the platforms' tile row), pillar column and its floor row.</summary>
    public int Center { get; set; }
    public int Row { get; set; }
    public int TowerX { get; set; }
    public int Ground { get; set; }
    /// <summary>+1: the pillar is right of the span (the row runs left from it), -1: left.</summary>
    public int Side { get; set; }
    public int Half { get; set; }
}

/// <summary>
/// A sky bridge for the Eater of Worlds (or the Brain of Cthulhu, which needs the crimson zone around the pilot
/// the whole fight), built from the inventory the way a player does it: a dirt pillar
/// jumped up block by block, with 2-wide platform rungs on its outer side every 4 rows as a ladder back up,
/// then a row of wooden platforms `rise` tiles above the highest ground under it, laid out from the pillar
/// top while walking along the row. A worm head steers only while it overlaps tiles and is ballistic in the
/// air (EaterOfWorlds plan), so the row is out of its reach from the ground; the pillar is a tile column it
/// could climb, so it stands `offset` tiles beyond the end of the fight span (center +- half), well outside
/// where the plan keeps the pilot. The span has to be in the corruption/crimson (the head despawns
/// otherwise), counted like SceneMetrics does around the pilot.
/// </summary>
internal sealed class SkyBridgeTask(string biome, int rise, int half, int offset, BridgePlan known) : Step
{
    public BridgePlan Plan { get; private set; } = known;
    /// <summary>Center of the fight span on the bridge row (where goto_arena brings the pilot).</summary>
    public Point Site => new(Plan.Center, Plan.Row);

    /// <summary>
    /// The farm row over a built bridge: a second tower stands on the bridge's far end and goes up to `row`,
    /// rungs outward, then `width` tiles back over the bridge (the fight row stays walkable end to end but the
    /// last tile). Under a floating island or a cloud the row comes down to 5 rows below it (at most to row 140,
    /// still in the constant sky-spawn band); null when even that is blocked.
    /// </summary>
    public static BridgePlan FarmOver(BridgePlan b, int row, int width)
    {
        int tower = b.Center - b.Side * b.Half, side = -b.Side, dir = b.Side, end = tower + dir * width;
        bool Blocked(int x, int y) => Main.tile[x, y].HasTile && Main.tileSolid[Main.tile[x, y].TileType] && !Main.tileSolidTop[Main.tile[x, y].TileType];
        // Lowest obstruction over the pilot's body along the tower (its own blocks are in column `tower`) and
        // over the row.
        int low = -1;
        for (int y = row - 4; y < b.Row - 1; y++)
        {
            bool hit = Blocked(tower - 1, y) || Blocked(tower + 1, y);
            for (int x = Math.Min(tower + dir, end); x <= Math.Max(tower + dir, end) && !hit && y <= row; x++) hit = Blocked(x, y);
            if (hit) low = y;
        }
        if (low >= 0) row = low + 5;
        if (row > 140) return null;
        return new BridgePlan { TowerX = tower, Ground = b.Row, Side = side, Row = row, Half = width / 2, Center = tower + dir * (width / 2) };
    }

    private enum Phase { Find, Go, Night, Pillar, Extend, Board, Done }
    private Phase phase;
    private int phaseTicks, top, jumpPhase, tries, placedDirt, placedPlatforms, nextX, falls, rungTicks, airTicks, placeTicks;
    private string note;

    private int Dir => -Plan.Side;
    private int End => Plan.Center + Dir * Plan.Half;

    public override void Start(Player p)
    {
        if (Plan != null) note = "continuing the bridge at " + Plan.Center;
    }

    /// <summary>Platform items of any kind (wood, stone...).</summary>
    private static bool IsPlatformItem(Item it) => it.createTile >= 0 && TileID.Sets.Platforms[it.createTile];

    private static int Platforms(Player p)
    {
        int n = 0;
        for (int i = 0; i < 58; i++)
            if (IsPlatformItem(p.inventory[i])) n += p.inventory[i].stack;
        return n;
    }

    private BridgePlan Find(Player p)
    {
        // "any": anywhere between the oceans, away from the evil biome (the mech bosses' bridge); the score
        // prefers the spawn's side.
        bool any = biome == "any";
        Landmarks.Span span = any ? new Landmarks.Span { Biome = "any", X0 = 300, X1 = Main.maxTilesX - 300 }
            : Landmarks.Nearest(biome, Navigator.NodeOf(p).X);
        if (span == null) return null;
        int blocks = Bag.BuildBlocks(p), planks = Platforms(p);
        var evil = new EvilMap();
        int[] rejected = new int[6];
        BridgePlan best = null;
        float bestScore = float.MaxValue;
        for (int c = span.X0 + half / 2; c <= span.X1 - half / 2; c += 2)
        foreach (int side in new[] { 1, -1 })
        for (int off = offset; off <= offset + 120; off += 4)
        {
            int tx = c + side * off;
            int x0 = Math.Min(tx, c - half), x1 = Math.Max(tx, c + half);
            if (x0 < 60 || x1 > Main.maxTilesX - 60) continue;
            // A head leaves the ground anywhere under the fight span and arcs ~30 tiles up: the row is
            // `rise` above the span's highest ground. A head is despawned (NPC.CheckActive) after 12.5 s
            // more than ~36 tiles from the pilot, and after each arc it plunges ~45 tiles into the ground:
            // the span's ground has to be flat so the arcs keep coming close.
            var ground = new List<int>();
            for (int x = c - half - 12; x <= c + half + 12; x++) ground.Add(Landmarks.GroundY(x));
            ground.Sort();
            int highest = ground[0], median = ground[ground.Count / 2];
            // The Destroyer ("any") and the Brain of Cthulhu (a Crimson world) fly through the ground: only the
            // Eater of Worlds needs it flat.
            if (!any && !WorldGen.crimson && median - highest > 6)
            {
                rejected[5]++;
                continue;
            }
            int row = highest - rise;
            // Hardmode: a spawn cell above worldSurface*0.35 is a sky spawn (Harpies, a Wyvern one in ten,
            // NPC.SpawnNPC), and spawn cells reach spawnRangeY (47) rows above the head. The mech bridge stays
            // under that band.
            if (any) row = Math.Max(row, (int)(Main.worldSurface * 0.35) + 52);
            // ...and the head has to stay out of reach: 70 rows over the span's highest ground (mfi's bridge
            // was capped at 162 over ground at 195-205 and the body reached the deck; the harness at 40-45
            // rows: 0/8).
            if (any && row > highest - 70) row = -1;
            for (int x = Math.Min(tx, c - half); x <= Math.Max(tx, c + half); x++)
                if (Landmarks.GroundY(x) - 8 < row) row = -1;
            if (row < 0)
            {
                rejected[0]++;
                continue;
            }
            int gy = Landmarks.GroundY(tx);
            int g = Arena.Ground(tx, gy - 8, gy + 8);
            if (g < 0 || row < 45 || g - row > blocks - 4 || Math.Abs(c - side * half - tx) + (g - row) * 2 / 3 + 4 > planks)
            {
                rejected[0]++;
                continue;
            }
            // The pilot drifts +-34 tiles around the center during the fight: corrupt everywhere there (the
            // Eater of Worlds), or nowhere near it (anything else).
            if (!any && (evil.Count(c - 34, row) < 500 || evil.Count(c, row) < 500 || evil.Count(c + 34, row) < 500)
                || any && (evil.Count(c - 34, row) > 50 || evil.Count(c, row) > 50 || evil.Count(c + 34, row) > 50))
            {
                rejected[1]++;
                continue;
            }
            // The pilot's body (columns tx-1..tx+1, three rows above its feet) rises along the pillar.
            if (!Arena.Clear(x0, x1, row - 4, row) || !Arena.Clear(tx - 1, tx + 1, row - 3, g - 1) || Trees(tx - 1, tx + 1, row - 3, g - 1))
            {
                rejected[2]++;
                continue;
            }
            // The pillar outside the biome's zone: by day only slimes come there, nothing that knocks the pilot off.
            // All the way down to the ground (an old pillar's top can pass for ground above an evil chasm);
            // hardmode's spread underground below it does not reach the pilot on the pillar.
            bool safe = true;
            for (int y = row; y <= g; y += 20) safe &= evil.Count(tx, y) < 150;
            safe &= evil.Count(tx, g) < 150;
            if (safe) rejected[3]++;
            else rejected[4]++;
            // Hardmode's spread reaches the soil under most valleys: an evil foot of the pillar costs in
            // proportion (only its lower rows are in the zone; the fight row itself must be clear, above).
            float score = (safe ? 0f : 400f + (any ? evil.Count(tx, g) * 0.5f : 0f)) + (g - row) * 6f + (off + half) * 1.5f + Math.Abs(tx - Main.spawnTileX) * 0.3f + (median - highest) * (any ? 5f : 30f);
            if (score < bestScore)
            {
                bestScore = score;
                best = new BridgePlan { Center = c, Row = row, TowerX = tx, Ground = g, Side = side, Half = half };
            }
        }
        siting = $"rejected ground/blocks {rejected[0]}, not flat {rejected[5]}, not evil {rejected[1]}, not clear {rejected[2]}; ok safe {rejected[3]}, unsafe {rejected[4]}"
            + (best != null ? $"; pillar evil {evil.Count(best.TowerX, best.Ground)}" : "");
        return best;
    }

    private string siting;

    private static bool Trees(int x0, int x1, int y0, int y1)
    {
        for (int x = x0; x <= x1; x++)
            for (int y = y0; y <= y1; y++)
                if (Main.tile[x, y].HasTile && Main.tileAxe[Main.tile[x, y].TileType]) return true;
        return false;
    }

    /// <summary>
    /// Corruption/crimson tiles in SceneMetrics' scan box around a point (Main.buffScanArea*), from a prefix
    /// sum over the surface band.
    /// </summary>
    private sealed class EvilMap
    {
        private const int Y0 = 40, Y1 = 600;
        private readonly int[,] sum = new int[Main.maxTilesX + 1, Y1 - Y0 + 1];

        public EvilMap()
        {
            for (int x = 0; x < Main.maxTilesX; x++)
            {
                int col = 0;
                for (int y = Y0; y < Y1; y++)
                {
                    Tile t = Main.tile[x, y];
                    if (t.HasTile && (TileID.Sets.Corrupt[t.TileType] || TileID.Sets.Crimson[t.TileType])) col++;
                    sum[x + 1, y - Y0 + 1] = sum[x, y - Y0 + 1] + col;
                }
            }
        }

        // sum[x+1, k] = tiles in columns 0..x, rows Y0..Y0+k-1.
        public int Count(int cx, int cy)
        {
            int hw = Main.buffScanAreaWidth / 2, hh = Main.buffScanAreaHeight / 2;
            int x0 = Math.Clamp(cx - hw, 0, Main.maxTilesX), x1 = Math.Clamp(cx + hw, 0, Main.maxTilesX);
            int k0 = Math.Clamp(cy - hh - Y0, 0, Y1 - Y0), k1 = Math.Clamp(cy + hh - Y0, 0, Y1 - Y0);
            return sum[x1, k1] - sum[x0, k1] - sum[x1, k0] + sum[x0, k0];
        }
    }

    /// <summary>Row of the pillar's top block (Ground when nothing is built yet).</summary>
    private int PillarTop()
    {
        int s = Plan.Ground;
        while (s > Plan.Row && Navigator.SolidTile(Plan.TowerX, s - 1)) s--;
        return s;
    }

    private bool IsPlatform(int x, int y) => Main.tile[x, y].HasTile && TileID.Sets.Platforms[Main.tile[x, y].TileType];

    public override void Control(Player p)
    {
        Tick++;
        phaseTicks++;
        switch (phase)
        {
            case Phase.Find:
            {
                Plan ??= Find(p);
                if (Plan == null)
                {
                    Result = $"fail: no bridge site in the {biome} (blocks {Bag.BuildBlocks(p)}, platforms {Platforms(p)}; {siting})";
                    return;
                }
                int need = Math.Abs(End - Plan.TowerX) + 2 * ((Plan.Ground - Plan.Row) / 3) + 2;
                if (Platforms(p) < need - CountRow()) note = $"only {Platforms(p)} platforms for {need}";
                GoToTop();
                break;
            }
            case Phase.Go:
            {
                Point n = Navigator.NodeOf(p);
                if (Navigator.Grounded(p) && n.Y + 1 == top && Math.Abs(p.Center.X - (Plan.TowerX * 16 + 8)) < 6f)
                {
                    Set(Phase.Pillar);
                    break;
                }
                if (Nav.Arrived && Navigator.Grounded(p))
                {
                    // Close enough (on a rung or the floor beside the pillar): step onto the column.
                    Center(p, Plan.TowerX);
                    if (phaseTicks > 600) Fail("cannot stand on the pillar");
                    break;
                }
                Nav.Control(p);
                // The site can be a long walk (from an altar under the desert): 10 minutes.
                if (Nav.Failure != null || phaseTicks > 36000) Fail("cannot reach the pillar: " + (Nav.Failure ?? "timeout"));
                break;
            }
            case Phase.Night:
                if (Main.dayTime)
                {
                    GoToTop();
                    break;
                }
                if (!Nav.Arrived && Nav.Failure == null) Nav.Control(p);
                else Brake(p);
                break;
            case Phase.Pillar:
                Pillar(p);
                break;
            case Phase.Extend:
                Extend(p);
                break;
            case Phase.Board:
                if (Nav.Arrived)
                {
                    Set(Phase.Done);
                    break;
                }
                Nav.Control(p);
                if (Nav.Failure != null || phaseTicks > 36000) Fail("cannot get onto the bridge: " + (Nav.Failure ?? "timeout"));
                break;
            case Phase.Done:
                Result = "success";
                break;
        }
    }

    private int CountRow()
    {
        int n = 0;
        for (int x = Math.Min(Plan.TowerX, End); x <= Math.Max(Plan.TowerX, End); x++)
            if (IsPlatform(x, Plan.Row)) n++;
        return n;
    }

    /// <summary>The pillar, its rungs and the row are not terrain to dig through (NavGrid.Blacklist: NoDig).</summary>
    public static void Protect(BridgePlan b)
    {
        if (b == null) return;
        for (int y = b.Row; y <= b.Ground; y++)
            for (int k = 0; k <= 2; k++)
                NavGrid.Blacklist.Add(NavGrid.Key(b.TowerX + b.Side * k, y));
        int end = b.Center - b.Side * b.Half;
        for (int x = Math.Min(b.TowerX, end); x <= Math.Max(b.TowerX, end); x++)
            NavGrid.Blacklist.Add(NavGrid.Key(x, b.Row));
        // A farm tower on the far end (FarmOver) and its rungs, up into the sky band.
        for (int y = b.Row - 45; y < b.Row; y++)
            for (int k = 0; k <= 2; k++)
                NavGrid.Blacklist.Add(NavGrid.Key(end - b.Side * k, y));
        // No blocks of the navigator's (gap bridges, pillars) in the air over and under the row: arrows from
        // the row go down through it at the worm (mf9: a strip 5 rows under the row stopped nearly every shot).
        for (int x = Math.Min(b.TowerX, end) - 3; x <= Math.Max(b.TowerX, end) + 3; x++)
            for (int y = b.Row - 8; y <= Math.Min(b.Ground, b.Row + 60); y++)
                if (y != b.Row) NavGrid.NoPlace.Add(NavGrid.Key(x, y));
    }

    /// <summary>Walk (or climb the rungs) to the pillar top; the pillar phase then continues it.</summary>
    private void GoToTop()
    {
        Protect(Plan);
        top = PillarTop();
        if (top == Plan.Row)
        {
            nextX = Plan.TowerX + Dir;
            Set(Phase.Extend);
            return;
        }
        if (!Main.dayTime)
        {
            // The pillar goes up by day (zombies and flying eyes at night): wait on the ground beside it.
            int a = Plan.TowerX + 3 * Plan.Side - 1, b = Plan.TowerX + 5 * Plan.Side - 1;
            Nav.SetGoal(new BoxGoal(Math.Min(a, b), Plan.Ground - 12, Math.Max(a, b), Plan.Ground + 4));
            Set(Phase.Night);
            return;
        }
        // Node (x, y): center column x + 1, floor row y + 1.
        Nav.SetGoal(new BoxGoal(Math.Min(Plan.TowerX - 1, Plan.TowerX - 1 + 2 * Plan.Side), top - 1, Math.Max(Plan.TowerX - 1, Plan.TowerX - 1 + 2 * Plan.Side), top - 1));
        Set(Phase.Go);
    }

    private static void Center(Player p, int column)
    {
        float dx = column * 16 + 8 - p.Center.X;
        if (dx > 2f && p.velocity.X < 1.5f) p.controlRight = true;
        else if (dx < -2f && p.velocity.X > -1.5f) p.controlLeft = true;
        else Brake(p);
    }

    /// <summary>
    /// One block per jump: rise, place dirt in the cell the feet just left, land on it. On every 3rd row a
    /// 2-wide platform rung goes on the outer side first (the way back up after a death or a knock-off: a
    /// hop from a rung onto the top takes at most 3 rows).
    /// </summary>
    private void Pillar(Player p)
    {
        if (top <= Plan.Row)
        {
            nextX = Plan.TowerX + Dir;
            Set(Phase.Extend);
            return;
        }
        int dirt = Bag.FindBlock(p);
        if (dirt < 0)
        {
            Fail("out of blocks");
            return;
        }
        var cell = new Point(Plan.TowerX, top - 1);
        if (jumpPhase == 0 && Navigator.Grounded(p) && (int)Math.Round((p.position.Y + p.height) / 16f) != top)
        {
            // Knocked off the pillar: back up the rungs (or around on the ground) to its top.
            note = $"fell off at row {top}";
            falls++;
            if (falls > 6) Fail("knocked off the pillar too often");
            else GoToTop();
            return;
        }
        if (phaseTicks > 1800)
        {
            Fail($"no pillar progress at row {top}");
            return;
        }
        if (jumpPhase == 0)
        {
            Center(p, Plan.TowerX);
            if (!Navigator.Grounded(p) || Math.Abs(p.Center.X - (Plan.TowerX * 16 + 8)) > 4f || Math.Abs(p.velocity.X) > 0.4f) return;
            // A rung whenever the last one (or the floor) is 3 rows down.
            bool rungNear = false;
            for (int y = top; y < Math.Min(top + 3, Plan.Ground); y++) rungNear |= IsPlatform(Plan.TowerX + Plan.Side, y);
            if (top <= Plan.Ground - 3 && !rungNear)
                for (int k = 1; k <= 2; k++)
                {
                    var rung = new Point(Plan.TowerX + Plan.Side * k, top);
                    if (Main.tile[rung.X, rung.Y].HasTile) continue;
                    int slot = Bag.Find(p, IsPlatformItem);
                    if (slot < 0 || rungTicks > 120) break;
                    rungTicks++;
                    UseAt(p, slot, rung);
                    return;
                }
            Tile c = Main.tile[cell.X, cell.Y];
            if (c.HasTile && !Main.tileCut[c.TileType] && !Navigator.SolidTile(cell.X, cell.Y))
            {
                int tool = Main.tileAxe[c.TileType] ? Bag.Find(p, it => it.axe > 0) : Kit.PickSlot;
                if (tool >= 0) UseAt(p, tool, cell);
                return;
            }
            p.controlJump = true;
            jumpPhase = 1;
            rungTicks = 0;
            return;
        }
        // Rising: once the feet are above the cell, fill it and land on it (then 2: only land, so the
        // rungs keep up with the top).
        p.controlJump = p.velocity.Y < 0f && jumpPhase == 1;
        Center(p, Plan.TowerX);
        if (jumpPhase == 1 && Navigator.SolidTile(cell.X, cell.Y))
        {
            top--;
            placedDirt++;
            tries = 0;
            phaseTicks = 0;
            jumpPhase = 2;
            return;
        }
        if (jumpPhase == 1 && p.position.Y + p.height <= cell.Y * 16 - 1) UseAt(p, dirt, cell);
        if (++airTicks > 20 && Navigator.Grounded(p) || airTicks > 150)
        {
            if (jumpPhase == 1 && ++tries > 8) Fail($"pillar block at {cell} did not take");
            jumpPhase = 0;
            airTicks = 0;
        }
    }

    /// <summary>Lays the row from the pillar top toward the far end, walking on what is already laid.</summary>
    private void Extend(Player p)
    {
        int end = End;
        while ((Dir > 0 ? nextX <= end : nextX >= end) && (IsPlatform(nextX, Plan.Row) || Navigator.SolidTile(nextX, Plan.Row)))
        {
            nextX += Dir;
            placedPlatforms++;
            placeTicks = 0;
            phaseTicks = 0;
        }
        if (Dir > 0 ? nextX > end : nextX < end)
        {
            // Finished (or already standing): walk to the middle of the fight span.
            Nav.SetGoal(new BoxGoal(Plan.Center - 3, Plan.Row - 1, Plan.Center + 1, Plan.Row - 1));
            Set(Phase.Board);
            return;
        }
        int slot = Bag.Find(p, IsPlatformItem);
        if (slot < 0)
        {
            note = $"platforms ran out at x {nextX}";
            Fail(note);
            return;
        }
        var cell = new Point(nextX, Plan.Row);
        if (Navigator.SolidTile(cell.X, cell.Y))
        {
            // A block the navigator laid while bridging back: walkable, part of the row.
            nextX += Dir;
            return;
        }
        Tile blocker = Main.tile[cell.X, cell.Y];
        if (blocker.HasTile && !IsPlatform(cell.X, cell.Y))
        {
            // A branch, a vine, a torch in the row: clear it first (axe for tree tiles), from where the tool
            // reaches it; else walk closer below.
            int tool = Main.tileAxe[blocker.TileType] ? Bag.Find(p, it => it.axe > 0) : Kit.PickSlot;
            int boost = tool >= 0 ? p.inventory[tool].tileBoost : 0;
            if (tool >= 0 && Navigator.Grounded(p) && Navigator.InReach(p, cell, boost))
            {
                Brake(p);
                UseAt(p, tool, cell);
                if (++placeTicks > 1500) Fail($"cell {cell} stays blocked ({TileID.Search.GetName(blocker.TileType)})");
                return;
            }
        }
        else if (Navigator.Grounded(p) && Navigator.InReach(p, cell))
        {
            Brake(p);
            UseAt(p, slot, cell);
            // Counted from the first tick in reach (walking there takes its own time).
            if (++placeTicks > 240) Fail($"platform at {cell} did not take");
            return;
        }
        // Walk along the row to four tiles short of the edge (node x: center column - 1): a hit's
        // knockback (4.5 px/tick for ~17 ticks) must not carry the pilot over it.
        int stand = nextX - Dir * (blocker.HasTile && !IsPlatform(cell.X, cell.Y) ? 2 : 4);
        if (Nav.Goal is not BoxGoal b || b.X0 != stand - 1)
            Nav.SetGoal(new BoxGoal(stand - 1, Plan.Row - 1, stand - 1, Plan.Row - 1));
        Nav.Control(p);
        // From afar (a finished pillar sends a pilot back from the spawn straight here) the walk takes its time:
        // cr5_dst ran out of its 30 s a thousand tiles away, 30 times over.
        bool far = Math.Abs(p.Center.X / 16f - nextX) > 60 || Math.Abs(p.Center.Y / 16f - Plan.Row) > 30;
        if (Nav.Failure != null || phaseTicks > (far ? 36000 : 1800)) Fail($"walking the row stopped at x {nextX}: {Nav.Failure ?? "timeout"}");
    }

    private void Fail(string why)
    {
        note = why;
        Result = "fail: " + why;
    }

    private void Set(Phase ph)
    {
        phase = ph;
        phaseTicks = 0;
        jumpPhase = 0;
    }

    public override bool UsesItem => phase is Phase.Pillar or Phase.Extend;
    public override bool HoldStill => phase is Phase.Pillar or Phase.Extend;

    private int Rungs()
    {
        int n = 0;
        for (int y = Plan.Row; y < Plan.Ground; y++)
            for (int k = 1; k <= 2; k++)
                if (IsPlatform(Plan.TowerX + Plan.Side * k, y)) n++;
        return n;
    }

    public override object Detail => Plan == null ? new { note } : new
    {
        rungs = Rungs(), falls, siting,
        center = Plan.Center, row = Plan.Row, tower = new[] { Plan.TowerX, Plan.Ground }, height = Plan.Ground - Plan.Row,
        span = new[] { Math.Min(Plan.TowerX, End), Math.Max(Plan.TowerX, End) }, dirt = placedDirt, platforms = placedPlatforms, row_now = CountRow(), note,
    };
}
