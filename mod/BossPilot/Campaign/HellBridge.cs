using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.UI;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>Where the hellbridge runs (kept across attempts and checkpoints).</summary>
public sealed class RowPlan
{
    public int Row { get; set; }
    /// <summary>Span; building starts at Start (the end nearest the pilot) and runs to the other end.</summary>
    public int X0 { get; set; }
    public int X1 { get; set; }
    public int Start { get; set; }
    /// <summary>The far end over lava: where the Guide Voodoo Doll is thrown in.</summary>
    public int ThrowX { get; set; }
    /// <summary>
    /// Row the shaft ends on: the runway row, or the bottom of the ceiling above it (a rope hung through
    /// it then links it down to the row). 0: the runway row.
    /// </summary>
    public int PierRow { get; set; }
    /// <summary>Ground row at the shaft's top (read before it was dug). 0: not recorded.</summary>
    public int Top { get; set; }
    /// <summary>The hellevator's planned column (left of its two; WofSiteTask). 0: not planned.</summary>
    public int Shaft { get; set; }

    /// <summary>
    /// The stepped runway (DynamiteWall.Profile): the cell's row offset from Row at each column X0..X1 (negative: up),
    /// following ground near the row's height so fewer cells are laid. Null: flat.
    /// </summary>
    public int[] Heights { get; set; }
    /// <summary>Columns X0..X1 to thicken (two rows under the row): where the Wall's predicted mouth over a one-row bridge
    /// sits 8+ rows off the stick landings (DynamiteWall.Mouth). Null: every column (flag thick_bridge).</summary>
    public bool[] Thick { get; set; }

    /// <summary>The runway's row at column x.</summary>
    public int RowAt(int x) => Heights != null && x >= X0 && x - X0 < Heights.Length ? Row + Heights[x - X0] : Row;

}

/// <summary>
/// The Wall of Flesh runway: one row of wooden platforms `length` tiles long across the underworld,
/// on the row whose three rows above are the most open (ruined houses and ash mined out of the way,
/// no hellstone: mining it below the underworld line lets lava out, WorldGen.KillTile), with lava under
/// the end away from the world's center. The wall spawns 75 tiles beyond the pilot on the side away from
/// the center and moves toward it (NPC.SpawnWOF), so the doll goes into the lava at that end and the
/// pilot runs the bridge's length toward the center. Built like the sky bridge: the navigator gets the
/// pilot onto the row at its near end (pillaring if it has to), then platforms are laid walking along it.
/// <para>
/// The dynamite Wall of Flesh's row (`dirt`, the campaign's wof_row step; DynamiteWall.Search sites it): blocks of
/// Dirt from the bag (a stick lying on a platform falls through), 8 rows of headroom, and a pilot already in the
/// underworld (`inHell`: the hellevator brought it, so no shaft), which gets onto the row from wherever it stands.
/// </para>
/// </summary>
internal sealed class HellBridgeTask(int length, RowPlan known, int pastCenter = 0, int headroom = 6, bool dirt = false, bool inHell = false) : Step
{
    public RowPlan Plan { get; private set; } = known;

    /// <summary>Rows kept clear over the row: the body (3) and room to jump while dodging.</summary>
    private readonly int Headroom = headroom;
    /// <summary>The rows cleared over the row: the body's 3 on a fast lay (fl3_f16_s55_6: 8 rows mined per column of a
    /// tunnel, ~3 s each, the 1500 s spent 50 columns in), else the headroom.</summary>
    private int Clear => FastLay && dirt && inHell ? 3 : Headroom;
    public Point Site => new(Plan.ThrowX, Plan.Row);

    private enum Phase { Find, Go, Link, Extend, Thicken, Done }
    private Phase phase;
    private int phaseTicks, nextX, placeTicks, placed, mined;
    private string note, siting;

    /// <summary>Pass 0 lays the row from the pier to the doll's end, pass 1 from the pier to the other end.</summary>
    private int pass;
    private int FarDir => Plan.ThrowX < Plan.Start ? -1 : 1;
    /// <summary>The hell house on the row's start (HellHouseTask.RowSide): the long side is laid first, out of its front door.</summary>
    // Only with the house's floor on the row: a short row below the box (flag short_row, 7-12 rows under its floor in f13)
    // is got onto the general way (out of the house, the stair, the dig down, the pillar), which the row house's path
    // never tried ("cannot get onto the row" / "walking the row stopped" on 13 of 14 f13 runs at the row).
    private bool RowHouse => dirt && inHell && HellHouseTask.RowSide != 0 && HellHouseTask.House is Point rh && rh.Y == Plan.Row;
    private int First => RowHouse ? HellHouseTask.RowSide : FarDir;
    private int Dir => pass == 0 ? First : -First;

    /// <summary>A column of the hell house on the row (its floor is the row there; its walls and furniture stay).</summary>
    private bool HouseCol(int x) => RowHouse && HellHouseTask.House is Point h && x >= h.X && x <= h.X + 9;
    private int End => Dir < 0 ? Plan.X0 : Plan.X1;

    public override void Start(Player p)
    {
        if (Plan == null) return;
        note = $"continuing the row at {Plan.Row}";
        // A longer run past the center than the row was laid for: the near end moves out.
        if (pastCenter > 0)
        {
            if (Plan.ThrowX > Plan.Start) Plan.X0 = Math.Min(Plan.X0, Math.Max(80, Main.maxTilesX / 2 - pastCenter));
            else Plan.X1 = Math.Max(Plan.X1, Math.Min(Main.maxTilesX - 80, Main.maxTilesX / 2 + pastCenter));
        }
    }

    private static bool Hard(int x, int y)
    {
        Tile t = Main.tile[x, y];
        return t.HasTile && Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType];
    }

    private readonly System.Text.StringBuilder rowsSeen = new();

    private RowPlan Find(Player p)
    {
        int ux = Math.Clamp((int)(p.Center.X / 16), 200, Main.maxTilesX - 200);
        RowPlan best = null;
        float bestScore = float.MaxValue;
        int piers = 0;
        string pierWhy = null;
        // The run goes toward the world's center (the wall moves that way): the doll's end lies `length`
        // tiles from the pilot on the side away from the run, the near end on the pilot's side or `pastCenter`
        // tiles past the center. Both ways are tried (the pilot's own side of the center first): what counts
        // is the row's obstacles and the shaft's way down.
        int pref = ux < Main.maxTilesX / 2 ? 1 : -1;
        foreach (int dirToCenter in new[] { pref, -pref })
        {
        int far = Math.Clamp(ux - dirToCenter * length, 80, Main.maxTilesX - 80);
        int near = pastCenter > 0 ? Math.Clamp(Main.maxTilesX / 2 + dirToCenter * pastCenter, 80, Main.maxTilesX - 80) : ux;
        if (dirToCenter * (near - far) < length / 2) continue; // the pilot stands too far out for this way
        int x0 = Math.Min(near, far) - 20, x1 = Math.Max(near, far) + 20;
        rowsSeen.Append($" [run {(dirToCenter > 0 ? "east" : "west")}]");
        for (int r = Main.UnderworldLayer + 25; r <= Main.UnderworldLayer + 60; r++)
        {
            int body = 0, hell = 0, lava = 0;
            for (int x = x0; x <= x1; x++)
            for (int y = r - Headroom; y <= r; y++)
            {
                Tile t = Main.tile[x, y];
                if (t.HasTile && t.TileType == TileID.Hellstone) hell++;
                else if (y < r && Hard(x, y)) body++;
                if (t.LiquidAmount > 0 && t.LiquidType == LiquidID.Lava) lava++;
            }
            // Lava under the far end within 40 rows, for the doll.
            int throwX = -1;
            for (int k = 0; k < 40 && throwX < 0; k++)
            {
                int x = far + dirToCenter * k;
                for (int y = r + 1; y < r + 40; y++)
                {
                    if (Hard(x, y)) break;
                    Tile t = Main.tile[x, y];
                    if (t.LiquidAmount > 100 && t.LiquidType == LiquidID.Lava)
                    {
                        throwX = x;
                        break;
                    }
                }
            }
            // A pier near the pilot's end: natural ground at the row to arrive on from above, with the way
            // down to it free of hellstone (lava) and liquid in the underworld.
            // Of those, the one whose shaft crosses the least open air (falls, a longer way down after every
            // death), the fewest cells of an evil biome (eaters, devourers), of spider nests (cobwebs to be
            // held in by wall creepers), of marble (hoplites), of water (floods the shaft) and of desert
            // (antlion chargers, rolling cactus).
            int pier = -1, pierAir = 0, pierRow = r;
            float pierScore = float.MaxValue;
            for (int x = Math.Max(Math.Max(x0, ux - 600), Math.Min(ux, far) - 20); x <= Math.Min(Math.Min(x1, ux + 600), Math.Max(ux, far) + 20); x++)
            {
                // The shaft is columns x, x+1: ground at the row under both, and from the surface down no
                // lava within two columns (it would pour in) and no hellstone in the underworld.
                // The shaft ends on ground at the row or up to 12 rows under it (a short pillar back up), or
                // on the bottom of the ceiling up to 40 rows above it (a rope down to the row, open air under
                // it all the way).
                int floor = -1;
                for (int y = r; y <= r + MaxPillar && floor < 0; y++)
                    if (Hard(x, y) && Hard(x + 1, y)) floor = y;
                if (floor < 0)
                    for (int y = r - 1; y >= r - 40 && floor < 0; y--)
                        if (Hard(x, y) && Hard(x + 1, y) && !Hard(x, y + 1) && !Hard(x + 1, y + 1)) floor = y;
                if (floor < r)
                    for (int y = floor + 1; y < r && floor >= 0; y++)
                        if (Main.tile[x, y].HasTile || Main.tile[x, y].LiquidAmount > 0) floor = -1;
                if (floor < 0) continue;
                Column c = Shaft(x);
                // cr3_wof: a shaft beside the dungeon stalled on its bricks at row 325.
                if (c.Lava <= floor || c.Hell <= floor || c.Dungeon > 0) continue;
                int air = c.Air[floor - c.Top];
                float sc = air + 0.5f * c.Evil + 0.3f * c.Webs + 0.3f * c.Marble + 2f * c.Wet + 0.2f * c.Sand + 10f * c.Chests + 3f * Meteorite(x, c.Top)
                    + Math.Abs(x - ux) * 0.05f + (floor < r ? r - floor : (floor - r) * 2f);
                if (sc < pierScore)
                {
                    pierScore = sc;
                    pier = x;
                    pierAir = air;
                    pierRow = floor;
                    pierWhy = $"{air} rows of air, {c.Evil} evil, {c.Webs} cobweb, {c.Marble} marble, {c.Wet} water, {c.Sand} desert cells";
                }
            }
            rowsSeen.Append($" {r}:{body}{(throwX < 0 ? "-nolava" : "")}{(pier < 0 ? "-nopier" : $"@{pier}/{pierScore:0}")}");
            if (throwX < 0 || pier < 0) continue;
            piers++;
            float score = body + 50f * hell + 20f * lava + pierScore + Math.Abs(pier - ux) * 0.2f;
            if (score < bestScore)
            {
                bestScore = score;
                // The row stops two columns short of the lava column, so a doll thrown off its end falls in.
                int farEnd = throwX + dirToCenter * 2;
                best = new RowPlan { Row = r, X0 = Math.Min(farEnd, near), X1 = Math.Max(farEnd, near), Start = pier, ThrowX = throwX, PierRow = pierRow < r ? pierRow : 0, Top = Landmarks.GroundY(pier) };
                siting = $"row {r}: {body} blocks in the way, {hell} hellstone, {lava} lava cells; pier {pier} at row {pierRow} (on the way down {pierWhy}), doll at {throwX}";
            }
        }
        }
        if (best == null) siting = $"{piers} rows with a pier and lava at the far end";
        siting += "; rows" + rowsSeen;
        return best;
    }

    /// <summary>
    /// Meteorite within 40 columns of the shaft's top (Meteor Heads come at a pilot near it, every trip down).
    /// Counted once per 4x4 block, so a crater weighs in by its size.
    /// </summary>
    private static int Meteorite(int x, int top)
    {
        int n = 0;
        for (int mx = x - 40; mx <= x + 40; mx += 4)
        for (int my = top - 20; my <= top + 40; my += 4)
            if (WorldGen.InWorld(mx, my) && Main.tile[mx, my].HasTile && Main.tile[mx, my].TileType == TileID.Meteorite) n++;
        return n;
    }

    /// <summary>
    /// A shaft column's profile from the ground around it down (a chasm's open air counts as air): first
    /// lava/hellstone rows within two columns, air rows so far; evil-biome, cobweb, marble, water and desert
    /// cells within two columns down to the underworld; dungeon bricks in the shaft's own two columns.
    /// </summary>
    private sealed class Column
    {
        public int Top, Lava = int.MaxValue, Hell = int.MaxValue, Evil, Webs, Marble, Wet, Sand, Chests, Dungeon;
        public int[] Air;
    }

    private readonly System.Collections.Generic.Dictionary<int, Column> columns = [];

    private Column Shaft(int x)
    {
        if (columns.TryGetValue(x, out Column c)) return c;
        int ground = int.MaxValue;
        for (int gx = x - 3; gx <= x + 4; gx++) ground = Math.Min(ground, Landmarks.GroundY(gx));
        c = new Column { Top = ground - 2 };
        int bottom = Main.UnderworldLayer + 70;
        c.Air = new int[Math.Max(1, bottom - c.Top + 1)];
        int air = 0;
        for (int y = c.Top; y <= bottom; y++)
        {
            for (int cx = x - 2; cx <= x + 3; cx++)
            {
                Tile t = Main.tile[cx, y];
                if (t.LiquidAmount > 0)
                {
                    if (t.LiquidType == LiquidID.Lava) c.Lava = Math.Min(c.Lava, y);
                    else if (y < Main.UnderworldLayer) c.Wet++;
                }
                if (t.HasTile && t.TileType == TileID.Hellstone && y > Main.UnderworldLayer) c.Hell = Math.Min(c.Hell, y);
                if (y >= Main.UnderworldLayer) continue;
                if (t.HasTile && t.TileType is TileID.Ebonstone or TileID.Crimstone or TileID.CorruptGrass or TileID.CrimsonGrass or TileID.Ebonsand or TileID.Crimsand
                    || t.WallType is WallID.EbonstoneUnsafe or WallID.CrimstoneUnsafe or WallID.CorruptGrassUnsafe or WallID.CrimsonGrassUnsafe) c.Evil++;
                if (t.HasTile && t.TileType == TileID.Cobweb || t.WallType == WallID.SpiderUnsafe) c.Webs++;
                // Dungeon brick below the surface needs 100 pick power out here (Player.GetPickaxeDamage).
                if (cx >= x && cx <= x + 1 && t.HasTile && Main.tileDungeon[t.TileType]) c.Dungeon++;
                if (t.HasTile && t.TileType == TileID.Marble || t.WallType == WallID.MarbleUnsafe) c.Marble++;
                if (t.HasTile && t.TileType is TileID.Sand or TileID.HardenedSand or TileID.Sandstone || t.WallType is WallID.Sandstone or WallID.HardenedSand) c.Sand++;
            }
            if (!Hard(x, y) && !Hard(x + 1, y) && y > c.Top + 4) air++;
            for (int cx = x; cx <= x + 1; cx++)
                if (Main.tile[cx, y].HasTile && Main.tile[cx, y].TileType is TileID.Containers or TileID.Containers2) c.Chests++;
            c.Air[y - c.Top] = air;
        }
        return columns[x] = c;
    }

    private static bool IsRow(int x, int y) => Main.tile[x, y].HasTile && (TileID.Sets.Platforms[Main.tile[x, y].TileType] || Hard(x, y))
        && Main.tile[x, y].TileType != TileID.HellstoneBrick;

    /// <summary>
    /// Hellstone Brick (the underworld's ruined houses): Burning on touch, ~30 life a second with no hurt event, yet any
    /// pickaxe cuts it (rd1: rb1_r34's row ran over a brick floor at 1955,1048, 858 life drained there in 4 runs; rd1_r47's
    /// shaft went down beside the house's bricks). Such a cell is not part of the row: it is mined and a block goes in.
    /// </summary>
    private static bool HotBrick(int x, int y) => Main.tile[x, y].HasTile && Main.tile[x, y].TileType == TileID.HellstoneBrick;

    private bool? bedHeld;

    public override void Control(Player p)
    {
        Tick++;
        ShutHouseDoors(p);
        // The hell house's bed as a spawn point (a death or recall lands at the world spawn when it fails): logged when it
        // changes, with the house's map.
        if (inHell && Tick % 60 == 1 && CampaignRunner.StoredSpawn(p) is Point bed)
        {
            bool ok = Player.CheckSpawn(bed.X, bed.Y);
            if (ok != bedHeld)
            {
                bedHeld = ok;
                Nav.Log?.Invoke($"bed {bed} {(ok ? "holds" : "FAILS")} as the spawn; phase {phase}, pilot {Navigator.NodeOf(p)}\n{Navigator.Dump(bed.X, bed.Y, 10, 6)}");
            }
        }
        if (rowWalk)
        {
            if (!RowEnter(p, out bool failed) && !failed) return;
            rowWalk = false;
            Nav.Log?.Invoke($"walked back by the front door: {(failed ? "failed" : "inside")}");
            if (failed) { retreating = false; GoToRow(); }
            retreatTicks = 0;
            return;
        }
        if (walkBack != null)
        {
            walkBack.Control(p);
            if (walkBack.Result == null && retreatTicks < 3600) return;
            Nav.Log?.Invoke($"walked back: {walkBack.Result ?? "timeout"}, inside {HellHouseTask.Inside(p)}");
            if (!HellHouseTask.Inside(p))
            {
                retreating = false;
                GoToRow();
            }
            retreatTicks = 0;
            walkBack = null;
            return;
        }
        if (Resting)
        {
            Brake(p);
            return;
        }
        phaseTicks++;
        switch (phase)
        {
            case Phase.Find:
                if (Plan == null)
                {
                    Plan = Find(p);
                    Nav.Log?.Invoke("hellbridge siting: " + siting);
                }
                if (Plan == null)
                {
                    Result = "fail: no runway row with lava at its far end";
                    return;
                }
                nextX = Origin + Dir;
                GoToRow();
                break;
            case Phase.Go:
            {
                // On the row, or arrived and standing at its height (at an end the doll's gap took away).
                // The row house's floor is on the row: its front door opened first (wb4: on the row inside, the door shut,
                // "no path" to the first stand point outside).
                if (RowHouse && !left0 && LeaveRowHouse(p)) break;
                // In the row house on its floor, which is the row's level: the row is laid from the doorway on (its first
                // cells outside are open air by design, so there is no node out there to arrive on: rw0_3_s308_2, "cannot
                // get onto the row: no path" on 5 of 5 tries).
                // The row is stepped (RowAt): its height at the pilot's column, not the flat Row (rgd_f6_s308_6: arrived and
                // grounded at 1058 inside the goal box 1055..1058, the row at 1056, for the whole step on every try).
                // Every column under the body (rg6_f6_s308_6: on the last laid cell, 1839 at 1058, the center over 1840
                // where the profile steps to 1059).
                int goFeet = (int)Math.Round((p.position.Y + p.height) / 16f);
                bool atRowHeight = false;
                for (int bx = (int)(p.position.X / 16f); bx <= (int)((p.position.X + p.width - 1) / 16f); bx++)
                    atRowHeight |= bx >= Plan.X0 && bx <= Plan.X1 && Plan.RowAt(bx) == goFeet;
                bool houseFloor = RowHouse && HellHouseTask.Inside(p) && Navigator.Grounded(p) && goFeet == Plan.Row;
                if (OnRow(p) || houseFloor || Nav.Arrived && Navigator.Grounded(p) && (atRowHeight || goFeet == Plan.Row))
                {
                    // From where the row starts now (the dirt row's pillar or shaft may have moved it: wofr11_s47 kept
                    // the old start's next cell, 100 tiles off over open air).
                    if (dirt && inHell && pass == 0) nextX = FirstGap();
                    phase = Phase.Extend;
                    phaseTicks = 0;
                    break;
                }
                // On a ceiling pier: down the rope to the row (hung on the first trip).
                int feetRow = (int)Math.Round((p.position.Y + p.height) / 16f);
                if (Plan.PierRow > 0 && feetRow >= Plan.PierRow && feetRow <= Plan.Row && Math.Abs(p.Center.X / 16f - (Plan.Start + 1)) < 2.5f
                    && (Navigator.Grounded(p) || p.pulley || feetRow > Plan.PierRow))
                {
                    phase = Phase.Link;
                    phaseTicks = 0;
                    break;
                }
                if (!inHell && Shaft(p)) break;
                if (RowHouse)
                {
                    if (LeaveRowHouse(p)) break;
                    // Arrived outside on ground one row under the row (w_guide_home leaves the pilot off along the row:
                    // rg2-4_f6_s308_6 stood at 1840 on 1057 under the row at 1056, "arrived" for the whole 30 min on every
                    // try): the row starts at its column, one row up (the navigator pillars the block under the feet).
                    int gf = (int)Math.Round((p.position.Y + p.height) / 16f), gx = (int)(p.Center.X / 16f);
                    if (phaseTicks % 600 == 1) Nav.Log?.Invoke($"row house go: pilot {p.Center.X / 16f:F1},{gf} row {Plan.Row} start {Plan.Start} span {Plan.X0}..{Plan.X1} inside {HellHouseTask.Inside(p)} arrived {Nav.Arrived} grounded {Navigator.Grounded(p)} onRow {OnRow(p)} goal {Nav.Goal} failure {Nav.Failure}");
                    if (Nav.Arrived && Navigator.Grounded(p) && gf == Plan.RowAt(Math.Clamp(gx, Plan.X0, Plan.X1)) + 1 && !HellHouseTask.Inside(p) && gx > Plan.X0 + 2 && gx < Plan.X1 - 2
                        && !(Nav.Goal is BoxGoal ug && ug.Y0 == Plan.RowAt(gx) - 1 && ug.X0 == gx - 1))
                    {
                        Plan.Start = gx;
                        int ur = Plan.RowAt(gx);
                        Nav.SetGoal(new BoxGoal(gx - 1, ur - 1, gx + 1, ur - 1));
                        Nav.Log?.Invoke($"one row under the row at {gx}: the start moves here, up one");
                    }
                    Nav.Control(p);
                    if (Nav.Failure != null && Tick - lastGoFail > 120) { lastGoFail = Tick; if (++goFails > 6) Result = "fail: cannot get onto the row: " + Nav.Failure; else GoToRow(); }
                    break;
                }
                // No way made onto the row: the ledger's largest hl_row stall (f26/f27: 8 attempts at 1500 s each, "go:arrived" on a
                // stale goal 500 rows up, "dig:idle" on a platform, "pillar:air" at one column). A stale arrival plans again; two
                // minutes with the distance to the row's start not falling ends the attempt.
                float goLeft = Math.Abs(p.Center.X / 16f - Plan.Start) + Math.Abs(goFeet - Plan.Row);
                if (Tick - goSeen > 5) (goBest, goBestTick, goArrived) = (float.MaxValue, Tick, Tick);
                goSeen = Tick;
                if (goLeft < goBest - 2f) (goBest, goBestTick) = (goLeft, Tick);
                if (Nav.Arrived && Navigator.Grounded(p) && Tick - goArrived > 120)
                {
                    goArrived = Tick;
                    digDone = true;
                    GoToRow();
                    break;
                }
                // Recovery before giving up (f28: 7 runs ended here, 6 on a pillar that would not rise): another column, then the
                // navigator's own way with no pillar or shaft of ours, then the attempt ends. 60 s each.
                if (Tick - goBestTick > 3600)
                {
                    goBest = float.MaxValue;
                    goBestTick = Tick;
                    goRecoveries++;
                    Nav.Log?.Invoke($"no way onto the row ({goLeft:F0} tiles off, {Mode}): recovery {goRecoveries}");
                    if (goRecoveries == 1)
                    {
                        if (pillarX >= 0) pillarBan.Add(pillarX);
                        pillarX = -1;
                        digDone = true;
                        GoToRow();
                        break;
                    }
                    if (goRecoveries == 2)
                    {
                        pillarX = -1;
                        digDone = true;
                        noPillar = true;
                        GoToRow();
                        break;
                    }
                    Result = $"fail: no way made onto the row ({goLeft:F0} tiles off, {Mode})";
                    break;
                }
                if (inHell && dirt && LeaveHouse(p)) break;
                if (inHell && dirt && UseStair && Stair(p)) break;
                if (inHell && dirt && DigDown(p)) break;
                if (inHell && dirt && !noPillar && PillarUp(p)) break;
                Nav.Control(p);
                if (phaseTicks > 120000) Result = "fail: cannot get onto the row: timeout";
                else if (Nav.Failure != null && Tick - lastGoFail > 120)
                {
                    // Under the pier (fallen past the row) the way back up may take a few plans.
                    lastGoFail = Tick;
                    if (++goFails > 6) Result = "fail: cannot get onto the row: " + Nav.Failure;
                    else
                    {
                        GoToRow();
                        phaseTicks = goTicks;
                    }
                }
                goTicks = phaseTicks;
                break;
            }
            case Phase.Link:
                Link(p);
                break;
            case Phase.Extend:
                Extend(p);
                break;
            case Phase.Thicken:
                Thicken(p);
                break;
            case Phase.Done:
                Result = "success";
                break;
        }
    }

    private int regoes, linkTicks, goFails, lastGoFail = -1000, goTicks;

    private bool retreating;
    private int retreatTicks, retreats, sectionFrom = -1;
    private HellHouseTask walkBack;
    private bool rowWalk;

    /// <summary>Cells of the row laid so far (read off the world: a reload's row counts what its checkpoint kept).</summary>
    public int Laid => Plan == null ? 0 : WofRow.LaidCells(Plan);

    /// <summary>The dirt row in hell (w_row): its reload budget and rolling saves go by cells laid.</summary>
    public bool HellRow => dirt && inHell;

    /// <summary>
    /// The dirt row in hell: under 65% life with nothing to drink (rc2: deaths from ~60% inside one fight), a Recall Potion (or mirror) back to the hell house's
    /// bed, rest there to 85% (nothing reaches into the sealed house), then out by the door and back onto the row
    /// (rb1/rf1: most w_row deaths came at the end of a long fight already down to a third). At most 4 a step. Run
    /// before the combat layer (CampaignRunner), so a fight does not keep the potion from being drunk. True while it
    /// holds the controls.
    /// </summary>
    private bool Resting => retreating && HellHouseTask.Inside(Main.LocalPlayer);

    public bool Retreat(Player p)
    {
        if (!dirt || !inHell || Plan == null || Result != null) return false;
        if (!retreating)
        {
            // Between sections (30 cells laid since the last rest) under 60%: a rest, potions kept for the fights on the row.
            bool section = phase == Phase.Extend && sectionFrom >= 0 && Laid - sectionFrom >= 30 && p.statLife < p.statLifeMax2 * 0.6f;
            if (retreats >= 8 || p.statLife >= p.statLifeMax2 * (section ? 0.6f : 0.65f) || HellHouseTask.House == null || HellHouseTask.Inside(p)
                || !section && !p.HasBuff(BuffID.PotionSickness) && p.potionDelay == 0 && p.QuickHeal_GetItemToUse() != null) return false;
            // No recall item: walked back along the row (hell_house "back", which hangs the door again), the combat layer on.
            bool walk = HomeTask.RecallSlot(p) < 0;
            if (walk && (HellHouseTask.House is not Point hh || Math.Abs(p.Center.X / 16f - hh.X) > 120)) return false;
            retreating = true;
            retreatTicks = 0;
            retreats++;
            note = $"retreat to the hell house at {p.statLife}/{p.statLifeMax2} ({(walk ? "walk" : "recall")}{(section ? $", section of {Laid - sectionFrom}" : "")})";
            Nav.Log?.Invoke(note);
            if (walk && RowHouse) rowWalk = true;
            else if (walk)
            {
                walkBack = new HellHouseTask("back") { Combat = Combat };
                walkBack.Nav.Log = Nav.Log;
                walkBack.Start(p);
            }
        }
        retreatTicks++;
        if (walkBack != null || rowWalk) return false;
        if (!HellHouseTask.Inside(p))
        {
            int slot = HomeTask.RecallSlot(p);
            // One potion: a spawn point that is not the hell house's bed (the reload bug) sends it elsewhere.
            if (slot < 0 || retreatTicks > 120)
            {
                retreating = false;
                return false;
            }
            Brake(p);
            if (p.itemAnimation > 0) return true;
            Bag.Hold(p, slot);
            p.controlUseItem = p.releaseUseItem;
            return true;
        }
        // Inside: the combat layer keeps the controls for fights (Burning Spheres fly through the walls: rf2_r34_2 was hit
        // twice standing by the bed); Control holds still otherwise (Resting).
        if (p.statLife < p.statLifeMax2 * 0.85f && retreatTicks < 5400) return false;
        // Rested: out by the door again, then the navigator back onto the laid row (or the shaft and pillar as before).
        retreating = false;
        sectionFrom = Laid;
        left0 = false;
        leaveTicks = 0;
        // The pillar is picked again (a laid row near the start makes the navigator's way onto it the plan).
        if (pillarX >= 0) pillarX = -1;
        Nav.Log?.Invoke($"rested to {p.statLife}: back to the row");
        GoToRow();
        return false;
    }

    private int digTicks, digFeet, digFeetTick;
    private bool digDone;
    private float goBest = float.MaxValue;
    private int goBestTick, goArrived, goSeen = -100, goRecoveries;
    private bool noPillar;
    private readonly List<int> pillarBan = [];
    private bool PillarBanned(int x) => pillarBan.Exists(b => Math.Abs(b - x) <= 3);

    /// <summary>
    /// The row's start under the hell house (the site search prefers it so): a shaft straight down beside the house,
    /// two columns wide, mined a row at a time so the pilot drops one row at a time (wofr8_s47: the navigator spent
    /// two minutes wandering the cavern for the 43 rows down, digging and bridging under fire). Stops at the row,
    /// at hellstone or lava in the way (left to the navigator), or after a minute. True while it holds the controls.
    /// </summary>
    private bool DigDown(Player p)
    {
        if (digDone) return false;
        // Not through the house (its columns are the bed's room; wofr10_s47's start, 2249, was inside it): the shaft goes
        // two columns outside the door, and the row starts there when that is near the planned start.
        if (HellHouseTask.Door is (int ddx, _, int dout) && HellHouseTask.House is Point hh && Plan.Start >= hh.X - 1 && Plan.Start <= hh.X + 10)
        {
            int sc = ddx + dout * 2;
            if (Math.Abs(sc - Plan.Start) <= 15 && sc > Plan.X0 && sc < Plan.X1) Plan.Start = sc;
            else { digDone = true; return false; }
        }
        int row = Plan.Row, sx = Plan.Start;
        int feet = (int)Math.Round((p.position.Y + p.height) / 16f);
        // Down to standing on the row's own cell (the shaft's floor at the row: the row is laid out of its side wall from
        // there, OnRow). A shaft of 45 rows takes a while: 2 min.
        if (feet >= row || ++digTicks > 7200) { digDone = true; return false; }
        // Not going down (standing on something it does not dig: f27_s55_10, "dig:idle" for the whole 2 min with 9 threats about).
        if (feet != digFeet) (digFeet, digFeetTick) = (feet, digTicks);
        if (digTicks - digFeetTick > 300) { digDone = true; return false; }
        int px = (int)(p.Center.X / 16f);
        if (digTicks % 600 == 1) Nav.Log?.Invoke($"dig down: pilot {p.Center.X / 16f:F1},{feet} start {sx} row {row} arrived {Nav.Arrived} grounded {Navigator.Grounded(p)} goal {Nav.Goal}");
        // Walk over to the start's column along the floor the house stands on. Arrived counts: the goal box is in nodes
        // (a node is the body's left column), so its right end puts the center 2 off (rg2_f6_s308_6 and four more states:
        // "dig:arrived" for the whole 30 min, 0% of the row, on every try).
        bool atColumn = Math.Abs(px - sx) <= 1 || Nav.Arrived && Nav.Goal is BoxGoal ag && ag.X0 == sx - 1;
        // Where it stopped is the shaft's column then (rg3_f6_s308_6: arrived 3 off, still "dig:arrived" with a 2-column
        // tolerance): the row starts over the shaft.
        if (atColumn && Math.Abs(px - sx) > 1 && px > Plan.X0 && px < Plan.X1) Plan.Start = sx = px;
        if (!atColumn)
        {
            if (Math.Abs(px - sx) > 30) { digDone = true; return false; }
            if (Nav.Goal is not BoxGoal b || b.X0 != sx - 1 || b.Y0 != feet - 1) Nav.SetGoal(new BoxGoal(sx - 1, feet - 1, sx + 1, feet - 1));
            Nav.Control(p);
            if (Nav.Failure != null) digDone = true;
            return true;
        }
        if (!Navigator.Grounded(p)) return true;
        int x0 = (int)(p.position.X / 16f), x1 = (int)((p.position.X + p.width - 1) / 16f);
        // Bricks the body would touch on the way down go first; Hellstone beside it hands the way to the navigator,
        // which prices hot blocks as lava.
        for (int x = x0 - 1; x <= x1 + 1; x++)
        for (int y = feet - 3; y <= feet + 1; y++)
        {
            Tile ht = Main.tile[x, y];
            if (!ht.HasTile) continue;
            if (ht.TileType == TileID.Hellstone && !p.fireWalk) { digDone = true; note = $"dig down stopped by hellstone at {x},{y}"; return false; }
            if (HotBrick(x, y) && Navigator.InReach(p, new Point(x, y)))
            {
                Brake(p);
                UseAt(p, Kit.PickSlot, new Point(x, y));
                return true;
            }
        }
        for (int x = x0; x <= x1; x++)
        {
            var c = new Point(x, feet);
            Tile t = Main.tile[c.X, c.Y];
            if (!t.HasTile) continue;
            bool lava = false;
            for (int i = -1; i <= 1 && !lava; i++)
            for (int j = 0; j <= 2 && !lava; j++)
                lava = Main.tile[x + i, feet + j].LiquidAmount > 0 && Main.tile[x + i, feet + j].LiquidType == LiquidID.Lava;
            if (t.TileType == TileID.Hellstone || lava) { digDone = true; note = $"dig down stopped at {c} ({(lava ? "lava" : "hellstone")})"; return false; }
            Brake(p);
            UseAt(p, Kit.PickSlot, c);
            return true;
        }
        return true;
    }

    /// <summary>The covered stair (below): off until it beats the pillar (rc7_s47: 0-4 cells an attempt, against 99-132 by the pillar).</summary>
    internal static bool UseStair = false;

    private bool stairDone;
    private int stairTicks, stairCellTicks;
    private Point stairCell = new(-1, -1);
    private readonly HashSet<Point> skipped = [];

    /// <summary>
    /// The covered stair from the hell house's door down to the row: two columns wide, one row down per column, outward
    /// from the door. Each step's body cells are dug, its floor laid where it is air and a ceiling laid over the head, lava
    /// in the way sealed with a block first, so the pilot is always inside a tube, never on the lava shore and never on a
    /// pillar (rc1/rc3_s47: 25 of 36 deaths on the pillar up from the shore). The row is laid out of the stair's bottom step,
    /// which becomes its start. Read off the world each tick (a reload or a trip back from the house walks down what is
    /// built). Hellstone in the way, or 3 minutes, hands over to the old way. True while it holds the controls.
    /// </summary>
    private bool Stair(Player p)
    {
        if (stairDone || HellHouseTask.Door is not (int dx, int top, int s) || HellHouseTask.House is not Point h) return false;
        int floor = h.Y, x0 = s < 0 ? dx - 2 : dx + 1, row = Plan.Row;
        int feet = (int)Math.Round((p.position.Y + p.height) / 16f);
        int n = feet - floor;
        if (n < 0 || ++stairTicks > 10800 || HellHouseTask.Inside(p)) { if (stairTicks > 10800) Stop("stair took too long"); return false; }
        int L = x0 + s * n;
        if (n >= row - floor && Navigator.Grounded(p))
        {
            // On the bottom step, at the row's height: the row starts here.
            stairDone = true;
            Plan.Start = L;
            pillarX = -2;
            note = $"stair down to the row at {L},{row}";
            return false;
        }
        // Over the step we stand on first.
        if (Navigator.Grounded(p) && Math.Abs(p.Center.X / 16f - (L + 1)) > 0.6f)
        {
            Center(p, (L + 1) * 16f);
            return true;
        }
        if (!Navigator.Grounded(p)) return true;
        int Ln = L + s, fy = feet + 1;
        int block = Bag.FindBlock(p);
        // The next step: lava in or beside its body sealed, its body dug, its floor and its ceiling laid.
        var seal = new List<Point>();
        var dig = new List<Point>();
        var lay = new List<Point>();
        // The near column first: a block needs a tile beside it (no background walls in hell), and the near floor cell sits
        // under the step stood on.
        foreach (int x in s > 0 ? new[] { Ln, Ln + 1 } : new[] { Ln + 1, Ln })
        {
            for (int y = fy - 3; y <= fy - 1; y++)
            {
                Tile t = Main.tile[x, y];
                if (!t.HasTile && t.LiquidAmount > 0 && t.LiquidType == LiquidID.Lava) seal.Add(new Point(x, y));
                else if (t.HasTile && (Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType] || !Main.tileCut[t.TileType])) dig.Add(new Point(x, y));
            }
            if (!Hard(x, fy)) lay.Add(new Point(x, fy));
        }
        // The ceiling where it can hang (beside a tile): over open air a cell with nothing next to it stays out.
        foreach (int x in s > 0 ? new[] { Ln, Ln + 1 } : new[] { Ln + 1, Ln })
        {
            var c = new Point(x, fy - 4);
            if (!Main.tile[c.X, c.Y].HasTile && !skipped.Contains(c)) lay.Add(c);
        }
        int outer = s > 0 ? Ln + 2 : Ln - 1;
        for (int y = fy - 3; y <= fy; y++)
            if (!Main.tile[outer, y].HasTile && Main.tile[outer, y].LiquidAmount > 0 && Main.tile[outer, y].LiquidType == LiquidID.Lava) seal.Add(new Point(outer, y));
        foreach (Point c in dig)
            if (Main.tile[c.X, c.Y].TileType == TileID.Hellstone) { Stop($"hellstone at {c.X},{c.Y} in the stair"); return false; }
        Point cell = seal.Count > 0 ? seal[0] : dig.Count > 0 ? dig[0] : lay.Count > 0 ? lay[0] : new Point(-1, -1);
        if (cell.X >= 0)
        {
            bool place = seal.Count > 0 || dig.Count == 0;
            if (place && block < 0) { Stop("no blocks for the stair"); return false; }
            if (place && UnderFire(p)) return true;
            if (cell != stairCell) { stairCell = cell; stairCellTicks = 0; }
            if (++stairCellTicks > (cell.Y == fy - 4 && seal.Count == 0 ? 60 : 600))
            {
                // A ceiling cell is cover, not footing: left out.
                if (place && seal.Count == 0 && cell.Y == fy - 4) { skipped.Add(cell); return true; }
                Stop($"stair cell {cell.X},{cell.Y} will not {(place ? "take a block" : "break")}");
                return false;
            }
            Brake(p);
            UseAt(p, place ? block : Kit.PickSlot, cell);
            if (place && stairCellTicks == 1) placed++;
            return true;
        }
        // Built: step down onto it.
        if (s > 0) p.controlRight = true; else p.controlLeft = true;
        return true;
    }

    private void Stop(string why)
    {
        stairDone = true;
        note = why;
        Nav.Log?.Invoke("stair: " + why);
    }

    private int pillarX = -1, pillarFloor, pillarTicks, standRow, leaveTicks, exitTries;
    /// <summary>Route flag climb_at_landing (set by the runner): PillarUp straight up from the pilot's feet (within 2 columns).</summary>
    public static bool ClimbAtLanding;
    /// <summary>Route flag no_pillar (set by the runner): a pier only on ground at the row's height or under a ceiling (a rope down), never on ground under it.
    /// The pillar up from the floor started 41 of g6's hl_row attempts on 28 checkpoints and finished 5 (34 deaths, most in lava).</summary>
    public static int MaxPillar = 12;

    /// <summary>Route flag pillar_apron (set by the runner): the lava at the pillar's foot covered before the climb.</summary>
    public static bool PillarApron;
    private bool apronDone;
    private int apronTicks, apronCells;
    private bool left0;

    /// <summary>
    /// Out of the sealed hell house (the bed spawn: every first attempt and every reload starts in it, and the
    /// navigator found no way out, so the rescue recall came after 105 s): the door out with the pickaxe, a few
    /// steps outside, the door hung again from there so the bed stays a spawn point (CheckSpawn), as hl_home does.
    /// True while it holds the controls.
    /// </summary>
    /// <summary>
    /// Out of the hell house on the row: the front door opened (as HouseTask leaves: a right click, and headless the
    /// WorldGen.OpenDoor it calls), out onto the start's cell. Shut again from outside when the bed does not hold as the
    /// spawn with it open. Nothing is mined. True while it holds the controls.
    /// </summary>
    private bool LeaveRowHouse(Player p)
    {
        if (left0 || HellHouseTask.Door is not (int dx, int top, int outDir)) return false;
        if (++leaveTicks > 1800) { left0 = true; note = "leaving the row house took too long"; GoToRow(); return false; }
        Tile d = Main.tile[dx, top];
        bool outside = (p.Center.X / 16f - (dx + 0.5f)) * outDir >= 1.5f;
        if (!outside && d.HasTile && d.TileType == TileID.ClosedDoor)
        {
            if (Math.Abs(p.Center.X / 16f - dx) > 3.5f)
            {
                if (Nav.Goal is not BoxGoal b || b.X0 != dx - outDir * 2) Nav.SetGoal(new BoxGoal(dx - outDir * 2, top + 2, dx - outDir * 2, top + 2));
                Nav.Control(p);
                return true;
            }
            Brake(p);
            // Lava outside the front door first, a block into each cell in reach, nearest first (f16: 13 of 30 w_row tries
            // "cannot get onto the row: no path", the landing box's door onto a lava pocket, the guard's veto on the step).
            if (inHell && dirt && Bag.FindBlock(p) is int sb && sb >= 0)
                for (int k = 1; k <= 3; k++)
                    for (int y = top; y <= top + 3; y++)
                    {
                        var c = new Point(dx + outDir * k, y);
                        Tile lt = Main.tile[c.X, c.Y];
                        if (lt.HasTile && Main.tileSolid[lt.TileType] || lt.LiquidAmount == 0 || lt.LiquidType != LiquidID.Lava) continue;
                        if (!Navigator.InReach(p, c)) continue;
                        if (leaveTicks % 120 == 1) Nav.Log?.Invoke($"row house: lava at {c} outside the door, a block into it");
                        UseAt(p, sb, c);
                        return true;
                    }
            Navigator.Aim(new Point(dx, top + 1));
            p.controlUseTile = leaveTicks % 2 == 1;
            // Into the house: swung out it stands in the start's column over the row's first cells (wb3_s47/s55: "no
            // path" one cell out, 2 cells laid).
            if (leaveTicks % 40 == 39 && !WorldGen.OpenDoor(dx, top, -outDir)) WorldGen.OpenDoor(dx, top, outDir);
            return true;
        }
        // Open: the row is laid from the doorway on (Extend's stand points); no step out over cells not laid yet (wb3_s15:
        // two cells out stood in the start's lava gap and the body took the cell to place).
        if (CampaignRunner.StoredSpawn(p) is Point bed && !Player.CheckSpawn(bed.X, bed.Y))
            note = "the bed fails as the spawn with the row house's door open";
        left0 = true;
        Nav.Log?.Invoke($"out of the row house at {Navigator.NodeOf(p)}");
        GoToRow();
        return false;
    }

    /// <summary>
    /// The row's behind side runs on through the hell house (its floor is the row there): both doors open while the pilot
    /// lays or walks that way. True while it holds the controls.
    /// </summary>
    private bool OpenDoors(Player p)
    {
        if (pass == 0 || HellHouseTask.House is not Point h) return false;
        foreach (int dx in new[] { h.X, h.X + 9 })
        {
            Tile d = Main.tile[dx, h.Y - 3];
            if (!d.HasTile || d.TileType != TileID.ClosedDoor || Math.Abs(p.Center.X / 16f - dx) > 3.5f) continue;
            Brake(p);
            Navigator.Aim(new Point(dx, h.Y - 2));
            p.controlUseTile = Tick % 2 == 1;
            // Swung into the house (its far side is the way on): the row's cells outside stay clear.
            if (Tick % 40 == 39 && !WorldGen.OpenDoor(dx, h.Y - 3, dx == h.X ? 1 : -1)) WorldGen.OpenDoor(dx, h.Y - 3, dx == h.X ? -1 : 1);
            return true;
        }
        return false;
    }

    /// <summary>
    /// Back into the hell house on the row by its front door (a retreat walked back along the row): open it, in, shut it.
    /// True once inside with the door shut (or given up: `failed`).
    /// </summary>
    private bool RowEnter(Player p, out bool failed)
    {
        failed = false;
        if (HellHouseTask.Door is not (int dx, int top, int outDir) || HellHouseTask.House is not Point h) { failed = true; return false; }
        Tile d = Main.tile[dx, top];
        if (HellHouseTask.Inside(p) && (p.Center.X / 16f - dx) * outDir < -2f)
        {
            if (d.HasTile && d.TileType == TileID.OpenDoor) WorldGen.CloseDoor(dx, top);
            return true;
        }
        if (retreatTicks > 2400) { failed = true; return false; }
        bool near = Math.Abs(p.Center.X / 16f - dx) < 3.5f;
        if (near && d.HasTile && d.TileType == TileID.ClosedDoor)
        {
            Brake(p);
            Navigator.Aim(new Point(dx, top + 1));
            p.controlUseTile = retreatTicks % 2 == 1;
            if (retreatTicks % 40 == 39) WorldGen.OpenDoor(dx, top, -outDir);
            return false;
        }
        // Open: in, past the doorway; shut and not yet there: to just outside it.
        int tx = d.HasTile && d.TileType == TileID.OpenDoor ? dx - outDir * 4 : dx + outDir * 2;
        if (Nav.Goal is not BoxGoal g || g.X0 != tx) Nav.SetGoal(new BoxGoal(tx, h.Y - 1, tx, h.Y - 1));
        Nav.Control(p);
        return false;
    }

    private bool LeaveHouse(Player p)
    {
        if (left0 || HellHouseTask.Door is not (int dx, int top, int outDir)) return false;
        if (++leaveTicks > 1800) { left0 = true; note = "leaving the hell house took too long"; return false; }
        Tile d = Main.tile[dx, top + 1];
        bool door = d.HasTile && d.TileType is TileID.ClosedDoor or TileID.OpenDoor;
        bool outside = (p.Center.X / 16f - (dx + 0.5f)) * outDir >= 2.5f;
        if (door && HellHouseTask.Inside(p))
        {
            // Hung again from inside after a stalled step out: one more try, then the navigator's own way.
            if (leaveTicks > 600)
            {
                if (exitTries++ >= 1) { left0 = true; note = "could not step out of the hell house"; GoToRow(); return false; }
                leaveTicks = 0;
                Nav.SetGoal(new BoxGoal(dx + outDir * 3, top + 2, dx + outDir * 3, top + 2));
            }
            Brake(p);
            UseAt(p, Kit.PickSlot, new Point(dx, top + 1));
            return true;
        }
        // The door out is the window in which the bed is no spawn (Player.CheckSpawn wants the room closed): a recall or a
        // death then lands at the world spawn (spawn4_s47: the stuck-rescue recalled it mid-exit). The step out gets 10 s;
        // stalled, the door goes back up from wherever the pilot stands, outside or in.
        bool stalled = leaveTicks > 600 || Nav.Failure != null;
        if (!door && !outside && !stalled)
        {
            if (Nav.Goal is not BoxGoal b || b.X0 != dx + outDir * 3) Nav.SetGoal(new BoxGoal(dx + outDir * 3, top + 2, dx + outDir * 3, top + 2));
            Nav.Control(p);
            return true;
        }
        if (!door)
        {
            int slot = Bag.Find(p, it => it.type == ItemID.WoodenDoor);
            if (slot >= 0 && Navigator.InReach(p, new Point(dx, top)) && leaveTicks < 1500)
            {
                Brake(p);
                // Not from inside the doorway itself (the door will not go in over the body): a step back into the room.
                if (Math.Abs(p.Center.X / 16f - (dx + 0.5f)) < 1.5f) { if (outDir > 0) p.controlLeft = true; else p.controlRight = true; }
                UseAt(p, slot, new Point(dx, top));
                return true;
            }
            // Out of reach (walked on, or knocked off): back to just outside the doorway first (rc2_r47_1: the second
            // exit, after a rest, left the door out for 8 min; the next death respawned at the world spawn).
            if (slot >= 0 && leaveTicks < 1500)
            {
                if (Nav.Goal is not BoxGoal g || g.X0 != dx + outDir * 2) Nav.SetGoal(new BoxGoal(dx + outDir * 2, top + 2, dx + outDir * 2, top + 2));
                Nav.Control(p);
                if (Nav.Failure == null) return true;
            }
            note = "the hell house door could not be hung again";
            Nav.Log?.Invoke(note);
        }

        left0 = true;
        GoToRow();
        return false;
    }

    /// <summary>
    /// The dynamite row usually runs through open cavern (no ground on it to arrive on, and the navigator finds no
    /// way to a node in mid-air: wrn13_s47 "cannot get onto the row: no path"). As a runner does: walk to the floor
    /// under a column near the start and pillar up with dirt to the row, whose first cell the pillar's top becomes.
    /// True while it holds the controls.
    /// </summary>
    private bool PillarUp(Player p)
    {
        int row = Plan.Row;
        if (pillarX < 0)
        {
            // Already a cell of the row near the start: the navigator gets there itself.
            for (int x = Plan.Start - 3; x <= Plan.Start + 3; x++) if (IsRow(x, row)) return false;
            // The row grows both ways from its pillar, so any column of the span will do: the one nearest the pilot
            // with the shortest pillar (wrn13_s47 wandered the cavern toward one picked beside the run's start).
            int px = (int)(p.Center.X / 16f), bestCost = int.MaxValue;
            int feet0 = (int)Math.Round((p.position.Y + p.height) / 16f);
            // Flag climb_at_landing: straight up from where the pilot stands, the columns within 2 on its own floor first
            // (rh6: the pillar phase was mostly the walk, dig and bridge to a floor along the span, 1.8-5.7 hits a minute,
            // most lava deaths); none there, the span's choice as before.
            bool atLanding = false;
            if (ClimbAtLanding && Navigator.Grounded(p))
                for (int d = 0; d <= 2 && !atLanding; d++)
                    foreach (int x in d == 0 ? new[] { px } : new[] { px - d, px + d })
                    {
                        if (atLanding || Math.Abs(feet0 - row) > 40 || feet0 <= row) break;
                        if (PillarBanned(x)) continue;
                        if (!Hard(x, feet0) || !Hard(x + 1, feet0)) continue;
                        bool clear = true;
                        for (int y = row - 2; y < feet0 && clear; y++)
                            if (Main.tile[x, y].HasTile && Main.tileSolid[Main.tile[x, y].TileType] || Main.tile[x + 1, y].HasTile && Main.tileSolid[Main.tile[x + 1, y].TileType]
                                || Main.tile[x, y].LiquidAmount > 0 || Main.tile[x + 1, y].LiquidAmount > 0) clear = false;
                        if (!clear) continue;
                        pillarX = x;
                        pillarFloor = feet0;
                        atLanding = true;
                    }
            for (int x = Plan.X0 + 2; x <= Plan.X1 - 3 && !atLanding; x++)
            {
                if (PillarBanned(x)) continue;
                int floor = -1;
                for (int y = row; y <= row + 50; y++)
                {
                    Tile a = Main.tile[x, y], b = Main.tile[x + 1, y];
                    if (a.LiquidAmount > 0 || b.LiquidAmount > 0) break;
                    if (Hard(x, y) && Hard(x + 1, y)) { floor = y; break; }
                    if (Main.tile[x, y].HasTile || Main.tile[x + 1, y].HasTile) break;
                }
                if (floor <= row) continue;
                int cost = Math.Abs(x - px) + 2 * (floor - row);
                if (cost >= bestCost) continue;
                bestCost = cost;
                pillarX = x;
                pillarFloor = floor;
            }
            if (pillarX < 0) return false;
            if (atLanding)
            {
                Nav.Log?.Invoke($"pillar at the landing: column {pillarX} from row {pillarFloor} ({pillarFloor - row} rows)");
                // The landing a column or two off the span's end: the span takes it in (the row grows both ways from the pillar).
                Plan.X0 = Math.Min(Plan.X0, pillarX - 1);
                Plan.X1 = Math.Max(Plan.X1, pillarX + 2);
            }
            Plan.Start = pillarX;
            note = $"pillar up at {pillarX} from row {pillarFloor} to the row {row}";
            Nav.SetGoal(new BoxGoal(pillarX - 1, pillarFloor - 1, pillarX + 1, pillarFloor - 1));
        }
        int feet = (int)Math.Round((p.position.Y + p.height) / 16f);
        bool over = Math.Abs(p.Center.X / 16f - (pillarX + 1)) < 1.6f && feet <= pillarFloor && feet >= row;
        if (over && feet == row && Navigator.Grounded(p) && (IsRow(pillarX, row) || IsRow(pillarX + 1, row)))
        {
            // On the pillar's top at the row's height: the row grows from here.
            if (!IsRow(pillarX, row)) Plan.Start = pillarX + 1;
            nextX = Origin + Dir;
            phase = Phase.Extend;
            phaseTicks = 0;
            return true;
        }
        if (!over)
        {
            Nav.Control(p);
            if (Nav.Failure != null && ++pillarTicks > 3) { note = "no way to the pillar's floor: " + Nav.Failure; pillarX = -2; }
            else if (Nav.Failure != null) Nav.SetGoal(new BoxGoal(pillarX - 1, pillarFloor - 1, pillarX + 1, pillarFloor - 1));
            return true;
        }
        // Dirt first, then any plain block: the navigator's bridges on the way down take the dirt first (Bag.FindBlock),
        // and with none left the pilot stood idle at the pillar's foot beside the lava until a hit knocked it in
        // (wb0/wf1, seed 47: 40 dirt and 362 stone at the checkpoint, "arrived" for 10-60 s, then lava).
        int slot = Bag.FindBlock(p);
        if (slot < 0)
        {
            Result = "fail: no blocks for the pillar";
            return true;
        }
        // Jump, and at the jump's top put a block where the feet were.
        Brake(p);
        // Flag pillar_apron: at the pillar's foot first, a block into every lava cell in reach within 5 columns of it at the
        // floor's top rows, so a knock off the pillar lands on blocks (hk: ~5 of 19 lava deaths off the landing's pillar into a
        // pool at its foot, 3-50 rows down, and ~4 fighting on the lava edge there). 8 s at most.
        if (PillarApron && !apronDone && Navigator.Grounded(p) && feet == pillarFloor)
        {
            Point? pool = null;
            for (int y = pillarFloor - 1; y <= pillarFloor + 3 && pool == null; y++)
                for (int x = pillarX - 5; x <= pillarX + 6 && pool == null; x++)
                {
                    Tile t = Main.tile[x, y];
                    if (t.LiquidAmount > 0 && t.LiquidType == LiquidID.Lava && !Navigator.SolidTile(x, y) && Navigator.InReach(p, new Point(x, y))) pool = new Point(x, y);
                }
            if (pool is Point lc && apronTicks++ < 480)
            {
                if (p.itemAnimation == 0 || p.selectedItem == slot) UseAt(p, slot, lc);
                if (apronTicks % 20 == 1) apronCells++;
                return true;
            }
            apronDone = true;
            Nav.Log?.Invoke($"pillar apron at {pillarX},{pillarFloor}: {apronCells} lava cells covered in {apronTicks / 60f:F1} s");
        }
        if (Navigator.Grounded(p))
        {
            if (UnderFire(p)) return true;
            standRow = feet;
            // A held key jumps once (Player.releaseJump): press only after a release.
            p.controlJump = p.releaseJump;
            return true;
        }
        p.controlJump = p.velocity.Y < 0f;
        // Under the body, wherever it drifted (wrn13_s47's pillar went into the column beside the feet).
        var cell = new Point((int)(p.Center.X / 16f), standRow - 1);
        if (!Main.tile[cell.X, cell.Y].HasTile && p.position.Y + p.height <= cell.Y * 16 - 1) UseAt(p, slot, cell);
        return true;
    }

    /// <summary>Where the row grows from: the pier (the first platforms of a ceiling pier's row hang under it).</summary>
    private int Origin => Plan.Start;

    /// <summary>
    /// From a ceiling pier down to the row: the pier's floor in the rope column is opened, a rope hung from
    /// it down to the row above, the other floor tile opened so the pilot drops onto the rope; hanging at its
    /// end, the row's first two platforms go under it (anchored to the rope), and the pilot lets go onto them.
    /// Each step is read off the world, so a trip down after a death just slides on down the rope.
    /// </summary>
    private void Link(Player p)
    {
        int sx = Plan.Start, pr = Plan.PierRow, row = Plan.Row;
        if (OnRow(p) && !p.pulley)
        {
            phase = Phase.Extend;
            phaseTicks = 0;
            return;
        }
        if (++linkTicks > 12000)
        {
            Result = "fail: the rope down to the row did not get hung: " + note;
            return;
        }
        int feet = (int)Math.Round((p.position.Y + p.height) / 16f);
        int end = pr - 1;
        while (end + 1 < row && (IsRope(sx, end + 1) || Platform(sx, end + 1))) end++;
        bool hung = IsRope(sx, pr) && end >= row - 1;
        bool laid = IsRow(sx, row) && IsRow(sx + 1, row);
        int rope = Bag.Find(p, it => it.type == ItemID.Rope);
        if (p.pulley)
        {
            // At the rope's end: the row's first platforms under it, then let go onto them (a tap sideways).
            if (feet < row - 1)
            {
                p.controlDown = true;
                return;
            }
            if (!laid)
            {
                int plat = Bag.Find(p, IsPlatformItem);
                if (plat < 0)
                {
                    Result = "fail: platforms ran out under the rope";
                    return;
                }
                UseAt(p, plat, new Point(IsRow(sx, row) ? sx + 1 : sx, row));
                return;
            }
            p.controlRight = true;
            return;
        }
        if (!Navigator.Grounded(p))
        {
            // Dropping into the opened pier: over the rope column, catch the rope as it passes the head.
            Center(p, sx * 16f + 13f);
            int head = (int)((p.position.Y - 8f) / 16f);
            if (IsRope(sx, head) || IsRope(sx, head + 1) || IsRope(sx, head + 2)) p.controlDown = true;
            return;
        }
        if (feet > pr + 1)
        {
            // Standing somewhere under the pier (fell past the rope): back up the navigator's way.
            note = $"grounded at row {feet} off the rope";
            GoToRow();
            return;
        }
        Center(p, sx * 16f + 13f);
        if (Navigator.SolidTile(sx, pr))
        {
            UseAt(p, Kit.PickSlot, new Point(sx, pr));
            return;
        }
        if (!hung)
        {
            if (rope < 0)
            {
                Result = "fail: no rope for the pier";
                return;
            }
            Tile next = Main.tile[sx, end + 1];
            if (end >= pr && next.HasTile)
            {
                // Something in the rope's way under the pier.
                if (!Navigator.InReach(p, new Point(sx, end + 1), Navigator.PickBoost(p)))
                {
                    Result = $"fail: {TileID.Search.GetName(next.TileType)} in the rope's way at {sx},{end + 1}";
                    return;
                }
                UseAt(p, Kit.PickSlot, new Point(sx, end + 1));
                return;
            }
            if (next.LiquidAmount > 0)
            {
                Result = $"fail: liquid in the rope's way at {sx},{end + 1}";
                return;
            }
            // The first coil in the opened floor tile, then each one hung under the lowest.
            UseAt(p, rope, new Point(sx, pr));
            return;
        }
        // Rope down: open the other floor tile, and the pilot drops onto the rope.
        if (Navigator.SolidTile(sx + 1, pr))
        {
            UseAt(p, Kit.PickSlot, new Point(sx + 1, pr));
            return;
        }
        // Standing on what is left of the pier: step over the rope.
        p.controlDown = true;
    }

    /// <summary>On the laid row (the guard's lava rail stays off there: it would wall off the row's own way ahead).</summary>
    public bool StandsOnRow(Player p) => Plan != null && OnRow(p);

    private bool OnRow(Player p)
    {
        // Each column at its own stepped height (the body over a step stood on the lower cell with the center's height
        // the higher one: never "on the row", rg6_f6_s308_6).
        Point n = Navigator.NodeOf(p);
        if (!Navigator.Grounded(p)) return false;
        for (int x = n.X; x <= n.X + 2; x++)
            if (Plan.RowAt(x) == n.Y + 1 && IsRow(x, n.Y + 1)) return true;
        // Over a buried stretch (natural ground one over the row, the laid row under it): on the row too, the way ahead is
        // cleared down to the row column by column (rw bench: a floor-level runway under a ridge, "keeps falling off the
        // row" on 4 of 34, the pilot on the ridge's top each time).
        for (int x = n.X; x <= n.X + 2; x++)
            if (x >= Plan.X0 && x <= Plan.X1 && Plan.RowAt(x) == n.Y + 2 && Navigator.SolidTile(x, n.Y + 1) && Navigator.SolidTile(x, n.Y + 2)) return true;
        return false;
    }

    /// <summary>
    /// Onto the row: down the hellevator onto the pier (natural ground at the row's height) the first
    /// time, else onto any part of the row already laid next to the pier.
    /// </summary>
    private int shaftTicks, shaftDepth, stallTicks, restTicks;
    private readonly System.Collections.Generic.Dictionary<int, int> landingTicks = [];
    private bool toShaft;

    /// <summary>
    /// The hellevator: a 2-wide shaft (columns Start, Start+1) dug straight down from the surface to the
    /// pier, standing in it and mining the two tiles under the feet. Liquid that shows up next to the shaft
    /// is sealed with a block first, cobwebs in the way are cut. Where the floor opens into a cave a rope is
    /// hung from it down to the cave's floor and slid down; elsewhere landings (no more than 18 rows apart)
    /// break the falls of later trips down. True while it holds the controls.
    /// </summary>
    private bool Shaft(Player p)
    {
        int sx = Plan.Start;
        // Centered over the rope column (sx), the body still over both columns.
        float cx = sx * 16f + 13f;
        int stop = Plan.PierRow > 0 ? Plan.PierRow : Plan.Row;
        if (p.position.Y / 16f > stop) return false; // under the row: the navigator's job
        int top = ShaftTop;
        bool inShaft = Math.Abs(p.Center.X - cx) < 20f && p.position.Y / 16f > top - 4;
        if (!inShaft)
        {
            // Knocked into a cave beside the shaft: back into it at this depth. Else (a fresh shaft, or
            // the one dug before a death) walk to its top.
            int row = (int)(p.position.Y / 16f);
            bool beside = row > top + 4 && Math.Abs(p.Center.X / 16f - (sx + 1)) < 16 && besideFails < 4;
            if (!toShaft || beside != toBeside)
            {
                if (beside)
                {
                    int fl = FloorUnder(row, stop);
                    Nav.SetGoal(new BoxGoal(sx, fl - 4, sx + 1, fl - 1));
                }
                else Nav.SetGoal(new BoxGoal(sx, top - 4, sx, top - 1));
                toShaft = true;
                toBeside = beside;
            }
            Nav.Control(p);
            if (Nav.Arrived && Navigator.Grounded(p))
            {
                // On the shaft's top: a block across the hole (the navigator bridges it walking by) is mined,
                // and the pilot drops in.
                int feetRow = (int)((p.position.Y + p.height) / 16f);
                for (int x = sx; x <= sx + 1; x++)
                    if (!beside && feetRow >= top - 3 && Navigator.SolidTile(x, feetRow) && Navigator.InReach(p, new Point(x, feetRow), Navigator.PickBoost(p)))
                    {
                        Brake(p);
                        UseAt(p, Kit.PickSlot, new Point(x, feetRow));
                        return true;
                    }
                Center(p, cx);
            }
            if (beside && Nav.Failure != null)
            {
                besideFails++;
                toShaft = false;
            }
            return true;
        }
        toShaft = false;
        besideFails = 0;
        shaftTicks++;
        // The floor being dug: the first solid row under the feet (floating in water lifts them a little).
        int fy = (int)((p.position.Y + p.height) / 16f), f = fy;
        for (int y = fy; y <= fy + 2; y++)
            if (Navigator.SolidTile(sx, y) || Navigator.SolidTile(sx + 1, y) || y >= stop)
            {
                f = y;
                break;
            }
        if (f >= stop) return false;
        if (f > shaftDepth)
        {
            shaftDepth = f;
            stallTicks = 0;
        }
        else if (++stallTicks == 1200)
        {
            var cells = new System.Collections.Generic.List<string>();
            for (int y = f - 3; y <= f + 2; y++)
            for (int x = sx - 1; x <= sx + 2; x++)
            {
                Tile t = Main.tile[x, y];
                cells.Add($"{x},{y}:{(t.HasTile ? TileID.Search.GetName(t.TileType) : "-")}{(t.LiquidAmount > 0 ? "/liq" + t.LiquidAmount : "")}");
            }
            note = $"shaft stalled at row {f}: wet {p.wet} breath {p.breath} grounded {Navigator.Grounded(p)} pulley {p.pulley} v {p.velocity} held {Bag.Name(p.HeldItem.type)} anim {p.itemAnimation} "
                + string.Join(" ", cells);
            Result = "fail: shaft stalled";
            return true;
        }
        // Cobwebs (a spider nest the shaft crosses) hold the body for the nest's spiders: cut the ones it
        // touches and the ones in the shaft just under it. Moss, vines and grass in the shaft's columns too
        // (a rope hung down the shaft stops at them).
        for (int y = (int)(p.position.Y / 16f) - 1; y <= fy + 3; y++)
        for (int x = sx - 1; x <= sx + 2; x++)
        {
            Tile t = Main.tile[x, y];
            bool clutter = x >= sx && x <= sx + 1 && !Main.tileSolid[t.TileType] && !Main.tileRope[t.TileType]
                && !TileID.Sets.Platforms[t.TileType] && t.TileType != TileID.MinecartTrack && !Main.tileAxe[t.TileType]
                && t.TileType is not (TileID.Containers or TileID.Containers2);
            // A block in the shaft beside the body (the navigator bridges the hole when it walks by): it wedges
            // the pilot on the rim.
            clutter |= x >= sx && x <= sx + 1 && y >= fy - 3 && y < fy && Navigator.SolidTile(x, y);
            if (!t.HasTile || t.TileType != TileID.Cobweb && !clutter) continue;
            if ((x < sx || x > sx + 1) && !p.Hitbox.Intersects(new Rectangle(x * 16 - 4, y * 16 - 4, 24, 24))) continue;
            var c = new Point(x, y);
            if (!Navigator.InReach(p, c, Navigator.PickBoost(p))) continue;
            UseAt(p, Kit.PickSlot, c);
            return true;
        }
        int drop = FloorUnder(fy, stop) - fy;
        if (noGrab > 0) noGrab--;
        if (p.pulley)
        {
            // On the rope: slide down it; just over the floor let go (a tap sideways, not a jump that would
            // only catch the rope again) and stand.
            if (drop > 2) p.controlDown = true;
            else
            {
                p.controlRight = true;
                noGrab = 30;
            }
            return true;
        }
        Center(p, cx);
        // Seal liquid beside the next rows with blocks (they displace it); water already inside the shaft
        // is dug through.
        for (int y = f; y <= f + 3; y++)
        foreach (int x in new[] { sx - 1, sx + 2 })
        {
            Tile t = Main.tile[x, y];
            if (t.LiquidAmount == 0 || t.HasTile) continue;
            var c = new Point(x, y);
            if (Main.npc.Any(np => np.active && np.Hitbox.Intersects(new Rectangle(c.X * 16, c.Y * 16, 16, 16)))) continue;
            int block = Bag.FindBlock(p);
            if (block < 0 || !Navigator.InReach(p, c) || !Sealable(c)) continue;
            UseAt(p, block, c);
            return true;
        }
        // Out of breath in water that got in: swim up instead of digging on.
        if (p.wet && !p.lavaWet && p.breath < p.breathMax / 2)
        {
            p.controlJump = true;
            return true;
        }
        if (!Navigator.Grounded(p) && !p.wet)
        {
            // Falling down the shaft or a cave: catch a rope as it passes the head (FindPulley grabs on a
            // down press); landings catch the rest. In water the body bobs and is never "grounded": dig on.
            int head = (int)((p.position.Y - 8f) / 16f);
            if (drop > 3 && noGrab == 0 && (IsRope(sx, head) || IsRope(sx, head + 1))) p.controlDown = true;
            return true;
        }
        // Caves the shaft crosses may have no rope yet: falls there hurt. Heal before going on down.
        if (p.statLife < p.statLifeMax2 * 0.7f)
        {
            if (p.statLife < p.statLifeMax2 * 0.5f && p.potionDelay == 0) p.QuickHeal();
            stallTicks = 0;
            if (++restTicks < 2400) return true;
        }
        restTicks = 0;
        // Standing on one of the shaft's landings (going down again after a death): drop through it. A
        // block beside it (one put there by something else) is mined below.
        if ((Platform(sx, f) || Platform(sx + 1, f)) && !Navigator.SolidTile(sx, f) && !Navigator.SolidTile(sx + 1, f))
        {
            // Not onto lava: the shaft's columns down to their first solid cell (lf0wrkit_f8_s55_10_1: through two
            // landings at 1052 and 1062 into a lava pocket under the shaft's foot). The navigator takes it from here.
            for (int y = f + 1; y < f + 60 && y < Main.maxTilesY - 1; y++)
            {
                if (Navigator.SolidTile(sx, y) || Navigator.SolidTile(sx + 1, y)) break;
                if (Main.tile[sx, y].LiquidType == LiquidID.Lava && Main.tile[sx, y].LiquidAmount > 0
                    || Main.tile[sx + 1, y].LiquidType == LiquidID.Lava && Main.tile[sx + 1, y].LiquidAmount > 0)
                {
                    if (shaftTicks % 300 == 0) Nav.Log?.Invoke($"shaft landing at {sx},{f}: lava under it at {y}, no drop");
                    return false;
                }
            }
            p.controlDown = true;
            return true;
        }
        int rope = Bag.Find(p, it => it.type == ItemID.Rope);
        if (rope >= 0)
        {
            // A rope in reach whose end hangs over open air (a cave under the floor just dug): one more
            // coil at its end (the game hangs it under the lowest one). A cobweb under the end is cut.
            for (int y = fy - 6; y <= fy + 1; y++)
            {
                if (!IsRope(sx, y) || !Navigator.InReach(p, new Point(sx, y), 3)) continue;
                int end = y;
                while (end + 1 < stop && (IsRope(sx, end + 1) || Platform(sx, end + 1))) end++;
                int open = 0;
                while (open < 3 && end + 1 + open < stop && !Main.tile[sx, end + 1 + open].HasTile && Main.tile[sx, end + 1 + open].LiquidAmount == 0) open++;
                if (open >= 3)
                {
                    // A coil that will not hang (240 ticks without the end moving) is given up on.
                    if (end != ropeEnd)
                    {
                        if (end == ropeEnd + 1) coils++;
                        ropeEnd = end;
                        ropeTicks = 0;
                        stallTicks = 0;
                    }
                    if (++ropeTicks < 240)
                    {
                        UseAt(p, rope, new Point(sx, y));
                        return true;
                    }
                }
                Tile under = Main.tile[sx, end + 1];
                if (under.HasTile && under.TileType == TileID.Cobweb && Navigator.InReach(p, new Point(sx, end + 1), Navigator.PickBoost(p)))
                {
                    UseAt(p, Kit.PickSlot, new Point(sx, end + 1));
                    return true;
                }
                break;
            }
        }
        // Landings behind the pilot: a later trip down falls from one to the next, never more than the
        // 25 rows that start fall damage (rope counts: a down press grabs it).
        int land = f - 4;
        if (land > top + 6 && landingTicks.GetValueOrDefault(land) < 90)
        {
            bool caught = false;
            for (int y = land - 17; y <= land && !caught; y++)
                caught = IsRope(sx, y) || Platform(sx, y) || Platform(sx + 1, y);
            if (!caught)
                for (int x = sx; x <= sx + 1; x++)
                    if (!Main.tile[x, land].HasTile)
                    {
                        landingTicks[land] = landingTicks.GetValueOrDefault(land) + 1;
                        int plat = Bag.Find(p, IsPlatformItem);
                        if (plat >= 0 && Navigator.InReach(p, new Point(x, land)))
                        {
                            UseAt(p, plat, new Point(x, land));
                            return true;
                        }
                    }
        }
        for (int x = sx; x <= sx + 1; x++)
        {
            if (!Navigator.SolidTile(x, f) && !(Main.tile[x, f].HasTile && Main.tileSolidTop[Main.tile[x, f].TileType])) continue;
            // A landing over the shaft already dug is left in place.
            if (Platform(x, f) && !Navigator.SolidTile(x, f + 1)) continue;
            // Before opening this tile, block any liquid it would let in (sides and below).
            foreach (Point n in new[] { new Point(x == sx ? x - 1 : x + 1, f), new Point(x, f + 1) })
            {
                Tile nt = Main.tile[n.X, n.Y];
                if (nt.LiquidAmount == 0 || nt.HasTile && Main.tileSolid[nt.TileType]) continue;
                // Water underneath is sunk through; only lava is kept out there.
                if (n.Y == f + 1 && nt.LiquidType != LiquidID.Lava) continue;
                // A fish or a critter in the cell refuses a solid block (Collision.EmptyTile): dig on.
                if (Main.npc.Any(np => np.active && np.Hitbox.Intersects(new Rectangle(n.X * 16, n.Y * 16, 16, 16)))) continue;
                int block = Bag.FindBlock(p);
                if (block < 0 || !Navigator.InReach(p, n) || !Sealable(n)) continue;
                UseAt(p, block, n);
                return true;
            }
            if (Main.tile[x, f].TileType == TileID.Hellstone && f > Main.UnderworldLayer)
            {
                Result = $"fail: hellstone in the shaft at {x},{f}";
                return true;
            }
            // Opening the rope column's tile over a cave: hang the rope's first coil above it first (on
            // the floor tile, which anchors it), so the coils go on down into the cave once it is open.
            if (x == sx && rope >= 0 && !Main.tile[sx, f - 1].HasTile && Drop(sx, f + 1, stop) >= 8)
            {
                UseAt(p, rope, new Point(sx, f - 1));
                return true;
            }
            // A tree standing on it holds the tile in place (WorldGen.CanKillTile): fell the tree first.
            // A chest the same: loot it (as a right click opens it), then break it.
            Tile above = Main.tile[x, f - 1];
            if (above.HasTile && above.TileType is TileID.Containers or TileID.Containers2)
            {
                if (!LootChest(p, x, f - 1)) UseAt(p, Kit.PickSlot, new Point(x, f - 1));
                return true;
            }
            int axe = Bag.Find(p, it => it.axe > 0);
            if (above.HasTile && Main.tileAxe[above.TileType] && axe >= 0)
            {
                UseAt(p, axe, new Point(x, f - 1));
                return true;
            }
            UseAt(p, Kit.PickSlot, new Point(x, f));
            return true;
        }
        return true;
    }

    private int besideFails, ropeTicks, ropeEnd, coils, noGrab, lootTicks, looted;
    private readonly Dictionary<Point, int> sealTicks = [];

    /// <summary>
    /// A liquid cell still worth a block: one that would not take it in 90 ticks (nothing to anchor it to
    /// in a pocket of water) is given up on; water that gets in is dug through.
    /// </summary>
    private bool Sealable(Point c)
    {
        int n = sealTicks.GetValueOrDefault(c) + 1;
        sealTicks[c] = n;
        return n <= 90 || Main.tile[c.X, c.Y].LiquidType == LiquidID.Lava && n <= 600;
    }

    /// <summary>
    /// Empties the chest with a tile at (x, y) into the inventory, opening it the way a right click does
    /// (headless the interaction path never fires: Player.OpenChest, as the explore layer's chest task).
    /// True while there is something left in it.
    /// </summary>
    private bool LootChest(Player p, int x, int y)
    {
        Tile t = Main.tile[x, y];
        int left = x - t.TileFrameX % 36 / 18, top = y - t.TileFrameY % 36 / 18;
        int idx = Chest.FindChest(left, top);
        if (idx < 0 || Main.chest[idx].item.All(it => it == null || it.IsAir))
        {
            if (p.chest >= 0) p.chest = -1;
            return false;
        }
        Bag.MakeRoom(p, 8);
        if (p.chest != idx)
        {
            Navigator.Aim(new Point(left, top));
            p.controlUseTile = ++lootTicks % 2 == 1;
            if (lootTicks > 30) p.OpenChest(left, top, idx);
            return true;
        }
        ChestUI.LootAll();
        looted++;
        p.chest = -1;
        Main.playerInventory = false;
        lootTicks = 0;
        return true;
    }
    private bool toBeside;

    /// <summary>Top of the shaft: the ground there before it was dug (its own column reads deeper after).</summary>
    private int ShaftTop => Plan.Top > 0 ? Plan.Top : Math.Min(Landmarks.SurfaceY(Plan.Start - 2), Landmarks.SurfaceY(Plan.Start + 3));

    /// <summary>Any platform item (wood, stone...): the row, the landings and the rope's foot take them all.</summary>
    private static bool IsPlatformItem(Item it) => it.createTile >= 0 && TileID.Sets.Platforms[it.createTile];

    private static bool IsRope(int x, int y) => Main.tile[x, y].HasTile && Main.tileRope[Main.tile[x, y].TileType];

    private static bool Platform(int x, int y) => Main.tile[x, y].HasTile && TileID.Sets.Platforms[Main.tile[x, y].TileType];

    /// <summary>First row at or under y with a solid tile in either shaft column (platforms and rope fall through), at most `stop`.</summary>
    private int FloorUnder(int y, int stop)
    {
        for (; y < stop; y++)
            if (Navigator.SolidTile(Plan.Start, y) || Navigator.SolidTile(Plan.Start + 1, y)) return y;
        return stop;
    }

    /// <summary>Open rows in column x from row y down (no tile, no liquid), counted up to 60.</summary>
    private static int Drop(int x, int y, int stop)
    {
        int n = 0;
        while (n < 60 && y + n < stop && !Main.tile[x, y + n].HasTile && Main.tile[x, y + n].LiquidAmount == 0) n++;
        return n;
    }

    private static void Center(Player p, float x)
    {
        float dx = x - p.Center.X;
        if (dx > 2f && p.velocity.X < 1.5f) p.controlRight = true;
        else if (dx < -2f && p.velocity.X > -1.5f) p.controlLeft = true;
        else Brake(p);
    }

    /// <summary>
    /// The dirt row's first cell to lay: the one after the last solid row cell at or behind the start. A block placed in
    /// open air does not take (nothing beside it to hold it): wrn16_s55's hellevator dug the start's floor out (2161..2164)
    /// and every attempt failed at Start + 1 with the floor ending 4 cells behind.
    /// </summary>
    private int FirstGap()
    {
        for (int a = Origin, k = 0; k < 16 && a >= Plan.X0 && a <= Plan.X1; a -= Dir, k++)
            if (IsRow(a, Plan.RowAt(a)))
            {
                int x = a + Dir;
                while (x != Origin + Dir && IsRow(x, Plan.RowAt(x))) x += Dir;
                if (x != Origin + Dir) Nav.Log?.Invoke($"row laid from {x}: the last solid cell at or behind the start {Origin} is {x - Dir}");
                return x;
            }
        return Origin + Dir;
    }

    private void GoToRow()
    {
        int a = Plan.Start;
        // From the last solid cell at or behind the start (a shaft dug through the start leaves it open: FirstGap).
        for (int k = 0; k < 16 && dirt && inHell && !IsRow(a, Plan.RowAt(a)) && a - Dir >= Plan.X0 && a - Dir <= Plan.X1; k++) a -= Dir;
        if (!IsRow(a, Plan.RowAt(a))) a = Plan.Start;
        int b = a;
        while (a - 1 >= Plan.X0 && IsRow(a - 1, Plan.RowAt(a - 1))) a--;
        while (b + 1 <= Plan.X1 && IsRow(b + 1, Plan.RowAt(b + 1))) b++;
        int lo = Plan.RowAt(a), hi = lo;
        for (int x = a; x <= b; x++) { lo = Math.Min(lo, Plan.RowAt(x)); hi = Math.Max(hi, Plan.RowAt(x)); }
        int top = Plan.PierRow > 0 ? Math.Min(Plan.PierRow, lo) : lo;
        Nav.SetGoal(new BoxGoal(a - 1, top - 1, Math.Max(a - 1, b - 2), hi - 1));
        phase = Phase.Go;
        phaseTicks = 0;
    }

    /// <summary>Breadth-first from `cell` over empty cells (4 steps at most): the nearest one with an anchor in reach.</summary>
    private Point? AnchorFor(Player p, Point cell)
    {
        var seen = new HashSet<Point> { cell };
        var q = new Queue<(Point c, int d)>();
        q.Enqueue((cell, 0));
        while (q.Count > 0)
        {
            var (c, d) = q.Dequeue();
            if (c != cell && Anchored(c) && Navigator.InReach(p, c) && !p.Hitbox.Intersects(new Rectangle(c.X * 16, c.Y * 16, 16, 16))) return c;
            if (d >= 4) continue;
            foreach ((int dx, int dy) in new[] { (-Dir, 0), (0, -1), (0, 1), (Dir, 0) })
            {
                var n = new Point(c.X + dx, c.Y + dy);
                if (Main.tile[n.X, n.Y].HasTile || Main.tile[n.X, n.Y].LiquidAmount > 0 || !seen.Add(n)) continue;
                q.Enqueue((n, d + 1));
            }
        }
        return null;
    }

    /// <summary>A cell a tile can go into: a tile on one of its four sides, or a wall behind it.</summary>
    private static bool Anchored(Point c)
    {
        if (Main.tile[c.X, c.Y].WallType > 0) return true;
        foreach ((int dx, int dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            if (Main.tile[c.X + dx, c.Y + dy].HasTile && !Main.tile[c.X + dx, c.Y + dy].IsActuated) return true;
        return false;
    }

    private bool extendLogged;
    private int standCloser, standCloserFor = int.MinValue;

    /// <summary>
    /// Both of the hell house's doors shut once the pilot is 3+ columns off them, in every phase of the row step (the
    /// headless right click: WorldGen.CloseDoor): the Guide out of the house dies in the row's lava and the Wall comes
    /// early (f5-f9: 14; f10b with the front door only and only while laying: 4, "Guide dead").
    /// </summary>
    private void ShutHouseDoors(Player p)
    {
        if (!inHell || Tick % 30 != 0 || HellHouseTask.House is not Point h) return;
        foreach (int dx in new[] { h.X, h.X + 9 })
        {
            int top = h.Y - 3;
            if (Main.tile[dx, top].HasTile && Main.tile[dx, top].TileType == TileID.OpenDoor && Math.Abs(p.Center.X / 16f - (dx + 0.5f)) > 3f)
                WorldGen.CloseDoor(dx, top);
        }
    }

    /// <summary>
    /// Route flag fast_lay: the dirt row in hell laid walking (the WR: ~120 tiles in ~57 s while moving, 2 hits): the next
    /// cell placed as soon as it is in reach without a stop, the body walking on while that cell is 2+ ahead; the stand
    /// points only where that does not reach (a gap, a block over the row). br bench: 54-1136 s for 180 cells, 103 deaths
    /// in 147 tries, most before the first cell.
    /// </summary>
    internal static bool FastLay;
    /// <summary>
    /// Route flag thick_bridge: two more rows under the laid row, walking back to its start (where the house goes). The
    /// Wall's floor is the 15th solid or liquid cell its ~6 columns meet going down (NPC AI style 27), so one row of dirt
    /// is passed through and the mouth rides at the open cavern's middle (bf_s55_9_2: the bridge at 1009, the mouth at
    /// 1041-1045, 0 sticks thrown in 4 fights); three rows (18) are its floor, the mouth then between it and the ceiling.
    /// </summary>
    internal static bool ThickBridge;
    private int thickTick0, thickPlaced;

    private void Thicken(Player p)
    {
        if (Tick - thickTick0 > 60 * 240) { note = $"thicken gave up after 240 s, {thickPlaced} placed"; phase = Phase.Done; return; }
        int block = Bag.FindBlock(p);
        if (block < 0) { note = $"thicken: out of blocks, {thickPlaced} placed"; phase = Phase.Done; return; }
        // The nearest empty under-cell in reach (row + 1, then row + 2 under it), any column of the row.
        int px = (int)(p.Center.X / 16f);
        for (int dx = -5; dx <= 5; dx++)
        {
            int x = px + dx;
            if (x < Plan.X0 || x > Plan.X1) continue;
            int row = Plan.RowAt(x);
            if (!Navigator.SolidTile(x, row)) continue;
            if (Plan.Thick != null && x - Plan.X0 < Plan.Thick.Length && !Plan.Thick[x - Plan.X0]) continue;
            for (int y = row + 1; y <= row + 2; y++)
            {
                if (Navigator.SolidTile(x, y)) continue;
                var c = new Point(x, y);
                if (!Navigator.InReach(p, c) || !Anchored(c)) break;
                UseAt(p, block, c);
                if (p.itemAnimation == 0) thickPlaced++;
                return;
            }
        }
        // Nothing left in reach: on toward the start; there, done.
        float toStart = (Origin + 0.5f - p.Center.X / 16f) * Dir;
        if (toStart > -1.5f)
        {
            Brake(p);
            float secs = (Tick - thickTick0) / 60f;
            Console.WriteLine($"[BossPilot] row thickened: {thickPlaced} placed in {secs:F0} s");
            phase = Phase.Done;
            return;
        }
        p.controlRight = Dir < 0;
        p.controlLeft = Dir > 0;
    }
    private int extendTick0 = -1, mineTicks;
    private readonly System.Collections.Generic.HashSet<int> minedCols = [];

    private void Extend(Player p)
    {
        if (extendTick0 < 0) extendTick0 = Tick;
        if (sectionFrom < 0) sectionFrom = Laid;
        // The front door shut behind the pilot (the headless right click: WorldGen.CloseDoor), so the Guide stays in:
        // out of the open door onto the row he dies in its lava and the Wall comes before the step that summons it
        // (f5-f9: 14 Hungry / Wall deaths in w_row and w_hell, before w_guide).

        if (!extendLogged)
        {
            extendLogged = true;
            var buffs = string.Join(",", Enumerable.Range(0, Player.MaxBuffs).Where(i => p.buffType[i] > 0).Select(i => BuffID.Search.GetName(p.buffType[i])));
            Nav.Log?.Invoke($"laying from {Origin} at row {Plan.Row}, pilot {p.Center / 16f}, buffs [{buffs}], fireWalk {p.fireWalk}, lavaImmune {p.lavaImmune}\n{Navigator.Dump(Origin, Plan.Row - 1, 12, 6)}");
        }
        // Knocked off the row, or arrived at a row end other than the expected: get back on first.
        if (!OnRow(p) && Navigator.Grounded(p) && ++offRow > 120)
        {
            offRow = 0;
            if (++regoes > 8)
            {
                Result = "fail: keeps falling off the row";
                return;
            }
            GoToRow();
            return;
        }
        int end = End;
        if (RowHouse && OpenDoors(p)) return;
        while ((Dir > 0 ? nextX <= end : nextX >= end) && (IsRow(nextX, Plan.RowAt(nextX)) || left.Contains(new Point(nextX, Plan.RowAt(nextX)))) && (HeadClear(nextX) || HouseCol(nextX)))
        {
            nextX += Dir;
            placeTicks = 0;
            phaseTicks = 0;
        }
        if (Dir > 0 ? nextX > end : nextX < end)
        {
            // The row house stands on the behind side: its long side is the row (wb5_s47: 279 cells laid, then every
            // attempt died going out the back door for the behind cells); the doll goes off the house's side as laid.
            // Fast lay (the WR's bridge on trip 1): no behind pass, the hell house goes on that side after.
            if (pass == 0 && !RowHouse && !(FastLay && dirt && inHell))
            {
                pass = 1;
                nextX = Origin + Dir;
                return;
            }
            if (extendTick0 >= 0)
            {
                float secs = (Tick - extendTick0) / 60f;
                Nav.Log?.Invoke($"laid: {placed} placed, {mined} mined over {Math.Abs(end - Origin)} cells in {secs:F0} s ({Math.Abs(end - Origin) / Math.Max(1f, secs):F2} cells/s), fast {FastLay}");
                Console.WriteLine($"[BossPilot] row laid: {placed} placed, {mined} mined, {Math.Abs(end - Origin)} cells in {secs:F0} s ({Math.Abs(end - Origin) / Math.Max(1f, secs):F2}/s), fast {FastLay}, life {p.statLife}/{p.statLifeMax2}");
                int cols = Math.Abs(end - Origin), mc = minedCols.Count;
                float ms = mineTicks / 60f, os = Math.Max(0.1f, secs - ms);
                Console.WriteLine($"[BossPilot] row laid split: open {cols - mc} cells in {os:F0} s ({(cols - mc) / os:F2}/s), mined {mc} cells in {ms:F0} s ({mc / Math.Max(0.1f, ms):F2}/s)");
            }
            phase = ThickBridge && FastLay && dirt && inHell ? Phase.Thicken : Phase.Done;
            thickTick0 = Tick;
            return;
        }
        // Clear the body's way at the next column (rows above the row), and whatever non-block stands in
        // the row cell itself (a torch or a chair of a ruined house).
        int rowHere = Plan.RowAt(nextX);
        bool farBlock = false;
        for (int y = rowHere - Clear; y <= rowHere; y++)
        {
            var c = new Point(nextX, y);
            Tile t = Main.tile[c.X, c.Y];
            if (!t.HasTile || y == rowHere && IsRow(c.X, c.Y) || left.Contains(c)) continue;
            if (y < rowHere && !Hard(c.X, c.Y) && (y < rowHere - 3 || !Main.tileCut[t.TileType] && !Main.tileFrameImportant[t.TileType])) continue;
            // In hell Hellstone stays (the pick cannot cut it, it leaves lava when mined, and it burns on touch): over the
            // body's rows it only takes headroom; in them the row cannot pass here. Lava beside a cell is sealed below.
            if (inHell && t.TileType == TileID.Hellstone)
            {
                if (y < rowHere - 3)
                {
                    left.Add(c);
                    note = $"left Hellstone at {c.X},{c.Y}";
                    continue;
                }
                Result = $"fail: hellstone at {c.X},{c.Y} in the row's way";
                return;
            }
            if (!Navigator.InReach(p, c, Navigator.PickBoost(p)))
            {
                // Over the body's rows and out of reach from beside the cell (f14 s308: a block 7-8 rows over the box roof's
                // row, "walking the row stopped: timeout" at the same column on 6 of 10 runs, on every try, from every stand):
                // it only takes headroom, as Hellstone does.
                if (y < rowHere - 3 && Math.Abs(p.Center.X / 16f - (c.X + 0.5f)) < 2.5f)
                {
                    left.Add(c);
                    note = $"left a {TileID.Search.GetName(t.TileType)} out of reach at {c.X},{c.Y}";
                    continue;
                }
                farBlock = true;
                break;
            }
            // A chest in the way, or on a block in the way: emptied first (then it breaks like any object).
            foreach (Point d in new[] { c, new Point(c.X, c.Y - 1) })
            {
                Tile dt = Main.tile[d.X, d.Y];
                if (dt.HasTile && dt.TileType is TileID.Containers or TileID.Containers2 && Navigator.InReach(p, d, Navigator.PickBoost(p)) && LootChest(p, d.X, d.Y))
                {
                    Brake(p);
                    return;
                }
            }
            // A block that something stands on or hangs from (WorldGen.CanKillTile): that object first.
            Point hit = c;
            if (Hard(c.X, c.Y) && !WorldGen.CanKillTile(c.X, c.Y))
                foreach (Point d in new[] { new Point(c.X, c.Y - 1), new Point(c.X, c.Y + 1) })
                {
                    Tile dt = Main.tile[d.X, d.Y];
                    if (dt.HasTile && Main.tileFrameImportant[dt.TileType] && !left.Contains(d) && Navigator.InReach(p, d, Navigator.PickBoost(p)))
                    {
                        hit = d;
                        break;
                    }
                }
            // Cover first (the dirt row in hell): lava touching the cell to be mined comes out onto the pilot when it
            // goes ("other 2" deaths at the row's first cells); a block placed into that lava seals it.
            if (dirt && inHell)
                foreach (Point n in new[] { new Point(hit.X + Dir, hit.Y), new Point(hit.X, hit.Y - 1), new Point(hit.X, hit.Y + 1) })
                {
                    Tile lt = Main.tile[n.X, n.Y];
                    if (lt.HasTile || lt.LiquidAmount == 0 || lt.LiquidType != LiquidID.Lava) continue;
                    int seal = Bag.FindBlock(p);
                    if (seal < 0 || !Navigator.InReach(p, n)) break;
                    Brake(p);
                    UseAt(p, seal, n);
                    return;
                }
            Brake(p);
            // Trees (ash trees grow in the underworld) fall to the axe, not the pickaxe.
            Tile ht = Main.tile[hit.X, hit.Y];
            int axe = Bag.Find(p, it => it.axe > 0);
            UseAt(p, ht.HasTile && Main.tileAxe[ht.TileType] && axe >= 0 ? axe : Kit.PickSlot, hit);
            if (++placeTicks > 600)
            {
                // An object that will not break (a chest with something in it): the body walks through it,
                // and in the row cell it leaves a one-tile gap that the run steps over. A block that will not
                // go over the body's rows only takes away some headroom there.
                if (!Hard(c.X, c.Y) || y < rowHere - 3)
                {
                    left.Add(c);
                    if (hit != c) left.Add(hit);
                    note = $"left a {TileID.Search.GetName(t.TileType)} at {c.X},{c.Y}";
                    placeTicks = 0;
                }
                else Result = $"fail: {TileID.Search.GetName(t.TileType)} at {c.X},{c.Y} stays in the way";
            }
            if (placeTicks == 1) mined++;
            mineTicks++;
            minedCols.Add(nextX);
            return;
        }
        int slot = dirt ? Bag.FindBlock(p) : Bag.Find(p, IsPlatformItem);
        if (slot < 0)
        {
            Result = $"fail: {(dirt ? "dirt" : "platforms")} ran out at x {nextX}";
            return;
        }
        var cell = new Point(nextX, rowHere);
        // Fast lay: walking, the next cell placed the moment it is in reach (no Brake, no stand point 4 back).
        if (FastLay && dirt && inHell && !farBlock && Navigator.Grounded(p) && !IsRow(cell.X, cell.Y) && placeTicks < 90)
        {
            float ahead = (cell.X + 0.5f - p.Center.X / 16f) * Dir;
            bool walk = ahead >= 2.2f;
            if (walk) { p.controlRight = Dir > 0; p.controlLeft = Dir < 0; }
            else Brake(p);
            bool body = p.Hitbox.Intersects(new Rectangle(cell.X * 16, cell.Y * 16, 16, 16));
            if (Navigator.InReach(p, cell) && !body && Anchored(cell))
            {
                UseAt(p, slot, cell);
                if (++placeTicks == 1) placed++;
                return;
            }
            if (walk) return;
        }
        // A laid cell with something over it out of reach: walk closer (nothing to place).
        if (!farBlock && Navigator.Grounded(p) && Navigator.InReach(p, cell) && !IsRow(cell.X, cell.Y))
        {
            // A tile does not go into the pilot's own body: back off first.
            if (p.Hitbox.Intersects(new Rectangle(cell.X * 16, cell.Y * 16, 16, 16)))
            {
                p.controlLeft = Dir > 0;
                p.controlRight = Dir < 0;
                return;
            }
            // Nor into a cell with nothing beside it (no tile on a side, no wall behind: WorldGen.PlaceTile's anchor rule).
            // A stepped row one row down from the house's floor has its first cell floating (rw0/rw1_3_s55_9: "did not take
            // (tile -, liquid 0)" on 10 of 10 tries): a block behind it or over it first, whichever has an anchor.
            // Two rows down (rw2_3_s308_2: 1835,1058 under the floor at 1056), neither is: the nearest empty anchored cell
            // within 4 of it, in reach, the chain grown one block a time toward it.
            if (!Anchored(cell) && AnchorFor(p, cell) is Point a && Bag.FindBlock(p) is int ab && ab >= 0)
            {
                Brake(p);
                UseAt(p, ab, a);
                return;
            }
            // In the navigator's reach but past the game's for a block (rg2_f5_s308_1/2: 4.2 tiles from the cell, anchored
            // beside the house's floor, 260 ticks of "did not take" on every try): a step toward it after a second.
            if (placeTicks > 60 && placeTicks < 200 && Math.Abs(p.Center.X / 16f - (cell.X + 0.5f)) > 2.5f)
            {
                p.controlRight = Dir > 0;
                p.controlLeft = Dir < 0;
                placeTicks++;
                return;
            }
            Brake(p);
            if (UnderFire(p)) return;
            // A platform that will not go in (liquid, an odd tile): a plain block serves as the row too.
            int block = Bag.FindBlock(p);
            UseAt(p, placeTicks > 120 && block >= 0 ? block : slot, cell);
            if (++placeTicks > 260)
            {
                Tile c = Main.tile[cell.X, cell.Y];
                Result = $"fail: platform at {cell} did not take (tile {(c.HasTile ? TileID.Search.GetName(c.TileType) : "-")}, liquid {c.LiquidAmount} {(c.LiquidType == LiquidID.Lava ? "lava" : "")})";
                note = Navigator.Dump(cell.X, cell.Y, 10, 6);
            }
            else if (placeTicks == 1) placed++;
            return;
        }
        // A block over the row out of the pick's reach from 4 back (a copper pick reaches one tile less): 2 back
        // (rf1_r47_2: idle 6 min at x 2245 under a 6-high column at 2249, "walking the row stopped: timeout").
        // Arrived 4 back with the cell still out of reach (rg0_3_s308_6: at 1992.6 for 1997, 4.4 tiles, "arrived" until
        // the walk timed out on 10 of 10 tries): the stand moves a cell closer each time, down to 1 back.
        if (standCloserFor != nextX) { standCloserFor = nextX; standCloser = 0; }
        if (Nav.Arrived && Navigator.Grounded(p) && standCloser < 3 && Nav.Goal is BoxGoal sg && Math.Abs(p.Center.X / 16f - (sg.X0 + 1)) < 1.5f) standCloser++;
        int stand = nextX - Dir * Math.Max(1, (farBlock ? 2 : 4) - standCloser);
        if (Nav.Goal is not BoxGoal b || b.X0 != stand - 1)
            Nav.SetGoal(new BoxGoal(stand - 1, Plan.RowAt(stand) - 1, stand - 1, Plan.RowAt(stand) - 1));
        Nav.Control(p);
        if (phaseTicks % 600 == 1)
            Nav.Log?.Invoke($"lay walk: next {nextX},{rowHere} stand {stand} pilot {p.Center.X / 16f:F1},{(p.position.Y + p.height) / 16f:F1} farBlock {farBlock} grounded {Navigator.Grounded(p)} inReach {Navigator.InReach(p, cell)} isRow {IsRow(cell.X, cell.Y)} arrived {Nav.Arrived} goal {Nav.Goal} failure {Nav.Failure}\n{Navigator.Dump(nextX, rowHere, 8, 5)}");
        if (Nav.Failure != null || phaseTicks > 1800)
        {
            if (++regoes > 8) Result = $"fail: walking the row stopped at x {nextX}: {Nav.Failure ?? "timeout"}";
            else GoToRow();
        }
    }

    private int offRow;
    private int fireTicks;

    /// <summary>
    /// In hell, a hostile coming (contact predicted within 1 s, or an NPC within 12 tiles): no block goes in. The
    /// pilot stands on what it has, and the combat layer, seeing it stand, fights first (wofr2/wb0: knocked off a
    /// pillar jump or the row's edge into the lava). At most 10 s in a row, then 3 s of building, so a hell that
    /// never empties does not stop the row.
    /// </summary>
    private bool UnderFire(Player p)
    {
        if (!inHell || Nav.Threats == null) return false;
        bool fire = false;
        foreach (Threat t in Nav.Threats.All)
            if (t.Contact <= 60 || t.Npc >= 0 && Vector2.Distance(Main.npc[t.Npc].Center, p.Center) < 12f * 16f) fire = true;
        if (!fire) fireTicks = 0;
        else if (++fireTicks > 600)
        {
            if (fireTicks > 780) fireTicks = 0;
            return false;
        }
        return fire;
    }

    /// <summary>No block in the rows over the row cell at x (up to the headroom), other than one left standing.</summary>
    private bool HeadClear(int x)
    {
        int row = Plan.RowAt(x);
        for (int y = row - Clear; y < row; y++)
            if (Hard(x, y) && !left.Contains(new Point(x, y))) return false;
        return true;
    }
    private readonly System.Collections.Generic.HashSet<Point> left = [];

    public override bool UsesItem => phase is Phase.Extend or Phase.Go;
    // On the dirt row in hell the pilot dodges (Burning Spheres were rf2's top cause, 943 of ~4000 damage, most at a pilot
    // standing to lay a cell); the evasive search keeps off lava and lands on the laid row.
    public override bool HoldStill => phase == Phase.Extend && !(dirt && inHell);
    /// <summary>The trace's mode: the step's own phase (leaving the hell house, pillaring, laying) and the navigator's.</summary>
    public override string Mode => (phase == Phase.Go && dirt && inHell ? (!left0 && HellHouseTask.Door != null ? "leave:" : UseStair && !stairDone ? "stair:" : !digDone ? "dig:" : pillarX >= 0 ? "pillar:" : "go:")
        : phase == Phase.Extend ? $"lay{nextX}:" : phase + ":") + Nav.Mode;
    public override object Detail => Plan == null ? new { note, siting } : new { row = Plan.Row, span = new[] { Plan.X0, Plan.X1 }, start = Plan.Start, doll = Plan.ThrowX, shaft = shaftDepth, coils, pass, placed, mined, at = nextX, note, siting };
}

/// <summary>
/// Throws the Guide Voodoo Doll into the lava past the runway's far end, as a player does (the throw key,
/// Player.DropSelectedItem: the item leaves the hand toward the facing side); in lava it kills the Guide
/// and spawns the Wall of Flesh (Item.CheckLavaDeath -> NPC.SpawnWOF). Ends when the wall is there.
/// </summary>
internal sealed class DollTask(Func<RowPlan> plan) : Step
{
    private int throws, wait, rest, thrownAt = -1000, walkLimit, lavaX;

    /// <summary>Lava within 40 rows under the row at column x, nothing solid in between.</summary>
    internal static bool LavaUnder(int x, int row)
    {
        // 70 rows: a row at the house's level runs ~45 rows over the lava lakes (the doll falls the whole way).
        for (int y = row + 1; y < row + 70; y++)
        {
            Tile t = Main.tile[x, y];
            if (t.HasTile && Main.tileSolid[t.TileType] && !TileID.Sets.Platforms[t.TileType]) return false;
            if (t.LiquidAmount > 100 && t.LiquidType == LiquidID.Lava) return true;
        }
        return false;
    }
    private bool gap;

    public override void Start(Player p)
    {
        if (plan() == null) Result = "fail: no runway";
        else if (Bag.Count(p, ItemID.GuideVoodooDoll) == 0 && !Main.item.Any(i => i.active && i.type == ItemID.GuideVoodooDoll)) Result = "fail: no Guide Voodoo Doll";
    }

    private static bool Row(int x, int y) => Main.tile[x, y].HasTile && (TileID.Sets.Platforms[Main.tile[x, y].TileType] || Main.tileSolid[Main.tile[x, y].TileType]);

    public override void Control(Player p)
    {
        Tick++;
        if (Main.wofNPCIndex >= 0 || NPC.AnyNPCs(NPCID.WallofFlesh))
        {
            Result = "success";
            return;
        }
        RowPlan r = plan();
        int dirOut = r.ThrowX < r.Start ? -1 : 1;
        // Off the row's far end (as laid), the pilot one tile in from it facing out; when that throw falls
        // on ground instead of lava, a gap is opened in the row right over the lava column and the doll
        // goes down through it from four tiles in.
        int end = r.Start;
        while (Row(end + dirOut, r.RowAt(end + dirOut)) || Row(end + 2 * dirOut, r.RowAt(end + 2 * dirOut)) || Row(end + 3 * dirOut, r.RowAt(end + 3 * dirOut))) end += dirOut;
        if (!Row(end, r.RowAt(end))) end -= dirOut;
        // The walk there runs the runway's length: the time allowed with it.
        if (walkLimit == 0) walkLimit = 7200 + (int)Math.Abs(p.Center.X / 16f - end) * 10;
        // Lava moves (the hellstone dug around it, a flow): the column to throw over is the nearest one to
        // the far end that has lava under the row now, clear all the way down.
        if (gap && lavaX == 0)
        {
            lavaX = r.ThrowX;
            for (int k = 0; k < 80; k++)
            {
                int x = end + dirOut * 2 - dirOut * k;
                if (LavaUnder(x, r.RowAt(x)) && LavaUnder(x + 1, r.RowAt(x + 1)))
                {
                    lavaX = x;
                    break;
                }
            }
        }
        int throwX = gap ? lavaX : r.ThrowX;
        int standX = gap ? throwX - dirOut * 4 : end - dirOut;
        // A throw that fell short lies on the row: pick it up again.
        if (Bag.Count(p, ItemID.GuideVoodooDoll) == 0 && Tick - thrownAt > 150 && Collect(p, [ItemID.GuideVoodooDoll], p.Center, 40f)) return;
        if (Math.Abs(p.Center.X / 16f - standX) > 1.5f || !Navigator.Grounded(p))
        {
            if (Nav.Goal is not BoxGoal b || b.X0 != standX - 1) Nav.SetGoal(new BoxGoal(standX - 1, r.RowAt(standX) - 1, standX - 1, r.RowAt(standX) - 1));
            Nav.Control(p);
            if (Nav.Failure != null || Tick > walkLimit) Result = "fail: cannot reach the throw spot: " + (Nav.Failure ?? "timeout");
            return;
        }
        if (gap)
            for (int x = throwX - dirOut; x != throwX + dirOut * 2; x += dirOut)
                if (Row(x, r.RowAt(x)))
                {
                    Brake(p);
                    UseAt(p, Kit.PickSlot, new Point(x, r.RowAt(x)));
                    return;
                }
        // Face out: a tap of the direction key, then stand.
        if (p.direction != dirOut)
        {
            if (dirOut > 0) p.controlRight = true;
            else p.controlLeft = true;
            return;
        }
        Brake(p);
        int slot = Bag.Find(p, it => it.type == ItemID.GuideVoodooDoll);
        // The wall comes at once: start it with most of the life back (natural regeneration, a minute at most).
        if (slot >= 0 && p.statLife < p.statLifeMax2 * 0.85f && ++rest < 3600) return;
        if (slot < 0)
        {
            // Thrown: give it time to sink in; landed on ground: open the gap and go again.
            if (++wait > 300 && Main.wofNPCIndex < 0)
            {
                if (gap) Result = "fail: the doll did not reach the lava";
                gap = true;
                wait = 0;
            }
            return;
        }
        wait = 0;
        // Thrown and back in the hand (it landed on the row and was picked up again after its no-grab
        // delay): the gap over the lava instead.
        if (throws > 0 && !gap && Tick - thrownAt > 90)
        {
            gap = true;
            return;
        }
        slot = Bag.Hold(p, slot);
        if (p.inventory[p.selectedItem].type != ItemID.GuideVoodooDoll || p.itemAnimation > 0) return;
        p.controlThrow = p.releaseThrow && Tick % 10 == 0;
        if (!p.controlThrow) return;
        // The throw key's own handler (Player.DropItemCheck); if it ever stays in the hand, the same drop.
        thrownAt = Tick;
        if (++throws > 3) p.DropSelectedItem();
        if (throws > 30) Result = "fail: the doll would not leave the hand";
    }

    public override bool UsesItem => true;
    public override bool HoldStill => true;
    public override object Detail => new { throws, wait, gap };
}

/// <summary>
/// The dynamite Wall of Flesh's row in a run (the wof_row step): DynamiteWall.Search from the column the pilot came
/// down at, the row where the wall's own height rule (AI_027) puts its mouth 4-9 rows over it along the run, `length`
/// tiles toward the world center and `behind` tiles back. The back end is moved to two columns short of the lava
/// column nearest to it that a doll dropped off the end falls into (DollTask), so the wall comes from behind the
/// start: NPC.SpawnWOF puts it at the doll's column moved away from the center until no player is within 1200 px.
/// </summary>
internal static class WofRow
{
    public static RowPlan Last;
    public static string Siting;

    public static RowPlan Plan(Player p, int length = 160, int behind = 40)
    {
        Point from = HellHouseTask.House is Point hh ? new Point(hh.X + 5, hh.Y - 1) : new Point((int)(p.Center.X / 16f), (int)(p.Bottom.Y / 16f));
        var r = Common.Tactics.DynamiteWall.Search(from.X, Main.UnderworldLayer + 50, length, behind, buildCost: true, from: from,
            door: HellHouseTask.Door is (int dx, int top, int dout) && HellHouseTask.House is Point hf ? (dx, dout, hf.Y - 1) : null);
        return PlanFrom(r, length, behind);
    }

    /// <summary>The doll's lava behind a site's start and the row's span (the back end two columns short of it).</summary>
    public static RowPlan PlanFrom(Common.Tactics.DynamiteWall.RowSite r, int length, int behind)
    {
        int back = -r.Dir, lava = -1;
        for (int d = 8; d <= behind + 80; d++)
        {
            int x = r.Start + back * d;
            if (x < 60 || x > Main.maxTilesX - 60 || !DollTask.LavaUnder(x, r.Row) || !DollTask.LavaUnder(x + 1, r.Row)) continue;
            if (lava < 0 || Math.Abs(d - behind) < Math.Abs(Math.Abs(lava - r.Start) - behind)) lava = x;
        }
        Siting = $"row {r.Row} from {r.Start} running {(r.Dir > 0 ? "east" : "west")}, {r.Fit} of {(length + behind) / 4} sampled columns put the mouth 4-9 rows over it, {r.Dig.Count} cells over it to dig";
        if (lava < 0)
        {
            Siting += $"; no lava under the row within {behind + 80} columns back";
            Console.WriteLine("[BossPilot] wof row: " + Siting);
            return Last = null;
        }
        int backEnd = lava - back * 2, front = r.Start + r.Dir * length;
        Siting += $"; doll into the lava at {lava} ({Math.Abs(lava - r.Start)} back)";
        // The WR's way: the Guide, living in the hell house, dies in lava beside it (NPC.SpawnWOF from where he died,
        // moved away from the center until no player is within 75 tiles). From a pilot at the row's start the wall
        // then comes from behind it only if the house is not more than ~75 tiles ahead of the start along the run.
        if (HellHouseTask.House is Point h)
        {
            int ahead = (h.X - r.Start) * r.Dir;
            Siting += $"; hell house {ahead:+#;-#;0} tiles along the run from the start: a Guide death there puts the wall {(ahead < 75 ? "behind the start, as the row expects" : "ahead of the start (wrong side)")}";
        }
        Console.WriteLine("[BossPilot] wof row: " + Siting);
        int px0 = Math.Min(backEnd, front), px1 = Math.Max(backEnd, front);
        int[] heights = Common.Tactics.DynamiteWall.Profile(px0, px1, r.Start, r.Dir, r.Row, out int stepLay, out int flatLay);
        Siting += $"; stepped runway {stepLay} cells to lay (flat {flatLay}), rows {r.Row + heights.Min()}..{r.Row + heights.Max()}";
        Console.WriteLine("[BossPilot] wof row profile: " + Siting);
        return Last = new RowPlan { Row = r.Row, X0 = px0, X1 = px1, Start = r.Start, ThrowX = lava, Heights = heights };
    }

    /// <summary>The wof_row step: the row laid with dirt from the bag, 8 rows of headroom, from a pilot already down.</summary>
    /// <summary>Row cells laid (a block or platform at the row's height across its span).</summary>
    public static int LaidCells(RowPlan plan)
    {
        int n = 0;
        if (plan == null) return 0;
        for (int x = plan.X0; x <= plan.X1; x++)
        {
            int y = plan.RowAt(x);
            Tile t = Main.tile[x, y];
            if (t.HasTile && (TileID.Sets.Platforms[t.TileType] || Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType]) && t.TileType != TileID.HellstoneBrick) n++;
        }
        return n;
    }

    public static Step Task(Player p, int length = 160, RowPlan saved = null, int behind = 40)
    {
        // A row already under way (a reload from a rolling save, a retry): the same row, read off the world as laid.
        RowPlan plan = saved != null && saved.PierRow == 0 && saved.Row > Main.UnderworldLayer ? Last = saved : Plan(p, length, behind);
        return plan == null ? new FailStep("no Wall of Flesh row: " + Siting) : new HellBridgeTask(length, plan, 0, headroom: 8, dirt: true, inHell: true);
    }
}

/// <summary>A step that fails at once (a plan found nothing to do).</summary>
internal sealed class FailStep(string why) : Step
{
    public override void Start(Player p) => Result = "fail: " + why;
    public override void Control(Player p) { }
}

/// <summary>A route step whose tool is still being built (campaign_wr.json): logs what it stands for and succeeds.</summary>
internal sealed class StubStep(string name, string what) : Step
{
    public override void Start(Player p)
    {
        Console.WriteLine($"[BossPilot] campaign: stub {name}: {what} (no tool yet, skipped)");
        Result = "success";
    }

    public override void Control(Player p) { }
    public override object Detail => new { stub = what };
}

/// <summary>
/// The WR route's Wall of Flesh site, chosen up top (wof_site, before the hellevator): DynamiteWall.SearchFloor from the
/// spawn, the row on the underworld's floor; then a walk on the surface to the hellevator's column, three columns behind
/// the row's start (shifted up to 8 columns off lava on the way down), so its foot lands at the row's level.
/// </summary>
internal sealed class WofSiteTask(int length, bool here = false) : Step
{
    /// <summary>Blocks in the 2-wide shaft at column c, ground to the underworld line, the route's pickaxes do not cut.</summary>
    /// <summary>Pressure plates and Explosives within 3 columns of the 2-wide shaft at c, ground to the underworld line: a
    /// trap the descents set off (f23_s55_4/s55_9: 10 of 54 trip-2 deaths, "proj Explosives", falling past 2205,926).</summary>
    public static int Traps(int c)
    {
        int n = 0;
        for (int y = Landmarks.GroundY(c) - 2; y < Main.UnderworldLayer; y++)
            for (int x = c - 3; x <= c + 4; x++)
            {
                Tile t = Main.tile[x, y];
                if (t.HasTile && (t.TileType == TileID.PressurePlates || t.TileType == TileID.Explosives)) n++;
            }
        return n;
    }

    public static int Uncut(int c)
    {
        int hard = 0;
        for (int y = Landmarks.GroundY(c) - 2; y < Main.UnderworldLayer - 20; y++)
            for (int x = c; x <= c + 1; x++)
                if (Main.tile[x, y].HasTile && UncutTiles.Contains(Main.tile[x, y].TileType)) hard++;
        return hard;
    }

    /// <summary>Blocks the route's pickaxes do not cut (65%+ power: evil stone and ore, dungeon brick, obsidian, hellstone).</summary>
    private static readonly HashSet<int> UncutTiles = [TileID.Ebonstone, TileID.Crimstone, TileID.Demonite, TileID.Crimtane, TileID.Pearlstone,
        TileID.BlueDungeonBrick, TileID.GreenDungeonBrick, TileID.PinkDungeonBrick, TileID.Obsidian, TileID.Hellstone, TileID.Meteorite, TileID.LihzahrdBrick];

    public RowPlan Plan;
    private int column = -1, walkTicks;
    private string note;

    /// <summary>
    /// Mode `landing` (route w_shaft, before x_hellevator): the shaft's column chosen on the surface by the bridge its landing
    /// would carry (the WR's bridge at the landing's height, fight_kinematics.md): per candidate within 150 of the pilot,
    /// the landing (the first floor under the column in hell), a flat bridge there toward the center scored as hl_row does
    /// (cells to lay, body cells to mine, lava, the Wall's predicted mouth against the stick landings: DynamiteWall.Mouth),
    /// plus the surface walk and the shaft's uncut blocks. bf3: all three kills on the one state 12 rows off at most; the
    /// others 18-91 off, the bridge over a tall cavern.
    /// </summary>
    public bool ByLanding;
    public static string LandingNote;

    /// <summary>
    /// The best flat bridge from `start` toward `side` for a pilot landed at row `landing`: every row from 3 over it down to
    /// just over the lava sea (60 at most), each costed as the bridge it makes (a cell to lay 1, a body cell to mine 12 +
    /// its dig time, lava 200, the Wall's predicted mouth past 4 rows off the stick landings 30 a row, every 8th column) plus
    /// the way there from the landing (down: 15 a row, lava in the shaft 200 a cell to seal, its cells' dig time; up: 10 a
    /// row of pillar). Rows over the lava sea fit by themselves: the lava is the Wall's floor (liquid counts in its scan).
    /// </summary>
    /// <summary>The deepest bridge row under the landing (flags descent_10/20/30; 60 without: bs3, rows over the lava sea
    /// laid 3 of 18).</summary>
    internal static int MaxDescent = 60;
    /// <summary>Route flag bridge_roof: the bridge's height scored for its roofed first 60 cells.</summary>
    internal static bool Roof;
    /// <summary>Route flag bridge_rise: rows up to 25 over the landing too (hl_row pillars up to them), the mouth scored on the
    /// fight's first 60 cells (30 a row off past 4; past them 10). The natural fit (hq, f18 surface states, the landing found
    /// through the rock): s47 4 rows off 11 over the landing, s55 7 off 9 over it, where w_shaft's descents of 30 left 26-31.</summary>
    internal static int MaxRise = 3;
    /// <summary>Route flag hell_profile (bench only): w_shaft dumps, per column across the world, the landing row and the
    /// bridge rows (thin, and 5 thick) the Wall's natural mouth fits best, for siting offline.</summary>
    internal static bool Profile;

    private static void DumpProfile()
    {
        var line = new System.Text.StringBuilder();
        for (int c = 60; c <= Main.maxTilesX - 60; c += 2)
        {
            int y = Main.UnderworldLayer - 20;
            while (y < Main.maxTilesY - 20 && !Navigator.SolidTile(c, y) && !Navigator.SolidTile(c + 1, y) && Main.tile[c, y].LiquidAmount == 0) y++;
            bool lava = Main.tile[c, y].LiquidAmount > 0 && Main.tile[c, y].LiquidType == LiquidID.Lava;
            int b1 = 0, o1 = 999, b5 = 0, o5 = 999;
            for (int d = -15; d <= 60; d++)
            {
                int r = y + d;
                if (r >= Main.maxTilesY - 12) break;
                int f1 = Math.Abs(Common.Tactics.DynamiteWall.Mouth(c - 3, r) - (r - 6));
                int f5 = Math.Abs(Common.Tactics.DynamiteWall.Mouth(c - 3, r, 5) - (r - 6));
                if (f1 < o1 || f1 == o1 && Math.Abs(d) < Math.Abs(b1)) (o1, b1) = (f1, d);
                if (f5 < o5 || f5 == o5 && Math.Abs(d) < Math.Abs(b5)) (o5, b5) = (f5, d);
            }
            int f0 = Math.Abs(Common.Tactics.DynamiteWall.Mouth(c - 3, y) - (y - 6)), f05 = Math.Abs(Common.Tactics.DynamiteWall.Mouth(c - 3, y, 5) - (y - 6));
            line.Append($" {c},{y},{(lava ? 1 : 0)},{f0},{f05},{b1},{o1},{b5},{o5}");
            if (line.Length > 3000) { Console.WriteLine("[BossPilot] hellprof" + line); line.Clear(); }
        }
        if (line.Length > 0) Console.WriteLine("[BossPilot] hellprof" + line);
        // Sites: per column (every 3 within 900 of spawn), the landing under it (through the rock, then the first floor) and the
        // flat 180-cell runway toward the center at the row (UL+10..UL+60) fitting best over its first 60 cells, thin (the
        // row alone) and thick (rows r+2..r+4 solid too): row, max off, cells to lay, body cells to mine (r-3..r-1), lava.
        line.Clear();
        for (int c = Math.Max(60, Main.spawnTileX - 900); c <= Math.Min(Main.maxTilesX - 240, Main.spawnTileX + 900); c += 3)
        {
            int y = Main.UnderworldLayer - 20;
            while (y < Main.maxTilesY - 20 && Navigator.SolidTile(c, y)) y++;
            while (y < Main.maxTilesY - 20 && !Navigator.SolidTile(c, y) && !Navigator.SolidTile(c + 1, y) && Main.tile[c, y].LiquidAmount == 0) y++;
            int side = c >= Main.maxTilesX / 2 ? -1 : 1, st = c + side * 2;
            line.Append($" {c},{y}");
            for (int thick = 1; thick <= 5; thick += 4)
            {
                int br = 0, bo = 999, bl = 0, bm = 0, bv = 0;
                for (int r = Main.UnderworldLayer + 10; r <= Main.UnderworldLayer + 60; r++)
                {
                    int mo = 0;
                    for (int k = 0; k <= 60 && mo <= bo; k += 5)
                        mo = Math.Max(mo, Math.Abs(Common.Tactics.DynamiteWall.Mouth(st + side * k - 3, r, thick) - (r - 6)));
                    if (mo > bo || mo == bo && Math.Abs(r - y) >= Math.Abs(br - y)) continue;
                    int lay = 0, mine = 0, lava = 0;
                    for (int k = 0; k <= 180; k++)
                    {
                        int x = st + side * k;
                        if (!Navigator.SolidTile(x, r)) lay++;
                        for (int yy = r - 3; yy <= r; yy++)
                        {
                            Tile t = Main.tile[x, yy];
                            if (t.LiquidAmount > 0 && t.LiquidType == LiquidID.Lava) lava++;
                            if (yy < r && Navigator.SolidTile(x, yy)) mine++;
                        }
                    }
                    (br, bo, bl, bm, bv) = (r, mo, lay, mine, lava);
                }
                line.Append($",{br},{bo},{bl},{bm},{bv}");
            }
            if (line.Length > 3000) { Console.WriteLine("[BossPilot] hellsite" + line); line.Clear(); }
        }
        if (line.Length > 0) Console.WriteLine("[BossPilot] hellsite" + line);
        Console.WriteLine($"[BossPilot] hellprof end underworld {Main.UnderworldLayer} maxY {Main.maxTilesY} spawn {Main.spawnTileX} dungeon {Main.dungeonX}");
    }

    internal static (float cost, int row, int maxOff) BestBridge(int start, int side, int landing, int len, Miner miner)
    {
        float best = float.MaxValue; int br = landing, bo = 0;
        // Not over the Wall's ceiling clamp (UL+10): sp5 re-planned from a ledge in the rock to rows 946 and 969, 85-109 off.
        for (int r = MaxRise > 3 ? Math.Max(landing - MaxRise, Main.UnderworldLayer + 10) : landing - 3; r <= landing + MaxDescent; r++)
        {
            Tile s0 = Main.tile[start, r];
            if (s0.LiquidAmount > 0 && s0.LiquidType == LiquidID.Lava && !Navigator.SolidTile(start, r)) break;
            // A rise is a pillar climb in the open (flag bridge_rise: 60 a row, about a second each plus the exposure: a column
            // whose own landing fits within ~12 rows beats a 20-row climb; rh2's hl_row deaths came on climbs and the runs after them).
            float cost = r >= landing ? (r - landing) * 15f : (landing - r) * (MaxRise > 3 ? 60f : 10f);
            for (int y = landing; y < r; y++)
            {
                Tile t = Main.tile[start, y];
                if (t.LiquidAmount > 0 && t.LiquidType == LiquidID.Lava) cost += 200;
                else if (Navigator.SolidTile(start, y)) { int tk = miner.Ticks(start, y); cost += tk < 0 ? 400 : tk / 10f; }
            }
            int maxOff = 0;
            for (int k = 0; k <= len && cost < best; k++)
            {
                int x = start + side * k;
                Tile t = Main.tile[x, r];
                if (t.LiquidAmount > 0 && t.LiquidType == LiquidID.Lava && !Navigator.SolidTile(x, r)) cost += 200;
                else if (!Navigator.SolidTile(x, r)) cost += 1;
                for (int yy = r - 3; yy < r; yy++)
                {
                    if (!Navigator.SolidTile(x, yy)) { if (Main.tile[x, yy].LiquidAmount > 0 && Main.tile[x, yy].LiquidType == LiquidID.Lava) cost += 200; continue; }
                    if (Main.tile[x, yy].TileType == TileID.Hellstone) { cost += 400; continue; }
                    int tk = miner.Ticks(x, yy);
                    cost += tk < 0 ? 400 : 12 + tk / 10f;
                }
                if (k % 8 == 0)
                {
                    // Flag bridge_roof: the fight's first 60 cells with the bridge 5 thick and a 3-row roof at r-16..r-14
                    // (built by hl_thick and hl_roof); past them the bridge as it is, at a third of the weight.
                    bool roofed = Roof && k <= 60, fight = (Roof || MaxRise > 3) ? k <= 60 : true;
                    int off = Math.Abs((roofed ? Common.Tactics.DynamiteWall.Mouth(x - 3, r, 5, r - 16, 3) : Common.Tactics.DynamiteWall.Mouth(x - 3, r)) - (r - 6));
                    if (fight) maxOff = Math.Max(maxOff, off);
                    cost += Math.Max(0, off - 4) * (fight ? 30f : 10f);
                }
            }
            if (cost < best) { best = cost; br = r; bo = maxOff; }
        }
        return (best, br, bo);
    }

    /// <summary>The floor a shaft at columns c, c+1 lands on from row `from`: through the rock, then down the open air.</summary>
    internal static int Landing(int c, int from)
    {
        int y = from;
        while (y < Main.maxTilesY - 20 && Navigator.SolidTile(c, y)) y++;
        while (y < Main.maxTilesY - 20 && !Navigator.SolidTile(c, y) && !Navigator.SolidTile(c + 1, y) && Main.tile[c, y].LiquidAmount == 0) y++;
        return y;
    }

    private static (float cost, int landing, int row, int maxOff) ScoreColumn(int c, int len, Miner miner)
    {
        // Through the rock over the underworld first (the shaft's dig), then down the open air to the first floor: from a solid
        // row 980 the scan stopped at once, so most columns were scored from 980, 10-80 rows over where the pilot lands (hq).
        int y = Landing(c, Main.UnderworldLayer - 20);
        if (Main.tile[c, y].LiquidAmount > 0 && Main.tile[c, y].LiquidType == LiquidID.Lava) return (float.MaxValue, y, y, 0);
        int side = c >= Main.maxTilesX / 2 ? -1 : 1;
        var (cost, r, off) = BestBridge(c + side * 2, side, y, len, miner);
        // The hell house (on the row's start, its behind side: start - side*1..10) 12+ columns off the world's center, so the
        // Wall's side is the planned one (NPC.SpawnWOF steps from the Guide's death away from the center; rs: houses over the
        // center line had the Wall come from the row's own side).
        float houseMid = c + side * 2 - side * 5.5f;
        if (MaxRise > 3 && Math.Abs(houseMid - Main.maxTilesX / 2f) < 12) cost += 100000f;
        // Flag bridge_rise: the open drop from the rock over the underworld to the landing past 22 rows (fall damage from 25;
        // no Umbrella or Featherfall on the route, one double jump) at 200 a row: sp4, 14 "hl_dig (fall)" deaths, 50-70 row drops.
        if (MaxRise > 3)
        {
            int top = Main.UnderworldLayer - 20;
            while (top < y && Navigator.SolidTile(c, top)) top++;
            cost += Math.Max(0, y - top - 22) * 200f;
        }
        return (cost, y, r, off);
    }

    public override void Start(Player p)
    {
        if (ByLanding)
        {
            if (Profile) DumpProfile();
            var miner = new Miner(p, p.inventory[Kit.PickSlot]);
            int px = (int)(p.Center.X / 16f);
            float best = float.MaxValue; int bc = px, bl = 0, br = 0, bo = 0;
            var line = new System.Text.StringBuilder();
            for (int c = Math.Max(60, px - 150); c <= Math.Min(Main.maxTilesX - 60, px + 150); c += 3)
            {
                var (cost, landing, row, off) = ScoreColumn(c, length, miner);
                if (cost == float.MaxValue) continue;
                // The surface walk (2 a column) and the shaft's uncut blocks (the hellevator stalls on them: 300 each).
                cost += Math.Abs(c - px) * 2f + Uncut(c) * 300f + Traps(c) * 3000f;
                if ((c - px) % 30 == 0) line.Append($" {c}:{row - landing:+#;-#;0}/{off}/{cost:F0}");
                if (cost < best) { best = cost; bc = c; bl = landing; br = row; bo = off; }
            }
            column = bc;
            // The plan the shaft is dug for: the bridge's row at its chosen height, so hl_dig takes the hellevator's own
            // column on down to it (DigToRowTask: two wide, lava sealed) instead of hl_row digging and pillaring there from
            // the landing (bs1: 9 deaths, 3 timeouts, 4 stuck in 18 hl_row tries, descents of 27-54 rows).
            {
                int sd = bc >= Main.maxTilesX / 2 ? -1 : 1, st = bc + sd * 2;
                Plan = new RowPlan { Row = br, Start = st, X0 = Math.Min(st, st + sd * length), X1 = Math.Max(st, st + sd * length), ThrowX = st + sd * (length + 2), Shaft = bc };
                WofRow.Last = Plan;
            }
            // The fight's first 60 cells with the bridge 5 rows thick (r..r+4) and a 3-row roof at r-16..r-14 (the scans skip 7 rows
            // each side of the center: solid from c+8 and up from c-8 for a center at r-6): the floor
            // scan stops at the bridge (r+6), the ceiling scan at the roof (r-18), the mouth between at r-6.
            int roofOff = 0;
            {
                int sd = bc >= Main.maxTilesX / 2 ? -1 : 1, st = bc + sd * 2;
                for (int k = 0; k <= 60; k += 5) roofOff = Math.Max(roofOff, Math.Abs(Common.Tactics.DynamiteWall.Mouth(st + sd * k - 3, br, 5, br - 16, 3) - (br - 6)));
            }
            LandingNote = $"shaft at column {bc} ({bc - px:+#;-#;0} from the pilot), traps {Traps(bc)}, landing row {bl}, bridge row {br} ({br - bl:+#;-#;0}), mouth max {bo} rows off, cost {best:F0}; with the roof over the first 60: max {roofOff} off";
            note = LandingNote;
            Console.WriteLine($"[BossPilot] wof shaft by landing: {note}; samples (column:down/off/cost){line}");
            int g0 = Landmarks.GroundY(column);
            Nav.SetGoal(new BoxGoal(column - 1, g0 - 1, column + 1, g0 - 1));
            return;
        }
        // `here`: chosen in the underworld from where the navigating hellevator landed (within 150 columns either side),
        // with no shaft to plan: the hell house and the row then go there (the straight column reached hell on 0/24 runs).
        var r = here ? Common.Tactics.DynamiteWall.SearchFloor((int)(p.Center.X / 16f), length, 40, 150, shaftCheck: false, offCost: 2f)
            : Common.Tactics.DynamiteWall.SearchFloor(Main.spawnTileX, length);
        Plan = WofRow.PlanFrom(r, length, 40);
        if (Plan == null) { Result = "fail: no Wall of Flesh site: " + WofRow.Siting; return; }
        WofRow.Last = Plan;
        int lay = 0;
        for (int x = Plan.X0; x <= Plan.X1; x++) if (!Navigator.SolidTile(x, Plan.RowAt(x))) lay++;
        // The hell house goes on the row's start (HellHouseTask.RowSite: behind side, columns Start-side*1..10): the shaft
        // lands just outside its back door, so the pilot walks in from the shaft and out of the front door onto the row.
        int side = HellHouseTask.LongSide(Plan);
        // Lava-free from the underworld line to the row, and no block a pre-hardmode pickaxe cannot cut on the way
        // down (wrn18_s47: column 1725 went down a crimson chasm, the hellevator stalled at 287 and the dig at 525).
        // Up to 30 columns further behind; failing that, the column with the fewest such blocks.
        int bestHard = int.MaxValue, bestC = r.Start - side * 11 - (side > 0 ? 1 : 0);
        for (int k = 0; k <= 30 && column < 0; k++)
        {
            int c = r.Start - side * (11 + k) - (side > 0 ? 1 : 0);
            bool lava = false;
            for (int y = Main.UnderworldLayer - 20; y <= Plan.Row && !lava; y++)
                for (int x = c - 1; x <= c + 2 && !lava; x++)
                    lava = Main.tile[x, y].LiquidAmount > 0 && Main.tile[x, y].LiquidType == LiquidID.Lava;
            if (lava) continue;
            int hard = Uncut(c);
            if (hard == 0) column = c;
            else if (hard < bestHard) (bestHard, bestC) = (hard, c);
        }
        if (column < 0) column = bestC;
        Plan.Shaft = here ? 0 : column;
        if (here)
        {
            note = $"site row {Plan.Row} start {Plan.Start} span {Plan.X0}..{Plan.X1}, mouth fit {r.Fit}, {lay} cells to lay; from the landing at {Navigator.NodeOf(p)}";
            Console.WriteLine("[BossPilot] wof site: " + note + "; " + WofRow.Siting);
            Result = "success";
            return;
        }
        note = $"site row {Plan.Row} start {Plan.Start} span {Plan.X0}..{Plan.X1}, mouth fit {r.Fit}, {lay} cells to lay; hellevator at column {column}";
        Console.WriteLine("[BossPilot] wof site: " + note + "; " + WofRow.Siting);
        int g = Landmarks.GroundY(column);
        Nav.SetGoal(new BoxGoal(column - 1, g - 1, column + 1, g - 1));
    }

    public override void Control(Player p)
    {
        Tick++;
        walkTicks++;
        if (Nav.Arrived || Math.Abs(p.Center.X / 16f - (column + 0.5f)) < 1.5f && Navigator.Grounded(p) && p.Bottom.Y / 16f < Main.worldSurface + 5) { Result = "success"; return; }
        Nav.Control(p);
        if (Nav.Failure != null) Result = "fail: cannot walk to the hellevator's column: " + Nav.Failure;
    }

    public override object Detail => new { note, column, walk_s = Math.Round(walkTicks / 60.0, 1) };
}

/// <summary>
/// Straight down the shaft's planned column (RowPlan.Shaft, two columns wide, a row at a time) as a runner digs a
/// hellevator: to the underworld (`toHell`, the route's x_hellevator) or on to the Wall of Flesh row's level (w_dig).
/// Over a cave deeper than a safe fall the navigator takes the pilot down it within two columns of the shaft. Off the
/// column by more than 2 is a failure (wg1_s34: the navigating hellevator came down 78 columns off). Lava beside or under
/// the next cells is sealed with blocks (40 at most, then it stops above).
/// </summary>
internal sealed class DigToRowTask(Func<RowPlan> plan, bool toHell = false) : Step
{
    /// <summary>A fall that hurts starts past 25 tiles (Player.fallStart); 18 leaves room for a jump's height.</summary>
    private const int SafeFall = 18;
    private int ticks, c = -1, target, driftTicks, standTicks, top, busyTicks, descendTicks, alignTicks;
    private bool descending, realign;
    private float maxDrift;

    public override void Start(Player p)
    {
        RowPlan r = plan();
        if (r == null) { Result = "fail: no Wall of Flesh site"; return; }
        c = r.Shaft > 0 ? r.Shaft : (int)Math.Round(p.Center.X / 16f) - 1;
        target = toHell ? Math.Min(r.Row, Main.UnderworldLayer + 2) : r.Row;
        top = Landmarks.GroundY(c);
        Nav.Log?.Invoke($"shaft at columns {c},{c + 1} from {Navigator.NodeOf(p)} down to row {target}");
    }

    public override void Control(Player p)
    {
        Tick++;
        RowPlan r = plan();
        int feet = (int)Math.Round((p.position.Y + p.height) / 16f);
        float drift = p.Center.X / 16f - (c + 1);
        maxDrift = Math.Max(maxDrift, Math.Abs(drift));
        if (feet >= target && Navigator.Grounded(p)) { Result = "success"; note ??= $"at row {feet}, {drift:+0.0;-0.0} columns off the shaft"; return; }
        if (feet > deepest) { deepest = feet; deepestAt = ticks; }
        // The stall clock stops while the navigator works (a cave's way down, the walk back over the shaft).
        if (descending || realign) busyTicks++;
        if (++ticks > 54000 || ticks - deepestAt - busyTicks > 1200) { Result = $"fail: dug to row {feet} of {target} in {ticks / 60} s"; return; }
        if (ticks % 120 == 1)
        {
            Tile ua = Main.tile[c, feet], ub = Main.tile[c + 1, feet];
            Nav.Log?.Invoke($"dig at {c},{feet} (pilot {p.Center.X / 16f:F1}): grounded {Navigator.Grounded(p)} vy {p.velocity.Y:F2} under {(ua.HasTile ? ua.TileType : -1)}/{(ub.HasTile ? ub.TileType : -1)} held {p.HeldItem.Name} anim {p.itemAnimation}{(descending ? " descending" : "")}");
        }
        if (descending)
        {
            Nav.Control(p);
            if (Nav.Arrived && Navigator.Grounded(p)) { descending = false; Nav.Log?.Invoke($"down the cave to row {feet}, {drift:+0.0;-0.0} off"); }
            else if (Nav.Failure != null || ++descendTicks > 3600) Result = $"fail: no way down the cave under {c},{feet}: {Nav.Failure ?? "a minute"}";
            return;
        }
        if (!Navigator.Grounded(p)) return;
        // Above the column's ground (on a hill or an island over it: sa1_s15 dug from row 94 among Harpies) or more than
        // 2 columns off it (a fight's dodge out of a shallow shaft: sa1_s47): the navigator back onto the shaft's cells,
        // 15 s at most, then the step fails, logged.
        if (feet < top - 3 || Math.Abs(drift) > 2f)
        {
            int gy = feet < top - 3 ? top : feet;
            if (!realign || Nav.Goal is not BoxGoal bg || bg.Y0 != gy - 1)
            {
                realign = true;
                Nav.SetGoal(new BoxGoal(c, gy - 1, c + 1, gy - 1));
                Nav.Log?.Invoke($"back onto the shaft at {c},{gy} from {p.Center.X / 16f:F1},{feet} ({drift:+0.0;-0.0} off)");
            }
            Nav.Control(p);
            if (++driftTicks > (feet < top - 3 || ticks < 600 ? 10800 : 900) || Nav.Failure != null && driftTicks > 120) Result = $"fail: {drift:+0.0;-0.0} columns off the shaft at {c} (row {feet}): {Nav.Failure ?? "15 s"}";
            return;
        }
        realign = false;
        driftTicks = 0;
        // Centred within a quarter column: the body (1.25 columns) then stands on the two shaft cells only (sa1_s55: 0.4 off,
        // it stood on the next column's edge over the mined cells).
        // After a second of trying, 0.75 off will do (rh4_s47_1_2: 0.6 off in the hellevator's hole at row 1003, the shift
        // blocked, "dug to row 1003 of 1052" on both tries): the cells under the body are mined below either way.
        if (Math.Abs(drift) > (alignTicks > 60 ? 0.75f : 0.25f))
        {
            alignTicks++;
            if (drift > 0) p.controlLeft = true; else p.controlRight = true;
            return;
        }
        alignTicks = 0;
        Brake(p);
        // Lava the hellevator's opening let in (wrn15 seeds 15 and 34): a block into every lava cell beside or under the
        // next cells seals it (a placed tile takes the liquid's cell), then the dig goes on; after 12 seals it stops above.
        for (int x = c - 1; x <= c + 2; x++)
        for (int j = 0; j <= 2; j++)
        {
            var lc = new Point(x, feet + j);
            Tile lt = Main.tile[lc.X, lc.Y];
            if (lt.HasTile || lt.LiquidAmount == 0 || lt.LiquidType != LiquidID.Lava) continue;
            int block = Bag.FindBlock(p);
            // 40 (bs2: the bridge's row just over the lava sea, the shaft through its pockets: "dug to row 1020 of 1052" on 7)
            if (block < 0 || seals >= 40 || !Navigator.InReach(p, lc))
            {
                Result = "success";
                note = $"stopped above lava at row {lc.Y} ({seals} sealed, target {target})";
                return;
            }
            UseAt(p, block, lc);
            if (sealTicks++ % 20 == 0) seals++;
            return;
        }
        bool any = false;
        // The row the body stands on: the feet row, or the next one when the feet row's cells are already open (sa3_s55:
        // the feet rounded to 334 over mined cells, the body resting on 335 for a minute).
        int bx0 = Math.Min(c, (int)(p.position.X / 16f)), bx1 = Math.Max(c + 1, (int)((p.position.X + p.width - 1) / 16f));
        // A cobweb in the body's cells holds it up (sa2_s55: "grounded" at 334 over mined cells for a minute): cut.
        for (int x = bx0; x <= bx1; x++)
            for (int y = feet - 3; y <= feet; y++)
                if (Main.tile[x, y].HasTile && Main.tileCut[Main.tile[x, y].TileType])
                {
                    UseAt(p, Kit.PickSlot, new Point(x, y));
                    return;
                }
        if (!Enumerable.Range(bx0, bx1 - bx0 + 1).Any(xx => Main.tile[xx, feet].HasTile && !Main.tileCut[Main.tile[xx, feet].TileType])
            && Enumerable.Range(bx0, bx1 - bx0 + 1).Any(xx => Main.tile[xx, feet + 1].HasTile)) feet++;
        for (int x = bx0; x <= bx1; x++)
        {
            Tile t = Main.tile[x, feet];
            if (!t.HasTile) continue;
            any = true;
            if (t.TileType == TileID.Hellstone) { Result = "success"; note = $"stopped above hellstone at row {feet}"; return; }
            // The last floor cell over a cave deeper than a safe fall: the navigator takes the pilot down instead.
            bool last = Enumerable.Range(bx0, bx1 - bx0 + 1).Count(xx => Main.tile[xx, feet].HasTile) == 1;
            if (last) Nav.Log?.Invoke($"last cell {x},{feet}, bottom {p.Bottom.Y / 16f:F2}, gap {Gap(feet)}");
            if (last && Gap(feet) is int gap && gap > SafeFall)
            {
                int bottom = feet + gap + 1;
                Nav.SetGoal(new BoxGoal(c - 1, bottom - 1, c + 2, bottom - 1));
                descending = true;
                Nav.Log?.Invoke($"cave under {c},{feet}: {gap} rows deep, down by the navigator to row {bottom}");
                return;
            }
            UseAt(p, Kit.PickSlot, new Point(x, feet));
            return;
        }
        // Grounded on neither shaft cell (a platform or a slope's edge?): logged, and a drop through.
        if (!any && ++standTicks % 60 == 0)
        {
            Nav.Log?.Invoke($"standing over open shaft cells at {c},{feet}: {Navigator.Dump(c, feet, 4, 3)}");
            p.controlDown = true;
        }
    }

    /// <summary>Open rows under row `feet` in the shaft's columns (to the first solid tile or liquid, 80 at most).</summary>
    private int Gap(int feet)
    {
        int y = feet + 1;
        while (y < feet + 80 && !Navigator.SolidTile(c, y) && !Navigator.SolidTile(c + 1, y) && Main.tile[c, y].LiquidAmount == 0) y++;
        return y - feet - 1;
    }

    private int seals, sealTicks, deepest, deepestAt;
    private string note;

    public override string Mode => (descending ? "cave:" : "dig:") + Nav.Mode;
    public override bool UsesItem => !descending;
    public override object Detail => new { row = plan()?.Row, target, shaft = c, max_drift = Math.Round(maxDrift, 1), seconds = Math.Round(ticks / 60.0, 1), seals, note };
}
