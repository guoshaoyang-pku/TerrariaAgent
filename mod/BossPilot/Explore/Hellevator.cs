using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Common.Tactics;

namespace BossPilot.Explore;

/// <summary>
/// The runners' dynamite hellevator (Classic WR, Sn0wMak3r 48:12, video 7:00-9:10: surface to the
/// underworld in ~2 minutes). A stick lies where it lands and goes off ~297 ticks later, breaking
/// the tiles around it; every live stick lying on the floor then falls to the new floor, so a
/// stick thrown every 40 ticks keeps a chain going down ~6 rows a blast (~2.4 px/tick).
///
/// The pilot rides the chain down under Featherfall (Player.cs: max fall 10/3 px/tick, 1 px/tick
/// holding up, full speed holding down, and no fall damage): it falls at the potion's pace while
/// the live sticks are well below, hovers (holding up) when it gets within `Near` rows of them, and
/// latches the grappling hook onto the shaft wall when even hovering would bring it into a blast
/// box (a stalled chain). Each stick's aim is searched with StickSim: the angle whose stick goes
/// off deepest, at least `Clear` rows under the pilot. To start a chain, or restart a dead one
/// from the floor, it throws at its feet and jumps holding up: under Featherfall a hover jump
/// rises ~20 rows, out of the box, and sinks back at 1 px/tick.
/// Done on entering the underworld. Detail counts sticks, blasts, depth and items picked up.
/// </summary>
internal sealed class HellevatorTask : TaskExec
{
    private int startY, thrown, blasts, hooks, restarts;
    private bool jumpHeld;
    private readonly Dictionary<string, int> picked = new();
    private Dictionary<int, int> before;
    private const int Near = 13, Clear = 10, MaxLive = 8;
    private string state = "start";
    private float holeX, deepest;
    private int stuck, shift, blocked;
    private bool noHook;
    private int exposedTicks, idle;
    private readonly Dictionary<int, (Vector2 at, int fuse)> predicted = new();

    public override string Mode => state;

    public override object Detail => new
    {
        thrown, blasts, hooks, restarts, depth = (int)(Main.LocalPlayer.Bottom.Y / 16f) - startY, picked,
    };

    public override void Start(Player p)
    {
        startY = (int)(p.Bottom.Y / 16f);
        holeX = p.Center.X;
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

    /// <summary>
    /// The aim (radians) whose stick goes off deepest, within 4 columns of the hole, while its blast
    /// box stays `Clear` rows under the pilot; NaN when no angle is. Straight down is tried first
    /// and kept on ties. (Unanchored, "deepest" rolled sticks down a hillside 40 tiles away.)
    /// </summary>
    private static float BestAim(Player p, float holeX, out Vector2 at)
    {
        float best = float.NaN, bestY = float.MinValue;
        at = Vector2.Zero;
        float floorY = p.Bottom.Y + Clear * 16f;
        // The throw leaves a tick later from where the pilot has moved by then, and near a ledge's
        // edge a few pixels decide between falling past it and resting on it beside the pilot: an
        // angle scores by its worst outcome over small shifts of the start and the angle.
        Vector2 from = p.Center + p.velocity;
        for (int k = 0; k < 48; k++)
        {
            float a = MathHelper.PiOver2 + (k % 2 == 0 ? 1 : -1) * (k + 1) / 2 * (MathHelper.TwoPi / 48f);
            Vector2 worst = new(0, float.MaxValue);
            foreach (var (dx, da) in Jitter)
            {
                var r = StickSim.Throw(from + new Vector2(dx, 0), a + da);
                if (r.At.Y < worst.Y) worst = r.At;
            }
            if (worst.Y - 125f < floorY || Math.Abs(worst.X - holeX) > 5 * 16f) continue;
            if (worst.Y > bestY + 8f) { bestY = worst.Y; best = a; at = worst; }
        }
        return best;
    }

    private static readonly (float dx, float da)[] Jitter = [(0f, 0f), (-4f, -0.035f), (4f, 0.035f)];

    public override void Control(Player p)
    {
        Tick++;
        if (Tick % 60 == 0) Tally(p);
        int feet = (int)(p.Bottom.Y / 16f);
        if (feet > Main.UnderworldLayer + 2)
        {
            Tally(p);
            Result = "success";
            return;
        }
        if (p.inventory[Kit.DynamiteSlot].stack <= 0) { Result = "fail: out of dynamite"; return; }
        if (p.statLife < p.statLifeMax2 / 2 && p.potionDelay == 0) p.QuickHeal();

        // The live sticks, by where each will go off (StickSim from its position, velocity and fuse;
        // refreshed every 5 ticks): the pilot keeps `Clear` rows over every predicted blast within
        // 9 columns of it. Going by where sticks were, it dived onto the floor a falling stick was
        // about to reach.
        int live = 0;
        foreach (Projectile pr in Main.projectile)
        {
            if (!pr.active || pr.type != ProjectileID.Dynamite || pr.owner != p.whoAmI) continue;
            live++;
            if (pr.timeLeft == 3)
            {
                blasts++;
                // The hole follows the blasts that stay near it (not a stick that bounced away).
                if (Math.Abs(pr.Center.X - holeX) < 6 * 16f) holeX = pr.Center.X;
                // A floor the blasts cannot break (a chest, a stuck stick): dig around it.
                if (pr.Center.Y > deepest + 16f) { deepest = pr.Center.Y; stuck = 0; }
                else if (++stuck >= 6)
                {
                    stuck = 0;
                    shift = shift <= 0 ? 6 : -6;
                    holeX += shift * 16f;
                    Nav.Log?.Invoke($"chain stalled at row {deepest / 16f:F0}: hole moves to column {holeX / 16f:F0}");
                }
                if (blasts % 10 == 0) Nav.Log?.Invoke($"blast {blasts} at {pr.Center / 16f} pilot {p.Center / 16f} {state}");
            }
            if (Tick % 5 == 0 || !predicted.ContainsKey(pr.identity))
                predicted[pr.identity] = (StickSim.Run(pr.Center, pr.velocity, Math.Max(1, pr.timeLeft - 3), flying: true).At, pr.timeLeft);
        }
        foreach (int id in new List<int>(predicted.Keys))
        {
            Projectile q = null;
            foreach (Projectile pr in Main.projectile) if (pr.active && pr.identity == id && pr.type == ProjectileID.Dynamite) { q = pr; break; }
            if (q == null) predicted.Remove(id);
        }
        float gap = float.MaxValue;
        Vector2? threat = null;
        foreach (var (blastAt, _) in predicted.Values)
        {
            if (Math.Abs(blastAt.X - p.Center.X) > 9.5f * 16f) continue;
            // Only blasts below (or level) set the descent gap; one above is a box to leave, not a floor.
            float g = (blastAt.Y - p.Bottom.Y) / 16f;
            if (g > -3f && g < gap) { gap = g; threat = blastAt; }
        }
        bool grounded = Navigator.Grounded(p), hooked = p.grapCount > 0;

        // Vertical: fall at the potion's pace, hover near the sticks, hook the wall when even
        // hovering is too close, jump-hover off the floor when a blast is coming.
        p.controlUp = p.controlDown = false;
        // A stick stranded on a ledge above, about to go off over the pilot: dive (holding down,
        // full speed under Featherfall) and slide away from it, instead of jumping up into it.
        Vector2? above = null;
        foreach (Projectile pr in Main.projectile)
        {
            if (!pr.active || pr.type != ProjectileID.Dynamite || pr.owner != p.whoAmI || pr.timeLeft > 150 || !predicted.TryGetValue(pr.identity, out var e)) continue;
            if (e.at.Y >= p.Center.Y - 8f) continue;
            Rectangle hb = p.Hitbox;
            hb.Inflate(24, 24);
            if (StickSim.Hurts(e.at, hb)) above = e.at;
        }
        if (above is Vector2 ab)
        {
            p.controlUp = false;
            p.controlDown = true;
            p.controlJump = false;
            jumpHeld = false;
            int away = Math.Sign(p.Center.X - ab.X);
            if (away == 0) away = OpenSide(p);
            p.controlRight = away > 0;
            p.controlLeft = away < 0;
            if (p.grapCount > 0) { p.controlJump = true; jumpHeld = true; }
            state = "duck";
            return;
        }
        bool danger = threat is Vector2 tv && gap < Clear;
        if (grounded && (danger || live > 0 && gap < Clear))
        {
            p.controlJump = !jumpHeld;
            p.controlUp = true;
            state = "jump";
        }
        else if (!grounded)
        {
            // Too close to a blast to come: latch a wall where hanging is outside every predicted
            // blast box (re-latch if the current hang is not), preferring the hole's column.
            // Exposed: where the pilot will be when a stick goes off (sinking at its current rate,
            // hover's ~1.5 px/tick at least) is inside that stick's box. Checking only where it is
            // now let a hover sink into a blast in the last ticks of the fuse.
            bool exposed = gap < Clear && !Safe(p.Hitbox) || FutureHit(p);
            if (exposed && Tick % 12 == 0)
            {
                Point? hp = HookPoint(p);
                noHook = hp == null;
                if (hp is Point h)
                {
                    Navigator.Aim(h);
                    p.controlHook = true;
                    hooks++;
                }
            }
            if (!exposed) noHook = false;
            // The hang estimate can be off (a latch that still leaves the pilot in the box): after
            // 20 exposed ticks, escape anyway.
            exposedTicks = exposed ? exposedTicks + 1 : 0;
            if (exposedTicks > 20) noHook = true;
            // Nowhere safe to hang: jump (off the hook, or the Cloud in a Bottle in the air) holding
            // up; the hover jump rises ~13 rows, out of the box.
            if (exposed && noHook && !p.controlHook)
            {
                p.controlJump = !jumpHeld;
                p.controlUp = true;
                state = "escape";
                jumpHeld = p.controlJump;
                goto Horizontal;
            }
            if (hooked)
            {
                state = "hang";
                if ((gap > Near + 4 || live == 0) && Safe(p.Hitbox)) { p.controlJump = !jumpHeld; state = "release"; }
            }
            else if (gap < Near) { p.controlUp = true; state = "hover"; }
            else if (gap > 3 * Near) { p.controlDown = true; state = "dive"; }
            else state = "fall";
            if (!p.controlHook && !(hooked && p.controlJump)) p.controlJump = p.controlUp && jumpHeld && p.velocity.Y < 0f;
        }
        else
        {
            // Standing clear of every blast: go to the hole and drop in. A ledge step stops the walk,
            // so pulse a jump when pressing toward the hole gets nowhere.
            state = live > 0 ? "walk" : "floor";
            bool pressing = Math.Abs(holeX - p.Center.X) > 16f;
            blocked = pressing && Math.Abs(p.velocity.X) < 0.2f ? blocked + 1 : 0;
            if (blocked > 15) { p.controlJump = !jumpHeld; state = "step"; }
            // Standing still on a ledge while the chain digs on elsewhere: step off toward it.
            idle = Math.Abs(p.velocity.X) < 0.1f ? idle + 1 : 0;
            if (idle > 120 && live > 0)
            {
                int dir = Math.Sign(holeX - p.Center.X);
                if (dir == 0) dir = OpenSide(p);
                p.controlRight = dir > 0;
                p.controlLeft = dir < 0;
                state = "unstick";
                if (idle > 200) { p.controlJump = !jumpHeld; }
                jumpHeld = p.controlJump;
                // Still stuck: the hole runs under this ledge with no way in; blast the floor at
                // the feet (the threat logic then takes the pilot clear of it, as at the start).
                if (idle > 240 && p.itemAnimation == 0)
                {
                    p.selectedItem = Kit.DynamiteSlot;
                    Navigator.Aim(new Point((int)(p.Center.X / 16f), feet + 2));
                    p.controlUseItem = true;
                    p.controlJump = false;
                    jumpHeld = false;
                    thrown++;
                    restarts++;
                    idle = 0;
                    Nav.Log?.Invoke($"stuck on a ledge at {p.Center / 16f}: blasting the floor");
                }
                return;
            }
        }
        jumpHeld = p.controlJump;

        if (Tick % 60 == 0)
            Nav.Log?.Invoke($"dbg t{Tick} {state} pilot {p.Center.X / 16f:F1},{p.Bottom.Y / 16f:F1} v {p.velocity.X:F1},{p.velocity.Y:F1} live {live} gap {(gap > 999 ? -1 : gap):F1} threat {(threat is Vector2 tq ? $"{tq.X / 16f:F1},{tq.Y / 16f:F1}" : "-")} hole {holeX / 16f:F1} hooked {hooked} grounded {grounded}");
        Horizontal:
        // Horizontal: over the hole; out of the box sideways (11+ columns) when a stick is about to
        // blow beside the pilot (a restart on open ground, where the hover jump sinks back in time).
        float tx = holeX;
        if (threat is Vector2 th && gap < Clear && !hooked)
        {
            int away = Math.Sign(p.Center.X - th.X);
            if (away == 0) away = OpenSide(p);
            tx = th.X + away * 11 * 16f;
            state += "+dodge";
        }
        if (!hooked)
        {
            p.controlRight = tx > p.Center.X + 6f;
            p.controlLeft = tx < p.Center.X - 6f;
        }

        // Throw: keep the chain fed; on the floor with nothing live, throw at the feet and jump.
        if (p.controlHook || live >= MaxLive || p.itemAnimation > 0 && p.selectedItem == Kit.DynamiteSlot) return;
        if (p.itemAnimation == 0) p.selectedItem = Kit.DynamiteSlot;
        if (p.selectedItem != Kit.DynamiteSlot) return;
        if (grounded && live == 0)
        {
            // Start / restart: down at the feet, then the hover jump above takes it clear.
            Navigator.Aim(new Point((int)(p.Center.X / 16f), feet + 2));
            p.controlUseItem = (Tick & 1) == 0;
            if (p.controlUseItem) { thrown++; if (Tick > 10) restarts++; state = "restart"; }
            return;
        }
        // Throw only what the chain needs: none while open air (a cave) lies 20+ rows under the
        // hole (the pilot just falls through it), and no more while the queued sticks already go off
        // 30+ rows ahead. Throwing on every swing used 150-300 sticks (20 silver each).
        float front = float.MinValue;
        foreach (var (blastAt, _) in predicted.Values)
            if (Math.Abs(blastAt.X - holeX) < 6 * 16f) front = Math.Max(front, blastAt.Y);
        if (live > 0 && (front - p.Bottom.Y) / 16f > 30f) return;
        if (live == 0 && FloorAt((int)(holeX / 16f), feet) - feet > 20) return;
        float a = BestAim(p, holeX, out Vector2 at);
        if (float.IsNaN(a)) return;
        Vector2 aim = StickSim.AimPoint(p.Center, a);
        Main.mouseX = (int)(aim.X - Main.screenPosition.X);
        Main.mouseY = (int)(aim.Y - Main.screenPosition.Y);
        p.controlUseItem = (Tick & 1) == 0;
        if (p.controlUseItem)
        {
            thrown++;
            Nav.Log?.Invoke($"dbg throw {thrown} angle {MathHelper.ToDegrees(a):F0} predicted {at / 16f} from {p.Center / 16f}");
        }
    }

    /// <summary>First solid row at or below `from` in column x.</summary>
    private static int FloorAt(int x, int from)
    {
        for (int y = from; y < Main.maxTilesY - 10; y++)
            if (WorldGen.SolidTile(x, y)) return y;
        return Main.maxTilesY - 10;
    }

    /// <summary>The side with more open air at the pilot's height (for a sideways dodge).</summary>
    private static int OpenSide(Player p)
    {
        int cx = (int)(p.Center.X / 16f), cy = (int)(p.Center.Y / 16f), l = 0, r = 0;
        while (l < 14 && !WorldGen.SolidTile(cx - l - 1, cy)) l++;
        while (r < 14 && !WorldGen.SolidTile(cx + r + 1, cy)) r++;
        return r >= l ? 1 : -1;
    }

    /// <summary>Whether a stick about to go off reaches the pilot sinking at hover pace until then.</summary>
    private bool FutureHit(Player p)
    {
        // Only blasts too close to react to (within 90 ticks), at hover's sink rate: the controller
        // hovers or hooks before the others come near. Extrapolating a whole fuse flagged every
        // stick and the pilot did nothing but hook and jump.
        const float sink = 1.6f;
        foreach (Projectile pr in Main.projectile)
        {
            if (!pr.active || pr.type != ProjectileID.Dynamite || pr.owner != p.whoAmI || pr.timeLeft > 90 || !predicted.TryGetValue(pr.identity, out var e)) continue;
            if (e.at.Y < p.Center.Y - 8f) continue;
            Rectangle hb = p.Hitbox;
            hb.Offset(0, (int)(sink * Math.Max(0, pr.timeLeft - 3)));
            hb.Inflate(16, 16);
            if (StickSim.Hurts(e.at, hb)) return true;
        }
        return false;
    }

    /// <summary>Whether a hitbox (with a 1.5-tile margin) is outside every predicted blast box.</summary>
    private bool Safe(Rectangle hb)
    {
        hb.Inflate(24, 24);
        foreach (var (at, _) in predicted.Values)
            if (StickSim.Hurts(at, hb)) return false;
        return true;
    }

    /// <summary>
    /// A solid tile with air beside it, within hook reach (15 tiles), where the pilot would hang
    /// outside every predicted blast box; nearest the hole's column, then the pilot.
    /// </summary>
    private Point? HookPoint(Player p)
    {
        int cx = (int)(p.Center.X / 16f), cy = (int)(p.Center.Y / 16f);
        Point? best = null;
        float bestCost = float.MaxValue;
        for (int dx = -15; dx <= 15; dx++)
        for (int dy = -15; dy <= 6; dy++)
        {
            if (dx * dx + dy * dy > 225) continue;
            int x = cx + dx, y = cy + dy;
            if (!WorldGen.SolidTile(x, y)) continue;
            int side = !WorldGen.SolidTile(x - 1, y) ? -1 : !WorldGen.SolidTile(x + 1, y) ? 1 : !WorldGen.SolidTile(x, y + 1) ? 0 : 2;
            if (side == 2) continue;
            // Hanging spot: the pilot's hitbox beside (or under) the tile.
            var hang = new Rectangle(x * 16 + 8 + side * 18 - p.width / 2, y * 16 + (side == 0 ? 16 : 0) - p.height / 2 + 8, p.width, p.height);
            if (!Safe(hang)) continue;
            float cost = Math.Abs(hang.Center.X - holeX) / 16f + 0.5f * MathF.Sqrt(dx * dx + dy * dy);
            if (cost < bestCost) { bestCost = cost; best = new Point(x, y); }
        }
        return best;
    }
}
