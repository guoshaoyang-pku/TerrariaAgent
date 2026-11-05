using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Explore;

namespace BossPilot.Campaign;

/// <summary>
/// A house in the underworld as the run's spawn point (the WR's dirt box at the hellevator's foot, video 10:15
/// "Spawn point set!"), and the way between it and home. Kernel facts it rests on:
/// - A bed click stores the spawn point (Player.ChangeSpawn) only if Player.CheckSpawn passes: a bed at (x, y-1),
///   nothing solid in the 3x3 above (x-1..x+1, y-3..y-1), and WorldGen.StartRoomCheck from the bed: an enclosed
///   room of 60..maxRoomTiles cells (boundary cells count), every cell within 2 of a house wall or solid tile
///   both ways. No light, table, chair or door is needed for that (those are RoomNeeds, for town NPCs).
/// - Every spawn (death, Recall Potion, Magic Mirror, Save &amp; Exit) runs FindSpawn and CheckSpawn again
///   (Player.Spawn); a failing check sends the player to the world spawn for that one spawn, but the stored
///   point stays (only a second click on the same bed removes it).
/// So a hole in the house = the next recall goes home; the hole closed = the next recall comes here. The hole is
/// the doorway on the shaft's side (an open door does not unseal a room: CheckRoom keeps the hinge column, frameX
/// 0/54/72/126, as a boundary; a missing door does).
/// The room is also a valid town NPC room (torch, bench, chair, doors: the Guide can be moved in, the WR's
/// Guide-in-lava Wall of Flesh).
/// Modes (segment "target"): "build" (house, bed, spawn point set), "home" (take the door out, recall: lands at
/// the world spawn), "back" (walk back in through the doorway and hang the door again: the next recall comes
/// here), "arm" (hang the door only, already there), "row" (build again on the Wall of Flesh row's start, as "build"
/// does when the row is known: a bench from a checkpoint whose house went up elsewhere).
/// On the row (RowSide): the house stands on the row's level on its behind side (the side the wall comes from),
/// its front door one cell from the row's start, so the pilot walks out of that door onto the row; the back door is the
/// hellevator's side, the way in from the shaft.
/// </summary>
internal sealed class HellHouseTask(string mode, Func<RowPlan> row = null) : Step
{
    public const string Label = "hell_house";
    private enum Phase { Site, Shell, Craft, Unshell, Build, Spawn, Vent, Recall, Walk, Plug, Done }
    private Phase phase;
    private TaskExec sub;
    /// <summary>w_down and w_hell walk in a sub-task: road_mpc saw no search in either (f27/f28: 233 hits, 0 searches).</summary>
    public override Navigator WalkNav => sub is { Result: null } ? sub.WalkNav : Nav;
    private readonly List<(int item, int count)> needs = [];
    private int x0 = -1, f, phaseTicks, wallItem, walks, descents, toRow, blockTicks, doorTicks;
    private bool ventByDoor;
    private Point spawn = new(-1, -1);
    private Vector2 recallFrom;
    private string note;
    private readonly List<object> log = [];

    /// <summary>The built house (x0, floor row) from HouseTask.Planned, kept across checkpoints.</summary>
    public static Point? House => HouseTask.Planned.TryGetValue(Label, out int[] h) && h is { Length: 3 } ? new Point(h[0], h[1]) : null;

    /// <summary>
    /// The house on the row's start (0: elsewhere): the way its front door faces, the row's long side. Kept across
    /// checkpoints (ResumeState.HellRowSide).
    /// </summary>
    public static int RowSide;

    /// <summary>
    /// Route flag no_bed (route budget, stage 9 option B): the house is the Guide's room only. No Bed, no spawn point here:
    /// "home" is the recall alone (with no stored spawn it lands at the world spawn, so nothing is vented), "back" a walk in.
    /// </summary>
    public static bool NoBed;

    /// <summary>The door column on the hellevator's side (the shaft is dug from the spawn column): the way in and out.
    /// On the row: the back door.</summary>
    // The way in and out from the shaft (vented by `home`, walked back through by `back`): on the WR's bridge (flag fast_lay:
    // the bridge laid from the landing first, the house on its start) the shaft is on the row's side, so it is the front
    // door (bf bench: 8 of 16 w_hell "to the back door: no path", the back door on the far side of the house).
    private int DoorX => RowSide != 0 ? (HellBridgeTask.FastLay ? (RowSide > 0 ? x0 + 9 : x0) : RowSide > 0 ? x0 : x0 + 9)
        : Main.spawnTileX < x0 + 5 ? x0 : x0 + 9;

    /// <summary>Where the pilot stands inside, away from the door.</summary>
    private int InsideX => DoorX == x0 ? x0 + 6 : x0 + 3;

    /// <summary>Where the pilot mines the door from: a copper pickaxe (tileBoost -1) does not reach it from InsideX (wrn11 seed 34).</summary>
    private int VentX => DoorX == x0 ? x0 + 4 : x0 + 5;

    public override void Start(Player p)
    {
        if (House is Point h) (x0, f) = (h.X, h.Y);
        switch (mode)
        {
            case "row":
                x0 = f = -1;
                HouseTask.Planned.Remove(Label);
                RowSide = 0;
                Set(Phase.Site);
                break;
            case "build":
                if (x0 >= 0 && BedSpawn() is Point s && p.SpawnX == s.X && p.SpawnY == s.Y && Player.CheckSpawn(s.X, s.Y))
                {
                    Result = "success";
                    note = "already built, spawn point set";
                    return;
                }
                // A site kept from an earlier attempt whose natural walls cannot be smashed (one chosen before the
                // check existed, wrn12 seed 55) is searched again.
                if (x0 >= 0 && NaturalWalls(x0, f) < 0)
                {
                    x0 = f = -1;
                    HouseTask.Planned.Remove(Label);
                }
                Set(x0 >= 0 ? Phase.Craft : Phase.Site);
                break;
            case "down":
                // Down the hellevator and to the row's start only (route step hl_down, before hl_row lays the bridge from
                // the landing): Site's descent and walk, no house (fl1: hl_row from the shaft's top dug a second shaft
                // 700 rows at the row's start, 0 cells laid on 38 of 40 tries).
                downOnly = true;
                Set(Phase.Site);
                break;
            case "home":
                if (x0 < 0) { Result = "fail: no hell house"; return; }
                recallFrom = p.Center;
                Set(NoBed ? Phase.Recall : Phase.Vent);
                break;
            case "back":
            case "arm":
                if (x0 < 0) { Result = "fail: no hell house"; return; }
                Set(mode == "arm" ? Phase.Plug : Phase.Walk);
                break;
            default:
                Result = $"fail: unknown hell_house mode {mode}";
                break;
        }
    }

    private void Set(Phase ph)
    {
        phase = ph;
        phaseTicks = 0;
        sub = null;
    }

    private void Begin(TaskExec t, Player p)
    {
        sub = t;
        sub.Nav.Threats = Nav.Threats;
        sub.Nav.Log = Nav.Log;
        if (sub is Step st) st.Combat = Combat;
        sub.Start(p);
    }

    /// <summary>Runs the sub-task; true once it has a result (left in sub.Result).</summary>
    private bool RunSub(Player p)
    {
        if (sub.Result != null) return true;
        sub.Control(p);
        if (sub.Result != null && sub is Step st) Crafted.AddRange(st.Crafted);
        return sub.Result != null;
    }

    public override void Control(Player p)
    {
        Tick++;
        phaseTicks++;
        if (Result != null) return;
        switch (phase)
        {
            case Phase.Site:
                // The shaft's foot can sit a few rows above the underworld line (wrn13 seed 34: floor 999, and the
                // reload's walk back stood the pilot just above it): near it is enough, FindSite looks around the pilot.
                if (p.Center.Y / 16f < Main.UnderworldLayer - 40)
                {
                    // Above it (a reload's walk back from the world spawn stopped short: wrn14 seed 55): down the way the
                    // hellevator goes, with the sticks held (none: the navigator digs and walks), then site the house.
                    if (descents >= 2)
                    {
                        Result = "fail: not in the underworld";
                        return;
                    }
                    // No budget: the sticks in the bag are Skeletron's and the Wall's, and a second feed in a dug shaft blew the pilot up
                    // (f33: 4 of 7 trips ended in w_down, 219-229 from its own stick, six tries each).
                    if (sub == null) Begin(new HellevatorTask(0), p);
                    if (!RunSub(p)) return;
                    log.Add(new { descent = sub.Result });
                    descents++;
                    sub = null;
                    return;
                }
                var why = new Dictionary<string, int>();
                // Away from the row's start (a reload's walk back from the world spawn stopped at the shaft's top part:
                // wh1_s55 at 2169,961 for a row at 1052): walked there first, down the shaft, twice at most.
                if (!downOnly && row?.Invoke() is RowPlan far && toRow < 2 && (Math.Abs(p.Center.X / 16f - far.Start) > 80 || Math.Abs(p.Bottom.Y / 16f - far.Row) > 40))
                {
                    int side0 = LongSide(far), gx = far.Start - side0 * 5;
                    if (sub == null) Begin(TaskExec.Create(new ExploreTask { Type = "goto", X = gx, Y = far.Row - 1, Start = "continue" }), p);
                    if (!RunSub(p)) return;
                    log.Add(new { to_row = sub.Result, at = Navigator.NodeOf(p) });
                    toRow++;
                    sub = null;
                    return;
                }
                if (downOnly)
                {
                    Result = "success";
                    note = $"down at {Navigator.NodeOf(p)}";
                    return;
                }
                if (!BoxAtLanding && row?.Invoke() is RowPlan rp && RowSite(p, rp, out x0, out f, out int side, why))
                {
                    RowSide = side;
                    note = $"site {x0},{f} on the row's start {rp.Start}, front door toward {side}";
                    Set(ShellFirst ? Phase.Shell : Phase.Craft);
                    return;
                }
                if (mode == "row")
                {
                    Result = "fail: no house site on the row's start (" + string.Join(", ", why.Select(kv => $"{kv.Key} {kv.Value}")) + ")";
                    return;
                }
                RowSide = 0;
                if (row?.Invoke() != null) log.Add(new { row_site = string.Join(", ", why.Select(kv => $"{kv.Key} {kv.Value}")) });
                why.Clear();
                // On the row over the lava sea (wrn16/17 seed 15: no ground within 30 rows under the dig's foot): a ledge
                // higher up, 25 and then 50 rows over the pilot.
                if (!FindSite(p, out x0, out f, why) && !FindSite(p, out x0, out f, why, 25) && !FindSite(p, out x0, out f, why, 50))
                {
                    Result = "fail: no site for a house near the hellevator (" + string.Join(", ", why.Select(kv => $"{kv.Key} {kv.Value}")) + ")";
                    return;
                }
                note = $"site {x0},{f}";
                // At the landing (route flag box_at_landing, the WR's box): the front door toward the world's edge on the
                // pilot's side, where the Wall comes from (NPC.SpawnWOF: 75 tiles beyond the pilot, away from the center);
                // the short row runs out of it (w_row, flag short_row).
                if (BoxAtLanding)
                {
                    RowSide = p.Center.X / 16f >= Main.maxTilesX / 2 ? 1 : -1;
                    // Flag runway_center: the front door toward the center, the row out of it the retreat runway (the Wall
                    // comes from behind the box, 75 tiles off at 5.6 tiles/s: wf2, a 34-cell row toward it was reached at
                    // ~13 s with 4-5 sticks thrown, 0/20; the harness's l260 retreating wins 3/3).
                    if (RunwayCenter) RowSide = -RowSide;
                    note += $", at the landing, front door toward {RowSide}";
                }
                Set(ShellFirst ? Phase.Shell : Phase.Craft);
                return;
            case Phase.Shell:
                if (Shell(p)) Set(Phase.Craft);
                return;
            case Phase.Craft:
                Craft(p);
                return;
            case Phase.Unshell:
                if (Unshell(p)) Set(Phase.Build);
                return;
            case Phase.Build:
                if (sub == null) Begin(new HouseTask(1, Label, new Point(x0, f), wallItem, bed: !NoBed, chairLeft: RowSide < 0), p);
                if (!RunSub(p)) return;
                log.Add(new { house = sub.Result, detail = sub.Detail });
                // Skipped jobs (a door an NPC or the pilot stood in) are usually done on a second pass (wrn12 seed 34:
                // the segment's retry built it in 4 s).
                if (sub.Result != "success" && builds++ < 2)
                {
                    sub = null;
                    return;
                }
                if (sub.Result != "success")
                {
                    Result = "fail: house: " + sub.Result;
                    return;
                }
                if (NoBed)
                {
                    Result = "success";
                    note = $"house {x0},{f}, no bed";
                    return;
                }
                Set(Phase.Spawn);
                return;
            case Phase.Spawn:
                SetSpawn(p);
                return;
            case Phase.Vent:
                if (!MineVent(p)) return;
                recallFrom = p.Center;
                Set(Phase.Recall);
                return;
            case Phase.Recall:
                Recall(p);
                return;
            case Phase.Walk:
                if (!InHouse(p) && !BackDoorOpen(p)) return;
                if (!InHouse(p) && !Enter(p, "walking back")) return;
                if (NoBed) Result = "success";
                else Set(Phase.Plug);
                return;
            case Phase.Plug:
                Plug(p);
                return;
        }
    }

    /// <summary>The built house's door: column and top row (a door's placement origin), and which way is out. On the
    /// row: the front door, onto the row.</summary>
    /// <summary>
    /// Route flag run_side: the door the fight runs out of, on the house's side away from where the Wall comes (NPC.SpawnWOF
    /// steps from the Guide's death away from the world's center: the house right of the center, the Wall from the right).
    /// wi s47_7/s55_2: the house over the center line, the row ran toward the Wall, the run 17-31 tiles; the front door
    /// otherwise.
    /// </summary>
    public static bool RunSide;
    public static (int x, int top, int outDir)? FightDoor => House is not Point h ? null
        : !RunSide ? Door
        : h.X + 4.5f >= Main.maxTilesX / 2 ? (h.X, h.Y - 3, -1) : (h.X + 9, h.Y - 3, 1);

    public static (int x, int top, int outDir)? Door => House is not Point h ? null
        : RowSide != 0 ? (RowSide > 0 ? h.X + 9 : h.X, h.Y - 3, RowSide)
        : (Main.spawnTileX < h.X + 5 ? h.X : h.X + 9, h.Y - 3, Main.spawnTileX < h.X + 5 ? -1 : 1);

    /// <summary>
    /// Whether a house fits columns x0..x0+9 with its floor on row f: ground (a block at f..f+4: HouseTask fills dips
    /// and clears the rooms) under every column and just outside both ends (but `open`, the row's start cell, laid from
    /// the doorway), no liquid in the rooms or the row over them, nothing in the rooms the pickaxe cannot cut. Null when
    /// it fits, else why not.
    /// </summary>
    public static string HouseGround(int x0, int f, int open = -1)
    {
        // Two columns outside each end: the step out, and on the back side the hellevator's foot (WofSiteTask).
        for (int x = x0 - 2; x <= x0 + 11; x++)
        {
            if (x == open || open >= 0 && Math.Abs(x - open) == 1 && x != x0 && x != x0 + 9) continue;
            int y = f;
            while (y <= f + 4 && !(Main.tile[x, y].HasTile && Main.tileSolid[Main.tile[x, y].TileType] && !Main.tileSolidTop[Main.tile[x, y].TileType])) y++;
            if (y > f + 4) return $"row ground {x} (house {x0}..{x0 + 9}, row {f})";
        }
        for (int x = x0; x <= x0 + 9; x++)
            for (int y = f - 6; y <= f; y++)
            {
                Tile t = Main.tile[x, y];
                if (t.LiquidAmount > 0) return "row liquid";
                if (y < f && t.HasTile && t.TileType is TileID.Hellstone or TileID.Obsidian or TileID.ObsidianBrick or TileID.HellstoneBrick or TileID.Containers) return "row hard tiles";
            }
        return null;
    }

    /// <summary>The row's long side (the way the pilot runs): away from the end nearer its start.</summary>
    public static int LongSide(RowPlan r) => r.Start - r.X0 >= r.X1 - r.Start ? -1 : 1;

    /// <summary>
    /// The house on the row's start: on the behind side, its front door column one cell from the start (the start's
    /// cell the step out lands on), floor on the row's level (bumps of 2 mined, dips of 4 filled: HouseTask), ground
    /// outside both ends, no liquid or hard tiles in the rooms. The pilot within 80 columns.
    /// </summary>
    private static bool RowSite(Player p, RowPlan r, out int bx, out int bf, out int side, Dictionary<string, int> why)
    {
        void No(string k) => why[k] = why.GetValueOrDefault(k) + 1;
        side = LongSide(r);
        bf = r.Row;
        bx = -1;
        // Any height over the row: the hellevator's landing is often a ledge 40-60 rows up (f3_s55_2/7: the house went
        // up there, 37 rows over the row, and w_row found no way down: "could not step out of the hell house").
        if (Math.Abs(p.Center.X / 16f - r.Start) > 80) { No($"row far (pilot {(int)(p.Center.X / 16f)},{(int)(p.Bottom.Y / 16f)}, start {r.Start},{r.Row})"); return false; }
        // The start slides along the row (up to 40 columns either way, the nearest first) to where the house's ground
        // holds, as a runner puts the house where it fits: the row then starts at its front door.
        for (int k = 0; k <= 40; k++)
            foreach (int sgn in k == 0 ? new[] { 1 } : new[] { 1, -1 })
            {
                int start = r.Start + sgn * k;
                if (start - 12 < r.X0 - 40 || start + 12 > r.X1 + 40) continue;
                int door = start - side, x = side > 0 ? door - 9 : door;
                if (HouseGround(x, bf, start) is string bad) { No(bad); continue; }
                if (NaturalWalls(x, bf) < 0) { No("row natural wall"); continue; }
                bx = x;
                if (start != r.Start)
                {
                    why[$"start moved {r.Start}->{start}"] = 1;
                    r.Start = start;
                    if (side > 0) r.X0 = Math.Min(r.X0, start); else r.X1 = Math.Max(r.X1, start);
                }
                return true;
            }
        return false;
    }

    /// <summary>The pilot stands inside the built house (its bed spawn: where a reload or a death puts it).</summary>
    public static bool Inside(Player p) => House is Point h && p.Center.X / 16f > h.X + 0.5f && p.Center.X / 16f < h.X + 9.5f
        && p.Bottom.Y / 16f > h.Y - 4.5f && p.Bottom.Y / 16f < h.Y + 0.5f;

    private bool InHouse(Player p)
    {
        float tx = p.Center.X / 16f, ty = p.Bottom.Y / 16f;
        return tx > x0 + 0.5f && tx < x0 + 9.5f && ty > f - 4.5f && ty < f + 0.5f;
    }

    /// <summary>
    /// Ground near the hellevator's foot that one room fits on: the floor row is the highest ground under the 10
    /// columns and one each side, dips of up to 4 rows (HouseTask fills them), no liquid in or around the volume or
    /// the dips, no tiles the pickaxe cannot break (hellstone, obsidian, ruin bricks) in the rooms, clear of the
    /// shaft's columns, no natural background wall inside; the nearest, most even one. `why` counts the rejections.
    /// </summary>
    private static bool FindSite(Player p, out int bx, out int bf, Dictionary<string, int> why, int up = 0)
    {
        int px = (int)(p.Center.X / 16f), py = (int)(p.Bottom.Y / 16f) - up;
        float best = float.MaxValue;
        bx = bf = -1;
        void No(string r) => why[r] = why.GetValueOrDefault(r) + 1;
        for (int dx = -100; dx <= 100; dx++)
        {
            int s = px + dx;
            if (s + 9 >= px - 3 && s <= px + 3) continue;
            var gs = new List<int>();
            for (int x = s - 1; x <= s + 10; x++)
            {
                int g = Floor(x, py - 12, py + 30);
                if (g < 0) break;
                gs.Add(g);
            }
            if (gs.Count < 12) { No("no ground"); continue; }
            // The floor row: bumps of up to 2 rows are mined (HouseTask clears the rooms), dips of up to 4 filled.
            int m = Enumerable.Range(gs.Min(), 3).FirstOrDefault(r => gs.Max() - r <= 4, -1);
            if (m < 0) { No("uneven"); continue; }
            bool ok = true;
            for (int x = s - 2; x <= s + 11 && ok; x++)
            for (int y = m - 7; y <= m + 5 && ok; y++)
            {
                Tile t = Main.tile[x, y];
                if (t.LiquidAmount > 0) { ok = false; No("liquid"); }
                else if (x >= s && x <= s + 9 && y >= m - 5 && y < m && t.HasTile
                    && t.TileType is TileID.Hellstone or TileID.Obsidian or TileID.ObsidianBrick or TileID.HellstoneBrick or TileID.Containers)
                { ok = false; No("hard tiles"); }
            }
            if (!ok) continue;
            // A natural background wall takes no Dirt Wall over it and is no house wall (wrn11 seed 34: the room
            // check failed HoleInWallIsTooBig on the interior). A hammer smashes it, but only from an open side.
            int natural = NaturalWalls(s, m);
            if (natural < 0) { No("natural wall"); continue; }
            float score = gs.Sum(v => v - m) * 2f + Math.Abs(dx) + Math.Abs(m - py) * 2f + natural;
            if (score < best)
            {
                best = score;
                bx = s;
                bf = m;
            }
        }
        return bx >= 0;
    }

    /// <summary>Into the house: true once inside (a failure leaves Result).</summary>
    private bool Enter(Player p, string what)
    {
        if (InHouse(p)) return true;
        // Into the house through the empty doorway (its blocks are no terrain to dig: HouseTask.Protect).
        // On the ceiling (wrn12 seeds 47/55: a tunnel runs over the house and every replan from there ran out of
        // budget): in through it; Plug puts the block back.
        if (onRoof)
        {
            // Two cells wide: the body (20 px) does not fit through one.
            int cx = Math.Clamp((int)(p.Center.X / 16f - 0.5f), x0 + 1, x0 + 7);
            Point? c = Navigator.SolidTile(cx, f - 5) ? new Point(cx, f - 5) : Navigator.SolidTile(cx + 1, f - 5) ? new Point(cx + 1, f - 5) : null;
            if (c == null || roofTicks++ > 600)
            {
                onRoof = false;
                sub = null;
                return false;
            }
            holes.Add(c.Value);
            Brake(p);
            UseAt(p, Kit.PickSlot, c.Value);
            return false;
        }
        if (sub == null) Begin(TaskExec.Create(new ExploreTask { Type = "goto", X = InsideX, Y = f - 1, Start = "continue" }), p);
        if (!RunSub(p)) return false;
        if (!InHouse(p))
        {
            float tx = p.Center.X / 16f, ty = p.Bottom.Y / 16f;
            if (Navigator.Grounded(p) && tx > x0 + 1.2f && tx < x0 + 8.8f && Math.Abs(ty - (f - 5)) < 0.6f)
            {
                onRoof = true;
                roofTicks = 0;
                log.Add(new { roof = new[] { (int)tx, f - 5 } });
                return false;
            }
            // A replan in mid-air (a featherfall drift down the shaft) finds no start: land, then again.
            if (!Navigator.Grounded(p) && phaseTicks < 60 * 600) return false;
            if (++walks > 10 || phaseTicks > 60 * 600)
            {
                Result = $"fail: {what}: " + sub.Result;
                return false;
            }
            log.Add(new { walk = sub.Result, at = new[] { (int)(p.Center.X / 16f), (int)(p.Center.Y / 16f) }, map = walks == 1 ? Around(p) : null });
            sub = null;
            return false;
        }
        sub = null;
        return true;
    }

    /// <summary>The ceiling cells mined to get in from above, back: true once none is open.</summary>
    private bool Refill(Player p)
    {
        if (holes.Where(c => !Navigator.SolidTile(c.X, c.Y)).Select(c => (Point?)c).FirstOrDefault() is not Point h || phaseTicks > 1800) return true;
        int block = Bag.FindBlock(p);
        if (block < 0) return true;
        if (!Navigator.InReach(p, h, p.inventory[block].tileBoost))
        {
            p.controlRight = h.X * 16 + 8 > p.Center.X;
            p.controlLeft = !p.controlRight;
            return false;
        }
        Brake(p);
        UseAt(p, block, h);
        return false;
    }

    /// <summary>The house and its surroundings as text: # solid, D door, ~ liquid, P pilot, . open.</summary>
    private string[] Around(Player p)
    {
        Point n = Navigator.NodeOf(p);
        var rows = new List<string>();
        for (int y = f - 14; y <= f + 2; y++)
        {
            var sb = new System.Text.StringBuilder($"{y,4} ");
            for (int x = x0 - 12; x <= x0 + 22; x++)
            {
                Tile t = Main.tile[x, y];
                sb.Append(x == n.X && y == n.Y ? 'P' : t.HasTile && t.TileType is TileID.ClosedDoor or TileID.OpenDoor ? 'D'
                    : Navigator.SolidTile(x, y) ? '#' : t.LiquidAmount > 0 ? '~' : t.HasTile ? 'f' : '.');
            }
            rows.Add(sb.ToString());
        }
        return [.. rows];
    }

    /// <summary>
    /// Natural (non-house) background walls in the room's interior (columns s+1..s+8, rows m-4..m-1), or -1 when a
    /// patch of them has no cell next to a wall-free one (interior cells get house walls, so they count as open):
    /// Player.CanPlayerSmashWall lets a hammer start only there.
    /// </summary>
    private static int NaturalWalls(int s, int m)
    {
        static bool Natural(int x, int y) => Main.tile[x, y].WallType != WallID.None && !Main.wallHouse[Main.tile[x, y].WallType];
        static bool Inside(int x, int y, int s, int m) => x > s && x < s + 9 && y >= m - 4 && y < m;
        var seen = new HashSet<Point>();
        int count = 0;
        for (int x = s + 1; x <= s + 8; x++)
        for (int y = m - 4; y < m; y++)
        {
            if (!Natural(x, y) || !seen.Add(new Point(x, y))) continue;
            var stack = new Stack<Point>([new Point(x, y)]);
            bool open = false;
            while (stack.Count > 0)
            {
                var c = stack.Pop();
                count++;
                for (int i = c.X - 1; i <= c.X + 1; i++)
                for (int j = c.Y - 1; j <= c.Y + 1; j++)
                {
                    if (!Natural(i, j)) open = true;
                    else if (Inside(i, j, s, m) && seen.Add(new Point(i, j))) stack.Push(new Point(i, j));
                }
            }
            if (!open) return -1;
        }
        return count;
    }

    /// <summary>First row from y0 down that is solid with two open rows above it and no liquid there, or -1 (rock over the pilot is skipped).</summary>
    private static int Floor(int x, int y0, int y1)
    {
        for (int y = y0; y < y1; y++)
            if (Navigator.SolidTile(x, y) && !Navigator.SolidTile(x, y - 1) && !Navigator.SolidTile(x, y - 2) && Main.tile[x, y - 1].LiquidAmount == 0)
                return y;
        return -1;
    }

    /// <summary>
    /// What the house takes from the bag: walls (Dirt Walls from the hellevator's dirt, else Stone Walls), a work
    /// bench, a chair, two doors, a torch and a bed. Missing pieces are crafted (CraftTask: stations placed
    /// from the bag and taken back).
    /// </summary>
    private void Craft(Player p)
    {
        if (sub == null && phaseTicks == 1)
        {
            wallItem = Bag.Count(p, ItemID.DirtWall) >= 32 || Bag.Count(p, ItemID.DirtBlock) >= 30 ? ItemID.DirtWall
                : Bag.Count(p, ItemID.StoneWall) >= 32 || Bag.Count(p, ItemID.StoneBlock) >= 10 ? ItemID.StoneWall : ItemID.WoodWall;
            needs.Clear();
            needs.Add((wallItem, 32));
            needs.Add((ItemID.WorkBench, 1));
            needs.Add((ItemID.WoodenChair, 1));
            needs.Add((ItemID.WoodenDoor, 2));
            needs.Add((ItemID.Torch, 1));
            if (!NoBed) needs.Add((ItemID.Bed, 1));
            if (NaturalWalls(x0, f) > 0 && Bag.Find(p, it => it.hammer > 0) < 0) needs.Add((ItemID.WoodenHammer, 1));
        }
        // CraftTask makes room by trashing the cheapest stack: Dirt Walls, Cobweb and Dirt are worth nothing (wrn12
        // seed 15 crafted the walls six times and used 70 Cobweb). Favorited stacks stay until the house is built.
        Protect(p);
        // Stations go down on flat ground near the pilot: the site is flat (the shaft's foot often is not: wrn12
        // seed 15 "no flat ground for Loom"), so the crafting happens there.
        if (!atSite)
        {
            // A failed craft (a station with no room to go down: wrn12 seeds 15/47) is tried again from another spot
            // beside the site; the favorited materials are still in the bag.
            int cx = (craftFails % 3) switch { 0 => x0 + 4, 1 => x0 - 8, _ => x0 + 17 };
            if (sub == null) Begin(TaskExec.Create(new ExploreTask { Type = "goto", X = cx, Y = f - 1, Start = "continue" }), p);
            if (!RunSub(p)) return;
            if (sub.Result != "success" && !Navigator.Grounded(p) && phaseTicks < 1800) return;
            log.Add(new { to_site = sub.Result });
            atSite = true;
            sub = null;
        }
        if (sub != null)
        {
            if (!RunSub(p)) return;
            log.Add(new { craft = sub.Detail, result = sub.Result });
            // The route's kit from the same stations (Extras): a failure there is logged, the house goes on.
            if (extra > 0)
            {
                sub = null;
                return;
            }
            if (sub.Result != "success")
            {
                if (++craftFails < 4)
                {
                    atSite = false;
                    sub = null;
                    return;
                }
                Result = $"fail: crafting for the house: {sub.Result}";
                return;
            }
            sub = null;
            if (wallSwitch)
            {
                wallSwitch = false;
                int made = new int[] { ItemID.DirtWall, ItemID.StoneWall, ItemID.WoodWall }.FirstOrDefault(k => Bag.Count(p, k) >= 32, wallItem);
                needs[needs.FindIndex(n => n.item == wallItem)] = (made, 32);
                wallItem = made;
            }
        }
        // The house's own work bench is placed by HouseTask; the walls are crafted at it first, so it is kept.
        var next = needs.FirstOrDefault(n => Bag.Count(p, n.item) < n.count);
        if (next.item == 0)
        {
            // Then the kit the route crafts from iron or lead, here where the anvil and furnace are down (wj_s47: the
            // bow step at home found no anvil and 20 Lead Ore, and Skeletron was fought with the Wooden Bow).
            // Flag hell_kit_surface: the bow, helmet and bucket are the k_ steps' at home (the WR crafts nothing in hell).
            while (mode is "build" or "row" && !KitOnSurface && extra < Extras.Length)
            {
                int[] alts = Extras[extra++];
                if (alts.Any(a => Bag.Count(p, a) > 0)) continue;
                Begin(new CraftTask(alts, 1, carry: true), p);
                return;
            }
            Unprotect(p);
            Set(ShellFirst && shellUp ? Phase.Unshell : Phase.Build);
            return;
        }
        // Walls: whichever kind the bag still makes (wrn13 seed 55: the dirt went into bridges on the way to the site).
        if (next.item == wallItem)
        {
            int[] kinds = [ItemID.DirtWall, ItemID.StoneWall, ItemID.WoodWall];
            Begin(new CraftTask([.. kinds.OrderByDescending(k => Bag.Count(p, k))], next.count, carry: true), p);
            wallSwitch = true;
            return;
        }
        Begin(new CraftTask([next.item], next.count, carry: true), p);
    }

    /// <summary>
    /// The route's iron/lead kit, best ore first: the ore bow (7 bars), the Empty Bucket for the Guide's lava (3), the
    /// helmet (15 lead/iron). With the anvil (5) and the Sawmill (2 + a Chain, 1) that is the bar budget the ore steps
    /// gather for (campaign_wr.json hl_ore).
    /// </summary>
    private static readonly int[][] Extras =
    [
        [ItemID.PlatinumBow, ItemID.GoldBow, ItemID.TungstenBow, ItemID.SilverBow, ItemID.LeadBow, ItemID.IronBow],
        [ItemID.EmptyBucket],
        [ItemID.PlatinumHelmet, ItemID.GoldHelmet, ItemID.TungstenHelmet, ItemID.SilverHelmet, ItemID.LeadHelmet, ItemID.IronHelmet],
    ];
    private int extra;

    private static readonly HashSet<int> Materials = [ItemID.DirtWall, ItemID.StoneWall, ItemID.WoodWall, ItemID.DirtBlock, ItemID.StoneBlock,
        ItemID.Wood, ItemID.Cobweb, ItemID.Silk, ItemID.Gel, ItemID.WorkBench, ItemID.WoodenChair, ItemID.WoodenDoor, ItemID.Torch, ItemID.Bed,
        ItemID.WoodenHammer, ItemID.Sawmill, ItemID.Loom, ItemID.Furnace, ItemID.IronAnvil, ItemID.LeadAnvil, ItemID.Chain,
        ItemID.IronBar, ItemID.LeadBar, ItemID.IronOre, ItemID.LeadOre];
    private readonly HashSet<int> favored = [];
    private bool atSite;
    private int craftFails, roofTicks, builds;
    private bool wallSwitch;
    private bool onRoof;
    private readonly HashSet<Point> holes = [];

    /// <summary>Route flag house_shell: the house's frame (floor gaps, both door columns, the roof) in blocks first,
    /// around the pilot, the crafting then done inside it; the door cells mined out again before the build.</summary>
    public static bool ShellFirst;
    /// <summary>Route flag hell_kit_surface: the house's pieces are crafted on the surface (x_kit_ steps), none in hell.</summary>
    public static bool KitOnSurface;
    /// <summary>Route flag box_at_landing: the house at the hellevator's landing (FindSite), not on the row's start.</summary>
    public static bool BoxAtLanding;
    private bool downOnly;
    /// <summary>Route flag runway_center: the landing box's front door and its row toward the world's center.</summary>
    public static bool RunwayCenter;
    private bool shellUp;
    private int shellHits0 = -1;

    private IEnumerable<Point> ShellCells()
    {
        // Bottom-up, the roof from both ends in: each cell then has its neighbour placed before it.
        for (int x = x0; x <= x0 + 9; x++) yield return new Point(x, f);
        for (int y = f - 1; y >= f - 5; y--) { yield return new Point(x0, y); yield return new Point(x0 + 9, y); }
        for (int k = 1; k <= 4; k++) { yield return new Point(x0 + k, f - 5); yield return new Point(x0 + 9 - k, f - 5); }
    }

    /// <summary>
    /// The shell (parent's arm d: the WR's hell house goes up in seconds, ours took 135 s in the open on wk_s47_1):
    /// inside the footprint, every shell cell in reach gets a block; done when all are solid or after 20 s. Logs the
    /// seconds from the site to the shell and the hits taken meanwhile.
    /// </summary>
    private bool Shell(Player p)
    {
        if (shellHits0 < 0) shellHits0 = p.statLife;
        bool inside = p.Center.X / 16f > x0 + 1 && p.Center.X / 16f < x0 + 9 && p.Bottom.Y / 16f > f - 4.5f && p.Bottom.Y / 16f < f + 0.5f;
        var open = ShellCells().Where(c => !Navigator.SolidTile(c.X, c.Y)).ToList();
        if (open.Count == 0 || phaseTicks > 1200)
        {
            shellUp = open.Count == 0;
            log.Add(new { shell = shellUp ? "up" : $"{open.Count} cells open after 20 s", seconds = Math.Round(phaseTicks / 60.0, 1), life_lost = shellHits0 - p.statLife });
            return true;
        }
        if (!inside)
        {
            if (sub == null || sub.Result != null) Begin(TaskExec.Create(new ExploreTask { Type = "goto", X = x0 + 4, Y = f - 1, Start = "continue" }), p);
            RunSub(p);
            return false;
        }
        sub = null;
        int block = Bag.FindBlock(p);
        if (block < 0) { log.Add(new { shell = "no blocks" }); return true; }
        foreach (Point c in open)
        {
            if (!Navigator.InReach(p, c) || p.Hitbox.Intersects(new Rectangle(c.X * 16, c.Y * 16, 16, 16)) || !ShellAnchored(c)) continue;
            Brake(p);
            if (p.itemAnimation > 0 && p.selectedItem != block) return false;
            UseAt(p, block, c);
            return false;
        }
        // Nothing in reach from here: toward the open cells' middle, inside.
        int tx = (int)open.Average(c => c.X);
        p.controlRight = tx > p.Center.X / 16f + 1 && p.Center.X / 16f < x0 + 8;
        p.controlLeft = tx < p.Center.X / 16f - 1 && p.Center.X / 16f > x0 + 2;
        return false;
    }

    /// <summary>A tile goes in only beside another or over a wall (hs1: the top-down columns' first cells floated, 14-27
    /// of the shell's cells still open after 20 s on every attempt).</summary>
    private static bool ShellAnchored(Point c)
    {
        if (Main.tile[c.X, c.Y].WallType > 0) return true;
        foreach ((int dx, int dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            if (Main.tile[c.X + dx, c.Y + dy].HasTile) return true;
        return false;
    }

    /// <summary>The shell's door cells (rows f-3..f-1 at both ends) mined out for the doors.</summary>
    private bool Unshell(Player p)
    {
        var cells = new[] { x0, x0 + 9 }.SelectMany(x => Enumerable.Range(f - 3, 3).Select(y => new Point(x, y))).Where(c => Navigator.SolidTile(c.X, c.Y)).ToList();
        if (cells.Count == 0 || phaseTicks > 1200) return true;
        foreach (Point c in cells)
        {
            if (!Navigator.InReach(p, c, Navigator.PickBoost(p))) continue;
            Brake(p);
            if (p.itemAnimation > 0 && p.selectedItem != Kit.PickSlot) return false;
            UseAt(p, Kit.PickSlot, c);
            return false;
        }
        int tx = cells[0].X;
        p.controlRight = tx > p.Center.X / 16f;
        p.controlLeft = !p.controlRight;
        return false;
    }

    private void Protect(Player p)
    {
        for (int i = 0; i < 50; i++)
        {
            Item it = p.inventory[i];
            if (it.IsAir || it.favorited || !Materials.Contains(it.type)) continue;
            it.favorited = true;
            favored.Add(it.type);
        }
    }

    private void Unprotect(Player p)
    {
        for (int i = 0; i < 50; i++)
            if (favored.Contains(p.inventory[i].type)) p.inventory[i].favorited = false;
        favored.Clear();
    }

    /// <summary>
    /// The bed's spawn coordinates as the bed click computes them (Player's bed branch: left column + 2, or
    /// + 1 for a bed facing the other way; bottom row + 1), from the bed tile in the house.
    /// </summary>
    private Point? BedSpawn()
    {
        for (int x = x0 + 1; x <= x0 + 8; x++)
        {
            Tile t = Main.tile[x, f - 1];
            if (!t.HasTile || t.TileType != TileID.Beds) continue;
            int sx = x - t.TileFrameX / 18 + (t.TileFrameX >= 72 ? 5 : 2);
            int fy = t.TileFrameY / 18;
            while (fy > 1) fy -= 2;
            return new Point(sx, f - 1 - fy + 2);
        }
        return null;
    }

    /// <summary>
    /// Right-click on the bed from beside it: what Player's bed branch does on a click that is not on the bed's
    /// bottom side (headless the tile-interaction path does not fire, as for HouseTask's doors): FindSpawn, then
    /// ChangeSpawn when CheckSpawn passes (the game's "Spawn point set!").
    /// </summary>
    private void SetSpawn(Player p)
    {
        if (BedSpawn() is not Point s)
        {
            Result = "fail: no bed in the house";
            return;
        }
        spawn = s;
        var bedCell = new Point(x0 + 4, f - 1);
        // Back in as `back` does (wrn12 seed 15: the goto from where the build ended ran out of budget).
        if (!InHouse(p) && !Enter(p, "cannot get to the bed")) return;
        if (!Refill(p)) return;
        if (!Navigator.InReach(p, bedCell))
        {
            p.controlRight = bedCell.X * 16 + 8 > p.Center.X;
            p.controlLeft = !p.controlRight;
            if (phaseTicks > 1800) Result = "fail: cannot get to the bed";
            return;
        }
        Brake(p);
        Navigator.Aim(bedCell);
        p.controlUseTile = phaseTicks % 2 == 1;
        if (phaseTicks < 20) return;
        p.FindSpawn();
        bool room = WorldGen.StartRoomCheck(s.X, s.Y - 1);
        log.Add(new { bed_spawn = new[] { s.X, s.Y }, check_spawn = Player.CheckSpawn(s.X, s.Y), room, room_tiles = WorldGen.numRoomTiles, reason = WorldGen.roomCheckFailureReason.ToString() });
        if (p.SpawnX != s.X || p.SpawnY != s.Y)
        {
            if (!Player.CheckSpawn(s.X, s.Y))
            {
                Result = "fail: the bed's room fails CheckSpawn";
                return;
            }
            p.ChangeSpawn(s.X, s.Y);
            Main.NewText(Terraria.Localization.Language.GetTextValue("Game.SpawnPointSet"), 255, 240, 20);
        }
        Result = "success";
        note = $"house {x0},{f}, spawn point {s.X},{s.Y}";
    }

    /// <summary>Takes the shaft-side door out (from inside): the room leaks, CheckSpawn fails. True once it is out.</summary>
    private bool MineVent(Player p)
    {
        Tile d = Main.tile[DoorX, f - 2];
        // A block over the bed first, both doors left hung: the room stays a town NPC room, so the Guide assigned to it
        // keeps his home while the pilot is away (QuickFindHome, at each daytime spawn check, made him homeless when the
        // doorway was open: wn_s47), and teleports in at night with no player near. The door only if no block takes.
        if (d.HasTile && !ventByDoor)
        {
            if (BedSpawn() is not Point s0) ventByDoor = true;
            else if (!Player.CheckSpawn(s0.X, s0.Y)) return true;
            else if (Bag.FindBlock(p) < 0 || blockTicks > 900)
            {
                ventByDoor = true;
                phaseTicks = 0;
                log.Add(new { block_vent = Bag.FindBlock(p) < 0 ? "no block" : "did not take", door_out = true });
            }
            else
            {
                Point c = new(s0.X + new[] { 0, -1, 1 }[blockTicks++ / 300 % 3], s0.Y - 3);
                if (!Navigator.InReach(p, c))
                {
                    if (sub == null || sub.Result != null) Begin(TaskExec.Create(new ExploreTask { Type = "goto", X = InsideX, Y = f - 1, Start = "continue" }), p);
                    RunSub(p);
                    return false;
                }
                int bl = Bag.FindBlock(p);
                Brake(p);
                if (p.itemAnimation > 0 && p.selectedItem != bl) return false;
                UseAt(p, bl, c);
                if (blockTicks % 120 == 1) log.Add(new { block_over_bed = new[] { c.X, c.Y }, doors_kept = true });
                return false;
            }
        }
        if (!d.HasTile)
        {
            if (BedSpawn() is Point s && Player.CheckSpawn(s.X, s.Y))
            {
                // The doorway opens onto the hellevator's tunnel: every cell of it within 2 of rock, a pocket under
                // maxRoomTiles, so WorldGen.CheckRoom still passes (wrn6_s47). CheckSpawn also wants the 3x3 over the
                // bed clear of solid tiles: a block there breaks it (Plug mines it out again).
                // The row over the bed (y-2 is the bed itself: wrn14_s47 "cannot block the bed"); any of its three cells breaks
                // CheckSpawn, tried in turn every 5 s (wrn16_s34: the middle one never took, 2400 ticks at 2055,956).
                Point c = new(s.X + new[] { 0, -1, 1 }[phaseTicks / 300 % 3], s.Y - 3);
                int block = Bag.FindBlock(p);
                if (block < 0 || phaseTicks > 2400)
                {
                    Result = block < 0 ? "fail: the house passes CheckSpawn without its door, and no block to break it" : "fail: cannot block the bed";
                    return false;
                }
                if (!Navigator.InReach(p, c))
                {
                    if (sub == null || sub.Result != null) Begin(TaskExec.Create(new ExploreTask { Type = "goto", X = InsideX, Y = f - 1, Start = "continue" }), p);
                    RunSub(p);
                    return false;
                }
                Brake(p);
                if (p.itemAnimation > 0 && p.selectedItem != block) return false;
                UseAt(p, block, c);
                if (phaseTicks % 120 == 1) log.Add(new { block_over_bed = new[] { c.X, c.Y } });
                return false;
            }
            // The dropped door back into the bag (a short walk; it comes to the pilot within reach anyway).
            return phaseTicks > 30 || Bag.Count(p, ItemID.WoodenDoor) > 0;
        }
        if (phaseTicks > 1800)
        {
            Tile dt = Main.tile[DoorX, f - 2];
            Result = $"fail: cannot take the door out (door {DoorX},{f - 2} tile {(dt.HasTile ? TileID.Search.GetName(dt.TileType) : "-")} f{dt.TileFrameX},{dt.TileFrameY}, "
                + $"pilot {p.position.X / 16f:F1},{p.position.Y / 16f:F1}, held {Bag.Name(p.HeldItem.type)}, reach {Navigator.InReach(p, new Point(DoorX, f - 2), p.inventory[Kit.PickSlot].tileBoost)}, nav {sub?.Result})";
            return false;
        }
        if (!InHouse(p))
        {
            if (sub == null || sub.Result != null) Begin(TaskExec.Create(new ExploreTask { Type = "goto", X = VentX, Y = f - 1, Start = "continue" }), p);
            RunSub(p);
            return false;
        }
        // Inside, the floor is flat: step toward the door until the pickaxe reaches it (the goto settles a tile
        // or two short of VentX over the bed, out of a copper pickaxe's reach: wrn11 seed 34).
        if (!Navigator.InReach(p, new Point(DoorX, f - 2), p.inventory[Kit.PickSlot].tileBoost))
        {
            p.controlRight = DoorX * 16 + 8 > p.Center.X;
            p.controlLeft = !p.controlRight;
            return false;
        }
        Brake(p);
        if (p.itemAnimation > 0 && p.selectedItem != Kit.PickSlot) return false;
        UseAt(p, Kit.PickSlot, new Point(DoorX, f - 2));
        return false;
    }

    /// <summary>Recall item (Magic Mirror, Recall Potion...): done once the player stands near the world spawn.</summary>
    private void Recall(Player p)
    {
        if (Vector2.Distance(p.Center, recallFrom) > 400f * 16f || p.Center.Y / 16f < Main.worldSurface && Math.Abs(p.Center.X / 16f - Main.spawnTileX) < 100)
        {
            Result = "success";
            note = $"recalled to {(int)(p.Center.X / 16f)},{(int)(p.Center.Y / 16f)} (world spawn {Main.spawnTileX},{Main.spawnTileY})";
            return;
        }
        int slot = HomeTask.RecallSlot(p);
        if (slot < 0 || phaseTicks > 900)
        {
            Result = slot < 0 ? "fail: no recall item" : "fail: recall did not take";
            return;
        }
        Brake(p);
        if (p.itemAnimation > 0) return;
        Bag.Hold(p, slot);
        p.controlUseItem = p.selectedItem == slot && p.releaseUseItem;
    }

    /// <summary>
    /// The back door left hung by `home` (the block over the bed vented the house): the pilot stands two cells outside it
    /// and opens it inward (the headless right click; WorldGen.OpenDoor as the fallback). True once the doorway is passable.
    /// </summary>
    private bool BackDoorOpen(Player p)
    {
        Tile d = Main.tile[DoorX, f - 2];
        if (!d.HasTile || d.TileType != TileID.ClosedDoor) return true;
        int outDir = DoorX == x0 ? -1 : 1, sx = DoorX + outDir * 2;
        if ((p.Center.X / 16f - DoorX - 0.5f) * outDir < 1f || !Navigator.InReach(p, new Point(DoorX, f - 2)))
        {
            if (sub == null) Begin(TaskExec.Create(new ExploreTask { Type = "goto", X = sx, Y = f - 1, Start = "continue" }), p);
            if (!RunSub(p)) return false;
            if (sub.Result != "success" && ++walks > 10) Result = "fail: to the back door: " + sub.Result;
            sub = null;
            return false;
        }
        sub = null;
        Brake(p);
        // A door does not swing into a solid cell (WorldGen.OpenDoor: the column beside the hinge, both ways; wr_s47_2/3:
        // never opened, two runs died outside it): after 80 ticks the pickaxe takes it out, the old doorway way in
        // (Plug hangs it again; w_guide_home moves the Guide back in if the open doorway cost him the room).
        if (++doorTicks > 80)
        {
            if (p.itemAnimation > 0 && p.selectedItem != Kit.PickSlot) return false;
            UseAt(p, Kit.PickSlot, new Point(DoorX, f - 2));
            if (doorTicks % 120 == 81) log.Add(new { back_door_out = new[] { DoorX, f - 3 } });
            return false;
        }
        Navigator.Aim(new Point(DoorX, f - 2));
        p.controlUseTile = doorTicks % 2 == 1;
        if (doorTicks % 40 == 39 && !WorldGen.OpenDoor(DoorX, f - 3, -outDir)) WorldGen.OpenDoor(DoorX, f - 3, outDir);
        if (doorTicks == 1) log.Add(new { open_back_door = new[] { DoorX, f - 3 } });
        return false;
    }

    /// <summary>Hangs the door again from inside, standing clear of it; done when the bed passes CheckSpawn.</summary>
    private void Plug(Player p)
    {
        // A block left over the bed by `home` (the doorway alone did not break the room): out first.
        if (BedSpawn() is Point bs)
            for (int bx = bs.X - 1; bx <= bs.X + 1; bx++)
            for (int by = bs.Y - 3; by <= bs.Y - 1; by++)
                if (Navigator.SolidTile(bx, by) && phaseTicks < 1800)
                {
                    if (!Navigator.InReach(p, new Point(bx, by), Navigator.PickBoost(p)))
                    {
                        if (sub == null || sub.Result != null) Begin(TaskExec.Create(new ExploreTask { Type = "goto", X = InsideX, Y = f - 1, Start = "continue" }), p);
                        RunSub(p);
                        return;
                    }
                    Brake(p);
                    UseAt(p, Kit.PickSlot, new Point(bx, by));
                    return;
                }
        if (!Refill(p)) return;
        Tile d = Main.tile[DoorX, f - 2];
        if (d.HasTile && d.TileType is TileID.ClosedDoor or TileID.OpenDoor)
        {
            if (d.TileType == TileID.OpenDoor) WorldGen.CloseDoor(DoorX, f - 3);
            Point? s = BedSpawn();
            bool ok = s is Point b && Player.CheckSpawn(b.X, b.Y);
            p.FindSpawn();
            log.Add(new { armed = ok, stored_spawn = new[] { p.SpawnX, p.SpawnY } });
            Result = ok && p.SpawnX == s.Value.X && p.SpawnY == s.Value.Y ? "success" : ok ? "fail: the stored spawn point is not this bed" : "fail: the house still fails CheckSpawn";
            note = $"door back, recall target {p.SpawnX},{p.SpawnY}";
            return;
        }
        if (phaseTicks > 1800)
        {
            Result = "fail: cannot hang the door";
            return;
        }
        int slot = Bag.Find(p, it => it.type == ItemID.WoodenDoor);
        if (slot < 0)
        {
            Result = "fail: no door in the bag";
            return;
        }
        if (!InHouse(p) || !Navigator.Grounded(p))
        {
            if (sub == null || sub.Result != null) Begin(TaskExec.Create(new ExploreTask { Type = "goto", X = InsideX, Y = f - 1, Start = "continue" }), p);
            RunSub(p);
            return;
        }
        // As for the vent: InsideX is out of a door's reach (wrn12 seed 55); toward it, but not into the doorway.
        if (!Navigator.InReach(p, new Point(DoorX, f - 3), p.inventory[slot].tileBoost) && Math.Abs(p.Center.X / 16f - (DoorX + 0.5f)) > 2.5f)
        {
            p.controlRight = DoorX * 16 + 8 > p.Center.X;
            p.controlLeft = !p.controlRight;
            return;
        }
        if (Math.Abs(p.Center.X / 16f - (DoorX + 0.5f)) < 2f)
        {
            p.controlRight = DoorX * 16 + 8 < p.Center.X;
            p.controlLeft = !p.controlRight;
            return;
        }
        Brake(p);
        if (p.itemAnimation > 0 && p.selectedItem != slot) return;
        // A door's placement origin is its top cell (HouseTask).
        UseAt(p, slot, new Point(DoorX, f - 3));
    }

    public override bool UsesItem => phase is Phase.Shell or Phase.Unshell or Phase.Spawn or Phase.Vent or Phase.Recall or Phase.Plug || sub?.UsesItem == true;
    // The phase first (the hell trip's breakdown in fresh_report.py: bridge, travel, craft, build, home).
    public override string Mode => phase + (sub?.Result == null && sub != null ? ":" + sub.Mode : "");
    public override object Detail => new { mode, phase = phase.ToString(), house = x0 >= 0 ? new[] { x0, f } : null, spawn = new[] { spawn.X, spawn.Y }, wall = wallItem > 0 ? Bag.Name(wallItem) : null, note, log };
}
