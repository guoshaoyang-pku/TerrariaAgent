using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace BossPilot.Explore;

/// <summary>
/// The runners' dynamite hellevator (Classic WR, Sn0wMak3r 48:12, video 7:00-9:10: surface to
/// the underworld in ~2 minutes, picking up the blasted ore on the way). Dynamite (one per 40-tick
/// swing) lies where it lands and goes off ~295 ticks later, breaking every tile in radius 7 that
/// an explosion can break; the broken tiles drop their items. The pilot leapfrogs down the crater:
///   Climb:   pillar up `Perch` rows with Dirt (each jump puts a block on the last one; a tile
///            needs a neighbor, so a platform cannot be placed in mid-air at a jump's top).
///   Blast:   drop the sticks 3 columns aside onto the floor and wait until they have gone off.
///            The 250 px box and the radius-7 tile break reach ~7 rows up: the pillar's foot
///            goes, its top and the pilot on it stay.
///   Drop:    step off into the crater; a Cloud in a Bottle jump just over the floor resets the
///            fall (no fall damage).
///   Collect: walk to the dropped items within reach of the crater floor, then climb again there.
/// Done on reaching the underworld. Detail counts sticks, blasts, depth and the items picked up.
/// </summary>
internal sealed class HellevatorTask : TaskExec
{
    private enum Phase { Blast, Drop, Collect, Climb }
    private Phase phase = Phase.Climb;
    private int column, phaseTick, thrown, blasts, startY, cycles;
    private bool cloudUsed, jumpHeld;
    private readonly Dictionary<string, int> picked = new();
    private Dictionary<int, int> before;
    private const int SticksPerCycle = 5;
    private int cycleThrown, side = 1, pillarTop = -1, baseFloor, walkTicks;
    private const int Perch = 12;

    public override string Mode => phase.ToString();

    public override object Detail => new
    {
        thrown, blasts, cycles, depth = (int)(Main.LocalPlayer.Bottom.Y / 16f) - startY,
        picked,
    };

    public override void Start(Player p)
    {
        column = (int)(p.Center.X / 16f);
        startY = (int)(p.Bottom.Y / 16f);
        before = Inventory(p);
    }

    private static Dictionary<int, int> Inventory(Player p)
    {
        var d = new Dictionary<int, int>();
        for (int i = 0; i < 58; i++)
            if (!p.inventory[i].IsAir) d[p.inventory[i].type] = d.GetValueOrDefault(p.inventory[i].type) + p.inventory[i].stack;
        return d;
    }

    private void Tally(Player p)
    {
        picked.Clear();
        foreach (var (type, n) in Inventory(p))
        {
            int gain = n - before.GetValueOrDefault(type);
            if (gain > 0 && type != ItemID.Dynamite) picked[Lang.GetItemNameValue(type)] = gain;
        }
    }

    private int LiveSticks(Player p)
    {
        int n = 0;
        foreach (Projectile pr in Main.projectile)
            if (pr.active && pr.type == ProjectileID.Dynamite && pr.owner == p.whoAmI)
            {
                n++;
                if (pr.timeLeft == 3) blasts++;
            }
        return n;
    }

    /// <summary>First solid row at or below `from` in the columns under the pilot.</summary>
    private static int Floor(Player p, int from)
    {
        int x0 = (int)(p.position.X / 16f), x1 = (int)((p.position.X + p.width - 1) / 16f);
        for (int y = from; y < Main.maxTilesY - 10; y++)
            for (int x = x0; x <= x1; x++)
            {
                Tile t = Main.tile[x, y];
                if (t.HasTile && (Main.tileSolid[t.TileType] || Main.tileSolidTop[t.TileType])) return y;
            }
        return Main.maxTilesY - 10;
    }

    /// <summary>First solid row at or below `from` in column x.</summary>
    private static int FloorAt(int x, int from)
    {
        for (int y = from; y < Main.maxTilesY - 10; y++)
            if (Main.tile[x, y].HasTile && Main.tileSolid[Main.tile[x, y].TileType]) return y;
        return Main.maxTilesY - 10;
    }

    /// <summary>
    /// The nearest column (within 8) whose floor is solid and whose `Perch` + 3 cells above it are
    /// air or cuttable plants: a tree trunk in the way stops a pillar (a block cannot replace it).
    /// </summary>
    private static int PillarColumn(int x, int floor)
    {
        for (int k = 0; k <= 16; k++)
        {
            int c = x + (k % 2 == 0 ? k / 2 : -(k + 1) / 2);
            Tile f = Main.tile[c, floor];
            if (!f.HasTile || !Main.tileSolid[f.TileType]) continue;
            bool clear = true;
            for (int y = floor - Perch - 3; y < floor && clear; y++)
            {
                Tile t = Main.tile[c, y];
                clear = !t.HasTile || Main.tileCut[t.TileType];
            }
            if (clear) return c;
        }
        return x;
    }

    private void Go(Phase next)
    {
        Nav.Log?.Invoke($"hellevator {phase} -> {next} at tick {Tick}, thrown {thrown}, blasts {blasts}");
        phase = next;
        phaseTick = 0;
    }

    public override void Control(Player p)
    {
        Tick++;
        phaseTick++;
        int live = LiveSticks(p);
        if (Tick % 60 == 0) Tally(p);
        int feet = (int)(p.Bottom.Y / 16f);
        if (feet > Main.UnderworldLayer + 2 && Navigator.Grounded(p))
        {
            Tally(p);
            Result = "success";
            return;
        }
        if (p.statLife < p.statLifeMax2 / 2 && p.potionDelay == 0) p.QuickHeal();
        // Stay over the shaft's column.
        float dx = column * 16f + 8f - p.Center.X;
        bool hold = phase is Phase.Blast or Phase.Climb;
        if (hold)
        {
            p.controlRight = dx > 4f || Math.Abs(dx) <= 4f && p.velocity.X < -0.3f;
            p.controlLeft = dx < -4f || Math.Abs(dx) <= 4f && p.velocity.X > 0.3f;
        }
        // Any long fall (a cave under the crater): the cloud jump a few rows over the floor resets it.
        if (p.velocity.Y > 6f && p.Bottom.Y / 16f - p.fallStart > 20f && Floor(p, feet) - feet <= 4)
        {
            p.controlJump = !jumpHeld;
            jumpHeld = p.controlJump;
        }
        // Low on breath under water: swim up.
        if (p.wet && p.breath < p.breathMax / 3)
        {
            p.controlJump = !jumpHeld;
            jumpHeld = p.controlJump;
            if (Tick % 60 == 0) Nav.Log?.Invoke($"breath {p.breath}/{p.breathMax}: swim up");
            return;
        }
        // A stick that came to rest within its blast box of the pilot (it caught the pillar's edge):
        // one blast does ~240 to its owner, so step off away from it before the fuse ends.
        foreach (Projectile pr in Main.projectile)
            if (pr.active && pr.type == ProjectileID.Dynamite && pr.owner == p.whoAmI && pr.timeLeft < 120
                && Math.Abs(pr.Center.X - p.Center.X) < 9 * 16f && Math.Abs(pr.Center.Y - p.Center.Y) < 9 * 16f)
            {
                bool right = pr.Center.X < p.Center.X;
                p.controlRight = right;
                p.controlLeft = !right;
                p.controlUseItem = false;
                // Against the crater wall: jump (pulsed, a jump needs a fresh press) to get over it.
                if (Math.Abs(p.velocity.X) < 0.5f) p.controlJump = !jumpHeld;
                jumpHeld = p.controlJump;
                if (Tick % 30 == 0) Nav.Log?.Invoke($"dodge stick at {pr.Center / 16f} fuse {pr.timeLeft}");
                return;
            }
        switch (phase)
        {
            case Phase.Blast:
            {
                if (p.inventory[Kit.DynamiteSlot].stack <= 0) { Result = "fail: out of dynamite"; return; }
                // Drop the sticks beside the perch, onto the crater floor.
                if (cycleThrown < SticksPerCycle)
                {
                    if (p.itemAnimation == 0) p.selectedItem = Kit.DynamiteSlot;
                    // Level with the pillar top, 3 columns aside: the stick arcs off the side and drops
                    // to the crater floor (aimed at the floor itself, it hit the pillar top by the pilot).
                    Navigator.Aim(new Point(column + 3 * side, feet));
                    bool press = p.selectedItem == Kit.DynamiteSlot && p.itemAnimation == 0 && Navigator.Grounded(p) && (Tick & 1) == 0;
                    p.controlUseItem = press;
                    if (press) { thrown++; cycleThrown++; }
                }
                else if (live == 0 && p.itemAnimation == 0)
                {
                    cycleThrown = 0;
                    cycles++;
                    cloudUsed = false;
                    Go(Phase.Drop);
                }
                if (phaseTick > 900) { Result = "fail: blast stalled"; return; }
                break;
            }
            case Phase.Drop:
            {
                // Off the pillar toward the crater; cloud-jump a few rows over the floor to cancel the fall.
                if (phaseTick < 30 && Navigator.Grounded(p))
                {
                    p.controlRight = side > 0;
                    p.controlLeft = side < 0;
                }
                int floor = Floor(p, feet);
                if (!cloudUsed && p.velocity.Y > 4f && floor - feet <= 4 && floor - feet >= 1 && (p.Bottom.Y / 16f - p.fallStart) > 15f)
                {
                    p.controlJump = true;
                    cloudUsed = true;
                }
                // Standing after 1.5 s without getting lower: those blasts left this side; carry on from here.
                if (phaseTick > 20 && Navigator.Grounded(p) && (p.Bottom.Y / 16f > pillarTop + 2 || phaseTick > 90))
                {
                    column = (int)(p.Center.X / 16f);
                    side = -side;
                    Go(Phase.Collect);
                }
                if (phaseTick > 600) { Result = "fail: drop stalled"; return; }
                break;
            }
            case Phase.Collect:
            {
                Item best = null;
                float bd = 11 * 16f;
                foreach (Item it in Main.item)
                    if (it.active && it.stack > 0 && Math.Abs(it.Center.Y - p.Center.Y) < 6 * 16f
                        && FloorAt((int)(it.Center.X / 16f), feet - 3) - feet <= 3)
                    {
                        float d = Math.Abs(it.Center.X - p.Center.X);
                        if (d < bd) { bd = d; best = it; }
                    }
                if (best != null && phaseTick < 150)
                {
                    p.controlRight = best.Center.X > p.Center.X + 8f;
                    p.controlLeft = best.Center.X < p.Center.X - 8f;
                }
                else
                {
                    // Back over the column to climb.
                    p.controlRight = dx > 4f;
                    p.controlLeft = dx < -4f;
                    if (Math.Abs(dx) <= 6f && Navigator.Grounded(p)) Go(Phase.Climb);
                    if (phaseTick > 400) Go(Phase.Climb);
                }
                break;
            }
            case Phase.Climb:
            {
                // Pillar: jump, and once the feet clear the top block put the next one on it. The
                // floor is the pillar column's own (the pilot's two columns can disagree, and a block
                // over the other one has no neighbor to attach to).
                int floor = FloorAt(column, feet - 1);
                // Standing on a ledge (or an old pillar's top) over a pit at least a perch deep: that is
                // a perch already, blast from here.
                if (Navigator.Grounded(p) && FloorAt((int)(p.Center.X / 16f), feet) - feet >= Perch)
                {
                    column = (int)(p.Center.X / 16f);
                    Go(Phase.Blast);
                    break;
                }
                if (phaseTick == 1)
                {
                    baseFloor = pillarTop = floor;
                    int c = PillarColumn(column, floor);
                    if (c != column) { column = c; phaseTick = 0; return; }
                }
                // Walk over to the chosen column first.
                if (Math.Abs(dx) > 6f && Navigator.Grounded(p))
                {
                    // Cannot get there (a wall, water): pillar where it stands.
                    if (++walkTicks > 120) { column = (int)(p.Center.X / 16f); walkTicks = 0; }
                    phaseTick = 0;
                    break;
                }
                walkTicks = 0;
                // A jump needs a fresh press (releaseJump): press on alternate grounded ticks.
                if (Navigator.Grounded(p))
                {
                    pillarTop = floor;
                    if (baseFloor - pillarTop >= Perch) { Go(Phase.Blast); break; }
                    p.controlJump = !jumpHeld;
                }
                // In water a fresh press jumps again in the air (swimming): pulse to rise.
                else p.controlJump = p.wet ? !jumpHeld : jumpHeld && p.velocity.Y < 0f;
                jumpHeld = p.controlJump;
                if (p.itemAnimation == 0) p.selectedItem = Kit.BlockSlot;
                var cell = new Point(column, pillarTop - 1);
                Navigator.Aim(cell);
                p.controlUseItem = p.selectedItem == Kit.BlockSlot && p.Bottom.Y < cell.Y * 16f - 1f && !(Main.tile[cell.X, cell.Y].HasTile && Main.tileSolid[Main.tile[cell.X, cell.Y].TileType]);
                if (phaseTick % 30 == 0)
                    Nav.Log?.Invoke($"climb t{phaseTick} feet {feet} floor {floor} base {baseFloor} top {pillarTop} cell {cell} has {Main.tile[cell.X, cell.Y].HasTile} sel {p.selectedItem} {p.inventory[p.selectedItem].Name}x{p.inventory[p.selectedItem].stack} anim {p.itemAnimation} use {p.controlUseItem} target {Player.tileTargetX},{Player.tileTargetY} vy {p.velocity.Y:F2} bottom {p.Bottom.Y / 16f:F2}");
                if (phaseTick > 1800) { Result = "fail: pillar stalled"; return; }
                break;
            }
        }
    }
}
