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

    private const int BridgeHeight = 80;
    // The enclosed box's stand row: 6 tiles under its ceiling (best of rows at 24/34/44 and
    // three rows at 12/24/36; standing on the floor was worst - the head homes underground).
    private const int EncHigh = 44;
    private readonly WormPredictor worm = new();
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
        if (s.Loadout != "min_preboss")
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
        // A skybridge as runners build it (dug where it meets a tree or hill); in space a platform
        // floor over the open sky; in the box a raised row.
        if (Bridge(s))
            Terrain.Bridge(site.X - 75, site.X + 74, site.Y - BridgeHeight);
        else if (s.Arena == "open_sky")
        {
            // The middle of the sky floor as platforms: Stormbow arrows rain through them onto the
            // segments circling below (a stone floor stopped nine in ten volleys).
            for (int x = site.X - 80; x <= site.X + 79; x++)
                if (Main.tile[x, site.Y].HasTile && Main.tile[x, site.Y].TileType == TileID.Stone) Main.tile[x, site.Y].ClearTile();
            Terrain.Platforms(site.X - 80, site.X + 79, site.Y);
        }
        if (s.Arena == "enclosed") Terrain.Platforms(site.X - 48, site.X + 47, site.Y - EncHigh);
        int stand = Bridge(s) ? site.Y - BridgeHeight : s.Arena == "enclosed" ? site.Y - EncHigh : site.Y;
        MechKit.PeaceCandles(site.X, stand);
    }


    public override void SpawnBoss(Player p, ScenarioConfig s)
    {
        Point site = TrialRunner.Instance.Context.Site;
        int half = s.Arena == "enclosed" ? 48 : 75;
        spanL = (site.X - half) * 16f; spanR = (site.X + half) * 16f;
        standY = site.Y * 16f;
        if (Bridge(s))
        {
            // Walk up before using the Mechanical Worm: stand on the bridge.
            standY = (site.Y - BridgeHeight) * 16f;
            p.position = new Vector2(site.X * 16f - p.width / 2f, standY - p.height);
            p.velocity = Vector2.Zero;
            p.fallStart = (int)(p.position.Y / 16f);
            p.wingTime = p.wingTimeMax;
        }
        int i = NPC.NewNPC(new Terraria.DataStructures.EntitySource_BossSpawn(p), site.X * 16, site.Y * 16 + 80 * 16, NPCID.TheDestroyer, Start: 1);
        if (i < Main.maxNPCs) Main.npc[i].target = p.whoAmI;
    }

    public override bool Control(Player p, NPC boss, FightContext ctx)
    {
        this.ctx = ctx;
        RefreshBiomes(p, ctx);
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
        CollectThreats(p, n => n.type >= NPCID.TheDestroyer && n.type <= NPCID.TheDestroyerTail);
        foreach (NPC n in Main.npc)
            if (n.active && n.type == NPCID.Probe && Vector2.DistanceSquared(n.Center, p.Center) < 900f * 900f)
                ShotSchedule.Probe(n, th);
        float patrol = PatrolTarget(p, 320f);
        // In the box, hold the end of the high row away from the head: a head leaving the floor
        // cannot arc that far up and sideways, and fewer segments have line of sight there.
        if (ctx.Scenario.Arena == "enclosed" && worm.Head >= 0)
            patrol = Main.npc[worm.Head].Center.X > (spanL + spanR) / 2f ? spanL + 96f : spanR - 96f;
        Drive(p, (s, t) => Goal(s, t, patrol));
        NPC target = Intruder(p) ?? PickTarget(p);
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
            else
            {
                if (p.itemAnimation == 0) p.selectedItem = 0;
                Shoot(p, target);
            }
        }
        Finish(p);
        return true;
    }

    private float Goal(PState s, int t, float patrol)
    {
        float cost = 0f;
        // Stay over the bridge / box: soft walls 4 tiles in from the ends.
        if (s.X < spanL + 64f) cost += (spanL + 64f - s.X) / 6f;
        if (s.X > spanR - 64f) cost += (s.X - spanR + 64f) / 6f;
        float alt = (standY - s.Y - PilotModel.HalfH) / 16f;
        bool box = ctx.Scenario.Arena == "enclosed";
        float lo = box ? EncHigh - 0.5f : -0.5f, hi = box ? EncHigh + 4f : 8f;
        // Below the stand (bridge or the box's high row) is where the body and its lasers are.
        if (alt < lo) cost += (lo - alt) * (box ? 0.8f : 3f);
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

    private static NPC PickTarget(Player p)
    {
        NPC target = null;
        float best = float.MaxValue;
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
            if (d < best) { best = d; target = n; }
        }
        return target;
    }
}

