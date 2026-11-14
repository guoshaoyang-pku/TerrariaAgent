using System;
using System.Collections.Generic;
using System.Linq;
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
internal sealed class HellevatorTask(int budget = int.MaxValue) : TaskExec
{
    // With a budget the navigator does the descending and dynamite chains run on chosen stretches only:
    // `segLimit` is the throw count at which the current stretch's chain ends.
    private bool Placed => budget != int.MaxValue;
    private bool Spent => thrown >= (Placed ? segLimit : budget);
    private bool navMode, navStarted, needGoal, slotted;
    /// <summary>
    /// Route flag "chain_first": a stock of 20+ sticks is spent from the surface before the navigator goes down. The chain's hover needs
    /// slow fall, which the route lacks (hi runs: 65 deaths in 13 descents, the pilot back at the hole on the fuse's last ticks), so
    /// the pilot stays up: three sticks at the feet, 12 columns off until they blow, then back to the rim to feed the shaft from there.
    /// </summary>
    public static bool ChainFirst;
    private enum Rim { Off, Prime, Clear, Back, Feed }
    private Rim rim;
    private int rimSide, rimTicks, rimMisses;
    /// <summary>The navigator is descending (no dynamite chain live): a crystal detour may take the controls.</summary>
    public bool Navigating => navMode;
    private int segLimit;
    private int startY, thrown, blasts, hooks, restarts;
    private bool jumpHeld;
    private readonly Dictionary<string, int> picked = new();
    private Dictionary<int, int> before;
    private const int Near = 16, Clear = 10, MaxLive = 8, Period = 40, FrontMax = 80;
    /// <summary>
    /// The ride's cadence (flag ride): the 46:32 WR throws one stick straight down about once a second while falling behind it, 78 sticks
    /// surface to hell in ~135 s, never stacking (docs/kb/wr_runs/hellevator/reference.md, research 375fdee). Route values "ride_period" /
    /// "ride_live" are not wired; these are the bench's.
    /// </summary>
    public static int RidePeriod = 60, RideMaxLive = 5;
    private int lastThrow = -1000;
    private string state = "start";
    private float holeX, deepest;
    private int stuck, shift, blocked;
    private bool noHook;
    private int exposedTicks, idle, pocket;
    private Vector2 idleFrom;
    private readonly Dictionary<int, (Vector2 at, int fuse)> predicted = new();
    private readonly Dictionary<string, int> blocked30 = new();
    /// <summary>
    /// Route flag shaft_on_plan: the column w_shaft planned the bridge for (WofRow.Last.Shaft), or -1. The navigator's goal and
    /// every chain's hole stay on it (nr/nr2: the goal re-centred on the pilot's column at each arrival, so a cave's detour
    /// moved the shaft; 12 of 18 landed 11-122 columns off the plan, on a ledge in the rock).
    /// </summary>
    public static int Column = -1;
    private bool widened;
    private int landTicks;

    /// <summary>Counts a tick on which no stick could be thrown (logged every 30 ticks).</summary>
    private void Block(string reason) => blocked30[reason] = blocked30.GetValueOrDefault(reason) + 1;

    public override string Mode => state;

    public override object Detail => new
    {
        thrown, budget = budget == int.MaxValue ? -1 : budget, blasts, hooks, restarts, perches, perchDrops, mpcRuns, mpcNone, depth = (int)(Main.LocalPlayer.Bottom.Y / 16f) - startY, picked,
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
        float minY = p.Bottom.Y + Clear * 16f;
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
            if (worst.Y < minY || Math.Abs(worst.X - holeX) > 5 * 16f) continue;
            if (worst.Y > bestY + 8f) { bestY = worst.Y; best = a; at = worst; }
        }
        return best;
    }

    private static readonly (float dx, float da)[] Jitter = [(0f, 0f), (-4f, -0.035f), (4f, 0.035f)];

    private int drinkTicks;

    /// <summary>
    /// Featherfall from the bag when the buff is missing: the potion selected and used the game's way (ItemCheck consumes it), a few
    /// ticks at most. True while drinking, so nothing else takes the item use.
    /// </summary>
    private bool DrinkFeatherfall(Player p)
    {
        if (p.HasBuff(BuffID.Featherfall)) { if (drinkTicks > 0) Nav.Log?.Invoke($"hellevator: Featherfall on after {drinkTicks} ticks"); drinkTicks = 0; return false; }
        // Keep trying for 2 s (bm7 retries: the first use after a reload did not take, the chain started without slow fall and died).
        if (drinkTicks > 120) return false;
        int slot = Array.FindIndex(p.inventory, 0, 58, it => it.type == ItemID.FeatherfallPotion && it.stack > 0);
        if (slot < 0) return false;
        drinkTicks++;
        if (p.itemAnimation > 0) return true;
        if (drinkTicks == 1 || drinkTicks % 30 == 0) Nav.Log?.Invoke($"hellevator: Featherfall potion ({p.inventory[slot].stack} held, try {drinkTicks})");
        if ((drinkTicks & 1) == 0) return true;
        p.selectedItem = slot;
        p.controlUseItem = true;
        return true;
    }

    public override void Control(Player p)
    {
        Tick++;
        if (DrinkFeatherfall(p)) { state = "drink"; return; }
        if (Tick % 60 == 0) Tally(p);
        int feet = (int)(p.Bottom.Y / 16f);
        // Into the underworld mid-fall (the shaft opening into the cavern): landed first, with the Umbrella held when there is one
        // (slow fall), else the navigator's fall reflex (the double jump). Done on the way in, hl_dig started at 10 px/tick
        // from row 1004 and the landing 60 rows down did 406 (sp3: 18 deaths "hl_dig (fall)").
        if (feet > Main.UnderworldLayer + 2 && Column > 0 && !Navigator.Grounded(p) && landTicks < 600)
        {
            if (landTicks++ == 0) Nav.Log?.Invoke($"hellevator falling into the underworld at {p.Center / 16f}: landing first");
            int um = -1;
            for (int i = 0; i < 58; i++) if (p.inventory[i].type == ItemID.Umbrella) { um = i; break; }
            if (um >= 0) { if (p.itemAnimation == 0) p.selectedItem = um; }
            else Nav.Control(p);
            state = "landing";
            return;
        }
        if (feet > Main.UnderworldLayer + 2)
        {
            if (Column > 0) Nav.Log?.Invoke($"hellevator in the underworld at column {p.Center.X / 16f:F0}, {p.Center.X / 16f - (Column + 1):+0;-0} from the planned {Column}, row {feet}");
            Tally(p);
            Result = "success";
            return;
        }
        // The ride gets nowhere (hm 2062: a lava cavern over hell, the guard vetoing every way down while the chain blew 150 sticks into the
        // cave; 900 s timeouts): 20 s without 3 rows deeper hands the descent to the navigator (hl_down).
        if (!Placed)
        {
            if (feet > rideBest + 2) { rideBest = feet; rideBestTick = Tick; }
            else if (Tick - rideBestTick > 1200) { Tally(p); Result = $"fail: ride stalled at row {feet} ({thrown} sticks)"; return; }
        }
        // Bought sticks land in any slot; the chain throws from the kit's (f32: 76 held, none thrown in 26 descents).
        if (!slotted)
        {
            slotted = true;
            int held = Array.FindIndex(p.inventory, 0, 50, it => it.type == ItemID.Dynamite);
            if (held >= 0 && held != Kit.DynamiteSlot) (p.inventory[held], p.inventory[Kit.DynamiteSlot]) = (p.inventory[Kit.DynamiteSlot], p.inventory[held]);
        }
        // A budget of what is held (a campaign that could buy few or none): spent means the navigator goes on down.
        // The slot ran dry with sticks elsewhere in the bag (hm 1836_2: a 1-stick stack moved in, 150 left behind): the next stack in.
        if (p.inventory[Kit.DynamiteSlot].stack <= 0 && p.itemAnimation == 0)
        {
            int more = Array.FindIndex(p.inventory, 0, 58, it => it.type == ItemID.Dynamite && it.stack > 0);
            if (more >= 0 && more != Kit.DynamiteSlot) (p.inventory[more], p.inventory[Kit.DynamiteSlot]) = (p.inventory[Kit.DynamiteSlot], p.inventory[more]);
        }
        if (!Spent && p.inventory[Kit.DynamiteSlot].stack <= 0)
        {
            if (budget == int.MaxValue) { Result = "fail: out of dynamite"; return; }
            budget = thrown;
            segLimit = thrown;
        }
        if ((Combat.ShaftRules ? Combat.ShaftMayHeal(p) : p.statLife < p.statLifeMax2 / 2) && p.potionDelay == 0) p.QuickHeal();

        // The live sticks, by where each will go off (StickSim from its position, velocity and fuse;
        // refreshed every 5 ticks): the pilot keeps `Clear` rows over every predicted blast within
        // 9 columns of it. Going by where sticks were, it dived onto the floor a falling stick was
        // about to reach.
        int live = 0;
        foreach (Projectile pr in Main.projectile)
        {
            if (!pr.active || pr.type != ProjectileID.Dynamite || pr.owner != p.whoAmI) continue;
            live++;
            if (pr.timeLeft == 4 && StickSim.Hurts(pr.Center, p.Hitbox))
                Nav.Log?.Invoke($"HIT COMING: stick at {pr.Center / 16f} v {pr.velocity.X:F1},{pr.velocity.Y:F1}, pilot {p.Center / 16f} v {p.velocity.X:F1},{p.velocity.Y:F1} state {state} grounded {Navigator.Grounded(p)} gap-pred {(predicted.TryGetValue(pr.identity, out var pe) ? $"{pe.at.X / 16f:F1},{pe.at.Y / 16f:F1} from fuse {pe.fuse}" : "-")}:\n" + Map(p, 9));
            if (pr.timeLeft == 3)
            {
                blasts++;
                Nav.Log?.Invoke($"dbg blast {blasts} t{Tick}");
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
        // With a stick budget: the navigator descends (caves, pickaxe, bridges) and a dynamite chain runs on
        // a stretch where the pickaxe is slowest per stick; the chain's pilot logic is the unbudgeted one.
        if (Placed)
        {
            if (!navStarted)
            {
                navStarted = true;
                navMode = needGoal = !ChainFirst || budget < 20;
                if (!navMode)
                {
                    segLimit = budget;
                    holeX = p.Center.X;
                    idle = 0;
                    rim = Rim.Prime;
                    rimSide = OpenSide(p);
                }
            }
            if (rim != Rim.Off)
            {
                RimStep(p, feet, live);
                return;
            }
            if (!navMode && Spent && live == 0) { navMode = true; needGoal = true; }
            if (navMode)
            {
                bool onPlan = Column <= 0 || Math.Abs(p.Center.X / 16f - (Column + 1)) <= 3f;
                if (Tick % 10 == 0 && onPlan && Navigator.Grounded(p) && budget - thrown >= 3 && p.itemAnimation == 0 && PlanStretch(p, feet) is int quota)
                {
                    navMode = false;
                    segLimit = Math.Min(budget, thrown + quota);
                    holeX = Column > 0 ? Column * 16f + 16f : p.Center.X;
                    idle = 0;
                    Nav.Log?.Invoke($"stretch at row {feet}: {quota} sticks (thrown {thrown}/{budget}){(Column > 0 ? $", column {p.Center.X / 16f:F0} ({p.Center.X / 16f - (Column + 1):+0;-0} from the plan)" : "")}");
                }
                else
                {
                    int col = (int)(p.Center.X / 16f);
                    // On the plan: the box under the planned columns; when the navigator finds no way into it, the old box
                    // about the pilot (logged), so the descent still goes on.
                    if (Column > 0 && !widened && Nav.Failure != null)
                    {
                        widened = true;
                        Nav.Log?.Invoke($"hellevator: no way down the planned column {Column} from {col},{feet} ({Nav.Failure}); the goal about the pilot");
                        needGoal = true;
                    }
                    if (needGoal || Nav.Arrived)
                        Nav.SetGoal(Column > 0 && !widened ? new ShaftGoal(new BoxGoal(Column - 1, Main.UnderworldLayer + 3, Column + 2, Main.UnderworldLayer + 14), Column)
                            : new BoxGoal(col - 6, Main.UnderworldLayer + 3, col + 6, Main.UnderworldLayer + 14));
                    if ((needGoal || Tick % 600 == 0) && Column > 0) Nav.Log?.Invoke($"hellevator nav at {col},{feet}: {col - (Column + 1):+0;-0} from the planned column");
                    needGoal = false;
                    state = "nav:" + Nav.Mode;
                    FollowNav(p);
                    return;
                }
            }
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
            // Walled in on that side (seed 5 died pressed against a wall for 160 ticks): hook a
            // hang spot outside the box, or go the other way.
            blocked = Math.Abs(p.velocity.X) < 0.2f ? blocked + 1 : 0;
            if (blocked > 10)
            {
                if (blocked % 12 == 0 && HookPoint(p) is Point h) { Navigator.Aim(h); p.controlHook = true; hooks++; }
                p.controlRight = away < 0;
                p.controlLeft = away > 0;
            }
            state = "duck";
            Block("duck");
            return;
        }
        bool danger = threat is Vector2 tv && gap < Clear;
        // The ride's motion search (flag ride, no budget): with sticks live, in the air or in a blast's way, the plan whose simulated body
        // clears every predicted blast at its own tick and ends deepest (hd3: in open caverns nothing to perch on, the old dodge left at fuse 9).
        // With nothing live and the pilot falling (a cavern over the lava layer), the same search steers the fall to the deepest lava-free
        // landing (bm8: 13 of 20 rides stalled at rows 680-960, the guard vetoing falls onto lava and no stick thrown over open air).
        if (!Placed && !hooked && (live > 0 && (!grounded || danger) || live == 0 && !grounded) && RideMpc(p, grounded))
        {
            jumpHeld = p.controlJump;
            goto Throw;
        }
        bool onPerch = grounded && Main.tile[(int)(p.Center.X / 16f), feet].HasTile && Main.tile[(int)(p.Center.X / 16f), feet].TileType == TileID.Platforms;
        if (onPerch && !danger)
        {
            if (live == 0 || gap > Near + 4f)
            {
                // Down through the platform, after the chain.
                p.controlDown = true;
                state = "drop";
                perchDrops++;
                jumpHeld = false;
                return;
            }
            state = "perched";
            Block("perched");
            p.controlLeft = p.controlRight = false;
            goto Throw;
        }
        if (grounded && (danger || live > 0 && gap < Clear))
        {
            // Under an overhang the hover jump only lands the pilot in a nook over its stick (seed
            // 7 died there every time): with no headroom, leave sideways instead.
            bool room = Headroom(p) >= 12;
            p.controlJump = room && !jumpHeld;
            p.controlUp = room;
            state = room ? "jump" : "jump-low";
            stuckBox = p.velocity.LengthSquared() < 0.01f ? stuckBox + 1 : 0;
            if (stuckBox == 30) Nav.Log?.Invoke($"stuck in a blast box at {p.Center / 16f} (headroom {Headroom(p)}, jump {p.jump}, velocity Y {p.velocity.Y:F2}):\n" + Map(p, 8));
        }
        else if (!grounded)
        {
            // Too close to a blast to come: latch a wall where hanging is outside every predicted
            // blast box (re-latch if the current hang is not), preferring the hole's column.
            // Exposed: where the pilot will be when a stick goes off (sinking at its current rate,
            // hover's ~1.5 px/tick at least) is inside that stick's box. Checking only where it is
            // now let a hover sink into a blast in the last ticks of the fuse.
            // A hanging pilot does not sink: only where it is now counts (seeds 5 and 11 left a safe hang
            // for the sink estimate, escaped, and fell into the box).
            bool exposed = gap < Clear && !Safe(p.Hitbox) || !hooked && FutureHit(p);
            // No grappling hook (the route never has one): a wood platform under the feet against the shaft wall stops the sink
            // instead of a latch (hr: 55 of 90 deaths own Dynamite, 29 of them "escape" in a 2-3 wide shaft with nothing to hook).
            if (PerchOn && !HasHook(p) && live > 0 && (exposed || gap < Clear + 3f) && Perch(p, feet))
            {
                p.controlLeft = p.controlRight = false;
                state = "perch";
                jumpHeld = false;
                return;
            }
            // Once escaping, no more hooks: seed 9 hooked the wall behind it every 12 ticks, which pulled
            // it back from each dodge for 140 ticks, into the blast.
            if (exposed && Tick % 12 == 0 && exposedTicks <= 20)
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
                // Boxed in (a pocket: walled on the dodge side, a ceiling over the head, nothing to
                // hook; seed 5 died standing still for 250 ticks): dig out with the pickaxe, up
                // when the ceiling is what stops the jump, else through the wall on the open side.
                pocket = Math.Abs(p.velocity.X) < 0.3f && p.velocity.Y > -0.5f ? pocket + 1 : 0;
                if (pocket > 12)
                {
                    int cx = (int)(p.Center.X / 16f), top = (int)(p.position.Y / 16f);
                    Point dig = Headroom(p) < 12 ? new Point(cx, top - 1) : new Point(cx + OpenSide(p) * 2, (int)(p.Center.Y / 16f));
                    while (!WorldGen.SolidTile(dig.X, dig.Y) && dig.Y > top - 12 && Headroom(p) < 12) dig.Y--;
                    p.selectedItem = Kit.PickSlot;
                    Navigator.Aim(dig);
                    p.controlUseItem = true;
                    state = "dig";
                    if (pocket % 60 == 13) Nav.Log?.Invoke($"boxed in at {p.Center / 16f}: digging at {dig}");
                    goto Horizontal;
                }
                goto Horizontal;
            }
            pocket = 0;
            if (hooked)
            {
                state = "hang";
                if ((gap > Near + 4 || live == 0) && Safe(p.Hitbox)) { p.controlJump = !jumpHeld; state = "release"; }
            }
            else if (gap < Near) { p.controlUp = true; state = "hover"; }
            else if (gap > 3 * Near)
            {
                // Hopping on a ledge beside the hole while the chain digs on far below counts as idle
                // too (seed 5 hopped 6000 ticks, the hop's air ticks never reaching the ledge blast).
                TrackIdle(p);
                p.controlDown = true;
                state = "dive";
            }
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
            // Idle is time without going anywhere (2+ tiles): the nudges below gave the pilot a
            // 0.16 px/tick twitch every 120 ticks that kept resetting a velocity-based count.
            TrackIdle(p);
            // On a solid plug over the chain (the sticks found a side path down; the pilot's floor
            // did not go): blast it now rather than after the whole unstick sequence.
            bool plugged = live > 0 && gap > 15f && Math.Abs(holeX - p.Center.X) < 2 * 16f && WorldGen.SolidTile((int)(holeX / 16f), feet) && WorldGen.SolidTile((int)(holeX / 16f), feet + 1);
            if ((idle > 240 || plugged && idle > 30) && p.itemAnimation == 0 && !Spent)
            {
                FloorBlast(p, feet, plugged ? "plug" : "ledge");
                Block("floorblast");
                return;
            }
            if (idle > 120 && live > 0)
            {
                int dir = Math.Sign(holeX - p.Center.X);
                if (dir == 0) dir = OpenSide(p);
                p.controlRight = dir > 0;
                p.controlLeft = dir < 0;
                state = "unstick";
                if (idle > 200) { p.controlJump = !jumpHeld; }
                jumpHeld = p.controlJump;
                Block("unstick");
                return;
            }
        }
        jumpHeld = p.controlJump;

        if (Tick % 30 == 0)
            Nav.Log?.Invoke($"dbg t{Tick} {state} pilot {p.Center.X / 16f:F1},{p.Bottom.Y / 16f:F1} v {p.velocity.X:F1},{p.velocity.Y:F1} live {live} gap {(gap > 999 ? -1 : gap):F1} threat {(threat is Vector2 tq ? $"{tq.X / 16f:F1},{tq.Y / 16f:F1}" : "-")} hole {holeX / 16f:F1} hooked {hooked} grounded {grounded} pred {string.Join(" ", predicted.Select(e => $"{e.Value.at.X / 16f:F0},{e.Value.at.Y / 16f:F0}@{e.Value.fuse}"))}");
        Horizontal:
        // Horizontal: over the hole; out of the box sideways (11+ columns) when a stick is about to
        // blow beside the pilot (a restart on open ground, where the hover jump sinks back in time).
        float tx = holeX;
        if (threat is Vector2 th && gap < Clear && !hooked)
        {
            // Right over the stick, "away" is a coin flip: take the side with room (seed 9 dodged
            // into a hillside 2 columns off and stood in the box).
            int away = Math.Abs(p.Center.X - th.X) < 3 * 16f ? OpenSide(p) : Math.Sign(p.Center.X - th.X);
            // A wall on that side (seed 9 stood beside a stick against a hillside): the other way.
            if (!SideFree(p, away, 3) && SideFree(p, -away, 3)) away = -away;
            tx = th.X + away * 11 * 16f;
            state += "+dodge";
        }
        else
        {
            // Walking back to the hole must not enter the box of a stick stranded beside it (seed 9
            // returned from a dodge and stepped into a ledge stick's box 34 ticks before it went off).
            foreach (var (blastAt, _) in predicted.Values)
            {
                float dxp = blastAt.X - p.Center.X;
                if (Math.Abs(dxp) < 9.5f * 16f || Math.Abs(blastAt.Y - p.Center.Y) > 12f * 16f) continue;
                float limit = blastAt.X - Math.Sign(dxp) * 10.5f * 16f;
                if (dxp > 0 ? tx > limit : tx < limit) tx = limit;
            }
        }
        if (!hooked)
        {
            p.controlRight = tx > p.Center.X + 6f;
            p.controlLeft = tx < p.Center.X - 6f;
        }

        Throw:
        // Throw: keep the chain fed; on the floor with nothing live, throw at the feet and jump.
        if (Tick % 30 == 0 && blocked30.Count > 0)
        {
            Nav.Log?.Invoke($"dbg nothrow t{Tick} " + string.Join(" ", blocked30.Select(e => $"{e.Key}={e.Value}")));
            blocked30.Clear();
        }
        if (Spent) { Block("budget"); return; }
        // No feeding while a blast already threatens the pilot (hq: trapped on a floor, it threw 3 more sticks at its feet).
        if (danger && !(grounded && live == 0)) { Block("danger"); return; }
        if (p.controlHook) { Block("hooked"); return; }
        if (live >= (Placed ? MaxLive : RideMaxLive)) { Block("maxlive"); return; }
        if (state == "dig") { Block("dig"); return; }
        if (p.itemAnimation > 0 && p.selectedItem == Kit.DynamiteSlot) { Block("anim"); return; }
        if (p.itemAnimation == 0) p.selectedItem = Kit.DynamiteSlot;
        if (p.selectedItem != Kit.DynamiteSlot) { Block("select"); return; }
        if (grounded && live == 0 && !Placed && Math.Abs(holeX - p.Center.X) > 3 * 16f && feet > startY + 20)
        {
            // Landed away from the hole after a steered cave fall: the chain restarts here.
            holeX = p.Center.X;
        }
        if (grounded && live == 0)
        {
            // Start / restart: down at the feet, then the hover jump above takes it clear. Only
            // from the hole's own floor: at a crater's rim the stick dug a new crater beside it
            // every time (seed 3: 6 restarts drifting 30 columns before the chain took).
            int hc = (int)(holeX / 16f);
            bool atHole = Tick <= 10 || Math.Abs(holeX - p.Center.X) < 2.5f * 16f && FloorAt(hc, feet - 2) <= feet + 1;
            if (atHole && (Tick & 1) == 0) FloorBlast(p, feet, Tick <= 10 ? "start" : "restart");
            if (!atHole) Block("restart-notathole");
            return;
        }
        // Throw only what the chain needs: none while open air (a cave) lies 20+ rows under the
        // hole (the pilot just falls through it), and no more while the queued sticks already go off
        // 30+ rows ahead. Throwing on every swing used 150-300 sticks (20 silver each).
        float front = float.MinValue;
        foreach (var (blastAt, _) in predicted.Values)
            if (Math.Abs(blastAt.X - holeX) < 6 * 16f) front = Math.Max(front, blastAt.Y);
        if (live > 0 && (front - p.Bottom.Y) / 16f > FrontMax) { Block("front-max"); return; }
        if (Tick - lastThrow < (Placed ? Period : RidePeriod)) { Block("period"); return; }
        if (live == 0 && FloorAt((int)(holeX / 16f), feet) - feet > 20) { Block("cave"); return; }
        float a = BestAim(p, holeX, out Vector2 at);
        if (float.IsNaN(a)) { Block(grounded ? "aim-nan-grounded" : "aim-nan"); return; }
        Vector2 aim = StickSim.AimPoint(p.Center, a);
        Main.mouseX = (int)(aim.X - Main.screenPosition.X);
        Main.mouseY = (int)(aim.Y - Main.screenPosition.Y);
        p.controlUseItem = (Tick & 1) == 0;
        if (p.controlUseItem)
        {
            thrown++;
            lastThrow = Tick;
            Nav.Log?.Invoke($"dbg throw {thrown} angle {MathHelper.ToDegrees(a):F0} predicted {at / 16f} from {p.Center / 16f}");
        }
    }

    /// <summary>
    /// The number of sticks to spend on the rock under the pilot, or null: the stretch of solid rows
    /// below the feet (up to 80, ending at a cave 4+ rows tall or rock the pick cannot cut) where the
    /// pickaxe's estimated time per stick saved beats a bar that falls as the descent goes on.
    /// </summary>
    private void RimStep(Player p, int feet, int live)
    {
        rimTicks++;
        float off = (p.Center.X - holeX) / 16f;
        p.controlLeft = p.controlRight = p.controlJump = false;
        state = "rim:" + rim;
        switch (rim)
        {
            case Rim.Prime:
                if (thrown >= 3)
                {
                    rim = Rim.Clear;
                    rimTicks = 0;
                }
                else if (p.itemAnimation == 0 && rimTicks % 30 == 1)
                {
                    p.selectedItem = Kit.DynamiteSlot;
                    Navigator.Aim(new Point((int)(holeX / 16f), feet + 1));
                    p.controlUseItem = true;
                    thrown++;
                }
                break;
            case Rim.Clear:
                if (Math.Abs(off) < 12f)
                {
                    (rimSide > 0 ? ref p.controlRight : ref p.controlLeft) = true;
                    if (Math.Abs(p.velocity.X) < 0.2f && Navigator.Grounded(p) && rimTicks % 20 == 0) p.controlJump = true;
                }
                if (live == 0 && rimTicks > 60)
                {
                    rim = Rim.Back;
                    rimTicks = 0;
                }
                break;
            case Rim.Back:
                // To the crater's lip: the last floor a step short of the open column.
                int next = (int)(p.Center.X / 16f) - rimSide * 2;
                if (FloorAt(next, feet) - feet > 8 || Math.Abs(off) < 2.5f || rimTicks > 420)
                {
                    rim = Rim.Feed;
                    rimTicks = 0;
                    Nav.Log?.Invoke($"rim at {p.Center / 16f}, {off:F1} columns from the hole");
                }
                else (rimSide > 0 ? ref p.controlLeft : ref p.controlRight) = true;
                break;
            case Rim.Feed:
                Brake(p);
                if (thrown >= segLimit || rimMisses > 240 || p.inventory[Kit.DynamiteSlot].stack <= 0)
                {
                    if (live > 0) break;
                    Nav.Log?.Invoke($"rim done: {thrown} thrown, {rimMisses} ticks without an aim");
                    rim = Rim.Off;
                    budget = segLimit = thrown;
                    navMode = needGoal = true;
                    break;
                }
                if (p.itemAnimation > 0 || Tick - lastThrow < Period) break;
                p.selectedItem = Kit.DynamiteSlot;
                float a = BestAim(p, holeX, out Vector2 at);
                if (float.IsNaN(a))
                {
                    rimMisses++;
                    break;
                }
                Vector2 aim = StickSim.AimPoint(p.Center, a);
                Main.mouseX = (int)(aim.X - Main.screenPosition.X);
                Main.mouseY = (int)(aim.Y - Main.screenPosition.Y);
                p.controlUseItem = true;
                thrown++;
                lastThrow = Tick;
                break;
        }
    }

    private static void Brake(Player p)
    {
        if (p.velocity.X > 0.3f) p.controlLeft = true;
        else if (p.velocity.X < -0.3f) p.controlRight = true;
    }

    private int? PlanStretch(Player p, int feet)
    {
        // The chain's start is a hover jump out of the box: it needs the headroom (not a tunnel).
        // and the side-step out of the box: open ground 10 columns either way (a surface or cave floor).
        if (Headroom(p) < 12 || !SideFree(p, 1, 10) || !SideFree(p, -1, 10)) return null;
        int cx = (int)(p.Center.X / 16f);
        var miner = new Miner(p, p.inventory[Kit.PickSlot]);
        float navTicks = 0;
        int rows = 0, air = 0, end = Math.Min(feet + 80, Main.UnderworldLayer - 3);
        for (int y = feet; y <= end; y++)
        {
            if (!WorldGen.SolidTile(cx, y)) { if (y == feet || ++air >= 4) break; navTicks += 6; rows++; continue; }
            air = 0;
            int t = miner.Ticks(cx, y);
            if (t < 0) break;
            navTicks += 2 * t + 10;
            rows++;
        }
        rows -= air;
        if (rows < 15) return null;
        int sticks = (int)Math.Ceiling(rows / 5.5f) + 1;
        float progress = Math.Clamp((feet - startY) / (float)(Main.UnderworldLayer - startY), 0f, 1f);
        float bar = 2.5f * (1f - progress);
        float saved = (navTicks - 8f * rows) / 60f / sticks;
        if (Tick % 60 == 0) Nav.Log?.Invoke($"dbg stretch row {feet} rows {rows} nav {navTicks / 60f:F0}s saved {saved:F1}s/stick bar {bar:F1}");
        if (saved < bar) return null;
        return sticks;
    }

    private void TrackIdle(Player p)
    {
        if (idle == 0 || Vector2.Distance(p.Center, idleFrom) > 32f) { idle = 1; idleFrom = p.Center; }
        else idle++;
    }

    /// <summary>
    /// Opens the floor: a stick at the feet when the hover jump can take the pilot clear, else (a
    /// ceiling within 8 rows) 9 columns to the open side, where the pilot stands just outside the
    /// blast box and the hole opens beside it.
    /// </summary>
    private void FloorBlast(Player p, int feet, string why)
    {
        int col = (int)(p.Center.X / 16f);
        // On a platform or minecart track (seed 5: 30 sticks dropped through one over the shaft, the
        // pilot never did): drop through it, or mine it when the drop does nothing.
        if (OnSolidTop(p, feet))
        {
            if (idle < 120) { p.controlDown = true; state = "drop"; idle += 30; return; }
            p.selectedItem = Kit.PickSlot;
            Navigator.Aim(new Point(col, feet));
            p.controlUseItem = true;
            state = "mine";
            if (idle % 60 == 0) Nav.Log?.Invoke($"{why} at {p.Center / 16f}: mining the platform/track under the feet");
            idle = 60;
            return;
        }
        // A gap under the feet too narrow for the pilot (20 px) but not for a stick (10 px): every
        // stick dropped through to the chain and the pilot stayed (seed 5, 190 s). Widen it.
        if (NarrowGap(p, feet) is Point neck)
        {
            p.selectedItem = Kit.PickSlot;
            Navigator.Aim(neck);
            p.controlUseItem = true;
            state = "widen";
            if (idle % 60 == 0) Nav.Log?.Invoke($"{why} at {p.Center / 16f}: widening the gap at {neck}");
            idle = 60;
            return;
        }
        bool room = Headroom(p) >= 12;
        if (!room) col += 9 * OpenSide(p);
        p.selectedItem = Kit.DynamiteSlot;
        Navigator.Aim(new Point(col, feet + 2));
        p.controlUseItem = true;
        p.controlJump = false;
        jumpHeld = false;
        thrown++;
        if (why != "start") restarts++;
        idle = 0;
        holeX = col * 16f + 8f;
        state = why;
        Nav.Log?.Invoke($"{why} at {p.Center / 16f}: floor blast at column {col} ({(room ? "headroom" : "low ceiling, beside")})");
    }

    /// <summary>
    /// An open column at the feet row under the pilot with solid tiles both sides (a 1-wide shaft):
    /// the solid tile beside it to mine, or null.
    /// </summary>
    private static Point? NarrowGap(Player p, int feet)
    {
        int x0 = (int)(p.position.X / 16f), x1 = (int)((p.position.X + p.width - 1) / 16f);
        for (int x = x0 - 1; x <= x1 + 1; x++)
        {
            if (WorldGen.SolidTile(x, feet) || !WorldGen.SolidTile(x - 1, feet) || !WorldGen.SolidTile(x + 1, feet)) continue;
            // Open below as well (a shaft, not a dent).
            if (WorldGen.SolidTile(x, feet + 1) || WorldGen.SolidTile(x, feet + 2)) continue;
            return new Point(x >= x0 && x <= x1 ? (x + 1 <= x1 + 1 ? x + 1 : x - 1) : x < x0 ? x + 1 : x - 1, feet);
        }
        return null;
    }

    /// <summary>Whether the pilot stands on platform-like tiles only (solid-top: platforms, tracks).</summary>
    private static bool OnSolidTop(Player p, int feet)
    {
        int x0 = (int)(p.position.X / 16f), x1 = (int)((p.position.X + p.width - 1) / 16f);
        bool any = false;
        for (int x = x0; x <= x1; x++)
        {
            Tile t = Main.tile[x, feet];
            if (!t.HasTile) continue;
            if (Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType]) return false;
            if (Main.tileSolidTop[t.TileType]) any = true;
        }
        return any;
    }

    /// <summary>Rows of air over the pilot's head across its columns (up to 12).</summary>
    private int perches, perchDrops, perchCooldown, stuckBox, mpcRuns, mpcNone;
    private int planH, planV, planAge = 1000, rideBest = -1, rideBestTick;
    private bool planJump;

    private static MoveStats Fall(MoveStats b, int v, bool slow)
    {
        var m = new MoveStats { MaxRun = b.MaxRun, AccRun = b.AccRun, RunAcc = b.RunAcc, RunSlow = b.RunSlow, JumpSpeed = b.JumpSpeed, JumpHeight = b.JumpHeight, Width = b.Width, Height = b.Height, Cloud = b.Cloud, Jumps = b.Jumps };
        // Player.cs: slowFall holding up g/10, capped at maxFall/10 past maxFall/5; neutral g/3 capped at maxFall/3; down the full values.
        (m.Gravity, m.MaxFall) = !slow || v == 2 ? (0.4f, 10f) : v == 1 ? (0.04f, 1f) : (0.4f / 3f, 10f / 3f);
        return m;
    }

    /// <summary>
    /// Chooses this tick's controls by simulating candidate plans (left/none/right x up/neutral/down, held or switched to a hover after 45
    /// ticks, a jump first when grounded) against the live sticks' predicted blasts (StickSim's landing, at each stick's remaining fuse).
    /// A plan is safe when the body is outside every box at its blast tick and out of lava. Safe plans score by how deep they end, capped
    /// `Clear` rows over the shallowest blast still to come under the hole, minus the distance from the hole. False when no plan is safe.
    /// </summary>
    private bool RideMpc(Player p, bool grounded)
    {
        var blasts = new List<(Vector2 at, int t)>();
        foreach (Projectile pr in Main.projectile)
            if (pr.active && pr.type == ProjectileID.Dynamite && pr.owner == p.whoAmI && predicted.TryGetValue(pr.identity, out var e))
                blasts.Add((e.at, Math.Max(1, pr.timeLeft - 3)));
        int horizon = blasts.Count == 0 ? 150 : Math.Min(260, blasts.Max(b => b.t) + 6);
        bool slow = p.slowFall;
        var b0 = MoveStats.Capture(p);
        var stats = new[] { Fall(b0, 0, slow), Fall(b0, 1, slow), Fall(b0, 2, slow) };
        float shallow = float.MaxValue;
        foreach (var (at, _) in blasts) if (Math.Abs(at.X - holeX) < 8 * 16f && at.Y > p.Bottom.Y) shallow = Math.Min(shallow, at.Y);
        float cap = shallow < float.MaxValue ? shallow - Clear * 16f : float.MaxValue;
        float best = float.MinValue; (int h, int v, int sw, bool j) pick = default; bool any = false;
        foreach (bool jump in grounded ? new[] { false, true } : new[] { false })
        for (int h = -1; h <= 1; h++)
        for (int v = 0; v <= 2; v++)
        foreach (int sw in new[] { horizon, 45 })
        {
            var st = SimState.From(p);
            bool hit = false;
            for (int t = 1; t <= horizon && !hit; t++)
            {
                bool early = t <= sw;
                int vv = early ? v : 1, hh = early ? h : 0;
                // A jump plan presses at once when the button was let go (releaseJump), else after a tick off; any plan keeps holding a
                // jump already rising (bd1: plans that let go mid-jump rose 5 rows where the pilot rose 16).
                bool press = jump ? t <= 20 && (t >= 2 || p.releaseJump) : !grounded && t <= p.jump;
                var c = new Input { Left = hh < 0, Right = hh > 0, Down = vv == 2, Jump = press };
                Kinematics.Step(ref st, stats[vv], c);
                if (st.Lava) { hit = true; break; }
                var hb = new Rectangle((int)st.Pos.X - 6, (int)st.Pos.Y - 6, b0.Width + 12, b0.Height + 12);
                foreach (var (at, bt) in blasts) if (bt == t && StickSim.Hurts(at, hb)) { hit = true; break; }
            }
            if (hit)
            {
                if (mpcNone % 20 == 0 && Tick % 30 == 0 && h == 0 && sw == horizon) Nav.Log?.Invoke($"mpc dbg plan h{h} v{v} j{jump}: hit, body at {st.Pos / 16f} v {st.Vel}, start {p.position / 16f} v {p.velocity} grounded {grounded} release {p.releaseJump} slow {slow}");
                continue;
            }
            float bottom = st.Pos.Y + b0.Height;
            float score = Math.Min(bottom, cap) - 0.5f * Math.Abs(st.Pos.X + b0.Width / 2f - holeX) - (jump ? 8f : 0f);
            // Hysteresis: the plan in force keeps going unless another beats it by a tile.
            if (planAge < 30 && h == planH && v == planV && jump == planJump) score += 16f;
            if (score > best) { best = score; pick = (h, v, sw, jump); any = true; }
        }
        mpcRuns++;
        if (!any)
        {
            if (mpcNone++ % 20 == 0) Nav.Log?.Invoke($"mpc none safe at {p.Center / 16f} grounded {grounded}: blasts {string.Join(" ", blasts.Select(b => $"{b.at.X / 16f:F1},{b.at.Y / 16f:F1}@{b.t}"))}");
            return false;
        }
        if (pick.h != planH || pick.v != planV || pick.j != planJump) planAge = 0; else planAge++;
        (planH, planV, planJump) = (pick.h, pick.v, pick.j);
        p.controlLeft = pick.h < 0;
        p.controlRight = pick.h > 0;
        p.controlUp = pick.v == 1;
        p.controlDown = pick.v == 2;
        p.controlJump = pick.j ? planAge < 20 && (p.releaseJump || p.jump > 0) : !grounded && p.jump > 0;
        state = $"mpc:{"LNR"[pick.h + 1]}{"nud"[pick.v]}{(pick.sw < horizon ? "h" : "")}{(pick.j ? "j" : "")}";
        if (mpcRuns % 120 == 1) Nav.Log?.Invoke($"ride mpc {state} at {p.Center / 16f}: {blasts.Count} sticks, cap row {(cap < float.MaxValue ? cap / 16f : -1):F0}, none-safe {mpcNone}/{mpcRuns}");
        return true;
    }

    /// <summary>The tiles around the pilot, one row a line: # solid, = platform, + other tile, P the pilot, d a live stick.</summary>
    private static string Map(Player p, int r)
    {
        int cx = (int)(p.Center.X / 16f), cy = (int)(p.Center.Y / 16f);
        var sticks = new HashSet<(int, int)>();
        foreach (Projectile pr in Main.projectile) if (pr.active && pr.type == ProjectileID.Dynamite) sticks.Add(((int)(pr.Center.X / 16f), (int)(pr.Center.Y / 16f)));
        var sb = new System.Text.StringBuilder();
        for (int y = cy - r; y <= cy + r; y++)
        {
            sb.Append($"{y,5} ");
            for (int x = cx - r; x <= cx + r; x++)
            {
                Tile t = Main.tile[x, y];
                char c = sticks.Contains((x, y)) ? 'd' : p.Hitbox.Intersects(new Rectangle(x * 16, y * 16, 16, 16)) ? 'P'
                    : !t.HasTile ? '.' : t.TileType == TileID.Platforms ? '=' : WorldGen.SolidTile(x, y) ? '#' : '+';
                sb.Append(c);
            }
            sb.Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>Route flag "ride_perch" (default on): platforms under the feet when the old rules want to stop a sink.</summary>
    public static bool PerchOn = true;

    private static bool HasHook(Player p) => p.miscEquips[4] is { IsAir: false } h && Main.projHook[h.shoot];

    /// <summary>
    /// A wood platform one row under the feet, used the game's way (selected, aimed, used): the cell beside a solid tile first
    /// (the shaft wall), else beside a placed platform. False when there is none to place or no cell takes one.
    /// </summary>
    private bool Perch(Player p, int feet)
    {
        if (perchCooldown > 0) { perchCooldown--; return p.itemAnimation > 0 && p.inventory[p.selectedItem].createTile == TileID.Platforms; }
        int slot = Array.FindIndex(p.inventory, 0, 58, it => it.createTile == TileID.Platforms && it.stack > 0);
        if (slot < 0) return false;
        if (p.itemAnimation > 0 && p.selectedItem != slot) return false;
        int cx = (int)(p.Center.X / 16f), row = feet + 1;
        Point? best = null;
        for (int r = row; r <= row + 1 && best == null; r++)
            foreach (int dx in new[] { 0, -1, 1, -2, 2 })
            {
                int x = cx + dx;
                if (!WorldGen.InWorld(x, r, 2) || Main.tile[x, r].HasTile) continue;
                bool anchor = WorldGen.SolidTile(x - 1, r) || WorldGen.SolidTile(x + 1, r)
                    || Main.tile[x - 1, r] is { HasTile: true, TileType: TileID.Platforms } || Main.tile[x + 1, r] is { HasTile: true, TileType: TileID.Platforms };
                if (anchor) { best = new Point(x, r); break; }
            }
        if (best is not Point c) return false;
        p.selectedItem = slot;
        Navigator.Aim(c);
        p.controlUseItem = true;
        perchCooldown = 3;
        if (perches++ % 10 == 0) Nav.Log?.Invoke($"perch {perches} at {c} (pilot {p.Center / 16f}, live sticks below)");
        return true;
    }

    private static int Headroom(Player p)
    {
        int x0 = (int)(p.position.X / 16f), x1 = (int)((p.position.X + p.width - 1) / 16f), top = (int)(p.position.Y / 16f);
        for (int n = 0; n < 12; n++)
        for (int x = x0; x <= x1; x++)
            if (WorldGen.SolidTile(x, top - 1 - n)) return n;
        return 12;
    }

    /// <summary>First solid row at or below `from` in column x.</summary>
    private static int FloorAt(int x, int from)
    {
        for (int y = from; y < Main.maxTilesY - 10; y++)
            if (WorldGen.SolidTile(x, y)) return y;
        return Main.maxTilesY - 10;
    }

    /// <summary>Whether the `n` columns beside the pilot's body on that side are open air.</summary>
    private static bool SideFree(Player p, int dir, int n)
    {
        int cx = (int)(p.Center.X / 16f), cy = (int)(p.Center.Y / 16f);
        for (int k = 1; k <= n; k++)
        for (int y = cy - 1; y <= cy + 1; y++)
            if (WorldGen.SolidTile(cx + dir * k, y)) return false;
        return true;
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

    /// <summary>Whether (tx,ty) is the first solid tile the line from `from` to `to` meets (within one tile).</summary>
    private static bool FirstSolidOnLine(Vector2 from, Vector2 to, int tx, int ty)
    {
        Vector2 d = to - from;
        int n = (int)(d.Length() / 6f) + 1;
        for (int i = 1; i <= n; i++)
        {
            Vector2 q = from + d * (i / (float)n);
            int x = (int)(q.X / 16f), y = (int)(q.Y / 16f);
            if (WorldGen.SolidTile(x, y)) return Math.Abs(x - tx) <= 1 && Math.Abs(y - ty) <= 1;
        }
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
            if (!FirstSolidOnLine(p.Center, new Vector2(x * 16 + 8, y * 16 + 8), x, y)) continue;
            float cost = Math.Abs(hang.Center.X - holeX) / 16f + 0.5f * MathF.Sqrt(dx * dx + dy * dy);
            if (cost < bestCost) { bestCost = cost; best = new Point(x, y); }
        }
        return best;
    }
}
