using System;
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
            for (int k = 0; k < 250 && pier < 0; k++)
            foreach (int x in new[] { ux - dirToCenter * k, ux + dirToCenter * k })
            {
                if (x < x0 || x > x1 || !Hard(x, r)) continue;
                bool ok = true;
                for (int y = Main.UnderworldLayer - 40; y < r && ok; y++)
                    for (int cx = x - 1; cx <= x + 1 && ok; cx++)
                    {
                        Tile t = Main.tile[cx, y];
                        if (t.LiquidAmount > 0 || t.HasTile && t.TileType == TileID.Hellstone) ok = false;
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
                best = new RowPlan { Row = r, X0 = Math.Min(far, ux), X1 = Math.Max(far, ux), Start = pier, ThrowX = throwX };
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
                // Down the hellevator onto the pier (natural ground at the row's height), then along the row.
                Nav.SetGoal(new BoxGoal(Plan.Start - 1, Plan.Row - 1, Plan.Start - 1, Plan.Row - 1));
                nextX = Plan.Start + Dir;
                phase = Phase.Go;
                phaseTicks = 0;
                break;
            case Phase.Go:
            {
                Point n = Navigator.NodeOf(p);
                if (Navigator.Grounded(p) && n.Y + 1 == Plan.Row && Math.Abs(n.X + 1 - Plan.Start) <= 3)
                {
                    phase = Phase.Extend;
                    phaseTicks = 0;
                    break;
                }
                // Already part-built (a retry): walk onto the laid row anywhere.
                if (IsRow(n.X + 1, Plan.Row) && Navigator.Grounded(p) && n.Y + 1 == Plan.Row)
                {
                    phase = Phase.Extend;
                    break;
                }
                Nav.Control(p);
                if (Nav.Failure != null || phaseTicks > 36000) Result = "fail: cannot get onto the row: " + (Nav.Failure ?? "timeout");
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

    private void Extend(Player p)
    {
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
        // Clear the body's way at the next column (rows above the row), then the cell itself if a plant.
        for (int y = Plan.Row - 3; y < Plan.Row; y++)
        {
            var c = new Point(nextX, y);
            Tile t = Main.tile[c.X, c.Y];
            if (!t.HasTile || !Hard(c.X, c.Y) && !Main.tileCut[t.TileType]) continue;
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
            UseAt(p, slot, cell);
            if (++placeTicks > 240) Result = $"fail: platform at {cell} did not take";
            else if (placeTicks == 1) placed++;
            return;
        }
        int stand = nextX - Dir * 4;
        if (Nav.Goal is not BoxGoal b || b.X0 != stand - 1)
            Nav.SetGoal(new BoxGoal(stand - 1, Plan.Row - 1, stand - 1, Plan.Row - 1));
        Nav.Control(p);
        if (Nav.Failure != null || phaseTicks > 1800) Result = $"fail: walking the row stopped at x {nextX}: {Nav.Failure ?? "timeout"}";
    }

    public override bool UsesItem => phase == Phase.Extend;
    public override bool HoldStill => phase == Phase.Extend;
    public override object Detail => Plan == null ? new { note, siting } : new { row = Plan.Row, span = new[] { Plan.X0, Plan.X1 }, start = Plan.Start, doll = Plan.ThrowX, pass, placed, mined, at = nextX, note, siting };
}

/// <summary>
/// Throws the Guide Voodoo Doll into the lava past the runway's far end, as a player does (the throw key,
/// Player.DropSelectedItem: the item leaves the hand toward the facing side); in lava it kills the Guide
/// and spawns the Wall of Flesh (Item.CheckLavaDeath -> NPC.SpawnWOF). Ends when the wall is there.
/// </summary>
internal sealed class DollTask(Func<RowPlan> plan) : Step
{
    private int throws, wait;

    public override void Start(Player p)
    {
        if (plan() == null) Result = "fail: no runway";
        else if (Bag.Count(p, ItemID.GuideVoodooDoll) == 0) Result = "fail: no Guide Voodoo Doll";
    }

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
        // Stand two tiles in from the end above the lava, facing out.
        int standX = r.ThrowX - dirOut * 2;
        if (Math.Abs(p.Center.X / 16f - standX) > 1.5f || !Navigator.Grounded(p))
        {
            if (Nav.Goal is not BoxGoal b || b.X0 != standX - 1) Nav.SetGoal(new BoxGoal(standX - 1, r.Row - 1, standX - 1, r.Row - 1));
            Nav.Control(p);
            if (Nav.Failure != null || Tick > 7200) Result = "fail: cannot reach the throw spot: " + (Nav.Failure ?? "timeout");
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
        if (slot < 0)
        {
            // Thrown: give it time to sink in.
            if (++wait > 600) Result = Main.wofNPCIndex >= 0 ? "success" : "fail: the doll did not reach the lava";
            return;
        }
        slot = Bag.Hold(p, slot);
        if (p.inventory[p.selectedItem].type != ItemID.GuideVoodooDoll || p.itemAnimation > 0) return;
        p.controlThrow = p.releaseThrow && Tick % 10 == 0;
        if (!p.controlThrow) return;
        // The throw key's own handler (Player.DropItemCheck) belongs to the client update, which a
        // dedicated server skips: after a few presses, the same drop it calls.
        if (++throws > 3) p.DropSelectedItem();
        if (throws > 30) Result = "fail: the doll would not leave the hand";
    }

    public override bool UsesItem => true;
    public override bool HoldStill => true;
    public override object Detail => new { throws, wait };
}
