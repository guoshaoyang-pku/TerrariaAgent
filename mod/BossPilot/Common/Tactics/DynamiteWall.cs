using System;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Bosses;

namespace BossPilot.Common.Tactics;

/// <summary>
/// The runners' Wall of Flesh kill (Classic WR, Sn0wMak3r 48:12, video 16:09-16:40): run a short
/// bridge ahead of the wall and leave lit Dynamite on it behind, so the wall walks into each stick
/// as its fuse ends (8000 -> 0 in ~20 s). A stick explodes ~295 ticks after the throw into a
/// 250 x 250 px box doing 250 (the mouth has 12 defense, the eyes 0; all share one life), so it
/// only lands if the wall reaches it within the fuse: the pilot keeps no further ahead than the
/// wall travels in a fuse (1.5 px/tick at full life, faster as its life drops) and throws back
/// toward it once it is close enough. The wrapped WallOfFlesh plan does the running and dodging;
/// this picks the row, lays the bridge and takes over the hands.
///
/// The bridge is what a runner builds from the dirt the hellevator dug: one row of blocks `length`
/// tiles long (platforms are no use, a stick falls through them), laid only where the row is not
/// natural ash already, no roof, no deck. Sticks lie on it and the blasts crater it behind the
/// pilot. The row is the one where the wall's own height rule puts its mouth within a stick's box:
/// AI_027 scans from 7 rows under its center down (and up) until it has counted 15 solid-or-liquid
/// cells across its 7 columns, adds 4, and centers itself between the two; so the mouth sits at
/// mid-cavern, and the bridge goes 4-9 rows under where that will be (Mouth: the same scan on the
/// world with the bridge in it). A 1-row bridge adds 7 cells to the scan and barely moves it.
/// </summary>
public sealed class DynamiteWall : BossPlan
{
    public readonly WallOfFlesh Inner;
    private readonly int length, behind;
    private int ticks, throws, lastLife = -1, dirt, row, slot = Slot, gun;
    private bool moved;
    /// <summary>The harness kit's dynamite slot; a campaign bag keeps it wherever Bag.Organize put it.</summary>
    private const int Fuse = 295, Slot = 9;

    /// <summary>Sticks the harness kit carries (n&lt;count&gt;; 0: the bow alone on the same row).</summary>
    private readonly int sticks;
    /// <summary>f1: the site the WR route digs its hellevator onto (SearchFloor: the row on the underworld's floor).</summary>
    private bool floor;
    /// <summary>s1: the stepped runway (Profile) built in place of the flat row.</summary>
    private bool stepped;
    /// <summary>
    /// c&lt;k&gt;: a ceiling, two rows of dirt k rows over the row along the span (0: none). The wall's height is
    /// its scan's (AI_027: 15 solid or liquid cells across its 7 columns, each way from its center, +4), and its eyes
    /// sit halfway between the mouth and that top and bottom (AI_028): a low ceiling pulls the eyes in toward the mouth
    /// so one blast on the row reaches all three parts, each a separate hit on the one life pool (realLife).
    /// </summary>
    private int ceiling;
    /// <summary>g&lt;k&gt;: tiles between a new stick and each one still lit (8: a blast breaks the dirt within 7 and drops the
    /// sticks lying there; the WR throws one every 0.8 s, so the A/B runs looser spacings).</summary>
    private int spacing = 8;
    /// <summary>k&lt;tiles&gt;: the least distance kept from the wall (the WR runs from his first throw with it 33-38 tiles
    /// off and it never closes: fight_kinematics.md; at the default ~27 the pilot stood 9 s at the door, bf_s55_9_2).</summary>
    private int keepMin;
    /// <summary>Where the fight began and the furthest the pilot went from it along the row (the runway it used).</summary>
    private float startX = float.NaN, usedMax;
    private bool wallSeen, usedLogged;
    /// <summary>m1: the fight planned on the real kernel (WallMpc) instead of the stick model.</summary>
    private WallMpc mpc;

    public DynamiteWall(BossPlan inner, int length = 160, int behind = 40, int sticks = 999)
    {
        Inner = inner as WallOfFlesh ?? throw new ArgumentException("dynamite_wall wraps the Wall of Flesh plan");
        this.length = length;
        this.behind = behind;
        this.sticks = sticks;
    }

    public static DynamiteWall Parse(string tactic, BossPlan inner)
    {
        int l = 160, b = 40, n = 999, fl = 0, st = 0, ce = 0, g = 8, kp = 0, mp = 0;
        foreach (string f in tactic.Split(':')[1..])
        {
            int v = int.Parse(f[1..]);
            switch (f[0]) { case 'l': l = v; break; case 'b': b = v; break; case 'n': n = v; break; case 'f': fl = v; break; case 's': st = v; break; case 'c': ce = v; break; case 'g': g = v; break; case 'k': kp = v; break; case 'm': mp = v; break; }
        }
        return new DynamiteWall(inner, l, b, n) { floor = fl > 0, stepped = st > 0, ceiling = ce, spacing = g, keepMin = kp, mpc = mp > 0 ? new WallMpc { BaseOnly = mp == 2, OpenLoop = mp == 3 } : null };
    }

    public override string Boss => Inner.Boss;
    public override string Name => $"DynamiteWall({Inner.Name},l{length},b{behind})";

    private static int FleeDir(Point site) => site.X >= Main.maxTilesX / 2 ? -1 : 1;

    /// <summary>
    /// The site: the plan's hellbridge x (the spawn column) on the row whose bridge the wall's mouth
    /// would ride 4-9 rows over along the run (Score), ties to the least digging. The plan's site
    /// convention is 6 rows under the bridge row.
    /// </summary>
    public override Point ArenaSite(ScenarioConfig s)
    {
        Point inner = Inner.ArenaSite(s);
        if (siteWorld == Main.worldID && siteFor == (length, behind)) { WallOfFlesh.RunSpan = span; return site; }
        RowSite r = floor ? SearchFloor(inner.X, length, behind) : Search(inner.X, inner.Y - 6, length, behind);
        row = r.Row;
        span = (r.X0, r.X1);
        JoustLog.Line($"dynamite_wall row {row} from column {r.Start} ({r.Start - inner.X:+#;-#;0} from the plan's {inner.X}, its row {inner.Y - 6}): {r.Fit} of {(length + behind) / 4} sampled columns put the mouth 4-9 rows over the row, {r.Dig.Count} cells to dig");
        WallOfFlesh.RunSpan = span;
        siteWorld = Main.worldID;
        siteFor = (length, behind);
        // The site is the row itself: the pilot spawns and runs on it (the plan's own site is 6 rows under its bridge).
        site = new Point(r.Start, row);
        return site;
    }

    /// <summary>
    /// The row a runner lays: start column, span (`behind` tiles of it on the side the wall comes from,
    /// `length` toward the world center, the way it runs), the run direction, how many sampled columns put
    /// the mouth 4-9 rows over the row, and the cells over the row to dig for the 8-row headroom.
    /// </summary>
    public sealed record RowSite(int Row, int X0, int X1, int Start, int Dir, int Fit, System.Collections.Generic.List<Point> Dig);

    /// <summary>
    /// The site search without the arena: start columns within 400 tiles of `cx` (a runner walks a little along
    /// the underworld from the shaft's bottom for a better stretch, on the same side of the center), every row
    /// of the band; `fallbackRow` when nothing scores. Callable from a run (the campaign's wof_row step).
    /// </summary>
    public static RowSite Search(int cx, int fallbackRow, int length = 160, int behind = 40, bool buildCost = false, Point? from = null,
        (int x, int outDir, int floor)? door = null)
    {
        int dir = FleeDir(new Point(cx, 0));
        int bestRow = fallbackRow, bestX = cx, best = int.MinValue, bestFit = 0;
        for (int off = -400; off <= 400; off += 50)
        {
            int sx = cx + off;
            if (sx < 100 || sx > Main.maxTilesX - 100 || FleeDir(new Point(sx, 0)) != dir) continue;
            int x0 = Math.Min(sx - dir * behind, sx + dir * length), x1 = Math.Max(sx - dir * behind, sx + dir * length);
            for (int r = Main.maxTilesY - 165; r <= Main.maxTilesY - 95; r++)
            {
                int score = Score(x0, x1, r, out int fit, out _) - Math.Abs(off) / 25;
                // A run lays the row itself: every cell of it not ground already is a block of dirt, and with no ground
                // on it at all the pilot first pillars up to it from the floor (the cheapest pillar in the span).
                if (buildCost) score -= BuildCost(x0, x1, r);
                // The trip there from the hell house (the run's spawn point in the underworld): columns plus twice the
                // rows, as walking and dropping cost (every w_row death in wr-survival.md came on that trip, ~4 hp/s).
                if (from is Point o) score -= (Math.Abs(sx - o.X) + 2 * Math.Abs(r - o.Y)) / 4;
                // The row's first stretch, every column: where the pilot stands longest (its start, the first cells
                // laid); lava or hellstone at the body there burned it down in 3 s (wofr8_s47 at 2250-2253).
                if (buildCost)
                    for (int x = sx - 3; x <= sx + 24; x++)
                    {
                        int cx2 = sx + (x - sx) * dir;
                        for (int y = r - 3; y <= r; y++)
                        {
                            Tile t = Main.tile[cx2, y];
                            if (t.LiquidAmount > 0 && t.LiquidType == LiquidID.Lava || t.HasTile && t.TileType == TileID.Hellstone) score -= 30;
                        }
                    }
                if (score > best) { best = score; bestRow = r; bestX = sx; bestFit = fit; }
            }
        }
        // From the hell house (the campaign's w_row): a row 4-12 rows under the house floor, starting just outside its door,
        // when the wall's mouth still rides over it on at least half as many columns as the best row anywhere (AI_027 clamps
        // the mouth to UnderworldLayer+10 and up, so near the band's top the fit often holds). The way there is a few rows
        // dug down from the door and the row laid on the level, never the trip down to the lava shore and the pillar up
        // (rc1/rc3_s47: 25 of 36 deaths there; seeds 47 and 34 have no solid column under the house down to the open row).
        if (door is (int dx, int dout, int floor))
        {
            int hBest = int.MinValue, hRow = -1, hX = -1, hFit = 0, maxFit = -1, maxFitRow = -1;
            for (int k = 2; k <= 6; k++)
            {
                int sx = dx + dout * k;
                int x0 = Math.Min(sx - dir * behind, sx + dir * length), x1 = Math.Max(sx - dir * behind, sx + dir * length);
                for (int r = floor + 4; r <= floor + 12; r++)
                {
                    int score = Score(x0, x1, r, out int fit, out _) - BuildCost(x0, x1, r, pillarFree: true) - k;
                    if (fit > maxFit) { maxFit = fit; maxFitRow = r; }
                    if (2 * fit >= bestFit && score > hBest) { hBest = score; hRow = r; hX = sx; hFit = fit; }
                }
            }
            Console.WriteLine($"[BossPilot] wof row: house-level band (floor {floor}): {(hRow < 0 ? $"no row with half the best fit (its best: {maxFit} at row {maxFitRow})" : $"row {hRow} from {hX}, fit {hFit}")}; best open row {bestRow} from {bestX}, fit {bestFit}");
            if (hRow >= 0) return Site(hX, hRow, hFit, dir, length, behind);
        }
        return Site(bestX, bestRow, bestFit, dir, length, behind);
    }

    /// <summary>
    /// The WR route's site, chosen up top before the hellevator (which is then dug down onto its start): start columns
    /// within 400 tiles of `cx` (the spawn) on its side of the center, every row of the band; the mouth fit first, then
    /// the cells to lay (the row on the underworld's floor: ash and ground under most of it, gaps bridged short), long
    /// gaps (no ground in the row or the two under it for more than 8 columns), lava at the start, and the surface walk.
    /// From the hell house's level instead (WofRow.Plan) the trip down to an open-cavern row cost every run (wr-survive).
    /// </summary>
    public static RowSite SearchFloor(int cx, int length = 260, int behind = 40, int range = 400, bool shaftCheck = true, float offCost = 0.1f)
    {
        int dir = FleeDir(new Point(cx, 0));
        int bestRow = Main.UnderworldLayer + 50, bestX = cx, best = int.MinValue, bestFit = 0;
        // The mouth fit first, as a floor: only rows with at least 70% of the best fit anywhere (seed 34: a floor row
        // with 18 of 75 sampled columns lost 0/3 with the wall at 96%).
        int topFit = 0;
        var cands = new System.Collections.Generic.List<(int score, int sx, int r, int fit, int lay)>();
        var bricksOf = new System.Collections.Generic.Dictionary<(int, int), int>();
        int houseStarts = 0;
        for (int pass = 0; pass < 2; pass++)
        for (int off = -range; off <= range; off += 10)
        {
            int sx = cx + off;
            if (sx < 100 || sx > Main.maxTilesX - 100 || FleeDir(new Point(sx, 0)) != dir) continue;
            int x0 = Math.Min(sx - dir * behind, sx + dir * length), x1 = Math.Max(sx - dir * behind, sx + dir * length);
            for (int r = Main.maxTilesY - 165; r <= Main.maxTilesY - 95; r++)
            {
                int score = Score(x0, x1, r, out int fit, out _);
                if (pass == 0) { topFit = Math.Max(topFit, fit); continue; }
                if (fit * 10 < topFit * 7) continue;
                int lay = 0, gap = 0, longGaps = 0;
                for (int x = x0; x <= x1; x++)
                {
                    bool cell = Main.tile[x, r].HasTile && Main.tileSolid[Main.tile[x, r].TileType] && !Main.tileSolidTop[Main.tile[x, r].TileType];
                    if (!cell) lay++;
                    bool under = cell || Main.tile[x, r + 1].HasTile && Main.tileSolid[Main.tile[x, r + 1].TileType] || Main.tile[x, r + 2].HasTile && Main.tileSolid[Main.tile[x, r + 2].TileType];
                    gap = under ? 0 : gap + 1;
                    if (gap > 8) longGaps++;
                }
                // Lava in the row's cells or the body's rows over them: a block does not go into lava (wb5_s15: 2312,1048
                // in a lava pool, every attempt stopped there), and the pilot burns standing in it.
                int lavaRow = 0;
                for (int x = x0; x <= x1; x++)
                    for (int y = r - 3; y <= r; y++)
                        if (Main.tile[x, y].LiquidAmount > 0 && Main.tile[x, y].LiquidType == LiquidID.Lava) { lavaRow++; break; }
                // The pilot's corridor over the row (3 rows) through blocks the route's pickaxes do not cut (an underworld
                // ruin's obsidian / hellstone bricks: f3_s55_9's row ran into one 7 columns out and never got past), and
                // lava in the row's own cell, where a platform does not take (f3_s47_10, f2_s47_5): near vetoes.
                // Natural hellstone (it is in most rows' corridor somewhere) is a cost; a ruin's blocks are counted apart.
                int bricks = 0, lavaCell = 0, hellCols = 0;
                for (int x = x0; x <= x1; x++)
                {
                    for (int y = r - 3; y < r; y++)
                        if (Uncut(x, y)) { bricks++; break; }
                    for (int y = r - 3; y < r; y++)
                        if (Main.tile[x, y].HasTile && Main.tile[x, y].TileType == TileID.Hellstone) { hellCols++; break; }
                    if (Main.tile[x, r].LiquidAmount > 0 && Main.tile[x, r].LiquidType == LiquidID.Lava && !Main.tile[x, r].HasTile) lavaCell++;
                }
                int lavaStart = 0;
                for (int x = sx - 4; x <= sx + 4; x++)
                    for (int y = r - 3; y <= r; y++)
                        if (Main.tile[x, y].LiquidAmount > 0 && Main.tile[x, y].LiquidType == LiquidID.Lava) lavaStart++;
                // The WR route's hell house stands on the row behind the start (HellHouseTask.RowSite): a start without
                // ground for it there loses to any that has it (wg1_s55: open air on both sides of 2160).
                bool house = Campaign.HellHouseTask.HouseGround(dir > 0 ? sx - 10 : sx + 1, r, sx) == null;
                // ... and a shaft behind it the pickaxe can dig (sa2_s34: crimstone at 223 in every column near 2508).
                bool shaft = house && !shaftCheck || house && Enumerable.Range(0, 31).Any(k => Campaign.WofSiteTask.Uncut(sx - dir * (11 + k) - (dir > 0 ? 1 : 0)) == 0);
                // offCost: each column between the search's center and the start. From the hellevator's landing ("here") every
                // one is walked across the underworld at night before the house stands (f2: houses 60-130 columns off the
                // landing, 109 lava deaths in hl_house over 30 fresh runs).
                score -= lay + 3 * longGaps + 20 * lavaStart + 30 * lavaRow + (int)(Math.Abs(off) * offCost) + (house ? 0 : 400) + (shaft ? 0 : 300) + 100 * lavaCell + 50 * hellCols;
                if (score > best) { best = score; bestRow = r; bestX = sx; bestFit = fit; }
                cands.Add((score, sx, r, fit, lay));
                bricksOf[(sx, r)] = bricks;
                if (house) houseStarts++;
            }
        }
        // The stepped runway (Profile) on the best 20: cells to lay under it, in place of the flat row's.
        var top20 = cands.OrderByDescending(c => c.score).Take(20).ToList();
        var stepped = new System.Collections.Generic.Dictionary<(int, int), int>();
        foreach (var c in top20)
        {
            int cx0 = Math.Min(c.sx - dir * behind, c.sx + dir * length), cx1 = Math.Max(c.sx - dir * behind, c.sx + dir * length);
            Profile(cx0, cx1, c.sx, dir, c.r, out int sl, out _);
            stepped[(c.sx, c.r)] = sl;
            int sc = c.score + c.lay - sl;
            if (sc > best || stepped.Count == 1) { best = sc; bestRow = c.r; bestX = c.sx; bestFit = c.fit; }
        }
        cands = cands.Select(c => stepped.TryGetValue((c.sx, c.r), out int sl) ? (c.score + c.lay - sl, c.sx, c.r, c.fit, c.lay) : (int.MinValue / 2, c.sx, c.r, c.fit, c.lay)).ToList();
        // The best three (distinct starts): mouth fit, cells to lay and what each lies over (the floor fraction: cells
        // with ground in the row or just under it; over lava / over air: the first thing under an open cell).
        var lines = new System.Collections.Generic.List<string>();
        foreach (var c in cands.OrderByDescending(c => c.score))
        {
            if (lines.Count >= 3) break;
            if (lines.Any(l => l.Contains($"from {c.sx} "))) continue;
            int x0 = Math.Min(c.sx - dir * behind, c.sx + dir * length), x1 = Math.Max(c.sx - dir * behind, c.sx + dir * length);
            int floorCells = 0, overLava = 0, overAir = 0;
            for (int x = x0; x <= x1; x++)
            {
                bool solid(int y) => Main.tile[x, y].HasTile && Main.tileSolid[Main.tile[x, y].TileType];
                if (solid(c.r) || solid(c.r + 1)) { floorCells++; if (solid(c.r)) continue; }
                int y = c.r + 1;
                while (y < c.r + 60 && !solid(y) && Main.tile[x, y].LiquidAmount == 0) y++;
                if (Main.tile[x, y].LiquidAmount > 0 && Main.tile[x, y].LiquidType == LiquidID.Lava) overLava++;
                else overAir++;
            }
            lines.Add($"row {c.r} from {c.sx} : fit {c.fit}, {c.lay} cells to lay flat, {(stepped.TryGetValue((c.sx, c.r), out int sv) ? sv : -1)} stepped ({overLava} over lava, {overAir} over a deeper floor), floor fraction {floorCells * 100 / (x1 - x0 + 1)}%, score {c.score}");
        }
        Console.WriteLine($"[BossPilot] wof floor search (top fit {topFit}, 70% floor {topFit * 7 / 10}, {houseStarts} candidates with house ground): " + string.Join(" | ", lines));
        // Blocks the route's pickaxes do not cut (an underworld ruin's obsidian / hellstone bricks, obsidian, hellstone) in
        // the pilot's corridor over the row: a hard reject (seed 308's ruin wall at 2007, rows 1044-1059: every row there
        // stalled at it). Straight when any candidate is clear; else the stepped runway over or under the ruin when its
        // corridor is clear; else the row starts past the ruin's far side (70% of its length left at least).
        var ranked = cands.Where(c => c.score > int.MinValue / 2).OrderByDescending(c => c.score).ToList();
        string option = "straight";
        if (System.Collections.Generic.CollectionExtensions.GetValueOrDefault(bricksOf, (bestX, bestRow)) > 0)
        {
            var clear = ranked.FirstOrDefault(c => System.Collections.Generic.CollectionExtensions.GetValueOrDefault(bricksOf, (c.sx, c.r)) == 0);
            if (clear.sx != 0 || clear.r != 0) { bestX = clear.sx; bestRow = clear.r; bestFit = clear.fit; option = "straight (next clear row)"; }
            else
            {
                option = null;
                foreach (var c in ranked.Take(40))
                {
                    int cx0 = Math.Min(c.sx - dir * behind, c.sx + dir * length), cx1 = Math.Max(c.sx - dir * behind, c.sx + dir * length);
                    int[] h = Profile(cx0, cx1, c.sx, dir, c.r, out _, out _);
                    bool blocked = false;
                    for (int x = cx0; x <= cx1 && !blocked; x++)
                        for (int y = c.r + h[x - cx0] - 3; y < c.r + h[x - cx0] && !blocked; y++)
                            blocked = Uncut(x, y);
                    if (blocked) continue;
                    (bestX, bestRow, bestFit, option) = (c.sx, c.r, c.fit, "stepped over/under the ruin");
                    break;
                }
                if (option == null)
                    foreach (var c in ranked.Take(40))
                    {
                        int cx0 = Math.Min(c.sx - dir * behind, c.sx + dir * length), cx1 = Math.Max(c.sx - dir * behind, c.sx + dir * length);
                        int far = -1;
                        for (int x = cx0; x <= cx1; x++)
                            for (int y = c.r - 3; y < c.r; y++)
                                if (Uncut(x, y)) { far = dir > 0 ? Math.Max(far, x) : (far < 0 ? x : Math.Min(far, x)); break; }
                        int nsx = far + dir * 3;
                        if (far < 0 || Math.Abs((dir > 0 ? cx1 : cx0) - nsx) < length * 7 / 10) continue;
                        (bestX, bestRow, bestFit, option) = (nsx, c.r, c.fit, $"started past the ruin's far side ({far})");
                        break;
                    }
                option ??= "none clear: the best row with its bricks";
            }
        }
        LastOption = option;
        Console.WriteLine($"[BossPilot] row site option: {option} (row {bestRow} from {bestX})");
        return Site(bestX, bestRow, bestFit, dir, length, behind);
    }

    /// <summary>The last SearchFloor's choice: straight, stepped over/under a ruin, started past it.</summary>
    public static string LastOption;

    /// <summary>A ruin's blocks the route's pickaxes do not cut (f7: with natural Hellstone in too, every candidate on every
    /// seed was rejected, "none clear").</summary>
    private static bool Uncut(int x, int y) => Main.tile[x, y].HasTile && Main.tile[x, y].TileType is TileID.Obsidian or TileID.ObsidianBrick or TileID.HellstoneBrick;

        private static RowSite Site(int bestX, int bestRow, int bestFit, int dir, int length, int behind)
    {
        int bx0 = Math.Min(bestX - dir * behind, bestX + dir * length), bx1 = Math.Max(bestX - dir * behind, bestX + dir * length);
        var dig = new System.Collections.Generic.List<Point>();
        for (int x = bx0; x <= bx1; x++)
            for (int y = bestRow - 8; y < bestRow; y++)
                if (Main.tile[x, y].HasTile && Main.tileSolid[Main.tile[x, y].TileType]) dig.Add(new Point(x, y));
        return new RowSite(bestRow, bx0, bx1, bestX, dir, bestFit, dig);
    }

    private static int siteWorld = -1;
    private static (int, int) siteFor;
    private static (int x0, int x1) span;
    private static Point site;

    /// <summary>
    /// Blocks a run spends on the row at r over x0..x1: the cells not solid already, plus (when none is) the shortest
    /// dirt pillar from the floor up to it. The mouth fit still dominates: a row through open cavern costs ~200 here.
    /// </summary>
    private static int BuildCost(int x0, int x1, int r, bool pillarFree = false)
    {
        int dirt = 0, ground = 0, pillar = 60, hell = 0;
        for (int x = x0; x <= x1; x += 4)
        {
            Tile t = Main.tile[x, r];
            // Hellstone on the row or in the body's rows over it burns the pilot standing there (Burning, no hit:
            // wofr5_s47 lost 15 hp/s at the row's start) and lets lava out when mined.
            for (int hy = r - 3; hy <= r; hy++)
                if (Main.tile[x, hy].HasTile && Main.tile[x, hy].TileType == TileID.Hellstone) hell++;
            if (t.HasTile && Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType]) ground++;
            else dirt += 4;
            int y = r + 1;
            while (y < r + 60 && !(Main.tile[x, y].HasTile && Main.tileSolid[Main.tile[x, y].TileType]) && Main.tile[x, y].LiquidAmount == 0) y++;
            // A floor on the lava shore (lava within 3 columns at its height) is where the pilot burns while it pillars.
            bool shore = false;
            for (int k = -3; k <= 3 && !shore; k++)
                shore = Main.tile[x + k, y - 1].LiquidAmount > 0 && Main.tile[x + k, y - 1].LiquidType == LiquidID.Lava;
            if (Main.tile[x, y].LiquidAmount == 0) pillar = Math.Min(pillar, y - r + (shore ? 40 : 0));
        }
        return dirt + (ground == 0 && !pillarFree ? pillar : 0) + 30 * hell;
    }

    /// <summary>Columns whose predicted mouth center lies 4-9 rows over the row (fit), minus digging for the 8-row headroom.</summary>
    /// <summary>Rows the stepped runway may leave the start's row by, either way.</summary>
    public const int StepBand = 3;

    /// <summary>
    /// The stepped runway over x0..x1 from `start` (on row r, offset 0): for each column the row of its cell, as an
    /// offset from r, chosen to follow the ground near the row's height so that only the gaps are laid. The kernel's
    /// rules (Collision.StepUp): a walking player climbs a step of up to 16.1 px (one tile) at full speed, with three
    /// rows clear over the higher cell; a step down is a short fall, kept to 2 rows. A cell in lava cannot be laid
    /// (Player.PlaceThing_Tiles_CheckLavaBlocking) and lava in the body's rows burns, so neither is allowed. Each column
    /// keeps the wall's mouth 4-9 rows over the feet where any height can (AI_027's fixed point, Mouth, sampled every 4
    /// columns with the flat row counted solid). Cost: a cell laid 1, a solid block mined from the 3 rows over it 0.25
    /// (Hellstone not: it leaves lava), a change of height 0.05 (flat wins ties). No holes: a stick on a hole falls
    /// through it (StickSim follows the world's tiles), and sticks land along all of the run behind the pilot; a
    /// one-row dip with ground under it is a step down and up. `lay`: cells to lay; `flatLay`: the flat row's.
    /// </summary>
    public static int[] Profile(int x0, int x1, int start, int dir, int r, out int lay, out int flatLay)
    {
        int n = x1 - x0 + 1, states = 2 * StepBand + 1;
        var heights = new int[n];
        var mouth = new int[n];
        for (int i = 0; i < n; i += 4) { int m = Mouth(x0 + i, r); for (int k = i; k < Math.Min(n, i + 4); k++) mouth[k] = m; }
        bool Solid(int x, int y) => Main.tile[x, y].HasTile && Main.tileSolid[Main.tile[x, y].TileType] && !Main.tileSolidTop[Main.tile[x, y].TileType]
            && Main.tile[x, y].TileType != TileID.HellstoneBrick;
        bool Lava(int x, int y) => Main.tile[x, y].LiquidAmount > 0 && Main.tile[x, y].LiquidType == LiquidID.Lava;
        float Cost(int i, int off)
        {
            int x = x0 + i, y = r + off;
            if (Lava(x, y)) return 1e6f;
            float c = Solid(x, y) ? 0f : 1f;
            for (int k = 1; k <= 3; k++)
            {
                Tile t = Main.tile[x, y - k];
                if (Lava(x, y - k) || t.HasTile && t.TileType == TileID.Hellstone) return 1e6f;
                if (Solid(x, y - k)) c += 0.25f;
            }
            if (mouth[i] > y - 4 || mouth[i] < y - 9) c += 0.6f;
            return c;
        }
        int si = start - x0;
        lay = flatLay = 0;
        for (int i = 0; i < n; i++) if (!Solid(x0 + i, r)) flatLay++;
        // Outward from the start each way: off[k+1] - off[k] in -1..+2 (up one, down two).
        foreach (int d in new[] { dir, -dir })
        {
            var cols = new System.Collections.Generic.List<int>();
            for (int i = si + d; i >= 0 && i < n; i += d) cols.Add(i);
            if (cols.Count == 0) continue;
            var cost = new float[cols.Count, states];
            var from = new int[cols.Count, states];
            for (int k = 0; k < cols.Count; k++)
                for (int q = 0; q < states; q++)
                {
                    int off = q - StepBand;
                    float best = float.MaxValue; int arg = -1;
                    for (int pq = 0; pq < states; pq++)
                    {
                        int prev = pq - StepBand;
                        if (k == 0 && prev != 0) continue;
                        if (off - prev < -1 || off - prev > 2) continue;
                        float pc = k == 0 ? 0f : cost[k - 1, pq];
                        float v = pc + (off != prev ? 0.05f : 0f);
                        if (v < best) { best = v; arg = pq; }
                    }
                    cost[k, q] = arg < 0 ? float.MaxValue : best + Cost(cols[k], off);
                    from[k, q] = arg;
                }
            int last = cols.Count - 1, bq = StepBand;
            for (int q = 0; q < states; q++) if (cost[last, q] < cost[last, bq]) bq = q;
            for (int k = last; k >= 0; k--)
            {
                heights[cols[k]] = bq - StepBand;
                bq = Math.Max(0, from[k, bq]);
            }
        }
        for (int i = 0; i < n; i++) if (!Solid(x0 + i, r + heights[i])) lay++;
        return heights;
    }

    private static int Score(int x0, int x1, int r, out int fit, out int dig)
    {
        fit = dig = 0;
        for (int x = x0; x <= x1; x += 4)
        {
            int m = Mouth(x, r);
            if (m <= r - 4 && m >= r - 9) fit++;
            for (int y = r - 8; y < r; y++)
            {
                Tile t = Main.tile[x, y];
                if ((t.HasTile && Main.tileSolid[t.TileType]) || t.LiquidAmount > 0) dig++;
            }
        }
        return fit * 8 - dig;
    }

    /// <summary>
    /// The row the wall's center settles on with its left edge at column x and a bridge row at r:
    /// AI_027's scan (15 solid-or-liquid cells across 7 columns from 7 rows off the center, +4 each
    /// way, span clamped to UnderworldLayer+10..+80 and at least 10 rows), iterated from the row
    /// 6 over the bridge to its fixed point.
    /// </summary>
    internal static int Mouth(int x, int r, int thick = 1, int roof = -1, int roofRows = 0)
    {
        int lo = Main.UnderworldLayer + 10, hi = lo + 70;
        int c = r - 6;
        for (int it = 0; it < 4; it++)
        {
            int bottom = Scan(x, r, c + 7, +1, lo, hi, thick, roof, roofRows) + 4;
            int top = Scan(x, r, c - 7, -1, lo, hi, thick, roof, roofRows) - 4;
            bottom = Math.Clamp(bottom, lo, hi);
            top = Math.Clamp(top, lo, hi);
            if (top > bottom - 10) top = bottom - 10;
            int next = (top + bottom) / 2;
            if (next == c) break;
            c = next;
        }
        return c;
    }

    private static int Scan(int x, int r, int from, int step, int lo, int hi, int thick = 1, int roof = -1, int roofRows = 0)
    {
        int cells = 0, y = from;
        while (cells < 15)
        {
            y += step;
            if (y <= 10 || y >= Main.maxTilesY - 10) break;
            if (step > 0 && y < lo || step < 0 && y > hi) continue;
            if (step < 0 && y < lo) return lo;
            for (int i = x; i <= x + 6; i++)
            {
                if (y >= r && y < r + thick || roof >= 0 && y >= roof && y < roof + roofRows) { cells++; continue; } // the bridge's (and a roof's) rows: solid once laid
                Tile t = Main.tile[i, y];
                if (t.HasTile && Main.tileSolid[t.TileType] || t.LiquidAmount > 0) cells++;
            }
        }
        return y;
    }

    /// <summary>
    /// The plan's bridge over the short span (8 rows of headroom dug, as runners blast the ash
    /// pillars), then every platform of it becomes a dirt block; natural solid cells on the row stay.
    /// </summary>
    public override void DecorateArena(Point site, ScenarioConfig s)
    {
        ticks = throws = dirt = 0;
        lastLife = -1;
        slot = Slot;
        gun = 0;
        SetKeepCap();
        Inner.AheadTiles = length;
        WallOfFlesh.RunSpan = span;
        Inner.DecorateArena(new Point(site.X, site.Y + 6), s);
        int r = site.Y;
        var (x0, x1) = span;
        for (int x = x0; x <= x1; x++)
        {
            Tile t = Main.tile[x, r];
            if (t.HasTile && t.TileType == TileID.Platforms)
            {
                t.ClearTile();
                WorldGen.PlaceTile(x, r, TileID.Dirt, mute: true, forced: true);
                dirt++;
            }
        }
        row = r;
        JoustLog.Line($"dynamite_wall dirt row {r} over {x0}..{x1}: {dirt} dirt blocks laid, {x1 - x0 + 1 - dirt} cells were ground");
        if (stepped) BuildStepped(site.X, r, x0, x1);
        if (ceiling > 0)
        {
            int placed = 0;
            for (int x = x0 - 8; x <= x1 + 8; x++)
                for (int y = r - ceiling - 1; y <= r - ceiling; y++)
                {
                    Tile t = Main.tile[x, y];
                    if (t.HasTile && Main.tileSolid[t.TileType]) continue;
                    t.LiquidAmount = 0;
                    WorldGen.PlaceTile(x, y, TileID.Dirt, mute: true, forced: true);
                    placed++;
                }
            JoustLog.Line($"dynamite_wall ceiling rows {r - ceiling - 1}..{r - ceiling} over {x0 - 8}..{x1 + 8}: {placed} blocks; predicted mouth row {Mouth(site.X, r)}");
        }
    }

    /// <summary>
    /// The stepped runway in place of the flat row (s1): each column's cell at its Profile row, the flat row's laid dirt
    /// taken out where the cell is higher or lower (under a lower cell its column is opened to the cell), three rows
    /// cleared over every cell; natural ground on the profile stays as it is.
    /// </summary>
    private void BuildStepped(int start, int r, int x0, int x1)
    {
        int dir = FleeDir(new Point(start, 0));
        int[] h = Profile(x0, x1, start, dir, r, out int lay, out int flatLay);
        int laid = 0, cleared = 0;
        for (int x = x0; x <= x1; x++)
        {
            int y = r + h[x - x0];
            if (y != r)
            {
                Tile t = Main.tile[x, r];
                // The flat row's cell goes where the step is lower (its column open down to the cell) or higher (open over it).
                if (t.HasTile && t.TileType == TileID.Dirt && (y > r || y < r)) { WorldGen.KillTile(x, r, noItem: true); cleared++; }
            }
            for (int k = 1; k <= 3; k++)
                if (Main.tile[x, y - k].HasTile && Main.tileSolid[Main.tile[x, y - k].TileType]) { WorldGen.KillTile(x, y - k, noItem: true); cleared++; }
            if (!(Main.tile[x, y].HasTile && Main.tileSolid[Main.tile[x, y].TileType]))
            {
                WorldGen.PlaceTile(x, y, TileID.Dirt, mute: true, forced: true);
                laid++;
            }
        }
        JoustLog.Line($"dynamite_wall stepped runway over {x0}..{x1}: profile {lay} cells to lay (flat {flatLay}), rows {r + h.Min()}..{r + h.Max()}, {h.Count(v => v != 0)} columns off row {r}; built {laid} cells, {cleared} cleared");
    }

    /// <summary>
    /// One fuse of wall travel plus the ~8 tiles a stick lands behind the pilot: ~40 tiles at 1.5 px/tick,
    /// ~70 at the late speeds. The pilot is where the mouth will be when a stick thrown now goes off: throws
    /// back land up to ~10 tiles behind it, forward ones ~10 ahead, so the sticks can alternate sides of the
    /// mouth. Never inside the Hungry's reach, though (300/500/700 px by life, x1.3 surge): at 32 tiles the
    /// pilot spent its time dodging them, the wall caught up and its own sticks went off beside it. From
    /// further out the sticks land at full range behind the pilot and the mouth is a few tiles short of them
    /// when they go off, still inside the box.
    /// </summary>
    private void SetKeepCap() => Inner.KeepCap = wof =>
    {
        float f = (float)wof.life / wof.lifeMax;
        float reach = f < 0.5f ? 700f : f < 0.75f ? 500f : 300f;
        return Math.Max(Math.Max(Math.Abs(wof.velocity.X) * Fuse, reach * 1.3f + 40f), keepMin * 16f);
    };

    private static int Sticks(Player p)
    {
        int n = 0;
        foreach (Item it in p.inventory) if (it.type == ItemID.Dynamite) n += it.stack;
        return n;
    }

    public override void SpawnBoss(Player p, ScenarioConfig s) { moved = false; Inner.SpawnBoss(p, s); }

    /// <summary>
    /// A wall the pilot summoned in a run (the campaign's wof_doll step, a doll thrown into lava past the
    /// row's back end): no arena, no pull-in. The site is the laid row; the wall comes from where NPC.SpawnWOF
    /// put it (75+ tiles from the pilot, away from the world center). The gun is what the fight began holding.
    /// </summary>
    /// <summary>
    /// The laid row a run's wall is fought on, front of the hell house only (set by the campaign's w_guide): the plan
    /// keeps to it (wo_s47_2: closing to throwing range it walked back into the house the lava was poured into).
    /// </summary>
    public static (int x0, int x1)? AdoptSpan;

    public override void Adopted(Player p, FightContext ctx)
    {
        ticks = throws = 0;
        lastLife = -1;
        moved = true;
        startX = float.NaN; usedMax = 0; wallSeen = usedLogged = false;
        row = ctx.Site.Y;
        gun = p.selectedItem;
        pending.Clear();
        SetKeepCap();
        Inner.AheadTiles = length;
        WallOfFlesh.RunSpan = AdoptSpan;
        Inner.Adopted(p, ctx);
        NPC wof = Main.wofNPCIndex >= 0 ? Main.npc[Main.wofNPCIndex] : null;
        JoustLog.Line($"dynamite_wall adopted in a run: row {row}, pilot {p.Center / 16f}, wall {(wof == null ? "-" : $"{wof.Center / 16f} ({Math.Abs(wof.Center.X - p.Center.X) / 16f:F0} tiles off, mouth row predicted {Mouth((int)(wof.position.X / 16f), row)})")}, dynamite {Sticks(p)}");
    }

    /// <summary>
    /// Moves the wall (once it has its index) 40 tiles behind the pilot: the WR burns the Guide
    /// Voodoo Doll in a lava pocket beside its start, not 400 tiles back. Its height is its own.
    /// </summary>
    private void PullIn(Player p, NPC wof)
    {
        moved = true;
        int dir = Math.Sign(p.Center.X - wof.Center.X);
        float dx = p.Center.X - 40 * 16f * dir - wof.Center.X;
        foreach (NPC n in Main.npc)
            if (n.active && n.type is NPCID.WallofFlesh or NPCID.WallofFleshEye or NPCID.TheHungry) n.position.X += dx;
        Main.wofDrawAreaTop = Main.wofDrawAreaBottom = -1;
        JoustLog.Line($"dynamite_wall wall pulled to {wof.Center / 16f}, pilot {p.Center / 16f}, bridge row {row}, predicted mouth row {Mouth((int)(wof.position.X / 16f), row)}");
    }

    public override NPC Focus(Player p) => Inner.Focus(p);

    public override void GrantLoadout(Player p, ScenarioConfig s)
    {
        Inner.GrantLoadout(p, s);
        if (sticks <= 0) return;
        p.inventory[Slot].SetDefaults(ItemID.Dynamite);
        p.inventory[Slot].stack = sticks;
    }

    /// <summary>The sticks thrown and when they go off: each expected hit takes ~490 (mouth + an eye) then.</summary>
    private readonly System.Collections.Generic.List<(int tick, bool hit, float x)> pending = new();

    /// <summary>
    /// The mouth's center x `t` ticks from now: |vx| = 1.5, +0.25 under 75% life, +0.4 under 50%,
    /// +0.5 under 25%, +0.6 under 10% (Classic, AI_027), with the pending sticks' hits taken off
    /// its life as they land.
    /// </summary>
    private float WallX(NPC wof, int t)
    {
        float x = wof.Center.X, life = wof.life;
        int dir = wof.velocity.X >= 0 ? 1 : -1;
        for (int i = 1; i <= t; i++)
        {
            foreach (var e in pending) if (e.hit && e.tick == ticks + i) life -= 490f;
            float f = life / wof.lifeMax, v = 1.5f;
            if (f < 0.75f) v += 0.25f;
            if (f < 0.5f) v += 0.4f;
            if (f < 0.25f) v += 0.5f;
            if (f < 0.1f) v += 0.6f;
            x += dir * v;
        }
        return x;
    }

    public override bool Control(Player p, NPC boss, FightContext ctx)
    {
        if (mpc != null && !Headless.KernelFork.Active) mpc.BeforeController([this, ctx, Inner, Inner.Moves]);
        if (Headless.KernelFork.Active && Headless.KernelFork.ProbeArmed)
        {
            Headless.KernelFork.ProbeArmed = false;
            Headless.KernelFork.Probe = Headless.KernelFork.PartHashes();
            Headless.KernelFork.ProbeStatics = Headless.KernelFork.StaticValues();
        }
        bool r = BaseControl(p, boss, ctx);
        NPC wall = Main.wofNPCIndex >= 0 ? Main.npc[Main.wofNPCIndex] : null;
        // Inside a rollout this is the controller the rollout replays: no plan of its own.
        if (mpc == null || Headless.KernelFork.Active || !wallSeen || wall == null || !wall.active || wall.type != NPCID.WallofFlesh) return r;
        // The kernel plan: rollouts run this same BaseControl and then the candidate's override, so the plan's ticks
        // here replay what the chosen rollout did.
        return mpc.Control(p, wall, AdoptSpan, gun, TrialRunner.Instance.Plan, ctx, Inner.Moves, [this, ctx, Inner, Inner.Moves]) || r;
    }

    private bool BaseControl(Player p, NPC boss, FightContext ctx)
    {
        ticks++;
        bool r = Inner.Control(p, boss, ctx);
        // Clear of the own sticks: in a stick's last 150 ticks, out of its box (125 px + the body + a margin) the way
        // away from it (wq_s47_2: the range keeping held the pilot on the row's start while the wall was far, the sticks
        // landed at its feet, and the third blast went off 5 tiles from it: dead at 23 s).
        foreach (var e in pending)
            if (e.tick - ticks < 150 && e.tick > ticks && Math.Abs(p.Center.X - e.x) < 160f)
            {
                bool right = p.Center.X >= e.x;
                p.controlRight = right;
                p.controlLeft = !right;
                break;
            }
        // A run's fight keeps to its span (AdoptSpan): no step past an end, whatever the plan's range keeping wants.
        if (moved && AdoptSpan is (int sx0, int sx1))
        {
            float cx = p.Center.X / 16f;
            if (cx < sx0 + 0.5f && p.controlLeft) { p.controlLeft = false; p.controlRight = true; }
            if (cx > sx1 + 0.5f && p.controlRight) { p.controlRight = false; p.controlLeft = true; }
            if (cx < sx0 && !p.controlRight) p.controlRight = true;
            if (cx > sx1 + 1 && !p.controlLeft) p.controlLeft = true;
        }
        NPC wof = Main.wofNPCIndex >= 0 ? Main.npc[Main.wofNPCIndex] : null;
        if (float.IsNaN(startX)) startX = p.Center.X;
        usedMax = Math.Max(usedMax, Math.Abs(p.Center.X - startX) / 16f);
        if (wof == null || !wof.active || wof.type != NPCID.WallofFlesh)
        {
            if (wallSeen && !usedLogged)
            {
                usedLogged = true;
                JoustLog.Line($"dynamite_wall runway used: {usedMax:F0} cells from the start at {startX / 16f:F0} in {ticks / 60f:F1} s, throws {throws}, spacing {spacing}");
                if (mpc != null)
                {
                    string m = $"wall_mpc: {mpc.Plans} plans, {mpc.Ms / Math.Max(1, mpc.Plans):F0} ms each, {mpc.Throws} throws, prediction mismatches {mpc.Mismatches} of {mpc.Checked} ticks";
                    JoustLog.Line(m);
                    Console.WriteLine("[BossPilot] " + m);
                }
                Console.WriteLine($"[BossPilot] dynamite_wall runway used: {usedMax:F0} cells in {ticks / 60f:F1} s, throws {throws}, spacing {spacing}, pilot {p.statLife}/{p.statLifeMax2}");
            }
            return r;
        }
        wallSeen = true;
        if (!moved) PullIn(p, wof);
        if (ticks % 60 == 0)
        {
            JoustLog.Line($"dynamite_wall t {ticks / 60}s life {wof.life} (-{(lastLife < 0 ? 0 : lastLife - wof.life)}/s) throws {throws} gap {(p.Center.X - wof.Center.X) * wof.direction / 16f:F0} tiles wall v {wof.velocity.X:F2} mouth row {wof.Center.Y / 16f:F1} (bridge {row}) pilot {p.statLife}/{p.statLifeMax2} at {p.Center / 16f}");
            lastLife = wof.life;
        }
        foreach (Projectile pr in Main.projectile)
            if (pr.active && pr.type == ProjectileID.Dynamite && pr.owner == p.whoAmI && pr.timeLeft == 3)
            {
                string parts = "";
                foreach (NPC n in Main.npc)
                    if (n.active && n.type is NPCID.WallofFlesh or NPCID.WallofFleshEye)
                        parts += $" {(n.type == NPCID.WallofFlesh ? "mouth" : "eye")}({(n.Center.X - pr.Center.X) / 16f:F0},{(n.Center.Y - pr.Center.Y) / 16f:F0}){(n.Hitbox.Intersects(new Rectangle((int)pr.Center.X - 125, (int)pr.Center.Y - 125, 250, 250)) ? "HIT" : "")}";
                JoustLog.Line($"dynamite_wall blast t {ticks} at row {pr.Center.Y / 16f:F1} pilot dx {(p.Center.X - pr.Center.X) / 16f:F0} dy {(p.Center.Y - pr.Center.Y) / 16f:F0}:{parts}");
            }
        // Planned throws: for each angle, where the stick goes off (StickSim) against where the mouth
        // will be then (WallX: its speed steps with its life, and the sticks already thrown take
        // ~490 each when they land). Throw the angle that lands nearest the mouth's center, if any
        // lands within reach of it; otherwise the plan's gun (slot 0) fires.
        pending.RemoveAll(e => e.tick <= ticks);
        float best = float.NaN, bestErr = float.MaxValue;
        Vector2 bestAt = Vector2.Zero;
        float mouthAt = WallX(wof, Fuse);
        // A blast breaks the dirt within 7 tiles, and every stick still lying there falls to the
        // ground under the row and misses: a new stick rests 8+ tiles from each stick still lit.
        // The box (125 px) plus the mouth's half-width (50) less a margin is how far off it may be.
        float reach = 125f + wof.width / 2f - 10f;
        if (p.inventory[slot].type != ItemID.Dynamite || p.inventory[slot].stack <= 0)
            for (int i = 0; i < 50; i++)
                if (p.inventory[i].type == ItemID.Dynamite && p.inventory[i].stack > 0) { slot = i; break; }
        // The parts a blast may reach: the mouth, and the eyes (WallofFleshEye, realLife = the wall: their damage is its).
        // On a short row under a high cavern the mouth rides 20+ rows over the row and only the lower eye is in a stick's
        // box (f16_s55_6: mouth row 1044, row 1065, 40 sticks held and 0 thrown in 5 fights, dead at the wall in 15 s).
        var partYs = new System.Collections.Generic.List<(float y, float half)> { (wof.Center.Y, wof.height / 2f) };
        foreach (NPC n in Main.npc)
            if (n.active && n.type == NPCID.WallofFleshEye) partYs.Add((n.Center.Y, n.height / 2f));
        if (p.inventory[slot].type == ItemID.Dynamite && p.inventory[slot].stack > 0)
            for (int k = 0; k < 36; k++)
            {
                float a = k * MathHelper.TwoPi / 36f;
                var res = StickSim.Throw(p.Center + p.velocity, a);
                float err = Math.Abs(res.At.X - mouthAt);
                if (err > reach) continue;
                // The 250 px box must also reach the mouth's 100 px hitbox in height.
                bool tall = false;
                foreach (var (py, half) in partYs) if (Math.Abs(res.At.Y - py) <= 125f + half - 8f) { tall = true; break; }
                if (!tall) continue;
                bool crater = false;
                foreach (var e in pending) if (Math.Abs(e.x - res.At.X) < spacing * 16f) crater = true;
                if (crater) continue;
                if (err < bestErr) { bestErr = err; best = a; bestAt = res.At; }
            }
        bool planned = !float.IsNaN(best);
        if (p.itemAnimation == 0) p.selectedItem = planned ? slot : gun;
        if (p.selectedItem != slot) return r;
        if (planned)
        {
            Vector2 aim = StickSim.AimPoint(p.Center, best);
            FightContext.Aim(aim);
        }
        bool press = planned && p.itemAnimation == 0 && (ticks & 1) == 0;
        p.controlUseItem = press;
        if (press)
        {
            throws++;
            // Counted as a hit in WallX only when it lands close: a miss counted as 490 off its life
            // made the model run ahead of the wall by 5-7 tiles and the next sticks miss too.
            pending.Add((ticks + Fuse, bestErr < 6 * 16f, bestAt.X));
            if (throws % 5 == 1)
                JoustLog.Line($"dynamite_wall throw {throws} angle {MathHelper.ToDegrees(best):F0} lands {bestAt / 16f} mouth then {mouthAt / 16f:F1} (err {bestErr / 16f:F1} tiles)");
        }
        return true;
    }
}
