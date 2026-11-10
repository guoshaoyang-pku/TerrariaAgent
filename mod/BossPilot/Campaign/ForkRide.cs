using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Common.Headless;
using BossPilot.Common.Tactics;
using Kit = global::BossPilot.Explore.Kit;
using Navigator = global::BossPilot.Explore.Navigator;

namespace BossPilot.Campaign;

/// <summary>
/// "fork_hellevator": the Dynamite hellevator as a search on the real kernel, in the WR's style (plain falling, a stick
/// thrown down about every second). Every `Commit` ticks it takes the column below (KernelFork.Take), rolls each candidate
/// open-loop input plan `Horizon` ticks ahead and commits the first `Commit` ticks of the best. A plan is plain inputs: a
/// steer, when the first stick goes and at what angle (then one a `Period`), and whether the pickaxe swings at the floor.
/// The rollouts show own-blast hurts, landing falls, liquid and what waits at the hell landing; the score is the depth
/// gained less a large price for any hurt or death and a small one for drifting off the column. Done on entering the
/// underworld; fails after `Stall` seconds without going 3 rows deeper (the next segment digs on).
/// </summary>
internal sealed class ForkRideTask(int maxSeconds) : Step
{
    public static int Horizon = 330, Commit = 30, PhasedHorizon = 600, PhasedCommit = 60, Period = 60, Stall = 20;

    /// <summary>Perch: a platform under the feet whenever falling (not in the `Drop`..`Drop`+`Hold` window); Drop: from that
    /// tick, Down held for `Hold` ticks (through the platform), then perching again lower.</summary>
    private sealed record Plan(int Steer, int For, int First, float Angle, bool Pick, bool Perch = false, int Drop = -1, int Hold = 20, int Climb = 0, int Offset = 0, int Gap = 0, int Every = 60, int Hold2 = 0, int HoldEvery = 40, int Kind = 0, int Side = 0, int D = 0, int G = 0, int AimUp = 0)
    {
        public override string ToString() => $"s{Steer}x{For} f{First} a{Angle:0} {(Pick ? "pick" : "-")}{(Perch ? $" perch d{Drop}h{Hold}" : "")}{(Climb > 0 ? $" climb{Climb}" : "")}{(Gap > 0 ? $" ladder g{Gap} e{Every}" : "")}{(Hold2 > 0 ? $" carpet {Hold2}/{HoldEvery} e{Every}" : "")}{(Kind == 1 ? $" HEAD s{Side} d{D} e{Every} up{AimUp}" : Kind == 2 ? $" RAIN g{G} e{Every}" : "")}{(Offset > 0 ? $" +{Offset}" : "")}";
    }

    /// <summary>Route flag "ride_phased": the phased skill's plans (Head, Rain, pick) instead of the open search's.</summary>
    public static bool Phased;

    private static List<Plan> plans, phased;

    private static List<Plan> Plans => Phased ? phased ??= BuildPhased() : plans ??= Build();

    /// <summary>
    /// The phased ride (the WR's: docs/kb/wr_runs/hellevator): phase 0, Head, stands `Side` x 10 tiles beside the column and
    /// lobs a stick into it every `Every` ticks until `D` rows are open, then walks over and drops in; phase 1, Rain, keeps
    /// the feet `G` rows over the danger row (the nearest own live stick below, else the floor), sticks straight down
    /// every `Every`, braking on the carpet or a platform, through the platform once the front is 4+ rows past the gap,
    /// and climbing (the jump, both bottle jumps, a platform at the wall) when closer. Recovery: the climb, or the pickaxe.
    /// </summary>
    private static List<Plan> BuildPhased()
    {
        var l = new List<Plan>();
        foreach (int side in new[] { -1, 1 })
            foreach (int d in new[] { 14, 21, 28 })
                foreach (int up in new[] { 0, 3 })
                    l.Add(new Plan(0, 0, -1, 0f, false, Every: 45, Kind: 1, Side: side, D: d, G: 12, AimUp: up));
        foreach (int g in new[] { 10, 12, 16 })
            foreach (int e in new[] { 45, 75 })
                l.Add(new Plan(0, 0, -1, 0f, false, Every: e, Kind: 2, G: g));
        l.Add(new Plan(0, 0, -1, 0f, true));
        l.Add(new Plan(-1, 30, -1, 0f, true));
        l.Add(new Plan(1, 30, -1, 0f, true));
        return l;
    }

    /// <summary>The shaft's column (tile x) and the ground row under it, fixed at the start (the plans' only constants).</summary>
    private static int ColX, GroundRow;
    private static bool CarpetOn;

    private static List<Plan> Build()
    {
        var l = new List<Plan>();
        foreach ((int s, int d) in new[] { (0, 0), (-1, 30), (1, 30), (-1, 150), (1, 150) })
        {
            l.Add(new Plan(s, d, 0, 0f, false));
            l.Add(new Plan(s, d, 30, 0f, false));
            l.Add(new Plan(s, d, -1, 0f, true));
        }
        // The ladder (inside the measured blast envelope: feet 9+ rows over every stick at its blast): a platform across the
        // shaft `Gap` rows over the floor, sticks dropped through it every `Every` ticks, down through it and a new one lower
        // once the floor has gone, jumps with a platform at the apex while too close.
        // The carpet (Flying Carpet worn): Jump held in the air `Hold2` ticks of every `HoldEvery`, sticks down every `Every`
        // (or none): braking so the blast front stays below. The carpet's real time budget is whatever the rollouts show.
        foreach ((int h, int he) in new[] { (15, 40), (30, 40), (60, 70), (90, 120) })
            foreach (int f in new[] { 0, 30, 60 })
                l.Add(new Plan(0, 0, f, 0f, false, Every: 45, Hold2: h, HoldEvery: he));
        l.Add(new Plan(0, 0, -1, 0f, false, Hold2: 30, HoldEvery: 40));
        foreach (int g in new[] { 9, 10, 12 })
            foreach (int e in new[] { 45, 75 })
                l.Add(new Plan(0, 0, -1, 0f, false, Gap: g, Every: e));
        // The perch ride: catch on a platform, throw down, drop through after the blast below, catch again.
        foreach (int f in new[] { 0, 30 })
            foreach ((int d, int h) in new[] { (-1, 0), (0, 20), (30, 20), (60, 20), (30, 40) })
                l.Add(new Plan(0, 0, f, 0f, false, true, d, h));
        l.Add(new Plan(0, 0, -1, 0f, false, true, 0, 20));
        // Climbing: jumps with a platform placed under the feet at each apex, then sticks thrown down from up there.
        foreach (int c in new[] { 150, 240 })
            foreach (int f in new[] { 0, 30 })
                l.Add(new Plan(0, 0, c + f, 0f, false, true, -1, 0, c));
        return l;
    }

    private int leaks;
    private int startY, t = -1, tick, decisions, partings, checkedTicks, best = -1, bestTick, thrown0;
    private float holeX;
    private bool planning;
    private Plan plan;
    private List<Vector2> predicted;
    private double takeMs, rollMs, maxDecisionMs;
    private readonly Dictionary<string, int> picks = new();
    private string last = "";

    public override string Mode => plan?.ToString() ?? "plan";

    /// <summary>The ride owns the controls unless a hostile is within 25 tiles: then the campaign's combat layer acts too
    /// (its ticks are not in the rollouts; a tick the ride did not drive forces a fresh plan).</summary>
    public override bool OwnsControls => !HostileNear(Main.LocalPlayer);

    private static bool HostileNear(Player p) => Main.npc.Any(n => n.active && !n.friendly && n.damage > 0 && n.lifeMax > 5
        && Vector2.DistanceSquared(n.Center, p.Center) < 400f * 400f);

    private ulong lastTick;
    private int skipped;

    public override object Detail => new
    {
        depth = (int)(Main.LocalPlayer.Bottom.Y / 16f) - startY, decisions, sticks = Thrown(Main.LocalPlayer) - thrown0,
        partings, checked_ticks = checkedTicks, leaks, wins_structured_safe = structuredWins, wins_pick_safe = pickWins, wins_unsafe = unsafeWins, combat_replans = skipped,
        take_ms = decisions > 0 ? Math.Round(takeMs / decisions, 1) : 0, rollouts_ms = decisions > 0 ? Math.Round(rollMs / decisions, 1) : 0,
        max_decision_ms = Math.Round(maxDecisionMs, 1), candidates = Plans.Count, horizon = Horizon, commit = Commit,
        picks = picks.OrderByDescending(kv => kv.Value).Take(8).ToDictionary(kv => kv.Key, kv => kv.Value), last,
    };

    private static int Thrown(Player p) => -p.inventory.Where(i => i.type == ItemID.Dynamite).Sum(i => i.stack);

    public override void Start(Player p)
    {
        startY = (int)(p.Bottom.Y / 16f);
        holeX = p.Center.X;
        ColX = (int)(p.Center.X / 16f);
        GroundRow = (int)(p.Bottom.Y / 16f);
        thrown0 = Thrown(p);
        // A Flying Carpet in the bag goes on in accessory slot 1 (the WR's), what was there into the bag, as a player would
        // before the dive.
        int cs = Array.FindIndex(p.inventory, 0, 58, it => it.type == ItemID.FlyingCarpet);
        Console.WriteLine($"[BossPilot] fork_ride: start row {startY}, carpet in bag slot {cs}, accessories {string.Join(",", p.armor.Skip(3).Take(7).Select(a => a.IsAir ? "-" : a.Name))}");
        if (cs >= 0 && !p.armor.Skip(3).Take(7).Any(a => a.type == ItemID.FlyingCarpet))
        {
            string was = p.armor[3].IsAir ? "nothing" : p.armor[3].Name;
            (p.armor[3], p.inventory[cs]) = (p.inventory[cs], p.armor[3]);
            Console.WriteLine($"[BossPilot] fork_ride: Flying Carpet on (accessory 1, {was} into the bag)");
        }
        CarpetOn = p.armor.Skip(3).Take(7).Any(a => a.type == ItemID.FlyingCarpet);
        if (Phased) { Horizon = PhasedHorizon; Commit = PhasedCommit; }
        best = startY;
    }

    /// <summary>The plan's controls at plan tick k: a function of the plan and the pilot's state only (open loop).</summary>
    private static void Inputs(Plan c, Player p, int k, float holeX)
    {
        KernelFork.ResetControls(p);
        k += c.Offset;
        if (c.Gap > 0)
        {
            Ladder(c, p, k);
            return;
        }
        if (c.Kind == 1)
        {
            Head(c, p, k);
            return;
        }
        if (c.Kind == 2)
        {
            Rain(c, p, k);
            return;
        }
        int go = k < c.For ? c.Steer : Math.Abs(p.Center.X - holeX) > 6f ? Math.Sign(holeX - p.Center.X) : 0;
        p.controlLeft = go < 0;
        p.controlRight = go > 0;
        if (k < c.Climb) p.controlJump = k % 40 < 15;
        // From the floor too: the first press jumps, the later ones in the air spend the double jumps, then the carpet.
        if (c.Hold2 > 0) p.controlJump = k % c.HoldEvery < c.Hold2;
        bool dropping = c.Drop >= 0 && k >= c.Drop && (k - c.Drop) % 60 < c.Hold;
        p.controlDown = dropping;
        // A 30-tick window (a throw's animation is longer, so one stick a window): a pickaxe swing still going does not eat it.
        bool throwTick = c.First >= 0 && k >= c.First && (k - c.First) % c.Every < 30 && HasSticks(p);
        if (throwTick && (p.itemAnimation == 0 || p.selectedItem == Kit.DynamiteSlot))
        {
            if (p.itemAnimation == 0) p.selectedItem = Kit.DynamiteSlot;
            if (c.Perch && OpenColumn(p) is int ox)
                // Down the open column beside the platform (a stick on the pilot's own platform would go off at its feet).
                Common.FightContext.Aim(new Vector2(ox * 16f + 8f, p.Center.Y + 240f));
            else Common.FightContext.Aim(StickSim.AimPoint(p.Center, MathHelper.ToRadians(90f + c.Angle)));
            p.controlUseItem = p.itemAnimation == 0;
            return;
        }
        if (c.Perch && !dropping && p.velocity.Y > 0f && p.itemAnimation == 0 && PerchTile(p) is Point pt)
        {
            int slot = Array.FindIndex(p.inventory, 0, 58, it => it.createTile == TileID.Platforms && it.stack > 0);
            if (slot >= 0)
            {
                p.selectedItem = slot;
                Navigator.Aim(pt);
                p.controlUseItem = true;
                return;
            }
        }
        if (c.Pick && (p.itemAnimation == 0 || p.selectedItem == Kit.PickSlot))
        {
            if (p.itemAnimation == 0) p.selectedItem = Kit.PickSlot;
            // The first solid tile under the hitbox (the row below the feet, then the next).
            int fy = (int)(p.Bottom.Y / 16f), x0 = (int)(p.position.X / 16f), x1 = (int)((p.position.X + p.width - 1) / 16f);
            Point aim = new((int)(p.Center.X / 16f), fy);
            for (int y = fy; y <= fy + 1; y++)
                for (int x = x0; x <= x1; x++)
                    if (WorldGen.SolidTile(x, y)) { aim = new Point(x, y); goto Found; }
            Found:
            Navigator.Aim(aim);
            p.controlUseItem = true;
        }
    }

    /// <summary>The whole world: a rollout's own reach (Head's lobs, a fall of 300+ rows) and the world's own updates
    /// elsewhere (frames, liquid, grass, kills far away) all come back at Restore (fs7: any smaller region left the
    /// world changed after a rollout). The world in use is maxTilesX x maxTilesY of the larger tile map.</summary>
    public static Rectangle RegionFor(Player p) => new(1, 1, Main.maxTilesX - 2, Main.maxTilesY - 2);

    private static int FloorUnder(Player p)
    {
        int x0 = (int)(p.position.X / 16f), x1 = (int)((p.position.X + p.width - 1) / 16f);
        for (int y = (int)(p.Bottom.Y / 16f); y < Main.maxTilesY - 5; y++)
            for (int x = x0; x <= x1; x++)
                if (WorldGen.SolidTile(x, y)) return y;
        return Main.maxTilesY;
    }

    private static bool OnPlatform(Player p)
    {
        if (p.velocity.Y != 0f) return false;
        int y = (int)(p.Bottom.Y / 16f), x0 = (int)(p.position.X / 16f), x1 = (int)((p.position.X + p.width - 1) / 16f);
        for (int x = x0; x <= x1; x++)
            if (Main.tile[x, y] is { HasTile: true, TileType: TileID.Platforms }) return true;
        return false;
    }

    private static bool PlacePlatform(Player p)
    {
        if (p.itemAnimation > 0 || PerchTile(p) is not Point pt) return false;
        int slot = Array.FindIndex(p.inventory, 0, 58, it => it.createTile == TileID.Platforms && it.stack > 0);
        if (slot < 0) return false;
        p.selectedItem = slot;
        Navigator.Aim(pt);
        p.controlUseItem = true;
        return true;
    }

    /// <summary>The nearest row under the feet a blast may come from: an own live stick below, else the floor.</summary>
    private static int DangerRow(Player p)
    {
        int feet = (int)(p.Bottom.Y / 16f), row = FloorUnder(p);
        foreach (Projectile pr in Main.projectile)
            if (pr.active && pr.owner == p.whoAmI && pr.type == ProjectileID.Dynamite && pr.Center.Y / 16f > feet)
                row = Math.Min(row, (int)(pr.Center.Y / 16f));
        return row;
    }

    private static int ColumnDepth()
    {
        for (int y = GroundRow; y < Main.maxTilesY - 5; y++)
            if (WorldGen.SolidTile(ColX, y) || WorldGen.SolidTile(ColX + 1, y)) return y - GroundRow;
        return Main.maxTilesY;
    }

    private static bool HasSticks(Player p) => p.inventory[Kit.DynamiteSlot] is { type: ItemID.Dynamite, stack: > 0 };

    private static void Throw(Player p, Vector2 at)
    {
        if (!HasSticks(p) || p.itemAnimation > 0 && p.selectedItem != Kit.DynamiteSlot) return;
        if (p.itemAnimation == 0) p.selectedItem = Kit.DynamiteSlot;
        Common.FightContext.Aim(at);
        p.controlUseItem = p.itemAnimation == 0;
    }

    /// <summary>Phase 0: beside the column, sticks lobbed into it until `D` rows are open, then over and in.</summary>
    private static void Head(Plan c, Player p, int k)
    {
        int feet = (int)(p.Bottom.Y / 16f);
        if (feet > GroundRow + 1)
        {
            Rain(c with { Kind = 2 }, p, k);
            return;
        }
        int depth = ColumnDepth();
        float colC = ColX * 16f + 16f;
        float spot = depth >= c.D ? colC : colC + c.Side * 160f;
        float dx = spot - p.Center.X;
        int go = Math.Abs(dx) > 6f ? Math.Sign(dx) : 0;
        p.controlLeft = go < 0;
        p.controlRight = go > 0;
        if (go != 0 && Math.Abs(p.velocity.X) < 0.5f && p.velocity.Y == 0f) p.controlJump = k % 20 < 10;
        if (depth < c.D && Math.Abs(dx) <= 16f && p.velocity.Y == 0f && k % c.Every < 30)
            Throw(p, new Vector2(colC, (GroundRow + depth) * 16f - c.AimUp * 16f));
    }

    /// <summary>Phase 1: the feet `G` rows over the danger row, sticks straight down, braking, dropping, climbing.</summary>
    private static void Rain(Plan c, Player p, int k)
    {
        int feet = (int)(p.Bottom.Y / 16f), above = DangerRow(p) - feet;
        bool grounded = p.velocity.Y == 0f, onPlat = OnPlatform(p);
        float colC = ColX * 16f + 16f, dx = colC - p.Center.X;
        if (Math.Abs(dx) > 6f) { p.controlLeft = dx < 0; p.controlRight = dx > 0; }
        if (above < c.G)
        {
            // Too close: up (the jump, then fresh presses for the bottle jumps, held for the carpet), a platform past the apex.
            if (grounded) p.controlJump = k % 30 < 15;
            else
            {
                p.controlJump = k % 10 < 7;
                if (p.velocity.Y > 0.5f && !CarpetOn && PlacePlatform(p)) return;
            }
        }
        else if (above > c.G + 4)
        {
            if (onPlat) p.controlDown = true;
        }
        else if (!grounded && p.velocity.Y > 0f)
        {
            if (CarpetOn) p.controlJump = true;
            else if (PlacePlatform(p)) return;
        }
        if (above >= c.G && k % c.Every < 30) Throw(p, new Vector2(p.Center.X, p.Center.Y + 240f));
    }

    /// <summary>The ladder plan's controls: a function of the pilot's state and the tiles under it.</summary>
    private static void Ladder(Plan c, Player p, int k)
    {
        int feet = (int)(p.Bottom.Y / 16f), floor = FloorUnder(p), above = floor - feet;
        bool onPlat = OnPlatform(p), grounded = p.velocity.Y == 0f;
        if (above < c.Gap)
        {
            // Too close to the floor: jump, and a platform under the feet once the rise is spent.
            if (grounded) p.controlJump = k % 30 < 15;
            else if (p.jump > 0) p.controlJump = true;
            else if (p.velocity.Y > 0f && PlacePlatform(p)) return;
        }
        else if (above > c.Gap + 2)
        {
            // The floor has gone down: through the platform, and a new one at the gap.
            if (onPlat) p.controlDown = true;
            else if (p.velocity.Y > 0f && above <= c.Gap + 3 && PlacePlatform(p)) return;
        }
        else if (!grounded && p.velocity.Y > 0f && PlacePlatform(p)) return;
        // Sticks straight down (they fall through platforms) whenever the feet are the gap over the floor.
        if (above >= c.Gap && k % c.Every < 30 && HasSticks(p) && (p.itemAnimation == 0 || p.selectedItem == Kit.DynamiteSlot))
        {
            if (p.itemAnimation == 0) p.selectedItem = Kit.DynamiteSlot;
            Common.FightContext.Aim(new Vector2(p.Center.X, p.Center.Y + 240f));
            p.controlUseItem = p.itemAnimation == 0;
        }
    }

    /// <summary>A column beside the pilot open for 3 rows under the feet (no tile, no platform), nearest first.</summary>
    private static int? OpenColumn(Player p)
    {
        int fy = (int)(p.Bottom.Y / 16f), cx = (int)(p.Center.X / 16f);
        foreach (int dx in new[] { 0, -1, 1, -2, 2 })
        {
            int x = cx + dx;
            bool open = true;
            for (int y = fy; y < fy + 3 && open; y++) open = WorldGen.InWorld(x, y, 2) && !Main.tile[x, y].HasTile;
            if (open) return x;
        }
        return null;
    }

    /// <summary>An empty tile one or two rows under the feet with a solid tile or a platform beside it.</summary>
    private static Point? PerchTile(Player p)
    {
        int cx = (int)(p.Center.X / 16f), row = (int)(p.Bottom.Y / 16f) + (p.velocity.Y > 4f ? 1 : 0);
        for (int r = row; r <= row + 1; r++)
            foreach (int dx in new[] { 0, -1, 1 })
            {
                int x = cx + dx;
                if (!WorldGen.InWorld(x, r, 2) || Main.tile[x, r].HasTile) continue;
                if (WorldGen.SolidTile(x - 1, r) || WorldGen.SolidTile(x + 1, r)
                    || Main.tile[x - 1, r] is { HasTile: true, TileType: TileID.Platforms } || Main.tile[x + 1, r] is { HasTile: true, TileType: TileID.Platforms })
                    return new Point(x, r);
            }
        return null;
    }

    private static int FeetRow(Vector2 pos) => (int)((pos.Y + 42f) / 16f);

    /// <summary>What a rollout saw at its end. A fresh one per rollout, made after the Take: KernelFork.Restore puts back every
    /// BossPilot object and static it snapshotted (this task's fields among them), so anything kept there is gone by the time
    /// the plan is scored (it was, until 2026-11-10: every score read the real state's values).</summary>
    private sealed class End
    {
        public int FallStart, Life, Bad, Floor, Thrown;
        public float Vy, X;
        public bool Wet;
        public string Why;
        public double Sticks;
    }

    /// <summary>The live sticks at the horizon (the fuse outlasts it): one under the feet whose blast box misses the pilot is worth the rows a blast
    /// digs; one whose blast box holds the pilot now costs as a hurt.</summary>
    private static double Sticks(Player p, End e)
    {
        double v = 0;
        int good = 0;
        Rectangle hb = p.Hitbox;
        e.Bad = 0;
        foreach (Projectile pr in Main.projectile)
        {
            if (!pr.active || pr.owner != p.whoAmI || pr.type != ProjectileID.Dynamite) continue;
            if (StickSim.Hurts(pr.Center, hb)) { v -= 3000; e.Bad++; }
            else if (pr.Center.Y > p.Bottom.Y + 8f && good++ < 8) v += 6.5;
        }
        return v;
    }

    private int pickWins, structuredWins, unsafeWins;

    private static bool Observe(End e, Player p, int k)
    {
        if (k == Horizon - 1) { e.Sticks = Sticks(p, e); e.Floor = FloorUnder(p); e.X = p.Center.X / 16f; e.Thrown = Thrown(p); }
        e.FallStart = p.fallStart;
        e.Vy = p.velocity.Y;
        e.Life = p.statLife;
        e.Wet = p.wet;
        return true;
    }

    /// <summary>Lexicographic: (a) safe (no hurt at all, no own stick's box on the pilot at the horizon, no fall pending whose
    /// landing hurts by the game's rule), then a Head/Rain/throwing plan before the pickaxe; (b) within that, the rows
    /// the live sticks below will still open (6.5 each, the measured envelope) plus the depth gained.</summary>
    private (int Tier, double Value) Score(Plan c, KernelFork.Rollout r, End e, int row0)
    {
        if (r.Pos.Count == 0) return (-9, -1e9);
        Vector2 end = r.Pos[^1];
        int pendingRows = 0;
        if (!r.Died && e.Vy > 2f && !e.Wet) pendingRows = Math.Max(0, e.Floor - e.FallStart - 25);
        bool full = r.Ticks == Horizon && !r.Died;
        bool safe = full && r.Hurts.Count == 0 && pendingRows == 0 && e.Bad == 0;
        bool structured = c.Kind > 0 || c.Gap > 0 || c.Hold2 > 0 || c.First >= 0 || c.Perch || c.Climb > 0;
        int deepest = r.Pos.Max(FeetRow);
        double v = FeetRow(end) - row0 + 0.25 * (deepest - row0) - 0.5 * Math.Abs(end.X + 10f - holeX) / 16f;
        if (full) v += e.Sticks;
        if (FeetRow(end) > Main.UnderworldLayer + 2) v += 200;
        // A structured plan outranks the pickaxe only when it gets somewhere: rows gained, or a stick left below to dig them.
        bool progress = FeetRow(end) - row0 >= 2 || e.Sticks > 0;
        e.Why = $"t{(safe ? (structured && progress ? 2 : 1) : 0)} v{v:0} full {full} hurts {r.Hurts.Count}{(r.Hurts.Count > 0 ? "@" + r.Hurts[0].Tick + "/" + r.Hurts[0].By : "")} pend {pendingRows} bad {e.Bad} sticks {e.Sticks:0} end {FeetRow(end) - row0}";
        if (safe) return (structured && progress ? 2 : 1, v);
        // Unsafe: ranked by how bad (a death or an own blast worst).
        v -= 3000 * r.Hurts.Count + 20 * r.Hurt + 200 * pendingRows;
        if (r.Died || r.Hurts.Any(h => h.By != null && h.By.Contains("Dynamite"))) v -= 100000;
        return (0, v);
    }

    private void Make()
    {
        planning = false;
        Player p = Main.LocalPlayer;
        if (p.dead || Result != null) return;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        // A stick stack into the throwing slot (as the inventory screen would): when it is spent, or when the slot holds
        // something else (on the surface states it held 232 Wood and the kit's 250 sticks sat elsewhere: no plan ever threw).
        Item ds = p.inventory[Kit.DynamiteSlot];
        if ((ds.stack <= 0 || ds.type != ItemID.Dynamite) && p.itemAnimation == 0)
        {
            int more = Array.FindIndex(p.inventory, i => i.type == ItemID.Dynamite && i.stack > 0);
            if (more >= 0) (p.inventory[more], p.inventory[Kit.DynamiteSlot]) = (p.inventory[Kit.DynamiteSlot], p.inventory[more]);
        }
        int cx = (int)(p.Center.X / 16f), cy = (int)(p.Center.Y / 16f);
        var region = RegionFor(p);
        KernelFork.State s = KernelFork.Take(region);
        takeMs += s.TakeMs;
        int row0 = FeetRow(p.position);
        Plan bestPlan = null;
        KernelFork.Rollout bestRoll = null;
        double bestScore = double.NegativeInfinity, throwScore = double.NegativeInfinity;
        string throwWhy = "";
        float bestEndX = 0, headX = 0;
        int bestThrown = 0, headThrown = -1;
        var kindBest = new Dictionary<string, (double Sc, string Why)>();
        float hx = holeX;
        // The current plan carried on (its later phases: the throws after a climb, the drop after a perch) beside fresh ones.
        var cands = new List<Plan>(Plans);
        Plan carried = plan != null && plan.Offset + Commit <= 900 ? plan with { Offset = plan.Offset + Commit } : null;
        if (carried != null) cands.Add(carried);
        foreach (Plan c in cands)
        {
            var e = new End();
            KernelFork.Rollout r = KernelFork.Run(s, (pl, k) => Inputs(c, pl, k, hx), Horizon, (pl, k) => Observe(e, pl, k));
            rollMs += r.Ms;
            if (r.Leaks > 0 && leaks++ < 5) Console.WriteLine($"[BossPilot] fork_ride LEAK: decision {decisions + 1} plan {c} {r.Leaks} tiles outside {region}, first {r.FirstLeak}");
            (int tier, double val) = Score(c, r, e, row0);
            double sc = tier * 1e7 + val + (c == carried ? 2 : 0);
            int thrownHere = e.Thrown - Thrown(p);
            string kind = c.Kind == 1 ? "head" : c.Kind == 2 ? "rain" : c.Pick ? "pick" : "other";
            if (!kindBest.TryGetValue(kind, out var kb) || sc > kb.Sc) kindBest[kind] = (sc, $"{c.Kind}/{c.G}/{c.Every} {e.Why}");
            if (sc > bestScore) { bestScore = sc; bestPlan = c; bestRoll = r; bestEndX = e.X; bestThrown = thrownHere; }
            if (c.Kind == 1 && c.Side == 1 && c.Offset == 0 && headThrown < 0) { headX = e.X; headThrown = thrownHere; }
            if (c.First >= 0 && sc > throwScore)
            {
                throwScore = sc;
                throwWhy = $"{c} {sc:0} hurts {r.Hurts.Count}:{string.Join("+", r.Hurts.Select(h => $"{h.Damage}@{h.Tick}/{h.By}"))} died {r.Died} end row {FeetRow(r.Pos[^1])} fallStart {e.FallStart}";
            }
        }
        plan = bestPlan;
        int bt = (int)Math.Floor(bestScore / 1e7 + 0.5);
        if (bt >= 2) structuredWins++; else if (bt == 1) pickWins++; else unsafeWins++;
        predicted = bestRoll.Pos;
        t = 0;
        decisions++;
        string key = (plan with { Offset = 0 }).ToString() + (plan.Offset > 0 ? " (carried)" : "");
        picks[key] = picks.GetValueOrDefault(key) + 1;
        if (decisions <= 10) Console.WriteLine($"[BossPilot] fork_ride diag: decision {decisions} row {row0} best {plan} thrown {bestThrown} | " + string.Join(" | ", kindBest.Select(kv => $"{kv.Key}: {kv.Value.Why}")));
        last = $"{plan} score {bestScore:0} hurt {bestRoll.Hurt} died {bestRoll.Died} end row {FeetRow(bestRoll.Pos[^1])} | best throw {throwWhy}";
        double ms = sw.Elapsed.TotalMilliseconds;
        maxDecisionMs = Math.Max(maxDecisionMs, ms);
        if (decisions % 20 == 1) Console.WriteLine($"[BossPilot] fork_ride: decision {decisions} row {row0} {last} ({ms:0} ms)");
    }

    public override void Control(Player p)
    {
        if (Result != null) return;
        // Ticks the ride did not drive (the combat layer's): the plan no longer matches, a fresh one.
        if (lastTick != 0 && Main.GameUpdateCount != lastTick + 1 && plan != null && t >= 0)
        {
            skipped++;
            t = -1;
        }
        lastTick = Main.GameUpdateCount;
        tick++;
        int feet = (int)(p.Bottom.Y / 16f);
        if (feet > Main.UnderworldLayer + 2 && Navigator.Grounded(p))
        {
            Result = "success";
            return;
        }
        if (feet >= best + 3) { best = feet; bestTick = tick; }
        if (tick - bestTick > Stall * 60)
        {
            Result = $"fail: ride stalled at row {feet}";
            return;
        }
        if (tick > maxSeconds * 60)
        {
            Result = "fail: time";
            return;
        }
        if (plan == null || t < 0)
        {
            KernelFork.ResetControls(p);
            if (!planning) { planning = true; KernelFork.Enqueue(Make); }
            return;
        }
        // The real tick against the rollout's (this Control sees the end of the previous tick).
        if (t > 0 && predicted != null && t - 1 < predicted.Count)
        {
            checkedTicks++;
            if (predicted[t - 1] != p.position && partings++ < 5)
                Console.WriteLine($"[BossPilot] fork_ride parting: decision {decisions} tick {t - 1} ({plan}) predicted {predicted[t - 1]} real {p.position}");
        }
        Inputs(plan, p, t, holeX);
        t++;
        if (t >= Commit && !planning)
        {
            // This tick runs the plan's last committed input; the next plan starts from the state after it.
            planning = true;
            KernelFork.Enqueue(Make);
            t = -1;
        }
    }
}
