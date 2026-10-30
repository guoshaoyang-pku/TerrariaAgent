using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace BossPilot.Explore;

/// <summary>
/// Minecart travel the way runners do it, built by hand: the pilot lays track from where it
/// stands toward a target column and rides its own cart along the track as it grows. Every track
/// tile is placed by using the Minecart Track item at the cursor, every block in the way is
/// mined with the pickaxe (trees with the axe); nothing is written into the world directly.
///
/// The route is planned once (Profile): one track row per column, at most one row up or down
/// from the last (adjacent track tiles frame into a slope), chosen to cut the fewest blocks in
/// the track row and the cart's headroom while hugging the ground (track needs no support, so it
/// spans dips and water as a bridge).
///
/// Laying: mount the cart on the first tile, then each tick do one thing at the frontier within
/// reach (cut a blocking cell, else place the next track tile), and roll the cart forward while
/// the frontier is more than a few tiles ahead. Riding (rail_ride): mount and hold the direction
/// to the end of the track.
/// </summary>
internal sealed class RailTask : TaskExec
{
    /// <summary>Rows over the track the cart needs clear: the mounted pilot is 52 px tall, a quarter into the fourth row.</summary>
    public const int Headroom = 4;
    private const int Lead = 4;

    private readonly int targetX;
    private readonly bool ride, planned;
    private int x0, dir, n;
    private int[] rows;
    private int frontier = -1, phase, workTicks, stuckTicks, lastK = int.MinValue, offTrack, workSlot;
    private int placed, mined, chopped, mountTries, derails, mountTicks;
    private double layStart, rideStart;
    private Point workCell = new(-1, -1);
    private bool workWasTile;
    private string note;
    private readonly Queue<object> trace = new();
    private Miner miner;
    private string waitingOn;

    public RailTask(int targetX, bool ride)
    {
        this.targetX = targetX;
        this.ride = ride;
    }

    /// <summary>Lays a planned track: one row per column from column x0 in direction dir (the flying route's run-up and pads).</summary>
    public RailTask(int x0, int dir, int[] rows)
    {
        planned = true;
        this.x0 = x0;
        this.dir = dir;
        this.rows = rows;
        n = rows.Length;
        targetX = x0 + dir * (n - 1);
    }

    public override void Start(Player p)
    {
        if (rows != null)
        {
            miner = new Miner(p, p.inventory[Kit.PickSlot]);
            Common.Recording.StateRecorder.Mark($"rail lay {x0}->{targetX} planned");
            return;
        }
        x0 = (int)(p.Center.X / 16f);
        dir = targetX >= x0 ? 1 : -1;
        n = Math.Abs(targetX - x0) + 1;
        if (ride)
        {
            phase = 3;
            return;
        }
        int feet = (int)((p.position.Y + p.height) / 16f) - 1;
        miner = new Miner(p, p.inventory[Kit.PickSlot]);
        rows = Profile(x0, dir, n, feet, miner);
        Common.Recording.StateRecorder.Mark($"rail lay {x0}->{targetX} row {feet}");
    }

    /// <summary>
    /// Track row per column by dynamic programming: cost = blocks to cut in the row and the
    /// headroom above it (a block this pickaxe cannot break, like Crimstone below 65% power, is a
    /// wall), plus a little per tile of height above the ground (a bridge) and per slope change;
    /// consecutive rows differ by at most one.
    /// </summary>
    internal static int[] Profile(int x0, int dir, int n, int startRow, Miner miner)
    {
        const int Span = 80;
        int lo = startRow - Span, hi = startRow + Span, H = hi - lo + 1;
        var cost = new float[n, H];
        var from = new sbyte[n, H];
        for (int k = 0; k < n; k++)
        {
            int x = x0 + dir * k;
            int ground = Ground(x, lo, hi + Headroom + 4);
            for (int j = 0; j < H; j++)
            {
                int r = lo + j;
                float c = CellCost(x, r, miner);
                if (ground > r + 1) c += 0.15f * Math.Min(ground - r - 1, 30);
                if (k == 0) { cost[0, j] = r == startRow ? c : float.MaxValue; continue; }
                float best = float.MaxValue;
                sbyte arg = 0;
                for (int d = -1; d <= 1; d++)
                {
                    int pj = j + d;
                    if (pj < 0 || pj >= H || cost[k - 1, pj] == float.MaxValue) continue;
                    float v = cost[k - 1, pj] + (d != 0 ? 0.3f : 0f);
                    if (v < best) { best = v; arg = (sbyte)d; }
                }
                cost[k, j] = best == float.MaxValue ? float.MaxValue : best + c;
                from[k, j] = arg;
            }
        }
        int bj = 0;
        for (int j = 1; j < H; j++) if (cost[n - 1, j] < cost[n - 1, bj]) bj = j;
        var rows = new int[n];
        for (int k = n - 1; k >= 0; k--)
        {
            rows[k] = lo + bj;
            bj += from[k, bj];
        }
        Level(rows);
        return rows;
    }

    /// <summary>
    /// A one-tile hump or dip (row up then straight back down) cannot frame as two slopes: the tile
    /// becomes a bumper end and the cart stops there. Levels them with their neighbors.
    /// </summary>
    internal static void Level(int[] rows)
    {
        for (bool changed = true; changed;)
        {
            changed = false;
            for (int k = 1; k < rows.Length - 1; k++)
                if (rows[k - 1] == rows[k + 1] && rows[k] != rows[k - 1])
                {
                    rows[k] = rows[k - 1];
                    changed = true;
                }
        }
    }

    /// <summary>
    /// Work to clear the track cell (x, r) and the cart's headroom: one per block to cut, 1000 for a
    /// block this pickaxe cannot break (a wall); liquid costs too, as the cart crawls through water
    /// and burns in lava (run over liquid, not in it).
    /// </summary>
    internal static float CellCost(int x, int r, Miner miner)
    {
        float c = 0f;
        for (int y = r - Headroom; y <= r; y++)
        {
            if (Blocks(x, y)) c += Main.tileAxe[Main.tile[x, y].TileType] || miner.Ticks(x, y) >= 0 ? 1f : 1000f;
            Tile lt = Main.tile[x, y];
            if (lt.LiquidAmount > 0) c += lt.LiquidType == LiquidID.Lava ? 50f : 3f;
        }
        return c;
    }

    /// <summary>The first solid block or liquid in column x (a lake's surface is the ground the track hugs).</summary>
    internal static int Ground(int x, int y0, int y1)
    {
        for (int y = y0; y <= y1; y++)
            if (Navigator.SolidTile(x, y) || Main.tile[x, y].LiquidAmount > 0) return y;
        return y1;
    }

    /// <summary>A tile the track or the cart would run into (anything but track itself).</summary>
    private static bool Blocks(int x, int y)
    {
        if (!WorldGen.InWorld(x, y, 5)) return true;
        Tile t = Main.tile[x, y];
        return t.HasTile && t.TileType != TileID.MinecartTrack && (Main.tileSolid[t.TileType] || Main.tileAxe[t.TileType] || !Main.tileCut[t.TileType]);
    }

    private static string Describe(int x, int y)
    {
        Tile t = Main.tile[x, y];
        return t.HasTile ? $"{TileID.Search.GetName(t.TileType)} {t.TileFrameX}/{t.TileFrameY}{(WorldGen.CanKillTile(x, y) ? "" : " (cannot kill)")}" : "air";
    }

    private static bool Track(int x, int y) => Main.tile[x, y].HasTile && Main.tile[x, y].TileType == TileID.MinecartTrack;

    public override void Control(Player p)
    {
        Tick++;
        switch (phase)
        {
            case 0: Mount(p); break;
            case 1: Lay(p); break;
            case 3: RideStart(p); break;
            case 4: Ride(p); break;
        }
    }

    /// <summary>
    /// Lays the first tile under the pilot's feet (at the start) and gets in the cart: QuickMount
    /// shoots the minecart hook at the nearest track (Common.Movement.Cart.TryMount), so after a
    /// derail it puts the cart back on the laid track.
    /// </summary>
    private void Mount(Player p)
    {
        int r = rows[0];
        if (frontier < 0 && !Track(x0, r))
        {
            // Cut what stands in the first cell or the cart's headroom over it, then place. A first
            // tile that stays out of reach or unplaced is a stall: fail with a dump, do not wait.
            Point at = new(x0, r);
            for (int y = r - Headroom; y <= r; y++)
                if (Blocks(x0, y)) { at = new Point(x0, y); break; }
            bool cut = at.Y != r || Blocks(x0, r);
            int slot = !cut ? Kit.TrackSlot : Main.tileAxe[Main.tile[at.X, at.Y].TileType] ? Kit.AxeSlot : Kit.PickSlot;
            if (++mountTicks > 600 || !Navigator.InReach(p, at, p.inventory[slot].tileBoost) && mountTicks > 60)
            {
                Fail(p, $"first track tile {new Point(x0, r)} not placed in {mountTicks} ticks (pilot at {Navigator.NodeOf(p)}, " +
                        $"{(cut ? $"cutting {Describe(at.X, at.Y)} at {at}, below it {Describe(at.X, at.Y + 1)}, above {Describe(at.X, at.Y - 1)}" : "placing")}, " +
                        $"in reach {Navigator.InReach(p, at, p.inventory[slot].tileBoost)}, holding {p.inventory[p.selectedItem].Name} anim {p.itemAnimation})\n{Navigator.Dump(x0, r)}");
                return;
            }
            if (cut) Work(p, at, slot);
            else if (!Use(p, Kit.TrackSlot, at)) Fail(p, "no track left");
            return;
        }
        if (Common.Movement.Cart.Riding(p) && p.onTrack)
        {
            if (frontier < 0) { frontier = 0; layStart = Tick / 60.0; }
            phase = 1;
            mountTries = 0;
            return;
        }
        if (Tick % 30 == 0)
        {
            if (++mountTries > 8)
            {
                Fail(p, $"could not mount the cart on {new Point(x0, r)} from {Navigator.NodeOf(p)}: over the track {Describe(x0, r - 1)} / {Describe(x0, r - 2)} / {Describe(x0, r - 3)}\n{Navigator.Dump(x0, r)}");
                return;
            }
            Common.Movement.Cart.TryMount(p);
        }
    }

    private void Lay(Player p)
    {
        if (!Common.Movement.Cart.Riding(p)) { phase = 0; mountTries = 0; return; }
        // Off the rails a cart cannot move, and a direction press dismounts: get out and hook back on.
        if (!p.onTrack)
        {
            if (++offTrack > 30) { p.mount.Dismount(p); derails++; offTrack = 0; phase = 0; }
            return;
        }
        offTrack = 0;
        int k = (int)Math.Round((p.Center.X / 16f - 0.5f - x0) * dir);
        if (Tick % 60 == 0)
        {
            trace.Enqueue(new[] { Tick, k, frontier, (int)(p.velocity.X * 100), rows[Math.Clamp(k, 0, n - 1)] });
            if (trace.Count > 20) trace.Dequeue();
        }
        // Work on the nearest unfinished column within reach: cut what blocks it, then place track.
        bool acted = false;
        waitingOn = "nothing";
        for (int c = frontier + 1; c < n && c <= k + Lead + 2 && !acted; c++)
        {
            int x = x0 + dir * c, r = rows[c];
            Point cell = new(-1, -1);
            for (int y = r - Headroom; y <= r && cell.X < 0; y++)
                if (Blocks(x, y)) cell = new Point(x, y);
            if (cell.X >= 0)
            {
                Tile t = Main.tile[cell.X, cell.Y];
                int slot = Main.tileAxe[t.TileType] ? Kit.AxeSlot : Kit.PickSlot;
                if (slot == Kit.PickSlot && miner.Ticks(cell.X, cell.Y) < 0)
                {
                    Fail(p, $"the pickaxe cannot break {TileID.Search.GetName(t.TileType)} at {cell} and the route found no way round\n{Navigator.Dump(cell.X, cell.Y)}");
                    return;
                }
                if (!Navigator.InReach(p, cell, p.inventory[slot].tileBoost)) { waitingOn = $"cut {cell} out of reach"; break; }
                Work(p, cell, slot);
                acted = true;
                break;
            }
            if (!Track(x, r))
            {
                Point at = new(x, r);
                if (!Navigator.InReach(p, at, p.inventory[Kit.TrackSlot].tileBoost)) { waitingOn = $"track {at} out of reach"; break; }
                Work(p, at, Kit.TrackSlot);
                acted = true;
                break;
            }
            frontier = c;
        }
        // Creep toward the frontier: the cart gains only 0.04 px/tick per tick and brakes at twice
        // that, so the target speed falls to zero one tile short of the last track tile.
        int ahead = frontier - k;
        float v = p.velocity.X * dir, want = Math.Clamp((ahead - 1) * 0.5f, 0f, 3f);
        if (v < want - 0.15f) Press(p, dir);
        else if (v > want + 0.15f) Press(p, -dir);
        if (frontier >= n - 1 && k >= n - 3 && Math.Abs(p.velocity.X) < 0.3f)
        {
            Settle();
            Common.Recording.StateRecorder.Mark($"rail laid {n} columns in {Tick / 60.0 - layStart:F1} s");
            // A planned segment leaves the pilot in the cart: the caller has more to do from it (hammer a ramp end).
            if (!planned) GetOut(p);
            Result = "success";
            return;
        }
        // No progress for a long stretch: give up with a dump.
        if (k != lastK || acted) { lastK = k; stuckTicks = 0; }
        else if (++stuckTicks > 600)
            Fail(p, $"stuck at column {k} frontier {frontier} ({waitingOn}; pilot {p.position / 16f} v {p.velocity} onTrack {p.onTrack}; rows {string.Join(",", rows[Math.Max(0, frontier - 3)..Math.Min(n, frontier + 5)])})\n{Navigator.Dump(x0 + dir * Math.Max(k, 0), rows[Math.Clamp(k, 0, n - 1)])}");
    }

    /// <summary>One work tick on a cell with the item in a slot; what got done is counted when the work moves on.</summary>
    private void Work(Player p, Point cell, int slot)
    {
        if (cell != workCell || slot != workSlot)
        {
            Settle();
            workCell = cell;
            workSlot = slot;
            workWasTile = Main.tile[cell.X, cell.Y].HasTile;
            workTicks = 0;
        }
        if (++workTicks > 400) { Fail(p, $"could not clear or place at {cell}\n{Navigator.Dump(cell.X, cell.Y)}"); return; }
        Use(p, slot, cell);
    }

    private void Settle()
    {
        if (workCell.X < 0) return;
        if (workSlot == Kit.TrackSlot) { if (Track(workCell.X, workCell.Y)) placed++; }
        else if (workWasTile && !Main.tile[workCell.X, workCell.Y].HasTile) { if (workSlot == Kit.AxeSlot) chopped++; else mined++; }
        workCell = new Point(-1, -1);
    }

    /// <summary>Selects the slot (between swings) and uses it at the cell; false when the slot is empty.</summary>
    private static bool Use(Player p, int slot, Point cell)
    {
        if (p.inventory[slot].IsAir) return false;
        if (p.itemAnimation == 0) p.selectedItem = slot;
        Navigator.Aim(cell);
        p.controlUseItem = p.selectedItem == slot;
        return true;
    }

    private static void Press(Player p, int d)
    {
        p.controlLeft = d < 0;
        p.controlRight = d > 0;
    }

    private void RideStart(Player p)
    {
        if (Common.Movement.Cart.Riding(p) && p.onTrack)
        {
            mountTries = 0;
            rideStart = Tick / 60.0;
            Common.Recording.StateRecorder.Mark($"rail ride -> {targetX}");
            phase = 4;
            return;
        }
        if (Tick % 30 == 0 && ++mountTries > 8)
        {
            int tracks = 0, hooks = 0;
            Point c = Navigator.NodeOf(p);
            for (int i = c.X - 6; i <= c.X + 6; i++)
            for (int j = c.Y - 6; j <= c.Y + 6; j++)
                if (WorldGen.InWorld(i, j, 2) && Track(i, j)) tracks++;
            foreach (Projectile pr in Main.projectile)
                if (pr.active && pr.owner == p.whoAmI && pr.type == ProjectileID.TrackHook) hooks++;
            Fail(p, $"could not mount the cart: {tracks} track tiles near {c}, {hooks} hooks out, mount {p.mount.Type} active {p.mount.Active}, cart item {p.miscEquips[2].Name}");
            return;
        }
        if (Tick % 30 == 0) Common.Movement.Cart.TryMount(p);
    }

    /// <summary>
    /// Full speed toward the target, braking in time to stop on it: pressing against the motion
    /// takes 0.08 px/tick per tick (runSlowdown + runAcceleration), so the stop needs v^2 / 0.16 px.
    /// </summary>
    private void Ride(Player p)
    {
        int x = (int)(p.Center.X / 16f);
        float left = (targetX * 16f + 8f - p.Center.X) * dir, v = p.velocity.X * dir;
        if (left <= 3 * 16f && Math.Abs(p.velocity.X) < 0.3f)
        {
            note = $"rode {Tick / 60.0 - rideStart:F1} s";
            GetOut(p);
            Result = "success";
            return;
        }
        if (p.onTrack)
        {
            if (v > 0f && left <= v * v / 0.16f + 24f) Press(p, -dir);
            else if (left > 24f) Press(p, dir);
        }
        if (Math.Abs(p.velocity.X) < 0.2f && Tick / 60.0 - rideStart > 2)
        {
            if (++stuckTicks > 90) Fail(p, $"cart stopped at {x}");
        }
        else stuckTicks = 0;
        if (!p.mount.Active) Fail(p, $"fell out of the cart at {x}");
    }

    /// <summary>Leaves the cart only over ground (a bridge-high dismount falls away from the rails); otherwise stays in it.</summary>
    private static void GetOut(Player p)
    {
        Point c = Navigator.NodeOf(p);
        for (int j = c.Y + 1; j <= c.Y + 4; j++)
            if (Navigator.SolidTile(c.X, j) || Navigator.SolidTile(c.X + 1, j))
            {
                p.mount.Dismount(p);
                return;
            }
    }

    private void Fail(Player p, string why)
    {
        if (p.mount.Active) p.mount.Dismount(p);
        Result = "fail: " + why;
    }

    public override object Detail => new
    {
        target = targetX, columns = n, ride, frontier, placed, mined, chopped, derails,
        trace = trace.ToArray(),
        lay_seconds = phase >= 1 && !ride ? Math.Round(Tick / 60.0 - layStart, 1) : 0,
        note,
        rows = rows == null ? null : Summary(rows),
    };

    /// <summary>The profile as (column offset, row) at each change of row, for the result row.</summary>
    private static List<int[]> Summary(int[] rows)
    {
        var l = new List<int[]>();
        for (int k = 0; k < rows.Length; k++)
            if (k == 0 || rows[k] != rows[k - 1]) l.Add([k, rows[k]]);
        return l;
    }
}
