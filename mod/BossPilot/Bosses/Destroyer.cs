using System;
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
/// the body; arrows are led onto the nearest segment, or onto a nearby Probe.
/// </summary>
public sealed class Destroyer : MechPlan
{
    public override string Boss => "destroyer";

    // The enclosed box's stand row: 6 tiles under its ceiling (best of rows at 24/34/44 and
    // three rows at 12/24/36; standing on the floor was worst - the head homes underground).
    private const int EncHigh = 44;
    private readonly WormPredictor worm = new(), wyvern = new();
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

    public override void DecorateArena(Point site, ScenarioConfig s)
    {
        base.DecorateArena(site, s);
        if (Bridge(s))
            for (int r = 0; r < s.BridgeRows; r++)
                Platforms(site.X - 75, site.X + 75, site.Y - s.BridgeHeight + RowGap * r);
        else if (s.Arena == "open_sky")
        {
            for (int x = site.X - 80; x < site.X + 80; x++)
            for (int y = site.Y; y <= site.Y + 10; y++)
                if (WorldGen.InWorld(x, y, 2) && Main.tile[x, y].HasTile)
                    WorldGen.KillTile(x, y, fail: false, effectOnly: false, noItem: true);
            Platforms(site.X - 80, site.X + 80, site.Y);
        }
        if (s.Arena == "enclosed") Platforms(site.X - 48, site.X + 48, site.Y - EncHigh);
        int stand = Bridge(s) ? site.Y - s.BridgeHeight : s.Arena == "enclosed" ? site.Y - EncHigh : site.Y;
        if (s.Candles) MechKit.PeaceCandles(site.X, stand);
    }

    private static void Platforms(int x0, int x1, int y)
    {
        for (int x = x0; x < x1; x++)
        {
            if (!WorldGen.InWorld(x, y, 2)) continue;
            WorldGen.KillTile(x, y, fail: false, effectOnly: false, noItem: true);
            WorldGen.PlaceTile(x, y, TileID.Platforms, mute: true, forced: true, style: 0);
        }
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
        int i = NPC.NewNPC(new Terraria.DataStructures.EntitySource_BossSpawn(p), site.X * 16, site.Y * 16 + 80 * 16, NPCID.TheDestroyer);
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
        planner.Goal = (s, t) => Goal(s, t, patrol);
        planner.Drive(p);
        NPC intruder = Intruder(p);
        NPC picked = PickTarget(p, out bool visible);
        NPC target = intruder ?? picked;
        if (ctx.Scenario.Arena == "enclosed" && p.inventory[1].type == ItemID.AdamantiteRepeater)
        {
            p.selectedItem = 1;
            if (target == null) p.controlUseItem = false;
            else
            {
                FightContext.Aim(Aiming.DirectLead(p, target.Center, target.position - target.oldPosition, 27.7f));
                p.controlUseItem = true;
            }
        }
        else
        {
            p.selectedItem = weaponSlot;
            // A line through three or more segments beats a probe (200 life that never reaches the boss);
            // an intruder or a probe about to touch the pilot goes first.
            bool close = intruder != null || target != null && target.type == NPCID.Probe && Vector2.Distance(target.Center, p.Center) < 200f;
            bool pierced = !close && PierceShot(p);
            // A shot that stops at the first segment: the head (defense 0, the body 30) when it is not much
            // farther than the nearest segment.
            bool part = target != null && target.type >= NPCID.TheDestroyer && target.type <= NPCID.TheDestroyerTail;
            if (!pierced && part && HeadFirst && worm.Head >= 0 && !Aiming.ShotPierces(p)
                && Vector2.Distance(Main.npc[worm.Head].Center, p.Center) < Vector2.Distance(target.Center, p.Center) + 400f)
                target = Main.npc[worm.Head];
            // Nothing in line of sight: hold the arrows (they would stop in the hill).
            if (!pierced && intruder == null && !visible) p.controlUseItem = false;
            else if (!pierced) Shoot(p, target);
            if (ctx.Tick % 120 == 0)
                global::BossPilot.Bosses.BeeSkelWof.Trace.Line($"destroyer t{ctx.Tick}: pierce {pierceCount}{(pierced ? " shot" : "")}, target {(target == null ? "none" : Lang.GetNPCNameValue(target.type))} at {(target == null ? 0 : (int)Vector2.Distance(target.Center, p.Center))} px, speed {Aiming.ShotSpeed(p):0.0}, wings {p.wingTimeMax}");
        }
        Finish(p);
        return true;
    }

    private const int AimStep = 2, AimTicks = 60, AimAngles = 48;
    private const float AimRadius = 34f;
    private readonly Vector2[,] segAt = new Vector2[AimTicks / AimStep + 1, 128];
    private readonly bool[] crossed = new bool[128];
    private Vector2 pierceDir;
    private int pierceCount, pierceAt = -100;

    /// <summary>
    /// Arrows pierce every segment they pass (Jester's Arrow, Hellwing: penetrate -1, one hit per segment),
    /// so the shot goes the way whose straight line meets the most predicted segments - along the body,
    /// not across it. Past the predictor's horizon the chain is held where it is then. False when no
    /// direction meets three.
    /// </summary>
    private bool PierceShot(Player p)
    {
        if (worm.Head < 0 || !Aiming.ShotPierces(p)) return false;
        if (ctx.Tick - pierceAt >= 4)
        {
            pierceAt = ctx.Tick;
            float speed = Aiming.ShotSpeed(p);
            int n = Math.Min(worm.Segments + 1, crossed.Length), steps = AimTicks / AimStep;
            for (int k = 1; k <= steps; k++)
                for (int j = 0; j < n; j++) segAt[k, j] = worm.SegmentAt(j, k * AimStep);
            pierceCount = 0;
            for (int a = 0; a < AimAngles; a++)
            {
                float ang = a * MathHelper.TwoPi / AimAngles;
                Vector2 d = new((float)Math.Cos(ang), (float)Math.Sin(ang));
                Array.Clear(crossed, 0, n);
                int c = 0;
                for (int k = 1; k <= steps; k++)
                {
                    Vector2 q = p.Center + d * (speed * k * AimStep);
                    for (int j = 0; j < n; j++)
                        if (!crossed[j] && Vector2.DistanceSquared(q, segAt[k, j]) < AimRadius * AimRadius)
                        {
                            crossed[j] = true;
                            c++;
                        }
                }
                if (c > pierceCount)
                {
                    pierceCount = c;
                    pierceDir = d;
                }
            }
        }
        if (pierceCount < 3) return false;
        FightContext.Aim(p.Center + pierceDir * 320f);
        p.controlUseItem = true;
        return true;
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
    /// Nearest segment or probe; for a straight shot, one in line of sight first (an arrow stops at the first
    /// tile: segments under hills are out of reach). `visible`: whether the pick has a clear line.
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
            if (probe) d -= 300f;                            // probes shoot; clear the close ones first
            if (n.Center.Y < p.Center.Y - 560f) d += 2000f;  // above the Daedalus spawn line
            bool seen = !straight || Collision.CanHitLine(p.Center, 1, 1, n.Center, 1, 1);
            if (!seen) d += 4000f;
            if (d < best) { best = d; target = n; visible = seen; }
        }
        return target;
    }
}
