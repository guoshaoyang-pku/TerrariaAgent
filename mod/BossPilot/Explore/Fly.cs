using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Common.Movement;

namespace BossPilot.Explore;

/// <summary>
/// Flying-minecart travel toward a target column (task type cart_fly), the runners' way and built
/// by hand: a run-up of track long enough to reach the cart's top speed (13 px/tick after about 132
/// tiles), ending in a 45-degree ramp whose end tile is hammered into a launch ramp. The cart flies
/// about 70 tiles per hop over hills, trees and lakes (CartFlight); where each arc comes down the
/// pilot lays a relay pad on the ground: a landing stretch that keeps the cart's speed and costs no
/// fall damage, then its own ramp for the next hop. The last pad ends in a bumper that stops the cart.
///
/// Planning (once, at the start): each hop is predicted with the game's own collision on the live
/// map from the calibrated launch state, for ramps of 1-6 rows and pad lengths up to 65 tiles; an
/// arc that hits a wall (a hillside, a living tree) or comes down on a floating island is rejected,
/// and the hop that gains the most ground for the least track and digging wins.
///
/// Execution: lay the run-up from where the pilot stands (RailTask with the planned rows), walk to
/// each pad site and lay it, hammer every ramp end, go back to the start (Magic Mirror when that is
/// spawn), then ride: accelerate along the run-up and let go; every launch is predicted again from
/// the live state and logged against the pad it should land on.
/// </summary>
internal sealed class FlyTask(int targetX) : TaskExec
{
    private const int RunUp = 140, Approach = 10, FinalRun = 14, MaxHops = 40;
    private static readonly int[] Flats = [1, 8, 18, 33, 53];
    // A 45-degree ramp keeps the cart's speed: a tall one launches it high (where floating islands are).
    private static readonly int[] Rises = [1, 2, 3, 4, 6, 10, 16, 24, 32, 48];
    // With an umbrella: ticks to hold it before letting go (int.MaxValue: all the way down).
    private static readonly int[] Releases = [int.MaxValue, 60, 120, 180, 240, 320, 400, 500, 650, 800];

    /// <summary>One piece of track from column X0: the run-up or a relay pad, ending in a ramp (or a bumper on the last).</summary>
    private sealed class Segment
    {
        public int X0;
        public int[] Rows;
        public bool Ramp;
        public int Rise;
        public Point End;
        public float Speed, Dig;
        public int Release;
        public CartFlight.Outcome Hop;
        public Point Contact;
    }

    private enum Phase { Walk, Lay, Hammer, Descend, Return, Ride }

    private int dir;
    private bool umbrella, fromSpawn;
    private float runSpeed, acc;
    private readonly List<Segment> segs = [];
    private Phase phase;
    private int seg, phaseTicks, launches, landings, lastRampTime, mountTries, stillTicks, flightTicks, release;
    private bool airborne, goalSet;
    private TaskExec sub;
    private double layS, walkS, hammerS, rideS, phaseStart;
    private readonly List<string> flightLog = [];
    private string planNote;

    public override void Start(Player p)
    {
        umbrella = !p.inventory[Kit.UmbrellaSlot].IsAir;
        // The cart the track hook will mount: the minecart slot's, else the free Wooden Minecart.
        Item cart = p.miscEquips[2];
        int type = !cart.IsAir && cart.mountType >= 0 && MountID.Sets.Cart[cart.mountType] ? cart.mountType : MountID.MinecartWood;
        runSpeed = Mount.mounts[type].runSpeed;
        acc = Mount.mounts[type].acceleration;
        fromSpawn = Landmarks.Arrived("spawn", p);
        if (p.inventory[Kit.TrackSlot].IsAir || p.inventory[Kit.HammerSlot].IsAir)
        {
            Result = "fail: cart_fly needs track, a minecart and a hammer in the kit";
            return;
        }
        planNote = Plan(p);
        if (segs.Count == 0) { Result = "fail: " + planNote; return; }
        int tracks = segs.Sum(s => s.Rows.Length);
        if (tracks > Kit.Count(p, ItemID.MinecartTrack)) { Result = $"fail: the route needs {tracks} track"; return; }
        Common.Recording.StateRecorder.Mark($"fly plan: {segs.Count - 1} hops, {tracks} track to {targetX}");
        Start(Phase.Lay);
    }

    // ---------------------------------------------------------------- planning

    private string Plan(Player p)
    {
        var miner = new Miner(p, p.inventory[Kit.PickSlot]);
        int x0 = (int)(p.Center.X / 16f), feet = (int)((p.position.Y + p.height) / 16f) - 1;
        dir = targetX >= x0 ? 1 : -1;
        int runup = Math.Min(RunUp, Math.Max(20, Math.Abs(targetX - x0) / 2));
        Segment first = null;
        foreach (int rise in Rises)
        {
            Segment s = Build(p, miner, x0, feet, runup, rise, CartFlight.RunUpSpeed(runup + rise, runSpeed, acc));
            if (s != null && (first == null || Score(s) > Score(first))) first = s;
        }
        if (first == null) return "no safe launch from the start (every arc hits a wall or an island)";
        segs.Add(first);
        while (segs.Count <= MaxHops)
        {
            Point c = segs[^1].Contact;
            PadSite(c, out int sx, out int sRow);
            // The landing stretch runs from the pad start past where the arc comes down.
            int land = dir * (c.X - sx) + 2;
            if (dir * (c.X - targetX) >= -Approach)
            {
                segs.Add(Final(miner, sx, sRow, land));
                return $"{segs.Count - 1} hops";
            }
            Segment best = null;
            float bestScore = float.MinValue;
            foreach (int flat in Flats)
            foreach (int rise in Rises)
            {
                Segment s = Build(p, miner, sx, sRow, land + flat, rise, first.Speed);
                if (s == null) continue;
                float score = Score(s);
                if (score > bestScore) { bestScore = score; best = s; }
            }
            if (best == null)
            {
                segs.Add(Final(miner, sx, sRow, land));
                return $"{segs.Count - 1} hops, then no safe hop on from {sx} (walk the rest)";
            }
            segs.Add(best);
        }
        return $"stopped at {MaxHops} hops";
    }

    /// <summary>
    /// Ground a hop gains toward the target from x: a landing past the target counts as reaching it,
    /// less twice the overshoot (the last pad is walked to before the ride, and back from after it).
    /// </summary>
    private float Gain(int x, Point contact)
    {
        int to = dir * (targetX - x), got = dir * (contact.X - x);
        return got <= to ? got : to - 2f * (got - to);
    }

    private float Score(Segment s) => Gain(s.X0, s.Contact) - 0.3f * s.Rows.Length - 0.5f * s.Dig;

    /// <summary>A segment from (sx, sRow): `flat` columns hugging the ground, then a ramp `rise` rows up, and its predicted hop.</summary>
    private Segment Build(Player p, Miner miner, int sx, int sRow, int flat, int rise, float speed)
    {
        int[] prof = RailTask.Profile(sx, dir, flat, sRow, miner);
        // Track coming down into the foot of the ramp makes a one-tile dip there, which frames as a
        // bumper and stops the cart dead: the ramp starts only where the track runs level or climbs.
        if (flat >= 2 && prof[flat - 1] > prof[flat - 2]) return null;
        var rows = new int[flat + rise];
        prof.CopyTo(rows, 0);
        for (int i = 1; i <= rise; i++) rows[flat - 1 + i] = prof[flat - 1] - i;
        float dig = 0f;
        for (int k = 0; k < rows.Length; k++) dig += RailTask.CellCost(sx + dir * k, rows[k], miner);
        if (dig >= 1000f) return null;
        var end = new Point(sx + dir * (rows.Length - 1), rows[^1]);
        // The cart reaches past the ramp end into the next column and climbs out along a straight
        // line while the ramp timer runs: a block there (a hillside, a living tree's trunk) stops
        // it dead on the ramp. The lay clears only the rows over each track tile, so launch only
        // through open air.
        CartFlight.State launch = CartFlight.Launch(end, dir, speed, runSpeed);
        for (int k = -1; k <= 12; k++)
            if (Collision.SolidCollision(launch.Pos + launch.Vel * k, 20, CartFlight.Height)) return null;
        Segment best = null;
        foreach (int release in umbrella ? Releases : [0])
        {
            CartFlight.Outcome hop = CartFlight.Fly(p, CartFlight.Launch(end, dir, speed, runSpeed), 2400, release, false, runSpeed, acc);
            if (!Safe(hop, out Point contact) || !PadSite(contact, out _, out _)) continue;
            if (best == null || Gain(sx, contact) > Gain(sx, best.Contact))
                best = new Segment { X0 = sx, Rows = rows, Ramp = true, Rise = rise, End = end, Speed = speed, Dig = dig, Hop = hop, Contact = contact, Release = release };
        }
        return best;
    }

    /// <summary>
    /// An arc the next pad can catch: it comes down on the ground or a lake surface, not into a
    /// wall (a hillside or a living tree stops the cart dead) and not on a floating island (they
    /// sit above half the surface depth; Terrain.SkyRow).
    /// </summary>
    private static bool Safe(CartFlight.Outcome hop, out Point contact)
    {
        contact = new Point((int)((hop.At.X + 10f) / 16f), (int)((hop.At.Y + CartFlight.Height) / 16f));
        if (hop.End is not (CartFlight.End.Ground or CartFlight.End.Water or CartFlight.End.Track)) return false;
        return contact.Y >= Main.worldSurface * 0.5;
    }

    /// <summary>Tree material: an arc that comes down on a canopy or a living tree would put the pad out of the pilot's reach.</summary>
    private static bool TreeTile(int type) =>
        type is TileID.LivingWood or TileID.LeafBlock or TileID.LivingMahogany or TileID.LivingMahoganyLeaves or TileID.Trees;

    /// <summary>
    /// Where the next pad starts for a hop that comes down at `contact`: Approach tiles before it,
    /// on the first ground or liquid in that column. The site has to be natural ground the pilot
    /// can walk to, at about the contact's height, and the arc must have come down on ground too.
    /// </summary>
    private bool PadSite(Point contact, out int sx, out int sRow)
    {
        sx = contact.X - dir * Approach;
        int g = RailTask.Ground(sx, contact.Y - 12, contact.Y + 40);
        // The pilot stands in the first cell to lay it: start where nothing grows there (a tree's
        // base tile does not come off from inside it). The approach has slack for a few columns.
        // The track hook also needs room for the cart body over the first tile (Player: no solid in
        // the 20 x 32 px over the track), so not in a pit or under an overhang either.
        for (int k = 0; k < 8 && !Clear(sx, g - 1); k++)
        {
            sx -= dir;
            g = RailTask.Ground(sx, contact.Y - 12, contact.Y + 40);
        }
        // A tile needs a neighbour to be placed: over a lake the pad starts on the shore and is laid out from there.
        for (int k = 0; k < 24 && !Navigator.SolidTile(sx, g); k++)
        {
            sx -= dir;
            g = RailTask.Ground(sx, contact.Y - 12, contact.Y + 40);
        }
        sRow = g - 1;
        if (!Navigator.SolidTile(sx, g)) return false;
        if (Math.Abs(g - contact.Y) > 12) return false;
        Tile t = Main.tile[sx, g];
        if (t.HasTile && TreeTile(t.TileType)) return false;
        for (int y = contact.Y; y <= contact.Y + 3; y++)
        for (int x = contact.X; x <= contact.X + 1; x++)
        {
            Tile u = Main.tile[x, y];
            if (u.HasTile && Main.tileSolid[u.TileType]) return !TreeTile(u.TileType);
        }
        return true;
    }

    private static bool Clear(int x, int r)
    {
        if (Main.tile[x, r].HasTile && !Main.tileCut[Main.tile[x, r].TileType]) return false;
        for (int i = x - 1; i <= x + 1; i++)
        for (int y = r - RailTask.Headroom; y < r; y++)
            if (Navigator.SolidTile(i, y)) return false;
        return true;
    }

    private Segment Final(Miner miner, int sx, int sRow, int land)
    {
        int[] rows = RailTask.Profile(sx, dir, land + FinalRun, sRow, miner);
        return new Segment { X0 = sx, Rows = rows, End = new Point(sx + dir * (rows.Length - 1), rows[^1]), Speed = segs[0].Speed };
    }

    // ---------------------------------------------------------------- execution

    private void Start(Phase ph)
    {
        phase = ph;
        phaseTicks = 0;
        goalSet = false;
        sub = null;
        phaseStart = Tick / 60.0;
    }

    private void Book(ref double acc) => acc += Tick / 60.0 - phaseStart;

    public override void Control(Player p)
    {
        Tick++;
        if (Result != null) return;
        phaseTicks++;
        Segment s = segs[Math.Min(seg, segs.Count - 1)];
        switch (phase)
        {
            case Phase.Walk:
                if (!goalSet) { Nav.SetGoal(new BoxGoal(s.X0 - 2, s.Rows[0] - 3, s.X0 + 1, s.Rows[0] + 2)); goalSet = true; }
                if (Nav.Arrived) { Book(ref walkS); Start(Phase.Lay); break; }
                FollowNav(p);
                break;
            case Phase.Lay:
                if (sub == null) { sub = new RailTask(s.X0, dir, s.Rows); sub.Start(p); }
                sub.Control(p);
                if (sub.Result == null) break;
                if (sub.Result != "success") { Result = $"fail: laying segment {seg}: {sub.Result}"; break; }
                Book(ref layS);
                // The cart is parked a few tiles below the ramp end: hammer it from there (on foot,
                // under a tall ramp, the end is out of reach and the track blocks pillaring up).
                if (s.Ramp) Start(Phase.Hammer);
                else
                {
                    if (p.mount.Active) p.mount.Dismount(p);
                    NextSegment();
                }
                break;
            case Phase.Hammer:
                Hammer(p, s);
                break;
            case Phase.Descend:
                // Roll back down to the foot of the ramp and stop there (RailTask's braking ride).
                if (sub == null) { sub = new RailTask(s.X0 + dir * (s.Rows.Length - s.Rise - 2), ride: true); sub.Start(p); }
                sub.Control(p);
                if (sub.Result == null) break;
                if (sub.Result != "success") { Result = $"fail: back down the ramp of segment {seg}: {sub.Result}"; break; }
                if (p.mount.Active) p.mount.Dismount(p);
                NextSegment();
                break;
            case Phase.Return:
                if (fromSpawn)
                {
                    sub ??= new RecallTask();
                    if (phaseTicks == 1) sub.Start(p);
                    sub.Control(p);
                    if (sub.Result == "success") { Book(ref walkS); Ride0(); }
                    else if (sub.Result != null) Result = "fail: recall: " + sub.Result;
                    break;
                }
                if (!goalSet) { Nav.SetGoal(new BoxGoal(segs[0].X0 - 2, segs[0].Rows[0] - 3, segs[0].X0 + 1, segs[0].Rows[0] + 2)); goalSet = true; }
                if (Nav.Arrived) { Book(ref walkS); Ride0(); break; }
                FollowNav(p);
                break;
            case Phase.Ride:
                Ride(p);
                break;
        }
    }

    private void Ride0()
    {
        Start(Phase.Ride);
        Common.Recording.StateRecorder.Mark("fly ride");
    }

    private void NextSegment()
    {
        if (++seg < segs.Count) Start(Phase.Walk);
        else
        {
            Common.Recording.StateRecorder.Mark("fly route built");
            Start(Phase.Return);
        }
    }

    /// <summary>One hammer hit on the ramp end turns the bumper end a laid slope gets into an upward launch ramp.</summary>
    private void Hammer(Player p, Segment s)
    {
        short want = dir > 0 ? CartFlight.RampUpRight : CartFlight.RampUpLeft;
        if (Main.tile[s.End.X, s.End.Y].TileFrameX == want)
        {
            Book(ref hammerS);
            // Out of the cart only near the ground: from the top of a tall ramp the drop kills.
            if (Cart.Riding(p) && s.Rise > 3) Start(Phase.Descend);
            else
            {
                if (p.mount.Active) p.mount.Dismount(p);
                NextSegment();
            }
            return;
        }
        if (phaseTicks > 900) { Result = $"fail: ramp end {s.End} framed {Main.tile[s.End.X, s.End.Y].TileFrameX}, not {want}, after hammering"; return; }
        if (!Navigator.Grounded(p)) return;
        if (!Navigator.InReach(p, s.End, p.inventory[Kit.HammerSlot].tileBoost))
        {
            if (p.mount.Active) { p.mount.Dismount(p); return; }
            if (!goalSet) { Nav.SetGoal(new ReachGoal([s.End])); goalSet = true; }
            FollowNav(p);
            return;
        }
        if (p.itemAnimation == 0) p.selectedItem = Kit.HammerSlot;
        Navigator.Aim(s.End);
        if (phaseTicks % 120 == 0)
            Nav.Log?.Invoke($"hammer {s.End} frame {Main.tile[s.End.X, s.End.Y].TileFrameX}: at {Navigator.NodeOf(p)} item {p.inventory[p.selectedItem].Name} hammer {p.inventory[p.selectedItem].hammer} anim {p.itemAnimation} toolTime {p.toolTime} pound {p.poundRelease} target {Player.tileTargetX},{Player.tileTargetY}");
        // A hammer pounds only on a fresh press (Player.poundRelease is set again by releasing the button).
        p.controlUseItem = p.selectedItem == Kit.HammerSlot && (phaseTicks & 1) == 0;
    }

    /// <summary>
    /// Mount at the start of the run-up, accelerate toward the ramp and then let go: no input in
    /// the air (none is possible) nor on the pads (a cart above 1 px/tick keeps its speed on track,
    /// and a direction press off the rails dismounts). The umbrella is held when the kit has one.
    /// </summary>
    private void Ride(Player p)
    {
        if (!Cart.Riding(p))
        {
            if (launches > 0) { Result = $"fail: fell out of the cart after {launches} launches at {Navigator.NodeOf(p)}"; return; }
            if (phaseTicks % 30 == 1 && ++mountTries > 10) { Result = "fail: could not mount at the run-up"; return; }
            if (phaseTicks % 30 == 1) Cart.TryMount(p);
            return;
        }
        if (p.cartRampTime > 0 && lastRampTime == 0)
        {
            launches++;
            airborne = true;
            flightTicks = 0;
            release = segs[Math.Min(launches - 1, segs.Count - 1)].Release;
            CartFlight.Outcome o = CartFlight.Fly(p, CartFlight.State.From(p), 2400, release, false, p.mount.RunSpeed, p.mount.Acceleration);
            int expect = Math.Min(launches, segs.Count - 1);
            Point pad = new(segs[expect].X0, segs[expect].Rows[0]);
            flightLog.Add($"launch {launches} at {Navigator.NodeOf(p)} v {p.velocity.X:F2}: predicted {o}; pad {expect} starts {pad}");
            Common.Recording.StateRecorder.Mark($"fly launch {launches}");
        }
        lastRampTime = p.cartRampTime;
        // The umbrella is held from the launch until the planned release; the hop was predicted that way.
        if (airborne) flightTicks++;
        p.selectedItem = umbrella && airborne && flightTicks <= release ? Kit.UmbrellaSlot : Kit.PickSlot;
        if (airborne && p.onTrack)
        {
            airborne = false;
            landings++;
            flightLog.Add($"landed {landings} on track at {Navigator.NodeOf(p)} v {p.velocity.X:F2}");
        }
        else if (airborne && p.velocity.Y == 0f && !p.onTrack)
        {
            Result = $"fail: hop {launches} came down off the pads at {Navigator.NodeOf(p)}";
            return;
        }
        if (launches == 0 && p.onTrack) Press(p, dir);
        // Stopped by the last pad's bumper (or anywhere on the rails, which is a failure before the last hop).
        if (launches > 0 && p.onTrack && Math.Abs(p.velocity.X) < 0.3f) stillTicks++;
        else stillTicks = 0;
        if (stillTicks > 20)
        {
            bool done = launches >= segs.Count - 1;
            Book(ref rideS);
            p.mount.Dismount(p);
            Common.Recording.StateRecorder.Mark(done ? "fly arrived" : "fly stopped");
            Result = done ? "success" : $"fail: the cart stopped after {launches} of {segs.Count - 1} hops at {Navigator.NodeOf(p)}";
        }
        if (phaseTicks > 60 * 120) Result = "fail: ride took over 2 minutes";
    }

    private static void Press(Player p, int d)
    {
        p.controlLeft = d < 0;
        p.controlRight = d > 0;
    }

    public override object Detail => new
    {
        target = targetX, plan = planNote, umbrella,
        segments = segs.Select(s => new
        {
            x0 = s.X0, tiles = s.Rows.Length, rise = s.Rise, end = new[] { s.End.X, s.End.Y },
            tail = s.Rows[^Math.Min(s.Rows.Length, s.Rise + 6)..],
            tail_frames = s.Rows.Length < 2 ? null : Enumerable.Range(Math.Max(0, s.Rows.Length - s.Rise - 6), Math.Min(s.Rows.Length, s.Rise + 6))
                .Select(k => (int)Main.tile[s.X0 + dir * k, s.Rows[k]].TileFrameX).ToArray(),
            speed = Math.Round(s.Speed, 2), dig = s.Dig, hop = s.Ramp ? s.Hop.ToString() : null,
            umbrella_ticks = umbrella && s.Ramp ? (s.Release == int.MaxValue ? -1 : s.Release) : 0, contact = s.Ramp ? new[] { s.Contact.X, s.Contact.Y } : null,
        }).ToList(),
        tracks = segs.Sum(s => s.Rows.Length),
        seconds = new { lay = Math.Round(layS, 1), walk = Math.Round(walkS, 1), hammer = Math.Round(hammerS, 1), ride = Math.Round(rideS, 1) },
        launches, landings, flights = flightLog,
    };
}
