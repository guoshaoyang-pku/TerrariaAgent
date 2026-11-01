using System;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Common;
using BossPilot.Bosses.BeeSkelWof;

namespace BossPilot.Bosses;

/// <summary>
/// Wall of Flesh (mouth 113 aiStyle 27, eyes 114 aiStyle 28, The Hungry 115).
/// Kernel facts used: NPC.SpawnWOF(pos) needs pos below maxTilesY-205 and only
/// shifts the spawn while a player is within 1200 px; the wall then moves at a
/// fixed direction with |vx| = 1.5 (+0.25 &lt;75%, +0.4 &lt;50%, +0.5 &lt;25%, +0.6 &lt;10%)
/// and its Y centered between floor and ceiling scans clamped to
/// [UnderworldLayer+10, +80]. Player.WOFTongue hurts anything inside the
/// 140 px band at position.X+40 (-96 when moving right) at any height, and
/// "tongues" (pulls, later kills) a gross player that is behind the wall or above
/// UnderworldLayer. Eyes share the mouth's life (realLife) with 0 defense vs the
/// mouth's 12, fire EyeLaser (83, 3 updates/tick, 9-13 px/update) in bursts when
/// they have line of sight. The Hungry reach 300/500/700 px (x1.3 every other
/// 100 ticks) and turn into free-flying Hungry II when killed. WoF parts do not
/// count npc slots, so underworld spawns continue at maxSpawns 10*0.3 (Calming: 1).
/// </summary>
public sealed class WallOfFlesh : PilotPlan
{
    public override string Boss => "wall_of_flesh";

    // Post-Skeletron: Phoenix Blaster (dungeon Handgun + hellstone) with Meteor Shot
    // (pierces 2, no gravity, ~9600 px range), Necro armor (+15% ranged), the usual
    // mobility accessories plus Lucky Horseshoe; hellbridge potions: Obsidian Skin,
    // Water Walking (lava-walking on natural terrain), Swiftness, Ironskin,
    // Regeneration, Wrath, Calming.
    private static readonly Kit.Tier MinPreboss = new(
        ItemID.Minishark, ItemID.MusketBall, 999,
        ItemID.FossilHelm, ItemID.FossilShirt, ItemID.FossilPants,
        [ItemID.HermesBoots, ItemID.CloudinaBottle],
        [BuffID.ObsidianSkin, BuffID.Ironskin, BuffID.Calm], Life: 300, Potion: ItemID.HealingPotion);

    private static readonly Kit.Tier StageDefault = new(
        ItemID.PhoenixBlaster, ItemID.MeteorShot, 999,
        ItemID.NecroHelmet, ItemID.NecroBreastplate, ItemID.NecroGreaves,
        [ItemID.HermesBoots, ItemID.CloudinaBalloon, ItemID.Aglet, ItemID.AnkletoftheWind, ItemID.LuckyHorseshoe],
        [BuffID.ObsidianSkin, BuffID.WaterWalking, BuffID.Swiftness, BuffID.Ironskin, BuffID.Regeneration, BuffID.Wrath, BuffID.Calm],
        Life: 400, Potion: ItemID.HealingPotion);

    // One stage ahead (early hardmode): Clockwork Assault Rifle + Crystal Bullets, Cobalt armor.
    private static readonly Kit.Tier StagePlus = new(
        ItemID.ClockworkAssaultRifle, ItemID.CrystalBullet, 999,
        ItemID.CobaltHat, ItemID.CobaltBreastplate, ItemID.CobaltLeggings,
        [ItemID.HermesBoots, ItemID.CloudinaBalloon, ItemID.Aglet, ItemID.AnkletoftheWind, ItemID.LuckyHorseshoe],
        [BuffID.ObsidianSkin, BuffID.WaterWalking, BuffID.Swiftness, BuffID.Ironskin, BuffID.Regeneration, BuffID.Wrath, BuffID.Calm],
        Life: 500, Potion: ItemID.HealingPotion);

    private const int BridgeHalf = 420;

    // Expert/Master walls move at (1.5 + life steps + Expert steps) x1.35 + 0.35: 2.4 px/tick at full
    // life, ~8 below 2.5%. A Master fight lasts ~100 s and the wall covers ~1100 tiles, so Master
    // bridges run this far ahead (toward the world center), keeping 420 tiles behind the start.
    private const int MasterAhead = 1500;

    /// <summary>The run goes toward the world center.</summary>
    private static int FleeDir(Point site) => site.X >= Main.maxTilesX / 2 ? -1 : 1;

    /// <summary>Bridge span in tiles: (left end, right end).</summary>
    private static (int x0, int x1) BridgeSpan(Point site, int aheadTiles = 0)
    {
        if (RunSpan is (int rx0, int rx1)) return (rx0, rx1);
        int ahead = Math.Max(Main.masterMode ? MasterAhead : BridgeHalf, aheadTiles);
        int dir = FleeDir(site);
        int x0 = site.X - (dir > 0 ? BridgeHalf : ahead), x1 = site.X + (dir > 0 ? ahead : BridgeHalf);
        return (Math.Max(x0, 60), Math.Min(x1, Main.maxTilesX - 60));
    }

    public override void GrantLoadout(Player p, ScenarioConfig s)
    {
        // A kill flips the world to hardmode; every attempt is a first Wall of Flesh.
        Main.hardMode = false;
        // "gear:<bow>:<ammo>:<life>[:<accessory>...]": a run's actual bag, no armor (the WR route's post-bones check).
        if (s.Loadout?.StartsWith("gear:") == true)
        {
            string[] g = s.Loadout.Split(':');
            int Id(string n) => ItemID.Search.TryGetId(n, out int id) ? id : throw new ArgumentException($"unknown item {n}");
            // The rest: armor pieces go to their slots (by the item's head/body/leg slot), everything else is an accessory.
            int[] items = g.Skip(4).Select(Id).ToArray();
            Item Of(int t) => ContentSamples.ItemsByType[t];
            int Piece(Func<Item, bool> f) => items.FirstOrDefault(t => f(Of(t)));
            int head = Piece(it => it.headSlot > 0), body = Piece(it => it.bodySlot > 0), legs = Piece(it => it.legSlot > 0);
            Kit.Apply(p, new Kit.Tier(Id(g[1]), Id(g[2]), 999, head, body, legs,
                items.Where(t => t != head && t != body && t != legs).ToArray(), [], int.Parse(g[3])), s.MaxDurationSeconds);
            return;
        }
        Kit.Tier tier = s.Loadout switch { "min_preboss" => MinPreboss, "stage_plus" => StagePlus, _ => StageDefault };
        Kit.Apply(p, Main.masterMode ? Kit.Master(tier) : tier, s.MaxDurationSeconds);
        // Master natural underworld: a minecart (15 iron bars + 10 wood) for the track laid across it.
        if (Rides(s))
        {
            p.miscEquips[2].SetDefaults(ItemID.Minecart);
            // Start in the cart on the track: a track is not solid, and where the route crosses a
            // cave the pilot would fall out of the hook's reach before it latched.
            if (p.mount.Active) p.mount.Dismount(p);
            p.mount.SetMount(MountID.Minecart, p);
        }
    }

    /// <summary>
    /// Fights in the natural underworld ride a minecart on a track laid straight across it: the
    /// walkable natural route runs out (~240 tiles) long before the wall dies, and a track needs no
    /// support, so it is the quickest bridge (Classic walking won 0-100% of 2-4 attempts per run;
    /// riding 6/6 on both seeds; Master 0/6 walking, 12/12 riding). On a built hellbridge walking does better
    /// (10/10 no-hit vs 10/10 with 1-4 hits riding): the pilot runs past lasers, a cart cannot.
    /// </summary>
    private static bool Rides(ScenarioConfig s) => s.Arena == "natural";

    // A cart is 52 px tall and its jump peaks ~110 px up: anything lower and a dodge jump catches
    // the cut's ceiling at a terrain step, which stops the cart dead.
    private const int TrackHeadroom = 12;

    private static (int x0, int x1, int y, int dir) track;
    private static bool trackFound;

    /// <summary>
    /// Natural track (tiles): from 30 behind the route start across the world toward its center (the
    /// walking route's own direction may face a near edge) to the far edge, on the underworld row
    /// that needs the least digging. Hungry in the firing line make these fights ~135 s, about 1700
    /// tiles of wall travel, more than MasterAhead. Computed once, before the arena is touched.
    /// </summary>
    private static (int x0, int x1, int y, int dir) TrackSpan()
    {
        if (trackFound) return track;
        Point start = Route().start;
        int dir = FleeDir(start);
        int x0 = dir > 0 ? start.X - 30 : 60, x1 = dir > 0 ? Main.maxTilesX - 60 : start.X + 30;
        int y = Common.Movement.Cart.LeastDigRow(x0, x1, Main.UnderworldLayer + 20, Main.maxTilesY - 40, TrackHeadroom);
        track = (x0, x1, y, dir);
        trackFound = true;
        return track;
    }

    private static (Point start, int dir, int reach) route;
    private static bool routeFound;

    private static (Point start, int dir, int reach) Route()
    {
        if (!routeFound)
        {
            route = Sites.HellRouteBySim();
            routeFound = true;
            Trace.Line($"natural route start {route.start} dir {route.dir} reach {route.reach} tiles");
        }
        return route;
    }

    /// <summary>
    /// Bridge: over the lava sea under spawn, below the wall's Y clamp (UnderworldLayer+80), so
    /// its eyes sit ~25-30 tiles above the runway. A laser aimed at the pilot then crosses the
    /// pilot's new x at v_x*h/39 px off its height while the pilot keeps running (h = eye height),
    /// which flat, eye-level bridges never give. Natural: start of the farthest simulated natural route.
    /// </summary>
    public override Point ArenaSite(ScenarioConfig s)
    {
        // The plan instance is shared across scenarios: a wrapping tactic sets these again after this.
        KeepCap = null;
        AheadTiles = 0;
        RunSpan = null;
        // One row above the track: a cart placed with its feet at the track cell's bottom is already
        // under the rail and falls through it (the rail is not solid); from above it lands and snaps on.
        if (Rides(s)) { var t = TrackSpan(); return new Point(Route().start.X, t.y); }
        if (s.Arena == "natural") return Route().start;
        return BridgeSite();
    }

    private static Point? bridgeSite;
    private static int bridgeWorld = -1;

    /// <summary>
    /// The hellbridge row a runner would pick: the one between 160 and 95 rows above the world's
    /// bottom (below the wall's Y clamp, UnderworldLayer+80) whose span needs the least digging
    /// for the bridge and 10 rows over it (Cart.LeastDigRow), so it runs through the open
    /// cavern. The site is 6 rows below the bridge, as before.
    /// </summary>
    private static Point BridgeSite()
    {
        if (bridgeSite is Point cached && bridgeWorld == Main.worldID) return cached;
        var probe = new Point(Main.spawnTileX, Main.maxTilesY - 100);
        (int x0, int x1) = BridgeSpan(probe);
        int row = Common.Movement.Cart.LeastDigRow(x0, x1, Main.maxTilesY - 160, Main.maxTilesY - 101, 10);
        bridgeWorld = Main.worldID;
        bridgeSite = new Point(Main.spawnTileX, row + 6);
        Trace.Line($"hellbridge row {row} over {x0}..{x1}");
        return bridgeSite.Value;
    }

    /// <summary>
    /// An 840-tile hellbridge dug through the underworld the way a runner builds one
    /// (Common.Terrain.Bridge: the platform row and 3 rows of headroom, nothing else), or the
    /// cart route's track. The ash, hellstone and lava around it stay.
    /// </summary>
    public override void DecorateArena(Point site, ScenarioConfig s)
    {
        if (Rides(s))
        {
            (int tx0, int tx1, int ty, _) = TrackSpan();
            Common.Movement.Cart.LayRoute(tx0, tx1, ty, TrackHeadroom);
            Trace.Line($"track {tx0}..{tx1} row {ty}");
        }
        if (s.Arena != "bridge") return;
        (int x0, int x1) = BridgeSpan(site, AheadTiles);
        // 8 rows over the bridge: a full jump. Runners blast the ash pillars on the line with
        // dynamite, which leaves more than the 3 rows a hand-dug tunnel would.
        Terrain.Bridge(x0, x1, site.Y - 6, headroom: 8);
    }

    private int fleeDir;
    private float minX, maxX;
    private bool noDrop;

    public override void SpawnBoss(Player p, ScenarioConfig s)
    {
        Point site = TrialRunner.Instance.Context.Site;
        int behind;
        if (s.Arena == "natural")
        {
            var r = Route();
            fleeDir = r.dir;
            behind = 200;
            int end = r.start.X + r.dir * r.reach;
            minX = Math.Min(r.start.X - r.dir * 20, end) * 16f;
            maxX = Math.Max(r.start.X - r.dir * 20, end) * 16f;
            if (Rides(s))
            {
                (int tx0, int tx1, _, fleeDir) = TrackSpan();
                minX = (tx0 + 3) * 16f;
                maxX = (tx1 - 3) * 16f;
            }
        }
        else
        {
            // Spawn at the bridge end farther from the world center so the run uses the whole bridge.
            fleeDir = FleeDir(site);
            behind = BridgeHalf - 20;
            (int x0, int x1) = BridgeSpan(site, AheadTiles);
            minX = (x0 + 3) * 16f;
            maxX = (x1 - 3) * 16f;
        }
        Vector2 pos = new((site.X - fleeDir * behind) * 16f, (site.Y - 8) * 16f);
        NPC.SpawnWOF(pos);
    }

    /// <summary>
    /// A wall the pilot summoned itself (a campaign): it moves away from the side it spawned on, and the
    /// runway is the platform row the site stands on, as far as it runs both ways.
    /// </summary>
    public override void Adopted(Player p, FightContext ctx)
    {
        NPC wof = Main.wofNPCIndex >= 0 ? Main.npc[Main.wofNPCIndex] : null;
        fleeDir = wof != null ? (wof.Center.X < p.Center.X ? 1 : -1) : ctx.Site.X >= Main.maxTilesX / 2 ? -1 : 1;
        int y = ctx.Site.Y;
        bool Row(int x) => Main.tile[x, y].HasTile && (TileID.Sets.Platforms[Main.tile[x, y].TileType] || Main.tileSolid[Main.tile[x, y].TileType]);
        // From the site (or the pilot, standing on the row) out to both ends of the laid row; a gap of a
        // tile or two (an object left standing in the row) is stepped over.
        int x0 = Row(ctx.Site.X) ? ctx.Site.X : (int)(p.Center.X / 16), x1 = x0;
        while (x0 > 45 && (Row(x0 - 1) || Row(x0 - 2) || Row(x0 - 3))) x0--;
        while (x1 < Main.maxTilesX - 45 && (Row(x1 + 1) || Row(x1 + 2) || Row(x1 + 3))) x1++;
        // 12 tiles in from the ends: a knock from the side at the very end would drop the pilot off it.
        minX = (x0 + 12) * 16f;
        maxX = (x1 - 12) * 16f;
        // A platform runway hangs over the underworld: dropping through it is a fall into the lava.
        noDrop = TileID.Sets.Platforms[Main.tile[(x0 + x1) / 2, y].TileType];
        Trace.Line($"wof adopted: flee {fleeDir}, runway {x0}..{x1} at row {y}, drops {(noDrop ? "off" : "allowed")}");
    }

    protected override bool TakesErrands => false;

    /// <summary>A tactic's cap on how far ahead of the wall the pilot runs (DynamiteWall: one fuse of wall travel).</summary>
    public Func<NPC, float> KeepCap;
    /// <summary>A tactic's own runway span (tiles, left..right) in place of the 840-tile bridge: DynamiteWall's short dirt row.</summary>
    public static (int x0, int x1)? RunSpan;
    /// <summary>A tactic's longer run ahead of the start (DynamiteWall keeps a fuse of distance at the late wall speeds).</summary>
    public int AheadTiles;

    /// <summary>
    /// In the cart but not yet on the rails (the first ticks after mounting): no input at all. A
    /// direction press then dismounts (Player.Update: velocity.Y == 0 and !Minecart.OnTrack), and in
    /// Master the Shield of Cthulhu dash carried the pilot off the end of the track.
    /// </summary>
    public override bool Control(Player p, NPC boss, FightContext ctx)
    {
        if (Rides(ctx.Scenario) && Common.Movement.Cart.Riding(p) && !p.onTrack && ctx.Tick < 180)
        {
            p.controlLeft = p.controlRight = p.controlJump = p.controlDown = p.controlUp = false;
            p.dashDelay = Math.Max(p.dashDelay, 2);
            return true;
        }
        return base.Control(p, boss, ctx);
    }

    protected override Goal Think(Player p, NPC boss, FightContext ctx, out Vector2 aim, out bool shoot)
    {
        Planner.AllowDown = !noDrop;
        var goal = new Goal { X = p.Center.X, Tol = 16, WX = 0.5f, MinX = minX, MaxX = maxX, PreferY = float.NaN, KeepJump = true };
        NPC wof = Main.wofNPCIndex >= 0 ? Main.npc[Main.wofNPCIndex] : boss;
        aim = p.Center + new Vector2(-fleeDir * 300, 0);
        shoot = false;
        if (wof == null || !wof.active || wof.type != NPCID.WallofFlesh)
        {
            AddGenericHazards(p);
            return goal;
        }

        float hpFrac = (float)wof.life / wof.lifeMax;
        float vx = wof.velocity.X;
        // Player.WOFTongue contact band.
        float band = wof.position.X + 40f - (wof.direction > 0 ? 96f : 0f);
        Planner.AddBand(band, band + 140f, vx, 10f);
        AddGenericHazards(p);
        foreach (NPC n in Main.npc)
            if (n.active && n.type == NPCID.WallofFleshEye && Collision.CanHit(n.position, n.width, n.height, p.position, p.width, p.height))
                Planner.AddEye(n, wof, 5f);

        // Stay beyond the Hungry's reach (x1.3 surge) with a margin. Expert/Master keep the base 300 px
        // at any life, scaled per Hungry by up to 1.75 x 1.5 x 0.75.
        float reach = Main.expertMode ? 591f : hpFrac < 0.5f ? 700f : hpFrac < 0.75f ? 500f : 300f;
        float keep = reach * 1.3f + 260f;
        float gap = (p.Center.X - wof.Center.X) * wof.direction;
        bool riding = Common.Movement.Cart.Riding(p);
        // The track runs in mid-air, so get on at once (a latching track hook zeroes velocity: mount
        // before the wall is near). On the cart the lead stays at `keep`; the wall never catches up.
        if (Rides(ctx.Scenario) && !riding) Common.Movement.Cart.TryMount(p);
        // Expert/Master: below 5% the wall outruns the 6 px/tick pilot (up to ~8), so bank a big lead
        // while it is still slower (Meteor Shot has no gravity and ~9600 px of range).
        if (Main.expertMode && hpFrac < 0.25f && !riding) keep = 2400f;
        if (KeepCap != null) keep = Math.Min(keep, KeepCap(wof));
        goal.X = wof.Center.X + wof.direction * keep;
        goal.Tol = 48f;
        goal.WX = 1.5f;
        if (riding)
        {
            // A cart gains 0.04 px/tick^2 (brakes at 0.08) and coasts without friction, so the planner's
            // 40-tick horizon cannot see a position goal through: a goal at `keep` sends it coasting off
            // to the track end and back into the wall. Track a speed instead: the wall's, plus the
            // closing speed that still stops the gap error at 0.03 px/tick^2, never toward the wall.
            float gapErr = gap - keep;
            float wall = Math.Max(0f, wof.velocity.X * wof.direction);
            float u = wall - Math.Sign(gapErr) * MathF.Sqrt(0.06f * Math.Abs(gapErr));
            u = MathHelper.Clamp(u, 0f, PilotPhysics.MaxRun);
            goal.X = p.Center.X + wof.direction * u * Planner.Horizon;
            goal.Tol = 4f;
        }
        if (ctx.Scenario.Arena == "bridge")
        {
            // Stay on the runway: the eyes' height above the pilot is what makes running dodge lasers.
            goal.PreferY = ctx.Site.Y * 16f - PlayerSim.H / 2f;
            goal.WY = 3f;
        }

        NPC threat = NearestThreat(p, 520f, n => n.type is not (NPCID.WallofFlesh or NPCID.WallofFleshEye or NPCID.TheHungry));
        if (threat != null)
        {
            aim = LeadAt(p, threat);
            shoot = true;
            return goal;
        }
        // Eyes take full damage (defense 0); pick one with a clear line, else the mouth.
        NPC target = wof;
        float bestD = float.MaxValue;
        foreach (NPC n in Main.npc)
        {
            if (!n.active || n.type != NPCID.WallofFleshEye) continue;
            if (!Collision.CanHit(p.Center, 1, 1, n.position, n.width, n.height)) continue;
            float d = Math.Abs(n.Center.Y - p.Center.Y);
            if (d < bestD) { bestD = d; target = n; }
        }
        // The eyes' X is snapped to the mouth every tick with velocity.X left at 0, so lead them with
        // the wall's: unled, a ~7 px/tick wall (below 3.5%) meets the shot 4-5 tiles under the eye.
        aim = Gun.Lead(p, target.Center, new Vector2(wof.velocity.X, target.velocity.Y));
        shoot = Collision.CanHit(p.Center, 1, 1, target.position, target.width, target.height);
        return goal;
    }
}
