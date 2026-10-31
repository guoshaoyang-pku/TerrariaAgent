using System;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using BossPilot.Common;
using BossPilot.Bosses.Mechs;

namespace BossPilot.Bosses;

/// <summary>
/// The Destroyer. Loadout: MechKit (Daedalus Stormbow); Jester's Arrows go first in the
/// ammo slots because they pierce every segment they fall through, and the 80 body
/// segments share the head's life (realLife).
///
/// Kernel facts (AI_037): the head steers (speed 16, per-axis accel 0.1/0.15) only while
/// its hitbox overlaps solid tiles, platform tops or liquid, or while it is below the pilot
/// and outside the pilot's ±1000 px box; otherwise it falls with vy += 0.15 (cap 16). So a
/// head leaving the ground can climb at most 16²/0.3 ≈ 850 px of open air. Body segments
/// fire 8 px/tick death lasers (x3 updates, ±20 px aim noise) at random while they have
/// line of sight; hit segments release Probes (1 in 25, once per segment).
///
/// Arena: the classic sky bridge. Surface arenas get one long platform row 80 tiles above
/// the floor (out of reach of a head that left the ground; the pilot is placed on it when
/// the Mechanical Worm is used), the space arena's 10-tile stone floor becomes a platform
/// row (stone would let the head steer right under the pilot), and the enclosed box gets
/// one platform row 6 tiles under its ceiling; in there the Adamantite Repeater fires
/// Jester's Arrows straight at the body, since the ceiling stops Daedalus arrows, and the
/// pilot holds the end of the row away from the head. Spawned 80 tiles below the pilot,
/// like an off-screen summon: below and outside the 1000 px box it homes upward.
///
/// Control: the WormPredictor rolls the head forward with AI_037's own rules and slides
/// the body along its trail; the MPC planner dodges that chain, Probes, their scheduled
/// lasers and death lasers. The goal keeps the pilot on the bridge, moving, and far from
/// the body. Shots go at the body (Probes only within ProbeReach, wyverns and harpies first): each
/// shot is either a Stormbow volley on the cursor where most segments will be, or a straight
/// Repeater shot along the body, whichever VolleyAim expects to deal more per tick. A piercing
/// hit makes that segment immune for 10 ticks and Jester's Arrows lose 10% per hit, so damage
/// follows distinct segments per shot (Master: 1.0-1.4 per Stormbow arrow aimed at the nearest
/// segment, 2.4-2.5 aimed by VolleyAim, 7-10 per Repeater rake).
/// </summary>
public sealed class Destroyer : MechPlan
{
    public override string Boss => "destroyer";

    // The enclosed box's stand row: 6 tiles under its ceiling (best of rows at 24/34/44 and
    // three rows at 12/24/36; standing on the floor was worst - the head homes underground).
    private const int EncHigh = 44;
    private readonly WormPredictor worm = new(), wyvern = new();
    private readonly VolleyAim volley = new();
    private Vector2 volleyAim;
    private int wantSlot;
    private float standY;      // world Y of the surface the pilot fights on
    private float spanL, spanR;
    private int nearCount;
    private readonly Vector2[] near = new Vector2[256];

    public override void GrantLoadout(Player p, ScenarioConfig s)
    {
        base.GrantLoadout(p, s);
        if (s.Loadout is "stage_default" or "stage_plus")
        {
            MechKit.Put(p, 54, ItemID.JestersArrow, 999);
            MechKit.Put(p, 55, ItemID.HolyArrow, 999);
            // Same Adamantite bars as the armor: direct fire for the enclosed box, whose ceiling
            // stops Daedalus arrows (they spawn 600 px above the pilot).
            MechKit.Put(p, 1, ItemID.AdamantiteRepeater);
        }
    }

    private static bool Bridge(ScenarioConfig s) => s.Arena == "flat_platforms" || s.Arena == "open_sky" && s.Biome != "space";

    // "shaft": the Classic WR's way (KB routes.md): a 2-wide shaft by the house with a rope down it, the pilot hanging
    // on the rope, Dynamite dropped down the shaft as the worm burrows past (no wings, no bow).
    private const int HangDepth = 12, DynamiteSlot = 2;
    // Dynamite's fuse runs 5 s: it lies on the shaft's floor when it goes off (BP_SHAFT_DEPTH for harness studies).
    private static readonly int ShaftDepth = int.TryParse(Environment.GetEnvironmentVariable("BP_SHAFT_DEPTH"), out int d) ? d : 90;
    private static bool Shaft(ScenarioConfig s) => s.Arena == "shaft";
    private bool shaftMode;
    private int ropeX, hangRow, dropped, shaftTicks;

    public override void DecorateArena(Point site, ScenarioConfig s)
    {
        base.DecorateArena(site, s);
        // A skybridge as runners build it (dug where it meets a tree or hill); in space a platform
        // floor over the open sky; in the box a raised row.
        if (Bridge(s))
        {
            // One row: a walkable bridge with headroom (Terrain.Bridge); more: platform rows RowGap apart under it.
            Terrain.Bridge(site.X - 75, site.X + 74, site.Y - s.BridgeHeight);
            for (int r = 1; r < s.BridgeRows; r++)
                Terrain.Platforms(site.X - 75, site.X + 74, site.Y - s.BridgeHeight + RowGap * r);
        }
        else if (s.Arena == "open_sky")
        {
            // The middle of the sky floor as platforms: Stormbow arrows rain through them onto the
            // segments circling below (a stone floor stopped nine in ten volleys).
            for (int x = site.X - 80; x <= site.X + 79; x++)
                if (Main.tile[x, site.Y].HasTile && Main.tile[x, site.Y].TileType == TileID.Stone) Main.tile[x, site.Y].ClearTile();
            Terrain.Platforms(site.X - 80, site.X + 79, site.Y);
        }
        if (s.Arena == "enclosed") Terrain.Platforms(site.X - 48, site.X + 47, site.Y - EncHigh);
        if (Shaft(s))
        {
            for (int y = site.Y - 6; y <= site.Y + ShaftDepth; y++)
            for (int x = site.X; x <= site.X + 1; x++)
                if (Main.tile[x, y].HasTile) WorldGen.KillTile(x, y, noItem: true);
            // A rope in both columns: a hit knocks the pilot off and into either one (dyn2: the next column had none).
            for (int x = site.X; x <= site.X + 1; x++)
            for (int y = site.Y - 6; y <= site.Y + ShaftDepth; y++) WorldGen.PlaceTile(x, y, TileID.Rope, mute: true, forced: true);
        }
        int stand = Bridge(s) ? site.Y - s.BridgeHeight : s.Arena == "enclosed" ? site.Y - EncHigh : site.Y;
        if (s.Candles) MechKit.PeaceCandles(site.X, stand);
    }


    public override void SpawnBoss(Player p, ScenarioConfig s)
    {
        Point site = TrialRunner.Instance.Context.Site;
        int half = s.Arena == "enclosed" ? 48 : 75;
        spanL = (site.X - half) * 16f; spanR = (site.X + half) * 16f;
        standY = site.Y * 16f;
        floorY = standY;
        if (Bridge(s))
        {
            // Walk up before using the Mechanical Worm: stand on the bridge.
            standY = (site.Y - s.BridgeHeight) * 16f;
            floorY = standY + (s.BridgeRows - 1) * RowGap * 16f;
            p.position = new Vector2(site.X * 16f - p.width / 2f, standY - p.height);
            p.velocity = Vector2.Zero;
            p.fallStart = (int)(p.position.Y / 16f);
            p.wingTime = p.wingTimeMax;
        }
        shaftMode = Shaft(s);
        if (shaftMode)
        {
            ropeX = site.X;
            hangRow = site.Y + HangDepth;
            dropped = shaftTicks = 0;
            p.position = new Vector2(ropeX * 16f + 8f - p.width / 2f, hangRow * 16f - p.height);
            p.velocity = Vector2.Zero;
            p.fallStart = (int)(p.position.Y / 16f);
        }
        int i = NPC.NewNPC(new Terraria.DataStructures.EntitySource_BossSpawn(p), site.X * 16, site.Y * 16 + 80 * 16, NPCID.TheDestroyer, Start: 1);
        if (i < Main.maxNPCs) Main.npc[i].target = p.whoAmI;
    }

    /// <summary>The weapon slot to fire from: the kit's slot 0, or the one the campaign selected.</summary>
    private int weaponSlot;
    private bool wingless;
    /// <summary>A/B switch (BP_WYVERN_MODEL=0 turns it off).</summary>
    private static readonly bool WyvernModel = Environment.GetEnvironmentVariable("BP_WYVERN_MODEL") != "0";
    /// <summary>
    /// A/B switch (BP_STAY_UP=0 turns it off): no drops through the row even with wings, and a steep cost
    /// below it (mfi: dives 10-30 rows under the deck met the body's lasers).
    /// </summary>
    private static readonly bool StayUp = Environment.GetEnvironmentVariable("BP_STAY_UP") != "0";
    /// <summary>A/B switch (BP_HEAD_FIRST=0 turns it off).</summary>
    private static readonly bool HeadFirst = Environment.GetEnvironmentVariable("BP_HEAD_FIRST") != "0";
    private const int RowGap = 5;
    /// <summary>World Y of the lowest platform row (the stand row itself on a one-row bridge).</summary>
    private float floorY;

    /// <summary>
    /// A Destroyer the pilot summoned itself (a campaign): the stand is the platform row the site is on, as far
    /// as it runs both ways, and the weapon is the one the pilot holds.
    /// </summary>
    public override void Adopted(Player p, FightContext ctx)
    {
        this.ctx = ctx;
        int y = ctx.Site.Y;
        bool Row(int x) => Main.tile[x, y].HasTile && (TileID.Sets.Platforms[Main.tile[x, y].TileType] || Main.tileSolid[Main.tile[x, y].TileType]);
        int x0 = ctx.Site.X, x1 = x0;
        while (x0 > 45 && Row(x0 - 1)) x0--;
        while (x1 < Main.maxTilesX - 45 && Row(x1 + 1)) x1++;
        spanL = x0 * 16f;
        spanR = (x1 + 1) * 16f;
        standY = y * 16f;
        // Lower rows under the stand (at most RowGap + 1 apart): the floor a drop still lands on.
        int floor = y;
        for (int k = 1; k <= RowGap + 1 && floor + k < Main.maxTilesY; k++)
            if (Main.tile[ctx.Site.X, floor + k].HasTile && TileID.Sets.Platforms[Main.tile[ctx.Site.X, floor + k].TileType])
            {
                floor += k;
                k = 0;
            }
        floorY = floor * 16f;
        weaponSlot = p.selectedItem;
        global::BossPilot.Bosses.BeeSkelWof.Trace.Line($"destroyer adopted: stand row {y}, span {x0}..{x1}, weapon {p.HeldItem.Name}");
    }

    public override bool Control(Player p, NPC boss, FightContext ctx)
    {
        this.ctx = ctx;
        if (shaftMode) return ShaftControl(p);
        RefreshBiomes(p, ctx);
        // Without wings a pilot off the row falls the whole way down: no drops, hard ends.
        wingless = p.wingTimeMax <= 0;
        planner.AllowDrop = !StayUp && (!wingless || p.position.Y + p.height < floorY - 8f);
        Threats th = planner.Threats;
        th.Clear();
        nearCount = 0;
        if (worm.Build(p))
        {
            worm.AddThreats(th, p, 1400f);
            for (int j = 0; j <= worm.Segments && nearCount < near.Length; j += 2)
            {
                Vector2 q = worm.SegmentAt(j, 0);
                if (Vector2.DistanceSquared(q, p.Center) < 700f * 700f) near[nearCount++] = q;
            }
        }
        // A wyvern homes on the pilot (AI_006) and its body follows the head's path: rolled forward like the worm.
        bool wy = WyvernModel && wyvern.Build(p, NPCID.WyvernHead) && Vector2.Distance(Main.npc[wyvern.Head].Center, p.Center) < 1600f;
        if (wy) wyvern.AddThreats(th, p, 1400f, margin: 8f, grow: 0.4f);
        CollectThreats(p, n => n.type >= NPCID.TheDestroyer && n.type <= NPCID.TheDestroyerTail
            || wy && n.type >= NPCID.WyvernHead && n.type <= NPCID.WyvernTail);
        foreach (NPC n in Main.npc)
            if (n.active && n.type == NPCID.Probe && Vector2.DistanceSquared(n.Center, p.Center) < 900f * 900f)
                ShotSchedule.Probe(n, th);
        float patrol = PatrolTarget(p, 320f);
        // In the box, hold the end of the high row away from the head: a head leaving the floor
        // cannot arc that far up and sideways, and fewer segments have line of sight there.
        if (ctx.Scenario.Arena == "enclosed" && worm.Head >= 0)
            patrol = Main.npc[worm.Head].Center.X > (spanL + spanR) / 2f ? spanL + 96f : spanR - 96f;
        Drive(p, (s, t) => Goal(s, t, patrol));
        NPC intruder = Intruder(p);
        NPC picked = PickTarget(p, out bool visible);
        NPC target = intruder ?? picked;
        if (intruder != null) visible = true;
        if (ctx.Scenario.Arena == "enclosed" && p.inventory[1].type == ItemID.AdamantiteRepeater)
        {
            p.selectedItem = 1;
            bool part = target != null && target.type >= NPCID.TheDestroyer && target.type <= NPCID.TheDestroyerTail;
            if (part && (p.itemAnimation <= 2 || volleyAim == Vector2.Zero))
                volleyAim = volley.Load(p, worm) ? volley.BestRay(p, RepeaterSpeed) ?? Vector2.Zero : Vector2.Zero;
            if (target == null) p.controlUseItem = false;
            else
            {
                // Along the body when a ray finds several segments, else straight at the target.
                FightContext.Aim(part && volleyAim != Vector2.Zero && volley.RayExpected >= 1.5f ? volleyAim
                    : Aiming.DirectLead(p, target.Center, target.position - target.oldPosition, RepeaterSpeed));
                Common.Combat.Ballistics.Trigger(p);
            }
        }
        else
        {
            bool part = target != null && target.type >= NPCID.TheDestroyer && target.type <= NPCID.TheDestroyerTail;
            if (part && p.inventory[0].type == ItemID.DaedalusStormbow) ShootSegments(p, target);
            else if (target != null && p.HeldItem.type == ItemID.AdamantiteRepeater)
            {
                // A close Probe or an intruder: the Repeater in hand shoots it straight, no switch.
                FightContext.Aim(Aiming.DirectLead(p, target.Center, target.position - target.oldPosition, RepeaterSpeed));
                Common.Combat.Ballistics.Trigger(p);
            }
            else ShootHeld(p, target, part, visible, close: intruder != null || target != null && target.type == NPCID.Probe
                && Vector2.Distance(target.Center, p.Center) < 200f);
            if (ctx.Tick % 120 == 0)
                global::BossPilot.Bosses.BeeSkelWof.Trace.Line($"destroyer t{ctx.Tick}: ray {volley.RayExpected:0.0}, target {(target == null ? "none" : Lang.GetNPCNameValue(target.type))} at {(target == null ? 0 : (int)Vector2.Distance(target.Center, p.Center))} px, speed {Aiming.ShotSpeed(p):0.0}, wings {p.wingTimeMax}");
        }
        Finish(p);
        return true;
    }

    /// <summary>
    /// The held weapon (the campaign's bow; slot 0 of the harness kits). Piercing arrows (Jester's,
    /// Hellwing: one hit per segment) go along the body when VolleyAim finds a ray through three or more
    /// predicted segments at the bow's own shot speed; else a shot that stops at the first segment goes at
    /// the head (defense 0, the body 30) when it is not much farther than the nearest segment. Nothing in
    /// line of sight: hold the arrows (they would stop in the hill). An intruder or a Probe about to touch
    /// the pilot (`close`) is shot first.
    /// </summary>
    /// <summary>
    /// Hanging on the shaft's rope: hold at the hang row, drink below half life, and drop Dynamite (a 250 px blast,
    /// 250 damage to every segment in it) whenever enough of the body is in the shaft's column below.
    /// </summary>
    private bool ShaftControl(Player p)
    {
        shaftTicks++;
        p.controlLeft = p.controlRight = p.controlJump = p.controlUseItem = p.controlUp = p.controlDown = false;
        int feet = (int)((p.position.Y + p.height) / 16f);
        if (!p.pulley) p.controlUp = true; // a press while overlapping the rope grabs it
        if (!p.pulley && shaftTicks % 6 == 0)
        {
            int hx = (int)((p.position.X + p.width / 2) / 16f), hy = (int)((p.position.Y - 8f) / 16f);
            global::BossPilot.Bosses.BeeSkelWof.Trace.Line($"destroyer shaft off rope: t={shaftTicks} v=({p.velocity.X:F1},{p.velocity.Y:F1}) ropeCount={p.ropeCount} " +
                $"rope@head={WorldGen.IsRope(hx, hy)} col={hx}/{ropeX} jump={p.controlJump} grap={p.grappling[0]} imm={p.immuneTime}");
        }
        else if (feet < hangRow - 1) p.controlDown = true;
        else if (feet > hangRow + 1) p.controlUp = true;
        if (p.statLife < p.statLifeMax2 / 2 && p.potionDelay == 0) p.QuickHeal();
        Vector2 c = p.Center;
        int below = 0;
        foreach (NPC n in Main.npc)
            if (n.active && n.type is NPCID.TheDestroyer or NPCID.TheDestroyerBody or NPCID.TheDestroyerTail
                && Math.Abs(n.Center.X - c.X) < 160f && n.Center.Y - c.Y is > 96f and < 560f) below++;
        if (below >= 3 && p.itemAnimation == 0 && !p.inventory[DynamiteSlot].IsAir)
        {
            p.selectedItem = DynamiteSlot;
            global::BossPilot.Explore.Navigator.Aim(new Point(ropeX, hangRow + 20));
            p.controlUseItem = true;
            dropped++;
        }
        if (shaftTicks % 120 == 0)
            global::BossPilot.Bosses.BeeSkelWof.Trace.Line($"destroyer shaft: t={shaftTicks} life={p.statLife} pulley={p.pulley} feet={feet}/{hangRow} below={below} dropped={dropped} " +
                $"boss={(Main.npc.FirstOrDefault(n => n.active && n.type == NPCID.TheDestroyer)?.life ?? -1)}");
        return true;
    }

    private void ShootHeld(Player p, NPC target, bool part, bool visible, bool close)
    {
        if (p.itemAnimation == 0) p.selectedItem = weaponSlot;
        if (!close && part && Aiming.ShotPierces(p))
        {
            if (p.itemAnimation <= 2 || volleyAim == Vector2.Zero)
                volleyAim = volley.Load(p, worm) ? volley.BestRay(p, Aiming.ShotSpeed(p)) ?? Vector2.Zero : Vector2.Zero;
            if (volleyAim != Vector2.Zero && volley.RayExpected >= 3f)
            {
                FightContext.Aim(volleyAim);
                Common.Combat.Ballistics.Trigger(p);
                return;
            }
        }
        if (part && !close && HeadFirst && worm.Head >= 0 && !Aiming.ShotPierces(p)
            && Vector2.Distance(Main.npc[worm.Head].Center, p.Center) < Vector2.Distance(target.Center, p.Center) + 400f)
            target = Main.npc[worm.Head];
        if (!visible) p.controlUseItem = false;
        else Shoot(p, target);
    }

    private float Goal(PState s, int t, float patrol)
    {
        float cost = 0f;
        // Stay over the bridge / box: soft walls 4 tiles in from the ends.
        if (s.X < spanL + 64f) cost += (spanL + 64f - s.X) / 6f;
        if (s.X > spanR - 64f) cost += (s.X - spanR + 64f) / 6f;
        // Off the row without wings is the end of the fight (a predicted hit costs 1000).
        if (wingless && (s.X < spanL + 24f || s.X > spanR - 24f || s.Y > floorY + 24f)) cost += 1e5f;
        float alt = (standY - s.Y - PilotModel.HalfH) / 16f;
        bool box = ctx.Scenario.Arena == "enclosed";
        float lo = box ? EncHigh - 0.5f : -0.5f, hi = box ? EncHigh + 4f : 8f;
        // Below the stand (bridge or the box's high row) is where the body and its lasers are.
        if (alt < lo) cost += (lo - alt) * (box ? 0.8f : StayUp ? 15f : 3f);
        // Under a floor built in the sky there is only the long fall (no wings before Golem).
        if (Terrain.InSky(ctx.Site.Y) && alt < -2f) cost += 400f - alt * 4f;
        if (alt > hi) cost += (alt - hi) * 0.8f;
        if (!s.Ground && s.Wing < 30f) cost += (30f - s.Wing) * 0.05f * Math.Max(0f, alt - lo);
        // Keep running along the bridge so aimed lasers trail behind.
        cost += Math.Abs(s.X - patrol) / 96f;
        // Away from the head (it only turns hard inside tiles) and from the body (lasers).
        if (worm.Head >= 0)
        {
            Vector2 me = new(s.X, s.Y);
            float d = Vector2.Distance(worm.HeadAt(t), me);
            if (d < 520f) cost += (520f - d) / 16f;
            if ((t & 7) == 0)
                for (int j = 0; j < nearCount; j++)
                {
                    float e = Vector2.Distance(near[j], me);
                    if (e < 320f) cost += (320f - e) / 160f;
                }
        }
        return cost;
    }

    /// <summary>
    /// Shots at the body: as each shot is about to leave, compares a Stormbow volley (VolleyAim,
    /// scaled by the hits it actually lands) with a straight Repeater shot along the body, and
    /// fires whichever deals more per tick. Switching waits for the current use to end.
    /// </summary>
    private void ShootSegments(Player p, NPC target)
    {
        bool repeater = p.inventory[1].type == ItemID.AdamantiteRepeater;
        if (p.itemAnimation <= 2 || volleyAim == Vector2.Zero)
        {
            volleyAim = Vector2.Zero;
            if (volley.Load(p, worm))
            {
                bool fewer = ProjectileID.Sets.FiresFewerFromDaedalusStormbow[Ammo(p)];
                Vector2? storm = volley.Best(p, Aiming.ArrowSpeed(p), fewer);
                Vector2? ray = repeater ? volley.BestRay(p, Common.Combat.Ballistics.ShotSpeed(p, p.inventory[1], out _, out _)) : null;
                // Per tick: Stormbow 38 + 10 damage every 19 ticks, Repeater 42 + 10 every 18.
                float eStorm = volley.Expected * StormTrust * 48f / 19f, eRay = volley.RayExpected * 52f / 18f;
                wantSlot = ray != null && eRay > eStorm ? 1 : 0;
                volleyAim = (wantSlot == 1 ? ray : storm) ?? Vector2.Zero;
            }
        }
        if (p.selectedItem != wantSlot)
        {
            if (p.itemAnimation == 0) p.selectedItem = wantSlot;
            else { p.controlUseItem = false; return; }
        }
        if (volleyAim == Vector2.Zero) { Shoot(p, target); return; }
        FightContext.Aim(volleyAim);
        Common.Combat.Ballistics.Trigger(p);
    }

    /// <summary>The Stormbow volley cursor for tactics that drive the pilot themselves (cart_gun).</summary>
    public override Vector2? ShotAim(Player p)
    {
        if (p.HeldItem.type != ItemID.DaedalusStormbow) return null;
        if (p.itemAnimation <= 2 || volleyAim == Vector2.Zero)
        {
            volleyAim = Vector2.Zero;
            if (worm.Build(p) && volley.Load(p, worm))
                volleyAim = volley.Best(p, Aiming.ArrowSpeed(p), ProjectileID.Sets.FiresFewerFromDaedalusStormbow[Ammo(p)]) ?? Vector2.Zero;
        }
        return volleyAim == Vector2.Zero ? null : volleyAim;
    }

    // Measured: volleys land about 0.8 of the segment hits VolleyAim expects (dst_body2_m; Repeater
    // shots land what BestRay expects).
    private const float StormTrust = 0.8f;
    // Probes are shot only this close: farther ones still take incidental hits from piercing arrows.
    private const float ProbeReach = 320f;
    // Jester's Arrow from the Adamantite Repeater, for its straight shots at Probes and in the box:
    // (10 + 0.5) * 1.1 * 1.2 per update, two updates a tick (Ballistics.ShotSpeed gives the same).
    private const float RepeaterSpeed = 27.7f;

    /// <summary>Projectile of the first arrow stack (the one the Stormbow fires).</summary>
    private static int Ammo(Player p)
    {
        for (int i = 54; i < 58; i++)
            if (p.inventory[i].ammo == AmmoID.Arrow && p.inventory[i].stack > 0) return p.inventory[i].shoot;
        return ProjectileID.WoodenArrowFriendly;
    }

    /// <summary>
    /// Nearest segment, or a Probe within ProbeReach; for a straight shot, one in line of sight first (an
    /// arrow stops at the first tile: segments under hills are out of reach). `visible`: whether the pick
    /// has a clear line.
    /// </summary>
    private static NPC PickTarget(Player p, out bool visible)
    {
        NPC target = null;
        float best = float.MaxValue;
        bool straight = p.HeldItem.type != ItemID.DaedalusStormbow;
        visible = false;
        foreach (NPC n in Main.npc)
        {
            if (!n.active || n.dontTakeDamage) continue;
            bool part = n.type >= NPCID.TheDestroyer && n.type <= NPCID.TheDestroyerTail;
            bool probe = n.type == NPCID.Probe;
            if (!part && !probe) continue;
            float d = Vector2.Distance(n.Center, p.Center);
            if (probe && d > ProbeReach) continue;           // the body is the target; probes only up close
            if (probe) d -= 300f;
            if (n.Center.Y < p.Center.Y - 560f) d += 2000f;  // above the Daedalus spawn line
            bool seen = !straight || Collision.CanHitLine(p.Center, 1, 1, n.Center, 1, 1);
            if (!seen) d += 4000f;
            if (d < best) { best = d; target = n; visible = seen; }
        }
        return target;
    }
}

