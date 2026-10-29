using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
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
}

/// <summary>
/// The Wall of Flesh runway: one row of wooden platforms `length` tiles long across the underworld,
/// on the row whose three rows above are the most open (ruined houses and ash mined out of the way,
/// no hellstone: mining it below the underworld line lets lava out, WorldGen.KillTile), with lava under
/// the end away from the world's center. The wall spawns 75 tiles beyond the pilot on the side away from
/// the center and moves toward it (NPC.SpawnWOF), so the doll goes into the lava at that end and the
/// pilot runs the bridge's length toward the center. Built like the sky bridge: the navigator gets the
/// pilot onto the row at its near end (pillaring if it has to), then platforms are laid walking along it.
/// </summary>
internal sealed class HellBridgeTask(int length, RowPlan known) : Step
{
    public RowPlan Plan { get; private set; } = known;
    public Point Site => new(Plan.ThrowX, Plan.Row);

    private enum Phase { Find, Go, Extend, Done }
    private Phase phase;
    private int phaseTicks, nextX, placeTicks, placed, mined;
    private string note, siting;

    /// <summary>Pass 0 lays the row from the pier to the doll's end, pass 1 from the pier to the other end.</summary>
    private int pass;
    private int FarDir => Plan.ThrowX < Plan.Start ? -1 : 1;
    private int Dir => pass == 0 ? FarDir : -FarDir;
    private int End => Dir < 0 ? Plan.X0 : Plan.X1;

    public override void Start(Player p)
    {
        if (Plan != null) note = $"continuing the row at {Plan.Row}";
    }

    private static bool Hard(int x, int y)
    {
        Tile t = Main.tile[x, y];
        return t.HasTile && Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType];
    }

    private RowPlan Find(Player p)
    {
        int ux = Math.Clamp((int)(p.Center.X / 16), 200, Main.maxTilesX - 200);
        // Run toward the world's center: the span lies on the far side of the pilot from it.
        int dirToCenter = ux < Main.maxTilesX / 2 ? 1 : -1;
        int far = Math.Clamp(ux - dirToCenter * length, 80, Main.maxTilesX - 80);
        int x0 = Math.Min(ux, far) - 20, x1 = Math.Max(ux, far) + 20;
        RowPlan best = null;
        float bestScore = float.MaxValue;
        int piers = 0;
        for (int r = Main.UnderworldLayer + 25; r <= Main.UnderworldLayer + 60; r++)
        {
            int body = 0, hell = 0, lava = 0;
            for (int x = x0; x <= x1; x++)
            for (int y = r - 3; y <= r; y++)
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
            int pier = -1;
            for (int pass2 = 0; pass2 < 2 && pier < 0; pass2++)
            for (int k = 0; k < 600 && pier < 0; k++)
            foreach (int x in new[] { ux - dirToCenter * k, ux + dirToCenter * k })
            {
                // The shaft is columns x, x+1: ground at the row under both, and from the surface down no
                // lava within two columns (it would pour in) and no hellstone in the underworld.
                if (x < x0 || x > x1 || !Hard(x, r) || !Hard(x + 1, r)) continue;
                bool ok = true;
                for (int y = Landmarks.SurfaceY(x) - 2; y < r && ok; y++)
                    for (int cx = x - 2; cx <= x + 3 && ok; cx++)
                    {
                        Tile t = Main.tile[cx, y];
                        // First a dry column (water pouring in floods the shaft and drowns the digger),
                        // else one without lava (water then has to be swum through).
                        if (t.LiquidAmount > 0 && (pass2 == 0 || t.LiquidType == LiquidID.Lava) || t.HasTile && t.TileType == TileID.Hellstone && y > Main.UnderworldLayer) ok = false;
                    }
                if (ok)
                {
                    pier = x;
                    break;
                }
            }
            if (throwX < 0 || pier < 0) continue;
            piers++;
            float score = body + 50f * hell + 20f * lava + Math.Abs(pier - ux) * 0.2f;
            if (score < bestScore)
            {
                bestScore = score;
                // The row stops two columns short of the lava column, so a doll thrown off its end falls in.
                int farEnd = throwX + dirToCenter * 2;
                best = new RowPlan { Row = r, X0 = Math.Min(farEnd, ux), X1 = Math.Max(farEnd, ux), Start = pier, ThrowX = throwX };
                siting = $"row {r}: {body} blocks in the way, {hell} hellstone, {lava} lava cells; pier {pier}, doll at {throwX}";
            }
        }
        if (best == null) siting = $"{piers} rows with a pier and lava at the far end";
        return best;
    }

    private static bool IsRow(int x, int y) => Main.tile[x, y].HasTile && (TileID.Sets.Platforms[Main.tile[x, y].TileType] || Hard(x, y));

    public override void Control(Player p)
    {
        Tick++;
        phaseTicks++;
        switch (phase)
        {
            case Phase.Find:
                Plan ??= Find(p);
                if (Plan == null)
                {
                    Result = "fail: no runway row with lava at its far end";
                    return;
                }
                nextX = Plan.Start + Dir;
                GoToRow();
                break;
            case Phase.Go:
            {
                if (OnRow(p))
                {
                    phase = Phase.Extend;
                    phaseTicks = 0;
                    break;
                }
                if (Shaft(p)) break;
                Nav.Control(p);
                if (Nav.Failure != null || phaseTicks > 120000) Result = "fail: cannot get onto the row: " + (Nav.Failure ?? "timeout");
                break;
            }
            case Phase.Extend:
                Extend(p);
                break;
            case Phase.Done:
                Result = "success";
                break;
        }
    }

    private int regoes;

    private bool OnRow(Player p)
    {
        Point n = Navigator.NodeOf(p);
        return Navigator.Grounded(p) && n.Y + 1 == Plan.Row && (IsRow(n.X, Plan.Row) || IsRow(n.X + 1, Plan.Row) || IsRow(n.X + 2, Plan.Row));
    }

    /// <summary>
    /// Onto the row: down the hellevator onto the pier (natural ground at the row's height) the first
    /// time, else onto any part of the row already laid next to the pier.
    /// </summary>
    private int shaftTicks, shaftDepth, stallTicks;
    private readonly System.Collections.Generic.Dictionary<int, int> landingTicks = [];
    private bool toShaft;

    /// <summary>
    /// The hellevator: a 2-wide shaft (columns Start, Start+1) dug straight down from the surface to the
    /// pier, standing in it and mining the two tiles under the feet, falling through caves. Liquid that
    /// shows up next to the shaft is sealed with a block first. True while it holds the controls.
    /// </summary>
    private bool Shaft(Player p)
    {
        int sx = Plan.Start;
        float cx = (sx + 1) * 16f;
        if (p.position.Y / 16f > Plan.Row) return false; // under the row: the navigator's job
        bool inShaft = Math.Abs(p.Center.X - cx) < 20f && p.position.Y / 16f > Landmarks.SurfaceY(sx) - 4;
        if (!inShaft)
        {
            // Walk to the top of the shaft first (a fresh one, or the one dug before a death).
            int top = Landmarks.SurfaceY(sx);
            if (!toShaft)
            {
                Nav.SetGoal(new BoxGoal(sx, top - 4, sx, top - 1));
                toShaft = true;
            }
            Nav.Control(p);
            if (Nav.Arrived && Navigator.Grounded(p)) Center(p, cx);
            return true;
        }
        toShaft = false;
        shaftTicks++;
        // The floor being dug: the first solid row under the feet (floating in water lifts them a little).
        int fy = (int)((p.position.Y + p.height) / 16f), f = fy;
        for (int y = fy; y <= fy + 2; y++)
            if (Navigator.SolidTile(sx, y) || Navigator.SolidTile(sx + 1, y) || y >= Plan.Row)
            {
                f = y;
                break;
            }
        if (f >= Plan.Row) return false;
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
            note = $"shaft stalled at row {f}: wet {p.wet} breath {p.breath} grounded {Navigator.Grounded(p)} v {p.velocity} held {Bag.Name(p.HeldItem.type)} anim {p.itemAnimation} "
                + string.Join(" ", cells);
            Result = "fail: shaft stalled";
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
            if (block < 0 || !Navigator.InReach(p, c)) continue;
            UseAt(p, block, c);
            return true;
        }
        // Out of breath in water that got in: swim up instead of digging on.
        if (p.wet && !p.lavaWet && p.breath < p.breathMax / 2)
        {
            p.controlJump = true;
            return true;
        }
        // Falling down the shaft or a cave (in water the body bobs and is never "grounded": dig on).
        if (!Navigator.Grounded(p) && !p.wet) return true;
        // Standing on one of the shaft's landings (going down again after a death): drop through it.
        if (Main.tile[sx, f].HasTile && TileID.Sets.Platforms[Main.tile[sx, f].TileType])
        {
            p.controlDown = true;
            return true;
        }
        // Landings every 18 rows behind the pilot: a later trip down falls from one to the next, never more
        // than the 25 rows that start fall damage.
        int land = f - 4;
        if (land > Landmarks.SurfaceY(sx) + 6 && (land - Landmarks.SurfaceY(sx)) % 18 == 0 && landingTicks.GetValueOrDefault(land) < 90)
            for (int x = sx; x <= sx + 1; x++)
                if (!Main.tile[x, land].HasTile)
                {
                    landingTicks[land] = landingTicks.GetValueOrDefault(land) + 1;
                    int plat = Bag.Find(p, it => it.type == ItemID.WoodPlatform);
                    if (plat >= 0 && Navigator.InReach(p, new Point(x, land)))
                    {
                        UseAt(p, plat, new Point(x, land));
                        return true;
                    }
                }
        for (int x = sx; x <= sx + 1; x++)
        {
            if (!Navigator.SolidTile(x, f) && !(Main.tile[x, f].HasTile && Main.tileSolidTop[Main.tile[x, f].TileType])) continue;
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
                if (block < 0 || !Navigator.InReach(p, n)) continue;
                UseAt(p, block, n);
                return true;
            }
            if (Main.tile[x, f].TileType == TileID.Hellstone && f > Main.UnderworldLayer)
            {
                Result = $"fail: hellstone in the shaft at {x},{f}";
                return true;
            }
            UseAt(p, Kit.PickSlot, new Point(x, f));
            return true;
        }
        return true;
    }

    private static void Center(Player p, float x)
    {
        float dx = x - p.Center.X;
        if (dx > 2f && p.velocity.X < 1.5f) p.controlRight = true;
        else if (dx < -2f && p.velocity.X > -1.5f) p.controlLeft = true;
        else Brake(p);
    }

    private void GoToRow()
    {
        int a = Plan.Start, b = Plan.Start;
        while (a - 1 >= Plan.X0 && IsRow(a - 1, Plan.Row)) a--;
        while (b + 1 <= Plan.X1 && IsRow(b + 1, Plan.Row)) b++;
        Nav.SetGoal(new BoxGoal(a - 1, Plan.Row - 1, Math.Max(a - 1, b - 2), Plan.Row - 1));
        phase = Phase.Go;
        phaseTicks = 0;
    }

    private void Extend(Player p)
    {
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
        while ((Dir > 0 ? nextX <= end : nextX >= end) && IsRow(nextX, Plan.Row))
        {
            nextX += Dir;
            placeTicks = 0;
            phaseTicks = 0;
        }
        if (Dir > 0 ? nextX > end : nextX < end)
        {
            if (pass == 0)
            {
                pass = 1;
                nextX = Plan.Start + Dir;
                return;
            }
            phase = Phase.Done;
            return;
        }
        // Clear the body's way at the next column (rows above the row), and whatever non-block stands in
        // the row cell itself (a torch or a chair of a ruined house).
        for (int y = Plan.Row - 3; y <= Plan.Row; y++)
        {
            var c = new Point(nextX, y);
            Tile t = Main.tile[c.X, c.Y];
            if (!t.HasTile || y == Plan.Row && (Hard(c.X, c.Y) || TileID.Sets.Platforms[t.TileType])) continue;
            if (y < Plan.Row && !Hard(c.X, c.Y) && !Main.tileCut[t.TileType] && !Main.tileFrameImportant[t.TileType]) continue;
            if (!Navigator.InReach(p, c, Navigator.PickBoost(p))) break;
            Brake(p);
            UseAt(p, Kit.PickSlot, c);
            if (++placeTicks > 600) Result = $"fail: {c} stays blocked";
            if (placeTicks == 1) mined++;
            return;
        }
        int slot = Bag.Find(p, it => it.type == ItemID.WoodPlatform);
        if (slot < 0)
        {
            Result = $"fail: platforms ran out at x {nextX}";
            return;
        }
        var cell = new Point(nextX, Plan.Row);
        if (Navigator.Grounded(p) && Navigator.InReach(p, cell))
        {
            Brake(p);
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
        int stand = nextX - Dir * 4;
        if (Nav.Goal is not BoxGoal b || b.X0 != stand - 1)
            Nav.SetGoal(new BoxGoal(stand - 1, Plan.Row - 1, stand - 1, Plan.Row - 1));
        Nav.Control(p);
        if (Nav.Failure != null || phaseTicks > 1800)
        {
            if (++regoes > 8) Result = $"fail: walking the row stopped at x {nextX}: {Nav.Failure ?? "timeout"}";
            else GoToRow();
        }
    }

    private int offRow;

    public override bool UsesItem => phase is Phase.Extend or Phase.Go;
    public override bool HoldStill => phase == Phase.Extend;
    public override object Detail => Plan == null ? new { note, siting } : new { row = Plan.Row, span = new[] { Plan.X0, Plan.X1 }, start = Plan.Start, doll = Plan.ThrowX, shaft = shaftDepth, pass, placed, mined, at = nextX, note, siting };
}

/// <summary>
/// Throws the Guide Voodoo Doll into the lava past the runway's far end, as a player does (the throw key,
/// Player.DropSelectedItem: the item leaves the hand toward the facing side); in lava it kills the Guide
/// and spawns the Wall of Flesh (Item.CheckLavaDeath -> NPC.SpawnWOF). Ends when the wall is there.
/// </summary>
internal sealed class DollTask(Func<RowPlan> plan) : Step
{
    private int throws, wait, rest, thrownAt = -1000;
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
        while (Row(end + dirOut, r.Row)) end += dirOut;
        int standX = gap ? r.ThrowX - dirOut * 4 : end - dirOut;
        // A throw that fell short lies on the row: pick it up again.
        if (Bag.Count(p, ItemID.GuideVoodooDoll) == 0 && Tick - thrownAt > 150 && Collect(p, [ItemID.GuideVoodooDoll], p.Center, 40f)) return;
        if (Math.Abs(p.Center.X / 16f - standX) > 1.5f || !Navigator.Grounded(p))
        {
            if (Nav.Goal is not BoxGoal b || b.X0 != standX - 1) Nav.SetGoal(new BoxGoal(standX - 1, r.Row - 1, standX - 1, r.Row - 1));
            Nav.Control(p);
            if (Nav.Failure != null || Tick > 7200) Result = "fail: cannot reach the throw spot: " + (Nav.Failure ?? "timeout");
            return;
        }
        if (gap)
            for (int x = r.ThrowX - dirOut; x != r.ThrowX + dirOut * 2; x += dirOut)
                if (Row(x, r.Row))
                {
                    Brake(p);
                    UseAt(p, Kit.PickSlot, new Point(x, r.Row));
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
